// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// «Collaudo cavi/link» (0.1.0-alpha10-test): verifica prestazionale fino a 1 Gbit/s di un collegamento in rame Cat. 5/5e/6/6A/7.
    /// server di test all'altro capo: host con networKING (NKLAN1), router OpenWrt, Raspberry Pi 4 o altro server iperf3 (client iperf3
    /// integrato), oppure «Solo link» (switch, nessun throughput). Tachimetro dal vivo in stile speed test, grafici, esito con motivi,
    /// lavorazioni (elenco dei cavi provati, salvataggio automatico, riepilogo/esteso PDF, storico e confronto) e lampeggio porta.
    /// </summary>
    internal sealed partial class CableModule : INkModule, IClosingModule
    {
        static CableModule() { if (!OperatingSystem.IsWindows()) CableRunner.RunTool ??= ISinapsiNetworking.Platform.Unix.UnixTool.RunAsync; }
        public string Id => "cavo";
        public string Title => "Collaudo cavi/link";
        public int Order => 7;
        private NkContext _ctx = null!;
        private ComboBox _cat = null!, _term = null!, _nic = null!;
        private TextBox _outlet = null!;
        private TextBlock _lenWarn = null!;
        /// <summary>alpha16.10: lunghezza inserita (metri, virgola o punto), null se vuota o non valida.</summary>
        internal static double? ParseLen(string? t)
        {
            var lt = (t ?? "").Trim().Replace(',', '.');
            return lt.Length > 0 && double.TryParse(lt, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;
        }
        /// <summary>16.10: avviso breve; la norma (TIA-568 / ISO/IEC 11801) è nell'icona ⓘ accanto (<see cref="LengthNormText"/>).</summary>
        internal const string LengthWarnText = "Lunghezza oltre 90 m (limite del link permanente). Nota informativa: l'esito della prova non cambia.";
        private void UpdateLenWarn()
        {
            var v = ParseLen(_len.Text);
            _lenWarn.IsVisible = v is > 90;
            _lenWarn.Text = v is > 90 ? LengthWarnText : "";
            if (_lenWarnStrip != null) _lenWarnStrip.IsVisible = v is > 90;
        }
        private TextBox _len = null!, _label = null!, _loc = null!, _cust = null!, _notes = null!, _host = null!, _token = null!, _model = null!, _log = null!;
        private TextBlock _labelHint = null!;
        private ComboBox _mode = null!; private TextBlock _outletHint = null!; private bool _catProgrammatic;
        internal static bool LengthLike(string? t) => CableText.LengthLike(t);
        private NumericUpDown _port = null!, _secs = null!, _streams = null!, _udpRate = null!, _pings = null!, _linkSecs = null!;
        private CheckBox _bidir = null!, _udp = null!;
        private Button _start = null!, _stop = null!, _srvBtn = null!;
        private OperationBar _op = null!;
        private TextBlock _expect = null!, _liveUp = null!, _liveDown = null!, _livePing = null!, _verdict = null!, _termHelp = null!;
        private Border _verdictBox = null!;
        private StackPanel _findings = null!, _throughputPars = null!, _linkPars = null!; private Control _tokenRow = null!;
        private ResponsiveChart _chartT = null!, _chartL = null!, _chartH = null!, _chartC = null!;
        private CancellationTokenSource? _cts;
        private CableTestResult? _last, _live;
        private DispatcherTimer? _refresh;
        private readonly object _liveLock = new object();
        private double _lu, _ld, _lp = double.NaN;
        private ComboBox _scale = null!; private NumericUpDown _scaleManual = null!; private CheckBox _showAll = null!;
        private ResponsiveChart _gauge = null!; private TextBlock _scaleBox = null!;
        private DispatcherTimer? _anim;
        private string _phaseText = "";
        private double _needle, _gDown = -1, _gUp = -1, _gBoth = -1;
        private string _gActive = "idle";
        public void Initialize(NkContext ctx) { _ctx = ctx; ctx.JobChanged += () => UseJob(ctx.Job); }

        private static NumericUpDown Num(string name, int min, int max, int val, double w = 100) =>
            new NumericUpDown { Name = name, Minimum = min, Maximum = max, Value = Math.Clamp(val, min, max), Increment = 1, Width = w, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
        private static TextBlock Lbl(string t, double w = 150) => new TextBlock { Text = t, Width = w, Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };

        public static readonly string[] Categories = { "Cat. 5", "Cat. 5e", "Cat. 6", "Cat. 6A", "Cat. 7", "Non indicata" };
        public static readonly string[] Terminators = { "Host con networKING (server test)", "Router OpenWrt (iperf3)", "Raspberry Pi / SBC (iperf3)", "Altro server iperf3", "Solo link (switch, nessun server)" };

        public Control CreateView()
        {
            var p = _ctx.Data.Cable ?? new CablePrefs();
            var root = new StackPanel { Margin = new Thickness(12), Spacing = 0 };
            SessionCard();   // 16.10: controlli della lavorazione (disposti nei tre passi da BuildSteps)

            // --- cavo
            _cat = Ui.Combo(150, Categories, Math.Clamp(p.Category, 0, Categories.Length - 1)); _cat.Name = "cavo-categoria";
            _expect = Ui.Label("", true);
            _cat.SelectionChanged += (o, e) =>
            {
                FillScale(); UpdateExpect();
                // alpha16.5: la categoria usata per ultima è quella proposta la volta successiva: salvata subito, non solo all'avvio di una prova
                if (!_catProgrammatic && _cat.SelectedIndex >= 0 && _ctx.Data.Cable != null && _ctx.Data.Cable.Category != _cat.SelectedIndex) { _ctx.Data.Cable.Category = _cat.SelectedIndex; try { _ctx.Save(); } catch { } }
            };
            _scale = Ui.Combo(200, new object[] { "" }, 0); _scale.Name = "cavo-scala";
            _scaleManual = Num("cavo-scala-manuale", 10, 100000, 1000, 130); _scaleManual.IsVisible = false;
            _scale.SelectionChanged += (o, e) => { _scaleManual.IsVisible = _scale.SelectedIndex == _scale.ItemCount - 1; UpdateExpect(); };
            _scaleManual.ValueChanged += (o, e) => UpdateExpect();
            _len = Ui.Input("", 110, "es. 10"); _len.Name = "cavo-lunghezza";
            _label = Ui.Input("", 260, "es. Presa 1.03 – Ufficio"); _label.Name = "cavo-etichetta";
            _loc = Ui.Input(p.Location, 260, "es. Ufficio 2, piano terra"); _loc.Name = "cavo-ubicazione";
            _cust = Ui.Input(p.Customer, 220, "facoltativo"); _cust.Name = "cavo-cliente";
            _notes = Ui.Input("", 520, "note per il rapporto"); _notes.Name = "cavo-note";
            // alpha13: dopo ogni prova salvata il campo si svuota e qui si chiede il nome del cavo successivo
            _labelHint = new TextBlock { Name = "cavo-etichetta-avviso", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4), IsVisible = false };
            // alpha16.3: presa / punto rete separata dal nome del cavo (riepilogo della lavorazione)
            _outlet = Ui.Input("", 260, "es. Presa 1.03 – Ufficio"); _outlet.Name = "cavo-presa";
            _outletHint = new TextBlock { Name = "cavo-presa-avviso", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Warn, Margin = new Thickness(0, 0, 0, 4), IsVisible = false, Text = "Sembra una lunghezza: va nel campo «Lunghezza (m)»; all'avvio della prova viene spostata da sola." };
            _outlet.TextChanged += (o, e) => _outletHint.IsVisible = LengthLike(_outlet.Text);
            // alpha16.10: avviso informativo oltre 90 m (non cambia l'esito); 16.10: testo breve, norma nell'icona ⓘ
            _lenWarn = new TextBlock { Name = "cavo-lunghezza-avviso", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Warn, VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
            _len.TextChanged += (o, e) => UpdateLenWarn();
            _cust.IsVisible = false;   // cliente e sito: nella lavorazione

            // --- terminatore
            _term = Ui.Combo(300, Terminators, Math.Clamp(p.Terminator, 0, 4)); _term.Name = "cavo-terminatore";
            _host = Ui.Input(p.Host, 170, "IP dell'altro capo"); _host.Name = "cavo-ip";
            _port = Num("cavo-porta", 1, 65535, p.Port is > 0 and <= 65535 ? p.Port : Iperf3Client.DefaultPort, 150);
            _token = Ui.Input("", 130, "token"); _token.Name = "cavo-token";
            _model = Ui.Input(p.Model, 330, "es. GL.iNet GL-MT3000, OpenWrt 24.10"); _model.Name = "cavo-modello";
            _showAll = Ui.Check("avanzate: mostra anche schede senza fili/virtuali (prova non valida)", p.ShowAllAdapters); _showAll.Name = "cavo-tutte-schede";
            _nic = Ui.Combo(430, NicChoices(_showAll.IsChecked == true), DefaultNicIndex()); _nic.Name = "cavo-scheda";
            _nic.SelectionChanged += (o, e) => { _ = RefreshReuseAsync(); };
            _showAll.IsCheckedChanged += (o, e) => { _nic.ItemsSource = NicChoices(_showAll.IsChecked == true); _nic.SelectedIndex = DefaultNicIndex(); if (_ctx.Data.Cable != null) _ctx.Data.Cable.ShowAllAdapters = _showAll.IsChecked == true; };
            _srvBtn = Ui.Btn("Questo host come server test…", () => { _ctx.Navigate("speedtest"); try { _ctx.Module<SpeedModule>().Select(1); } catch { } }); _srvBtn.Name = "cavo-server-test";
            ToolTip.SetTip(_srvBtn, "Sull'host all'altro capo: Speed test › LAN › Avvia server temporaneo (token, porta 5299, firewall su richiesta).");
            _tokenRow = Ui.Row(Lbl("Token del server"), _token, _srvBtn);
            _termHelp = new TextBlock { Name = "cavo-guida", TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, FontSize = Ui.Fs(12.5), Margin = new Thickness(0, 2, 0, 6) };
            _term.SelectionChanged += (o, e) => UpdateTerminator(true);
            var term = new StackPanel();
            term.Children.Add(Ui.Row(Lbl("Tipo"), _term));
            term.Children.Add(Ui.Row(Lbl("IP e porta"), _host, _port, Ui.Label("iperf3: 5201 · networKING: 5299", true)));
            term.Children.Add(_tokenRow);
            term.Children.Add(Ui.Row(Lbl("Modello server di test"), _model));
            term.Children.Add(Ui.Row(Lbl("Scheda di questo host"), _nic, Ui.Btn("↻", () => { _nic.ItemsSource = NicChoices(_showAll.IsChecked == true); _nic.SelectedIndex = DefaultNicIndex(); }), _showAll));
            term.Children.Add(Ui.Row(Lbl(""), Ui.Label("Elencate per impostazione solo le schede Ethernet cablate con link attivo: con una scheda senza fili, virtuale o VPN il cavo non è nel percorso e la prova risulta «PROVA NON VALIDA».", true)));
            term.Children.Add(_termHelp);

            // --- parametri
            _secs = Num("cavo-durata", 3, 60, p.Seconds, 130); _streams = Num("cavo-flussi", 1, 8, p.Streams, 120);
            _bidir = Ui.Check("Nei due sensi insieme (full duplex, solo iperf3)", p.Bidir); _bidir.Name = "cavo-bidir";
            _udp = Ui.Check("UDP per perdita e jitter", p.Udp); _udp.Name = "cavo-udp";
            _udpRate = Num("cavo-udp-mbps", 0, 1000, p.UdpMbps, 140); ToolTip.SetTip(_udpRate, "0 = automatica: metà della velocità negoziata (500 Mbit/s a 1 Gbit/s).");
            _pings = Num("cavo-ping", 5, 200, 20, 130);
            // alpha16.4: modalità della prova cavo: «Rapido» (predefinita, ≈ 30-40 s: TCP 5 s per fase, UDP 3 s, 15 ping a riposo) o «Completo» (10 s per fase, ≈ 1 min)
            _mode = new ComboBox { Name = "cavo-modalita", ItemsSource = new[] { "Rapido · ≈ 35 s (5 s per fase)", "Completo · ≈ 1 min (10 s per fase)" }, SelectedIndex = 0, MinWidth = 260 };
            _mode.SelectionChanged += (o, e) => { bool rapid = _mode.SelectedIndex <= 0; _secs.Value = rapid ? 5 : 10; _pings.Value = rapid ? 15 : 20; };
            _secs.Value = 5; _pings.Value = 15;
            _linkSecs = Num("cavo-durata-link", 10, 900, p.LinkOnlySeconds, 140);
            _throughputPars = new StackPanel();
            _throughputPars.Children.Add(Ui.Row(Lbl("Modalità"), _mode, Ui.Label("la taratura usa almeno 8 s per fase", true)));
            _throughputPars.Children.Add(Ui.Row(Lbl("Durata di ogni fase"), _secs, Ui.Label("s", true), Lbl("Flussi TCP", 80), _streams, Lbl("Ping a riposo", 100), _pings));
            _throughputPars.Children.Add(Ui.Row(_bidir, _udp, Lbl("UDP Mbit/s (0 = auto)", 150), _udpRate));
            _linkPars = new StackPanel();
            _linkPars.Children.Add(Ui.Row(Lbl("Durata osservazione"), _linkSecs, Ui.Label("s · se indichi un IP (switch gestito o gateway): ping lungo da 1472 byte con DF, 2 al secondo", true)));
            var pars = new StackPanel(); pars.Children.Add(_throughputPars); pars.Children.Add(_linkPars);

            _start = Ui.Btn("▶ Avvia test", () => _ = Run(), true); _start.Name = "cavo-avvia";
            _stop = Ui.Btn("■ Ferma", () => _cts?.Cancel()); _stop.Name = "cavo-ferma"; _stop.IsEnabled = false;
            _op = new OperationBar(_ctx, "cavo", "collaudo cavi/link") { CustomExport = Export }; _op.Cancel = () => _cts?.Cancel(); _op.ShowStopButton = false;

            // --- risultati dal vivo
            TextBlock Big(string name, IBrush c) => new TextBlock { Name = name, Text = "—", FontSize = Ui.Fs(26), FontWeight = FontWeight.Bold, FontFamily = Ui.Mono, Foreground = c, Margin = new Thickness(0, 0, 26, 0) };
            _liveUp = Big("cavo-live-upload", UpFg); _liveDown = Big("cavo-live-download", DownFg); _livePing = Big("cavo-live-ping", new SolidColorBrush(Color.Parse("#38BDF8")));
            _gauge = new ResponsiveChart { Name = "cavo-tachimetro", Design = new Size(640, 400), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 6) };
            _scaleBox = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "cavo-scala-testo", Foreground = Ui.TextDim, FontSize = Ui.Fs(12), Margin = new Thickness(0, 0, 0, 4) };
            _verdict = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "cavo-esito", Text = "Esito: —", FontSize = Ui.Fs(20), FontWeight = FontWeight.Bold, Foreground = Ui.Text };
            _verdictBox = new Border { Background = Ui.BgInput, CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8), Margin = new Thickness(0, 6, 0, 6), Child = _verdict };
            _findings = new StackPanel { Name = "cavo-motivi" };
            ResponsiveChart Chart(string name, double h) => new ResponsiveChart { Name = name, MinChartHeight = Math.Round(h * 0.75), MaxChartHeight = Math.Round(h * 1.15), HeightRatio = name.EndsWith("throughput") || name.EndsWith("confronto") ? h / 1060.0 : h / 520.0, Margin = new Thickness(0, 0, 6, 6) };
            _chartT = Chart("cavo-grafico-throughput", 250); _chartL = Chart("cavo-grafico-latenza", 200); _chartH = Chart("cavo-grafico-istogramma", 190); _chartC = Chart("cavo-grafico-confronto", 190);
            // 16.10: il grafico del throughput è al passo «Prova»; latenza e istogramma nei dettagli dei risultati
            var charts = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto") };
            charts.Children.Add(_chartL); Grid.SetColumn(_chartH, 1); charts.Children.Add(_chartH);
            // alpha12: finestra stretta → latenza e istogramma uno sotto l'altro
            Ui.OnNarrow(charts, 760, narrow =>
            {
                charts.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,*"); charts.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
                Grid.SetRow(_chartH, narrow ? 1 : 0); Grid.SetColumn(_chartH, narrow ? 0 : 1);
            });
            _log = Ui.Output(); _log.Height = 150; _log.Name = "cavo-registro";

            _op.CsvButton.Content = "Esporta questa prova · CSV"; _op.HtmlButton.Content = "Esporta questa prova · HTML"; _op.PdfButton.Content = "Esporta questa prova · PDF";
            ToolTip.SetTip(_op.CsvButton, "Esporta solo la prova corrente (questo cavo)."); ToolTip.SetTip(_op.HtmlButton, "Esporta solo la prova corrente (questo cavo)."); ToolTip.SetTip(_op.PdfButton, "Esporta solo la prova corrente (questo cavo).");
            var bSesSum = Ui.Btn("Esporta riepilogo lavorazione (CSV + HTML + PDF)", () => _ = SessionExportFromTest("sintetico"), true); bSesSum.Name = "cavo-lavorazione-riepilogo";
            var bSesFull = Ui.Btn("Esporta lavorazione completa (riepilogo + dettagli)", () => _ = SessionExportFromTest("completo"), true); bSesFull.Name = "cavo-lavorazione-completa";
            foreach (var b in new[] { bSesSum, bSesFull }) ToolTip.SetTip(b, "Lavorazione: tabella con tarature e tutti i cavi provati (nome, presa/punto rete, categoria, esito, TCP ↓/↑, UDP persi, latenza a riposo/sotto carico, data e ora). «Completa» aggiunge dati, grafici e registro di ogni cavo.");
            var bClient = Ui.Btn("Esporta scheda per il cliente", () => _ = SessionExportFromTest("cliente"), true); bClient.Name = "cavo-scheda-cliente";
            ToolTip.SetTip(bClient, "Scheda per il cliente (HTML + PDF, 2-3 pagine): «In parole semplici» (scopo della prova, cosa non è, significato degli esiti, esito complessivo e prese da ricontrollare) e «In termini tecnici» (metodo, taratura, prove, soglie, condizioni di misura e valori). Usa la personalizzazione dei report se impostata.");
            BuildSteps(root, term, pars, charts, bSesSum, bSesFull, bClient);
            FillScale(); UpdateExpect(); UpdateTerminator(false); RenderCharts(null); RenderGauge(null);
            ShowSession();
            Dispatcher.UIThread.Post(() => _ = ApplyReuseAsync(true), DispatcherPriority.Background);   // alpha16.5: all'avvio, con la lavorazione ripresa, applica la taratura salvata se scheda, driver e server di test coincidono
            // alpha16.1: schede della sezione: la prova singola (questa vista) e il collaudo con server di test
            var host = new TabControl { Name = "cavo-schede" };
            host.Items.Add(new TabItem { Header = "Prova cavo/link", Content = new ScrollViewer { Content = root } });
            _hostTabs = host;
            host.KeyDown += (o, e) => { if (e.Key == Avalonia.Input.Key.Escape) { if (_cts != null) { _cts.Cancel(); e.Handled = true; } else if (_exportMenu?.IsVisible == true) { _exportMenu.IsVisible = false; e.Handled = true; } } };
            var adv = new TabControl { Name = "cavo-avanzate" };
            adv.Items.Add(new TabItem { Header = "Personalizzazione report", Name = "cavo-tab-personalizzazione", Content = new ScrollViewer { Content = ReportBrandingPanel.Build(_ctx) } });
            host.Items.Add(new TabItem { Header = "Avanzate (Personalizzazione report)", Name = "cavo-tab-avanzate", Content = adv });
            host.Items.Add(new TabItem { Header = "Soglie", Name = "cavo-tab-soglie", Content = new ScrollViewer { Content = new StackPanel { Margin = new Thickness(16), Children = { CableThresholdsPanel.Build(_ctx) } } } });
            return host;
        }

        private static Control Section(string title, Control body) { var s = new StackPanel(); s.Children.Add(new TextBlock { Text = title, Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 8) }); s.Children.Add(body); return s; }
        private static Control Cap(string cap, TextBlock v) { var s = new StackPanel(); s.Children.Add(new TextBlock { Text = cap, Foreground = Ui.TextDim, FontSize = Ui.Fs(11.5) }); s.Children.Add(v); return s; }

        private List<(string name, string label, bool suitable)> _nics = new List<(string, string, bool)>();
        private List<object> NicChoices(bool all)
        {
            _nics = LinkProbe.Adapters(all);
            var l = new List<object> { "Automatica (scheda Ethernet cablata del cavo)" };
            foreach (var n in _nics) l.Add(n.label);
            return l;
        }
        /// <summary>Preseleziona l'unica scheda cablata con link attivo, se è una sola; altrimenti «Automatica».</summary>
        private int DefaultNicIndex()
        {
            var ok = _nics.Count(n => n.suitable); if (ok == 1) return 1 + _nics.FindIndex(n => n.suitable);
            if (ok > 1) // alpha14: con più schede cablate adatte, quella della rotta predefinita effettiva (stessa logica di Qualità rete)
            {
                var best = NicSelect.Read().Where(c => c.BestRoute && !c.Virtual && !c.Wireless).Select(c => c.Name).FirstOrDefault();
                var i = best == null ? -1 : _nics.FindIndex(n => n.suitable && n.name == best); if (i >= 0) return 1 + i;
            }
            return 0;
        }
        private string SelectedNic() { var i = _nic.SelectedIndex - 1; return i >= 0 && i < _nics.Count ? _nics[i].name : ""; }
        private bool SelectedNicSuitable() { var i = _nic.SelectedIndex - 1; return i < 0 || i >= _nics.Count || _nics[i].suitable; }

        private void FillScale()
        {
            var cat = (CableCategory)Math.Max(0, _cat.SelectedIndex);
            var opts = CableEvaluator.ScaleOptions(cat); var def = CableEvaluator.DefaultScale(cat);
            var items = opts.Select(o => (object)(CableEvaluator.ScaleName(o, cat) + (o == def ? " · massimo categoria" : ""))).ToList();
            items.Add("Manuale…");
            _scaleOpts = opts;
            _scale.ItemsSource = items; _scale.SelectedIndex = Math.Max(0, Array.IndexOf(opts, def));
        }
        private int[] _scaleOpts = Array.Empty<int>();
        private int SelectedScale()
        {
            var cat = (CableCategory)Math.Max(0, _cat.SelectedIndex);
            if (_scale.SelectedIndex == _scale.ItemCount - 1) return (int)(_scaleManual.Value ?? 1000);
            var i = _scale.SelectedIndex; var v = i >= 0 && i < _scaleOpts.Length ? _scaleOpts[i] : CableEvaluator.DefaultScale(cat);
            return v == CableEvaluator.DefaultScale(cat) ? 0 : v;
        }

        private void UpdateExpect()
        {
            if (_scale == null || _expect == null) return;
            var c = new CableTestConfig { Category = (CableCategory)Math.Max(0, _cat.SelectedIndex), ScaleMbps = SelectedScale() };
            var e = CableEvaluator.ExpectedLinkMbps(c); var sc = CableEvaluator.Scale(c);
            _expect.Text = (e <= 100 ? $"atteso link a {e} Mbit/s full duplex (TCP ~{SpeedMath.F(CableEvaluator.TcpReference(e), "0")} Mbit/s)" : "atteso link a 1 Gbit/s full duplex (TCP ~941 Mbit/s)")
                + $" · tachimetro 0–{SpeedGauge.Short(sc)}" + (sc > CableEvaluator.MaxSpeedMbps ? " · oltre 1 Gbit/s non misurato in questa versione" : "");
            if (_cts == null) RenderGauge(null);
        }

        internal static string TerminatorGuide(CableTerminator t) => t switch
        {
            CableTerminator.NetworkingPc => "Sull'host all'altro capo: iSINAPSi | networKING › Speed test › LAN › «Avvia server temporaneo» (porta 5299) e inserisci qui il token mostrato. Se il client non si collega, apri la porta nel firewall dal server (temporanea, UAC).",
            CableTerminator.OpenWrt => "Sul router OpenWrt (SSH): «opkg update && opkg install iperf3» (OpenWrt 24.10 e precedenti) oppure «apk add iperf3» (OpenWrt 25.x), poi «iperf3 -s» (porta 5201). Collega il cavo a una porta LAN. La CPU del router può limitare il throughput a 1 Gbit/s: se il risultato è basso senza errori sulla scheda, ripeti con un host o un Raspberry Pi 4.",
            CableTerminator.RaspberryPi4 => "Raspberry Pi 4 con Raspberry Pi OS Lite: «sudo apt update && sudo apt install iperf3» (se chiede di avviarlo come servizio, puoi rispondere Sì), poi «iperf3 -s» oppure il servizio «sudo systemctl enable --now iperf3». Ethernet Gigabit integrata, alimentatore ufficiale USB-C 5,1 V 3 A e dissipatore.",
            CableTerminator.OtherIperf3 => "Qualsiasi computer con «iperf3 -s» (porta 5201). Un client alla volta.",
            _ => "Solo link: all'altro capo c'è uno switch, nessun server di test. Si verificano velocità e duplex negoziati, stabilità del link e contatori di errore; con l'IP di uno switch gestito o del gateway anche un ping lungo con pacchetti da 1472 byte e DF. Verifica del collegamento senza misura del throughput."
        };

        private void UpdateTerminator(bool changePort)
        {
            var t = (CableTerminator)Math.Max(0, _term.SelectedIndex);
            _tokenRow.IsVisible = t == CableTerminator.NetworkingPc;
            _model.IsEnabled = t != CableTerminator.LinkOnly && t != CableTerminator.NetworkingPc || t == CableTerminator.NetworkingPc;
            _model.PlaceholderText = t switch { CableTerminator.RaspberryPi4 => "es. Raspberry Pi 4 Model B 4 GB, Raspberry Pi OS Lite", CableTerminator.NetworkingPc => "es. Notebook Dell Latitude 5440", CableTerminator.LinkOnly => "es. Switch TP-Link TL-SG108E", _ => "es. GL.iNet GL-MT3000, OpenWrt 24.10" };
            if (changePort) _port.Value = t == CableTerminator.NetworkingPc ? LanProto.DefaultPort : Iperf3Client.DefaultPort;
            _host.PlaceholderText = t == CableTerminator.LinkOnly ? "IP switch gestito o gateway (facoltativo)" : "IP dell'altro capo";
            _throughputPars.IsVisible = t != CableTerminator.LinkOnly; _linkPars.IsVisible = t == CableTerminator.LinkOnly;
            _bidir.IsEnabled = t != CableTerminator.NetworkingPc && t != CableTerminator.LinkOnly;
            _termHelp.Text = TerminatorGuide(t);
            UpdateTermRow();
        }

        internal CableTestConfig ReadConfig()
        {
            double? len = null;
            var lt = (_len.Text ?? "").Trim().Replace(',', '.');
            if (lt.Length > 0 && double.TryParse(lt, NumberStyles.Float, CultureInfo.InvariantCulture, out var lv)) len = lv;
            return new CableTestConfig
            {
                Category = (CableCategory)Math.Max(0, _cat.SelectedIndex), ScaleMbps = SelectedScale(), LengthM = len, Label = TechStamp.Clean(_label.Text, 80), Outlet = TechStamp.Clean(_outlet.Text, 80), Location = TechStamp.Clean(_loc.Text, 120), Customer = TechStamp.Clean(_cust.Text, 120), Notes = TechStamp.Clean(_notes.Text, 400),
                Terminator = (CableTerminator)Math.Max(0, _term.SelectedIndex), Host = (_host.Text ?? "").Trim(), Port = (int)(_port.Value ?? 5201), Token = _token.Text ?? "", TerminatorModel = TechStamp.Clean(_model.Text, 120), NicName = SelectedNic(),
                Seconds = (int)(_secs.Value ?? 10), Streams = (int)(_streams.Value ?? 4), Bidir = _bidir.IsChecked == true, Udp = _udp.IsChecked == true, UdpMbps = (int)(_udpRate.Value ?? 0), PingCount = (int)(_pings.Value ?? 20), LinkOnlySeconds = (int)(_linkSecs.Value ?? 60),
            };
        }

        private void SavePrefs(CableTestConfig c)
        {
            var p = _ctx.Data.Cable ??= new CablePrefs();
            p.Category = (int)c.Category; p.Terminator = (int)c.Terminator; p.Host = c.Host; p.Port = c.Port; p.Model = c.TerminatorModel; p.Seconds = c.Seconds; p.Streams = c.Streams;
            p.Bidir = c.Bidir; p.Udp = c.Udp; p.UdpMbps = c.UdpMbps; p.LinkOnlySeconds = c.LinkOnlySeconds; p.Location = c.Location; p.Customer = c.Customer;
            _ctx.Save();
        }

        /// <summary>Solo banco di prova (build MOCKUP): sostituisce la lettura della scheda (es. veth a 10 Gbit/s mostrato a 1 Gbit/s).</summary>
        internal static Func<string, string, LinkSnapshot?> LinkReader = LinkProbe.Read;

        internal async Task Run() => await Run(null);

        /// <summary>Solo test UI: sostituisce l'esecuzione reale della prova (stesso percorso: nome letto dal campo all'avvio, lavorazione attiva).</summary>
        internal Func<CableTestConfig, CancellationToken, Task<CableTestResult>>? RunnerOverride;
        internal Func<Task<bool>>? CalibrationAskOverride;   // solo test
        internal string _lastNoCalMsg = "";
        internal Func<string, Task<bool>>? NoCalAskOverride;   // solo test: riceve il testo del messaggio «manca la taratura», risponde true = esegui la taratura

        /// <summary>
        /// alpha13: nuova lavorazione o lavorazione aperta → niente stato della precedente: nome cavo/presa, note, ubicazione,
        /// ultimo risultato (export), esito mostrato, registro e pulsanti «Apri» dell'ultima esportazione.
        /// </summary>
        /// <summary>Motivo per cui il nome attuale non va bene (vuoto o già presente nella lavorazione), oppure null.</summary>
        /// <summary>Test: risposta alla scelta «Ripeti prova» (0) / «Nuovo cavo» (1) / annulla (-1) senza finestra.</summary>
        internal Func<string, Task<int>>? DuplicateAskOverride;
        private CableSessionEntry? DuplicateOf()
        {
            var name = TechStamp.Clean(_label?.Text, 80);
            return name.Length == 0 || _session == null ? null : _session.Entries.FirstOrDefault(e => string.Equals(e.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase));
        }
        internal string? LabelProblem(string? repeatId = null)
        {
            var name = TechStamp.Clean(_label?.Text, 80);
            if (name.Length == 0) return "Inserire il nome del cavo / presa da provare.";
            if (_session != null && _session.Entries.Any(e => e.Id != repeatId && string.Equals(e.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase)))
                return $"«{name}» è già nell'elenco della lavorazione: inserire un nome diverso (per rifarlo usare «Ripeti prova»).";
            return null;
        }
        private void AskLabel(string text, bool warn)
        {
            if (_labelHint is null) return;
            _labelHint.Text = text; _labelHint.Foreground = warn ? Ui.Warn : Ui.Lime; _labelHint.IsVisible = true;
            _label.Focus(); _label.SelectAll();
            if (warn) _ctx.Notify(text, true);
        }
        private void HideLabelHint() { if (_labelHint != null) _labelHint.IsVisible = false; }
        /// <summary>Dopo una prova salvata: campo nome svuotato e richiesta esplicita del cavo successivo.</summary>
        private void NextCable(string saved)
        {
            if (_label is null) return;
            _label.Text = ""; _notes.Text = "";
            AskLabel($"Prova salvata: «{saved}». Inserire il nome del cavo / presa successivo.", false);
        }
        internal string LabelHintForTest => _labelHint?.IsVisible == true ? _labelHint.Text ?? "" : "";
        internal string LabelForTest { get => _label.Text ?? ""; set => _label.Text = value; }

        private void ResetTestState()
        {
            _last = null; _liveCfg = null; _live = null; _selId = null;
            if (_label is null) return; // vista non ancora creata
            _label.Text = ""; _notes.Text = ""; _loc.Text = ""; HideLabelHint();
            _last = null; _liveCfg = null; _live = null; _selId = null;
            _findings.Children.Clear(); _log.Text = "";
            _verdict.Text = "Esito: —"; _verdict.Foreground = Ui.Text; _verdictBox.Background = Ui.BgInput;
            _op.ClearExport(); _opSes?.ClearExport();
            if (_exportDone != null) { _exportDone.IsVisible = false; _exportDonePath = null; }
            if (_step1 != null) GoStep(1);
        }

        /// <summary>Esegue la prova; repeatId = riga della lavorazione da ripetere (sostituita, conteggio prove +1).</summary>
        internal async Task Run(string? repeatId, bool calibration = false)
        {
            if (_cts != null || _blinkCts != null) return;
            if (_session == null && !await NewSession(true)) return;
            if (calibration)
            {
                if ((CableTerminator)Math.Max(0, _term.SelectedIndex) == CableTerminator.LinkOnly)
                { await Dialogs.Show(_ctx.MainWindow, "La taratura misura il throughput: scegliere un server di test (host networKING o server iperf3), non «Solo link».", Brand.Name, warning: true); return; }
                var go = CalibrationAskOverride != null ? (await CalibrationAskOverride() ? DlgResult.Yes : DlgResult.No) : await Dialogs.Show(_ctx.MainWindow, CalibrationIntro, "Test taratura", yesNo: true);
                if (go != DlgResult.Yes) return;
            }
            string reuseWhy = "";
            if (!calibration && (CableTerminator)Math.Max(0, _term.SelectedIndex) != CableTerminator.LinkOnly) reuseWhy = await ApplyReuseAsync(true);   // alpha16.5: taratura riusabile applicata, o tolta se non più valida
            // alpha16.7: le tarature si tengono per condizione di alimentazione (alimentatore / batteria): serve quella della condizione attuale
            var curPower = PowerConditions.Reader.Read().Source;
            var (pickCal, pickMis) = _session!.PickCalibration(curPower);
            if (!calibration && (pickCal == null || pickMis) && (CableTerminator)Math.Max(0, _term.SelectedIndex) != CableTerminator.LinkOnly && _noCalAsked != _session.Id + curPower)
            {
                var missing = PowerConditions.MissingText(curPower, pickCal?.PowerSource ?? "");
                var head = pickCal == null ? "Questa lavorazione non ha ancora una taratura." : "Questa lavorazione ha una taratura solo dell'altra condizione di alimentazione.";
                var msg = head + (missing.Length > 0 ? "\n" + missing : "") + (reuseWhy.Length > 0 && pickCal == null ? "\nTaratura salvata non riusabile: " + reuseWhy + "." : "") + "\n\nLa taratura (cordone corto noto buono fra questo host e il server di test) misura il tetto reale di host, scheda e server di test: i cavi vengono poi giudicati rispetto a quel tetto (conformi se almeno alla soglia: " + CableEvaluator.ThresholdsText(CableEvaluator.Current) + ").\n\nSì = esegui ora la taratura (consigliato)\nNo = " + (pickCal == null ? "prosegui senza taratura, con le soglie assolute" : "prosegui con la taratura disponibile (avvertenza «confronto non alla pari» nel rapporto)");
                _lastNoCalMsg = msg;
                var ans = NoCalAskOverride != null ? (await NoCalAskOverride(msg) ? DlgResult.Yes : DlgResult.No) : await Dialogs.Show(_ctx.MainWindow, msg, pickCal == null ? "Nessuna taratura" : "Taratura di altra condizione", yesNo: true, warning: true);
                if (ans == DlgResult.Yes) { await Run(null, true); return; }
                _noCalAsked = _session.Id + curPower;
            }
            if (!calibration && repeatId == null && DuplicateOf() is { } dup)
            {
                // alpha13: stesso nome di un cavo già provato → ripetizione marcata di quella riga oppure nuovo cavo con un altro nome (mai duplicati anonimi)
                var text = $"«{dup.Name}» è già nell'elenco della lavorazione (esito {dup.VerdictText}, ore {dup.At:HH:mm}).\n\nRipetere la prova su «{dup.Name}» (la riga viene aggiornata e segnata come ripetuta) oppure provare un nuovo cavo con un altro nome?";
                int ch = DuplicateAskOverride != null ? await DuplicateAskOverride(text) : await Dialogs.Choose(_ctx.MainWindow, text, "Cavo già provato", $"Ripeti prova su «{dup.Name}»", "Nuovo cavo");
                if (ch == 0) { HideLabelHint(); _label.Text = dup.Name; await Run(dup.Id, false); return; }
                AskLabel(ch == 1 ? "Nuovo cavo: inserire un nome diverso da «" + dup.Name + "»." : $"«{dup.Name}» è già nell'elenco: inserire un nome diverso o scegliere «Ripeti prova».", ch != 1);
                return;
            }
            if (!calibration && LabelProblem(repeatId) is { } why) { AskLabel(why, true); return; }
            if (!calibration) HideLabelHint();
            if (LengthLike(_outlet.Text) && string.IsNullOrWhiteSpace(_len.Text)) { var lm = CableText.ParseLength(_outlet.Text)!.Value; _len.Text = lm.value; _outlet.Text = ""; _ctx.Notify("«" + lm.text + "» era nel campo «Presa»: spostato in «Lunghezza (m)».", false); }
            var c = ReadConfig();
            { var ps = PowerConditions.Reader.Read(); c.PowerSource = ps.Source; c.BatteryPct = ps.BatteryPct; c.PowerPlan = ps.Plan; }   // alpha16.7: condizioni di alimentazione
            PrepareConfig(c, calibration);
            if (c.Terminator == CableTerminator.LinkOnly) c.TerminatorModel = "";   // campo disattivato in «Solo link»: non va nel rapporto
            c.Customer = TechStamp.Clean(_session!.Customer, 120);
            if (c.Location.Length == 0 && _session.Site.Trim().Length > 0) c.Location = TechStamp.Clean(_session.Site, 120);
            var errs = c.Validate();
            if (errs.Count > 0) { await Dialogs.Show(_ctx.MainWindow, string.Join("\n", errs), Brand.Name, warning: true); return; }
            if (RunnerOverride == null && !SelectedNicSuitable())
            {
                var lbl = _nic.SelectedItem as string ?? c.NicName;
                var ans = await Dialogs.Show(_ctx.MainWindow, $"La scheda scelta non è una Ethernet cablata con link attivo:\n{lbl}\n\nCon una scheda senza fili, virtuale o VPN il cavo non è nel percorso misurato: la prova risulterà «PROVA NON VALIDA» e sarà esclusa dai totali.\n\nProcedere comunque?", Brand.Name, yesNo: true, warning: true, defaultNo: true);
                if (ans != DlgResult.Yes) return;
            }
            SavePrefs(c);
            _cts = new CancellationTokenSource();
            GoStep(2); RunStarted(c);   // 16.10: passo 2 «Prova»
            _start.IsEnabled = false; _stop.IsEnabled = true; _log.Text = ""; _findings.Children.Clear();
            _verdict.Text = "Esito: in corso…"; _verdict.Foreground = Ui.Text; _verdictBox.Background = Ui.BgInput;
            _liveUp.Text = _liveDown.Text = _livePing.Text = "—";
            lock (_liveLock) { _lu = 0; _ld = 0; _lp = double.NaN; }
            _needle = 0; _gDown = _gUp = _gBoth = -1; _gActive = "ping"; _phaseText = "avvio"; _liveCfg = c;
            _op.Start(c.Terminator == CableTerminator.LinkOnly ? "verifica del link" : "avvio");
            var runner = new CableRunner { ReadLink = LinkReader, ClientVersion = "iSINAPSi-networKING-" + Brand.Version };
            runner.Progress = (pct, ph) => Dispatcher.UIThread.Post(() => { _phaseText = ph; if (_op.Running) _op.Report(pct, ph); });
            runner.Log = line => Dispatcher.UIThread.Post(() => { _log.Text += line + "\n"; _log.CaretIndex = _log.Text.Length; });
            runner.Sample = (s, t, v) => { lock (_liveLock) { if (s == "up") _lu = v; else if (s == "down") _ld = v; else _lp = v; } };
            runner.Started = r => { lock (_liveLock) _live = r; };
            _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _refresh.Tick += (o, e) => LiveTick();
            _refresh.Start();
            _anim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _anim.Tick += (o, e) => AnimTick();
            _anim.Start();
            try
            {
                await WifiBeforeAsync(c);   // alpha16.7: Wi-Fi sospeso solo se richiesto; altrimenti solo un'informazione
                PerfBefore(c);   // alpha16.8: massime prestazioni, se richiesto
                CondLog(c);
                var r = RunnerOverride != null ? await RunnerOverride(c, _cts.Token) : await Task.Run(() => runner.RunAsync(c, _cts.Token));
                _anim?.Stop(); _anim = null;
                Show(r);
                if (calibration)
                {
                    var t = AddCalibration(r);
                    _op.Finish(t.CalibrationStatus, ok: t.UsableBaseline, interrupted: r.Interrupted);
                    _ctx.Notify("Test taratura: " + t.CalibrationStatus + (t.UsableBaseline ? $" · ↓ {SpeedMath.F(t.TcpDown, "0")} ↑ {SpeedMath.F(t.TcpUp, "0")} Mbit/s" : ""), !t.UsableBaseline || t.Anomalies.Count > 0);
                }
                else
                {
                    AddToSession(r, repeatId);
                    if (_session != null) NextCable(r.Config.Label);
                    _op.Finish(CableEvaluator.VerdictText(r.Verdict), ok: !r.Interrupted, interrupted: r.Interrupted);
                    _ctx.Notify("Collaudo cavi/link: " + r.Config.Label + " · " + CableEvaluator.VerdictText(r.Verdict) + (_session != null ? " · lavorazione «" + _session.JobName + "»" : ""), r.Verdict is not (CableVerdict.Conforme or CableVerdict.LinkOk));
                }
            }
            catch (Exception ex)
            {
                var m = (ex.InnerException ?? ex).Message;
                _verdict.Text = "Prova non riuscita: " + m; _verdict.Foreground = Ui.Warn;
                _log.Text += m + "\n";
                Diag.Write("Collaudo cavi/link", ex);
                _op.Finish("prova non riuscita", ok: false);
            }
            finally
            {
                await WifiAfterAsync();   // alpha16.7: riattiva esattamente le schede sospese (anche su errore o annullamento)
                PerfAfter();   // alpha16.8: ripristina la modalità energetica precedente
                _anim?.Stop(); _anim = null;
                _refresh?.Stop(); _refresh = null; lock (_liveLock) _live = null;
                _cts?.Dispose(); _cts = null; _liveCfg = null; _start.IsEnabled = true; _stop.IsEnabled = false; ShowCalibration();
                // alpha16.6: Show(r) avviene mentre _cts è ancora attivo, quindi il tachimetro restava quello «dal vivo» (tessere prese dai campioni al secondo):
                // dopo una taratura la tessera UPLOAD (e PING/JITTER) restava «—». A prova finita si ridisegna con i valori finali del risultato.
                if (_last != null && _last.Finished > _last.Started) { try { RenderGauge(_last); } catch (Exception ex) { Diag.Write("Tachimetro", ex); } }
                RunEnded(); GoStep(calibration ? 1 : 3);   // 16.10: a prova finita i risultati (dopo una taratura si torna a «Prepara»)
            }
        }
        private CableTestConfig? _liveCfg;

        /// <summary>Fase attuale in stile speed test, dal testo di avanzamento del runner.</summary>
        internal static string ActiveFrom(string phase)
        {
            var p = (phase ?? "").ToLowerInvariant();
            if (p.Contains("due sensi")) return "both";
            if (p.Contains("download") || p.Contains("ritorno")) return "down";
            if (p.Contains("upload") || p.Contains("andata")) return "up";
            if (p.Contains("ping") || p.Contains("lettura") || p.Contains("avvio") || p.Contains("collegamento")) return "ping";
            return "";
        }

        /// <summary>10 volte al secondo: la lancetta insegue il valore misurato (smorzata) e il tachimetro viene ridisegnato.</summary>
        private void AnimTick()
        {
            double u, d, pg; CableTestResult? r;
            lock (_liveLock) { u = _lu; d = _ld; pg = _lp; r = _live; }
            var act = ActiveFrom(_phaseText); if (act.Length > 0) _gActive = act;
            bool udp = _phaseText.Contains("UDP");
            double target = _gActive switch { "down" => d, "up" => u, "both" => u + d, _ => 0 };
            if (!udp) { if (_gActive == "down" && d > 0) _gDown = d; else if (_gActive == "up" && u > 0) _gUp = u; else if (_gActive == "both" && u + d > 0) _gBoth = u + d; }
            _needle += (target - _needle) * 0.35;
            try { RenderGauge(r, _needle, pg, udp); } catch (Exception ex) { Diag.Write("Tachimetro", ex); _anim?.Stop(); }
        }

        internal void RenderGauge(CableTestResult? r, double needle = -1, double ping = double.NaN, bool udp = false)
        {
            var c = r?.Config ?? _liveCfg ?? ReadConfig();
            GaugeState g;
            if (r != null && r.Finished > r.Started && _cts == null) g = SpeedGauge.FromCable(r);
            else
            {
                g = new GaugeState { FullScale = CableEvaluator.Scale(c), ScaleCaption = CableEvaluator.ScaleCaption(c), LinkOnly = c.Terminator == CableTerminator.LinkOnly, ShowBoth = c.Terminator != CableTerminator.LinkOnly,
                    LinkMbps = CableEvaluator.PlausibleSpeed(r?.Before?.SpeedMbps ?? 0), Value = needle, Down = _gDown, Up = _gUp, Both = _gBoth, Active = _cts == null ? "idle" : _gActive,
                    Ping = ping, Phase = _cts == null ? "pronto" : (udp ? "UDP · " : "") + (_gActive switch { "down" => "DOWNLOAD · dal server di test", "up" => "UPLOAD · verso il server di test", "both" => "ENTRAMBI · full duplex", "ping" => "PING · latenza", _ => "" }),
                    Caption = _gActive switch { "down" => "download", "up" => "upload", "both" => "upload + download", _ => "" } };
                if (r == null && _liveCfg == null) _session?.ApplyBaseline(c);
                g.BaseDown = c.BaselineDown > 0 ? c.BaselineDown : -1; g.BaseUp = c.BaselineUp > 0 ? c.BaselineUp : -1;
                g.BaseBoth = c.BaselineBidirUp + c.BaselineBidirDown > 0 ? c.BaselineBidirUp + c.BaselineBidirDown : -1;
                if (c.IsCalibration) g.Phase = "TARATURA · " + g.Phase;
                if (g.LinkOnly) g.Phase = _cts == null ? "pronto · Solo link" : "osservazione del link";
            }
            _lastGauge = g;
            _gauge.SetRenderer((w, h, sc) => ClusterGauge.Render(g, w, h, sc));
        }
        private GaugeState? _lastGauge;
        /// <summary>Solo test: stato con cui è stato disegnato il tachimetro (tessere comprese).</summary>
        internal GaugeState? LastGaugeForTest => _lastGauge;

        private void LiveTick()
        {
            double u, d, p; CableTestResult? r;
            lock (_liveLock) { u = _lu; d = _ld; p = _lp; r = _live; }
            bool lo = r?.LinkOnly == true;
            _liveUp.Text = lo ? "—" : SpeedMath.F(u, "0"); _liveDown.Text = lo ? "—" : SpeedMath.F(d, "0"); _livePing.Text = double.IsNaN(p) ? "—" : p < 0 ? "perso" : SpeedMath.F(p, "0.00");
            if (r != null) { try { RenderCharts(r); } catch (Exception ex) { Diag.Write("Grafici test cavo", ex); } }
        }

        private static Bitmap Bmp(byte[] png) { using var ms = new MemoryStream(png); return new Bitmap(ms); }

        private readonly System.Collections.Generic.Dictionary<ResponsiveChart, (double min, double max)> _chartDefaults = new();
        /// <summary>alpha16.9: altezza del pannello = altezza consigliata dal grafico (pannelli senza dati più bassi); ripristina i limiti originali quando ci sono dati.</summary>
        private void FitHeight(ResponsiveChart c, int h)
        {
            if (!_chartDefaults.TryGetValue(c, out var d)) { d = (c.MinChartHeight, c.MaxChartHeight); _chartDefaults[c] = d; }
            if (h <= CableChartsV2.EmptyH) { c.MinChartHeight = c.MaxChartHeight = h; }
            else { c.MinChartHeight = d.min; c.MaxChartHeight = d.max; }
            c.InvalidateMeasure();
        }

        private void RenderCharts(CableTestResult? r)
        {
            r ??= new CableTestResult { Config = ReadConfig() };
            CableTestResult snap;
            try { snap = Snapshot(r); } catch { return; }
            bool lo = snap.LinkOnly;
            _chartT.IsVisible = !lo; _chartC.IsVisible = !lo && snap.Phases.Any(x => x.Ran);
            if (!lo) { FitHeight(_chartT, CableChartsV2.ThroughputHeight(snap, 250)); _chartT.SetRenderer((w, h, sc) => CableChartsV2.Throughput(snap, w, h, CableCharts.Dark, sc)); }
            FitHeight(_chartL, CableChartsV2.LatencyHeight(snap, 200)); _chartL.SetRenderer((w, h, sc) => CableChartsV2.Latency(snap, w, h, CableCharts.Dark, sc));
            FitHeight(_chartH, CableChartsV2.HistogramHeight(snap, 190)); _chartH.SetRenderer((w, h, sc) => CableChartsV2.Histogram(snap, w, h, CableCharts.Dark, sc));
            if (_chartC.IsVisible) { var ch = CableChartsV2.CompareHeight(snap); _chartC.MinChartHeight = _chartC.MaxChartHeight = ch; _chartC.InvalidateMeasure(); _chartC.SetRenderer((w, h, sc) => CableChartsV2.Compare(snap, w, h, CableCharts.Dark, sc)); }
        }

        /// <summary>Copia coerente del risultato in corso (le liste crescono su altri thread).</summary>
        private static CableTestResult Snapshot(CableTestResult r)
        {
            var s = new CableTestResult { Config = r.Config, Started = r.Started, Finished = r.Finished, Before = r.Before, After = r.After, ExpectedMbps = r.ExpectedMbps, ReferenceTcpMbps = r.ReferenceTcpMbps, Verdict = r.Verdict, Findings = r.Findings };
            lock (r.PingTimeline) s.PingTimeline = r.PingTimeline.ToList();
            s.IdlePing = r.IdlePing; s.LoadPing = r.LoadPing; s.LargePing = r.LargePing;   // alpha16.9: servono ai grafici per separare ping a riposo e sotto carico
            foreach (var p in r.Phases.ToArray())
                s.Phases.Add(new PhaseResult { Key = p.Key, Title = p.Title, Udp = p.Udp, Up = p.Up, Ran = p.Ran, Mbps = p.Mbps, TargetMbps = p.TargetMbps, LostPercent = p.LostPercent, PerSecond = p.PerSecond.ToArray().ToList() });
            return s;
        }

        internal void Show(CableTestResult r)
        {
            _last = r;
            RenderCharts(r);
            try { RenderGauge(r); } catch (Exception ex) { Diag.Write("Tachimetro", ex); }
            _verdict.Text = (r.Config.IsCalibration ? "" : "Esito: ") + CableEvaluator.ResultTitle(r) + (r.Config.IsCalibration ? "  ·  tetto reale della catena host + scheda + server di test" : r.LinkOnly ? "  ·  verifica del collegamento senza misura del throughput" : "  ·  verifica prestazionale fino a 1 Gbit/s");
            _verdictBox.Background = new SolidColorBrush(Color.Parse(r.Verdict switch { CableVerdict.Conforme => "#1F3A05", CableVerdict.LinkOk => "#0B3B39", CableVerdict.DaVerificare => "#3B2A05", CableVerdict.NonValida => "#1E293B", _ => "#3F1111" }));
            _verdict.Foreground = VerdictBrush(r.Verdict);
            _findings.Children.Clear();
            foreach (var f in r.Findings)
                _findings.Children.Add(new TextBlock { Text = f.Mark + "  " + f.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3),
                    Foreground = f.Level == CableVerdict.Conforme ? Ui.Text : VerdictBrush(f.Level) });
            var up = r.Phases.FirstOrDefault(x => x.Ran && !x.Udp && !x.Bidir && x.Up); var down = r.Phases.FirstOrDefault(x => x.Ran && !x.Udp && !x.Bidir && !x.Up);
            if (up != null) _liveUp.Text = SpeedMath.F(up.Mbps, "0"); if (down != null) _liveDown.Text = SpeedMath.F(down.Mbps, "0");
            if (r.IdlePing?.Received > 0) _livePing.Text = SpeedMath.F(r.IdlePing.Median, "0.00"); else if (r.LargePing?.Received > 0) _livePing.Text = SpeedMath.F(r.LargePing.Median, "0.00");
            if (_log.Text?.Length == 0) _log.Text = string.Join("\n", r.Log);
            if (!_op.Running && _op.PercentText.Length == 0) { _op.Start("test"); _op.Finish(CableEvaluator.ResultTitle(r)); }
            UpdateResults();
        }

        internal static IBrush VerdictBrush(CableVerdict v) => v switch { CableVerdict.Conforme => Ui.Lime, CableVerdict.LinkOk => new SolidColorBrush(Color.Parse("#2DD4BF")), CableVerdict.DaVerificare => Ui.Warn, CableVerdict.NonValida => new SolidColorBrush(Color.Parse("#94A3B8")), _ => new SolidColorBrush(Color.Parse("#F87171")) };

        private async Task<string?> Export(string kind)
        {
            if (_last == null) { await Dialogs.Show(_ctx.MainWindow, "Nessun risultato da esportare: eseguire prima il test.", Brand.Name); return null; }
            var stamp = _ctx.Data.Stamp?.Text() ?? "";
            var r = _last; string path;
            try
            {
                var inSession = _session != null && _session.Folder.Length > 0;
                var folder = SafeIo.EnsureDir(inSession ? _session!.Folder : _ctx.ExportDir);
                path = !inSession ? SafeIo.FreeFile(folder, CableReport.FileStem(r), "." + kind) : SafeIo.FreeFile(folder, SafeIo.SafeName(r.Config.Label.Length > 0 ? r.Config.Label : "prova") + "_" + r.Started.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture), "." + kind);
                if (kind == "csv") SafeIo.WriteAllText(path, CableReport.Csv(r, stamp), new UTF8Encoding(true));
                else if (kind == "html") { var h = await Task.Run(() => CableReport.Html(r, stamp)); SafeIo.WriteAllText(path, h, new UTF8Encoding(false)); }
                else { var b = await Task.Run(() => CableReport.Pdf(r, stamp, PdfReport.LoadLogo())); SafeIo.WriteAllBytes(path, b); }
            }
            catch (Exception ex) { Diag.Write("Esportazione test cavo", ex); await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
            FileLog.Write("Esportato " + path);
            SaveSession();
            _ctx.Notify("Esportato " + kind.ToUpperInvariant() + ": " + path + " (non viene aperto automaticamente)", false);
            _ctx.Status("Esportato: " + path);
            return path;
        }

        // test e mockup
        internal void SetForTest(int category, int terminator, string host, int port, string model, int secs = 10)
        { _cat.SelectedIndex = category; _term.SelectedIndex = terminator; _host.Text = host; _port.Value = port; _model.Text = model; _secs.Value = secs; }
        internal OperationBar Bar => _op;
        /// <summary>Solo immagini di esempio e test: tachimetro con uno stato dato (es. a metà prova).</summary>
        internal void GaugeStateForTest(GaugeState g) => _gauge.SetRenderer((w, h, sc) => ClusterGauge.Render(g, w, h, sc));
        internal Control GaugeControl => _gauge;
        internal CableTestResult? Last => _last;

        public async Task OnClosingAsync()
        {
            try { _cts?.Cancel(); } catch { }
            await StopBlinkAsync();
            SaveSession();
        }
    }
}
