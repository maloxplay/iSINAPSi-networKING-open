// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Linq;
using ISinapsiNetworking.Core;

/// <summary>16.11: calcolatore di rete (idea 11) e piano DHCP a blocchi di 10 (idee 12 e 2).</summary>
static class Calc1611
{
    static int ok, fail;
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL calc1611 {what}: atteso [{exp}] ottenuto [{act}]"); } }
    static uint I(string s) { Ipv4Subnet.TryParseIp(s, out var v); return v; }
    public static (int, int) Run()
    {
        var s = Ipv4Subnet.Parse("192.168.8.77/22");
        var v = NetCalc.Values(s).ToDictionary(x => x.label, x => x.value);
        Eq("192.168.8.0/22", v["Indirizzo di rete"], "rete /22");
        Eq("255.255.252.0", v["Maschera"], "maschera /22");
        Eq("0.0.3.255", v["Wildcard"], "wildcard /22");
        Eq("192.168.11.255", v["Broadcast"], "broadcast /22");
        Eq("192.168.8.1", v["Primo host"], "primo /22");
        Eq("192.168.11.254", v["Ultimo host"], "ultimo /22");
        Eq("1.022", v["Host utilizzabili"], "host /22 formato italiano");
        Eq("11111111.11111111.11111100.00000000", v["Maschera binaria"], "maschera binaria");
        Eq('C', NetCalc.ClassOf(I("192.168.1.1")), "classe C"); Eq('A', NetCalc.ClassOf(I("10.1.1.1")), "classe A"); Eq('B', NetCalc.ClassOf(I("172.16.0.1")), "classe B");
        Eq('D', NetCalc.ClassOf(I("224.0.0.1")), "classe D"); Eq('E', NetCalc.ClassOf(I("240.0.0.1")), "classe E");
        Eq("nessuno", NetCalc.Values(Ipv4Subnet.Parse("10.0.0.0/31")).First(x => x.label == "Broadcast").value, "/31 senza broadcast");
        Eq(true, NetCalc.Contains(s, I("192.168.10.5")), "appartiene");
        Eq(false, NetCalc.Contains(s, I("192.168.12.1")), "non appartiene");
        var sp = NetCalc.Split(Ipv4Subnet.Parse("192.168.1.0/24"), 26);
        Eq(4, sp.Count, "divisione /24 in /26"); Eq("192.168.1.192/26", sp[3].ToString(), "quarta /26");
        Eq(0, NetCalc.Split(Ipv4Subnet.Parse("192.168.1.0/24"), 23).Count, "divisione con prefisso più corto");
        Eq(256, NetCalc.Split(Ipv4Subnet.Parse("10.0.0.0/8"), 24).Count, "divisione limitata a 256 righe");
        Eq(65536UL, NetCalc.SplitCount(Ipv4Subnet.Parse("10.0.0.0/8"), 24), "conteggio /8 in /24");

        // piano DHCP
        var net = Ipv4Subnet.Parse("192.168.8.0/24");
        var occ = new[] { "192.168.8.2", "192.168.8.10", "192.168.8.100", "192.168.8.101", "192.168.8.200" }.Select(I).ToList();
        DhcpPlan.TryBuild(net, occ, I("192.168.8.1"), I("192.168.8.50"), null, out var p, out _);
        Eq(26, p!.Blocks.Count, "26 righe da 10 per /24");
        Eq(10, p.Blocks[0].Cells.Count, "prima riga 10 IP"); Eq(6, p.Blocks[25].Cells.Count, "ultima riga .250-.255");
        Eq(IpCellKind.Network, p.Cells[I("192.168.8.0")].Kind, "rete"); Eq(IpCellKind.Broadcast, p.Cells[I("192.168.8.255")].Kind, "broadcast");
        Eq(IpCellKind.Gateway, p.Cells[I("192.168.8.1")].Kind, "gateway"); Eq(IpCellKind.Self, p.Cells[I("192.168.8.50")].Kind, "PC");
        Eq(2, p.Blocks[0].Occupied, "blocco 0: gateway + .2"); Eq(7, p.Blocks[0].Vacant, "blocco 0: 7 liberi (esclusa la rete)");
        Eq(7, p.OccupiedCount, "occupati totali"); Eq(247, p.VacantCount, "liberi totali");
        var (a, b) = p.LongestVacant();
        Eq("192.168.8.102", Ipv4Subnet.ToIp(a), "pool suggerito inizio"); Eq("192.168.8.199", Ipv4Subnet.ToIp(b), "pool suggerito fine");
        Eq(0, p.Check(a, b).Count, "pool suggerito pulito");
        var w = p.Check(I("192.168.8.1"), I("192.168.8.60"));
        Eq(true, w.Any(x => x.Contains("gateway")), "avviso gateway"); Eq(true, w.Any(x => x.Contains("questo PC")), "avviso PC"); Eq(true, w.Any(x => x.Contains("2 IP già occupati")), "avviso occupati");
        Eq(true, p.Check(I("192.168.8.20"), I("192.168.8.10")).Any(x => x.Contains("prima")), "fine prima dell'inizio");
        Eq(true, p.Check(I("192.168.8.240"), I("192.168.9.5")).Any(x => x.Contains("esce")), "pool fuori rete");
        var t = p.Text(a, b);
        Eq(true, t.Contains("192.168.8.0 - 9") && t.Contains("RG#....... ") && t.Contains("iSINAPSi · developed by Manuele Cesarini overnext"), "testo del piano");
        Eq(true, p.Table(a, b)[10][1] == "##DDDDDDDD", "mappa blocco .100 con pool");
        Eq(false, DhcpPlan.TryBuild(Ipv4Subnet.Parse("10.0.0.0/21"), occ, 0, 0, null, out _, out _), "rete troppo grande rifiutata");
        DhcpPlan.TryBuild(Ipv4Subnet.Parse("10.0.0.0/22"), Array.Empty<uint>(), 0, 0, null, out var p22, out _);
        Eq(104, p22!.Blocks.Count, "/22: 26 righe per ottetto");
        DhcpPlan.TryBuild(Ipv4Subnet.Parse("192.168.8.64/27"), Array.Empty<uint>(), 0, 0, null, out var p27, out _);
        Eq(4, p27!.Blocks.Count, "/27 da .64: righe 64-69,70-79,80-89,90-95");
        Eq("192.168.8.65", Ipv4Subnet.ToIp(p27.LongestVacant().start), "/27 pool dal primo host");
        return (ok, fail);
    }
}
