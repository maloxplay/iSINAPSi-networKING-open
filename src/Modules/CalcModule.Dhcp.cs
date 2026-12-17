// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    internal sealed partial class CalcModule
    {
        internal TextBox NetBox = null!, GwBox = null!, SelfBox = null!, StartBox = null!, EndBox = null!;
        internal TextBlock DhcpInfo = null!, DhcpWarn = null!;
        internal StackPanel GridPanel = null!;
        internal DhcpPlan? Plan;
        internal readonly Dictionary<uint, string> Occupied = new Dictionary<uint, string>();
        internal string Source = "";
        private bool _pickEnd;
        internal static readonly IBrush CVacant = new SolidColorBrush(Color.Parse("#1E293B")), COcc = new SolidColorBrush(Color.Parse("#DC2626")),
            CGw = new SolidColorBrush(Color.Parse("#F59E0B")), CSelf = new SolidColorBrush(Color.Parse("#0EA5E9")), CNet = new SolidColorBrush(Color.Parse("#475569"));

        private Control BuildDhcp(NicCandidate? nic)
        {
            string net0 = nic != null && nic.Ip != 0 && nic.Mask != 0 && Ipv4Subnet.TryMaskToPrefix(nic.Mask, out var px) ? Ipv4Subnet.ToIp(nic.Ip & nic.Mask) + "/" + px : "192.168.1.0/24";
            NetBox = Ui.Input(net0, 170, "192.168.1.0/24"); NetBox.Name = "dhcp-rete";
            GwBox = Ui.Input(nic != null && nic.Gateway != 0 ? Ipv4Subnet.ToIp(nic.Gateway) : "", 140, "gateway"); GwBox.Name = "dhcp-gateway";
            SelfBox = Ui.Input(nic != null && nic.Ip != 0 ? Ipv4Subnet.ToIp(nic.Ip) : "", 140, "IP del PC"); SelfBox.Name = "dhcp-pc";
            StartBox = Ui.Input("", 140, "inizio pool"); StartBox.Name = "dhcp-inizio";
            EndBox = Ui.Input("", 140, "fine pool"); EndBox.Name = "dhcp-fine";
            DhcpInfo = new TextBlock { Name = "dhcp-info", Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4) };
            DhcpWarn = new TextBlock { Name = "dhcp-avvisi", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4) };
            GridPanel = new StackPanel { Name = "dhcp-griglia", Margin = new Thickness(0, 6) };
            StartBox.TextChanged += (o, e) => UpdatePool();
            EndBox.TextChanged += (o, e) => UpdatePool();
            var load = Ui.Btn("Carica dall'ultima scansione + ARP", () => LoadFromScan(), true); load.Name = "dhcp-carica";
            var draw = Ui.Btn("Aggiorna griglia", () => Rebuild()); draw.Name = "dhcp-aggiorna";
            var sug = Ui.Btn("Suggerisci pool", () => Suggest()); sug.Name = "dhcp-suggerisci";
            var tx = Ui.Btn("Esporta TXT", () => _ = ExportPlan("txt")); tx.Name = "dhcp-txt";
            var ht = Ui.Btn("Esporta HTML", () => _ = ExportPlan("html")); ht.Name = "dhcp-html";
            var pd = Ui.Btn("Esporta PDF", () => _ = ExportPlan("pdf")); pd.Name = "dhcp-pdf";
            DhcpCheckOut = new TextBlock { Name = "dhcp-controllo-esito", TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, Margin = new Thickness(0, 4) };
            var chk = Ui.Btn("Controllo DHCP (chi risponde?)", () => _ = RunDhcpCheck()); chk.Name = "dhcp-controllo";
            ToolTip.SetTip(chk, "Invia un DHCPDISCOVER e raccoglie le offerte per 4 secondi: server, IP proposto, gateway, DNS, lease. Non prende in prestito nessun indirizzo (nessun DHCPREQUEST). Due o più server = possibile DHCP non autorizzato.");
            var legend = Ui.Row(Chip(COcc, "occupato"), Chip(CVacant, "libero"), Chip(CGw, "gateway"), Chip(CSelf, "questo PC"), Chip(CNet, "rete / broadcast"), Chip(Ui.Purple, "pool DHCP (bordo)"));
            return Ui.Card(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "Piano pool DHCP · mappa della sottorete a blocchi di 10 IP", Foreground = Ui.Lime, FontSize = Ui.Fs(15), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) },
                    Note("Dopo una scansione premi «Carica dall'ultima scansione + ARP»: ogni riga mostra 10 indirizzi con il conteggio di occupati e liberi. Il pool proposto è il tratto libero più lungo; inizio e fine si possono cambiare a mano o con un clic sulle celle (primo clic inizio, secondo clic fine). Un avviso segnala IP occupati, gateway o PC dentro il pool. Reti fino a /22."),
                    Ui.Row(Ui.Label("Rete"), NetBox, Ui.Label("Gateway"), GwBox, Ui.Label("IP del PC"), SelfBox),
                    Ui.Row(load, draw, chk),
                    DhcpCheckOut,
                    Ui.Row(Ui.Label("Pool DHCP da"), StartBox, Ui.Label("a"), EndBox, sug),
                    DhcpInfo, DhcpWarn, legend, new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = GridPanel },
                    Ui.Row(tx, ht, pd),
                }
            });
        }

        internal TextBlock DhcpCheckOut = null!;
        internal async Task RunDhcpCheck()
        {
            var nic = SafePick();
            byte[] mac = new byte[6];
            try { var ni = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => nic != null && n.Id == nic.Id); var a = ni?.GetPhysicalAddress().GetAddressBytes(); if (a != null && a.Length == 6) mac = a; } catch { }
            if (mac.All(b => b == 0)) Random.Shared.NextBytes(mac); mac[0] = (byte)(mac[0] & 0xFE);
            DhcpCheckOut.Text = "Controllo DHCP in corso (4 s)…"; DhcpCheckOut.Foreground = Ui.TextDim;
            var (offers, err) = await DhcpCheck.RunAsync(nic?.Ip ?? 0, mac, 4000, System.Threading.CancellationToken.None);
            ShowDhcpOffers(offers, err);
        }
        internal void ShowDhcpOffers(List<DhcpCheck.Offer> offers, string err)
        {
            if (err.Length > 0) { DhcpCheckOut.Text = "⚠ " + err; DhcpCheckOut.Foreground = Ui.Warn; return; }
            if (offers.Count == 0) { DhcpCheckOut.Text = "Nessun server DHCP ha risposto in 4 secondi (rete con IP statici, DHCP spento o filtrato)."; DhcpCheckOut.Foreground = Ui.Warn; return; }
            DhcpCheckOut.Text = (offers.Count > 1 ? $"⚠ {offers.Count} server DHCP rispondono: possibile DHCP non autorizzato.\n" : "✔ Un solo server DHCP.\n") + string.Join("\n", offers.Select(o => o.Text));
            DhcpCheckOut.Foreground = offers.Count > 1 ? Ui.Warn : Ui.Lime;
            FileLog.Write("Controllo DHCP: " + string.Join(" | ", offers.Select(o => o.Text)));
        }

        internal static uint Ip(TextBox b) => Ipv4Subnet.TryParseIp((b.Text ?? "").Trim(), out var v) ? v : 0;

        /// <summary>Occupati = dispositivi vivi dell'ultima scansione + tabella ARP del sistema (se leggibile).</summary>
        internal void LoadFromScan()
        {
            Occupied.Clear(); int scan = 0, arp = 0;
            var dev = _ctx.Modules.OfType<DevicesModule>().FirstOrDefault();
            if (dev != null) foreach (var h in dev.AllHosts.Where(h => h.Alive)) { Occupied[h.Ip] = (h.DisplayName.Length > 0 ? h.DisplayName : h.Vendor); scan++; }
            try
            {
                var t = _ctx.Os.Arp.ReadTable();
                if (t != null) foreach (var kv in t) if (!Occupied.ContainsKey(kv.Key)) { Occupied[kv.Key] = "ARP " + kv.Value; arp++; }
            }
            catch { }
            Source = $"{scan} dalla scansione, {arp} in più dalla tabella ARP";
            Rebuild(true);
        }

        internal void SetOccupiedForTest(IEnumerable<uint> ips) { Occupied.Clear(); foreach (var i in ips) Occupied[i] = ""; Source = "test"; }

        internal void Rebuild(bool suggest = true)
        {
            GridPanel.Children.Clear(); Plan = null;
            if (!Ipv4Subnet.TryParse((NetBox.Text ?? "").Trim(), out var s, out var err) || s == null) { DhcpInfo.Text = err; return; }
            if (s.Prefix == 32 && !(NetBox.Text ?? "").Contains('/')) s = new Ipv4Subnet(s.Address, 24);
            var occ = Occupied.Keys.Where(k => NetCalc.Contains(s, k));
            if (!DhcpPlan.TryBuild(s, occ, Ip(GwBox), Ip(SelfBox), Occupied, out var p, out err) || p == null) { DhcpInfo.Text = err; return; }
            Plan = p;
            if (suggest || Ip(StartBox) == 0) Suggest(); else UpdatePool();
        }

        internal void Suggest()
        {
            if (Plan == null) { Rebuild(false); if (Plan == null) return; }
            var (a, b) = Plan.LongestVacant();
            StartBox.Text = a == 0 ? "" : Ipv4Subnet.ToIp(a); EndBox.Text = b == 0 ? "" : Ipv4Subnet.ToIp(b);
            UpdatePool();
        }

        internal void UpdatePool()
        {
            if (Plan == null) return;
            uint ps = Ip(StartBox), pe = Ip(EndBox);
            DhcpInfo.Text = $"Rete {Plan.Subnet} · {Plan.OccupiedCount} occupati · {Plan.VacantCount} liberi" + (Source.Length > 0 ? $" ({Source})" : " (nessuna scansione caricata)") +
                $" · pool {(ps == 0 ? "-" : Ipv4Subnet.ToIp(ps))} - {(pe == 0 ? "-" : Ipv4Subnet.ToIp(pe))}: {DhcpPlan.Size(ps, pe)} indirizzi";
            var w = Plan.Check(ps, pe);
            DhcpWarn.Text = w.Count == 0 ? "✔ Pool pulito: nessun IP occupato, gateway o PC dentro il pool." : "⚠ " + string.Join(" ", w);
            DhcpWarn.Foreground = w.Count == 0 ? Ui.Lime : Ui.Warn;
            DrawGrid(ps, pe);
        }

        private void DrawGrid(uint ps, uint pe)
        {
            GridPanel.Children.Clear();
            if (Plan == null) return;
            foreach (var b in Plan.Blocks)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1) };
                row.Children.Add(new TextBlock { Text = b.Label, Width = 172, FontFamily = Ui.Mono, Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center });
                int slot = (int)(b.Start & 255) % 10;
                for (int i = 0; i < slot; i++) row.Children.Add(new Border { Width = 46, Margin = new Thickness(2, 0) });
                foreach (var c in b.Cells)
                {
                    bool inPool = ps != 0 && c.Ip >= ps && c.Ip <= pe;
                    var bg = c.Kind switch { IpCellKind.Occupied => COcc, IpCellKind.Gateway => CGw, IpCellKind.Self => CSelf, IpCellKind.Network or IpCellKind.Broadcast => CNet, _ => CVacant };
                    var cell = new Border
                    {
                        Width = 46, Height = 28, Margin = new Thickness(2, 0), CornerRadius = new CornerRadius(4), Background = bg, Cursor = new Cursor(StandardCursorType.Hand),
                        BorderBrush = inPool ? Ui.Purple : Brushes.Transparent, BorderThickness = new Thickness(inPool ? 3 : 0),
                        Child = new TextBlock { Text = c.Last, Foreground = Brushes.White, FontFamily = Ui.Mono, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    };
                    var kind = c.Kind switch { IpCellKind.Occupied => "occupato", IpCellKind.Gateway => "gateway", IpCellKind.Self => "questo PC", IpCellKind.Network => "indirizzo di rete", IpCellKind.Broadcast => "broadcast", _ => "libero" };
                    ToolTip.SetTip(cell, Ipv4Subnet.ToIp(c.Ip) + " · " + kind + (c.Info.Length > 0 ? " · " + c.Info : ""));
                    var ip = c.Ip;
                    cell.PointerPressed += (o, e) => { if (_pickEnd) EndBox.Text = Ipv4Subnet.ToIp(ip); else StartBox.Text = Ipv4Subnet.ToIp(ip); _pickEnd = !_pickEnd; };
                    row.Children.Add(cell);
                }
                for (int i = slot + b.Cells.Count; i < 10; i++) row.Children.Add(new Border { Width = 46, Margin = new Thickness(2, 0) });
                row.Children.Add(new TextBlock { Text = $"  occupati {b.Occupied,2} · liberi {b.Vacant,2}", FontFamily = Ui.Mono, Foreground = b.Occupied > 0 ? Ui.Text : Ui.TextDim, VerticalAlignment = VerticalAlignment.Center });
                GridPanel.Children.Add(row);
            }
        }

        internal SimpleReport PlanReport()
        {
            var p = Plan!; uint ps = Ip(StartBox), pe = Ip(EndBox);
            var w = p.Check(ps, pe);
            var r = new SimpleReport { Title = "Piano pool DHCP", Subtitle = $"{p.Subnet} · blocchi da 10 IP" };
            r.Rows.Add(("Rete", p.Subnet + " (" + Ipv4Subnet.ToIp(p.Subnet.Mask) + ")"));
            r.Rows.Add(("Gateway", p.Gateway == 0 ? "-" : Ipv4Subnet.ToIp(p.Gateway)));
            r.Rows.Add(("IP del PC", p.Self == 0 ? "-" : Ipv4Subnet.ToIp(p.Self)));
            r.Rows.Add(("Pool DHCP", $"{(ps == 0 ? "-" : Ipv4Subnet.ToIp(ps))} - {(pe == 0 ? "-" : Ipv4Subnet.ToIp(pe))} ({DhcpPlan.Size(ps, pe)} indirizzi)"));
            r.Rows.Add(("Occupati / liberi", $"{p.OccupiedCount} / {p.VacantCount}"));
            r.Rows.Add(("Controllo", w.Count == 0 ? "nessun IP occupato, gateway o PC nel pool" : string.Join(" ", w)));
            r.Notes = "Legenda della mappa: # occupato, G gateway, P questo PC, R rete, B broadcast, D pool DHCP libero, . libero. Dati occupati: " + (Source.Length > 0 ? Source : "nessuna scansione caricata") + ".";
            r.Columns.AddRange(new[] { "Blocco", "Mappa", "Occupati", "Liberi", "IP occupati" });
            r.Table.AddRange(p.Table(ps, pe));
            return r;
        }

        internal async Task<string?> ExportPlan(string kind)
        {
            if (Plan == null) { await Dialogs.Show(_ctx.MainWindow, "Nessun piano: indica la rete e premi «Aggiorna griglia» o «Carica dall'ultima scansione».", Title, warning: true); return null; }
            if (kind != "txt") return await Exporter.Save(_ctx, PlanReport(), "piano-dhcp", kind);
            try
            {
                var path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), "piano-dhcp_" + SafeIo.Stamp(DateTime.Now, true), ".txt");
                SafeIo.WriteAllText(path, Plan.Text(Ip(StartBox), Ip(EndBox), _ctx.Data.Stamp?.Text() ?? ""), new UTF8Encoding(true));
                Exporter.Record(_ctx, "piano-dhcp", "Piano pool DHCP", new[] { Plan.Subnet.ToString() }, path);
                _ctx.Notify("Esportato TXT: " + path + " (non viene aperto automaticamente)", false);
                return path;
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
        }
    }
}
