// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    public sealed class DnsRecord
    {
        public string Name = "", Type = "", Data = ""; public int Ttl; public ushort TypeCode;
        public override string ToString() => $"{Name,-32} {Ttl,7}  {Type,-7} {Data}";
    }

    public sealed class DnsResponse
    {
        public ushort Id; public int Rcode; public bool Authoritative, Truncated, RecursionAvailable, AuthenticData, CheckingDisabled;
        public List<DnsRecord> Answers = new List<DnsRecord>(), Authority = new List<DnsRecord>(), Additional = new List<DnsRecord>();
        public double Ms; public string Server = ""; public bool Tcp;
        public string RcodeText => DnsWire.RcodeName(Rcode);
    }

    /// <summary>
    /// Client DNS scritto da zero (RFC 1035, EDNS0 RFC 6891, bit DO/AD/CD RFC 3225/4035/6840): nessuna libreria esterna.
    /// La verifica DNSSEC è quella del resolver interrogato (bit AD), con il confronto CD=1 per distinguere una firma non valida
    /// (SERVFAIL senza CD, risposta con CD) da un problema del server. La validazione crittografica locale non è eseguita.
    /// </summary>
    public static class DnsWire
    {
        public static readonly (string name, ushort code)[] Types =
        {
            ("A", 1), ("NS", 2), ("CNAME", 5), ("SOA", 6), ("PTR", 12), ("MX", 15), ("TXT", 16), ("AAAA", 28), ("SRV", 33),
            ("DS", 43), ("RRSIG", 46), ("NSEC", 47), ("DNSKEY", 48), ("NSEC3", 50), ("TLSA", 52), ("HTTPS", 65), ("CAA", 257),
        };
        public static ushort TypeCode(string t) => Types.FirstOrDefault(x => x.name.Equals(t, StringComparison.OrdinalIgnoreCase)).code;
        public static string TypeName(ushort c) => Types.FirstOrDefault(x => x.code == c).name ?? "TYPE" + c.ToString(CultureInfo.InvariantCulture);
        public static string RcodeName(int r) => r switch { 0 => "NOERROR", 1 => "FORMERR", 2 => "SERVFAIL", 3 => "NXDOMAIN", 4 => "NOTIMP", 5 => "REFUSED", _ => "RCODE" + r };

        /// <summary>Nome valido per una query (etichette 1-63, totale ≤ 253). Per PTR accetta anche un IP e lo converte in in-addr.arpa/ip6.arpa.</summary>
        public static string NormalizeName(string? name, ushort type)
        {
            var n = (name ?? "").Trim().TrimEnd('.');
            if (type == 12 && IPAddress.TryParse(n, out var ip))
            {
                var b = ip.GetAddressBytes();
                n = ip.AddressFamily == AddressFamily.InterNetwork ? string.Join(".", b.Reverse()) + ".in-addr.arpa"
                    : string.Join(".", b.Reverse().SelectMany(x => new[] { (x & 0xF).ToString("x"), (x >> 4).ToString("x") })) + ".ip6.arpa";
            }
            if (n.Length == 0) return ".";
            if (n.Length > 253 || n.Split('.').Any(l => l.Length == 0 || l.Length > 63)) throw new FormatException("Nome DNS non valido: " + name);
            return n;
        }

        public static byte[] BuildQuery(ushort id, string name, ushort type, bool dnssecOk, bool checkingDisabled, bool recursion = true)
        {
            var ms = new MemoryStream();
            void U16(int v) { ms.WriteByte((byte)(v >> 8)); ms.WriteByte((byte)v); }
            U16(id);
            U16((recursion ? 0x0100 : 0) | (checkingDisabled ? 0x0010 : 0) | 0x0020 /* AD=1: chiede il bit AD (RFC 6840 §5.7) */);
            U16(1); U16(0); U16(0); U16(1);
            var n = NormalizeName(name, type);
            if (n != ".") foreach (var label in n.Split('.')) { var b = Encoding.ASCII.GetBytes(IdnLabel(label)); ms.WriteByte((byte)b.Length); ms.Write(b); }
            ms.WriteByte(0);
            U16(type); U16(1);
            // OPT: nome radice, tipo 41, dimensione UDP 1232 (DNS flag day 2020), DO
            ms.WriteByte(0); U16(41); U16(1232); ms.WriteByte(0); ms.WriteByte(0); U16(dnssecOk ? 0x8000 : 0); U16(0);
            return ms.ToArray();
        }

        private static string IdnLabel(string l) => l.All(c => c < 128) ? l : new IdnMapping().GetAscii(l);

        public static DnsResponse Parse(byte[] m)
        {
            if (m == null || m.Length < 12) throw new FormatException("Risposta DNS troppo corta.");
            var r = new DnsResponse { Id = BinaryPrimitives.ReadUInt16BigEndian(m) };
            var fl = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(2));
            r.Authoritative = (fl & 0x0400) != 0; r.Truncated = (fl & 0x0200) != 0; r.RecursionAvailable = (fl & 0x0080) != 0;
            r.AuthenticData = (fl & 0x0020) != 0; r.CheckingDisabled = (fl & 0x0010) != 0; r.Rcode = fl & 0xF;
            int qd = U16(m, 4), an = U16(m, 6), ns = U16(m, 8), ar = U16(m, 10);
            int p = 12;
            for (int i = 0; i < qd; i++) { ReadName(m, ref p); p += 4; }
            for (int i = 0; i < an; i++) r.Answers.Add(ReadRecord(m, ref p, r));
            for (int i = 0; i < ns; i++) r.Authority.Add(ReadRecord(m, ref p, r));
            for (int i = 0; i < ar; i++) { var x = ReadRecord(m, ref p, r); if (x.TypeCode != 41) r.Additional.Add(x); }
            return r;
        }

        private static int U16(byte[] m, int p) { if (p + 2 > m.Length) throw new FormatException("Risposta DNS troncata."); return (m[p] << 8) | m[p + 1]; }

        public static string ReadName(byte[] m, ref int p)
        {
            var labels = new List<string>(); int jumps = 0; int pos = p; bool jumped = false;
            while (true)
            {
                if (pos >= m.Length) throw new FormatException("Nome DNS troncato.");
                int len = m[pos];
                if ((len & 0xC0) == 0xC0)
                {
                    if (++jumps > 20) throw new FormatException("Compressione DNS ciclica.");
                    var ptr = ((len & 0x3F) << 8) | m[pos + 1];
                    if (!jumped) p = pos + 2;
                    jumped = true; pos = ptr; continue;
                }
                if (len == 0) { if (!jumped) p = pos + 1; break; }
                if (pos + 1 + len > m.Length) throw new FormatException("Etichetta DNS troncata.");
                labels.Add(Encoding.ASCII.GetString(m, pos + 1, len));
                pos += 1 + len;
                if (labels.Count > 128) throw new FormatException("Nome DNS troppo lungo.");
            }
            return labels.Count == 0 ? "." : string.Join(".", labels) + ".";
        }

        private static DnsRecord ReadRecord(byte[] m, ref int p, DnsResponse r)
        {
            var name = ReadName(m, ref p);
            var type = (ushort)U16(m, p); var ttl = (int)BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p + 4)); var len = U16(m, p + 8);
            p += 10;
            if (p + len > m.Length) throw new FormatException("Record DNS troncato.");
            var rec = new DnsRecord { Name = name, TypeCode = type, Type = TypeName(type), Ttl = ttl };
            try { rec.Data = RData(m, p, len, type); } catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is IndexOutOfRangeException) { rec.Data = "(dati non leggibili) " + Convert.ToHexString(m, p, len); }
            p += len;
            return rec;
        }

        private static string RData(byte[] m, int p, int len, ushort type)
        {
            int q = p;
            switch (type)
            {
                case 1: return new IPAddress(m.AsSpan(p, 4)).ToString();
                case 28: return new IPAddress(m.AsSpan(p, 16)).ToString();
                case 2: case 5: case 12: return ReadName(m, ref q);
                case 15: { var pref = U16(m, p); q = p + 2; return pref + " " + ReadName(m, ref q); }
                case 6:
                    {
                        var mn = ReadName(m, ref q); var rn = ReadName(m, ref q);
                        uint V(int o) => BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(q + o));
                        return $"{mn} {rn} {V(0)} {V(4)} {V(8)} {V(12)} {V(16)}";
                    }
                case 16:
                    {
                        var parts = new List<string>(); int e = p + len;
                        while (q < e) { int l = m[q]; parts.Add("\"" + Encoding.UTF8.GetString(m, q + 1, Math.Min(l, e - q - 1)) + "\""); q += 1 + l; }
                        return string.Join(" ", parts);
                    }
                case 33: { q = p + 6; return $"{U16(m, p)} {U16(m, p + 2)} {U16(m, p + 4)} {ReadName(m, ref q)}"; }
                case 43: return $"{U16(m, p)} {m[p + 2]} {m[p + 3]} {Convert.ToHexString(m, p + 4, len - 4)}";
                case 48: { var k = Convert.ToBase64String(m, p + 4, len - 4); return $"{U16(m, p)} {m[p + 2]} {m[p + 3]} {(k.Length > 40 ? k.Substring(0, 40) + "…" : k)}  ({DnsKeyRole(U16(m, p))}, {AlgName(m[p + 3])}, keytag {KeyTag(m.AsSpan(p, len))})"; }
                case 46:
                    {
                        var tc = (ushort)U16(m, p); var alg = m[p + 2]; var labels = m[p + 3];
                        var exp = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p + 8))).UtcDateTime;
                        var inc = DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(p + 12))).UtcDateTime;
                        var tag = U16(m, p + 16); q = p + 18; var signer = ReadName(m, ref q);
                        return $"{TypeName(tc)} alg {alg} ({AlgName(alg)}) etichette {labels} valida {inc:yyyy-MM-dd HH:mm}–{exp:yyyy-MM-dd HH:mm} UTC keytag {tag} firmatario {signer}";
                    }
                case 257:
                    {
                        var flags = m[p]; int tl = m[p + 1]; var tag = Encoding.ASCII.GetString(m, p + 2, tl);
                        return $"{flags} {tag} \"{Encoding.UTF8.GetString(m, p + 2 + tl, len - 2 - tl)}\"";
                    }
                default: return Convert.ToHexString(m, p, Math.Min(len, 64)) + (len > 64 ? "…" : "") + $" ({len} byte)";
            }
        }

        public static string DnsKeyRole(int flags) => (flags & 0x0101) == 0x0101 ? "KSK" : (flags & 0x0100) != 0 ? "ZSK" : "non zona";
        public static string AlgName(int a) => a switch { 5 => "RSASHA1", 7 => "RSASHA1-NSEC3", 8 => "RSASHA256", 10 => "RSASHA512", 13 => "ECDSAP256SHA256", 14 => "ECDSAP384SHA384", 15 => "ED25519", 16 => "ED448", _ => "alg " + a };

        /// <summary>Key tag di un DNSKEY (RFC 4034, appendice B).</summary>
        public static int KeyTag(ReadOnlySpan<byte> rdata)
        {
            long ac = 0;
            for (int i = 0; i < rdata.Length; i++) ac += (i & 1) != 0 ? rdata[i] : rdata[i] << 8;
            ac += (ac >> 16) & 0xFFFF;
            return (int)(ac & 0xFFFF);
        }

        public static async Task<DnsResponse> QueryAsync(IPAddress server, string name, ushort type, bool dnssecOk, bool checkingDisabled, CancellationToken ct, int timeoutMs = 3000)
        {
            var id = (ushort)RandomNumberGenerator.GetInt32(0, 65536);
            var q = BuildQuery(id, name, type, dnssecOk, checkingDisabled);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using (var udp = new UdpClient(server.AddressFamily))
            {
                udp.Connect(server, 53);
                await udp.SendAsync(q, ct).ConfigureAwait(false);
                using var to = CancellationTokenSource.CreateLinkedTokenSource(ct); to.CancelAfter(timeoutMs);
                while (true)
                {
                    UdpReceiveResult rr;
                    try { rr = await udp.ReceiveAsync(to.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException($"Nessuna risposta da {server} entro {timeoutMs / 1000} s."); }
                    if (rr.Buffer.Length < 2 || BinaryPrimitives.ReadUInt16BigEndian(rr.Buffer) != id) continue;   // ID diverso: scartato
                    var r = Parse(rr.Buffer);
                    if (!r.Truncated) { r.Ms = sw.Elapsed.TotalMilliseconds; r.Server = server.ToString(); return r; }
                    break;
                }
            }
            // Risposta troncata: stessa domanda su TCP (RFC 7766)
            using var tcp = new TcpClient(server.AddressFamily);
            using (var to = CancellationTokenSource.CreateLinkedTokenSource(ct)) { to.CancelAfter(timeoutMs); await tcp.ConnectAsync(server, 53, to.Token).ConfigureAwait(false); }
            var st = tcp.GetStream();
            var framed = new byte[q.Length + 2]; BinaryPrimitives.WriteUInt16BigEndian(framed, (ushort)q.Length); q.CopyTo(framed, 2);
            await st.WriteAsync(framed, ct).ConfigureAwait(false);
            var lenBuf = new byte[2]; await st.ReadExactlyAsync(lenBuf, ct).ConfigureAwait(false);
            var resp = new byte[BinaryPrimitives.ReadUInt16BigEndian(lenBuf)]; await st.ReadExactlyAsync(resp, ct).ConfigureAwait(false);
            var t = Parse(resp); t.Ms = sw.Elapsed.TotalMilliseconds; t.Server = server.ToString(); t.Tcp = true;
            return t;
        }

        /// <summary>
        /// Stato DNSSEC secondo il resolver: «Firmato e validato» (AD=1), «Firma NON valida» (SERVFAIL, ma risponde con CD=1),
        /// «Non firmato» (nessun RRSIG), «Indeterminato».
        /// </summary>
        public static string DnssecVerdict(DnsResponse normal, DnsResponse? withCd)
        {
            if (normal.Rcode == 2 && withCd != null && withCd.Rcode != 2) return "✗ Firma DNSSEC NON valida (bogus): il resolver rifiuta la risposta, che arriva solo disattivando il controllo (CD=1).";
            if (normal.AuthenticData) return "✓ Firmato e validato dal resolver (bit AD=1).";
            var sigs = normal.Answers.Concat(normal.Authority).Any(r => r.TypeCode == 46);
            if (sigs) return "◐ Firme presenti (RRSIG) ma il resolver non ha confermato la validazione (AD=0): usare un resolver che valida (es. 1.1.1.1, 9.9.9.9).";
            if (normal.Rcode == 0 || normal.Rcode == 3) return "○ Zona non firmata con DNSSEC (nessun RRSIG).";
            return "? Indeterminato (" + normal.RcodeText + ").";
        }

        public static string Format(DnsResponse r, string name, string type, bool dnssec)
        {
            var sb = new StringBuilder();
            sb.AppendLine($";; {name} {type} @{r.Server}{(r.Tcp ? " (TCP)" : "")} · {r.RcodeText} · {r.Ms:0} ms · flag: {(r.Authoritative ? "aa " : "")}{(r.RecursionAvailable ? "ra " : "")}{(r.AuthenticData ? "ad " : "")}{(r.CheckingDisabled ? "cd " : "")}");
            if (r.Answers.Count == 0) sb.AppendLine(";; nessuna risposta" + (r.Authority.Count > 0 ? " (autorità: " + r.Authority[0].Name + " " + r.Authority[0].Type + ")" : ""));
            foreach (var a in r.Answers.Where(a => dnssec || a.TypeCode != 46)) sb.AppendLine(a.ToString());
            return sb.ToString();
        }
    }
}
