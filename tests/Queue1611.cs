// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Report;

/// <summary>16.11: coda idee 0, 1, 3, 4, 5, 6, 7, 9, 10.</summary>
static class Queue1611
{
    static int ok, fail;
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL q1611 {what}: atteso [{exp}] ottenuto [{act}]"); } }
    static uint I(string s) { Ipv4Subnet.TryParseIp(s, out var v); return v; }
    public static (int, int) Run()
    {
        // 5 · porte Rapida
        foreach (var p in new[] { 8443, 8000, 8081, 4443, 10443, 7547 }) Eq(true, IpRange.ExpandPorts(ScanProfile.QuickPorts).Contains(p), "Rapida contiene " + p);
        // 0 · ritmo, gateway, ritentativo
        var d = ScanProfile.DeepScan(); ScanPace.Apply(d, ScanPace.Prudente);
        Eq(100, d.RatePerSecond, "Prudente 100/s"); Eq(8, d.PortParallel, "Prudente 8 porte in parallelo"); Eq(1500, d.ConnectTimeoutMs, "Prudente timeout 1500");
        var a = ScanProfile.DeepScan(); ScanPace.Apply(a, ScanPace.Aggressivo); Eq(600, a.RatePerSecond, "Aggressivo doppio"); Eq(64, a.PortParallel, "Aggressivo 64");
        var n = ScanProfile.DeepScan(); ScanPace.Apply(n, ScanPace.Normale); Eq(300, n.RatePerSecond, "Normale invariato");
        Eq(true, ScanPace.ShouldSlow(true, 0, 0, 0), "gateway sempre lento");
        Eq(false, ScanPace.ShouldSlow(false, 10, 10, 0), "pochi campioni: no");
        Eq(true, ScanPace.ShouldSlow(false, 30, 25, 3), "host che scarta: lento");
        Eq(false, ScanPace.ShouldSlow(false, 30, 25, 0), "host muto: no (nessuna risposta)");
        Eq(2000, ScanPace.RetryTimeoutMs(800), "timeout ritentativo min 2000"); Eq(5000, ScanPace.RetryTimeoutMs(2000), "timeout ritentativo 2,5x");
        var pri = new HashSet<int> { 8443, 443 };
        var rp = ScanPace.RetryPorts(Enumerable.Range(1, 500).Append(8443).ToList(), true, true, false, pri);
        Eq(128, rp.Count, "gateway: max 128 porte ritentate"); Eq(443, rp[0], "priorità 443"); Eq(8443, rp[1], "priorità 8443");
        Eq(0, ScanPace.RetryPorts(new[] { 8443 }, false, true, true, pri).Count, "Rapida: niente ritentativo");
        Eq(0, ScanPace.RetryPorts(new[] { 8443 }, true, false, false, pri).Count, "host senza risposte: niente ritentativo");
        Eq(48, ScanPace.RetryPorts(Enumerable.Range(1, 100).ToList(), true, false, true, pri).Count, "altri host: max 48");
        // 1 + 3 · sorveglianza ARP e conflitti
        var w = new ArpWatch { InScope = ip => (ip & 0xFFFFFF00) == I("192.168.8.0") };
        w.Seed(I("192.168.8.1"), "aa:bb:cc:00:00:01");
        var e1 = w.Update(new Dictionary<uint, string> { [I("192.168.8.1")] = "AA-BB-CC-00-00-01", [I("192.168.8.20")] = "11-22-33-44-55-66", [I("10.0.0.5")] = "11-22-33-44-55-77" }, null, DateTime.Now);
        Eq(1, e1.Count, "un nuovo (fuori ambito ignorato)"); Eq("nuovo", e1[0].Kind, "evento nuovo"); Eq("11-22-33-44-55-66", e1[0].Mac, "MAC normalizzato");
        Eq(0, w.Update(new Dictionary<uint, string> { [I("192.168.8.20")] = "11-22-33-44-55-66" }, null, DateTime.Now).Count, "nessun evento ripetuto");
        var e2 = w.Update(new Dictionary<uint, string> { [I("192.168.8.20")] = "99-22-33-44-55-66" }, null, DateTime.Now);
        Eq("conflitto", e2.Single().Kind, "cambio MAC = possibile conflitto"); Eq(1, w.Conflicts().Count, "elenco conflitti");
        Eq(true, e2[0].Text.Contains("prima 11-22-33-44-55-66, ora 99-22-33-44-55-66"), "testo conflitto");
        var e3 = w.Update(null, new[] { I("192.168.8.30"), I("192.168.8.30") }, DateTime.Now);
        Eq(1, e3.Count, "nuovo dal ping"); Eq(0, w.Update(new Dictionary<uint, string> { [I("192.168.8.40")] = "00-00-00-00-00-00" }, null, DateTime.Now).Count, "MAC nullo ignorato");
        var targets = Enumerable.Range(1, 40).Select(i => I("192.168.8." + i)).ToList(); int cur = 0;
        var b1 = w.NextPingBatch(targets, ref cur, 32);
        Eq(32, b1.Count, "gruppo di ping"); Eq(false, b1.Contains(I("192.168.8.1")) || b1.Contains(I("192.168.8.20")) || b1.Contains(I("192.168.8.30")), "salta gli IP già visti");
        // 4 · controllo DHCP
        var mac = new byte[] { 0x02, 0x11, 0x22, 0x33, 0x44, 0x55 };
        var disc = DhcpCheck.BuildDiscover(0x12345678, mac);
        Eq(300, disc.Length, "DISCOVER 300 byte"); Eq((byte)1, disc[0], "op BOOTREQUEST"); Eq((byte)0x80, disc[10], "flag broadcast"); Eq((byte)0x22, disc[30], "MAC nel chaddr"); Eq((byte)1, disc[242], "tipo DISCOVER");
        var offer = (byte[])disc.Clone(); offer[0] = 2; offer[16] = 192; offer[17] = 168; offer[18] = 8; offer[19] = 150;
        int i = 240; byte[] opts = { 53, 1, 2, 54, 4, 192, 168, 8, 1, 1, 4, 255, 255, 255, 0, 3, 4, 192, 168, 8, 1, 6, 8, 1, 1, 1, 1, 8, 8, 8, 8, 51, 4, 0, 1, 81, 128, 15, 3, (byte)'l', (byte)'a', (byte)'n', 255 };
        Array.Clear(offer, 240, 60); Array.Copy(opts, 0, offer, i, opts.Length);
        var o = DhcpCheck.ParseOffer(offer, offer.Length, 0x12345678);
        Eq("192.168.8.1", o == null ? "" : Ipv4Subnet.ToIp(o.Server), "server DHCP"); Eq("192.168.8.150", o == null ? "" : Ipv4Subnet.ToIp(o.Offered), "IP offerto");
        Eq(2, o?.Dns.Count ?? 0, "DNS offerti"); Eq(86400, o?.LeaseSeconds ?? 0, "lease 1 giorno"); Eq("lan", o?.Domain ?? "", "dominio");
        Eq(true, o != null && o.Text.Contains("/24") && o.Text.Contains("gateway 192.168.8.1") && o.Text.Contains("lease 1 g 0 h"), "testo offerta");
        Eq(null, DhcpCheck.ParseOffer(offer, offer.Length, 0x1), "xid diverso ignorato");
        Eq(null, DhcpCheck.ParseOffer(disc, disc.Length, 0x12345678), "DISCOVER non è un'offerta");
        // 6 · servizi e versioni; 7 · scadenza TLS
        Eq(("OpenSSH", "8.4p1"), ServiceGuess.Guess("SSH-2.0-OpenSSH_8.4p1 Debian-5"), "OpenSSH");
        Eq(("nginx", "1.24.0"), ServiceGuess.Guess("Server nginx/1.24.0"), "nginx");
        Eq(("Dropbear", "2022.83"), ServiceGuess.Guess("SSH-2.0-dropbear_2022.83"), "Dropbear");
        Eq("uhttpd (OpenWrt)", ServiceGuess.Text("uhttpd"), "uhttpd");
        Eq(("", ""), ServiceGuess.Guess("qualcosa di ignoto"), "ignoto");
        var h = new HostResult { Ip = I("192.168.8.1"), Mac = "94-83-C4-00-00-01", Vendor = "GL Technologies", PingOk = true, Rtt = 2, Ttl = 64, HttpServer = "nginx/1.20.1" };
        h.Open.Add((22, "SSH-2.0-dropbear_2020.81")); h.Open.Add((80, "")); h.Open.Add((8443, ""));
        var sv = ServiceGuess.ForHost(h);
        Eq(3, sv.Count, "servizi dell'host (22, 80 e 8443 dall'intestazione Server)"); Eq("nginx", sv.FirstOrDefault(x => x.port == 80).product, "80 da intestazione Server");
        var now = new DateTime(2026, 12, 15);
        Eq(" · SCADUTO", ServiceGuess.TlsNote(now.AddDays(-1), now), "TLS scaduto"); Eq(" · scade tra 10 giorni", ServiceGuess.TlsNote(now.AddDays(10), now), "TLS in scadenza"); Eq("", ServiceGuess.TlsNote(now.AddDays(200), now), "TLS valido");
        // 9 · XML compatibile nmap
        var rep = new ScanReport { Range = "192.168.8.0/24", ProfileName = "Approfondita", Started = now, Duration = TimeSpan.FromSeconds(42), Scanned = 254, Hosts = new List<HostResult> { h } };
        var xml = NmapXml.Build(rep, new[] { 22, 80, 443, 8443, 8444 });
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        Eq("nmaprun", doc.Root!.Name.LocalName, "radice nmaprun");
        Eq("22,80,443,8443-8444", doc.Root.Element("scaninfo")!.Attribute("services")!.Value, "porte compatte");
        Eq(3, doc.Descendants("port").Count(), "3 porte aperte");
        Eq("Dropbear", doc.Descendants("port").First().Element("service")!.Attribute("product")!.Value, "prodotto nel servizio");
        Eq("mac", doc.Descendants("address").Last().Attribute("addrtype")!.Value, "indirizzo MAC"); Eq("94:83:C4:00:00:01", doc.Descendants("address").Last().Attribute("addr")!.Value, "MAC con due punti");
        Eq("1", doc.Descendants("hosts").First().Attribute("up")!.Value, "host up");
        // 10 · terminale identico
        var lines = TermTranscript.Clean("Router> show ip\r\n  Interface    IP      \r\n  ether1       10.0.0.1\r\n\r\n");
        Eq(3, lines.Count, "righe pulite"); Eq("  Interface    IP", lines[1], "spazi iniziali e allineamenti conservati");
        var html = TermTranscript.Html(lines, "h");
        Eq(true, html.Contains("white-space:pre") && html.Contains("  ether1       10.0.0.1") && !html.Contains("justify"), "HTML a spaziatura fissa, non giustificato");
        Eq(true, TermTranscript.Txt(lines, "h").Contains("  ether1       10.0.0.1"), "TXT identico");
        Eq(true, TermTranscript.Pdf(lines, "h").Length > 1000, "PDF del terminale");
        Eq(true, TermTranscript.FontSize(200, 770) < TermTranscript.FontSize(80, 770), "carattere ridotto per righe lunghe");
        return (ok, fail);
    }
}
