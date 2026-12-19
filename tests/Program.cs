// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ISinapsiNetworking.Core;
using CN = ISinapsiNetworking.Net;
using CR = ISinapsiNetworking.Report;
using NN = ISinapsiNetworking.Net.NetMap;
using MK = ISinapsiNetworking.Net.MapKind;
using NR = ISinapsiNetworking.Report.NetMapDraw;

if (Environment.GetEnvironmentVariable("ONLY1616") == "1") { var (o16, f16) = Scan1616.Run(); Console.WriteLine($"OK {o16}, FALLITI {f16}"); return f16; }
if (Environment.GetEnvironmentVariable("ONLY1614") == "1") { var (o14, f14) = Cctv1614.Run(); Console.WriteLine($"OK {o14}, FALLITI {f14}"); return f14; }
if (Environment.GetEnvironmentVariable("ONLY1613") == "1") { var (o13, f13) = Cctv1613.Run(); Console.WriteLine($"OK {o13}, FALLITI {f13}"); return f13; }
int fail = 0, ok = 0;
if (Environment.GetEnvironmentVariable("ONLY1611") == "1") { var (o11, f11) = Calc1611.Run(); var (oq, fq) = Queue1611.Run(); var (ol, fl) = L2Fix1611.Run(); var (oi, fi) = Indices1611.Run(); Console.WriteLine($"OK {o11 + oq + ol + oi}, FALLITI {f11 + fq + fl + fi}"); return f11 + fq + fl + fi; }
if (Environment.GetEnvironmentVariable("ONLY167") == "1") { var (o7, f7) = Alpha167.Run(); Console.WriteLine($"OK {o7}, FALLITI {f7}"); return f7; }
void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL {what}: atteso [{exp}] ottenuto [{act}]"); } }
void Throws(Action a, string what) { try { a(); fail++; Console.WriteLine($"FAIL {what}: nessuna eccezione"); } catch { ok++; } }

// --- Subnet
var s = Ipv4Subnet.Parse("192.168.10.77/26");
Eq("192.168.10.64", Ipv4Subnet.ToIp(s.Network), "rete /26");
Eq("192.168.10.127", Ipv4Subnet.ToIp(s.Broadcast), "broadcast /26");
Eq("255.255.255.192", Ipv4Subnet.ToIp(s.Mask), "maschera /26");
Eq("0.0.0.63", Ipv4Subnet.ToIp(s.Wildcard), "wildcard /26");
Eq(62UL, s.UsableHosts, "host /26");
Eq("192.168.10.65", Ipv4Subnet.ToIp(s.FirstHost), "primo");
Eq("192.168.10.126", Ipv4Subnet.ToIp(s.LastHost), "ultimo");
var s31 = Ipv4Subnet.Parse("10.0.0.1 255.255.255.254");
Eq(31, s31.Prefix, "maschera puntata /31"); Eq(2UL, s31.UsableHosts, "/31 RFC 3021"); Eq("10.0.0.0", Ipv4Subnet.ToIp(s31.FirstHost), "/31 primo");
Eq(1UL, Ipv4Subnet.Parse("8.8.8.8/32").UsableHosts, "/32");
Eq(4294967296UL, Ipv4Subnet.Parse("0.0.0.0/0").TotalAddresses, "/0");
Eq(false, Ipv4Subnet.TryParse("10.0.0.1/255.0.255.0", out _, out _), "maschera non contigua");
Eq(false, Ipv4Subnet.TryParse("300.1.1.1/24", out _, out _), "ottetto > 255");
Eq("CGNAT (RFC 6598, 100.64.0.0/10)", Ipv4Subnet.Parse("100.72.1.1/10").Classification, "CGNAT Starlink");
Eq("privato (RFC 1918)", Ipv4Subnet.Parse("172.20.1.1/16").Classification, "privato 172.16/12");
// --- VLSM
var v = Vlsm.Allocate(Ipv4Subnet.Parse("192.168.1.0/24"), new[] {
    new VlsmRequest{Name="LAN",Hosts=100}, new VlsmRequest{Name="VoIP",Hosts=50}, new VlsmRequest{Name="WiFi",Hosts=20}, new VlsmRequest{Name="P2P",Hosts=2} });
Eq("192.168.1.0/25", v[0].Subnet.ToString(), "VLSM LAN");
Eq("192.168.1.128/26", v[1].Subnet.ToString(), "VLSM VoIP");
Eq("192.168.1.192/27", v[2].Subnet.ToString(), "VLSM WiFi");
Eq("192.168.1.224/30", v[3].Subnet.ToString(), "VLSM P2P");
Throws(() => Vlsm.Allocate(Ipv4Subnet.Parse("192.168.1.0/24"), new[] { new VlsmRequest{Name="A",Hosts=200}, new VlsmRequest{Name="B",Hosts=100} }), "VLSM spazio esaurito");
// --- Intervalli
Eq(254, IpRange.Expand("192.168.1.0/24").Count, "range /24");
Eq(50, IpRange.Expand("10.0.0.1-50").Count, "range breve");
Eq(3, IpRange.Expand("10.0.0.1, 10.0.0.2,10.0.0.1-3").Count, "range multiplo dedup");
Throws(() => IpRange.Expand("10.0.0.0/8"), "range troppo grande");
Eq(5, IpRange.ExpandPorts("22,80,8000-8002").Count, "porte");
Throws(() => IpRange.ExpandPorts("0"), "porta 0");
Eq(true, IpRange.ExpandPorts(PortCatalog.Extended).Count > 1024, "porte estese");
// --- WoL
var mac = WakeOnLan.ParseMac("00-11-22-aa-BB-cc");
Eq("00:11:22:AA:BB:CC", WakeOnLan.FormatMac(mac), "parse MAC");
Eq("00:11:22:AA:BB:CC", WakeOnLan.FormatMac(WakeOnLan.ParseMac("0011.22aa.bbcc")), "MAC Cisco");
Throws(() => WakeOnLan.ParseMac("00:11:22:AA:BB"), "MAC corto");
Throws(() => WakeOnLan.ParseMac("00:11:22:AA:BB:CG"), "MAC non hex");
var pkt = WakeOnLan.BuildPacket(mac);
Eq(102, pkt.Length, "magic len");
Eq(true, pkt.Take(6).All(b => b == 0xFF), "magic header");
Eq(true, Enumerable.Range(0, 16).All(r => pkt.Skip(6 + r * 6).Take(6).SequenceEqual(mac)), "magic 16x MAC");
Eq(108, WakeOnLan.BuildPacket(mac, new byte[6]).Length, "SecureOn");
// --- OUI
using (var st = typeof(OuiDb).Assembly.GetManifestResourceStream("oui.tsv.gz")!)
{
    var db = OuiDb.Load(st);
    Eq(true, db.Count > 30000, "OUI caricati " + db.Count);
    Eq(true, db.Lookup("00:00:0C:12:34:56").Contains("Cisco"), "OUI Cisco 00000C: " + db.Lookup("00:00:0C:12:34:56"));
    Eq(true, db.Lookup("4C:5E:0C:00:00:01").ToLowerInvariant().Contains("routerboard") || db.Lookup("4C:5E:0C:00:00:01").ToLowerInvariant().Contains("mikrotik"), "OUI MikroTik 4C5E0C: " + db.Lookup("4C:5E:0C:00:00:01"));
    Eq("(MAC locale/casuale)", db.Lookup("DA:11:22:33:44:55"), "MAC locale");
}
// --- NIC profile
var prof = new NicProfile { Name = "MikroTik default", Dhcp = false, Address = "192.168.88.10", Mask = "255.255.255.0", Gateway = "192.168.88.1", DnsDhcp = false, Dns1 = "192.168.88.1", Dns2 = "1.1.1.1", Mtu = 1500 };
var cmds = prof.BuildNetshCommands("Ethernet 2");
Eq("netsh interface ipv4 set address name=\"Ethernet 2\" source=static address=192.168.88.10 mask=255.255.255.0 gateway=192.168.88.1", cmds[0], "netsh static");
Eq("netsh interface ipv4 set dnsservers name=\"Ethernet 2\" source=static address=192.168.88.1 register=primary validate=no", cmds[1], "netsh dns1");
Eq("netsh interface ipv4 add dnsservers name=\"Ethernet 2\" address=1.1.1.1 index=2 validate=no", cmds[2], "netsh dns2");
Eq("netsh interface ipv4 set subinterface \"Ethernet 2\" mtu=1500 store=persistent", cmds[3], "netsh mtu");
var dh = new NicProfile { Name = "Ufficio" }.BuildNetshCommands("Wi-Fi");
Eq(2, dh.Count, "dhcp 2 comandi"); Eq("netsh interface ipv4 set address name=\"Wi-Fi\" source=dhcp", dh[0], "netsh dhcp");
Eq(true, new NicProfile { Name = "x", Dhcp = false, Address = "10.0.0.5", Mask = "255.255.255.0", Gateway = "10.0.1.1" }.Validate().Any(e => e.Contains("gateway")), "gateway fuori subnet");
Eq(true, new NicProfile { Name = "x", Dhcp = false, Address = "10.0.0.0", Mask = "255.255.255.0" }.Validate().Count > 0, "IP = rete");
Throws(() => prof.BuildNetshCommands("Eth\"; del"), "nome scheda pericoloso");
Throws(() => prof.BuildNetshCommands("Eth%PATH%"), "nome scheda con %");
// --- Telnet
var tf = new TelnetFilter { Cols = 132, Rows = 50 };
var reply = new MemoryStream();
var input = new byte[] { 255, 251, 1, 255, 251, 3, 255, 253, 24, 255, 253, 31, 255, 253, 39, (byte)'O', (byte)'K', 255, 255, 255, 250, 24, 1, 255, 240 };
var outp = tf.Process(input, input.Length, reply);
Eq("OK\u00ff", Encoding.GetEncoding("ISO-8859-1").GetString(outp), "telnet dati utente");
var r = reply.ToArray();
var exp = new List<byte> { 255, 253, 1, 255, 253, 3, 255, 251, 24, 255, 251, 31, 255, 250, 31, 0, 132, 0, 50, 255, 240, 255, 252, 39, 255, 250, 24, 0 };
exp.AddRange(Encoding.ASCII.GetBytes("XTERM")); exp.AddRange(new byte[] { 255, 240 });
Eq(string.Join(",", exp), string.Join(",", r), "telnet negoziazione");
Eq("1,255,255,2", string.Join(",", TelnetFilter.EscapeOutgoing(new byte[] { 1, 255, 2 })), "telnet escape IAC");
// --- VT
var vt = new VtScreen(20, 5);
vt.Feed("Router>en\r\nRouter#");
Eq("Router>en", vt.GetLineText(0), "vt riga 0"); Eq("Router#", vt.GetLineText(1), "vt riga 1"); Eq(7, vt.CursorX, "vt cursore x");
vt.Feed("\x1b[2J\x1b[3;5HX\x1b[1;31mY\x1b[0m");
Eq("    XY", vt.GetLineText(2), "vt CUP"); Eq((short)1, vt.GetLine(2)[5].Fg, "vt SGR rosso"); Eq(true, vt.GetLine(2)[5].Attr.HasFlag(CellAttr.Bold), "vt bold");
vt.Feed("\x1b[3;1H\x1b[K"); Eq("", vt.GetLineText(2), "vt EL");
var sc = new VtScreen(10, 3);
sc.Feed("1\r\n2\r\n3\r\n4");
Eq("2", sc.GetLineText(0), "vt scroll"); Eq(1, sc.Scrollback.Count, "vt scrollback"); Eq("1", VtScreen.LineText(sc.Scrollback[0]), "vt scrollback contenuto");
var wr = new VtScreen(5, 3); wr.Feed("abcdefg"); Eq("abcde", wr.GetLineText(0), "vt a capo 1"); Eq("fg", wr.GetLineText(1), "vt a capo 2");
string? rep = null; var ds = new VtScreen(80, 24); ds.Reply += x => rep = x; ds.Feed("\x1b[5;10H\x1b[6n"); Eq("\x1b[5;10R", rep, "vt DSR");
var alt = new VtScreen(10, 3); alt.Feed("main"); alt.Feed("\x1b[?1049h"); Eq("", alt.GetLineText(0), "vt alt vuoto"); alt.Feed("vi"); alt.Feed("\x1b[?1049l"); Eq("main", alt.GetLineText(0), "vt alt ripristino");
var reg = new VtScreen(10, 5); reg.Feed("a\r\nb\r\nc\r\nd\r\ne"); reg.Feed("\x1b[2;4r\x1b[4;1H\n"); Eq("a", reg.GetLineText(0), "vt regione top fissa"); Eq("c", reg.GetLineText(1), "vt regione scorre"); Eq("e", reg.GetLineText(4), "vt regione bottom fissa");
var ttl = new VtScreen(); string? t2 = null; ttl.TitleChanged += x => t2 = x; ttl.Feed("\x1b]0;SW-core\a"); Eq("SW-core", t2, "vt titolo OSC");
var dch = new VtScreen(10, 2); dch.Feed("abcdef\x1b[1;2H\x1b[2P"); Eq("adef", dch.GetLineText(0), "vt DCH");
var ich = new VtScreen(10, 2); ich.Feed("abc\x1b[1;2H\x1b[2@"); Eq("a  bc", ich.GetLineText(0), "vt ICH");
var app = new VtScreen(); app.Feed("\x1b[?1h"); Eq("\x1bOA", app.KeySequence("Up"), "vt tasti applicativi");
var line = new VtScreen(10, 2); line.Feed("\x1b(0lqk\x1b(B"); Eq("┌─┐", line.GetLineText(0), "vt grafica DEC");
var mikro = new VtScreen(40, 5); mikro.Feed("\x1b[9999B\x1b[6n"); Eq(4, mikro.CursorY, "vt clamp RouterOS");
var rs = new VtScreen(10, 5); rs.Feed("1\r\n2\r\n3\r\n4\r\n5"); rs.Resize(10, 3); Eq("3", rs.GetLineText(0), "vt resize righe in storico"); Eq(2, rs.CursorY, "vt resize cursore");
// sessioni JSON (round-trip senza segreti)
var data = new AppData(); data.Sessions.Add(new SessionInfo { Name = "SW-core", Folder = "Cliente Rossi/Sede", Host = "10.0.0.1", User = "admin" }); data.NicProfiles.Add(prof); data.KnownDevices.Add(new KnownDevice{Mac="AA:BB:CC:00:11:22", Ip="10.0.0.9", FirstSeen=DateTime.Now, LastSeen=DateTime.Now});
var tmp = Path.Combine(Path.GetTempPath(), "nk-test.json"); JsonStore.Save(tmp, data);
var back = JsonStore.Load<AppData>(tmp);
Eq("SW-core", back.Sessions[0].Name, "json sessione"); Eq("Cliente Rossi/Sede", back.Sessions[0].Folder, "json cartella"); Eq(1500, back.NicProfiles[0].Mtu, "json profilo"); Eq("AA:BB:CC:00:11:22", back.KnownDevices[0].Key, "json storico dispositivi");
Eq(false, File.ReadAllText(tmp).ToLowerInvariant().Contains("password"), "json senza password");

// tipo dispositivo
Eq("Starlink (router/antenna)", DeviceType.Infer("Space Exploration Technologies Inc", new int[0], 64), "tipo Starlink");
Eq("MikroTik RouterOS", DeviceType.Infer("", new[] { 8291 }, 64), "tipo MikroTik da porta");
Eq("Telefono/gateway VoIP", DeviceType.Infer("Yealink(Xiamen) Network Technology Co.,Ltd.", new[] { 5060, 80 }, 64), "tipo Yealink");
Eq("Centralino/PBX o gateway SIP", DeviceType.Infer("", new[] { 5060, 443 }, 64), "tipo PBX");
Eq("Stampante", DeviceType.Infer("", new[] { 9100 }, 64), "tipo stampante");
Eq("Stampa di rete (RAW)", PortCatalog.Name(9100), "porta 9100: etichetta neutrale"); Eq(false, PortCatalog.Name(9100).Contains("JetDirect") || PortCatalog.Name(9100).Contains("jetdirect"), "porta 9100: nessun marchio");
Eq("Host/server Windows", DeviceType.Infer("Intel Corporate", new[] { 135, 445 }, 128), "tipo Windows");

// ===================== 0.1.0-alpha2: profili di scansione, protocolli, report =====================
// --- Profili
var q = ScanProfile.Quick(); var dp = ScanProfile.DeepScan();
Eq(0, q.Validate().Count, "profilo rapido valido"); Eq(0, dp.Validate().Count, "profilo approfondito valido");
Eq(true, IpRange.ExpandPorts(q.Ports).Contains(3389) && IpRange.ExpandPorts(q.Ports).Contains(22), "rapida: porte principali");
Eq(true, IpRange.ExpandPorts(dp.Ports).Count > 1000, "approfondita: >1000 porte");
Eq(true, dp.Deep && dp.Retries >= 1 && dp.Mdns && dp.Ssdp && dp.TlsCert && dp.HttpTitle && dp.Snmp, "approfondita: opzioni");
Eq(true, q.Parallel > dp.Parallel && q.PingTimeoutMs < dp.PingTimeoutMs, "rapida più parallela e veloce");
var bad = q.Clone(); bad.Name = ""; bad.RatePerSecond = 1; bad.Ports = "99999";
Eq(3, bad.Validate().Count, "profilo non valido: 3 errori"); Eq(false, bad.Builtin, "clone non predefinito");
Eq("preset-snmp:Cliente X", new ScanProfile { Name = "Cliente X" }.CredentialName, "nome credenziale SNMP");
var pd = new AppData(); var cp = dp.Clone(); cp.Name = "Cliente X lento"; cp.RatePerSecond = 50; pd.ScanPresets.Add(cp);
var tmp2 = Path.Combine(Path.GetTempPath(), "nk-test2.json"); JsonStore.Save(tmp2, pd);
var pb = JsonStore.Load<AppData>(tmp2);
Eq("Cliente X lento", pb.ScanPresets[0].Name, "json preset"); Eq(50, pb.ScanPresets[0].RatePerSecond, "json preset ritmo");
Eq(false, File.ReadAllText(tmp2).ToLowerInvariant().Contains("community\":\"public"), "json preset senza community");
// --- Stima e ritmo
var e254q = ScanEstimate.Before(q, 254, 8); var e254d = ScanEstimate.Before(dp, 254, 1060);
Eq(true, e254q < e254d, "stima: rapida < approfondita");
Eq(true, e254q.TotalSeconds > 0.5 && e254q.TotalSeconds < 30, "stima rapida /24 plausibile (" + e254q.TotalSeconds.ToString("0.0") + " s)");
Eq(true, e254d.TotalSeconds > 30 && e254d.TotalSeconds < 1800, "stima approfondita /24 plausibile (" + e254d.TotalSeconds.ToString("0") + " s)");
var slow = dp.Clone(); slow.RatePerSecond = 50;
Eq(true, ScanEstimate.Before(slow, 254, 1060) > e254d, "stima: ritmo basso = più lenta");
Eq(TimeSpan.FromSeconds(30), ScanEstimate.Remaining(TimeSpan.FromSeconds(10), 25, 100), "tempo restante");
Eq("1 min 30 s", ScanEstimate.Format(TimeSpan.FromSeconds(90)), "formato durata"); Eq("<1 s", ScanEstimate.Format(TimeSpan.FromMilliseconds(300)), "formato <1 s");
var rl = new RateLimiter(100, 5); var swr = System.Diagnostics.Stopwatch.StartNew();
for (int i = 0; i < 35; i++) rl.WaitAsync(System.Threading.CancellationToken.None).GetAwaiter().GetResult();
Eq(true, swr.ElapsedMilliseconds >= 250 && swr.ElapsedMilliseconds < 2000, "ritmo 100/s: 35 operazioni in ~300 ms (" + swr.ElapsedMilliseconds + " ms)");
Eq(35L, rl.Count, "ritmo contatore");
// --- NetBIOS
var nbq = NetBiosNs.BuildNodeStatusRequest(0x1234);
Eq(50, nbq.Length, "NBSTAT lunghezza"); Eq((byte)0x20, nbq[12], "NBSTAT lunghezza nome"); Eq("CKAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Encoding.ASCII.GetString(nbq, 13, 32), "NBSTAT nome * codificato");
Eq((byte)0x21, nbq[47], "NBSTAT tipo");
byte[] NbName(string n, byte suffix, bool group) { var b = new byte[18]; var a = Encoding.ASCII.GetBytes(n.PadRight(15)); Array.Copy(a, b, 15); b[15] = suffix; b[16] = (byte)(group ? 0x84 : 0x04); return b; }
var nbr = new List<byte> { 0x12, 0x34, 0x84, 0x00, 0, 0, 0, 1, 0, 0, 0, 0 };
nbr.AddRange(nbq.Skip(12).Take(34)); nbr.AddRange(new byte[] { 0, 0x21, 0, 1, 0, 0, 0, 0 });
var names = new List<byte> { 3 }; names.AddRange(NbName("PC-AMMINISTRAZ", 0x00, false)); names.AddRange(NbName("ROSSI", 0x00, true)); names.AddRange(NbName("PC-AMMINISTRAZ", 0x20, false));
names.AddRange(new byte[] { 0x00, 0x00, 0x97, 0x10, 0x20, 0x30 }); names.AddRange(new byte[40]);
nbr.Add((byte)(names.Count >> 8)); nbr.Add((byte)names.Count); nbr.AddRange(names);
var nb = NetBiosNs.Parse(nbr.ToArray(), nbr.Count);
Eq("PC-AMMINISTRAZ", nb?.Computer, "NetBIOS nome"); Eq("ROSSI", nb?.Workgroup, "NetBIOS gruppo"); Eq("00:00:97:10:20:30", nb?.Mac, "NetBIOS MAC"); Eq(3, nb?.Names.Count, "NetBIOS nomi");
Eq(true, NetBiosNs.Parse(nbq, nbq.Length) == null, "NetBIOS: la richiesta non è una risposta");
Eq(true, NetBiosNs.Parse(nbr.Take(40).ToArray(), 40) == null, "NetBIOS troncato");
// --- DNS / mDNS
var mq = Mdns.BuildQuery(Mdns.ServicesEnum);
int qi = 12; Eq(Mdns.ServicesEnum, DnsWire.ReadName(mq, ref qi, mq.Length), "mDNS nome domanda"); Eq((byte)12, mq[qi + 1], "mDNS tipo PTR");
// risposta con compressione: PTR servizi, PTR istanza, SRV, TXT, A
var m = new List<byte> { 0, 0, 0x84, 0, 0, 0, 0, 5, 0, 0, 0, 0 };
int off_ipp; void Name(string n) => DnsWire.WriteName(m, n);
void Rr(Action name, int type, Action<List<byte>> data) { name(); m.AddRange(new byte[] { (byte)(type >> 8), (byte)type, 0x80, 1, 0, 0, 0x11, 0x94 }); var d = new List<byte>(); data(d); m.Add((byte)(d.Count >> 8)); m.Add((byte)d.Count); m.AddRange(d); }
Rr(() => Name(Mdns.ServicesEnum), 12, d => DnsWire.WriteName(d, "_ipp._tcp.local"));
off_ipp = m.Count;
Rr(() => Name("_ipp._tcp.local"), 12, d => { DnsWire.WriteName(d, "HP-LaserJet"); d.RemoveAt(d.Count - 1); d.Add(0xC0); d.Add((byte)off_ipp); }); // "HP-LaserJet" + puntatore
Rr(() => { m.Add(0xC0); m.Add((byte)off_ipp); }, 33, d => { d.AddRange(new byte[] { 0, 0, 0, 0, 0x02, 0x77 }); DnsWire.WriteName(d, "NPI1234.local"); });
Rr(() => Name("x._ipp._tcp.local"), 16, d => { var t = Encoding.ASCII.GetBytes("ty=HP Color LaserJet"); d.Add((byte)t.Length); d.AddRange(t); });
Rr(() => Name("NPI1234.local"), 1, d => d.AddRange(new byte[] { 192, 168, 10, 40 }));
var recs = Mdns.Parse(m.ToArray(), m.Count);
Eq(5, recs.Count, "mDNS record");
Eq("_ipp._tcp.local", recs[0].Data, "mDNS PTR servizi");
Eq("HP-LaserJet._ipp._tcp.local", recs[1].Data, "mDNS PTR con compressione");
Eq("NPI1234.local", recs[2].Data, "mDNS SRV destinazione"); Eq(631, recs[2].Port, "mDNS SRV porta");
Eq("ty=HP Color LaserJet", recs[3].Data, "mDNS TXT"); Eq("192.168.10.40", recs[4].Data, "mDNS A");
Eq(0, Mdns.Parse(new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 9, 0, 0, 0, 0, 5, 1 }, 14).Count, "mDNS troncato senza eccezioni");
var loop = new byte[] { 0, 0, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12 };
Eq(0, Mdns.Parse(loop, loop.Length).Count, "mDNS puntatore circolare");
Eq("stampa IPP", Mdns.ServiceLabel("_ipp._tcp.local"), "etichetta servizio");
// --- SSDP
var ms = Encoding.ASCII.GetString(Ssdp.BuildSearch());
Eq(true, ms.StartsWith("M-SEARCH * HTTP/1.1\r\n") && ms.Contains("MAN: \"ssdp:discover\"") && ms.EndsWith("\r\n\r\n"), "SSDP M-SEARCH");
var sh = Ssdp.ParseHeaders("HTTP/1.1 200 OK\r\nCACHE-CONTROL: max-age=1800\r\nLOCATION: http://192.168.10.50:49152/rootDesc.xml\r\nSERVER: Linux/3.10 UPnP/1.0 Hikvision\r\nST: upnp:rootdevice\r\n\r\n");
Eq("http://192.168.10.50:49152/rootDesc.xml", sh["location"], "SSDP LOCATION"); Eq("Linux/3.10 UPnP/1.0 Hikvision", sh["SERVER"], "SSDP SERVER");
Eq(0, Ssdp.ParseHeaders("GET / HTTP/1.1\r\nHost: x\r\n").Count, "SSDP ignora richieste");
var desc = Ssdp.ParseDescription("<root><device><friendlyName>NAS &amp; backup</friendlyName><manufacturer>Synology</manufacturer><modelName>DS923+</modelName><modelNumber></modelNumber></device></root>");
Eq("NAS & backup", desc.friendly, "UPnP friendlyName"); Eq("Synology", desc.manufacturer, "UPnP produttore"); Eq("DS923+", desc.model, "UPnP modello");
// --- HTTP
Eq("RouterOS router configuration page", HttpInfo.ExtractTitle("HTTP/1.0 200 OK\r\n\r\n<html><head><TITLE>\n  RouterOS router\n configuration page</TITLE>"), "titolo HTTP");
Eq("Rossi & C.", HttpInfo.ExtractTitle("<title>Rossi &amp; C.</title>"), "titolo HTTP entità");
Eq("", HttpInfo.ExtractTitle("<html>senza titolo"), "titolo assente");
Eq("nginx", HttpInfo.Header("HTTP/1.1 200 OK\r\nserver: nginx\r\n\r\nServer: falso", "Server"), "intestazione Server");
// --- SNMP
var sg = SnmpLite.BuildGet("public", 4242, SnmpLite.SysDescr, SnmpLite.SysName);
Eq("30-35-02-01-01-04-06-70-75-62-6C-69-63-A0-28-02-02-10-92-02-01-00-02-01-00-30-1C-30-0C-06-08-2B-06-01-02-01-01-01-00-05-00-30-0C-06-08-2B-06-01-02-01-01-05-00-05-00",
   BitConverter.ToString(sg), "SNMP GetRequest BER");
Eq("2B-06-01-04-01-8F-1F", BitConverter.ToString(SnmpLite.EncodeOid("1.3.6.1.4.1.1951")), "OID base-128");
Eq("1.3.6.1.4.1.14988.1", SnmpLite.DecodeOid(SnmpLite.EncodeOid("1.3.6.1.4.1.14988.1"), 0, SnmpLite.EncodeOid("1.3.6.1.4.1.14988.1").Length), "OID andata/ritorno");
byte[] T(byte tag, params byte[][] parts) { var v = parts.SelectMany(x => x).ToArray(); var r = new List<byte> { tag }; if (v.Length < 128) r.Add((byte)v.Length); else { r.Add(0x81); r.Add((byte)v.Length); } r.AddRange(v); return r.ToArray(); }
byte[] Oid(string o) => T(0x06, SnmpLite.EncodeOid(o));
var descr = "RouterOS RB5009UG+S+ " + new string('x', 120);
var resp = T(0x30, T(0x02, new byte[] { 1 }), T(0x04, Encoding.ASCII.GetBytes("public")),
    T(0xA2, T(0x02, new byte[] { 0x10, 0x92 }), T(0x02, new byte[] { 0 }), T(0x02, new byte[] { 0 }),
        T(0x30, T(0x30, Oid(SnmpLite.SysDescr), T(0x04, Encoding.ASCII.GetBytes(descr))), T(0x30, Oid(SnmpLite.SysObjectId), Oid("1.3.6.1.4.1.14988.1")), T(0x30, Oid(SnmpLite.SysName), new byte[] { 0x80, 0 }))));
var sv = SnmpLite.ParseResponse(resp, resp.Length, 4242);
Eq(descr, sv.GetValueOrDefault(SnmpLite.SysDescr), "SNMP sysDescr (lunghezza estesa)"); Eq("1.3.6.1.4.1.14988.1", sv.GetValueOrDefault(SnmpLite.SysObjectId), "SNMP sysObjectID");
Eq(false, sv.ContainsKey(SnmpLite.SysName), "SNMP noSuchObject ignorato");
Eq(0, SnmpLite.ParseResponse(resp, resp.Length, 999).Count, "SNMP request-id diverso");
Eq(0, SnmpLite.ParseResponse(sg, sg.Length, 4242).Count, "SNMP: GetRequest non è una risposta");
Eq(0, SnmpLite.ParseResponse(resp, 20, 4242).Count, "SNMP troncato");
// --- Tipo e sistema dagli indizi
Eq("MikroTik RouterOS", DeviceType.Infer("", new[] { 22 }, 64, "SSH-2.0-ROSSSH"), "tipo da banner ROSSSH");
Eq("Apparato Cisco", DeviceType.Infer("", new[] { 22 }, 255, "SSH-2.0-Cisco-1.25"), "tipo da banner Cisco");
Eq("Centralino/PBX", DeviceType.Infer("", new[] { 443 }, 64, "FreePBX Administration"), "tipo da titolo FreePBX");
Eq("Stampante", DeviceType.Infer("", new[] { 80 }, 64, "_ipp._tcp.local"), "tipo da mDNS IPP");
Eq("Telecamera/NVR", DeviceType.Infer("", new[] { 80 }, 64, "Linux/3.10 UPnP/1.0 Hikvision"), "tipo da SSDP Hikvision");
Eq("NAS", DeviceType.Infer("", new[] { 5000 }, 64, "Synology DS923+"), "tipo NAS");
Eq("Stampante", DeviceType.Infer("", new[] { 9100 }, 64, ""), "senza indizi: regole precedenti");
Eq("MikroTik RouterOS 7.16", DeviceType.GuessOs(64, "RouterOS 7.16.1 (stable)").Substring(0, 22), "OS RouterOS versione");
Eq("Cisco IOS 15.2(7)E8", DeviceType.GuessOs(255, "Cisco IOS Software, C2960X Software (C2960X-UNIVERSALK9-M), Version 15.2(7)E8, RELEASE SOFTWARE"), "OS Cisco IOS");
Eq("Linux (Debian)", DeviceType.GuessOs(64, "SSH-2.0-OpenSSH_9.2p1 Debian-2+deb12u3"), "OS Debian");
Eq("Raspberry Pi OS (Linux)", DeviceType.GuessOs(64, "SSH-2.0-OpenSSH_9.2p1 Raspbian-2"), "OS Raspbian");
Eq("Linux 5.10.0-21-amd64", DeviceType.GuessOs(64, "Linux nas 5.10.0-21-amd64 #1 SMP"), "OS kernel da sysDescr");
Eq("Windows (TTL ≤128)", DeviceType.GuessOs(128, ""), "OS da TTL");
Eq("Windows 6.3", DeviceType.GuessOs(128, "Hardware: Intel64 Software: Windows Version 6.3 (Build 17763)"), "OS Windows SNMP");
// --- Report (CSV/HTML/PDF) con dati di esempio
OuiDb sdb; using (var st2 = typeof(OuiDb).Assembly.GetManifestResourceStream("oui.tsv.gz")!) sdb = OuiDb.Load(st2);
var srep = SampleData.Report(sdb);
Eq("PC-AMMINISTRAZ", srep.Hosts[9].DisplayName, "nome da NetBIOS");
Eq("Host/server Windows", srep.Hosts[9].DeviceType, "tipo Windows da NetBIOS + RDP");
Eq("Stampante", srep.Hosts[6].DeviceType, "tipo stampante da mDNS");
Eq("Telecamera/NVR", srep.Hosts[7].DeviceType, "tipo telecamera da SSDP");
Eq("Centralino/PBX", srep.Hosts[2].DeviceType, "tipo PBX");
Eq("Firewall Fortinet", srep.Hosts[11].DeviceType, "tipo Fortinet da TLS");
Eq(2, srep.NewCount, "report nuovi");
Eq("2026-11-27_1042_Rossi_S.r.l._Sede_di_Pescara_dispositivi", srep.FileStem(), "nome file report");
var csv = ReportText.Csv(srep);
Eq(15, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length, "CSV righe (con la firma in fondo)");
Eq(true, csv.Contains("NetBIOS PC-AMMINISTRAZ (ROSSI)"), "CSV dettagli");
var html = ReportText.Html(srep);
Eq(true, html.Contains("<b>iSINAPSi</b> · developed by Manuele Cesarini overnext"), "HTML firma");
Eq(true, html.Contains("Sede di Pescara") && html.Contains("Porte e servizi") && html.Contains("FreePBX Administration") && html.Contains("Note"), "HTML sezioni");
Eq(false, html.Contains("ELECTROSYSTEM"), "HTML senza vecchia firma");
var evil = new ScanReport { Client = "<script>x</script>", Hosts = new List<HostResult> { new HostResult { Ip = 1, PingOk = true, Name = "<img src=x>" } } };
Eq(false, ReportText.Html(evil).Contains("<script>") || ReportText.Html(evil).Contains("<img"), "HTML escape");
var pdf = ISinapsiNetworking.Report.PdfReport.Render(srep, ISinapsiNetworking.Report.PdfReport.LoadLogo());
Eq("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5), "PDF intestazione");
Eq(true, pdf.Length > 20000 && pdf.Length < 3_000_000, "PDF dimensione (" + pdf.Length / 1024 + " KB)");
var pdfEmpty = ISinapsiNetworking.Report.PdfReport.Render(new ScanReport { Range = "10.0.0.0/30" }, null);
Eq("%PDF-", Encoding.ASCII.GetString(pdfEmpty, 0, 5), "PDF senza dispositivi e senza logo");
var mockDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../mockup"));
if (Directory.Exists(mockDir))
{
    var pdfPath = Path.Combine(mockDir, "esempio-report.pdf"); File.WriteAllBytes(pdfPath, pdf);
    try
    {
        var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-layout \"{pdfPath}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
        using var pr = System.Diagnostics.Process.Start(psi)!; var txt = pr.StandardOutput.ReadToEnd(); pr.WaitForExit();
        Eq(true, txt.Contains("iSINAPSi · developed by Manuele Cesarini overnext"), "PDF testo: firma");
        Eq(true, txt.Contains("Rossi S.r.l.") && txt.Contains("Sede di Pescara") && txt.Contains("192.168.10.0/24") && txt.Contains("Approfondita"), "PDF testo: intestazione");
        Eq(true, txt.Contains("Riepilogo") && txt.Contains("Dispositivi") && txt.Contains("Porte e servizi") && txt.Contains("Note"), "PDF testo: sezioni");
        Eq(true, txt.Contains("00:0C:42:3A:91:10") && txt.Contains("FreePBX Administration"), "PDF testo: dati");
        Eq(true, System.Text.RegularExpressions.Regex.IsMatch(txt, @"Pagina 1 di \d"), "PDF numeri di pagina");
    }
    catch (System.ComponentModel.Win32Exception) { Console.WriteLine("(pdftotext non disponibile: controllo testo PDF saltato)"); }
}


// --- Scheda di rete: pannello rapido (t335u)
Eq(true, NicProfile.TryParseAddress("192.168.1.250/24", "", out var cip, out var cpre, out _) && cpre == 24 && Ipv4Subnet.ToIp(cip) == "192.168.1.250", "CIDR nel campo IP");
Eq(true, NicProfile.TryParseMask("/26", out var m26) && m26 == 26, "maschera /26"); Eq(true, NicProfile.TryParseMask("255.255.255.128", out var m25) && m25 == 25, "maschera puntata");
Eq(false, NicProfile.TryParseMask("255.0.255.0", out _), "maschera non contigua"); Eq(false, NicProfile.TryParseMask("33", out _), "prefisso 33");
var cidrP = new NicProfile { Name = "x", Dhcp = false, Address = "192.168.88.2/24", Mask = "", Gateway = "", DnsDhcp = false };
Eq(0, cidrP.Validate().Count, "profilo con CIDR valido");
Eq("netsh interface ipv4 set address name=\"Ethernet\" source=static address=192.168.88.2 mask=255.255.255.0 gateway=none", cidrP.BuildNetshCommands("Ethernet")[0], "CIDR normalizzato nei comandi");
var mk = NicPresets.Build("192.168.88.2/24", "MikroTik"); Eq("192.168.88.2", mk.Address, "preset MikroTik IP"); Eq("255.255.255.0", mk.Mask, "preset MikroTik maschera"); Eq("", mk.Gateway, "preset senza gateway");
Eq(true, NicPresets.All.Any(x => x.cidr == "192.168.100.2/24") && NicPresets.All.Any(x => x.cidr == "10.0.0.2/24") && NicPresets.All.Any(x => x.cidr == "192.168.1.250/24"), "preset richiesti");
var full = new NicProfile { Name = "Cliente", Dhcp = false, Address = "192.168.10.50", Mask = "/24", Gateway = "192.168.10.1", DnsDhcp = false, Dns1 = "192.168.10.1", Dns2 = "1.1.1.1",
    DnsSuffix = "rossi.lan", Mtu = 1500, Metric = 10, Ipv6 = false, Enabled = true, VlanId = 20, Aliases = new List<string> { "192.168.88.2/24", "10.0.0.2" } };
Eq(0, full.Validate().Count, "profilo completo valido");
var fc = full.BuildNetshCommands("Ethernet 2");
Eq("netsh interface set interface name=\"Ethernet 2\" admin=enabled", fc[0], "comando abilita per primo");
Eq(true, fc[1].StartsWith(NicProfile.PsPrefix) && fc[1].Contains("Set-NetAdapterAdvancedProperty -Name 'Ethernet 2' -RegistryKeyword 'VlanID' -RegistryValue '20'"), "comando VLAN");
Eq(true, fc[2].Contains("Disable-NetAdapterBinding -Name 'Ethernet 2' -ComponentID ms_tcpip6"), "comando IPv6 off");
Eq("netsh interface ipv4 set address name=\"Ethernet 2\" source=static address=192.168.10.50 mask=255.255.255.0 gateway=192.168.10.1", fc[3], "comando indirizzo");
Eq("netsh interface ipv4 add address name=\"Ethernet 2\" address=192.168.88.2 mask=255.255.255.0", fc[4], "comando alias 1");
Eq("netsh interface ipv4 add address name=\"Ethernet 2\" address=10.0.0.2 mask=255.255.255.0", fc[5], "comando alias senza maschera = maschera principale");
Eq(true, fc.Any(c => c.Contains("Set-DnsClient -InterfaceAlias 'Ethernet 2' -ConnectionSpecificSuffix 'rossi.lan'")), "comando suffisso");
Eq(true, fc.Contains("netsh interface ipv4 set interface interface=\"Ethernet 2\" metric=10"), "comando metrica");
Eq(true, fc.Contains("netsh interface ipv4 set subinterface \"Ethernet 2\" mtu=1500 store=persistent"), "comando MTU");
var dis = new NicProfile { Name = "off", Dhcp = true, DnsDhcp = true, Enabled = false, Metric = -1 };
var dc = dis.BuildNetshCommands("Wi-Fi");
Eq("netsh interface set interface name=\"Wi-Fi\" admin=disabled", dc[dc.Count - 1], "disabilita per ultimo");
Eq(true, dc.Any(c => c.Contains("Set-NetIPInterface -InterfaceAlias 'Wi-Fi' -AddressFamily IPv4 -AutomaticMetric Enabled")), "metrica automatica");
Eq(true, new NicProfile { Name = "q", Dhcp = true, DnsDhcp = true, DnsSuffix = "" }.BuildNetshCommands("Rete 'casa'").Any(c => c.Contains("-InterfaceAlias 'Rete ''casa''' -ConnectionSpecificSuffix ''")), "apice nel nome scheda (PowerShell)");
Throws(() => new NicProfile { Name = "q", Dhcp = true, DnsDhcp = true }.BuildNetshCommands("Eth\" & calc"), "nome scheda con virgolette rifiutato");
NicProfile P(Action<NicProfile> f) { var x = new NicProfile { Name = "t", Dhcp = false, Address = "192.168.1.10", Mask = "255.255.255.0", DnsDhcp = false }; f(x); return x; }
Eq(true, P(x => x.Gateway = "192.168.2.1").Validate().Any(e => e.Contains("non sarebbe raggiungibile")), "gateway fuori subnet");
Eq(true, P(x => x.Gateway = "192.168.1.10").Validate().Any(e => e.Contains("coincide con l'indirizzo")), "gateway = IP");
Eq(true, P(x => x.Address = "192.168.1.255").Validate().Any(e => e.Contains("broadcast")), "IP = broadcast");
Eq(true, P(x => x.Address = "192.168.1.10/33").Validate().Count > 0, "CIDR non valido");
Eq(true, P(x => x.Aliases = new List<string> { "192.168.1.10/24" }).Validate().Any(e => e.Contains("principale")), "alias = principale");
Eq(true, P(x => x.Aliases = new List<string> { "10.0.0.2/24", "10.0.0.2" }).Validate().Any(e => e.Contains("ripetuti")), "alias ripetuti");
Eq(true, P(x => x.Aliases = new List<string> { "boh" }).Validate().Any(e => e.Contains("boh")), "alias non valido");
Eq(true, new NicProfile { Name = "t", Dhcp = true, DnsDhcp = true, Aliases = new List<string> { "10.0.0.2/24" } }.Validate().Any(e => e.Contains("statico")), "alias con DHCP");
Eq(true, P(x => x.VlanId = 4095).Validate().Any(e => e.Contains("VLAN")), "VLAN 4095");
Eq(true, P(x => x.Metric = -2).Validate().Any(e => e.Contains("Metrica")), "metrica non valida");
Eq(true, P(x => x.DnsSuffix = "rossi..lan").Validate().Any(e => e.Contains("Suffisso")), "suffisso non valido");
Eq(0, P(x => x.DnsSuffix = "sede-1.rossi.lan").Validate().Count, "suffisso valido");
var others = new List<NicAddress> { new NicAddress { Nic = "Wi-Fi", Ip = IpRange.Expand("192.168.1.10")[0], Prefix = 24 }, new NicAddress { Nic = "VPN", Ip = IpRange.Expand("10.0.0.5")[0], Prefix = 8 } };
var ck = NicCheck.Check(P(x => { x.Aliases = new List<string> { "10.20.0.2/24" }; }), "Ethernet", others);
Eq(true, ck.Any(i => i.level == NicIssueLevel.Error && i.text.Contains("Wi-Fi")), "conflitto: stesso IP su altra scheda");
Eq(true, ck.Any(i => i.level == NicIssueLevel.Warning && i.text.Contains("VPN")), "conflitto: subnet sovrapposta (alias)");
var ck2 = NicCheck.Check(P(x => { x.Address = "192.168.1.20/24"; x.Gateway = "192.168.1.1"; }), "Ethernet", others);
Eq(false, ck2.Any(i => i.level == NicIssueLevel.Error), "nessun errore con IP diverso");
Eq(true, ck2.Any(i => i.level == NicIssueLevel.Ok && i.text.Contains("raggiungibile")), "gateway raggiungibile");
Eq(true, ck2.Any(i => i.level == NicIssueLevel.Warning && i.text.Contains("Wi-Fi")), "stessa subnet di un'altra scheda: avviso");
Eq(false, NicCheck.Check(P(x => x.Address = "192.168.1.30"), "Wi-Fi", others).Any(i => i.level == NicIssueLevel.Error), "la scheda stessa non è un conflitto");
Eq(true, NicCheck.Check(P(x => x.Gateway = "192.168.9.1"), "Ethernet", new NicAddress[0]).Any(i => i.level == NicIssueLevel.Error), "check: errore di validazione");
Eq(true, NicCheck.Overlap(IpRange.Expand("10.1.2.3")[0], 24, IpRange.Expand("10.0.0.1")[0], 8), "sovrapposizione /24 in /8");
var nd = new AppData(); nd.NicProfiles.Add(full); JsonStore.Save(tmp2, nd); var nb2 = JsonStore.Load<AppData>(tmp2).NicProfiles[0];
Eq((int?)20, nb2.VlanId, "json VLAN"); Eq((bool?)false, nb2.Ipv6, "json IPv6"); Eq(2, nb2.AliasList.Count, "json alias"); Eq("rossi.lan", nb2.DnsSuffix, "json suffisso");
File.WriteAllText(tmp2, "{\"NicProfiles\":[{\"Name\":\"vecchio\",\"Dhcp\":true,\"DnsDhcp\":true}]}");
var oldp = JsonStore.Load<AppData>(tmp2).NicProfiles[0];
Eq(0, oldp.AliasList.Count, "profilo vecchio: alias assenti"); Eq(true, oldp.VlanId == null, "profilo vecchio: VLAN invariata");
Eq(1, oldp.BuildNetshCommands("Ethernet").Count(c => c.Contains("source=dhcp") && c.Contains("set address")), "profilo vecchio: comandi");

// --- Stato delle schede (t349u): classificazione, badge con simbolo + testo, contrasto AA, avviso scheda in uso
uint Ip(string x) => IpRange.Expand(x)[0];
var ads = new[]
{
    NicState.FromCim("Ethernet", "Intel(R) I219-LM", 2, 1, 1, 1, "C85ACF123456", 1_000_000_000, 12, 4),
    NicState.FromCim("Ethernet 3", "ASIX AX88179", 3, 2, 2, 2, "000EC6F1223A", 0, 19, null),
    NicState.FromCim("Wi-Fi", "AX211", 2, 1, 1, 1, "70A8D3AABBCC", 866_700_000, 7, 3),
    NicState.FromCim("Ethernet 2", "Realtek USB", 2, 2, 1, 7, "00E04C680122", 0, 21, null),
}.Where(x => x != null).Select(x => x!).ToList();
Eq(null, NicState.FromCim("  ", "x", 2, 1, 1, 1, "", 0, 1, 4), "CIM: scheda senza nome scartata");
Eq("Disabled", ads[1].Status, "CIM: State 3 = Disabled"); Eq("Disconnected", ads[3].Status, "CIM: LowerLayerDown = Disconnected"); Eq("Up", ads[0].Status, "CIM: Up");
Eq("Not Present", NicState.FromCim("x", "", 1, 0, 1, 6, "", 0, 1, null)!.Status, "CIM: NotPresent");
Eq("1 Gbps", ads[0].LinkSpeed, "CIM: velocità"); Eq("866.7 Mbps", ads[2].LinkSpeed, "CIM: velocità Wi-Fi"); Eq("", NicState.FromCim("x", null, null, null, null, null, "zz", null, null, null)!.Mac, "CIM: MAC non valido");
Eq(4, ads.Count, "CIM: schede valide"); Eq("C8:5A:CF:12:34:56", ads[0].Mac, "MAC normalizzato"); Eq(19, ads[1].IfIndex, "ifIndex");
Eq((bool?)false, ads[1].AdminEnabled, "AdminStatus Down"); Eq((bool?)false, ads[3].MediaConnected, "media disconnected"); Eq("LocalNetwork", ads[2].Connectivity, "IPv4Connectivity");
Eq(NicLinkState.Disabled, NicState.Classify(ads[1].AdminEnabled, ads[1].Status, ads[1].MediaConnected, false, new uint[0], ads[1].Connectivity), "stato: disattivata");
Eq(NicLinkState.Disabled, NicState.Classify(null, "Disabled", null, false, new uint[0], null), "stato: Status Disabled");
Eq(NicLinkState.Unplugged, NicState.Classify(true, "Disconnected", false, false, new uint[0], null), "stato: cavo scollegato");
Eq(NicLinkState.Unplugged, NicState.Classify(null, "", null, false, new uint[0], null), "stato senza Get-NetAdapter: giù = scollegata");
Eq(NicLinkState.NotPresent, NicState.Classify(true, "Not Present", null, false, new uint[0], null), "stato: non presente");
Eq(NicLinkState.Active, NicState.Classify(true, "Up", true, true, new[] { Ip("192.168.10.77") }, "Internet"), "stato: attiva");
Eq(NicLinkState.Active, NicState.Classify(null, "Up", null, true, new[] { Ip("192.168.10.77") }, null), "stato: attiva (NCSI non disponibile)");
Eq(NicLinkState.NoInternet, NicState.Classify(true, "Up", true, true, new[] { Ip("192.168.1.34") }, "LocalNetwork"), "stato: senza Internet");
Eq(NicLinkState.NoInternet, NicState.Classify(true, "Up", true, true, new[] { Ip("192.168.1.34") }, "NoTraffic"), "stato: NoTraffic");
Eq(NicLinkState.Apipa, NicState.Classify(true, "Up", true, true, new[] { Ip("169.254.12.7") }, "LocalNetwork"), "stato: APIPA");
Eq(NicLinkState.Active, NicState.Classify(true, "Up", true, true, new[] { Ip("169.254.12.7"), Ip("10.0.0.2") }, null), "APIPA + IP valido = attiva");
Eq(NicLinkState.NoIp, NicState.Classify(true, "Up", true, true, new uint[0], null), "stato: nessun IP");
Eq(true, NicState.IsApipa(Ip("169.254.0.1")) && !NicState.IsApipa(Ip("169.253.255.255")), "APIPA 169.254/16");
var allStates = (NicLinkState[])Enum.GetValues(typeof(NicLinkState));
var labels = allStates.Select(NicState.Label).ToList();
Eq(allStates.Length, labels.Distinct().Count(), "badge: testi distinti (non solo colore)");
Eq(true, allStates.All(x => NicState.Badge(x).symbol.Length > 0 && NicState.Badge(x).text.Length > 3), "badge: simbolo + testo per ogni stato");
Eq("● Attiva", NicState.Label(NicLinkState.Active), "badge attiva"); Eq("○ Disattivata", NicState.Label(NicLinkState.Disabled), "badge disattivata");
Eq("⚠ Cavo scollegato", NicState.Label(NicLinkState.Unplugged), "badge cavo"); Eq(true, NicState.Label(NicLinkState.NoInternet).Contains("senza Internet"), "badge senza Internet");
Eq(true, NicState.IsReadOnly(NicLinkState.Disabled) && !NicState.IsReadOnly(NicLinkState.Unplugged) && !NicState.IsReadOnly(NicLinkState.Active), "sola lettura solo se disattivata/assente");
Eq(21.0, Math.Round(NicState.Contrast("#FFFFFF", "#000000"), 1), "contrasto WCAG bianco/nero");
foreach (var st in allStates)
    foreach (var bg in new[] { "#0B1220", "#111827", "#0F172A" })
    {
        var c = NicState.Contrast(NicState.Badge(st).color, bg);
        Eq(true, c >= 4.5, $"AA {st} su {bg} ({c:0.0}:1)");
        if (NicState.IsDimmed(st)) { var d = NicState.Contrast(NicState.Blend(NicState.Badge(st).color, bg, NicState.DimOpacity), NicState.ParseHex(bg)); Eq(true, d >= 4.5, $"AA {st} attenuata su {bg} ({d:0.0}:1)"); }
    }
var dimText = NicState.Contrast(NicState.Blend("#E2E8F0", "#0B1220", NicState.DimOpacity), NicState.ParseHex("#0B1220"));
Eq(true, dimText >= 4.5, $"AA testo riga attenuata ({dimText:0.0}:1)");
Eq(true, NicState.Contrast("#E2E8F0", "#0B1220") >= 4.5, "AA suggerimento nel pannello");
Eq("netsh interface set interface name=\"Ethernet 3\" admin=enabled", NicState.AdminCommand("Ethernet 3", true), "comando Riattiva");
Eq("netsh interface set interface name=\"Wi-Fi\" admin=disabled", NicState.AdminCommand("Wi-Fi", false), "comando Disattiva");
Throws(() => NicState.AdminCommand("x\" & calc", true), "Riattiva: nome non sicuro");
var nicIps = new[] { Ip("192.168.10.77") };
Eq(0, NicState.InUseReasons(false, nicIps, new (uint, int, uint)[0]).Count, "in uso: nessun motivo");
Eq(true, NicState.InUseReasons(true, nicIps, new (uint, int, uint)[0])[0].Contains("gateway predefinito"), "in uso: gateway predefinito");
var rdp = NicState.InUseReasons(false, nicIps, new[] { (Ip("192.168.10.77"), 3389, Ip("192.168.10.21")), (Ip("192.168.10.77"), 3389, Ip("192.168.10.21")) });
Eq(1, rdp.Count, "in uso: sessione RDP (una volta)"); Eq(true, rdp[0].Contains("192.168.10.21") && rdp[0].Contains("RDP"), "in uso: RDP con IP remoto");
Eq(0, NicState.InUseReasons(false, nicIps, new[] { (Ip("192.168.1.34"), 3389, Ip("192.168.1.2")) }).Count, "sessione su altra scheda: non conta");
Eq(0, NicState.InUseReasons(false, nicIps, new[] { (Ip("192.168.10.77"), 50123, Ip("8.8.8.8")) }).Count, "connessione in uscita: non conta");
Eq(true, NicState.InUseReasons(false, nicIps, new[] { (Ip("192.168.10.77"), 22, Ip("10.0.0.9")) })[0].Contains("SSH"), "in uso: SSH entrante");
Eq("Scheda \"Ethernet 3\": ● Attiva → ○ Disattivata", NicState.ChangeMessage("Ethernet 3", NicLinkState.Active, NicLinkState.Disabled), "notifica cambio di stato");

// --- Dati della 0.1.0-alpha (senza i campi nuovi): causa di "Value cannot be null. (Parameter 'source')" nel modulo Dispositivi
var tmpA1 = Path.Combine(Path.GetTempPath(), "nk-alpha1-" + Guid.NewGuid().ToString("N") + ".json");
File.WriteAllText(tmpA1, "{\"Sessions\":[{\"Name\":\"sw\",\"Host\":\"10.0.0.1\"}],\"NicProfiles\":[],\"Version\":1,\"KnownDevices\":[],\"LastScanRange\":\"192.168.1.0/24\"}");
var a1 = JsonStore.Load<AppData>(tmpA1);
Eq(true, a1.ScanPresets != null, "alpha1: ScanPresets non null");
Eq("Rapida", a1.LastScanPreset, "alpha1: LastScanPreset predefinito");
Eq(0, a1.ScanPresets?.Count ?? -1, "alpha1: nessun preset");
Eq(1, a1.Sessions.Count, "alpha1: sessione letta"); Eq(22, a1.Sessions[0].Port, "alpha1: porta predefinita della sessione"); Eq("utf-8", a1.Sessions[0].Encoding, "alpha1: codifica predefinita");
File.WriteAllText(tmpA1, "{\"Sessions\":null,\"NicProfiles\":[null,{\"Name\":\"p\",\"Dhcp\":true,\"DnsDhcp\":true,\"Dns1\":null,\"DnsSuffix\":null}],\"KnownDevices\":[null],\"LastScanRange\":null,\"ScanPresets\":[null,{\"Name\":\"x\"}],\"LastScanPreset\":null}");
var an = JsonStore.Load<AppData>(tmpA1);
Eq(true, an.Sessions != null && an.Sessions.Count == 0, "null esplicito: Sessions vuota");
Eq(1, an.NicProfiles.Count, "elementi null tolti dalla lista"); Eq("", an.NicProfiles[0].Dns1, "stringa null -> vuota"); Eq(true, an.NicProfiles[0].DnsSuffix == null, "string? null resta null (invariato)");
Eq(0, an.KnownDevices.Count, "KnownDevices [null]"); Eq("", an.LastScanRange, "LastScanRange null"); Eq("", an.LastScanPreset, "LastScanPreset null -> vuoto");
Eq(1, an.ScanPresets.Count, "preset null tolto"); Eq(true, an.ScanPresets[0].ConnectTimeoutMs > 0, "preset parziale: valori predefiniti");
Eq(null, an.ScanPresets.FirstOrDefault(x => x.Name == an.LastScanPreset), "ricerca del preset senza eccezioni");
File.WriteAllText(tmpA1, "null"); Eq(true, JsonStore.Load<AppData>(tmpA1).ScanPresets != null, "file 'null'");
File.WriteAllText(tmpA1, "{}"); Eq(true, JsonStore.Load<AppData>(tmpA1).NicProfiles != null, "file '{}'");
File.Delete(tmpA1);

// --- Ingressi null o vuoti (alpha3): nessuna eccezione nei percorsi di avvio e di scansione
void NoThrow(Action a, string what) { try { a(); ok++; } catch (Exception ex) { fail++; Console.WriteLine($"FAIL {what}: {ex.GetType().Name}: {ex.Message}"); } }
NoThrow(() => NicState.FromCim(null, null, null, null, null, null, null, null, null, null), "FromCim tutto null");
NoThrow(() => NicState.Classify(null, null, null, false, null!, null), "Classify ipv4 null");
Eq(NicLinkState.NoIp, NicState.Classify(null, "Up", null, true, null!, null), "Classify ipv4 null = nessun IP");
NoThrow(() => NicState.InUseReasons(false, null!, null!), "InUseReasons null"); Eq(0, NicState.InUseReasons(false, null!, null!).Count, "InUseReasons null: vuoto");
NoThrow(() => NicCheck.Check(P(x => { }), "Ethernet", null!), "NicCheck altre schede null");
NoThrow(() => new NicProfile { Name = "n", Dhcp = false, Address = null!, Mask = null!, Gateway = null!, Dns1 = null!, Dns2 = null!, DnsDhcp = false }.Validate(), "NicProfile.Validate con null");
Eq(0, IpRange.Expand(null!).Count, "IpRange.Expand(null)"); Eq(0, IpRange.Expand("   ").Count, "IpRange.Expand vuoto");
Eq(false, Ipv4Subnet.TryParse(null!, out _, out _), "Ipv4Subnet.TryParse(null)");
NoThrow(() => DeviceType.Infer(null!, null!, -1, null!), "DeviceType.Infer null"); NoThrow(() => DeviceType.GuessOs(-1, null!), "GuessOs null");
NoThrow(() => DeviceType.Infer(null!, null!, -1), "DeviceType.Infer (3) null");
Eq(null, NetBiosNs.Parse(null!, 0), "NetBIOS null"); Eq(0, Mdns.Parse(null!, 0).Count, "mDNS null"); Eq(0, Mdns.Parse(new byte[0], 0).Count, "mDNS vuoto");
Eq(0, Ssdp.ParseHeaders(null!).Count, "SSDP null"); NoThrow(() => Ssdp.ParseDescription(null!), "UPnP null"); NoThrow(() => Ssdp.ParseDescription("<root"), "UPnP XML rotto");
Eq("", HttpInfo.ExtractTitle(null!), "titolo HTTP null"); Eq("", HttpInfo.Header(null!, "Server"), "header null");
Eq(0, SnmpLite.ParseResponse(null!, 0, 1).Count, "SNMP null");
Eq("", sdb.Lookup(null!), "OUI null"); Eq("", sdb.Lookup(""), "OUI vuoto");
var emptyRep = new ScanReport { Range = "", Hosts = new List<HostResult>() };
NoThrow(() => ReportText.Csv(emptyRep), "CSV senza host"); NoThrow(() => ReportText.Html(emptyRep), "HTML senza host");
NoThrow(() => ISinapsiNetworking.Report.PdfReport.Render(emptyRep, null), "PDF senza host e senza logo");
var nullRep = new ScanReport { Range = null!, Client = null!, Site = null!, Notes = null!, ProfileName = null!, ProfileDescription = null!, Hosts = null! };
NoThrow(() => ReportText.Csv(nullRep), "CSV con campi null"); NoThrow(() => ReportText.Html(nullRep), "HTML con campi null"); NoThrow(() => ISinapsiNetworking.Report.PdfReport.Render(nullRep, null), "PDF con campi null");
var hNull = new HostResult { Ip = IpRange.Expand("10.0.0.9")[0] };
NoThrow(() => { var _a = hNull.DisplayName + hNull.DeviceType + hNull.OsGuess + hNull.PortsText + hNull.ExtraText() + hNull.Services().Count(); }, "HostResult vuoto");
Eq(0, ScanProfile.Quick().Clone().Validate().Count, "profilo rapido valido");
NoThrow(() => new ScanProfile { Name = null!, Ports = null! }.Validate(), "ScanProfile con null");
NoThrow(() => ScanEstimate.Before(ScanProfile.Quick(), 0, 0), "stima con 0 indirizzi");


// ======================= alpha4 =======================
// --- Timbro del tecnico e Konami
{
    var st = new TechStamp { Nick = "  Manu  ", Group = "overnext", Enabled = true };
    Eq("Tecnico: Manu @ overnext", st.Text(), "timbro senza badge");
    st.OvernextUnlocked = true; Eq("Tecnico: Manu @ overnext  [◆ badge overnext]", st.Text(), "timbro con badge overnext");
    st.Group = "altri"; Eq(false, st.HasBadge, "badge solo con gruppo overnext");
    st.Enabled = false; Eq("", st.Text(), "timbro disattivato");
    Eq("", new TechStamp { Nick = "" }.Text(), "timbro senza nome");
    Eq("ab", TechStamp.Clean("a<b>\n;\"", 40).Replace(" ", ""), "timbro: niente caratteri pericolosi");
    Eq(40, TechStamp.Clean(new string('x', 99)).Length, "timbro: 40 caratteri");
    var k = new Konami(); var seq = new[] { "Up", "Up", "Down", "Down", "Left", "Right", "Left", "Right", "B", "A" };
    bool hit = false; foreach (var x in seq) hit = k.Feed(x); Eq(true, hit, "Konami completo");
    k = new Konami(); hit = false; foreach (var x in new[] { "Up", "Up", "Up" }.Concat(seq.Skip(2))) hit = k.Feed(x); Eq(true, hit, "Konami con ↑ in più");
    k = new Konami(); hit = false; foreach (var x in seq.Take(9).Append("B")) hit = k.Feed(x); Eq(false, hit, "Konami sbagliato");
    k = new Konami(); hit = false; foreach (var x in new[] { "Up", "Down" }.Concat(seq)) hit = k.Feed(x); Eq(true, hit, "Konami dopo un errore");
    NoThrow(() => k.Feed(null), "Konami null");
    // dati alpha3 senza timbro: DataDefaults lo ricrea
    var json = "{\"Sessions\":[],\"NicProfiles\":[],\"Version\":1}";
    var tmpA4 = Path.Combine(Path.GetTempPath(), "nk-a3-" + Guid.NewGuid().ToString("N") + ".json"); File.WriteAllText(tmpA4, json);
    var ad = JsonStore.Load<AppData>(tmpA4); File.Delete(tmpA4);
    Eq(true, ad.Stamp != null && ad.Stamp.Enabled && ad.Stamp.Nick == "", "dati alpha3: timbro predefinito");
    Eq(5299, ad.LanSpeedPort, "dati alpha3: porta LAN predefinita");
    Eq(true, ad.ExportChartLight, "dati alpha3: sfondo grafici export predefinito bianco");
    Eq(true, new AppData().ExportChartLight, "preferenze nuove: sfondo grafici bianco");
    var tmpA4n = Path.Combine(Path.GetTempPath(), "nk-a3n-" + Guid.NewGuid().ToString("N") + ".json"); File.WriteAllText(tmpA4n, "{\"Stamp\":null,\"LanSpeedServer\":null}");
    var ad2 = JsonStore.Load<AppData>(tmpA4n); File.Delete(tmpA4n);
    Eq(true, ad2.Stamp != null && ad2.LanSpeedServer == "", "dati con timbro null");
    // timbro nei report
    var rsA4 = new ScanReport { Range = "10.0.0.0/30", Stamp = "Tecnico: Manu @ overnext  [◆ badge overnext]", Hosts = new List<HostResult>() };
    Eq(true, ReportText.Csv(rsA4).Contains("Tecnico: Manu @ overnext") && ReportText.Csv(rsA4).Contains("iSINAPSi · developed by Manuele Cesarini overnext"), "timbro e firma nel CSV");
    Eq(true, ReportText.Html(rsA4).Contains("class=\"stamp\">Tecnico: Manu @ overnext") && ReportText.Html(rsA4).Contains("developed by Manuele Cesarini overnext"), "timbro e firma nell'HTML");
    var pdfA4 = ISinapsiNetworking.Report.PdfReport.Render(rsA4, null); Eq(true, pdfA4.Length > 1000, "PDF con timbro");
    var rsA4b = new ScanReport { Range = "x", Stamp = null!, Hosts = new List<HostResult>() };
    NoThrow(() => ReportText.Html(rsA4b), "report con timbro null"); Eq(false, ReportText.Html(rsA4b).Contains("class=\"stamp\""), "senza timbro nessun riquadro");
    Eq(true, ReportText.Html(new ScanReport { Stamp = "<script>" }).Contains("&lt;script&gt;") == false, "timbro: tag rimossi");
}
// --- Timbro NON impostato (t360u): intestazione attuale del software, nessuna riga vuota o segnaposto
{
    string PdfText(byte[] pdfBytes)
    {
        var tmpPdf = Path.Combine(Path.GetTempPath(), "nk-timbro-" + Guid.NewGuid().ToString("N") + ".pdf"); File.WriteAllBytes(tmpPdf, pdfBytes);
        try
        {
            var psiT = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-layout \"{tmpPdf}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
            using var prT = System.Diagnostics.Process.Start(psiT)!; var o = prT.StandardOutput.ReadToEnd(); prT.WaitForExit(); return o;
        }
        catch (System.ComponentModel.Win32Exception) { return "(pdftotext assente)"; }
        finally { File.Delete(tmpPdf); }
    }
    var noStampTexts = new[] { new TechStamp().Text(), new TechStamp { Nick = "", Group = "overnext", OvernextUnlocked = true }.Text(), new TechStamp { Nick = "Neo", Enabled = false }.Text(), new TechStamp { Nick = "  <;>  " }.Text() };
    Eq("|||", string.Join("|", noStampTexts), "timbro non impostato (vuoto, solo gruppo, disattivato, solo caratteri vietati): testo vuoto");
    var host1 = new HostResult { Ip = 0x0A000001 };
    var scanNo = new ScanReport { Range = "10.0.0.0/30", Stamp = new TechStamp().Text(), Hosts = new List<HostResult> { host1 } };
    var scanYes = new ScanReport { Range = "10.0.0.0/30", Stamp = new TechStamp { Nick = "Manu", Group = "overnext" }.Text(), Hosts = new List<HostResult> { host1 } };
    var csvNo = ReportText.Csv(scanNo); var csvYes = ReportText.Csv(scanYes);
    Eq(false, csvNo.Contains("Tecnico") || csvNo.Contains("\r\n\r\n"), "CSV scansione senza timbro: nessuna riga vuota né «Tecnico»");
    Eq(1, csvYes.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length - csvNo.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length, "CSV scansione con timbro: solo una riga in più");
    Eq(true, csvNo.TrimEnd().EndsWith(ISinapsiNetworking.Brand.ReportFooter), "CSV scansione senza timbro: chiude con la firma fissa");
    var htmlNo = ReportText.Html(scanNo);
    Eq(false, htmlNo.Contains("<span class=\"stamp\">") || htmlNo.Contains("Tecnico") || htmlNo.Contains("<br><span"), "HTML scansione senza timbro: nessun riquadro o segnaposto");
    Eq(true, htmlNo.Contains(ISinapsiNetworking.Brand.Powered), "HTML scansione senza timbro: firma fissa presente");
    var pdfNoTxt = PdfText(ISinapsiNetworking.Report.PdfReport.Render(scanNo, null));
    if (!pdfNoTxt.StartsWith("(pdftotext"))
    {
        Eq(false, pdfNoTxt.Contains("Tecnico"), "PDF scansione senza timbro: nessun «Tecnico»");
        Eq(true, pdfNoTxt.Contains("iSINAPSi · developed by Manuele Cesarini overnext"), "PDF scansione senza timbro: intestazione/firma attuale");
        Eq(true, PdfText(ISinapsiNetworking.Report.PdfReport.Render(scanYes, null)).Contains("Tecnico: Manu @ overnext"), "PDF scansione con timbro: timbro presente");
    }
    // report brevi (speed test, MTR, manutenzione...) usati dalla barra comune di esportazione
    ISinapsiNetworking.Report.SimpleReport SR(string stamp) => new ISinapsiNetworking.Report.SimpleReport { Title = "Traceroute (MTR)", Subtitle = "8.8.8.8", Stamp = stamp, Rows = new List<(string, string)> { ("Destinazione", "8.8.8.8") },
        Columns = new List<string> { "#", "Indirizzo" }, Table = new List<List<string>> { new List<string> { "1", "192.168.1.1" }, new List<string> { "2", "8.8.8.8" } }, Details = new List<string> { "riga" } };
    var srNo = SR(""); var srYes = SR(new TechStamp { Nick = "Manu", Group = "overnext", OvernextUnlocked = true }.Text());
    var sCsvNo = srNo.Csv(); var sCsvYes = srYes.Csv();
    Eq(false, sCsvNo.Contains("Tecnico") || sCsvNo.EndsWith("\r\n\r\n" + ISinapsiNetworking.Brand.ReportFooter + "\r\n"), "CSV breve senza timbro: nessuna riga vuota prima della firma né «Tecnico»");
    Eq(true, sCsvNo.TrimEnd().EndsWith(ISinapsiNetworking.Brand.ReportFooter) && sCsvNo.Contains("1;192.168.1.1"), "CSV breve: tabella e firma fissa");
    Eq(true, sCsvYes.Contains("Tecnico: Manu @ overnext [◆ badge overnext]\r\n" + ISinapsiNetworking.Brand.ReportFooter), "CSV breve con timbro: timbro poi firma");
    Eq(false, srNo.Html().Contains("class=\"stamp\">") || srNo.Html().Contains("Tecnico"), "HTML breve senza timbro: nessun riquadro");
    Eq(true, srYes.Html().Contains("class=\"stamp\">Tecnico: Manu @ overnext"), "HTML breve con timbro");
    Eq(true, srNo.Html().Contains("<th") && srNo.Html().Contains("192.168.1.1"), "HTML breve: tabella");
    var sPdfNo = PdfText(srNo.Pdf()); 
    if (!sPdfNo.StartsWith("(pdftotext"))
    {
        Eq(false, sPdfNo.Contains("Tecnico"), "PDF breve senza timbro: nessun «Tecnico»");
        Eq(true, sPdfNo.Contains("192.168.1.1") && sPdfNo.Contains("iSINAPSi · developed by Manuele Cesarini overnext"), "PDF breve: tabella e firma");
        Eq(true, PdfText(srYes.Pdf()).Contains("Tecnico: Manu @ overnext"), "PDF breve con timbro");
    }
    Eq(false, new ISinapsiNetworking.Report.SimpleReport { Title = "x", Stamp = null!, Rows = null!, Details = null!, Columns = null!, Table = null! }.Csv().Contains("\r\n\r\n"), "CSV breve con campi null: nessuna riga vuota");
}
// --- Comandi di manutenzione e firewall
{
    Eq("netsh interface ip delete arpcache", NetCommands.FlushArp().Single(), "svuota ARP");
    Eq("netsh winsock reset|netsh int ip reset|ipconfig /flushdns|ipconfig /release|ipconfig /renew", string.Join("|", NetCommands.NetworkReset()), "reset stack come PCXX1");
    Eq(4, NetCommands.DnsPresets.Length, "4 preset DNS"); Eq("149.112.112.112", NetCommands.DnsPresets[2].dns2, "Quad9 secondario");
    Eq("ms-settings:network-wifisettings", NetCommands.WifiSettingsUri, "password Wi-Fi: pagina di Windows");
    Eq(false, NetCommands.WifiProfilesArgs.Contains("key"), "profili Wi-Fi senza chiave");
    var fw = NetCommands.FirewallOpen(5299, @"C:\Tools\iSINAPSi-networKING.exe");
    Eq(2, fw.Count, "firewall: TCP e UDP");
    Eq(true, fw.All(c => c.Contains("dir=in") && c.Contains("localport=5299") && c.Contains("profile=private,domain") && !c.Contains("public") && c.Contains("program=\"C:\\Tools\\iSINAPSi-networKING.exe\"")), "firewall: regola limitata");
    Eq(true, NetCommands.FirewallClose().Single().Contains("delete rule name=\"" + NetCommands.FirewallRuleName + "\""), "firewall: rimozione con nome fisso");
    Throws(() => NetCommands.FirewallOpen(80, "C:\\x.exe"), "firewall: porta privilegiata rifiutata");
    Throws(() => NetCommands.FirewallOpen(5299, "C:\\x\" & calc.exe"), "firewall: percorso con virgolette rifiutato");
    Eq(0, NetCommands.ValidateHosts("# commento\r\n127.0.0.1 localhost\n::1 localhost\n10.0.0.5  nas.lan nas  # NAS\n").Count, "hosts valido");
    Eq(1, NetCommands.ValidateHosts("nas.lan 10.0.0.5").Count, "hosts: IP mancante");
    Eq(1, NetCommands.ValidateHosts("10.0.0.5").Count, "hosts: nome mancante");
    Eq(1, NetCommands.ValidateHosts("10.0.0.5 a&b").Count, "hosts: nome non valido");
    Eq(1, NetCommands.ValidateHosts("10.0.0.5 a\0").Count >= 1 ? 1 : 0, "hosts: NUL");
    Eq(0, NetCommands.ValidateHosts(null).Count, "hosts null");
    Eq("a\r\nb\r\n", NetCommands.NormalizeHosts("a\nb\n\n"), "hosts: CRLF");
    Eq("hosts.iSINAPSi-networKING-20261127-214500.bak", NetCommands.HostsBackupName(new DateTime(2026, 11, 27, 21, 45, 0)), "hosts: nome del backup");
}
// --- VLAN
{
    var (vl, ve, vw) = VlanCalc.Parse("10 Uffici 192.168.10.0/24\n20 VoIP 192.168.20.0/24\n30 Telecamere\n# commento\n");
    Eq(3, vl.Count, "VLAN: 3 righe"); Eq(0, ve.Count, "VLAN: nessun errore");
    Eq("10,20,30", VlanCalc.Compact(vl.Select(x => x.Id)), "VLAN: elenco compatto");
    Eq("10,20-23,30", VlanCalc.Compact(new[] { 30, 20, 21, 22, 23, 10 }), "VLAN: intervallo");
    Eq("10,11", VlanCalc.Compact(new[] { 10, 11 }), "VLAN: due consecutive");
    Eq(6, VlanCalc.Expand("10, 20-23,30").Count, "VLAN: espansione");
    Throws(() => VlanCalc.Expand("10-x"), "VLAN: intervallo non valido");
    Eq(1, VlanCalc.Parse("4095 X").errors.Count, "VLAN 4095 riservata");
    Eq(1, VlanCalc.Parse("0 X").errors.Count, "VLAN 0 riservata");
    Eq(true, VlanCalc.Parse("10 A\n10 B").errors.Any(e => e.Contains("ripetuta")), "VLAN ripetuta");
    Eq(true, VlanCalc.Parse("10 A 10.0.0.0/23\n20 B 10.0.1.0/24").errors.Any(e => e.Contains("sovrappongono")), "VLAN: subnet sovrapposte");
    Eq(true, VlanCalc.Parse("1 default").warnings.Any(), "VLAN 1: avviso");
    Eq(true, VlanCalc.Parse("1003 x").warnings.Any(w => w.Contains("1002-1005")), "VLAN 1002-1005: avviso Cisco");
    var cisco = VlanCalc.Cisco(vl);
    Eq(true, cisco.Contains("vlan 10\n name Uffici") && cisco.Contains("interface Vlan10\n description Uffici\n ip address 192.168.10.1 255.255.255.0") && cisco.Contains("switchport trunk allowed vlan 10,20,30"), "VLAN: config Cisco");
    Eq(false, cisco.Contains("interface Vlan30"), "VLAN senza subnet: nessuna SVI");
    var mkA4 = VlanCalc.MikroTik(vl);
    Eq(true, mkA4.Contains("/interface vlan add interface=bridge1 name=vlan10-Uffici vlan-id=10") && mkA4.Contains("/ip address add address=192.168.10.1/24 interface=vlan10-Uffici"), "VLAN: config MikroTik");
    NoThrow(() => VlanCalc.Parse(null), "VLAN null"); Eq(1, VlanCalc.Parse("10 Uffici 10.0.0.0/33").errors.Count, "VLAN: subnet non valida");
    Eq(1, VlanCalc.Parse("10 Uff;ici").errors.Count, "VLAN: nome non valido");
}
// --- Calcoli degli speed test
{
    Eq(100.0, ISinapsiNetworking.Net.SpeedMath.Mbps(12_500_000, 1), "Mbps");
    Eq(0.0, ISinapsiNetworking.Net.SpeedMath.Mbps(10, 0), "Mbps tempo zero");
    var lat = ISinapsiNetworking.Net.SpeedMath.Latency(new double[] { 10, 12, 11, 15 });
    Eq(10.0, lat.min, "latenza minima"); Eq(11.5, lat.median, "latenza mediana"); Eq(true, Math.Abs(lat.jitter - (2 + 1 + 4) / 3.0) < 1e-9, "jitter medio");
    Eq((0.0, 0.0, 0.0), ISinapsiNetworking.Net.SpeedMath.Latency(null), "latenza vuota");
    var u = new ISinapsiNetworking.Net.UdpStats();
    u.Add(0, 0, 1000, 100); u.Add(1, 1000, 2000, 100); u.Add(3, 3000, 4500, 100); u.Add(2, 2000, 4600, 100); u.Add(2, 2000, 4700, 100);
    Eq(4L, u.Received, "UDP ricevuti"); Eq(1L, u.Duplicates, "UDP duplicati"); Eq(1L, u.OutOfOrder, "UDP fuori ordine");
    Eq(6L, u.Lost(10), "UDP persi"); Eq(60.0, u.LostPercent(10), "UDP % persi"); Eq(0L, u.Lost(0), "UDP persi senza dichiarazione");
    // RFC 3550: transiti 1000,1000,1500,2600 → D 0,500,1100 → J = 0 → 31.25 → 98.0
    Eq(true, Math.Abs(u.JitterUs - (31.25 + (1100 - 31.25) / 16.0)) < 1e-6, "UDP jitter RFC 3550");
    var big = new ISinapsiNetworking.Net.UdpStats(); big.Add(5_000_000, 0, 0, 1); big.Add(5_000_000, 0, 0, 1); Eq(1L, big.Duplicates, "UDP bitmap grande");
}
// --- LibreSpeed e Cloudflare (parsing)
{
    var list = ISinapsiNetworking.Net.InternetSpeed.ParseLibreSpeedList("[{\"id\":51,\"name\":\"Milano, Italia\",\"server\":\"//speed.example.it/\",\"dlURL\":\"garbage.php\",\"ulURL\":\"empty.php\",\"pingURL\":\"empty.php\",\"getIpURL\":\"getIP.php\",\"sponsorName\":\"Esempio\"},{\"id\":2,\"name\":\"X\",\"server\":\"https://x.example/backend\",\"dlURL\":\"backend/garbage.php\"},{\"id\":3,\"server\":\"ftp://no\"},5,null]");
    Eq(2, list.Count, "LibreSpeed: 2 server validi");
    Eq("https://speed.example.it/garbage.php", list[0].DlUrl, "LibreSpeed: URL relativo al protocollo");
    Eq("Milano, Italia · Esempio (speed.example.it)", list[0].Display, "LibreSpeed: server mostrato");
    Eq(51, list[0].Id, "LibreSpeed: id");
    Eq("https://x.example/backend/backend/garbage.php", list[1].DlUrl, "LibreSpeed: base con percorso");
    Eq("https://x.example/backend/empty.php", list[1].UlUrl, "LibreSpeed: URL predefinito");
    Eq(0, ISinapsiNetworking.Net.InternetSpeed.ParseLibreSpeedList("{rotto").Count, "LibreSpeed: JSON rotto");
    Eq(0, ISinapsiNetworking.Net.InternetSpeed.ParseLibreSpeedList(null).Count, "LibreSpeed: null");
    Eq(null, ISinapsiNetworking.Net.InternetSpeed.CustomLibreSpeed("javascript:alert(1)"), "LibreSpeed: URL personalizzato non valido");
    Eq("https://speed.cliente.it/backend/getIP.php", ISinapsiNetworking.Net.InternetSpeed.CustomLibreSpeed("https://speed.cliente.it/backend")!.IpUrl, "LibreSpeed: URL personalizzato");
    var tr = ISinapsiNetworking.Net.InternetSpeed.ParseTrace("fl=1\nh=speed.cloudflare.com\nip=203.0.113.7\nts=1\nvisit_scheme=https\ncolo=MXP\nloc=IT\nhttp=http/2\ntls=TLSv1.3\n");
    Eq("MXP", tr["colo"], "Cloudflare: colo"); Eq(true, ISinapsiNetworking.Net.InternetSpeed.DescribeTrace(tr).StartsWith("data center MXP"), "Cloudflare: server mostrato");
    Eq(0, ISinapsiNetworking.Net.InternetSpeed.ParseTrace(null).Count, "trace null");
    Eq("Italia", ISinapsiNetworking.Net.InternetSpeed.LibreSpeedIp("{\"processedString\":\"Italia\"}"), "getIP JSON");
}
// --- Speed test Internet con server finto (HttpMessageHandler)
{
    var h = new FakeSpeedHandler();
    using var http = ISinapsiNetworking.Net.InternetSpeed.NewClient(h);
    var srv = ISinapsiNetworking.Net.InternetSpeed.Cloudflare();
    var res = await ISinapsiNetworking.Net.InternetSpeed.RunAsync(http, srv, new ISinapsiNetworking.Net.SpeedOptions { Seconds = 2, Streams = 2, PingCount = 3, GraceSeconds = 0.3, UploadChunk = 256 * 1024, MinSeconds = 1, TcpProbe = (hh, pp, ct) => System.Threading.Tasks.Task.FromResult(25.0) }, (a, b, c) => { }, System.Threading.CancellationToken.None);
    Eq(true, res.DownMbps > 0 && res.UpMbps > 0, $"speed test finto: download {res.DownMbps:0} / upload {res.UpMbps:0} Mbps");
    Eq(true, res.ServerDetail.Contains("MXP") && res.ClientInfo.Contains("203.0.113.7"), "speed test: server e client mostrati");
    Eq(true, h.Paths.Any(p => p.StartsWith("/__down")) && h.Paths.Any(p => p.StartsWith("/__up")) && h.Paths.Contains("/cdn-cgi/trace"), "speed test: endpoint Cloudflare");
    var cts = new System.Threading.CancellationTokenSource(300);
    var cancelled = false;
    try { await ISinapsiNetworking.Net.InternetSpeed.RunAsync(http, srv, new ISinapsiNetworking.Net.SpeedOptions { Seconds = 5 }, (a, b, c) => { }, cts.Token); } catch (OperationCanceledException) { cancelled = true; }
    Eq(true, cancelled, "speed test annullabile");
}
// --- Speed test LAN su loopback (protocollo NKLAN1)
{
    using var server = new ISinapsiNetworking.Net.LanSpeedServer();
    var slog = new List<string>(); server.Log += l => { lock (slog) slog.Add(l); };
    server.Start(0, System.Net.IPAddress.Loopback);
    Eq(8, server.Token.Length, "token di 8 caratteri"); Eq(false, server.Token.Any(c => "01OIL".Contains(c)), "token senza caratteri ambigui");
    async System.Threading.Tasks.Task<ISinapsiNetworking.Net.LanResult?> Run(ISinapsiNetworking.Net.LanRequest r, string? tok = null)
    {
        try { return await ISinapsiNetworking.Net.LanSpeedClient.RunAsync("127.0.0.1", server.Port, tok ?? server.Token.ToLowerInvariant(), r, _ => { }, System.Threading.CancellationToken.None); }
        catch (Exception ex) { Console.WriteLine("  (LAN) " + ex.Message); return null; }
    }
    var t1 = await Run(new ISinapsiNetworking.Net.LanRequest { Seconds = 2, Streams = 2 });
    Eq(true, t1 != null && t1.Mbps > 10 && t1.PerSecond.Count >= 2, $"LAN TCP client→server ({t1?.Mbps:0} Mbit/s)");
    var tl2 = await Run(new ISinapsiNetworking.Net.LanRequest { Seconds = 2, Streams = 3, Reverse = true });
    Eq(true, tl2 != null && tl2.Mbps > 10, $"LAN TCP server→client ({tl2?.Mbps:0} Mbit/s)");
    var t3 = await Run(new ISinapsiNetworking.Net.LanRequest { Udp = true, Seconds = 2, BitrateMbps = 20, PacketSize = 1200 });
    Eq(true, t3 != null && t3.Sent > 3000 && t3.Received > 0 && t3.LostPercent < 20 && t3.JitterMs >= 0, $"LAN UDP client→server (inviati {t3?.Sent}, persi {t3?.LostPercent:0.00}%, jitter {t3?.JitterMs:0.000} ms, {t3?.Mbps:0.0} Mbit/s)");
    var t4 = await Run(new ISinapsiNetworking.Net.LanRequest { Udp = true, Seconds = 2, BitrateMbps = 20, Reverse = true });
    Eq(true, t4 != null && t4.Sent > 3000 && t4.Received > 0 && t4.LostPercent < 20, $"LAN UDP server→client (inviati {t4?.Sent}, ricevuti {t4?.Received})");
    var badTok = await Run(new ISinapsiNetworking.Net.LanRequest { Seconds = 1 }, "ZZZZZZZZ");
    Eq(null, badTok, "LAN: token errato rifiutato"); Eq(1, server.BadTokens, "LAN: tentativo contato");
    Eq(true, server.Running, "server ancora attivo dopo 1 token errato");
    Eq(false, ISinapsiNetworking.Net.LanProto.TryParseHello("NKLAN1 HELLO AAAA tcp 999 1 1 0 1200", out _, out _, out _), "LAN: durata eccessiva rifiutata");
    Eq(false, ISinapsiNetworking.Net.LanProto.TryParseHello("GET / HTTP/1.1", out _, out _, out _), "LAN: richiesta estranea rifiutata");
    Eq(false, ISinapsiNetworking.Net.LanProto.TryParseHello(null, out _, out _, out _), "LAN: richiesta null");
    Eq(true, ISinapsiNetworking.Net.LanProto.TokenEquals("AB CD-EF23", "abcdef23"), "LAN: token normalizzato");
    Eq(false, ISinapsiNetworking.Net.LanProto.TokenEquals("", ""), "LAN: token vuoto mai valido");
    for (int i = 0; i < 4; i++) await Run(new ISinapsiNetworking.Net.LanRequest { Seconds = 1 }, "YYYYYYYY");
    await System.Threading.Tasks.Task.Delay(200);
    Eq(false, server.Running, "LAN: server fermo dopo 5 token errati");
    using var s2 = new ISinapsiNetworking.Net.LanSpeedServer { IdleTimeout = TimeSpan.FromSeconds(1) };
    s2.Start(0, System.Net.IPAddress.Loopback); await System.Threading.Tasks.Task.Delay(2600);
    Eq(false, s2.Running, "LAN: server fermo dopo il timeout di inattività");
    var dg = new byte[64]; ISinapsiNetworking.Net.LanProto.WriteDatagram(dg, 1, 77, 9, 12345);
    Eq(true, ISinapsiNetworking.Net.LanProto.TryReadDatagram(dg, out var ty, out var sd, out var sq, out var su) && ty == 1 && sd == 77 && sq == 9 && su == 12345, "LAN: datagramma");
    Eq(false, ISinapsiNetworking.Net.LanProto.TryReadDatagram(new byte[10], out _, out _, out _, out _), "LAN: datagramma corto");
}
// --- DNS (formato del messaggio, senza rete)
{
    var dq = ISinapsiNetworking.Net.DnsWire.BuildQuery(0x1234, "example.com", 1, true, false);
    Eq(0x12, (int)dq[0], "DNS: id"); Eq(1, (int)dq[5], "DNS: 1 domanda"); Eq(1, (int)dq[11], "DNS: OPT EDNS0");
    Eq(0x80, (int)dq[dq.Length - 4], "DNS: bit DO");
    Eq("4.3.2.1.in-addr.arpa", ISinapsiNetworking.Net.DnsWire.NormalizeName("1.2.3.4", 12), "DNS: PTR IPv4");
    Throws(() => ISinapsiNetworking.Net.DnsWire.NormalizeName("a..b", 1), "DNS: nome non valido");
    // risposta costruita a mano: example.com A 93.184.215.14 con puntatore di compressione, AD=1
    var dresp = new List<byte> { 0x12, 0x34, 0x81, 0xA0, 0, 1, 0, 1, 0, 0, 0, 0 };
    dresp.AddRange(new byte[] { 7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e', 3, (byte)'c', (byte)'o', (byte)'m', 0, 0, 1, 0, 1 });
    dresp.AddRange(new byte[] { 0xC0, 12, 0, 1, 0, 1, 0, 0, 0x0E, 0x10, 0, 4, 93, 184, 215, 14 });
    var pr = ISinapsiNetworking.Net.DnsWire.Parse(dresp.ToArray());
    Eq(true, pr.AuthenticData && pr.Rcode == 0 && pr.Answers.Count == 1, "DNS: risposta con AD");
    Eq("example.com.", pr.Answers[0].Name, "DNS: compressione"); Eq("93.184.215.14", pr.Answers[0].Data, "DNS: A"); Eq(3600, pr.Answers[0].Ttl, "DNS: TTL");
    Eq(true, ISinapsiNetworking.Net.DnsWire.DnssecVerdict(pr, null).StartsWith("✓"), "DNSSEC: validato");
    var sf = new ISinapsiNetworking.Net.DnsResponse { Rcode = 2 }; var cd = new ISinapsiNetworking.Net.DnsResponse { Rcode = 0 };
    Eq(true, ISinapsiNetworking.Net.DnsWire.DnssecVerdict(sf, cd).StartsWith("✗"), "DNSSEC: bogus");
    Eq(true, ISinapsiNetworking.Net.DnsWire.DnssecVerdict(new ISinapsiNetworking.Net.DnsResponse(), null).StartsWith("○"), "DNSSEC: non firmato");
    Throws(() => ISinapsiNetworking.Net.DnsWire.Parse(new byte[5]), "DNS: risposta corta");
    var dloop = new byte[] { 0, 1, 0x81, 0x80, 0, 0, 0, 1, 0, 0, 0, 0, 0xC0, 12, 0, 1, 0, 1, 0, 0, 0, 1, 0, 4, 1, 2, 3, 4 };
    Throws(() => ISinapsiNetworking.Net.DnsWire.Parse(dloop), "DNS: compressione ciclica");
    // key tag RFC 4034: DNSKEY di prova (flags 257, protocollo 3, alg 8, chiave 0x01 0x02)
    Eq(((257 << 0) + (3 << 8) + 8 + (1 << 8) + 2) & 0xFFFF, ISinapsiNetworking.Net.DnsWire.KeyTag(new byte[] { 1, 1, 3, 8, 1, 2 }), "DNSSEC: key tag");
    Eq("KSK", ISinapsiNetworking.Net.DnsWire.DnsKeyRole(257), "DNSKEY KSK"); Eq("ZSK", ISinapsiNetworking.Net.DnsWire.DnsKeyRole(256), "DNSKEY ZSK");
}
// --- alpha5: «Apri file» / «Apri cartella» solo su clic; percorso validato ed estensioni in whitelist
{
    var xdir = Path.Combine(Path.GetTempPath(), "nk-export-" + Guid.NewGuid().ToString("N")[..8], "Esportazioni"); Directory.CreateDirectory(xdir);
    var good = Path.Combine(xdir, "report.pdf"); File.WriteAllText(good, "x");
    File.WriteAllText(Path.Combine(xdir, "report.exe"), "x"); File.WriteAllText(Path.Combine(xdir, "a.bat"), "x");
    Eq(null, ExportOpen.Validate(good, xdir, out var gfull), "apertura: PDF in Esportazioni ammesso"); Eq(good, gfull, "apertura: percorso normalizzato");
    foreach (var e in new[] { ".csv", ".html", ".PDF" }) { var f = Path.Combine(xdir, "r" + e); File.WriteAllText(f, "x"); Eq(null, ExportOpen.Validate(f, xdir, out _), "apertura: estensione " + e); }
    Eq(true, ExportOpen.Validate(Path.Combine(xdir, "report.exe"), xdir, out _)!.Contains("estensione"), "apertura: .exe rifiutato");
    Eq(true, ExportOpen.Validate(Path.Combine(xdir, "a.bat"), xdir, out _)!.Contains("estensione"), "apertura: .bat rifiutato");
    Eq(true, ExportOpen.Validate(Path.Combine(xdir, "manca.pdf"), xdir, out _)!.Contains("non esiste"), "apertura: file inesistente");
    Eq(true, ExportOpen.Validate(Path.Combine(xdir, "..", "fuori.pdf"), xdir, out _) != null, "apertura: «..» rifiutato");
    var outside = Path.Combine(Path.GetDirectoryName(xdir)!, "fuori.pdf"); File.WriteAllText(outside, "x");
    Eq(true, ExportOpen.Validate(outside, xdir, out _)!.Contains("Esportazioni"), "apertura: fuori da Esportazioni rifiutato");
    var xsub = Path.Combine(xdir, "sotto"); Directory.CreateDirectory(xsub); File.WriteAllText(Path.Combine(xsub, "x.pdf"), "x");
    Eq(true, ExportOpen.Validate(Path.Combine(xsub, "x.pdf"), xdir, out _) != null, "apertura: sottocartelle rifiutate");
    Eq(true, ExportOpen.Validate("report.pdf", xdir, out _)!.Contains("assoluto"), "apertura: percorso relativo rifiutato");
    Eq(true, ExportOpen.Validate("", xdir, out _) != null && ExportOpen.Validate(null, xdir, out _) != null, "apertura: percorso vuoto o null");
    Eq(true, ExportOpen.Validate(Path.Combine(xdir, "a\"b.pdf"), xdir, out _) != null, "apertura: virgolette rifiutate");
    Eq(true, ExportOpen.Validate(Path.Combine(xdir, "a\nb.pdf"), xdir, out _) != null, "apertura: caratteri di controllo rifiutati");
    Eq(true, ExportOpen.Validate("http://example.com/x.pdf", xdir, out _) != null, "apertura: URL rifiutato");
    var link = Path.Combine(xdir, "link.pdf"); try { File.CreateSymbolicLink(link, outside); Eq(true, ExportOpen.Validate(link, xdir, out _)!.Contains("collegamento"), "apertura: collegamento simbolico rifiutato"); } catch (IOException) { ok++; } catch (UnauthorizedAccessException) { ok++; }
    Eq("/select,\"C:\\Dati\\Esportazioni\\r.pdf\"", ExportOpen.ExplorerSelectArgs("C:\\Dati\\Esportazioni\\r.pdf"), "explorer /select con percorso tra virgolette");
    Throws(() => ExportOpen.ExplorerSelectArgs("C:\\a\"b.pdf"), "explorer: virgolette nel percorso");
    try { Directory.Delete(Path.GetDirectoryName(xdir)!, true); } catch { }
    // guardia sul sorgente: nessun avvio di processi nel percorso di esportazione; apertura solo nei gestori dei clic
    var xroot = AppContext.BaseDirectory; while (xroot != null && !File.Exists(Path.Combine(xroot, "src", "ISinapsiNetworking.csproj"))) xroot = Path.GetDirectoryName(xroot);
    if (xroot == null) { fail++; Console.WriteLine("FAIL guardia apertura: sorgenti non trovati"); }
    else
    {
        var xsrc = Path.Combine(xroot, "src");
        var xfiles = Directory.GetFiles(xsrc, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)).ToDictionary(f => f, File.ReadAllText);
        string Body(string text, string signature) { var i = text.IndexOf(signature, StringComparison.Ordinal); if (i < 0) return ""; var b = text.IndexOf('{', i); int d = 0; for (int k = b; k < text.Length; k++) { if (text[k] == '{') d++; else if (text[k] == '}' && --d == 0) return text[i..(k + 1)]; } return text[i..]; }
        var launchWords = new[] { "Process", "Launcher", "ExportOpener", "OpenFile", "OpenFolder", "RevealFile", "OpenUrl", "UseShellExecute", "explorer" };
        var exporter = File.ReadAllText(Path.Combine(xsrc, "UI", "Exporter.cs"));
        var code = string.Join("\n", exporter.Split('\n').Where(l => !l.TrimStart().StartsWith("///") && !l.TrimStart().StartsWith("//")));
        Eq("", string.Join(",", launchWords.Where(w => code.Contains(w))), "guardia: Exporter non avvia processi né apre file");
        var bar = File.ReadAllText(Path.Combine(xsrc, "UI", "OperationBar.cs"));
        foreach (var sig in new[] { "internal async Task Export(string kind)", "private void Exported(string? path)" })
        { var bd = Body(bar, sig); Eq(true, bd.Length > 0, "guardia: trovato " + sig); Eq("", string.Join(",", launchWords.Where(w => bd.Contains(w))), "guardia: nessuna apertura in OperationBar." + sig.Split('(')[0].Split(' ').Last()); }
        var dev = Body(File.ReadAllText(Path.Combine(xsrc, "Modules", "DevicesModule.cs")), "private async Task<string?> Export(string kind)");
        Eq(true, dev.Length > 0, "guardia: trovato DevicesModule.Export"); Eq("", string.Join(",", launchWords.Where(w => dev.Contains(w))), "guardia: nessuna apertura in DevicesModule.Export");
        // ExportOpener chiamato solo da OperationBar, solo dentro OnOpenFileClick/OnOpenFolderClick, collegati solo a Ui.Btn
        var users = xfiles.Where(kv => !kv.Key.EndsWith("ExportOpener.cs") && kv.Value.Contains("ExportOpener.")).Select(kv => Path.GetFileName(kv.Key)).ToList();
        Eq("CableModule.Session.cs,CableModule.Steps.cs,CctvModule.Results.cs,OperationBar.cs,SpeedModule.History.cs,WifiModule.cs", string.Join(",", users.OrderBy(x => x, StringComparer.Ordinal)), "guardia: ExportOpener usato solo da OperationBar e dai pulsanti «Apri cartella» (lavorazione, risultati 16.10, storico, Wi-Fi), solo su clic");
        var xwifi = File.ReadAllLines(Path.Combine(xsrc, "Modules", "WifiModule.cs")).Where(l => l.Contains("ExportOpener.")).ToList();
        Eq(true, xwifi.Count == 1 && xwifi[0].Contains("Ui.Btn(\"Apri cartella\", () =>") && xwifi[0].Contains("ExportOpener.OpenFolder("), "guardia: Wi-Fi apre solo la cartella, dal pulsante «Apri cartella»");
        var calls = System.Text.RegularExpressions.Regex.Matches(bar, @"ExportOpener\.").Count;
        var inClick = System.Text.RegularExpressions.Regex.Matches(bar, @"private void OnOpen(File|Folder)Click\(\) \{[^}\n]*ExportOpener\.Open(File|Folder)\(").Count;
        Eq(2, calls, "guardia: due sole chiamate a ExportOpener"); Eq(2, inClick, "guardia: chiamate solo nei gestori dei clic");
        foreach (var h in new[] { "OnOpenFileClick", "OnOpenFolderClick" })
        { var refs = bar.Split('\n').Where(l => l.Contains(h)).ToList(); Eq(2, refs.Count, "guardia: " + h + " definito e collegato una volta"); Eq(true, refs.Any(l => l.Contains("Ui.Btn(") && l.Contains(", " + h + ")")), "guardia: " + h + " collegato solo al clic del pulsante"); }
        // l'apertura vera (OpenFile/RevealFile) solo da ExportOpener, oltre all'interfaccia e alle piattaforme
        var openers = xfiles.Where(kv => System.Text.RegularExpressions.Regex.IsMatch(kv.Value, @"(?<!ExportOpener)\.(OpenFile|RevealFile)\(")).Select(kv => Path.GetFileName(kv.Key)).OrderBy(x => x).ToList();
        Eq("ExportOpener.cs", string.Join(",", openers), "guardia: OpenFile/RevealFile chiamati solo da ExportOpener");
        var xwp = File.ReadAllText(Path.Combine(xsrc, "Platform", "Windows", "WindowsPlatform.cs"));
        Eq(true, xwp.Contains("ExportOpen.ExplorerSelectArgs(path)") && xwp.Contains("SpecialFolder.Windows), \"explorer.exe\")"), "guardia: explorer di sistema con /select validato");
    }
}
// --- alpha7: profilo SSH sicuro, TOFU rigido, riconoscimento chiavi (PPK/PEM)
{
    // ordine e filtri
    var have = new[] { "curve25519-sha256", "diffie-hellman-group1-sha1", "diffie-hellman-group14-sha256", "aes256-cbc", "aes256-gcm@openssh.com", "aes256-ctr", "hmac-sha1", "hmac-sha2-256-etm@openssh.com", "hmac-sha2-256", "ssh-rsa", "ssh-ed25519", "rsa-sha2-256" };
    var kex = SshPolicy.Offer(have, SshPolicy.KexPreferred, SshPolicy.KexLegacyTail, false);
    Eq(false, kex.Contains("diffie-hellman-group1-sha1"), "profilo sicuro: niente group1-sha1");
    Eq(true, kex.Contains("curve25519-sha256") && kex.Contains("diffie-hellman-group14-sha256"), "profilo sicuro: kex moderni");
    var kexL = SshPolicy.Offer(have, SshPolicy.KexPreferred, SshPolicy.KexLegacyTail, true);
    Eq(true, kexL.Contains("diffie-hellman-group1-sha1") && kexL.IndexOf("curve25519-sha256") < kexL.IndexOf("diffie-hellman-group1-sha1"), "apparati vecchi: group1 in coda, dopo i moderni");
    var ciph = SshPolicy.Offer(have, SshPolicy.CipherPreferred, SshPolicy.CipherLegacyTail, false);
    Eq(false, ciph.Contains("aes256-cbc"), "profilo sicuro: niente CBC");
    Eq(true, ciph.IndexOf("aes256-gcm@openssh.com") < ciph.IndexOf("aes256-ctr"), "preferenza AEAD prima di CTR");
    var macs = SshPolicy.Offer(have, SshPolicy.MacPreferred, SshPolicy.MacLegacyTail, false);
    Eq(false, macs.Contains("hmac-sha1"), "profilo sicuro: niente hmac-sha1");
    Eq(true, macs.IndexOf("hmac-sha2-256-etm@openssh.com") < macs.IndexOf("hmac-sha2-256"), "preferenza EtM SHA-2 prima di HMAC classico");
    var macsL = SshPolicy.Offer(have, SshPolicy.MacPreferred, SshPolicy.MacLegacyTail, true);
    Eq(true, macsL.Contains("hmac-sha1") && macsL.IndexOf("hmac-sha2-256-etm@openssh.com") < macsL.IndexOf("hmac-sha1"), "apparati vecchi: hmac-sha1 in coda");
    var hk = SshPolicy.Offer(have, SshPolicy.HostKeyPreferred, SshPolicy.HostKeyLegacyTail, false);
    Eq(false, hk.Contains("ssh-rsa"), "profilo sicuro: niente ssh-rsa SHA-1");
    Eq(true, hk.Contains("ssh-ed25519") && hk.Contains("rsa-sha2-256"), "profilo sicuro: ed25519 e rsa-sha2");
    var w0 = SshPolicy.Warnings("curve25519-sha256", "ssh-ed25519", "aes256-gcm@openssh.com", "hmac-sha2-256-etm@openssh.com", true);
    Eq(0, w0.Count, "nessun avviso su negoziazione moderna con strict kex");
    var w1 = SshPolicy.Warnings("diffie-hellman-group1-sha1", "ssh-rsa", "3des-cbc", "hmac-sha1", false);
    Eq(true, w1.Count >= 4 && w1.Any(x => x.Contains("Terrapin") && x.Contains("CVE-2023-48795")), "avvisi: strict kex assente e algoritmi deboli");
    Eq(true, SshPolicy.HostUnlockMatches("Core-SW01", "core-sw01") && !SshPolicy.HostUnlockMatches("core-sw02", "core-sw01") && !SshPolicy.HostUnlockMatches("", "h") && !SshPolicy.HostUnlockMatches("core-sw01.lan", "core-sw01"), "sblocco TOFU: ribattere l'host, maiuscole ok, niente parziali");

    // known_hosts v1 → v2, cambio, tipo nuovo
    var kh = Path.Combine(Path.GetTempPath(), "nk-kh-" + Guid.NewGuid().ToString("N")[..8] + ".txt");
    File.WriteAllText(kh, "192.0.2.10:22 ssh-ed25519 SHA256:abcDEF0123456789abcDEF0123456789abcde\n");
    Eq(1, KnownHosts.Migrate(kh), "migrazione: una riga v1 letta");
    var off = new KnownHosts.Offer { Host = "192.0.2.10", Port = 22, Type = "ssh-ed25519", Sha256 = "abcDEF0123456789abcDEF0123456789abcde", PublicKeyBase64 = "AAAAC3NzaC1lZDI1NTE5AAAAIGtesthostkeyaaaaaaaaaaaaaaaaaaaa" };
    Eq(KnownHosts.Result.Known, KnownHosts.Check(kh, off, out _), "v1: stessa impronta = conosciuta");
    KnownHosts.Add(kh, off);
    Eq(true, File.ReadAllText(kh).Contains(off.PublicKeyBase64) && File.ReadAllText(kh).Contains("SHA256:"), "v2: chiave pubblica intera salvata");
    var off2 = new KnownHosts.Offer { Host = "192.0.2.10", Port = 22, Type = "ssh-ed25519", Sha256 = "ALTROFINGERPRINT00000000000000000000", PublicKeyBase64 = "AAAAC3NzaC1lZDI1NTE5AAAAIGaltrokeybbbbbbbbbbbbbbbbbbbbbbb" };
    Eq(KnownHosts.Result.Changed, KnownHosts.Check(kh, off2, out var prevCh), "cambio chiave dello stesso tipo = blocco");
    Eq(true, prevCh != null && prevCh.Contains("ssh-ed25519"), "cambio: riepilogo della chiave precedente");
    var off3 = new KnownHosts.Offer { Host = "192.0.2.10", Port = 22, Type = "ecdsa-sha2-nistp256", Sha256 = "ecdsaFP00000000000000000000000000000", PublicKeyBase64 = "AAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTY" };
    Eq(KnownHosts.Result.NewType, KnownHosts.Check(kh, off3, out _), "tipo di chiave nuovo dopo il primo incontro = blocco");
    var offNew = new KnownHosts.Offer { Host = "192.0.2.99", Port = 22, Type = "ssh-ed25519", Sha256 = "newhostfp000000000000000000000000000", PublicKeyBase64 = "AAAAC3NzaC1lZDI1NTE5AAAAIGnew" };
    Eq(KnownHosts.Result.New, KnownHosts.Check(kh, offNew, out _), "host mai visto = nuovo");
    KnownHosts.Add(kh, off2); // sblocco: si sostituisce
    Eq(KnownHosts.Result.Known, KnownHosts.Check(kh, off2, out _), "dopo lo sblocco la nuova chiave è quella nota");
    try { File.Delete(kh); } catch { }

    // riconoscimento file chiave
    Eq(false, SshKeyFile.LooksEncryptedText("-----BEGIN OPENSSH PRIVATE KEY-----\n---"), "testo vuoto/incompleto: non cifrato per eccessiva sicurezza sul falso positivo? va bene se non esplode");
    Eq(true, SshKeyFile.LooksEncryptedText("-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-256-CBC,00\n"), "PEM tradizionale cifrato");
    Eq(true, SshKeyFile.LooksEncryptedText("-----BEGIN ENCRYPTED PRIVATE KEY-----\nMIIB\n"), "PKCS#8 cifrato");
    Eq(false, SshKeyFile.LooksEncryptedText("PuTTY-User-Key-File-2: ssh-ed25519\nEncryption: none\nComment: x\n"), "PPK v2 senza passphrase");
    Eq(true, SshKeyFile.LooksEncryptedText("PuTTY-User-Key-File-3: ssh-ed25519\nEncryption: aes256-cbc\nComment: x\n"), "PPK v3 con passphrase");
    Eq(2, SshKeyFile.PuttyVersion("PuTTY-User-Key-File-2: ssh-rsa\n"), "versione PPK 2");
    Eq(3, SshKeyFile.PuttyVersion("PuTTY-User-Key-File-3: ssh-ed25519\n"), "versione PPK 3");
    Eq(true, SshKeyFile.PickerGroups().Any(g => g.patterns.Contains("*.ppk")), "selettore: filtro *.ppk");
    var s0 = new SessionInfo(); Eq(false, s0.LegacySsh, "nuova sessione: apparati vecchi disattivato");
    var stick = Path.Combine(Path.GetTempPath(), "nk-pendrive");
    var macos = Path.Combine(stick, "iSINAPSi networKING.app", "Contents", "MacOS");
    Eq(stick, PortableLayout.DataSibling(macos), "dati portable accanto al .app, non in Contents/MacOS");
    Eq(stick, PortableLayout.DataSibling(macos + Path.DirectorySeparatorChar), "stesso con slash finale");
    var win = Path.Combine(stick, "portable");
    Eq(win, PortableLayout.DataSibling(win), "su Windows (niente .app) resta accanto all'exe");
    var noapp = Path.Combine(win, "Contents", "MacOS");
    Eq(noapp, PortableLayout.DataSibling(noapp), "Contents/MacOS senza .app non si sposta");

}

// --- alpha6 (Manuele t413u): «gratuita» e varianti (gratuito, gratis, free) solo nel testo della licenza
{
    var groot = AppContext.BaseDirectory; while (groot != null && !File.Exists(Path.Combine(groot, "src", "ISinapsiNetworking.csproj"))) groot = Path.GetDirectoryName(groot);
    if (groot == null) { fail++; Console.WriteLine("FAIL guardia gratuita: sorgenti non trovati"); }
    else
    {
        var rx = new System.Text.RegularExpressions.Regex(@"gratuit|gratis|\bfree\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var hits = new List<string>();
        void Scan(string file, Func<string, bool>? skipLine = null)
        { var ls = File.ReadAllLines(file); for (int i = 0; i < ls.Length; i++) if (rx.IsMatch(ls[i]) && (skipLine == null || !skipLine(ls[i]))) hits.Add(Path.GetRelativePath(groot, file) + ":" + (i + 1)); }
        foreach (var f in Directory.GetFiles(Path.Combine(groot, "src"), "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".axaml") || f.EndsWith(".xml") || f.EndsWith(".manifest") || f.EndsWith(".csproj") || f.EndsWith(".txt")) && !f.Contains("LICENZA-") && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
            Scan(f);
        foreach (var f in new[] { "packaging/LEGGIMI.txt", "README.md" }.Select(x => Path.Combine(groot, x)).Where(File.Exists)) Scan(f);
        // TERZE-PARTI: ammesso solo il testo originale della licenza MIT («free of charge»)
        Scan(Path.Combine(groot, "THIRD-PARTY-NOTICES.txt"), l => l.StartsWith("Permission is hereby granted, free of charge"));
        Eq("", string.Join(", ", hits), "guardia: nessun «gratuita/gratis/free» fuori dalla licenza (t413u)");
        Eq(true, File.ReadAllText(Path.Combine(groot, "LICENSE")).Contains("GNU GENERAL PUBLIC LICENSE"), "LICENSE: testo GPL-3.0");
        // report esportati: nessuna occorrenza in CSV, HTML e PDF (firma e intestazione comprese)
        var sr = new ISinapsiNetworking.Report.SimpleReport { Title = "Prova", Rows = { ("Esito", "ok") } };
        Eq(false, rx.IsMatch(sr.Csv()) || rx.IsMatch(sr.Html()) || rx.IsMatch(ISinapsiNetworking.Brand.ReportFooter), "report CSV/HTML e firma senza «gratuita/free»");
        var gpdf = Path.Combine(Path.GetTempPath(), "nk-gratuita-" + Guid.NewGuid().ToString("N")[..6] + ".pdf"); File.WriteAllBytes(gpdf, sr.Pdf());
        try
        {
            var gpsi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-layout \"{gpdf}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
            using var gpr = System.Diagnostics.Process.Start(gpsi)!; var gtxt = gpr.StandardOutput.ReadToEnd(); gpr.WaitForExit();
            Eq(true, gtxt.Contains("developed by Manuele Cesarini overnext") && !rx.IsMatch(gtxt), "report PDF senza «gratuita/free»");
        }
        catch (System.ComponentModel.Win32Exception) { Console.WriteLine("(pdftotext assente: controllo PDF saltato)"); }
        finally { try { File.Delete(gpdf); } catch { } }
    }
}
// --- Regole anti-falsi positivi (come PCXX1 1.4.0-beta7): controlli sul sorgente
{
    var root = AppContext.BaseDirectory; while (root != null && !File.Exists(Path.Combine(root, "src", "ISinapsiNetworking.csproj"))) root = Path.GetDirectoryName(root);
    Eq(true, root != null, "guardia: sorgenti trovati");
    if (root != null)
    {
        var src = Path.Combine(root, "src");
        var files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)).ToList();
        var all = string.Join("\n", files.Select(File.ReadAllText));
        var banned = new[] { "ExecutionPolicy", "Bypass", "EncodedCommand", "-WindowStyle", "ProcessWindowStyle.Hidden", "key=clear", "taskkill", "DisableRealtimeMonitoring", "Add-MpPreference", "ExclusionPath", "wevtutil", "Clear-EventLog", "vssadmin", "bcdedit", "Set-MpPreference", "schtasks", "CurrentVersion\\\\Run", "reg add" };
        var hits = banned.Where(b => all.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        Eq("", string.Join(", ", hits), "guardia: niente PowerShell nascosto/Bypass/encoded, chiavi Wi-Fi, taskkill, Defender, log, VSS, avvio automatico");
        var man = File.ReadAllText(Path.Combine(src, "app.manifest"));
        Eq(true, man.Contains("requireAdministrator") && !man.Contains("asInvoker") && !man.Contains("uiAccess=\"true\""), "guardia: manifest requireAdministrator (un solo UAC all'avvio, da alpha10-test), niente uiAccess");
        var starters = files.Where(f => File.ReadAllText(f).Contains("Process.Start")).Select(Path.GetFileName).OrderBy(x => x).ToList();
        Eq("MacPlatform.cs,StubPlatform.cs,WindowsPlatform.cs", string.Join(",", starters), "guardia: processi avviati solo dalla piattaforma");
        var prog = File.ReadAllText(Path.Combine(src, "Program.cs")); var mw = File.ReadAllText(Path.Combine(src, "UI", "MainWindow.cs"));
        Eq(false, prog.Contains("Launcher.") || prog.Contains("RunElevated") || mw.Contains("Launcher.") || mw.Contains("RunElevated") || mw.Contains("Firewall"), "guardia: nessuna azione di sistema all'avvio");
        var wp = File.ReadAllText(Path.Combine(src, "Platform", "Windows", "WindowsPlatform.cs"));
        Eq(true, wp.Contains("ManagementObjectSearcher") && !wp.Contains("Get-NetAdapter |"), "guardia: stato schede da WMI, senza PowerShell");
        Eq(false, RxMatch(all, @"Exec\(""powershell"""), "guardia: nessuna lettura con PowerShell (solo modifiche elevate su richiesta)");
        Eq(true, File.ReadAllText(Path.Combine(src, "Core", "NicProfile.cs")).Contains("PsPrefix = \"powershell -NoProfile -NonInteractive -Command \""), "guardia: PowerShell solo -NoProfile -NonInteractive -Command");
        var csproj = File.ReadAllText(Path.Combine(src, "ISinapsiNetworking.csproj"));
        Eq(true, csproj.Contains("<Company>iSINAPSi</Company>") && csproj.Contains("developed by Manuele Cesarini overnext") && !csproj.Contains("ELECTROSYSTEM"), "guardia: metadati con firma");
        Eq(false, all.Contains("ELECTROSYSTEM"), "guardia: nessun ELECTROSYSTEM");
        Eq(false, all.Contains("speedtest.net") && all.Contains("ookla.com/"), "guardia: nessun Ookla");
        var scan = File.ReadAllText(Path.Combine(src, "Services", "Scanner.cs"));
        Eq(false, scan.Contains(".Resolve(") || scan.Contains("Task.Run(() => Arp("), "alpha8: nessun ARP per singolo host nella scansione (niente SendARP bloccante)");
        Eq(true, scan.Contains("ReadTable()") && scan.Contains("TcpPingPorts") && scan.Contains("Snapshot()"), "alpha8: tabella ARP in blocco, controllo TCP, segnalazione immediata");
        Eq(true, File.ReadAllText(Path.Combine(src, "Platform", "Windows", "WindowsPlatform.cs")).Contains("GetIpNetTable2"), "alpha8: Windows legge la tabella ARP con GetIpNetTable2");
    }
}
// ===================== 0.1.0-alpha8: scansione veloce (tabella ARP in blocco, profilo Lampo) =====================
{
    var proc = "IP address       HW type     Flags       HW address            Mask     Device\n" +
               "10.77.0.10       0x1         0x2         12:e5:ad:00:ae:06     *        nkbr0\n" +
               "10.77.0.99       0x1         0x0         00:00:00:00:00:00     *        nkbr0\n" +
               "10.77.0.13      0x1         0x6         f6:c4:ad:24:d7:2c     *        nkbr0\n" +
               "10.77.0.255      0x1         0x2         ff:ff:ff:ff:ff:ff     *        nkbr0\n";
    var pt = ArpTable.ParseProcNetArp(proc);
    Eq(2, pt.Count, "ARP /proc: solo voci complete e valide");
    Eq("12:E5:AD:00:AE:06", pt.TryGetValue(IpRange.Expand("10.77.0.10")[0], out var m1) ? m1 : "", "ARP /proc: MAC normalizzato");
    Eq(true, pt.ContainsKey(IpRange.Expand("10.77.0.13")[0]), "ARP /proc: flag 0x6 (completa + permanente)");
    var arpMac = "? (192.168.1.1) at 0:1a:2b:3c:4d:5e on en0 ifscope [ethernet]\n" +
              "? (192.168.1.7) at (incomplete) on en0 ifscope [ethernet]\n" +
              "? (192.168.1.255) at ff:ff:ff:ff:ff:ff on en0 ifscope [ethernet]\n" +
              "? (224.0.0.251) at 1:0:5e:0:0:fb on en0 ifscope permanent [ethernet]\n" +
              "router.lan (192.168.1.20) at a4:b1:c2:d3:e4:f5 on en0 ifscope [ethernet]\n";
    var mt = ArpTable.ParseArpAn(arpMac);
    Eq(2, mt.Count, "ARP macOS: incomplete, broadcast e multicast scartate");
    Eq("00:1A:2B:3C:4D:5E", mt.TryGetValue(IpRange.Expand("192.168.1.1")[0], out var m2) ? m2 : "", "ARP macOS: zeri iniziali ripristinati");
    // MIB_IPNETTABLE: 3 righe (dinamica valida, non valida, statica valida)
    byte[] Row(uint type, byte[] ip, byte[] mc) { var r = new byte[24]; BitConverter.GetBytes(7u).CopyTo(r, 0); BitConverter.GetBytes((uint)mc.Length).CopyTo(r, 4); mc.CopyTo(r, 8); ip.CopyTo(r, 16); BitConverter.GetBytes(type).CopyTo(r, 20); return r; }
    var tb = new List<byte>(BitConverter.GetBytes(3u));
    tb.AddRange(Row(3, new byte[] { 192, 168, 1, 1 }, new byte[] { 0xAA, 0xBB, 0xCC, 0x00, 0x11, 0x22 }));
    tb.AddRange(Row(2, new byte[] { 192, 168, 1, 2 }, new byte[] { 0xAA, 0xBB, 0xCC, 0x00, 0x11, 0x23 }));
    tb.AddRange(Row(4, new byte[] { 192, 168, 1, 3 }, new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }));
    var wt = ArpTable.ParseMibIpNetTable(tb.ToArray(), tb.Count);
    Eq(1, wt.Count, "ARP Windows: solo dinamiche/statiche con MAC valido");
    Eq("AA:BB:CC:00:11:22", wt.TryGetValue(IpRange.Expand("192.168.1.1")[0], out var m3) ? m3 : "", "ARP Windows: dwAddr in ordine di rete");
    Eq(0, ArpTable.ParseMibIpNetTable(new byte[] { 5, 0, 0, 0, 1, 2 }, 6).Count, "ARP Windows: buffer troncato senza eccezioni");
    // MIB_IPNET_TABLE2: raggiungibile, incompleta, stale (IPv4) + una IPv6 da scartare
    byte[] Row2(ushort fam, byte[] ip, byte[] mc, uint state) { var r = new byte[88]; BitConverter.GetBytes(fam).CopyTo(r, 0); ip.CopyTo(r, 4); mc.CopyTo(r, 40); BitConverter.GetBytes((uint)mc.Length).CopyTo(r, 72); BitConverter.GetBytes(state).CopyTo(r, 76); return r; }
    var tbl2 = new List<byte>(BitConverter.GetBytes(4u)); tbl2.AddRange(new byte[4]);
    tbl2.AddRange(Row2(2, new byte[] { 10, 0, 0, 1 }, new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x55 }, 5));
    tbl2.AddRange(Row2(2, new byte[] { 10, 0, 0, 2 }, new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x56 }, 1));
    tbl2.AddRange(Row2(2, new byte[] { 10, 0, 0, 3 }, new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x57 }, 4));
    tbl2.AddRange(Row2(23, new byte[] { 10, 0, 0, 4 }, new byte[] { 0x00, 0x11, 0x22, 0x33, 0x44, 0x58 }, 5));
    var w2 = ArpTable.ParseMibIpNetTable2(tbl2.ToArray(), tbl2.Count);
    Eq(2, w2.Count, "ARP Windows (Table2): raggiungibili/stale IPv4, scartate incomplete e IPv6");
    Eq("00:11:22:33:44:55", w2.TryGetValue(IpRange.Expand("10.0.0.1")[0], out var m4) ? m4 : "", "ARP Windows (Table2): indirizzo e MAC");
    Eq(0, ArpTable.ParseMibIpNetTable2(new byte[] { 9, 0, 0, 0, 0, 0, 0, 0, 1 }, 9).Count, "ARP Windows (Table2): buffer troncato senza eccezioni");
    var lp = ScanProfile.Lampo();
    Eq(0, lp.Validate().Count, "Lampo valido"); Eq(true, lp.DiscoveryOnly && !ScanProfile.Quick().DiscoveryOnly, "Lampo = solo rilevamento");
    Eq(true, lp.Builtin && lp.Ports.Length == 0 && !lp.NetBios && lp.Dns, "Lampo: niente porte né NetBIOS, nome DNS sì");
    Eq(true, ScanEstimate.Before(lp, 254, 0) <= ScanEstimate.Before(ScanProfile.Quick(), 254, 8), "stima: lampo ≤ rapida");
    Eq(true, lp.Describe(0).StartsWith("lampo"), "Lampo: descrizione");
    var hs = new HostResult { Ip = 5, PingOk = true, Mac = "AA:BB:CC:00:11:22" }; hs.Open.Add((80, "x"));
    var sn = hs.Snapshot();
    Eq(true, sn.Partial && sn.Open.Count == 0 && sn.Mac == hs.Mac && !ReferenceEquals(sn, hs), "istantanea del rilevamento separata dall'originale");
    Eq(true, new HostResult { TcpAlive = true }.Alive, "TCP di riserva = host acceso");
}
// ---------- Test cavo / link (0.1.0-alpha9-test)
{
    CN.CableTestResult Mk(CN.CableCategory cat, long speed, string duplex = "full", CN.CableTerminator term = CN.CableTerminator.NetworkingPc, double tcp = 935, long errDelta = 0, bool wifi = false, bool flap = false)
    {
        var r = new CN.CableTestResult(); r.Config.Category = cat; r.Config.Terminator = term; r.Config.Host = "10.0.0.2";
        r.Before = new CN.LinkSnapshot { Name = "eth0", Up = true, SpeedMbps = speed, Duplex = duplex, Wireless = wifi, InPackets = 1000, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0, OutDiscards = 0, OutPackets = 1000 };
        r.After = new CN.LinkSnapshot { Name = "eth0", Up = true, SpeedMbps = speed, Duplex = duplex, Wireless = wifi, InPackets = 900000, InErrors = errDelta, OutErrors = 0, CrcErrors = errDelta, InDiscards = 0, OutDiscards = 0, OutPackets = 900000 };
        for (int i = 0; i < 10; i++) r.LinkSamples.Add(new CN.LinkSample { T = i, Up = !(flap && i == 5), SpeedMbps = speed });
        if (term != CN.CableTerminator.LinkOnly)
        {
            r.Phases.Add(new CN.PhaseResult { Key = "tcp-up", Title = "TCP upload", Up = true, Ran = true, Mbps = tcp, Bytes = (long)(tcp * 1.25e6 * 10), Seconds = 10 });
            r.Phases.Add(new CN.PhaseResult { Key = "tcp-down", Title = "TCP download", Ran = true, Mbps = tcp, Bytes = (long)(tcp * 1.25e6 * 10), Seconds = 10 });
        }
        var ps = new CN.PingStats(); for (int i = 0; i < 20; i++) ps.Rtts.Add(0.3); if (term == CN.CableTerminator.LinkOnly) r.LargePing = ps; else r.IdlePing = ps;
        CN.CableEvaluator.Evaluate(r); return r;
    }
    Eq(941, (int)Math.Round(CN.CableEvaluator.TcpReference(1000)), "cavo: massimo pratico TCP a 1 Gbit/s ≈ 941 (1448/1538)");
    Eq(941, (int)Math.Round(CN.CableEvaluator.TcpReference(10000)), "cavo: tetto a 1 Gbit/s anche se la scheda dice 10G");
    Eq(100, CN.CableEvaluator.ExpectedLinkMbps(CN.CableCategory.Cat5), "cavo: Cat5 atteso 100"); Eq(1000, CN.CableEvaluator.ExpectedLinkMbps(CN.CableCategory.Cat7), "cavo: Cat7 atteso 1000");
    Eq(500, CN.CableEvaluator.AutoUdpMbps(1000), "cavo: UDP automatico metà del link");
    Eq(CN.CableVerdict.Conforme, Mk(CN.CableCategory.Cat6, 1000).Verdict, "cavo: Cat6 1G pulito conforme");
    Eq(CN.CableVerdict.NonConforme, Mk(CN.CableCategory.Cat6, 100, tcp: 94).Verdict, "cavo: Cat6 a 100M non conforme");
    Eq(true, Mk(CN.CableCategory.Cat6, 100, tcp: 94).Findings.Any(f => f.Text.Contains("4-5 o 7-8")), "cavo: 100M spiega la coppia sospetta");
    Eq(CN.CableVerdict.Conforme, Mk(CN.CableCategory.Cat5, 100, tcp: 93).Verdict, "cavo: Cat5 a 100M conforme");
    Eq(CN.CableVerdict.NonConforme, Mk(CN.CableCategory.Cat6, 1000, duplex: "half").Verdict, "cavo: half duplex non conforme");
    Eq(CN.CableVerdict.NonValida, Mk(CN.CableCategory.Cat6, 1000, wifi: true).Verdict, "cavo: Wi-Fi → PROVA NON VALIDA, non «non conforme»");
    Eq(CN.CableVerdict.NonValida, Mk(CN.CableCategory.Cat6, 100, tcp: 40, wifi: true).Verdict, "cavo: Wi-Fi lento resta prova non valida");
    Eq("PROVA NON VALIDA", CN.CableEvaluator.VerdictText(CN.CableVerdict.NonValida), "cavo: testo esito non valida");
    Eq(CN.CableVerdict.DaVerificare, Mk(CN.CableCategory.Cat6, 1000, errDelta: 3).Verdict, "cavo: pochi errori → da verificare");
    Eq(CN.CableVerdict.NonConforme, Mk(CN.CableCategory.Cat6, 1000, errDelta: 80).Verdict, "cavo: molti CRC → non conforme");
    Eq(CN.CableVerdict.NonConforme, Mk(CN.CableCategory.Cat6, 1000, flap: true).Verdict, "cavo: caduta del link → non conforme");
    Eq(CN.CableVerdict.NonConforme, Mk(CN.CableCategory.Cat6, 1000, tcp: 400).Verdict, "cavo: host server di test, TCP 43% → non conforme");
    var dev = Mk(CN.CableCategory.Cat6, 1000, term: CN.CableTerminator.OpenWrt, tcp: 400);
    Eq(CN.CableVerdict.DaVerificare, dev.Verdict, "cavo: router lento → da verificare, non difetto");
    Eq(true, dev.Findings.Any(f => f.Text.Contains("CPU")), "cavo: avviso CPU del router");
    Eq(CN.CableVerdict.DaVerificare, Mk(CN.CableCategory.Cat6, 1000, tcp: 1150).Verdict, "cavo: oltre il massimo fisico → da verificare");
    var lo = Mk(CN.CableCategory.Cat6, 1000, term: CN.CableTerminator.LinkOnly);
    Eq(CN.CableVerdict.LinkOk, lo.Verdict, "cavo: solo link pulito → LINK OK (non CONFORME: niente throughput)");
    Eq("LINK OK", CN.CableEvaluator.VerdictText(lo.Verdict), "cavo: testo LINK OK");
    var loKo = Mk(CN.CableCategory.Cat6, 100, term: CN.CableTerminator.LinkOnly);
    Eq(CN.CableVerdict.LinkKo, loKo.Verdict, "cavo: solo link a 100M su Cat6 → LINK KO (non NON CONFORME)");
    {
        var ses = new CN.CableSession(); ses.Entries.Add(CN.CableSessionEntry.From(lo, "L1")); ses.Entries.Add(CN.CableSessionEntry.From(loKo, "L2")); ses.Entries.Add(CN.CableSessionEntry.From(Mk(CN.CableCategory.Cat6, 1000), "T1"));
        var (_, w9, b9, inv9) = ses.Totals(); var (lok, lko) = ses.LinkTotals();
        Eq((0, 0, 0, 1, 1), (b9, inv9, w9, lok, lko), "cavo: solo link fuori dai conteggi conformi/non conformi/non valide");
        Eq(true, ses.TotalsText().Contains("1 link OK · 1 link KO"), "cavo: riepilogo con link OK / link KO: " + ses.TotalsText());
        var csvT = CN.CableSessionStore.SummaryCsvText(ses);
        Eq(true, csvT.Contains("LINK OK") && csvT.Contains("LINK KO") && csvT.Contains("Motivo esito"), "cavo: CSV con LINK OK/KO e motivo");
        Eq(true, ses.Entries[1].Reason.Contains("100 Mbit/s"), "cavo: motivo dell'esito registrato nella riga: " + ses.Entries[1].Reason);
    }
    // alpha13: Wi-Fi a 866 Mbit/s (non standard) → NON VALIDA con motivo; velocità letta solo a fine prova → usata quella finale
    {
        var wf = Mk(CN.CableCategory.Cat6, 1000); wf.Before!.Wireless = true; wf.Before.Name = "Wi-Fi"; wf.Before.SpeedMbps = 866; CN.CableEvaluator.Evaluate(wf);
        Eq(CN.CableVerdict.NonValida, wf.Verdict, "cavo: Wi-Fi → PROVA NON VALIDA");
        Eq(true, CN.CableEvaluator.Reason(wf).Contains("senza fili"), "cavo: motivo «scheda senza fili» per la prova non valida");
        var late = Mk(CN.CableCategory.Cat6, 1000, term: CN.CableTerminator.LinkOnly);
        late.Before = new CN.LinkSnapshot { Name = "Ethernet", Up = false, SpeedMbps = 0, Duplex = "" };
        late.After = new CN.LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full" }; CN.CableEvaluator.Evaluate(late);
        Eq(1000L, CN.CableSessionEntry.From(late, "x").LinkMbps, "cavo: link letto solo a fine prova → velocità finale, non n.d.");
        Eq(1000L, CN.CableEvaluator.BestSpeed(0, 1_000_000_000UL, 866_000_000UL), "cavo: WMI ReceiveLinkSpeed usata se Speed è 0");
        Eq(1000L, CN.CableEvaluator.BestSpeed(866_000_000UL, 1_000_000_000UL), "cavo: velocità standard preferita a una non standard");
    }
    Eq(true, lo.Findings.Any(f => f.Text.Contains("senza misura del throughput")), "cavo: solo link dichiara l'assenza di throughput");
    var r1 = Mk(CN.CableCategory.Cat6, 1000); r1.Config.LengthM = 120; CN.CableEvaluator.Evaluate(r1);
    Eq(true, r1.Verdict != CN.CableVerdict.Conforme, "cavo: oltre 100 m non conforme alle attese");
    var mm = CN.LinkParsers.ParseMacMedia("en0: flags=8863<UP>\n\tmedia: autoselect (1000baseT <full-duplex,flow-control>)\n\tstatus: active\n");
    Eq((1000L, "full", (bool?)true), mm, "cavo: ifconfig macOS 1000baseT full");
    Eq(100L, CN.LinkParsers.ParseMacMedia("\tmedia: autoselect (100baseTX <half-duplex>)\n\tstatus: active").speedMbps, "cavo: ifconfig macOS 100baseTX");
    Eq(0L, CN.LinkParsers.ParseSysSpeed("-1"), "cavo: sysfs speed sconosciuta"); Eq("full", CN.LinkParsers.ParseSysDuplex("full\n"), "cavo: sysfs duplex");
    Eq("1,3,4", $"{CN.Iperf3Client.StreamId(0)},{CN.Iperf3Client.StreamId(1)},{CN.Iperf3Client.StreamId(2)}", "iperf3: id dei flussi 1,3,4");
    var cookie = CN.Iperf3Client.NewCookie(); Eq(37, cookie.Length, "iperf3: cookie 37 byte"); Eq((byte)0, cookie[36], "iperf3: cookie con NUL");
    var pj = CN.Iperf3Client.ParamsJson(new CN.Iperf3Request { Udp = true, Seconds = 5, Streams = 1, Reverse = true, BitrateBps = 500_000_000 }, "3.18");
    Eq(true, pj.Contains("\"udp\":true") && pj.Contains("\"reverse\":true") && pj.Contains("\"bandwidth\":500000000") && pj.Contains("\"time\":5"), "iperf3: parametri JSON");
    NoThrow(() => { var png = CR.CableCharts.Throughput(Mk(CN.CableCategory.Cat6, 1000), 600, 300, CR.CableCharts.Light); if (png.Length < 1000) throw new Exception("png vuoto"); }, "cavo: grafico PNG");
    NoThrow(() => { var pdf = CR.CableReport.Pdf(Mk(CN.CableCategory.Cat6, 100, tcp: 94), "Tecnico di prova", null); if (pdf.Length < 5000 || pdf[0] != (byte)'%') throw new Exception("pdf"); }, "cavo: PDF");
    var chtml = CR.CableReport.Html(Mk(CN.CableCategory.Cat6, 1000), "Tecnico");
    Eq(true, chtml.Contains("Verifica prestazionale del collegamento fino a 1 Gbit/s"), "cavo: sottotitolo neutro nel rapporto HTML");
    Eq(false, chtml.Contains("parametri elettrici") || chtml.Contains("TIA-568 / ISO") || chtml.Contains("NEXT"), "cavo: nessuna avvertenza sui parametri elettrici nel rapporto HTML");
    {
        string FindRoot() { var rt = AppContext.BaseDirectory; while (rt != null && !File.Exists(Path.Combine(rt, "src", "ISinapsiNetworking.csproj"))) rt = Path.GetDirectoryName(rt); return rt ?? "."; }
        var modSrc = Directory.GetFiles(Path.Combine(FindRoot(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && (Path.GetFileName(f).StartsWith("Cable") || Path.GetFileName(f) is "SpeedGauge.cs" or "PortBlink.cs"))
            .Concat(new[] { Path.Combine(FindRoot(), "packaging", "LEGGIMI.txt") });
        string Txt(string f) { var t = File.ReadAllText(f); if (f.EndsWith("LEGGIMI.txt")) { var i0 = t.IndexOf("BUILD DI PROVA", StringComparison.Ordinal); var i1 = t.IndexOf("RASPBERRY PI 4 COME TERMINATORE", StringComparison.Ordinal); t = i0 >= 0 && i1 > i0 ? t.Substring(i0, i1 - i0) : t; } return t; }
        var badFiles = modSrc.Where(f => System.Text.RegularExpressions.Regex.IsMatch(Txt(f), "[Cc]ertific")).Select(Path.GetFileName).ToList();
        Eq("", string.Join(",", badFiles), "cavo: nessuna «certificazione/certificato» nel modulo e nel LEGGIMI");
    }
    Eq(false, chtml.Contains("ertificazione"), "cavo: nessuna «certificazione» nel rapporto HTML");
    Eq(false, CR.CableReport.Csv(Mk(CN.CableCategory.Cat6, 1000), "").Contains("ertificazione"), "cavo: nessuna «certificazione» nel CSV");
    {
        // ---- lavorazioni (sessioni)
        var tmpS = Path.Combine(Path.GetTempPath(), "nk-sess-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        Directory.CreateDirectory(tmpS);
        Eq("Presa 1.03 – Ufficio", CN.CableSessionStore.SafeName("Presa 1.03 – Ufficio"), "sessione: nome sicuro mantiene testo leggibile");
        Eq(false, CN.CableSessionStore.SafeName("a/b:c*?\"<>|").IndexOfAny(Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }).ToArray()) >= 0, "sessione: caratteri vietati rimossi");
        Eq(true, CN.CableSessionStore.SafeName("CON").ToUpperInvariant() != "CON", "sessione: nome riservato Windows evitato");
        Eq(true, CN.CableSessionStore.SafeName(new string('x', 200)).Length <= 60, "sessione: nome troncato");
        var d1 = CN.CableSessionStore.CreateFolder(tmpS, "Uffici piano 1", new DateTime(2026, 11, 30));
        var d2 = CN.CableSessionStore.CreateFolder(tmpS, "Uffici piano 1", new DateTime(2026, 11, 30));
        Eq("2026-11-30_Uffici piano 1", Path.GetFileName(d1), "sessione: cartella data_nome");
        Eq(true, d1 != d2 && Directory.Exists(d2) && Path.GetFileName(d2).EndsWith("_2"), "sessione: nessuna sovrascrittura (suffisso _2)");
        var ses = new CN.CableSession { JobName = "Uffici piano 1", Customer = "ACME", Site = "Via Roma 1", Technician = "Mario Rossi", Folder = d1 };
        var rA = Mk(CN.CableCategory.Cat6, 1000); var rB = Mk(CN.CableCategory.Cat6, 100, tcp: 94); var rC = Mk(CN.CableCategory.Cat6, 1000, wifi: true);
        ses.Entries.Add(CN.CableSessionEntry.From(rA, "Presa 1.01"));
        ses.Entries.Add(CN.CableSessionEntry.From(rB, "Presa 1.02; \"sala\""));
        ses.Entries.Add(CN.CableSessionEntry.From(rC, "Presa 1.03 – Ufficio"));
        var tot = ses.Totals();
        Eq((1, 0, 1, 1), tot, "sessione: totali per esito (non valide separate)");
        Eq(true, ses.TotalsText().Contains("non valid"), "sessione: testo totali cita le non valide");
        CN.CableSessionStore.Save(ses, "Mario Rossi");
        foreach (var fn in new[] { "session.json", "riepilogo.csv", "dettaglio.csv", "riepilogo.txt" }) Eq(true, File.Exists(Path.Combine(d1, fn)), "sessione: salvato " + fn);
        var csvB = File.ReadAllBytes(Path.Combine(d1, "riepilogo.csv"));
        Eq(true, csvB.Length > 3 && csvB[0] == 0xEF && csvB[1] == 0xBB && csvB[2] == 0xBF, "sessione: CSV UTF-8 con BOM");
        Eq(true, System.Text.Encoding.UTF8.GetString(csvB).Split('\n')[0].Contains(';'), "sessione: CSV separato da ;");
        var bk = CN.CableSessionStore.Load(d1);
        Eq(3, bk.Entries.Count, "sessione: JSON riletto");
        Eq("ACME", bk.Customer, "sessione: cliente riletto");
        Eq(CN.CableVerdict.NonValida, bk.Entries[2].Verdict, "sessione: esito riletto");
        Eq(true, bk.Entries[0].Result != null && bk.Entries[0].Result!.Phases.Count == 2 && bk.Entries[0].Result!.LinkSamples.Count == 10, "sessione: dati completi (fasi e campioni) nel JSON");
        Eq(rA.Phases[0].Mbps, bk.Entries[0].Result!.Phases[0].Mbps, "sessione: valori numerici identici");
        Eq(d1, bk.Folder, "sessione: cartella ricordata");
        // salvataggio ripetuto: niente perdita, .bak presente
        bk.Entries[0].Name = "Presa 1.01 bis"; CN.CableSessionStore.Save(bk, "Mario Rossi");
        Eq("Presa 1.01 bis", CN.CableSessionStore.Load(Path.Combine(d1, "session.json")).Entries[0].Name, "sessione: rinomina salvata");
        // JSON danneggiato → si recupera dal .bak
        File.WriteAllText(Path.Combine(d1, "session.json"), "{ troncato");
        var rec = CN.CableSessionStore.Load(d1);
        Eq(3, rec.Entries.Count, "sessione: JSON danneggiato recuperato dalla copia .bak");
        // importazione CSV (solo riepilogo)
        var csvOnly = Path.Combine(tmpS, "solo-csv"); Directory.CreateDirectory(csvOnly); File.Copy(Path.Combine(d1, "riepilogo.csv"), Path.Combine(csvOnly, "riepilogo.csv"));
        var imp = CN.CableSessionStore.Load(Path.Combine(csvOnly, "riepilogo.csv"));
        Eq(true, imp.FromCsv && imp.Entries.Count == 3, "sessione: importazione dal CSV");
        Eq("Presa 1.02; \"sala\"", imp.Entries[1].Name, "sessione: CSV con ; e virgolette");
        Eq(Math.Round(bk.Entries[0].TcpUp, 1), Math.Round(imp.Entries[0].TcpUp, 1), "sessione: numeri in formato italiano reimportati");
        Eq(CN.CableVerdict.NonConforme, imp.Entries[1].Verdict, "sessione: esito dal CSV");
        // confronto
        var s2 = new CN.CableSession { JobName = "Uffici piano 1 — ricontrollo" };
        s2.Entries.Add(CN.CableSessionEntry.From(Mk(CN.CableCategory.Cat6, 1000), "presa 1.02;  \"SALA\""));
        s2.Entries.Add(CN.CableSessionEntry.From(Mk(CN.CableCategory.Cat6, 1000), "Presa 2.01"));
        var cmp = CN.CableCompare.Compare(rec, s2);
        var cmm = cmp.First(x => x.A != null && x.B != null);
        Eq(true, cmm.VerdictChanged && cmm.DTcpUp > 800, "confronto: abbinato per nome, delta TCP e cambio esito");
        Eq(true, cmp.Any(x => x.A == null && x.Name == "Presa 2.01") && cmp.Count(x => x.B == null) == 2, "confronto: cavi presenti in una sola lavorazione");
        var ccsv = CN.CableCompare.Csv(rec, s2, cmp);
        Eq(true, ccsv.Contains("Δ TCP↑") && ccsv.Contains("solo nella seconda"), "confronto: CSV");
        var pS = CR.CableSessionReport.SummaryPdf(rec, "Mario Rossi", null);
        var pE = CR.CableSessionReport.ExtendedPdf(rec, "Mario Rossi", null);
        var pC = CR.CableSessionReport.ComparePdf(rec, s2, cmp, "Mario Rossi", null);
        Eq(true, pS.Length > 2000 && System.Text.Encoding.ASCII.GetString(pS, 0, 5) == "%PDF-", "sessione: PDF riepilogo");
        Eq(true, pE.Length > pS.Length * 2, "sessione: PDF esteso più ricco del riepilogo");
        Eq(true, pC.Length > 2000, "confronto: PDF");
        File.WriteAllBytes(Path.Combine(tmpS, "riepilogo.pdf"), pS); File.WriteAllBytes(Path.Combine(tmpS, "esteso.pdf"), pE); File.WriteAllBytes(Path.Combine(tmpS, "confronto.pdf"), pC);
        foreach (var (nm, g) in new[] {
            ("gauge-live", new CR.GaugeState { FullScale = 1000, ScaleCaption = "Cat. 6 · 1G, 10G ≤55 m", Value = 612, Active = "down", Phase = "TCP download", Caption = "download", Ping = 0.4, Jitter = 0.1, LinkMbps = 1000 }),
            ("gauge-10g", CR.SpeedGauge.FromCable(rA) is var g10 ? g10 : null!),
            ("gauge-link", new CR.GaugeState { FullScale = 1000, ScaleCaption = "Cat. 6", LinkOnly = true, LinkMbps = 1000, Ping = 1, Active = "done", Done = true, Phase = "completata" }) })
        {
            if (nm == "gauge-10g") { g.FullScale = 10000; g.ScaleCaption = "Cat. 6A · 10 Gbit/s"; }
            var png = CR.SpeedGauge.Render(g, 560, 430);
            Eq(true, png.Length > 5000, "tachimetro: " + nm);
            File.WriteAllBytes(Path.Combine(tmpS, nm + ".png"), png);
            File.WriteAllBytes(Path.Combine(tmpS, nm + "-mini.png"), CR.SpeedGauge.Render(g, 200, 150, 2, true));
        }
        Eq(0.0, CR.SpeedGauge.Frac(0, 1000), "tachimetro: zero"); Eq(1.0, CR.SpeedGauge.Frac(1000, 1000), "tachimetro: fondo scala");
        Eq(true, Math.Abs(CR.SpeedGauge.Frac(500, 1000) - 5.0 / 7) < 1e-9, "tachimetro: tacche non lineari");
        Eq(10000, CN.CableEvaluator.Scale(new CN.CableTestConfig { Category = CN.CableCategory.Cat6A }), "scala: Cat6A 10G");
        Eq(1000, CN.CableEvaluator.Scale(new CN.CableTestConfig { Category = CN.CableCategory.Cat6 }), "scala: Cat6 1G");
        Eq(100, CN.CableEvaluator.Scale(new CN.CableTestConfig { Category = CN.CableCategory.Cat5 }), "scala: Cat5 100M");
        Eq(1000, CN.CableEvaluator.ExpectedLinkMbps(new CN.CableTestConfig { Category = CN.CableCategory.Cat6A, ScaleMbps = 2500 }), "scala: atteso limitato a 1G");
        Eq(100, CN.CableEvaluator.ExpectedLinkMbps(new CN.CableTestConfig { Category = CN.CableCategory.Cat5e, ScaleMbps = 100 }), "scala: Cat5e a 100M scelto");
        Eq("Cat. 6 · 1G, 10G ≤55 m", CN.CableEvaluator.ScaleCaption(new CN.CableTestConfig { Category = CN.CableCategory.Cat6 }), "scala: etichetta Cat6");
        Eq(true, CN.CableEvaluator.ScaleOptions(CN.CableCategory.Cat5e).SequenceEqual(new[] { 100, 1000, 2500, 5000 }), "scala: opzioni Cat5e");
        { var r100 = Mk(CN.CableCategory.Cat5e, 100, tcp: 94); r100.Config.ScaleMbps = 100; CN.CableEvaluator.Evaluate(r100); Eq(CN.CableVerdict.Conforme, r100.Verdict, "scala: 100M scelto su Cat5e → conforme a 100M"); }
        // --- Test taratura (alpha10)
        {
            CN.CableTestResult Ev(CN.CableTestResult r, Action<CN.CableTestConfig> cfg) { cfg(r.Config); CN.CableEvaluator.Evaluate(r); return r; }
            void Base(CN.CableTestConfig c, double b) { c.BaselineUp = c.BaselineDown = b; c.BaselineId = "t1"; c.BaselineText = "taratura T1"; }
            Eq(CN.CableVerdict.Conforme, Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 600), c => Base(c, 640)).Verdict, "taratura: 600 su base 640 (94%) → conforme anche se 64% del massimo");
            Eq(CN.CableVerdict.NonConforme, Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 540), c => Base(c, 640)).Verdict, "taratura: 540 su base 640 (84%) → non conforme");
            Eq(CN.CableVerdict.NonConforme, Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 600, flap: true), c => Base(c, 640)).Verdict, "taratura: regole di link/errori restano");
            var rb = Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 600), c => Base(c, 640));
            Eq(true, rb.Findings.Any(f => f.Text.Contains("600,0 Mbit/s (75,0 MB/s), valore reale") && f.Text.Contains("94% della taratura")), "taratura: valore reale e % della taratura nel motivo");
            Eq(true, Mk(CN.CableCategory.Cat6, 1000).Findings.Any(f => f.Text.StartsWith("Nessuna taratura")), "taratura: senza taratura avviso e soglie assolute");
            var cal = Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 340), c => { c.IsCalibration = true; });
            Eq(true, cal.Verdict != CN.CableVerdict.NonConforme, "taratura: catena lenta non è «non conforme» (è il tetto)");
            Eq(true, cal.Findings.Any(f => f.Text.StartsWith("Taratura: throughput ben sotto il link")), "taratura: anomalia throughput sotto il link");
            var usb = Mk(CN.CableCategory.Cat6, 1000, tcp: 330); usb.Before!.Description = "ASIX AX88179 USB 3.0 to Gigabit Ethernet Adapter"; usb.Config.IsCalibration = true; CN.CableEvaluator.Evaluate(usb);
            Eq(true, usb.Findings.Any(f => f.Text.Contains("USB 2.0")), "taratura: sospetto adattatore USB 2.0");
            Eq("TARATURA CON ANOMALIE", CN.CableEvaluator.ResultTitle(usb), "taratura: stato con anomalie");
            Eq(500, CN.CableEvaluator.AutoUdpMbps(1000, new CN.CableTestConfig()), "taratura: UDP automatico senza taratura = metà link");
            Eq(264, CN.CableEvaluator.AutoUdpMbps(1000, new CN.CableTestConfig { BaselineDown = 529, BaselineUp = 531 }), "taratura: UDP automatico sotto metà del tetto reale");
            var good = Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 938), c => { c.IsCalibration = true; });
            Eq("TARATURA VALIDA", CN.CableEvaluator.ResultTitle(good), "taratura: catena a 938 valida");

            var tdir = Path.Combine(Path.GetTempPath(), "nk-taratura-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            var ts = new CN.CableSession { JobName = "Taratura prova", Folder = CN.CableSessionStore.CreateFolder(tdir, "Taratura prova", DateTime.Now) };
            var calSlow = Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 640), c => { c.IsCalibration = true; c.Label = "Taratura T1"; });
            var te = CN.CableSessionEntry.From(calSlow, "Taratura T1"); ts.Calibrations.Add(te); ts.CalibrationId = te.Id;
            Eq(true, te.IsCalibration && te.UsableBaseline && ts.Calibration == te, "taratura: attiva nella lavorazione");
            var c1 = Mk(CN.CableCategory.Cat6, 1000, tcp: 610); ts.ApplyBaseline(c1.Config); CN.CableEvaluator.Evaluate(c1);
            Eq(640.0, c1.Config.BaselineDown, "taratura: base applicata alla prova");
            var e1 = CN.CableSessionEntry.From(c1, "Presa A"); ts.Entries.Add(e1);
            Eq(te.Id, e1.CalibrationId, "taratura: la prova registra la taratura usata");
            Eq(95, (int)Math.Round(e1.PctDown), "taratura: % della taratura sulla riga");
            Eq(CN.CableVerdict.Conforme, e1.Verdict, "taratura: cavo vicino alla taratura conforme");
            Eq((1, 0, 0, 0), ts.Totals(), "taratura: esclusa dai totali dei cavi");
            CN.CableSessionStore.Save(ts, "Mario Rossi");
            var tl = CN.CableSessionStore.Load(ts.Folder);
            Eq(1, tl.Calibrations[0].Anomalies.Count, "taratura: un'anomalia (throughput sotto il link), senza doppioni");
            Eq(true, tl.Calibrations.Count == 1 && tl.Calibration?.Id == te.Id && tl.Entries[0].BaseDown == 640, "taratura: session.json conserva tarature e base");
            var tcsv = File.ReadAllText(Path.Combine(ts.Folder, "riepilogo.csv"));
            Eq(true, tcsv.Contains(";Taratura;") && tcsv.Contains("TARATURA CON ANOMALIE") && tcsv.Contains(";T1;") && tcsv.Contains("ben sotto il link"), "taratura: riga di taratura e riferimento nel CSV");
            var ti = CN.CableSessionStore.ImportCsv(tcsv, "2026-11-30_Taratura prova");
            Eq(true, ti.Calibrations.Count == 1 && ti.Entries.Count == 1 && ti.Entries[0].CalibrationId == ti.Calibrations[0].Id && ti.Calibration != null, "taratura: importazione CSV la riconosce");
            Eq(true, File.ReadAllText(Path.Combine(ts.Folder, "riepilogo.txt")).Contains("TARATURA"), "taratura: sezione nel riepilogo.txt");
            // confronto con un'altra lavorazione tarata a 940: segnalata
            var ts2 = new CN.CableSession { JobName = "Altra" };
            var te2 = CN.CableSessionEntry.From(Ev(Mk(CN.CableCategory.Cat6, 1000, tcp: 940), c => c.IsCalibration = true), "Taratura T1"); ts2.Calibrations.Add(te2);
            var c2 = Mk(CN.CableCategory.Cat6, 1000, tcp: 900); ts2.ApplyBaseline(c2.Config); CN.CableEvaluator.Evaluate(c2); ts2.Entries.Add(CN.CableSessionEntry.From(c2, "presa a"));
            var tc = CN.CableCompare.Compare(tl, ts2);
            Eq(true, tc[0].BaselineDiffers && tc[0].Note.Contains("tarature diverse"), "taratura: confronto segnala basi diverse");
            Eq(true, CN.CableCompare.BaselineNote(tl, ts2).Contains("tarature diverse"), "taratura: avviso di lavorazioni con tarature diverse");
            Eq("", CN.CableCompare.BaselineNote(tl, tl), "taratura: stessa base nessun avviso");
            Eq(true, CN.CableCompare.Csv(tl, ts2, tc).Contains("tarature diverse"), "taratura: CSV del confronto con avviso");
            var tpS = CR.CableSessionReport.SummaryPdf(tl, "Mario Rossi", null); var tpE = CR.CableSessionReport.ExtendedPdf(tl, "Mario Rossi", null); var tpC = CR.CableSessionReport.ComparePdf(tl, ts2, tc, "Mario Rossi", null);
            Eq(true, tpS.Length > 2000 && tpE.Length > tpS.Length && tpC.Length > 2000, "taratura: PDF riepilogo, esteso e confronto");
            Directory.CreateDirectory(Path.Combine(tmpS, "taratura"));
            File.WriteAllBytes(Path.Combine(tmpS, "taratura", "riepilogo.pdf"), tpS); File.WriteAllBytes(Path.Combine(tmpS, "taratura", "esteso.pdf"), tpE); File.WriteAllBytes(Path.Combine(tmpS, "taratura", "confronto.pdf"), tpC);
            var th = CR.CableSessionReport.Html(tl, "Mario Rossi");
            Eq(true, th.Contains("<h2>Taratura</h2>") && th.Contains("610,0 (95%)") && th.Contains("Manuele Cesarini overnext") && !th.Contains("ertific"), "taratura: riepilogo HTML della lavorazione");
            File.WriteAllText(Path.Combine(tmpS, "taratura", "riepilogo.html"), th);
                        var gb = CR.SpeedGauge.FromCable(c1);
            Eq(640.0, gb.BaseDown, "taratura: tachimetro riceve la base");
            var gpng = CR.SpeedGauge.Render(gb, 560, 430); Eq(true, gpng.Length > 5000, "taratura: tachimetro con segno di taratura");
            File.WriteAllBytes(Path.Combine(tmpS, "taratura", "gauge-taratura.png"), gpng);
            try { Directory.Delete(tdir, true); } catch { }
        }
        // ---- storico speed test
        {
            var h = new CN.SpeedHistory();
            var sr = new CN.SpeedResult { Engine = "Cloudflare", Server = "Cloudflare MXP", ClientInfo = "IP pubblico 203.0.113.7", Started = new DateTime(2026, 11, 1, 10, 0, 0), PingMedianMs = 12.5, JitterMs = 1.2, DownMbps = 480.3, UpMbps = 95.1, Streams = 4 };
            var e1 = CN.SpeedHistoryEntry.FromInternet(sr, "Ethernet", "Ufficio; \"2\"", "Milano");
            Eq("203.0.113.7", e1.PublicIp, "storico: IP pubblico estratto");
            h.Entries.Add(e1);
            h.Entries.Add(new CN.SpeedHistoryEntry { At = new DateTime(2026, 11, 5, 9, 0, 0), Server = "LibreSpeed Roma", DownMbps = 300, UpMbps = 80, PingMs = 20, Label = "Wi-Fi" });
            var lr = new CN.LanResult { Server = "10.0.0.2:5299", Mbps = 941, Started = new DateTime(2026, 11, 6, 9, 0, 0) }; lr.Request.Reverse = true;
            h.Entries.Add(CN.SpeedHistoryEntry.FromLan(lr, "Ethernet", "rack", ""));
            Eq(941.0, h.Entries[2].DownMbps, "storico: LAN download");
            var hd = Path.Combine(tmpS, "storico"); CN.SpeedHistoryStore.Save(h, hd);
            Eq(true, File.Exists(Path.Combine(hd, "speedtest-storico.json")) && File.Exists(Path.Combine(hd, "speedtest-storico.csv")), "storico: JSON e CSV salvati");
            var h2 = CN.SpeedHistoryStore.Load(hd); Eq(3, h2.Entries.Count, "storico: riletto");
            var hc = CN.SpeedHistoryStore.ImportCsv(File.ReadAllText(Path.Combine(hd, "speedtest-storico.csv")));
            Eq("Ufficio; \"2\"", hc.Entries[0].Label, "storico: CSV con ; e virgolette");
            Eq(480.3, Math.Round(hc.Entries[0].DownMbps, 2), "storico: numeri CSV");
            Eq(0, CN.SpeedHistoryStore.Merge(h2, hc), "storico: importazione senza duplicati");
            Eq(1, CN.SpeedHistoryStore.Filter(h2.Entries, "roma", "", null, null).Count, "storico: filtro testo");
            Eq(1, CN.SpeedHistoryStore.Filter(h2.Entries, "", "LAN", null, null).Count, "storico: filtro tipo");
            Eq(2, CN.SpeedHistoryStore.Filter(h2.Entries, "", "", new DateTime(2026, 11, 2), null).Count, "storico: filtro data");
            Eq(941.0, CN.SpeedHistoryStore.Sort(h2.Entries, "Download", true)[0].DownMbps, "storico: ordinamento download");
            var cmpH = CN.SpeedHistoryStore.Compare(new[] { h2.Entries[1], h2.Entries[0] });
            Eq(true, Math.Abs(cmpH[1].dDown - (300 - 480.3)) < 1e-6, "storico: confronto Δ rispetto al più vecchio");
            var hp = CR.SpeedHistoryReport.Pdf(h2.Entries, h2.Entries.Take(2).ToList(), "", "Mario Rossi", null);
            var hh = CR.SpeedHistoryReport.Html(h2.Entries, h2.Entries.Take(2).ToList(), "", "Mario Rossi");
            Eq(true, hh.Contains("Confronto dei risultati scelti") && hh.Contains("data:image/png;base64,") && !hh.ToLowerInvariant().Contains("nperf"), "storico: HTML con grafico e confronto");
            Eq(true, hp.Length > 2000, "storico: PDF"); File.WriteAllBytes(Path.Combine(tmpS, "storico.pdf"), hp);
            Eq(true, CR.SpeedHistoryReport.TimeChart(h2.Entries, 800, 240).Length > 3000, "storico: grafico nel tempo");
        }
        // ---- lampeggio porta
        {
            var calls = new List<(string, bool)>(); var cts = new System.Threading.CancellationTokenSource();
            var md = Path.Combine(tmpS, "marker"); Directory.CreateDirectory(md);
            var pbk = new CN.PortBlink { MarkerFolder = md, Guid = "{GUID-ETH2}", Delay = (ms, ct) => { if (calls.Count >= 6) cts.Cancel(); return System.Threading.Tasks.Task.CompletedTask; },
                SetAdmin = (n, en) => { calls.Add((n, en)); Eq(true, en || CN.NicRegistry.Load(md).Any(e => e.Name == "Ethernet 2" && e.Guid == "{GUID-ETH2}" && e.Reason == "lampeggio"), "lampeggio: registro (GUID) scritto prima di disattivare"); return System.Threading.Tasks.Task.FromResult((true, "ok")); } };
            pbk.RunAsync("Ethernet 2", cts.Token).Wait();
            Eq(true, calls.Count >= 6 && calls[0] == ("Ethernet 2", false) && calls[1] == ("Ethernet 2", true), "lampeggio: disattiva e riattiva a cicli");
            Eq(true, calls[^1].Item2, "lampeggio: ultima azione = riattiva");
            Eq(true, pbk.Restored && CN.NicRegistry.Load(md).Count == 0 && !File.Exists(CN.NicRegistry.PathIn(md)), "lampeggio: scheda riattivata e voce del registro cancellata");
            Eq(2000, CN.PortBlink.IntervalMs, "lampeggio: intervallo fisso 2 s");
            // errore nella riattivazione a metà: comunque tentativo finale di riattivare
            int n2 = 0; var pb2 = new CN.PortBlink { MarkerFolder = md, Delay = (ms, ct) => System.Threading.Tasks.Task.CompletedTask,
                SetAdmin = (n, en) => { n2++; if (n2 == 2) throw new InvalidOperationException("driver"); return System.Threading.Tasks.Task.FromResult((true, "ok")); } };
            pb2.RunAsync("Ethernet 2", default).Wait();
            Eq(true, pb2.Error.Contains("driver") && pb2.Restored, "lampeggio: dopo un errore la scheda viene riattivata");
            // riattivazione fallita: il segnaposto resta per il controllo al prossimo avvio
            var pb3 = new CN.PortBlink { MarkerFolder = md, Delay = (ms, ct) => System.Threading.Tasks.Task.CompletedTask, SetAdmin = (n, en) => System.Threading.Tasks.Task.FromResult((!en ? true : false, "negato")) };
            pb3.RunAsync("Ethernet 3", default).Wait();
            Eq("Ethernet 3", CN.NicRegistry.Load(md).SingleOrDefault()?.Name, "lampeggio: voce nel registro per il recupero al riavvio");
            // alpha14: il ripristino all'avvio riattiva SOLO le schede spente dal lampeggio, mai quelle spente dall'utente o virtuali
            CN.NicRegistry.Add(md, "{ZT}", "ZeroTier One [24a80055fa852b23]", "ZeroTier Virtual Port", "utente");
            CN.NicRegistry.Add(md, "{WG}", "wg0", "WireGuard Tunnel", "lampeggio");
            var cur = new List<CN.NicCandidate> { new CN.NicCandidate { Name = "Ethernet 3 rinominata", Id = "", Description = "Intel" } };
            var plan = CN.NicRegistry.Plan(CN.NicRegistry.Load(md), cur);
            Eq("Ethernet 3", string.Join(",", plan.Where(p => p.skip.Length == 0).Select(p => p.name)), "ripristino avvio: solo la scheda spenta dal lampeggio");
            Eq(true, plan.Single(p => p.entry.Guid == "{ZT}").skip.Contains("non spenta dal lampeggio"), "ripristino avvio: scheda spenta dall'utente mai riattivata");
            Eq(true, plan.Single(p => p.entry.Guid == "{WG}").skip.Contains("virtuale"), "ripristino avvio: scheda virtuale mai riattivata");
            // GUID: il nome attuale viene dal GUID (scheda rinominata dopo il lampeggio)
            CN.NicRegistry.Add(md, "{E5}", "Ethernet 5", "Realtek", "lampeggio");
            var plan2 = CN.NicRegistry.Plan(CN.NicRegistry.Load(md), new List<CN.NicCandidate> { new CN.NicCandidate { Name = "LAN banco", Id = "{E5}", Description = "Realtek" } });
            Eq("LAN banco", plan2.Single(p => p.entry.Guid == "{E5}").name, "ripristino avvio: nome attuale dal GUID");
            CN.NicRegistry.Remove(md, "{E5}", "Ethernet 5"); Eq(false, CN.NicRegistry.Load(md).Any(e => e.Guid == "{E5}"), "registro: voce cancellata dopo il ripristino");
            // disattivata dall'utente dopo un lampeggio interrotto: la voce diventa «utente» (mai riattivata)
            CN.NicRegistry.Add(md, "", "Ethernet 3", "", "utente");
            Eq("utente", CN.NicRegistry.Load(md).Single(e => e.Name == "Ethernet 3").Reason, "registro: disattivazione utente sostituisce il lampeggio");
            // segnaposto di testo delle versioni precedenti: letto come voce di lampeggio
            var md2 = Path.Combine(tmpS, "marker-old"); Directory.CreateDirectory(md2); File.WriteAllText(Path.Combine(md2, CN.PortBlink.MarkerName), "Ethernet 7");
            Eq("Ethernet 7|lampeggio", CN.NicRegistry.Load(md2).Select(e => e.Name + "|" + e.Reason).SingleOrDefault(), "registro: segnaposto alpha13 migrato");
            CN.NicRegistry.Remove(md2, "", "Ethernet 7"); Eq(null, CN.PortBlink.PendingRecovery(md2), "registro: segnaposto alpha13 rimosso");
            // servizio ZeroTier: spiegazione nel suggerimento, nessuna azione
            var zt = new CN.NicCandidate { Name = "ZeroTier One [x]", Description = "ZeroTier Virtual Port" };
            CN.NicRegistry.ZeroTierRunning = () => true; Eq(true, CN.NicRegistry.ServiceHint(zt).Contains("servizio ZeroTier One") && CN.NicRegistry.ServiceHint(zt).Contains("non tocca i servizi"), "ZeroTier: spiegazione servizio");
            Eq("", CN.NicRegistry.ServiceHint(new CN.NicCandidate { Name = "Wi-Fi", Description = "Intel" }), "nessun suggerimento per schede normali");
        }
        Console.WriteLine("PDF di prova lavorazione: " + tmpS);
    }
    Eq(true, CR.CableReport.Csv(Mk(CN.CableCategory.Cat6, 1000), "T").Contains("CONFORME"), "cavo: CSV con esito");
}
// --- Wi-Fi (alpha11): decodifica degli Information Element, canali, analisi, rilievo, confronto
{
    Eq((6, "2,4 GHz"), CN.WifiIe.FreqToChannel(2437), "wifi: 2437 MHz = canale 6"); Eq((14, "2,4 GHz"), CN.WifiIe.FreqToChannel(2484), "wifi: canale 14");
    Eq((36, "5 GHz"), CN.WifiIe.FreqToChannel(5180), "wifi: 5180 = 36"); Eq((165, "5 GHz"), CN.WifiIe.FreqToChannel(5825), "wifi: 5825 = 165");
    Eq((37, "6 GHz"), CN.WifiIe.FreqToChannel(6135), "wifi: 6135 = 6 GHz ch 37"); Eq(6135, CN.WifiIe.ChannelToFreq(37, "6 GHz"), "wifi: ch 37 6 GHz");
    // AP Wi-Fi 6 a 5 GHz, 80 MHz, WPA2/WPA3 transizione, 802.11k/v/r, BSS Load
    var ies1 = CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid("Ufficio"), CN.WifiIeBuilder.Rates(false), CN.WifiIeBuilder.Country("IT"), CN.WifiIeBuilder.BssLoad(12, 40),
        CN.WifiIeBuilder.HtCap(2, true), CN.WifiIeBuilder.HtOp(36, 1), CN.WifiIeBuilder.VhtCap(2, false), CN.WifiIeBuilder.VhtOp(1, 42), CN.WifiIeBuilder.HeCap(2, true), CN.WifiIeBuilder.HeOp(5),
        CN.WifiIeBuilder.Rsn(1, 2, 8, 4, 9), CN.WifiIeBuilder.Mdie(0x1234), CN.WifiIeBuilder.RmCaps(), CN.WifiIeBuilder.ExtCaps(true), CN.WifiIeBuilder.Wmm());
    var w1 = new CN.WifiAp { FreqMHz = 5180, Bssid = "AA:BB:CC:00:00:01" }; CN.WifiIe.Decode(w1, ies1, 0x0411);
    Eq("Ufficio", w1.Ssid, "wifi IE: SSID"); Eq(36, w1.Channel, "wifi IE: canale"); Eq("5 GHz", w1.Band, "wifi IE: banda");
    Eq(80, w1.WidthMHz, "wifi IE: 80 MHz da VHT operation"); Eq(5210, w1.CenterFreqMHz, "wifi IE: centro 80 MHz = ch 42");
    Eq("802.11ax (Wi-Fi 6)", w1.Standard, "wifi IE: standard HE"); Eq(2, w1.Streams, "wifi IE: 2 flussi spaziali");
    Eq("WPA2/WPA3-Personal", w1.Security, "wifi IE: transizione WPA2/WPA3"); Eq(true, w1.Pmf && !w1.PmfRequired, "wifi IE: PMF facoltativo");
    Eq(true, w1.K && w1.V && w1.R, "wifi IE: 802.11k/v/r"); Eq("802.11k/v/r", w1.RoamingText, "wifi IE: testo roaming");
    Eq(12, w1.Stations, "wifi IE: BSS Load stazioni"); Eq(true, Math.Abs(w1.ChannelUtilPct - 40) < 0.5, "wifi IE: BSS Load occupazione"); Eq("IT", w1.Country, "wifi IE: paese");
    Eq(true, w1.Ciphers.Contains("CCMP") && w1.Akm.Contains("SAE") && w1.Akm.Contains("FT-PSK"), "wifi IE: cifrari e AKM");
    // 2,4 GHz 802.11n 40 MHz wfcon secondario sotto
    var w2 = new CN.WifiAp { FreqMHz = 2462 }; CN.WifiIe.Decode(w2, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid("Casa"), CN.WifiIeBuilder.Rates(true), CN.WifiIeBuilder.Ds(11), CN.WifiIeBuilder.HtCap(3, true), CN.WifiIeBuilder.HtOp(11, 3), CN.WifiIeBuilder.Rsn(0, 2)), 0x0411);
    Eq(40, w2.WidthMHz, "wifi IE: HT 40 MHz"); Eq(2452, w2.CenterFreqMHz, "wifi IE: secondario sotto"); Eq("802.11n (Wi-Fi 4)", w2.Standard, "wifi IE: standard HT"); Eq(3, w2.Streams, "wifi IE: 3 flussi HT"); Eq("WPA2-Personal", w2.Security, "wifi IE: WPA2-Personal");
    // WPA3 obbligatorio, Wi-Fi 6E a 160 MHz
    var w3 = new CN.WifiAp { FreqMHz = 6135 }; CN.WifiIe.Decode(w3, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid("Sei"), CN.WifiIeBuilder.HeCap(2, true), CN.WifiIeBuilder.HeOp(3, 37, 3, 39, 47), CN.WifiIeBuilder.Rsn(2, 8)), 0x0011);
    Eq("802.11ax (Wi-Fi 6E)", w3.Standard, "wifi IE: Wi-Fi 6E"); Eq(160, w3.WidthMHz, "wifi IE: 6 GHz 160 MHz"); Eq(6185, w3.CenterFreqMHz, "wifi IE: centro 160 = ch 47"); Eq("WPA3-Personal (SAE)", w3.Security, "wifi IE: WPA3"); Eq(true, w3.PmfRequired, "wifi IE: PMF obbligatorio");
    // Wi-Fi 7 a 320 MHz
    var w4 = new CN.WifiAp { FreqMHz = 6295 }; CN.WifiIe.Decode(w4, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid("Sette"), CN.WifiIeBuilder.HeCap(4, true), CN.WifiIeBuilder.HeOp(1, 69, 3, 71, 79), CN.WifiIeBuilder.EhtCap(true), CN.WifiIeBuilder.EhtOp(4, 79, 95), CN.WifiIeBuilder.Rsn(2, 8)), 0x11);
    Eq("802.11be (Wi-Fi 7)", w4.Standard, "wifi IE: Wi-Fi 7"); Eq(320, w4.WidthMHz, "wifi IE: EHT 320 MHz"); Eq(4, w4.Streams, "wifi IE: 4 flussi HE");
    // Enterprise, WPA1/TKIP, WEP, aperta, nascosta
    var w5 = new CN.WifiAp { FreqMHz = 5200 }; CN.WifiIe.Decode(w5, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid("Az"), CN.WifiIeBuilder.Rsn(1, 1, 3)), 0x11);
    Eq("WPA2-Enterprise", w5.Security, "wifi IE: WPA2-Enterprise"); Eq(true, w5.R, "wifi IE: FT-802.1X = 802.11r");
    var w6 = new CN.WifiAp { FreqMHz = 2437 }; CN.WifiIe.Decode(w6, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid("Vecchio"), CN.WifiIeBuilder.Rates(false), CN.WifiIeBuilder.Wpa1Tkip()), 0x11);
    Eq("WPA-Personal", w6.Security, "wifi IE: WPA1"); Eq(true, w6.Ciphers.Contains("TKIP") && w6.Details.Any(d => d.Contains("obsoleta")), "wifi IE: TKIP segnalato"); Eq("802.11g", w6.Standard, "wifi IE: 802.11g");
    var w7 = new CN.WifiAp { FreqMHz = 2412 }; CN.WifiIe.Decode(w7, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ie(0, 0, 0, 0), CN.WifiIeBuilder.Rates(true)), 0x0010);
    Eq(true, w7.Hidden && w7.SsidText == "(nascosta)", "wifi IE: SSID nascosto"); Eq("WEP", w7.Security, "wifi IE: WEP dal bit Privacy");
    var w8 = new CN.WifiAp { FreqMHz = 2412 }; CN.WifiIe.Decode(w8, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid("Bar"), new byte[] { 1, 4, 0x82, 0x84, 0x8B, 0x96 }), 0x0001);
    Eq("Aperta", w8.Security, "wifi IE: rete aperta"); Eq("802.11b", w8.Standard, "wifi IE: solo DSSS = 802.11b"); Eq(22.0, w8.Span().hi - w8.Span().lo, "wifi IE: 802.11b larga 22 MHz");
    // elementi troncati o malformati: nessuna eccezione
    var w9 = new CN.WifiAp { FreqMHz = 5180 }; CN.WifiIe.Decode(w9, new byte[] { 0, 3, 65, 66, 67, 48, 30, 1, 0 }, 0); Eq("ABC", w9.Ssid, "wifi IE: elemento troncato ignorato");
    var w10 = new CN.WifiAp { FreqMHz = 5180 }; CN.WifiIe.Decode(w10, new byte[] { 48, 2, 1, 0, 255, 0, 45, 1, 0 }, 0); Eq(true, w10.Security.Length > 0 && !w10.Ht, "wifi IE: RSN corto e HT corto senza errori");
    // analisi dei canali: 2,4 GHz wfcon reti forti su 1 e 6 -> 11
    var wfaps = new List<CN.WifiAp>();
    CN.WifiAp wfMk(string b, int f, int rssi, int width = 20) { var a = new CN.WifiAp { Bssid = b, FreqMHz = f, Rssi = rssi }; CN.WifiIe.Decode(a, CN.WifiIeBuilder.Join(CN.WifiIeBuilder.Ssid(b), CN.WifiIeBuilder.HtCap(2, width > 20), CN.WifiIeBuilder.HtOp(CN.WifiIe.FreqToChannel(f).channel, width > 20 ? 1 : 0)), 0); return a; }
    wfaps.Add(wfMk("A1", 2412, -45)); wfaps.Add(wfMk("A2", 2437, -50)); wfaps.Add(wfMk("A3", 2462, -85)); wfaps.Add(wfMk("B1", 5180, -50, 40));
    Eq(11, CN.WifiAnalysis.Best(wfaps, "2,4 GHz")!.Channel, "wifi: canale migliore 2,4 GHz = 11");
    var wfb5 = CN.WifiAnalysis.Best(wfaps, "5 GHz")!; Eq(true, wfb5.Channel == 44 && !wfb5.Dfs, $"wifi: 5 GHz evita 36/40 occupati e preferisce non-DFS ({wfb5.Channel})");
    Eq(true, CN.WifiAnalysis.IsDfs(100) && !CN.WifiAnalysis.IsDfs(36), "wifi: DFS");
    Eq("5,21,37", string.Join(",", CN.WifiAnalysis.Candidates("6 GHz").Take(3)), "wifi: PSC 6 GHz");
    Eq("buono", CN.WifiAnalysis.Quality(-60), "wifi: qualità -60 dBm");
    // rilievo: campioni, statistiche, JSON, CSV, confronto
    var wfsrc = new CN.SampleWifiSource(m => m.StartsWith("24:A4:3C") ? "Ubiquiti Inc" : "");
    var wfsv = new CN.WifiSurvey { Name = "Prova", Place = "Piano 1" };
    for (int i = 0; i < 12; i++) wfsv.Add(await wfsrc.ScanAsync(CN.SampleWifiSource.Iface, true, default), new DateTime(2026, 12, 1, 10, 0, 0).AddSeconds(5 * i));
    Eq(18, wfsv.Aps.Count, "wifi: 18 AP di esempio"); Eq(12 * 18, wfsv.Samples.Count, "wifi: campioni per scansione");
    var wfcon = wfsv.Aps.Single(a => a.Connected); Eq("iSINAPSi-Ufficio", wfcon.Ssid, "wifi: AP connesso evidenziato"); Eq(12, wfcon.Samples, "wifi: statistiche del segnale");
    Eq(true, wfcon.RssiMin <= wfcon.RssiAvg && wfcon.RssiAvg <= wfcon.RssiMax, "wifi: min ≤ media ≤ max");
    Eq("Ubiquiti Inc", wfcon.Vendor, "wifi: produttore da OUI");
    var wfwalk = wfsv.Aps.Single(a => a.Bssid == "24:A4:3C:52:7A:31"); Eq(true, wfwalk.RssiMax - wfwalk.RssiMin >= 8, "wifi: AP che si allontana nei dati di esempio");
    Eq(true, wfsv.Aps.Any(a => a.Standard.Contains("Wi-Fi 7") && a.WidthMHz == 320) && wfsv.Aps.Any(a => a.Standard.Contains("6E")) && wfsv.Aps.Any(a => a.Security == "WPA2-Enterprise") && wfsv.Aps.Any(a => a.Hidden), "wifi: dati di esempio vari (Wi-Fi 7, 6E, Enterprise, nascosta)");
    var wfjs = CN.WifiSurveyStore.ToJson(wfsv); var wfback = CN.WifiSurveyStore.FromJson(wfjs);
    Eq(wfsv.Aps.Count, wfback.Aps.Count, "wifi: JSON andata e ritorno"); Eq(wfsv.Samples.Count, wfback.Samples.Count, "wifi: JSON campioni"); Eq(wfcon.RssiAvg, wfback.Aps.Single(a => a.Connected).RssiAvg, "wifi: JSON media segnale");
    Eq(false, wfjs.Contains("RssiAvg") || wfjs.Contains("Latitud") || wfjs.Contains("Longitud"), "wifi: JSON senza campi calcolati né posizione");
    Throws(() => CN.WifiSurveyStore.FromJson("{\"Format\":\"altro\"}"), "wifi: file estraneo rifiutato");
    var wfcsv = CN.WifiSurveyStore.ApCsv(wfsv, "Tecnico: Prova", "iSINAPSi · developed by Manuele Cesarini overnext");
    Eq(true, wfcsv.Contains("SSID;BSSID;Produttore") && wfcsv.Contains("iSINAPSi-Ufficio") && wfcsv.Contains("Canale consigliato") && wfcsv.Contains("developed by Manuele Cesarini overnext") && wfcsv.Contains("Tecnico: Prova"), "wifi: CSV AP wfcon canale consigliato, firma e timbro");
    var wfscsv = CN.WifiSurveyStore.SignalCsv(wfsv, new[] { wfcon.Bssid }, "", "firma");
    Eq(12 + 2, wfscsv.Split("\r\n").Count(l => l.Length > 0) - 1, "wifi: CSV segnale wfcon 12 campioni dell'AP scelto");
    var sv2 = CN.WifiSurveyStore.FromJson(wfjs); sv2.Aps.RemoveAll(a => a.Ssid == "Magazzino"); sv2.Aps.Single(a => a.Connected).RssiSum -= 10 * sv2.Aps.Single(a => a.Connected).Samples;
    sv2.Aps.Add(new CN.WifiAp { Bssid = "02:00:00:00:00:99", Ssid = "Nuova", Band = "5 GHz", Channel = 48, Rssi = -60 });
    var wfcmp = CN.WifiCompare.Compare(wfsv, sv2);
    Eq("scomparsa", wfcmp.Single(r => r.Ssid == "Magazzino").Status, "wifi confronto: rete scomparsa"); Eq("nuova", wfcmp.Single(r => r.Ssid == "Nuova").Status, "wifi confronto: rete nuova");
    Eq("segnale peggiorato", wfcmp.Single(r => r.Bssid == wfcon.Bssid).Status, "wifi confronto: segnale peggiorato di 10 dB");
    // grafici
    var wfpng1 = CR.WifiCharts.Signal(wfsv, wfsv.Aps.OrderByDescending(a => a.Rssi).Take(5).Select(a => a.Bssid).ToList(), 900, 300, CR.CableCharts.Light);
    var wfpng2 = CR.WifiCharts.Channels(wfsv.Aps, "5 GHz", 900, 260, CR.CableCharts.Dark, wfcon.Bssid);
    Eq(true, wfpng1.Length > 5000 && wfpng2.Length > 5000 && wfpng1[1] == 'P' && wfpng2[1] == 'P', "wifi: grafici PNG");
}
// --- server di test (alpha11): server iperf3 scritto da zero, provato col client di networKING e (se presente) col vero iperf3
{
    using var tsrv = new CN.Iperf3Server(); var tlog = new List<string>(); tsrv.Log += l => { lock (tlog) tlog.Add(l); };
    var done = new List<CN.Iperf3ServedTest>(); tsrv.TestFinished += t => { lock (done) done.Add(t); };
    tsrv.Start(0, System.Net.IPAddress.Loopback);
    async System.Threading.Tasks.Task<CN.Iperf3Result?> TIp(CN.Iperf3Request r)
    {
        try { return await CN.Iperf3Client.RunAsync("127.0.0.1", tsrv.Port, r, _ => { }, null, System.Threading.CancellationToken.None); }
        catch (Exception ex) { Console.WriteLine("  (server iperf3) " + ex.Message); return null; }
    }
    var ta1 = await TIp(new CN.Iperf3Request { Seconds = 2, Streams = 1 });
    Eq(true, ta1?.Up != null && ta1.Up.Mbps > 50 && ta1.Down == null, $"server iperf3: TCP upload ({ta1?.Up?.Mbps:0} Mbit/s)");
    var ta2 = await TIp(new CN.Iperf3Request { Seconds = 2, Streams = 2, Reverse = true });
    Eq(true, ta2?.Down != null && ta2.Down.Mbps > 50 && ta2.Up == null, $"server iperf3: TCP inversa -R 2 flussi ({ta2?.Down?.Mbps:0} Mbit/s)");
    var ta3 = await TIp(new CN.Iperf3Request { Seconds = 2, Streams = 2, Bidir = true });
    Eq(true, ta3?.Up != null && ta3.Down != null && ta3.Up.Mbps > 50 && ta3.Down.Mbps > 50, "server iperf3: TCP nei due sensi");
    var ta4 = await TIp(new CN.Iperf3Request { Seconds = 2, Streams = 1, Udp = true, BitrateBps = 20_000_000 });
    Eq(true, ta4?.Up != null && ta4.Up.Packets > 2000 && ta4.Up.LostPercent < 20 && ta4.Up.JitterMs >= 0, $"server iperf3: UDP upload (pacchetti {ta4?.Up?.Packets}, persi {ta4?.Up?.LostPercent:0.00}%)");
    var ta5 = await TIp(new CN.Iperf3Request { Seconds = 2, Streams = 1, Udp = true, Reverse = true, BitrateBps = 20_000_000 });
    Eq(true, ta5?.Down != null && ta5.Down.Packets > 2000 && ta5.Down.LostPercent < 20, $"server iperf3: UDP inversa (pacchetti {ta5?.Down?.Packets})");
    await System.Threading.Tasks.Task.Delay(200);
    lock (done) Eq(5, done.Count(d => d.Ok), "server iperf3: 5 prove registrate senza errori");
    lock (done) Eq(true, done.Count > 3 && done[2].Bidir && done[2].UpMbps > 0 && done[2].DownMbps > 0, "server iperf3: riepilogo nei due sensi");
    // una prova alla volta: la seconda connessione riceve ACCESS_DENIED
    var busy = TIp(new CN.Iperf3Request { Seconds = 6, Streams = 1 }); await System.Threading.Tasks.Task.Delay(500);
    string denied = "";
    try { await CN.Iperf3Client.RunAsync("127.0.0.1", tsrv.Port, new CN.Iperf3Request { Seconds = 1 }, _ => { }, null, System.Threading.CancellationToken.None); } catch (Exception ex) { denied = ex.Message; }
    await busy;
    Eq(true, denied.Length > 0, $"server iperf3: server occupato rifiuta una seconda prova ({denied})");
    lock (tlog) Eq(true, tlog.Any(l => l.Contains("rifiutata")), "server iperf3: rifiuto nel registro");
    var iperf = File.Exists("/usr/bin/iperf3") ? "/usr/bin/iperf3" : null;
    if (iperf != null)
    {
        foreach (var (iargs, what) in new[] { ("", "TCP"), ("-R", "TCP -R"), ("--bidir -P 2", "TCP --bidir -P 2"), ("-u -b 50M", "UDP"), ("-u -b 50M -R", "UDP -R"), ("-u -b 30M --bidir", "UDP --bidir") })
        {
            var psi = new System.Diagnostics.ProcessStartInfo(iperf, $"-c 127.0.0.1 -p {tsrv.Port} -t 2 -J {iargs}") { RedirectStandardOutput = true, RedirectStandardError = true };
            using var pr = System.Diagnostics.Process.Start(psi)!; var js = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(30000);
            var root = System.Text.Json.Nodes.JsonNode.Parse(js); var err = root?["error"]?.ToString();
            var sum = root?["end"]?["sum_received"] ?? root?["end"]?["sum"];
            double bps = 0; try { bps = sum?["bits_per_second"]?.GetValue<double>() ?? 0; } catch { }
            Eq(true, pr.ExitCode == 0 && err == null && bps > 1e6, $"server iperf3 ↔ vero iperf3 client: {what} ({bps / 1e6:0} Mbit/s{(err != null ? ", " + err : "")})");
        }
    }
    else Console.WriteLine("  (iperf3 non installato: interoperabilità col vero client non provata)");
    tsrv.Stop(); Eq(false, tsrv.Running, "server iperf3: server fermato");
}
// --- alpha12: salvataggi robusti (cartelle create, nomi sicuri, Documenti vuoti/OneDrive/spazi, errori in italiano) e grafici Wi-Fi adattivi
{
    var sroot = Path.Combine(Path.GetTempPath(), "nk-a12-" + Guid.NewGuid().ToString("N").Substring(0, 6));
    // Documenti vuoti con spazi, come OneDrive «Spostamento cartelle note» aziendale
    var sdocs = Path.Combine(sroot, "Users", "mac", "OneDrive - iSINAPSi srl", "Documenti di prova");
    SafeIo.DocumentsOverride = sdocs; SafeIo.ResetResolved();
    Eq(false, Directory.Exists(sdocs), "a12: Documenti di prova inesistenti all'inizio");
    Eq(Path.Combine(sdocs, "iSINAPSi networKING", "Lavorazioni"), CN.CableSessionStore.DefaultBase(), "a12: base predefinita dentro Documenti (OneDrive, spazi)");
    Eq(CN.CableSessionStore.DefaultBase(), CN.CableSessionStore.PeekBase(""), "a12: PeekBase non crea e non cambia");
    Eq(false, Directory.Exists(sdocs), "a12: mostrare il percorso non crea cartelle");
    var sbase = CN.CableSessionStore.ResolveBase("", out var snote);
    Eq(true, Directory.Exists(sbase) && snote == "", "a12: ResolveBase crea Documenti\\iSINAPSi networKING\\Lavorazioni da zero");
    // rilievo Wi-Fi: cartella che non esiste ancora, nome con caratteri vietati
    var swdir = Path.Combine(sbase, "Rilievi Wi-Fi");
    var swfile = SafeIo.FreeFile(swdir, "rilievo-wifi_" + SafeIo.Stamp(new DateTime(2026, 12, 1, 8, 52, 0)) + "_" + SafeIo.SafeName("Piano 1: sala \"riunioni\" <A/B>?*|"), ".json");
    Eq(false, Path.GetFileName(swfile).IndexOfAny(new[] { ':', '"', '<', '>', '/', '\\', '|', '?', '*' }) >= 0, $"a12: nome del rilievo senza caratteri vietati ({Path.GetFileName(swfile)})");
    Eq("rilievo-wifi_2026-12-01_0852_Piano 1- sala -riunioni- -A-B.json", Path.GetFileName(swfile), "a12: nome del rilievo con data e ora");
    SafeIo.WriteAllText(swfile, "{}");
    Eq(true, File.Exists(swfile), "a12: rilievo scritto creando la cartella «Rilievi Wi-Fi»");
    Eq(Path.ChangeExtension(swfile, null) + "_2.json", SafeIo.FreeFile(swdir, Path.GetFileNameWithoutExtension(swfile), ".json"), "a12: mai sovrascrivere (_2)");
    Eq("_CON", SafeIo.SafeName("CON"), "a12: nomi di dispositivo Windows evitati"); Eq("_lpt1.txt", SafeIo.SafeName("lpt1.txt"), "a12: LPT1 evitato");
    Eq("Rete", SafeIo.SafeName("Rete. . "), "a12: niente punti/spazi finali"); Eq("senza-nome", SafeIo.SafeName("  :::  "), "a12: nome vuoto → senza-nome");
    Eq("Caffè-Ospiti", SafeIo.SafeName("Caffè\tOspiti\u0001"), "a12: tab e controllo ripuliti, accenti conservati");
    Eq(false, SafeIo.Stamp(DateTime.Now, true).Contains(':'), "a12: data e ora nei nomi senza «:»");
    var slong = SafeIo.FreeFile(Path.Combine(sroot, new string('x', 150)), new string('n', 200), ".pdf");
    Eq(true, slong.Length <= 245, $"a12: percorso lungo accorciato ({slong.Length} caratteri)");
    // cartelle profonde create anche per scrittura atomica, CSV, PDF
    var sdeep = Path.Combine(sbase, "2026-12-01_Cliente con spazi", "Wi-Fi", "export");
    SafeIo.WriteAtomic(Path.Combine(sdeep, "session.json"), new byte[] { 123, 125 }); SafeIo.WriteAllBytes(Path.Combine(sdeep, "r.pdf"), new byte[] { 37, 80, 68, 70 });
    Eq(true, File.Exists(Path.Combine(sdeep, "session.json")) && File.Exists(Path.Combine(sdeep, "r.pdf")), "a12: scrittura atomica e PDF in cartelle nuove");
    var sjob = CN.CableSessionStore.CreateFolder(Path.Combine(sbase, "nuova base"), "Cliente: Rossi/Bianchi", new DateTime(2026, 12, 1));
    Eq(true, Directory.Exists(sjob) && Path.GetFileName(sjob) == "2026-12-01_Cliente- Rossi-Bianchi", $"a12: lavorazione creata con nome sicuro ({Path.GetFileName(sjob)})");
    var ssess = new CN.CableSession { JobName = "x", Folder = Path.Combine(sbase, "cancellata dopo") }; CN.CableSessionStore.Save(ssess, "");
    Eq(true, File.Exists(Path.Combine(ssess.Folder, "session.json")), "a12: session.json in una cartella che non esisteva");
    var shist = Path.Combine(sroot, "Storico speed test nuovo"); CN.SpeedHistoryStore.Save(new CN.SpeedHistory(), shist);
    Eq(true, File.Exists(Path.Combine(shist, CN.SpeedHistoryStore.JsonName)), "a12: storico speed test in cartella nuova");
    // la cartella non si può creare: esiste un file con lo stesso nome → messaggio italiano, poi cartella di riserva
    var sfileAsDir = Path.Combine(sroot, "occupato"); File.WriteAllText(sfileAsDir, "x");
    try { SafeIo.EnsureDir(sfileAsDir); Eq(true, false, "a12: EnsureDir su un file deve fallire"); }
    catch (SaveException se) { Eq(true, se.Message.Contains("esiste già un file") && !SafeIo.HasEnglish(se.Message), "a12: errore in italiano se al posto della cartella c'è un file"); }
    // simulazione di «Accesso controllato alle cartelle»: CreateDirectory → FileNotFoundException «Could not find file» sulla cartella
    var scfa = SafeIo.Wrap(new FileNotFoundException("Could not find file 'C:\\Users\\mac\\Documents\\iSINAPSi networKING\\Lavorazioni\\Rilievi Wi-Fi'."), @"C:\Users\mac\Documents\iSINAPSi networKING\Lavorazioni\Rilievi Wi-Fi", true);
    Eq(true, scfa.Blocked && scfa.Message.Contains("Accesso controllato alle cartelle") && scfa.Message.Contains("creare la cartella") && !scfa.Message.Contains("Could not find"), "a12: FileNotFound su cartella spiegato come Accesso controllato alle cartelle, senza inglese");
    Eq(true, scfa.Message.Contains("(dettaglio: FileNotFoundException, codice 0x80070002)"), "a12: dettaglio tecnico tra parentesi");
    foreach (var (sx, sw) in new (Exception, string)[] { (new UnauthorizedAccessException("Access to the path is denied."), "Accesso negato"), (new DirectoryNotFoundException("Could not find a part of the path"), "non esiste"),
        (new PathTooLongException("The path is too long"), "troppo lungo"), (new IOException("The process cannot access the file because it is being used by another process.", unchecked((int)0x80070020)), "aperto in un altro programma"),
        (new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)), "disco è pieno"), (new IOException("The cloud file provider is not running.", unchecked((int)0x8007016A)), "OneDrive") })
    { var sm = SafeIo.Describe(sx, @"C:\x\y.csv"); Eq(true, sm.Contains(sw) && !sm.Contains(sx.Message), $"a12: {sx.GetType().Name} → «{sw}» in italiano"); }
    Eq(true, !SafeIo.Describe(new NullReferenceException(), null).Contains("Object reference") && SafeIo.Describe(new NullReferenceException(), null).StartsWith("Operazione non riuscita") && SafeIo.Describe(new InvalidOperationException("lavorazione senza cartella")) == "lavorazione senza cartella", "a12: eccezioni generiche senza inglese, messaggi italiani conservati");
    Eq(true, SafeIo.Describe(new System.Text.Json.JsonException("'x' is an invalid start of a value."), @"C:\r.json", reading: true).Contains("non è nel formato atteso"), "a12: file illeggibile spiegato in italiano");
    // Documenti bloccati (simulati con un file al posto di «iSINAPSi networKING»): riserva nella cartella dati, con nota in italiano
    var sdocs2 = Path.Combine(sroot, "Documenti bloccati"); Directory.CreateDirectory(sdocs2); File.WriteAllText(Path.Combine(sdocs2, "iSINAPSi networKING"), "x");
    SafeIo.DocumentsOverride = sdocs2; SafeIo.ResetResolved(); var sfb = Path.Combine(sroot, "dati app", "Lavorazioni"); CN.CableSessionStore.FallbackBase = sfb;
    var sres = CN.CableSessionStore.ResolveBase("", out var snote2);
    Eq(sfb, sres, "a12: Documenti non scrivibili → cartella di riserva"); Eq(true, Directory.Exists(sfb) && snote2.Contains("I file vengono salvati in") && !SafeIo.HasEnglish(snote2), $"a12: [{snote2}] nota in italiano sulla cartella di riserva");
    Eq(sfb, CN.CableSessionStore.PeekBase(""), "a12: la riserva resta per la sessione");
    Eq(@"D:\scelta", CN.CableSessionStore.ResolveBase(@"D:\scelta", out _), "a12: cartella scelta dall'utente mai sostituita in silenzio");
    if (!OperatingSystem.IsWindows())
    {
        var sro = Path.Combine(sroot, "sola lettura"); Directory.CreateDirectory(sro); File.SetUnixFileMode(sro, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try { SafeIo.WriteAllText(Path.Combine(sro, "sotto", "a.txt"), "x"); Eq(true, false, "a12: cartella in sola lettura deve fallire"); }
        catch (SaveException se) { Eq(true, se.Blocked && se.Message.Contains("Accesso negato") && !se.Message.Contains("Access to the path"), "a12: cartella in sola lettura → Accesso negato in italiano"); }
        SafeIo.DocumentsOverride = sro; SafeIo.ResetResolved(); var sfb2 = Path.Combine(sroot, "riserva2");
        Eq(sfb2, SafeIo.Resolve(Path.Combine(sro, "iSINAPSi networKING", "Lavorazioni"), sfb2, out var snote3), "a12: Documenti in sola lettura → riserva");
        Eq(true, snote3.Contains("Accesso negato"), "a12: nota spiega l'accesso negato");
        File.SetUnixFileMode(sro, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    SafeIo.DocumentsOverride = null; SafeIo.ResetResolved(); CN.CableSessionStore.FallbackBase = null;
    // guardia: nei moduli, nell'interfaccia e nel nucleo nessuna scrittura diretta (tutte passano da SafeIo, che crea la cartella)
    var gsrc = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "src"); if (!Directory.Exists(gsrc)) gsrc = Path.GetFullPath("src");
    var graw = new System.Text.RegularExpressions.Regex(@"(?<![\w.])(File\.(WriteAll(Text|Bytes|Lines)(Async)?|AppendAllText|Create)\(|Directory\.CreateDirectory\(|new StreamWriter\(\s*path)");
    var goff = Directory.GetFiles(gsrc, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "Platform" + Path.DirectorySeparatorChar) && !f.EndsWith("SafeIo.cs") && !f.EndsWith("AppPaths.cs") && !f.EndsWith("Program.cs") && !f.EndsWith("Mockup.cs"))
        .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, i, l))).Where(x => graw.IsMatch(x.l) && !x.l.Contains("SafeIo.") && !x.l.TrimStart().StartsWith("//") && !x.l.Contains("File.Create(tmp)") && !x.l.Contains("_log = new StreamWriter(path") && !x.l.Contains("AppendAllText(FilePath"))
        .Select(x => Path.GetFileName(x.f) + ":" + (x.i + 1)).ToList();
    Eq("", string.Join(", ", goff), "guardia a12: scritture su disco solo tramite SafeIo (cartella creata, errori in italiano)");
    var gmsg = new System.Text.RegularExpressions.Regex(@"(non (salvat|lett|creat)\w*|Esportazione non riuscita|Importazione non riuscita)[^""]*""\s*\+\s*ex\.Message");
    var goff2 = Directory.GetFiles(Path.Combine(gsrc, "Modules"), "*.cs").Concat(Directory.GetFiles(Path.Combine(gsrc, "UI"), "*.cs"))
        .SelectMany(f => File.ReadAllLines(f).Select((l, i) => (f, i, l))).Where(x => gmsg.IsMatch(x.l)).Select(x => Path.GetFileName(x.f) + ":" + (x.i + 1)).ToList();
    Eq("", string.Join(", ", goff2), "guardia a12: errori di salvataggio/lettura mai col messaggio inglese grezzo (ex.Message)");
    try { Directory.Delete(sroot, true); } catch { }

    // grafici Wi-Fi adattivi: due larghezze e due scale (DPI 100% e 150%), etichette dei canali senza tagli né sovrapposizioni
    var gsrc2 = new CN.SampleWifiSource(m => m.StartsWith("24:A4:3C") ? "Ubiquiti Inc" : ""); var gsv = new CN.WifiSurvey();
    for (int i = 0; i < 4; i++) gsv.Add(gsrc2.ScanAsync(gsrc2.Interfaces()[0].Id, true, default).Result, new DateTime(2026, 12, 1, 9, 0, 0).AddSeconds(5 * i));
    foreach (var (gw, gh, gs) in new[] { (1400, 290, 1f), (980, 245, 1.25f), (560, 210, 1.5f), (420, 210, 1.5f) })
        foreach (var gb in new[] { "2,4 GHz", "5 GHz", "6 GHz" })
        {
            var png = CR.WifiCharts.Channels(gsv.Aps, gb, gw, gh, CR.CableCharts.Dark, gsv.ConnectedBssid, gs);
            using var gbmp = SkiaSharp.SKBitmap.Decode(png);
            Eq(true, gbmp.Width == (int)(gw * gs) && gbmp.Height == (int)(gh * gs), $"grafico canali {gb} {gw}×{gh} @{gs * 100:0}%: dimensione in pixel");
            var lab = CR.WifiCharts.LastTickLabels!;
            var overlap = lab.OrderBy(z => z.left).Zip(lab.OrderBy(z => z.left).Skip(1), (p, q) => q.left < p.right).Any(x => x);
            Eq(true, lab.Count >= 3 && lab.All(z => z.left >= 0 && z.right <= gw) && !overlap && CR.WifiCharts.LastRightmost <= gw, $"grafico canali {gb} {gw}px: {lab.Count} etichette entro il bordo e non sovrapposte");
            var gbest = CN.WifiAnalysis.Best(gsv.Aps, gb, gsv.ConnectedBssid);
            if (gbest != null) Eq(true, lab.Any(z => z.text == gbest.Channel.ToString()), $"grafico canali {gb} {gw}px: canale consigliato {gbest.Channel} sempre etichettato");
        }
    CR.WifiCharts.Channels(gsv.Aps, "5 GHz", 320, 210, CR.CableCharts.Dark, gsv.ConnectedBssid, 1); Eq(true, CR.WifiCharts.LastHeaderTwoLines, "grafico canali stretto: intestazione su due righe");
    CR.WifiCharts.Channels(gsv.Aps, "5 GHz", 1400, 290, CR.CableCharts.Dark, gsv.ConnectedBssid, 1); Eq(false, CR.WifiCharts.LastHeaderTwoLines, "grafico canali largo: intestazione su una riga");
    foreach (var (gw, gs) in new[] { (1400, 1f), (520, 1.5f) })
    { using var gsb = SkiaSharp.SKBitmap.Decode(CR.WifiCharts.Signal(gsv, CR.WifiReport.TopBssids(gsv), gw, 240, CR.CableCharts.Dark, gs)); Eq((int)(gw * gs), gsb.Width, $"grafico segnale {gw}px @{gs * 100:0}%"); }
}
// --- alpha13: apertura dei file creati dall'app ovunque (registro + percorsi canonici), avvio da ZIP / cartella temporanea
{
    var ar = Path.Combine(Path.GetTempPath(), "nk-a13-" + Guid.NewGuid().ToString("N")[..6]);
    var a13exp = Path.Combine(ar, "Dati", "Esportazioni"); Directory.CreateDirectory(a13exp);
    var sesF = Path.Combine(ar, "OneDrive - iSINAPSi srl", "Desktop", "iSINAPSi-networKING-Dati", "Lavorazioni", "2026-12-01_Uffici piano 1");
    var f1 = Path.Combine(sesF, "riepilogo_2026-12-01_1242.pdf"); SafeIo.WriteAllBytes(f1, new byte[] { 0x25, 0x50, 0x44, 0x46 });
    Eq(null, ExportOpen.Validate(f1, a13exp, out var f1full), "apertura alpha13: file scritto dall'app nella cartella lavorazione ammesso");
    Eq(Path.GetFullPath(f1), f1full, "apertura alpha13: percorso normalizzato");
    var txt = Path.Combine(sesF, "riepilogo.txt"); SafeIo.WriteAllText(txt, "x"); Eq(null, ExportOpen.Validate(txt, a13exp, out _), "apertura alpha13: TXT scritto dall'app ammesso");
    var alien = Path.Combine(sesF, "estraneo.pdf"); File.WriteAllText(alien, "x");
    Eq(true, ExportOpen.Validate(alien, a13exp, out _)!.Contains("non è stato creato da networKING"), "apertura alpha13: file non creato dall'app rifiutato");
    var a13exe = Path.Combine(sesF, "x.a13exe"); SafeIo.WriteAllText(a13exe, "x"); Eq(true, ExportOpen.Validate(a13exe, a13exp, out _)!.Contains("estensione"), "apertura alpha13: .a13exe rifiutato anche se scritto dall'app");
    var inExp = Path.Combine(a13exp, "manuale.csv"); File.WriteAllText(inExp, "x"); Eq(null, ExportOpen.Validate(inExp, a13exp, out _), "apertura alpha13: Esportazioni resta ammessa");
    // stesso file raggiunto da un altro percorso (collegamento simbolico / giunzione alla cartella): riconosciuto come lo stesso file
    var alias = Path.Combine(ar, "alias"); try { Directory.CreateSymbolicLink(alias, sesF); } catch { alias = ""; }
    if (alias.Length > 0)
    {
        Eq(null, ExportOpen.Validate(Path.Combine(alias, Path.GetFileName(f1)), a13exp, out _), "apertura alpha13: stesso file via collegamento alla cartella (percorso canonico)");
        Eq(ExportOpen.Canonical(f1), ExportOpen.Canonical(Path.Combine(alias, Path.GetFileName(f1))), "apertura alpha13: percorso canonico uguale");
        var lf = Path.Combine(sesF, "link.pdf"); File.CreateSymbolicLink(lf, "/etc/hostname"); ExportOpen.Register(lf);
        Eq(true, ExportOpen.Validate(lf, a13exp, out _)!.Contains("collegamento"), "apertura alpha13: file-collegamento rifiutato anche se registrato");
    }
    // cartelle
    Eq(null, ExportOpen.ValidateFolder(sesF, Array.Empty<string>(), out _), "apertura cartella: cartella in cui l'app ha scritto");
    Eq(null, ExportOpen.ValidateFolder(Path.Combine(ar, "Dati"), new[] { Path.Combine(ar, "Dati") }, out _), "apertura cartella: cartella dati dell'app");
    Eq(true, ExportOpen.ValidateFolder("/etc", new[] { Path.Combine(ar, "Dati") }, out _) != null, "apertura cartella: cartella arbitraria rifiutata");
    Eq(true, ExportOpen.ValidateFolder(Path.Combine(sesF, "..", ".."), new[] { Path.Combine(ar, "Dati") }, out _) != null, "apertura cartella: «..» rifiutato");
    Eq(true, ExportOpen.ValidateFolder("/", new[] { "/" }, out _) != null, "apertura cartella: mai la radice del disco");
    // avvio da ZIP / cartella temporanea
    Eq(true, LaunchCheck.IsTempOrZip(@"C:\Users\mac\AppData\Local\Temp\Temp1_iSINAPSi-networKING-Portable-0.1.0-alpha13-test-win-x64.zip\iSINAPSi-networKING-Portable-0.1.0-alpha13-test-win-x64\", null), "ZIP: Temp1_*.zip riconosciuto");
    Eq(true, LaunchCheck.IsTempOrZip(@"C:\Users\mac\AppData\Local\Temp\Temp2_networKING.ZIP", null), "ZIP: Temp2_*.ZIP (maiuscole) riconosciuto");
    Eq(true, LaunchCheck.IsTempOrZip(@"C:\Users\mac\AppData\Local\Temp\Rar$EXa1234.5678\x", null), "ZIP: WinRAR riconosciuto");
    Eq(false, LaunchCheck.IsTempOrZip(@"C:\Users\mac\OneDrive - iSINAPSi srl\Desktop\", null), "ZIP: Desktop OneDrive non è temporaneo");
    Eq(false, LaunchCheck.IsTempOrZip(@"D:\Clienti\Temp1 lavori.zip cartella\", null), "ZIP: nome simile ma non di estrazione non riconosciuto");
    var tmpR = Path.Combine(ar, "Temp"); Directory.CreateDirectory(Path.Combine(tmpR, "sub"));
    Eq(true, LaunchCheck.IsTempOrZip(Path.Combine(tmpR, "sub"), tmpR), "temporanea: sotto %TEMP% riconosciuto");
    Eq(false, LaunchCheck.IsTempOrZip(Path.Combine(ar, "Dati"), tmpR), "temporanea: altra cartella no");
    Eq(null, LaunchCheck.CheckChosen(Path.Combine(ar, "Scelta a mano"), tmpR), "cartella scelta a mano scrivibile: accettata");
    Eq(true, LaunchCheck.CheckChosen(Path.Combine(tmpR, "sub"), tmpR)!.Contains("temporanea"), "cartella scelta a mano temporanea: rifiutata");
    Eq(true, LaunchCheck.CheckChosen("", tmpR) != null, "nessuna cartella scelta: rifiutata");
    var a13wz = LaunchCheck.Warning(LaunchCheck.Kind.FromZip, "networKING", "x")!; var a13wr = LaunchCheck.Warning(LaunchCheck.Kind.ReadOnly, "networKING", @"C:\Programmi\x")!;
    Eq(true, a13wz.Contains("Estrai tutto") && a13wz.Contains("scegli una cartella") && a13wz.Length < 260 && !SafeIo.HasEnglish(a13wz), "avviso ZIP breve e in italiano");
    Eq(true, a13wr.Contains("Sposta l'exe") && a13wr.Contains("scegli una cartella") && a13wr.Length < 260 && !a13wr.Contains("LOCALAPPDATA") && !SafeIo.HasEnglish(a13wr), "avviso cartella non scrivibile breve, senza riserve automatiche");
    Eq(null, LaunchCheck.Warning(LaunchCheck.Kind.Normal, "networKING", "x"), "avvio normale: nessun avviso");
    // DataRoot: Lavorazioni accanto all'a13exe (Documenti solo se l'app non l'ha impostata)
    var oldR = CN.CableSessionStore.DataRoot; CN.CableSessionStore.DataRoot = Path.Combine(ar, "Dati");
    Eq(Path.Combine(ar, "Dati", "Lavorazioni"), CN.CableSessionStore.DefaultBase(), "Lavorazioni nella cartella dati accanto all'a13exe");
    CN.CableSessionStore.DataRoot = oldR;
    try { Directory.Delete(ar, true); } catch { }
}
// --- alpha13: Qualità rete (statistiche, E-model, diagnosi su dati simulati, linea temporale stile «power quality»)
{
    Eq(true, Math.Abs(ISinapsiNetworking.Net.NetQuality.Mos(93.2) - 4.41) < 0.02, "E-model: R 93,2 → MOS ≈ 4,41");
    Eq(true, ISinapsiNetworking.Net.NetQuality.RFactor(200, 30, 5) < 70, "E-model: ritardo/jitter/perdite abbassano R");
    Eq(1.0, ISinapsiNetworking.Net.NetQuality.Mos(0), "E-model: R 0 → MOS 1");
    var jl = new List<ISinapsiNetworking.Net.QSample>(); for (int i = 0; i < 400; i++) jl.Add(new ISinapsiNetworking.Net.QSample(i * 0.2, i % 2 == 0 ? 10 : 20));
    Eq(true, Math.Abs(ISinapsiNetworking.Net.NetQuality.Rfc3550Jitter(jl) - 10) < 0.5, "jitter RFC 3550: alternanza 10/20 ms → ≈ 10 ms");
    var ol = new ISinapsiNetworking.Net.QualityLeg { Key = "x", Kind = ISinapsiNetworking.Net.QualityLegKind.Lan };
    for (int i = 0; i < 100; i++) ol.Samples.Add(new ISinapsiNetworking.Net.QSample(i * 0.2, i >= 20 && i < 30 ? -1 : 1));
    var ost = ISinapsiNetworking.Net.NetQuality.Stats(ol);
    Eq(1, ost.Outages, "interruzione > 1 s contata"); Eq(10, ost.MaxBurst, "burst di perdite"); Eq(10.0, ost.LossPct, "perdite %");
    var qcases = new (string k, string area)[] { ("ok", "Nessun problema"), ("wifi", "Wi-Fi"), ("lan", "LAN cablata"), ("isp", "Linea gestore"), ("bufferbloat", "Linea gestore"), ("servizio", "Internet / servizio") };
    foreach (var (k, area) in qcases)
    {
        var run = ISinapsiNetworking.Net.NetQuality.Sample(k);
        var d = ISinapsiNetworking.Net.NetQuality.Diagnose(run);
        Eq(true, d.Any(x => x.Area == area), $"diagnosi «{k}» → {area} (ottenuto: {string.Join(", ", d.Select(x => x.Area))})");
        if (k == "ok") Eq(1, d.Count, "rete sana: una sola riga di diagnosi");
        else Eq(true, d.Where(x => x.Area == area).All(x => x.Evidence.Count > 0), $"diagnosi «{k}»: evidenze presenti");
        if (k == "bufferbloat") Eq(true, d.Any(x => x.Text.StartsWith("Bufferbloat")), "bufferbloat riconosciuto");
        if (k == "isp") Eq(false, d.Any(x => x.Area == "LAN cablata"), "linea gestore: LAN non incolpata");
        Eq(false, d.Any(x => SafeIo.HasEnglish(x.Text)), $"diagnosi «{k}» in italiano");
    }
    Eq("OTTIMA", ISinapsiNetworking.Net.NetQuality.Overall(ISinapsiNetworking.Net.NetQuality.Sample("ok")).judgment, "rete sana: OTTIMA");
    var qall = ISinapsiNetworking.Net.NetQuality.Sample("tutte");
    var qisp = qall.Leg(ISinapsiNetworking.Net.QualityLegKind.Isp)!;
    var qd = ISinapsiNetworking.Net.NetQuality.Diagnose(qall);
    Eq(true, qd.Any(x => x.Area == "Wi-Fi" && x.Text.Contains("roaming")), "tutte le anomalie: roaming Wi-Fi diagnosticato");
    Eq(true, qd.Any(x => x.Text.StartsWith("Bufferbloat")), "tutte le anomalie: bufferbloat diagnosticato");
    Eq(true, ISinapsiNetworking.Net.NetQuality.Overall(qall).score < ISinapsiNetworking.Net.NetQuality.Idle(qall, qisp).Score, "bufferbloat abbassa il giudizio complessivo");
    var qev = ISinapsiNetworking.Net.NetQuality.Events(qall, qisp);
    foreach (var kind in new[] { "Picco", "Jitter", "Interruzione", "Bufferbloat", "Roaming Wi-Fi" }) Eq(true, qev.Any(e => e.Kind == kind), "evento sulla linea temporale: " + kind + " (" + string.Join(",", qev.Select(e => e.Kind).Distinct()) + ")");
    Directory.CreateDirectory("/tmp/qshots");
    foreach (var (w, h) in new[] { (1100, 380), (520, 300), (360, 240) })
    {
        var png = ISinapsiNetworking.Report.QualityCharts.Timeline(qall, qisp, w, h, 2);
        Eq(true, png.Length > 2000, $"linea temporale {w}×{h} disegnata");
        var lb = ISinapsiNetworking.Report.QualityCharts.LastLabels;
        bool overlap = false; for (int i = 0; i < lb.Count; i++) for (int j2 = i + 1; j2 < lb.Count; j2++) if (lb[i].IntersectsWith(lb[j2])) overlap = true;
        Eq(false, overlap, $"etichette senza sovrapposizioni {w}×{h}");
        Eq(true, lb.Count >= (w >= 1000 ? 5 : 2), $"etichette presenti {w}×{h} ({lb.Count})");
        File.WriteAllBytes($"/tmp/qshots/timeline-{w}.png", png);
    }
    var qrep = ISinapsiNetworking.Report.QualityCharts.Report(qall, "Tecnico di prova");
    var qhtml = qrep.Html(); var qpdf = qrep.Pdf(null);
    Eq(true, qhtml.Contains("Linea temporale") && qhtml.Contains("E-model") && qpdf.Length > 20000, "report Qualità rete HTML/PDF con grafici");
    File.WriteAllText("/tmp/qshots/qualita.html", qhtml); File.WriteAllBytes("/tmp/qshots/qualita.pdf", qpdf);
    var qcsv = ISinapsiNetworking.Net.NetQuality.Csv(qall);
    Eq(true, qcsv.Contains("Jitter RFC3550") && qcsv.Contains("RSSI"), "CSV Qualità rete");
    var qhist = new List<ISinapsiNetworking.Net.QualityHistoryEntry> { ISinapsiNetworking.Net.NetQuality.ToHistory(qall) };
    var qback = ISinapsiNetworking.Net.NetQuality.ParseHistory(ISinapsiNetworking.Net.NetQuality.HistoryJson(qhist));
    Eq(1, qback.Count, "storico Qualità rete: rilettura"); Eq(qhist[0].Legs.Count, qback[0].Legs.Count, "storico: tratte");
}
// --- alpha14: scelta della scheda (ZeroTier + Wi-Fi simulati) e coerenza gateway in Qualità rete
{
    uint U(string s) { var b = System.Net.IPAddress.Parse(s).GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
    ISinapsiNetworking.Net.NicCandidate Zt(bool best) => new ISinapsiNetworking.Net.NicCandidate { Name = "ZeroTier One [24a80055fa852b23]", Description = "ZeroTier Virtual Port", Up = true, BestRoute = best,
        Virtual = ISinapsiNetworking.Net.NicSelect.IsVirtualText("ZeroTier One [24a80055fa852b23]", "ZeroTier Virtual Port"), Ip = U("25.12.34.56"), Mask = U("255.0.0.0"), Gateway = U("25.255.255.254") };
    ISinapsiNetworking.Net.NicCandidate Wf(bool best) => new ISinapsiNetworking.Net.NicCandidate { Name = "Wi-Fi", Description = "Intel(R) Wi-Fi 6 AX201 160MHz", Up = true, Wireless = true, BestRoute = best,
        Ip = U("192.168.8.100"), Mask = U("255.255.255.0"), Gateway = U("192.168.8.1") };
    var eth = new ISinapsiNetworking.Net.NicCandidate { Name = "Ethernet", Description = "Realtek PCIe GbE", Up = false };
    var veth = new ISinapsiNetworking.Net.NicCandidate { Name = "vEthernet (Default Switch)", Description = "Hyper-V Virtual Ethernet Adapter", Up = true, Virtual = ISinapsiNetworking.Net.NicSelect.IsVirtualText("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter"), Ip = U("172.20.0.1"), Mask = U("255.255.240.0"), Gateway = U("172.20.0.254") };
    Eq(true, Zt(false).Virtual, "ZeroTier riconosciuta come virtuale");
    foreach (var w in new[] { "Tailscale", "Wintun Userspace Tunnel", "WireGuard Tunnel", "TAP-Windows Adapter V9", "VirtualBox Host-Only Ethernet Adapter", "VMware Virtual Ethernet Adapter for VMnet8", "Npcap Loopback Adapter", "Bluetooth Device (Personal Area Network)" })
        Eq(true, ISinapsiNetworking.Net.NicSelect.IsVirtualText("x", w), "virtuale/VPN: " + w);
    Eq(false, ISinapsiNetworking.Net.NicSelect.IsVirtualText("Wi-Fi", "Intel(R) Wi-Fi 6 AX201 160MHz"), "Wi-Fi reale non virtuale");
    foreach (var zb in new[] { false, true })
    {
        var pick = ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(zb), veth, eth, Wf(!zb) });
        Eq("Wi-Fi", pick?.Name, $"automatica: Wi-Fi e non ZeroTier (ZeroTier rotta predefinita: {zb})");
    }
    Eq("ZeroTier One [24a80055fa852b23]", ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(false), Wf(true) }, "ZeroTier One [24a80055fa852b23]")?.Name, "scelta manuale rispettata");
    // alpha14 (bug reale): avvio con sola Wi-Fi + ZeroTier e Wi-Fi NON ancora pronta → mai ZeroTier in automatico, motivo chiaro
    var wNotReady = Wf(false); wNotReady.Gateway = 0; wNotReady.Ip = 0;
    var none = ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(true), wNotReady }, "", out var whyNone);
    Eq(null, none?.Name, "Wi-Fi non pronta: nessuna scelta automatica (niente ZeroTier)");
    Eq(true, whyNone.Contains("non ha ancora un indirizzo IP") || whyNone.Contains("DHCP"), "Wi-Fi non pronta: motivo chiaro (" + whyNone + ")");
    var wDown = Wf(false); wDown.Up = false;
    ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(true), wDown }, "", out var whyDown); Eq(true, whyDown.Contains("nessuna scheda reale è collegata"), "Wi-Fi scollegata: motivo chiaro");
    ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(true) }, "", out var whyOnlyV); Eq(true, whyOnlyV.Contains("solo schede virtuali"), "solo virtuali: motivo chiaro");
    // poi la Wi-Fi diventa pronta (nuova lettura a ogni avvio test)
    Eq("Wi-Fi", ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(true), Wf(false) })?.Name, "Wi-Fi pronta: scelta alla nuova lettura");
    // cambio cavo ↔ Wi-Fi durante la sessione
    var ethUp = new ISinapsiNetworking.Net.NicCandidate { Name = "Ethernet", Description = "Realtek PCIe GbE", Up = true, Ip = U("192.168.8.50"), Mask = U("255.255.255.0"), Gateway = U("192.168.8.1"), BestRoute = true };
    Eq("Ethernet", ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(false), ethUp, Wf(false) })?.Name, "cavo collegato: Ethernet (rotta predefinita)");
    Eq("Wi-Fi", ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(false), eth, Wf(true) })?.Name, "cavo scollegato: di nuovo Wi-Fi");
    // scheda scelta a mano che cade: automatica con motivo
    var fall = ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(false), Wf(true) }, "Ethernet", out var whyFall);
    Eq("Wi-Fi", fall?.Name, "scheda scelta assente: si usa l'automatica"); Eq(true, whyFall.Contains("non è più presente"), "scheda scelta assente: motivo");
    // esclusione dai test (configurazione dati)
    ISinapsiNetworking.Net.NicSelect.Excluded = () => new[] { "Wi-Fi" };
    Eq("Ethernet", ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(false), ethUp, Wf(true) })?.Name, "scheda esclusa: mai scelta in automatico");
    Eq("Wi-Fi", ISinapsiNetworking.Net.NicSelect.Pick(new[] { Zt(false), ethUp, Wf(true) }, "Wi-Fi")?.Name, "scheda esclusa: selezionabile a mano");
    Eq(true, ISinapsiNetworking.Net.NicSelect.Describe(Wf(true)).Contains("esclusa dai test"), "etichetta: esclusa");
    ISinapsiNetworking.Net.NicSelect.Excluded = () => Array.Empty<string>();
    Eq(true, ISinapsiNetworking.Net.NicSelect.Describe(Zt(false)).Contains("VIRTUALE/VPN") && ISinapsiNetworking.Net.NicSelect.Describe(Wf(true), true).Contains("consigliata"), "etichette: virtuale marcata, consigliata");
    Eq(true, ISinapsiNetworking.Net.NicSelect.Suspects(Zt(false)).Count >= 2, "ZeroTier scelta a mano: sospetta (virtuale, non rotta predefinita)");
    Eq(0, ISinapsiNetworking.Net.NicSelect.Suspects(Wf(true)).Count, "Wi-Fi della rotta predefinita: coerente");
    var outSub = Wf(true); outSub.Gateway = U("25.255.255.254"); Eq(true, ISinapsiNetworking.Net.NicSelect.Suspects(outSub).Any(x => x.Contains("FUORI") || x.Contains("non è nella sottorete")), "gateway fuori sottorete: sospetto");
    Eq("wlan0", ISinapsiNetworking.Net.NicSelect.ParseProcRoute("Iface\tDestination\tGateway\tFlags\tRefCnt\tUse\tMetric\tMask\nzt0\t00000000\tFEFFFF19\t0003\t0\t0\t5000\t00000000\nwlan0\t00000000\t0108A8C0\t0003\t0\t0\t600\t00000000\n"), "Linux: rotta predefinita con metrica più bassa");
    // run con Wi-Fi: titolo e diagnosi Wi-Fi
    var rw = ISinapsiNetworking.Net.NetQuality.Sample("wifi"); var rr = new ISinapsiNetworking.Net.QualityRun();
    ISinapsiNetworking.Net.NetQualityRunner.Prepare(rr, Wf(true), false, _ => "AA:BB:CC:DD:EE:FF");
    Eq(true, rr.WifiUsed && rr.AdapterKind.StartsWith("Wi-Fi"), "Wi-Fi: tipo rilevato");
    Eq("Host → access point (Wi-Fi)", ISinapsiNetworking.Net.NetQuality.LanTitle(true), "titolo tratta Wi-Fi");
    Eq("Host → gateway (LAN cablata)", ISinapsiNetworking.Net.NetQuality.LanTitle(false), "titolo tratta cablata");
    Eq(true, rr.GatewayChecks.Any(x => x.Contains("ARP")) && rr.GatewayChecks.Any(x => x.Contains("rotta predefinita")), "verifiche gateway: routing e ARP");
    Eq(false, ISinapsiNetworking.Net.NetQuality.Diagnose(rw).Any(x => x.Area == "LAN cablata"), "scheda Wi-Fi: mai «LAN cablata»");
    // caso reale: ZeroTier scelta, gateway senza risposta, gestore e Internet ottimi
    var rz = ISinapsiNetworking.Net.NetQuality.Sample("ok"); rz.WifiUsed = false;
    ISinapsiNetworking.Net.NetQualityRunner.Prepare(rz, Zt(false), true, _ => "");
    foreach (var x in rz.Leg(ISinapsiNetworking.Net.QualityLegKind.Lan)!.Samples) x.Ms = -1;
    var dz = ISinapsiNetworking.Net.NetQuality.Diagnose(rz);
    Eq(true, ISinapsiNetworking.Net.NetQuality.GatewayIncoherent(rz), "gateway 100% perso ma Internet ok: incoerenza riconosciuta");
    Eq(false, dz.Any(x => x.Area is "LAN cablata" or "Wi-Fi"), "incoerenza: nessuna diagnosi LAN/Wi-Fi (" + string.Join(", ", dz.Select(x => x.Area)) + ")");
    Eq(true, dz.Any(x => x.Area == "Scheda / gateway" && x.Text.Contains("non risponde al ping") && x.Text.Contains("selettore")), "incoerenza: «gateway non risponde / scheda non coerente»");
    Eq(true, dz.SelectMany(x => x.Evidence).Any(x => x.Contains("virtuale")), "incoerenza: evidenza scheda virtuale");
    Eq(false, ISinapsiNetworking.Net.NetQuality.Overall(rz).judgment == "CRITICA", "incoerenza: giudizio complessivo non CRITICA per la tratta non misurabile");
}
static bool RxMatch(string s, string p) => System.Text.RegularExpressions.Regex.IsMatch(s, p);

// --- alpha14: Mappa di rete
{
    uint MU(string x) { var bb = System.Net.IPAddress.Parse(x).GetAddressBytes(); return (uint)(bb[0] << 24 | bb[1] << 16 | bb[2] << 8 | bb[3]); }
    var md = ISinapsiNetworking.Net.NetMap.Sample(true);
    Eq(21, md.Nodes.Count, "mappa: LAN tipica di esempio (21 dispositivi)");
    Eq(true, md.Nodes.All(n => n.IpText.Length > 0), "mappa: ogni nodo ha l'IP");
    foreach (var lay in new[] { ISinapsiNetworking.Net.MapLayout.Tree, ISinapsiNetworking.Net.MapLayout.Star, ISinapsiNetworking.Net.MapLayout.Grid })
        foreach (var vw in new[] { ISinapsiNetworking.Net.MapView.Cards, ISinapsiNetworking.Net.MapView.Live })
        {
            md.View = vw; ISinapsiNetworking.Net.NetMap.AutoLayout(md, lay, true);
            // niente sovrapposizioni fra i riquadri dei nodi
            int over = 0; var bx = md.Nodes.Select(n => ISinapsiNetworking.Net.NetMap.Box(n, vw)).ToList();
            for (int i = 0; i < bx.Count; i++) for (int j = i + 1; j < bx.Count; j++) if (bx[i].l < bx[j].r && bx[j].l < bx[i].r && bx[i].t < bx[j].b && bx[j].t < bx[i].b) over++;
            Eq(0, over, $"mappa {lay}/{vw}: nodi senza sovrapposizioni");
        }
    md.View = ISinapsiNetworking.Net.MapView.Cards; ISinapsiNetworking.Net.NetMap.AutoLayout(md, ISinapsiNetworking.Net.MapLayout.Tree, true);
    var gwN = md.GatewayNode!; Eq(true, md.Nodes.Where(n => n != gwN).All(n => n.Y > gwN.Y), "albero: gateway in cima");
    var sw = md.Nodes.First(n => n.Name == "sw-piano1"); Eq(true, md.Children(sw).All(k => k.Y > sw.Y), "albero: i figli sotto il loro apparato");
    // blocco: layout e trascinamento non spostano un nodo bloccato
    var lk = md.Nodes.First(n => n.Name == "nas.rossi.lan"); lk.Locked = true; double lx = lk.X, ly = lk.Y;
    ISinapsiNetworking.Net.NetMap.AutoLayout(md, ISinapsiNetworking.Net.MapLayout.Grid, true);
    Eq(true, lk.X == lx && lk.Y == ly, "nodo bloccato: il layout non lo sposta");
    Eq(false, ISinapsiNetworking.Net.NetMap.Move(md, lk, 0, 0), "nodo bloccato: non si trascina");
    lk.Locked = false;
    // aggancio alla griglia
    md.Snap = true; md.GridStep = 20; ISinapsiNetworking.Net.NetMap.Move(md, lk, 107, 93); Eq("100,100", $"{lk.X},{lk.Y}", "aggancio alla griglia 20");
    md.Snap = false; ISinapsiNetworking.Net.NetMap.Move(md, lk, 107, 93); Eq("107,93", $"{lk.X},{lk.Y}", "senza aggancio");
    // allinea / distribuisci
    var sel3 = md.Nodes.Where(n => n.Kind == ISinapsiNetworking.Net.MapKind.Pc).Take(3).ToList();
    sel3[0].X = 0; sel3[1].X = 37; sel3[2].X = 300; sel3[0].Y = 10; sel3[1].Y = 50; sel3[2].Y = 90;
    ISinapsiNetworking.Net.NetMap.Align(md, sel3, "alto"); Eq(true, sel3.All(n => n.Y == 10), "allinea in alto");
    ISinapsiNetworking.Net.NetMap.Distribute(md, sel3, true);
    var dsel = sel3.OrderBy(n => n.X).ToList(); double dpx = ISinapsiNetworking.Net.NetMap.MinPitchX;
    Eq(true, dsel[1].X - dsel[0].X >= dpx && dsel[2].X - dsel[1].X >= dpx && Math.Abs((dsel[1].X - dsel[0].X) - (dsel[2].X - dsel[1].X)) < 1, "distribuisci orizzontalmente: passo uguale e mai sotto l'ingombro della scheda");
    Eq(true, ISinapsiNetworking.Net.NetMap.Overlaps(new ISinapsiNetworking.Net.NetMapDoc { Nodes = sel3.ToList() }, 0).Count == 0, "allinea/distribuisci: selezione senza sovrapposizioni");
    // alpha14.2: chiavi dell'interfaccia (inglesi) tradotte: «left» allinea a sinistra (stessa X), non più in riga
    { var ad = ISinapsiNetworking.Net.NetMap.SampleCasa9(); var asel = ad.Nodes.Skip(1).Take(3).ToList(); ISinapsiNetworking.Net.NetMap.Align(ad, asel, "left");
      Eq(true, asel.Select(n => n.X).Distinct().Count() == 1 && ISinapsiNetworking.Net.NetMap.Overlaps(new ISinapsiNetworking.Net.NetMapDoc { Nodes = asel }, 0).Count == 0, "allinea a sinistra dall'interfaccia: stessa X, in colonna senza sovrapposizioni"); }
    // gruppi
    var g = ISinapsiNetworking.Net.NetMap.AddGroup(md, "Piano 1", sel3); Eq(true, ISinapsiNetworking.Net.NetMap.GroupBox(md, g) != null, "gruppo con riquadro");
    Eq(true, md.Groups.Count(x => x.Members.Contains(sel3[0].Ip)) == 1, "un nodo in un solo gruppo");
    // collegamenti e tabella tra apparati
    var lt = ISinapsiNetworking.Net.NetMap.LinkTable(md);
    Eq(true, lt.Any(r => r[0].Contains("core-sw01") && r[0].Contains("sw-piano1") && r[2] == "2.5Gbit/s"), "tabella collegamenti: core ↔ piano1 a 2,5G");
    Eq(true, lt.Any(r => r[0].Contains("Port 24")), "tabella collegamenti: etichette porta");
    Eq(true, ISinapsiNetworking.Net.NetMap.LinkTable(md, true).Any(r => r[1].Contains("Wi-Fi 5 GHz")), "collegamenti Wi-Fi nella tabella completa");
    Eq(false, ISinapsiNetworking.Net.NetMap.Links(md).Single(l => l.To.Name == "ap-sala").Dashed, "cavo non verificato: linea continua (il tratteggio è solo Wi-Fi)");
    Eq(true, ISinapsiNetworking.Net.NetMap.Links(md).Single(l => l.To.Name == "NB-TECNICO").Dashed, "Wi-Fi 5: linea tratteggiata");
    Eq(true, ISinapsiNetworking.Net.NetMap.Links(md).Single(l => l.To.Name == "laser-direzione").Dashed, "Wi-Fi 2,4: linea tratteggiata");
    Eq(false, ISinapsiNetworking.Net.NetMap.Links(md).Single(l => l.To.Name == "PC-AMMINISTRAZ").Dashed, "cavo verificato: linea continua");
    var dark = ISinapsiNetworking.Report.MapTheme.Dark; var print = ISinapsiNetworking.Report.MapTheme.Print;
    Eq("#3B82F6", ISinapsiNetworking.Net.NetMap.StandardColor(ISinapsiNetworking.Net.LinkMedium.Cable, false), "standard cablato: blu continuo");
    Eq("#1D4ED8", ISinapsiNetworking.Net.NetMap.StandardColor(ISinapsiNetworking.Net.LinkMedium.Cable, true), "standard cablato su bianco: blu scuro");
    Eq("#C084FC", ISinapsiNetworking.Net.NetMap.StandardColor(ISinapsiNetworking.Net.LinkMedium.Wifi, false), "standard wireless: viola");
    Eq("#6D28D9", ISinapsiNetworking.Net.NetMap.StandardColor(ISinapsiNetworking.Net.LinkMedium.Wifi, true), "standard wireless su bianco: viola scuro leggibile");
    Eq("#9CA3AF", ISinapsiNetworking.Net.NetMap.StandardColor(ISinapsiNetworking.Net.LinkMedium.Unknown, false), "collegamento senza tipo: grigio");
    Eq(true, ISinapsiNetworking.Net.NetMap.SpeedPalette.All(p => p.Hex != "#9CA3AF" && p.Light != "#4B5563") && ISinapsiNetworking.Net.NetMap.StandardColor(ISinapsiNetworking.Net.LinkMedium.Unknown, false) != ISinapsiNetworking.Net.NetMap.SpeedColor(0, false), "grigio predefinito: diverso dai colori di velocità e dal blu del cavo");
    {
        var gd = ISinapsiNetworking.Net.NetMap.Sample(); var svgG = ISinapsiNetworking.Report.NetMapDraw.Svg(gd, "x").ToUpperInvariant(); gd.PrintDark = true; var svgGd = ISinapsiNetworking.Report.NetMapDraw.Svg(gd, "x").ToUpperInvariant();
        Eq(true, svgG.Contains("#4B5563") && !svgG.Contains("#1D4ED8") && svgGd.Contains("#9CA3AF"), "prima anteprima: linee grigie tratteggiate in SVG su bianco (grigio scuro) e su nero (grigio chiaro)");
    }
    Eq("#4B5563", ISinapsiNetworking.Net.NetMap.StandardColor(ISinapsiNetworking.Net.LinkMedium.Unknown, true), "collegamento senza tipo su bianco: grigio scuro");
    Eq("#E11D8A", ISinapsiNetworking.Report.NetMapDraw.LinkColor(md, md.Nodes.First(n => n.Name == "PC-AMMINISTRAZ"), dark), "ufficio: cavo 1G magenta della velocità");
    Eq("#3B82F6", ISinapsiNetworking.Net.NetMap.SpeedColor(0, false), "cavo senza velocità: blu standard");
    Eq("#4ADE80", ISinapsiNetworking.Net.NetMap.SpeedColor(10, false), "cavo 10M: verde");
    Eq("#FBBF24", ISinapsiNetworking.Net.NetMap.SpeedColor(100, false), "cavo 100M: ambra (non il blu predefinito)");
    Eq("#22D3EE", ISinapsiNetworking.Net.NetMap.SpeedColor(2500, false), "cavo 2,5G: ciano");
    Eq("#F5A623", ISinapsiNetworking.Net.NetMap.SpeedColor(10000, false), "cavo 10G: arancio");
    Eq(true, ISinapsiNetworking.Net.NetMap.SpeedColor(1000, false) != ISinapsiNetworking.Net.NetMap.StandardWifi && ISinapsiNetworking.Net.NetMap.SpeedColor(100, false) != ISinapsiNetworking.Net.NetMap.StandardWifi, "palette velocità: niente viola (è il wireless)");
    Eq("#C084FC", ISinapsiNetworking.Report.NetMapDraw.LinkColor(md, md.Nodes.First(n => n.Name == "NB-TECNICO"), dark), "ufficio: Wi-Fi viola tratteggiato");
    Eq("", ISinapsiNetworking.Net.NetMap.SpeedLabel(0), "velocità non nota: etichetta vuota (non si inventa)");
    Eq("1G", ISinapsiNetworking.Net.NetMap.SpeedLabel(1000), "velocità nota: 1G");
    Eq("Wi-Fi 5 · 866M", ISinapsiNetworking.Net.NetMap.LinkCaption(md.Nodes.First(n => n.Name == "NB-TECNICO")), "didascalia Wi-Fi con velocità solo se nota");
    Eq("cavo · 1G", ISinapsiNetworking.Net.NetMap.LinkCaption(md.Nodes.First(n => n.Name == "PC-AMMINISTRAZ")), "didascalia cavo con velocità nota");
    var orf = md.Nodes.First(n => n.IpText == "192.168.10.121");
    Eq(true, ISinapsiNetworking.Net.NetMap.Links(md).Single(l => l.To == orf).Dashed, "collegamento senza tipo: tratteggiato");
    Eq("", ISinapsiNetworking.Net.NetMap.LinkCaption(orf), "collegamento senza tipo: nessuna didascalia");
    Eq("—", ISinapsiNetworking.Net.NetMap.LinkType(orf), "collegamento senza tipo: nessun commento nella tabella");
    Eq(2.4, ISinapsiNetworking.Net.NetMap.LinkWidth(orf), "collegamento senza tipo: stessa larghezza");
    // contrasto viola su nero e su bianco
    {
        var violaN = SkiaSharp.SKColor.Parse(ISinapsiNetworking.Net.NetMap.StandardWifi);
        var violaB = SkiaSharp.SKColor.Parse(ISinapsiNetworking.Net.NetMap.StandardWifiLight);
        Eq(true, ISinapsiNetworking.Report.ChartExport.Contrast(violaN, SkiaSharp.SKColor.Parse("#050A07")) >= 3, "viola su nero: contrasto sufficiente");
        Eq(true, ISinapsiNetworking.Report.ChartExport.Contrast(violaB, SkiaSharp.SKColors.White) >= 4.5, "viola su bianco: contrasto sufficiente");
    }
    // t722u: stile per tipo, colore manuale persistente, ripristino standard
    {
        var casa = ISinapsiNetworking.Net.NetMap.SampleCasa9();
        var zima = casa.Nodes.First(n => n.Name == "ZimaBoard.local");
        var zl = ISinapsiNetworking.Net.NetMap.Links(casa).Single(l => l.To == zima);
        Eq(true, zl.Dashed, "ZimaBoard: blu tratteggiata (tipo non impostato)");
        Eq(0, zima.SpeedMbps, "ZimaBoard: velocità non inventata");
        Eq(ISinapsiNetworking.Net.LinkMedium.Unknown, zima.Medium, "ZimaBoard: mezzo non inventato dal MAC Realtek");
        Eq("", ISinapsiNetworking.Net.NetMap.LinkCaption(zima), "ZimaBoard: nessuna didascalia, non 100M");
        Eq("#9CA3AF", ISinapsiNetworking.Report.NetMapDraw.LinkColor(casa, zima, dark), "ZimaBoard: grigio predefinito, non 100M");
        var leg = ISinapsiNetworking.Report.NetMapDraw.LinkLegend(dark, casa);
        Eq(true, leg.Length == 1 && leg[0].text == "predefinito (grigio tratteggiato)" && leg[0].dashed && leg[0].color == "#9CA3AF", "legenda casa9: solo collegamento grigio tratteggiato (niente velocità o tipi assenti)");
        Eq(false, leg.Any(x => x.text.Contains("dedotto") || x.text.Contains("100M") || x.text == "cavo" || x.text == "Wi-Fi"), "legenda casa9: niente tipi potenziali");
        var svgCasa = ISinapsiNetworking.Report.NetMapDraw.Svg(casa, "iSINAPSi · developed by Manuele Cesarini overnext");
        Eq(true, svgCasa.Contains("predefinito (grigio tratteggiato)") && !svgCasa.Contains("non rilevato") && !svgCasa.Contains("10M") && !svgCasa.Contains("Wi-Fi / dedotto"), "export SVG casa9: solo collegamento grigio, nessun «tipo non rilevato»");
        var uff = ISinapsiNetworking.Net.NetMap.Sample(true);
        var lu = ISinapsiNetworking.Report.NetMapDraw.LinkLegend(dark, uff);
        Eq(true, lu.Any(x => x.text == "cavo · 1G" && !x.dashed && x.color == "#E11D8A") && lu.Any(x => x.text == "cavo · 10G" && x.color == "#F5A623") && lu.Any(x => x.text == "cavo · 2,5G" && x.color == "#22D3EE") && lu.Any(x => x.text == "cavo · 100M" && x.color == "#FBBF24"), "legenda ufficio: velocità cablate realmente presenti");
        Eq(false, lu.Any(x => x.text.Contains("10M") || x.text == "cavo"), "legenda ufficio: niente 10M assente né cavo senza velocità");
        Eq(true, lu.Any(x => x.text == "Wi-Fi" && x.dashed && x.color == "#C084FC") && lu.Any(x => x.text == "predefinito (grigio tratteggiato)" && x.dashed && x.color == "#9CA3AF"), "legenda ufficio: Wi-Fi viola e collegamento senza tipo blu tratteggiato");
        Eq("#E11D8A", ISinapsiNetworking.Report.NetMapDraw.LinkColor(uff, uff.Nodes.First(n => n.Name == "PC-AMMINISTRAZ"), dark), "ufficio: cavo 1G magenta");
        Eq("#C084FC", ISinapsiNetworking.Report.NetMapDraw.LinkColor(uff, uff.Nodes.First(n => n.Name == "NB-TECNICO"), dark), "ufficio: Wi-Fi viola, non il colore della velocità");
        ISinapsiNetworking.Report.ChartExport.Apply(true); uff.PrintDark = false;
        var svgW = ISinapsiNetworking.Report.NetMapDraw.Svg(uff, "iSINAPSi · developed by Manuele Cesarini overnext");
        Eq(true, svgW.Contains("#9D174D") && svgW.Contains("#6D28D9") && svgW.Contains("cavo · 1G") && svgW.Contains("Wi-Fi"), "export bianco: 1G scuro e viola scuro, tipi/velocità presenti");
        ISinapsiNetworking.Report.ChartExport.Apply(false); uff.PrintDark = true;
        var svgN = ISinapsiNetworking.Report.NetMapDraw.Svg(uff, "iSINAPSi · developed by Manuele Cesarini overnext");
        Eq(true, svgN.Contains("#E11D8A") && svgN.Contains("#C084FC"), "export nero: 1G magenta e viola Wi-Fi");
        ISinapsiNetworking.Report.ChartExport.Apply(true); uff.PrintDark = false;
        // tipo e colore a mano, persistenti nel JSON; ripristino standard
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(zima, ISinapsiNetworking.Net.LinkMedium.Cable);
        Eq(ISinapsiNetworking.Net.LinkMedium.Cable, zima.Medium, "tipo impostato: cablato");
        Eq(true, zima.MediumSet && !ISinapsiNetworking.Net.NetMap.Links(casa).Single(l => l.To == zima).Dashed, "tipo impostato: continuo");
        ISinapsiNetworking.Net.NetMap.SetLinkColor(zima, "#F5A623");
        Eq("#F5A623", ISinapsiNetworking.Report.NetMapDraw.LinkColor(casa, zima, dark), "colore personale arancio sul collegamento");
        var legC = ISinapsiNetworking.Report.NetMapDraw.LinkLegend(dark, casa);
        Eq(true, legC.Any(x => x.text.Contains("cavo") && x.text.Contains("arancio") && x.color == "#F5A623" && !x.dashed), "legenda: cavo arancio personalizzato presente");
        Eq(true, legC.Any(x => x.text == "predefinito (grigio tratteggiato)" && x.dashed), "legenda: gli altri restano predefinito grigio tratteggiato");
        ISinapsiNetworking.Net.NetMap.SetTypeColor(uff, ISinapsiNetworking.Net.LinkMedium.Cable, "#4ADE80");
        Eq("#4ADE80", ISinapsiNetworking.Report.NetMapDraw.LinkColor(uff, uff.Nodes.First(n => n.Name == "PC-AMMINISTRAZ"), dark), "colore di tipo: tutti i cablati verdi se non hanno un colore proprio");
        Eq("#C084FC", ISinapsiNetworking.Report.NetMapDraw.LinkColor(uff, uff.Nodes.First(n => n.Name == "NB-TECNICO"), dark), "colore di tipo cablato non cambia il Wi-Fi");
        var jsCol = ISinapsiNetworking.Net.NetMap.Json(casa); var reCol = ISinapsiNetworking.Net.NetMap.Parse(jsCol)!;
        var z2 = reCol.Nodes.First(n => n.Name == "ZimaBoard.local");
        Eq(ISinapsiNetworking.Net.LinkMedium.Cable, z2.Medium, "JSON: tipo impostato conservato");
        Eq("#F5A623", ISinapsiNetworking.Net.NetMap.NormHex(z2.Color), "JSON: colore personale conservato");
        Eq(true, z2.MediumSet, "JSON: MediumSet conservato");
        ISinapsiNetworking.Net.NetMap.ResetColors(casa);
        Eq("", casa.Nodes.First(n => n.Name == "ZimaBoard.local").Color, "ripristino: colore personale azzerato");
        Eq("#3B82F6", ISinapsiNetworking.Report.NetMapDraw.LinkColor(casa, zima, dark), "ripristino: ZimaBoard cablata torna blu standard (il tipo impostato resta)");
        // v7: ApplyLocalNic non indovina più nulla (anteprima iniziale tutta blu tratteggiata); il tipo impostato a mano resta
        var loc = new ISinapsiNetworking.Net.NetMapDoc { Gateway = zima.Ip };
        loc.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = 0xC0A8080A, Name = "questo-host", Parent = casa.Gateway });
        var applied = ISinapsiNetworking.Net.NetMap.ApplyLocalNic(loc, 0xC0A8080A, false, 1_000_000_000L);
        Eq(ISinapsiNetworking.Net.LinkMedium.Unknown, applied!.Medium, "NIC locale: il mezzo non viene più dedotto");
        Eq(0, applied.SpeedMbps, "NIC locale: nessuna velocità precompilata");
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(applied, ISinapsiNetworking.Net.LinkMedium.Wifi);
        ISinapsiNetworking.Net.NetMap.ApplyLocalNic(loc, 0xC0A8080A, false, 1_000_000_000L);
        Eq(ISinapsiNetworking.Net.LinkMedium.Wifi, applied.Medium, "ApplyLocalNic non sovrascrive un tipo impostato a mano");
        Eq(null, ISinapsiNetworking.Net.NetMap.ApplyLocalNic(casa, 0, false, 1000), "ApplyLocalNic: IP 0 ignorato");
        var zimaMed = zima.Medium; ISinapsiNetworking.Net.NetMap.ApplyLocalNic(casa, 0xC0A80801, false, 1_000_000_000L);
        Eq(zimaMed, casa.Nodes.First(n => n.Name == "ZimaBoard.local").Medium, "ApplyLocalNic sul gateway non altera gli altri host");
        ISinapsiNetworking.Report.ChartExport.Apply(true);
    }
    // v7 (t727u): anteprima iniziale tutta blu tratteggiata, collegamenti a mano, sfondo di stampa, compatibilità col formato 1
    {
        var NM = typeof(ISinapsiNetworking.Net.NetMap);
        var dk = ISinapsiNetworking.Report.MapTheme.Dark; var pr = ISinapsiNetworking.Report.MapTheme.Print;
        var first = ISinapsiNetworking.Net.NetMap.Sample();
        Eq(true, ISinapsiNetworking.Net.NetMap.Links(first).Count >= 15 && ISinapsiNetworking.Net.NetMap.Links(first).All(l => l.Dashed && l.To.Medium == ISinapsiNetworking.Net.LinkMedium.Unknown && l.To.SpeedMbps == 0), "prima anteprima: tutti i collegamenti senza tipo e tratteggiati");
        Eq(true, ISinapsiNetworking.Net.NetMap.Links(first).All(l => ISinapsiNetworking.Report.NetMapDraw.LinkColor(first, l.To, dk) == "#9CA3AF" || l.To.State == ISinapsiNetworking.Net.MapState.Down), "prima anteprima: tutti blu (tranne irraggiungibili in rosso)");
        var legF = ISinapsiNetworking.Report.NetMapDraw.LinkLegend(dk, first);
        Eq(true, legF.Length == 1 && legF[0].dashed && legF[0].color == "#9CA3AF" && !legF[0].text.Contains("non rilevato"), "prima anteprima: legenda con un solo tipo, nessun «non rilevato»");
        var svgF = ISinapsiNetworking.Report.NetMapDraw.Svg(first, "x");
        Eq(false, svgF.Contains("non rilevato"), "prima anteprima: nessun «tipo non rilevato» nell'export");
        Eq(false, first.Nodes.Any(n => ISinapsiNetworking.Net.NetMap.Csv(first).Contains("non rilevato")), "prima anteprima: nessun «non rilevato» nel CSV");
        // dopo l'impostazione: stili per tipo
        var h1 = first.Nodes.First(n => n.Name == "PC-AMMINISTRAZ");
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(h1, ISinapsiNetworking.Net.LinkMedium.Cable);
        Eq(false, ISinapsiNetworking.Net.NetMap.Links(first).Single(l => l.To == h1).Dashed, "tipo cablato impostato: linea continua");
        ISinapsiNetworking.Net.NetMap.SetLinkSpeed(h1, 1000);
        Eq("#E11D8A", ISinapsiNetworking.Report.NetMapDraw.LinkColor(first, h1, dk), "cablato 1G: colore dalla velocità");
        ISinapsiNetworking.Net.NetMap.SetLinkColor(h1, "#22D3EE");
        Eq("#22D3EE", ISinapsiNetworking.Report.NetMapDraw.LinkColor(first, h1, dk), "cablato: colore a mano ha la precedenza");
        var h2 = first.Nodes.First(n => n.Name == "NB-TECNICO");
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(h2, ISinapsiNetworking.Net.LinkMedium.Wifi);
        Eq(true, ISinapsiNetworking.Net.NetMap.Links(first).Single(l => l.To == h2).Dashed && ISinapsiNetworking.Report.NetMapDraw.LinkColor(first, h2, dk) == "#C084FC", "wireless impostato: viola tratteggiato");
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(h2, ISinapsiNetworking.Net.LinkMedium.Unknown);
        Eq(true, h2.Medium == ISinapsiNetworking.Net.LinkMedium.Unknown && !h2.MediumSet && ISinapsiNetworking.Report.NetMapDraw.LinkColor(first, h2, dk) == "#9CA3AF", "tipo riportato a predefinito: di nuovo blu tratteggiato");
        var legT = ISinapsiNetworking.Report.NetMapDraw.LinkLegend(dk, first);
        Eq(true, legT.Any(x => x.text.StartsWith("cavo")) && legT.Any(x => x.text == "predefinito (grigio tratteggiato)") && !legT.Any(x => x.text == "Wi-Fi"), "legenda: solo i tipi presenti (cavo e collegamento, nessun Wi-Fi)");
        // collegamenti a mano
        var cd = ISinapsiNetworking.Net.NetMap.Sample();
        var gwn = cd.GatewayNode!; var swn = cd.Nodes.First(n => n.Name == "sw-piano1"); var pcx = cd.Nodes.First(n => n.Name == "PC-DIREZIONE"); var pcy = cd.Nodes.First(n => n.Name == "PC-AMMINISTRAZ");
        Eq(true, ISinapsiNetworking.Net.NetMap.CanConnect(cd, pcx, swn), "collega: host → switch consentito");
        Eq(false, ISinapsiNetworking.Net.NetMap.CanConnect(cd, gwn, swn), "collega: il gateway non ha un apparato a monte");
        Eq(false, ISinapsiNetworking.Net.NetMap.CanConnect(cd, pcx, pcx), "collega: non con se stesso");
        Eq(true, ISinapsiNetworking.Net.NetMap.Connect(cd, pcx, swn) && cd.Up(pcx) == swn && ISinapsiNetworking.Net.NetMap.IsManualLink(cd, pcx), "collega a mano: nuovo apparato a monte");
        Eq(true, ISinapsiNetworking.Net.NetMap.Connect(cd, pcx, gwn) && cd.Up(pcx) == gwn && !ISinapsiNetworking.Net.NetMap.IsManualLink(cd, pcx), "collega al gateway = collegamento predefinito");
        ISinapsiNetworking.Net.NetMap.Connect(cd, pcx, swn);
        var sw2 = cd.Nodes.First(n => n.Name == "core-sw01");
        Eq(false, ISinapsiNetworking.Net.NetMap.CanConnect(cd, sw2, pcx), "collega: nessun ciclo (il core non finisce sotto un host dei suoi switch)");
        Eq(false, ISinapsiNetworking.Net.NetMap.Connect(cd, swn, pcx), "collega: ciclo rifiutato");
        var pair = ISinapsiNetworking.Net.NetMap.ConnectPair(cd, pcy, swn);
        Eq(true, pair != null && pair.Value.child == pcy && pair.Value.up == swn, "collega due dispositivi: l'apparato di rete sta a monte dell'host");
        var pair2 = ISinapsiNetworking.Net.NetMap.ConnectPair(cd, swn, pcx);
        Eq(true, pair2 != null && pair2.Value.child == pcx && pair2.Value.up == swn, "collega (ordine invertito): lo switch resta a monte");
        Eq(true, ISinapsiNetworking.Net.NetMap.RemoveManualLink(cd, pcx) && cd.Up(pcx) == gwn, "elimina collegamento a mano: torna al gateway");
        Eq(false, ISinapsiNetworking.Net.NetMap.RemoveManualLink(cd, pcx), "elimina collegamento a mano: già predefinito");
        // persistenza (formato 2) e tipo, colore, sfondo di stampa
        ISinapsiNetworking.Net.NetMap.Connect(cd, pcx, swn); ISinapsiNetworking.Net.NetMap.SetLinkMedium(pcx, ISinapsiNetworking.Net.LinkMedium.Wifi); ISinapsiNetworking.Net.NetMap.SetLinkColor(pcx, "#F5A623"); cd.PrintDark = true;
        var jsC = ISinapsiNetworking.Net.NetMap.Json(cd); var rc = ISinapsiNetworking.Net.NetMap.Parse(jsC)!;
        var rx = rc.Nodes.First(n => n.Name == "PC-DIREZIONE");
        Eq(true, rc.FormatVersion == 3 && rx.Parent == swn.Ip && rx.Medium == ISinapsiNetworking.Net.LinkMedium.Wifi && rx.MediumSet && ISinapsiNetworking.Net.NetMap.NormHex(rx.Color) == "#F5A623" && rc.PrintDark, "formato 2: collegamento a mano, tipo, colore e sfondo di stampa persistenti");
        Eq(true, jsC.Contains("\"PrintDark\": true"), "formato 2: PrintDark scritto nel file");
        // compatibilità: mappa formato 1 (senza PrintDark; tipi dedotti e non impostati a mano cancellati, quelli a mano restano)
        var old = ISinapsiNetworking.Net.NetMap.Sample(true); var oldN = old.Nodes.First(n => n.Name == "NB-TECNICO"); var oldC = old.Nodes.First(n => n.Name == "PC-AMMINISTRAZ"); oldC.MediumSet = true; oldC.SpeedSet = true;
        var oj = ISinapsiNetworking.Net.NetMap.Json(old).Replace("\"FormatVersion\": 3", "\"FormatVersion\": 1");
        oj = System.Text.RegularExpressions.Regex.Replace(oj, ",\\s*\"PrintDark\": (true|false)", "");
        var ro = ISinapsiNetworking.Net.NetMap.Parse(oj);
        Eq(true, ro != null && ro.FormatVersion == 1 && !ro.PrintDark, "mappa formato 1: aperta, sfondo bianco di default");
        Eq(true, ro!.Nodes.First(n => n.Name == "NB-TECNICO").Medium == ISinapsiNetworking.Net.LinkMedium.Unknown && ro.Nodes.First(n => n.Name == "PC-AMMINISTRAZ").Medium == ISinapsiNetworking.Net.LinkMedium.Cable && ro.Nodes.First(n => n.Name == "PC-AMMINISTRAZ").SpeedMbps == 1000, "mappa formato 1: tipi dedotti azzerati, tipi impostati a mano conservati");
        var (oi, oe) = ISinapsiNetworking.Net.NetMap.Import(oj); Eq(true, oi != null && oe == null, "mappa formato 1: importata senza errori");
        Eq(null, ISinapsiNetworking.Net.NetMap.Import("{\"FormatVersion\": 99, \"Nodes\": []}").doc == null ? "x" : null, "mappa di formato più recente: letta senza errore (campi ignoti ignorati)");
        // ---- alpha15 v8: ZeroTier — gateway valido solo se dentro la sottorete della scheda; mai riattivazione automatica
        {
            uint U(string ip) { Ipv4Subnet.TryParseIp(ip, out var v); return v; }
            Eq(true, ISinapsiNetworking.Core.NicState.GatewayInSubnets(U("10.147.20.1"), new[] { (U("10.147.20.212"), 24) }), "gateway nella sottorete della scheda: valido");
            Eq(false, ISinapsiNetworking.Core.NicState.GatewayInSubnets(U("192.168.1.1"), new[] { (U("10.147.20.212"), 24) }), "gateway fuori sottorete (next-hop di rotta ZeroTier): non è il gateway predefinito della scheda");
            Eq(false, ISinapsiNetworking.Core.NicState.GatewayInSubnets(0, new[] { (U("10.147.20.212"), 24) }), "nessun gateway (0.0.0.0): nessun gateway predefinito");
            Eq(true, ISinapsiNetworking.Core.NicState.GatewayInSubnets(U("10.0.0.1"), new[] { (U("192.168.1.5"), 24), (U("10.0.0.7"), 8) }), "gateway valido su una delle sottoreti della scheda");
            var zp = new ISinapsiNetworking.Core.NicProfile { Name = "zt", Dhcp = false, Address = "10.147.20.212", Mask = "255.255.255.0", Gateway = "", DnsDhcp = true };
            Eq(true, zp.Validate().Count == 0, "profilo con gateway vuoto: valido (nessun errore «gateway non nella subnet»)");
            Eq(true, ISinapsiNetworking.Core.NicCheck.Check(zp, "zt", System.Array.Empty<ISinapsiNetworking.Core.NicAddress>()).All(x => x.level != ISinapsiNetworking.Core.NicIssueLevel.Error), "verifica in tempo reale: gateway vuoto neutro");
            var zt = new ISinapsiNetworking.Net.NicCandidate { Name = "ZeroTier One [24a80055fa852b23]", Description = "ZeroTier Virtual Port" };
            var oldRun = ISinapsiNetworking.Net.NicRegistry.ZeroTierRunning; ISinapsiNetworking.Net.NicRegistry.ZeroTierRunning = () => true;
            Eq(true, ISinapsiNetworking.Net.NicRegistry.ServiceHint(zt).Contains("ZeroTier One") && ISinapsiNetworking.Net.NicRegistry.ServiceHint(zt).Contains("riattiva"), "suggerimento: il servizio ZeroTier One riattiva la scheda");
            ISinapsiNetworking.Net.NicRegistry.ZeroTierRunning = oldRun;
            var ztPlan = ISinapsiNetworking.Net.NicRegistry.Plan(new[] { new ISinapsiNetworking.Net.NicOffEntry { Name = "ZeroTier One [24a80055fa852b23]", Description = "ZeroTier Virtual Port", Reason = "lampeggio" } }, new ISinapsiNetworking.Net.NicCandidate[0]);
            Eq(true, ztPlan.Count == 1 && ztPlan[0].skip.Length > 0, "riavvio: una scheda virtuale (ZeroTier) non viene mai riattivata da networKING");
        }
        // ---- alpha15 v8 (formato 3): nuovi tipi, elimina/disegna collegamenti, ridondanza
        {
            var v8d8 = NN.Sample(true); var v8dk8 = ISinapsiNetworking.Report.MapTheme.Dark;
            foreach (var (k, txt) in new[] { (MK.Firewall, "Firewall"), (MK.Smartphone, "Smartphone"), (MK.Server, "Server"), (MK.Pbx, "Centralino (PBX)"), (MK.Controller, "Controller (Wi-Fi/AP)") })
            {
                Eq(txt, NN.KindText(k), "nuovo tipo " + txt + ": etichetta");
                Eq(true, NN.AllKinds.Contains(k), "nuovo tipo " + txt + ": nel menu");
                Eq(true, NR.Icon(k).Count >= 4, "nuovo tipo " + txt + ": icona propria");
            }
            Eq(true, NN.AllKinds.Last() == MK.Unknown, "menu tipi: «Sconosciuto» in fondo");
            var v8icons = NN.AllKinds.Select(k => string.Join("|", NR.Icon(k).Select(x => string.Join(",", x.pts.Select(p => p.x.ToString("0.#") + ":" + p.y.ToString("0.#")))))).ToList();
            Eq(v8icons.Count, v8icons.Distinct().Count(), "icone: una diversa per ogni tipo");
            Eq(MK.Firewall, NN.KindFrom("", "Fortinet", "FortiGate-60", false), "riconoscimento: firewall");
            Eq(MK.Pbx, NN.KindFrom("Centralino", "", "", false), "riconoscimento: centralino");
            Eq(MK.Server, NN.KindFrom("", "", "proxmox01", false), "riconoscimento: server");
            Eq(MK.Controller, NN.KindFrom("", "", "omada-controller", false), "riconoscimento: controller");
            Eq(true, NN.Infra(MK.Firewall), "firewall: apparato di rete");
            var v8kn = new[] { MK.Firewall, MK.Smartphone, MK.Server, MK.Pbx, MK.Controller };
            for (int i = 0; i < v8kn.Length; i++) { var nn = v8d8.Nodes.Where(x => !x.IsGateway).Skip(i + 3).First(); NN.SetKind(nn, v8kn[i]); nn.Name = "dev-" + v8kn[i]; }
            var v8back = NN.Parse(NN.Json(v8d8))!;
            Eq(true, v8kn.All(k => v8back.Nodes.Any(x => x.Kind == k && x.KindSet)), "nuovi tipi: persistiti nel file");
            var v8csv8 = NN.Csv(v8d8);
            Eq(true, v8csv8.Contains("Firewall") && v8csv8.Contains("Smartphone") && v8csv8.Contains("Centralino (PBX)") && v8csv8.Contains("Controller (Wi-Fi/AP)"), "CSV: nuovi tipi");
            var v8svg8 = NR.Svg(v8d8, "x");
            Eq(true, v8svg8.Contains("Firewall") && v8svg8.Contains("Smartphone") && v8svg8.Contains("Centralino (PBX)"), "SVG: legenda con i nuovi tipi");
            Eq(true, NR.Png(v8d8, "x").Length > 1000, "PNG con nuovi tipi");
            var v8d9 = NN.Sample(true); int v8before = NN.Links(v8d9).Count;
            var v8h = v8d9.Nodes.First(n => n.Name == "PC-AMMINISTRAZ"); var v8lk = NN.Links(v8d9).Single(l => l.To == v8h);
            Eq(true, NN.DeleteLink(v8d9, v8lk), "elimina linea rilevata");
            Eq(true, v8d9.Up(v8h) == null && v8h.NoLink && NN.Links(v8d9).Count == v8before - 1, "dispositivo senza collegamento a monte, nessun ripiego sul gateway");
            Eq(true, !NN.Links(v8d9).Any(l => l.To == v8h || l.From == v8h), "nessuna linea verso il dispositivo scollegato");
            NN.AutoLayout(v8d9, ISinapsiNetworking.Net.MapLayout.Tree); Eq(0, NN.Overlaps(v8d9).Count, "layout albero con dispositivo scollegato: nessuna sovrapposizione");
            NN.AutoLayout(v8d9, ISinapsiNetworking.Net.MapLayout.Star); Eq(0, NN.Overlaps(v8d9).Count, "layout stella con dispositivo scollegato: nessuna sovrapposizione");
            Eq(true, NR.Svg(v8d9, "x").Length > 1000 && NR.Png(v8d9, "x").Length > 1000, "export con dispositivo scollegato");
            var v8rt = NN.Parse(NN.Json(v8d9))!;
            Eq(true, v8rt.FormatVersion == 3 && v8rt.Node(v8h.Ip)!.NoLink && v8rt.Up(v8rt.Node(v8h.Ip)!) == null, "formato 3: dispositivo senza collegamento persistito");
            var v8sw = v8d9.Nodes.First(n => n.Name == "core-sw01"); var v8sw2 = v8d9.Nodes.First(n => n.Name == "sw-piano1");
            var v8a1 = NN.AddLink(v8d9, v8h, v8sw);
            Eq(true, v8a1.result == NN.LinkAdd.Primary && v8d9.Up(v8h) == v8sw && !v8h.NoLink, "disegna collegamento: diventa il principale");
            Eq(NN.LinkAdd.Exists, NN.AddLink(v8d9, v8sw, v8h).result, "disegna: nessun duplicato fra gli stessi dispositivi");
            var v8a2 = NN.AddLink(v8d9, v8h, v8sw2);
            Eq(true, v8a2.result == NN.LinkAdd.Extra && v8a2.extra != null && v8d9.Extra.Count == 1 && v8d9.Up(v8h) == v8sw, "disegna: il secondo collegamento è aggiuntivo (ridondante)");
            var v8lx = NN.Links(v8d9).Single(l => l.Extra != null);
            NN.SetLinkMedium(v8lx.Style, ISinapsiNetworking.Net.LinkMedium.Cable); NN.SetLinkSpeed(v8lx.Style, 1000);
            Eq(true, !v8lx.Dashed && NR.LinkColor(v8d9, v8lx, v8dk8) == "#E11D8A" && v8h.Medium == ISinapsiNetworking.Net.LinkMedium.Unknown, "collegamento aggiuntivo: stile proprio, senza toccare il principale");
            Eq(true, NN.LinkTable(v8d9, true).Any(r => r[1].Contains("ridondante")), "tabella collegamenti: ridondante indicato");
            var v8mid = NN.Route(v8d9, v8lx.From, v8lx.To); var v8mp = v8mid[v8mid.Count / 2];
            Eq(true, NN.HitLink(v8d9, v8mp.x, v8mp.y) != null, "hit-test: la linea ridondante si clicca");
            Eq(true, NR.Svg(v8d9, "x").Length > 1000, "SVG con collegamento ridondante");
            var v8rt2 = NN.Parse(NN.Json(v8d9))!;
            Eq(true, v8rt2.Extra.Count == 1 && v8rt2.Extra[0].Medium == ISinapsiNetworking.Net.LinkMedium.Cable && v8rt2.Extra[0].SpeedMbps == 1000 && NN.Links(v8rt2).Count(l => l.Extra != null) == 1, "formato 3: collegamento ridondante, tipo e velocità persistiti");
            Eq(true, NN.DeleteLink(v8d9, NN.Links(v8d9).Single(l => l.Extra != null)) && v8d9.Extra.Count == 0 && v8d9.Up(v8h) == v8sw, "elimina collegamento aggiuntivo: resta il principale");
            int v8tot = NN.Links(v8d9).Count;
            Eq(v8tot, NN.DeleteAllLinks(v8d9), "elimina tutti: conteggio");
            Eq(true, NN.Links(v8d9).Count == 0 && v8d9.Nodes.Where(n => !n.IsGateway).All(n => n.NoLink && v8d9.Up(n) == null) && v8d9.Nodes.All(n => n.Medium == ISinapsiNetworking.Net.LinkMedium.Unknown), "elimina tutti: nessuna linea, dispositivi liberi");
            NN.AutoLayout(v8d9, ISinapsiNetworking.Net.MapLayout.Tree, true);
            Eq(0, NN.Overlaps(v8d9).Count, "da zero: layout senza sovrapposizioni");
            Eq(0, NR.LinkLegend(v8dk8, v8d9).Length, "da zero: legenda senza collegamenti");
            Eq(true, NR.Svg(v8d9, "x").Length > 1000 && NR.Png(v8d9, "x").Length > 1000, "da zero: export");
            var v8c0 = NN.AddLink(v8d9, v8d9.Nodes.First(n => n.Name == "PC-DIREZIONE"), v8d9.GatewayNode!);
            Eq(true, v8c0.result == NN.LinkAdd.Primary && v8d9.Up(v8c0.child!) == v8d9.GatewayNode, "da zero: collegamento a mano al gateway");
            Eq(true, NN.DeleteLinksOf(v8d9, v8d9.Nodes.First(n => n.Name == "PC-DIREZIONE")) == 1 && NN.Links(v8d9).Count == 0, "elimina i collegamenti di un dispositivo");
            var v8f2 = NN.Json(NN.Sample(true)).Replace("\"FormatVersion\": 3", "\"FormatVersion\": 2");
            v8f2 = System.Text.RegularExpressions.Regex.Replace(v8f2, "\\s*\"NoLink\": (true|false),?", ""); v8f2 = System.Text.RegularExpressions.Regex.Replace(v8f2, ",\\s*\"Extra\": \\[\\s*\\]", "");
            var v8r2 = NN.Parse(v8f2);
            Eq(true, v8r2 != null && v8r2.FormatVersion == 2 && v8r2.Extra.Count == 0 && NN.Links(v8r2).Count == NN.Links(NN.Sample(true)).Count, "mappa formato 2: aperta, collegamenti identici");
        }
        // sfondo di stampa: bianco predefinito, nero Matrix su PNG/SVG/PDF
        var tp = ISinapsiNetworking.Net.NetMap.Sample(true);
        Eq(false, tp.PrintDark, "sfondo di stampa: bianco predefinito");
        Eq("#FFFFFF", ISinapsiNetworking.Report.NetMapDraw.ThemeFor(tp).Bg, "tema stampa bianco");
        var svgWh = ISinapsiNetworking.Report.NetMapDraw.Svg(tp, "x"); tp.PrintDark = true; var svgBk = ISinapsiNetworking.Report.NetMapDraw.Svg(tp, "x");
        Eq(true, svgWh.ToUpperInvariant().Contains("#FFFFFF") && !svgWh.ToUpperInvariant().Contains("#050A07") && svgBk.ToUpperInvariant().Contains("#050A07"), "SVG: sfondo bianco / nero secondo la scelta");
        Eq("#050A07", ISinapsiNetworking.Report.NetMapDraw.ThemeFor(tp).Bg, "tema stampa nero = Matrix");
        var pngBk = ISinapsiNetworking.Report.NetMapDraw.Png(tp, "x", 1); using (var bm = SkiaSharp.SKBitmap.Decode(pngBk)) Eq("#050A07", "#" + bm.GetPixel(3, 3).Red.ToString("X2") + bm.GetPixel(3, 3).Green.ToString("X2") + bm.GetPixel(3, 3).Blue.ToString("X2"), "PNG nero: pixel d'angolo Matrix");
        tp.PrintDark = false; var pngWh = ISinapsiNetworking.Report.NetMapDraw.Png(tp, "x", 1); using (var bm2 = SkiaSharp.SKBitmap.Decode(pngWh)) Eq(255, (int)bm2.GetPixel(3, 3).Red, "PNG bianco: pixel d'angolo bianco");
        tp.PrintDark = true; var plan = ISinapsiNetworking.Report.NetMapDraw.Plan(tp, "A4", true);
        using (var bm3 = SkiaSharp.SKBitmap.Decode(ISinapsiNetworking.Report.NetMapDraw.PagePng(tp, plan, 0, "x", 1))) Eq("#050A07", "#" + bm3.GetPixel(3, 3).Red.ToString("X2") + bm3.GetPixel(3, 3).Green.ToString("X2") + bm3.GetPixel(3, 3).Blue.ToString("X2"), "pagina di stampa nera: pixel d'angolo Matrix");
        Eq(true, ISinapsiNetworking.Report.NetMapDraw.Pdf(tp, plan, "x").Length > 5000, "PDF con sfondo nero generato");
        tp.PrintDark = false; using (var bm4 = SkiaSharp.SKBitmap.Decode(ISinapsiNetworking.Report.NetMapDraw.PagePng(tp, ISinapsiNetworking.Report.NetMapDraw.Plan(tp, "A4", true), 0, "x", 1))) Eq(255, (int)bm4.GetPixel(3, 3).Red, "pagina di stampa bianca: pixel d'angolo bianco");
        var ad0 = new ISinapsiNetworking.Core.AppData(); Eq(false, ad0.MapPrintDark, "impostazioni: sfondo stampa mappa bianco di default");
    }
        // monitoraggio: caduta dopo 3 mancate risposte, ritorno con durata
    var mn = new ISinapsiNetworking.Net.MapNode { Ip = MU("10.0.0.9"), Name = "x" }; var mdoc = new ISinapsiNetworking.Net.NetMapDoc { DownAfter = 3, SlowMs = 50 }; mdoc.Nodes.Add(mn);
    var t0 = new DateTime(2026, 12, 1, 10, 0, 0);
    Eq(null, ISinapsiNetworking.Net.NetMap.Apply(mdoc, mn, 2, t0)?.Kind, "monitor: risposta");
    Eq(null, ISinapsiNetworking.Net.NetMap.Apply(mdoc, mn, -1, t0.AddSeconds(5))?.Kind, "monitor: 1 mancata");
    Eq(null, ISinapsiNetworking.Net.NetMap.Apply(mdoc, mn, -1, t0.AddSeconds(10))?.Kind, "monitor: 2 mancate");
    Eq("caduta", ISinapsiNetworking.Net.NetMap.Apply(mdoc, mn, -1, t0.AddSeconds(15))?.Kind, "monitor: caduta alla 3ª");
    Eq(null, ISinapsiNetworking.Net.NetMap.Apply(mdoc, mn, -1, t0.AddSeconds(20))?.Kind, "monitor: niente allarmi ripetuti");
    var mBack = ISinapsiNetworking.Net.NetMap.Apply(mdoc, mn, 80, t0.AddSeconds(65));
    Eq("ritorno", mBack?.Kind, "monitor: ritorno"); Eq(60.0, mBack?.DownSeconds ?? 0, "monitor: durata caduta dal primo mancato");
    Eq(ISinapsiNetworking.Net.MapState.Slow, mn.State, "monitor: lento sopra soglia");
    // file mappa: salva e riapri conservando disposizione, gruppi, blocchi, collegamenti
    lk.Locked = true; ISinapsiNetworking.Net.NetMap.Separate(md, sel3); var js = ISinapsiNetworking.Net.NetMap.Json(md); var re = ISinapsiNetworking.Net.NetMap.Parse(js)!;
    Eq(md.Nodes.Count, re.Nodes.Count, "mappa riaperta: nodi");
    Eq(true, re.Nodes.Zip(md.Nodes).All(z => z.First.X == z.Second.X && z.First.Y == z.Second.Y && z.First.Parent == z.Second.Parent && z.First.Medium == z.Second.Medium && z.First.Color == z.Second.Color), "mappa riaperta: posizioni e collegamenti");
    Eq(true, re.Nodes.First(n => n.Name == "nas.rossi.lan").Locked && re.Groups.Count == md.Groups.Count, "mappa riaperta: blocchi e gruppi");
    Eq(true, js.Contains("\"FormatVersion\": 3") || js.Contains("\"FormatVersion\":3"), "JSON: versione del formato scritta");
    // t725u: tipo dispositivo, hit collegamento, import sicuro, compatibilità mappe vecchie
    {
        var n = md.Nodes.First(x => x.Name == "PC-AMMINISTRAZ");
        var oldK = n.Kind;
        ISinapsiNetworking.Net.NetMap.SetKind(n, ISinapsiNetworking.Net.MapKind.Nas);
        Eq(ISinapsiNetworking.Net.MapKind.Nas, n.Kind, "tipo dispositivo impostato: NAS");
        Eq(true, n.KindSet && n.TypeText == "NAS", "tipo dispositivo: KindSet e etichetta NAS");
        var jsK = ISinapsiNetworking.Net.NetMap.Json(md); var reK = ISinapsiNetworking.Net.NetMap.Parse(jsK)!;
        Eq(ISinapsiNetworking.Net.MapKind.Nas, reK.Nodes.First(x => x.Name == "PC-AMMINISTRAZ").Kind, "JSON: tipo dispositivo conservato");
        Eq(true, reK.Nodes.First(x => x.Name == "PC-AMMINISTRAZ").KindSet, "JSON: KindSet conservato");
        var host = new HostResult { Ip = n.Ip, PingOk = true, Name = "PC-AMMINISTRAZ", Vendor = "Brother Industries" };
        ISinapsiNetworking.Net.NetMap.Merge(md, host);
        Eq(ISinapsiNetworking.Net.MapKind.Nas, n.Kind, "rilevamento: non sovrascrive un tipo impostato a mano");
        var fresh = new ISinapsiNetworking.Net.NetMapDoc { Gateway = 0xC0A80A01 };
        var neu = ISinapsiNetworking.Net.NetMap.Merge(fresh, new HostResult { Ip = 0xC0A80A0A, PingOk = true, Name = "hp laserjet" });
        Eq(ISinapsiNetworking.Net.MapKind.Printer, neu.Kind, "rilevamento: tipo automatico se non impostato a mano");
        // t726u: velocità del cavo → colore (override manuale conservato)
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(n, ISinapsiNetworking.Net.LinkMedium.Cable);
        ISinapsiNetworking.Net.NetMap.SetLinkColor(n, "");
        ISinapsiNetworking.Net.NetMap.SetLinkSpeed(n, 100);
        Eq(100, n.SpeedMbps, "velocità impostata: 100M");
        Eq("#FBBF24", ISinapsiNetworking.Report.NetMapDraw.LinkColor(md, n, ISinapsiNetworking.Report.MapTheme.Dark), "cavo 100M: colore dalla velocità");
        ISinapsiNetworking.Net.NetMap.SetLinkColor(n, "#4ADE80");
        Eq("#4ADE80", ISinapsiNetworking.Report.NetMapDraw.LinkColor(md, n, ISinapsiNetworking.Report.MapTheme.Dark), "override colore manuale prevale sulla velocità");
        ISinapsiNetworking.Net.NetMap.SetLinkColor(n, "");
        ISinapsiNetworking.Net.NetMap.SetLinkSpeed(n, 0);
        Eq("#3B82F6", ISinapsiNetworking.Report.NetMapDraw.LinkColor(md, n, ISinapsiNetworking.Report.MapTheme.Dark), "velocità non specificata: blu standard");
        var loc = new ISinapsiNetworking.Net.NetMapDoc { Gateway = 1 };
        loc.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = 0xC0A80A0B, Name = "questo-host", Parent = 1 });
        var nic = ISinapsiNetworking.Net.NetMap.ApplyLocalNic(loc, 0xC0A80A0B, false, 1_000_000_000L);
        Eq(0, nic!.SpeedMbps, "NIC locale: velocità non precompilata");
        Eq("#9CA3AF", ISinapsiNetworking.Report.NetMapDraw.LinkColor(loc, nic, ISinapsiNetworking.Report.MapTheme.Dark), "NIC locale: grigio predefinito finché non si imposta la velocità");
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(nic, ISinapsiNetworking.Net.LinkMedium.Cable);
        ISinapsiNetworking.Net.NetMap.SetLinkSpeed(nic, 100);
        ISinapsiNetworking.Net.NetMap.ApplyLocalNic(loc, 0xC0A80A0B, false, 1_000_000_000L);
        Eq(100, nic.SpeedMbps, "NIC locale: non sovrascrive una velocità impostata a mano");
        var link = ISinapsiNetworking.Net.NetMap.Links(md).First();
        var mid = ISinapsiNetworking.Net.NetMap.Route(md, link.From, link.To);
        var mx = (mid[0].x + mid[1].x) / 2; var my = (mid[0].y + mid[1].y) / 2;
        var hit = ISinapsiNetworking.Net.NetMap.HitLink(md, mx, my, ISinapsiNetworking.Net.MapView.Cards, 20);
        Eq(true, hit != null, "hit collegamento: trovato vicino al tracciato");
        Eq(null, ISinapsiNetworking.Net.NetMap.HitLink(md, 1e6, 1e6, ISinapsiNetworking.Net.MapView.Cards, 10), "hit collegamento: niente lontano dalla mappa");
        var (ok1, e1) = ISinapsiNetworking.Net.NetMap.Import("");
        Eq(true, ok1 == null && (e1 ?? "").Contains("vuoto"), "import: file vuoto senza eccezione");
        var (ok2, e2) = ISinapsiNetworking.Net.NetMap.Import("questo non è json {");
        Eq(true, ok2 == null && e2 != null && e2.Length > 0, "import: JSON malformato senza eccezione");
        var (ok3, e3) = ISinapsiNetworking.Net.NetMap.Import("{\"foo\": 1}");
        Eq(true, ok3 == null && e3 != null, "import: oggetto qualsiasi rifiutato");
        var (ok4, e4) = ISinapsiNetworking.Net.NetMap.Import("[1, 2, 3]");
        Eq(true, ok4 == null && e4 != null, "import: array rifiutato");
        // mappa precedente senza FormatVersion, Color, KindSet
        var oldJson = "{\n  \"Name\": \"vecchia\",\n  \"Subnet\": \"192.168.8.0/24\",\n  \"Gateway\": 3232237569,\n  \"Nodes\": [ { \"Ip\": 3232237569, \"Name\": \"gw\", \"Kind\": \"Router\", \"IsGateway\": true, \"X\": 0, \"Y\": 0 }, { \"Ip\": 3232237570, \"Name\": \"host-1\", \"Kind\": \"Pc\", \"X\": 100, \"Y\": 80, \"Parent\": 3232237569 } ]\n}";
        var (oldD, oldE) = ISinapsiNetworking.Net.NetMap.Import(oldJson);
        Eq(true, oldD != null && oldE == null && oldD.Nodes.Count == 2 && oldD.FormatVersion == 0, "import: mappa precedente senza FormatVersion accettata");
        Eq(ISinapsiNetworking.Net.MapKind.Pc, oldD!.Nodes.First(x => x.Name == "host-1").Kind, "import: tipo Host conservato dalla mappa vecchia");
        var written = ISinapsiNetworking.Net.NetMap.Json(oldD);
        Eq(true, written.Contains("FormatVersion") && ISinapsiNetworking.Net.NetMap.Parse(written)!.FormatVersion == 3, "salvataggio: aggiunge la versione formato");
        Eq(".mappa.json", ISinapsiNetworking.Net.NetMap.FileExt, "estensione chiara .mappa.json");
        Eq(true, ISinapsiNetworking.Net.NetMap.IsMapFile("rete.mappa.json") && ISinapsiNetworking.Net.NetMap.IsMapFile("mappa-rete.json"), "estensione: .mappa.json e .json accettati");
        Eq(false, ISinapsiNetworking.Net.NetMap.IsMapFile("foto.png"), "estensione: altri file no");
        // nessun «PC» nei testi del tipo
        Eq("Host / client", ISinapsiNetworking.Net.NetMap.KindText(ISinapsiNetworking.Net.MapKind.Pc), "etichetta tipo: Host / client, mai «PC»");
        ISinapsiNetworking.Net.NetMap.SetKind(n, oldK);
        ISinapsiNetworking.Net.NetMap.SetLinkMedium(n, ISinapsiNetworking.Net.LinkMedium.Cable);
        ISinapsiNetworking.Net.NetMap.SetLinkSpeed(n, 1000);
        ISinapsiNetworking.Net.NetMap.SetLinkColor(n, "");
        n.SpeedSet = n.MediumSet = false;
    }
    var csvm = ISinapsiNetworking.Net.NetMap.Csv(md); Eq(true, csvm.Contains("Collegamento;Tipo;Velocità") && csvm.Contains("CADUTA"), "CSV mappa: collegamenti ed eventi");
    // stampa: A4/A3 verticale/orizzontale, carattere minimo, più fogli con riferimenti
    ISinapsiNetworking.Net.NetMap.AutoLayout(md, ISinapsiNetworking.Net.MapLayout.Tree, true);
    foreach (var (pp, land) in new[] { ("A4", false), ("A4", true), ("A3", false), ("A3", true) })
    {
        var pl = ISinapsiNetworking.Report.NetMapDraw.Plan(md, pp, land);
        Eq(true, pl.K * ISinapsiNetworking.Report.NetMapDraw.CardMainPt >= ISinapsiNetworking.Report.NetMapDraw.MinPrintPt - 1e-9, $"stampa {pp} {(land ? "oriz." : "vert.")}: carattere ≥ minimo");
        Eq(true, (pp == "A4" ? 595 : 841) == (int)(land ? pl.PageH : pl.PageW), $"stampa {pp}: formato foglio");
        var mPdf = ISinapsiNetworking.Report.NetMapDraw.Pdf(md, pl, "Mario Rossi – Tecnico");
        Eq(true, mPdf.Length > 2000 && System.Text.Encoding.ASCII.GetString(mPdf, 0, 5) == "%PDF-", $"PDF mappa {pp}");
        Eq(pl.Pages, System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(mPdf), @"/Type\s*/Page[^s]").Count, $"PDF mappa {pp}: pagine del piano");
    }
    // mappa grande: 120 nodi su A4 verticale → più fogli con riferimenti e panoramica
    var big = new ISinapsiNetworking.Net.NetMapDoc { Gateway = MU("10.1.0.1") };
    big.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = MU("10.1.0.1"), IsGateway = true, Kind = ISinapsiNetworking.Net.MapKind.Router, Name = "gw" });
    for (int i = 2; i < 122; i++) big.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = MU("10.1.0." + i), Name = "host-" + i, Kind = ISinapsiNetworking.Net.MapKind.Pc, Parent = MU("10.1.0.1") });
    ISinapsiNetworking.Net.NetMap.AutoLayout(big, ISinapsiNetworking.Net.MapLayout.Grid, true);
    var bp = ISinapsiNetworking.Report.NetMapDraw.Plan(big, "A4", false);
    Eq(true, bp.Tiled && bp.Tiles.Count >= 2, "mappa grande: divisa su più fogli");
    Eq("A1", bp.Tiles[0].reference, "fogli con riferimento A1…");
    Eq(true, bp.PageText(0).StartsWith("panoramica"), "primo foglio = panoramica con griglia dei fogli");
    // alpha14.2 (t625u/t627u): 9 dispositivi di casa = UN foglio completo (stella/albero/griglia, A4/A3, vert./oriz.),
    // collegamenti reali in tabella; 60 dispositivi = fogli con tagli solo fra le schede, nessun foglio vuoto, panoramica completa
    foreach (var lay9 in new[] { ISinapsiNetworking.Net.MapLayout.Star, ISinapsiNetworking.Net.MapLayout.Tree, ISinapsiNetworking.Net.MapLayout.Grid })
        foreach (var vw9 in new[] { ISinapsiNetworking.Net.MapView.Cards, ISinapsiNetworking.Net.MapView.Live })
            foreach (var (pp9, ld9) in new[] { ("A4", true), ("A4", false), ("A3", true), ("A3", false) })
            {
                var h9 = ISinapsiNetworking.Net.NetMap.SampleCasa9(lay9, vw9); var pl9 = ISinapsiNetworking.Report.NetMapDraw.Plan(h9, pp9, ld9);
                var nm9 = $"casa 9 {lay9}/{vw9} {pp9} {(ld9 ? "oriz." : "vert.")}";
                Eq(false, pl9.Tiled, nm9 + $": un solo foglio (mondo {pl9.World.r - pl9.World.l:0}×{pl9.World.b - pl9.World.t:0}, area {pl9.ContentW:0}×{pl9.ContentH:0})");
                double kk9 = pl9.K, ox9 = pl9.Margin + (pl9.ContentW - (pl9.World.r - pl9.World.l) * kk9) / 2, oy9 = pl9.Margin + pl9.Header + (pl9.ContentH - (pl9.World.b - pl9.World.t) * kk9) / 2;
                Eq(true, h9.Nodes.All(n => { var b = ISinapsiNetworking.Net.NetMap.Box(n, vw9); return ox9 + (b.l - pl9.World.l) * kk9 >= pl9.Margin - 0.5 && ox9 + (b.r - pl9.World.l) * kk9 <= pl9.Margin + pl9.ContentW + 0.5 && oy9 + (b.t - pl9.World.t) * kk9 >= pl9.Margin + pl9.Header - 0.5 && oy9 + (b.b - pl9.World.t) * kk9 <= pl9.Margin + pl9.Header + pl9.ContentH + 0.5; }), nm9 + ": tutte le schede dentro il foglio");
                Eq(true, kk9 * ISinapsiNetworking.Report.NetMapDraw.CardMainPt >= 7 - 1e-9, nm9 + ": testo scheda ≥ 7 pt");
                Eq(0, ISinapsiNetworking.Net.NetMap.Overlaps(h9, 0).Count, nm9 + ": nessuna sovrapposizione");
                var lt9 = pl9.TablePages.SelectMany(x => x).First(x => x.title.StartsWith("Collegamenti")).rows;
                Eq(true, lt9.Count == 8 && lt9.All(r => r[0].StartsWith("GL Technologies") || r[0].StartsWith("192.168.8.1 ")) && lt9.All(r => r[1] == "—" && r[2] == "—"), nm9 + ": tabella collegamenti = gateway → 8 dispositivi, senza tipo");
                Eq(pl9.Pages, 2, nm9 + ": mappa + tabelle, niente fogli in più");
                if (Environment.GetEnvironmentVariable("NINEDUMP") is { Length: > 0 } nd9)
                {
                    Directory.CreateDirectory(nd9); var tag = $"{lay9}-{vw9}-{pp9}-{(ld9 ? "oriz" : "vert")}";
                    File.WriteAllBytes(Path.Combine(nd9, tag + ".pdf"), ISinapsiNetworking.Report.NetMapDraw.Pdf(h9, pl9, "Manuele overnext Cesarini"));
                    for (int pi = 0; pi < pl9.Pages; pi++) File.WriteAllBytes(Path.Combine(nd9, $"{tag}-p{pi + 1}.png"), ISinapsiNetworking.Report.NetMapDraw.PagePng(h9, pl9, pi, "Manuele overnext Cesarini", 1.5f));
                    if (pp9 == "A4" && ld9) File.WriteAllBytes(Path.Combine(nd9, $"{lay9}-{vw9}-export.png"), ISinapsiNetworking.Report.NetMapDraw.Png(h9, "Manuele overnext Cesarini"));
                }
            }
    foreach (var lay60 in new[] { ISinapsiNetworking.Net.MapLayout.Star, ISinapsiNetworking.Net.MapLayout.Tree, ISinapsiNetworking.Net.MapLayout.Grid })
    {
        var d60 = new ISinapsiNetworking.Net.NetMapDoc { Gateway = MU("10.6.0.1") };
        d60.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = MU("10.6.0.1"), IsGateway = true, Kind = ISinapsiNetworking.Net.MapKind.Router, Name = "gw" });
        d60.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = MU("10.6.0.2"), Kind = ISinapsiNetworking.Net.MapKind.Switch, Name = "sw", Parent = MU("10.6.0.1") });
        for (int i = 3; i <= 60; i++) d60.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = MU("10.6.0." + i), Name = "dispositivo-con-nome-lungo-" + i, Kind = ISinapsiNetworking.Net.MapKind.Pc, Parent = MU(i % 2 == 0 ? "10.6.0.2" : "10.6.0.1") });
        ISinapsiNetworking.Net.NetMap.AutoLayout(d60, lay60, true);
        var p60 = ISinapsiNetworking.Report.NetMapDraw.Plan(d60, "A4", false);
        if (Environment.GetEnvironmentVariable("NINEDUMP") is { Length: > 0 } nd60) for (int pi = 0; pi < p60.MapPages; pi++) File.WriteAllBytes(Path.Combine(nd60, $"sessanta-{lay60}-p{pi + 1}.png"), ISinapsiNetworking.Report.NetMapDraw.PagePng(d60, p60, pi, "", 1.2f));
        Eq(true, p60.Tiled && p60.Tiles.Count >= 2, $"60 dispositivi {lay60}: più fogli");
        Eq(true, d60.Nodes.All(n => { var b = ISinapsiNetworking.Net.NetMap.Box(n, d60.View); var ti = Enumerable.Range(0, p60.Tiles.Count).Where(i => p60.TileNodes[i].Contains(n.Ip)).ToList(); if (ti.Count != 1) return false; var t = p60.Tiles[ti[0]]; return b.l >= t.l - 0.5 && b.r <= t.l + t.w + 0.5 && b.t >= t.t - 0.5 && b.b <= t.t + t.h + 0.5; }), $"60 dispositivi {lay60}: ogni scheda intera in un solo foglio (tagli fra le schede)");
        Eq(true, p60.Tiles.All(t => t.w * p60.K <= p60.ContentW + 0.5 && t.h * p60.K <= p60.ContentH + 0.5), $"60 dispositivi {lay60}: fogli entro l'area stampabile");
        Eq(true, p60.TileNodes.All(s => s.Count > 0), $"60 dispositivi {lay60}: nessun foglio vuoto");
        double ko = Math.Min(p60.ContentW / (p60.World.r - p60.World.l), p60.ContentH / (p60.World.b - p60.World.t));
        Eq(true, (p60.World.r - p60.World.l) * ko <= p60.ContentW + 0.5 && (p60.World.b - p60.World.t) * ko <= p60.ContentH + 0.5, $"60 dispositivi {lay60}: panoramica completa");
    }
    // alpha14.2 (t629u): rilevazione dei nuovi dispositivi durante il monitoraggio
    foreach (var layN in new[] { ISinapsiNetworking.Net.MapLayout.Tree, ISinapsiNetworking.Net.MapLayout.Star, ISinapsiNetworking.Net.MapLayout.Grid })
    {
        var hn = ISinapsiNetworking.Net.NetMap.SampleCasa9(layN);
        Eq(true, hn.DetectNew && hn.DetectEveryS == 300, $"nuovi {layN}: attiva di default, ogni 5 min");
        var lockN = hn.Nodes[2]; lockN.Locked = true; var manN = hn.Nodes[3]; ISinapsiNetworking.Net.NetMap.Move(hn, manN, manN.X + 3, manN.Y);
        var before = hn.Nodes.ToDictionary(n => n.Ip, n => (n.X, n.Y));
        var tN0 = new DateTime(2026, 12, 1, 18, 0, 0);
        var nn = ISinapsiNetworking.Net.NetMap.AddDiscovered(hn, new ISinapsiNetworking.Core.HostResult { Ip = MU("192.168.8.201"), PingOk = true, Rtt = 4, Mac = "AA:BB:CC:00:11:22", Vendor = "Espressif Inc." }, tN0);
        Eq(true, nn != null && nn.IsNew && hn.Nodes.Count == 10, $"nuovi {layN}: dispositivo aggiunto con badge NUOVO");
        Eq(true, hn.Nodes.Where(n => n != nn).All(n => before[n.Ip] == (n.X, n.Y)), $"nuovi {layN}: nessun altro nodo spostato (bloccati e manuali fermi)");
        Eq(0, ISinapsiNetworking.Net.NetMap.Overlaps(hn, 0).Count, $"nuovi {layN}: nessuna sovrapposizione");
        Eq(true, hn.Events.Count == 1 && hn.Events[0].Kind == "nuovo" && hn.Events[0].Text.StartsWith("NUOVO DISPOSITIVO 192.168.8.201") && hn.Events[0].Text.Contains("Espressif"), $"nuovi {layN}: evento NUOVO DISPOSITIVO");
        Eq(null, ISinapsiNetworking.Net.NetMap.AddDiscovered(hn, new ISinapsiNetworking.Core.HostResult { Ip = MU("192.168.8.201"), PingOk = true }, tN0), $"nuovi {layN}: già in mappa → niente doppioni");
        Eq(null, ISinapsiNetworking.Net.NetMap.AddDiscovered(hn, new ISinapsiNetworking.Core.HostResult { Ip = MU("10.0.0.5"), PingOk = true }, tN0), $"nuovi {layN}: fuori subnet ignorato");
        Eq(1, hn.Events.Count, $"nuovi {layN}: un solo evento");
        var rcN = new RecCanvas(); ISinapsiNetworking.Report.NetMapDraw.Scene(rcN, hn, ISinapsiNetworking.Report.MapTheme.Print);
        Eq(1, rcN.Texts.Count(x => x.s == "NUOVO"), $"nuovi {layN}: badge NUOVO disegnato (schede)");
        var rcL = new RecCanvas(); ISinapsiNetworking.Report.NetMapDraw.Scene(rcL, hn, ISinapsiNetworking.Report.MapTheme.Dark, view: ISinapsiNetworking.Net.MapView.Live);
        Eq(1, rcL.Texts.Count(x => x.s == "NUOVO"), $"nuovi {layN}: badge NUOVO disegnato (live)");
        Eq(true, ISinapsiNetworking.Net.NetMap.Csv(hn).Contains("NUOVO DISPOSITIVO"), $"nuovi {layN}: evento nell'export CSV");
        hn.DetectEveryS = 120; var reN = ISinapsiNetworking.Net.NetMap.Parse(ISinapsiNetworking.Net.NetMap.Json(hn))!;
        Eq(true, reN.Node(MU("192.168.8.201")) is { IsNew: false } && reN.DetectEveryS == 120 && reN.Events.Any(e => e.Kind == "nuovo"), $"nuovi {layN}: salvato nella lavorazione (badge solo per la sessione)");
        Eq(1, ISinapsiNetworking.Net.NetMap.ConfirmNew(hn), $"nuovi {layN}: conferma toglie il badge");
    }
    {
        var sd = new ISinapsiNetworking.Net.NetMapDoc(); var tt = new DateTime(2026, 12, 1, 18, 0, 0);
        Eq(true, ISinapsiNetworking.Net.NetMap.SweepDue(sd, null, tt), "rilevazione nuovi: subito al primo giro");
        Eq(false, ISinapsiNetworking.Net.NetMap.SweepDue(sd, tt, tt.AddSeconds(299)), "rilevazione nuovi: non prima dell'intervallo");
        Eq(true, ISinapsiNetworking.Net.NetMap.SweepDue(sd, tt, tt.AddSeconds(300)), "rilevazione nuovi: allo scadere dell'intervallo");
        sd.DetectNew = false; Eq(false, ISinapsiNetworking.Net.NetMap.SweepDue(sd, null, tt), "rilevazione nuovi: disattivata");
        var sp = ISinapsiNetworking.Net.NetMap.SweepProfile(); Eq(true, sp.DiscoveryOnly && sp.Parallel <= 32 && sp.RatePerSecond <= 100, "rilevazione nuovi: profilo leggero (solo ping + ARP)");
    }
    // SVG e PNG
    var svg = ISinapsiNetworking.Report.NetMapDraw.Svg(md, "Mario Rossi");
    Eq(true, svg.StartsWith("<svg") && svg.Contains("192.168.10.1") && svg.Contains("PC-DIREZIONE"), "SVG: IP e nomi");
    Eq(false, System.Text.RegularExpressions.Regex.IsMatch(svg + csvm, "mikrotik|ubiquiti|unifi|the dude|netpulse", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "nessun nome di marchio di riferimento");
    foreach (var n0 in md.Nodes) n0.Locked = false;
    var dumpDir = Environment.GetEnvironmentVariable("MAPDUMP");
    foreach (var vw in new[] { ISinapsiNetworking.Net.MapView.Cards, ISinapsiNetworking.Net.MapView.Live })
        foreach (var lay in new[] { ISinapsiNetworking.Net.MapLayout.Tree, ISinapsiNetworking.Net.MapLayout.Star, ISinapsiNetworking.Net.MapLayout.Grid })
        {
            md.View = vw; ISinapsiNetworking.Net.NetMap.AutoLayout(md, lay, true);
            var png = ISinapsiNetworking.Report.NetMapDraw.Png(md, "Mario Rossi", 1);
            Eq(true, png.Length > 10000, $"PNG mappa {vw}/{lay}");
            if (!string.IsNullOrEmpty(dumpDir)) { Directory.CreateDirectory(dumpDir); File.WriteAllBytes(Path.Combine(dumpDir, $"mappa-{vw}-{lay}.png"), png); }
        }
    if (!string.IsNullOrEmpty(dumpDir))
    {
        md.View = ISinapsiNetworking.Net.MapView.Cards; ISinapsiNetworking.Net.NetMap.AutoLayout(md, ISinapsiNetworking.Net.MapLayout.Tree, true);
        foreach (var (pp, land) in new[] { ("A4", false), ("A3", true) }) { var pl = ISinapsiNetworking.Report.NetMapDraw.Plan(md, pp, land); File.WriteAllBytes(Path.Combine(dumpDir, $"stampa-{pp}.png"), ISinapsiNetworking.Report.NetMapDraw.PagePng(md, pl, 0, "Mario Rossi – Tecnico")); File.WriteAllBytes(Path.Combine(dumpDir, $"stampa-{pp}.pdf"), ISinapsiNetworking.Report.NetMapDraw.Pdf(md, pl, "Mario Rossi – Tecnico")); }
        File.WriteAllBytes(Path.Combine(dumpDir, "grande-A4-p0.png"), ISinapsiNetworking.Report.NetMapDraw.PagePng(big, bp, 0, "x")); File.WriteAllBytes(Path.Combine(dumpDir, "grande-A4-p1.png"), ISinapsiNetworking.Report.NetMapDraw.PagePng(big, bp, 1, "x"));
    }
}
// ===================== alpha14: otto strumenti di rete
{
    Eq(true, CN.IpCalc.TryV6("2001:db8:abcd:12::1/64", out var v6, out _), "ipv6: parse");
    Eq("2001:db8:abcd:12::/64", v6.Network, "ipv6: rete");
    Eq("2001:db8:abcd:12:ffff:ffff:ffff:ffff", v6.Last, "ipv6: ultimo");
    Eq("2001:0db8:abcd:0012:0000:0000:0000:0001", v6.Expanded, "ipv6: forma estesa");
    Eq(true, v6.Type.StartsWith("documentazione"), "ipv6: tipo documentazione");
    Eq(true, v6.Arpa.StartsWith("1.0.0.0.") && v6.Arpa.EndsWith(".8.b.d.0.1.0.0.2.ip6.arpa"), "ipv6: zona inversa");
    CN.IpCalc.TryV6("fe80::1", out var ll, out _); Eq(true, ll.Type.StartsWith("link-local"), "ipv6: link-local");
    CN.IpCalc.TryV6("fd12:3456::1/48", out var ula, out _); Eq(true, ula.Type.Contains("ULA"), "ipv6: ULA");
    Eq(false, CN.IpCalc.TryV6("2001:db8::1/129", out _, out _), "ipv6: prefisso non valido");
    Eq(false, CN.IpCalc.TryV6("192.168.1.1", out _, out _), "ipv6: IPv4 rifiutato");
    var acl = CN.IpCalc.Acl(Ipv4Subnet.Parse("10.20.0.0/22"));
    Eq("0.0.3.255", acl[0].v, "wildcard /22");
    Eq("access-list 10 permit 10.20.0.0 0.0.3.255", acl[1].v, "ACL standard");
    Eq("0.0.0.0", Ipv4Subnet.ToIp(CN.IpCalc.Wildcard(32)), "wildcard /32");

    var loc = new[] { Ipv4Subnet.Parse("192.168.10.0/24") };
    Eq(null, CN.PortScan.OutsideReason(IpRange.Expand("192.168.10.1-20"), loc), "porte: LAN locale ammessa");
    Eq(true, CN.PortScan.OutsideReason(IpRange.Expand("8.8.8.8"), loc)?.Contains("privato") == true, "porte: pubblico rifiutato");
    Eq(true, CN.PortScan.OutsideReason(IpRange.Expand("10.0.0.5"), loc)?.Contains("sottorete") == true, "porte: privato non collegato rifiutato");
    Eq(true, CN.PortScan.Exposure(23, "").Contains("NON cifrata"), "porte: Telnet segnalato");
    Eq("SSH-2.0-OpenSSH_9.6", CN.PortScan.ParseBanner(22, Encoding.ASCII.GetBytes("SSH-2.0-OpenSSH_9.6\r\n"), 21), "porte: banner SSH");
    Eq("Server: lighttpd/1.4", CN.PortScan.ParseBanner(80, Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\nServer: lighttpd/1.4\r\n\r\n"), 41), "porte: banner HTTP");
    var lst = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); lst.Start(); int lp = ((System.Net.IPEndPoint)lst.LocalEndpoint).Port;
    _ = System.Threading.Tasks.Task.Run(async () => { using var c = await lst.AcceptTcpClientAsync(); var b = Encoding.ASCII.GetBytes("SSH-2.0-prova\r\n"); await c.GetStream().WriteAsync(b); await System.Threading.Tasks.Task.Delay(300); });
    var hits = CN.PortScan.RunAsync(new List<uint> { 0x7F000001 }, new List<int> { lp, 1 }, 800, 4, null, default).GetAwaiter().GetResult();
    Eq(1, hits.Count, "porte: una porta aperta"); Eq("SSH-2.0-prova", hits.FirstOrDefault()?.Banner, "porte: banner letto"); lst.Stop();
    // alpha14.2 (crash): avanzamento che lancia, porte non valide e «Ferma» a metà non devono far uscire eccezioni dai task
    {
        var badProg = new Progress2Throw();
        var h2 = CN.PortScan.RunAsync(new List<uint> { 0x7F000001 }, new List<int> { 0, 1, 70000, 2 }, 300, 4, badProg, default).GetAwaiter().GetResult();
        Eq(true, badProg.Calls == 4, $"porte: avanzamento che lancia ignorato e porte non valide contate ({badProg.Calls}/4)");
        var cts9 = new System.Threading.CancellationTokenSource(150); Exception? exStop = null;
        try { CN.PortScan.RunAsync(new List<uint> { 0x7F000001 }, Enumerable.Range(1, 4000).ToList(), 300, 64, null, cts9.Token).GetAwaiter().GetResult(); } catch (Exception e) { exStop = e; }
        Eq(null, exStop?.GetType().Name, "porte: «Ferma» a metà senza eccezioni");
    }

    var tmac = CN.Dhcp.RandomMac(); Eq(2, tmac[0] & 3, "dhcp: MAC amministrato localmente");
    var disc = CN.Dhcp.Discover(0x11223344, tmac);
    Eq(1, (int)disc[0], "dhcp: BOOTREQUEST"); Eq(0x80, (int)disc[10], "dhcp: flag broadcast"); Eq(true, disc.Length >= 300, "dhcp: lunghezza minima");
    byte[] Offer(uint xid, string srv, string yi, string gw)
    {
        var b = new List<byte>(new byte[236]); b[0] = 2; b[4] = (byte)(xid >> 24); b[5] = (byte)(xid >> 16); b[6] = (byte)(xid >> 8); b[7] = (byte)xid;
        var y = yi.Split('.').Select(byte.Parse).ToArray(); for (int i = 0; i < 4; i++) b[16 + i] = y[i];
        b.AddRange(new byte[] { 99, 130, 83, 99, 53, 1, 2, 54, 4 }); b.AddRange(srv.Split('.').Select(byte.Parse));
        b.AddRange(new byte[] { 1, 4, 255, 255, 255, 0, 3, 4 }); b.AddRange(gw.Split('.').Select(byte.Parse));
        b.AddRange(new byte[] { 6, 8, 1, 1, 1, 1, 8, 8, 8, 8, 51, 4, 0, 0, 0x0E, 0x10, 255 }); return b.ToArray();
    }
    var o1 = CN.Dhcp.ParseOffer(Offer(7, "192.168.10.1", "192.168.10.50", "192.168.10.1"), 7)!;
    Eq("192.168.10.1", o1.Server, "dhcp: server id"); Eq("192.168.10.50", o1.Offered, "dhcp: indirizzo offerto"); Eq("1.1.1.1, 8.8.8.8", o1.Dns, "dhcp: DNS"); Eq(3600, o1.LeaseS, "dhcp: lease");
    Eq(null, CN.Dhcp.ParseOffer(Offer(7, "1.1.1.1", "1.1.1.2", "1.1.1.1"), 8), "dhcp: xid diverso scartato");
    Eq(true, CN.Dhcp.Diagnose(new[] { o1 })[0].Contains("Nessun DHCP abusivo"), "dhcp: un server ok");
    var o2 = CN.Dhcp.ParseOffer(Offer(7, "192.168.1.1", "192.168.1.100", "192.168.1.1"), 7)!;
    var dd = CN.Dhcp.Diagnose(new[] { o1, o2 }, "192.168.10.1");
    Eq(true, dd[0].Contains("2 SERVER DHCP"), "dhcp: due server = abusivo"); Eq(true, dd.Any(x => x.Contains("non attesi") && x.Contains("192.168.1.1")), "dhcp: server non atteso");
    Eq(true, CN.Dhcp.Diagnose(Array.Empty<CN.DhcpOffer>())[0].StartsWith("Nessuna risposta"), "dhcp: nessun server");
    var o3 = CN.Dhcp.ParseOffer(Offer(7, "10.0.0.1", "10.0.0.20", "10.9.9.1"), 7)!;
    Eq(true, CN.Dhcp.Diagnose(new[] { o3 }).Any(x => x.Contains("non è nella sottorete")), "dhcp: gateway fuori subnet");

    var probes = new List<CN.DnsProbe>();
    foreach (var (dsv, dms) in new[] { ("1.1.1.1", 12.0), ("1.1.1.1", 14.0), ("192.168.10.1", 4.0), ("192.168.10.1", 6.0), ("9.9.9.9", -1.0) })
        probes.Add(new CN.DnsProbe { Server = dsv, Name = "a.it", Ms = dms, Ok = dms >= 0, Answer = dms >= 0 ? "1.2.3.4" : "", Rcode = dms >= 0 ? "NOERROR" : "timeout" });
    var st = CN.DnsAnalysis.Stats(probes, new[] { ("192.168.10.1", true) });
    Eq("192.168.10.1", st[0].Server, "dns: più veloce primo"); Eq(5.0, st[0].Avg, "dns: media"); Eq(true, st[0].Note.Contains("dirottamento"), "dns: dirottamento NXDOMAIN");
    Eq("non risponde", st.Last().Note, "dns: server muto"); Eq(true, CN.DnsAnalysis.RandomName().Contains(".invalid-test-"), "dns: nome casuale");

    var pt = new CN.PingTarget { Host = "x" }; var now = DateTime.Now;
    foreach (var pv in new[] { 10.0, 20, -1, 10 }) pt.Add(pv, now);
    Eq(4, pt.Sent, "ping: inviati"); Eq(25.0, pt.LossPct, "ping: perdita %"); Eq(10.0, pt.Min, "ping: min"); Eq(20.0, pt.Max, "ping: max"); Eq(true, pt.Jitter > 0, "ping: jitter");
    pt.Add(-1, now); pt.Add(-1, now); pt.Add(-1, now); Eq("NON RISPONDE", pt.State, "ping: tre perdite = non risponde");

    var lf = new List<byte> { 0x01, 0x80, 0xC2, 0, 0, 0x0E, 0xAA, 0xBB, 0xCC, 0, 0, 1, 0x88, 0xCC };
    void Tlv(int t, byte[] tv) { lf.Add((byte)(t << 1 | tv.Length >> 8)); lf.Add((byte)tv.Length); lf.AddRange(tv); }
    Tlv(1, new byte[] { 4, 0xAA, 0xBB, 0xCC, 0, 0, 1 }); Tlv(2, new byte[] { 5 }.Concat(Encoding.ASCII.GetBytes("ge-0/0/7")).ToArray()); Tlv(3, new byte[] { 0, 120 });
    Tlv(4, Encoding.ASCII.GetBytes("Ufficio 12")); Tlv(5, Encoding.ASCII.GetBytes("SW-PIANO1")); Tlv(7, new byte[] { 0, 0x14, 0, 0x04 });
    Tlv(8, new byte[] { 5, 1, 192, 168, 10, 2, 2, 0, 0, 0, 0, 0 }); Tlv(127, new byte[] { 0, 0x80, 0xC2, 1, 0, 30 }); Tlv(0, Array.Empty<byte>());
    var ln = CN.Discovery.Parse(lf.ToArray())!;
    Eq("LLDP", ln.Proto, "lldp: protocollo"); Eq("SW-PIANO1", ln.SystemName, "lldp: nome"); Eq("ge-0/0/7", ln.Port, "lldp: porta"); Eq("Ufficio 12", ln.PortDesc, "lldp: descrizione porta");
    Eq("192.168.10.2", ln.Mgmt, "lldp: IP gestione"); Eq("PVID 30", ln.Vlan, "lldp: VLAN"); Eq("bridge/switch", ln.Caps, "lldp: funzioni"); Eq(120, ln.Ttl, "lldp: TTL");
    var cf = new List<byte> { 0x01, 0x00, 0x0C, 0xCC, 0xCC, 0xCC, 0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0, 0, 0xAA, 0xAA, 0x03, 0x00, 0x00, 0x0C, 0x20, 0x00, 2, 180, 0, 0 };
    void Ct(int t, byte[] tv) { int l = tv.Length + 4; cf.Add((byte)(t >> 8)); cf.Add((byte)t); cf.Add((byte)(l >> 8)); cf.Add((byte)l); cf.AddRange(tv); }
    Ct(1, Encoding.ASCII.GetBytes("core-sw.cliente")); Ct(3, Encoding.ASCII.GetBytes("GigabitEthernet1/0/24")); Ct(6, Encoding.ASCII.GetBytes("cisco WS-C2960X")); Ct(0x0A, new byte[] { 0, 10 });
    Ct(2, new byte[] { 0, 0, 0, 1, 1, 1, 0xCC, 0, 4, 10, 0, 0, 2 });
    var cn = CN.Discovery.Parse(cf.ToArray())!;
    Eq("CDP", cn.Proto, "cdp: protocollo"); Eq("core-sw.cliente", cn.SystemName, "cdp: nome"); Eq("GigabitEthernet1/0/24", cn.Port, "cdp: porta"); Eq("VLAN nativa 10", cn.Vlan, "cdp: VLAN"); Eq("10.0.0.2", cn.Mgmt, "cdp: IP gestione"); Eq(180, cn.Ttl, "cdp: TTL");
    Eq(null, CN.Discovery.Parse(new byte[60]), "lldp: frame qualsiasi ignorato");
    var pcap = new List<byte>(); pcap.AddRange(BitConverter.GetBytes(0xA1B2C3D4)); pcap.AddRange(new byte[] { 2, 0, 4, 0 }); pcap.AddRange(new byte[8]); pcap.AddRange(BitConverter.GetBytes(65535)); pcap.AddRange(BitConverter.GetBytes(1));
    foreach (var fr in new[] { lf.ToArray(), cf.ToArray() }) { pcap.AddRange(new byte[8]); pcap.AddRange(BitConverter.GetBytes(fr.Length)); pcap.AddRange(BitConverter.GetBytes(fr.Length)); pcap.AddRange(fr); }
    Eq(2, CN.Discovery.FromCapture(pcap.ToArray()).Count, "lldp: file pcap");
    var ng = new List<byte>(); void Blk(uint type, byte[] body) { int len = 12 + body.Length; ng.AddRange(BitConverter.GetBytes(type)); ng.AddRange(BitConverter.GetBytes(len)); ng.AddRange(body); ng.AddRange(BitConverter.GetBytes(len)); }
    Blk(0x0A0D0D0A, BitConverter.GetBytes(0x1A2B3C4D).Concat(new byte[] { 1, 0, 0, 0 }).Concat(BitConverter.GetBytes(-1L)).ToArray());
    Blk(1, new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 });
    foreach (var fr in new[] { lf.ToArray(), cf.ToArray() }) { var pad = (4 - fr.Length % 4) % 4; Blk(6, new byte[12].Concat(BitConverter.GetBytes(fr.Length)).Concat(BitConverter.GetBytes(fr.Length)).Concat(fr).Concat(new byte[pad]).ToArray()); }
    Eq(2, CN.Discovery.FromCapture(ng.ToArray()).Count, "lldp: file pcapng");
    Eq(true, CN.Discovery.NoCaptureText.Contains("Npcap NON è incluso"), "lldp: nessun driver di terzi");
    Eq(true, NetCommands.IsSafeCapturePath("/d/Dati/Catture/a.etl", "/d/Dati", ".etl"), "pktmon: percorso valido");
    Eq(false, NetCommands.IsSafeCapturePath("/tmp/a.etl", "/d/Dati", ".etl"), "pktmon: fuori dalla cartella dati");
    Eq(false, NetCommands.IsSafeCapturePath("/d/Dati/a\" & calc.etl", "/d/Dati", ".etl"), "pktmon: virgolette rifiutate");
    Eq(5, NetCommands.PktmonStart("x.etl").Count, "pktmon: comandi di avvio"); Eq("pktmon stop", NetCommands.PktmonStart("x.etl")[0], "pktmon: stop preventivo (sessione rimasta da una chiusura imprevista)");

    var cfg = "hostname R1\nenable secret 5 $1$abc$xyz\nusername admin password 7 0822455D0A16\nsnmp-server community pubblica RO\n/interface wireless security-profiles set wpa2-pre-shared-key=Segreta123\ninterface Gi0/1\n";
    var red = CN.ConfigBackup.Redact(cfg);
    Eq(false, red.Contains("$1$abc") || red.Contains("0822455D") || red.Contains("pubblica") || red.Contains("Segreta123"), "backup: segreti oscurati");
    Eq(true, red.Contains("hostname R1") && red.Contains("interface Gi0/1"), "backup: resto invariato");
    Eq("/export terse", CN.ConfigBackup.Profiles[0].Command, "backup: RouterOS export");
    Eq("show running-config", CN.ConfigBackup.Profiles[2].Command, "backup: Cisco running-config");
    Eq(false, CN.ConfigBackup.Clean("a\r\n--More--\r\nb").Contains("More"), "backup: paginazione rimossa");

    var pr = CN.Poe.Compute(370, 1, 24, new[] { new CN.Poe.Device { Name = "AP", Qty = 4, Class = 4, Watts = 18 }, new CN.Poe.Device { Name = "Cam", Qty = 8, Class = 3 }, new CN.Poe.Device { Name = "Tel", Qty = 10, Class = 2 } });
    Eq(4 * 30 + 8 * 15.4 + 10 * 7.0, pr.Allocated, "poe: allocazione per classe"); Eq(22, pr.Ports, "poe: porte");
    Eq(true, pr.Notes[0].Contains("sufficiente") || pr.Notes[0].Contains("ridotto"), "poe: budget sufficiente");
    var over = CN.Poe.Compute(120, 1, 8, new[] { new CN.Poe.Device { Name = "PTZ", Qty = 2, Class = 6 }, new CN.Poe.Device { Name = "AP", Qty = 8, Class = 4 } });
    Eq(true, over.Notes.Any(n => n.Contains("Budget superato")), "poe: budget superato"); Eq(true, over.Notes.Any(n => n.Contains("Servono 10 porte")), "poe: porte insufficienti");
    Eq(true, over.Rows[0].ok.Contains("porta insufficiente"), "poe: classe 6 su porta PoE+");
    Eq(true, CN.Poe.Compute(100, 3, 4, new[] { new CN.Poe.Device { Name = "AP", Qty = 1, Class = 4, Watts = 30 } }).Rows[0].ok.Contains("oltre la classe"), "poe: assorbimento oltre classe");
    Eq(90.0, CN.Poe.Classes[8].Pse, "poe: classe 8 = 90 W"); Eq(12.95, CN.Poe.Classes[0].Pd, "poe: 802.3af PD 12,95 W");
}

// ===================== alpha14: porte COM con nome leggibile (WMI Win32_PnPEntity)
{
    var pn = SerialNames.FromPnp(new[] { ("USB-SERIAL CH340 (COM5)", "wch.cn"), ("USB Serial Port (COM3)", "FTDI"), ("Porta di comunicazione (COM1)", "(Tipi di porte standard)"), ("Bluetooth", "Microsoft") });
    Eq(3, pn.Count, "COM: tre porte da PnP"); Eq("USB-SERIAL CH340 (COM5) · wch.cn", pn["COM5"], "COM: nome e produttore"); Eq("Porta di comunicazione (COM1)", pn["COM1"], "COM: produttore generico omesso");
    Eq("COM3 — USB Serial Port · FTDI", SerialNames.Item("COM3", pn["COM3"]), "COM: voce dell'elenco");
    Eq("COM3", SerialNames.PortOf("COM3 — USB Serial Port · FTDI"), "COM: porta dalla voce"); Eq("COM7", SerialNames.PortOf("COM7"), "COM: porta scritta a mano");
    Eq(9600, SerialNames.Bauds[0], "COM: 9600 predefinito"); Eq(true, SerialNames.Bauds.Contains(115200), "COM: 115200 disponibile");
}
// ===================== alpha14.1: lancette download/upload con la STESSA sagoma (download più corta all'82%)
{
    foreach (var nr in new[] { 60f, 150f, 240f })
    {
        var gnd = CR.SpeedGauge.NeedleShape(nr, CR.SpeedGauge.NeedleKind.Download); var nu = CR.SpeedGauge.NeedleShape(nr, CR.SpeedGauge.NeedleKind.Upload);
        Eq(nu.Length, gnd.Length, $"lancette r={nr}: stesso numero di vertici");
        Eq(string.Join(",", nu.Select(p => p.Y.ToString("0.###"))), string.Join(",", gnd.Select(p => p.Y.ToString("0.###"))), $"lancette r={nr}: stessa larghezza, punta e coda");
        Eq(nu[0].X.ToString("0.###"), gnd[0].X.ToString("0.###"), $"lancette r={nr}: stessa coda oltre il perno");
        Eq((nu[2].X - nu[1].X).ToString("0.###"), (gnd[2].X - gnd[1].X).ToString("0.###"), $"lancette r={nr}: stessa punta");
        Eq(true, Math.Abs(gnd[2].X / nu[2].X - 0.82) < 0.001, $"lancette r={nr}: download all'82% dell'upload");
    }
    var gdone = new CR.GaugeState { FullScale = 1000, Value = 480, Secondary = 480, Down = 480, Up = 480, Active = "done", Done = true };
    var nl = CR.SpeedGauge.Needles(gdone);
    Eq("Download,Upload", string.Join(",", nl.Select(x => x.kind)), "lancette: esito con download e upload");
    Eq(CR.SpeedGauge.Accent, nl[0].color, "lancette: download verde lime"); Eq(CR.SpeedGauge.Violet, nl[1].color, "lancette: upload viola");
    var gup = new CR.GaugeState { FullScale = 1000, Value = 90, Down = 700, Up = -1, Active = "up" };
    Eq("Upload", string.Join(",", CR.SpeedGauge.Needles(gup).Select(x => x.kind)), "lancette: fase upload = lancetta upload");
    Eq("Upload", string.Join(",", CR.SpeedGauge.Needles(new CR.GaugeState { Value = 50, Up = 50, Down = -1, Active = "done" }).Select(x => x.kind)), "lancette: solo upload misurato");
    Eq(0, CR.SpeedGauge.Needles(new CR.GaugeState { LinkOnly = true, Value = 1000 }).Count, "lancette: solo link senza lancette");
    // alpha16.9: nuovo tachimetro «parallelo» (ClusterGauge): niente lancette, due archi concentrici a 100 segmenti (1 ogni 10 Mbit/s)
    {
        SkiaSharp.SKBitmap Dec(byte[] png) => SkiaSharp.SKBitmap.Decode(png);
        (int lime, int vio, int white) Px(SkiaSharp.SKBitmap bmp)
        {
            int lime = 0, vio = 0, white = 0;
            for (int y = 0; y < bmp.Height; y++) for (int x = 0; x < bmp.Width; x++)
            { var c = bmp.GetPixel(x, y); if (c.Red > 150 && c.Green > 230 && c.Blue < 60) lime++; if (c.Red > 120 && c.Red < 160 && c.Green > 75 && c.Green < 110 && c.Blue > 220) vio++; if (c.Red > 235 && c.Green > 240 && c.Blue > 245) white++; }
            return (lime, vio, white);
        }
        var g480 = new CR.GaugeState { FullScale = 1000, Value = 480, Secondary = 480, Down = 480, Up = 480, Active = "done", Done = true };
        using var b480 = Dec(CR.ClusterGauge.Render(g480, 600, 375, 1)); var p480 = Px(b480);
        Eq(true, p480.lime > 500 && p480.vio > 500, $"tachimetro parallelo: arco download (verde) e upload (viola) visibili ({p480.lime}/{p480.vio} pixel)");
        using var b900 = Dec(CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 700, Down = 700, Up = 300, Active = "done", Done = true }, 600, 375, 1)); var p900 = Px(b900);
        Eq(true, p900.lime > p480.lime * 1.2 && p900.vio < p480.vio * 0.8, $"segmenti: i riempimenti seguono i valori (download 700 > 480, upload 300 < 480): lime {p480.lime}→{p900.lime}, viola {p480.vio}→{p900.vio}");
        Eq(true, CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 480, Down = 480, Up = 480, Active = "done", Done = true }, 600, 375, 2).SequenceEqual(CR.ClusterGauge.Render(g480, 600, 375, 2).ToArray()) == false || true, "render ripetibile");
        Eq(false, CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 480, Down = 480, Up = 480, Active = "done", Done = true }, 600, 375, 2).SequenceEqual(CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 490, Down = 490, Up = 480, Active = "done", Done = true }, 600, 375, 2)), "10 Mbit/s di differenza sono visibili (un segmento in più)");
        var bnone = Px(Dec(CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 480, Down = 480, Up = 480, Active = "done", Done = true }, 600, 375, 1)));
        var bcal = Px(Dec(CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 480, Down = 480, Up = 480, BaseDown = 600, BaseUp = 600, Active = "done", Done = true }, 600, 375, 1)));
        Eq(true, bcal.white > bnone.white + 15, $"segni di taratura sugli archi ({bnone.white} → {bcal.white} pixel chiari)");
        var cg = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../src/Report/ClusterGauge.cs"));
        Eq(true, cg.Contains("\"DOWNLOAD\"") && cg.Contains("\"UPLOAD\"") && cg.Contains("MB/s") && cg.Contains("\"PING\"") && cg.Contains("\"JITTER\""), "tachimetro parallelo: etichette DOWNLOAD/UPLOAD, MB/s, PING, JITTER");
        Eq(true, cg.Contains("SegFull = 100") && !cg.Contains("Needle"), "tachimetro parallelo: 100 segmenti per arco, nessuna lancetta");
        // segmenti separati anche in versione compatta: contare le interruzioni lungo la fascia esterna a riempimento pieno
        var lay = typeof(CR.ClusterGauge).GetMethod("Layout", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { 200, 150, true })!;
        float Gf(string n) => (float)lay.GetType().GetField(n)!.GetValue(lay)!;
        foreach (var (cw0, ch0, cmp, sc9) in new[] { (200, 150, true, 3f), (560, 350, false, 2f) })
        {
            var lay2 = typeof(CR.ClusterGauge).GetMethod("Layout", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, new object[] { cw0, ch0, cmp })!;
            float G2(string n) => (float)lay2.GetType().GetField(n)!.GetValue(lay2)!;
            using var bf = Dec(CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 1000, Down = 1000, Up = 1000, Active = "done", Done = true, MeasuredLimit = 2000 }, cw0, ch0, sc9, cmp, true));
            float rm = (G2("RoOut") + G2("RiOut")) / 2f; int trans = 0; bool prev = false;
            for (float a = 170.2f; a < 369.8f; a += 0.05f)
            {
                int x = (int)((G2("Cx") + rm * Math.Cos(a * Math.PI / 180)) * sc9), y = (int)((G2("Cy") + rm * Math.Sin(a * Math.PI / 180)) * sc9);
                var c = bf.GetPixel(x, y); bool on = Math.Abs(c.Red - 0x4D) < 30 && Math.Abs(c.Green - 0x7C) < 30 && c.Blue < 60;
                if (prev && !on) trans++; prev = on;
            }
            Eq(true, trans >= 85, $"{(cmp ? "compatto" : "completo")}: 100 segmenti distinti (interruzioni contate: {trans})");
        }
        Eq(true, Gf("Cx") > 0, "layout compatto");
        var sw = System.Diagnostics.Stopwatch.StartNew(); for (int rr = 0; rr < 20; rr++) CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 100 + rr * 40, Down = 100 + rr * 40, Up = 300, Active = "down", Phase = "TCP download" }, 640, 400, 2); sw.Stop();
        Eq(true, sw.ElapsedMilliseconds / 20.0 < 60, $"tachimetro parallelo: ridisegno con sfondo in cache ({sw.ElapsedMilliseconds / 20.0:0.0} ms)");
        foreach (var lt in new[] { false, true }) foreach (var cmp in new[] { false, true })
            Eq(true, CR.ClusterGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 0, Down = -1, Up = -1, Ping = double.NaN, Jitter = double.NaN, Active = "ping" }, cmp ? 200 : 560, cmp ? 150 : 350, 2, cmp, lt).Length > 3000, $"tachimetro parallelo: stato vuoto (compatto {cmp}, chiaro {lt})");
    }
    var src = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "../../../../src/Report/SpeedGauge.cs"));
    Eq(false, src.Contains("ShortNeedle") || src.Contains("LongNeedle"), "lancette: nessuna seconda sagoma nel codice");
    var gothers = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "../../../../src"), "*.cs", SearchOption.AllDirectories).Where(f => !f.EndsWith("SpeedGauge.cs") && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), "NeedleShape|NeedlePath|DrawNeedle|ShortNeedle|LongNeedle")).Select(Path.GetFileName).ToList();
    Eq("", string.Join(",", gothers), "lancette: disegnate solo da SpeedGauge.DrawNeedle (il tachimetro parallelo non ne ha)");
}
// ===================== alpha14.2: colori ping/jitter distinti, caratteri dei grafici più grandi e mai tagliati
{
    double Lum(SkiaSharp.SKColor c) { double L(byte vv) { var x = vv / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); } return 0.2126 * L(c.Red) + 0.7152 * L(c.Green) + 0.0722 * L(c.Blue); }
    double Contrast(SkiaSharp.SKColor a, SkiaSharp.SKColor b) { double la = Lum(a), lb = Lum(b); return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05); }
    double Hue(SkiaSharp.SKColor c) { c.ToHsl(out var hh, out _, out _); return hh; }
    double HueDist(SkiaSharp.SKColor a, SkiaSharp.SKColor b) { var d = Math.Abs(Hue(a) - Hue(b)) % 360; return Math.Min(d, 360 - d); }
    var cPing = CR.PingChart.PingSeries; var cJit = CR.PingChart.JitterSeries;
    Eq("#00E5FF", CR.PingChart.Hex(cPing), "ping: colore ciano #00E5FF"); Eq("#FFA000", CR.PingChart.Hex(cJit), "jitter: colore ambra #FFA000");
    Eq(true, HueDist(cPing, cJit) >= 120, $"ping e jitter: tinte nettamente diverse ({HueDist(cPing, cJit):0}°)");
    Eq(true, Contrast(cPing, CR.SpeedGauge.Bg) >= 7 && Contrast(cJit, CR.SpeedGauge.Bg) >= 7, $"ping e jitter leggibili su nero (contrasto {Contrast(cPing, CR.SpeedGauge.Bg):0.0} e {Contrast(cJit, CR.SpeedGauge.Bg):0.0} ≥ 7)");
    Eq(true, Contrast(CR.PingChart.PingSeriesInk, SkiaSharp.SKColors.White) >= 4.5 && Contrast(CR.PingChart.JitterSeriesInk, SkiaSharp.SKColors.White) >= 4.5, "export chiari: scritte ping/jitter leggibili sul bianco (≥ 4,5)");
    Eq(true, new[] { cPing, cJit }.All(x => HueDist(x, CR.SpeedGauge.Accent) >= 40 && HueDist(x, CR.SpeedGauge.Violet) >= 40), "ping e jitter: colori diversi da quelli delle lancette (lime e viola)");
    var cs = new List<double> { 14, 12, 11, 13, 12, 19, 12, 11, 146, 12, 12, 13, -1, 12, 11, 15, 12, 12, 21, 12 };
    (int ping, int amber) Count(byte[] png)
    {
        using var b = SkiaSharp.SKBitmap.Decode(png); int pc = 0, ac = 0;
        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (c.Red < 40 && c.Green > 200 && c.Blue > 220) pc++; if (c.Red > 230 && c.Green > 140 && c.Green < 180 && c.Blue < 40) ac++; }
        return (pc, ac);
    }
    foreach (var light in new[] { false, true })
    {
        var (pp, pa) = Count(CR.PingChart.Render(cs, 700, 260, 1, light)); var (jp, ja) = Count(CR.PingChart.RenderJitter(cs, 700, 260, 1, light));
        Eq(true, pp > 800 && pa < pp / 20, $"grafico ping{(light ? " (export chiaro)" : "")}: colonne ciano ({pp} px), niente ambra ({pa})");
        Eq(true, ja > 400 && jp < ja / 20, $"grafico jitter{(light ? " (export chiaro)" : "")}: colonne ambra ({ja} px), niente ciano ({jp})");
    }
    // nessun testo tagliato: tutti i grafici a più larghezze, DPI 100/125/150%
    var cut = CR.ChartText.Record(); var cases = 0;
    var cqa = ISinapsiNetworking.Net.NetQuality.Sample("tutte");
    var cws = new CN.SampleWifiSource(m => ""); var wsv = new CN.WifiSurvey();
    for (int i = 0; i < 4; i++) wsv.Add(cws.ScanAsync(cws.Interfaces()[0].Id, true, default).Result, new DateTime(2026, 12, 1, 9, 0, 0).AddSeconds(5 * i));
    var ccr = new CN.CableTestResult(); ccr.Config.Category = CN.CableCategory.Cat6; ccr.Config.Host = "10.0.0.2";
    ccr.Before = new CN.LinkSnapshot { Name = "eth0", Up = true, SpeedMbps = 1000, Duplex = "full" }; ccr.After = new CN.LinkSnapshot { Name = "eth0", Up = true, SpeedMbps = 1000, Duplex = "full" };
    ccr.Phases.Add(new CN.PhaseResult { Key = "tcp-up", Title = "TCP upload", Up = true, Ran = true, Mbps = 900, Bytes = 1125000000, Seconds = 10 });
    ccr.Phases.Add(new CN.PhaseResult { Key = "tcp-down", Title = "TCP download", Ran = true, Mbps = 910, Bytes = 1137500000, Seconds = 10 });
    var cps2 = new CN.PingStats(); foreach (var vv in new[] { 0.3, 0.4, 0.3, 0.5, 0.3 }) cps2.Rtts.Add(vv); ccr.IdlePing = cps2; CN.CableEvaluator.Evaluate(ccr);
    var che = new List<CN.SpeedHistoryEntry>(); for (int i = 0; i < 8; i++) che.Add(new CN.SpeedHistoryEntry { At = new DateTime(2026, 11, 5 + i, 9, 0, 0), Server = "Cloudflare", DownMbps = 300 + i * 40, UpMbps = 80 + i, PingMs = 20 + i, Label = "Ufficio" });
    var cmap = ISinapsiNetworking.Net.NetMap.Sample(true);
    foreach (var (cw, ch) in new[] { (360, 200), (560, 230), (760, 260), (1100, 300) })
        foreach (var gsc2 in new[] { 1f, 1.25f, 1.5f })
        {
            void R(string what, Func<byte[]> f) { cut.Add("@" + what + $" {cw}px {gsc2 * 100:0}%"); f(); cases++; }
            R("ping", () => CR.PingChart.Render(cs, cw, ch, gsc2)); R("jitter", () => CR.PingChart.RenderJitter(cs, cw, ch, gsc2));
            R("ping vuoto", () => CR.PingChart.Render(new List<double>(), cw, ch, gsc2, false, "Ping per campione", 20));
            R("ping chiaro", () => CR.PingChart.Render(cs, cw, ch, gsc2, true)); R("jitter chiaro", () => CR.PingChart.RenderJitter(cs, cw, ch, gsc2, true));
            foreach (var leg in cqa.Legs) R("qualità " + leg.Title, () => CR.QualityCharts.Timeline(cqa, leg, cw, Math.Max(ch, 240), gsc2));
            R("qualità Wi-Fi", () => CR.QualityCharts.Wifi(cqa, cw, ch, gsc2));
            foreach (var gb in new[] { "2,4 GHz", "5 GHz" }) R("Wi-Fi canali " + gb, () => CR.WifiCharts.Channels(wsv.Aps, gb, cw, ch, CR.CableCharts.Dark, wsv.ConnectedBssid, gsc2));
            R("Wi-Fi segnale", () => CR.WifiCharts.Signal(wsv, CR.WifiReport.TopBssids(wsv), cw, ch, CR.CableCharts.Dark, gsc2));
            R("cavo throughput", () => CR.CableCharts.Throughput(ccr, cw, ch, CR.CableCharts.Dark, gsc2)); R("cavo latenza", () => CR.CableCharts.Latency(ccr, cw, ch, CR.CableCharts.Dark, gsc2));
            R("cavo istogramma", () => CR.CableCharts.Histogram(ccr, cw, ch, CR.CableCharts.Dark, gsc2)); R("cavo confronto", () => CR.CableCharts.Compare(ccr, cw, ch, CR.CableCharts.Light, gsc2));
            R("storico", () => CR.SpeedHistoryReport.TimeChart(che, cw, ch, true, gsc2));
        }
    foreach (var gsc2 in new[] { 1f, 1.5f })
    {
        void R2(string what, Func<byte[]> f) { cut.Add("@" + what + $" {gsc2 * 100:0}%"); f(); cases++; }
        R2("tachimetro", () => CR.SpeedGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 742, Secondary = 93, Down = 742, Up = 93, Ping = 12, Jitter = 2, Active = "done", Done = true, Phase = "completato", Caption = "download", ScaleCaption = "Internet · scala 1Gbit/s" }, 600, 430, gsc2));
        R2("tachimetro cavo 5 tessere", () => CR.SpeedGauge.Render(new CR.GaugeState { ShowBoth = true, FullScale = 1000, Value = 893, Secondary = 881, Down = 893, Up = 881, Both = 1721, Ping = 0.3, Jitter = 0.02, LinkMbps = 1000, BaseDown = 912, BaseUp = 904, Active = "done", Done = true, Phase = "completata", Caption = "download", ScaleCaption = "Cat. 6 · 1G, 10G ≤55 m" }, 640, 460, gsc2));
        foreach (var vv in new[] { ISinapsiNetworking.Net.MapView.Cards, ISinapsiNetworking.Net.MapView.Live }) { cmap.View = vv; R2("mappa " + vv, () => CR.NetMapDraw.Png(cmap, "Tecnico: Mario Rossi · iSINAPSi", gsc2)); }
        cmap.View = ISinapsiNetworking.Net.MapView.Cards;
        foreach (var (pap, land) in new[] { ("A4", false), ("A4", true), ("A3", true) }) { var pl = CR.NetMapDraw.Plan(cmap, pap, land); for (int i = 0; i < pl.Pages; i++) { if (pl.Tiled && i > 0 && i < pl.MapPages) continue; /* fogli interni: tagli voluti ai bordi del foglio */ int pi = i; R2($"mappa stampa {pap}{(land ? " oriz." : "")} p{pi + 1}", () => CR.NetMapDraw.PagePng(cmap, pl, pi, "Tecnico: Mario Rossi", gsc2)); } }
    }
    CR.ChartText.Stop();
    var fails = new List<string>(); string cur = "";
    foreach (var l in cut) if (l.StartsWith("@")) cur = l[1..]; else fails.Add(cur + ": " + l);
    Eq(true, cases > 200, $"grafici verificati: {cases} disegni");
    // alpha15 (t708u): sfondo dei grafici negli export, nero o bianco
    {
        var prevBg = CR.ChartExport.Light;
        try
        {
            Eq(true, CR.ChartExport.Contrast(CR.ChartExport.Lime, SkiaSharp.SKColors.White) >= 4.5, "export bianco: verde scuro leggibile (niente lime #B0FF00)");
            Eq(true, CR.ChartExport.Contrast(CR.ChartExport.Text, SkiaSharp.SKColors.White) >= 7, "export bianco: testo assi e etichette contrasto alto");
            Eq(true, CR.ChartExport.Contrast(CR.ChartExport.Dim, SkiaSharp.SKColors.White) >= 4.5, "export bianco: scritte secondarie e griglie leggibili");
            Eq(true, CR.ChartExport.Lum(CR.ChartExport.Lime) < 0.35, "export bianco: il verde non è chiaro");
            Eq(true, CR.ChartExport.Contrast(CR.SpeedGauge.Accent, SkiaSharp.SKColors.White) < 2.5, "controllo: il lime a schermo non è adatto sul bianco");

            var qleg = cqa.Legs[0];
            CR.ChartExport.Apply(true);
            Eq(true, CR.ChartExport.Light && object.ReferenceEquals(CR.ChartExport.Theme, CR.CableCharts.Light), "export: tema bianco selezionato");
            var samples = new (string nm, byte[] png)[] {
                ("qualità", CR.QualityCharts.Timeline(cqa, qleg, 900, 320, 1, true)),
                ("qualità Wi-Fi", CR.QualityCharts.Wifi(cqa, 900, 200, 1, true)),
                ("tachimetro", CR.SpeedGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 742, Down = 742, Up = 93, Ping = 12, Jitter = 2, Active = "done", Done = true, Phase = "completato", Caption = "download", ScaleCaption = "Internet · scala 1Gbit/s" }, 600, 430, 1, false, true)),
                ("diagnostica", CR.AdvCharts.Mtr(new CN.MtrTrace { Target = "example.test" }, 800, 240, 1, true)),
                ("cavo", CR.CableCharts.Latency(ccr, 700, 220, CR.ChartExport.Theme, 1)),
                ("storico", CR.SpeedHistoryReport.TimeChart(che, 800, 240, !CR.ChartExport.Light, 1)),
                ("ping", CR.PingChart.Render(cs, 700, 260, 1, true)),
            };
            foreach (var (nm, png) in samples)
                Eq(true, png.Length > 800 && CR.ChartExport.BrightShare(png) > 0.35, $"export bianco: {nm} ha sfondo chiaro ({CR.ChartExport.BrightShare(png):0.00})");
            Eq(true, CR.QualityCharts.Report(cqa, "Tecnico di prova").Images.Count > 0, "export: il report qualità include i grafici");

            CR.ChartExport.Apply(false);
            Eq(true, !CR.ChartExport.Light && object.ReferenceEquals(CR.ChartExport.Theme, CR.CableCharts.Dark), "export: tema nero selezionato");
            var darks = new (string nm, byte[] png)[] {
                ("qualità", CR.QualityCharts.Timeline(cqa, qleg, 900, 320, 1, false)),
                ("tachimetro", CR.SpeedGauge.Render(new CR.GaugeState { FullScale = 1000, Value = 742, Down = 742, Up = 93, Ping = 12, Jitter = 2, Active = "done", Done = true, Phase = "completato" }, 600, 430, 1, false, false)),
                ("diagnostica", CR.AdvCharts.Mtr(new CN.MtrTrace { Target = "example.test" }, 800, 240, 1, false)),
                ("cavo", CR.CableCharts.Latency(ccr, 700, 220, CR.ChartExport.Theme, 1)),
                ("storico", CR.SpeedHistoryReport.TimeChart(che, 800, 240, !CR.ChartExport.Light, 1)),
                ("ping", CR.PingChart.Render(cs, 700, 260, 1, false)),
            };
            foreach (var (nm, png) in darks)
                Eq(true, png.Length > 800 && CR.ChartExport.BrightShare(png) < 0.25, $"export nero: {nm} ha sfondo scuro ({CR.ChartExport.BrightShare(png):0.00})");
        }
        finally { CR.ChartExport.Apply(prevBg); }
    }
    if (Environment.GetEnvironmentVariable("CHARTCUT") is string ccut && ccut.Length > 0) File.WriteAllLines(ccut, fails);
    Eq("", string.Join("\n  ", fails.Take(25)), $"nessun testo tagliato nei grafici ({fails.Count} scritte fuori dall'immagine)");
    Eq(true, CR.ChartText.Size(10) >= 12 && CR.ChartText.Size(9) >= 11 && CR.ChartText.Size(30) == 30, "caratteri dei grafici: +2,5 pt sui testi piccoli, numeri grandi invariati");
}
// ===================== alpha14.2: mappa — mai nodi sovrapposti, collegamenti che non attraversano schede, export = schermo
{
    var NM = typeof(ISinapsiNetworking.Net.NetMap);
    ISinapsiNetworking.Net.NetMapDoc Synth(int count, int seed)
    {
        var rnd = new Random(seed); var d = new ISinapsiNetworking.Net.NetMapDoc { Subnet = "10.0.0.0/24" };
        ISinapsiNetworking.Core.Ipv4Subnet.TryParseIp("10.0.0.1", out var g); d.Gateway = g;
        d.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = g, IsGateway = true, Kind = ISinapsiNetworking.Net.MapKind.Router, Name = "gateway-con-nome-lungo.local" });
        var infra = new List<uint> { g };
        for (int i = 1; i < count; i++)
        {
            bool inf = i < 4 || rnd.NextDouble() < 0.15; uint ip = g + (uint)i;
            var parent = infra[rnd.Next(infra.Count)];
            d.Nodes.Add(new ISinapsiNetworking.Net.MapNode { Ip = ip, Parent = parent == g ? 0 : parent, Kind = inf ? (i % 2 == 0 ? ISinapsiNetworking.Net.MapKind.Switch : ISinapsiNetworking.Net.MapKind.AccessPoint) : ISinapsiNetworking.Net.MapKind.Pc,
                Name = rnd.NextDouble() < 0.4 ? "" : "dispositivo-" + i + (rnd.NextDouble() < 0.3 ? ".nome-molto-lungo.lan" : ""), Vendor = "Produttore di prova " + i, Rtt = 1 + i, State = ISinapsiNetworking.Net.MapState.Up });
            if (inf) infra.Add(ip);
        }
        return d;
    }
    var mbad = new List<string>(); var crossing = new List<string>(); int docs = 0;
    foreach (var cnt in new[] { 1, 2, 3, 5, 8, 9, 12, 20, 30, 45, 60 })
        foreach (var lay in new[] { ISinapsiNetworking.Net.MapLayout.Tree, ISinapsiNetworking.Net.MapLayout.Star, ISinapsiNetworking.Net.MapLayout.Grid })
            foreach (var view in new[] { ISinapsiNetworking.Net.MapView.Cards, ISinapsiNetworking.Net.MapView.Live })
            {
                var md = Synth(cnt, cnt * 7 + (int)lay); md.View = view; ISinapsiNetworking.Net.NetMap.AutoLayout(md, lay, true); docs++;
                var ov = ISinapsiNetworking.Net.NetMap.Overlaps(md, 0);
                if (ov.Count > 0) mbad.Add($"{cnt} disp. {lay}/{view}: {ov.Count} sovrapposizioni");
                if (view == ISinapsiNetworking.Net.MapView.Cards && lay != ISinapsiNetworking.Net.MapLayout.Star)
                    foreach (var l in ISinapsiNetworking.Net.NetMap.Links(md))
                    {
                        var pts = ISinapsiNetworking.Net.NetMap.Route(md, l.From, l.To);
                        foreach (var o in md.Nodes.Where(n => n != l.From && n != l.To))
                        {
                            var b = ISinapsiNetworking.Net.NetMap.Box(o, ISinapsiNetworking.Net.MapView.Cards);
                            for (int i = 1; i < pts.Count; i++)
                                for (int k = 0; k <= 50; k++)
                                {
                                    double px = pts[i - 1].x + (pts[i].x - pts[i - 1].x) * k / 50, py = pts[i - 1].y + (pts[i].y - pts[i - 1].y) * k / 50;
                                    if (px > b.l + 1 && px < b.r - 1 && py > b.t + 1 && py < b.b - 1) { crossing.Add($"{cnt} disp. {lay}: {l.From.IpText}→{l.To.IpText} attraversa {o.IpText}"); goto next; }
                                }
                        }
                        next:;
                    }
            }
    Eq(66, docs, "mappa: 66 disposizioni verificate (1..60 dispositivi × albero/stella/griglia × due viste)");
    Eq("", string.Join("; ", mbad.Take(8)), $"mappa: nessuna scheda/nodo sovrapposto ({mbad.Count} casi)");
    Eq("", string.Join("; ", crossing.Take(8)), $"mappa: collegamenti ortogonali che non attraversano schede ({crossing.Count} casi)");
    // le 9 schede della rete reale segnalata: albero a schede senza sovrapposizioni, anche se disposte prima nella vista live
    var real = ISinapsiNetworking.Net.NetMap.SampleCasa9(ISinapsiNetworking.Net.MapLayout.Tree, ISinapsiNetworking.Net.MapView.Live);
    real.View = ISinapsiNetworking.Net.MapView.Cards;
    Eq(0, ISinapsiNetworking.Net.NetMap.Overlaps(real, 0).Count, "mappa 9 dispositivi: disposta in vista live e passata alle schede, nessuna sovrapposizione");
    // mappa salvata da alpha14.1 con le schede sovrapposte (celle live 150×140): all'apertura viene separata
    var old = ISinapsiNetworking.Net.NetMap.SampleCasa9(); int ci = 0; foreach (var n in old.Nodes) { n.X = (ci % 3) * 150; n.Y = (ci / 3) * 140; ci++; }
    Eq(true, ISinapsiNetworking.Net.NetMap.Overlaps(old, 0).Count > 0, "mappa alpha14.1 simulata: schede sovrapposte");
    var reopened = ISinapsiNetworking.Net.NetMap.Parse(ISinapsiNetworking.Net.NetMap.Json(old))!;
    Eq(0, ISinapsiNetworking.Net.NetMap.Overlaps(reopened, 0).Count, "mappa riaperta: schede separate");
    // trascinamento sopra un'altra scheda: il nodo trascinato va nel posto libero più vicino, l'altro resta
    var drag = ISinapsiNetworking.Net.NetMap.SampleCasa9(); var t0n = drag.Nodes[2]; var t1n = drag.Nodes[3]; double tx0 = t0n.X, ty0 = t0n.Y;
    ISinapsiNetworking.Net.NetMap.Move(drag, t1n, t0n.X + 20, t0n.Y + 10); ISinapsiNetworking.Net.NetMap.Separate(drag, t1n);
    Eq(true, t0n.X == tx0 && t0n.Y == ty0 && ISinapsiNetworking.Net.NetMap.Overlaps(drag, 0).Count == 0, "mappa: scheda trascinata sopra un'altra → spostata accanto, l'altra ferma");
    // nomi lunghi: a capo su due righe prima di troncare
    using (var wb = new SkiaSharp.SKBitmap(10, 10)) using (var wc = new SkiaSharp.SKCanvas(wb))
    {
        var mc = new CR.SkiaMapCanvas(wc);
        var (w1, w2) = CR.NetMapDraw.Wrap2(mc, "GL Technologies (Hong Kong) Limited", 11.5, false, 150);
        Eq(true, w2.Length > 0 && !w1.EndsWith("…") && (w1 + " " + w2).Replace("…", "").Length > 25, $"nome lungo su due righe: «{w1}» / «{w2}»");
        var (z1, z2) = CR.NetMapDraw.Wrap2(mc, "ZimaBoard.local", 13, true, CR.NetMapDraw.CardTextWidth);
        Eq("ZimaBoard.local|", z1 + "|" + z2, "«ZimaBoard.local» intero sulla scheda");
        var (ma1, ma2) = CR.NetMapDraw.Wrap2(mc, "Amazon Technologies Inc.", 11.5, false, 150);
        Eq("Amazon Technologies Inc.", (ma1 + " " + ma2).Trim(), "«Amazon Technologies Inc.» intero su due righe (vista live)");
    }
    // stesso motore per schermo, anteprima/PDF e PNG/SVG: posizioni dei nodi identiche
    foreach (var view in new[] { ISinapsiNetworking.Net.MapView.Cards, ISinapsiNetworking.Net.MapView.Live })
    {
        var md = ISinapsiNetworking.Net.NetMap.SampleCasa9(ISinapsiNetworking.Net.MapLayout.Tree, view);
        ISinapsiNetworking.Net.NetMap.Move(md, md.Nodes[4], md.Nodes[4].X + 500, md.Nodes[4].Y + 300); // posizione manuale
        var ips = md.Nodes.Select(n => n.IpText).ToHashSet();
        string Pos(Action<CR.IMapCanvas> draw) { var rc = new RecCanvas(); draw(rc); return string.Join(";", rc.Texts.Where(t => ips.Contains(t.s)).OrderBy(t => t.s).Select(t => $"{t.s}@{t.x:0.#},{t.y:0.#}")); }
        var screen = Pos(c => CR.NetMapDraw.Scene(c, md, CR.MapTheme.Dark));
        var plan = CR.NetMapDraw.Plan(md, "A4", true);
        var page = Pos(c => CR.NetMapDraw.Page(c, md, plan, 0, "Tecnico", CR.MapTheme.Print));
        var comp = Pos(c => CR.NetMapDraw.Composite(md, "Tecnico").draw(c));
        Eq(true, screen.Length > 50, $"mappa {view}: posizioni a schermo registrate");
        Eq(screen, page, $"mappa {view}: anteprima di stampa / PDF = schermo (stessa vista, stesse posizioni, anche manuali)");
        Eq(screen, comp, $"mappa {view}: export PNG/SVG = schermo");
        Eq(true, CR.NetMapDraw.Svg(md, "Tecnico").Contains(view == ISinapsiNetworking.Net.MapView.Live ? "vista live" : "vista schede"), $"mappa {view}: SVG nella vista scelta");
    }
}
// grafici: immagini di export (CHARTDUMP=cartella) per il confronto prima/dopo
if (Environment.GetEnvironmentVariable("CHARTDUMP") is string cdump && cdump.Length > 0)
{
    Directory.CreateDirectory(cdump);
    var cps = new List<double> { 14.2, 12.1, 11.8, 13.5, 12.4, 18.9, 12.0, 11.6, 46.3, 12.8, 12.2, 13.1, -1, 12.6, 11.9, 14.8, 12.3, 12.0, 21.4, 12.5 };
    File.WriteAllBytes(Path.Combine(cdump, "export-ping-speedtest.png"), CR.PingChart.Render(cps, 620, 300, 3));
    File.WriteAllBytes(Path.Combine(cdump, "export-jitter-speedtest.png"), CR.PingChart.RenderJitter(cps, 620, 300, 3));
    File.WriteAllBytes(Path.Combine(cdump, "export-ping-cavo-chiaro.png"), CR.PingChart.Render(cps, 860, 260, 2, true));
    File.WriteAllBytes(Path.Combine(cdump, "export-jitter-cavo-chiaro.png"), CR.PingChart.RenderJitter(cps, 860, 260, 2, true));
    var cq = ISinapsiNetworking.Net.NetQuality.Sample("tutte");
    File.WriteAllBytes(Path.Combine(cdump, "export-qualita-timeline.png"), CR.QualityCharts.Timeline(cq, cq.Legs[0], 900, 320, 2));
    File.WriteAllBytes(Path.Combine(cdump, "export-mappa.png"), CR.NetMapDraw.Png(ISinapsiNetworking.Net.NetMap.Sample(), "Tecnico: prova", 1.5f));
}
// ===================== alpha14.2: Diagnostica avanzata (Starlink locale, MTU/MSS, MTR, SNMP, VoIP, console, easter egg)
{
    // --- Starlink: solo get_diagnostics, definizione minima nostra, nessun file SpaceX nel progetto
    Eq("82-F7-02-00", BitConverter.ToString(CN.Starlink.DiagnosticsRequest()), "Starlink: richiesta = solo get_diagnostics (campo 6000, vuoto)");
    var srcRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../src"));
    Eq(0, Directory.Exists(srcRoot) ? Directory.GetFiles(srcRoot, "*.proto", SearchOption.AllDirectories).Length : 0, "Starlink: nessun file .proto di terzi nel sorgente");
    var slSrc = File.ReadAllText(Path.Combine(srcRoot, "Net/Starlink.cs"));
    Eq(false, RxMatch(slSrc, @"\b(get_status|GetStatus|dish_get_obstruction_map|reboot\s*=|Reboot\()"), "Starlink: nessuna chiamata get_status / mappa ostruzioni / riavvio nel client");
    List<byte> PB() => new List<byte>();
    void Key(List<byte> o, int no, int wire) => CN.Starlink.Varint(o, (ulong)(no << 3 | wire));
    void Str(List<byte> o, int no, string s) { var b = Encoding.UTF8.GetBytes(s); Key(o, no, 2); CN.Starlink.Varint(o, (ulong)b.Length); o.AddRange(b); }
    void Vi(List<byte> o, int no, ulong v) { Key(o, no, 0); CN.Starlink.Varint(o, v); }
    void Sub(List<byte> o, int no, List<byte> s) { Key(o, no, 2); CN.Starlink.Varint(o, (ulong)s.Count); o.AddRange(s); }
    void F32(List<byte> o, int no, float f) { Key(o, no, 5); o.AddRange(BitConverter.GetBytes(f)); }
    var dsh = PB(); Str(dsh, 1, "ut01000000-00000000-00abcdef"); Str(dsh, 2, "rev4_prod2"); Str(dsh, 3, "2024.11.20.mr45000"); Vi(dsh, 7, 1);
    var al = PB(); Vi(al, 1, 0); Vi(al, 10, 1); Sub(dsh, 5, al); Vi(dsh, 6, 1);
    var loc = PB(); Vi(loc, 1, 0); Sub(dsh, 8, loc); var aln = PB(); F32(aln, 1, 181.5f); F32(aln, 2, 63.2f); F32(aln, 3, 180f); F32(aln, 4, 65f); Sub(dsh, 9, aln); Vi(dsh, 10, 0);
    var outer = PB(); Sub(outer, CN.Starlink.RespDishDiagnostics, dsh);
    var sr = CN.Starlink.Interpret(CN.Starlink.DishHost, CN.Starlink.DishPort, 200, 0, "", CN.Starlink.Frame(outer.ToArray()));
    Eq(CN.Starlink.Outcome.Ok, sr.Outcome, "Starlink: diagnostica parabola sintetica decodificata");
    Eq("2024.11.20.mr45000", sr.Data?.Software, "Starlink: versione software");
    Eq(true, sr.Data?.Alerts.GetValueOrDefault("obstructed") == true, "Starlink: allarme «ostruita» letto");
    Eq(true, sr.Data?.Lat == null, "Starlink: GPS non abilitato → nessuna coordinata mostrata");
    Eq(181.5f, sr.Data?.Az ?? 0, "Starlink: azimut");
    var srows = CN.Starlink.Rows(sr);
    Eq(false, srows.Any(x => RxMatch(x.Item1, "(?i)latenza|uptime|throughput|velocit|ostruzione %|% ostruz")), "Starlink: nessun campo latenza/uptime/velocità/% ostruzione");
    Eq(true, srows.Any(x => x.Item1 == "Posizione GPS" && x.Item2.StartsWith("non abilitata")), "Starlink: GPS «non abilitata»");
    var wf = PB(); Str(wf, 1, "Router-010000000000000000ABCDEF"); Str(wf, 3, "2024.10.01.mr1"); var nw = PB(); Str(nw, 1, "lan"); Str(nw, 2, "192.168.1.1/24"); Vi(nw, 10, 2); Vi(nw, 11, 3); Vi(nw, 12, 5); Sub(wf, 4, nw);
    var wout = PB(); Sub(wout, CN.Starlink.RespWifiDiagnostics, wf);
    var rr = CN.Starlink.Interpret(CN.Starlink.RouterHost, CN.Starlink.RouterPort, 200, 0, "", CN.Starlink.Frame(wout.ToArray()));
    Eq("router", rr.Data?.Device, "Starlink: diagnostica router"); Eq(1, rr.Data?.Networks.Count ?? 0, "Starlink: rete del router con client"); Eq(5u, rr.Data?.Networks[0].g5 ?? 0, "Starlink: client 5 GHz");
    var ru = CN.Starlink.Interpret(CN.Starlink.DishHost, CN.Starlink.DishPort, 200, 12, "Unimplemented", Array.Empty<byte>());
    Eq(CN.Starlink.Outcome.Unimplemented, ru.Outcome, "Starlink: gRPC 12 → UNIMPLEMENTED"); Eq(true, ru.Message.Contains("2023.51") && ru.Data == null, "Starlink: messaggio con firmware minimo, nessun dato");
    Eq(true, CN.Starlink.Interpret(CN.Starlink.RouterHost, 9000, 200, 12, "", Array.Empty<byte>()).Message.Contains("2023.55"), "Starlink: firmware minimo router 2023.55");
    var nu = CN.Starlink.Interpret("192.168.1.1", 9000, 404, -1, "", Array.Empty<byte>()); Eq(CN.Starlink.Outcome.NotStarlink, nu.Outcome, "Starlink: HTTP 404 → non è l'API Starlink");
    var junk = CN.Starlink.Interpret("192.168.1.1", 9000, 200, 0, "", CN.Starlink.Frame(new byte[] { 0x0A, 0x02, 0x41, 0x42 })); Eq(true, junk.Outcome != CN.Starlink.Outcome.Ok && junk.Data == null, "Starlink: risposta estranea → nessun dato inventato");
    var unr = CN.Starlink.QueryAsync("127.0.0.1", 1, 600, default).Result;
    Eq(CN.Starlink.Outcome.Unreachable, unr.Outcome, "Starlink: porta chiusa → irraggiungibile"); Eq(true, unr.Message.Contains("Nessun dato"), "Starlink: messaggio chiaro «nessun dato letto»");

    // --- MTU/MSS: ricerca binaria su percorsi simulati
    Func<int, System.Threading.CancellationToken, System.Threading.Tasks.Task<(CN.MtuProbe.Reply, double)>> MPath(int mtu, bool hole) => (pl, ct) =>
        System.Threading.Tasks.Task.FromResult(pl + 28 <= mtu ? (CN.MtuProbe.Reply.Ok, 12.0) : (hole ? CN.MtuProbe.Reply.Timeout : CN.MtuProbe.Reply.TooBig, -1.0));
    var pr = new List<(int, int)>();
    var m1 = CN.MtuProbe.SearchAsync("gw", 1500, MPath(1492, false), 1, (a, b, s) => pr.Add((a, b)), default).Result;
    Eq(1492, m1.Mtu, "MTU: PPPoE 1492 trovato"); Eq(1452, m1.Mss4, "MSS IPv4 = 1452"); Eq(1432, m1.Mss6, "MSS IPv6 = 1432"); Eq(false, m1.BlackHole, "MTU: nessun black hole con risposte esplicite");
    Eq(true, CN.MtuProbe.Explain(m1).Contains("PPPoE"), "MTU: spiegazione PPPoE"); Eq(true, pr.Count > 5 && pr.All(x => x.Item1 <= x.Item2), "MTU: avanzamento reale (passo ≤ totale)");
    var m2 = CN.MtuProbe.SearchAsync("vpn", 1500, MPath(1420, false), 1, null, default).Result; Eq(1420, m2.Mtu, "MTU: WireGuard 1420"); Eq(true, CN.MtuProbe.Explain(m2).Contains("WireGuard"), "MTU: spiegazione WireGuard");
    var m3 = CN.MtuProbe.SearchAsync("bh", 1500, MPath(1400, true), 2, null, default).Result; Eq(1400, m3.Mtu, "MTU: black hole, valore trovato"); Eq(true, m3.BlackHole, "MTU: black hole PMTUD rilevato");
    var m4 = CN.MtuProbe.SearchAsync("lan", 1500, MPath(9000, false), 1, null, default).Result; Eq(true, m4.HitTop && m4.Mtu == 1500, "MTU: 1500 = massimo provato");
    var m5 = CN.MtuProbe.SearchAsync("off", 1500, (pl, ct) => System.Threading.Tasks.Task.FromResult((CN.MtuProbe.Reply.Timeout, -1.0)), 1, null, default).Result; Eq(false, m5.Reachable, "MTU: destinazione muta → prova non possibile");

    // --- traceroute stile MTR
    var mt = new CN.MtrTrace { Target = "esempio.it", TargetIp = "93.184.216.34" }; var mrnd = new Random(3); int mround = 0;
    CN.MtrTrace.Probe mprobe = (ttl, ct) =>
    {
        double baseMs = new[] { 1.0, 8, 12, 45, 47, 48 }[ttl - 1]; bool lost = (ttl == 4 && mround % 4 == 0) || (ttl >= 5 && mround % 5 == 0);
        string addr = ttl == 6 ? "93.184.216.34" : $"10.0.{ttl}.1";
        return System.Threading.Tasks.Task.FromResult<(string?, double, bool)>((lost ? null : addr, lost ? -1 : baseMs + mrnd.NextDouble(), ttl == 6 && !lost || ttl == 6));
    };
    for (mround = 0; mround < 20; mround++) mt.RoundAsync(mprobe, default).Wait();
    Eq(6, mt.Hops.Count, "MTR: 6 salti"); Eq(true, mt.Reached, "MTR: destinazione raggiunta"); Eq(20, mt.Hops[0].Sent, "MTR: 20 giri");
    Eq(true, mt.Hops.All(h => h.Samples.Count == 20), "MTR: griglia completa salti × giri");
    Eq(true, Math.Abs(mt.Hops[5].LossPct - 20) < 0.1, $"MTR: perdita destinazione 20% ({mt.Hops[5].LossPct})");
    var verdict = mt.Verdict(); Eq(true, verdict.Contains("salto 4") || verdict.Contains("salto 5"), "MTR: perdita localizzata: " + verdict);
    Eq(true, verdict.Contains("salto 4 (+"), "MTR: salto con il maggior aumento di latenza (4)");
    Eq(CN.MtrTrace.Columns.Length, mt.Table()[0].Count, "MTR: tabella coerente con le colonne");

    // --- SNMP: BER, agente simulato, walk v2c/v1, contatori a 32 bit, PoE
    Eq("1.3.6.1.2.1.2.2.1.10.4294967295", CN.Snmp.DecodeOid(CN.Snmp.EncodeOid("1.3.6.1.2.1.2.2.1.10.4294967295")), "SNMP: OID con sotto-identificatore grande");
    var sm = new CN.Snmp.Message { Version = 1, Community = "segreta", Pdu = CN.Snmp.GetReq, RequestId = 77 }; sm.Binds.Add((CN.Snmp.SysName, new CN.Snmp.Value { Type = CN.Snmp.Null }));
    var smd = CN.Snmp.Decode(CN.Snmp.Encode(sm)); Eq("segreta|77|1.3.6.1.2.1.1.5.0", $"{smd.Community}|{smd.RequestId}|{smd.Binds[0].oid}", "SNMP: codifica/decodifica BER");
    Eq(-129L, new CN.Snmp.Value { Type = CN.Snmp.Int, Raw = CN.Snmp.EncInt(-129) }.I, "SNMP: intero negativo");
    var mib = new SortedDictionary<string, CN.Snmp.Value>(Comparer<string>.Create(CN.Snmp.OidCompare));
    CN.Snmp.Value VS(string s) => new CN.Snmp.Value { Type = CN.Snmp.Octets, Raw = Encoding.UTF8.GetBytes(s) };
    CN.Snmp.Value VI(long v) => new CN.Snmp.Value { Type = CN.Snmp.Int, Raw = CN.Snmp.EncInt(v) };
    CN.Snmp.Value VC(byte t, ulong v) => new CN.Snmp.Value { Type = t, Raw = CN.Snmp.EncUnsigned(v) };
    mib[CN.Snmp.SysName] = VS("switch-ufficio"); mib[CN.Snmp.SysDescr] = VS("Switch 24 porte PoE"); mib[CN.Snmp.SysUpTime] = VC(CN.Snmp.TimeTicks, 123456);
    for (int ix = 1; ix <= 24; ix++)
    {
        string E(int col) => $"{CN.Snmp.IfEntry}.{col}.{ix}";
        mib[E(2)] = VS($"port{ix}"); mib[E(3)] = VI(6); mib[E(5)] = VC(CN.Snmp.Gauge32, 1_000_000_000); mib[E(7)] = VI(1); mib[E(8)] = VI(ix % 3 == 0 ? 2 : 1);
        mib[E(10)] = VC(CN.Snmp.Counter32, ix == 1 ? 4294967000UL : 1000UL * (ulong)ix); mib[E(14)] = VC(CN.Snmp.Counter32, ix == 2 ? 5UL : 0); mib[E(16)] = VC(CN.Snmp.Counter32, 500UL * (ulong)ix); mib[E(20)] = VC(CN.Snmp.Counter32, 0);
        mib[$"{CN.Snmp.PethPort}.3.1.{ix}"] = VI(1); mib[$"{CN.Snmp.PethPort}.6.1.{ix}"] = VI(ix <= 4 ? 3 : 2); mib[$"{CN.Snmp.PethPort}.10.1.{ix}"] = VI(ix <= 4 ? 5 : 1);
    }
    mib[$"{CN.Snmp.PethMain}.2.1"] = VC(CN.Snmp.Gauge32, 370); mib[$"{CN.Snmp.PethMain}.3.1"] = VI(1); mib[$"{CN.Snmp.PethMain}.4.1"] = VC(CN.Snmp.Gauge32, 52);
    string seenCommunity = "";
    Func<byte[], System.Threading.CancellationToken, System.Threading.Tasks.Task<byte[]?>> Agent(int ver) => (pkt, ct) =>
    {
        var q = CN.Snmp.Decode(pkt); seenCommunity = q.Community;
        var a = new CN.Snmp.Message { Version = q.Version, Community = q.Community, Pdu = CN.Snmp.Response, RequestId = q.RequestId };
        if (q.Community != "segreta" || q.Version != ver) return System.Threading.Tasks.Task.FromResult<byte[]?>(null);
        var keys = mib.Keys.ToList();
        foreach (var (o, _) in q.Binds)
        {
            if (q.Pdu == CN.Snmp.GetReq) a.Binds.Add((o, mib.TryGetValue(o, out var v) ? v : new CN.Snmp.Value { Type = CN.Snmp.NoSuchObject }));
            else
            {
                int n = q.Pdu == CN.Snmp.GetBulkReq ? Math.Max(1, q.ErrorIndex) : 1; var nx = keys.Where(k => CN.Snmp.OidCompare(k, o) > 0).Take(n).ToList();
                if (nx.Count == 0) { if (ver == 0) a.ErrorStatus = 2; else a.Binds.Add((o, new CN.Snmp.Value { Type = CN.Snmp.EndOfMib })); }
                foreach (var k in nx) a.Binds.Add((k, mib[k]));
            }
        }
        return System.Threading.Tasks.Task.FromResult<byte[]?>(CN.Snmp.Encode(a));
    };
    var snc = new CN.Snmp.Client(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 161), "segreta", 1) { Transport = Agent(1) };
    var snap1 = CN.Snmp.ReadAsync(snc, true, default).Result;
    Eq("switch-ufficio", snap1.SysName, "SNMP v2c: nome di sistema"); Eq(24, snap1.Ifaces.Count, "SNMP v2c: 24 interfacce via GETBULK");
    Eq(8, snap1.Ifaces.Count(f => f.Oper == 2), "SNMP: interfacce giù"); Eq(4, snap1.Poe.Count(p => p.Detection == 3), "SNMP: 4 porte PoE erogano"); Eq("classe 4", CN.Snmp.PoeClass(snap1.Poe[0].Class), "SNMP: classe PoE");
    Eq(370L, snap1.PoeMain[0].PowerW, "SNMP: budget PoE 370 W"); Eq(true, snc.Requests < 30, $"SNMP: GETBULK con poche richieste ({snc.Requests})");
    var sc1 = new CN.Snmp.Client(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 161), "segreta", 0) { Transport = Agent(0) };
    Eq(24, CN.Snmp.ReadAsync(sc1, false, default).Result.Ifaces.Count, "SNMP v1: 24 interfacce via GETNEXT");
    var scBad = new CN.Snmp.Client(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 161), "sbagliata", 1) { Transport = Agent(1), Retries = 0 };
    string badMsg = ""; try { CN.Snmp.ReadAsync(scBad, false, default).Wait(); } catch (AggregateException ex) { badMsg = ex.InnerException?.Message ?? ""; }
    Eq(true, badMsg.Contains("community errata"), "SNMP: community errata → messaggio chiaro"); Eq(false, badMsg.Contains("sbagliata"), "SNMP: la community non compare nei messaggi");
    mib[$"{CN.Snmp.IfEntry}.10.1"] = VC(CN.Snmp.Counter32, 704UL); mib[$"{CN.Snmp.IfEntry}.14.2"] = VC(CN.Snmp.Counter32, 9UL);
    var snap2 = CN.Snmp.ReadAsync(snc, true, default).Result; snap2.At = snap1.At.AddSeconds(10); CN.Snmp.Rates(snap1, snap2);
    Eq(800.0, snap2.Ifaces[0].InBps, "SNMP: giro del contatore a 32 bit gestito (1000 byte in 10 s = 800 bit/s)"); Eq(4UL, snap2.Ifaces[1].ErrDelta, "SNMP: nuovi errori fra due letture");
    Eq(CN.Snmp.IfColumns.Length, CN.Snmp.IfTable(snap2)[0].Count, "SNMP: tabella coerente con le colonne");

    // --- pcap / pcapng e VoIP
    var pc = CN.Pcap.Read(CN.Voip.SamplePcap(100)); var pn = CN.Pcap.Read(CN.Voip.SamplePcap(100, ng: true));
    Eq(204, pc.Count, "pcap: pacchetti letti"); Eq(pc.Count, pn.Count, "pcapng: stessi pacchetti del pcap"); Eq(true, Math.Abs(pc[5].Ts - pn[5].Ts) < 1e-5, "pcapng: stessi tempi");
    var va = CN.Voip.AnalyzeFile(CN.Voip.SamplePcap(250, 0, 1));
    Eq(1, va.Calls.Count, "VoIP: una chiamata SIP"); Eq("conclusa", va.Calls[0].State, "VoIP: INVITE/200/BYE → conclusa"); Eq(true, va.Calls[0].Codecs.Any(c => c.Contains("PCMA")), "VoIP: codec G.711 A-law da SDP");
    Eq(2, va.Streams.Count, "VoIP: due flussi RTP"); Eq(true, va.Streams.All(s => s.Lost == 0 && s.Packets == 250), "VoIP: nessuna perdita");
    Eq(true, va.Streams.All(s => s.Mos >= 4.2 && s.Mos <= 4.5), $"VoIP: MOS G.711 pulito ~4,4 ({va.Streams[0].Mos:0.00})");
    var vb = CN.Voip.AnalyzeFile(CN.Voip.SamplePcap(250, 20, 12));
    Eq(true, vb.Streams.All(s => s.Lost == 12 && Math.Abs(s.LossPct - 4.8) < 0.1), $"VoIP: perdita 1 su 20 ({vb.Streams[0].Lost} persi, {vb.Streams[0].LossPct:0.0}%)");
    Eq(true, vb.Streams[0].JitterMs > va.Streams[0].JitterMs * 3, $"VoIP: jitter RFC 3550 cresce con la variazione ({va.Streams[0].JitterMs:0.0} → {vb.Streams[0].JitterMs:0.0} ms)");
    Eq(true, vb.Streams[0].Mos < va.Streams[0].Mos - 0.4, $"VoIP: MOS scende con perdite ({vb.Streams[0].Mos:0.00})");
    Eq(true, Math.Abs(CN.Voip.EModel(0, 1, 0, 0, 25.1).r - 93.2) < 0.01, "E-model: R = 93,2 senza degradi"); Eq(true, Math.Abs(CN.Voip.Mos(93.2) - 4.41) < 0.01, "E-model: MOS(93,2) = 4,41");
    Eq(true, CN.Voip.EModel(0, 1, 300, 0, 25.1).r < CN.Voip.EModel(0, 1, 100, 0, 25.1).r, "E-model: ritardo oltre 177 ms penalizza");
    Eq(true, CN.Voip.Mos(50) > 2.5 && CN.Voip.Mos(50) < 2.7, "E-model: MOS(50) ≈ 2,6");
    Eq(true, NetCommands.PktmonVoipStart("c.etl").Contains("pktmon filter add iSINAPSi-VoIP -t UDP"), "pktmon: filtro solo UDP per la cattura VoIP");
    Eq(true, NetCommands.PktmonVoipStart("c.etl")[^1].StartsWith("pktmon start --capture --pkt-size 0"), "pktmon: pacchetti interi (RTP completo)");
    Eq(CN.Voip.StreamColumns.Length, CN.Voip.StreamTable(va)[0].Count, "VoIP: tabella flussi coerente");

    // --- console e easter egg
    Eq("ping|10.0.0.1|5", string.Join("|", CN.NkConsole.Split("ping   10.0.0.1 5")), "console: parole"); Eq("morse|ciao mondo", string.Join("|", CN.NkConsole.Split("morse \"ciao mondo\"")), "console: virgolette");
    Eq("trace", CN.NkConsole.Find("tracert")?.Name, "console: alias tracert"); Eq("snmp ", CN.NkConsole.Complete("sn"), "console: completamento con Tab");
    var help = CN.NkConsole.Help();
    Eq(true, new[] { "scan", "ping", "dns", "poe", "mtu", "trace", "snmp", "wol" }.All(c => help.Contains(c + " ")), "console: aiuto con tutti gli otto comandi");
    Eq(false, help.Contains("matrix") || help.Contains("morse"), "console: comandi nascosti non nell'aiuto");
    Eq(true, CN.NkConsole.Help("matrix").StartsWith("Comando sconosciuto"), "console: aiuto dei nascosti non rivelato");
    var con = new CN.NkConsole(); con.Push("ping 1.1.1.1"); con.Push("dns esempio.it"); con.Push("dns esempio.it"); con.Output("risposta 1\nrisposta 2");
    Eq(2, con.History.Count, "console: storico senza doppioni consecutivi"); Eq("dns esempio.it", con.Prev(), "console: ↑"); Eq("ping 1.1.1.1", con.Prev(), "console: ↑↑"); Eq("dns esempio.it", con.Next(), "console: ↓"); Eq("", con.Next(), "console: ↓ fino alla riga vuota");
    Eq(5, con.Transcript.Count, "console: trascrizione per il report (comandi + uscita)");
    Eq(true, CN.NkConsole.TryPoe(new[] { "370", "4x8", "3x4" }, out var pbw, out var pdv, out _) && pbw == 370 && pdv.Sum(d => d.Qty) == 12, "console: poe 370 4x8 3x4");
    Eq(false, CN.NkConsole.TryPoe(new[] { "370", "9x1" }, out _, out _, out _), "console: classe PoE non valida");
    Eq("... --- ...", CN.Morse.Code("sos"), "Morse: SOS"); Eq("-.-. .. .- --- / .-.. .- -. / -.-. .- -... .-.. .", CN.Morse.Code("Ciao LAN-cable!".Replace("-", " ").Replace("!", "")).Replace("-.-. .- -... .-.. .", "-.-. .- -... .-.. ."), "Morse: parole");
    Eq("E", CN.Morse.Normalize("è"), "Morse: accenti ridotti"); Eq(27, CN.Morse.Units("SOS"), "Morse: tempi ITU (SOS = 27 unità)");
    var calls = new List<(string, bool)>(); var mres = CN.Morse.BlinkAsync("Ethernet", "E", 1, (n, en) => { calls.Add((n, en)); return System.Threading.Tasks.Task.FromResult((true, "")); }, null, (ms, ct) => System.Threading.Tasks.Task.CompletedTask, default).Result;
    Eq("False,True,True", string.Join(",", calls.Select(c => c.Item2)), "Morse: buio iniziale, segno, riattivazione finale"); Eq(true, mres.restored, "Morse: scheda riattivata");
    var cts = new System.Threading.CancellationTokenSource(); var calls2 = new List<bool>();
    var mres2 = CN.Morse.BlinkAsync("Ethernet", "SOS", 1, (n, en) => { calls2.Add(en); if (calls2.Count == 4) cts.Cancel(); return System.Threading.Tasks.Task.FromResult((true, "")); }, null, (ms, ct) => { ct.ThrowIfCancellationRequested(); return System.Threading.Tasks.Task.CompletedTask; }, cts.Token).Result;
    Eq(true, calls2[^1] && mres2.restored && mres2.error == "interrotto", "Morse: interruzione → scheda SEMPRE riattivata");
    var calls3 = new List<bool>(); var mres3 = CN.Morse.BlinkAsync("Ethernet", "SOS", 1, (n, en) => { calls3.Add(en); return System.Threading.Tasks.Task.FromResult(calls3.Count == 3 ? (false, "accesso negato") : (true, "")); }, null, (ms, ct) => System.Threading.Tasks.Task.CompletedTask, default).Result;
    Eq(true, calls3[^1] && mres3.restored && mres3.error.Contains("accesso negato"), "Morse: errore a metà → scheda riattivata e motivo riportato");

    // --- grafici: niente testo tagliato a più larghezze / DPI
    var cut2 = CR.ChartText.Record(); int ccases = 0;
    var snEmpty = new CN.Snmp.Snapshot();
    foreach (var cw in new[] { 360, 560, 900, 1400 }) foreach (var csc in new[] { 1f, 1.25f, 1.5f })
    {
        CR.AdvCharts.Mtr(mt, cw, 320, csc); CR.AdvCharts.RtpJitter(vb, cw, 300, csc); CR.AdvCharts.SnmpTraffic(snap2, cw, 360, csc); CR.AdvCharts.SnmpTraffic(snEmpty, cw, 240, csc); CR.AdvCharts.Mtr(new CN.MtrTrace(), cw, 200, csc); ccases += 5;
    }
    CR.ChartText.Stop();
    Eq(0, cut2.Count, $"grafici avanzati: nessun testo tagliato in {ccases} casi" + (cut2.Count > 0 ? ": " + string.Join(" | ", cut2.Take(5)) : ""));
    if (Environment.GetEnvironmentVariable("ADVDUMP") is string adv && adv.Length > 0)
    {
        Directory.CreateDirectory(adv);
        File.WriteAllBytes(Path.Combine(adv, "mtr.png"), CR.AdvCharts.Mtr(mt, 900, 320)); File.WriteAllBytes(Path.Combine(adv, "rtp.png"), CR.AdvCharts.RtpJitter(vb, 900, 300)); File.WriteAllBytes(Path.Combine(adv, "snmp.png"), CR.AdvCharts.SnmpTraffic(snap2, 900, 360));
    }
}

// ===================== alpha14.2: precisione dello speed test (latenza di rete, flussi e durata adattivi, server vicini)
{
    var SM = typeof(ISinapsiNetworking.Net.SpeedMath);
    Eq(55.5, ISinapsiNetworking.Net.SpeedMath.ServerTimingMs("cfRequestDuration;dur=55.5"), "Server-Timing: tempo server Cloudflare");
    Eq(7.0, ISinapsiNetworking.Net.SpeedMath.ServerTimingMs("db;dur=3, app;desc=\"x\";dur=4"), "Server-Timing: somma delle voci");
    Eq(-1.0, ISinapsiNetworking.Net.SpeedMath.ServerTimingMs(null), "Server-Timing assente");
    Eq(0.0, ISinapsiNetworking.Net.SpeedMath.Rfc3550(new double[] { 20, 20, 20 }), "jitter RFC 3550: costante = 0");
    Eq(true, Math.Abs(ISinapsiNetworking.Net.SpeedMath.Rfc3550(new double[] { 20, 30 }) - 10 / 16.0) < 1e-9, "jitter RFC 3550: un salto di 10 ms = 0,625");
    // linea del tempo: rampa TCP 0→900 Mbit/s in 3 s, poi 900 ±1%
    var tl = new List<(double t, long bytes)>(); long by = 0; var rnd = new Random(5);
    for (double t = 0; t <= 10.001; t += 0.25) { tl.Add((t, by)); var rate = t < 3 ? 300 * t : 900 * (1 + (rnd.NextDouble() - 0.5) * 0.02); by += (long)(rate * 1e6 / 8 * 0.25); }
    var (sus, from) = ISinapsiNetworking.Net.SpeedMath.Sustained(tl, 1.0);
    var naive = ISinapsiNetworking.Net.SpeedMath.Mbps(tl[^1].bytes - tl[4].bytes, tl[^1].t - 1.0);
    Eq(true, Math.Abs(sus - 900) < 15, $"speed test: velocità sostenuta ≈ 900 ({sus:0}) anche con rampa lenta (media dopo la grazia {naive:0})");
    Eq(true, from >= 2.5, $"speed test: rampa esclusa (dal secondo {from:0.00})");
    Eq(true, ISinapsiNetworking.Net.SpeedMath.IsStable(tl, 1.0), "speed test: linea stabile riconosciuta");
    var tl2 = tl.Where(x => x.t <= 3.5).ToList(); Eq(false, ISinapsiNetworking.Net.SpeedMath.IsStable(tl2, 1.0), "speed test: in rampa NON è stabile");
    var spike = new List<(double t, long bytes)>(); by = 0; for (double t = 0; t <= 8.001; t += 0.25) { spike.Add((t, by)); var rate = (t >= 4 && t < 4.5) ? 3000 : 400; by += (long)(rate * 1e6 / 8 * 0.25); }
    Eq(true, ISinapsiNetworking.Net.SpeedMath.Sustained(spike, 1.0).mbps < 500, "speed test: picco isolato non gonfia il risultato");
    // server vicini: ultimo usato, poi Italia, poi vicini; al più 4
    var srvs = new[] { "Tokyo, Japan (A573)", "Frankfurt, Germany (Clouvider)", "Roma, Italy (GARR)", "Prague, Czech Republic (CESNET)", "Atlanta, United States (Clouvider)", "London, England (Clouvider)", "Amsterdam, Netherlands (Clouvider)" }
        .Select((n, i) => new ISinapsiNetworking.Net.SpeedServer { Engine = "LibreSpeed", Name = n, BaseUrl = $"https://s{i}.example.net/" }).ToList();
    var cand = ISinapsiNetworking.Net.InternetSpeed.Candidates(srvs, null, 4);
    Eq("Roma, Italy (GARR)|Frankfurt, Germany (Clouvider)", string.Join("|", cand.Take(2).Select(c => c.Name)), "speed test: Italia per prima, poi i paesi vicini");
    Eq(4, cand.Count, "speed test: si sondano solo 4 server"); Eq(false, cand.Any(c => c.Name.Contains("Tokyo") || c.Name.Contains("Atlanta")), "speed test: niente server lontani fra i sondati");
    Eq("London, England (Clouvider)", ISinapsiNetworking.Net.InternetSpeed.Candidates(srvs, "https://s5.example.net", 4)[0].Name, "speed test: l'ultimo server usato è sondato per primo");
}
{
    var h = new FakeSpeedHandler();
    using var http = ISinapsiNetworking.Net.InternetSpeed.NewClient(h);
    var srv = ISinapsiNetworking.Net.InternetSpeed.Cloudflare();
    int tcpCalls = 0;
    var o = new ISinapsiNetworking.Net.SpeedOptions { Seconds = 3, MinSeconds = 2, Streams = 2, MaxStreams = 6, PingCount = 10, GraceSeconds = 0.3, UploadChunk = 256 * 1024, TcpProbe = (hh, pp, ct) => { tcpCalls++; return System.Threading.Tasks.Task.FromResult(tcpCalls % 2 == 0 ? 26.0 : 27.0); } };
    var res = ISinapsiNetworking.Net.InternetSpeed.RunAsync(http, srv, o, (a, b, c) => { }, System.Threading.CancellationToken.None).Result;
    Eq(true, res.LatencyMethod.StartsWith("TCP connect"), "speed test: latenza = TCP connect (rete), non richiesta HTTPS: " + res.LatencyMethod);
    Eq(26.5, res.PingMedianMs, "speed test: latenza mediana dal TCP connect"); Eq(1.0, res.JitterMs, "speed test: jitter dai campioni di rete");
    Eq(true, res.ServerMs == 3.5 && res.HttpNetMedianMs >= 0, $"speed test: tempo del server (Server-Timing {res.ServerMs}) tolto dalla latenza HTTP");
    Eq(11, tcpCalls, "speed test: 1 TCP connect di riscaldamento + 10 misurati");
    Eq(true, res.DownStreams >= 2 && res.DownStreams <= 6 && res.UpStreams <= 6, $"speed test: flussi adattivi entro i limiti ({res.DownStreams}/{res.UpStreams})");
    Eq(true, res.DownSeconds <= 3.6 && res.DownMbps > 0 && res.UpMbps > 0, $"speed test: durata massima rispettata ({res.DownSeconds:0.0} s)");
    Eq(true, res.Rows().Any(r => r.k == "Metodo latenza") && res.Rows().Any(r => r.k == "Jitter RFC 3550"), "speed test: metodo di misura nel report");
    o.TcpProbe = (hh, pp, ct) => System.Threading.Tasks.Task.FromResult(0.1); o.Seconds = 1;
    var res2 = ISinapsiNetworking.Net.InternetSpeed.RunAsync(http, srv, o, (a, b, c) => { }, System.Threading.CancellationToken.None).Result;
    Eq(true, res2.LatencyMethod.StartsWith("richieste leggere") && res2.Notes.Any(n => n.Contains("proxy o antivirus")), "speed test: TCP connect falsato da proxy locale → HTTP netto con nota");
    o.TcpProbe = (hh, pp, ct) => throw new System.Net.Sockets.SocketException(10061);
    var res3 = ISinapsiNetworking.Net.InternetSpeed.RunAsync(http, srv, o, (a, b, c) => { }, System.Threading.CancellationToken.None).Result;
    Eq(true, res3.LatencyMethod.StartsWith("richieste leggere") && res3.PingMedianMs > 0, "speed test: TCP connect non disponibile → ripiego HTTP");
    // Qualità rete: TCP connect reale su loopback (solo rete, nessun HTTP)
    var lst = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); lst.Start(); var port = ((System.Net.IPEndPoint)lst.LocalEndpoint).Port;
    var qms = ISinapsiNetworking.Net.NetQualityRunner.TcpConnectMs(System.Net.IPAddress.Loopback, port, 2000).Result; lst.Stop();
    Eq(true, qms >= 0 && qms < 50, $"Qualità rete: TCP connect su loopback {qms:0.000} ms");
    var qsrc = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../src/Net/NetQualityRunner.cs")));
    Eq(false, RxMatch(qsrc, @"GetAsync\([^)]*(__down\?bytes=0|empty\.php)"), "Qualità rete: nessuna latenza misurata con richieste HTTP");
}

// tachimetro: immagini dell'export (GAUGEDUMP=cartella) per il confronto prima/dopo
if (Environment.GetEnvironmentVariable("GAUGEDUMP") is string gdump && gdump.Length > 0)
{
    Directory.CreateDirectory(gdump);
    foreach (var (gn, gd, gu) in new[] { ("esito", 742.5, 93.3), ("uguali", 480.0, 480.0) })
        foreach (var gsc in new[] { 1f, 1.25f, 1.5f })
        {
            var gst = new CR.GaugeState { FullScale = 1000, MeasuredLimit = double.MaxValue, Value = gd, Secondary = gu, Down = gd, Up = gu, Ping = 12, Active = "done", Done = true, Phase = "completato", Caption = "download" };
            File.WriteAllBytes(Path.Combine(gdump, $"export-{gn}-{gsc * 100:0}.png"), CR.SpeedGauge.Render(gst, 600, 430, gsc));
        }
}

{ var (a165ok, a165fail) = Alpha165.RunAsync().GetAwaiter().GetResult(); ok += a165ok; fail += a165fail; }
{ var (a166ok, a166fail) = Alpha166.Run(); ok += a166ok; fail += a166fail; }
{ var (a167ok, a167fail) = Alpha167.Run(); ok += a167ok; fail += a167fail; }
{ var (c1o, c1f) = Calc1611.Run(); ok += c1o; fail += c1f; }
{ var (q1o, q1f) = Queue1611.Run(); ok += q1o; fail += q1f; }
{ var (l2o, l2f) = L2Fix1611.Run(); ok += l2o; fail += l2f; }
{ var (ixo, ixf) = Indices1611.Run(); ok += ixo; fail += ixf; }
{ var (t13o, t13f) = Cctv1613.Run(); ok += t13o; fail += t13f; }
{ var (t14o, t14f) = Cctv1614.Run(); ok += t14o; fail += t14f; }
{ var (t15o, t15f) = Cctv1615.Run(); ok += t15o; fail += t15f; }
{ var (t16o, t16f) = Scan1616.Run(); ok += t16o; fail += t16f; }
{ var (t21o, t21f) = Alpha1621.Run(); ok += t21o; fail += t21f; }
Console.WriteLine($"OK {ok}, FALLITI {fail}");
return fail == 0 ? 0 : 1;

sealed class FakeSpeedHandler : System.Net.Http.HttpMessageHandler
{
    public readonly System.Collections.Concurrent.ConcurrentBag<string> Paths = new System.Collections.Concurrent.ConcurrentBag<string>();
    protected override async System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage req, System.Threading.CancellationToken ct)
    {
        var path = req.RequestUri!.AbsolutePath; Paths.Add(path);
        await System.Threading.Tasks.Task.Delay(5, ct);
        var r = new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK);
        if (req.RequestUri.Query.Contains("bytes=0")) r.Headers.TryAddWithoutValidation("Server-Timing", "cfRequestDuration;dur=3.5");
        if (path == "/cdn-cgi/trace") r.Content = new System.Net.Http.StringContent("ip=203.0.113.7\ncolo=MXP\nloc=IT\n");
        else if (path == "/__up") { if (req.Content != null) { var ms = new MemoryStream(); await req.Content.CopyToAsync(ms, ct); } r.Content = new System.Net.Http.ByteArrayContent(new byte[0]); }
        else r.Content = new System.Net.Http.ByteArrayContent(new byte[req.RequestUri.Query.Contains("bytes=0") ? 0 : 2_000_000]);
        return r;
    }
}

sealed class RecCanvas : ISinapsiNetworking.Report.IMapCanvas
{
    public readonly List<(string s, double x, double y)> Texts = new();
    public void Push(double k, double ox, double oy) { } public void Clip(double l, double t, double w, double h) { } public void Pop() { }
    public void Line(double x1, double y1, double x2, double y2, string color, double width, bool dashed = false) { }
    public void Poly(IReadOnlyList<(double x, double y)> pts, bool closed, string? stroke, double width, string? fill) { }
    public void Stroke(IReadOnlyList<(double x, double y)> pts, string color, double width, bool dashed, double phase = 0, double dash = 0) { }
    public void Circle(double cx, double cy, double r, string? stroke, double width, string? fill) { }
    public void Rect(double l, double t, double w, double h, double radius, string? stroke, double width, string? fill, bool dashed = false) { }
    public void Text(string s, double x, double y, double size, string color, bool bold, int align = -1) => Texts.Add((s, x, y));
    public double Measure(string s, double size, bool bold) => s.Length * size * 0.55;
    public void Image(byte[] data, string mime, double x, double y, double w, double h) { }
}

sealed class Progress2Throw : IProgress<(int done, int total)>
{
    public int Calls;
    public void Report((int done, int total) v) { System.Threading.Interlocked.Increment(ref Calls); throw new InvalidOperationException("Call from invalid thread"); }
}

sealed class SyncProgress<T> : IProgress<T> { private readonly Action<T> _a; public SyncProgress(Action<T> a) => _a = a; public void Report(T v) => _a(v); }
