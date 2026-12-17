// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// alpha14.2: lettore SNMP v1/v2c (solo lettura) scritto da zero: codifica BER, GET / GETNEXT / GETBULK, percorso
    /// delle tabelle. Usato per interfacce (stato, velocità, traffico, errori, scarti) e PoE (RFC 3621). La community
    /// è chiesta a ogni lettura e resta solo in memoria: non viene salvata né scritta nei report.
    /// </summary>
    public static class Snmp
    {
        public const byte Int = 0x02, Octets = 0x04, Null = 0x05, Oid = 0x06, Seq = 0x30, IpAddr = 0x40, Counter32 = 0x41, Gauge32 = 0x42, TimeTicks = 0x43, Counter64 = 0x46,
            NoSuchObject = 0x80, NoSuchInstance = 0x81, EndOfMib = 0x82, GetReq = 0xA0, GetNextReq = 0xA1, Response = 0xA2, GetBulkReq = 0xA5;

        public sealed class Value
        {
            public byte Type; public byte[] Raw = Array.Empty<byte>();
            public bool IsEnd => Type is NoSuchObject or NoSuchInstance or EndOfMib;
            public ulong U => Raw.Aggregate(0UL, (a, b) => a << 8 | b);
            public long I { get { if (Raw.Length == 0) return 0; long v = (Raw[0] & 0x80) != 0 ? -1 : 0; foreach (var b in Raw) v = v << 8 | b; return v; } }
            public string Text => Type switch
            {
                Octets => Printable(Raw) ? Encoding.UTF8.GetString(Raw).TrimEnd('\0') : string.Join(":", Raw.Select(b => b.ToString("X2"))),
                Int => I.ToString(CultureInfo.InvariantCulture), Counter32 or Gauge32 or TimeTicks or Counter64 => U.ToString(CultureInfo.InvariantCulture),
                IpAddr => Raw.Length == 4 ? string.Join(".", Raw) : "", Oid => DecodeOid(Raw), _ => "",
            };
            private static bool Printable(byte[] b) => b.All(x => x == 0 || x >= 0x20 && x != 0x7F || x is 9 or 10 or 13);
        }
        public sealed class Message { public int Version = 1; public string Community = ""; public byte Pdu = GetReq; public int RequestId, ErrorStatus, ErrorIndex; public List<(string oid, Value v)> Binds = new(); }

        // ------------------------------------------------------------------ BER
        public static byte[] Tlv(byte t, byte[] v)
        {
            var o = new List<byte> { t };
            if (v.Length < 0x80) o.Add((byte)v.Length);
            else { var l = BitConverter.GetBytes(v.Length).Reverse().SkipWhile(b => b == 0).ToArray(); o.Add((byte)(0x80 | l.Length)); o.AddRange(l); }
            o.AddRange(v); return o.ToArray();
        }
        public static byte[] EncInt(long v)
        {
            var b = BitConverter.GetBytes(v).Reverse().ToArray(); int s = 0;
            while (s < 7 && ((b[s] == 0 && (b[s + 1] & 0x80) == 0) || (b[s] == 0xFF && (b[s + 1] & 0x80) != 0))) s++;
            return b.Skip(s).ToArray();
        }
        public static byte[] EncUnsigned(ulong v) { var b = BitConverter.GetBytes(v).Reverse().SkipWhile(x => x == 0).ToList(); if (b.Count == 0 || (b[0] & 0x80) != 0) b.Insert(0, 0); return b.ToArray(); }
        public static byte[] EncodeOid(string oid)
        {
            var a = oid.Trim('.').Split('.').Select(ulong.Parse).ToArray(); if (a.Length < 2) throw new ArgumentException("OID troppo corto: " + oid);
            var r = new List<byte> { (byte)(a[0] * 40 + a[1]) };
            foreach (var v in a.Skip(2)) { var t = new Stack<byte>(); var x = v; t.Push((byte)(x & 0x7F)); x >>= 7; while (x > 0) { t.Push((byte)(0x80 | (x & 0x7F))); x >>= 7; } r.AddRange(t); }
            return r.ToArray();
        }
        public static string DecodeOid(byte[] d)
        {
            if (d.Length == 0) return ""; var p = new List<ulong> { (ulong)Math.Min(2, d[0] / 40), (ulong)(d[0] - Math.Min(2, d[0] / 40) * 40) }; ulong v = 0;
            for (int k = 1; k < d.Length; k++) { v = v << 7 | (uint)(d[k] & 0x7F); if ((d[k] & 0x80) == 0) { p.Add(v); v = 0; } }
            return string.Join(".", p);
        }
        public static byte[] Encode(Message m)
        {
            var vbs = new List<byte>();
            foreach (var (oid, v) in m.Binds) vbs.AddRange(Tlv(Seq, Tlv(Oid, EncodeOid(oid)).Concat(Tlv(v.Type, v.Raw)).ToArray()));
            var pdu = Tlv(m.Pdu, Tlv(Int, EncInt(m.RequestId)).Concat(Tlv(Int, EncInt(m.ErrorStatus))).Concat(Tlv(Int, EncInt(m.ErrorIndex))).Concat(Tlv(Seq, vbs.ToArray())).ToArray());
            return Tlv(Seq, Tlv(Int, EncInt(m.Version)).Concat(Tlv(Octets, Encoding.UTF8.GetBytes(m.Community))).Concat(pdu).ToArray());
        }
        private static (byte t, int start, int len) Read(byte[] d, ref int i)
        {
            if (i + 2 > d.Length) throw new InvalidDataException("SNMP: messaggio troncato");
            byte t = d[i++]; int len = d[i++];
            if ((len & 0x80) != 0) { int n = len & 0x7F; if (n > 4 || i + n > d.Length) throw new InvalidDataException("SNMP: lunghezza non valida"); len = 0; for (int k = 0; k < n; k++) len = len << 8 | d[i++]; }
            if (len < 0 || i + len > d.Length) throw new InvalidDataException("SNMP: messaggio troncato");
            int s = i; i += len; return (t, s, len);
        }
        private static long ReadInt(byte[] d, int s, int l) { long v = l > 0 && (d[s] & 0x80) != 0 ? -1 : 0; for (int k = 0; k < l; k++) v = v << 8 | d[s + k]; return v; }
        public static Message Decode(byte[] d)
        {
            int i = 0; var top = Read(d, ref i); if (top.t != Seq) throw new InvalidDataException("SNMP: non è un messaggio");
            i = top.start; var m = new Message();
            var ver = Read(d, ref i); m.Version = (int)ReadInt(d, ver.start, ver.len);
            var com = Read(d, ref i); m.Community = Encoding.UTF8.GetString(d, com.start, com.len);
            var pdu = Read(d, ref i); m.Pdu = pdu.t; i = pdu.start;
            var a = Read(d, ref i); m.RequestId = (int)ReadInt(d, a.start, a.len);
            var b = Read(d, ref i); m.ErrorStatus = (int)ReadInt(d, b.start, b.len);
            var c = Read(d, ref i); m.ErrorIndex = (int)ReadInt(d, c.start, c.len);
            var list = Read(d, ref i); i = list.start; int end = list.start + list.len;
            while (i < end)
            {
                var vb = Read(d, ref i); int j = vb.start;
                var o = Read(d, ref j); var v = Read(d, ref j);
                m.Binds.Add((DecodeOid(d.AsSpan(o.start, o.len).ToArray()), new Value { Type = v.t, Raw = d.AsSpan(v.start, v.len).ToArray() }));
            }
            return m;
        }
        public static string ErrorText(int e) => e switch { 0 => "nessuno", 1 => "risposta troppo grande", 2 => "OID inesistente", 3 => "valore errato", 4 => "solo lettura", 5 => "errore generico", 6 => "accesso negato", 16 => "autorizzazione negata", _ => "errore " + e };

        // ------------------------------------------------------------------ client
        public sealed class Client
        {
            public IPEndPoint Agent; public string Community; public int Version; public int TimeoutMs = 1500, Retries = 1, Repetitions = 20;
            public Func<byte[], CancellationToken, Task<byte[]?>>? Transport; // per i test (agente simulato)
            private int _rid = Environment.TickCount & 0x3FFFFFFF;
            public int Requests { get; private set; }
            public Client(IPEndPoint agent, string community, int version) { Agent = agent; Community = community; Version = version; }

            public async Task<Message> Request(byte pdu, IEnumerable<string> oids, CancellationToken ct, int nonRep = 0, int maxRep = 0)
            {
                var m = new Message { Version = Version, Community = Community, Pdu = pdu, RequestId = Interlocked.Increment(ref _rid), ErrorStatus = nonRep, ErrorIndex = maxRep };
                foreach (var o in oids) m.Binds.Add((o, new Value { Type = Null }));
                var pkt = Encode(m);
                for (int t = 0; t <= Retries; t++)
                {
                    ct.ThrowIfCancellationRequested(); Requests++;
                    var raw = Transport != null ? await Transport(pkt, ct) : await Udp(pkt, ct);
                    if (raw == null) continue;
                    Message r; try { r = Decode(raw); } catch { continue; }
                    if (r.RequestId != m.RequestId || r.Pdu != Response) continue;
                    return r;
                }
                throw new TimeoutException($"nessuna risposta SNMP da {Agent} (community errata, SNMP disattivato, versione non supportata o firewall)");
            }
            private async Task<byte[]?> Udp(byte[] pkt, CancellationToken ct)
            {
                using var u = new UdpClient(Agent.AddressFamily); u.Connect(Agent);
                await u.SendAsync(pkt, ct);
                using var cto = CancellationTokenSource.CreateLinkedTokenSource(ct); cto.CancelAfter(TimeoutMs);
                try { var r = await u.ReceiveAsync(cto.Token); return r.Buffer; } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
            }
            public async Task<Dictionary<string, Value>> Get(CancellationToken ct, params string[] oids)
            {
                var r = await Request(GetReq, oids, ct);
                if (r.ErrorStatus != 0 && Version == 0) { var d0 = new Dictionary<string, Value>(); foreach (var o in oids) { try { var x = await Request(GetReq, new[] { o }, ct); if (x.ErrorStatus == 0) foreach (var b in x.Binds) d0[b.oid] = b.v; } catch (TimeoutException) { throw; } } return d0; }
                if (r.ErrorStatus != 0) throw new InvalidDataException("SNMP: " + ErrorText(r.ErrorStatus));
                return r.Binds.Where(b => !b.v.IsEnd).ToDictionary(b => b.oid, b => b.v);
            }
            /// <summary>Percorso di un sottoalbero (GETBULK in v2c, GETNEXT in v1), con limite di sicurezza.</summary>
            public async Task<List<(string oid, Value v)>> Walk(string root, CancellationToken ct, int max = 5000)
            {
                var res = new List<(string, Value)>(); var cur = root; string pre = root + ".";
                while (res.Count < max)
                {
                    var r = Version >= 1 ? await Request(GetBulkReq, new[] { cur }, ct, 0, Repetitions) : await Request(GetNextReq, new[] { cur }, ct);
                    if (r.ErrorStatus == 2 && Version == 0) break; // v1: fine MIB
                    if (r.ErrorStatus != 0) throw new InvalidDataException("SNMP: " + ErrorText(r.ErrorStatus));
                    bool more = false;
                    foreach (var (o, v) in r.Binds)
                    {
                        if (v.IsEnd || !o.StartsWith(pre) || OidCompare(o, cur) <= 0) { more = false; break; }
                        res.Add((o, v)); cur = o; more = true;
                    }
                    if (!more || r.Binds.Count == 0) break;
                }
                return res;
            }
        }
        public static int OidCompare(string a, string b)
        {
            var x = a.Split('.'); var y = b.Split('.');
            for (int i = 0; i < Math.Min(x.Length, y.Length); i++) { var c = ulong.Parse(x[i]).CompareTo(ulong.Parse(y[i])); if (c != 0) return c; }
            return x.Length.CompareTo(y.Length);
        }

        // ------------------------------------------------------------------ interfacce e PoE
        public const string SysDescr = "1.3.6.1.2.1.1.1.0", SysUpTime = "1.3.6.1.2.1.1.3.0", SysName = "1.3.6.1.2.1.1.5.0";
        public const string IfEntry = "1.3.6.1.2.1.2.2.1", IfXEntry = "1.3.6.1.2.1.31.1.1.1", PethPort = "1.3.6.1.2.1.105.1.1.1", PethMain = "1.3.6.1.2.1.105.1.3.1.1";
        public sealed class Iface
        {
            public int Index; public string Descr = "", Name = "", Alias = ""; public int Type; public int Admin, Oper; public ulong Speed; // bit/s
            public ulong InOctets, OutOctets; public bool Hc; public ulong InErrors, OutErrors, InDiscards, OutDiscards;
            public double InBps = -1, OutBps = -1; public ulong ErrDelta;
            public string Label => Name.Length > 0 ? Name : Descr;
        }
        public sealed class PoePort { public string Index = ""; public int Admin, Detection, Class; }
        public sealed class PoeMain { public string Index = ""; public long PowerW = -1, ConsumedW = -1; public int Oper; }
        public sealed class Snapshot
        {
            public DateTime At = DateTime.Now; public string SysName = "", SysDescr = ""; public long UpTicks = -1;
            public List<Iface> Ifaces = new(); public List<PoePort> Poe = new(); public List<PoeMain> PoeMain = new();
        }
        public static string Status(int s) => s switch { 1 => "su", 2 => "giù", 3 => "test", 4 => "sconosciuto", 5 => "dormiente", 6 => "assente", 7 => "giù (livello inferiore)", _ => "—" };
        public static string PoeDetection(int s) => s switch { 1 => "disattivata", 2 => "in ricerca", 3 => "eroga potenza", 4 => "guasto", 5 => "test", 6 => "altro guasto", _ => "—" };
        public static string PoeClass(int c) => c >= 1 && c <= 5 ? "classe " + (c - 1) : "—";
        public static string Speed(ulong bps) => bps == 0 ? "—" : bps >= 1_000_000_000 ? (bps / 1e9).ToString("0.#", CultureInfo.GetCultureInfo("it-IT")) + " Gbit/s" : bps >= 1_000_000 ? (bps / 1e6).ToString("0.#", CultureInfo.GetCultureInfo("it-IT")) + " Mbit/s" : (bps / 1e3).ToString("0", CultureInfo.GetCultureInfo("it-IT")) + " kbit/s";
        public static string Rate(double bps) => bps < 0 ? "—" : Speed((ulong)Math.Round(bps)).Replace("—", "0 kbit/s");

        public static Snapshot Parse(Dictionary<string, Value> sys, List<(string oid, Value v)> ifs, List<(string oid, Value v)> ifx, List<(string oid, Value v)> pp, List<(string oid, Value v)> pm)
        {
            var s = new Snapshot();
            if (sys.TryGetValue(SysName, out var n)) s.SysName = n.Text; if (sys.TryGetValue(SysDescr, out var d)) s.SysDescr = d.Text; if (sys.TryGetValue(SysUpTime, out var u)) s.UpTicks = (long)u.U;
            var map = new SortedDictionary<int, Iface>();
            Iface Get(int ix) => map.TryGetValue(ix, out var f) ? f : map[ix] = new Iface { Index = ix };
            foreach (var (oid, v) in ifs)
            {
                var rest = oid.Substring(IfEntry.Length + 1).Split('.'); if (rest.Length != 2) continue; int col = int.Parse(rest[0]), ix = int.Parse(rest[1]); var f = Get(ix);
                switch (col) { case 2: f.Descr = v.Text; break; case 3: f.Type = (int)v.I; break; case 5: f.Speed = v.U; break; case 7: f.Admin = (int)v.I; break; case 8: f.Oper = (int)v.I; break;
                    case 10: if (!f.Hc) f.InOctets = v.U; break; case 13: f.InDiscards = v.U; break; case 14: f.InErrors = v.U; break; case 16: if (!f.Hc) f.OutOctets = v.U; break; case 19: f.OutDiscards = v.U; break; case 20: f.OutErrors = v.U; break; }
            }
            foreach (var (oid, v) in ifx)
            {
                var rest = oid.Substring(IfXEntry.Length + 1).Split('.'); if (rest.Length != 2) continue; int col = int.Parse(rest[0]), ix = int.Parse(rest[1]); var f = Get(ix);
                switch (col) { case 1: f.Name = v.Text; break; case 6: f.InOctets = v.U; f.Hc = true; break; case 10: f.OutOctets = v.U; f.Hc = true; break; case 15: if (v.U > 0) f.Speed = v.U * 1_000_000; break; case 18: f.Alias = v.Text; break; }
            }
            s.Ifaces = map.Values.ToList();
            var ports = new SortedDictionary<string, PoePort>(Comparer<string>.Create(OidCompare));
            foreach (var (oid, v) in pp)
            {
                var rest = oid.Substring(PethPort.Length + 1).Split('.', 2); if (rest.Length != 2) continue; int col = int.Parse(rest[0]);
                if (!ports.TryGetValue(rest[1], out var p)) ports[rest[1]] = p = new PoePort { Index = rest[1] };
                switch (col) { case 3: p.Admin = (int)v.I; break; case 6: p.Detection = (int)v.I; break; case 10: p.Class = (int)v.I; break; }
            }
            s.Poe = ports.Values.ToList();
            var mains = new Dictionary<string, PoeMain>();
            foreach (var (oid, v) in pm)
            {
                var rest = oid.Substring(PethMain.Length + 1).Split('.', 2); if (rest.Length != 2) continue; int col = int.Parse(rest[0]);
                if (!mains.TryGetValue(rest[1], out var p)) mains[rest[1]] = p = new PoeMain { Index = rest[1] };
                switch (col) { case 2: p.PowerW = v.I; break; case 3: p.Oper = (int)v.I; break; case 4: p.ConsumedW = v.I; break; }
            }
            s.PoeMain = mains.Values.ToList();
            return s;
        }
        /// <summary>Velocità (bit/s) e nuovi errori fra due letture; gestisce il giro dei contatori a 32 bit.</summary>
        public static void Rates(Snapshot prev, Snapshot cur)
        {
            var dt = (cur.At - prev.At).TotalSeconds; if (dt <= 0) return;
            foreach (var f in cur.Ifaces)
            {
                var p = prev.Ifaces.FirstOrDefault(x => x.Index == f.Index); if (p == null) continue;
                ulong D(ulong a, ulong b, bool hc) => b >= a ? b - a : hc ? 0 : (uint.MaxValue - a) + b + 1;
                f.InBps = D(p.InOctets, f.InOctets, f.Hc) * 8.0 / dt; f.OutBps = D(p.OutOctets, f.OutOctets, f.Hc) * 8.0 / dt;
                f.ErrDelta = D(p.InErrors + p.OutErrors, f.InErrors + f.OutErrors, true);
            }
        }
        public static async Task<Snapshot> ReadAsync(Client c, bool poe, CancellationToken ct)
        {
            var sys = await c.Get(ct, SysDescr, SysUpTime, SysName);
            var ifs = await c.Walk(IfEntry, ct); List<(string, Value)> ifx = new(), pp = new(), pm = new();
            try { ifx = await c.Walk(IfXEntry, ct); } catch (InvalidDataException) { }
            if (poe) { try { pp = await c.Walk(PethPort, ct); pm = await c.Walk(PethMain, ct); } catch (InvalidDataException) { } }
            return Parse(sys, ifs, ifx, pp, pm);
        }
        public static readonly string[] IfColumns = { "Indice", "Interfaccia", "Descrizione", "Amministrativo", "Operativo", "Velocità", "Entrata", "Uscita", "Errori entrata", "Errori uscita", "Scarti", "Nuovi errori" };
        public static List<List<string>> IfTable(Snapshot s) => s.Ifaces.Select(f => new List<string> { f.Index.ToString(), f.Label, f.Alias.Length > 0 ? f.Alias : f.Descr, Status(f.Admin), Status(f.Oper), Speed(f.Speed), Rate(f.InBps), Rate(f.OutBps),
            f.InErrors.ToString(CultureInfo.InvariantCulture), f.OutErrors.ToString(CultureInfo.InvariantCulture), (f.InDiscards + f.OutDiscards).ToString(CultureInfo.InvariantCulture), f.InBps < 0 ? "—" : f.ErrDelta.ToString(CultureInfo.InvariantCulture) }).ToList();
    }
}
