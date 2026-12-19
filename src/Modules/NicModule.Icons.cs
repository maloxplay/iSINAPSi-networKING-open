// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>16.11 · idea 13: vista a icone grandi delle schede come il vecchio pannello «Connessioni di rete» di Windows;
    /// idea 14: finestra «Proprietà IPv4» in stile Windows (applica con le stesse protezioni: anteprima, conferma, ripristino);
    /// idea 15: tutte le schede insieme (anche virtuali/VLAN) con il VLAN ID solo se il driver lo espone.</summary>
    internal sealed partial class NicModule
    {
        /// <summary>VLAN ID letti dal driver per nome scheda (null = non esposto). Usato anche dalla scansione.</summary>
        internal static readonly Dictionary<string, int?> VlanByNic = new Dictionary<string, int?>();
        internal WrapPanel Tiles = null!;
        internal CheckBox BigIcons = null!;
        private bool _vlanReading;

        internal static string KindOf(NicRow r)
        {
            var d = (r.Descrizione + " " + r.Nome).ToLowerInvariant();
            var vl = VlanByNic.TryGetValue(r.Nome, out var v) && v > 0;
            if (vl || d.Contains("vlan")) return "VLAN";
            if (ISinapsiNetworking.Net.NicSelect.IsVirtualText(r.Nome, r.Descrizione)) return "Virtuale/VPN";
            var t = r.Nic?.NetworkInterfaceType;
            if (t == NetworkInterfaceType.Wireless80211 || d.Contains("wi-fi") || d.Contains("wireless") || d.Contains("wlan")) return "Wi-Fi";
            return "Ethernet";
        }
        internal static string Glyph(string kind) => kind switch { "Wi-Fi" => "📶", "Virtuale/VPN" => "🔒", "VLAN" => "🏷", _ => "🔌" };
        internal static string VlanText(NicRow r) => VlanByNic.TryGetValue(r.Nome, out var v) ? (v.HasValue ? (v.Value == 0 ? "nessuna (0)" : v.Value.ToString()) : "non esposta") : "";

        private Control BuildTiles()
        {
            Tiles = new WrapPanel { Name = "nic-icone", Margin = new Thickness(0, 4, 0, 8) };
            BigIcons = Ui.Check("Icone grandi", true); BigIcons.Name = "nic-icone-grandi";
            BigIcons.IsCheckedChanged += (o, e) => Tiles.IsVisible = BigIcons.IsChecked == true;
            _showSysIfaces = Ui.Check("Mostra interfacce di sistema", false); _showSysIfaces.Name = "nic-mostra-sistema";
            _showSysIfaces.IsVisible = OperatingSystem.IsMacOS();
            _showSysIfaces.IsCheckedChanged += (o, e) => _ = ReloadAsync(false);
            _rows.CollectionChanged += (o, e) => RebuildTiles();
            return new StackPanel { Children = { Ui.Row(BigIcons, _showSysIfaces), Tiles } };
        }

        internal void RebuildTiles()
        {
            if (Tiles == null) return;
            Tiles.Children.Clear();
            foreach (var r in _rows.ToList())
            {
                var row = r;
                var kind = KindOf(r);
                var stCol = NicState.IsReadOnly(r.State) ? Ui.TextDim : r.Up ? Ui.Lime : Ui.Warn;
                var vlan = VlanByNic.TryGetValue(r.Nome, out var v) && v > 0 ? $" · VLAN {v}" : "";
                var tile = new Border
                {
                    Name = "nic-tile-" + r.Nome, Width = 250, Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(10), CornerRadius = new CornerRadius(8),
                    Background = Ui.BgPanel, BorderBrush = ReferenceEquals(Selected, r) ? Ui.Lime : Ui.Border, BorderThickness = new Thickness(ReferenceEquals(Selected, r) ? 2 : 1), Cursor = new Cursor(StandardCursorType.Hand),
                    Child = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("54,*"),
                        Children =
                        {
                            new TextBlock { Text = Glyph(kind), FontSize = 34, VerticalAlignment = VerticalAlignment.Center, Opacity = r.Up ? 1 : 0.45 },
                            new StackPanel
                            {
                                [Grid.ColumnProperty] = 1,
                                Children =
                                {
                                    new TextBlock { Text = r.Nome, Foreground = Ui.Text, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                                    new TextBlock { Text = r.Stato + vlan, Foreground = stCol, FontSize = Ui.Fs(12), TextTrimming = TextTrimming.CharacterEllipsis },
                                    new TextBlock { Text = r.Descrizione, Foreground = Ui.TextDim, FontSize = Ui.Fs(11), TextTrimming = TextTrimming.CharacterEllipsis },
                                    new TextBlock { Text = (r.Ipv4.Length > 0 ? r.Ipv4 : kind), Foreground = Ui.TextDim, FontSize = Ui.Fs(11), FontFamily = Ui.Mono, TextTrimming = TextTrimming.CharacterEllipsis },
                                }
                            }
                        }
                    }
                };
                ToolTip.SetTip(tile, $"{r.Nome} · {kind}\n{r.Descrizione}\nDoppio clic: stato. Tasto destro: abilita/disabilita, stato, proprietà IPv4.");
                tile.PointerPressed += (o, e) => { _grid.SelectedItem = row; RebuildTilesSoon(); };
                tile.DoubleTapped += (o, e) => { _grid.SelectedItem = row; _ = ShowStatus(row); };
                var menu = new ContextMenu();
                void Add(string text, Action a, bool enabled = true) { var mi = new MenuItem { Header = text, IsEnabled = enabled }; mi.Click += (_, _) => { _grid.SelectedItem = row; a(); }; menu.Items.Add(mi); }
                bool off = r.State == NicLinkState.Disabled;
                Add(off ? "Abilita" : "Disabilita", () => _ = SetAdmin(off));
                Add("Stato", () => _ = ShowStatus(row));
                Add("Proprietà IPv4…", () => _ = ShowIpv4Dialog(row), !NicState.IsReadOnly(r.State));
                Add("Copia dettagli", () => _ = CopyMenus.Copy(Tiles, string.Join("\n", CopyItems(row, _rows).Select(i => i.label + ": " + i.value))));
                tile.ContextMenu = menu;
                Tiles.Children.Add(tile);
            }
        }
        private Button IpPropsBtn()
        {
            var b = Ui.Btn("Proprietà IPv4…", () => { if (Selected is NicRow r && !NicState.IsReadOnly(r.State)) _ = ShowIpv4Dialog(r); }, true); b.Name = "nic-proprieta-ipv4";
            ToolTip.SetTip(b, "Finestra come «Proprietà - Protocollo Internet versione 4» di Windows: IP automatico o manuale, subnet mask, gateway, DNS preferito e alternativo. Applicazione con conferma dei comandi e ripristino.");
            return b;
        }
        private void RebuildTilesSoon() => Avalonia.Threading.Dispatcher.UIThread.Post(RebuildTiles);

        /// <summary>Legge in sottofondo il VLAN ID di tutte le schede (solo se il driver lo espone: nessun valore inventato).</summary>
        internal async Task ReadVlansAsync()
        {
            if (_vlanReading || !_ctx.Os.Nic.IsAvailable) return;
            _vlanReading = true; bool changed = false;
            try
            {
                foreach (var r in _rows.ToList())
                {
                    int? v = null; try { v = await _ctx.Os.Nic.GetVlanIdAsync(r.Nome); } catch { }
                    if (!VlanByNic.TryGetValue(r.Nome, out var old) || old != v) { VlanByNic[r.Nome] = v; changed = true; }
                }
            }
            finally { _vlanReading = false; }
            if (changed) RebuildTiles();
        }

        internal static List<(string label, string value)> StatusItems(NicRow r)
        {
            var l = new List<(string, string)> { ("Nome", r.Nome), ("Descrizione", r.Descrizione), ("Tipo", KindOf(r)), ("Stato", r.Stato), ("Velocità", r.Velocita.Length > 0 ? r.Velocita : "-") };
            try
            {
                if (r.Nic != null)
                {
                    var s = r.Nic.GetIPStatistics();
                    l.Add(("Pacchetti inviati", (s.UnicastPacketsSent + s.NonUnicastPacketsSent).ToString("N0")));
                    l.Add(("Pacchetti ricevuti", (s.UnicastPacketsReceived + s.NonUnicastPacketsReceived).ToString("N0")));
                    l.Add(("Byte inviati / ricevuti", $"{s.BytesSent:N0} / {s.BytesReceived:N0}"));
                }
            }
            catch { }
            var p = r.Current;
            l.Add(("DHCP", p.Dhcp ? "attivo" : "no (IP statico)"));
            l.Add(("Indirizzo IPv4", r.Ipv4.Length > 0 ? r.Ipv4 : "-"));
            l.Add(("Maschera", p.Mask.Length > 0 ? p.Mask : "-"));
            l.Add(("Gateway", p.Gateway.Length > 0 ? p.Gateway : "-"));
            l.Add(("DNS", string.Join(", ", new[] { p.Dns1, p.Dns2 }.Where(x => x.Length > 0)) is var d && d.Length > 0 ? d : "-"));
            l.Add(("MAC", r.Mac.Length > 0 ? r.Mac : "-"));
            var vt = VlanText(r); if (vt.Length > 0) l.Add(("VLAN ID", vt));
            return l;
        }

        internal async Task ShowStatus(NicRow r)
        {
            var w = Dialogs.NewWindow("Stato di " + r.Nome);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*") };
            int i = 0;
            foreach (var (k, v) in StatusItems(r))
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var a = new TextBlock { Text = k, Foreground = Ui.TextDim, Margin = new Thickness(0, 2) }; Grid.SetRow(a, i);
                var b = new SelectableTextBlock { Text = v, Foreground = Ui.Text, FontFamily = Ui.Mono, Margin = new Thickness(0, 2), TextWrapping = TextWrapping.Wrap }; Grid.SetRow(b, i); Grid.SetColumn(b, 1);
                g.Children.Add(a); g.Children.Add(b); i++;
            }
            var props = Ui.Btn("Proprietà IPv4…", () => { w.Close(); _ = ShowIpv4Dialog(r); }); props.IsEnabled = !NicState.IsReadOnly(r.State);
            var close = Ui.Btn("Chiudi", () => w.Close(), true); close.IsCancel = true; close.IsDefault = true;
            w.Content = new StackPanel { Margin = new Thickness(18), Children = { new TextBlock { Text = Glyph(KindOf(r)) + "  " + r.Nome, Foreground = Ui.Lime, FontSize = Ui.Fs(16), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) }, g,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0), Children = { props, close } }, CalcModule.Footer() } };
            await Dialogs.ShowWindow(w, _ctx.MainWindow);
        }

        // ---------------------------------------------------------------- idea 14: Proprietà IPv4 in stile Windows
        internal sealed class Ipv4Dlg
        {
            public RadioButton IpAuto = null!, IpManual = null!, DnsAuto = null!, DnsManual = null!;
            public TextBox Ip = null!, Mask = null!, Gw = null!, Dns1 = null!, Dns2 = null!;
            public TextBlock Err = null!;
            public Window W = null!;
        }
        internal Ipv4Dlg? LastIpv4Dlg;

        internal Ipv4Dlg BuildIpv4Dialog(NicRow r, NicProfile p)
        {
            var d = new Ipv4Dlg();
            d.W = Dialogs.NewWindow("Proprietà - Protocollo Internet versione 4 (TCP/IPv4) · " + r.Nome);
            d.IpAuto = new RadioButton { Name = "ipv4-auto", GroupName = "ipv4w-ip", Content = "Ottieni automaticamente un indirizzo IP", IsChecked = p.Dhcp };
            d.IpManual = new RadioButton { Name = "ipv4-manuale", GroupName = "ipv4w-ip", Content = "Utilizza il seguente indirizzo IP:", IsChecked = !p.Dhcp };
            d.DnsAuto = new RadioButton { Name = "ipv4-dns-auto", GroupName = "ipv4w-dns", Content = "Ottieni indirizzo server DNS automaticamente", IsChecked = p.DnsDhcp };
            d.DnsManual = new RadioButton { Name = "ipv4-dns-manuale", GroupName = "ipv4w-dns", Content = "Utilizza i seguenti indirizzi server DNS:", IsChecked = !p.DnsDhcp };
            string ip0 = p.Address.Split('/')[0];
            string m0 = p.Mask.Length > 0 ? p.Mask : p.Address.Contains('/') && int.TryParse(p.Address.Split('/')[1], out var px) && px >= 0 && px <= 32 ? Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(px)) : "";
            d.Ip = Ui.Input(ip0, 170); d.Ip.Name = "ipv4-ip"; d.Mask = Ui.Input(m0, 170); d.Mask.Name = "ipv4-maschera"; d.Gw = Ui.Input(p.Gateway, 170); d.Gw.Name = "ipv4-gateway";
            d.Dns1 = Ui.Input(p.Dns1, 170); d.Dns1.Name = "ipv4-dns1"; d.Dns2 = Ui.Input(p.Dns2, 170); d.Dns2.Name = "ipv4-dns2";
            d.Err = new TextBlock { Name = "ipv4-errore", Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap };
            void Sync()
            {
                bool man = d.IpManual.IsChecked == true;
                d.Ip.IsEnabled = d.Mask.IsEnabled = d.Gw.IsEnabled = man;
                if (man && d.DnsAuto.IsChecked == true) d.DnsManual.IsChecked = true;   // come Windows: IP statico ⇒ DNS manuali
                d.DnsAuto.IsEnabled = !man;
                d.Dns1.IsEnabled = d.Dns2.IsEnabled = d.DnsManual.IsChecked == true;
                if (d.Mask.IsEnabled && (d.Mask.Text ?? "").Length == 0 && Ipv4Subnet.TryParseIp((d.Ip.Text ?? "").Trim(), out var a)) d.Mask.Text = NetCalc.ClassOf(a) switch { 'A' => "255.0.0.0", 'B' => "255.255.0.0", _ => "255.255.255.0" };
            }
            foreach (var rb in new[] { d.IpAuto, d.IpManual, d.DnsAuto, d.DnsManual }) rb.IsCheckedChanged += (o, e) => Sync();
            d.Ip.LostFocus += (o, e) => Sync();
            Sync();
            Grid Pair(string a, TextBox b) { var g = new Grid { ColumnDefinitions = new ColumnDefinitions("230,*"), Margin = new Thickness(22, 2, 0, 2) }; var t = new TextBlock { Text = a, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Text }; Grid.SetColumn(b, 1); g.Children.Add(t); g.Children.Add(b); return g; }
            Border Group(params Control[] c) { var s = new StackPanel(); foreach (var x in c) s.Children.Add(x); return new Border { BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 6), Margin = new Thickness(0, 4), Child = s }; }
            return d;
        }

        internal string? ValidateIpv4(Ipv4Dlg d)
        {
            if (d.IpManual.IsChecked == true)
            {
                if (!Ipv4Subnet.TryParseIp((d.Ip.Text ?? "").Trim(), out var ip)) return "Indirizzo IP non valido.";
                if (!Ipv4Subnet.TryParseIp((d.Mask.Text ?? "").Trim(), out var m) || !Ipv4Subnet.TryMaskToPrefix(m, out var pfx)) return "Subnet mask non valida (deve essere contigua, es. 255.255.255.0).";
                var gw = (d.Gw.Text ?? "").Trim();
                if (gw.Length > 0) { if (!Ipv4Subnet.TryParseIp(gw, out var g)) return "Gateway predefinito non valido."; if ((g & m) != (ip & m)) return "Il gateway predefinito non è nella stessa rete dell'indirizzo IP e della subnet mask."; }
                var s = new Ipv4Subnet(ip, pfx); if (pfx <= 30 && (ip == s.Network || ip == s.Broadcast)) return "L'indirizzo IP è l'indirizzo di rete o il broadcast: scegline un altro.";
            }
            if (d.DnsManual.IsChecked == true)
            {
                foreach (var t in new[] { d.Dns1.Text, d.Dns2.Text }) { var x = (t ?? "").Trim(); if (x.Length > 0 && !Ipv4Subnet.TryParseIp(x, out _)) return "Indirizzo server DNS non valido: " + x; }
            }
            return null;
        }

        /// <summary>Copia i valori della finestra nel modulo «Configurazione rapida» (anteprima comandi aggiornata).</summary>
        internal void FillFormFromIpv4(Ipv4Dlg d)
        {
            bool man = d.IpManual.IsChecked == true;
            _ipDhcp.IsChecked = !man; _ipStatic.IsChecked = man;
            if (man) { _ip.Text = (d.Ip.Text ?? "").Trim(); _mask.Text = (d.Mask.Text ?? "").Trim(); _gw.Text = (d.Gw.Text ?? "").Trim(); }
            bool dnsMan = d.DnsManual.IsChecked == true;
            _dnsDhcp.IsChecked = !dnsMan; _dnsManual.IsChecked = dnsMan;
            if (dnsMan) { _dns1.Text = (d.Dns1.Text ?? "").Trim(); _dns2.Text = (d.Dns2.Text ?? "").Trim(); }
            Changed();
        }

        internal async Task ShowIpv4Dialog(NicRow r)
        {
            if (!ReferenceEquals(Selected, r)) { _grid.SelectedItem = r; await Task.Delay(300); }
            var d = BuildIpv4Dialog(r, FromForm()); LastIpv4Dlg = d;
            bool ok = false;
            var okB = Ui.Btn("OK", () => { var e = ValidateIpv4(d); if (e != null) { d.Err.Text = "⚠ " + e; return; } ok = true; d.W.Close(); }, true); okB.Name = "ipv4-ok"; okB.IsDefault = true; okB.MinWidth = 90;
            var cancel = Ui.Btn("Annulla", () => d.W.Close()); cancel.IsCancel = true; cancel.MinWidth = 90;
            d.W.Content = Ipv4Content(d, okB, cancel);
            await Dialogs.ShowWindow(d.W, _ctx.MainWindow);
            if (!ok) return;
            FillFormFromIpv4(d);
            PreviewNow();
            await ApplyForm();   // stesse protezioni di sempre: conferma con i comandi, salvataggio della configurazione precedente, «Ripristina»
        }

        internal Control Ipv4Content(Ipv4Dlg d, Button okB, Button cancel)
        {
            Grid Pair(string a, TextBox b) { var g = new Grid { ColumnDefinitions = new ColumnDefinitions("230,*"), Margin = new Thickness(26, 2, 0, 2) }; var t = new TextBlock { Text = a, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Text }; Grid.SetColumn(b, 1); g.Children.Add(t); g.Children.Add(b); return g; }
            Border Group(params Control[] c) { var s = new StackPanel(); foreach (var x in c) s.Children.Add(x); return new Border { BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 6), Margin = new Thickness(0, 4), Child = s }; }
            return new StackPanel
            {
                Margin = new Thickness(18), Width = 560,
                Children =
                {
                    new TextBlock { Text = "Generale", Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) },
                    new TextBlock { Text = "È possibile ottenere l'assegnazione automatica delle impostazioni IP se la rete supporta tale caratteristica. In caso contrario, sarà necessario richiedere all'amministratore di rete le impostazioni IP corrette.", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify, Foreground = Ui.TextDim, Margin = new Thickness(0, 0, 0, 8) },
                    Group(d.IpAuto, d.IpManual, Pair("Indirizzo IP:", d.Ip), Pair("Subnet mask:", d.Mask), Pair("Gateway predefinito:", d.Gw)),
                    Group(d.DnsAuto, d.DnsManual, Pair("Server DNS preferito:", d.Dns1), Pair("Server DNS alternativo:", d.Dns2)),
                    d.Err,
                    new TextBlock { Text = "Con OK i valori passano alla «Configurazione rapida»: prima dell'applicazione vengono mostrati i comandi da confermare e la configurazione attuale resta salvata per «Ripristina».", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify, Foreground = Ui.TextDim, FontSize = Ui.Fs(11), Margin = new Thickness(0, 6) },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { okB, cancel } },
                }
            };
        }
    }
}
