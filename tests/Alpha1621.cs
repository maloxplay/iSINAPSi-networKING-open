// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · 16.21 cross-platform macOS/Linux + UI clean buttons + Map Fit · developed by Manuele Cesarini overnext
using System;
using System.Linq;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;

static class Alpha1621
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1621 " + what); } }
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL 1621 {what}: atteso [{exp}] ottenuto [{act}]"); } }

    public static (int, int) Run()
    {
        ok = fail = 0;

        // 1. Etichette pulsanti pulite (nessun comando tra parentesi)
        foreach (var sc in NetCommands.Shortcuts.Concat(NetCommands.MacShortcuts).Concat(NetCommands.LinuxShortcuts))
            True(!sc.text.Contains(".cpl") && !sc.text.Contains(".msc") && !sc.text.Contains(".exe"), "shortcut pulito: " + sc.text);
        foreach (var ct in NetCommands.ConsoleTools.Concat(NetCommands.MacConsoleTools).Concat(NetCommands.LinuxConsoleTools))
            True(!ct.text.Contains(".cpl") && !ct.text.Contains(".msc") && !ct.text.Contains(".exe"), "console tool pulito: " + ct.text);

        // 2. MacWifiParser
        var hw = MacWifiParser.ParseHardwarePorts("Hardware Port: Wi-Fi\nDevice: en0\nEthernet Address: aa:bb:cc:dd:ee:ff\n\nHardware Port: Thunderbolt 1\nDevice: en1\n");
        Eq(1, hw.Count, "MacWifiParser: 1 porta Wi-Fi");
        Eq("en0", hw[0].Device, "MacWifiParser: device en0");

        var pref = MacWifiParser.ParsePreferredNetworks("Preferred networks on en0:\n\tUfficio-5G\n\tCasa-WiFi\n");
        Eq(2, pref.Count, "MacWifiParser: 2 reti preferite");
        Eq("Ufficio-5G", pref[0], "MacWifiParser: prima rete preferita");

        Eq("Ufficio-5G", MacWifiParser.ParseCurrentNetworkName("Current Wi-Fi Network: Ufficio-5G\n"), "MacWifiParser: rete corrente");
        Eq("<redacted>", MacWifiParser.ParseCurrentNetworkName("Current Wi-Fi Network: <redacted>\n"), "MacWifiParser: rete oscurata");

        var ch5 = MacWifiParser.ParseChannelSpec("36 (5GHz, 80MHz)");
        Eq(36, ch5.channel, "MacWifiParser: ch 36"); Eq("5 GHz", ch5.band, "MacWifiParser: banda 5 GHz"); Eq(80, ch5.widthMHz, "MacWifiParser: width 80");
        var ch2 = MacWifiParser.ParseChannelSpec("11 (2GHz, 20MHz)");
        Eq(11, ch2.channel, "MacWifiParser: ch 11"); Eq("2,4 GHz", ch2.band, "MacWifiParser: banda 2,4 GHz");
        var ch6 = MacWifiParser.ParseChannelSpec("37 (6GHz, 160MHz)");
        Eq("6 GHz", ch6.band, "MacWifiParser: banda 6 GHz"); Eq(160, ch6.widthMHz, "MacWifiParser: width 160");

        const string sampleJson = @"{
          ""SPAirPortDataType"": [{
            ""spairport_airport_interfaces"": [{
              ""_name"": ""en0"",
              ""spairport_current_network_information"": {
                ""_name"": ""iSINAPSi-Lab"",
                ""spairport_network_bssid"": ""24:a4:3c:51:0e:12"",
                ""spairport_network_channel"": ""36 (5GHz, 80MHz)"",
                ""spairport_signal_noise"": ""-52 dBm / -94 dBm"",
                ""spairport_security_mode"": ""spairport_security_mode_wpa3_transition"",
                ""spairport_network_phymode"": ""802.11ax"",
                ""spairport_network_rate"": 866
              },
              ""spairport_airport_other_local_wireless_networks"": [{
                ""_name"": ""<redacted>"",
                ""spairport_network_channel"": ""6 (2GHz, 20MHz)"",
                ""spairport_signal_noise"": ""-74 dBm / -95 dBm"",
                ""spairport_security_mode"": ""spairport_security_mode_wpa2_personal""
              }]
            }]
          }]
        }";
        var scan = MacWifiParser.ParseSystemProfilerJson(sampleJson, "en0");
        Eq(2, scan.Aps.Count, "MacWifiParser JSON: 2 AP");
        True(scan.Connection.Connected && scan.Connection.Ssid == "iSINAPSi-Lab", "MacWifiParser JSON: connessione corrente");
        True(scan.RedactedSsid, "MacWifiParser JSON: rileva <redacted>");
        Eq("WPA3", scan.Aps[0].Security, "MacWifiParser JSON: sicurezza WPA3");
        Eq(-52, scan.Aps[0].Rssi, "MacWifiParser JSON: RSSI -52");
        Eq("2,4 GHz", scan.Aps[1].Band, "MacWifiParser JSON: AP 2 banda 2,4 GHz");

        // 3. NicProfile comandi macOS e Linux
        var profStatic = new NicProfile { Name = "Lab", Dhcp = false, Address = "192.168.10.20", Mask = "255.255.255.0", Gateway = "192.168.10.1", DnsDhcp = false, Dns1 = "1.1.1.1", Dns2 = "8.8.8.8", Mtu = 1492 };
        var macCmds = profStatic.BuildMacCommands("Wi-Fi");
        True(macCmds.Any(c => c == "networksetup -setmanual \"Wi-Fi\" 192.168.10.20 255.255.255.0 192.168.10.1"), "macOS static networksetup");
        True(macCmds.Any(c => c == "networksetup -setdnsservers \"Wi-Fi\" 1.1.1.1 8.8.8.8"), "macOS DNS networksetup");
        True(macCmds.Any(c => c == "networksetup -setMTU \"Wi-Fi\" 1492"), "macOS MTU networksetup");
        var macDhcp = new NicProfile { Name = "Auto", Dhcp = true, DnsDhcp = true }.BuildMacCommands("Wi-Fi");
        True(macDhcp.Any(c => c == "networksetup -setdhcp \"Wi-Fi\""), "macOS DHCP networksetup");

        var linCmds = profStatic.BuildLinuxCommands("eth0");
        True(linCmds.Any(c => c.Contains("nmcli connection modify \"eth0\" ipv4.method manual ipv4.addresses 192.168.10.20/24 ipv4.gateway 192.168.10.1")), "Linux nmcli static");
        True(linCmds.Any(c => c.Contains("ip link set dev \"eth0\" mtu 1492")), "Linux MTU");

        // 4. Filtro interfacce di sistema macOS
        foreach (var sys in new[] { "awdl0", "llw0", "anpi0", "utun4", "ap1", "bridge0", "gif0", "stf0", "XHC20", "lo0" })
            True(NicSelect.IsMacSystemInterface(sys), "macOS sys iface: " + sys);
        foreach (var real in new[] { "en0", "en1", "eth0", "Wi-Fi", "Ethernet" })
            True(!NicSelect.IsMacSystemInterface(real), "real iface non filtrata: " + real);
        True(NicSelect.InterfacePriority("en0", "Wi-Fi") < NicSelect.InterfacePriority("awdl0", "awdl0"), "en0 prima di awdl0");

        // 5. NetMap.ComputeFit centraggio esatto
        var bounds = (l: 100.0, t: 50.0, r: 900.0, b: 450.0);
        double vw = 1200, vh = 700, pad = 20;
        var (zoom, panX, panY) = NetMap.ComputeFit(vw, vh, bounds, pad);
        double midX = panX + ((bounds.l + bounds.r) / 2.0) * zoom;
        double midY = panY + ((bounds.t + bounds.b) / 2.0) * zoom;
        True(Math.Abs(midX - vw / 2.0) < 0.01, "ComputeFit: centro X esatto");
        True(Math.Abs(midY - vh / 2.0) < 0.01, "ComputeFit: centro Y esatto");
        True(panX + bounds.l * zoom >= pad - 0.01 && panX + bounds.r * zoom <= vw - pad + 0.01, "ComputeFit: larghezza dentro viewport");
        True(panY + bounds.t * zoom >= pad - 0.01 && panY + bounds.b * zoom <= vh - pad + 0.01, "ComputeFit: altezza dentro viewport");

        // 6. Brand origin & Simone Gubinelli credit
        True(Brand.Origin.Contains("Sigillo (PG)"), "Brand.Origin Sigillo (PG)");
        True(Brand.Credits.Contains("Simone Gubinelli"), "Brand.Credits Simone Gubinelli");

        return (ok, fail);
    }
}
