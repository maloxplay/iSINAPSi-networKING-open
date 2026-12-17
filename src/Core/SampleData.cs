// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;

namespace ISinapsiNetworking.Core
{
    /// <summary>Dati INVENTATI per mockup, test e PDF di esempio (cliente fittizio "Rossi"). Non usati nelle scansioni reali.</summary>
    public static class SampleData
    {
        public static List<HostResult> Hosts(OuiDb? oui)
        {
            HostResult H(string ip, string mac, string name, int ttl, long rtt, bool news, params (int, string)[] ports)
            {
                Ipv4Subnet.TryParseIp(ip, out var u);
                var h = new HostResult { Ip = u, PingOk = true, Mac = mac, Vendor = mac.Length > 0 && oui != null ? oui.Lookup(mac) : "", Name = name, Ttl = ttl, Rtt = rtt, IsNew = news };
                h.Open.AddRange(ports);
                return h;
            }
            var l = new List<HostResult>
            {
                H("192.168.10.1", "00:0C:42:3A:91:10", "gw.rossi.lan", 64, 1, false, (22, "SSH-2.0-ROSSSH"), (80, "mikrotik routeros 7 configuration page"), (8291, ""), (8728, "")),
                H("192.168.10.2", "00:00:0C:9F:F0:0A", "core-sw01.rossi.lan", 255, 2, false, (22, "SSH-2.0-Cisco-1.25"), (443, "")),
                H("192.168.10.5", "00:0B:82:54:22:31", "pbx.rossi.lan", 64, 1, false, (22, "SSH-2.0-OpenSSH_9.2p1 Debian-2+deb12u3"), (443, ""), (5060, "")),
                H("192.168.10.20", "00:15:6D:A1:B2:C3", "unifi-ap-piano1", 64, 3, false, (22, "SSH-2.0-dropbear_2022.83"), (443, "")),
                H("192.168.10.31", "00:15:65:7E:10:44", "", 64, 4, false, (80, "Yealink embed httpd"), (443, ""), (5060, "")),
                H("192.168.10.32", "00:15:65:7E:10:58", "", 64, 4, false, (80, "Yealink embed httpd"), (5060, "")),
                H("192.168.10.40", "00:1B:A9:66:0C:12", "stampante-uff", 64, 2, false, (80, ""), (443, ""), (631, ""), (9100, "")),
                H("192.168.10.50", "00:BC:99:12:34:56", "", 64, 2, true, (80, "webs"), (554, ""), (8000, "")),
                H("192.168.10.60", "00:11:32:AB:CD:EF", "nas.rossi.lan", 64, 1, false, (22, "SSH-2.0-OpenSSH_8.2"), (445, ""), (5000, "nginx"), (5001, "")),
                H("192.168.10.101", "00:00:97:10:20:30", "", 128, 1, false, (135, ""), (445, ""), (3389, "")),
                H("192.168.10.102", "28:CD:C1:01:02:03", "raspberrypi", 64, 2, true, (22, "SSH-2.0-OpenSSH_9.2p1 Raspbian-2+deb12u2")),
                H("192.168.10.253", "00:09:0F:09:00:01", "fw-rossi", 255, 1, false, (443, ""), (10443, "")),
                H("192.168.10.254", "00:26:12:45:67:89", "dishy", 64, 6, false, (80, ""), (9000, "")),
            };
            var gw = l[0]; gw.SnmpDescr = "RouterOS RB5009UG+S+"; gw.SnmpName = "gw-rossi"; gw.HttpTitle = "RouterOS router configuration page";
            gw.PortDetail[80] = "titolo \"RouterOS router configuration page\"";
            var sw = l[1]; sw.SnmpDescr = "Cisco IOS Software, C2960X Software (C2960X-UNIVERSALK9-M), Version 15.2(7)E8, RELEASE SOFTWARE (fc1)"; sw.SnmpName = "core-sw01";
            sw.TlsSubject = "core-sw01"; sw.TlsIssuer = "autofirmato"; sw.TlsNotAfter = new DateTime(2030, 1, 1);
            sw.PortDetail[443] = "TLS Tls12 · CN core-sw01 (autofirmato) · scade 01/01/2030";
            var pbx = l[2]; pbx.HttpTitle = "FreePBX Administration"; pbx.HttpServer = "Apache";
            pbx.PortDetail[443] = "TLS Tls13 · CN pbx.rossi.lan · emesso da R11 · scade 14/01/2027 · Server Apache · titolo \"FreePBX Administration\"";
            pbx.TlsSubject = "pbx.rossi.lan"; pbx.TlsIssuer = "R11"; pbx.TlsNotAfter = new DateTime(2027, 1, 14);
            var pr = l[6]; pr.MdnsName = "HP-LaserJet-M479"; pr.MdnsServices.AddRange(new[] { "_ipp._tcp.local", "_pdl-datastream._tcp.local", "_uscan._tcp.local", "_http._tcp.local" });
            pr.SsdpServer = "HP HTTP Server; HP Color LaserJet MFP M479fdw"; pr.SsdpManufacturer = "HP"; pr.SsdpModel = "Color LaserJet MFP M479fdw"; pr.SsdpFriendly = "HP Color LaserJet M479 (uff)";
            var cam = l[7]; cam.SsdpServer = "Linux/3.10 UPnP/1.0 Hikvision"; cam.SsdpManufacturer = "Hikvision"; cam.SsdpModel = "DS-2CD2143G2-I"; cam.HttpTitle = "";
            var nas = l[8]; nas.MdnsName = "nas"; nas.MdnsServices.AddRange(new[] { "_smb._tcp.local", "_http._tcp.local", "_device-info._tcp.local" }); nas.SsdpManufacturer = "Synology"; nas.SsdpModel = "DS923+"; nas.SsdpFriendly = "nas (DS923+)";
            nas.HttpTitle = "Synology DiskStation - nas"; nas.PortDetail[5000] = "titolo \"Synology DiskStation - nas\"";
            var pc = l[9]; pc.NetBiosName = "PC-AMMINISTRAZ"; pc.Workgroup = "ROSSI";
            var fw = l[11]; fw.TlsSubject = "FortiGate"; fw.TlsIssuer = "FortiGate"; fw.PortDetail[443] = "TLS Tls12 · CN FGT60F0000000000 · emesso da FortiGate · scade 04/03/2034";
            return l;
        }

        public static ScanReport Report(OuiDb? oui) => new ScanReport
        {
            Client = "Rossi S.r.l.", Site = "Sede di Pescara", Range = "192.168.10.0/24", ProfileName = "Approfondita",
            ProfileDescription = ScanProfile.DeepScan().Describe(IpRange.ExpandPorts(PortCatalog.Extended).Count),
            Started = new DateTime(2026, 11, 27, 10, 42, 0), Duration = TimeSpan.FromSeconds(97), Scanned = 254, Hosts = Hosts(oui),
            Notes = "Esempio con dati inventati.\nDa verificare: telecamera 192.168.10.50 nuova e non presente in documentazione; firmware dello switch core da aggiornare.",
        };
    }
}
