// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// Esecuzione della prova «Collaudo cavi/link»: lettura della scheda prima e dopo, campionamento del link ogni secondo, ping a riposo,
    /// throughput TCP in upload, download e (con iperf3) nei due sensi insieme, UDP per perdita e jitter, ping sotto carico; oppure
    /// «Solo link» (nessun terminatore): osservazione del link e ping lungo con pacchetti grandi. Avanzamento reale per fasi a durata nota.
    /// </summary>
    public sealed class CableRunner
    {
        /// <summary>(nome scheda scelto, IP locale usato verso il terminatore) → fotografia della scheda, null se non trovata.</summary>
        public Func<string, string, LinkSnapshot?> ReadLink = (n, ip) => null;
        /// <summary>Secondi di attesa (un tentativo al secondo) se la velocità del link non è ancora leggibile all'avvio.</summary>
        public int LinkWaitSeconds = 8;
        public Action<double, string>? Progress;
        /// <summary>Serie "up", "down" (Mbit/s per secondo) e "ping" (ms, -1 = perso) con il tempo in secondi dall'inizio.</summary>
        public Action<string, double, double>? Sample;
        public Action<string>? Log;
        /// <summary>Chiamato all'inizio con il risultato che si riempie durante la prova (per i grafici dal vivo).</summary>
        public Action<CableTestResult>? Started;
        public Func<string, int, int, bool, Task<double>> Pinger = DefaultPing;
        /// <summary>alpha16.3: indirizzo locale di origine del ping (scheda bloccata); null = scelta del sistema.</summary>
        private IPAddress? _pingSource;
        public string ClientVersion = "networKING";

        private readonly Stopwatch _clock = new Stopwatch();
        private double _doneWeight, _totalWeight, _curWeight; private DateTime _curStart; private string _curPhase = "";

        /// <summary>
        /// Ping ICMP. RoundtripTime di .NET ha risoluzione 1 ms: sotto 1 ms si usa il cronometro dell'host attorno alla richiesta (risoluzione
        /// ~0,1 ms, include un piccolo ritardo del sistema). Pacchetti grandi o DF senza privilegi (Linux): utilità «ping» del sistema.
        /// </summary>
        public static async Task<double> DefaultPing(string host, int size, int timeoutMs, bool df)
        {
            // Linux senza privilegi: .NET usa comunque l'utilità ping ma arrotonda al millisecondo; si legge direttamente il tempo decimale.
            if (OperatingSystem.IsLinux()) return await UtilityPing(host, size, timeoutMs, df).ConfigureAwait(false);
            try
            {
                // Invio sincrono su un thread del pool: niente callback asincrone di IcmpSendEcho2 (sotto Wine la variante asincrona
                // ha corrotto la memoria in prova: AccessViolation in SendPingAsync). Un ping alla volta, attesa massima timeoutMs.
                var (r, el) = await Task.Run(() =>
                {
                    lock (PingLock)
                    {
                        using var p = new Ping();
                        var sw = Stopwatch.StartNew();
                        var rep = size == 32 && !df ? p.Send(host, timeoutMs) : p.Send(host, timeoutMs, Payload(size), new PingOptions(64, df));
                        return (rep, sw.Elapsed.TotalMilliseconds);
                    }
                }).ConfigureAwait(false);
                if (r.Status != IPStatus.Success) return -1;
                return r.RoundtripTime >= 1 ? r.RoundtripTime : Math.Round(Math.Min(el, 1.0), 2);
            }
            catch (PlatformNotSupportedException) { return await UtilityPing(host, size, timeoutMs, df).ConfigureAwait(false); }
            catch (Exception ex) when (ex.InnerException is PlatformNotSupportedException) { return await UtilityPing(host, size, timeoutMs, df).ConfigureAwait(false); }
            catch { return -1; }
        }

        /// <summary>alpha16.3: ping legato all'indirizzo di origine della scheda bloccata (Windows: IcmpSendEcho2Ex; Linux/macOS: ping -I).</summary>
        private bool _sysPing; private int _bothFail;
        private async Task<double> PingOnce(string host, int size, int timeoutMs, bool df)
        {
            var src = _pingSource;
            if (src == null || !IPAddress.TryParse(host, out var dst) || dst.AddressFamily != AddressFamily.InterNetwork) return await Pinger(host, size, timeoutMs, df).ConfigureAwait(false);
            if (OperatingSystem.IsWindows())
            {
                var bp = BoundIcmpPing;
                if (bp == null) return await Pinger(host, size, timeoutMs, df).ConfigureAwait(false);
                if (!_sysPing)
                {
                    var v = await Task.Run(() => bp(src, dst, size, timeoutMs, df)).ConfigureAwait(false);
                    if (v >= 0) { _bothFail = 0; return v; }
                }
                // alpha16.4: il ping legato non ha avuto risposta: si prova anche il ping di sistema (per 198.18.37.1 la rotta del cavo diretto è su questa sola scheda).
                // Se questo risponde, per il resto della prova si usa quello; se nemmeno questo risponde, dopo 3 insuccessi di fila si torna al solo ping legato.
                if (_bothFail < 3 || _sysPing)
                {
                    var v2 = await Pinger(host, size, timeoutMs, df).ConfigureAwait(false);
                    if (v2 >= 0) { _sysPing = true; _bothFail = 0; return v2; }
                }
                _bothFail++;
                if (_sysPing && _bothFail >= 3) _sysPing = false;
                return -1;
            }
            var run = RunTool; if (run == null) return await Pinger(host, size, timeoutMs, df).ConfigureAwait(false);
            var exe = OperatingSystem.IsMacOS() ? "/sbin/ping" : File.Exists("/usr/bin/ping") ? "/usr/bin/ping" : "/bin/ping";
            var args = new List<string> { "-n", "-c", "1", "-s", Math.Clamp(size, 0, 65500).ToString(System.Globalization.CultureInfo.InvariantCulture), "-I", src.ToString() };
            args.Add("-W"); args.Add(OperatingSystem.IsMacOS() ? timeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture) : Math.Max(1, timeoutMs / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (df) args.Add(OperatingSystem.IsMacOS() ? "-D" : "-M"); if (df && !OperatingSystem.IsMacOS()) args.Add("do");
            args.Add(dst.ToString());
            try
            {
                var o = await run(exe, args).ConfigureAwait(false) ?? "";
                var m = System.Text.RegularExpressions.Regex.Match(o, @"time[=<]\s*([0-9.]+)\s*ms");
                return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? Math.Max(0.001, v) : -1;
            }
            catch { return -1; }
        }

        private static readonly object PingLock = new object();
        private static byte[] Payload(int size) { var b = new byte[Math.Clamp(size, 0, 65500)]; for (int i = 0; i < b.Length; i++) b[i] = (byte)('a' + i % 23); return b; }

        /// <summary>Utilità di sistema (Linux «ping -M do», macOS «ping -D»): stesso pacchetto, nessun privilegio richiesto.</summary>
        internal static async Task<double> UtilityPing(string host, int size, int timeoutMs, bool df)
        {
            if (!IPAddress.TryParse(host, out var ip)) return -1;   // solo indirizzi: niente argomenti arbitrari al processo
            var exe = OperatingSystem.IsMacOS() ? "/sbin/ping" : File.Exists("/usr/bin/ping") ? "/usr/bin/ping" : "/bin/ping";
            var args = new List<string> { "-n", "-c", "1", "-s", Math.Clamp(size, 0, 65500).ToString(System.Globalization.CultureInfo.InvariantCulture) };
            if (OperatingSystem.IsMacOS()) { args.Add("-W"); args.Add(timeoutMs.ToString(System.Globalization.CultureInfo.InvariantCulture)); if (df) args.Add("-D"); }
            else { args.Add("-W"); args.Add(Math.Max(1, timeoutMs / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture)); if (df) { args.Add("-M"); args.Add("do"); } }
            args.Add(ip.ToString());
            var run = RunTool; if (run == null) return -1;
            try
            {
                var o = await run(exe, args).ConfigureAwait(false) ?? "";
                var m = System.Text.RegularExpressions.Regex.Match(o, @"time[=<]\s*([0-9.]+)\s*ms");
                return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? Math.Max(0.001, v) : -1;
            }
            catch { return -1; }
        }

        /// <summary>Esecutore dell'utilità ping fornito dallo strato di piattaforma (macOS/Linux): solo lì si avviano processi.
        /// Su Windows non serve (si usa l'API ICMP di .NET).</summary>
        public static Func<string, IReadOnlyList<string>, Task<string?>>? RunTool;
        /// <summary>alpha16.3: ping ICMP con origine (Windows: IcmpSendEcho2Ex), fornito dallo strato di piattaforma.</summary>
        public static Func<IPAddress, IPAddress, int, int, bool, double>? BoundIcmpPing;
        /// <summary>alpha16.4: risoluzione ARP con origine scelta (Windows: SendARP) e ultimo codice d'errore ICMP, forniti dallo strato di piattaforma.</summary>
        public static Func<IPAddress, IPAddress, bool>? ArpWarm;
        public static Func<uint>? IcmpLastCode;

        internal static void NormalizeSenderSamples(PhaseResult p, long linkMbps)
        {
            double cap = Math.Min(linkMbps > 0 ? linkMbps : 1000, CableEvaluator.MaxSpeedMbps);
            var v = p.PerSecond.Select(x => Math.Min(x, cap)).ToList();
            double mean = v.Count > 0 ? v.Average() : 0;
            if (mean > 0 && p.Mbps > 0) v = v.Select(x => Math.Min(cap, x * p.Mbps / mean)).ToList();
            p.PerSecond = v;
        }

        /// <summary>IP locale che il sistema userebbe per raggiungere l'host (nessun pacchetto inviato: solo la tabella di instradamento).</summary>
        /// <summary>alpha16.2: traduce l'indirizzo del server di test nell'indirizzo da usare per la prova (sottorete di servizio); null = invariato.</summary>
        public Func<string, string>? ConnectHostFor;
        public static string LocalIpFor(string host)
        {
            try
            {
                var ip = IPAddress.TryParse(host, out var a) ? a : Dns.GetHostAddresses(host).First(x => x.AddressFamily == AddressFamily.InterNetwork);
                using var s = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                s.Connect(new IPEndPoint(ip, 9));
                return ((IPEndPoint)s.LocalEndPoint!).Address.ToString();
            }
            catch { return ""; }
        }

        private sealed class Step { public string Name = ""; public double W; public Step(string n, double w) { Name = n; W = w; } }

        private void Begin(string phase, double weight) { _curPhase = phase; _curWeight = weight; _curStart = DateTime.UtcNow; Report(); }
        private void End() { _doneWeight += _curWeight; _curWeight = 0; Report(); }
        private void Report()
        {
            var frac = _curWeight <= 0 ? 0 : Math.Min(0.98, (DateTime.UtcNow - _curStart).TotalSeconds / _curWeight);
            Progress?.Invoke(_totalWeight <= 0 ? 0 : Math.Min(99.5, 100.0 * (_doneWeight + frac * _curWeight) / _totalWeight), _curPhase);
        }
        private void L(CableTestResult r, string s) { var line = DateTime.Now.ToString("HH:mm:ss") + "  " + s; lock (r.Log) r.Log.Add(line); Log?.Invoke(line); }
        private double T => _clock.Elapsed.TotalSeconds;

        public async Task<CableTestResult> RunAsync(CableTestConfig c, CancellationToken ct)
        {
            var r = new CableTestResult { Config = c, Started = DateTime.Now };
            var err = c.Validate(); if (err.Count > 0) throw new ArgumentException(string.Join(" ", err));
            Started?.Invoke(r);
            _clock.Restart(); _doneWeight = 0;
            r.LocalIp = c.Host.Trim().Length > 0 ? LocalIpFor(c.Host.Trim()) : "";
            // alpha16.3: una sola scheda Ethernet cablata per tutta la prova (intestazione, link, ping, iperf3): mai la rotta del sistema (Wi-Fi/VPN)
            var lk = CableNic.LockForCable(ConnectHostFor != null ? ConnectHostFor(c.Host.Trim()) : c.Host.Trim(), c.NicName);
            if (lk.Nic.Length > 0 && (lk.Direct || c.NicName.Length == 0))
            {
                if (c.NicName.Length > 0 && c.NicName != lk.Nic && lk.Direct) L(r, $"Scheda «{c.NicName}» sostituita da «{lk.Nic}»: è la scheda Ethernet cablata del collegamento diretto con il server di test.");
                c.NicName = lk.Nic;
            }
            if (lk.Source != null && lk.Direct)
            {
                r.LocalIp = lk.Source.ToString();
                if (IPAddress.TryParse(ConnectHostFor != null ? ConnectHostFor(c.Host.Trim()) : c.Host.Trim(), out var tgt)) Iperf3Client.SetSource(tgt, lk.Source);
            }
            _pingSource = lk.Direct ? lk.Source : null;
            int udpSecs = c.Seconds <= 5 ? 3 : Math.Max(5, c.Seconds / 2);   // alpha16.4: modalità rapida (5 s) → UDP 3 s
            var steps = new List<double> { 1 };
            if (c.Terminator == CableTerminator.LinkOnly) steps.Add(c.LinkOnlySeconds);
            else
            {
                steps.Add(c.PingCount * 0.2 + 1);
                steps.Add(c.Seconds + 1.5); steps.Add(c.Seconds + 1.5);
                if (c.Bidir && c.UsesIperf3) steps.Add(c.Seconds + 1.5);
                if (c.Udp) { steps.Add(udpSecs + 1.5); steps.Add(udpSecs + 1.5); }
            }
            steps.Add(1);
            _totalWeight = steps.Sum();
            r.Engine = c.Terminator == CableTerminator.LinkOnly ? "nessun traffico di prova (solo lettura del link e ping)" : c.UsesIperf3 ? "client iperf3 integrato (protocollo iperf3, codice proprio) verso «iperf3 -s»" : "protocollo NKLAN1 fra due istanze di iSINAPSi | networKING";
            L(r, $"Avvio: {CableEvaluator.CategoryName(c.Category)} · server di test {CableEvaluator.TerminatorDisplay(c)}" + (c.Host.Length > 0 ? $" {c.Host}:{c.Port}" : "") + (r.LocalIp.Length > 0 ? $" · IP locale {r.LocalIp}" : ""));

            using var ticker = new Timer(_ => Report(), null, 250, 250);
            using var bg = CancellationTokenSource.CreateLinkedTokenSource(ct);
            Begin("lettura della scheda di rete", 1);
            r.Before = await Task.Run(() => ReadLink(c.NicName, r.LocalIp)).ConfigureAwait(false);
            // alpha13: subito dopo il collegamento del cavo Windows può riportare link giù o velocità 0/non standard per qualche
            // secondo (autonegoziazione in corso): su una scheda cablata si riprova ogni secondo fino a LinkWaitSeconds.
            for (int k = 0; k < LinkWaitSeconds && r.Before != null && !r.Before.Wireless && !r.Before.Virtual && (!r.Before.Up || CableEvaluator.PlausibleSpeed(r.Before.SpeedMbps) <= 0) && !ct.IsCancellationRequested; k++)
            {
                if (k == 0) L(r, $"Scheda {r.Before.Name}: " + (r.Before.Up ? "velocità non ancora leggibile" : "link non ancora attivo") + $", nuovo tentativo per {LinkWaitSeconds} s…");
                try { await Task.Delay(1000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                var again = await Task.Run(() => ReadLink(c.NicName.Length > 0 ? c.NicName : r.Before.Name, r.LocalIp)).ConfigureAwait(false);
                if (again != null) r.Before = again;
            }
            if (r.Before != null) L(r, $"Scheda {r.Before.Name}: {r.Before.SpeedText}, {r.Before.DuplexText}, MTU {r.Before.Mtu} ({r.Before.Source})");
            else L(r, "Scheda locale non individuata.");
            // alpha16.3: sul cavo diretto, se il link della scheda bloccata è giù si attende (conto alla rovescia) sulla STESSA scheda; mai si passa a un'altra
            if (lk.Direct && c.NicName.Length > 0 && (r.Before == null || !r.Before.Up))
            {
                const int waitS = 30;
                bool up = false;
                for (int k = waitS; k > 0 && !ct.IsCancellationRequested; k--)
                {
                    Progress?.Invoke(0, $"link assente sulla scheda «{c.NicName}»: attesa del link, {k} s");
                    if (k % 5 == 0 || k == waitS) L(r, $"Link assente sulla scheda «{c.NicName}»: attesa del collegamento del cavo ({k} s)…");
                    try { await Task.Delay(1000, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                    var again = await Task.Run(() => ReadLink(c.NicName, "")).ConfigureAwait(false);
                    if (again != null && again.Up) { r.Before = again; up = true; break; }
                }
                ct.ThrowIfCancellationRequested();
                if (!up)
                {
                    L(r, $"Link non ristabilito sulla scheda «{c.NicName}» entro {waitS} s: prova interrotta (nessun'altra scheda viene usata).");
                    r.Interrupted = true;
                    r.Finished = DateTime.Now;
                    CableEvaluator.Evaluate(r);
                    r.Findings.Add(new CableFinding { Level = CableVerdict.DaVerificare, Text = $"Link assente sulla scheda Ethernet «{c.NicName}»: prova non eseguita. Collegare il cavo e ripetere." });
                    Progress?.Invoke(100, "link assente");
                    return r;
                }
                L(r, $"Link ristabilito sulla scheda «{c.NicName}».");
            }
            End();
            var sampler = Task.Run(async () =>
            {
                while (!bg.IsCancellationRequested)
                {
                    try { await Task.Delay(1000, bg.Token).ConfigureAwait(false); } catch { break; }
                    var s = ReadLink(c.NicName.Length > 0 ? c.NicName : r.Before?.Name ?? "", r.LocalIp);
                    if (s != null) lock (r.LinkSamples) r.LinkSamples.Add(new LinkSample { T = T, Up = s.Up, SpeedMbps = s.SpeedMbps });
                }
            });

            try
            {
                if (c.Terminator == CableTerminator.LinkOnly) await LinkOnly(c, r, ct).ConfigureAwait(false);
                else await Throughput(c, r, udpSecs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { r.Interrupted = true; L(r, "Prova interrotta dall'utente."); }
            finally
            {
                bg.Cancel();
                try { await sampler.ConfigureAwait(false); } catch { }
            }
            Begin("lettura finale della scheda", 1);
            r.After = await Task.Run(() => ReadLink(c.NicName.Length > 0 ? c.NicName : r.Before?.Name ?? "", r.LocalIp)).ConfigureAwait(false);
            End();
            r.Finished = DateTime.Now;
            CableEvaluator.Evaluate(r);
            L(r, "Esito: " + CableEvaluator.VerdictText(r.Verdict));
            Progress?.Invoke(100, "completata");
            return r;
        }

        private async Task<PingStats> PingSeries(CableTestResult r, string label, string host, int count, int size, bool df, int intervalMs, CancellationToken ct, bool timeline = true)
        {
            var p = new PingStats { Label = label, Size = size, DontFragment = df };
            for (int i = 0; i < count && !ct.IsCancellationRequested; i++)
            {
                var t0 = DateTime.UtcNow;
                var ms = await PingOnce(host, size, 1000, df).ConfigureAwait(false);
                p.Rtts.Add(ms);
                if (timeline) { lock (r.PingTimeline) r.PingTimeline.Add((T, ms)); Sample?.Invoke("ping", T, ms); }
                var wait = intervalMs - (int)(DateTime.UtcNow - t0).TotalMilliseconds;
                if (wait > 0) { try { await Task.Delay(wait, ct).ConfigureAwait(false); } catch (OperationCanceledException) { break; } }
            }
            ct.ThrowIfCancellationRequested();
            return p;
        }

        private async Task LinkOnly(CableTestConfig c, CableTestResult r, CancellationToken ct)
        {
            Begin($"osservazione del link per {c.LinkOnlySeconds} s" + (c.Host.Length > 0 ? $" e ping lungo da {c.LargePingSize} byte verso {c.Host}" : ""), c.LinkOnlySeconds);
            if (c.Host.Trim().Length > 0)
            {
                L(r, $"Ping lungo verso {c.Host}: {c.LinkOnlySeconds * 2} pacchetti da {c.LargePingSize} byte con DF, ogni 500 ms.");
                r.LargePing = await PingSeries(r, "ping lungo", ConnectHostFor != null ? ConnectHostFor(c.Host.Trim()) : c.Host.Trim(), c.LinkOnlySeconds * 2, c.LargePingSize, true, 500, ct).ConfigureAwait(false);
                L(r, "Ping lungo: " + r.LargePing.Summary);
            }
            else await Task.Delay(TimeSpan.FromSeconds(c.LinkOnlySeconds), ct).ConfigureAwait(false);
            End();
        }

        /// <summary>alpha16.4: prima del ping a riposo si «sveglia» il percorso: Windows dimentica il MAC del terminatore dopo qualche decina di secondi senza traffico e il
        /// primo ping legato può restare senza risposta finché non passa altro traffico (il TCP lo risolve da sé, il ping no). Si fa una risoluzione ARP dall'indirizzo della
        /// scheda bloccata e si inviano ping di preparazione (non contati) finché il terminatore risponde; se serve, anche un breve collegamento TCP.</summary>
        private async Task<bool> WarmUp(CableTestConfig c, CableTestResult r, string host, CancellationToken ct)
        {
            var src = _pingSource;
            if (src != null && IPAddress.TryParse(host, out var dst) && dst.AddressFamily == AddressFamily.InterNetwork)
            {
                var aw = ArpWarm;
                if (aw != null)
                {
                    bool ok = false;
                    for (int i = 0; i < 2 && !ok && !ct.IsCancellationRequested; i++) ok = await Task.Run(() => aw(src, dst)).ConfigureAwait(false);
                    L(r, ok ? $"ARP: il server di test {dst} ha risposto alla scheda {src}." : $"ARP: nessuna risposta del server di test {dst} alla richiesta dalla scheda {src}.");
                }
            }
            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < 6 && !ct.IsCancellationRequested; i++)
                {
                    var ms = await PingOnce(host, 32, 400, false).ConfigureAwait(false);
                    if (ms >= 0) { if (i > 0 || round > 0) L(r, $"Ping di preparazione: risposta al tentativo {i + 1}" + (round > 0 ? " dopo il collegamento TCP" : "") + "."); return true; }
                    try { await Task.Delay(100, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return false; }
                }
                if (round == 0 && IPAddress.TryParse(host, out var ip4))
                {
                    // nessun ping: un collegamento TCP (stessa origine) risolve ARP e dimostra che il percorso funziona
                    try
                    {
                        using var tc = _pingSource != null ? new System.Net.Sockets.TcpClient(new IPEndPoint(_pingSource, 0)) : new System.Net.Sockets.TcpClient(ip4.AddressFamily);
                        using var to = CancellationTokenSource.CreateLinkedTokenSource(ct); to.CancelAfter(1500);
                        await tc.ConnectAsync(ip4, c.Port, to.Token).ConfigureAwait(false);
                        L(r, $"Collegamento TCP a {ip4}:{c.Port} riuscito: il percorso funziona, il ping non ha ancora risposto.");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
                    catch (Exception ex) { L(r, $"Collegamento TCP di prova a {ip4}:{c.Port} non riuscito ({(ex is OperationCanceledException ? "nessuna risposta" : ex.Message)})."); }
                    try { await Task.Delay(300, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return false; }
                }
            }
            var code = IcmpLastCode?.Invoke() ?? 0;
            L(r, "Ping di preparazione: nessuna risposta" + (code != 0 ? $" (codice ICMP {code})" : "") + ".");
            return false;
        }

        /// <summary>Risposte di fila richieste prima del ping a riposo e tempo massimo di attesa (alpha16.9; modificabili nei test).</summary>
        public int StableReplies = 3, StableTimeoutMs = 15000, StableIntervalMs = 250;

        /// <summary>alpha16.9: dopo la prima risposta il percorso può non essere ancora assestato (nuova lavorazione, cartella dati nuova, server di test appena acceso): si attendono
        /// <see cref="StableReplies"/> risposte consecutive (al massimo <see cref="StableTimeoutMs"/> ms) prima di misurare il ping a riposo. Ritorna true se raggiunte.</summary>
        private async Task<bool> WaitStablePing(CableTestResult r, string host, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew(); int run = 0, best = 0, tries = 0;
            while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < StableTimeoutMs)
            {
                var ms = await PingOnce(host, 32, 400, false).ConfigureAwait(false); tries++;
                if (ms >= 0) { run++; best = Math.Max(best, run); if (run >= StableReplies) { L(r, $"Ping di preparazione: {StableReplies} risposte di fila dopo {SpeedMath.F(sw.Elapsed.TotalSeconds, "0.0")} s ({tries} tentativi): collegamento assestato."); return true; } }
                else run = 0;
                try { await Task.Delay(StableIntervalMs, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return false; }
            }
            if (!ct.IsCancellationRequested) L(r, $"Ping di preparazione: {StableReplies} risposte di fila non raggiunte entro {SpeedMath.F(StableTimeoutMs / 1000.0, "0")} s (massimo {best} di fila su {tries} tentativi): il collegamento non è ancora assestato, il ping a riposo parte comunque.");
            return false;
        }

        /// <summary>alpha16.9: preparazione del percorso, attesa di risposte stabili, ping a riposo ed eventuale ripetizione (una sola volta). Interno per i test.</summary>
        internal async Task IdlePingPhase(CableTestConfig c, CableTestResult r, string host, CancellationToken ct)
        {
            if (await WarmUp(c, r, host, ct).ConfigureAwait(false)) await WaitStablePing(r, host, ct).ConfigureAwait(false);
            r.IdlePing = await PingSeries(r, "a riposo", host, c.PingCount, 32, false, 200, ct).ConfigureAwait(false);
            L(r, "Ping a riposo: " + r.IdlePing.Summary);
            // alpha16.9: perdite nel ping a riposo (soprattutto all'inizio, a collegamento non ancora assestato): si ripete UNA volta dopo aver atteso risposte stabili
            var thr = c.Thr ?? CableEvaluator.Current;
            if (r.IdlePing.Received > 0 && CableEvaluator.IdleNeedsRepeat(r.IdlePing, thr.IdleLossBad) && !ct.IsCancellationRequested)
            {
                var first = r.IdlePing;
                L(r, $"Ping a riposo: {SpeedMath.F(first.LossPercent, "0.#")}% di risposte perse{(CableEvaluator.IdleLossAtStart(first) ? ", concentrate all'inizio della serie" : "")}: si ripete una volta, dopo aver atteso risposte stabili.");
                await WaitStablePing(r, host, ct).ConfigureAwait(false);
                var again = await PingSeries(r, "a riposo", host, c.PingCount, 32, false, 200, ct).ConfigureAwait(false);
                L(r, "Ping a riposo (ripetuto): " + again.Summary);
                r.IdlePingFirst = first; r.IdlePing = again; r.IdleRepeated = true;
            }
        }

        private async Task Throughput(CableTestConfig c, CableTestResult r, int udpSecs, CancellationToken ct)
        {
            var host = ConnectHostFor != null ? ConnectHostFor(c.Host.Trim()) : c.Host.Trim();   // alpha16.2: sottorete di servizio (198.18.37.1) se attiva
            Begin($"preparazione del collegamento e ping a riposo ({c.PingCount} pacchetti)", c.PingCount * 0.2 + 2);
            await IdlePingPhase(c, r, host, ct).ConfigureAwait(false);
            End();
            long link = CableEvaluator.PlausibleSpeed(r.Before?.SpeedMbps ?? 0); if (link <= 0) link = CableEvaluator.ExpectedLinkMbps(c);
            int udp = c.UdpMbps > 0 ? c.UdpMbps : CableEvaluator.AutoUdpMbps(link, c);
            var load = new PingStats { Label = "sotto carico", Size = 32 };
            r.LoadPing = load;
            var plan = new List<(string key, string title, bool udp, bool up, bool rev, bool bidir, int secs)>
            {
                // ordine «speed test»: ping, download, upload, poi i due sensi insieme
                ("down", "TCP download (server di test → questo host)", false, false, true, false, c.Seconds),
                ("up", "TCP upload (questo host → server di test)", false, true, false, false, c.Seconds),
            };
            if (c.Bidir && c.UsesIperf3) plan.Add(("bidir", "TCP nei due sensi insieme (full duplex)", false, true, false, true, c.Seconds));
            if (c.Udp) { plan.Add(("udp-up", "UDP upload", true, true, false, false, udpSecs)); plan.Add(("udp-down", "UDP download", true, false, true, false, udpSecs)); }
            string fatal = "";
            foreach (var st in plan)
            {
                ct.ThrowIfCancellationRequested();
                Begin(st.title + (st.udp ? $" a {udp} Mbit/s" : $", {c.Streams} flussi") + $", {st.secs} s", st.secs + 1.5);
                var ph = new PhaseResult { Key = st.key, Title = st.title, Udp = st.udp, Up = st.up, TargetMbps = st.udp ? udp : 0, Bidir = st.bidir };
                PhaseResult? ph2 = st.bidir ? new PhaseResult { Key = "bidir-down", Title = "TCP nei due sensi (download)", Up = false, Bidir = true } : null;
                if (st.bidir) { ph.Key = "bidir-up"; ph.Title = "TCP nei due sensi (upload)"; }
                r.Phases.Add(ph); if (ph2 != null) r.Phases.Add(ph2);
                if (fatal.Length > 0) { ph.Error = fatal; if (ph2 != null) ph2.Error = fatal; End(); continue; }
                long upB = 0, downB = 0, lastData = 0; var t0 = T;
                using var phaseCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var live = Task.Run(async () =>
                {
                    long lu = 0, ld = 0; int sec = 0;
                    while (!phaseCts.IsCancellationRequested)
                    {
                        try { await Task.Delay(1000, phaseCts.Token).ConfigureAwait(false); } catch { break; }
                        sec++; var u = Interlocked.Read(ref upB); var d = Interlocked.Read(ref downB);
                        double mu = (u - lu) * 8 / 1e6, md = (d - ld) * 8 / 1e6; lu = u; ld = d;
                        if (sec > st.secs + 1) continue;
                        if (st.up || st.bidir) { ph.PerSecond.Add(mu); Sample?.Invoke("up", T, mu); }
                        if (!st.up || st.bidir) { (ph2 ?? ph).PerSecond.Add(md); Sample?.Invoke("down", T, md); }
                    }
                });
                var pinger = st.udp ? Task.CompletedTask : Task.Run(async () =>
                {
                    try { await Task.Delay(1000, phaseCts.Token).ConfigureAwait(false); } catch { return; }
                    while (!phaseCts.IsCancellationRequested)
                    {
                        // alpha16.4: conta solo i ping spediti e finiti mentre i dati scorrono davvero (non durante collegamento, scambio dei risultati o riconnessioni)
                        bool flowingBefore = Environment.TickCount64 - Interlocked.Read(ref lastData) < 400;
                        var ms = await PingOnce(host, 32, 1000, false).ConfigureAwait(false);
                        if (phaseCts.IsCancellationRequested) break;
                        bool flowing = flowingBefore && Environment.TickCount64 - Interlocked.Read(ref lastData) < 400;
                        if (!flowing) { try { await Task.Delay(100, phaseCts.Token).ConfigureAwait(false); } catch { break; } continue; }
                        lock (load) load.Rtts.Add(ms);
                        lock (r.PingTimeline) r.PingTimeline.Add((T, ms)); Sample?.Invoke("ping", T, ms);
                        try { await Task.Delay(250, phaseCts.Token).ConfigureAwait(false); } catch { break; }
                    }
                });
                Action<bool, int> onBytes = (u, n) => { if (u) Interlocked.Add(ref upB, n); else Interlocked.Add(ref downB, n); Interlocked.Exchange(ref lastData, Environment.TickCount64); };
                try
                {
                    if (c.UsesIperf3)
                    {
                        var req = new Iperf3Request { Udp = st.udp, Seconds = st.secs, Streams = st.udp ? 1 : c.Streams, Reverse = st.rev, Bidir = st.bidir, BitrateBps = udp * 1_000_000L };
                        // alpha16.3: una fase non riuscita per un errore di collegamento si ripete una volta (server iperf3 ancora occupato dalla fase precedente,
                        // link appena ristabilito): un errore transitorio non deve cambiare l'esito a caso
                        Iperf3Result res;
                        try { res = await Iperf3Client.RunAsync(host, c.Port, req, s => L(r, s), onBytes, ct, ClientVersion).ConfigureAwait(false); }
                        catch (Exception ex1) when (!ct.IsCancellationRequested && ex1 is IOException or SocketException or OperationCanceledException)
                        {
                            L(r, $"{st.title}: primo tentativo non riuscito ({(ex1.InnerException ?? ex1).Message}), nuovo tentativo…");
                            await Task.Delay(500, ct).ConfigureAwait(false);
                            Interlocked.Exchange(ref upB, 0); Interlocked.Exchange(ref downB, 0);
                            res = await Iperf3Client.RunAsync(host, c.Port, req, s => L(r, s), onBytes, ct, ClientVersion).ConfigureAwait(false);
                        }
                        void Fill(PhaseResult p, Iperf3Direction? d)
                        {
                            if (d == null) { p.Error = "nessun dato"; return; }
                            p.Ran = true; p.Mbps = d.Mbps; p.Bytes = d.Bytes; p.Seconds = d.Seconds; p.Retransmits = d.Retransmits; p.ServerCpu = res.ServerCpu; p.ReceiverSide = d.ReceiverSide;
                            p.Packets = d.Packets; p.Lost = d.Lost; p.LostPercent = d.LostPercent; p.JitterMs = d.JitterMs;
                        }
                        if (st.bidir) { Fill(ph, res.Up); Fill(ph2!, res.Down); }
                        else Fill(ph, st.up ? res.Up : res.Down);
                    }
                    else
                    {
                        var req = new LanRequest { Udp = st.udp, Seconds = st.secs, Streams = c.Streams, Reverse = st.rev, BitrateMbps = udp, PacketSize = 1472 };
                        var res = await LanSpeedClient.RunAsync(host, c.Port, c.Token, req, s => L(r, s), ct, onBytes).ConfigureAwait(false);
                        ph.Ran = true; ph.Mbps = res.Mbps; ph.Bytes = res.Bytes; ph.Seconds = res.Seconds;
                        if (st.udp) { ph.Packets = res.Sent; ph.Lost = res.Lost; ph.LostPercent = res.LostPercent; ph.JitterMs = res.JitterMs; }
                        else if (res.PerSecond.Count > 0) { phaseCts.Cancel(); try { await live.ConfigureAwait(false); } catch { } ph.PerSecond = res.PerSecond.ToList(); ph.ReceiverSide = true; }
                    }
                    L(r, $"{ph.Title}: {SpeedMath.Both(ph.Mbps)}" + (ph2 != null ? $" · {ph2.Title}: {SpeedMath.Both(ph2.Mbps)}" : "") + (st.udp ? $" · persi {SpeedMath.F(ph.LostPercent, "0.000")}% · jitter {SpeedMath.F(ph.JitterMs, "0.000")} ms" : ""));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    var m = (ex.InnerException ?? ex).Message;
                    ph.Error = m; if (ph2 != null) ph2.Error = m;
                    L(r, $"{st.title}: non riuscita: {m}");
                    if (ex is SocketException || ex.InnerException is SocketException) fatal = "Server di test non raggiungibile (" + m + ")";
                }
                finally
                {
                    phaseCts.Cancel();
                    try { await Task.WhenAll(live, pinger).ConfigureAwait(false); } catch { }
                }
                // Campioni al secondo contati da questo host (iperf3): il primo secondo include il riempimento dei buffer del sistema e può superare
                // il massimo fisico. Si riportano al valore misurato dal ricevitore (media) senza superare la velocità del link.
                if (c.UsesIperf3) foreach (var p in new[] { ph, ph2 }) if (p != null && p.Ran && !p.Udp && p.PerSecond.Count > 0) NormalizeSenderSamples(p, link);
                // il server iperf3 torna in ascolto dopo ogni prova
                try { await Task.Delay(c.UsesIperf3 ? 0 : 300, ct).ConfigureAwait(false); } catch (OperationCanceledException) { End(); throw; }
                End();
            }
            if (load.Sent > 0) L(r, "Ping sotto carico: " + load.Summary);
            // alpha16.4: ping a riposo senza risposte ma il terminatore risponde (sotto carico o con i dati): si ripete a fine prova, a link ormai «caldo»
            if (r.IdlePing != null && r.IdlePing.Received == 0 && (load.Received > 0 || r.Phases.Any(x => x.Ran)) && !ct.IsCancellationRequested)
            {
                L(r, "Ping a riposo senza risposte: si ripete a fine prova.");
                Begin("ping a riposo ripetuto", 3);
                var again = await PingSeries(r, "a riposo (ripetuto a fine prova)", host, Math.Min(c.PingCount, 12), 32, false, 200, ct).ConfigureAwait(false);
                L(r, "Ping a riposo (ripetuto): " + again.Summary);
                if (again.Received > 0) { again.Label = "a riposo"; r.IdlePing = again; }
                End();
            }
        }
    }
}
