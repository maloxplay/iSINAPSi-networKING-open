// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;

/// <summary>16.11 (correzione 15/12): conflitti di IP dalla cattura ARP e elenco delle VLAN visibili.</summary>
static class L2Fix1611
{
    static int ok, fail;
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL l2fix {what}: atteso [{exp}] ottenuto [{act}]"); } }
    static uint I(string s) { Ipv4Subnet.TryParseIp(s, out var v); return v; }
    public static (int, int) Run()
    {
        ok = fail = 0;
        var data = L2Samples.Sample();
        var frames = L2Capture.Read(data);
        Eq(11, frames.Count, "frame letti dal pcap");
        Eq(true, frames.All(f => f.At.HasValue), "ora di ogni frame");
        var r = ArpConflictScan.Analyze(frames);
        Eq(8, r.ArpFrames, "pacchetti ARP");
        Eq(1, r.TaggedArp, "ARP marcato 802.1Q");
        Eq(2, r.Conflicts.Count, "conflitti trovati (vero + VRRP)");
        var c = r.Conflicts.First(x => x.Ip == I("192.168.8.50"));
        Eq("conflitto", c.Kind, "esito conflitto vero");
        Eq("00-1B-63-AA-BB-01|3C-52-82-CC-DD-02", string.Join("|", c.Macs), "due MAC coinvolti");
        Eq(true, c.Detail.Contains("nello stesso momento") && c.Detail.Contains("0,18 s"), "stesso momento (180 ms)");
        Eq(ArpConflictScan.OriginCapture, c.OriginText, "origine cattura");
        var v = r.Conflicts.First(x => x.Ip == I("192.168.8.254"));
        Eq("da verificare", v.Kind, "MAC VRRP: da verificare");
        Eq(false, r.Conflicts.Any(x => x.Ip == I("192.168.8.1") || x.Ip == I("192.168.8.60") || x.Ip == 0), "nessun conflitto inventato");
        Eq(false, r.Seen.ContainsKey(I("192.168.8.70")) || r.Seen.ContainsKey(0), "sonda ARP 0.0.0.0 ignorata");
        // nessun conflitto con un solo MAC per IP, anche ripetuto
        var clean = L2Capture.Read(L2Samples.Pcap(new (double, byte[])[] { (1, L2Samples.Arp(2, "94-83-C4-11-22-33", "192.168.8.1", "192.168.8.20")), (2, L2Samples.Arp(1, "94-83-C4-11-22-33", "192.168.8.1", "192.168.8.9")) }));
        Eq(0, ArpConflictScan.Analyze(clean).Conflicts.Count, "stesso MAC ripetuto: nessun conflitto");
        Eq(0, ArpConflictScan.Analyze(L2Capture.Read(new byte[10])).ArpFrames, "file vuoto");
        // base dalla tabella ARP e unione delle fonti
        var tab = ArpConflictScan.FromArpTable(new[] { (I("192.168.8.50"), new List<string> { "00:1b:63:aa:bb:01", "3C-52-82-CC-DD-02" }), (I("192.168.8.77"), new List<string> { "11-22-33-44-55-66" }), (I("192.168.8.90"), new List<string> { "11-22-33-44-55-01", "11-22-33-44-55-02" }) });
        Eq(2, tab.Count, "tabella ARP: solo IP con più MAC");
        var all = ArpConflictScan.Merge(r.Conflicts, tab);
        Eq(3, all.Count, "unione per IP");
        var m50 = all.First(x => x.Ip == I("192.168.8.50"));
        Eq(2, m50.Macs.Count, "MAC normalizzati e uniti");
        Eq(2, m50.Origins.Count, "due origini per lo stesso IP");
        Eq(true, ArpConflictScan.IsVirtualRouterMac("00-00-0C-07-AC-0A") && !ArpConflictScan.IsVirtualRouterMac("00-1B-63-AA-BB-01"), "riconoscimento MAC HSRP");
        // LLDP: PVID, nomi VLAN, VLAN voce LLDP-MED
        var nb = Discovery.FromCapture(data);
        Eq(1, nb.Count, "un vicino LLDP");
        Eq(10, nb[0].Pvid, "PVID 10"); Eq(100, nb[0].VoiceVlan, "VLAN voce 100 da LLDP-MED");
        Eq("10:UFFICIO|20:TELECAMERE", string.Join("|", nb[0].VlanNames.Select(x => x.id + ":" + x.name)), "nomi VLAN LLDP");
        Eq(true, nb[0].Vlan.StartsWith("PVID 10"), "testo VLAN compatibile");
        // 802.1Q
        var (tags, prio, total) = VlanScan.TaggedFrames(frames);
        Eq("20|30", string.Join("|", tags.Select(t => t.Id)), "VLAN dai frame marcati");
        Eq(1, prio, "tag di sola priorità (VID 0) non è una VLAN");
        // elenco unico
        var list = VlanScan.Build(new[] { ("Ethernet 2", 20) }, nb, tags);
        Eq("10|20|30|100", string.Join("|", list.Select(x => x.Id)), "elenco VLAN ordinato");
        var v20 = list.First(x => x.Id == 20);
        Eq(true, v20.Origins.Contains(VlanScan.OriginNic) && v20.Origins.Contains(VlanScan.OriginTagged) && v20.Origins.Contains(VlanScan.OriginLldpName), "VLAN 20 con tre origini");
        Eq("TELECAMERE", v20.Name, "nome VLAN 20");
        Eq(true, list.First(x => x.Id == 100).Origins.Contains(VlanScan.OriginVoice), "VLAN voce");
        Eq(0, VlanScan.Build(new[] { ("X", 0), ("Y", 4095) }, new List<Neighbor>(), new List<VlanScan.Tagged>()).Count, "VLAN 0 e 4095 scartate");
        // CDP: VLAN nativa e voce strutturate
        Eq(true, VlanScan.Limits.Contains("SNMP") && VlanScan.Limits.Contains("access"), "limite dichiarato");
        // comandi pktmon
        var cmds = NetCommands.PktmonL2Start("x.etl");
        Eq(true, cmds[0] == "pktmon stop" && cmds.Any(x => x.Contains("-d 0x0806")) && cmds.Any(x => x.Contains("-d 0x8100")) && cmds.Any(x => x.Contains("0x88CC")), "filtri pktmon ARP/LLDP/802.1Q");
        return (ok, fail);
    }
}
