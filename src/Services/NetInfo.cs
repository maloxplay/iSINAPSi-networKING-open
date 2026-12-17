// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking
{
    internal sealed class NicInfo
    {
        public NetworkInterface Nic = null!;
        public string Name => Nic.Name;
        public override string ToString() => $"{Nic.Name}  ({Nic.Description})  {(Nic.OperationalStatus == OperationalStatus.Up ? "connessa" : Nic.OperationalStatus.ToString())}";
    }

    /// <summary>Lettura delle schede con System.Net.NetworkInformation (multipiattaforma).</summary>
    internal static class NetInfo
    {
        /// <summary>Elenco delle schede senza eccezioni (alcuni driver virtuali/VPN fanno fallire la lettura): vuoto in caso di errore.</summary>
        public static NetworkInterface[] All()
        {
            try { return NetworkInterface.GetAllNetworkInterfaces() ?? System.Array.Empty<NetworkInterface>(); }
            catch (System.Exception ex) { Diag.Write("GetAllNetworkInterfaces", ex); return System.Array.Empty<NetworkInterface>(); }
        }

        public static IPInterfaceProperties? Props(NetworkInterface n) { try { return n.GetIPProperties(); } catch { return null; } }

        public static UnicastIPAddressInformation[] Unicast(NetworkInterface n)
        {
            try { return Props(n)?.UnicastAddresses?.Where(a => a?.Address != null).ToArray() ?? System.Array.Empty<UnicastIPAddressInformation>(); }
            catch { return System.Array.Empty<UnicastIPAddressInformation>(); }
        }

        private static bool IsUp(NetworkInterface n) { try { return n.OperationalStatus == OperationalStatus.Up; } catch { return false; } }
        private static bool IsLoop(NetworkInterface n) { try { return n.NetworkInterfaceType == NetworkInterfaceType.Loopback; } catch { return true; } }
        private static int Prefix(UnicastIPAddressInformation a) { try { return a.PrefixLength; } catch { return 0; } }

        /// <summary>16.16 · 0 = attiva reale con gateway, 1 = attiva reale, 2 = VPN/virtuale attiva, 3 = scollegata.</summary>
        public static int ListRank(NetworkInterface n)
        {
            if (!IsUp(n)) return 3;
            bool virt; try { virt = n.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp || ISinapsiNetworking.Net.NicSelect.IsVirtualText(n.Name, n.Description, !System.OperatingSystem.IsLinux()); } catch { virt = false; }
            if (virt) return 2;
            return OwnGateway(n) != null ? 0 : 1;
        }

        public static List<NicInfo> List()
        {
            var r = new List<NicInfo>();
            foreach (var n in All())
            {
                try { if (n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel && !string.IsNullOrEmpty(n.Name)) r.Add(new NicInfo { Nic = n }); }
                catch (System.Exception ex) { Diag.Write("NetInfo.List", ex); }
            }
            return r.OrderBy(x => ListRank(x.Nic)).ThenBy(x => x.Name).ToList(); // 16.16: attive e connesse per prime
        }

        public static string Describe(NetworkInterface n)
        {
            try { return DescribeCore(n); }
            catch (System.Exception ex) { Diag.Write("NetInfo.Describe " + SafeName(n), ex); return $"Nome            {SafeName(n)}\n(dettagli non leggibili: {ex.Message})"; }
        }

        private static string SafeName(NetworkInterface n) { try { return n.Name ?? "?"; } catch { return "?"; } }

        private static string DescribeCore(NetworkInterface n)
        {
            var sb = new StringBuilder();
            var p = n.GetIPProperties();
            IPv4InterfaceProperties? v4 = null; try { v4 = p.GetIPv4Properties(); } catch { }
            var macBytes = n.GetPhysicalAddress().GetAddressBytes();
            sb.AppendLine($"Nome            {n.Name}");
            sb.AppendLine($"Descrizione     {n.Description}");
            sb.AppendLine($"Tipo / stato    {n.NetworkInterfaceType} / {n.OperationalStatus}{(n.Speed > 0 ? $" / {FormatSpeed(n.Speed)}" : "")}");
            if (macBytes.Length == 6) sb.AppendLine($"MAC             {WakeOnLan.FormatMac(macBytes)}");
            if (v4 != null) { try { sb.AppendLine($"DHCP IPv4       {(v4.IsDhcpEnabled ? "sì" : "no (statico)")}   MTU {v4.Mtu}   indice {v4.Index}"); } catch { } }
            foreach (var a in p.UnicastAddresses)
            {
                if (a.Address.AddressFamily == AddressFamily.InterNetwork) { System.Net.IPAddress? mk = null; try { mk = a.IPv4Mask; } catch { } var pt = Ipv4Subnet.PrefixText(a.Address, a.PrefixLength, mk); sb.AppendLine($"IPv4            {a.Address}/{pt.text}  ({(mk != null ? mk.ToString() : Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(a.PrefixLength)))})" + (pt.note.Length > 0 ? "  ⚠ " + pt.note : "")); }
                else if (a.Address.AddressFamily == AddressFamily.InterNetworkV6) sb.AppendLine($"IPv6            {a.Address}/{a.PrefixLength}");
            }
            foreach (var g in p.GatewayAddresses) sb.AppendLine($"Gateway         {g.Address}");
            foreach (var d in p.DnsAddresses) sb.AppendLine($"DNS             {d}");
            try { if (p.DhcpServerAddresses.Count > 0) sb.AppendLine($"Server DHCP     {string.Join(", ", p.DhcpServerAddresses)}"); } catch { }
            if (!string.IsNullOrEmpty(p.DnsSuffix)) sb.AppendLine($"Suffisso DNS    {p.DnsSuffix}");
            return sb.ToString();
        }

        private static string FormatSpeed(long bps) => bps >= 1_000_000_000 ? $"{bps / 1_000_000_000.0:0.#} Gbit/s" : $"{bps / 1_000_000.0:0} Mbit/s";

        /// <summary>Istantanea della configurazione IPv4 attuale come profilo (per "Ripristina precedente" e per l'IP temporaneo).</summary>
        public static NicProfile Snapshot(NetworkInterface n, string name)
        {
            try { return SnapshotCore(n, name); }
            catch (System.Exception ex) { Diag.Write("NetInfo.Snapshot " + SafeName(n), ex); return new NicProfile { Name = name, Dhcp = true, DnsDhcp = true, Note = "Istantanea non leggibile: si torna a DHCP" }; }
        }

        private static NicProfile SnapshotCore(NetworkInterface n, string name)
        {
            var p = n.GetIPProperties();
            bool dhcp = true; try { dhcp = p.GetIPv4Properties().IsDhcpEnabled; } catch { }
            var addr = p.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork);
            var gw = OwnGateway(n);
            var dns = p.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
            var prof = new NicProfile { Name = name, Dhcp = dhcp, Note = "Istantanea automatica prima del cambio" };
            if (!dhcp && addr != null)
            {
                prof.Address = addr.Address.ToString();
                prof.Mask = Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(addr.PrefixLength));
                prof.Gateway = gw?.ToString() ?? "";
                prof.Aliases = p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && a != addr && !a.Address.ToString().StartsWith("169.254."))
                    .Select(a => a.Address + "/" + a.PrefixLength).ToList();
            }
            try { var mtu = p.GetIPv4Properties().Mtu; if (mtu >= 576 && mtu <= 9216) prof.Mtu = mtu; } catch { }
            try { prof.DnsSuffix = p.DnsSuffix ?? ""; } catch { }
            // Con DHCP non c'è un modo documentato e portabile per sapere se i DNS sono statici: si tornano a DHCP.
            prof.DnsDhcp = dhcp;
            if (!dhcp) { prof.Dns1 = dns.ElementAtOrDefault(0) ?? ""; prof.Dns2 = dns.ElementAtOrDefault(1) ?? ""; }
            return prof;
        }

        /// <summary>Indirizzi IPv4 locali (schede connesse) con la loro subnet: servono per mDNS/SSDP sull'interfaccia giusta.</summary>
        public static List<(string nic, System.Net.IPAddress address, Ipv4Subnet subnet)> LocalAddresses()
        {
            var r = new List<(string, System.Net.IPAddress, Ipv4Subnet)>();
            foreach (var n in All())
            {
                if (!IsUp(n) || IsLoop(n)) continue;
                foreach (var a in Unicast(n))
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && Prefix(a) > 0 && !a.Address.ToString().StartsWith("169.254."))
                        r.Add((n.Name, a.Address, new Ipv4Subnet(Ipv4Subnet.FromIPAddress(a.Address), Prefix(a))));
            }
            return r;
        }

        /// <summary>Indirizzi IPv4 di tutte le schede (anche non connesse) per il controllo dei conflitti.</summary>
        public static List<NicAddress> AllAddresses()
        {
            var r = new List<NicAddress>();
            foreach (var n in All())
            {
                if (IsLoop(n)) continue;
                try
                {
                    foreach (var a in Unicast(n))
                        if (a.Address.AddressFamily == AddressFamily.InterNetwork && a.PrefixLength > 0 && !a.Address.ToString().StartsWith("169.254."))
                            r.Add(new NicAddress { Nic = n.Name, Ip = Ipv4Subnet.FromIPAddress(a.Address), Prefix = a.PrefixLength, Up = n.OperationalStatus == OperationalStatus.Up });
                }
                catch { }
            }
            return r;
        }

        public static string Speed(long bps) => bps <= 0 ? "" : FormatSpeed(bps);

        public static List<(string nic, Ipv4Subnet subnet)> LocalSubnets()
        {
            var r = new List<(string, Ipv4Subnet)>();
            foreach (var n in All())
            {
                if (!IsUp(n) || IsLoop(n)) continue;
                foreach (var a in Unicast(n))
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && Prefix(a) > 0 && !a.Address.ToString().StartsWith("169.254."))
                        r.Add((n.Name, new Ipv4Subnet(Ipv4Subnet.FromIPAddress(a.Address), Prefix(a))));
            }
            return r;
        }

        /// <summary>Tutti gli IPv4 della scheda, compresi gli APIPA 169.254.x.x (per lo stato "Nessun IP / APIPA").</summary>
        public static List<uint> Ipv4Of(NetworkInterface n)
        {
            try { return Unicast(n).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => Ipv4Subnet.FromIPAddress(a.Address)).ToList(); }
            catch { return new List<uint>(); }
        }

        /// <summary>Gateway IPv4 della scheda (non 0.0.0.0) raggiungibile direttamente: dentro una sottorete della scheda stessa. Gateway fuori
        /// sottorete (next-hop di rotte gestite, p. es. ZeroTier) e IPv6 non contano come gateway predefinito della scheda. null se non c'è.</summary>
        public static System.Net.IPAddress? OwnGateway(NetworkInterface n)
        {
            try
            {
                var pr = Props(n); if (pr == null) return null;
                var addrs = Unicast(n).Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Select(a => (Ipv4Subnet.FromIPAddress(a.Address), Prefix(a))).ToList();
                foreach (var g in pr.GatewayAddresses)
                {
                    if (g?.Address == null || g.Address.AddressFamily != AddressFamily.InterNetwork || g.Address.Equals(System.Net.IPAddress.Any)) continue;
                    if (NicState.GatewayInSubnets(Ipv4Subnet.FromIPAddress(g.Address), addrs)) return g.Address;
                }
            }
            catch { }
            return null;
        }
        public static bool HasDefaultGateway(NetworkInterface n)
        {
            try { return n.OperationalStatus == OperationalStatus.Up && OwnGateway(n) != null; }
            catch { return false; }
        }

        /// <summary>Connessioni TCP IPv4 stabilite (IPGlobalProperties.GetActiveTcpConnections, nessun privilegio): locale, porta locale, remoto.</summary>
        public static List<(uint local, int localPort, uint remote)> EstablishedTcp()
        {
            var r = new List<(uint, int, uint)>();
            try
            {
                foreach (var c in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
                {
                    if (c.State != TcpState.Established) continue;
                    var l = c.LocalEndPoint.Address; var rm = c.RemoteEndPoint.Address;
                    if (l.IsIPv4MappedToIPv6) l = l.MapToIPv4(); if (rm.IsIPv4MappedToIPv6) rm = rm.MapToIPv4();
                    if (l.AddressFamily != AddressFamily.InterNetwork || rm.AddressFamily != AddressFamily.InterNetwork) continue;
                    r.Add((Ipv4Subnet.FromIPAddress(l), c.LocalEndPoint.Port, Ipv4Subnet.FromIPAddress(rm)));
                }
            }
            catch { }
            return r;
        }

        /// <summary>Impronta leggera dello stato delle schede (nome, stato operativo, IPv4) per il controllo periodico.</summary>
        public static string Signature()
        {
            var sb = new StringBuilder();
            try
            {
                foreach (var n in All().OrderBy(x => SafeName(x)))
                    sb.Append(n.Name).Append('|').Append(n.OperationalStatus).Append('|').Append(string.Join(",", Ipv4Of(n))).Append(';');
            }
            catch { }
            return sb.ToString();
        }
    }
}
