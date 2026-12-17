// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net.Cctv
{
    public enum NetKind { Ethernet, WiFi, Vpn, Virtual }

    /// <summary>Una rete IPv4 locale da proporre per la ricerca delle telecamere (16.15).</summary>
    public sealed class LocalNet
    {
        public string Adapter = "", Description = "", Ip = "", Network = "", Gateway = "";
        public int Prefix = 24;
        public NetKind Kind;
        public bool Up = true, HasGateway;
        /// <summary>Scheda della rotta predefinita: quella che il PC sta usando davvero.</summary>
        public bool Connected;
        public string Cidr => Network + "/" + Prefix;
        public string KindText => Kind switch { NetKind.Ethernet => "Ethernet", NetKind.WiFi => "Wi-Fi", NetKind.Vpn => "VPN", _ => "virtuale" };
        public bool Physical => Kind == NetKind.Ethernet || Kind == NetKind.WiFi;
        /// <summary>Indirizzi controllati dalla ricerca (tutti quelli della rete, rete e broadcast compresi, come fa la scansione).</summary>
        public long Hosts => Prefix >= 31 ? 1L << (32 - Prefix) : (1L << (32 - Prefix)) - 2;
        /// <summary>Etichetta della scelta: scheda, tipo, rete, IP, gateway, indirizzi.</summary>
        public string Label => $"{Adapter} · {KindText} · {Cidr} · IP {Ip} · gateway {(Gateway.Length > 0 ? Gateway : "nessuno")} · {Hosts} indirizzi" + (Large ? " · rete grande" : "");
        public bool Large => Prefix < 22;
    }

    public static class LocalNets
    {
        static readonly string[] VpnWords = { "tailscale", "wireguard", "openvpn", "tap-windows", "tap adapter", "tap-win", "wintun", "zerotier", "vpn", "anyconnect", "globalprotect", "pangp", "forticlient", "fortinet", "ppp" };
        static readonly string[] VirtualWords = { "hyper-v", "vethernet", "virtualbox", "vbox", "vmware", "wsl", "docker", "virtual", "virbr", "npcap", "teredo", "isatap", "6to4", "bluetooth" };

        /// <summary>Tipo della scheda: VPN e virtuali riconosciute da tipo, parole nella descrizione/nome e rete 100.64.0.0/10.</summary>
        public static NetKind Classify(NetworkInterfaceType type, string name, string description, string ip)
        {
            var t = ((name ?? "") + " " + (description ?? "")).ToLowerInvariant();
            if (type == NetworkInterfaceType.Ppp) return NetKind.Vpn;
            if (VpnWords.Any(w => t.Contains(w))) return NetKind.Vpn;
            if (VirtualWords.Any(w => t.Contains(w)) || StartsAny(name ?? "", "docker", "br-", "virbr", "veth")) return NetKind.Virtual;
            if (type == NetworkInterfaceType.Tunnel || StartsAny(name ?? "", "tun", "tap", "wg", "zt", "utun")) return NetKind.Vpn;
            if (IsCgnat(ip)) return NetKind.Vpn;
            if (type == NetworkInterfaceType.Wireless80211) return NetKind.WiFi;
            return NetKind.Ethernet;
        }

        static bool StartsAny(string s, params string[] p) => p.Any(x => s.StartsWith(x, StringComparison.OrdinalIgnoreCase));

        public static bool IsCgnat(string ip) => Ipv4Subnet.TryParseIp(ip ?? "", out var v) && (v & 0xFFC00000u) == 0x64400000u;

        /// <summary>16.16: prima la rete fisica CONNESSA (rotta predefinita in uso). Poi: Ethernet fisica con gateway, poi Wi-Fi con gateway, poi Ethernet/Wi-Fi senza gateway; mai VPN o virtuali. -1 = nessuna adatta (inserimento a mano).</summary>
        public static int DefaultIndex(IReadOnlyList<LocalNet> nets)
        {
            int Find(Func<LocalNet, bool> f) { for (int i = 0; i < nets.Count; i++) if (f(nets[i])) return i; return -1; }
            var i = Find(n => n.Connected && n.Physical); if (i >= 0) return i;
            i = Find(n => n.Kind == NetKind.Ethernet && n.HasGateway); if (i >= 0) return i;
            i = Find(n => n.Kind == NetKind.WiFi && n.HasGateway); if (i >= 0) return i;
            i = Find(n => n.Kind == NetKind.Ethernet); if (i >= 0) return i;
            return Find(n => n.Kind == NetKind.WiFi);
        }

        /// <summary>16.16 · Ordine di presentazione: la rete connessa in uso, poi fisiche attive con gateway, fisiche senza gateway, VPN, virtuali, non attive.</summary>
        public static int Rank(LocalNet n) => !n.Up ? 5 : n.Connected && n.Physical ? 0 : n.Physical ? (n.HasGateway ? 1 : 2) : n.Kind == NetKind.Vpn ? 3 : 4;
        public static List<LocalNet> Order(IEnumerable<LocalNet> nets) =>
            nets.OrderBy(Rank).ThenBy(n => n.Kind == NetKind.Ethernet ? 0 : 1).ThenBy(n => CctvEngine.IpKey(n.Network)).ToList();

        /// <summary>Segna come connessa la rete della scheda con la rotta predefinita (se ha un gateway).</summary>
        public static void MarkConnected(List<LocalNet> nets, string bestAdapter)
        {
            foreach (var n in nets) n.Connected = false;
            if (string.IsNullOrEmpty(bestAdapter)) return;
            // 16.16: solo una scheda fisica (Ethernet/Wi-Fi) può essere «connessa»: mai Tailscale, ZeroTier o altre VPN
            var c = nets.FirstOrDefault(n => n.Adapter == bestAdapter && n.HasGateway && n.Physical);
            if (c != null) c.Connected = true;
        }

        /// <summary>Reti delle schede attive, non di loopback, con IPv4 (esclusi 169.254.x.x).</summary>
        public static List<LocalNet> Read()
        {
            var list = new List<LocalNet>();
            NetworkInterface[] all; try { all = NetworkInterface.GetAllNetworkInterfaces(); } catch { return list; }
            foreach (var n in all)
            {
                try
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var p = n.GetIPProperties();
                    var gw = p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a != null && a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(System.Net.IPAddress.Any));
                    foreach (var a in p.UnicastAddresses)
                    {
                        if (a.Address.AddressFamily != AddressFamily.InterNetwork || a.Address.ToString().StartsWith("169.254.")) continue;
                        int prefix = 0; try { prefix = a.PrefixLength; } catch { }
                        if (prefix <= 0 || prefix > 32) prefix = MaskPrefix(a);
                        if (prefix <= 0) continue;
                        var ip = a.Address.ToString();
                        var sub = new Ipv4Subnet(Ipv4Subnet.FromIPAddress(a.Address), prefix);
                        var ln = new LocalNet { Adapter = n.Name, Description = n.Description ?? "", Ip = ip, Prefix = prefix, Network = Ipv4Subnet.ToIp(sub.Network), Gateway = gw?.ToString() ?? "" };
                        ln.HasGateway = ln.Gateway.Length > 0;
                        ln.Kind = Classify(n.NetworkInterfaceType, n.Name, n.Description ?? "", ip);
                        if (!list.Any(x => x.Adapter == ln.Adapter && x.Cidr == ln.Cidr)) list.Add(ln);
                    }
                }
                catch { }
            }
            try
            {
                var nics = NicSelect.Read();
                var best = nics.FirstOrDefault(c => c.BestRoute && c.Up && !c.Virtual) ?? NicSelect.Pick(nics); // 16.16: se la rotta passa da una VPN, la fisica scelta in automatico
                if (best != null) MarkConnected(list, best.Name);
            }
            catch { }
            return Order(list); // 16.16: ordinata DOPO aver segnato la connessa, che va in cima
        }

        static int MaskPrefix(UnicastIPAddressInformation a)
        {
            try { var m = a.IPv4Mask; if (m == null) return 0; return Ipv4Subnet.TryMaskToPrefix(Ipv4Subnet.FromIPAddress(m), out var p) ? p : 0; } catch { return 0; }
        }

        /// <summary>Avviso per reti grandi: oltre /22 (più di 1022 indirizzi) la ricerca è lunga.</summary>
        public static string? LargeWarning(string spec)
        {
            var parts = (spec ?? "").Split(new[] { ',', ';', ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var s in parts)
            {
                var i = s.IndexOf('/');
                if (i > 0 && int.TryParse(s.Substring(i + 1), out var p) && p < 22 && p >= 0)
                    return $"La rete {s} è grande (più di 1022 indirizzi): la ricerca può durare a lungo. Meglio restringerla, per esempio a un /24 come 192.168.1.0/24 o a un intervallo come 192.168.1.10-60.";
            }
            return null;
        }
    }
}
