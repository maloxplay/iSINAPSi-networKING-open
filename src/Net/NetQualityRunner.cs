// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    public sealed class NetQualityOptions
    {
        public int Minutes = 15; public bool Continuous; public int IntervalMs = 200;
        public bool Bufferbloat = true; public bool BloatViaTerminator; public string Terminator = ""; public int TerminatorPort = 5201;
        public bool Call = true; public string Label = ""; public string Adapter = "";
        /// <summary>Lettura del Wi-Fi in parallelo (null se cablato o non disponibile).</summary>
        public Func<QualityWifi?>? WifiRead;
        /// <summary>MAC del gateway dalla tabella ARP (verifica di coerenza), null se non disponibile.</summary>
        public Func<uint, string>? ArpLookup;
        /// <summary>Schede simulate nei test (null = lette dal sistema).</summary>
        public List<NicCandidate>? Nics;
        public double PlannedS => Continuous ? 0 : Math.Clamp(Minutes, 1, 240) * 60.0;
    }

    /// <summary>
    /// Esecuzione reale del test «Qualità rete» (alpha13), in background: ICMP ogni 100-200 ms per tratta (host → gateway, primo hop
    /// del gestore trovato con traceroute, DNS pubblici), connessione TCP 443 agli endpoint ufficiali dei servizi, tempi DNS,
    /// Wi-Fi in parallelo, fasi di carico (bufferbloat) e chiamata simulata UDP verso il server di test. Nessun binario di terzi.
    /// </summary>
    public static class NetQualityRunner
    {
        /// <summary>Scheda, tipo e verifiche del gateway (sottorete, rotta predefinita, ARP) nel risultato.</summary>
        public static void Prepare(QualityRun run, NicCandidate nic, bool manual, Func<uint, string>? arp)
        {
            run.Adapter = nic.Name + " · " + nic.Description; run.AdapterKind = nic.Kind; run.Gateway = nic.GatewayText;
            run.WifiUsed = nic.Wireless && !nic.Virtual; run.ManualAdapter = manual;
            run.GatewayChecks.Clear();
            run.GatewayChecks.Add(nic.GatewayInSubnet ? $"gateway {nic.GatewayText} nella sottorete della scheda ({nic.IpText})" : $"gateway {nic.GatewayText} FUORI dalla sottorete della scheda ({nic.IpText})");
            run.GatewayChecks.Add(nic.BestRoute ? "scheda della rotta predefinita verso Internet (tabella di routing)" : "la rotta predefinita verso Internet NON passa da questa scheda");
            if (arp != null) { var mac = ""; try { mac = arp(nic.Gateway) ?? ""; } catch { } run.GatewayChecks.Add(mac.Length > 0 ? $"MAC del gateway in tabella ARP: {mac}" : "gateway assente dalla tabella ARP"); }
            run.Suspects = NicSelect.Suspects(nic);
        }

        public static async Task<double> PingOnce(IPAddress ip, int timeoutMs, CancellationToken ct, int ttl = 128)
        {
            try
            {
                using var p = new Ping(); var sw = Stopwatch.StartNew();
                var r = await p.SendPingAsync(ip, TimeSpan.FromMilliseconds(timeoutMs), new byte[32], new PingOptions(ttl, true), ct).ConfigureAwait(false);
                sw.Stop();
                if (r.Status != IPStatus.Success) return -1;
                return Math.Min(sw.Elapsed.TotalMilliseconds, Math.Max(r.RoundtripTime, 0.05) + 2);
            }
            catch { return -1; }
        }

        /// <summary>
        /// alpha14.2: TCP connect (SYN → SYN/ACK) = tempo di rete verso il servizio. Socket creato PRIMA del cronometro, cronometro solo
        /// attorno alla connessione (prima includeva creazione del socket e attesa del thread), nessun TLS né HTTP: niente
        /// elaborazione del server nella misura. -1 se non risponde entro il tempo.
        /// </summary>
        public static async Task<double> TcpConnectMs(IPAddress ip, int port, int timeoutMs)
        {
            using var sock = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, LingerState = new LingerOption(true, 0) };
            using var to = new CancellationTokenSource(timeoutMs);
            var t0 = Stopwatch.GetTimestamp();
            await sock.ConnectAsync(new IPEndPoint(ip, port), to.Token).ConfigureAwait(false);
            var ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            try { sock.Shutdown(SocketShutdown.Both); } catch { }
            return ms;
        }

        /// <summary>Traceroute ICMP leggero: primo hop dopo il gateway che risponde all'eco (con nota se il primo non risponde).</summary>
        public static async Task<(IPAddress? hop, string note, List<string> trace)> FindIspHop(IPAddress gw, CancellationToken ct)
        {
            var trace = new List<string>(); var dst = IPAddress.Parse("8.8.8.8"); IPAddress? first = null;
            for (int ttl = 1; ttl <= 10 && !ct.IsCancellationRequested; ttl++)
            {
                IPAddress? addr = null;
                for (int k = 0; k < 2 && addr == null; k++)
                    try { using var p = new Ping(); var r = await p.SendPingAsync(dst, TimeSpan.FromMilliseconds(1200), new byte[32], new PingOptions(ttl, true), ct).ConfigureAwait(false); if (r.Status is IPStatus.TtlExpired or IPStatus.Success) addr = r.Address; } catch { }
                trace.Add($"hop {ttl}: {(addr?.ToString() ?? "*")}");
                if (addr == null || addr.Equals(gw)) continue;
                if (addr.Equals(dst)) break;
                first ??= addr;
                int ok = 0; for (int k = 0; k < 3; k++) if (await PingOnce(addr, 1000, ct) >= 0) ok++;
                if (ok > 0)
                    return (addr, addr.Equals(first) ? $"primo hop del gestore (hop {ttl})" : $"il primo hop del gestore ({first}) non risponde al ping: si usa il primo che risponde, {addr} (hop {ttl})", trace);
            }
            return (null, first == null ? "nessun hop del gestore trovato con il traceroute" : $"nessun hop del gestore risponde al ping (primo trovato: {first})", trace);
        }

        public static async Task<QualityRun> RunAsync(NetQualityOptions o, Action<QualityRun, double, string> progress, CancellationToken ct)
        {
            var run = new QualityRun { Started = DateTime.Now, PlannedS = o.PlannedS, Continuous = o.Continuous, Label = o.Label, Terminator = o.Terminator };
            var nics = o.Nics ?? NicSelect.Read();
            var nic = NicSelect.Pick(nics, o.Adapter, out var why);
            if (nic == null || nic.Gateway == 0) throw new InvalidOperationException("Nessuna scheda di rete valida: " + (nic == null ? why : $"la scheda «{nic.Name}» non ha un gateway predefinito."));
            var gw = IPAddress.Parse(nic.GatewayText);
            Prepare(run, nic, o.Adapter.Length > 0, o.ArpLookup);
            progress(NetQuality.Snapshot(run), 0, "Ricerca del primo hop del gestore (traceroute)…");
            var (hop, note, trace) = await FindIspHop(gw, ct).ConfigureAwait(false);
            run.Log.AddRange(trace); run.IspHop = hop?.ToString() ?? "—"; run.IspNote = note;
            run.Legs.Add(new QualityLeg { Key = "lan", Title = NetQuality.LanTitle(run.WifiUsed), Target = gw.ToString(), Kind = QualityLegKind.Lan });
            if (hop != null) run.Legs.Add(new QualityLeg { Key = "isp", Title = "Gateway → primo hop del gestore", Target = hop.ToString(), Kind = QualityLegKind.Isp, Note = note });
            foreach (var d in NetQuality.PublicDns) run.Legs.Add(new QualityLeg { Key = "dns-" + d.ip, Title = "Internet · " + d.title, Target = d.ip, Kind = QualityLegKind.Internet });
            var svcIp = new Dictionary<string, IPAddress>();
            foreach (var s in NetQuality.Services)
            {
                run.Legs.Add(new QualityLeg { Key = s.key, Title = s.title + " (TCP 443)", Target = s.host, Method = "TCP 443", Kind = QualityLegKind.Service, Note = s.source });
                try { var a = (await Dns.GetHostAddressesAsync(s.host, ct).ConfigureAwait(false)).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork); if (a != null) svcIp[s.key] = a; } catch { }
            }
            var sw = Stopwatch.StartNew(); var locks = new object();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            double planned = o.PlannedS;
            if (!o.Continuous) stop.CancelAfter(TimeSpan.FromSeconds(planned));
            var tk = stop.Token; var tasks = new List<Task>();
            void Add(QualityLeg l, double t, double ms) { lock (locks) l.Samples.Add(new QSample(t, ms)); }

            foreach (var leg in run.Legs.Where(l => l.Kind != QualityLegKind.Service))
            {
                var ip = IPAddress.Parse(leg.Target);
                tasks.Add(Task.Run(async () =>
                {
                    var inflight = new List<Task>();
                    while (!tk.IsCancellationRequested)
                    {
                        var t = sw.Elapsed.TotalSeconds;
                        inflight.Add(Task.Run(async () => { var ms = await PingOnce(ip, 1000, CancellationToken.None).ConfigureAwait(false); Add(leg, t, ms); }));
                        inflight.RemoveAll(x => x.IsCompleted);
                        try { await Task.Delay(Math.Clamp(o.IntervalMs, 100, 1000), tk).ConfigureAwait(false); } catch { break; }
                    }
                    await Task.WhenAll(inflight).ConfigureAwait(false);
                }));
            }
            foreach (var leg in run.Legs.Where(l => l.Kind == QualityLegKind.Service))
            {
                if (!svcIp.TryGetValue(leg.Key, out var ip)) { leg.Note = "nome non risolto: servizio non misurato. " + leg.Note; continue; }
                tasks.Add(Task.Run(async () =>
                {
                    while (!tk.IsCancellationRequested)
                    {
                        var t = sw.Elapsed.TotalSeconds; double ms;
                        try { ms = await TcpConnectMs(ip, 443, 2000).ConfigureAwait(false); }
                        catch { ms = -1; }
                        Add(leg, t, ms);
                        try { await Task.Delay(1000, tk).ConfigureAwait(false); } catch { break; }
                    }
                }));
            }
            tasks.Add(Task.Run(async () =>
            {
                int k = 0;
                while (!tk.IsCancellationRequested)
                {
                    foreach (var d in NetQuality.PublicDns)
                    {
                        var name = NetQuality.Services[k % NetQuality.Services.Length].host; var s1 = Stopwatch.StartNew(); double ms;
                        try { using var to = new CancellationTokenSource(3000); await DnsWire.QueryAsync(IPAddress.Parse(d.ip), name, 1, false, false, to.Token).ConfigureAwait(false); ms = s1.Elapsed.TotalMilliseconds; } catch { ms = -1; }
                        lock (locks) run.Dns.Add(new QualityDns { T = sw.Elapsed.TotalSeconds, Resolver = d.ip, Name = name, Ms = ms });
                    }
                    k++;
                    try { await Task.Delay(15000, tk).ConfigureAwait(false); } catch { break; }
                }
            }));
            if (o.WifiRead != null && run.WifiUsed)
                tasks.Add(Task.Run(async () =>
                {
                    while (!tk.IsCancellationRequested)
                    {
                        try { var w = o.WifiRead(); if (w != null) { w.T = sw.Elapsed.TotalSeconds; lock (locks) run.Wifi.Add(w); } } catch { }
                        try { await Task.Delay(2000, tk).ConfigureAwait(false); } catch { break; }
                    }
                }));
            // fasi attive: bufferbloat (carico download e upload, 20 s ciascuno) e chiamate simulate
            tasks.Add(Task.Run(async () =>
            {
                double at = o.Continuous ? 60 : Math.Max(30, planned * 0.4);
                try { await Task.Delay(TimeSpan.FromSeconds(at), tk).ConfigureAwait(false); } catch { return; }
                if (o.Bufferbloat)
                {
                    foreach (var dir in new[] { "down", "up" })
                    {
                        if (tk.IsCancellationRequested) return;
                        var ph = new QualityPhase { Key = dir, From = sw.Elapsed.TotalSeconds };
                        try { await Load(o, dir == "down", 20, run, tk).ConfigureAwait(false); } catch (Exception ex) { lock (locks) run.Log.Add("Carico " + dir + " non riuscito: " + ex.Message); }
                        ph.To = sw.Elapsed.TotalSeconds; lock (locks) run.Phases.Add(ph);
                        try { await Task.Delay(3000, tk).ConfigureAwait(false); } catch { return; }
                    }
                }
                if (o.Call && o.Terminator.Trim().Length > 0)
                    foreach (var (key, name, pps, bytes) in new[] { ("call-voice", "voce", 50, 160), ("call-video", "video", 125, 1200) })
                    {
                        if (tk.IsCancellationRequested) return;
                        var ph = new QualityPhase { Key = key, From = sw.Elapsed.TotalSeconds };
                        var call = new QualityCall { Profile = name, Pps = pps, Bytes = bytes, Mbps = pps * bytes * 8 / 1e6 };
                        try
                        {
                            var req = new Iperf3Request { Udp = true, Seconds = 15, Streams = 1, BitrateBps = pps * bytes * 8, Length = bytes };
                            var res = await Iperf3Client.RunAsync(o.Terminator.Trim(), o.TerminatorPort, req, _ => { }, null, tk).ConfigureAwait(false);
                            var d = res.Up; if (d != null) { call.JitterMs = d.JitterMs; call.LossPct = d.LostPercent; }
                            else call.Error = "nessun risultato dal server di test";
                        }
                        catch (Exception ex) when (!tk.IsCancellationRequested) { call.Error = "Server di test non raggiungibile (" + ex.Message + ")"; }
                        ph.To = sw.Elapsed.TotalSeconds;
                        lock (locks)
                        {
                            var lan = run.Leg(QualityLegKind.Lan); var v = lan?.Samples.Where(x => !x.Lost && x.T >= ph.From && x.T <= ph.To).Select(x => x.Ms).ToList();
                            call.RttMs = v != null && v.Count > 0 ? v.Average() : -1;
                            run.Calls.Add(call); run.Phases.Add(ph);
                        }
                    }
            }));
            // avanzamento
            while (!tk.IsCancellationRequested)
            {
                var el = sw.Elapsed.TotalSeconds; run.DurationS = el;
                QualityRun snap; lock (locks) snap = NetQuality.Snapshot(run);
                progress(snap, o.Continuous ? -1 : Math.Min(100, 100 * el / planned), PhaseText(snap, el));
                try { await Task.Delay(1000, tk).ConfigureAwait(false); } catch { break; }
            }
            try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
            run.DurationS = sw.Elapsed.TotalSeconds; run.Interrupted = ct.IsCancellationRequested && !o.Continuous;
            lock (locks) foreach (var l in run.Legs) l.Samples.Sort((a, b) => a.T.CompareTo(b.T));
            return run;
        }

        private static string PhaseText(QualityRun r, double el)
        {
            return "Misura in corso · " + Report_Clock(el) + (r.PlannedS > 0 ? " di " + Report_Clock(r.PlannedS) : " (continuo, Ferma per terminare)");
        }
        private static string Report_Clock(double s) => s >= 3600 ? $"{(int)(s / 3600)}:{(int)(s % 3600 / 60):00}:{(int)(s % 60):00}" : $"{(int)(s / 60):00}:{(int)(s % 60):00}";

        /// <summary>Carico per il bufferbloat: iperf3 TCP verso il server di test oppure download/upload HTTP da speed.cloudflare.com.</summary>
        private static async Task Load(NetQualityOptions o, bool down, int seconds, QualityRun run, CancellationToken ct)
        {
            if (o.BloatViaTerminator && o.Terminator.Trim().Length > 0)
            {
                await Iperf3Client.RunAsync(o.Terminator.Trim(), o.TerminatorPort, new Iperf3Request { Seconds = seconds, Streams = 4, Reverse = down }, _ => { }, null, ct).ConfigureAwait(false);
                return;
            }
            using var http = InternetSpeed.NewClient();
            using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct); lim.CancelAfter(TimeSpan.FromSeconds(seconds));
            var buf = new byte[1 << 16];
            var work = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
            {
                while (!lim.IsCancellationRequested)
                    try
                    {
                        if (down)
                        {
                            using var resp = await http.GetAsync("https://speed.cloudflare.com/__down?bytes=50000000", HttpCompletionOption.ResponseHeadersRead, lim.Token).ConfigureAwait(false);
                            using var st = await resp.Content.ReadAsStreamAsync(lim.Token).ConfigureAwait(false);
                            var b = new byte[1 << 16]; while (await st.ReadAsync(b, lim.Token).ConfigureAwait(false) > 0) { }
                        }
                        else
                        {
                            using var content = new ByteArrayContent(new byte[8_000_000]);
                            using var resp = await http.PostAsync("https://speed.cloudflare.com/__up", content, lim.Token).ConfigureAwait(false);
                        }
                    }
                    catch when (lim.IsCancellationRequested) { break; }
                    catch { await Task.Delay(500, CancellationToken.None).ConfigureAwait(false); }
            })).ToArray();
            await Task.WhenAll(work).ConfigureAwait(false);
        }
    }
}
