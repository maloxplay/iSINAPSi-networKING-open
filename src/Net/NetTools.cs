// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    // ==================================================================================== 1. calcolatore IP
    /// <summary>alpha14: IPv6 (rete, primo/ultimo, numero indirizzi, forma estesa/compatta, tipo, ip6.arpa) e wildcard ACL IPv4.</summary>
    public static class IpCalc
    {
        public sealed class V6 { public string Input = "", Network = "", First = "", Last = "", Expanded = "", Compressed = "", Type = "", Arpa = "", Count = ""; public int Prefix; public BigInteger Addresses; }

        public static bool TryV6(string text, out V6 r, out string error)
        {
            r = new V6 { Input = text ?? "" }; error = "";
            var t = (text ?? "").Trim(); int prefix = 128;
            var slash = t.IndexOf('/');
            if (slash >= 0) { if (!int.TryParse(t[(slash + 1)..], out prefix) || prefix < 0 || prefix > 128) { error = "Prefisso IPv6 non valido (0-128)."; return false; } t = t[..slash]; }
            if (!IPAddress.TryParse(t, out var a) || a.AddressFamily != AddressFamily.InterNetworkV6) { error = "Indirizzo IPv6 non valido (es. 2001:db8::1/64)."; return false; }
            var b = a.GetAddressBytes(); var net = (byte[])b.Clone(); var last = (byte[])b.Clone();
            for (int i = 0; i < 128; i++) if (i >= prefix) { net[i / 8] &= (byte)~(0x80 >> (i % 8)); last[i / 8] |= (byte)(0x80 >> (i % 8)); }
            r.Prefix = prefix; r.Addresses = BigInteger.One << (128 - prefix);
            r.Network = new IPAddress(net) + "/" + prefix; r.First = new IPAddress(net).ToString(); r.Last = new IPAddress(last).ToString();
            r.Expanded = string.Join(":", Enumerable.Range(0, 8).Select(i => (b[2 * i] << 8 | b[2 * i + 1]).ToString("x4")));
            r.Compressed = new IPAddress(b).ToString();
            r.Type = Type6(b);
            r.Arpa = string.Join(".", r.Expanded.Replace(":", "").Reverse()) + ".ip6.arpa";
            r.Count = prefix >= 64 ? r.Addresses.ToString("N0", CultureInfo.GetCultureInfo("it-IT")) : $"2^{128 - prefix} (" + (prefix <= 64 ? "subnet /64: " + (BigInteger.One << (64 - prefix)).ToString("N0", CultureInfo.GetCultureInfo("it-IT")) : "") + ")";
            return true;
        }
        public static string Type6(byte[] b)
        {
            if (b.All(x => x == 0)) return "non specificato (::)";
            if (b.Take(15).All(x => x == 0) && b[15] == 1) return "loopback (::1)";
            if (b[0] == 0xFF) return "multicast (ff00::/8)";
            if (b[0] == 0xFE && (b[1] & 0xC0) == 0x80) return "link-local (fe80::/10)";
            if ((b[0] & 0xFE) == 0xFC) return "unique local ULA (fc00::/7), privato";
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8) return "documentazione (2001:db8::/32)";
            if (b.Take(10).All(x => x == 0) && b[10] == 0xFF && b[11] == 0xFF) return "IPv4 mappato (::ffff:0:0/96)";
            if ((b[0] & 0xE0) == 0x20) return "global unicast (2000::/3), pubblico";
            return "riservato";
        }
        public static uint Wildcard(int prefix) => ~Ipv4Subnet.PrefixToMask(prefix);
        /// <summary>Righe ACL pronte (Cisco con wildcard, MikroTik con CIDR).</summary>
        public static List<(string k, string v)> Acl(Ipv4Subnet s)
        {
            var wc = Ipv4Subnet.ToIp(Wildcard(s.Prefix)); var net = Ipv4Subnet.ToIp(s.Network);
            return new List<(string, string)> {
                ("Wildcard", wc),
                ("ACL standard (Cisco)", $"access-list 10 permit {net} {wc}"),
                ("ACL estesa (Cisco)", $"permit ip {net} {wc} any"),
                ("OSPF (Cisco)", $"network {net} {wc} area 0"),
                ("Indirizzo per firewall (CIDR)", $"{net}/{s.Prefix}"),
            };
        }
    }

    // ==================================================================================== 2. scansione porte e servizi
    public sealed class PortHit { public uint Ip; public int Port; public bool Open; public double Ms; public string Service = "", Banner = "", Note = ""; public string IpText => Ipv4Subnet.ToIp(Ip); }

    public static class PortScan
    {
        public const string DefaultPorts = "21,22,23,25,53,80,110,139,143,161,443,445,554,1883,3389,5060,8080,8291,8443,8728,9100";
        /// <summary>Valutazione di esposizione per servizio (italiano).</summary>
        public static string Exposure(int port, string banner) => port switch
        {
            23 => "Telnet: gestione NON cifrata, credenziali in chiaro: disattivare e usare SSH",
            21 => "FTP: credenziali in chiaro: preferire SFTP/FTPS",
            80 or 8080 => "HTTP: pagina di gestione non cifrata: preferire HTTPS",
            22 => "SSH: cifrato; verificare utenti, chiavi e aggiornamenti",
            443 or 8443 => "HTTPS: cifrato; verificare certificato e accesso",
            445 or 139 => "SMB/NetBIOS: condivisioni file: non esporre fuori dalla LAN",
            3389 => "RDP: desktop remoto: non esporre su Internet, usare VPN",
            161 => "SNMP (TCP): verificare community/credenziali",
            8291 => "gestione remota del router: limitare alle reti di gestione",
            8728 => "API router non cifrata: disattivare se non usata",
            1883 => "MQTT non cifrato",
            5060 => "SIP: centralino/telefono: limitare all'interno",
            554 => "RTSP: flusso video telecamera",
            9100 => "stampa di rete (RAW): limitare alle reti di gestione",
            _ => ""
        };
        /// <summary>Solo host della rete del cliente: indirizzi privati (RFC 1918, CGNAT escluso) e dentro le sottoreti locali dell'host.</summary>
        public static string? OutsideReason(IEnumerable<uint> targets, IEnumerable<Ipv4Subnet> local)
        {
            var loc = local.ToList();
            foreach (var t in targets)
            {
                bool priv = (t >> 24) == 10 || (t >> 20) == (172 << 4 | 1) || (t >> 16) == (192 << 8 | 168);
                if (!priv) return $"{Ipv4Subnet.ToIp(t)} non è un indirizzo privato della rete del cliente: la scansione si fa solo sulla LAN.";
                if (loc.Count > 0 && !loc.Any(s => (t & s.Mask) == s.Network)) return $"{Ipv4Subnet.ToIp(t)} non è in una sottorete collegata a questo host ({string.Join(", ", loc)}).";
            }
            return null;
        }
        public static string ParseBanner(int port, byte[] data, int n)
        {
            if (n <= 0) return "";
            if (data[0] == 0xFF) return "negoziazione Telnet";
            var s = Encoding.ASCII.GetString(data, 0, n);
            var srv = s.Split('\n').FirstOrDefault(l => l.StartsWith("Server:", StringComparison.OrdinalIgnoreCase));
            if (srv != null) return srv.Trim();
            var first = s.Split('\n')[0].Trim();
            return new string(first.Where(ch => ch >= 32 && ch < 127).Take(90).ToArray());
        }
        /// <summary>
        /// Scansione TCP connect. alpha14.2 (crash su Windows reale): ogni singola prova è protetta (nessuna eccezione esce da un
        /// task), la cancellazione con «Ferma» attende la fine dei task prima di liberare il semaforo (prima: ObjectDisposedException
        /// nei task ancora attivi) e il callback di avanzamento non può far cadere la scansione.
        /// </summary>
        public static async Task<List<PortHit>> RunAsync(IList<uint> targets, IList<int> ports, int timeoutMs, int parallel, IProgress<(int done, int total)>? progress, CancellationToken ct)
        {
            var res = new System.Collections.Concurrent.ConcurrentBag<PortHit>(); int done = 0, total = targets.Count * ports.Count;
            var sem = new SemaphoreSlim(Math.Max(1, Math.Min(parallel, 256)));
            var tasks = new List<Task>();
            void Report() { try { progress?.Report((Interlocked.Increment(ref done), total)); } catch { } }
            try
            {
                foreach (var ip in targets) foreach (var port in ports)
                    {
                        if (port < 1 || port > 65535) { Report(); continue; }
                        await sem.WaitAsync(ct).ConfigureAwait(false);
                        tasks.Add(Task.Run(async () =>
                        {
                            try
                            {
                                using var c = new TcpClient(); var sw = Stopwatch.StartNew();
                                using var to = CancellationTokenSource.CreateLinkedTokenSource(ct); to.CancelAfter(timeoutMs);
                                try { await c.ConnectAsync(Ipv4Subnet.ToIPAddress(ip), port, to.Token).ConfigureAwait(false); } catch { return; }
                                var hit = new PortHit { Ip = ip, Port = port, Open = true, Ms = sw.Elapsed.TotalMilliseconds, Service = PortCatalog.Name(port) };
                                try
                                {
                                    var st = c.GetStream(); st.ReadTimeout = 800;
                                    if (port is 80 or 8080 or 8000) { var q = Encoding.ASCII.GetBytes($"HEAD / HTTP/1.0\r\nHost: {hit.IpText}\r\n\r\n"); await st.WriteAsync(q, ct).ConfigureAwait(false); }
                                    var buf = new byte[512]; using var rt = CancellationTokenSource.CreateLinkedTokenSource(ct); rt.CancelAfter(900);
                                    int n = await st.ReadAsync(buf, rt.Token).ConfigureAwait(false); hit.Banner = ParseBanner(port, buf, n);
                                }
                                catch { }
                                hit.Note = Exposure(port, hit.Banner);
                                res.Add(hit);
                            }
                            catch { /* qualsiasi errore di una singola prova (socket esauriti, rete giù…): porta non segnata aperta */ }
                            finally { try { sem.Release(); } catch { } Report(); }
                        }, CancellationToken.None));
                    }
            }
            catch (OperationCanceledException) { }
            try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
            sem.Dispose();
            return res.OrderBy(h => h.Ip).ThenBy(h => h.Port).ToList();
        }
    }

    // ==================================================================================== 3. DHCP abusivo
    public sealed class DhcpOffer { public string Server = "", Offered = "", Mask = "", Router = "", Dns = "", Domain = "", FromIp = "", FromMac = ""; public int LeaseS; public double Ms; }
    public static class Dhcp
    {
        public static byte[] Discover(uint xid, byte[] mac)
        {
            var p = new List<byte>(new byte[236]);
            p[0] = 1; p[1] = 1; p[2] = 6; p[4] = (byte)(xid >> 24); p[5] = (byte)(xid >> 16); p[6] = (byte)(xid >> 8); p[7] = (byte)xid;
            p[10] = 0x80; // broadcast: le risposte arrivano anche senza indirizzo
            for (int i = 0; i < 6; i++) p[28 + i] = mac[i];
            p.AddRange(new byte[] { 99, 130, 83, 99, 53, 1, 1, 55, 6, 1, 3, 6, 15, 51, 54, 61, 7, 1 }); p.AddRange(mac);
            p.AddRange(new byte[] { 12, 13 }); p.AddRange(Encoding.ASCII.GetBytes("networKING-dh"));
            p.Add(255); while (p.Count < 300) p.Add(0);
            return p.ToArray();
        }
        /// <summary>MAC amministrato localmente casuale (02:…): il server non associa l'offerta all'host reale.</summary>
        public static byte[] RandomMac() { var m = new byte[6]; Random.Shared.NextBytes(m); m[0] = (byte)((m[0] & 0xFE) | 0x02); return m; }
        public static DhcpOffer? ParseOffer(byte[] b, uint xid)
        {
            if (b.Length < 240 || b[0] != 2) return null;
            uint x = (uint)(b[4] << 24 | b[5] << 16 | b[6] << 8 | b[7]); if (x != xid) return null;
            if (!(b[236] == 99 && b[237] == 130 && b[238] == 83 && b[239] == 99)) return null;
            var o = new DhcpOffer { Offered = $"{b[16]}.{b[17]}.{b[18]}.{b[19]}" }; int type = 0;
            string Ip4(int i) => $"{b[i]}.{b[i + 1]}.{b[i + 2]}.{b[i + 3]}";
            for (int i = 240; i < b.Length;)
            {
                int code = b[i]; if (code == 255) break; if (code == 0) { i++; continue; }
                if (i + 1 >= b.Length) break; int len = b[i + 1]; int v = i + 2; if (v + len > b.Length) break;
                switch (code)
                {
                    case 53: type = b[v]; break;
                    case 54 when len >= 4: o.Server = Ip4(v); break;
                    case 1 when len >= 4: o.Mask = Ip4(v); break;
                    case 3 when len >= 4: o.Router = Ip4(v); break;
                    case 6: o.Dns = string.Join(", ", Enumerable.Range(0, len / 4).Select(k => Ip4(v + 4 * k))); break;
                    case 15: o.Domain = Encoding.ASCII.GetString(b, v, len).TrimEnd('\0'); break;
                    case 51 when len >= 4: o.LeaseS = b[v] << 24 | b[v + 1] << 16 | b[v + 2] << 8 | b[v + 3]; break;
                }
                i = v + len;
            }
            return type == 2 ? o : null;
        }
        /// <summary>Diagnosi: nessun server, uno solo (ok), più server (DHCP abusivo/secondario), server diverso dall'atteso.</summary>
        public static List<string> Diagnose(IReadOnlyList<DhcpOffer> offers, string expected = "")
        {
            var l = new List<string>(); var servers = offers.Select(o => o.Server.Length > 0 ? o.Server : o.FromIp).Distinct().ToList();
            if (servers.Count == 0) { l.Add("Nessuna risposta DHCP: nessun server attivo su questa rete/VLAN, oppure la scheda non è collegata (o il pacchetto è filtrato)."); return l; }
            if (servers.Count == 1) l.Add($"Un solo server DHCP: {servers[0]} (gateway offerto {offers[0].Router}, DNS {offers[0].Dns}). Nessun DHCP abusivo rilevato.");
            else l.Add($"⚠ {servers.Count} SERVER DHCP rispondono: {string.Join(", ", servers)}. Uno è probabilmente abusivo (router domestico, AP in modalità router, telefono in hotspot) o un secondo server non coordinato: i client possono ricevere gateway/DNS sbagliati.");
            if (expected.Length > 0 && servers.Any(s => s != expected)) l.Add($"⚠ Server non attesi (atteso {expected}): {string.Join(", ", servers.Where(s => s != expected))}.");
            foreach (var g in offers.GroupBy(o => o.Server)) { var f = g.First(); if (f.Router.Length > 0 && f.Mask.Length > 0 && Ipv4Subnet.TryParseIp(f.Router, out var r) && Ipv4Subnet.TryParseIp(f.Offered, out var a) && Ipv4Subnet.TryParseIp(f.Mask, out var m) && (r & m) != (a & m)) l.Add($"⚠ {g.Key}: il gateway offerto {f.Router} non è nella sottorete dell'indirizzo offerto {f.Offered}/{f.Mask}."); }
            return l;
        }
        public static async Task<List<DhcpOffer>> ProbeAsync(IPAddress local, int seconds, CancellationToken ct)
        {
            var offers = new List<DhcpOffer>(); uint xid = (uint)Random.Shared.Next();
            using var u = new UdpClient(AddressFamily.InterNetwork);
            u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true); u.EnableBroadcast = true;
            try { u.Client.Bind(new IPEndPoint(local, 68)); }
            catch (SocketException ex) { throw new InvalidOperationException($"Porta UDP 68 non disponibile su {local} ({ex.SocketErrorCode}): serve eseguire networKING come amministratore; su alcuni sistemi il client DHCP la occupa in esclusiva.", ex); }
            var pkt = Discover(xid, RandomMac()); var sw = Stopwatch.StartNew();
            for (int k = 0; k < 2; k++) await u.SendAsync(pkt, pkt.Length, new IPEndPoint(IPAddress.Broadcast, 67)).ConfigureAwait(false);
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct); to.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(seconds, 2, 30)));
            while (!to.IsCancellationRequested)
            {
                try
                {
                    var r = await u.ReceiveAsync(to.Token).ConfigureAwait(false);
                    var o = ParseOffer(r.Buffer, xid); if (o == null) continue;
                    o.FromIp = r.RemoteEndPoint.Address.ToString(); o.Ms = sw.Elapsed.TotalMilliseconds;
                    if (!offers.Any(x => x.Server == o.Server && x.Offered == o.Offered)) offers.Add(o);
                }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { break; }
            }
            return offers;
        }
    }

    // ==================================================================================== 4. analisi DNS
    public sealed class DnsProbe { public string Server = "", Name = "", Answer = "", Rcode = ""; public double Ms = -1; public bool Ok; }
    public static class DnsAnalysis
    {
        public static readonly string[] DefaultNames = { "www.google.com", "teams.microsoft.com", "web.whatsapp.com", "www.cloudflare.com", "www.repubblica.it" };
        public static readonly string[] PublicServers = { "1.1.1.1", "8.8.8.8", "9.9.9.9" };
        public sealed class ServerStats { public string Server = ""; public int Ok, Fail; public double Min = double.NaN, Avg = double.NaN, Max = double.NaN, P95 = double.NaN; public bool Hijack; public string Note = ""; }
        public static List<ServerStats> Stats(IEnumerable<DnsProbe> probes, IEnumerable<(string server, bool hijack)>? hijack = null)
        {
            var hj = (hijack ?? Array.Empty<(string, bool)>()).ToDictionary(x => x.Item1, x => x.Item2);
            return probes.GroupBy(p => p.Server).Select(g =>
            {
                var ok = g.Where(p => p.Ok && p.Ms >= 0).Select(p => p.Ms).OrderBy(x => x).ToList();
                var s = new ServerStats { Server = g.Key, Ok = ok.Count, Fail = g.Count() - ok.Count, Hijack = hj.TryGetValue(g.Key, out var h) && h };
                if (ok.Count > 0) { s.Min = ok[0]; s.Max = ok[^1]; s.Avg = ok.Average(); s.P95 = ok[Math.Min(ok.Count - 1, (int)Math.Ceiling(ok.Count * 0.95) - 1)]; }
                s.Note = s.Fail > 0 && s.Ok == 0 ? "non risponde" : s.Hijack ? "⚠ risponde a nomi inesistenti (dirottamento NXDOMAIN)" : s.Avg > 150 ? "lento" : s.Avg > 60 ? "accettabile" : "veloce";
                return s;
            }).OrderBy(s => double.IsNaN(s.Avg) ? double.MaxValue : s.Avg).ToList();
        }
        /// <summary>Differenze di risposta fra server per lo stesso nome (possibile DNS filtrato/alterato o CDN diverse).</summary>
        public static List<string> Differences(IEnumerable<DnsProbe> probes) =>
            probes.Where(p => p.Ok).GroupBy(p => p.Name).Where(g => g.Select(p => p.Answer).Distinct().Count() > 1 && g.Any(p => p.Answer.Length == 0))
                  .Select(g => $"{g.Key}: alcuni server non restituiscono indirizzi ({string.Join("; ", g.Select(p => p.Server + "=" + (p.Answer.Length > 0 ? p.Answer : p.Rcode)).Distinct())})").ToList();
        public static string RandomName() => "nk-" + Guid.NewGuid().ToString("N")[..12] + ".invalid-test-" + Random.Shared.Next(1000, 9999) + ".com";
    }

    // ==================================================================================== 5. ping multiplo
    public sealed class PingTarget
    {
        public string Host = ""; public int Sent, Lost; public double Last = -1, Min = double.NaN, Max = double.NaN, Sum, Jitter; public DateTime? LastReply; public string State = "—";
        public List<double> Samples = new List<double>();
        public double Avg => Sent - Lost > 0 ? Sum / (Sent - Lost) : double.NaN;
        public double LossPct => Sent == 0 ? 0 : 100.0 * Lost / Sent;
        public void Add(double ms, DateTime now)
        {
            Sent++; Samples.Add(ms); if (Samples.Count > 600) Samples.RemoveAt(0);
            if (ms < 0) { Lost++; State = Sent - Lost == 0 || Samples.TakeLast(3).All(x => x < 0) ? "NON RISPONDE" : "perdite"; Last = -1; return; }
            if (Last >= 0) Jitter += (Math.Abs(ms - Last) - Jitter) / 16; // RFC 3550
            Last = ms; Sum += ms; LastReply = now; Min = double.IsNaN(Min) ? ms : Math.Min(Min, ms); Max = double.IsNaN(Max) ? ms : Math.Max(Max, ms);
            State = ms > 100 ? "lento" : "ok";
        }
    }

    // ==================================================================================== 6. LLDP / CDP passivo
    public sealed class Neighbor { public string Proto = "", Chassis = "", Port = "", PortDesc = "", SystemName = "", SystemDesc = "", Mgmt = "", Caps = "", Vlan = "", Platform = "", Duplex = "", Poe = ""; public int Ttl; public string SrcMac = "";
        /// <summary>16.11 fix: VLAN in forma strutturata (0 = non annunciata).</summary>
        public int Pvid, NativeVlan, VoiceVlan; public List<int> Ppvids = new List<int>(); public List<(int id, string name)> VlanNames = new List<(int, string)>(); }
    public static class Discovery
    {
        static readonly byte[] CdpMac = { 0x01, 0x00, 0x0C, 0xCC, 0xCC, 0xCC };
        static string Mac(byte[] b, int o) => string.Join(":", Enumerable.Range(0, 6).Select(i => b[o + i].ToString("X2")));
        static string Ascii(byte[] b, int o, int n) => new string(Encoding.UTF8.GetString(b, o, Math.Max(0, Math.Min(n, b.Length - o))).Where(c => c >= 32 || c == '\n').ToArray()).Trim();
        static string AddV(string a, string b) => a.Length > 0 ? a + " · " + b : b;
        static string Caps(int v, string[] names) => string.Join(", ", names.Select((n, i) => (v & (1 << i)) != 0 ? n : null).Where(n => n != null));

        /// <summary>Riconosce e decodifica un frame Ethernet LLDP (0x88CC) o CDP (01:00:0C:CC:CC:CC, SNAP 0x2000).</summary>
        public static Neighbor? Parse(byte[] f)
        {
            if (f.Length < 22) return null;
            int et = f[12] << 8 | f[13]; int off = 14;
            if (et == 0x8100 && f.Length > 18) { et = f[16] << 8 | f[17]; off = 18; }
            if (et == 0x88CC) return Lldp(f, off);
            if (f.Take(6).SequenceEqual(CdpMac) && et <= 1500 && f.Length > off + 8 && f[off] == 0xAA && f[off + 1] == 0xAA && f[off + 6] == 0x20 && f[off + 7] == 0x00) return Cdp(f, off + 8);
            return null;
        }
        static Neighbor Lldp(byte[] f, int p)
        {
            var n = new Neighbor { Proto = "LLDP", SrcMac = Mac(f, 6) };
            while (p + 2 <= f.Length)
            {
                int t = f[p] >> 1, len = (f[p] & 1) << 8 | f[p + 1]; int v = p + 2; if (t == 0 || v + len > f.Length) break;
                switch (t)
                {
                    case 1: n.Chassis = f[v] == 4 && len == 7 ? Mac(f, v + 1) : f[v] == 5 && len >= 6 && f[v + 1] == 1 ? $"{f[v + 2]}.{f[v + 3]}.{f[v + 4]}.{f[v + 5]}" : Ascii(f, v + 1, len - 1); break;
                    case 2: n.Port = f[v] == 3 && len == 7 ? Mac(f, v + 1) : Ascii(f, v + 1, len - 1); break;
                    case 3: n.Ttl = f[v] << 8 | f[v + 1]; break;
                    case 4: n.PortDesc = Ascii(f, v, len); break;
                    case 5: n.SystemName = Ascii(f, v, len); break;
                    case 6: n.SystemDesc = Ascii(f, v, len); break;
                    case 7: if (len >= 4) n.Caps = Caps(f[v + 2] << 8 | f[v + 3], new[] { "altro", "ripetitore", "bridge/switch", "AP Wi-Fi", "router", "telefono", "DOCSIS", "stazione", "C-VLAN", "S-VLAN", "TPMR" }); break;
                    case 8: if (len >= 6 && f[v + 1] == 1) n.Mgmt = $"{f[v + 2]}.{f[v + 3]}.{f[v + 4]}.{f[v + 5]}"; break;
                    case 127 when len >= 4:
                        if (f[v] == 0x00 && f[v + 1] == 0x80 && f[v + 2] == 0xC2 && f[v + 3] == 1 && len >= 6) { n.Pvid = f[v + 4] << 8 | f[v + 5]; n.Vlan = AddV(n.Vlan, "PVID " + n.Pvid); }
                        else if (f[v] == 0x00 && f[v + 1] == 0x80 && f[v + 2] == 0xC2 && f[v + 3] == 2 && len >= 7) { int pp = f[v + 5] << 8 | f[v + 6]; if (pp > 0 && (f[v + 4] & 2) != 0 && !n.Ppvids.Contains(pp)) { n.Ppvids.Add(pp); n.Vlan = AddV(n.Vlan, "PPVID " + pp); } }
                        else if (f[v] == 0x00 && f[v + 1] == 0x80 && f[v + 2] == 0xC2 && f[v + 3] == 3 && len >= 7) { int id = f[v + 4] << 8 | f[v + 5]; int nl = Math.Min(f[v + 6], len - 7); var nm = Ascii(f, v + 7, nl); if (id > 0 && !n.VlanNames.Any(x => x.id == id)) { n.VlanNames.Add((id, nm)); n.Vlan = AddV(n.Vlan, "VLAN " + id + (nm.Length > 0 ? " «" + nm + "»" : "")); } }
                        else if (f[v] == 0x00 && f[v + 1] == 0x12 && f[v + 2] == 0xBB && f[v + 3] == 2 && len >= 8 && (f[v + 4] == 1 || f[v + 4] == 2)) { int pol = f[v + 5] << 16 | f[v + 6] << 8 | f[v + 7]; int vid = (pol >> 9) & 0xFFF; if ((pol & 0x800000) == 0 && vid > 0 && n.VoiceVlan == 0) { n.VoiceVlan = vid; n.Vlan = AddV(n.Vlan, "VLAN voce " + vid); } }
                        else if (f[v] == 0x00 && f[v + 1] == 0x12 && f[v + 2] == 0x0F && f[v + 3] == 2) n.Poe = "PoE (802.3) supportato";
                        else if (f[v] == 0x00 && f[v + 1] == 0x12 && f[v + 2] == 0x0F && f[v + 3] == 1 && len >= 9) n.Duplex = (f[v + 8] & 1) == 1 ? "full duplex" : "half duplex";
                        break;
                }
                p = v + len;
            }
            return n;
        }
        static Neighbor Cdp(byte[] f, int p)
        {
            var n = new Neighbor { Proto = "CDP", SrcMac = Mac(f, 6) };
            if (p + 4 > f.Length) return n; n.Ttl = f[p + 1]; p += 4;
            while (p + 4 <= f.Length)
            {
                int t = f[p] << 8 | f[p + 1], len = f[p + 2] << 8 | f[p + 3]; int v = p + 4; if (len < 4 || p + len > f.Length) break; int dl = len - 4;
                switch (t)
                {
                    case 0x01: n.SystemName = n.Chassis = Ascii(f, v, dl); break;
                    case 0x02: { if (dl >= 4) { int cnt = f[v] << 24 | f[v + 1] << 16 | f[v + 2] << 8 | f[v + 3]; int q = v + 4; if (cnt > 0 && q + 9 <= f.Length && f[q] == 1 && f[q + 2] == 0xCC) { int al = f[q + 3] << 8 | f[q + 4]; if (al == 4) n.Mgmt = $"{f[q + 5]}.{f[q + 6]}.{f[q + 7]}.{f[q + 8]}"; } } break; }
                    case 0x03: n.Port = Ascii(f, v, dl); break;
                    case 0x04: if (dl >= 4) n.Caps = Caps(f[v + 3], new[] { "router", "bridge TB", "bridge SR", "switch", "host", "IGMP", "ripetitore", "telefono" }); break;
                    case 0x05: n.SystemDesc = Ascii(f, v, dl); break;
                    case 0x06: n.Platform = Ascii(f, v, dl); break;
                    case 0x0A: if (dl >= 2) { n.NativeVlan = f[v] << 8 | f[v + 1]; n.Vlan = AddV(n.Vlan, "VLAN nativa " + n.NativeVlan); } break;
                    case 0x0B: if (dl >= 1) n.Duplex = f[v] == 1 ? "full duplex" : "half duplex"; break;
                    case 0x0E: if (dl >= 3) { n.VoiceVlan = f[v + 1] << 8 | f[v + 2]; n.Vlan = AddV(n.Vlan, "VLAN voce " + n.VoiceVlan); } break;
                }
                p += len;
            }
            return n;
        }
        /// <summary>Frame da file di cattura (pcap classico o pcapng, Ethernet).</summary>
        public static List<byte[]> ReadCapture(byte[] d)
        {
            var o = new List<byte[]>();
            if (d.Length < 24) return o;
            uint magic = BitConverter.ToUInt32(d, 0);
            if (magic is 0xA1B2C3D4 or 0xA1B23C4D or 0xD4C3B2A1 or 0x4D3CB2A1)
            {
                bool sw = magic is 0xD4C3B2A1 or 0x4D3CB2A1; uint U(int i) { var x = BitConverter.ToUInt32(d, i); return sw ? System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(x) : x; }
                int p = 24;
                while (p + 16 <= d.Length) { int incl = (int)U(p + 8); p += 16; if (incl < 0 || p + incl > d.Length) break; o.Add(d.AsSpan(p, incl).ToArray()); p += incl; }
                return o;
            }
            if (magic == 0x0A0D0D0A)
            {
                int p = 0; bool le = BitConverter.ToUInt32(d, 8) == 0x1A2B3C4D;
                uint U(int i) { var x = BitConverter.ToUInt32(d, i); return le ? x : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(x); }
                while (p + 12 <= d.Length)
                {
                    uint type = U(p), len = U(p + 4); if (len < 12 || p + len > d.Length) break;
                    if (type == 6 && len >= 32) { int cap = (int)U(p + 20); if (p + 28 + cap <= d.Length) o.Add(d.AsSpan(p + 28, cap).ToArray()); }
                    else if (type == 3 && len >= 16) { int orig = (int)U(p + 8); int cap = Math.Min(orig, (int)len - 16); if (cap > 0) o.Add(d.AsSpan(p + 12, cap).ToArray()); }
                    p += (int)len;
                }
            }
            return o;
        }
        public static List<Neighbor> FromCapture(byte[] d) => ReadCapture(d).Select(Parse).Where(n => n != null).Select(n => n!).GroupBy(n => n.Proto + n.Chassis + n.Port).Select(g => g.Last()).ToList();

        /// <summary>Windows: cattura con «pktmon» (strumento di sistema Microsoft, Windows 10 2004 e successivi), filtri LLDP/CDP.
        /// Nessun driver di terze parti. Restituisce i comandi (mostrati all'utente prima dell'esecuzione).</summary>
        public static List<string> PktmonCommands(string etl, string pcap) => new List<string> {
            "pktmon stop", "pktmon filter remove", "pktmon filter add LLDP -d 0x88CC", "pktmon filter add CDP -m 01-00-0C-CC-CC-CC",
            $"pktmon start --capture --pkt-size 0 --file-name \"{etl}\"", "(attesa)", "pktmon stop", $"pktmon etl2pcap \"{etl}\" --out \"{pcap}\"", "pktmon filter remove" };
        /// <summary>16.11 fix: cattura di livello 2 per conflitti IP e VLAN (ARP, LLDP, CDP, frame 802.1Q/802.1ad).</summary>
        public static List<string> PktmonL2Commands(string etl, string pcap) => new List<string> {
            "pktmon stop", "pktmon filter remove", "pktmon filter add ARP -d 0x0806", "pktmon filter add LLDP -d 0x88CC", "pktmon filter add CDP -m 01-00-0C-CC-CC-CC", "pktmon filter add VLAN -d 0x8100", "pktmon filter add QinQ -d 0x88A8",
            $"pktmon start --capture --pkt-size 0 --file-name \"{etl}\"", "(attesa, con sonda ARP attiva sugli IP della rete)", "pktmon stop", $"pktmon etl2pcap \"{etl}\" --out \"{pcap}\"", "pktmon filter remove" };
        public const string NoCaptureText = "La cattura passiva di LLDP/CDP legge frame Ethernet grezzi. Su Windows si usa «pktmon», strumento di sistema Microsoft (Windows 10 versione 2004 o successiva, serve l'amministratore): nessun driver di terze parti. Npcap NON è incluso (la sua licenza non permette la ridistribuzione senza accordo). Se pktmon non c'è: catturare con uno strumento già installato e aprire qui il file .pcap/.pcapng, oppure leggere i vicini dallo switch (show lldp neighbors / show cdp neighbors).";
    }

    // ==================================================================================== 7. backup configurazioni SSH
    public static class ConfigBackup
    {
        public sealed class Profile { public string Name = "", Command = "", Ext = ".txt"; public string[] Pre = Array.Empty<string>(); }
        public static readonly Profile[] Profiles =
        {
            new Profile { Name = "Router RouterOS (/export)", Command = "/export terse", Ext = ".rsc" },
            new Profile { Name = "Router RouterOS (/export show-sensitive)", Command = "/export show-sensitive terse", Ext = ".rsc" },
            new Profile { Name = "Cisco IOS (show running-config)", Command = "show running-config", Pre = new[] { "terminal length 0" } },
            new Profile { Name = "Cisco IOS (show startup-config)", Command = "show startup-config", Pre = new[] { "terminal length 0" } },
            new Profile { Name = "Switch HPE/Aruba (show running-config)", Command = "show running-config", Pre = new[] { "no page" } },
        };
        /// <summary>Copia con i segreti oscurati (password, secret, chiavi, community SNMP) per allegati e relazioni.</summary>
        public static string Redact(string cfg)
        {
            var rx = new System.Text.RegularExpressions.Regex(@"(?im)^(\s*.*?\b(password|secret|passphrase|pre-shared-key|wpa2?-pre-shared-key|community|key-string|authentication-key|private-key)\b\s*[=\s]\s*)(\S.*)$");
            return rx.Replace(cfg, m => m.Groups[1].Value + "«oscurato»");
        }
        public static string Clean(string output) => string.Join("\n", output.Replace("\r\n", "\n").Split('\n').Where(l => !l.StartsWith("--More--"))).Trim() + "\n";
        public static string Summary(string cfg) { var lines = cfg.Split('\n'); return $"{lines.Length} righe, {Encoding.UTF8.GetByteCount(cfg) / 1024.0:0.0} KB"; }
    }

    // ==================================================================================== 8. calcolatore PoE
    public static class Poe
    {
        public sealed class Class { public int Num; public string Std = "", Type = ""; public double Pse, Pd; }
        /// <summary>Classi IEEE 802.3af/at/bt: potenza all'uscita della porta (PSE) e massima al dispositivo (PD).</summary>
        public static readonly Class[] Classes =
        {
            new Class { Num = 0, Std = "802.3af", Type = "Tipo 1", Pse = 15.4, Pd = 12.95 }, new Class { Num = 1, Std = "802.3af", Type = "Tipo 1", Pse = 4.0, Pd = 3.84 },
            new Class { Num = 2, Std = "802.3af", Type = "Tipo 1", Pse = 7.0, Pd = 6.49 }, new Class { Num = 3, Std = "802.3af", Type = "Tipo 1", Pse = 15.4, Pd = 12.95 },
            new Class { Num = 4, Std = "802.3at (PoE+)", Type = "Tipo 2", Pse = 30, Pd = 25.5 }, new Class { Num = 5, Std = "802.3bt (PoE++)", Type = "Tipo 3", Pse = 45, Pd = 40 },
            new Class { Num = 6, Std = "802.3bt (PoE++)", Type = "Tipo 3", Pse = 60, Pd = 51 }, new Class { Num = 7, Std = "802.3bt", Type = "Tipo 4", Pse = 75, Pd = 62 },
            new Class { Num = 8, Std = "802.3bt", Type = "Tipo 4", Pse = 90, Pd = 71.3 },
        };
        public static readonly string[] PortStd = { "802.3af (15,4 W)", "802.3at PoE+ (30 W)", "802.3bt Tipo 3 (60 W)", "802.3bt Tipo 4 (90 W)" };
        public static double PortMax(int std) => std switch { 0 => 15.4, 1 => 30, 2 => 60, _ => 90 };
        public sealed class Device { public string Name = ""; public int Qty = 1; public int Class = 0; public double Watts; }
        public sealed class Result { public double Allocated, Consumed, Budget, Margin, UsedPct; public int Ports; public List<string> Notes = new(); public List<(Device d, double alloc, double cons, string ok)> Rows = new(); }
        public static Result Compute(double budgetW, int portStd, int portsAvailable, IEnumerable<Device> devices)
        {
            var r = new Result { Budget = budgetW };
            foreach (var d in devices.Where(d => d.Qty > 0))
            {
                var c = Classes.First(x => x.Num == Math.Clamp(d.Class, 0, 8));
                double alloc = c.Pse * d.Qty, cons = (d.Watts > 0 ? d.Watts / 0.9 : c.Pse * 0.8) * d.Qty; // consumo stimato con perdite del cavo
                var ok = c.Pse > PortMax(portStd) + 0.01 ? $"porta insufficiente: classe {c.Num} richiede {c.Std}" : d.Watts > c.Pd + 0.01 ? $"assorbimento {d.Watts:0.#} W oltre la classe {c.Num} ({c.Pd} W al PD)" : "ok";
                r.Rows.Add((d, alloc, cons, ok)); r.Allocated += alloc; r.Consumed += cons; r.Ports += d.Qty;
            }
            r.Margin = budgetW - r.Allocated; r.UsedPct = budgetW > 0 ? 100 * r.Allocated / budgetW : 0;
            if (r.Ports > portsAvailable && portsAvailable > 0) r.Notes.Add($"⚠ Servono {r.Ports} porte PoE ma lo switch ne ha {portsAvailable}.");
            if (r.Allocated > budgetW) r.Notes.Add($"⚠ Budget superato: allocati {r.Allocated:0.#} W su {budgetW:0.#} W (gli ultimi dispositivi non verranno alimentati).");
            else if (r.UsedPct > 80) r.Notes.Add($"Budget all'{r.UsedPct:0}%: margine ridotto (consigliato ≤ 80% per avvii simultanei e temperatura).");
            else r.Notes.Add($"Budget sufficiente: {r.UsedPct:0}% allocato, margine {r.Margin:0.#} W.");
            if (r.Rows.Any(x => x.ok != "ok")) r.Notes.Add("⚠ Alcuni dispositivi non sono compatibili con le porte: vedere la colonna Verifica.");
            return r;
        }
    }
}
