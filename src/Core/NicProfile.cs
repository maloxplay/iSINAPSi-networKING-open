// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace ISinapsiNetworking.Core
{
    /// <summary>Profilo rapido di una scheda di rete (IPv4). Nessun segreto: si salva in chiaro nel JSON dei profili.</summary>
    [DataContract]
    public sealed class NicProfile
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this); // campi assenti nei dati delle versioni precedenti
        [DataMember(Order = 1)] public string Name { get; set; } = "";
        [DataMember(Order = 2)] public bool Dhcp { get; set; } = true;
        [DataMember(Order = 3)] public string Address { get; set; } = "";
        [DataMember(Order = 4)] public string Mask { get; set; } = "255.255.255.0";
        [DataMember(Order = 5)] public string Gateway { get; set; } = "";
        [DataMember(Order = 6)] public bool DnsDhcp { get; set; } = true;
        [DataMember(Order = 7)] public string Dns1 { get; set; } = "";
        [DataMember(Order = 8)] public string Dns2 { get; set; } = "";
        /// <summary>0 = non modificare.</summary>
        [DataMember(Order = 9)] public int Mtu { get; set; }
        [DataMember(Order = 10)] public string Note { get; set; } = "";
        /// <summary>Suffisso DNS specifico della connessione; null = non modificare, "" = cancella.</summary>
        [DataMember(Order = 11)] public string? DnsSuffix { get; set; }
        /// <summary>Metrica IPv4 dell'interfaccia: 0 = non modificare, -1 = automatica, 1-9999 = fissa.</summary>
        [DataMember(Order = 12)] public int Metric { get; set; }
        /// <summary>IP aggiuntivi (alias) "a.b.c.d/nn" o "a.b.c.d" (stessa maschera del principale). Solo con IP statico.</summary>
        [DataMember(Order = 13)] public List<string>? Aliases { get; set; } = new List<string>();
        /// <summary>Protocollo IPv6 sulla scheda: null = non modificare.</summary>
        [DataMember(Order = 14)] public bool? Ipv6 { get; set; }
        /// <summary>Scheda abilitata/disabilitata: null = non modificare.</summary>
        [DataMember(Order = 15)] public bool? Enabled { get; set; }
        /// <summary>VLAN ID impostato tramite la proprietà avanzata del driver ("VlanID"); null = non modificare, 0 = nessuna VLAN.</summary>
        [DataMember(Order = 16)] public int? VlanId { get; set; }

        public IReadOnlyList<string> AliasList => (Aliases ?? new List<string>()).Select(a => a.Trim()).Where(a => a.Length > 0).ToList();

        public override string ToString() => Name;

        public string Summary =>
            (Dhcp ? "DHCP" : $"{Address} / {Mask}" + (Gateway.Length > 0 ? $"  gw {Gateway}" : "")) +
            (DnsDhcp ? "  DNS da DHCP" : $"  DNS {Dns1}{(Dns2.Length > 0 ? ", " + Dns2 : "")}") +
            (Mtu > 0 ? $"  MTU {Mtu}" : "") + (AliasList.Count > 0 ? $"  +{AliasList.Count} alias" : "") + (VlanId.HasValue && VlanId > 0 ? $"  VLAN {VlanId}" : "");

        /// <summary>
        /// Interpreta "a.b.c.d/nn" (o "a.b.c.d" con maschera a parte). La maschera accetta "255.255.255.0", "/24" o "24".
        /// Restituisce false con un messaggio se qualcosa non è valido.
        /// </summary>
        public static bool TryParseAddress(string ipOrCidr, string maskText, out uint ip, out int prefix, out string error)
        {
            ip = 0; prefix = -1; error = "";
            var t = (ipOrCidr ?? "").Trim();
            var slash = t.IndexOf('/');
            var ipPart = slash >= 0 ? t.Substring(0, slash).Trim() : t;
            if (!Ipv4Subnet.TryParseIp(ipPart, out ip)) { error = "Indirizzo IP non valido."; return false; }
            var m = slash >= 0 ? t.Substring(slash + 1).Trim() : (maskText ?? "").Trim().TrimStart('/');
            if (!TryParseMask(m, out prefix)) { error = "Maschera non valida (es. 255.255.255.0 oppure /24)."; return false; }
            return true;
        }

        public static bool TryParseMask(string text, out int prefix)
        {
            prefix = -1; var m = (text ?? "").Trim().TrimStart('/');
            if (m.Length == 0) return false;
            if (!m.Contains('.')) return int.TryParse(m, out prefix) && prefix >= 1 && prefix <= 32;
            return Ipv4Subnet.TryParseIp(m, out var mm) && Ipv4Subnet.TryMaskToPrefix(mm, out prefix) && prefix >= 1;
        }

        /// <summary>Riscrive Address/Mask se l'indirizzo è in notazione CIDR (es. "192.168.1.250/24").</summary>
        public void NormalizeCidr()
        {
            if (Address.Contains('/') && TryParseAddress(Address, Mask, out var ip, out var p, out _)) { Address = Ipv4Subnet.ToIp(ip); Mask = Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(p)); }
            else if (TryParseMask(Mask, out var pm) && !Mask.Contains('.')) Mask = Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(pm));
        }

        /// <summary>Alias normalizzati (ip, prefisso); gli errori finiscono in <paramref name="errors"/>.</summary>
        public List<(uint ip, int prefix)> ParsedAliases(List<string>? errors = null)
        {
            var r = new List<(uint, int)>();
            int basePrefix = TryParseMask(Mask, out var bp) ? bp : 24;
            foreach (var a in AliasList)
            {
                if (TryParseAddress(a, a.Contains('/') ? "" : "/" + basePrefix, out var ip, out var p, out var err)) r.Add((ip, p));
                else errors?.Add($"IP aggiuntivo \"{a}\": {err}");
            }
            return r;
        }

        private bool NeedsNormalize => !Dhcp && (Address.Contains('/') || (Mask.Trim().Length > 0 && !Mask.Contains('.')));
        public NicProfile Normalized() { var c = (NicProfile)MemberwiseClone(); c.Aliases = AliasList.ToList(); c.NormalizeCidr(); return c; }

        /// <summary>Null (dati vecchi o JSON con "campo": null) → stringhe vuote; liste null → vuote.</summary>
        private void FixNulls()
        {
            Name ??= ""; Address ??= ""; Mask ??= ""; Gateway ??= ""; Dns1 ??= ""; Dns2 ??= ""; Note ??= "";
        }

        public List<string> Validate()
        {
            FixNulls();
            if (NeedsNormalize) { var c = Normalized(); if (!c.NeedsNormalize) return c.Validate(); }
            var e = new List<string>();
            if (Name.Trim().Length == 0) e.Add("Nome del profilo mancante.");
            if (!Dhcp)
            {
                if (!Ipv4Subnet.TryParseIp(Address, out var ip)) e.Add("Indirizzo IP non valido.");
                if (!Ipv4Subnet.TryParseIp(Mask, out var m) || !Ipv4Subnet.TryMaskToPrefix(m, out var p) || p == 0) e.Add("Maschera non valida.");
                else if (Ipv4Subnet.TryParseIp(Address, out ip))
                {
                    var s = new Ipv4Subnet(ip, p);
                    if (p <= 30 && (ip == s.Network || ip == s.Broadcast)) e.Add("L'indirizzo coincide con la rete o il broadcast.");
                    if (Gateway.Length > 0)
                    {
                        if (!Ipv4Subnet.TryParseIp(Gateway, out var gw)) e.Add("Gateway non valido.");
                        else if ((gw & s.Mask) != s.Network) e.Add("Il gateway non è nella stessa subnet dell'indirizzo (non sarebbe raggiungibile).");
                        else if (gw == ip) e.Add("Il gateway coincide con l'indirizzo della scheda.");
                        else if (p <= 30 && (gw == s.Network || gw == s.Broadcast)) e.Add("Il gateway coincide con la rete o il broadcast.");
                    }
                }
            }
            if (!DnsDhcp)
            {
                if (Dns1.Length > 0 && !Ipv4Subnet.TryParseIp(Dns1, out _)) e.Add("DNS primario non valido.");
                if (Dns2.Length > 0 && !Ipv4Subnet.TryParseIp(Dns2, out _)) e.Add("DNS secondario non valido.");
                if (Dhcp && Dns1.Length == 0) e.Add("Con DNS statici serve almeno il DNS primario.");
            }
            if (Mtu != 0 && (Mtu < 576 || Mtu > 9216)) e.Add("MTU fuori intervallo (576-9216, 0 = non modificare).");
            if (Metric < -1 || Metric > 9999) e.Add("Metrica fuori intervallo (1-9999; 0 = invariata; automatica).");
            if (VlanId.HasValue && (VlanId < 0 || VlanId > 4094)) e.Add("VLAN ID fuori intervallo (0-4094, 0 = nessuna VLAN).");
            if (DnsSuffix != null && DnsSuffix.Trim().Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(DnsSuffix.Trim(), @"^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*\.?$"))
                e.Add("Suffisso DNS non valido (es. rossi.lan).");
            if (AliasList.Count > 0)
            {
                if (Dhcp) e.Add("Gli IP aggiuntivi richiedono l'IP statico.");
                var al = ParsedAliases(e);
                Ipv4Subnet.TryParseIp(Address, out var main);
                if (al.Any(x => x.ip == main)) e.Add("Un IP aggiuntivo coincide con l'indirizzo principale.");
                if (al.GroupBy(x => x.ip).Any(g => g.Count() > 1)) e.Add("IP aggiuntivi ripetuti.");
                foreach (var (aip, ap) in al) { var sn = new Ipv4Subnet(aip, ap); if (ap <= 30 && (aip == sn.Network || aip == sn.Broadcast)) e.Add($"IP aggiuntivo {Ipv4Subnet.ToIp(aip)}/{ap}: coincide con rete o broadcast."); }
                if (al.Count > 16) e.Add("Al massimo 16 IP aggiuntivi.");
            }
            return e;
        }

        public static bool IsSafeInterfaceName(string name) =>
            !string.IsNullOrWhiteSpace(name) && name.Length <= 256 && name.IndexOfAny(new[] { '"', '%', '\r', '\n', '\0' }) < 0;

        /// <summary>
        /// Comandi netsh documentati da Microsoft ("Netsh interface ipv4" su Microsoft Learn) che applicano il profilo alla scheda.
        /// </summary>
        /// <summary>Quota un testo per una stringa PowerShell tra apici singoli.</summary>
        /// <summary>16.21 · Comandi macOS nativi (networksetup).</summary>
        public List<string> BuildMacCommands(string serviceName)
        {
            if (!IsSafeInterfaceName(serviceName)) throw new ArgumentException("Nome della scheda non utilizzabile in sicurezza.");
            FixNulls();
            if (NeedsNormalize) { var c0 = Normalized(); if (!c0.NeedsNormalize) return c0.BuildMacCommands(serviceName); }
            var errors = Validate();
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
            var svc = $"\"{serviceName}\"";
            var c = new List<string>();
            if (Dhcp) c.Add($"networksetup -setdhcp {svc}");
            else
            {
                var gw = Gateway.Trim();
                c.Add(gw.Length > 0 ? $"networksetup -setmanual {svc} {Address.Trim()} {Mask.Trim()} {gw}" : $"networksetup -setmanual {svc} {Address.Trim()} {Mask.Trim()}");
            }
            if (DnsDhcp || Dns1.Trim().Length == 0) c.Add($"networksetup -setdnsservers {svc} \"Empty\"");
            else
            {
                var d2 = Dns2.Trim();
                c.Add(d2.Length > 0 ? $"networksetup -setdnsservers {svc} {Dns1.Trim()} {d2}" : $"networksetup -setdnsservers {svc} {Dns1.Trim()}");
            }
            if (Mtu > 0) c.Add($"networksetup -setMTU {svc} {Mtu}");
            return c;
        }

        /// <summary>16.21 · Comandi Linux nativi (nmcli / ip).</summary>
        public List<string> BuildLinuxCommands(string nic)
        {
            if (!IsSafeInterfaceName(nic)) throw new ArgumentException("Nome della scheda non utilizzabile in sicurezza.");
            FixNulls();
            if (NeedsNormalize) { var c0 = Normalized(); if (!c0.NeedsNormalize) return c0.BuildLinuxCommands(nic); }
            var errors = Validate();
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
            var q = $"\"{nic}\"";
            var c = new List<string>();
            if (Dhcp) c.Add($"nmcli connection modify {q} ipv4.method auto");
            else
            {
                int pref = TryParseMask(Mask.Trim(), out var pm) ? pm : 24;
                var gw = Gateway.Trim();
                c.Add(gw.Length > 0 ? $"nmcli connection modify {q} ipv4.method manual ipv4.addresses {Address.Trim()}/{pref} ipv4.gateway {gw}" : $"nmcli connection modify {q} ipv4.method manual ipv4.addresses {Address.Trim()}/{pref}");
            }
            if (DnsDhcp) c.Add($"nmcli connection modify {q} ipv4.ignore-auto-dns no ipv4.dns \"\"");
            else if (Dns1.Trim().Length == 0) c.Add($"nmcli connection modify {q} ipv4.ignore-auto-dns yes ipv4.dns \"\"");
            else
            {
                var dns = Dns2.Trim().Length > 0 ? $"{Dns1.Trim()} {Dns2.Trim()}" : Dns1.Trim();
                c.Add($"nmcli connection modify {q} ipv4.ignore-auto-dns yes ipv4.dns \"{dns}\"");
            }
            if (Mtu > 0) c.Add($"ip link set dev {q} mtu {Mtu}");
            c.Add($"nmcli connection up {q}");
            return c;
        }

        public List<string> BuildPlatformCommands(string nic) =>
            OperatingSystem.IsMacOS() ? BuildMacCommands(nic)
            : OperatingSystem.IsLinux() ? BuildLinuxCommands(nic)
            : BuildNetshCommands(nic);

        public static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";
        public const string PsPrefix = "powershell -NoProfile -NonInteractive -Command ";

        /// <summary>
        /// Comandi documentati da Microsoft che applicano il profilo alla scheda: "netsh interface ipv4" e "netsh interface set interface"
        /// (Microsoft Learn, Netsh), cmdlet dei moduli NetAdapter / DnsClient / NetTCPIP (Set-NetAdapterAdvancedProperty,
        /// Enable-/Disable-NetAdapterBinding, Set-DnsClient, Set-NetIPInterface). L'istanza elevata ricalcola sempre gli stessi comandi
        /// dal profilo validato: non esegue mai testo arbitrario.
        /// </summary>
        public List<string> BuildNetshCommands(string nic)
        {
            if (!IsSafeInterfaceName(nic)) throw new ArgumentException("Nome della scheda non utilizzabile in sicurezza in uno script.");
            FixNulls();
            if (NeedsNormalize) { var c0 = Normalized(); if (!c0.NeedsNormalize) return c0.BuildNetshCommands(nic); }
            var errors = Validate();
            if (errors.Count > 0) throw new InvalidOperationException(string.Join(" ", errors));
            var n = $"name=\"{nic}\"";
            var q = PsQuote(nic);
            var c = new List<string>();
            if (Enabled == true) c.Add($"netsh interface set interface {n} admin=enabled");
            if (VlanId.HasValue) c.Add(PsPrefix + $"\"Set-NetAdapterAdvancedProperty -Name {q} -RegistryKeyword 'VlanID' -RegistryValue '{VlanId.Value}'\"");
            if (Ipv6 == true) c.Add(PsPrefix + $"\"Enable-NetAdapterBinding -Name {q} -ComponentID ms_tcpip6\"");
            if (Ipv6 == false) c.Add(PsPrefix + $"\"Disable-NetAdapterBinding -Name {q} -ComponentID ms_tcpip6\"");
            if (Dhcp) c.Add($"netsh interface ipv4 set address {n} source=dhcp");
            else c.Add($"netsh interface ipv4 set address {n} source=static address={Address.Trim()} mask={Mask.Trim()} gateway={(Gateway.Trim().Length > 0 ? Gateway.Trim() : "none")}");
            if (!Dhcp) foreach (var (aip, ap) in ParsedAliases()) c.Add($"netsh interface ipv4 add address {n} address={Ipv4Subnet.ToIp(aip)} mask={Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(ap))}");
            if (DnsDhcp) c.Add($"netsh interface ipv4 set dnsservers {n} source=dhcp");
            else if (Dns1.Trim().Length == 0) c.Add($"netsh interface ipv4 set dnsservers {n} source=static address=none");
            else
            {
                c.Add($"netsh interface ipv4 set dnsservers {n} source=static address={Dns1.Trim()} register=primary validate=no");
                if (Dns2.Trim().Length > 0) c.Add($"netsh interface ipv4 add dnsservers {n} address={Dns2.Trim()} index=2 validate=no");
            }
            if (DnsSuffix != null) c.Add(PsPrefix + $"\"Set-DnsClient -InterfaceAlias {q} -ConnectionSpecificSuffix {PsQuote(DnsSuffix.Trim())}\"");
            if (Metric > 0) c.Add($"netsh interface ipv4 set interface interface=\"{nic}\" metric={Metric}");
            if (Metric == -1) c.Add(PsPrefix + $"\"Set-NetIPInterface -InterfaceAlias {q} -AddressFamily IPv4 -AutomaticMetric Enabled\"");
            if (Mtu > 0) c.Add($"netsh interface ipv4 set subinterface \"{nic}\" mtu={Mtu} store=persistent");
            if (Enabled == false) c.Add($"netsh interface set interface {n} admin=disabled");
            return c;
        }
    }

    public enum NicIssueLevel { Ok, Info, Warning, Error }

    /// <summary>Configurazione IPv4 di un'altra scheda, per il controllo dei conflitti.</summary>
    public sealed class NicAddress { public string Nic = ""; public uint Ip; public int Prefix; public bool Up = true; }

    public static class NicCheck
    {
        /// <summary>
        /// Validazione "in tempo reale" del modulo: errori di <see cref="NicProfile.Validate"/> più conflitti con le altre schede
        /// (stesso IP già in uso, subnet sovrapposte) e avvisi utili (nessun gateway, maschera insolita).
        /// </summary>
        public static List<(NicIssueLevel level, string text)> Check(NicProfile p, string nic, IEnumerable<NicAddress> others)
        {
            others = (others ?? Array.Empty<NicAddress>()).Where(o => o != null).ToList();
            nic ??= "";
            var r = new List<(NicIssueLevel, string)>();
            foreach (var e in p.Validate().Where(x => !x.StartsWith("Nome del profilo"))) r.Add((NicIssueLevel.Error, e));
            if (r.Count > 0) return r;
            if (!p.Dhcp) p = p.Normalized();
            if (!p.Dhcp && Ipv4Subnet.TryParseIp(p.Address, out var ip) && NicProfile.TryParseMask(p.Mask, out var pre))
            {
                var mine = new List<(uint ip, int prefix)> { (ip, pre) }; mine.AddRange(p.ParsedAliases());
                var subnet = new Ipv4Subnet(ip, pre);
                r.Add((NicIssueLevel.Ok, $"{p.Address}/{pre}: rete {Ipv4Subnet.ToIp(subnet.Network)}, host {Ipv4Subnet.ToIp(subnet.FirstHost)} - {Ipv4Subnet.ToIp(subnet.LastHost)}"));
                if (p.Gateway.Trim().Length > 0) r.Add((NicIssueLevel.Ok, $"Gateway {p.Gateway.Trim()} nella subnet: raggiungibile direttamente."));
                else r.Add((NicIssueLevel.Info, "Nessun gateway: raggiungibile solo la rete locale (ideale per configurare un apparato)."));
                foreach (var o in others.Where(o => o.Nic != nic))
                {
                    foreach (var (mip, mp) in mine)
                    {
                        if (o.Ip == mip) r.Add((NicIssueLevel.Error, $"{Ipv4Subnet.ToIp(mip)} è già assegnato alla scheda \"{o.Nic}\"."));
                        else if (o.Up && Overlap(mip, mp, o.Ip, o.Prefix)) r.Add((NicIssueLevel.Warning, $"La subnet {new Ipv4Subnet(mip, mp)} si sovrappone a {new Ipv4Subnet(o.Ip, o.Prefix)} della scheda \"{o.Nic}\": il traffico potrebbe uscire dalla scheda sbagliata."));
                    }
                }
                if (pre < 8) r.Add((NicIssueLevel.Warning, $"Maschera /{pre} molto ampia."));
            }
            else if (p.Dhcp) r.Add((NicIssueLevel.Ok, "Indirizzo da DHCP."));
            if (p.Enabled == false) r.Add((NicIssueLevel.Warning, "La scheda verrà disabilitata: se è quella in uso si perde la connessione."));
            if (p.VlanId > 0) r.Add((NicIssueLevel.Info, $"VLAN {p.VlanId}: il driver riavvia la scheda; la porta dello switch deve trasportare la VLAN taggata."));
            if (p.Ipv6 == false) r.Add((NicIssueLevel.Info, "IPv6 disattivato sulla scheda (alcune funzioni di Windows lo preferiscono attivo)."));
            return r;
        }

        public static bool Overlap(uint a, int pa, uint b, int pb)
        {
            int p = Math.Min(pa, pb); var m = Ipv4Subnet.PrefixToMask(p);
            return (a & m) == (b & m);
        }
    }

    /// <summary>Preset rapidi per raggiungere gli apparati con IP di fabbrica (nessun gateway, nessun DNS).</summary>
    public static class NicPresets
    {
        public static readonly (string label, string cidr, string note)[] All =
        {
            ("192.168.1.250/24", "192.168.1.250/24", "Generico: router e apparati con 192.168.1.1 / 192.168.1.20 (Ubiquiti)"),
            ("MikroTik 192.168.88.2/24", "192.168.88.2/24", "MikroTik: IP di fabbrica 192.168.88.1"),
            ("Starlink 192.168.100.2/24", "192.168.100.2/24", "Starlink: antenna (dish) 192.168.100.1"),
            ("10.0.0.2/24", "10.0.0.2/24", "Apparati con 10.0.0.1"),
            ("192.168.0.250/24", "192.168.0.250/24", "Apparati con 192.168.0.1 (TP-Link, D-Link...)"),
        };

        public static NicProfile Build(string cidr, string note)
        {
            var p = new NicProfile { Name = "Preset " + cidr, Dhcp = false, Address = cidr, Mask = "", Gateway = "", DnsDhcp = false, Note = note };
            p.NormalizeCidr();
            return p;
        }
    }
}
