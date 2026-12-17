// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// 16.11 (correzione del 15/12/2026): cattura di livello 2 con pktmon per i CONFLITTI DI IP (due MAC che rispondono per lo
    /// stesso IP, anche nello stesso momento) e per l'ELENCO DELLE VLAN visibili da questo PC (schede locali, LLDP/CDP, frame
    /// 802.1Q). Solo dati realmente letti: nessun conflitto e nessuna VLAN vengono dedotti o inventati.
    /// </summary>
    public static class L2Capture
    {
        public sealed class Frame { public DateTime? At; public byte[] Data = Array.Empty<byte>(); }

        /// <summary>Frame con ora di cattura da pcap classico o pcapng (EPB/SPB), come quelli di «pktmon etl2pcap».</summary>
        public static List<Frame> Read(byte[] d)
        {
            var o = new List<Frame>();
            if (d == null || d.Length < 24) return o;
            uint magic = BitConverter.ToUInt32(d, 0);
            if (magic is 0xA1B2C3D4 or 0xA1B23C4D or 0xD4C3B2A1 or 0x4D3CB2A1)
            {
                bool sw = magic is 0xD4C3B2A1 or 0x4D3CB2A1; bool nano = magic is 0xA1B23C4D or 0x4D3CB2A1;
                uint U(int i) { var x = BitConverter.ToUInt32(d, i); return sw ? System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(x) : x; }
                int p = 24;
                while (p + 16 <= d.Length)
                {
                    long sec = U(p), frac = U(p + 4); int incl = (int)U(p + 8); p += 16;
                    if (incl < 0 || p + incl > d.Length) break;
                    DateTime? at = null; try { at = DateTimeOffset.FromUnixTimeSeconds(sec).UtcDateTime.AddTicks(nano ? frac / 100 : frac * 10); } catch { }
                    o.Add(new Frame { At = at, Data = d.AsSpan(p, incl).ToArray() }); p += incl;
                }
                return o;
            }
            if (magic == 0x0A0D0D0A)
            {
                int p = 0; bool le = BitConverter.ToUInt32(d, 8) == 0x1A2B3C4D;
                uint U(int i) { var x = BitConverter.ToUInt32(d, i); return le ? x : System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(x); }
                while (p + 12 <= d.Length)
                {
                    uint type = U(p), len = U(p + 4); if (len < 12 || p + len > d.Length) break;
                    if (type == 6 && len >= 32)
                    {
                        int cap = (int)U(p + 20);
                        if (cap >= 0 && p + 28 + cap <= d.Length)
                        {
                            ulong ts = (ulong)U(p + 12) << 32 | U(p + 16); DateTime? at = null;
                            try { if (ts > 0) at = DateTime.UnixEpoch.AddTicks((long)(ts * 10)); } catch { }   // risoluzione predefinita: microsecondi
                            o.Add(new Frame { At = at, Data = d.AsSpan(p + 28, cap).ToArray() });
                        }
                    }
                    else if (type == 3 && len >= 16) { int orig = (int)U(p + 8); int cap = Math.Min(orig, (int)len - 16); if (cap > 0) o.Add(new Frame { Data = d.AsSpan(p + 12, cap).ToArray() }); }
                    p += (int)len;
                }
            }
            return o;
        }

        /// <summary>Toglie i tag 802.1Q / 802.1ad (anche doppi): restituisce l'EtherType interno, l'inizio del carico e i VLAN ID (esterno per primo).</summary>
        public static (int etherType, int offset, List<(int vid, int tpid)> tags) Unwrap(byte[] f)
        {
            var tags = new List<(int, int)>();
            if (f == null || f.Length < 14) return (-1, 0, tags);
            int et = f[12] << 8 | f[13], off = 14;
            while ((et == 0x8100 || et == 0x88A8 || et == 0x9100) && off + 4 <= f.Length && tags.Count < 4)
            {
                tags.Add(((f[off] & 0x0F) << 8 | f[off + 1], et));
                et = f[off + 2] << 8 | f[off + 3]; off += 4;
            }
            return (et, off, tags);
        }

        public static string Mac(byte[] b, int o) => string.Join("-", Enumerable.Range(0, 6).Select(i => b[o + i].ToString("X2")));
    }

    /// <summary>Un conflitto di IP: un indirizzo IPv4 annunciato da più MAC. Origine = da dove viene il dato.</summary>
    public sealed class IpConflict
    {
        public uint Ip; public List<string> Macs = new List<string>(); public List<string> Origins = new List<string>();
        /// <summary>"conflitto" oppure "da verificare" (MAC virtuale VRRP/HSRP/GLBP: la ridondanza del gateway può essere normale).</summary>
        public string Kind = "conflitto";
        public string Detail = "";
        /// <summary>16.11: stato di risposta dell'IP già visto in conflitto. null = non ancora controllato; true = risponde (OK); false = nessuna risposta.</summary>
        public bool? Alive; public DateTime? Checked, LastAlive, FirstSeen;
        public string StateText => Alive == null ? "in verifica" : Alive == true ? "OK" : "nessuna risposta";
        public string IpText => Ipv4Subnet.ToIp(Ip);
        public string OriginText => string.Join(" + ", Origins);
    }

    public static class ArpConflictScan
    {
        public const string OriginCapture = "cattura ARP (pktmon)";
        public const string OriginTable = "tabella ARP di Windows (cambio di MAC durante «Resta in ascolto»)";

        public sealed class Result
        {
            public int ArpFrames, Bindings, TaggedArp; public List<IpConflict> Conflicts = new List<IpConflict>();
            public Dictionary<uint, HashSet<string>> Seen = new Dictionary<uint, HashSet<string>>();
        }

        static string N(int n, string one, string many) => n + " " + (n == 1 ? one : many);
        static bool Usable(string m) => m != "00-00-00-00-00-00" && m != "FF-FF-FF-FF-FF-FF" && !m.StartsWith("01-", StringComparison.Ordinal);

        /// <summary>MAC virtuali di ridondanza del gateway (VRRP IPv4 00-00-5E-00-01-xx, HSRP 00-00-0C-07-AC-xx / 00-00-0C-9F-Fx-xx, GLBP 00-07-B4-00-01-xx).</summary>
        public static bool IsVirtualRouterMac(string mac)
        {
            var m = ArpWatch.NormMac(mac);
            return m.StartsWith("00-00-5E-00-01-") || m.StartsWith("00-00-0C-07-AC-") || m.StartsWith("00-00-0C-9F-F") || m.StartsWith("00-07-B4-00-01-");
        }

        /// <summary>
        /// Legge i pacchetti ARP (anche marcati 802.1Q) e associa ogni IP mittente al MAC mittente dichiarato nel pacchetto. Un IP con
        /// due o più MAC diversi è un conflitto. Le sonde ARP (mittente 0.0.0.0) non contano. Se i frame hanno l'ora si indica la
        /// distanza minima fra le risposte di MAC diversi (sotto 2 s = «nello stesso momento»).
        /// </summary>
        public static Result Analyze(IEnumerable<L2Capture.Frame> frames)
        {
            var r = new Result();
            var per = new Dictionary<uint, List<(string mac, DateTime? at, int op)>>();
            foreach (var fr in frames)
            {
                var f = fr.Data; var (et, off, tags) = L2Capture.Unwrap(f);
                if (et != 0x0806 || off + 28 > f.Length) continue;
                if ((f[off] << 8 | f[off + 1]) != 1 || (f[off + 2] << 8 | f[off + 3]) != 0x0800 || f[off + 4] != 6 || f[off + 5] != 4) continue;
                r.ArpFrames++; if (tags.Count > 0) r.TaggedArp++;
                int op = f[off + 6] << 8 | f[off + 7];
                var sha = L2Capture.Mac(f, off + 8);
                uint spa = (uint)(f[off + 14] << 24 | f[off + 15] << 16 | f[off + 16] << 8 | f[off + 17]);
                if (spa == 0 || !Usable(sha) || (op != 1 && op != 2)) continue;
                if (!per.TryGetValue(spa, out var l)) per[spa] = l = new List<(string, DateTime?, int)>();
                l.Add((sha, fr.At, op)); r.Bindings++;
            }
            foreach (var kv in per.OrderBy(k => k.Key))
            {
                var macs = kv.Value.Select(x => x.mac).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                r.Seen[kv.Key] = new HashSet<string>(macs);
                if (macs.Count < 2) continue;
                var c = new IpConflict { Ip = kv.Key, Macs = macs, Origins = { OriginCapture } };
                var parts = macs.Select(m => $"{m}: " + N(kv.Value.Count(x => x.mac == m), "pacchetto", "pacchetti") + " (" + N(kv.Value.Count(x => x.mac == m && x.op == 2), "risposta", "risposte") + ")").ToList();
                double best = double.MaxValue;
                var timed = kv.Value.Where(x => x.at.HasValue).OrderBy(x => x.at!.Value).ToList();
                for (int i = 1; i < timed.Count; i++) if (timed[i].mac != timed[i - 1].mac) best = Math.Min(best, (timed[i].at!.Value - timed[i - 1].at!.Value).TotalSeconds);
                var when = best == double.MaxValue ? "" : best < 2 ? $"risposte di MAC diversi a {best.ToString("0.###", CultureInfo.GetCultureInfo("it-IT"))} s di distanza: nello stesso momento" : $"MAC diversi a {best.ToString("0.#", CultureInfo.GetCultureInfo("it-IT"))} s di distanza";
                if (macs.Any(IsVirtualRouterMac)) { c.Kind = "da verificare"; parts.Add("uno dei MAC è virtuale (VRRP/HSRP/GLBP): con un gateway ridondato può essere normale"); }
                c.Detail = string.Join(" · ", (when.Length > 0 ? new[] { when } : Array.Empty<string>()).Concat(parts));
                r.Conflicts.Add(c);
            }
            return r;
        }

        /// <summary>Conflitti dalla tabella ARP di Windows (rilevamento base, senza amministratore): IP che hanno cambiato MAC durante l'ascolto.</summary>
        public static List<IpConflict> FromArpTable(IEnumerable<(uint ip, List<string> macs)> watch) =>
            watch.Where(w => w.macs.Distinct().Count() > 1).Select(w =>
            {
                var macs = w.macs.Select(ArpWatch.NormMac).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                return new IpConflict { Ip = w.ip, Macs = macs, Origins = { OriginTable }, Kind = macs.Any(IsVirtualRouterMac) ? "da verificare" : "conflitto",
                    Detail = "la tabella ARP ha visto il MAC dell'IP cambiare nel tempo (alternanza di due apparati, oppure sostituzione legittima di un apparato)" };
            }).ToList();

        /// <summary>Unisce le fonti per IP: MAC in unione, origini elencate, dettagli concatenati.</summary>
        public static List<IpConflict> Merge(params IEnumerable<IpConflict>[] sources)
        {
            var d = new SortedDictionary<uint, IpConflict>();
            foreach (var src in sources) foreach (var c in src)
            {
                if (!d.TryGetValue(c.Ip, out var m)) { d[c.Ip] = new IpConflict { Ip = c.Ip, Macs = c.Macs.ToList(), Origins = c.Origins.ToList(), Kind = c.Kind, Detail = c.Detail, Alive = c.Alive, Checked = c.Checked, LastAlive = c.LastAlive, FirstSeen = c.FirstSeen }; continue; }
                if (c.Checked.HasValue && (!m.Checked.HasValue || c.Checked > m.Checked)) { m.Alive = c.Alive; m.Checked = c.Checked; }
                if (c.LastAlive.HasValue && (!m.LastAlive.HasValue || c.LastAlive > m.LastAlive)) m.LastAlive = c.LastAlive;
                if (c.FirstSeen.HasValue && (!m.FirstSeen.HasValue || c.FirstSeen < m.FirstSeen)) m.FirstSeen = c.FirstSeen;
                foreach (var x in c.Macs) if (!m.Macs.Contains(x)) m.Macs.Add(x);
                foreach (var o in c.Origins) if (!m.Origins.Contains(o)) m.Origins.Add(o);
                if (c.Detail.Length > 0 && !m.Detail.Contains(c.Detail)) m.Detail = m.Detail.Length > 0 ? m.Detail + " · " + c.Detail : c.Detail;
                if (c.Kind == "conflitto") m.Kind = m.Macs.Any(IsVirtualRouterMac) ? "da verificare" : "conflitto";
            }
            foreach (var m in d.Values) m.Macs.Sort(StringComparer.Ordinal);
            return d.Values.ToList();
        }

        public const string Limits = "Limiti: un apparato in conflitto che non trasmette ARP durante la cattura non viene scoperto; uno già visto invece resta in elenco (finché l'app è aperta, o fino a «Azzera elenco») con lo stato «OK» (pallino verde) o «nessuna risposta» (pallino rosso), aggiornato ogni 10 secondi con un controllo leggero (ping o ARP, senza Npcap); un apparato che non risponde né al ping né all'ARP risulta «nessuna risposta» anche se è acceso. La sonda attiva interroga ogni IP della rete del PC per far rispondere tutti gli apparati con quell'IP. Un router con proxy ARP, un gateway ridondato (VRRP/HSRP) o un attacco di ARP spoofing danno lo stesso segno: il risultato va verificato sul posto. Senza amministratore resta solo il rilevamento dalla tabella ARP di Windows, che tiene un solo MAC per IP e vede il conflitto solo quando il MAC cambia.";
    }

    /// <summary>Una VLAN visibile da questo PC, con tutte le origini che la mostrano.</summary>
    public sealed class VisibleVlan
    {
        public int Id; public string Name = ""; public List<string> Origins = new List<string>(); public List<string> Details = new List<string>();
        public string OriginText => string.Join(" + ", Origins);
        public string DetailText => string.Join(" · ", Details);
    }

    public static class VlanScan
    {
        public sealed class Tagged { public int Id; public int Frames; public bool Outer8021ad; public HashSet<string> Macs = new HashSet<string>(); }

        /// <summary>VLAN dei frame marcati 802.1Q/802.1ad (tag esterno e interno). Il VID 0 (solo priorità) è contato a parte e non è una VLAN.</summary>
        public static (List<Tagged> vlans, int priorityOnly, int total) TaggedFrames(IEnumerable<L2Capture.Frame> frames)
        {
            var d = new SortedDictionary<int, Tagged>(); int prio = 0, total = 0;
            foreach (var fr in frames)
            {
                total++; var (_, _, tags) = L2Capture.Unwrap(fr.Data);
                foreach (var (vid, tpid) in tags)
                {
                    if (vid == 0) { prio++; continue; }
                    if (vid >= 4095) continue;
                    if (!d.TryGetValue(vid, out var t)) d[vid] = t = new Tagged { Id = vid };
                    t.Frames++; if (tpid == 0x88A8) t.Outer8021ad = true;
                    if (t.Macs.Count < 50) t.Macs.Add(L2Capture.Mac(fr.Data, 6));
                }
            }
            return (d.Values.ToList(), prio, total);
        }

        public const string OriginNic = "scheda locale (VlanID del driver)";
        public const string OriginPvid = "porta dello switch (LLDP, PVID)";
        public const string OriginNative = "porta dello switch (CDP, VLAN nativa)";
        public const string OriginVoice = "VLAN voce della porta (CDP/LLDP-MED)";
        public const string OriginLldpName = "LLDP (nome VLAN annunciato dallo switch)";
        public const string OriginPpvid = "LLDP (VLAN per protocollo, PPVID)";
        public const string OriginTagged = "frame marcati 802.1Q ricevuti (porta trunk)";

        /// <summary>Elenco unico delle VLAN, ordinato per ID, con origine e dettaglio di ogni fonte. Solo ID 1-4094 realmente letti.</summary>
        public static List<VisibleVlan> Build(IEnumerable<(string nic, int vlan)> locals, IEnumerable<Neighbor> neighbors, IEnumerable<Tagged> tagged)
        {
            var d = new SortedDictionary<int, VisibleVlan>();
            void Add(int id, string origin, string detail, string name = "")
            {
                if (id < 1 || id > 4094) return;
                if (!d.TryGetValue(id, out var e)) d[id] = e = new VisibleVlan { Id = id };
                if (!e.Origins.Contains(origin)) e.Origins.Add(origin);
                if (detail.Length > 0 && !e.Details.Contains(detail)) e.Details.Add(detail);
                if (name.Length > 0 && e.Name.Length == 0) e.Name = name;
            }
            foreach (var (nic, v) in locals) Add(v, OriginNic, "scheda «" + nic + "»");
            foreach (var n in neighbors)
            {
                var who = (n.SystemName.Length > 0 ? n.SystemName : n.Chassis) + (n.Port.Length > 0 ? " porta " + n.Port : "");
                if (n.Pvid > 0) Add(n.Pvid, OriginPvid, who);
                if (n.NativeVlan > 0) Add(n.NativeVlan, OriginNative, who);
                if (n.VoiceVlan > 0) Add(n.VoiceVlan, OriginVoice, who + " (telefoni IP)");
                foreach (var p in n.Ppvids) Add(p, OriginPpvid, who);
                foreach (var (id, name) in n.VlanNames) Add(id, OriginLldpName, who, name);
            }
            foreach (var t in tagged) Add(t.Id, OriginTagged, $"{t.Frames} frame da {t.Macs.Count} MAC" + (t.Outer8021ad ? " (anche tag 802.1ad)" : ""));
            return d.Values.ToList();
        }

        public const string Limits = "Limite: l'elenco mostra solo le VLAN visibili da questo PC. Su una porta access lo switch toglie i tag, quindi arriva solo la VLAN della porta (e la VLAN voce se annunciata); i frame marcati 802.1Q arrivano solo su una porta trunk e solo se il driver della scheda non toglie il tag (in molte schede va abilitato «Priority & VLAN» o disattivato il filtro VLAN). L'elenco completo delle VLAN configurate sugli switch non si vede dalla rete: serve leggerlo dallo switch via SNMP (Q-BRIDGE-MIB) o SSH (show vlan).";
    }

    /// <summary>Dati di esempio (test e schermate): cattura con un conflitto vero, un gateway VRRP, frame 802.1Q e un annuncio LLDP.</summary>
    public static class L2Samples
    {
        static byte[] M(string s) => s.Split('-').Select(x => Convert.ToByte(x, 16)).ToArray();
        static byte[] Ip(string s) => s.Split('.').Select(byte.Parse).ToArray();
        public static byte[] Arp(int op, string sha, string spa, string tpa, int vlan = -1, string dst = "FF-FF-FF-FF-FF-FF")
        {
            var l = new List<byte>(); l.AddRange(M(dst)); l.AddRange(M(sha));
            if (vlan >= 0) { l.AddRange(new byte[] { 0x81, 0x00, (byte)(vlan >> 8 & 0x0F), (byte)vlan }); }
            l.AddRange(new byte[] { 0x08, 0x06, 0, 1, 8, 0, 6, 4, 0, (byte)op }); l.AddRange(M(sha)); l.AddRange(Ip(spa)); l.AddRange(new byte[6]); l.AddRange(Ip(tpa));
            while (l.Count < 60) l.Add(0); return l.ToArray();
        }
        public static byte[] TaggedIpv4(string src, int vlan)
        {
            var l = new List<byte>(); l.AddRange(M("01-00-5E-00-00-FB")); l.AddRange(M(src)); l.AddRange(new byte[] { 0x81, 0x00, (byte)(vlan >> 8 & 0x0F), (byte)vlan, 0x08, 0x00 });
            while (l.Count < 60) l.Add(0x45); return l.ToArray();
        }
        static void Tlv(List<byte> l, int type, byte[] v) { l.Add((byte)(type << 1 | v.Length >> 8)); l.Add((byte)v.Length); l.AddRange(v); }
        public static byte[] Lldp()
        {
            var l = new List<byte>(); l.AddRange(M("01-80-C2-00-00-0E")); l.AddRange(M("70-0F-6A-10-20-30")); l.Add(0x88); l.Add(0xCC);
            Tlv(l, 1, new byte[] { 4 }.Concat(M("70-0F-6A-10-20-00")).ToArray());
            Tlv(l, 2, new byte[] { 5 }.Concat(System.Text.Encoding.ASCII.GetBytes("Gi1/0/12")).ToArray());
            Tlv(l, 3, new byte[] { 0, 120 });
            Tlv(l, 5, System.Text.Encoding.ASCII.GetBytes("SW-PIANO1"));
            Tlv(l, 127, new byte[] { 0x00, 0x80, 0xC2, 1, 0, 10 });
            foreach (var (id, nm) in new[] { (10, "UFFICIO"), (20, "TELECAMERE") })
            { var n = System.Text.Encoding.ASCII.GetBytes(nm); Tlv(l, 127, new byte[] { 0x00, 0x80, 0xC2, 3, (byte)(id >> 8), (byte)id, (byte)n.Length }.Concat(n).ToArray()); }
            int pol = 1 << 22 | 100 << 9 | 5 << 6 | 46;
            Tlv(l, 127, new byte[] { 0x00, 0x12, 0xBB, 2, 1, (byte)(pol >> 16), (byte)(pol >> 8), (byte)pol });
            l.Add(0); l.Add(0); return l.ToArray();
        }
        /// <summary>pcap classico (microsecondi) con l'ora di ogni frame.</summary>
        public static byte[] Pcap(IEnumerable<(double sec, byte[] frame)> frames)
        {
            var o = new List<byte>(); o.AddRange(BitConverter.GetBytes(0xA1B2C3D4)); o.AddRange(BitConverter.GetBytes((ushort)2)); o.AddRange(BitConverter.GetBytes((ushort)4));
            o.AddRange(new byte[8]); o.AddRange(BitConverter.GetBytes(65535)); o.AddRange(BitConverter.GetBytes(1));
            long base0 = 1797364800; // 15/12/2026 alle 21:00 ora di Roma
            foreach (var (sec, f) in frames)
            {
                long s = base0 + (long)Math.Floor(sec); int us = (int)Math.Round((sec - Math.Floor(sec)) * 1e6);
                o.AddRange(BitConverter.GetBytes((uint)s)); o.AddRange(BitConverter.GetBytes((uint)us)); o.AddRange(BitConverter.GetBytes(f.Length)); o.AddRange(BitConverter.GetBytes(f.Length)); o.AddRange(f);
            }
            return o.ToArray();
        }
        public static byte[] Sample() => Pcap(new (double, byte[])[]
        {
            (1.0, Arp(2, "94-83-C4-11-22-33", "192.168.8.1", "192.168.8.20", dst: "00-11-22-33-44-55")),
            (2.0, Lldp()),
            (10.000, Arp(2, "00-1B-63-AA-BB-01", "192.168.8.50", "192.168.8.20", dst: "00-11-22-33-44-55")),
            (10.180, Arp(2, "3C-52-82-CC-DD-02", "192.168.8.50", "192.168.8.20", dst: "00-11-22-33-44-55")),
            (11.0, Arp(2, "B8-27-EB-01-02-03", "192.168.8.60", "192.168.8.20", dst: "00-11-22-33-44-55")),
            (12.0, Arp(1, "D8-3A-DD-04-05-06", "0.0.0.0", "192.168.8.70")),
            (13.0, Arp(1, "00-00-5E-00-01-01", "192.168.8.254", "192.168.8.254")),
            (40.0, Arp(1, "94-83-C4-11-22-34", "192.168.8.254", "192.168.8.20")),
            (20.0, Arp(1, "AC-DE-48-00-11-22", "192.168.20.5", "192.168.20.1", vlan: 20)),
            (21.0, TaggedIpv4("AC-DE-48-00-33-44", 30)),
            (22.0, TaggedIpv4("AC-DE-48-00-55-66", 0)),
        });
    }
}
