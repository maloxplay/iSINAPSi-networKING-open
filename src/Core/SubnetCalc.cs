// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>Calcolo di subnet IPv4 (RFC 950, RFC 4632 CIDR, RFC 3021 per /31) e suddivisione VLSM.</summary>
    public sealed class Ipv4Subnet
    {
        public uint Network { get; }
        public int Prefix { get; }
        public uint Address { get; }

        public Ipv4Subnet(uint address, int prefix)
        {
            if (prefix < 0 || prefix > 32) throw new ArgumentOutOfRangeException(nameof(prefix), "Il prefisso deve essere tra 0 e 32.");
            Address = address; Prefix = prefix; Network = address & Mask;
        }

        public uint Mask => Prefix == 0 ? 0u : uint.MaxValue << (32 - Prefix);
        public uint Wildcard => ~Mask;
        public uint Broadcast => Network | Wildcard;
        public ulong TotalAddresses => 1UL << (32 - Prefix);
        /// <summary>Host utilizzabili: /32 = 1 (host singolo), /31 = 2 (punto-punto, RFC 3021), altrimenti totale - 2.</summary>
        public ulong UsableHosts => Prefix == 32 ? 1UL : Prefix == 31 ? 2UL : TotalAddresses - 2;
        public uint FirstHost => Prefix >= 31 ? Network : Network + 1;
        public uint LastHost => Prefix >= 31 ? Broadcast : Broadcast - 1;

        public static Ipv4Subnet Parse(string text)
        {
            if (!TryParse(text, out var s, out var err)) throw new FormatException(err);
            return s!;
        }

        /// <summary>Accetta "192.168.1.10/24", "192.168.1.10 255.255.255.0" o "192.168.1.10/255.255.255.0".</summary>
        public static bool TryParse(string text, out Ipv4Subnet? subnet, out string error)
        {
            subnet = null; error = "";
            text = (text ?? "").Trim();
            var parts = text.Split(new[] { '/', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) { error = "Indirizzo mancante."; return false; }
            if (!TryParseIp(parts[0], out var ip)) { error = $"Indirizzo IPv4 non valido: {parts[0]}"; return false; }
            int prefix = 32;
            if (parts.Length >= 2)
            {
                if (parts[1].Contains("."))
                {
                    if (!TryParseIp(parts[1], out var m) || !TryMaskToPrefix(m, out prefix)) { error = $"Maschera non valida (deve essere contigua): {parts[1]}"; return false; }
                }
                else if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out prefix) || prefix > 32) { error = $"Prefisso non valido: {parts[1]}"; return false; }
            }
            subnet = new Ipv4Subnet(ip, prefix);
            return true;
        }

        public static bool TryParseIp(string s, out uint ip)
        {
            ip = 0;
            var p = (s ?? "").Trim().Split('.');
            if (p.Length != 4) return false;
            foreach (var x in p)
            {
                if (x.Length == 0 || x.Length > 3 || !x.All(char.IsDigit)) return false;
                var v = int.Parse(x, CultureInfo.InvariantCulture);
                if (v > 255) return false;
                ip = (ip << 8) | (uint)v;
            }
            return true;
        }

        public static bool TryMaskToPrefix(uint mask, out int prefix)
        {
            prefix = 0;
            var m = mask;
            while ((m & 0x80000000u) != 0) { prefix++; m <<= 1; }
            return m == 0; // contigua
        }

        public static uint PrefixToMask(int prefix) => prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);

        /// <summary>
        /// alpha16.2 — prefisso IPv4 da mostrare: se disponibile usa la maschera IPv4 (IPv4Mask), altrimenti PrefixLength.
        /// Per un indirizzo APIPA (169.254.x.x) un prefisso diverso da 16 è sospetto (Windows usa /16): si mostra comunque il valore letto ma con «(?)»
        /// e, se c'è la maschera, il prefisso ricavato da essa. Restituisce (testo, nota).
        /// </summary>
        public static (string text, string note) PrefixText(IPAddress addr, int reportedPrefix, IPAddress? mask)
        {
            int fromMask = -1;
            if (mask != null && mask.AddressFamily == AddressFamily.InterNetwork && TryMaskToPrefix(FromIPAddress(mask), out var pm)) fromMask = pm;
            bool apipa = addr.AddressFamily == AddressFamily.InterNetwork && (FromIPAddress(addr) & 0xFFFF0000) == 0xA9FE0000;
            int best = fromMask >= 0 ? fromMask : reportedPrefix;
            if (apipa && best != 16)
            {
                if (fromMask >= 0 && fromMask != 16) return (best.ToString(System.Globalization.CultureInfo.InvariantCulture) + " (?)", "prefisso insolito per un indirizzo APIPA (atteso /16); valore letto dalla maschera");
                if (fromMask < 0) return ("16 (?)", $"Windows ha indicato /{reportedPrefix} per un indirizzo APIPA: mostrato /16 (APIPA è sempre 255.255.0.0)");
            }
            return (best.ToString(System.Globalization.CultureInfo.InvariantCulture), "");
        }
        public static string ToIp(uint v) => $"{v >> 24}.{(v >> 16) & 255}.{(v >> 8) & 255}.{v & 255}";
        public static string ToBinary(uint v) =>
            string.Join(".", new[] { v >> 24, (v >> 16) & 255, (v >> 8) & 255, v & 255 }.Select(o => Convert.ToString((int)o, 2).PadLeft(8, '0')));

        public static IPAddress ToIPAddress(uint v) => new IPAddress(new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v });
        public static uint FromIPAddress(IPAddress a)
        {
            var b = a.GetAddressBytes();
            if (b.Length != 4) throw new ArgumentException("Non è un indirizzo IPv4.");
            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        public string Classification
        {
            get
            {
                var a = Address;
                if ((a & 0xFF000000) == 0x0A000000 || (a & 0xFFF00000) == 0xAC100000 || (a & 0xFFFF0000) == 0xC0A80000) return "privato (RFC 1918)";
                if ((a & 0xFFC00000) == 0x64400000) return "CGNAT (RFC 6598, 100.64.0.0/10)";
                if ((a & 0xFF000000) == 0x7F000000) return "loopback";
                if ((a & 0xFFFF0000) == 0xA9FE0000) return "link-local (APIPA)";
                if ((a & 0xF0000000) == 0xE0000000) return "multicast";
                if ((a & 0xF0000000) == 0xF0000000) return "riservato";
                return "pubblico";
            }
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Indirizzo         {ToIp(Address)}/{Prefix}   ({Classification})");
            sb.AppendLine($"Rete              {ToIp(Network)}/{Prefix}");
            sb.AppendLine($"Maschera          {ToIp(Mask)}");
            sb.AppendLine($"Wildcard          {ToIp(Wildcard)}");
            sb.AppendLine($"Broadcast         {(Prefix >= 31 ? "nessuno (" + (Prefix == 31 ? "/31 punto-punto, RFC 3021" : "/32 host") + ")" : ToIp(Broadcast))}");
            sb.AppendLine($"Primo host        {ToIp(FirstHost)}");
            sb.AppendLine($"Ultimo host       {ToIp(LastHost)}");
            sb.AppendLine($"Host utilizzabili {UsableHosts:N0}".Replace(",", "."));
            sb.AppendLine($"Indirizzi totali  {TotalAddresses:N0}".Replace(",", "."));
            sb.AppendLine();
            sb.AppendLine($"Indirizzo (bin)   {ToBinary(Address)}");
            sb.AppendLine($"Maschera  (bin)   {ToBinary(Mask)}");
            sb.AppendLine($"Rete      (bin)   {ToBinary(Network)}");
            return sb.ToString();
        }

        public override string ToString() => $"{ToIp(Network)}/{Prefix}";
    }

    public sealed class VlsmRequest { public string Name = ""; public int Hosts; }
    public sealed class VlsmResult { public string Name = ""; public int Hosts; public Ipv4Subnet Subnet = null!; }

    public static class Vlsm
    {
        /// <summary>Più piccolo prefisso che contiene "hosts" host utilizzabili (2 host -> /30; 1 host -> /32 non usato: minimo /30 come da prassi).</summary>
        public static int PrefixFor(int hosts)
        {
            if (hosts < 1) throw new ArgumentOutOfRangeException(nameof(hosts));
            for (var p = 30; p >= 0; p--)
                if ((1UL << (32 - p)) - 2 >= (ulong)hosts) return p;
            throw new ArgumentOutOfRangeException(nameof(hosts));
        }

        /// <summary>Assegna le subnet dalla più grande alla più piccola, in ordine, dentro "parent". Errore se lo spazio non basta.</summary>
        public static List<VlsmResult> Allocate(Ipv4Subnet parent, IEnumerable<VlsmRequest> requests)
        {
            var list = requests.OrderByDescending(r => r.Hosts).ToList();
            var res = new List<VlsmResult>();
            ulong next = parent.Network;
            ulong end = (ulong)parent.Broadcast + 1;
            foreach (var r in list)
            {
                var p = PrefixFor(r.Hosts);
                if (p < parent.Prefix) throw new InvalidOperationException($"\"{r.Name}\" ({r.Hosts} host) non entra in {parent}.");
                var size = 1UL << (32 - p);
                next = (next + size - 1) / size * size; // allineamento
                if (next + size > end) throw new InvalidOperationException($"Spazio esaurito in {parent} per \"{r.Name}\" ({r.Hosts} host, /{p}).");
                res.Add(new VlsmResult { Name = r.Name, Hosts = r.Hosts, Subnet = new Ipv4Subnet((uint)next, p) });
                next += size;
            }
            return res;
        }
    }

    /// <summary>Intervalli di indirizzi per le scansioni: "192.168.1.0/24", "10.0.0.1-10.0.0.50", "10.0.0.1-50", singolo IP; più voci separate da virgola.</summary>
    public static class IpRange
    {
        public const int MaxHosts = 65536;

        public static List<uint> Expand(string spec)
        {
            var res = new List<uint>();
            foreach (var raw in (spec ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var s = raw.Trim();
                if (s.Length == 0) continue;
                if (s.Contains("/"))
                {
                    var sub = Ipv4Subnet.Parse(s);
                    if (sub.Prefix < 16) throw new FormatException("Intervallo troppo grande (massimo /16).");
                    for (ulong a = sub.FirstHost; a <= sub.LastHost; a++) res.Add((uint)a);
                }
                else if (s.Contains("-"))
                {
                    var p = s.Split('-');
                    if (p.Length != 2 || !Ipv4Subnet.TryParseIp(p[0], out var a)) throw new FormatException($"Intervallo non valido: {s}");
                    uint b;
                    if (p[1].Contains(".")) { if (!Ipv4Subnet.TryParseIp(p[1], out b)) throw new FormatException($"Intervallo non valido: {s}"); }
                    else
                    {
                        if (!byte.TryParse(p[1].Trim(), out var last)) throw new FormatException($"Intervallo non valido: {s}");
                        b = (a & 0xFFFFFF00) | last;
                    }
                    if (b < a) throw new FormatException($"Intervallo al contrario: {s}");
                    if (b - a >= MaxHosts) throw new FormatException("Intervallo troppo grande (massimo 65536 indirizzi).");
                    for (ulong x = a; x <= b; x++) res.Add((uint)x);
                }
                else
                {
                    if (!Ipv4Subnet.TryParseIp(s, out var a)) throw new FormatException($"Indirizzo non valido: {s}");
                    res.Add(a);
                }
                if (res.Count > MaxHosts) throw new FormatException("Troppi indirizzi (massimo 65536).");
            }
            return res.Distinct().ToList();
        }

        /// <summary>Porte: "22,80,443,8000-8100".</summary>
        public static List<int> ExpandPorts(string spec)
        {
            var res = new SortedSet<int>();
            foreach (var raw in (spec ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var s = raw.Trim();
                if (s.Contains("-"))
                {
                    var p = s.Split('-');
                    if (p.Length != 2 || !int.TryParse(p[0], out var a) || !int.TryParse(p[1], out var b) || a < 1 || b > 65535 || b < a)
                        throw new FormatException($"Intervallo di porte non valido: {s}");
                    for (var x = a; x <= b; x++) res.Add(x);
                }
                else
                {
                    if (!int.TryParse(s, out var a) || a < 1 || a > 65535) throw new FormatException($"Porta non valida: {s}");
                    res.Add(a);
                }
            }
            return res.ToList();
        }
    }
}
