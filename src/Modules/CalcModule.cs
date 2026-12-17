// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>16.11 · CALCOLATORE IP (idea 11) e PIANO DHCP a blocchi di 10 IP (idee 12 e 2). Voce propria nel menu: visibile in Semplice ed Esperto.</summary>
    internal sealed partial class CalcModule : INkModule
    {
        public string Id => "calcolatore-ip";
        public string Title => "CALCOLATORE IP e DHCP";
        public int Order => 16;
        private NkContext _ctx = null!;
        public void Initialize(NkContext ctx) { _ctx = ctx; }

        internal TextBox IpBox = null!, MaskBox = null!, SplitBox = null!, CheckBox_ = null!;
        internal Slider PrefixSlider = null!;
        internal TextBlock PrefixInfo = null!, CheckOut = null!, CalcErr = null!;
        internal StackPanel ValuesPanel = null!, BitsPanel = null!;
        internal TextBox SplitOut = null!;
        internal Ipv4Subnet? Current;
        private bool _sync;

        public Control CreateView()
        {
            var nic = SafePick();
            string ip0 = nic != null && nic.Ip != 0 ? Ipv4Subnet.ToIp(nic.Ip) : "192.168.1.10";
            string m0 = nic != null && nic.Mask != 0 ? Ipv4Subnet.ToIp(nic.Mask) : "255.255.255.0";
            var calc = BuildCalc(ip0, m0);
            var dhcp = BuildDhcp(nic);
            return new ScrollViewer
            {
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Children = { Ui.TitleBox("CALCOLATORE IP e PIANO DHCP"), calc, dhcp, Footer() }
                }
            };
        }

        internal static NicCandidate? SafePick() { try { return NicSelect.Pick(NicSelect.Read()); } catch { return null; } }
        internal static TextBlock Footer() => new TextBlock { Text = "iSINAPSi · " + Brand.Powered, Foreground = Ui.TextDim, FontSize = Ui.Fs(11), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8) };
        internal static Border Note(string t) => Ui.NoteBox(t);

        // ---------------------------------------------------------------- calcolatore
        private Control BuildCalc(string ip0, string m0)
        {
            IpBox = Ui.Input(ip0, 170, "192.168.1.10"); IpBox.Name = "calc-ip";
            MaskBox = Ui.Input(m0, 170, "255.255.255.0 o /24"); MaskBox.Name = "calc-mask";
            PrefixSlider = new Slider { Name = "calc-prefix", Minimum = 0, Maximum = 32, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 420, Margin = new Thickness(0, 0, 8, 6) };
            PrefixInfo = new TextBlock { Name = "calc-prefix-info", Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            CalcErr = new TextBlock { Name = "calc-errore", Foreground = Ui.Err, TextWrapping = TextWrapping.Wrap };
            ValuesPanel = new StackPanel { Name = "calc-valori" };
            BitsPanel = new StackPanel { Name = "calc-bit", Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 8) };
            SplitBox = Ui.Input("", 70, "/26"); SplitBox.Name = "calc-dividi";
            SplitOut = Ui.Output(); SplitOut.Name = "calc-dividi-esito"; SplitOut.Height = 150;
            CheckBox_ = Ui.Input("", 170, "IP da verificare"); CheckBox_.Name = "calc-verifica";
            CheckOut = new TextBlock { Name = "calc-verifica-esito", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            IpBox.TextChanged += (o, e) => Recalc(false);
            MaskBox.TextChanged += (o, e) => Recalc(false);
            PrefixSlider.PropertyChanged += (o, e) => { if (e.Property == RangeBase.ValueProperty && !_sync) SetPrefix((int)PrefixSlider.Value); };
            CheckBox_.TextChanged += (o, e) => UpdateCheck();
            var copyAll = Ui.Btn("Copia tutti i valori", () => { if (Current != null) _ = CopyMenus.Copy(ValuesPanel, NetCalc.ValuesText(Current)); }); copyAll.Name = "calc-copia-tutto";
            var split = Ui.Btn("Dividi", () => DoSplit()); split.Name = "calc-dividi-btn";
            var legend = Ui.Row(Chip(Ui.Lime, "bit di rete"), Chip(Ui.Purple, "bit host"));
            Recalc(true);
            return Ui.Card(new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "Calcolatore di rete", Foreground = Ui.Lime, FontSize = Ui.Fs(15), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) },
                    Note("Scrivi IP e maschera (anche /24): i valori si aggiornano subito. Il cursore cambia il prefisso e mostra come cambia la sottorete. Ogni valore ha il suo pulsante «Copia» per configurare gli apparati. Calcolo locale: nessun pacchetto in rete."),
                    Ui.Row(Ui.Label("Indirizzo IP"), IpBox, Ui.Label("Maschera / CIDR"), MaskBox, copyAll),
                    Ui.Row(Ui.Label("Prefisso"), PrefixSlider, PrefixInfo),
                    new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = BitsPanel }, legend, CalcErr, ValuesPanel,
                    Ui.Row(Ui.Label("Verifica se l'IP appartiene alla rete"), CheckBox_, CheckOut),
                    Ui.Row(Ui.Label("Dividi in sottoreti /"), SplitBox, split),
                    SplitOut,
                }
            });
        }

        internal static Control Chip(IBrush b, string t) => new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 4), Children = { new Border { Width = 14, Height = 14, Background = b, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 6, 0) }, new TextBlock { Text = t, Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center } } };

        internal void SetPrefix(int p)
        {
            if (p < 0 || p > 32) return;
            _sync = true; MaskBox.Text = Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(p)) ; _sync = false;
            Recalc(false);
        }

        internal void Recalc(bool init)
        {
            var mask = (MaskBox.Text ?? "").Trim().TrimStart('/');
            var text = (IpBox.Text ?? "").Trim() + "/" + mask;
            if (!Ipv4Subnet.TryParse(text, out var s, out var err) || s == null) { CalcErr.Text = err; Current = null; ValuesPanel.Children.Clear(); return; }
            CalcErr.Text = ""; Current = s;
            _sync = true; PrefixSlider.Value = s.Prefix; _sync = false;
            PrefixInfo.Text = $"/{s.Prefix} · {NetCalc.Num(s.UsableHosts)} host · {Ipv4Subnet.ToIp(s.Mask)}";
            BitsPanel.Children.Clear();
            for (int i = 0; i < 32; i++)
            {
                if (i > 0 && i % 8 == 0) BitsPanel.Children.Add(new Border { Width = 8 });
                bool on = ((s.Address >> (31 - i)) & 1) == 1;
                BitsPanel.Children.Add(new Border { Width = 18, Height = 24, Margin = new Thickness(1), CornerRadius = new CornerRadius(3), Background = i < s.Prefix ? Ui.Lime : Ui.Purple,
                    Child = new TextBlock { Text = on ? "1" : "0", Foreground = i < s.Prefix ? Brushes.Black : Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = Ui.Mono } });
            }
            ValuesPanel.Children.Clear();
            foreach (var (label, value) in NetCalc.Values(s))
            {
                var v = value;
                var b = Ui.Btn("Copia", () => _ = CopyMenus.Copy(ValuesPanel, v)); b.Padding = new Thickness(8, 2);
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("190,*,Auto"), Margin = new Thickness(0, 1) };
                var l = new TextBlock { Text = label, Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center };
                var t = new SelectableTextBlock { Text = value, Foreground = Ui.Text, FontFamily = Ui.Mono, FontSize = Ui.Fs(14), VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(t, 1); Grid.SetColumn(b, 2);
                g.Children.Add(l); g.Children.Add(t); g.Children.Add(b);
                ValuesPanel.Children.Add(g);
            }
            UpdateCheck();
        }

        internal void UpdateCheck()
        {
            var t = (CheckBox_.Text ?? "").Trim();
            if (t.Length == 0 || Current == null) { CheckOut.Text = ""; return; }
            if (!Ipv4Subnet.TryParseIp(t, out var ip)) { CheckOut.Text = "IP non valido"; CheckOut.Foreground = Ui.Warn; return; }
            bool inn = NetCalc.Contains(Current, ip);
            string extra = inn && Current.Prefix <= 30 && (ip == Current.Network || ip == Current.Broadcast) ? " (ma è " + (ip == Current.Network ? "l'indirizzo di rete" : "il broadcast") + ": non usarlo per un apparato)" : "";
            CheckOut.Text = inn ? "✔ appartiene a " + Current + extra : "✖ NON appartiene a " + Current;
            CheckOut.Foreground = inn && extra.Length == 0 ? Ui.Lime : Ui.Warn;
        }

        internal void DoSplit()
        {
            if (Current == null) return;
            var t = (SplitBox.Text ?? "").Trim().TrimStart('/');
            if (!int.TryParse(t, out var np) || np < Current.Prefix || np > 32) { SplitOut.Text = $"Prefisso non valido: deve essere tra /{Current.Prefix} e /32."; return; }
            var list = NetCalc.Split(Current, np);
            var tot = NetCalc.SplitCount(Current, np);
            SplitOut.Text = $"{Current} diviso in {NetCalc.Num(tot)} sottoreti /{np} ({NetCalc.Num(new Ipv4Subnet(0, np).UsableHosts)} host ciascuna)" + (tot > (ulong)list.Count ? $", mostrate le prime {list.Count}" : "") + Environment.NewLine +
                string.Join(Environment.NewLine, list.Select((n, i) => NetCalc.SplitLine(n, i)));
        }
    }
}
