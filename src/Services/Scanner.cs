// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking
{
    internal sealed class ScanProgress
    {
        public string Phase = "";
        public int Done, Total, Found;
        /// <summary>Fase 1: indirizzi controllati su indirizzi totali. Fase 2: host arricchiti su host da arricchire.</summary>
        public int Discovered, Targets, Enriched, ToEnrich;
        /// <summary>16.16 · Fase «scoperta» (motore comune ARP/porte/UDP): percentuale reale della fase e testo leggibile.</summary>
        public double Percent = -1;
        public string Detail = "";
    }

    /// <summary>
    /// Scansioni senza driver né pacchetti raw, solo API documentate di .NET:
    /// ICMP con System.Net.NetworkInformation.Ping; ARP tramite IArpResolver (Windows: SendARP di iphlpapi) solo per le subnet locali;
    /// porte con connessione TCP completa (TcpClient); DNS inverso; NetBIOS Node Status (UDP 137), SNMP v2c GET (UDP 161, solo se l'utente
    /// fornisce una community), mDNS (224.0.0.251:5353) e SSDP (239.255.255.250:1900) con UdpClient; certificati TLS con SslStream.
    /// Tutto in sola lettura: nessun tentativo di accesso, nessuna credenziale predefinita.
    /// Il ritmo complessivo (pacchetti/connessioni al secondo) è limitato da <see cref="RateLimiter"/> per non saturare le reti dei clienti.
    /// </summary>
    internal sealed class Scanner
    {
        public ScanProfile Profile { get; }
        public List<int> Ports { get; }
        public bool ScanDeadHosts { get; set; }
        /// <summary>Community SNMP (solo in memoria). Vuota = SNMP non interrogato.</summary>
        public string SnmpCommunity { get; set; } = "";
        private readonly OuiDb _oui;
        private readonly RateLimiter _rate;
        public long Probes => _rate.Count;

        public Scanner(OuiDb oui, ScanProfile profile, List<int>? ports = null)
        {
            _oui = oui; Profile = profile;
            Ports = ports ?? (profile.Ports.Trim().Length > 0 ? IpRange.ExpandPorts(profile.Ports) : new List<int>());
            _rate = new RateLimiter(profile.RatePerSecond);
        }

        /// <summary>Porte di controllo per gli host che non rispondono al ping fuori dalla subnet locale (o senza tabella ARP).</summary>
        internal static readonly int[] TcpPingPorts = { 80, 443, 445, 22, 3389 };
        /// <summary>Intervallo minimo tra due avanzamenti inviati all'interfaccia (l'ultimo è sempre inviato).</summary>
        internal const int ProgressIntervalMs = 100;

        /// <summary>
        /// Due fasi in pipeline, come gli scanner veloci:
        /// 1) rilevamento su tutti gli indirizzi (Profile.Parallel in parallelo): ping con timeout breve; nelle subnet locali la tabella ARP
        ///    del sistema, letta in blocco (gli host che filtrano l'ICMP rispondono comunque all'ARP); fuori subnet, o senza tabella ARP,
        ///    controllo TCP su 80/443/445/22/3389. Ogni host trovato è segnalato SUBITO (istantanea parziale).
        /// 2) arricchimento solo degli host vivi, avviato appena trovati: DNS inverso, NetBIOS, porte e SNMP in parallelo tra loro;
        ///    a fine host una seconda segnalazione con i dati completi (l'interfaccia sostituisce la riga).
        /// Avanzamento: Done/Total = (indirizzi rilevati + host arricchiti) / (indirizzi + host da arricchire), al massimo ogni 100 ms.
        /// </summary>
        public async Task RunAsync(IList<uint> targets, IProgress<HostResult> onHost, IProgress<ScanProgress> onProgress, CancellationToken ct)
        {
            var locals = NetInfo.LocalSubnets().Select(x => x.subnet).ToList();
            var targetSet = new HashSet<uint>(targets);
            var mdns = new ConcurrentDictionary<uint, MdnsInfo>();
            var ssdp = new ConcurrentDictionary<uint, Dictionary<string, string>>();
            Task multicast = Task.CompletedTask;
            if ((Profile.Deep || Profile.MulticastNames) && (Profile.Mdns || Profile.Ssdp))
                multicast = Task.Run(() => MulticastDiscoveryAsync(targetSet, mdns, ssdp, ct), ct);

            var arp = new ArpCache(ArpResolver);
            bool arpOk = locals.Count > 0 && targets.Any(ip => locals.Any(sn => (ip & sn.Mask) == sn.Network)) && await arp.ProbeAsync().ConfigureAwait(false);
            bool snmp = Profile.Deep && Profile.Snmp && SnmpCommunity.Length > 0;
            bool enrich = Profile.Dns || Profile.NetBios || Ports.Count > 0 || snmp;

            var sem1 = new SemaphoreSlim(Math.Max(1, Profile.Parallel));
            var sem2 = new SemaphoreSlim(Math.Max(1, Profile.Parallel));
            int done1 = 0, done2 = 0, queued2 = 0, found = 0;
            var results = new ConcurrentDictionary<uint, HostResult>();
            var enrichTasks = new ConcurrentQueue<Task>();
            var silentLocal = new ConcurrentQueue<HostResult>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long lastProgress = -ProgressIntervalMs;

            void Progress(bool force)
            {
                long now = clock.ElapsedMilliseconds, last = Interlocked.Read(ref lastProgress);
                if (!force && now - last < ProgressIntervalMs) return;
                if (!force && Interlocked.CompareExchange(ref lastProgress, now, last) != last) return;
                if (force) Interlocked.Exchange(ref lastProgress, now);
                int d1 = Volatile.Read(ref done1), d2 = Volatile.Read(ref done2), q2 = Volatile.Read(ref queued2);
                onProgress.Report(new ScanProgress
                {
                    Phase = d1 < targets.Count ? "host" : "dettagli", Done = d1 + d2, Total = targets.Count + q2, Found = Volatile.Read(ref found),
                    Discovered = d1, Targets = targets.Count, Enriched = d2, ToEnrich = q2,
                });
            }

            async Task EnrichAsync(HostResult r, bool reportOnlyIfOpen)
            {
                try
                {
                    await sem2.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        var nameTask = Profile.Dns ? ReverseDnsAsync(r.Ip, Profile.DnsTimeoutMs) : Task.FromResult("");
                        var work = new List<Task>(3);
                        if (Profile.NetBios) work.Add(NetBiosAsync(r, ct));
                        if (Ports.Count > 0) work.Add(ScanPortsAsync(r, ct));
                        if (snmp) work.Add(SnmpAsync(r, ct));
                        await Task.WhenAll(work).ConfigureAwait(false);
                        r.Name = await nameTask.ConfigureAwait(false);
                        if (r.Mac.Length > 0 && r.Vendor.Length == 0) r.Vendor = _oui.Lookup(r.Mac); // NetBIOS può dare il MAC fuori subnet
                        if (reportOnlyIfOpen) { if (r.Open.Count > 0 && results.TryAdd(r.Ip, r)) { Interlocked.Increment(ref found); onHost.Report(r); } }
                        else onHost.Report(r);
                    }
                    finally { sem2.Release(); }
                }
                catch (OperationCanceledException) { }
                finally { Interlocked.Increment(ref done2); Progress(false); }
            }

            void Found(HostResult r)
            {
                if (!results.TryAdd(r.Ip, r)) return;
                if (r.Mac.Length > 0) r.Vendor = _oui.Lookup(r.Mac);
                Interlocked.Increment(ref found);
                if (!enrich) { onHost.Report(r); return; }
                onHost.Report(r.Snapshot());
                Interlocked.Increment(ref queued2);
                enrichTasks.Enqueue(EnrichAsync(r, false));
            }

            void Dead(HostResult r)
            {
                if (!ScanDeadHosts || !enrich) return;
                Interlocked.Increment(ref queued2);
                enrichTasks.Enqueue(EnrichAsync(r, true));
            }

            var discovery = targets.Select(async ip =>
            {
                try
                {
                    await sem1.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        var r = new HostResult { Ip = ip };
                        bool local = locals.Any(sn => (ip & sn.Mask) == sn.Network);
                        await PingAsync(r, ct).ConfigureAwait(false);
                        if (local && arpOk)
                        {
                            // dopo il ping il sistema ha già fatto la richiesta ARP: basta leggere la tabella (condivisa, al massimo ogni 100 ms)
                            r.Mac = await arp.LookupAsync(ip, ct).ConfigureAwait(false);
                            if (r.Alive) Found(r); else silentLocal.Enqueue(r);
                        }
                        else if (r.PingOk) Found(r);
                        else
                        {
                            await TcpPingAsync(r, ct).ConfigureAwait(false);
                            if (r.Alive) Found(r); else Dead(r);
                        }
                    }
                    finally { sem1.Release(); }
                }
                catch (OperationCanceledException) { }
                finally { Interlocked.Increment(ref done1); Progress(false); }
            }).ToList();
            try { await Task.WhenAll(discovery).ConfigureAwait(false); } catch (OperationCanceledException) { }

            // Ultima lettura della tabella ARP per gli host locali silenziosi (risposte ARP arrivate dopo la loro lettura).
            if (arpOk && !ct.IsCancellationRequested && !silentLocal.IsEmpty)
            {
                await arp.RefreshAsync().ConfigureAwait(false);
                foreach (var r in silentLocal)
                {
                    r.Mac = arp.Peek(r.Ip);
                    if (r.Alive) Found(r); else Dead(r);
                }
            }
            // 16.15 · scoperta completa con il motore comune: ARP attivo (SendARP) su ogni indirizzo locale con seconda passata,
            // porte comuni (anche 554, 8000, 9010...), sonda UDP e ascolto passivo. Aggiunge gli apparati sfuggiti alle fasi precedenti.
            if (!ct.IsCancellationRequested)
            {
                try
                {
                    var hd = new Net.HostDiscovery { OuiOf = m => _oui.Lookup(m), Ping = false };
                    hd.ArpAvailable = ArpResolver.IsAvailable; hd.ArpResolve = ArpResolver.Resolve; hd.ArpTable = ArpResolver.ReadTable;
                    // 16.16: avanzamento anche in questa fase (prima la barra restava ferma e sembrava bloccata)
                    hd.OnProgress = p => onProgress.Report(new ScanProgress { Phase = "scoperta", Percent = p.Percent, Detail = p.Phase, Found = Math.Max(Volatile.Read(ref found), p.Found), Discovered = targets.Count, Targets = targets.Count, Enriched = Volatile.Read(ref done2), ToEnrich = Volatile.Read(ref queued2) });
                    var (extra, _, warn) = await hd.RunAsync(targets, locals, null, ct).ConfigureAwait(false);
                    DiscoveryWarning = warn;
                    foreach (var x in extra)
                    {
                        if (results.TryGetValue(x.Ip, out var known)) { foreach (var m in x.Methods) if (!known.FoundBy.Contains(m)) known.FoundBy.Add(m); if (known.Mac.Length == 0 && x.Mac.Length > 0) known.Mac = x.Mac; if (known.Name.Length == 0 && x.Name.Length > 0) known.MdnsName = x.Name; continue; }
                        var r = new HostResult { Ip = x.Ip, Mac = x.Mac, TcpAlive = !x.Methods.Contains("ARP"), Multicast = x.Methods.All(m => m is "mDNS" or "SSDP" or "LLMNR" or "WS-Discovery" or "NetBIOS") };
                        r.FoundBy.AddRange(x.Methods);
                        if (x.Name.Length > 0) r.MdnsName = x.Name;
                        Found(r);
                    }
                    foreach (var r in results.Values)
                    {
                        if (r.Mac.Length > 0 && !r.FoundBy.Contains("ARP") && locals.Any(sn => (r.Ip & sn.Mask) == sn.Network)) r.FoundBy.Insert(0, "ARP");
                        if (r.PingOk && !r.FoundBy.Contains("ping")) r.FoundBy.Add("ping");
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { FileLog.Write("scoperta completa: " + ex.Message); }
            }
            Progress(true);
            try { await Task.WhenAll(enrichTasks.ToArray()).ConfigureAwait(false); } catch (OperationCanceledException) { }
            Progress(true);
            if (!multicast.IsCompleted) onProgress.Report(new ScanProgress { Phase = "mDNS/SSDP", Done = targets.Count + queued2, Total = targets.Count + queued2, Found = found, Discovered = targets.Count, Targets = targets.Count, Enriched = done2, ToEnrich = queued2 });
            try { await multicast.ConfigureAwait(false); } catch (OperationCanceledException) { } catch (Exception ex) { FileLog.Write("mDNS/SSDP: " + ex.Message); }

            // Unione dei dati multicast: arricchisce gli host trovati e aggiunge quelli che rispondono solo a mDNS/SSDP (ping filtrato).
            foreach (var ip in mdns.Keys.Union(ssdp.Keys).Where(targetSet.Contains))
            {
                bool added = false;
                if (!results.TryGetValue(ip, out var r)) { r = new HostResult { Ip = ip, Multicast = true }; results[ip] = r; added = true; }
                if (mdns.TryGetValue(ip, out var m))
                {
                    if (r.MdnsName.Length == 0) r.MdnsName = m.Host;
                    lock (r.MdnsServices) foreach (var s in m.Services) if (!r.MdnsServices.Contains(s)) r.MdnsServices.Add(s);
                }
                if (ssdp.TryGetValue(ip, out var h))
                {
                    h.TryGetValue("SERVER", out var srv); r.SsdpServer = srv ?? "";
                    h.TryGetValue("friendlyName", out var fn); r.SsdpFriendly = fn ?? "";
                    h.TryGetValue("manufacturer", out var mf); r.SsdpManufacturer = mf ?? "";
                    h.TryGetValue("modelName", out var mn); r.SsdpModel = mn ?? "";
                }
                if (added && !ct.IsCancellationRequested) { r.Multicast = true; onHost.Report(r); }
            }
        }

        // ---------------------------------------------------------------- ping / ARP / nomi

        private async Task PingAsync(HostResult r, CancellationToken ct)
        {
            for (int attempt = 0; attempt <= Profile.Retries && !r.PingOk; attempt++)
            {
                await _rate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    using var p = new Ping();
                    var reply = await p.SendPingAsync(Ipv4Subnet.ToIPAddress(r.Ip), Profile.PingTimeoutMs, new byte[32], new PingOptions(128, true)).ConfigureAwait(false);
                    if (reply.Status == IPStatus.Success) { r.PingOk = true; r.Rtt = reply.RoundtripTime; r.Ttl = reply.Options?.Ttl ?? -1; }
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { } // PingException, PlatformNotSupported, ecc.: host trattato come silente
            }
        }

        /// <summary>Risolutore ARP della piattaforma (sostituibile nei banchi di prova).</summary>
        /// <summary>16.15: avviso quando la rete scelta non è locale (ARP non attraversa i router).</summary>
        public string DiscoveryWarning { get; private set; } = "";
        public Platform.IArpResolver ArpResolver { get; set; } = Platform.PlatformServices.Current.Arp;

        /// <summary>
        /// Tabella ARP letta in blocco e condivisa tra tutte le sonde: al massimo una lettura ogni 100 ms, fuori dai thread del pool
        /// (Windows GetIpNetTable2, macOS un solo «arp -an», Linux /proc/net/arp). Sostituisce SendARP/arp per singolo host.
        /// </summary>
        private sealed class ArpCache
        {
            private readonly Platform.IArpResolver _r;
            private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
            private volatile IReadOnlyDictionary<uint, string> _table = new Dictionary<uint, string>();
            private long _readAt = long.MinValue / 2;
            private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
            public ArpCache(Platform.IArpResolver r) { _r = r; }

            /// <summary>Prima lettura: false se la piattaforma non offre la tabella (si passa al controllo TCP).</summary>
            public async Task<bool> ProbeAsync()
            {
                var t = await Task.Run(() => { try { return _r.ReadTable(); } catch { return null; } }).ConfigureAwait(false);
                if (t == null) return false;
                _table = t; Interlocked.Exchange(ref _readAt, _clock.ElapsedMilliseconds); return true;
            }

            public async Task RefreshAsync(CancellationToken ct = default)
            {
                long seen = Interlocked.Read(ref _readAt);
                await _gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (Interlocked.Read(ref _readAt) != seen) return; // un'altra sonda l'ha appena riletta
                    var t = await Task.Run(() => { try { return _r.ReadTable(); } catch { return null; } }).ConfigureAwait(false);
                    if (t != null) _table = t;
                    Interlocked.Exchange(ref _readAt, _clock.ElapsedMilliseconds);
                }
                finally { _gate.Release(); }
            }

            public string Peek(uint ip) => _table.TryGetValue(ip, out var m) ? m : "";

            public async Task<string> LookupAsync(uint ip, CancellationToken ct)
            {
                var m = Peek(ip);
                if (m.Length > 0) return m;
                if (_clock.ElapsedMilliseconds - Interlocked.Read(ref _readAt) >= ProgressIntervalMs) { await RefreshAsync(ct).ConfigureAwait(false); m = Peek(ip); }
                return m;
            }
        }

        private static async Task<string> ReverseDnsAsync(uint ip, int timeoutMs)
        {
            try
            {
                var t = Dns.GetHostEntryAsync(Ipv4Subnet.ToIPAddress(ip));
                Net.ProbeUtil.Observe(t); // 16.16: osservato SEMPRE, anche se fallisce dopo il timeout o subito (prima: fallito e mai letto)
                if (await Task.WhenAny(t, Task.Delay(timeoutMs)).ConfigureAwait(false) == t && t.Status == TaskStatus.RanToCompletion)
                    return t.Result.HostName == null || t.Result.HostName == Ipv4Subnet.ToIp(ip) ? "" : t.Result.HostName;
            }
            catch { }
            return "";
        }

        /// <summary>
        /// Controllo di presenza via TCP per chi non risponde al ping (fuori subnet o senza tabella ARP): connessione alle porte
        /// di controllo in parallelo; aperta o rifiutata (RST dell'host) = acceso. Si ferma alla prima risposta. Nessun dato inviato.
        /// </summary>
        private async Task TcpPingAsync(HostResult r, CancellationToken ct)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var addr = Ipv4Subnet.ToIPAddress(r.Ip);
            var tasks = TcpPingPorts.Select(async port =>
            {
                try
                {
                    await _rate.WaitAsync(stop.Token).ConfigureAwait(false);
                    using var c = new TcpClient();
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    cts.CancelAfter(Profile.ConnectTimeoutMs);
                    await c.ConnectAsync(addr, port, cts.Token).ConfigureAwait(false);
                    r.TcpAlive = true; stop.Cancel();
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { r.TcpAlive = true; stop.Cancel(); }
                catch (Exception) { }
            }).ToList();
            await Task.WhenAll(tasks).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }

        private async Task<byte[]?> UdpQueryAsync(uint ip, int port, byte[] payload, int timeoutMs, Func<byte[], bool> accept, CancellationToken ct)
        {
            for (int attempt = 0; attempt <= Profile.Retries; attempt++)
            {
                await _rate.WaitAsync(ct).ConfigureAwait(false);
                using var u = new UdpClient(AddressFamily.InterNetwork);
                try
                {
                    var ep = new IPEndPoint(Ipv4Subnet.ToIPAddress(ip), port);
                    await u.SendAsync(payload, payload.Length, ep).ConfigureAwait(false);
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(timeoutMs);
                    while (true)
                    {
                        var res = await u.ReceiveAsync(cts.Token).ConfigureAwait(false);
                        if (res.RemoteEndPoint.Address.Equals(ep.Address) && accept(res.Buffer)) return res.Buffer;
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                catch (SocketException) { return null; } // porta chiusa (ICMP unreachable): inutile ritentare
            }
            return null;
        }

        private async Task NetBiosAsync(HostResult r, CancellationToken ct)
        {
            var id = (ushort)(r.Ip & 0xFFFF);
            var resp = await UdpQueryAsync(r.Ip, 137, NetBiosNs.BuildNodeStatusRequest(id), Math.Max(300, Profile.ConnectTimeoutMs), b => b.Length > 2 && b[0] == (byte)(id >> 8) && b[1] == (byte)id, ct).ConfigureAwait(false);
            if (resp == null) return;
            var nb = NetBiosNs.Parse(resp, resp.Length);
            if (nb == null) return;
            r.NetBiosName = nb.Computer; r.Workgroup = nb.Workgroup;
            if (r.Mac.Length == 0 && nb.Mac.Length > 0) r.Mac = nb.Mac; // utile fuori subnet, dove l'ARP non arriva
        }

        private async Task SnmpAsync(HostResult r, CancellationToken ct)
        {
            int rid = (int)(r.Ip & 0x7FFFFFFF);
            var resp = await UdpQueryAsync(r.Ip, 161, SnmpLite.BuildGet(SnmpCommunity, rid, SnmpLite.SysDescr, SnmpLite.SysObjectId, SnmpLite.SysName), Math.Max(800, Profile.ConnectTimeoutMs), _ => true, ct).ConfigureAwait(false);
            if (resp == null) return;
            var v = SnmpLite.ParseResponse(resp, resp.Length, rid);
            if (v.TryGetValue(SnmpLite.SysDescr, out var d)) r.SnmpDescr = d;
            if (v.TryGetValue(SnmpLite.SysName, out var n)) r.SnmpName = n;
            if (v.TryGetValue(SnmpLite.SysObjectId, out var o)) r.SnmpObjectId = o;
        }

        // ---------------------------------------------------------------- porte TCP

        /// <summary>16.11 · gateway della rete locale: porte sondate più piano e ritentate a fine host (idea 0).</summary>
        public HashSet<uint> Gateways { get; set; } = new HashSet<uint>();
        internal static readonly HashSet<int> RetryPriority = new HashSet<int>(new[] { 22, 23, 53, 80, 443, 8080, 8443, 8000, 8081, 4443, 10443, 7547, 8291, 8728, 8729, 3389, 445, 161 });

        private async Task ScanPortsAsync(HostResult r, CancellationToken ct)
        {
            var sem = new SemaphoreSlim(Math.Max(1, Profile.PortParallel));
            var slowSem = new SemaphoreSlim(ScanPace.SlowParallel);
            bool gw = Gateways.Contains(r.Ip);
            int probes = 0, timeouts = 0, answered = 0;
            var timedOut = new System.Collections.Concurrent.ConcurrentBag<int>();
            var tasks = Ports.Select(async port =>
            {
                await sem.WaitAsync(ct).ConfigureAwait(false);
                bool slow = ScanPace.ShouldSlow(gw, Volatile.Read(ref probes), Volatile.Read(ref timeouts), Volatile.Read(ref answered));
                if (slow) await slowSem.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var last = PortState.Timeout;
                    for (int attempt = 0; attempt <= Profile.Retries; attempt++)
                    {
                        if (slow) await Task.Delay(ScanPace.SlowDelayMs, ct).ConfigureAwait(false);
                        await _rate.WaitAsync(ct).ConfigureAwait(false);
                        var (state, banner, detail) = await ProbeAsync(r, port, ct).ConfigureAwait(false);
                        last = state;
                        if (state == PortState.Open)
                        {
                            lock (r.Open) r.Open.Add((port, banner));
                            if (detail.Length > 0) lock (r.PortDetail) r.PortDetail[port] = detail;
                            break;
                        }
                        if (state == PortState.Closed) break; // RST: risposta certa, nessun ritentativo
                    }
                    Interlocked.Increment(ref probes);
                    if (last == PortState.Timeout) { Interlocked.Increment(ref timeouts); timedOut.Add(port); } else Interlocked.Increment(ref answered);
                }
                finally { if (slow) slowSem.Release(); sem.Release(); }
            });
            await Task.WhenAll(tasks).ConfigureAwait(false);
            var retry = ScanPace.RetryPorts(timedOut, Profile.Deep, gw, answered > 0, RetryPriority);
            if (retry.Count == 0) return;
            int rt = ScanPace.RetryTimeoutMs(Profile.ConnectTimeoutMs);
            var rsem = new SemaphoreSlim(ScanPace.RetryParallel);
            await Task.WhenAll(retry.Select(async port =>
            {
                await rsem.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await Task.Delay(ScanPace.RetryDelayMs, ct).ConfigureAwait(false);
                    await _rate.WaitAsync(ct).ConfigureAwait(false);
                    var (state, banner, detail) = await ProbeAsync(r, port, ct, rt).ConfigureAwait(false);
                    if (state == PortState.Open)
                    {
                        lock (r.Open) { if (!r.Open.Any(o => o.port == port)) r.Open.Add((port, banner)); r.Open.Sort((a, b) => a.port.CompareTo(b.port)); }
                        if (detail.Length > 0) lock (r.PortDetail) r.PortDetail[port] = detail;
                        Interlocked.Increment(ref _retryFound);
                    }
                }
                finally { rsem.Release(); }
            })).ConfigureAwait(false);
        }
        private int _retryFound;
        /// <summary>Porte trovate solo dal ritentativo finale (per il riepilogo).</summary>
        public int RetryFound => Volatile.Read(ref _retryFound);

        private enum PortState { Open, Closed, Timeout }
        internal static readonly HashSet<int> BannerPorts = new HashSet<int> { 21, 22, 23, 25, 110, 143, 587, 2222, 5060, 8291 };
        internal static readonly HashSet<int> HttpPorts = new HashSet<int> { 80, 81, 591, 2000, 5000, 7547, 8000, 8008, 8080, 8081, 8088, 8090, 8880, 8888, 9000, 9080 };
        internal static readonly HashSet<int> TlsPorts = new HashSet<int> { 443, 465, 636, 853, 990, 993, 995, 2083, 4433, 4443, 5001, 5986, 6443, 8006, 8443, 9443, 10443 };
        private static readonly HashSet<int> HttpsPorts = new HashSet<int> { 443, 2083, 4433, 4443, 5001, 6443, 8006, 8443, 9443, 10443 };

        private async Task<(PortState state, string banner, string detail)> ProbeAsync(HostResult r, int port, CancellationToken ct, int timeoutOverride = 0)
        {
            int timeout = timeoutOverride > 0 ? timeoutOverride : Profile.ConnectTimeoutMs;
            using var c = new TcpClient();
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeout);
                await c.ConnectAsync(Ipv4Subnet.ToIPAddress(r.Ip), port, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (PortState.Timeout, "", ""); }
            catch (SocketException ex) { return (ex.SocketErrorCode == SocketError.TimedOut ? PortState.Timeout : PortState.Closed, "", ""); }
            if (!c.Connected) return (PortState.Timeout, "", "");
            var deep = Profile.Deep;
            int readMs = Math.Max(600, timeout);
            try
            {
                var s = c.GetStream();
                if (deep && Profile.TlsCert && TlsPorts.Contains(port)) return (PortState.Open, "", await TlsProbeAsync(r, s, port, readMs, ct).ConfigureAwait(false));
                if (HttpPorts.Contains(port))
                {
                    var text = await HttpRequestAsync(s, r.IpText, deep && Profile.HttpTitle, readMs, ct).ConfigureAwait(false);
                    var srv = HttpInfo.Header(text, "Server");
                    if (srv.Length > 0 && r.HttpServer.Length == 0) r.HttpServer = srv;
                    var title = deep && Profile.HttpTitle ? HttpInfo.ExtractTitle(text) : "";
                    if (title.Length > 0 && r.HttpTitle.Length == 0) r.HttpTitle = title;
                    return (PortState.Open, srv.Length > 0 ? srv : FirstLine(text), title.Length > 0 ? "titolo \"" + title + "\"" : "");
                }
                if (!BannerPorts.Contains(port) && !(deep && Profile.Banners)) return (PortState.Open, "", "");
                var buf = new byte[512];
                using var rc = CancellationTokenSource.CreateLinkedTokenSource(ct);
                rc.CancelAfter(BannerPorts.Contains(port) ? readMs : Math.Min(readMs, 700));
                int n;
                try { n = await s.ReadAsync(buf.AsMemory(0, buf.Length), rc.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (PortState.Open, "", ""); }
                return (PortState.Open, FirstLine(Encoding.ASCII.GetString(buf, 0, n)), "");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (PortState.Open, "", ""); }
            catch (Exception ex) when (ex is System.IO.IOException || ex is SocketException || ex is ObjectDisposedException) { return (PortState.Open, "", ""); }
        }

        private static string FirstLine(string text)
        {
            var first = new string(text.Split('\n')[0].Where(ch => ch >= ' ' && ch < 127).ToArray()).Trim();
            return first.Length > 80 ? first.Substring(0, 80) : first;
        }

        private static async Task<string> HttpRequestAsync(System.IO.Stream s, string host, bool get, int readMs, CancellationToken ct)
        {
            // HTTP/1.0 senza keep-alive; GET solo nella scansione approfondita (per il titolo), altrimenti HEAD.
            var req = Encoding.ASCII.GetBytes($"{(get ? "GET" : "HEAD")} / HTTP/1.0\r\nHost: {host}\r\nUser-Agent: {Brand.Slug}/{Brand.Version}\r\nAccept: text/html\r\nConnection: close\r\n\r\n");
            await s.WriteAsync(req.AsMemory(0, req.Length), ct).ConfigureAwait(false);
            using var rc = CancellationTokenSource.CreateLinkedTokenSource(ct);
            rc.CancelAfter(get ? readMs * 2 : readMs);
            var ms = new System.IO.MemoryStream(); var buf = new byte[4096];
            try
            {
                while (ms.Length < 32768)
                {
                    int n = await s.ReadAsync(buf.AsMemory(0, buf.Length), rc.Token).ConfigureAwait(false);
                    if (n <= 0) break;
                    ms.Write(buf, 0, n);
                    if (!get) break;
                    if (ms.Length > 256 && Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length).IndexOf("</title>", StringComparison.OrdinalIgnoreCase) >= 0) break;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (System.IO.IOException) { }
            return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
        }

        /// <summary>Legge il certificato presentato dal server (non lo convalida: serve solo a mostrarlo). Nessuna credenziale inviata.</summary>
        private async Task<string> TlsProbeAsync(HostResult r, System.IO.Stream s, int port, int readMs, CancellationToken ct)
        {
            X509Certificate2? cert = null;
            using var ssl = new SslStream(s, false);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(readMs * 3);
            try
            {
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = r.IpText,
                    RemoteCertificateValidationCallback = (sender, certificate, chain, errors) =>
                    {
                        if (certificate != null) cert = new X509Certificate2(certificate);
                        return true; // sola lettura: il certificato viene mostrato, non considerato attendibile
                    },
                }, cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is System.IO.IOException || ex is System.Security.Authentication.AuthenticationException)
            {
                if (ct.IsCancellationRequested) throw;
                if (cert == null) return "";
            }
            var parts = new List<string>();
            if (cert != null)
            {
                var cn = cert.GetNameInfo(X509NameType.SimpleName, false);
                var iss = cert.GetNameInfo(X509NameType.SimpleName, true);
                bool self = cert.Subject == cert.Issuer;
                parts.Add($"TLS {ssl.SslProtocol} · CN {cn}" + (self ? " (autofirmato)" : " · emesso da " + iss) + " · scade " + cert.NotAfter.ToString("dd/MM/yyyy") + ServiceGuess.TlsNote(cert.NotAfter, DateTime.Now));
                if (r.TlsSubject.Length == 0) { r.TlsSubject = cn; r.TlsIssuer = self ? "autofirmato" : iss; r.TlsNotAfter = cert.NotAfter; }
                cert.Dispose();
            }
            if (Profile.HttpTitle && HttpsPorts.Contains(port) && ssl.IsAuthenticated)
            {
                try
                {
                    var text = await HttpRequestAsync(ssl, r.IpText, true, readMs, ct).ConfigureAwait(false);
                    var srv = HttpInfo.Header(text, "Server"); if (srv.Length > 0) { parts.Add("Server " + srv); if (r.HttpServer.Length == 0) r.HttpServer = srv; }
                    var title = HttpInfo.ExtractTitle(text); if (title.Length > 0) { parts.Add("titolo \"" + title + "\""); if (r.HttpTitle.Length == 0) r.HttpTitle = title; }
                }
                catch (Exception ex) when (ex is System.IO.IOException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
            }
            return string.Join(" · ", parts);
        }

        // ---------------------------------------------------------------- mDNS / SSDP

        private sealed class MdnsInfo { public string Host = ""; public readonly HashSet<string> Services = new HashSet<string>(StringComparer.OrdinalIgnoreCase); }

        private async Task MulticastDiscoveryAsync(HashSet<uint> targets, ConcurrentDictionary<uint, MdnsInfo> mdns, ConcurrentDictionary<uint, Dictionary<string, string>> ssdp, CancellationToken ct)
        {
            // Solo sulle schede la cui subnet contiene almeno un indirizzo da scansionare: il multicast non attraversa i router.
            var ifs = NetInfo.LocalAddresses().Where(a => targets.Any(t => (t & a.subnet.Mask) == a.subnet.Network)).ToList();
            var jobs = new List<Task>();
            foreach (var (_, addr, _) in ifs)
            {
                if (Profile.Mdns) jobs.Add(MdnsOnAsync(addr, mdns, ct));
                if (Profile.Ssdp) jobs.Add(SsdpOnAsync(addr, ssdp, ct));
            }
            await Task.WhenAll(jobs).ConfigureAwait(false);
        }

        private static UdpClient MulticastSender(IPAddress local)
        {
            var u = new UdpClient(new IPEndPoint(local, 0));
            u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
            u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
            return u;
        }

        private static async Task ReceiveUntil(UdpClient u, int ms, Action<UdpReceiveResult> onPacket, CancellationToken ct)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(ms);
            try { while (true) onPacket(await u.ReceiveAsync(cts.Token).ConfigureAwait(false)); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (SocketException) { }
        }

        /// <summary>DNS-SD "legacy unicast" (RFC 6762 §6.7): domanda inviata da una porta diversa da 5353, risposte unicast a noi.</summary>
        private async Task MdnsOnAsync(IPAddress local, ConcurrentDictionary<uint, MdnsInfo> mdns, CancellationToken ct)
        {
            using var u = MulticastSender(local);
            var group = new IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353);
            var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Handle(UdpReceiveResult res)
            {
                var ip = Ipv4Subnet.FromIPAddress(res.RemoteEndPoint.Address);
                var info = mdns.GetOrAdd(ip, _ => new MdnsInfo());
                foreach (var rec in Mdns.Parse(res.Buffer, res.Buffer.Length))
                {
                    lock (info)
                    {
                        if (rec.Type == 12 && rec.Name.Equals(Mdns.ServicesEnum, StringComparison.OrdinalIgnoreCase)) { info.Services.Add(rec.Data); lock (types) types.Add(rec.Data); }
                        else if (rec.Type == 12) { var t = rec.Name; if (t.StartsWith("_")) info.Services.Add(t); }
                        else if (rec.Type == 33 && info.Host.Length == 0) info.Host = rec.Data.Replace(".local", "");
                        else if (rec.Type == 1 && rec.Data == res.RemoteEndPoint.Address.ToString() && info.Host.Length == 0) info.Host = rec.Name.Replace(".local", "");
                    }
                }
            }
            var q = Mdns.BuildQuery(Mdns.ServicesEnum);
            await _rate.WaitAsync(ct).ConfigureAwait(false);
            try { await u.SendAsync(q, q.Length, group).ConfigureAwait(false); } catch (SocketException ex) { FileLog.Write("mDNS: " + ex.Message); return; }
            await ReceiveUntil(u, 1300, Handle, ct).ConfigureAwait(false);
            string[] list; lock (types) list = types.Where(t => t.Length < 100).Take(24).ToArray();
            for (int i = 0; i < list.Length; i += 8)
            {
                var q2 = Mdns.BuildQuery(list.Skip(i).Take(8).ToArray());
                await _rate.WaitAsync(ct).ConfigureAwait(false);
                try { await u.SendAsync(q2, q2.Length, group).ConfigureAwait(false); } catch (SocketException) { }
            }
            if (list.Length > 0) await ReceiveUntil(u, 1600, Handle, ct).ConfigureAwait(false);
        }

        private async Task SsdpOnAsync(IPAddress local, ConcurrentDictionary<uint, Dictionary<string, string>> ssdp, CancellationToken ct)
        {
            using var u = MulticastSender(local);
            var group = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
            var msg = Ssdp.BuildSearch(2);
            for (int i = 0; i < 2; i++)
            {
                await _rate.WaitAsync(ct).ConfigureAwait(false);
                try { await u.SendAsync(msg, msg.Length, group).ConfigureAwait(false); } catch (SocketException ex) { FileLog.Write("SSDP: " + ex.Message); return; }
            }
            await ReceiveUntil(u, 3000, res =>
            {
                var h = Ssdp.ParseHeaders(Encoding.UTF8.GetString(res.Buffer));
                if (h.Count == 0) return;
                var ip = Ipv4Subnet.FromIPAddress(res.RemoteEndPoint.Address);
                ssdp.AddOrUpdate(ip, _ => h, (_, old) => { foreach (var kv in h) if (!old.ContainsKey(kv.Key)) old[kv.Key] = kv.Value; return old; });
            }, ct).ConfigureAwait(false);
            if (!Profile.HttpTitle) return;
            // Descrizione UPnP (XML pubblico del dispositivo): solo se LOCATION punta allo stesso IP che ha risposto.
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2), MaxResponseContentBufferSize = 65536 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd(Brand.Slug + "/" + Brand.Version);
            foreach (var kv in ssdp.ToArray())
            {
                if (ct.IsCancellationRequested) break;
                if (!kv.Value.TryGetValue("LOCATION", out var loc) || !Uri.TryCreate(loc, UriKind.Absolute, out var uri) || uri.Scheme != "http" || uri.Host != Ipv4Subnet.ToIp(kv.Key)) continue;
                try
                {
                    await _rate.WaitAsync(ct).ConfigureAwait(false);
                    var xml = await http.GetStringAsync(uri, ct).ConfigureAwait(false);
                    var (f, m, mo) = Ssdp.ParseDescription(xml);
                    lock (kv.Value) { kv.Value["friendlyName"] = f; kv.Value["manufacturer"] = m; kv.Value["modelName"] = mo; }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !ct.IsCancellationRequested) { }
            }
        }
    }
}
