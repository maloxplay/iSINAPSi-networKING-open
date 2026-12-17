// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    /// <summary>16.15 · Un apparato trovato dal motore di scoperta comune (scanner generale e TVCC).</summary>
    public sealed class DiscoveredHost
    {
        public uint Ip;
        public string IpText => Ipv4Subnet.ToIp(Ip);
        public string Mac = "";
        public string Vendor = "";
        public string Name = "";
        public bool PingOk;
        public readonly List<int> OpenPorts = new List<int>();
        public readonly List<string> Methods = new List<string>();   // ARP, ping, porta, UDP, mDNS, SSDP, NetBIOS, LLMNR, WS-Discovery
        public string MethodsText => string.Join(", ", Methods);
        public bool Alive => Methods.Count > 0;
        public void Add(string m) { lock (Methods) if (!Methods.Contains(m)) Methods.Add(m); }
    }

    /// <summary>16.16 · Avanzamento della scoperta: percentuale reale 0-100, fase leggibile, apparati trovati finora.</summary>
    public readonly record struct DiscoveryProgress(double Percent, string Phase, int Found);

    /// <summary>
    /// 16.15 · Scoperta completa degli apparati, condivisa tra lo scanner di rete e TVCC.
    /// Nella subnet locale l'ARP è il metodo principale: richiesta ARP attiva per ogni indirizzo (Windows: SendARP di iphlpapi) in parallelo
    /// con un limite, poi unione della tabella dei vicini del sistema (Windows GetIpNetTable2). Un apparato che risponde all'ARP è vivo
    /// anche se ignora il ping e ha tutte le porte chiuse. In più: ping ICMP, connessione TCP sulle porte comuni, sonda UDP,
    /// ascolto passivo di mDNS, SSDP, NetBIOS, LLMNR e WS-Discovery, e una seconda passata ARP per gli apparati Wi-Fi lenti o in risparmio energetico.
    /// </summary>
    public sealed class HostDiscovery
    {
        public static readonly int[] CommonPorts = { 22, 53, 80, 443, 445, 554, 8000, 8080, 8443, 9010, 1883, 5000, 62078, 7000 };
        public const string RoutedWarning = "La rete scelta non è collegata direttamente a questo PC (rete instradata o VPN): l'ARP non attraversa i router, quindi gli apparati che non rispondono al ping né alle porte potrebbero mancare.";

        public bool ArpAvailable = true;
        public Func<uint, string> ArpResolve = _ => "";
        public Func<IReadOnlyDictionary<uint, string>?> ArpTable = () => null;
        public Func<string, string>? OuiOf;
        /// <summary>Indirizzi sondati insieme (ping, porte, UDP). 16.16: 32 (prima 48 condivisi anche con l'ARP).</summary>
        public int Parallel = 32;
        /// <summary>16.16 · Richieste ARP bloccanti (SendARP) insieme, su thread DEDICATI: mai sui thread del pool.</summary>
        public int ArpParallel = 16;
        /// <summary>Attesa massima di una richiesta ARP (SendARP su un indirizzo muto dura ~3 s).</summary>
        public int ArpTimeoutMs = 3500;
        public int TcpTimeoutMs = 700;
        public int PingTimeoutMs = 800;
        public int UdpTimeoutMs = 600;
        /// <summary>16.16 · Sorvegliante: durata massima dell'intera scoperta. Allo scadere si chiude con i risultati raccolti (mai blocchi infiniti).</summary>
        public int MaxDurationMs = 120_000;
        public bool TcpProbe = true, UdpProbe = true, Passive = true, Ping = true;
        /// <summary>Sonde sostituibili nei test.</summary>
        public Func<uint, CancellationToken, Task<bool>>? PingFunc;
        public Func<uint, int, CancellationToken, Task<bool>>? TcpFunc;
        public Func<uint, CancellationToken, Task<bool>>? UdpFunc;
        /// <summary>16.16 · Avanzamento (percentuale reale, fase, apparati trovati), al massimo ogni ProgressIntervalMs. Chiamato da thread di lavoro.</summary>
        public Action<DiscoveryProgress>? OnProgress;
        public int ProgressIntervalMs = 250;
        /// <summary>true se l'ultima scoperta è stata chiusa dal sorvegliante.</summary>
        public bool TimedOut { get; private set; }

        static uint U(IPAddress a) { var b = a.GetAddressBytes(); return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3]; }

        public async Task<(List<DiscoveredHost> hosts, bool arpUsed, string warning)> RunAsync(IList<uint> targets, IReadOnlyList<Ipv4Subnet> locals, IProgress<string>? progress, CancellationToken userCt)
        {
            TimedOut = false;
            using var watchdog = CancellationTokenSource.CreateLinkedTokenSource(userCt);
            watchdog.CancelAfter(Math.Max(1000, MaxDurationMs));
            var ct = watchdog.Token;
            var map = new ConcurrentDictionary<uint, DiscoveredHost>();
            var set = new HashSet<uint>(targets);
            DiscoveredHost H(uint ip) => map.GetOrAdd(ip, i => new DiscoveredHost { Ip = i });
            bool IsLocal(uint ip) => locals.Any(sn => (ip & sn.Mask) == sn.Network);
            var all = targets.Distinct().ToList();
            var localTargets = all.Where(IsLocal).ToList();
            bool arpUsed = localTargets.Count > 0 && ArpAvailable;
            string warning = all.Any(ip => !IsLocal(ip)) ? RoutedWarning : "";

            // avanzamento: passata 1 (ARP + sonde) 0-75 %, passata 2 ARP 75-97 %, chiusura 100 %
            int arp1Done = 0, probeDone = 0, arp2Done = 0, arp2Total = 0; int stage = 1;
            int units1 = (arpUsed ? localTargets.Count : 0) + all.Count;
            var clock = System.Diagnostics.Stopwatch.StartNew(); long last = -ProgressIntervalMs;
            void Report(bool force = false)
            {
                if (OnProgress == null && progress == null) return;
                long now = clock.ElapsedMilliseconds, l = Interlocked.Read(ref last);
                if (!force && now - l < ProgressIntervalMs) return;
                if (!force && Interlocked.CompareExchange(ref last, now, l) != l) return;
                if (force) Interlocked.Exchange(ref last, now);
                double pct; string phase;
                if (Volatile.Read(ref stage) == 1)
                {
                    pct = 75.0 * (Volatile.Read(ref arp1Done) + Volatile.Read(ref probeDone)) / Math.Max(1, units1);
                    phase = arpUsed ? $"Scansione ARP (1/2) e verifica porte e servizi… {Volatile.Read(ref probeDone)}/{all.Count}" : $"Verifica porte e servizi… {Volatile.Read(ref probeDone)}/{all.Count}";
                }
                else if (Volatile.Read(ref stage) == 2)
                {
                    pct = 75 + 22.0 * Volatile.Read(ref arp2Done) / Math.Max(1, Volatile.Read(ref arp2Total));
                    phase = $"Scansione ARP (2/2) per gli apparati lenti… {Volatile.Read(ref arp2Done)}/{Volatile.Read(ref arp2Total)}";
                }
                else { pct = 100; phase = "Scoperta completata"; }
                int found = map.Values.Count(h => h.Alive);
                try { OnProgress?.Invoke(new DiscoveryProgress(Math.Clamp(pct, 0, 100), phase, found)); } catch { }
                try { progress?.Report(phase); } catch { }
            }

            var passive = Passive ? PassiveListenAsync(set, H, ct) : Task.CompletedTask;
            Report(true);

            // 1) ARP attivo per ogni indirizzo locale: SendARP è BLOCCANTE, quindi thread dedicati e limitati (16.16: prima fino a 48 thread del pool bloccati)
            var arpGate = new SemaphoreSlim(Math.Max(1, ArpParallel));
            async Task ArpPass(IEnumerable<uint> ips, Action tick)
            {
                await Task.WhenAll(ips.Select(async ip =>
                {
                    try
                    {
                        var mac = await ProbeUtil.RunBlockingAsync(() => ArpResolve(ip) ?? "", "", arpGate, ArpTimeoutMs, ct).ConfigureAwait(false);
                        if (mac.Length > 0) { var h = H(ip); h.Mac = mac; h.Add("ARP"); }
                    }
                    catch (OperationCanceledException) { }
                    finally { tick(); Report(); }
                })).ConfigureAwait(false);
            }
            async Task TableMerge()
            {
                var t = await ProbeUtil.RunBlockingAsync(() => { try { return ArpTable(); } catch { return null; } }, null, new SemaphoreSlim(1), 3000, CancellationToken.None).ConfigureAwait(false);
                if (t == null) return;
                foreach (var (ip, mac) in t) if (set.Contains(ip) && IsLocal(ip) && mac.Length > 0) { var h = H(ip); if (h.Mac.Length == 0) h.Mac = mac; h.Add("ARP"); }
            }

            var jobs = new List<Task>();
            if (arpUsed) jobs.Add(ArpPass(localTargets, () => Interlocked.Increment(ref arp1Done)));
            // 2) ping, porte e UDP per tutti gli indirizzi (asincroni, con timeout tramite token)
            var sem = new SemaphoreSlim(Math.Max(1, Parallel));
            jobs.Add(Task.WhenAll(all.Select(async ip =>
            {
                try
                {
                    await sem.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        if (Ping && await DoPing(ip, ct).ConfigureAwait(false)) { var h = H(ip); h.PingOk = true; h.Add("ping"); }
                        if (TcpProbe && !ct.IsCancellationRequested)
                        {
                            var ports = await Task.WhenAll(CommonPorts.Select(async p => (p, ok: await DoTcp(ip, p, ct).ConfigureAwait(false)))).ConfigureAwait(false);
                            foreach (var (p, ok) in ports) if (ok) { var h = H(ip); lock (h.OpenPorts) if (!h.OpenPorts.Contains(p)) h.OpenPorts.Add(p); h.Add("porta"); }
                        }
                        if (UdpProbe && !ct.IsCancellationRequested && await DoUdp(ip, ct).ConfigureAwait(false)) H(ip).Add("UDP");
                    }
                    finally { sem.Release(); }
                }
                catch (OperationCanceledException) { }
                finally { Interlocked.Increment(ref probeDone); Report(); }
            })));
            try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch (OperationCanceledException) { }
            if (arpUsed) await TableMerge().ConfigureAwait(false);

            // 3) seconda passata ARP per gli indirizzi locali ancora silenziosi (Wi-Fi lenti, IoT in risparmio energetico)
            if (arpUsed && !ct.IsCancellationRequested)
            {
                var silent = localTargets.Where(ip => !map.TryGetValue(ip, out var h) || !h.Alive).ToList();
                Volatile.Write(ref arp2Total, silent.Count); Volatile.Write(ref stage, 2); Report(true);
                try { await Task.Delay(300, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
                if (silent.Count > 0 && !ct.IsCancellationRequested) { try { await ArpPass(silent, () => Interlocked.Increment(ref arp2Done)).ConfigureAwait(false); } catch (OperationCanceledException) { } }
                await TableMerge().ConfigureAwait(false);
            }
            try { await passive.ConfigureAwait(false); } catch { }
            TimedOut = watchdog.IsCancellationRequested && !userCt.IsCancellationRequested;

            var list = map.Values.Where(h => h.Alive).OrderBy(h => h.Ip).ToList();
            foreach (var h in list)
            {
                if (h.Mac.Length > 0 && OuiOf != null) { try { h.Vendor = OuiOf(h.Mac); } catch { } }
                lock (h.OpenPorts) h.OpenPorts.Sort();
            }
            Volatile.Write(ref stage, 3); Report(true);
            return (list, arpUsed, warning);
        }

        async Task<bool> DoPing(uint ip, CancellationToken ct)
        {
            if (PingFunc != null) { try { return await PingFunc(ip, ct).ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch { return false; } }
            try { using var p = new Ping(); var r = await p.SendPingAsync(Ipv4Subnet.ToIPAddress(ip), TimeSpan.FromMilliseconds(PingTimeoutMs), null, null, ct).ConfigureAwait(false); return r.Status == IPStatus.Success; }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return false; }
        }

        async Task<bool> DoTcp(uint ip, int port, CancellationToken ct)
        {
            if (TcpFunc != null) { try { return await TcpFunc(ip, port, ct).ConfigureAwait(false); } catch { return false; } }
            // 16.16: timeout tramite token; anche il RST (porta chiusa) indica un apparato vivo
            return await ProbeUtil.TcpAsync(Ipv4Subnet.ToIPAddress(ip), port, TcpTimeoutMs, ct).ConfigureAwait(false) != TcpProbeResult.NoAnswer;
        }

        async Task<bool> DoUdp(uint ip, CancellationToken ct)
        {
            if (UdpFunc != null) { try { return await UdpFunc(ip, ct).ConfigureAwait(false); } catch { return false; } }
            return await UdpAlive(ip, UdpTimeoutMs, ct).ConfigureAwait(false);
        }

        /// <summary>Sonda UDP: richiesta di stato NetBIOS (porta 137). Una risposta, anche negativa, indica un apparato vivo.</summary>
        static async Task<bool> UdpAlive(uint ip, int timeoutMs, CancellationToken ct)
        {
            try
            {
                using var u = new UdpClient(AddressFamily.InterNetwork);
                u.Connect(Ipv4Subnet.ToIPAddress(ip), 137);
                var q = NetBiosQuery();
                await u.SendAsync(q, ct).ConfigureAwait(false);
                return await ProbeUtil.ReceiveAsync(u, timeoutMs, ct).ConfigureAwait(false) != null; // 16.16: ricezione sempre attesa (prima WhenAny + Dispose: task non osservati)
            }
            catch { return false; }
        }

        internal static byte[] NetBiosQuery()
        {
            var b = new List<byte> { 0x4E, 0x4B, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0x20 };
            b.AddRange(Encoding.ASCII.GetBytes("CKAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"));
            b.AddRange(new byte[] { 0, 0, 0x21, 0, 1 });
            return b.ToArray();
        }

        /// <summary>Ascolto passivo durante la scansione: mDNS 5353, SSDP 1900, LLMNR 5355, WS-Discovery 3702. Segna gli apparati che parlano.</summary>
        async Task PassiveListenAsync(HashSet<uint> targets, Func<uint, DiscoveredHost> h, CancellationToken ct)
        {
            var listeners = new List<Task>
            {
                ListenMulticast(IPAddress.Parse("224.0.0.251"), 5353, "mDNS", targets, h, ct),
                ListenMulticast(IPAddress.Parse("239.255.255.250"), 1900, "SSDP", targets, h, ct),
                ListenMulticast(IPAddress.Parse("224.0.0.252"), 5355, "LLMNR", targets, h, ct),
                ListenMulticast(IPAddress.Parse("239.255.255.250"), 3702, "WS-Discovery", targets, h, ct),
                ListenAny(137, "NetBIOS", targets, h, ct),
            };
            try { await Task.WhenAll(listeners).ConfigureAwait(false); } catch { }
        }

        const int ListenMs = 3500;

        static async Task ListenMulticast(IPAddress group, int port, string method, HashSet<uint> targets, Func<uint, DiscoveredHost> h, CancellationToken ct)
        {
            UdpClient? u = null;
            try
            {
                u = new UdpClient(AddressFamily.InterNetwork);
                u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(IPAddress.Any, port));
                u.JoinMulticastGroup(group);
                await Receive(u, method, targets, h, ct).ConfigureAwait(false);
            }
            catch { }
            finally { u?.Dispose(); }
        }

        static async Task ListenAny(int port, string method, HashSet<uint> targets, Func<uint, DiscoveredHost> h, CancellationToken ct)
        {
            UdpClient? u = null;
            try
            {
                u = new UdpClient(AddressFamily.InterNetwork);
                u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.Client.Bind(new IPEndPoint(IPAddress.Any, port));
                await Receive(u, method, targets, h, ct).ConfigureAwait(false);
            }
            catch { }
            finally { u?.Dispose(); }
        }

        static async Task Receive(UdpClient u, string method, HashSet<uint> targets, Func<uint, DiscoveredHost> h, CancellationToken ct)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ListenMs);
            while (DateTime.UtcNow < end && !ct.IsCancellationRequested)
            {
                var left = (int)Math.Ceiling((end - DateTime.UtcNow).TotalMilliseconds);
                var got = await ProbeUtil.ReceiveAsync(u, left, ct).ConfigureAwait(false); // 16.16: timeout tramite token, mai ReceiveAsync abbandonati
                if (got == null) break;
                var res = got.Value;
                if (res.RemoteEndPoint.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var ip = U(res.RemoteEndPoint.Address);
                if (!targets.Contains(ip)) continue;
                var host = h(ip);
                host.Add(method);
                if (host.Name.Length == 0 && (method == "mDNS" || method == "LLMNR" || method == "NetBIOS"))
                {
                    var n = FirstName(res.Buffer, method);
                    if (n.Length > 0) host.Name = n;
                }
            }
        }

        /// <summary>Primo nome leggibile nel pacchetto (etichette DNS per mDNS/LLMNR; nome NetBIOS codificato).</summary>
        internal static string FirstName(byte[] b, string method)
        {
            try
            {
                if (method == "NetBIOS")
                {
                    if (b.Length < 45) return "";
                    var sb = new StringBuilder();
                    for (int i = 0; i < 15; i++) sb.Append((char)(((b[13 + i * 2] - 'A') << 4) | (b[14 + i * 2] - 'A')));
                    return sb.ToString().Trim();
                }
                int p = 12; var parts = new List<string>();
                while (p < b.Length && b[p] != 0 && parts.Count < 6)
                {
                    int len = b[p++];
                    if ((len & 0xC0) != 0 || p + len > b.Length) break;
                    parts.Add(Encoding.UTF8.GetString(b, p, len)); p += len;
                }
                var n = string.Join(".", parts.Where(x => x.Length > 0 && !x.StartsWith("_", StringComparison.Ordinal)));
                return n.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? n.Substring(0, n.Length - 6) : n;
            }
            catch { return ""; }
        }
    }
}
