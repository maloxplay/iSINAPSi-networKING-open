// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace ISinapsiNetworking.Net
{
    /// <summary>Scheda candidata per i test (dati letti dal sistema oppure simulati nei test).</summary>
    public sealed class NicCandidate
    {
        public string Name = "", Description = "", Id = "";
        public int Index = -1;
        public bool Up, Wireless, Virtual;
        /// <summary>true se il sistema instrada verso Internet (1.1.1.1) da questa scheda: rotta predefinita effettiva.</summary>
        public bool BestRoute;
        public long Speed;
        public uint Ip, Mask, Gateway;
        public string IpText => Ip == 0 ? "" : U2S(Ip);
        public string GatewayText => Gateway == 0 ? "" : U2S(Gateway);
        public bool GatewayInSubnet => Gateway != 0 && Mask != 0 && (Gateway & Mask) == (Ip & Mask);
        public string Kind => Virtual ? "virtuale/VPN" : Wireless ? "Wi-Fi (802.11)" : "Ethernet";
        public string Label => $"{Name} · {Description} · {Kind}" + (Ip != 0 ? " · " + IpText : "") + (Gateway != 0 ? " · gateway " + GatewayText : " · senza gateway") + (BestRoute ? " · rotta predefinita" : "") + (Up ? "" : " · scollegata");
        public override string ToString() => Label;
        internal static string U2S(uint u) => $"{u >> 24}.{(u >> 16) & 255}.{(u >> 8) & 255}.{u & 255}";
    }

    /// <summary>
    /// alpha14: scelta della scheda di rete comune (Qualità rete, test cavo, speed test, mappa). Automatica = la scheda della rotta
    /// predefinita effettiva (GetBestInterfaceEx verso 1.1.1.1 su Windows, tabella di routing su Linux), escluse le schede virtuali,
    /// VPN e overlay (ZeroTier, Tailscale/Wintun, WireGuard, OpenVPN TAP, Hyper-V vEthernet, VirtualBox, VMware, Npcap loopback,
    /// Bluetooth PAN…), salvo scelta manuale. Con gateway fuori dalla sottorete o scheda virtuale la scelta è segnalata «sospetta».
    /// </summary>
    public static class NicSelect
    {
        public static readonly string[] VirtualWords = { "virtual", "vpn", "tap-windows", "tap adapter", "hyper-v", "vethernet", "vmware", "virtualbox", "vbox", "wireguard", "wintun", "tailscale", "zerotier", "openvpn", "fortinet", "forticlient", "cisco anyconnect", "globalprotect", "pangp", "npcap", "loopback", "bluetooth", "wi-fi direct", "teredo", "isatap", "6to4", "docker", "wsl" };

        public static bool IsVirtualText(string name, string description, bool windowsOrMac = true)
        {
            var d = ((description ?? "") + " " + (name ?? "")).ToLowerInvariant();
            if (windowsOrMac && VirtualWords.Any(w => d.Contains(w))) return true;
            var n = name ?? "";
            return n.StartsWith("docker") || n.StartsWith("br-") || n.StartsWith("virbr") || n.StartsWith("tun") || n.StartsWith("tap") || n.StartsWith("wg") || n.StartsWith("tailscale") || n.StartsWith("zt") || n.StartsWith("utun");
        }

        /// <summary>alpha14: schede escluse dai test (nome o GUID, dalla configurazione dati; Windows non viene toccato).</summary>
        public static Func<ICollection<string>> Excluded = () => Array.Empty<string>();
        public static bool IsExcluded(NicCandidate c) { var x = Excluded(); return x.Contains(c.Name) || (c.Id.Length > 0 && x.Contains(c.Id)); }
        /// <summary>Log diagnostico della scelta (FileLog nel programma).</summary>
        public static Action<string>? Log;

        /// <summary>Scelta: manuale se indicata ed esistente; altrimenti rotta predefinita fra le schede reali con gateway valido.
        /// alpha14: in automatico MAI schede virtuali/VPN né escluse (prima, se la Wi-Fi non era ancora pronta, poteva essere scelta
        /// la ZeroTier): se nessuna scheda reale è pronta restituisce null e il motivo.</summary>
        public static NicCandidate? Pick(IReadOnlyList<NicCandidate> all, string manual = "") => Pick(all, manual, out _);
        public static NicCandidate? Pick(IReadOnlyList<NicCandidate> all, string manual, out string reason)
        {
            reason = "";
            if (manual.Length > 0)
            {
                var m = all.FirstOrDefault(c => c.Name == manual || c.Id == manual || c.Description == manual);
                if (m != null) { reason = "scelta manuale"; Log?.Invoke($"Scheda: scelta manuale «{m.Name}» ({m.Kind}, {m.IpText}, gateway {m.GatewayText}, {(m.Up ? "collegata" : "scollegata")})"); return m; }
                reason = $"la scheda scelta «{manual}» non è più presente o è disattivata; uso la scelta automatica";
                Log?.Invoke("Scheda: " + reason);
            }
            var real = all.Where(c => c.Up && c.Gateway != 0 && c.Ip != 0 && !c.Virtual && !IsExcluded(c)).ToList();
            var pick = real.OrderByDescending(c => c.BestRoute).ThenByDescending(c => c.GatewayInSubnet).ThenBy(c => c.Wireless ? 1 : 0).FirstOrDefault();
            if (pick != null)
            {
                reason = (reason.Length > 0 ? reason + " · " : "") + (pick.BestRoute ? "rotta predefinita" : "prima scheda reale con gateway");
                Log?.Invoke($"Scheda: automatica «{pick.Name}» ({pick.Kind}, {pick.IpText}, gateway {pick.GatewayText}, {reason}) fra {all.Count} schede: " + string.Join("; ", all.Select(c => $"{c.Name}[{c.Kind}{(c.Up ? "" : ",giù")}{(c.Gateway == 0 ? ",senza gw" : "")}{(c.BestRoute ? ",rotta" : "")}{(IsExcluded(c) ? ",esclusa" : "")}]")));
                return pick;
            }
            reason = NoNicReason(all);
            Log?.Invoke("Scheda: nessuna scelta automatica — " + reason);
            return null;
        }

        /// <summary>Motivo chiaro quando nessuna scheda reale è pronta (mai test che non parte in silenzio).</summary>
        public static string NoNicReason(IReadOnlyList<NicCandidate> all)
        {
            if (all.Count == 0) return "nessuna scheda di rete rilevata dal sistema.";
            var real = all.Where(c => !c.Virtual && !IsExcluded(c)).ToList();
            if (real.Count == 0) return "ci sono solo schede virtuali/VPN o escluse dai test (" + string.Join(", ", all.Select(c => c.Name)) + "): collegare il cavo o la Wi-Fi, oppure sceglierne una a mano.";
            if (real.All(c => !c.Up)) return "nessuna scheda reale è collegata (" + string.Join(", ", real.Select(c => c.Name + (c.Wireless ? " Wi-Fi" : ""))) + "): collegare il cavo o connettersi alla Wi-Fi e riprovare.";
            var up = real.Where(c => c.Up).ToList();
            if (up.All(c => c.Ip == 0)) return "la scheda collegata (" + string.Join(", ", up.Select(c => c.Name)) + ") non ha ancora un indirizzo IP (DHCP in corso?): attendere qualche secondo e riprovare.";
            return "la scheda collegata (" + string.Join(", ", up.Select(c => c.Name + " " + c.IpText)) + ") non ha un gateway predefinito: controllare la rete o sceglierla a mano.";
        }

        /// <summary>
        /// 16.16 · Ordine comune degli elenchi di schede: 0 = attiva reale con gateway e rotta predefinita (quella in uso), 1 = attiva reale
        /// con gateway, 2 = altra attiva reale, 3 = VPN/virtuale attiva (Tailscale, ZeroTier, Hyper-V…), 4 = scollegata o disattivata.
        /// </summary>
        public static int Rank(NicCandidate c)
        {
            if (!c.Up) return 4;
            if (c.Virtual) return 3;
            if (c.Gateway != 0 && c.Ip != 0) return c.BestRoute ? 0 : 1;
            return 2;
        }
        /// <summary>16.16 · Schede attive e connesse SEMPRE in cima: Rank, poi cablata prima della Wi-Fi, poi nome.</summary>
        public static List<NicCandidate> Order(IEnumerable<NicCandidate> all) =>
            all.OrderBy(Rank).ThenBy(c => c.Wireless ? 1 : 0).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Etichetta completa per i selettori: nome, tipo, IP, gateway, stato, velocità, marcatori.</summary>
        public static string Describe(NicCandidate c, bool recommended = false) =>
            $"{(recommended ? "★ " : "")}{c.Name} · {c.Kind}" + (c.Ip != 0 ? " · " + c.IpText : " · senza IP") + (c.Gateway != 0 ? " · gw " + c.GatewayText : "") +
            (c.Up ? " · collegata" : " · scollegata") + (c.Speed > 0 ? " · " + (c.Speed >= 1_000_000_000 ? (c.Speed / 1e9).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " Gbit/s" : (c.Speed / 1_000_000) + " Mbit/s") : "") +
            (c.Virtual ? " · VIRTUALE/VPN" : "") + (IsExcluded(c) ? " · esclusa dai test" : "") + (recommended ? " · consigliata" : "");

        /// <summary>Motivi per cui la scheda o il suo gateway sono sospetti (vuoto = coerente).</summary>
        public static List<string> Suspects(NicCandidate c)
        {
            var l = new List<string>();
            if (c.Virtual) l.Add($"la scheda «{c.Name}» è virtuale, VPN o overlay ({c.Description})");
            if (c.Gateway == 0) l.Add("la scheda non ha gateway");
            else if (!c.GatewayInSubnet) l.Add($"il gateway {c.GatewayText} non è nella sottorete della scheda ({c.IpText})");
            if (c.Gateway != 0 && (c.Gateway & 0xFF) == 0xFF) l.Add($"il gateway {c.GatewayText} sembra un indirizzo di broadcast");
            if (!c.BestRoute && c.Gateway != 0) l.Add("non è la scheda della rotta predefinita verso Internet");
            return l;
        }

        // -------------------------------------------------------------- lettura dal sistema
        public static List<NicCandidate> Read()
        {
            var l = new List<NicCandidate>();
            int best = BestIndex();
            string bestLinux = OperatingSystem.IsLinux() ? LinuxDefaultIface() : "";
            NetworkInterface[] all; try { all = NetworkInterface.GetAllNetworkInterfaces(); } catch { return l; }
            foreach (var n in all)
            {
                try
                {
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var p = n.GetIPProperties();
                    var c = new NicCandidate { Name = n.Name, Description = n.Description, Id = n.Id, Up = n.OperationalStatus == OperationalStatus.Up };
                    try { c.Speed = n.Speed > 0 && n.Speed < 400_000_000_000 ? n.Speed : 0; } catch { }
                    try { c.Index = p.GetIPv4Properties()?.Index ?? -1; } catch { }
                    var a = p.UnicastAddresses.FirstOrDefault(x => x.Address.AddressFamily == AddressFamily.InterNetwork);
                    if (a != null) { c.Ip = S2U(a.Address); try { c.Mask = S2U(a.IPv4Mask); } catch { } if (c.Mask == 0 && a.PrefixLength > 0) c.Mask = a.PrefixLength >= 32 ? 0xFFFFFFFF : ~(0xFFFFFFFFu >> a.PrefixLength); }
                    var g = p.GatewayAddresses.Select(x => x.Address).FirstOrDefault(x => x != null && x.AddressFamily == AddressFamily.InterNetwork && !x.Equals(IPAddress.Any));
                    if (g != null) c.Gateway = S2U(g);
                    c.Wireless = n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || (OperatingSystem.IsLinux() && (Directory.Exists($"/sys/class/net/{n.Name}/wireless") || Directory.Exists($"/sys/class/net/{n.Name}/phy80211")));
                    c.Virtual = n.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp || IsVirtualText(n.Name, n.Description, !OperatingSystem.IsLinux());
                    c.BestRoute = best >= 0 ? c.Index == best : bestLinux.Length > 0 && n.Name == bestLinux;
                    l.Add(c);
                }
                catch { }
            }
            return Order(l); // 16.16: attive e connesse per prime
        }

        public static uint S2U(IPAddress a) { var b = a.GetAddressBytes(); return b.Length == 4 ? (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]) : 0; }

        [StructLayout(LayoutKind.Sequential)] private struct SockAddrIn { public short Family; public ushort Port; public uint Addr; public long Zero; }
        [DllImport("iphlpapi.dll")] private static extern int GetBestInterfaceEx(ref SockAddrIn dest, out uint index);

        /// <summary>Indice della scheda usata dal sistema per raggiungere 1.1.1.1 (Windows), -1 se non disponibile.</summary>
        public static int BestIndex()
        {
            if (!OperatingSystem.IsWindows()) return -1;
            try { var s = new SockAddrIn { Family = 2, Addr = BitConverter.ToUInt32(new byte[] { 1, 1, 1, 1 }, 0) }; return GetBestInterfaceEx(ref s, out var i) == 0 ? (int)i : -1; }
            catch { return -1; }
        }

        /// <summary>Linux: scheda della rotta predefinita con metrica più bassa (/proc/net/route).</summary>
        public static string LinuxDefaultIface()
        {
            try { return ParseProcRoute(File.ReadAllText("/proc/net/route")); } catch { return ""; }
        }
        public static string ParseProcRoute(string text)
        {
            string best = ""; int bm = int.MaxValue;
            foreach (var line in text.Split('\n').Skip(1))
            {
                var f = line.Split(new[] { '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 8 || f[1] != "00000000" || f[7] != "00000000") continue;
                if (int.TryParse(f[6], out var m) && m < bm) { bm = m; best = f[0]; }
            }
            return best;
        }
    
        public static bool IsMacSystemInterface(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var n = name.Trim().ToLowerInvariant();
            return n.StartsWith("awdl") || n.StartsWith("llw") || n.StartsWith("anpi") || n.StartsWith("utun")
                || n.StartsWith("ap") || n.StartsWith("bridge") || n.StartsWith("gif") || n.StartsWith("stf")
                || n.StartsWith("xhc") || n.StartsWith("lo") || n.StartsWith("pflog") || n.StartsWith("pfr")
                || n.StartsWith("iptap") || n.StartsWith("pktap") || n.StartsWith("feth") || n.StartsWith("vmenet");
        }
        public static int InterfacePriority(string name, string description) =>
            IsMacSystemInterface(name) ? 3 : IsVirtualText(name, description) ? 2 : 0;
}
}
