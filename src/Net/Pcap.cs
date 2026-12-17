// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// alpha14.2: lettore di catture .pcap (microsecondi/nanosecondi, entrambi gli ordini dei byte) e .pcapng (anche quelle
    /// prodotte da «pktmon etl2pcap» di Windows) e estrazione dei datagrammi UDP da Ethernet (anche con VLAN), Linux SLL/SLL2,
    /// IP grezzo e loopback. Scritto da zero, senza librerie di cattura.
    /// </summary>
    public static class Pcap
    {
        public sealed class Packet { public double Ts; public int Link; public byte[] Data = Array.Empty<byte>(); }
        public sealed class Udp { public double Ts; public string Src = "", Dst = ""; public int SrcPort, DstPort; public byte[] Payload = Array.Empty<byte>(); }

        public static List<Packet> Read(byte[] d)
        {
            if (d.Length < 12) throw new InvalidDataException("file troppo corto per una cattura");
            uint m = BitConverter.ToUInt32(d, 0);
            if (m == 0x0A0D0D0A) return ReadNg(d);
            bool sw, ns;
            switch (m)
            {
                case 0xA1B2C3D4: sw = false; ns = false; break; case 0xD4C3B2A1: sw = true; ns = false; break;
                case 0xA1B23C4D: sw = false; ns = true; break; case 0x4D3CB2A1: sw = true; ns = true; break;
                default: throw new InvalidDataException("formato non riconosciuto: servono file .pcap o .pcapng");
            }
            if (d.Length < 24) throw new InvalidDataException("intestazione pcap troncata");
            int link = (int)(U32(d, 20, sw) & 0x0FFFFFFF); var r = new List<Packet>(); int i = 24;
            while (i + 16 <= d.Length)
            {
                uint s = U32(d, i, sw), us = U32(d, i + 4, sw); int cap = (int)U32(d, i + 8, sw); i += 16;
                if (cap < 0 || i + cap > d.Length) break; // ultimo pacchetto troncato: ci si ferma
                r.Add(new Packet { Ts = s + us / (ns ? 1e9 : 1e6), Link = link, Data = d.AsSpan(i, cap).ToArray() }); i += cap;
            }
            return r;
        }
        private static uint U32(byte[] d, int i, bool sw) { var v = BitConverter.ToUInt32(d, i); return sw ? System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v) : v; }
        private static ushort U16(byte[] d, int i, bool sw) { var v = BitConverter.ToUInt16(d, i); return sw ? System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v) : v; }

        private static List<Packet> ReadNg(byte[] d)
        {
            var r = new List<Packet>(); var ifLink = new List<int>(); var ifRes = new List<double>(); bool sw = false; int i = 0;
            while (i + 12 <= d.Length)
            {
                uint type = BitConverter.ToUInt32(d, i);
                if (type == 0x0A0D0D0A)
                {
                    uint bom = BitConverter.ToUInt32(d, i + 8); sw = bom == 0x4D3C2B1A; if (!sw && bom != 0x1A2B3C4D) throw new InvalidDataException("pcapng non valido");
                    ifLink.Clear(); ifRes.Clear();
                }
                else type = U32(d, i, sw);
                int len = (int)U32(d, i + 4, sw); if (len < 12 || i + len > d.Length) break;
                int b = i + 8, end = i + len - 4;
                switch (type)
                {
                    case 1: // interfaccia
                        {
                            ifLink.Add(U16(d, b, sw)); double res = 1e-6; int o = b + 8;
                            while (o + 4 <= end) { int code = U16(d, o, sw), ol = U16(d, o + 2, sw); if (code == 0) break; if (code == 9 && ol >= 1) { byte v = d[o + 4]; res = (v & 0x80) != 0 ? Math.Pow(2, -(v & 0x7F)) : Math.Pow(10, -v); } o += 4 + ((ol + 3) & ~3); }
                            ifRes.Add(res); break;
                        }
                    case 6: // pacchetto esteso
                        {
                            int ifc = (int)U32(d, b, sw); ulong ts = (ulong)U32(d, b + 4, sw) << 32 | U32(d, b + 8, sw); int cap = (int)U32(d, b + 12, sw);
                            if (cap >= 0 && b + 20 + cap <= end + 4 && ifc < ifLink.Count) r.Add(new Packet { Ts = ts * ifRes[ifc], Link = ifLink[ifc], Data = d.AsSpan(b + 20, cap).ToArray() });
                            break;
                        }
                    case 3: // pacchetto semplice (senza ora)
                        {
                            int orig = (int)U32(d, b, sw); int cap = Math.Min(orig, end - (b + 4));
                            if (ifLink.Count > 0 && cap > 0) r.Add(new Packet { Ts = r.Count > 0 ? r[^1].Ts : 0, Link = ifLink[0], Data = d.AsSpan(b + 4, cap).ToArray() });
                            break;
                        }
                }
                i += len;
            }
            return r;
        }

        public static List<Udp> UdpOf(IEnumerable<Packet> pkts)
        {
            var r = new List<Udp>();
            foreach (var p in pkts) { var u = Extract(p); if (u != null) r.Add(u); }
            return r;
        }
        public static Udp? Extract(Packet p)
        {
            var d = p.Data; int o; int eth;
            switch (p.Link)
            {
                case 1: // Ethernet
                    if (d.Length < 14) return null; eth = d[12] << 8 | d[13]; o = 14;
                    while ((eth == 0x8100 || eth == 0x88A8) && d.Length >= o + 4) { eth = d[o + 2] << 8 | d[o + 3]; o += 4; }
                    break;
                case 113: if (d.Length < 16) return null; eth = d[14] << 8 | d[15]; o = 16; break; // Linux SLL
                case 276: if (d.Length < 20) return null; eth = d[0] << 8 | d[1]; o = 20; break; // Linux SLL2
                case 0: case 108: if (d.Length < 4) return null; { int fam = BitConverter.ToInt32(d, 0); if (fam > 0xFFFF) fam = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(fam); eth = fam == 2 ? 0x0800 : 0x86DD; } o = 4; break;
                case 101: case 12: case 14: if (d.Length < 1) return null; eth = (d[0] >> 4) == 6 ? 0x86DD : 0x0800; o = 0; break;
                case 228: eth = 0x0800; o = 0; break; case 229: eth = 0x86DD; o = 0; break;
                default: return null;
            }
            string src, dst; int proto, l4;
            if (eth == 0x0800)
            {
                if (d.Length < o + 20 || (d[o] >> 4) != 4) return null; int ihl = (d[o] & 0x0F) * 4; int frag = (d[o + 6] & 0x1F) << 8 | d[o + 7]; bool mf = (d[o + 6] & 0x20) != 0;
                if (frag != 0 || mf) return null; // frammenti: non ricomposti
                proto = d[o + 9]; src = new IPAddress(d.AsSpan(o + 12, 4)).ToString(); dst = new IPAddress(d.AsSpan(o + 16, 4)).ToString();
                int tot = d[o + 2] << 8 | d[o + 3]; l4 = o + ihl; if (tot > 0 && o + tot < d.Length) d = d.AsSpan(0, o + tot).ToArray(); // padding Ethernet
            }
            else if (eth == 0x86DD)
            {
                if (d.Length < o + 40) return null; proto = d[o + 6]; src = new IPAddress(d.AsSpan(o + 8, 16)).ToString(); dst = new IPAddress(d.AsSpan(o + 24, 16)).ToString(); l4 = o + 40;
                while (proto is 0 or 43 or 60 && d.Length >= l4 + 8) { proto = d[l4]; l4 += (d[l4 + 1] + 1) * 8; }
                if (proto == 44) return null;
            }
            else return null;
            if (proto != 17 || d.Length < l4 + 8) return null;
            int sp = d[l4] << 8 | d[l4 + 1], dp = d[l4 + 2] << 8 | d[l4 + 3], ulen = d[l4 + 4] << 8 | d[l4 + 5];
            int plen = Math.Min(d.Length - l4 - 8, ulen >= 8 ? ulen - 8 : d.Length - l4 - 8); if (plen < 0) return null;
            return new Udp { Ts = p.Ts, Src = src, Dst = dst, SrcPort = sp, DstPort = dp, Payload = d.AsSpan(l4 + 8, plen).ToArray() };
        }

        // ------------------------------------------------------------------ scrittura (test e cattura simulata)
        public static byte[] WritePcap(IEnumerable<(double ts, byte[] frame)> frames, int link = 1)
        {
            using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
            w.Write(0xA1B2C3D4); w.Write((ushort)2); w.Write((ushort)4); w.Write(0); w.Write(0); w.Write(65535); w.Write(link);
            foreach (var (ts, f) in frames) { w.Write((uint)Math.Floor(ts)); w.Write((uint)Math.Round((ts - Math.Floor(ts)) * 1e6)); w.Write(f.Length); w.Write(f.Length); w.Write(f); }
            return ms.ToArray();
        }
        /// <summary>pcapng minimale (SHB + IDB con risoluzione in microsecondi + EPB), come quello di «pktmon etl2pcap».</summary>
        public static byte[] WritePcapNg(IEnumerable<(double ts, byte[] frame)> frames, int link = 1)
        {
            using var ms = new MemoryStream(); using var w = new BinaryWriter(ms);
            w.Write(0x0A0D0D0A); w.Write(28); w.Write(0x1A2B3C4D); w.Write((ushort)1); w.Write((ushort)0); w.Write(-1L); w.Write(28);
            w.Write(1); w.Write(20); w.Write((ushort)link); w.Write((ushort)0); w.Write(65535); w.Write(20);
            foreach (var (ts, f) in frames)
            {
                int pad = (4 - f.Length % 4) % 4, len = 32 + f.Length + pad; ulong t = (ulong)Math.Round(ts * 1e6);
                w.Write(6); w.Write(len); w.Write(0); w.Write((uint)(t >> 32)); w.Write((uint)t); w.Write(f.Length); w.Write(f.Length); w.Write(f); w.Write(new byte[pad]); w.Write(len);
            }
            return ms.ToArray();
        }
        /// <summary>Trama Ethernet + IPv4 + UDP (per test e dati di esempio).</summary>
        public static byte[] UdpFrame(string src, int sp, string dst, int dp, byte[] payload)
        {
            var f = new byte[14 + 20 + 8 + payload.Length]; f[12] = 0x08; f[13] = 0x00; int o = 14;
            f[o] = 0x45; int tot = 20 + 8 + payload.Length; f[o + 2] = (byte)(tot >> 8); f[o + 3] = (byte)tot; f[o + 8] = 64; f[o + 9] = 17;
            IPAddress.Parse(src).GetAddressBytes().CopyTo(f, o + 12); IPAddress.Parse(dst).GetAddressBytes().CopyTo(f, o + 16);
            int u = o + 20; f[u] = (byte)(sp >> 8); f[u + 1] = (byte)sp; f[u + 2] = (byte)(dp >> 8); f[u + 3] = (byte)dp; f[u + 4] = (byte)((8 + payload.Length) >> 8); f[u + 5] = (byte)(8 + payload.Length);
            payload.CopyTo(f, u + 8); return f;
        }
    }
}
