// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>16.11 · calcolatore di rete grafico (idea 11): valori da mostrare/copiare, classe, appartenenza, divisione in sottoreti. Solo calcolo locale.</summary>
    public static class NetCalc
    {
        public static char ClassOf(uint ip)
        {
            var a = ip >> 24;
            return a < 128 ? 'A' : a < 192 ? 'B' : a < 224 ? 'C' : a < 240 ? 'D' : 'E';
        }
        public static string ClassText(uint ip) => ClassOf(ip) switch
        {
            'A' => "A (maschera storica /8)",
            'B' => "B (maschera storica /16)",
            'C' => "C (maschera storica /24)",
            'D' => "D (multicast)",
            _ => "E (riservata)",
        };
        public static bool Contains(Ipv4Subnet s, uint ip) => (ip & s.Mask) == s.Network;

        public static string Num(ulong v) => v.ToString("N0", CultureInfo.GetCultureInfo("it-IT"));

        /// <summary>Valori della rete, nell'ordine dell'interfaccia (etichetta, valore da copiare).</summary>
        public static List<(string label, string value)> Values(Ipv4Subnet s)
        {
            var bc = s.Prefix >= 31 ? "nessuno" : Ipv4Subnet.ToIp(s.Broadcast);
            return new List<(string, string)>
            {
                ("Indirizzo IP", Ipv4Subnet.ToIp(s.Address)),
                ("Indirizzo di rete", Ipv4Subnet.ToIp(s.Network) + "/" + s.Prefix),
                ("Maschera", Ipv4Subnet.ToIp(s.Mask)),
                ("Prefisso CIDR", "/" + s.Prefix),
                ("Wildcard", Ipv4Subnet.ToIp(s.Wildcard)),
                ("Broadcast", bc),
                ("Primo host", Ipv4Subnet.ToIp(s.FirstHost)),
                ("Ultimo host", Ipv4Subnet.ToIp(s.LastHost)),
                ("Host utilizzabili", Num(s.UsableHosts)),
                ("Indirizzi totali", Num(s.TotalAddresses)),
                ("Classe", ClassText(s.Address)),
                ("Tipo", s.Classification),
                ("Maschera binaria", Ipv4Subnet.ToBinary(s.Mask)),
                ("Indirizzo binario", Ipv4Subnet.ToBinary(s.Address)),
            };
        }

        public static string ValuesText(Ipv4Subnet s) => string.Join(Environment.NewLine, Values(s).Select(v => (v.label + ":").PadRight(20) + v.value));

        /// <summary>Divide la rete in sottoreti di prefisso <paramref name="newPrefix"/> (al massimo <paramref name="max"/> righe).</summary>
        public static List<Ipv4Subnet> Split(Ipv4Subnet s, int newPrefix, int max = 256)
        {
            var list = new List<Ipv4Subnet>();
            if (newPrefix < s.Prefix || newPrefix > 32) return list;
            ulong step = 1UL << (32 - newPrefix);
            ulong count = 1UL << (newPrefix - s.Prefix);
            for (ulong i = 0; i < count && list.Count < max; i++) list.Add(new Ipv4Subnet((uint)(s.Network + i * step), newPrefix));
            return list;
        }
        public static ulong SplitCount(Ipv4Subnet s, int newPrefix) => newPrefix < s.Prefix || newPrefix > 32 ? 0 : 1UL << (newPrefix - s.Prefix);

        /// <summary>Riga della divisione: rete, primo-ultimo host, broadcast.</summary>
        public static string SplitLine(Ipv4Subnet n, int i) =>
            $"{i + 1,4}. {n,-19} host {Ipv4Subnet.ToIp(n.FirstHost)} - {Ipv4Subnet.ToIp(n.LastHost),-15} broadcast {(n.Prefix >= 31 ? "-" : Ipv4Subnet.ToIp(n.Broadcast))}";
    }

    public enum IpCellKind { Vacant, Occupied, Gateway, Self, Network, Broadcast }

    public sealed class IpCell { public uint Ip; public IpCellKind Kind; public string Info = ""; public string Last => (Ip & 255).ToString(CultureInfo.InvariantCulture); }

    public sealed class IpBlock
    {
        public uint Start, End;
        public List<IpCell> Cells = new List<IpCell>();
        public int Occupied => Cells.Count(c => c.Kind == IpCellKind.Occupied || c.Kind == IpCellKind.Gateway || c.Kind == IpCellKind.Self);
        public int Vacant => Cells.Count(c => c.Kind == IpCellKind.Vacant);
        public string Label => Ipv4Subnet.ToIp(Start) + " - " + (End & 255);
    }

    /// <summary>16.11 · visuale a blocchi di 10 IP per il pool DHCP (idea 12) e mappa della sottorete (idea 2). Righe allineate all'ultimo ottetto (.0-.9, .10-.19, …).</summary>
    public sealed class DhcpPlan
    {
        public const int MaxAddresses = 1024;   // fino a /22
        public Ipv4Subnet Subnet = null!;
        public uint Gateway, Self;
        public List<IpBlock> Blocks = new List<IpBlock>();
        public Dictionary<uint, IpCell> Cells = new Dictionary<uint, IpCell>();

        public static bool TryBuild(Ipv4Subnet subnet, IEnumerable<uint> occupied, uint gateway, uint self, IDictionary<uint, string>? info, out DhcpPlan? plan, out string error)
        {
            plan = null; error = "";
            var s = new Ipv4Subnet(subnet.Network, subnet.Prefix);
            if (s.TotalAddresses > MaxAddresses) { error = $"Rete troppo grande per la griglia ({NetCalc.Num(s.TotalAddresses)} indirizzi): al massimo /22 (1.024 indirizzi)."; return false; }
            var occ = new HashSet<uint>(occupied ?? Array.Empty<uint>());
            var p = new DhcpPlan { Subnet = s, Gateway = gateway, Self = self };
            IpBlock? cur = null;
            for (ulong u = s.Network; u <= s.Broadcast; u++)
            {
                uint ip = (uint)u;
                var k = IpCellKind.Vacant;
                if (s.Prefix <= 30 && ip == s.Network) k = IpCellKind.Network;
                else if (s.Prefix <= 30 && ip == s.Broadcast) k = IpCellKind.Broadcast;
                else if (self != 0 && ip == self) k = IpCellKind.Self;
                else if (gateway != 0 && ip == gateway) k = IpCellKind.Gateway;
                else if (occ.Contains(ip)) k = IpCellKind.Occupied;
                var c = new IpCell { Ip = ip, Kind = k, Info = info != null && info.TryGetValue(ip, out var t) ? t : "" };
                if (cur == null || (ip & 255) % 10 == 0) { cur = new IpBlock { Start = ip }; p.Blocks.Add(cur); }
                cur.Cells.Add(c); cur.End = ip; p.Cells[ip] = c;
            }
            plan = p; return true;
        }

        public int OccupiedCount => Blocks.Sum(b => b.Occupied);
        public int VacantCount => Blocks.Sum(b => b.Vacant);

        /// <summary>Tratto libero più lungo (IP consecutivi liberi). (0,0) se non c'è.</summary>
        public (uint start, uint end) LongestVacant()
        {
            uint bs = 0, be = 0; long best = 0; uint rs = 0; long run = 0; uint prev = 0;
            foreach (var c in Cells.Values.OrderBy(c => c.Ip))
            {
                if (c.Kind == IpCellKind.Vacant)
                {
                    if (run == 0 || c.Ip != prev + 1) { rs = c.Ip; run = 0; }
                    run++;
                    if (run > best) { best = run; bs = rs; be = c.Ip; }
                }
                else run = 0;
                prev = c.Ip;
            }
            return best == 0 ? (0u, 0u) : (bs, be);
        }

        public static int Size(uint start, uint end) => end >= start && start != 0 ? (int)(end - start + 1) : 0;

        /// <summary>Avvisi sul pool proposto: vuoto = pool pulito.</summary>
        public List<string> Check(uint start, uint end)
        {
            var w = new List<string>();
            if (start == 0 || end == 0) { w.Add("Inizio o fine del pool non validi."); return w; }
            if (end < start) { w.Add("La fine del pool è prima dell'inizio."); return w; }
            if (!NetCalc.Contains(Subnet, start) || !NetCalc.Contains(Subnet, end)) { w.Add($"Il pool esce dalla rete {Subnet}."); return w; }
            var inPool = Cells.Values.Where(c => c.Ip >= start && c.Ip <= end).ToList();
            if (inPool.Any(c => c.Kind == IpCellKind.Network)) w.Add("Il pool contiene l'indirizzo di rete " + Ipv4Subnet.ToIp(Subnet.Network) + ".");
            if (inPool.Any(c => c.Kind == IpCellKind.Broadcast)) w.Add("Il pool contiene il broadcast " + Ipv4Subnet.ToIp(Subnet.Broadcast) + ".");
            if (inPool.Any(c => c.Kind == IpCellKind.Gateway)) w.Add("Il pool contiene il gateway " + Ipv4Subnet.ToIp(Gateway) + ".");
            if (inPool.Any(c => c.Kind == IpCellKind.Self)) w.Add("Il pool contiene l'IP di questo PC " + Ipv4Subnet.ToIp(Self) + ".");
            var occ = inPool.Where(c => c.Kind == IpCellKind.Occupied).Select(c => Ipv4Subnet.ToIp(c.Ip)).ToList();
            if (occ.Count > 0) w.Add($"Il pool contiene {occ.Count} IP già occupati: " + string.Join(", ", occ.Take(12)) + (occ.Count > 12 ? ", …" : "") + ".");
            return w;
        }

        public static char Sym(IpCellKind k) => k switch { IpCellKind.Occupied => '#', IpCellKind.Gateway => 'G', IpCellKind.Self => 'P', IpCellKind.Network => 'R', IpCellKind.Broadcast => 'B', _ => '.' };

        public string BlockMap(IpBlock b, uint ps, uint pe) => new string(b.Cells.Select(c => c.Kind == IpCellKind.Vacant && c.Ip >= ps && c.Ip <= pe ? 'D' : Sym(c.Kind)).ToArray());

        public string Text(uint ps, uint pe, string stamp = "")
        {
            var sb = new StringBuilder();
            sb.AppendLine(Brand.Name + " · Piano pool DHCP");
            if (stamp.Length > 0) sb.AppendLine(stamp);
            sb.AppendLine($"Rete: {Subnet}   maschera {Ipv4Subnet.ToIp(Subnet.Mask)}");
            sb.AppendLine($"Gateway: {(Gateway == 0 ? "-" : Ipv4Subnet.ToIp(Gateway))}   IP del PC: {(Self == 0 ? "-" : Ipv4Subnet.ToIp(Self))}");
            sb.AppendLine($"Occupati: {OccupiedCount}   Liberi: {VacantCount}");
            sb.AppendLine($"Pool DHCP: {(ps == 0 ? "-" : Ipv4Subnet.ToIp(ps))} - {(pe == 0 ? "-" : Ipv4Subnet.ToIp(pe))}   ({Size(ps, pe)} indirizzi)");
            var w = Check(ps, pe);
            sb.AppendLine(w.Count == 0 ? "Controllo: nessun IP occupato, gateway o PC nel pool." : "AVVISI: " + string.Join(" ", w));
            sb.AppendLine();
            sb.AppendLine("Legenda: # occupato  G gateway  P questo PC  R rete  B broadcast  D pool DHCP libero  . libero");
            foreach (var b in Blocks) sb.AppendLine($"{b.Label,-22} {BlockMap(b, ps, pe),-10}  occupati {b.Occupied,2}  liberi {b.Vacant,2}");
            sb.AppendLine();
            sb.AppendLine(("iSINAPSi · " + Brand.Powered));
            return sb.ToString();
        }

        public List<List<string>> Table(uint ps, uint pe) => Blocks.Select(b => new List<string>
        {
            b.Label, BlockMap(b, ps, pe), b.Occupied.ToString(CultureInfo.InvariantCulture), b.Vacant.ToString(CultureInfo.InvariantCulture),
            string.Join(", ", b.Cells.Where(c => c.Kind is IpCellKind.Occupied or IpCellKind.Gateway or IpCellKind.Self).Select(c => c.Last + (c.Info.Length > 0 ? " " + c.Info : "")))
        }).ToList();
    }
}
