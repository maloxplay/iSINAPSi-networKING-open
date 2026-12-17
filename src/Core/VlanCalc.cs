// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ISinapsiNetworking.Core
{
    public sealed class VlanEntry { public int Id; public string Name = ""; public Ipv4Subnet? Subnet; public int Line; }

    /// <summary>
    /// Calcolatore VLAN (IEEE 802.1Q): piano ID/nomi/subnet, controlli e configurazione di esempio da copiare (Cisco IOS, MikroTik RouterOS).
    /// Solo testo: l'app non si collega agli apparati.
    /// </summary>
    public static class VlanCalc
    {
        /// <summary>Riga: «ID nome [subnet]», es. «10 Uffici 192.168.10.0/24». Le righe vuote e quelle con # sono ignorate.</summary>
        public static (List<VlanEntry> vlans, List<string> errors, List<string> warnings) Parse(string? text)
        {
            var list = new List<VlanEntry>(); var err = new List<string>(); var warn = new List<string>();
            int n = 0;
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                n++;
                var l = raw; var h = l.IndexOf('#'); if (h >= 0) l = l.Substring(0, h);
                l = l.Trim(); if (l.Length == 0) continue;
                var f = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (!int.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id)) { err.Add($"Riga {n}: «{f[0]}» non è un VLAN ID."); continue; }
                if (id < 1 || id > 4094) { err.Add($"Riga {n}: VLAN {id} fuori intervallo (1-4094; 0 e 4095 sono riservati da 802.1Q)."); continue; }
                Ipv4Subnet? sn = null;
                if (f.Count > 1 && f[f.Count - 1].Contains('/'))
                {
                    if (!Ipv4Subnet.TryParse(f[f.Count - 1], out var s, out var e)) { err.Add($"Riga {n}: subnet non valida ({e})."); continue; }
                    sn = s; f.RemoveAt(f.Count - 1);
                }
                var name = string.Join("_", f.Skip(1));
                if (name.Length == 0) name = "VLAN" + id.ToString("0000", CultureInfo.InvariantCulture);
                if (name.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.'))) { err.Add($"Riga {n}: nome «{name}» con caratteri non ammessi (lettere, cifre, _ - .)."); continue; }
                if (name.Length > 32) warn.Add($"VLAN {id}: nome oltre 32 caratteri (limite di Cisco IOS).");
                list.Add(new VlanEntry { Id = id, Name = name, Subnet = sn, Line = n });
            }
            foreach (var g in list.GroupBy(v => v.Id).Where(g => g.Count() > 1)) err.Add($"VLAN {g.Key} ripetuta (righe {string.Join(", ", g.Select(x => x.Line))}).");
            foreach (var g in list.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) warn.Add($"Nome «{g.Key}» usato da più VLAN.");
            if (list.Any(v => v.Id == 1)) warn.Add("VLAN 1 è la VLAN predefinita/nativa di molti switch: meglio non usarla per il traffico utenti.");
            foreach (var v in list.Where(v => v.Id >= 1002 && v.Id <= 1005)) warn.Add($"VLAN {v.Id}: riservata su Cisco (1002-1005, FDDI/Token Ring).");
            var withNet = list.Where(v => v.Subnet != null).ToList();
            for (int i = 0; i < withNet.Count; i++)
                for (int j = i + 1; j < withNet.Count; j++)
                {
                    var a = withNet[i].Subnet!; var b = withNet[j].Subnet!;
                    if (a.Network <= b.Broadcast && b.Network <= a.Broadcast) err.Add($"Le subnet di VLAN {withNet[i].Id} ({a}) e VLAN {withNet[j].Id} ({b}) si sovrappongono.");
                }
            foreach (var v in withNet.Where(v => v.Subnet!.Prefix > 30)) warn.Add($"VLAN {v.Id}: /{v.Subnet!.Prefix} non lascia spazio per gateway e host.");
            return (list.OrderBy(v => v.Id).ToList(), err, warn);
        }

        /// <summary>Elenco compatto per «allowed vlan»: 10,20,30-33.</summary>
        public static string Compact(IEnumerable<int> ids)
        {
            var s = ids.Distinct().OrderBy(x => x).ToList(); var parts = new List<string>();
            for (int i = 0; i < s.Count;)
            {
                int j = i; while (j + 1 < s.Count && s[j + 1] == s[j] + 1) j++;
                parts.Add(j - i >= 2 ? $"{s[i]}-{s[j]}" : j == i ? $"{s[i]}" : $"{s[i]},{s[j]}");
                i = j + 1;
            }
            return string.Join(",", parts);
        }

        /// <summary>Espande «10,20,30-33» (al più 4094 valori, ID 1-4094).</summary>
        public static List<int> Expand(string? text)
        {
            var r = new SortedSet<int>();
            foreach (var p in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var d = p.Split('-');
                if (d.Length == 1 && int.TryParse(d[0], out var a)) { if (a >= 1 && a <= 4094) r.Add(a); }
                else if (d.Length == 2 && int.TryParse(d[0], out var x) && int.TryParse(d[1], out var y) && x <= y) for (int i = Math.Max(1, x); i <= Math.Min(4094, y); i++) r.Add(i);
                else throw new FormatException($"Intervallo non valido: «{p}».");
            }
            return r.ToList();
        }

        public static string Table(List<VlanEntry> v)
        {
            var sb = new StringBuilder($"{"VLAN",5}  {"Nome",-20} {"Subnet",-18} {"Gateway (1° host)",-17} {"Maschera",-15} {"Host",6}\n");
            foreach (var x in v)
                sb.AppendLine(x.Subnet == null ? $"{x.Id,5}  {x.Name,-20} {"-",-18}" :
                    $"{x.Id,5}  {x.Name,-20} {x.Subnet.ToString(),-18} {Ipv4Subnet.ToIp(x.Subnet.FirstHost),-17} {Ipv4Subnet.ToIp(x.Subnet.Mask),-15} {x.Subnet.UsableHosts,6}");
            return sb.ToString();
        }

        /// <summary>Configurazione di esempio Cisco IOS / IOS-XE (vlan, SVI, trunk e porta access).</summary>
        public static string Cisco(List<VlanEntry> v, string trunk = "GigabitEthernet1/0/24", string access = "GigabitEthernet1/0/1")
        {
            var sb = new StringBuilder("! Esempio Cisco IOS generato da " + Brand.Name + " - verificare prima di applicare\n");
            foreach (var x in v) sb.Append($"vlan {x.Id}\n name {x.Name}\n");
            sb.Append("!\n");
            foreach (var x in v.Where(x => x.Subnet != null && x.Subnet.Prefix <= 30))
                sb.Append($"interface Vlan{x.Id}\n description {x.Name}\n ip address {Ipv4Subnet.ToIp(x.Subnet!.FirstHost)} {Ipv4Subnet.ToIp(x.Subnet.Mask)}\n no shutdown\n!\n");
            if (v.Count > 0)
            {
                sb.Append($"interface {trunk}\n description trunk\n switchport mode trunk\n switchport trunk allowed vlan {Compact(v.Select(x => x.Id))}\n!\n");
                sb.Append($"interface {access}\n description access {v[0].Name}\n switchport mode access\n switchport access vlan {v[0].Id}\n spanning-tree portfast\n!\n");
            }
            return sb.ToString();
        }

        /// <summary>Configurazione di esempio MikroTik RouterOS 7 (bridge con VLAN filtering).</summary>
        public static string MikroTik(List<VlanEntry> v, string bridge = "bridge1", string trunk = "ether1")
        {
            var sb = new StringBuilder("# Esempio MikroTik RouterOS 7 generato da " + Brand.Name + " - verificare prima di applicare\n");
            foreach (var x in v)
            {
                var ifn = $"vlan{x.Id}-{x.Name}";
                sb.Append($"/interface vlan add interface={bridge} name={ifn} vlan-id={x.Id}\n");
                sb.Append($"/interface bridge vlan add bridge={bridge} vlan-ids={x.Id} tagged={bridge},{trunk}\n");
                if (x.Subnet != null && x.Subnet.Prefix <= 30) sb.Append($"/ip address add address={Ipv4Subnet.ToIp(x.Subnet.FirstHost)}/{x.Subnet.Prefix} interface={ifn}\n");
            }
            sb.Append($"# Al termine (attenzione: può interrompere l'accesso se la VLAN di gestione non è configurata):\n# /interface bridge set {bridge} vlan-filtering=yes\n");
            return sb.ToString();
        }
    }
}
