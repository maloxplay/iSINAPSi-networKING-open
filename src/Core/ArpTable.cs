// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Lettura della tabella ARP del sistema in un colpo solo (sola lettura, nessun pacchetto inviato):
    /// Windows GetIpNetTable (buffer MIB_IPNETTABLE), macOS «arp -an», Linux /proc/net/arp.
    /// Sostituisce la risoluzione per singolo host (SendARP bloccante, un processo «arp» per host) che rallentava la scansione.
    /// Restituisce IPv4 (uint in ordine host) → MAC "AA:BB:CC:DD:EE:FF"; scarta voci incomplete, MAC nulli, broadcast e multicast.
    /// </summary>
    public static class ArpTable
    {
        public static bool IsUsableMac(byte[] mac)
        {
            if (mac == null || mac.Length != 6) return false;
            bool zero = true, ff = true;
            foreach (var b in mac) { if (b != 0) zero = false; if (b != 0xFF) ff = false; }
            return !zero && !ff && (mac[0] & 1) == 0; // bit I/G = 1: multicast
        }

        private static string Fmt(byte[] m) => string.Join(":", Array.ConvertAll(m, b => b.ToString("X2")));

        /// <summary>MAC testuale con separatori ':' o '-', anche senza zeri iniziali (macOS: "0:1a:2b:3:4:5").</summary>
        public static bool TryParseMac(string s, out byte[] mac)
        {
            mac = Array.Empty<byte>();
            var parts = (s ?? "").Trim().Split(':', '-');
            if (parts.Length != 6) return false;
            var m = new byte[6];
            for (int i = 0; i < 6; i++)
                if (parts[i].Length < 1 || parts[i].Length > 2 || !byte.TryParse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out m[i])) return false;
            mac = m; return true;
        }

        private static void Add(Dictionary<uint, string> d, string ip, string macText)
        {
            if (!IPAddress.TryParse(ip, out var a) || a.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return;
            if (!TryParseMac(macText, out var m) || !IsUsableMac(m)) return;
            d[Ipv4Subnet.FromIPAddress(a)] = Fmt(m);
        }

        /// <summary>Linux /proc/net/arp: "IP HWtype Flags HWaddress Mask Device"; flag 0x2 (ATF_COM) = voce completa.</summary>
        public static Dictionary<uint, string> ParseProcNetArp(string text)
        {
            var d = new Dictionary<uint, string>();
            foreach (var line in (text ?? "").Split('\n'))
            {
                var f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 4 || !f[2].StartsWith("0x", StringComparison.OrdinalIgnoreCase)) continue;
                if (!int.TryParse(f[2].Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags) || (flags & 0x2) == 0) continue;
                Add(d, f[0], f[3]);
            }
            return d;
        }

        private static readonly Regex MacArpLine = new Regex(@"\((\d{1,3}(?:\.\d{1,3}){3})\)\s+at\s+([0-9A-Fa-f]{1,2}(?:[:\-][0-9A-Fa-f]{1,2}){5})\b", RegexOptions.Compiled);

        /// <summary>macOS/BSD «arp -an»: "? (192.168.1.1) at 0:1a:2b:3c:4d:5e on en0 ifscope [ethernet]"; "(incomplete)" scartate.</summary>
        public static Dictionary<uint, string> ParseArpAn(string text)
        {
            var d = new Dictionary<uint, string>();
            foreach (var line in (text ?? "").Split('\n'))
            {
                var m = MacArpLine.Match(line);
                if (m.Success) Add(d, m.Groups[1].Value, m.Groups[2].Value);
            }
            return d;
        }

        /// <summary>Dimensione di MIB_IPNETROW: dwIndex, dwPhysAddrLen, bPhysAddr[8], dwAddr, dwType.</summary>
        public const int MibIpNetRowSize = 24;

        /// <summary>
        /// Windows GetIpNetTable: DWORD dwNumEntries seguito da MIB_IPNETROW. dwAddr è in ordine di rete (byte a.b.c.d in memoria).
        /// dwType: 4 statica, 3 dinamica (accettate), 2 non valida, 1 altro.
        /// </summary>
        public static Dictionary<uint, string> ParseMibIpNetTable(byte[] buf, int length)
        {
            var d = new Dictionary<uint, string>();
            if (buf == null || length < 4) return d;
            length = Math.Min(length, buf.Length);
            long n = BitConverter.ToUInt32(buf, 0);
            for (long i = 0; i < n; i++)
            {
                long o = 4 + i * MibIpNetRowSize;
                if (o + MibIpNetRowSize > length) break;
                uint physLen = BitConverter.ToUInt32(buf, (int)o + 4);
                uint type = BitConverter.ToUInt32(buf, (int)o + 20);
                if (physLen != 6 || (type != 3 && type != 4)) continue;
                var mac = new byte[6]; Array.Copy(buf, o + 8, mac, 0, 6);
                if (!IsUsableMac(mac)) continue;
                uint ip = (uint)(buf[o + 16] << 24 | buf[o + 17] << 16 | buf[o + 18] << 8 | buf[o + 19]);
                d[ip] = Fmt(mac);
            }
            return d;
        }
    
        /// <summary>Dimensione di MIB_IPNET_ROW2 (x64/arm64): SOCKADDR_INET 28, indice 4, LUID 8, MAC[32], lunghezza 4, stato 4, flag 4, raggiungibilità 4.</summary>
        public const int MibIpNetRow2Size = 88;

        /// <summary>
        /// Windows GetIpNetTable2 (AF_INET): ULONG NumEntries, 4 byte di allineamento, poi MIB_IPNET_ROW2.
        /// Stato NL_NEIGHBOR_STATE: 0 irraggiungibile, 1 incompleta (scartate); 2 probe, 3 delay, 4 stale, 5 raggiungibile, 6 permanente (accettate,
        /// come le voci "dinamiche" di GetIpNetTable: è la stessa cache usata da SendARP).
        /// </summary>
        public static Dictionary<uint, string> ParseMibIpNetTable2(byte[] buf, int length)
        {
            var d = new Dictionary<uint, string>();
            if (buf == null || length < 8) return d;
            length = Math.Min(length, buf.Length);
            long n = BitConverter.ToUInt32(buf, 0);
            for (long i = 0; i < n; i++)
            {
                long o = 8 + i * MibIpNetRow2Size;
                if (o + MibIpNetRow2Size > length) break;
                if (BitConverter.ToUInt16(buf, (int)o) != 2) continue; // AF_INET
                uint physLen = BitConverter.ToUInt32(buf, (int)o + 72);
                uint state = BitConverter.ToUInt32(buf, (int)o + 76);
                if (physLen != 6 || state < 2 || state > 6) continue;
                var mac = new byte[6]; Array.Copy(buf, o + 40, mac, 0, 6);
                if (!IsUsableMac(mac)) continue;
                uint ip = (uint)(buf[o + 4] << 24 | buf[o + 5] << 16 | buf[o + 6] << 8 | buf[o + 7]);
                d[ip] = Fmt(mac);
            }
            return d;
        }
    }
}
