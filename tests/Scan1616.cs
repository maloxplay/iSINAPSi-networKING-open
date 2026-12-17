// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Net.Cctv;

/// <summary>16.16: blocco della scansione (task non osservati, fame del ThreadPool da SendARP), sorvegliante, annullamento, avanzamento, ordine delle schede.</summary>
static class Scan1616
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1616 " + what); } }
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL 1616 {what}: atteso [{exp}] ottenuto [{act}]"); } }
    static uint Ip(string s) => Ipv4Subnet.FromIPAddress(IPAddress.Parse(s));
    static List<uint> Net254(string pfx) => Enumerable.Range(1, 254).Select(i => Ip(pfx + i)).ToList();

    /// <summary>Latenza di una continuazione sul pool mentre gira altro: misura la fame del ThreadPool.</summary>
    static long PoolLatencyMs()
    {
        var sw = Stopwatch.StartNew();
        Task.Run(async () => { await Task.Delay(20).ConfigureAwait(false); await Task.Run(() => { }).ConfigureAwait(false); }).Wait(15000);
        return sw.ElapsedMilliseconds;
    }

    public static (int, int) Run()
    {
        int unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> h = (s, e) => { Interlocked.Increment(ref unobserved); e.SetObserved(); };
        TaskScheduler.UnobservedTaskException += h;
        try
        {
            // ---- sonde TCP/UDP: timeout tramite token, nessun task non osservato
            var lis = new TcpListener(IPAddress.Loopback, 0); lis.Start(); int openPort = ((IPEndPoint)lis.LocalEndpoint).Port;
            var tmp = new TcpListener(IPAddress.Loopback, 0); tmp.Start(); int closedPort = ((IPEndPoint)tmp.LocalEndpoint).Port; tmp.Stop();
            Eq(TcpProbeResult.Open, ProbeUtil.TcpAsync(IPAddress.Loopback, openPort, 1000, CancellationToken.None).GetAwaiter().GetResult(), "porta aperta");
            Eq(TcpProbeResult.Refused, ProbeUtil.TcpAsync(IPAddress.Loopback, closedPort, 1000, CancellationToken.None).GetAwaiter().GetResult(), "porta chiusa (RST) = apparato vivo");
            var sw = Stopwatch.StartNew();
            // indirizzi di documentazione non instradati: o rispondono subito «irraggiungibile» o scadono; mai oltre il timeout
            var many = Enumerable.Range(1, 254).SelectMany(i => new[] { 80, 554, 8000, 9010 }.Select(p => ProbeUtil.TcpAsync(IPAddress.Parse("192.0.2." + i), p, 250, CancellationToken.None))).ToArray();
            Task.WaitAll(many, 20000);
            True(many.All(t => t.IsCompleted) && sw.ElapsedMilliseconds < 15000, "1016 connessioni con timeout chiuse in tempo (" + sw.ElapsedMilliseconds + " ms)");
            using (var cts = new CancellationTokenSource())
            {
                var t = ProbeUtil.TcpAsync(IPAddress.Parse("192.0.2.77"), 80, 60000, cts.Token); cts.Cancel();
                True(t.Wait(2000) && t.Result == TcpProbeResult.NoAnswer, "connessione annullata subito");
            }
            using (var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            {
                sw.Restart(); int nulls = 0;
                for (int i = 0; i < 200; i++) if (ProbeUtil.ReceiveAsync(u, 2, CancellationToken.None).GetAwaiter().GetResult() == null) nulls++;
                Eq(200, nulls, "ricezioni UDP scadute restituiscono null");
                var ep = (IPEndPoint)u.Client.LocalEndPoint!;
                using var s2 = new UdpClient(); s2.Send(new byte[] { 1, 2, 3 }, 3, ep);
                var got = ProbeUtil.ReceiveAsync(u, 1000, CancellationToken.None).GetAwaiter().GetResult();
                True(got != null && got.Value.Buffer.Length == 3, "ricezione UDP valida");
            }
            // ricezioni lasciate in sospeso e poi chiuse (il caso della 16.15): con il token restano osservate
            for (int i = 0; i < 100; i++) { using var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)); _ = ProbeUtil.ReceiveAsync(u, 1, CancellationToken.None).GetAwaiter().GetResult(); }
            lis.Stop();

            // ---- 254 indirizzi con SendARP lento (3 s ciascuno, come Windows sugli indirizzi muti): pool libero, limite di thread, sorvegliante
            int conc = 0, maxConc = 0, calls = 0;
            string SlowArp(uint ip)
            {
                int c = Interlocked.Increment(ref conc); int m; while ((m = Volatile.Read(ref maxConc)) < c && Interlocked.CompareExchange(ref maxConc, c, m) != m) { }
                Interlocked.Increment(ref calls);
                try { Thread.Sleep(3000); return ""; } finally { Interlocked.Decrement(ref conc); }
            }
            var local = new List<Ipv4Subnet> { new Ipv4Subnet(Ip("192.0.2.0"), 24) };
            var progress = new List<DiscoveryProgress>();
            var hd = new HostDiscovery { ArpResolve = SlowArp, ArpTable = () => new Dictionary<uint, string>(), Passive = false, UdpProbe = false, MaxDurationMs = 4000, ArpTimeoutMs = 3500 };
            hd.PingFunc = (ip, ct) => Task.FromResult(false);
            hd.TcpFunc = async (ip, p, ct) => { await Task.Delay(50, ct); return ip == Ip("192.0.2.20") && p == 554; };
            hd.OnProgress = p => { lock (progress) progress.Add(p); };
            sw.Restart();
            var run = Task.Run(() => hd.RunAsync(Net254("192.0.2."), local, null, CancellationToken.None));
            Thread.Sleep(800);
            var lat = PoolLatencyMs();
            True(lat < 1000, "ThreadPool libero durante 254 SendARP bloccanti (continuazione in " + lat + " ms)");
            True(run.Wait(12000), "scoperta chiusa dal sorvegliante entro il limite (" + sw.ElapsedMilliseconds + " ms)");
            True(hd.TimedOut, "sorvegliante segnalato");
            True(Volatile.Read(ref maxConc) <= 16, "al massimo 16 SendARP insieme (" + maxConc + ")");
            True(run.IsCompleted && run.Result.hosts.Any(x => x.IpText == "192.0.2.20"), "risultati raccolti prima del limite restano");
            lock (progress)
            {
                True(progress.Count >= 2, "avanzamento segnalato (" + progress.Count + ")");
                True(progress.Count > 0 && Math.Abs(progress[^1].Percent - 100) < 0.01, "avanzamento chiuso al 100%");
                True(progress.Any(p => p.Phase.Contains("ARP (1/2)")), "fase ARP 1/2 indicata");
                True(progress.Any(p => p.Found >= 1), "contatore dei dispositivi trovati");
                bool mono = true; for (int i = 1; i < progress.Count; i++) if (progress[i].Percent + 0.001 < progress[i - 1].Percent) mono = false;
                True(mono, "percentuale mai all'indietro");
            }

            // ---- «Ferma»: annullamento immediato anche con SendARP bloccante
            using (var cts = new CancellationTokenSource())
            {
                var hd2 = new HostDiscovery { ArpResolve = SlowArp, ArpTable = () => null, Passive = false, UdpProbe = false };
                hd2.PingFunc = (ip, ct) => Task.FromResult(false); hd2.TcpFunc = async (ip, p, ct) => { await Task.Delay(200, ct); return false; };
                var t = Task.Run(() => hd2.RunAsync(Net254("192.0.2."), local, null, cts.Token));
                Thread.Sleep(300); sw.Restart(); cts.Cancel();
                True(t.Wait(2000), "annullamento entro 2 s (" + sw.ElapsedMilliseconds + " ms)");
                True(!hd2.TimedOut, "annullamento non scambiato per sorvegliante");
            }

            // ---- scoperta normale veloce: seconda passata e completamento
            var hd3 = new HostDiscovery { ArpResolve = ip => ip % 7 == 0 ? "AA:BB:CC:00:00:" + (ip & 255).ToString("X2") : "", ArpTable = () => null, Passive = false, UdpProbe = false };
            hd3.PingFunc = (ip, ct) => Task.FromResult(false); hd3.TcpFunc = (ip, p, ct) => Task.FromResult(false);
            sw.Restart();
            var r3 = hd3.RunAsync(Net254("192.0.2."), local, null, CancellationToken.None).GetAwaiter().GetResult();
            Eq(Net254("192.0.2.").Count(ip => ip % 7 == 0), r3.hosts.Count, "trovati tutti gli apparati che rispondono all'ARP");
            True(sw.ElapsedMilliseconds < 5000, "254 indirizzi veloci in meno di 5 s (" + sw.ElapsedMilliseconds + " ms)");

            // ---- nessun task non osservato in tutto quanto sopra
            for (int i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            Thread.Sleep(100); GC.Collect(); GC.WaitForPendingFinalizers();
            Eq(0, Volatile.Read(ref unobserved), "nessun task non osservato (causa del blocco della 16.15)");
        }
        finally { TaskScheduler.UnobservedTaskException -= h; }

        // ---- registro limitato
        var now = new DateTime(2026, 12, 17, 21, 0, 0, DateTimeKind.Utc);
        var lt = new LogThrottle(10, TimeSpan.FromMinutes(1), () => now);
        var ex995 = new AggregateException(new SocketException(995));
        int written = 0; string? sum = null;
        for (int i = 0; i < 20000; i++) if (lt.ShouldWrite(ex995, out var s)) written++; else if (s != null) sum = s;
        Eq(1, written, "20.000 errori uguali: una sola riga");
        int w2 = 0; for (int i = 0; i < 50; i++) if (lt.ShouldWrite(new InvalidOperationException("e" + i), out _)) w2++;
        Eq(9, w2, "al massimo 10 righe per minuto");
        now = now.AddMinutes(2);
        True(!lt.ShouldWrite(ex995, out var sum2) && sum2 != null && sum2.Contains("non registrati"), "riepilogo degli errori soppressi");
        True(lt.TotalSuppressed > 20000, "conteggio dei soppressi");

        // ---- ordine delle schede: le attive e connesse per prime (schede reali di Manuele, 17.12)
        var wifi = new NicCandidate { Name = "Wi-Fi", Description = "Intel Wi-Fi 6 AX201", Up = true, Wireless = true, Ip = Ip("192.168.8.120"), Mask = 0xFFFFFF00, Gateway = Ip("192.168.8.1"), BestRoute = true };
        var ts = new NicCandidate { Name = "Tailscale", Description = "Tailscale Tunnel", Up = true, Ip = Ip("100.101.1.2"), Mask = 0xFFC00000, Virtual = NicSelect.IsVirtualText("Tailscale", "Tailscale Tunnel") };
        var zt = new NicCandidate { Name = "ZeroTier One [24a80055fa852b23]", Description = "ZeroTier Virtual Port", Up = true, Ip = Ip("10.147.17.5"), Mask = 0xFFFFFF00, Gateway = Ip("10.147.17.1"), Virtual = NicSelect.IsVirtualText("ZeroTier One [24a80055fa852b23]", "ZeroTier Virtual Port") };
        var eth = new NicCandidate { Name = "Ethernet", Description = "Realtek PCIe GbE", Up = false };
        True(ts.Virtual && zt.Virtual, "Tailscale e ZeroTier riconosciute come VPN/virtuali");
        var ord = NicSelect.Order(new[] { eth, zt, ts, wifi }).Select(c => c.Name).ToList();
        Eq("Wi-Fi", ord[0], "Wi-Fi attiva e connessa per prima");
        Eq("Ethernet", ord[^1], "Ethernet scollegata per ultima");
        Eq("Wi-Fi", NicSelect.Pick(new[] { eth, zt, ts, wifi })?.Name, "scelta automatica Wi-Fi, mai VPN");
        var eth2 = new NicCandidate { Name = "Ethernet 2", Up = true, Ip = Ip("192.168.1.5"), Mask = 0xFFFFFF00 };
        var ord2 = NicSelect.Order(new[] { eth, ts, eth2, wifi }).Select(c => c.Name).ToList();
        True(ord2.SequenceEqual(new[] { "Wi-Fi", "Ethernet 2", "Tailscale", "Ethernet" }), "connessa, reale senza gateway, VPN, scollegata: " + string.Join(" > ", ord2));
        Eq(NetKind.Vpn, LocalNets.Classify(NetworkInterfaceType.Ethernet, "ZeroTier One [24a80055fa852b23]", "ZeroTier Virtual Port", "10.147.17.5"), "TVCC: ZeroTier è VPN");
        Eq(NetKind.Vpn, LocalNets.Classify(NetworkInterfaceType.Unknown, "Tailscale", "Tailscale Tunnel", "100.101.1.2"), "TVCC: Tailscale è VPN");
        var nets = new List<LocalNet>
        {
            new LocalNet { Adapter = "ZeroTier One [24a80055fa852b23]", Kind = NetKind.Vpn, Ip = "10.147.17.5", Network = "10.147.17.0", Gateway = "10.147.17.1", HasGateway = true },
            new LocalNet { Adapter = "Tailscale", Kind = NetKind.Vpn, Ip = "100.101.1.2", Network = "100.64.0.0", Prefix = 10 },
            new LocalNet { Adapter = "Ethernet 3", Kind = NetKind.Ethernet, Ip = "10.0.0.5", Network = "10.0.0.0", Gateway = "10.0.0.1", HasGateway = true },
            new LocalNet { Adapter = "Wi-Fi", Kind = NetKind.WiFi, Ip = "192.168.8.120", Network = "192.168.8.0", Gateway = "192.168.8.1", HasGateway = true },
        };
        LocalNets.MarkConnected(nets, "ZeroTier One [24a80055fa852b23]");
        True(nets.All(n => !n.Connected), "una VPN non è mai segnata come connessa");
        LocalNets.MarkConnected(nets, "Wi-Fi");
        var on = LocalNets.Order(nets);
        Eq("Wi-Fi", on[0].Adapter, "TVCC: rete connessa in cima");
        Eq(0, LocalNets.DefaultIndex(on), "TVCC: rete connessa preselezionata");
        Eq("Ethernet 3", on[1].Adapter, "TVCC: poi le fisiche con gateway");
        True(on.Skip(2).All(n => n.Kind == NetKind.Vpn), "TVCC: VPN in fondo");
        return (ok, fail);
    }
}
