// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// Scelta della scheda Ethernet cablata per la prova cavo/link: una sola scheda per tutta la prova (link, ping, iperf3), mai Wi-Fi o VPN.
    /// Con il collegamento diretto (indirizzo 169.254.x.x dell'altro capo) i socket partono dall'indirizzo 169.254 della stessa scheda.
    /// </summary>
    public static class CableNic
    {
        public sealed class NicAddr { public string Nic = "", Description = ""; public IPAddress Ip = IPAddress.None; public int Prefix; public bool Virtual; public bool Ethernet; }

        public sealed class CableNicLock
        {
            public string Nic = "";
            /// <summary>Indirizzo locale di origine per ogni socket (iperf3, ping): 169.254.x della scheda nel collegamento diretto.</summary>
            public IPAddress? Source;
            public bool Direct;
            public string Note = "";
        }

        public static bool IsLinkLocal(IPAddress a) { if (a.AddressFamily != AddressFamily.InterNetwork) return false; var b = a.GetAddressBytes(); return b[0] == 169 && b[1] == 254; }

        internal static bool IsVirtualNic(string name, string description, NetworkInterfaceType type)
        {
            if (type == NetworkInterfaceType.Tunnel || type == NetworkInterfaceType.Ppp) return true;
            var s = ((name ?? "") + " " + (description ?? "")).ToLowerInvariant();
            string[] keys = { "tailscale", "zerotier", "wireguard", "hyper-v", "vethernet", "virtual", "vpn", "openvpn", "tap-", "tun", "wintun", "hamachi", "radmin", "nordlynx", "anyconnect", "vmware", "virtualbox", "wsl", "loopback" };
            return keys.Any(k => s.Contains(k));
        }

        public static List<NicAddr> LocalAddresses(bool includeDownWired = false)
        {
            var l = new List<NicAddr>();
            try
            {
                foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    bool eth = n.NetworkInterfaceType == NetworkInterfaceType.Ethernet || n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet;
                    if (n.OperationalStatus != OperationalStatus.Up && !(includeDownWired && eth)) continue;
                    bool virt = IsVirtualNic(n.Name, n.Description, n.NetworkInterfaceType);
                    bool anyAddr = false;
                    try
                    {
                        foreach (var a in n.GetIPProperties().UnicastAddresses)
                            if (a.Address.AddressFamily == AddressFamily.InterNetwork)
                            {
                                int p = 0; try { p = a.PrefixLength; } catch { }
                                anyAddr = true; l.Add(new NicAddr { Nic = n.Name, Description = n.Description, Ip = a.Address, Prefix = p, Virtual = virt, Ethernet = eth });
                            }
                    }
                    catch { }
                    if (!anyAddr && includeDownWired && n.OperationalStatus != OperationalStatus.Up && !virt) l.Add(new NicAddr { Nic = n.Name, Description = n.Description, Virtual = virt, Ethernet = true });
                }
            }
            catch { }
            return l;
        }

        /// <summary>La scheda scelta dall'utente se cablata; nel collegamento diretto quella con 169.254, altrimenti l'unica Ethernet cablata. Mai Wi-Fi/VPN.</summary>
        public static CableNicLock LockForCable(string host, string selectedNic)
        {
            var r = new CableNicLock();
            var all = LocalAddresses(true);
            IPAddress.TryParse(host, out var h);
            r.Direct = h != null && IsLinkLocal(h);
            var wired = all.Where(x => !x.Virtual && x.Ethernet).ToList();
            string nic = "";
            if (selectedNic.Length > 0 && wired.Any(x => x.Nic == selectedNic)) nic = selectedNic;
            if (nic.Length == 0 && r.Direct)
            {
                var ll = wired.Where(x => IsLinkLocal(x.Ip)).Select(x => x.Nic).Distinct().ToList();
                if (ll.Count == 1) nic = ll[0];
                else { var e = wired.Select(x => x.Nic).Distinct().ToList(); if (e.Count == 1) nic = e[0]; }
            }
            if (nic.Length == 0 && selectedNic.Length > 0) nic = selectedNic;
            r.Nic = nic;
            if (nic.Length > 0)
            {
                var mine = all.Where(x => x.Nic == nic && !x.Ip.Equals(IPAddress.None)).ToList();
                r.Source = mine.FirstOrDefault(x => IsLinkLocal(x.Ip))?.Ip ?? (r.Direct ? null : mine.FirstOrDefault()?.Ip);
            }
            return r;
        }
    }
}
