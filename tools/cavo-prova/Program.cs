// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

// uso:
//   CavoProva iperf <host> <porta> <s> <flussi> <T|R|B|U|UR> [bps]
//   CavoProva server <porta> <token>                      (server NKLAN1, come Speed test › LAN)
//   CavoProva cavo <cartella> <nome> chiave=valore ...     (prova completa, rapporto PDF/HTML/CSV e grafici PNG)
//     chiavi: host port term(0-4) cat(0-4) secs streams bidir udp udpmbps pings token model nic label loc len linksecs
//             speed=<Mbit/s>  SOLO BANCO DI PROVA: velocità negoziata simulata (le veth riportano sempre 10000)
//             flap=<s>        SOLO BANCO DI PROVA: link letto come «giù» per 2 s dopo <s> secondi
//             cal=1 calout=<file>   prova di taratura; scrive in <file> la base TCP (ritorno andata insieme-andata insieme-ritorno)
//             basefile=<file>       usa la taratura scritta da calout come base dell'esito
var a = args;
if (a[0] == "iperf")
{
    var req = new Iperf3Request { Seconds = int.Parse(a[3]), Streams = int.Parse(a[4]), Reverse = a[5].Contains('R'), Bidir = a[5].Contains('B'), Udp = a[5].Contains('U'), BitrateBps = a.Length > 6 ? long.Parse(a[6]) : 100_000_000 };
    var r = await Iperf3Client.RunAsync(a[1], int.Parse(a[2]), req, Console.WriteLine, null, CancellationToken.None);
    void P(string n, Iperf3Direction? d) { if (d != null) Console.WriteLine($"{n}: {d.Mbps:0.0} Mbit/s bytes={d.Bytes} s={d.Seconds:0.00} rx-side={d.ReceiverSide} retr={d.Retransmits} pk={d.Packets} lost={d.Lost} ({d.LostPercent:0.000}%) jit={d.JitterMs:0.000}"); }
    P("UP", r.Up); P("DOWN", r.Down); Console.WriteLine($"server cpu {r.ServerCpu:0.0}%");
    return 0;
}
if (a[0] == "iperf3srv")
{
    // CavoProva iperf3srv <porta> <prove>   (server iperf3 del server di test; esce dopo <prove> prove)
    using var srv = new Iperf3Server(); srv.Log += Console.WriteLine; int left = int.Parse(a[2]); var fin = new TaskCompletionSource();
    srv.TestFinished += t => { Console.WriteLine("RIEPILOGO " + t.Summary()); if (--left <= 0) fin.TrySetResult(); };
    srv.Start(int.Parse(a[1])); await fin.Task; await Task.Delay(300); return 0;
}
if (a[0] == "server")
{
    using var s = new LanSpeedServer(a[2]); s.Log += Console.WriteLine; s.IdleTimeout = TimeSpan.FromMinutes(30);
    s.Start(int.Parse(a[1])); Console.WriteLine("NKLAN1 in ascolto, token " + s.Token);
    var done = new TaskCompletionSource(); s.Stopped += () => done.TrySetResult(); await done.Task; return 0;
}
if (a[0] == "cavo")
{
    var dir = a[1]; var name = a[2]; Directory.CreateDirectory(dir);
    var kv = a.Skip(3).Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x.Length > 1 ? x[1] : "");
    string S(string k, string d = "") => kv.TryGetValue(k, out var v) ? v : d;
    int I(string k, int d) => kv.TryGetValue(k, out var v) ? int.Parse(v) : d;
    var c = new CableTestConfig
    {
        Host = S("host"), Port = I("port", 5201), Terminator = (CableTerminator)I("term", 1), Category = (CableCategory)I("cat", 2), Seconds = I("secs", 6), Streams = I("streams", 4),
        Bidir = S("bidir", "1") == "1", Udp = S("udp", "1") == "1", UdpMbps = I("udpmbps", 0), PingCount = I("pings", 10), Token = S("token"), TerminatorModel = S("model"), NicName = S("nic"),
        Label = S("label", "Presa A-12"), Location = S("loc", "Banco di prova (veth + tc netem)"), Customer = S("cust"), Notes = S("notes"), LengthM = kv.ContainsKey("len") ? double.Parse(S("len"), System.Globalization.CultureInfo.InvariantCulture) : null,
        LinkOnlySeconds = I("linksecs", 20)
    };
    c.IsCalibration = S("cal") == "1";
    if (S("basefile").Length > 0 && File.Exists(S("basefile")))
    {
        var b = File.ReadAllText(S("basefile")).Split(' ').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        c.BaselineDown = b[0]; c.BaselineUp = b[1]; c.BaselineBidirUp = b[2]; c.BaselineBidirDown = b[3]; c.BaselineId = "T1"; c.BaselineText = $"taratura T1 del banco: ↓ {b[0]:0} · ↑ {b[1]:0} Mbit/s";
    }
    long speed = I("speed", 0); int flap = I("flap", -1); var t0 = DateTime.UtcNow;
    CableRunner.RunTool ??= ISinapsiNetworking.Platform.Unix.UnixTool.RunAsync;
    var runner = new CableRunner { ClientVersion = "iSINAPSi-networKING-" + ISinapsiNetworking.Brand.Version };
    runner.ReadLink = (n, ip) =>
    {
        var s = LinkProbe.Read(n, ip); if (s == null) return null;
        if (speed > 0) { s.SpeedMbps = speed; s.Source += " + velocità SIMULATA dal banco di prova"; }
        if (flap >= 0) { var e = (DateTime.UtcNow - t0).TotalSeconds; if (e >= flap && e < flap + 2) s.Up = false; }
        return s;
    };
    runner.Log = Console.WriteLine;
    var r = await runner.RunAsync(c, CancellationToken.None);
    Console.WriteLine("ESITO: " + CableEvaluator.ResultTitle(r));
    if (c.IsCalibration && S("calout").Length > 0)
    {
        double M(bool bidir, bool up) => r.Phases.FirstOrDefault(p => p.Ran && !p.Udp && p.Bidir == bidir && p.Up == up)?.Mbps ?? 0;
        File.WriteAllText(S("calout"), string.Join(" ", new[] { M(false, false), M(false, true), M(true, true), M(true, false) }.Select(x => x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))));
    }
    foreach (var f in r.Findings) Console.WriteLine($"  {f.Mark} {f.Text}");
    var stamp = "Tecnico: banco di prova @ iSINAPSi";
    File.WriteAllBytes(Path.Combine(dir, name + ".pdf"), CableReport.Pdf(r, stamp, PdfReport.LoadLogo()));
    File.WriteAllText(Path.Combine(dir, name + ".html"), CableReport.Html(r, stamp));
    File.WriteAllText(Path.Combine(dir, name + ".csv"), CableReport.Csv(r, stamp));
    File.WriteAllBytes(Path.Combine(dir, name + "-throughput.png"), CableCharts.Throughput(r, 1060, 260, CableCharts.Dark));
    File.WriteAllBytes(Path.Combine(dir, name + "-latenza.png"), CableCharts.Latency(r, 860, 240, CableCharts.Light));
    File.WriteAllBytes(Path.Combine(dir, name + "-istogramma.png"), CableCharts.Histogram(r, 860, 220, CableCharts.Light));
    File.WriteAllBytes(Path.Combine(dir, name + "-confronto.png"), CableCharts.Compare(r, 860, 40 + 30 * Math.Max(1, r.Phases.Count(p => p.Ran)), CableCharts.Light));
    return (int)r.Verdict;
}
Console.Error.WriteLine("modalità sconosciuta"); return 9;
