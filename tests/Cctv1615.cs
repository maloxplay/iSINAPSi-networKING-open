// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Net.Cctv;

/// <summary>16.15: reti locali, marca solo con prove forti, telecamere dal MAC (EZVIZ), scoperta completa con ARP, credenziali salvate cifrate. Dati di prova.</summary>
static class Cctv1615
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1615 " + what); } }
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL 1615 {what}: atteso [{exp}] ottenuto [{act}]"); } }

    sealed class FakeArp
    {
        public readonly Dictionary<uint, string> Hosts = new Dictionary<uint, string>();
        public readonly HashSet<uint> Slow = new HashSet<uint>();   // rispondono solo alla seconda richiesta
        readonly Dictionary<uint, int> _tries = new Dictionary<uint, int>();
        public bool IsAvailable => true;
        public string Resolve(uint ip)
        {
            if (!Hosts.TryGetValue(ip, out var m)) return "";
            _tries[ip] = _tries.GetValueOrDefault(ip) + 1;
            if (Slow.Contains(ip) && _tries[ip] < 2) return "";
            return m;
        }
        public IReadOnlyDictionary<uint, string>? ReadTable() => new Dictionary<uint, string>();
    }

    static uint Ip(string s) => Ipv4Subnet.FromIPAddress(IPAddress.Parse(s));

    static string Root() { var d = new DirectoryInfo(AppContext.BaseDirectory); while (d != null) { if (File.Exists(Path.Combine(d.FullName, "data", "cctv-templates.json"))) return d.FullName; d = d.Parent; } return "."; }

    public static (int, int) Run()
    {
        ok = fail = 0;
        // ---- reti locali
        Eq(NetKind.Vpn, LocalNets.Classify(NetworkInterfaceType.Ethernet, "Tailscale", "Tailscale Tunnel", "100.101.1.2"), "tailscale = VPN");
        Eq(NetKind.Vpn, LocalNets.Classify(NetworkInterfaceType.Ethernet, "Ethernet 3", "scheda", "100.70.0.5"), "CGNAT = VPN");
        Eq(NetKind.Virtual, LocalNets.Classify(NetworkInterfaceType.Ethernet, "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", "172.20.0.1"), "WSL = virtuale");
        Eq(NetKind.WiFi, LocalNets.Classify(NetworkInterfaceType.Wireless80211, "Wi-Fi", "Intel Wi-Fi 6", "192.168.8.20"), "Wi-Fi");
        Eq(NetKind.Ethernet, LocalNets.Classify(NetworkInterfaceType.Ethernet, "Ethernet", "Realtek PCIe GbE", "192.168.8.10"), "Ethernet");
        var nets = new List<LocalNet>
        {
            new LocalNet { Adapter = "Tailscale", Kind = NetKind.Vpn, Ip = "100.101.1.2", Prefix = 32 },
            new LocalNet { Adapter = "Wi-Fi", Kind = NetKind.WiFi, Ip = "192.168.8.20", Prefix = 24, HasGateway = true },
            new LocalNet { Adapter = "Ethernet", Kind = NetKind.Ethernet, Ip = "192.168.8.10", Prefix = 24, HasGateway = true },
        };
        Eq("Ethernet", nets[LocalNets.DefaultIndex(nets)].Adapter, "predefinita: Ethernet con gateway");
        nets[2].HasGateway = false; nets.RemoveAt(2);
        Eq("Wi-Fi", nets[LocalNets.DefaultIndex(nets)].Adapter, "predefinita: Wi-Fi con gateway");
        Eq(-1, LocalNets.DefaultIndex(new List<LocalNet> { nets[0] }), "solo VPN: nessuna scelta automatica");
        True(LocalNets.LargeWarning("10.0.0.0/16") != null, "avviso rete grande");
        True(LocalNets.LargeWarning("192.168.8.0/24") == null, "nessun avviso /24");

        // ---- OUI telecamere
        Eq("EZVIZ", CameraOui.Match("Hangzhou Ezviz Software Co.,Ltd.").brand, "OUI EZVIZ");
        Eq("Hikvision", CameraOui.Match("Hangzhou Hikvision Digital Technology Co.,Ltd.").brand, "OUI Hikvision");
        Eq("Dahua", CameraOui.Match("Zhejiang Dahua Technology Co., Ltd.").brand, "OUI Dahua");
        Eq("Reolink", CameraOui.Match("Reolink Innovation Limited").brand, "OUI Reolink");
        True(!CameraOui.Match("TP-LINK TECHNOLOGIES CO.,LTD.").dedicated, "TP-Link condiviso");
        Eq("", CameraOui.Match("Intel Corporate").brand, "Intel non è una telecamera");

        // ---- scoperta: apparato che risponde solo all'ARP
        var arp = new FakeArp();
        arp.Hosts[Ip("192.0.2.10")] = "AA:BB:CC:00:00:10";
        arp.Hosts[Ip("192.0.2.11")] = "58:8F:CF:00:00:11"; arp.Slow.Add(Ip("192.0.2.11"));
        var hd = new HostDiscovery { ArpResolve = arp.Resolve, ArpTable = arp.ReadTable, Passive = false, UdpProbe = false, TcpTimeoutMs = 150, PingTimeoutMs = 150 };
        hd.PingFunc = (ip, ct) => Task.FromResult(ip == Ip("192.0.2.12"));
        hd.TcpFunc = (ip, p, ct) => Task.FromResult(ip == Ip("192.0.2.13") && p == 9010);
        var targets = Enumerable.Range(10, 6).Select(i => Ip("192.0.2." + i)).ToList();
        var local = new List<Ipv4Subnet> { new Ipv4Subnet(Ip("192.0.2.0"), 24) };
        var (hosts, arpUsed, warn) = hd.RunAsync(targets, local, null, CancellationToken.None).GetAwaiter().GetResult();
        True(arpUsed, "ARP usato nella subnet locale");
        Eq("", warn, "nessun avviso in subnet locale");
        var h10 = hosts.FirstOrDefault(h => h.IpText == "192.0.2.10");
        True(h10 != null && h10.Methods.Contains("ARP"), "apparato solo ARP elencato (metodi: " + (h10?.MethodsText ?? "assente") + ")");
        var h11 = hosts.FirstOrDefault(h => h.IpText == "192.0.2.11");
        True(h11 != null && h11.Methods.Contains("ARP"), "apparato Wi-Fi lento trovato alla seconda passata ARP");
        True(hosts.Any(h => h.IpText == "192.0.2.12" && h.Methods.Contains("ping")), "apparato trovato con ping");
        True(hosts.Any(h => h.IpText == "192.0.2.13" && h.Methods.Contains("porta")), "apparato trovato dalla porta 9010");
        True(!hosts.Any(h => h.IpText == "192.0.2.14" || h.IpText == "192.0.2.15"), "indirizzi senza risposta non elencati");
        var (_, _, warn2) = hd.RunAsync(new List<uint> { Ip("198.51.100.5") }, local, null, CancellationToken.None).GetAwaiter().GetResult();
        True(warn2.Contains("ARP non attraversa i router"), "avviso rete instradata");

        // ---- TVCC: marca solo con prove forti, EZVIZ dal MAC senza streaming
        var tdir = Path.Combine(Path.GetTempPath(), "isinapsi-db-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tdir);
        var tstore = new CctvTemplateStore(tdir, File.ReadAllText(Path.Combine(Root(), "data", "cctv-templates.json")));
        var db = tstore.Effective;
        var eng = new CctvEngine(tstore) { RtspProbe = (ip, p, ct) => Task.FromResult((false, "")) };
        var zima = new CctvDevice { Ip = "192.168.8.138" }; zima.OpenPorts.Add(8000); zima.OpenPorts.Add(80);
        zima.Evidence.Add("porta 8000 (SDK Hikvision o simili)"); zima.Evidence.Add("web: MiniServ");
        eng.Fingerprint(zima);
        Eq("", zima.Vendor, "porta 8000 da sola non assegna Hikvision");
        var hik = new CctvDevice { Ip = "192.168.8.50" }; hik.Evidence.Add("web: App-webs/");
        eng.Fingerprint(hik);
        Eq("Hikvision", hik.Vendor, "banner App-webs = Hikvision");

        var closed = FreePort(); // porta chiusa
        var ez = "127.0.0.2";
        var macs = new Dictionary<string, string> { [ez] = "58:8F:CF:11:22:33", ["127.0.0.3"] = "00:11:22:33:44:55" };
        var list = eng.DiscoverAsync(new[] { ez, "127.0.0.3" }, Array.Empty<IPAddress>(), ip => macs.GetValueOrDefault(ip, ""),
            mac => mac.StartsWith("58:8F:CF") ? "Hangzhou Ezviz Software Co.,Ltd." : "Intel Corporate",
            (l, ms, c) => Task.FromResult(new List<OnvifProbeMatch>()), null, CancellationToken.None).GetAwaiter().GetResult();
        var ezD = list.FirstOrDefault(d => d.Ip == ez);
        True(ezD != null, "EZVIZ senza porte aperte elencata grazie al MAC");
        True(!list.Any(d => d.Ip == "127.0.0.3"), "apparato senza porte e MAC non di telecamera non elencato");
        if (ezD != null)
        {
            var row = CctvResults.Row(ezD);
            Eq("Telecamera rilevata (MAC), streaming locale non attivo", row.StatusText, "stato EZVIZ senza streaming");
            Eq("Spento", row.OnvifState, "ONVIF spento");
            Eq("Spento", row.RtspState, "RTSP spento");
            True(row.Camera && row.StreamOff, "EZVIZ conta come telecamera con protocolli spenti");
            True(row.Hint.Contains("codice di verifica"), "suggerimento EZVIZ");
            Eq("EZVIZ", row.Brand, "marca EZVIZ dal MAC");
        }
        var zrow = CctvResults.Row(zima);
        Eq("sconosciuto", zrow.Brand, "ZimaBoard: marca sconosciuto");
        Eq("porte video aperte, non confermato", zrow.StatusText, "ZimaBoard non confermato");
        True(zrow.Unconfirmed, "ZimaBoard non conta come telecamera");
        var bar = CctvSummary.Bar(list.Select(CctvResults.Row).Append(zrow));
        True(bar.StartsWith("Trovate 1 telecamere (0 con RTSP/ONVIF attivo, 1 con protocolli spenti)") && bar.Contains("1 apparati non confermati"), "barra riepilogo: " + bar);

        var ezv = tstore.Effective.Vendors.First(v => v.Id == "ezviz");
        foreach (var p in new[] { "/h264_stream", "/H.264", "/Streaming/Channels/101" }) True(ezv.Templates.Any(t => t.Main == p), "modello EZVIZ " + p);
        True(tstore.Effective.Vendors.First(v => v.Id == "tplink-tapo").Templates.Any(t => t.Main == "/stream1"), "modello Tapo stream1");

        // ---- credenziali salvate
        var dir = Path.Combine(Path.GetTempPath(), "isinapsi-cred-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var st = new CctvCredentialStore(dir);
            st.Load();
            st.Remember("192.168.8.64", "admin", "ABCDEF", "58:8F:CF:11:22:33", "EZVIZ ingresso");
            var raw = File.ReadAllBytes(st.FilePath);
            True(!Encoding.UTF8.GetString(raw).Contains("ABCDEF") && !Encoding.UTF8.GetString(raw).Contains("admin"), "file cifrato: nessuna password in chiaro");
            True(st.FilePath.StartsWith(dir), "file nella cartella dati");
            // portabilità: nuova istanza, come dopo la copia su un altro PC
            var st2 = new CctvCredentialStore(dir); st2.Load();
            Eq("ABCDEF", st2.Find("192.168.8.64")?.Password ?? "", "round-trip portatile");
            Eq("admin", st2.Find("192.168.8.99", "58-8f-cf-11-22-33")?.User ?? "", "ricerca per MAC se l'IP cambia");
            Eq(1, st2.Items.Count, "una credenziale");
            // password principale
            st2.SetMasterPassword("chiavetta-2026");
            True(new CctvCredentialStore(dir).HasMasterPassword, "modalità password principale");
            var st3 = new CctvCredentialStore(dir);
            bool asked = false; try { st3.Load(); } catch (CctvMasterPasswordRequired) { asked = true; }
            True(asked, "senza password principale chiede la password");
            bool wrong = false; try { new CctvCredentialStore(dir).Load("sbagliata"); } catch (InvalidDataException) { wrong = true; }
            True(wrong, "password principale errata rifiutata");
            var st4 = new CctvCredentialStore(dir); st4.Load("chiavetta-2026");
            Eq("ABCDEF", st4.Find("192.168.8.64")?.Password ?? "", "round-trip con password principale");
            st4.Remember("192.168.8.65", "admin", "XYZWVK");
            var st5 = new CctvCredentialStore(dir); st5.Load("chiavetta-2026");
            Eq(2, st5.Items.Count, "salvataggio in modalità password principale");
            st5.SetMasterPassword(null);
            var st6 = new CctvCredentialStore(dir); st6.Load();
            Eq(2, st6.Items.Count, "ritorno alla modalità portatile");
            True(!Encoding.UTF8.GetString(File.ReadAllBytes(st6.FilePath)).Contains("XYZWVK"), "ancora cifrato");
            st6.Delete("192.168.8.65"); Eq(1, st6.Items.Count, "elimina");
            st6.DeleteAll(); Eq(0, st6.Items.Count, "elimina tutte");
            // rapporti e sessioni senza credenziali
            var dev = new CctvDevice { Ip = "192.168.8.64", Vendor = "EZVIZ" };
            var xml = CctvReport.ToXml(new List<CctvDevice> { dev }, null, "x", "x");
            True(!xml.ToString().Contains("ABCDEF"), "sessione XML senza password salvata");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
        return (ok, fail);
    }

    static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
}

