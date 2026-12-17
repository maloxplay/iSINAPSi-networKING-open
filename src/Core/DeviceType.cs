// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Tipo di dispositivo dedotto (indicativo) da produttore OUI, porte aperte e TTL. Regole semplici e leggibili, non una
    /// "impronta" del sistema operativo: in tabella è mostrato come "probabile".
    /// </summary>
    public static class DeviceType
    {
        /// <summary>
        /// Versione per la scansione approfondita: usa anche gli indizi testuali raccolti (banner SSH/FTP, Server e titolo HTTP,
        /// certificato TLS, SNMP sysDescr, SSDP, servizi mDNS, NetBIOS). Le regole testuali hanno la precedenza su OUI e porte.
        /// </summary>
        public static string Infer(string vendor, IEnumerable<int> openPorts, int ttl, string hints)
        {
            var h = (hints ?? "").ToLowerInvariant();
            bool H(params string[] k) => k.Any(x => h.Contains(x));
            if (h.Length > 0)
            {
                if (H("starlink")) return "Starlink (router/antenna)";
                if (H("routeros", "mikrotik", "rossssh", "rosssh")) return "MikroTik RouterOS";
                if (H("fortigate", "fortios", "fortinet")) return "Firewall Fortinet";
                if (H("asterisk", "freepbx", "3cx", "yeastar", "issabel", "wildix", "grandstream ucm", "ucm6", "elastix", "fusionpbx", "kamailio", "opensips")) return "Centralino/PBX";
                if (H("yealink", "snom", "fanvil", "gigaset", "polycom", "grandstream gxp", "grandstream grp", "htek")) return "Telefono/gateway VoIP";
                if (H("cisco ios", "cisco adaptive security", "ssh-2.0-cisco", "cisco nx-os", "cisco systems")) return "Apparato Cisco";
                if (H("unifi", "ubnt", "edgeos", "edgerouter", "ubiquiti")) return "Ubiquiti (UniFi / EdgeMAX / airMAX)";
                if (H("procurve", "arubaos", "aruba ", "aos-cx")) return "HPE/Aruba (switch/AP)";
                if (H("huawei", "vrp ")) return "Apparato Huawei";
                if (H("junos", "juniper")) return "Apparato Juniper";
                if (H("_ipp", "_printer", "_pdl-datastream", "jetdirect", "laserjet", "officejet", "printer", "stampante", "kyocera", "brother", "epson", "lexmark", "ricoh", "xerox")) return "Stampante";
                if (H("hikvision", "dahua", "onvif", "network camera", "ipcam", "nvr", "dvr", "axis ")) return "Telecamera/NVR";
                if (H("synology", "diskstation", "qnap", "truenas", "freenas", "unraid")) return "NAS";
                if (H("vmware esxi", "vmkernel")) return "Host VMware ESXi";
                if (H("proxmox")) return "Host Proxmox VE";
                if (H("_googlecast", "chromecast", "_airplay", "roku", "tizen", "webos", "bravia", "smart tv", "_raop")) return "TV / media player";
                if (H("fritz!box", "draytek", "zyxel", "tp-link", "netgear", "d-link", "technicolor", "sagemcom", "openwrt")) return "Router/AP/switch";
                if (H("raspbian", "raspberry")) return "Raspberry Pi";
                if (H("windows", "microsoft-iis", "microsoft-httpapi")) return (openPorts ?? Enumerable.Empty<int>()).Contains(3389) || H("server") ? "Host/server Windows" : "Host Windows";
                if (H("_companion-link", "_homekit", "macos", "darwin")) return "Dispositivo Apple";
            }
            return Infer(vendor, openPorts, ttl);
        }

        /// <summary>Sistema operativo probabile dagli indizi testuali; in mancanza, dal TTL (indicativo).</summary>
        public static string GuessOs(int ttl, string hints)
        {
            var h = hints ?? ""; var l = h.ToLowerInvariant();
            string Ver(string pattern) { var m = System.Text.RegularExpressions.Regex.Match(h, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase); return m.Success ? " " + m.Groups[1].Value : ""; }
            if (l.Contains("routeros")) return "MikroTik RouterOS" + Ver(@"RouterOS[ v]*(\d+\.\d+(?:\.\d+)?)");
            if (l.Contains("ios-xe") || l.Contains("ios xe")) return "Cisco IOS XE" + Ver(@"Version (\S+?),");
            if (l.Contains("nx-os")) return "Cisco NX-OS";
            if (l.Contains("cisco ios")) return "Cisco IOS" + Ver(@"Version (\S+?),");
            if (l.Contains("adaptive security")) return "Cisco ASA";
            if (l.Contains("fortios") || l.Contains("fortigate")) return "FortiOS";
            if (l.Contains("junos")) return "Juniper Junos";
            if (l.Contains("vmkernel") || l.Contains("vmware esxi")) return "VMware ESXi";
            if (l.Contains("windows")) return "Windows" + Ver(@"Windows Version (\d+\.\d+)");
            if (l.Contains("raspbian")) return "Raspberry Pi OS (Linux)";
            if (l.Contains("ubuntu")) return "Linux (Ubuntu)";
            if (l.Contains("debian")) return "Linux (Debian)";
            if (l.Contains("freebsd")) return "FreeBSD";
            if (l.Contains("openwrt")) return "OpenWrt (Linux)";
            if (l.Contains("darwin") || l.Contains("macos")) return "macOS";
            if (l.Contains("dropbear")) return "Linux embedded";
            var lin = System.Text.RegularExpressions.Regex.Match(h, @"\bLinux \S+ (\d+\.\d+[\w.-]*)");
            if (lin.Success) return "Linux " + lin.Groups[1].Value;
            if (l.Contains("linux")) return "Linux";
            if (ttl <= 0) return "";
            return ttl <= 64 ? "Linux/Unix (TTL ≤64)" : ttl <= 128 ? "Windows (TTL ≤128)" : "app. di rete (TTL ≤255)";
        }

        public static string Infer(string vendor, IEnumerable<int> openPorts, int ttl)
        {
            var v = (vendor ?? "").ToLowerInvariant();
            var p = new HashSet<int>(openPorts ?? Enumerable.Empty<int>());
            bool V(params string[] k) => k.Any(x => v.Contains(x));
            if (V("space exploration")) return "Starlink (router/antenna)";
            if (V("routerboard", "mikrotik") || p.Contains(8291) || p.Contains(8728)) return "MikroTik RouterOS";
            if (V("yealink", "grandstream", "snom", "fanvil", "polycom", "gigaset", "htek", "alcatel-lucent enterprise")) return p.Contains(5060) || p.Contains(5061) ? "Telefono/gateway VoIP" : "Dispositivo VoIP";
            if (p.Contains(5060) || p.Contains(5061)) return p.Contains(80) || p.Contains(443) ? "Centralino/PBX o gateway SIP" : "Dispositivo SIP";
            if (V("fortinet") || p.Contains(10443)) return "Firewall Fortinet";
            if (V("ubiquiti")) return "Ubiquiti (UniFi / EdgeMAX / airMAX)";
            if (V("cisco", "meraki")) return "Apparato Cisco";
            if (V("hewlett packard enterprise", "aruba")) return "HPE/Aruba (switch/AP)";
            if (V("huawei")) return "Apparato Huawei";
            if (V("juniper")) return "Apparato Juniper";
            if (V("tp-link", "netgear", "d-link", "zyxel", "avm", "technicolor", "sagemcom", "zte")) return "Router/AP/switch";
            if (p.Contains(9100) || p.Contains(515) || V("brother", "epson", "kyocera", "lexmark", "canon", "ricoh", "xerox")) return "Stampante";
            if (p.Contains(554) || V("hikvision", "dahua", "axis communications", "hanwha", "uniview")) return "Telecamera/NVR";
            if (V("synology", "qnap") || (p.Contains(5000) && p.Contains(5001))) return "NAS";
            if (V("vmware")) return "Macchina virtuale VMware";
            if (p.Contains(3389) || (p.Contains(445) && p.Contains(135))) return "Host/server Windows";
            if (V("raspberry")) return "Raspberry Pi";
            if (V("apple")) return "Dispositivo Apple";
            if (p.Contains(22) && ttl > 0 && ttl <= 64) return "Linux/Unix";
            if (ttl > 128) return "Apparato di rete";
            return "";
        }
    }

    /// <summary>Dispositivo già visto (storico delle scansioni, per segnalare i nuovi dispositivi).</summary>
    [DataContract]
    public sealed class KnownDevice
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this); // campi assenti nei dati delle versioni precedenti
        [DataMember(Order = 1)] public string Mac { get; set; } = "";
        [DataMember(Order = 2)] public string Ip { get; set; } = "";
        [DataMember(Order = 3)] public string Name { get; set; } = "";
        [DataMember(Order = 4)] public string Vendor { get; set; } = "";
        [DataMember(Order = 5)] public DateTime FirstSeen { get; set; }
        [DataMember(Order = 6)] public DateTime LastSeen { get; set; }
        /// <summary>Chiave: MAC se noto (stesso apparato anche se cambia IP), altrimenti "ip:" + IP.</summary>
        public string Key => Mac.Length > 0 ? Mac : "ip:" + Ip;
    }
}
