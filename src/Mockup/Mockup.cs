// SPDX-License-Identifier: GPL-3.0-only
#if MOCKUP
using System;
using System.Collections.Generic;
using System.Linq;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking
{
    /// <summary>
    /// SOLO per le immagini di esempio (mockup): compilato con -p:DefineConstants=MOCKUP, mai nelle build di rilascio.
    /// Dati inventati; pagina scelta con la variabile d'ambiente NK_PAGE.
    /// </summary>
    internal static class Mockup
    {
        private static void ScrollTo(Avalonia.Controls.Control? c)
        {
            if (c == null) return;
            var sv = Avalonia.VisualTree.VisualExtensions.GetVisualAncestors(c).OfType<Avalonia.Controls.ScrollViewer>().FirstOrDefault();
            if (sv?.Content is not Avalonia.Visual content) return;
            var p = Avalonia.VisualExtensions.TranslatePoint(c, new Avalonia.Point(0, 0), content);
            if (p != null) sv.Offset = new Avalonia.Vector(0, Math.Max(0, p.Value.Y - 12));
        }
        private static Avalonia.Controls.Control? FindNamed(Avalonia.Visual root, string name) =>
            Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<Avalonia.Controls.Control>().FirstOrDefault(c => c.Name == name);

        private static ISinapsiNetworking.Net.CableTestResult Thr(CableModule cm, double down, double up, string label, bool cal, DateTime at, long speed = 1000, double udpLoss = 0)
        {
            var r = new ISinapsiNetworking.Net.CableTestResult(); var c = r.Config;
            c.Category = ISinapsiNetworking.Net.CableCategory.Cat6; c.Terminator = ISinapsiNetworking.Net.CableTerminator.NetworkingPc; c.Host = "192.168.10.77"; c.Port = 5299; c.Label = label; c.Bidir = true; c.Udp = true; c.NicName = "Ethernet";
            r.Before = new ISinapsiNetworking.Net.LinkSnapshot { Name = "Ethernet", Description = "Intel(R) Ethernet Connection (7) I219-LM", Driver = "Intel · driver 12.19.2.45 · 2025-03-11", Up = true, SpeedMbps = speed, Duplex = "full", Mtu = 1500, InPackets = 1, OutPackets = 1, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0 };
            r.After = new ISinapsiNetworking.Net.LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = speed, Duplex = "full", Mtu = 1500, InPackets = 1_900_000, OutPackets = 1_800_000, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0 };
            var rnd = new Random(label.GetHashCode());
            List<double> Ser(double v) => Enumerable.Range(0, 10).Select(i => v * (0.97 + rnd.NextDouble() * 0.05)).ToList();
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "tcp-down", Title = "TCP download (server di test → questo host)", Ran = true, Mbps = down, Bytes = (long)(down * 1.25e7), Seconds = 10, PerSecond = Ser(down) });
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "tcp-up", Title = "TCP upload (questo host → server di test)", Up = true, Ran = true, Mbps = up, Bytes = (long)(up * 1.25e7), Seconds = 10, PerSecond = Ser(up), Retransmits = 12 });
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "bidir-up", Title = "TCP nei due sensi (upload)", Up = true, Bidir = true, Ran = true, Mbps = up * 0.97, Bytes = (long)(up * 1.2e7), Seconds = 10, PerSecond = Ser(up * 0.97) });
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "bidir-down", Title = "TCP nei due sensi (download)", Bidir = true, Ran = true, Mbps = down * 0.97, Bytes = (long)(down * 1.2e7), Seconds = 10, PerSecond = Ser(down * 0.97) });
            r.Phases.Add(new ISinapsiNetworking.Net.PhaseResult { Key = "udp-up", Title = "UDP upload", Up = true, Udp = true, Ran = true, Mbps = 499.8, TargetMbps = 500, Packets = 432000, Lost = (long)(432000 * udpLoss / 100), LostPercent = udpLoss, JitterMs = 0.021, Seconds = 10 });
            var ps = new ISinapsiNetworking.Net.PingStats(); for (int i = 0; i < 20; i++) ps.Rtts.Add(0.28 + rnd.NextDouble() * 0.1); r.IdlePing = ps;
            for (int i = 0; i < 40; i++) r.LinkSamples.Add(new ISinapsiNetworking.Net.LinkSample { T = i, Up = true, SpeedMbps = speed });
            r.Started = at; r.Finished = at.AddSeconds(58); r.Engine = "iSINAPSi | networKING (server test)"; r.LocalIp = "192.168.10.20";
            cm.PrepareConfig(c, cal); if (!cal) c.Label = label;
            ISinapsiNetworking.Net.CableEvaluator.Evaluate(r);
            return r;
        }

        private static void WifiMock(MainWindow w, NkContext ctx, string page)
        {
            ctx.Data.Stamp = new TechStamp { Nick = "ZeroCool", Group = "overnext", Enabled = true, OvernextUnlocked = true };
            w.Show("wifi");
            var wm = ctx.Module<WifiModule>();
            var t0 = new DateTime(2026, 12, 1, 10, 4, 0);
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                await wm.ScanForTest(page == "wifi-24h2" ? 1 : 24, t0, 5);
                wm.NamesForTest("Uffici piano 1", "Sala riunioni");
                if (page == "wifi") { wm.TabForTest(0); return; }
                if (page == "wifi-salva")
                {
                    // prova sotto Wine/Windows: salvataggio partendo dai Documenti reali dell'utente (anche vuoti o mancanti)
                    var saved = await wm.SaveSurvey(); var pdf = await wm.Export("pdf");
                    var msg = saved != null && pdf != null ? $"✓ Rilievo salvato: {saved}\n✓ PDF: {pdf}" : "⚠ salvataggio non riuscito";
                    System.IO.File.AppendAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nk-wifi-salva.txt"), msg + Environment.NewLine);
                    ctx.Notify(msg.Replace("\n", "  ·  "), saved == null);
                    wm.TabForTest(2); await System.Threading.Tasks.Task.Delay(400); ScrollTo(FindNamed(w, "wifi-salva") as Avalonia.Controls.Control);
                    return;
                }
                if (page == "wifi-24h2") { wm.PermissionDeniedForTest(); return; }
                var sc = FindNamed(w, "wifi-schede") as Avalonia.Controls.Control;
                if (page == "wifi-segnale") { wm.SelectForTest("24:A4:3C:51:0E:12", "24:A4:3C:52:7A:31", "24:A4:3C:51:0E:11", "C8:0E:14:7B:22:91"); wm.TabForTest(1); }
                if (page == "wifi-canali" || page == "wifi-canali-5") wm.TabForTest(2);
                if (page == "wifi-confronto")
                {
                    var a = ISinapsiNetworking.Net.WifiSurveyStore.FromJson(ISinapsiNetworking.Net.WifiSurveyStore.ToJson(wm.SurveyForTest));
                    a.Name = "Piano 1 (prima dell'intervento)"; a.Started = new DateTime(2026, 11, 17, 15, 20, 0);
                    a.Aps.RemoveAll(x => x.Ssid == "iSINAPSi-Ufficio-6E" || x.Ssid == "WiFi7-Lab");
                    foreach (var x in a.Aps.Where(x => x.Ssid == "iSINAPSi-Ufficio")) { x.RssiSum -= 9 * x.Samples; }
                    var m = a.Aps.First(x => x.Ssid == "Ospiti-Cliente" && x.Band == "2,4 GHz"); m.Channel = 6;
                    a.Aps.Add(new ISinapsiNetworking.Net.WifiAp { Ssid = "Vecchio-AP-Sala", Bssid = "00:1A:2B:3C:4D:5E", Band = "2,4 GHz", Channel = 6, Rssi = -58, Samples = 1, RssiSum = -58, RssiMin = -58, RssiMax = -58 });
                    wm.ShowCompare(a, wm.SurveyForTest);
                    return;
                }
                await System.Threading.Tasks.Task.Delay(400);
                ScrollTo(page == "wifi-canali-5" ? FindNamed(w, "wifi-canali-5GHz") as Avalonia.Controls.Control : sc);
            });
        }

        private static void CableMock(MainWindow w, NkContext ctx, string page)
        {
            ctx.Data.Stamp = new TechStamp { Nick = "ZeroCool", Group = "overnext", Enabled = true, OvernextUnlocked = true };
            w.Show("cavo");
            var cm = ctx.Module<CableModule>();
            var baseDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nk-mock-lavorazioni"); try { System.IO.Directory.Delete(baseDir, true); } catch { }
            if (page == "cavo-nuova") { _ = cm.NewSession(false); return; }
            cm.SetForTest(2, 0, "192.168.10.77", 5299, "");
            cm.NewSessionForTest(baseDir, "Uffici piano 1", "Studio Rossi", "Via Roma 1, Pescara");
            var t0 = new DateTime(2026, 11, 30, 9, 12, 0);
            if (page == "cavo-vuota") return;
            var cal = cm.AddCalibrationForTest(Thr(cm, 912, 904, "", true, t0));
            if (page == "cavo-taratura") { cm.Show(cal.Result!); Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(cm.GaugeControl), TimeSpan.FromSeconds(1)); return; }
            cm.AddForTest(Thr(cm, 897, 889, "Presa 1.01 – Reception", false, t0.AddMinutes(6)));
            cm.AddForTest(Thr(cm, 655, 648, "Presa 1.02 – Sala riunioni", false, t0.AddMinutes(9), udpLoss: 0.42));
            cm.AddForTest(Thr(cm, 893, 881, "Presa 1.03 – Ufficio", false, t0.AddMinutes(12)));
            if (page == "cavo-sessione") { cm.SelectRow(1); return; }
            if (page == "cavo-grafici") { cm.SelectRow(2); Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(FindNamed(w, "cavo-grafico-throughput")), TimeSpan.FromSeconds(1.5)); return; }
            if (page == "cavo-esito") { cm.SelectRow(2); Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(cm.GaugeControl), TimeSpan.FromSeconds(1)); return; }
            if (page == "cavo-live")
            {
                cm.GaugeStateForTest(new ISinapsiNetworking.Report.GaugeState { FullScale = 1000, ScaleCaption = "Cat. 6 · 1G, 10G ≤55 m", Value = 603, Active = "up", Phase = "UPLOAD · verso il server di test", Caption = "upload", Down = 894, Up = -1, Ping = 0.31, Jitter = 0.02, LinkMbps = 1000, BaseDown = 912, BaseUp = 904 });
                Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(cm.GaugeControl), TimeSpan.FromSeconds(1));
                return;
            }
            if (page == "cavo-confronto")
            {
                var old = new ISinapsiNetworking.Net.CableSession { JobName = "Uffici piano 1 (verifica 2025)", Created = new DateTime(2025, 11, 14, 10, 0, 0) };
                var oc = ISinapsiNetworking.Net.CableSessionEntry.From(Thr(cm, 640, 610, "Taratura T1", true, new DateTime(2025, 11, 14, 10, 0, 0)), "Taratura T1"); oc.IsCalibration = true; old.Calibrations.Add(oc);
                foreach (var (n, d) in new[] { ("Presa 1.01 – Reception", 621.0), ("Presa 1.02 – Sala riunioni", 612.0), ("Presa 1.03 – Ufficio", 630.0), ("Presa 1.04 – Archivio", 598.0) })
                { var r = Thr(cm, d, d - 9, n, false, new DateTime(2025, 11, 14, 10, 20, 0)); old.ApplyBaseline(r.Config); ISinapsiNetworking.Net.CableEvaluator.Evaluate(r); old.Entries.Add(ISinapsiNetworking.Net.CableSessionEntry.From(r, n)); }
                _ = cm.ShowCompareForTest(old, cm.Session!);
            }
        }

        public static void Apply(MainWindow w)
        {
            var ctx = w.Context;
            // orologio finto: ogni lettura avanza di 7 s, così le durate fissate a fine operazione non sono 00:00
            var t0 = new DateTime(2026, 11, 27, 9, 30, 0, DateTimeKind.Utc); var ticks = 0;
            OperationBar.Now = () => t0.AddSeconds(7 * ++ticks);
            var page = Environment.GetEnvironmentVariable("NK_PAGE") ?? "dispositivi";
            if (ctx.Data.Sessions.Count == 0)
            {
                ctx.Data.Sessions.AddRange(new[]
                {
                    new SessionInfo { Name = "core-sw01", Folder = "Cliente Rossi/Sede Pescara", Host = "192.168.10.2", User = "admin" },
                    new SessionInfo { Name = "hAP ax3", Folder = "Cliente Rossi/Sede Pescara", Host = "192.168.10.1", User = "admin" },
                    new SessionInfo { Name = "Console Cisco", Folder = "Cliente Rossi/Sede Pescara", Kind = SessionKind.Serial, ComPort = "COM4", Baud = 9600 },
                    new SessionInfo { Name = "Centralino", Folder = "Studio Bianchi", Host = "10.0.0.5", User = "root" },
                    new SessionInfo { Name = "Vecchio switch", Folder = "Studio Bianchi", Kind = SessionKind.Telnet, Host = "10.0.0.250", Port = 23 },
                });
            }
            var hosts = SampleData.Hosts(ctx.Oui);
            ctx.Module<DevicesModule>(); // assicura la registrazione
            w.Show("dispositivi");
            ctx.Module<DevicesModule>().ShowSample(hosts, "192.168.10.0/24", "13 dispositivi in 6,4 s · 2 NUOVI rispetto allo storico");
            if (page == "terminale")
            {
                w.Show("terminale");
                var t = ctx.Module<TerminalModule>();
                t.RefreshTreePublic();
                var tab = t.Open(ctx.Data.Sessions[0], false);
                tab.Term.WriteLocal("\x1b[0m\r\n[10:42:07] Connessione: SSH admin@192.168.10.2:22\r\n[SSH-2.0-Cisco-1.25; curve25519-sha256 · aes256-gcm@openssh.com · hmac-sha2-256]\r\n\r\ncore-sw01#show ip interface brief\r\nInterface              IP-Address      OK? Method Status                Protocol\r\nVlan1                  unassigned      YES NVRAM  administratively down down\r\nVlan10                 192.168.10.2    YES NVRAM  up                    up\r\nVlan20                 192.168.20.2    YES NVRAM  up                    up\r\nGigabitEthernet1/0/1   unassigned      YES unset  up                    up\r\nGigabitEthernet1/0/2   unassigned      YES unset  down                  down\r\nGigabitEthernet1/0/3   unassigned      YES unset  up                    up\r\nTe1/1/1                unassigned      YES unset  up                    up\r\ncore-sw01#show vlan brief\r\n\r\nVLAN Name                             Status    Ports\r\n---- -------------------------------- --------- -------------------------------\r\n1    default                          active    Gi1/0/2\r\n10   \x1b[32mDATI\x1b[0m                             active    Gi1/0/1, Gi1/0/3\r\n20   \x1b[32mVOIP\x1b[0m                             active    Gi1/0/1, Gi1/0/3\r\ncore-sw01#");
            }
            else if (page == "diagnostica" || page == "mtr")
            {
                w.Show("diagnostica");
                var d = ctx.Module<DiagnosticsModule>();
                var rnd = new Random(7); var rtts = Enumerable.Range(0, 300).Select(i => i % 97 == 50 ? -1L : (long)(18 + rnd.Next(0, 9) + (i > 180 && i < 210 ? 35 : 0))).ToList();
                var log = string.Join("\n", Enumerable.Range(0, 12).Select(i => $"10:4{i / 6}:{(i * 7) % 60:00}  risposta da 8.8.8.8: byte=32 tempo={rtts[288 + i]} ms TTL=117"));
                d.ShowSample("8.8.8.8", rtts, log, "inviati 300  ricevuti 297  persi 1%   min 18  media 24  max 61 ms   jitter 2,7 ms",
                    "Destinazione 8.8.8.8 (8.8.8.8)   giro 42   10:44:51\n  #  Indirizzo        Nome                                Persi%   Inv    Ult  Media    Min    Max\n  1  192.168.10.1     gw.rossi.lan                           0,0    42      1      1      0      3\n  2  100.64.0.1                                              0,0    42      9     11      8     27\n  3  172.16.250.13                                          23,8    42     14     15     12     31\n  4  *                                                     100,0    42      -      -      -      -\n  5  72.14.203.218                                           0,0    42     19     21     18     40\n  6  8.8.8.8          dns.google                             0,0    42     18     22     18     44\nPerdite solo su salti intermedi (e non sulla destinazione) di solito indicano router che limitano le risposte ICMP, non un guasto.");
                d.Select(page == "mtr" ? 1 : 0);
            }
            else if (page == "scansione" || page == "preset" || page == "opzioni")
            {
                ctx.Module<DevicesModule>().ShowScanSample();
            }
            else if (page.StartsWith("scheda"))
            {
                w.Show("scheda");
                NicRow R(string nome, string descr, NicLinkState st, string vel, string mac, string ip, string info, bool gw = false) =>
                    new NicRow { Nome = nome, Descrizione = descr, Up = st != NicLinkState.Unplugged && !NicState.IsReadOnly(st), Velocita = vel, Mac = mac, Ipv4 = ip, Info = info, HasGateway = gw,
                        Current = new NicProfile { Name = "Attuale " + nome, Dhcp = true, DnsDhcp = true } }.WithState(st);
                var rows = new List<NicRow>
                {
                    R("Ethernet", "Intel(R) Ethernet Connection (17) I219-LM", NicLinkState.Active, "1 Gbit/s", "C8:5A:CF:12:34:56", "192.168.10.77/24",
                        "Nome            Ethernet\nDescrizione     Intel(R) Ethernet Connection (17) I219-LM\nTipo / stato    Ethernet / Up / 1 Gbit/s\nMAC             C8:5A:CF:12:34:56\nDHCP IPv4       sì   MTU 1500   indice 12\nIPv4            192.168.10.77/24  (255.255.255.0)\nIPv6            fe80::1c4b:9e2f:7a10:3b21/64\nGateway         192.168.10.1\nDNS             192.168.10.1\nServer DHCP     192.168.10.1\nSuffisso DNS    rossi.lan", gw: true),
                    R("Wi-Fi", "Intel(R) Wi-Fi 6E AX211 160MHz", NicLinkState.NoInternet, "866 Mbit/s", "70:A8:D3:AA:BB:CC", "192.168.1.34/24", "Wi-Fi"),
                    R("OpenVPN Connect", "OpenVPN Data Channel Offload", NicLinkState.Active, "1 Gbit/s", "", "10.8.0.6/24", "VPN"),
                    R("Ethernet 4", "Dock USB-C Ethernet", NicLinkState.Apipa, "100 Mbit/s", "00:50:B6:9A:10:44", "169.254.12.7/16", "Dock"),
                    R("Ethernet 2", "Realtek USB GbE Family Controller", NicLinkState.Unplugged, "", "00:E0:4C:68:01:22", "", "Ethernet 2"),
                    R("Ethernet 3", "ASIX AX88179 USB 3.0 to Gigabit Ethernet Adapter", NicLinkState.Disabled, "", "00:0E:C6:F1:22:3A", "",
                        "Nome            Ethernet 3\nDescrizione     ASIX AX88179 USB 3.0 to Gigabit Ethernet Adapter\nStato           ○ Disattivata  (Get-NetAdapter: Disabled, admin Down)\nMAC             00:0E:C6:F1:22:3A\nIndice          19\n\nScheda disattivata in Windows: i campi sono in sola lettura finché non la riattivi."),
                };
                NicAddress A(string nic, string ip, int p) { Ipv4Subnet.TryParseIp(ip, out var u); return new NicAddress { Nic = nic, Ip = u, Prefix = p }; }
                var addrs = new List<NicAddress> { A("Ethernet", "192.168.10.77", 24), A("Wi-Fi", "192.168.1.34", 24), A("OpenVPN Connect", "10.8.0.6", 24) };
                var edit = new NicProfile { Name = "Cliente Rossi - MikroTik", Dhcp = false, Address = "192.168.88.2", Mask = "255.255.255.0", Gateway = "192.168.88.1", DnsDhcp = false, Dns1 = "192.168.88.1", Dns2 = "1.1.1.1",
                    DnsSuffix = "rossi.lan", Metric = 10, Ipv6 = null, Aliases = new List<string> { "192.168.1.250/24" } };
                if (!ctx.Data.NicProfiles.Any()) ctx.Data.NicProfiles.AddRange(new[] { edit, NicPresets.Build("192.168.100.2/24", "Starlink") });
                var nm = ctx.Module<NicModule>();
                if (page == "scheda-disattivata")
                {
                    nm.ShowSample(rows, addrs, 5, null, null);
                    ctx.Notify(NicState.ChangeMessage("Ethernet 3", NicLinkState.Active, NicLinkState.Disabled), true);
                }
                else if (page == "scheda-avviso")
                {
                    nm.ShowSample(rows, addrs, 0, null, null);
                    Avalonia.Threading.DispatcherTimer.RunOnce(() => nm.ShowDisableWarningSample(NicState.InUseReasons(true, new[] { 0xC0A80A4Du }, new[] { (0xC0A80A4Du, 3389, 0xC0A80A15u) })), TimeSpan.FromSeconds(1.5));
                }
                else nm.ShowSample(rows, addrs, 0, edit, 0);
            }
            else if (page.StartsWith("qualita"))
            {
                w.Show("qualita");
                var q = ctx.Module<QualityModule>();
                q.Show(ISinapsiNetworking.Net.NetQuality.Sample(page == "qualita-lan" ? "lan" : "tutte"), true);
                Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                {
                    var name = page == "qualita-diagnosi" ? "qr-diagnosi" : "qr-linea-temporale";
                    var c = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Avalonia.Controls.Control>().FirstOrDefault(x => x.Name == name);
                    var sv = c == null ? null : Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Avalonia.Controls.ScrollViewer>(c);
                    if (c != null && sv?.Content is Avalonia.Visual cv && Avalonia.VisualExtensions.TranslatePoint(c, new Avalonia.Point(0, 0), cv) is { } pt)
                        sv.Offset = new Avalonia.Vector(0, Math.Max(0, pt.Y + c.Bounds.Height - sv.Viewport.Height + 12));
                }, TimeSpan.FromSeconds(4));
            }
            else if (page == "speedtest" || page == "speedtest-lan" || page == "export")
            {
                w.Show("speedtest");
                var sp = ctx.Module<SpeedModule>();
                sp.ShowInternet(new ISinapsiNetworking.Net.SpeedResult { Engine = "Cloudflare", Server = "Cloudflare speed.cloudflare.com", ServerDetail = "nodo MXP (Milano)", ClientInfo = "IP pubblico 93.41.xxx.xxx · IT · HTTP/2",
                    PingMinMs = 11.2, PingMedianMs = 12.6, JitterMs = 0.9, DownMbps = 912.4, UpMbps = 287.9, Streams = 4, Started = new DateTime(2026, 11, 27, 22, 41, 0) });
                sp.NetLogSample("22:40:48  Cloudflare: nodo MXP (Milano), IP 93.41.xxx.xxx\n22:40:49  Latenza: 10 richieste, mediana 12,6 ms, jitter 0,9 ms\n22:40:50  Download: 4 flussi per 10 s (primi 1,5 s esclusi)\n22:41:01  Upload: 4 flussi per 10 s, blocchi da 4 MB\n22:41:12  Completato: ↓ 912,4  ↑ 287,9 Mbit/s");
                if (page == "export") // alpha5: dopo l'export compaiono «Apri file» e «Apri cartella» (nessuna apertura automatica)
                    Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                    {
                        var bar = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<OperationBar>().FirstOrDefault(b => b.Name == "speedtest-internet-operazione");
                        _ = bar?.Export("pdf");
                    }, TimeSpan.FromSeconds(1));
                if (page == "speedtest-lan")
                {
                    sp.Select(1);
                    sp.ShowServerSample("K7XM-Q4TP".Replace("-", ""), "Server in ascolto su 192.168.10.77:5299 (TCP e UDP) · scade dopo 10 min di inattività · 0 tentativi con token errato", "192.168.10.77");
                    sp.ShowFirewallSample(5299);
                    sp.ShowLan(new ISinapsiNetworking.Net.LanResult { Server = "192.168.10.20:5299", Request = new ISinapsiNetworking.Net.LanRequest { Seconds = 10, Streams = 4 }, Mbps = 941.3, Bytes = 1_176_625_000, Seconds = 10,
                        PerSecond = new List<double> { 902, 944, 945, 943, 941, 946, 944, 942, 945, 941 } });
                    sp.LanLogSample("22:44:10  Server temporaneo avviato su 0.0.0.0:5299, token K7XMQ4TP\n22:44:31  Regola firewall temporanea creata (porta 5299, privato/dominio, solo questo programma)\n22:45:02  Prova da 192.168.10.20: TCP, 4 flussi, 10 s, verso il server\n22:45:13  Risultato: 941,3 Mbit/s");
                }
            }
            else if (page == "manutenzione")
            {
                w.Show("manutenzione");
                var mt = ctx.Module<MaintenanceModule>();
                foreach (var l in new[] { "22:31:02  Cache DNS svuotata (ipconfig /flushdns).", "22:31:40  Tabella ARP svuotata (netsh interface ip delete arpcache) dopo conferma e UAC.", "22:32:15  Profili Wi-Fi salvati: Ufficio-Rossi, Rossi-Ospiti, iPhone di Manuele, Starlink", "22:32:30  Password Wi-Fi: aperte le impostazioni di Windows (la chiave non viene letta dal programma).", "22:33:05  File hosts: backup hosts.iSINAPSi-networKING-20261127-223305.bak, 2 righe aggiunte, cache DNS svuotata." }) mt.Log(l);
            }
            else if (page == "info-timbro")
            {
                ctx.Data.Stamp = new TechStamp { Nick = "ZeroCool", Group = "overnext", Enabled = true, OvernextUnlocked = true };
                w.Show("info");
            }
            else if (page.StartsWith("lavoro-"))
            {
                var bs = ctx.JobsBase;
                if (JobStore.List(bs).Count == 0) { JobStore.Create(bs, "Uffici Rossi – cablaggio piano terra", "Rossi Srl", "Via Roma 1, Pescara", "Mario Bianchi", "", DateTime.Now.AddDays(-6)); JobStore.Create(bs, "Hotel Mare – Wi-Fi camere", "Hotel Mare", "Lungomare 12", "Mario Bianchi", "", DateTime.Now.AddDays(-2)); }
                if (page == "lavoro-avvio") Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = UI.JobDialog.Show(ctx, true), TimeSpan.FromSeconds(1));
                else if (page == "lavoro-riapri") Avalonia.Threading.DispatcherTimer.RunOnce(() => { _ = UI.JobDialog.Show(ctx, false); }, TimeSpan.FromSeconds(1));
                else { ctx.SetJob(JobStore.List(bs)[0]); w.Show("attrezzi"); ctx.Module<NetToolsModule>().SampleForMockup(7); }
            }
            else if (page == "sessione-seriale")
            {
                w.Show("terminale");
                UI.SessionDialog.PortsOverride = () => new List<(string, string)> { ("COM3", "USB Serial Port (COM3) · FTDI"), ("COM5", "USB-SERIAL CH340 (COM5) · wch.cn"), ("COM1", "Porta di comunicazione (COM1)") };
                Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = UI.SessionDialog.Edit(w, new SessionInfo { Kind = SessionKind.Serial, Baud = 9600, Name = "Console switch" }, new[] { "ACME/Sede" }), TimeSpan.FromSeconds(1));
            }
            else if (page.StartsWith("mappa"))
            {
                w.Show("mappa"); var mm = ctx.Module<MapModule>();
                var vw = page.Contains("live") ? ISinapsiNetworking.Net.MapView.Live : ISinapsiNetworking.Net.MapView.Cards;
                var lay = page.Contains("stella") ? ISinapsiNetworking.Net.MapLayout.Star : page.Contains("griglia") ? ISinapsiNetworking.Net.MapLayout.Grid : ISinapsiNetworking.Net.MapLayout.Tree;
                // alpha14.2: «casa9» = i 9 dispositivi della rete reale 192.168.8.0/24 (nomi ricostruiti); «nuovo» = un dispositivo
                // trovato dalla rilevazione periodica (badge NUOVO + evento)
                var d = page.Contains("casa9") ? ISinapsiNetworking.Net.NetMap.SampleCasa9(lay, vw) : ISinapsiNetworking.Net.NetMap.Sample();
                d.View = vw; d.Layout = lay; if (!page.Contains("casa9")) ISinapsiNetworking.Net.NetMap.AutoLayout(d, lay, all: true);
                if (page.Contains("nuovo")) ISinapsiNetworking.Net.NetMap.AddDiscovered(d, new HostResult { Ip = 0xC0A808C9, PingOk = true, Rtt = 4, Mac = "AA:BB:CC:00:11:22", Vendor = "Espressif Inc." }, DateTime.Now);
                mm.Load(d);
                if (page.Contains("anteprima")) { mm.Paper.SelectedIndex = page.EndsWith("a3") ? 1 : 0; mm.Orient.SelectedIndex = page.Contains("vert") ? 1 : 0; Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = mm.Preview(), TimeSpan.FromSeconds(1.5)); }
                else Avalonia.Threading.DispatcherTimer.RunOnce(() => mm.View.Fit(), TimeSpan.FromSeconds(1));
            }
            else if (page.StartsWith("attrezzi-"))
            {
                w.Show("attrezzi"); var tabs = new[] { "ip", "porte", "dhcp", "dns", "ping", "lldp", "backup", "poe" };
                var ntm = ctx.Module<NetToolsModule>(); var sub = page["attrezzi-".Length..];
                ntm.SampleForMockup(Math.Max(0, Array.IndexOf(tabs, sub.StartsWith("lldp") ? "lldp" : sub)));
                // alpha14.2: cattura LLDP in corso (pulsante Interrompi attivo) e interrotta (vicini già trovati, export parziale)
                if (sub == "lldp-incorso") { ntm.LldpOp.Cancel ??= () => { }; ntm.LldpOp.Start("cattura in corso (65 s)"); ntm.LldpOp.Report(38, "cattura: 40 s"); ntm.LldpStop.IsEnabled = true; }
                if (sub == "lldp-interrotto") { ntm.LldpOp.Start("cattura in corso (65 s)"); ntm.LldpOp.Report(38, "cattura: 40 s"); ntm.LldpOp.Finish($"interrotto · {ntm.Neighbors.Count} vicini già trovati", true, interrupted: true); }
            }
            else if (page.StartsWith("avanzata-"))
            {
                // alpha14.2: Diagnostica avanzata con DATI DI ESEMPIO
                w.Show("avanzata"); var am = ctx.Module<AdvancedModule>(); var tabs = new[] { "starlink", "mtu", "mtr", "snmp", "voip", "console", "matrix" };
                var ix = Math.Max(0, Array.IndexOf(tabs, page["avanzata-".Length..]));
                am.LoadSamples(); am.Tabs.SelectedIndex = Math.Min(ix, 5);
                if (ix == 6) Avalonia.Threading.DispatcherTimer.RunOnce(() => am.Rain.Start(), TimeSpan.FromSeconds(1));
                if (ix == 2 || ix == 3 || ix == 4) Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(FindNamed(w, ix == 2 ? "mtr-grafico" : ix == 3 ? "snmp-grafico" : "voip-grafico")), TimeSpan.FromSeconds(1.5));
            }
            else if (page == "vlan") { w.Show("strumenti"); ctx.Module<ToolsModule>().ShowVlan(); }
            else if (page == "dnssec")
            {
                w.Show("diagnostica");
                ctx.Module<DiagnosticsModule>().DnsSample("esempio-firmato.it", "Verifica DNSSEC di esempio-firmato.it tramite 1.1.1.1\n✓ Firmato e validato dal resolver (bit AD=1).\nZona: esempio-firmato.it\nDS nella zona padre (1):\n  41725 13 2 9F3C1A0B7E52D6C48A11F09E2B7D4C3A55E6F7081929A3B4C5D6E7F801234567\nDNSKEY (2):\n  257 3 13 mdsswUyr3DPW132mOi8V9xESWE8jTo0dxCjjnopK…  (KSK, ECDSAP256SHA256, keytag 41725)\n  256 3 13 oJMRESz5E4gYzS/q6XDrvU1qMPYIjCWzJaOau8XN…  (ZSK, ECDSAP256SHA256, keytag 20563)\n  RRSIG A alg 13 (ECDSAP256SHA256) etichette 2 valida 2026-11-20 00:00–2026-12-11 00:00 UTC keytag 20563 firmatario esempio-firmato.it\n  RRSIG DNSKEY alg 13 (ECDSAP256SHA256) etichette 2 valida 2026-11-15 00:00–2026-12-06 00:00 UTC keytag 41725 firmatario esempio-firmato.it\n\n(dati inventati per l'immagine di esempio)");
            }
            else if (page.StartsWith("cavo-")) CableMock(w, ctx, page);
            else if (page.StartsWith("wifi")) WifiMock(w, ctx, page);
            else if (page == "speedtest-gauge")
            {
                w.Show("speedtest");
                ctx.Module<SpeedModule>().GaugeForTest("down", 742, 742, -1, 12.4);
                Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(FindNamed(w, "st-tachimetro")), TimeSpan.FromSeconds(1));
            }
            else if (page == "speedtest-esito" || page == "speedtest-uguali")
            {
                w.Show("speedtest"); bool eq = page == "speedtest-uguali";
                var mps = new List<double> { 14.2, 12.1, 11.8, 13.5, 12.4, 18.9, 12.0, 11.6, 46.3, 12.8, 12.2, 13.1, -1, 12.6, 11.9, 14.8, 12.3, 12.0, 21.4, 12.5 };
                ctx.Module<SpeedModule>().ShowInternet(new ISinapsiNetworking.Net.SpeedResult { Engine = "Cloudflare", Server = "Cloudflare MXP", DownMbps = eq ? 480 : 742.5, UpMbps = eq ? 480 : 93.3, PingMedianMs = 12.5, PingMinMs = 11.6, JitterMs = 4.8, Streams = 4, Started = DateTime.Now, PingSamples = mps });
                Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(FindNamed(w, "st-tachimetro")), TimeSpan.FromSeconds(1));
            }
            else if (page == "speedtest-live")
            {
                // durante il test: 11 dei 20 campioni di latenza arrivati, tachimetro in fase «latenza»
                w.Show("speedtest"); var spm = ctx.Module<SpeedModule>(); spm.LiveReset(20);
                foreach (var v in new[] { 14.2, 12.1, 11.8, 13.5, 12.4, 18.9, 12.0, 11.6, 46.3, 12.8, 12.2 }) spm.LiveAdd(v);
                spm.GaugeForTest("ping", 0, -1, -1, 12.4);
                Avalonia.Threading.DispatcherTimer.RunOnce(() => ScrollTo(FindNamed(w, "st-tachimetro")), TimeSpan.FromSeconds(1));
            }
            else if (page == "speedtest-storico")
            {
                w.Show("speedtest");
                var sp = ctx.Module<SpeedModule>();
                var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nk-mock-storico"); try { System.IO.Directory.Delete(dir, true); } catch { }
                var h = new ISinapsiNetworking.Net.SpeedHistory(); var rnd = new Random(7);
                for (int i = 0; i < 14; i++)
                {
                    bool lan = i % 5 == 4;
                    h.Entries.Add(new ISinapsiNetworking.Net.SpeedHistoryEntry { At = new DateTime(2026, 11, 2, 9, 0, 0).AddDays(i * 2).AddHours(rnd.Next(0, 9)), Kind = lan ? "LAN" : "Internet", Engine = lan ? "NKLAN1" : "Cloudflare",
                        Server = lan ? "192.168.10.20:5299" : "Cloudflare · MXP (Milano)", Isp = lan ? "" : "Fibra FTTH Rossi", PublicIp = lan ? "" : "93.41.xxx.xxx", Adapter = "Intel(R) Ethernet I219-LM",
                        Label = i < 7 ? "Ufficio Rossi" : "Magazzino", Location = i < 7 ? "Pescara" : "Chieti", PingMs = lan ? 0.4 : 10 + rnd.NextDouble() * 6, JitterMs = lan ? 0.1 : 0.5 + rnd.NextDouble(),
                        DownMbps = lan ? 940 + rnd.NextDouble() * 3 : 820 + rnd.NextDouble() * 110 - (i == 9 ? 380 : 0), UpMbps = lan ? 936 + rnd.NextDouble() * 4 : 250 + rnd.NextDouble() * 45 });
                }
                ISinapsiNetworking.Net.SpeedHistoryStore.Save(h, dir);
                sp.Select(2); sp.SetHistoryFolderForTest(dir); sp.SelectForTest(1, 4);
            }
            else if (page != "dispositivi") w.Show(page);
        }
    }
}
#endif
