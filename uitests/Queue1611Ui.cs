// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.UI;

/// <summary>16.11: Resta in ascolto e conflitti (1, 3), ritmo (0), XML nmap (9), controllo DHCP (4), icone schede (13), Proprietà IPv4 (14), VLAN (15), terminale (10).</summary>
static class Queue1611Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL q1611ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static uint I(string s) { Ipv4Subnet.TryParseIp(s, out var v); return v; }
    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        // --- Dispositivi: ritmo, Resta in ascolto, conflitti, XML
        var w = new Window { Width = 1500, Height = 1000 };
        var ctx = new NkContext(new AppData(), oui, w);
        var dm = new DevicesModule(); dm.Initialize(ctx);
        w.Content = dm.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        True(dm.PaceMode != null && dm.PaceMode.SelectedIndex == ScanPace.Normale && dm.PaceMode.ItemCount == 3, "preset di ritmo (Normale)");
        True(Find<Button>(w, "scansione-xml") != null, "pulsante XML nmap");
        var hosts = SampleData.Report(oui).Hosts.Take(6).ToList();
        dm.ShowSample(hosts, "192.168.10.0/24", "6 dispositivi");
        dm.ReadArp = () => new Dictionary<uint, string>();
        dm.PingBatch = ips => Task.FromResult(new List<uint>());
        dm.EnrichNew = false;
        dm.Listen.IsChecked = true; Dispatcher.UIThread.RunJobs();
        True(dm.Watch != null && dm.WatchLog.Text!.Contains("In ascolto"), "ascolto avviato");
        var before = dm.AllHosts.Count;
        var known = hosts.First(h => h.Mac.Length > 0);
        dm.ApplyWatch(dm.Watch!.Update(new Dictionary<uint, string> { [I("192.168.10.201")] = "B8-27-EB-12-34-56", [known.Ip] = "02-00-00-00-00-99" }, new[] { I("192.168.10.202") }, new DateTime(2026, 12, 16, 9, 30, 5)));
        Dispatcher.UIThread.RunJobs();
        True(dm.AllHosts.Count == before + 2, "due nuovi dispositivi aggiunti");
        True(dm.AllHosts.Any(h => h.Ip == I("192.168.10.201") && h.IsNew && h.SeenAt.HasValue), "nuovo con ora di comparsa");
        True(dm.AllHosts.Any(h => h.Ip == known.Ip && h.Conflict.Length > 0), "conflitto segnato sull'host");
        True(dm.WatchLog.Text!.Contains("possibile conflitto"), "registro eventi con conflitto");
        True(new DeviceRow(dm.AllHosts.First(h => h.Ip == I("192.168.10.201"))).Nuovo == "NUOVO 09:30:05", "colonna Nuovo con ora");
        Calc1611Ui.Shot(w, "03-dispositivi-resta-in-ascolto.png");
        dm.Listen.IsChecked = false; Dispatcher.UIThread.RunJobs();
        True(dm.WatchLog.Text!.Contains("fermato"), "ascolto fermato");
        w.Close();

        // --- Controllo DHCP (vista Calcolatore)
        var w2 = new Window { Width = 1400, Height = 900 };
        var ctx2 = new NkContext(new AppData(), oui, w2);
        var cm = new CalcModule(); cm.Initialize(ctx2); w2.Content = cm.CreateView(); w2.Show(); Dispatcher.UIThread.RunJobs();
        cm.ShowDhcpOffers(new List<DhcpCheck.Offer> { new DhcpCheck.Offer { Server = I("192.168.8.1"), Offered = I("192.168.8.150"), Mask = I("255.255.255.0"), Routers = { I("192.168.8.1") }, Dns = { I("192.168.8.1") }, LeaseSeconds = 43200 },
            new DhcpCheck.Offer { Server = I("192.168.8.77"), Offered = I("192.168.8.20"), Mask = I("255.255.255.0"), Routers = { I("192.168.8.77") } } }, "");
        True(cm.DhcpCheckOut.Text!.Contains("2 server DHCP") && cm.DhcpCheckOut.Text.Contains("192.168.8.77"), "due server DHCP = avviso rogue");
        cm.ShowDhcpOffers(new List<DhcpCheck.Offer>(), "");
        True(cm.DhcpCheckOut.Text!.StartsWith("Nessun server"), "nessuna offerta");
        w2.Close();

        // --- Scheda di rete: icone grandi, VLAN, Proprietà IPv4
        NicModule.TestCanApply = true;
        var w3 = new Window { Width = 1500, Height = 1300 };
        var ctx3 = new NkContext(new AppData(), oui, w3);
        var nm = new NicModule(); nm.Initialize(ctx3); w3.Content = nm.CreateView(); w3.Show(); Dispatcher.UIThread.RunJobs();
        NicRow R(string nome, string descr, NicLinkState st, string ip, bool gw = false) => new NicRow { Nome = nome, Descrizione = descr, Up = st == NicLinkState.Active || st == NicLinkState.NoInternet, Ipv4 = ip, Info = nome, HasGateway = gw, Mac = "94-83-C4-00-00-0" + nome.Length, Current = new NicProfile { Name = "Attuale " + nome, Dhcp = true, DnsDhcp = true } }.WithState(st);
        NicModule.VlanByNic["Ethernet 2 VLAN"] = 20; NicModule.VlanByNic["Ethernet"] = null;
        var rows = new List<NicRow> { R("Ethernet", "Intel(R) Ethernet Connection I219-LM", NicLinkState.Active, "192.168.8.50/24", true), R("Wi-Fi", "Intel(R) Wi-Fi 6E AX211 160MHz", NicLinkState.NoInternet, "192.168.1.34/24"),
            R("Ethernet 2 VLAN", "Realtek USB GbE Family Controller #2", NicLinkState.Active, "10.20.0.15/24"), R("Tailscale", "Tailscale Tunnel", NicLinkState.Active, "100.64.0.7/32"), R("Ethernet 3", "ASIX AX88179 USB 3.0", NicLinkState.Disabled, "") };
        nm.ShowSample(rows, new List<NicAddress>(), 0, null, null);
        Dispatcher.UIThread.RunJobs();
        True(nm.Tiles.Children.Count == 5, "una icona per scheda (anche virtuali e VLAN)");
        True(NicModule.KindOf(rows[1]) == "Wi-Fi" && NicModule.KindOf(rows[2]) == "VLAN" && NicModule.KindOf(rows[3]) == "Virtuale/VPN" && NicModule.KindOf(rows[0]) == "Ethernet", "tipo scheda");
        True(NicModule.VlanText(rows[0]) == "non esposta" && NicModule.VlanText(rows[2]) == "20" && NicModule.VlanText(rows[1]) == "", "VLAN solo se letta dal driver");
        True(NicModule.StatusItems(rows[2]).Any(x => x.label == "VLAN ID" && x.value == "20"), "stato con VLAN");
        True(nm.Tiles.Children.OfType<Border>().All(b => b.ContextMenu != null && b.ContextMenu.Items.Count == 4), "menu tasto destro sulle icone");
        Calc1611Ui.Shot(w3, "04-schede-di-rete-icone.png");
        var dlg = nm.BuildIpv4Dialog(rows[0], new NicProfile { Dhcp = false, Address = "192.168.8.50/24", Gateway = "192.168.8.1", DnsDhcp = false, Dns1 = "192.168.8.1", Dns2 = "1.1.1.1" });
        True(dlg.IpManual.IsChecked == true && dlg.Mask.Text == "255.255.255.0" && dlg.Ip.Text == "192.168.8.50", "finestra IPv4 precompilata");
        dlg.Gw.Text = "192.168.9.1";
        True(nm.ValidateIpv4(dlg)!.Contains("stessa rete"), "gateway fuori rete rifiutato");
        dlg.Gw.Text = "192.168.8.254"; dlg.Ip.Text = "192.168.8.0";
        True(nm.ValidateIpv4(dlg)!.Contains("indirizzo di rete"), "IP di rete rifiutato");
        dlg.Ip.Text = "192.168.8.60";
        True(nm.ValidateIpv4(dlg) == null, "valori validi");
        dlg.IpAuto.IsChecked = true; Dispatcher.UIThread.RunJobs();
        True(!dlg.Ip.IsEnabled && dlg.DnsAuto.IsEnabled, "IP automatico disattiva i campi");
        dlg.IpManual.IsChecked = true; Dispatcher.UIThread.RunJobs();
        True(dlg.Ip.IsEnabled && !dlg.DnsAuto.IsEnabled && dlg.DnsManual.IsChecked == true, "IP manuale forza DNS manuali (come Windows)");
        nm.FillFormFromIpv4(dlg); Dispatcher.UIThread.RunJobs();
        True(Find<RadioButton>(w3, "nk-ipv4-statico")?.IsChecked == true, "valori passati alla Configurazione rapida");
        var okB = Ui.Btn("OK", null, true); var cancel = Ui.Btn("Annulla");
        var dw = new Window { Width = 620, Height = 660, Content = nm.Ipv4Content(dlg, okB, cancel) }; dw.Show(); Dispatcher.UIThread.RunJobs();
        Calc1611Ui.Shot(dw, "05-proprieta-ipv4-stile-windows.png");
        dw.Close(); w3.Close();
        NicModule.VlanByNic.Clear();

        // --- Terminale: pulsanti di esportazione identica
        var w4 = new Window { Width = 1200, Height = 600 };
        var ctx4 = new NkContext(new AppData(), oui, w4);
        var tab = new TerminalTab(new SessionInfo { Name = "Router", Kind = SessionKind.Ssh, Host = "192.168.8.1" }, ctx4);
        w4.Content = tab; w4.Show(); Dispatcher.UIThread.RunJobs();
        True(Find<Button>(w4, "term-esporta-txt") != null && Find<Button>(w4, "term-esporta-html") != null && Find<Button>(w4, "term-esporta-pdf") != null, "terminale: esporta TXT/HTML/PDF");
        w4.Close();
        return (ok, fail);
    }
}
