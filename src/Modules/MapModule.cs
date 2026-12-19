// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// alpha14: «Mappa di rete». Rilevamento della subnet della scheda scelta (ping, ARP, OUI, DNS/NetBIOS/mDNS: Scanner),
    /// mappa interattiva (vista schede per stampa/PDF, vista live radiale), layout albero/stella/griglia + manuale con griglia,
    /// allinea/distribuisci, gruppi, blocco, monitoraggio con allarmi, salvataggio nella lavorazione, PNG/SVG/PDF/CSV/HTML.
    /// </summary>
    internal sealed class MapModule : INkModule, IClosingModule
    {
        public string Id => "mappa";
        public string Title => "Mappa di rete";
        public int Order => 12;
        private NkContext _ctx = null!;
        internal NetMapView View = null!;
        internal NicPicker Nic = null!;
        internal OperationBar Op = null!, MonOp = null!;
        internal ComboBox ViewBox = null!, Paper = null!, Orient = null!, AlignBox = null!;
        internal CheckBox SnapBox = null!, LabelsBox = null!, DetectBox = null!;
        internal ComboBox DetectEvery = null!;
        internal static readonly int[] DetectMinutes = { 1, 2, 5, 10, 15, 30 };
        internal DateTime? LastSweep;
        internal StackPanel LinkRows = null!;
        internal TextBlock Info = null!;
        internal StackPanel StyleBox = null!;
        internal CheckBox TipoDefault = null!, TipoCable = null!, TipoWifi = null!, ColorStd = null!, ColorAllCable = null!, ColorAllWifi = null!;
        internal WrapPanel ColorSwatches = null!;
        internal Button ResetColorsBtn = null!;
        internal Popup DevMenu = null!, LinkMenu = null!;
        internal StackPanel DevMenuBox = null!, LinkMenuBox = null!;
        internal TextBlock DevMenuTitle = null!, LinkMenuTitle = null!;
        private MapNode? _menuNode;
        private NetMap.MapLink? _menuLink;
        private bool _syncStyle, _syncLinkBtn, _syncPrintBg;
        internal Button MonBtn = null!;
        internal TextBox CidrBox = null!; internal TextBlock CidrHint = null!;
        /// <summary>v7: area strumenti a scomparsa (chiusa all'avvio) e riga compatta sempre visibile.</summary>
        internal Border ToolsPanel = null!;
        internal ToggleButton ToolsToggle = null!;
        internal ToggleButton LinkBtn = null!;
        internal ComboBox PrintBg = null!;
        internal bool ToolsOpen => ToolsPanel?.IsVisible == true;
        internal void SetToolsOpen(bool open) { if (ToolsPanel == null) return; ToolsPanel.IsVisible = open; ToolsToggle.IsChecked = open; ToolsToggle.Content = open ? "▾ Strumenti mappa" : "▸ Strumenti mappa"; if (Doc != null) Dispatcher.UIThread.Post(() => View.Fit(), DispatcherPriority.Render); }
        private CancellationTokenSource? _scan, _mon;
        private DispatcherTimer? _anim;
        internal string? LastSaved;
        public NetMapDoc? Doc => View?.Doc;

        public void Initialize(NkContext ctx) { _ctx = ctx; }
        public Task OnClosingAsync() { _scan?.Cancel(); _mon?.Cancel(); _anim?.Stop(); return Task.CompletedTask; }
        private string Stamp => _ctx.Data.Stamp?.Text() ?? "";
        private string MapsDir => Path.Combine(_ctx.ExportDir, "Mappe");

        public Control CreateView()
        {
            View = new NetMapView { Name = "mappa-vista", MinHeight = 560 };
            View.LayoutChanged += () => { RefreshTable(); };
            View.SelectionChanged += () => Describe();
            View.NewConfirmed += _ => { Describe(); View.InvalidateVisual(); };
            View.DeviceClicked += (n, pt) => ShowDeviceMenu(n, pt);
            View.LinkClicked += (l, pt) => ShowLinkMenu(l, pt);
            Nic = new NicPicker(_ctx, "mappa", "mappa");
            Op = new OperationBar(_ctx, "mappa", "rilevamento e mappa") { CustomExport = Export }; Op.Cancel = () => _scan?.Cancel(); Op.ShowStopButton = false;
            MonOp = new OperationBar(_ctx, "mappa-monitor", "monitoraggio mappa") { CustomExport = k => ExportEvents(k) }; MonOp.Cancel = () => _mon?.Cancel(); MonOp.ShowStopButton = false;

            CidrBox = Ui.Input("", 190, "vuoto = subnet della scheda"); CidrBox.Name = "mappa-subnet-manuale";
            ToolTip.SetTip(CidrBox, "Rete da rilevare in notazione CIDR (es. 192.168.20.0/24), al massimo /22 (1024 indirizzi). Serve quando la scheda e il gateway stanno su reti diverse o per rilevare un'altra VLAN raggiungibile.");
            CidrHint = new TextBlock { Name = "mappa-subnet-avviso", Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, IsVisible = false, MaxWidth = 640 };
            var scan = Ui.Btn("Rileva rete", () => _ = Discover(), true); scan.Name = "mappa-rileva";
            var stop = Ui.Btn("Ferma", () => _scan?.Cancel()); stop.Name = "mappa-ferma";
            var sample = Ui.Btn("Dati di esempio", () => { var sd = NetMap.Sample(); sd.PrintDark = _ctx.Data.MapPrintDark; Load(sd); }); sample.Name = "mappa-esempio";
            MonBtn = Ui.Btn("Avvia monitoraggio", () => ToggleMonitor()); MonBtn.Name = "mappa-monitoraggio";
            // alpha14.2: rilevazione periodica dei nuovi dispositivi durante il monitoraggio (attiva di default, ogni 5 min)
            DetectBox = Ui.Check("Rileva nuovi dispositivi", true); DetectBox.Name = "mappa-rileva-nuovi";
            ToolTip.SetTip(DetectBox, "Durante il monitoraggio, scansione leggera della subnet (ping + ARP, pochi host alla volta, dopo il giro dei ping di stato): i nuovi dispositivi compaiono in mappa con il badge NUOVO e un evento «NUOVO DISPOSITIVO».");
            DetectBox.IsCheckedChanged += (_, _) => { if (Doc != null) Doc.DetectNew = DetectBox.IsChecked == true; };
            DetectEvery = Ui.Combo(140, DetectMinutes.Select(m => (object)$"ogni {m} min").ToArray()); DetectEvery.Name = "mappa-rileva-ogni"; DetectEvery.SelectedIndex = 2;
            DetectEvery.SelectionChanged += (_, _) => { if (Doc != null && DetectEvery.SelectedIndex >= 0) Doc.DetectEveryS = DetectMinutes[DetectEvery.SelectedIndex] * 60; };
            var delAll = Ui.Btn("Elimina tutti i collegamenti", () => _ = DeleteAllLinks()); delAll.Name = "mappa-elimina-collegamenti";
            ToolTip.SetTip(delAll, "Toglie tutte le linee (anche quelle rilevate) per ripartire da zero: i dispositivi restano e si collegano a mano.");
            var confirm = Ui.Btn("Conferma nuovi", () => { if (Doc == null) return; NetMap.ConfirmNew(Doc); View.InvalidateVisual(); Describe(); }); confirm.Name = "mappa-conferma-nuovi";
            ViewBox = Ui.Combo(170, new object[] { "Vista schede", "Vista live" }); ViewBox.Name = "mappa-vista-tipo";
            ViewBox.SelectionChanged += (_, _) => { if (Doc == null) return; Doc.View = (MapView)Math.Max(0, ViewBox.SelectedIndex); View.Fit(); View.InvalidateVisual(); Animate(); };
            Button L(string t, MapLayout l, string n) { var b = Ui.Btn(t, () => { if (Doc == null) return; NetMap.AutoLayout(Doc, l); Doc.Layout = l; View.Fit(); View.InvalidateVisual(); }); b.Name = n; return b; }
            var reset = Ui.Btn("Ripristina layout", () => { if (Doc == null) return; foreach (var n in Doc.Nodes) { n.Moved = false; } NetMap.AutoLayout(Doc, Doc.Layout, all: true); View.Fit(); View.InvalidateVisual(); }); reset.Name = "mappa-ripristina";
            SnapBox = Ui.Check("Griglia", true); SnapBox.Name = "mappa-griglia"; SnapBox.IsCheckedChanged += (_, _) => { if (Doc != null) { Doc.Snap = SnapBox.IsChecked == true; View.InvalidateVisual(); } };
            LabelsBox = Ui.Check("Etichette", true); LabelsBox.Name = "mappa-etichette"; LabelsBox.IsCheckedChanged += (_, _) => { if (Doc != null) { Doc.Labels = LabelsBox.IsChecked == true; View.InvalidateVisual(); } };
            var fit = Ui.Btn("Adatta", () => View.Fit()); fit.Name = "mappa-adatta";
            var zin = Ui.Btn("+", () => View.ZoomBy(1.2)); var zout = Ui.Btn("−", () => View.ZoomBy(1 / 1.2));
            AlignBox = Ui.Combo(150, new object[] { "Allinea…", "a sinistra", "al centro (verticale)", "a destra", "in alto", "al centro (orizzontale)", "in basso" }); AlignBox.Name = "mappa-allinea";
            AlignBox.SelectionChanged += (_, _) => { var how = new[] { "", "left", "vcenter", "right", "top", "hcenter", "bottom" }[Math.Max(0, AlignBox.SelectedIndex)]; if (how.Length > 0 && Doc != null) { NetMap.Align(Doc, View.SelectedNodes, how); NetMap.Separate(Doc, View.SelectedNodes); View.InvalidateVisual(); } AlignBox.SelectedIndex = 0; };
            var distH = Ui.Btn("Distribuisci ↔", () => { if (Doc != null) { NetMap.Distribute(Doc, View.SelectedNodes, true); NetMap.Separate(Doc, View.SelectedNodes); View.InvalidateVisual(); } }); distH.Name = "mappa-distribuisci-o";
            var distV = Ui.Btn("Distribuisci ↕", () => { if (Doc != null) { NetMap.Distribute(Doc, View.SelectedNodes, false); NetMap.Separate(Doc, View.SelectedNodes); View.InvalidateVisual(); } }); distV.Name = "mappa-distribuisci-v";
            var lockB = Ui.Btn("Blocca / sblocca", () => { var s = View.SelectedNodes; if (s.Count == 0) return; bool to = !s.All(n => n.Locked); foreach (var n in s) n.Locked = to; View.InvalidateVisual(); Describe(); }); lockB.Name = "mappa-blocca";
            var group = Ui.Btn("Raggruppa…", async () =>
            {
                var s = View.SelectedNodes; if (Doc == null || s.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Selezionare prima i nodi (Ctrl+clic o rettangolo).", Title); return; }
                var (ok, name, _) = await Dialogs.Prompt(_ctx.MainWindow, "Gruppo", "Nome della zona / piano / armadio (es. «Piano 1», «Rack A»):", false);
                if (!ok || string.IsNullOrWhiteSpace(name)) return; NetMap.AddGroup(Doc, TechStamp.Clean(name, 40), s); View.InvalidateVisual();
            }); group.Name = "mappa-gruppo";
            var ungroup = Ui.Btn("Togli dai gruppi", () => { if (Doc == null) return; var ips = View.Selected.ToHashSet(); foreach (var g in Doc.Groups) g.Members.RemoveAll(ips.Contains); Doc.Groups.RemoveAll(g => g.Members.Count == 0); View.InvalidateVisual(); }); ungroup.Name = "mappa-sgruppa";
            var save = Ui.Btn("Salva mappa", () => Save()); save.Name = "mappa-salva";
            var saveAs = Ui.Btn("Salva come…", () => _ = SaveAs()); saveAs.Name = "mappa-salva-come";
            var open = Ui.Btn("Importa mappa…", () => _ = OpenMap()); open.Name = "mappa-importa";
            Paper = Ui.Combo(80, new object[] { "A4", "A3" }); Paper.Name = "mappa-carta";
            Orient = Ui.Combo(130, new object[] { "Orizzontale", "Verticale" }); Orient.Name = "mappa-orientamento";
            var preview = Ui.Btn("Anteprima di stampa…", () => _ = Preview()); preview.Name = "mappa-anteprima";
            var png = Ui.Btn("Esporta PNG", () => _ = Picture("png")); png.Name = "mappa-png";
            var svg = Ui.Btn("Esporta SVG", () => _ = Picture("svg")); svg.Name = "mappa-svg";
            Info = new TextBlock { Name = "mappa-info", TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.TextDim, FontSize = Ui.Fs(12), Margin = new Thickness(8, 0, 0, 0) };
            var mapHint = new TextBlock { Name = "mappa-aiuto-clic", TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, FontSize = Ui.Fs(12), Margin = new Thickness(0, 0, 0, 4), Text = "Trascina un dispositivo per spostarlo. Clic su un dispositivo o su un collegamento per il menu a tendina: tipo, cablato/wireless, velocità (il colore del cavo la segue), colore a mano. «Collega dispositivi» (o «Collega a…» nel menu) crea un collegamento tra due dispositivi (il secondo collegamento di un dispositivo è un collegamento aggiuntivo, ridondante). Ogni linea, anche quella rilevata, si elimina dal suo menu; «Elimina tutti i collegamenti» riparte da zero. Salva la mappa in un file .mappa.json per importarla e modificarla in seguito." };
            StyleBox = BuildStyleBox();
            LinkRows = new StackPanel { Name = "mappa-collegamenti" };

            PrintBg = Ui.Combo(230, new object[] { "Bianco (risparmia inchiostro)", "Nero (Matrix)" }); PrintBg.Name = "mappa-sfondo-stampa";
            PrintBg.SelectedIndex = _ctx.Data.MapPrintDark ? 1 : 0;
            ToolTip.SetTip(PrintBg, "Sfondo di stampa, PDF, PNG e SVG della mappa. A schermo la mappa resta scura.");
            PrintBg.SelectionChanged += (_, _) => SetPrintBg(PrintBg.SelectedIndex == 1, fromUi: true);

            ToolsToggle = new ToggleButton { Name = "mappa-strumenti", Content = "▸ Strumenti mappa", Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 8, 0), Background = Ui.BgInput, Foreground = Ui.Text, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(ToolsToggle, "Mostra o nascondi tutti i comandi: scheda di rete, rilevamento, esporta CSV/HTML/PDF, vista e layout, selezione, collegamento, salvataggio e stampa.");
            ToolsToggle.IsCheckedChanged += (_, _) => SetToolsOpen(ToolsToggle.IsChecked == true);
            LinkBtn = new ToggleButton { Name = "mappa-collega", Content = "Collega dispositivi", Padding = new Thickness(10, 4), Margin = new Thickness(0, 0, 8, 0), Background = Ui.BgInput, Foreground = Ui.Text, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(LinkBtn, "Clic su due dispositivi per creare un collegamento tra loro. Esc annulla.");
            LinkBtn.IsCheckedChanged += (_, _) => { if (_syncLinkBtn) return; if (LinkBtn.IsChecked == true) { if (Doc != null) View.BeginLink(); else LinkBtn.IsChecked = false; } else View.CancelLink(); };
            View.LinkModeChanged += () => { _syncLinkBtn = true; LinkBtn.IsChecked = View.LinkMode; _syncLinkBtn = false; };
            View.LinkPicked += (src, dst, upstream) => OnLinkPicked(src, dst, upstream);
            var scanTop = Ui.Btn("Rileva rete", () => _ = Discover(), true); scanTop.Name = "mappa-rileva-rapido";
            var fitTop = Ui.Btn("Adatta", () => View.Fit()); fitTop.Name = "mappa-adatta-rapido";
            var compact = new DockPanel { Name = "mappa-riga-compatta", LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };
            foreach (var c in new Control[] { ToolsToggle, scanTop, LinkBtn, fitTop }) { DockPanel.SetDock(c, Dock.Left); compact.Children.Add(c); }
            compact.Children.Add(Info);

            var toolsInner = new StackPanel
            {
                Margin = new Thickness(8, 6, 8, 4),
                Children = {
                    Nic, Ui.Row(Ui.Label("Subnet manuale (CIDR)"), CidrBox, CidrHint), Ui.Row(scan, stop, sample, MonBtn, DetectBox, DetectEvery, confirm),
                    Ui.Row(Ui.Label("Vista"), ViewBox, Ui.Label("Layout"), L("Albero", MapLayout.Tree, "mappa-albero"), L("Stella", MapLayout.Star, "mappa-stella"), L("Griglia", MapLayout.Grid, "mappa-a-griglia"), reset, SnapBox, LabelsBox, fit, zin, zout),
                    Ui.Row(Ui.Label("Collegamenti"), delAll, Ui.Label("Clic su una linea: tipo, colore, elimina")),
                    Ui.Row(Ui.Label("Selezione"), AlignBox, distH, distV, lockB, group, ungroup),
                    Ui.Row(save, saveAs, open, Ui.Label("Stampa"), Paper, Orient, Ui.Label("Sfondo stampa"), PrintBg, preview, png, svg), mapHint, StyleBox,
                }
            };
            ToolsPanel = new Border { Name = "mappa-strumenti-pannello", IsVisible = false, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 0, 6), Child = new ScrollViewer { MaxHeight = 320, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = toolsInner } };
            var top = new StackPanel { Children = { compact, Op, ToolsPanel } };
            var table = new StackPanel { Children = { Ui.Title("Collegamenti tra apparati"), new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, MaxHeight = 220, Content = LinkRows }, MonOp } };
            var mapBorder = new Border { BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = View, Margin = new Thickness(0, 4, 0, 8) };
            BuildMenus();
            var mapHost = new Panel { Name = "mappa-tela" };
            mapHost.Children.Add(mapBorder);
            mapHost.Children.Add(DevMenu);
            mapHost.Children.Add(LinkMenu);
            var root = new Grid { Name = "mappa-radice", Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,*,Auto") };
            Grid.SetRow(top, 0); Grid.SetRow(mapHost, 1); Grid.SetRow(table, 2); root.Children.Add(top); root.Children.Add(mapHost); root.Children.Add(table);
            Load(TryLoadJobMap() ?? null);
            _ctx.JobChanged += () => Dispatcher.UIThread.Post(() => { var d = TryLoadJobMap(); if (d != null) Load(d); });
            return new Border { Name = "mappa-scorri", Child = root };
        }

        internal void Load(NetMapDoc? d)
        {
            if (d == null) { View.Doc = null; RefreshTable(); Describe(); return; }
            if (d.Stamp.Length == 0) d.Stamp = Stamp;
            CloseMenus();
            View.Doc = d; ViewBox.SelectedIndex = (int)d.View; SnapBox.IsChecked = d.Snap; LabelsBox.IsChecked = d.Labels;
            _syncPrintBg = true; PrintBg.SelectedIndex = d.PrintDark ? 1 : 0; _syncPrintBg = false;
            DetectBox.IsChecked = d.DetectNew; var dm = Array.IndexOf(DetectMinutes, Math.Max(1, d.DetectEveryS / 60)); DetectEvery.SelectedIndex = dm >= 0 ? dm : 2; LastSweep = null;
            RefreshTable(); Describe(); Animate();
        }

        private void Animate()
        {
            _anim ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => { if (Doc?.View == MapView.Live && View.IsEffectivelyVisible) { View.Phase = (View.Phase + 0.8) % 1000; View.InvalidateVisual(); } });
            if (Doc?.View == MapView.Live) _anim.Start(); else _anim.Stop();
        }

        internal void Describe()
        {
            if (Doc == null) { Info.Text = "Nessuna mappa. «Rileva rete» esamina la subnet della scheda scelta (ping, ARP, produttore dal MAC, nomi DNS/NetBIOS/mDNS)."; return; }
            var up = Doc.Nodes.Count(n => n.State == MapState.Up); var down = Doc.Nodes.Count(n => n.State == MapState.Down); var slow = Doc.Nodes.Count(n => n.State == MapState.Slow);
            var sel = View.SelectedNodes;
            var nw = Doc.Nodes.Count(n => n.IsNew);
            Info.Text = $"{Doc.Nodes.Count} apparati · {up} attivi · {slow} lenti · {down} irraggiungibili{(nw > 0 ? $" · {nw} NUOVI (clic sulla scheda o «Conferma nuovi»)" : "")} · subnet {Doc.Subnet} · scheda {Doc.Adapter}" +
                (sel.Count > 0 ? $" · selezionati {sel.Count}{(sel.Any(n => n.Locked) ? " (bloccati: " + sel.Count(n => n.Locked) + ")" : "")}" : "") +
                (LastSaved != null ? " · salvata in " + LastSaved : "");
            SyncStyle();
        }

        internal void RefreshTable()
        {
            LinkRows.Children.Clear();
            if (Doc == null) return;
            var widths = new double[] { 300, 170, 90, 90, 150 };
            Control Row(IList<string> cells, bool head)
            {
                var g = new StackPanel { Orientation = Orientation.Horizontal };
                for (int i = 0; i < cells.Count; i++) g.Children.Add(new TextBlock { Text = cells[i], Width = widths[Math.Min(i, widths.Length - 1)], TextWrapping = TextWrapping.Wrap, FontWeight = head ? FontWeight.SemiBold : FontWeight.Normal, Foreground = head ? Ui.Lime : Ui.Text, FontSize = Ui.Fs(12), Margin = new Thickness(0, 1, 8, 1) });
                return g;
            }
            LinkRows.Children.Add(Row(NetMap.LinkHeader, true));
            var rows = NetMap.LinkTable(Doc);
            string All() => string.Join("\n", new[] { string.Join("\t", NetMap.LinkHeader) }.Concat(rows.Select(x => string.Join("\t", x))));
            foreach (var r in rows)
            {
                var row = Row(r, false); var cells = r;
                CopyMenus.Attach(row, () => new[] { ("Copia riga (tabulazioni)", string.Join("\t", cells)), ("Copia collegamento: " + cells[0], cells[0]), ("Copia tutta la tabella", All()) });
                LinkRows.Children.Add(row);
            }
            if (rows.Count == 0) LinkRows.Children.Add(new TextBlock { Text = "Nessun collegamento tra apparati di rete (router/switch/AP) noto.", Foreground = Ui.TextDim, FontSize = Ui.Fs(12) });
        }

        private List<MapNode> StyleTargets()
        {
            if (Doc == null) return new List<MapNode>();
            return View.SelectedNodes.Where(n => Doc.Up(n) != null).ToList();
        }

        private StackPanel BuildStyleBox()
        {
            TipoDefault = Ui.Check("predefinito (grigio tratteggiato)"); TipoDefault.Name = "mappa-tipo-predefinito";
            TipoCable = Ui.Check("cablato"); TipoCable.Name = "mappa-tipo-cablato";
            TipoWifi = Ui.Check("wireless"); TipoWifi.Name = "mappa-tipo-wireless";
            TipoDefault.IsCheckedChanged += (_, _) => { if (TipoDefault.IsChecked == true) ApplyTipo(LinkMedium.Unknown); };
            TipoCable.IsCheckedChanged += (_, _) => { if (TipoCable.IsChecked == true) ApplyTipo(LinkMedium.Cable); };
            TipoWifi.IsCheckedChanged += (_, _) => { if (TipoWifi.IsChecked == true) ApplyTipo(LinkMedium.Wifi); };
            ColorStd = Ui.Check("colore standard", true); ColorStd.Name = "mappa-colore-standard";
            ColorStd.IsCheckedChanged += (_, _) => { if (ColorStd.IsChecked == true) ApplyColor(""); };
            ColorAllCable = Ui.Check("applica a tutti i cablati"); ColorAllCable.Name = "mappa-colore-tutti-cavo";
            ColorAllWifi = Ui.Check("applica a tutti i wireless"); ColorAllWifi.Name = "mappa-colore-tutti-wifi";
            ResetColorsBtn = Ui.Btn("Ripristina colori standard", ResetColors); ResetColorsBtn.Name = "mappa-colori-standard";
            ColorSwatches = new WrapPanel { Name = "mappa-colori", Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            foreach (var p in NetMap.ColorPalette)
            {
                var hex = p.Hex; var name = p.Name;
                var b = new Button
                {
                    Name = "mappa-colore-" + name.ToLowerInvariant(), Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 4),
                    Background = new SolidColorBrush(Color.Parse(hex)), BorderBrush = Ui.Border, BorderThickness = new Thickness(1),
                };
                ToolTip.SetTip(b, name + " (" + hex + ")");
                b.Click += (_, _) => ApplyColor(hex);
                ColorSwatches.Children.Add(b);
            }
            var box = new StackPanel { Name = "mappa-collegamento", Margin = new Thickness(0, 2, 0, 6) };
            box.Children.Add(Ui.Title("Collegamento"));
            box.Children.Add(new TextBlock { Name = "mappa-collegamento-aiuto", TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, FontSize = Ui.Fs(12), Text = "Seleziona un host (non il gateway) per impostare tipo e colore del collegamento verso l'apparato a monte. Se non cambi nulla tutti i collegamenti restano grigi tratteggiati; impostando il tipo: cablato blu continuo (o il colore della velocità), wireless viola tratteggiato." });
            box.Children.Add(Ui.Row(Ui.Label("Tipo"), TipoDefault, TipoCable, TipoWifi));
            box.Children.Add(Ui.Row(Ui.Label("Colore"), ColorStd, ColorSwatches));
            box.Children.Add(Ui.Row(ColorAllCable, ColorAllWifi, ResetColorsBtn));
            return box;
        }

        private void SyncStyle()
        {
            _syncStyle = true;
            try
            {
                var t = StyleTargets();
                var on = Doc != null && t.Count > 0;
                foreach (var c in new Control[] { ColorStd, ColorAllCable, ColorAllWifi, ColorSwatches, ResetColorsBtn })
                    c.IsEnabled = Doc != null;
                TipoDefault.IsEnabled = TipoCable.IsEnabled = TipoWifi.IsEnabled = on;
                if (!on)
                {
                    TipoDefault.IsChecked = TipoCable.IsChecked = TipoWifi.IsChecked = false;
                    ColorStd.IsChecked = true;
                    return;
                }
                var med = t.Select(n => NetMap.MediumGroup(n.Medium)).Distinct().ToList();
                TipoDefault.IsChecked = med.Count == 1 && med[0] == LinkMedium.Unknown;
                TipoCable.IsChecked = med.Count == 1 && med[0] == LinkMedium.Cable;
                TipoWifi.IsChecked = med.Count == 1 && med[0] == LinkMedium.Wifi;
                var cols = t.Select(n => (n.Color ?? "").Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                ColorStd.IsChecked = cols.Count == 1 && cols[0].Length == 0;
            }
            finally { _syncStyle = false; }
        }

        private void ApplyTipo(LinkMedium m)
        {
            if (_syncStyle || Doc == null) return;
            var t = StyleTargets(); if (t.Count == 0) return;
            foreach (var n in t) NetMap.SetLinkMedium(n, m);
            View.InvalidateVisual(); RefreshTable(); SyncStyle();
        }

        private void ApplyColor(string hex)
        {
            if (_syncStyle || Doc == null) return;
            hex = NetMap.NormHex(hex);
            if (ColorAllCable.IsChecked == true)
            {
                NetMap.SetTypeColor(Doc, LinkMedium.Cable, hex);
                foreach (var n in Doc.Nodes.Where(n => NetMap.MediumGroup(n.Medium) == LinkMedium.Cable)) n.Color = "";
            }
            if (ColorAllWifi.IsChecked == true)
            {
                NetMap.SetTypeColor(Doc, LinkMedium.Wifi, hex);
                foreach (var n in Doc.Nodes.Where(n => NetMap.Wifi(n.Medium))) n.Color = "";
            }
            var t = StyleTargets();
            if (t.Count > 0 && ColorAllCable.IsChecked != true && ColorAllWifi.IsChecked != true)
                foreach (var n in t) NetMap.SetLinkColor(n, hex);
            View.InvalidateVisual(); RefreshTable(); SyncStyle();
        }

        private void ResetColors()
        {
            if (Doc == null) return;
            NetMap.ResetColors(Doc);
            ColorAllCable.IsChecked = ColorAllWifi.IsChecked = false;
            View.InvalidateVisual(); RefreshTable(); SyncStyle();
        }

        private Popup MakeMenuPopup(Control child, string name) => new Popup
        {
            Name = name, Placement = PlacementMode.Pointer, PlacementTarget = View, IsLightDismissEnabled = true,
            Child = new Border
            {
                Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8), Child = child, MaxWidth = 340,
            }
        };

        private void BuildMenus()
        {
            DevMenuTitle = new TextBlock { Name = "mappa-menu-dispositivo-titolo", Text = "Tipo di dispositivo", Foreground = Ui.Lime, FontSize = Ui.Fs(14), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
            DevMenuBox = new StackPanel { Name = "mappa-menu-dispositivo-elenco" };
            var dev = new StackPanel { Name = "mappa-menu-dispositivo", Width = 260 };
            dev.Children.Add(DevMenuTitle);
            dev.Children.Add(new ScrollViewer { Name = "mappa-menu-dispositivo-scorri", MaxHeight = 560, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = DevMenuBox });
            DevMenu = MakeMenuPopup(dev, "mappa-menu-dispositivo-popup");

            LinkMenuTitle = new TextBlock { Name = "mappa-menu-collegamento-titolo", Text = "Collegamento", Foreground = Ui.Lime, FontSize = Ui.Fs(14), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
            LinkMenuBox = new StackPanel { Name = "mappa-menu-collegamento-elenco" };
            var link = new StackPanel { Name = "mappa-menu-collegamento", Width = 300 };
            link.Children.Add(LinkMenuTitle);
            link.Children.Add(LinkMenuBox);
            LinkMenu = MakeMenuPopup(link, "mappa-menu-collegamento-popup");
        }

        internal void ShowDeviceMenu(MapNode n, Point _)
        {
            if (Doc == null) return;
            LinkMenu.IsOpen = false;
            _menuNode = n;
            var who = n.Name.Length > 0 ? n.Name : n.IpText;
            DevMenuTitle.Text = "Tipo di dispositivo";
            DevMenuBox.Children.Clear();
            DevMenuBox.Children.Add(new TextBlock { Text = who + (n.IsGateway ? " · gateway" : ""), Foreground = Ui.TextDim, FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            foreach (var k in NetMap.AllKinds)
            {
                var kind = k;
                var b = new Button
                {
                    Name = "mappa-menu-kind-" + k, Content = NetMap.KindText(k), HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4), Margin = new Thickness(0, 0, 0, 2),
                    Background = n.Kind == k ? Ui.Purple : Ui.BgInput, Foreground = Ui.Text, BorderThickness = new Thickness(0),
                };
                b.Click += (_, _) => ApplyKind(kind);
                DevMenuBox.Children.Add(b);
            }
            DevMenuBox.Children.Add(Ui.Label("Copia"));
            MenuAction(DevMenuBox, "mappa-menu-copia-ip", "Copia IP: " + n.IpText, () => { CopyMenus.Copy(View, n.IpText); });
            if (n.Mac.Length > 0) MenuAction(DevMenuBox, "mappa-menu-copia-mac", "Copia MAC: " + n.Mac, () => { CopyMenus.Copy(View, n.Mac); });
            if (n.Label.Length > 0) MenuAction(DevMenuBox, "mappa-menu-copia-nome", "Copia nome: " + n.Label, () => { CopyMenus.Copy(View, n.Label); });
            DevMenuBox.Children.Add(Ui.Label("Collegamenti"));
            MenuAction(DevMenuBox, "mappa-menu-collega-a", "Collega a…", () => { CloseMenus(); View.BeginLink(n); });
            if (NetMap.Links(Doc).Any(x => x.From == n || x.To == n)) MenuAction(DevMenuBox, "mappa-menu-dev-rimuovi-collegamento", "Elimina i collegamenti di questo dispositivo", () => { RemoveLinkOf(n); });
            DevMenu.IsOpen = true;
        }

        internal void ShowLinkMenu(NetMap.MapLink l, Point _)
        {
            if (Doc == null) return;
            DevMenu.IsOpen = false;
            var n = l.Style; _menuLink = l;
            LinkMenuTitle.Text = "Collegamento";
            LinkMenuBox.Children.Clear();
            LinkMenuBox.Children.Add(new TextBlock { Text = NetMap.Short(l.From) + " ↔ " + NetMap.Short(l.To) + (l.Extra != null ? " · collegamento aggiuntivo (ridondante)" : ""), Foreground = Ui.TextDim, FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
            LinkMenuBox.Children.Add(Ui.Label("Tipo"));
            var g = NetMap.MediumGroup(n.Medium);
            void TipoBtn(string name, string text, LinkMedium m)
            {
                var on = g == NetMap.MediumGroup(m);
                var b = new Button
                {
                    Name = name, Content = text, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4), Margin = new Thickness(0, 0, 0, 2),
                    Background = on ? Ui.Purple : Ui.BgInput, Foreground = Ui.Text, BorderThickness = new Thickness(0),
                };
                b.Click += (_, _) => ApplyLinkTipo(m);
                LinkMenuBox.Children.Add(b);
            }
            TipoBtn("mappa-menu-tipo-predefinito", "predefinito (grigio tratteggiato)", LinkMedium.Unknown);
            TipoBtn("mappa-menu-tipo-cablato", "cablato", LinkMedium.Cable);
            TipoBtn("mappa-menu-tipo-wireless", "wireless", LinkMedium.Wifi);
            if (g == LinkMedium.Cable)
            {
                LinkMenuBox.Children.Add(Ui.Label("Velocità"));
                var cur = NetMap.SpeedBucket(n.SpeedMbps);
                void VelBtn(string name, string text, int mbps)
                {
                    var on = cur == (mbps <= 0 ? 0 : NetMap.SpeedBucket(mbps));
                    var b = new Button
                    {
                        Name = name, Content = text, HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 4), Margin = new Thickness(0, 0, 0, 2),
                        Background = on ? Ui.Purple : Ui.BgInput, Foreground = Ui.Text, BorderThickness = new Thickness(0),
                    };
                    b.Click += (_, _) => ApplyLinkVelocita(mbps);
                    LinkMenuBox.Children.Add(b);
                }
                VelBtn("mappa-menu-velocita-nessuna", "non specificata (blu standard)", 0);
                foreach (var pal in NetMap.SpeedPalette)
                    VelBtn("mappa-menu-velocita-" + pal.Label.Replace(",", "").Replace(".", "").ToLowerInvariant(), pal.Label, pal.Mbps);
            }
            LinkMenuBox.Children.Add(Ui.Label("Colore"));
            var stdOn = (n.Color ?? "").Trim().Length == 0;
            var std = new Button
            {
                Name = "mappa-menu-colore-standard", Content = g == LinkMedium.Cable ? "colore dalla velocità (o standard)" : "colore standard",
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4), Margin = new Thickness(0, 0, 0, 6),
                Background = stdOn ? Ui.Purple : Ui.BgInput, Foreground = Ui.Text, BorderThickness = new Thickness(0),
            };
            std.Click += (_, _) => ApplyLinkColore("");
            LinkMenuBox.Children.Add(std);
            var sw = new WrapPanel { Name = "mappa-menu-colori", Orientation = Orientation.Horizontal };
            foreach (var pal in NetMap.ColorPalette)
            {
                var hex = pal.Hex; var name = pal.Name;
                var b = new Button
                {
                    Name = "mappa-menu-colore-" + name.ToLowerInvariant(), Width = 26, Height = 26, Padding = new Thickness(0), Margin = new Thickness(0, 0, 6, 4),
                    Background = new SolidColorBrush(Color.Parse(hex)), BorderBrush = Ui.Border, BorderThickness = new Thickness(1),
                };
                ToolTip.SetTip(b, name + " (" + hex + ")");
                b.Click += (_, _) => ApplyLinkColore(hex);
                sw.Children.Add(b);
            }
            LinkMenuBox.Children.Add(sw);
            LinkMenuBox.Children.Add(Ui.Label("Collegamento a mano"));
            if (l.Extra == null) MenuAction(LinkMenuBox, "mappa-menu-cambia-monte", "Cambia apparato a monte…", () => { CloseMenus(); View.BeginLink(l.To, upstream: true); });
            LinkMenuBox.Children.Add(Ui.Label("Elimina"));
            MenuAction(LinkMenuBox, "mappa-menu-elimina-collegamento", "Elimina questo collegamento", () => DeleteLink(l));
            LinkMenu.IsOpen = true;
        }

        private void MenuAction(StackPanel host, string name, string text, Action act)
        {
            var b = new Button
            {
                Name = name, Content = text, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4), Margin = new Thickness(0, 0, 0, 2), Background = Ui.BgInput, Foreground = Ui.Text, BorderThickness = new Thickness(0),
            };
            b.Click += (_, _) => act(); host.Children.Add(b);
        }

        /// <summary>Elimina i collegamenti di un dispositivo (verso monte e aggiuntivi): resta senza linee, non torna al gateway.</summary>
        internal void RemoveLinkOf(MapNode n)
        {
            if (Doc == null) return;
            int k = NetMap.DeleteLinksOf(Doc, n);
            if (k > 0) _ctx.Notify($"Eliminati {k} collegamenti di {NetMap.Short(n)}: il dispositivo resta senza linee.", false);
            CloseMenus(); View.InvalidateVisual(); RefreshTable(); Describe();
        }
        /// <summary>Elimina una linea qualunque (anche rilevata): il dispositivo a valle resta scollegato.</summary>
        internal void DeleteLink(NetMap.MapLink l)
        {
            if (Doc == null) return;
            if (NetMap.DeleteLink(Doc, l)) _ctx.Notify($"Collegamento {NetMap.Short(l.From)} ↔ {NetMap.Short(l.To)} eliminato" + (l.Extra == null ? ": " + NetMap.Short(l.To) + " resta senza collegamento a monte." : "."), false);
            CloseMenus(); View.InvalidateVisual(); RefreshTable(); SyncStyle(); Describe();
        }
        /// <summary>«Elimina tutti i collegamenti» (con conferma) per ripartire da zero; i dispositivi restano.</summary>
        internal async Task DeleteAllLinks(bool confirm = true)
        {
            if (Doc == null) return;
            int n = NetMap.Links(Doc).Count; if (n == 0) { _ctx.Notify("Non ci sono collegamenti da eliminare.", false); return; }
            if (confirm && await Dialogs.Show(_ctx.MainWindow, $"Eliminare tutti i {n} collegamenti della mappa? I dispositivi restano; potrai collegarli a mano. Puoi salvare prima la mappa per tenerne una copia.", Title, yesNo: true, warning: true) != DlgResult.Yes) return;
            NetMap.DeleteAllLinks(Doc);
            _ctx.Notify($"Eliminati {n} collegamenti: collega i dispositivi a mano (Collega dispositivi).", false);
            View.InvalidateVisual(); RefreshTable(); SyncStyle(); Describe();
        }

        /// <summary>Esito dei due clic della modalità «collega»: crea o sposta il collegamento (un solo apparato a monte per dispositivo).</summary>
        internal bool OnLinkPicked(MapNode src, MapNode dst, bool upstream)
        {
            if (Doc == null) return false;
            MapNode? child = null, up = null; NetMap.LinkAdd res = NetMap.LinkAdd.None;
            if (upstream) { if (NetMap.Connect(Doc, src, dst)) { child = src; up = dst; res = NetMap.LinkAdd.Replaced; } }
            else { var r = NetMap.AddLink(Doc, src, dst); res = r.result; child = r.child; up = r.up; if (res == NetMap.LinkAdd.Exists) { _ctx.Notify("I due dispositivi sono già collegati.", true); return false; } }
            if (child == null || up == null) { _ctx.Notify("Collegamento non possibile (il gateway non si collega a monte di altro e non si creano cicli).", true); return false; }
            if (res != NetMap.LinkAdd.Extra && !child.Moved && !child.Locked && Doc.Nodes.All(x => !x.NoLink || x == child || x.Moved || x.Locked)) NetMap.AutoLayout(Doc, Doc.Layout);
            _ctx.Notify($"Collegato {NetMap.Short(child)} a {NetMap.Short(up)}" + (res == NetMap.LinkAdd.Extra ? " (collegamento aggiuntivo)" : "") + ". Clic sul collegamento per tipo e colore.", false);
            View.InvalidateVisual(); RefreshTable(); Describe();
            return true;
        }

        internal void SetPrintBg(bool dark, bool fromUi = false)
        {
            if (_syncPrintBg && fromUi) return;
            _ctx.Data.MapPrintDark = dark;
            if (Doc != null) Doc.PrintDark = dark;
            if (PrintBg.SelectedIndex != (dark ? 1 : 0)) { _syncPrintBg = true; PrintBg.SelectedIndex = dark ? 1 : 0; _syncPrintBg = false; }
            if (fromUi) { try { _ctx.Save(); } catch { } }
            if (!_inPreviewBuild && PreviewWindow != null && PreviewWindow.IsVisible) _rebuildPreview?.Invoke();
        }
        private Action? _rebuildPreview; private bool _inPreviewBuild;

        internal void CloseMenus() { if (DevMenu != null) DevMenu.IsOpen = false; if (LinkMenu != null) LinkMenu.IsOpen = false; }

        private void ApplyKind(MapKind k)
        {
            if (_menuNode == null || Doc == null) return;
            NetMap.SetKind(_menuNode, k);
            CloseMenus(); View.InvalidateVisual(); RefreshTable(); Describe();
        }
        private void ApplyLinkTipo(LinkMedium m)
        {
            if (_menuLink == null || Doc == null) return;
            NetMap.SetLinkMedium(_menuLink.Style, m);
            View.InvalidateVisual(); RefreshTable(); SyncStyle(); Describe();
            ShowLinkMenu(_menuLink, default);
        }
        private void ApplyLinkVelocita(int mbps)
        {
            if (_menuLink == null || Doc == null) return;
            NetMap.SetLinkSpeed(_menuLink.Style, mbps);
            View.InvalidateVisual(); RefreshTable(); SyncStyle(); Describe();
            ShowLinkMenu(_menuLink, default);
        }
        private void ApplyLinkColore(string hex)
        {
            if (_menuLink == null || Doc == null) return;
            NetMap.SetLinkColor(_menuLink.Style, hex);
            View.InvalidateVisual(); RefreshTable(); SyncStyle(); Describe();
            ShowLinkMenu(_menuLink, default);
        }

        // ---------------------------------------------------------------- rilevamento
        internal async Task Discover()
        {
            if (_scan != null) return;
            var nic = Nic.Resolve(out var why);
            var manual = (CidrBox.Text ?? "").Trim();
            if (manual.Length == 0 && (nic == null || nic.Ip == 0 || nic.Mask == 0)) { await Dialogs.Show(_ctx.MainWindow, "Nessuna scheda valida per il rilevamento: " + why + "\nIn alternativa indicare la rete in «Subnet manuale».", Title, warning: true); return; }
            // alpha16: subnet manuale (CIDR) quando scheda e gateway stanno su reti diverse; al massimo 1024 indirizzi
            var (tnet, terr, thint) = MapTarget.Resolve(nic?.Ip ?? 0, nic?.Mask ?? 0, nic?.Gateway ?? 0, manual);
            CidrHint.Text = thint; CidrHint.IsVisible = thint.Length > 0;
            if (tnet == null) { await Dialogs.Show(_ctx.MainWindow, terr, Title, warning: true); return; }
            var net = tnet; var targets = IpRange.Expand(net.ToString());
            if (nic == null) nic = new NicCandidate { Name = "(subnet manuale)" };
            var doc = new NetMapDoc { PrintDark = _ctx.Data.MapPrintDark, Name = "Mappa " + net, Subnet = net.ToString(), Adapter = nic.Name, Gateway = nic.Gateway, Stamp = Stamp, View = (MapView)Math.Max(0, ViewBox.SelectedIndex) };
            Load(doc); Op.ClearExport(); Op.Start($"rilevamento {net} da {nic.Name}");
            _scan = new CancellationTokenSource(); var hosts = new Dictionary<uint, HostResult>();
            try
            {
                var sc = new Scanner(_ctx.Oui, ScanProfile.Quick(), new List<int> { 22, 23, 80, 443, 445, 515, 554, 631, 8291, 9100 });
                await sc.RunAsync(targets, new Progress<HostResult>(h =>
                {
                    hosts[h.Ip] = h; var n = NetMap.Merge(doc, h);
                    if (h.Ip == nic.Gateway) n.IsGateway = true;
                    if (!h.Partial) { NetMap.AutoLayout(doc, doc.Layout); View.InvalidateVisual(); }
                }), new Progress<ScanProgress>(p => Op.Report(p.Total == 0 ? 0 : 100.0 * p.Done / p.Total, $"{p.Done}/{p.Total} · {hosts.Count} apparati")), _scan.Token);
                if (doc.GatewayNode == null && nic.Gateway != 0) { var g = NetMap.Merge(doc, new HostResult { Ip = nic.Gateway }); g.IsGateway = true; g.Kind = MapKind.Router; }
                // v7: alla prima anteprima tutti i collegamenti sono grigi tratteggiati; tipo e velocità si impostano a mano dal menu.
                NetMap.AutoLayout(doc, doc.Layout, all: true); View.Fit(); RefreshTable(); Describe();
                Op.Finish($"{doc.Nodes.Count} apparati trovati", true, _scan.IsCancellationRequested);
                FileLog.Write($"Mappa di rete: {doc.Nodes.Count} apparati in {net} (scheda {nic.Name})");
                if (_ctx.Job != null) Save();
            }
            catch (Exception ex) { Op.Finish("errore: " + ex.Message, false); }
            finally { _scan = null; }
        }

        // ---------------------------------------------------------------- monitoraggio
        internal void ToggleMonitor()
        {
            if (_mon != null) { _mon.Cancel(); return; }
            if (Doc == null || Doc.Nodes.Count == 0) return;
            var d = Doc; _mon = new CancellationTokenSource(); var ct = _mon.Token;
            MonBtn.Content = "Ferma monitoraggio"; MonOp.ClearExport(); MonOp.Start($"monitoraggio ogni {d.IntervalS} s (allarme dopo {d.DownAfter} mancate risposte)" + (d.DetectNew ? $" · nuovi dispositivi ogni {Math.Max(60, d.DetectEveryS) / 60} min" : ""), true);
            _ = Task.Run(async () =>
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        var nodes = d.Nodes.ToList();
                        var res = await Task.WhenAll(nodes.Select(async n => { try { using var p = new Ping(); var r = await p.SendPingAsync(Ipv4Subnet.ToIPAddress(n.Ip), 1000); return (n, r.Status == IPStatus.Success ? (double)r.RoundtripTime : -1); } catch { return (n, -1.0); } }));
                        var now = DateTime.Now;
                        Dispatcher.UIThread.Post(() =>
                        {
                            foreach (var (n, ms) in res) { var ev = NetMap.Apply(d, n, ms, now); if (ev != null) { _ctx.Notify($"Mappa: {ev.Text}", ev.Kind == "caduta"); FileLog.Write("Mappa di rete: " + ev.Text); } }
                            View.InvalidateVisual(); RefreshTable(); Describe();
                        });
                        // alpha14.2: rilevazione dei nuovi dispositivi DOPO il giro dei ping di stato (mai in sovrapposizione), a basso carico
                        if (!ct.IsCancellationRequested && NetMap.SweepDue(d, LastSweep, DateTime.Now)) { LastSweep = DateTime.Now; try { await SweepNew(d, ct); } catch (OperationCanceledException) { } catch (Exception ex) { FileLog.Write("Mappa di rete: rilevazione nuovi non riuscita: " + ex.Message); } }
                        try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, d.IntervalS)), ct); } catch { }
                    }
                }
                finally { Dispatcher.UIThread.Post(() => { _mon = null; MonBtn.Content = "Avvia monitoraggio"; MonOp.Finish($"monitoraggio fermato · {d.Events.Count} eventi", true); if (_ctx.Job != null) Save(); }); }
            });
        }

        /// <summary>Scansione leggera della subnet della mappa: i dispositivi non ancora in mappa vengono aggiunti (badge NUOVO, evento).</summary>
        private async Task SweepNew(NetMapDoc d, CancellationToken ct)
        {
            List<uint> targets; try { targets = IpRange.Expand(d.Subnet); } catch { return; } if (targets.Count == 0 || targets.Count > 1024) return;
            var found = new List<HostResult>();
            var sc = new Scanner(_ctx.Oui, NetMap.SweepProfile(), new List<int>());
            await sc.RunAsync(targets, new Progress<HostResult>(h => { lock (found) found.Add(h); }), new Progress<ScanProgress>(_ => { }), ct);
            List<HostResult> list; lock (found) list = found.GroupBy(h => h.Ip).Select(g => g.Last()).ToList();
            var tcs = new TaskCompletionSource();
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    int added = 0;
                    foreach (var h in list)
                        if (NetMap.AddDiscovered(d, h, DateTime.Now) is { } n)
                        {
                            added++; var ev = d.Events[^1];
                            _ctx.Notify("Mappa: " + ev.Text, false); FileLog.Write("Mappa di rete: " + ev.Text);
                        }
                    if (added > 0) { View.InvalidateVisual(); RefreshTable(); Describe(); if (_ctx.Job != null) Save(); }
                }
                finally { tcs.TrySetResult(); }
            });
            await tcs.Task;
        }

        // ---------------------------------------------------------------- salvataggio nella lavorazione
        internal string? Save()
        {
            if (Doc == null) return null;
            if (!string.IsNullOrEmpty(LastSaved) && Directory.Exists(Path.GetDirectoryName(LastSaved) ?? ""))
                return SaveTo(LastSaved);
            var dir = SafeIo.EnsureDir(MapsDir);
            var stem = SafeIo.SafeName(string.IsNullOrWhiteSpace(Doc.Name) ? "mappa-rete" : Doc.Name);
            return SaveTo(Path.Combine(dir, stem + NetMap.FileExt));
        }
        internal string? SaveTo(string path)
        {
            if (Doc == null || string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                if (!path.EndsWith(NetMap.FileExt, StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    path += NetMap.FileExt;
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) SafeIo.EnsureDir(dir);
                SafeIo.WriteAllText(path, NetMap.Json(Doc), new UTF8Encoding(false));
                LastSaved = path; Describe(); return path;
            }
            catch (Exception ex) { _ctx.Notify("Mappa non salvata. " + SafeIo.Describe(ex), true); return null; }
        }
        internal string? ImportFrom(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "Il file non esiste.";
                var (d, err) = NetMap.Import(File.ReadAllText(path));
                if (d == null) return err ?? "Il file non è una mappa di rete.";
                LastSaved = path; Load(d); return null;
            }
            catch (Exception ex) { return "Il file non è una mappa di rete. " + SafeIo.Describe(ex); }
        }
        private async Task SaveAs()
        {
            if (Doc == null) { await Dialogs.Show(_ctx.MainWindow, "Nessuna mappa da salvare: «Rileva rete» o «Dati di esempio».", Title, warning: true); return; }
            var start = Directory.Exists(MapsDir) ? MapsDir : _ctx.ExportDir;
            var sf = await _ctx.MainWindow.StorageProvider.TryGetFolderFromPathAsync(start);
            var stem = SafeIo.SafeName(string.IsNullOrWhiteSpace(Doc.Name) ? "mappa-rete" : Doc.Name) + NetMap.FileExt;
            var f = await _ctx.MainWindow.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Salva mappa di rete",
                SuggestedStartLocation = sf,
                SuggestedFileName = stem,
                DefaultExtension = "mappa.json",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Mappa di rete (*.mappa.json)") { Patterns = new[] { "*.mappa.json" } },
                    new FilePickerFileType("JSON (*.json)") { Patterns = new[] { "*.json" } },
                }
            });
            var pth = f?.TryGetLocalPath(); if (pth == null) return;
            if (SaveTo(pth) != null) _ctx.Notify("Mappa salvata in " + pth, false);
        }
        private NetMapDoc? TryLoadJobMap()
        {
            try
            {
                if (_ctx.Job == null || !Directory.Exists(MapsDir)) return null;
                var f = new DirectoryInfo(MapsDir).GetFiles("*.json").OrderByDescending(x => x.LastWriteTime).FirstOrDefault();
                return f == null ? null : NetMap.Parse(File.ReadAllText(f.FullName));
            }
            catch { return null; }
        }
        private async Task OpenMap()
        {
            var start = Directory.Exists(MapsDir) ? MapsDir : _ctx.ExportDir;
            var sf = await _ctx.MainWindow.StorageProvider.TryGetFolderFromPathAsync(start);
            var f = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Importa mappa di rete",
                SuggestedStartLocation = sf,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Mappa di rete (*.mappa.json)") { Patterns = new[] { "*.mappa.json", "*.json" } },
                    new FilePickerFileType("Tutti i file") { Patterns = new[] { "*.*" } },
                }
            });
            var p = f.FirstOrDefault()?.TryGetLocalPath(); if (p == null) return;
            var err = ImportFrom(p);
            if (err != null) await Dialogs.Show(_ctx.MainWindow, err, Title, warning: true);
        }

        // ---------------------------------------------------------------- esportazioni
        internal PrintPlan Plan() => NetMapDraw.Plan(Doc!, Paper.SelectedIndex == 1 ? "A3" : "A4", Orient.SelectedIndex != 1);
        internal async Task<string?> Export(string kind)
        {
            if (Doc == null || Doc.Nodes.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessuna mappa da esportare: «Rileva rete» o «Dati di esempio».", Title, warning: true); return null; }
            var d = Doc; var stem = "mappa-di-rete_" + SafeIo.Stamp(DateTime.Now, true);
            try
            {
                string path;
                if (kind == "csv") { path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), stem, ".csv"); SafeIo.WriteAllText(path, NetMap.Csv(d), new UTF8Encoding(true)); }
                else if (kind == "pdf") { var plan = Plan(); var bytes = await Task.Run(() => NetMapDraw.Pdf(d, plan, Stamp)); path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), stem, ".pdf"); SafeIo.WriteAllBytes(path, bytes); }
                else
                {
                    var rep = new SimpleReport { Title = "Mappa di rete", Subtitle = $"{d.Subnet} · {d.Nodes.Count} apparati · scheda {d.Adapter}" };
                    rep.Images.Add(("Mappa (" + (d.View == MapView.Cards ? "vista schede" : "vista live") + ")", await Task.Run(() => NetMapDraw.Png(d, Stamp, 1.5f)), 17));
                    rep.Columns.AddRange(NetMap.LinkHeader); foreach (var r in NetMap.LinkTable(d, all: true)) rep.Table.Add(r.ToList());
                    rep.Details.AddRange(d.Nodes.OrderBy(n => n.Ip).Select(n => $"{n.IpText}  {NetMap.KindText(n.Kind)}  {n.Name}  {n.Mac}  {n.Vendor}  {NetMap.StateText(n.State)}"));
                    rep.Details.AddRange(d.Events.Select(e => $"{e.At:dd/MM HH:mm:ss} {e.Text}"));
                    return await Exporter.Save(_ctx, rep, "mappa-di-rete", kind);
                }
                Exporter.Record(_ctx, "mappa-di-rete", "Mappa di rete", new[] { $"{d.Nodes.Count} apparati", d.Subnet }, path);
                _ctx.Notify($"Esportato {kind.ToUpperInvariant()}: {path} (non viene aperto automaticamente)", false); return path;
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
        }
        private async Task<string?> ExportEvents(string kind)
        {
            if (Doc == null) return null;
            var rep = new SimpleReport { Title = "Monitoraggio mappa di rete", Subtitle = $"{Doc.Subnet} · {Doc.Events.Count} eventi" };
            rep.Columns.AddRange(new[] { "Ora", "Apparato", "Evento", "Dettaglio" }); foreach (var e in Doc.Events) rep.Table.Add(new List<string> { e.At.ToString("dd/MM/yyyy HH:mm:ss"), Ipv4Subnet.ToIp(e.Ip) + " " + e.Name, e.Kind, e.Text });
            rep.Rows.AddRange(Doc.Nodes.OrderBy(n => n.Ip).Select(n => (n.IpText + " " + n.Name, $"{NetMap.StateText(n.State)} · disponibilità {(n.UptimePct < 0 ? "—" : n.UptimePct.ToString("0.#") + "%")} · {(n.Rtt >= 0 ? n.Rtt.ToString("0") + " ms" : "—")}")));
            return await Exporter.Save(_ctx, rep, "mappa-monitoraggio", kind);
        }
        internal async Task<string?> Picture(string kind)
        {
            if (Doc == null || Doc.Nodes.Count == 0) return null; var d = Doc;
            try
            {
                var path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), "mappa-di-rete_" + SafeIo.Stamp(DateTime.Now, true), "." + kind);
                if (kind == "png") SafeIo.WriteAllBytes(path, await Task.Run(() => NetMapDraw.Png(d, Stamp)));
                else SafeIo.WriteAllText(path, await Task.Run(() => NetMapDraw.Svg(d, Stamp)), new UTF8Encoding(false));
                Exporter.Record(_ctx, "mappa-di-rete", "Mappa di rete (" + kind.ToUpperInvariant() + ")", new[] { $"{d.Nodes.Count} apparati" }, path);
                Op.ShowExport(path); _ctx.Notify($"Esportato {kind.ToUpperInvariant()}: {path}", false); return path;
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
        }

        /// <summary>Anteprima di stampa: pagine come nel PDF (mappa, eventuali riquadri con riferimenti, tabelle).</summary>
        internal Window? PreviewWindow;
        internal async Task Preview()
        {
            if (Doc == null || Doc.Nodes.Count == 0) return;
            var w = Dialogs.NewWindow(Brand.Name + " - anteprima di stampa"); PreviewWindow = w;
            var pages = new WrapPanel { Name = "anteprima-pagine" }; var info = new TextBlock { Name = "anteprima-info", Foreground = Ui.TextDim, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
            var paper = Ui.Combo(80, new object[] { "A4", "A3" }, Paper.SelectedIndex); var orient = Ui.Combo(130, new object[] { "Orizzontale", "Verticale" }, Orient.SelectedIndex);
            var bgp = Ui.Combo(230, new object[] { "Bianco (risparmia inchiostro)", "Nero (Matrix)" }, Doc.PrintDark ? 1 : 0); bgp.Name = "anteprima-sfondo";
            void Build()
            {
                Paper.SelectedIndex = paper.SelectedIndex; Orient.SelectedIndex = orient.SelectedIndex;
                if (bgp.SelectedIndex != (Doc!.PrintDark ? 1 : 0)) { _inPreviewBuild = true; try { SetPrintBg(bgp.SelectedIndex == 1, fromUi: true); } finally { _inPreviewBuild = false; } }
                var plan = Plan(); pages.Children.Clear();
                info.Text = $"{plan.Paper} {(plan.Landscape ? "orizzontale" : "verticale")} · {plan.Pages} pagine" + (plan.Tiled ? $" · mappa divisa in {plan.Tiles.Count} riquadri con riferimenti (pagina 1 = quadro d'insieme)" : " · mappa su una pagina") + $" · scala {plan.K * 100:0}%";
                for (int i = 0; i < plan.Pages; i++)
                {
                    var bytes = NetMapDraw.PagePng(Doc!, plan, i, Stamp, 1.2f);
                    using var ms = new MemoryStream(bytes);
                    pages.Children.Add(new Border { Margin = new Thickness(0, 0, 12, 12), BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Child = new Image { Source = new Bitmap(ms), Width = plan.Landscape ? 520 : 370, Stretch = Stretch.Uniform } });
                }
            }
            paper.SelectionChanged += (_, _) => Build(); orient.SelectionChanged += (_, _) => Build(); bgp.SelectionChanged += (_, _) => Build();
            _rebuildPreview = () => { if (bgp.SelectedIndex != (Doc!.PrintDark ? 1 : 0)) bgp.SelectedIndex = Doc.PrintDark ? 1 : 0; else Build(); };
            var pdf = Ui.Btn("Esporta PDF", async () => { await Op.Export("pdf"); }, true);
            var close = Ui.Btn("Chiudi", () => w.Close());
            w.Content = new DockPanel { Margin = new Thickness(14), Children = { new StackPanel { [DockPanel.DockProperty] = Dock.Top, Children = { Ui.Row(Ui.Label("Carta"), paper, Ui.Label("Orientamento"), orient, Ui.Label("Sfondo stampa"), bgp, pdf, close), info } }, new ScrollViewer { Content = pages } } };
            w.Width = 1200; w.Height = 820; Build(); Dialogs.FitToScreen(w, _ctx.MainWindow);
            if (_ctx.MainWindow.IsVisible) await w.ShowDialog(_ctx.MainWindow); else w.Show();
        }
    }
}
