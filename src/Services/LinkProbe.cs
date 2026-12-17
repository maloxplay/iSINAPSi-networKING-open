// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using ISinapsiNetworking.Net;

namespace ISinapsiNetworking
{
    /// <summary>
    /// Stato della scheda locale per «Collaudo cavi/link», senza privilegi e senza modificare nulla.
    /// Windows: System.Net.NetworkInformation (GetIfEntry2/MIB_IF_ROW2: InErrors, OutErrors, InDiscards, OutDiscards, velocità) e
    /// MSFT_NetAdapter (WMI, FullDuplex). macOS: contatori di sistema (if_data) e «ifconfig &lt;scheda&gt;» per velocità e duplex della
    /// voce media. Linux: sysfs (speed, duplex, carrier, statistics/rx_crc_errors).
    /// </summary>
    internal static class LinkProbe
    {
        private static readonly Dictionary<string, (DateTime at, string duplex, long speed, string driver)> _wmiCache = new();
        private static HashSet<string>? _macWifi;

        public static List<NetworkInterface> Wired()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces().Where(n =>
                {
                    try { return n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel && !IsWireless(n); } catch { return false; }
                }).ToList();
            }
            catch { return new List<NetworkInterface>(); }
        }

        private static string[] VirtualWords => Net.NicSelect.VirtualWords;

        /// <summary>Scheda virtuale, VPN, tunnel o Bluetooth: il cavo in prova non è nel percorso. Le veth del banco di prova Linux non
        /// sono considerate virtuali qui (il banco le usa apposta).</summary>
        public static bool IsVirtual(NetworkInterface n)
        {
            try
            {
                var t = n.NetworkInterfaceType;
                if (t is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp or NetworkInterfaceType.Loopback) return true;
                var d = ((n.Description ?? "") + " " + (n.Name ?? "")).ToLowerInvariant();
                if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
                    return VirtualWords.Any(w => d.Contains(w)) || (OperatingSystem.IsMacOS() && (n.Name.StartsWith("utun") || n.Name.StartsWith("bridge") || n.Name.StartsWith("awdl") || n.Name.StartsWith("llw")));
                return n.Name.StartsWith("docker") || n.Name.StartsWith("br-") || n.Name.StartsWith("virbr") || n.Name.StartsWith("tun") || n.Name.StartsWith("tap") || n.Name.StartsWith("wg") || n.Name.StartsWith("tailscale") || n.Name.StartsWith("zt");
            }
            catch { return false; }
        }

        /// <summary>Schede proponibili per il test: per impostazione solo Ethernet cablate con link attivo; con «tutte» anche
        /// senza fili, virtuali e scollegate (etichettate).</summary>
        public static List<(string name, string label, bool suitable)> Adapters(bool all)
        {
            var l = new List<(string, string, bool)>();
            NetworkInterface[] ns;
            try { ns = NetworkInterface.GetAllNetworkInterfaces(); } catch { return l; }
            foreach (var n in ns)
            {
                try
                {
                    if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    bool wifi = IsWireless(n), virt = !wifi && IsVirtual(n), up = n.OperationalStatus == OperationalStatus.Up;
                    // alpha16.3: nel collaudo cavi/link si elencano solo le Ethernet cablate (anche senza link: si attende il link sulla stessa scheda)
                    bool ok = !wifi && !virt && up;
                    if ((wifi || virt) && !all) continue;
                    var tag = wifi ? " — senza fili, non valida per il test" : virt ? " — virtuale/VPN, non valida per il test" : !up ? " — link assente" : "";
                    var sp = up && n.Speed > 0 ? " · " + (n.Speed >= 1_000_000_000 ? (n.Speed / 1e9).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " Gbit/s" : (n.Speed / 1_000_000) + " Mbit/s") : "";
                    l.Add((n.Name, n.Name + " · " + n.Description + sp + tag, !wifi && !virt));   // alpha16.3: adatta = Ethernet cablata, anche con link momentaneamente assente
                }
                catch { }
            }
            return l.OrderByDescending(x => x.Item3).ToList();
        }

        public static bool IsWireless(NetworkInterface n)
        {
            try
            {
                if (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) return true;
                if (OperatingSystem.IsLinux()) return Directory.Exists($"/sys/class/net/{n.Name}/wireless") || Directory.Exists($"/sys/class/net/{n.Name}/phy80211");
                if (OperatingSystem.IsMacOS())
                {
                    _macWifi ??= LinkParsers.ParseMacWifiPorts(Platform.Mac.MacPlatform.Run("/usr/sbin/networksetup", "-listallhardwareports"));
                    return _macWifi.Contains(n.Name);
                }
            }
            catch { }
            return false;
        }

        public static NetworkInterface? Find(string name, string localIp)
        {
            NetworkInterface[] all;
            try { all = NetworkInterface.GetAllNetworkInterfaces(); } catch { return null; }
            if (!string.IsNullOrWhiteSpace(name)) { var n = all.FirstOrDefault(x => x.Name == name); if (n != null) return n; }
            if (!string.IsNullOrWhiteSpace(localIp))
                foreach (var n in all)
                {
                    try { if (n.GetIPProperties().UnicastAddresses.Any(a => a.Address.ToString() == localIp)) return n; } catch { }
                }
            return null;
        }

        public static LinkSnapshot? Read(string name, string localIp)
        {
            var n = Find(name, localIp);
            if (n == null) return null;
            var s = new LinkSnapshot { At = DateTime.Now };
            try { s.Name = n.Name; s.Description = n.Description; s.Kind = n.NetworkInterfaceType.ToString(); } catch { }
            try { s.Up = n.OperationalStatus == OperationalStatus.Up; } catch { }
            try { var sp = n.Speed; s.SpeedMbps = sp > 0 ? sp / 1_000_000 : 0; } catch { }
            try { s.Mac = string.Join(":", n.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))); } catch { }
            try { s.Mtu = n.GetIPProperties().GetIPv4Properties()?.Mtu ?? 0; } catch { }
            s.Wireless = IsWireless(n); s.Virtual = !s.Wireless && IsVirtual(n);
            var src = new List<string> { "System.Net.NetworkInformation" };
            try
            {
                var st = n.GetIPStatistics();
                long G(Func<long> f) { try { return f(); } catch { return -1; } }
                s.InErrors = G(() => st.IncomingPacketsWithErrors); s.OutErrors = G(() => st.OutgoingPacketsWithErrors);
                s.InDiscards = G(() => st.IncomingPacketsDiscarded); s.OutDiscards = G(() => st.OutgoingPacketsDiscarded);
                var u = G(() => st.UnicastPacketsReceived); var nu = G(() => st.NonUnicastPacketsReceived);
                s.InPackets = u < 0 ? -1 : u + Math.Max(0, nu);
                var ou = G(() => st.UnicastPacketsSent); var onu = G(() => st.NonUnicastPacketsSent);
                s.OutPackets = ou < 0 ? -1 : ou + Math.Max(0, onu);
            }
            catch { }
            try
            {
                if (OperatingSystem.IsWindows()) { src.Add("MSFT_NetAdapter"); ReadWindows(n.Name, s); }
                else if (OperatingSystem.IsLinux()) { src.Add("sysfs"); ReadLinux(n.Name, s); }
                else if (OperatingSystem.IsMacOS()) { src.Add("ifconfig"); ReadMac(n.Name, s); }
            }
            catch { }
            s.Source = string.Join(" + ", src);
            return s;
        }

        private static void ReadLinux(string name, LinkSnapshot s)
        {
            string? R(string f) { try { var p = $"/sys/class/net/{name}/{f}"; return File.Exists(p) ? File.ReadAllText(p) : null; } catch { return null; } }
            var sp = LinkParsers.ParseSysSpeed(R("speed")); if (sp > 0) s.SpeedMbps = sp;
            s.Duplex = LinkParsers.ParseSysDuplex(R("duplex"));
            var car = R("carrier"); if (car != null) s.Up = car.Trim() == "1";
            if (long.TryParse(R("statistics/rx_crc_errors")?.Trim(), out var crc)) s.CrcErrors = crc;
        }

        private static void ReadMac(string name, LinkSnapshot s)
        {
            var (speed, duplex, active) = LinkParsers.ParseMacMedia(Platform.Mac.MacPlatform.Run("/sbin/ifconfig", name));
            if (speed > 0) s.SpeedMbps = speed;
            if (duplex.Length > 0) s.Duplex = duplex;
            if (active.HasValue) s.Up = active.Value;
        }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static void ReadWindows(string name, LinkSnapshot s)
        {
            // WMI (MSFT_NetAdapter) per duplex, driver e — se System.Net.NetworkInformation non dà un valore Ethernet standard —
            // velocità (Speed, poi ReceiveLinkSpeed/TransmitLinkSpeed, poi Win32_NetworkAdapter.Speed). alpha13: la lettura si tiene
            // in cache 30 s SOLO se la velocità è valida; con link appena collegato (velocità 0 o non standard) si rilegge dopo 2 s,
            // così la prova successiva al collegamento del cavo non resta con «n.d.». Se il servizio WMI non risponde si riprova dopo 2 minuti.
            lock (_wmiLock)
            {
                if (_wmiCache.TryGetValue(name, out var c) && (DateTime.Now - c.at).TotalSeconds < (CableEvaluator.PlausibleSpeed(c.speed) > 0 ? 30 : 2)) { Apply(s, c.duplex, c.speed); s.Driver = c.driver; return; }
                if ((DateTime.Now - _wmiFailedAt).TotalMinutes < 2) return;
                string duplex = "", driver = ""; long speed = 0;
                try
                {
                    foreach (var mo in Platform.Windows.Wmi.Query(@"root\StandardCimv2", "SELECT Name, FullDuplex, MediaDuplexState, Speed, ReceiveLinkSpeed, TransmitLinkSpeed, DriverDescription, DriverProvider, DriverVersionString, DriverDate FROM MSFT_NetAdapter"))
                    {
                        if (!string.Equals(Platform.Windows.Wmi.Str(mo, "Name"), name, StringComparison.OrdinalIgnoreCase)) continue;
                        var fd = Platform.Windows.Wmi.Bool(mo, "FullDuplex"); duplex = fd == true ? "full" : fd == false ? "half" : "";
                        if (duplex.Length == 0) { var md = Platform.Windows.Wmi.U32(mo, "MediaDuplexState"); duplex = md == 2 ? "full" : md == 1 ? "half" : ""; }
                        driver = string.Join(" · ", new[] { Platform.Windows.Wmi.Str(mo, "DriverDescription"), Platform.Windows.Wmi.Str(mo, "DriverProvider"), Platform.Windows.Wmi.Str(mo, "DriverVersionString").Length > 0 ? "driver " + Platform.Windows.Wmi.Str(mo, "DriverVersionString") : "", Platform.Windows.Wmi.Str(mo, "DriverDate") }.Where(x => x.Trim().Length > 0));
                        speed = CableEvaluator.BestSpeed(Platform.Windows.Wmi.U64(mo, "Speed"), Platform.Windows.Wmi.U64(mo, "ReceiveLinkSpeed"), Platform.Windows.Wmi.U64(mo, "TransmitLinkSpeed"));
                    }
                    if (CableEvaluator.PlausibleSpeed(speed) <= 0)
                        foreach (var mo in Platform.Windows.Wmi.Query(@"root\cimv2", "SELECT NetConnectionID, Speed FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL"))
                            if (string.Equals(Platform.Windows.Wmi.Str(mo, "NetConnectionID"), name, StringComparison.OrdinalIgnoreCase)) { var v = CableEvaluator.BestSpeed(Platform.Windows.Wmi.U64(mo, "Speed")); if (v > 0) speed = v; }
                }
                catch { _wmiFailedAt = DateTime.Now; return; }
                _wmiCache[name] = (DateTime.Now, duplex, speed, driver);
                Apply(s, duplex, speed); s.Driver = driver;
            }
        }
        private static void Apply(LinkSnapshot s, string duplex, long speed) { s.Duplex = duplex; if (speed > 0 && CableEvaluator.PlausibleSpeed(s.SpeedMbps) <= 0) s.SpeedMbps = speed; }
        private static readonly object _wmiLock = new object();
        private static DateTime _wmiFailedAt = DateTime.MinValue;
    }
}
