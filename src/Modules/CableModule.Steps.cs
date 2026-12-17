// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// 16.10 · interfaccia ridotta della prova cavo: tre passi (Prepara · Prova · Risultati) e selettore Semplice / Esperto.
    /// I controlli sono quelli di sempre (stessi nomi, stessa logica): qui cambia solo la disposizione. In «Semplice» parametri,
    /// flussi TCP e note tecniche sono nascosti ma raggiungibili dalle icone ⓘ; in «Esperto» c'è tutto come prima.
    /// L'app parte SEMPRE in «Semplice» (la modalità non viene ricordata).
    /// </summary>
    internal sealed partial class CableModule
    {
        // colori: download verde acido, upload viola (regola iSINAPSi)
        internal static readonly IBrush DownFg = new SolidColorBrush(Color.Parse("#B0FF00"));
        internal static readonly IBrush UpFg = new SolidColorBrush(Color.Parse("#6D28D9"));
        private static IBrush Hex(string h) => new SolidColorBrush(Color.Parse(h));

        /// <summary>Modalità attuale: false = Semplice (sempre all'avvio), true = Esperto.</summary>
        internal bool Expert { get; private set; }
        /// <summary>Passo attuale: 1 Prepara, 2 Prova, 3 Risultati.</summary>
        internal int Step { get; private set; } = 1;

        private TabControl? _hostTabs;
        private StackPanel _step1 = null!, _step2 = null!, _step3 = null!;
        private Grid _stepperGrid = null!;
        private Button _modeSimple = null!, _modeExpert = null!;
        private readonly List<Control> _expertOnly = new List<Control>(), _simpleOnly = new List<Control>();
        private TextBlock _sesCust = null!, _sesCount = null!; private Border _sesCustChip = null!, _sesCountChip = null!;
        private TextBlock _termRow = null!; private Border _termCard = null!; private bool _termOpen;
        private Border _calDot = null!; private TextBlock _calRowState = null!, _calRowText = null!; private Border _calDetails = null!;
        private StackPanel _calTiles = null!, _calKv = null!, _calThr = null!; private Border _calChip = null!;
        private TextBlock _readyTitle = null!, _readyHint = null!; private Button _parInfo = null!;
        private StackPanel _runCtx = null!, _phaseList = null!; private TextBlock _phaseChip = null!, _runTime = null!; private ProgressBar _runBar = null!;
        private Button _toResults = null!; private DispatcherTimer? _stepTimer; private DateTime _runT0; private double _runEst;
        private Border _verdictChip = null!; private TextBlock _verdictWord = null!, _verdictSub = null!;
        private Grid _kpi = null!; private TextBlock _resTitle = null!, _resSummary = null!;
        private Border _exportMenu = null!; private Button _exportBtn = null!;
        private StackPanel _exportDone = null!; private TextBlock _exportDoneText = null!; private string? _exportDonePath;
        private StackPanel _detailsBody = null!; private TextBlock _detailsChevron = null!;

        // ───────────────────────── mattoncini ─────────────────────────
        private static TextBlock T(string s, double size = 14, IBrush? fg = null, bool bold = false, bool wrap = false)
        {
            var t = new TextBlock { Text = s, FontSize = Ui.Fs(size - 1), Foreground = fg ?? Ui.Text, VerticalAlignment = VerticalAlignment.Center };
            if (bold) t.FontWeight = FontWeight.SemiBold;
            if (wrap) t.TextWrapping = TextWrapping.Wrap;
            return t;
        }
        private static Border Chip(TextBlock t, string bg, string fg, string border)
        {
            t.FontSize = Ui.Fs(11.5); t.FontWeight = FontWeight.SemiBold; t.Foreground = Hex(fg);
            return new Border { Background = Hex(bg), CornerRadius = new CornerRadius(11), Padding = new Thickness(9, 2), VerticalAlignment = VerticalAlignment.Center, BorderBrush = Hex(border), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0), Child = t };
        }
        private static Border Card(Control c, double pad = 14, double bottom = 10) => new Border { Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(pad), Margin = new Thickness(0, 0, 0, bottom), Child = c };
        private static Button Ghost(string text, Action click, bool danger = false)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, BorderBrush = danger ? Ui.Err : Hex("#475569"), BorderThickness = new Thickness(1), Foreground = danger ? Ui.Err : Ui.Text };
            b.Click += (o, e) => click(); return b;
        }
        private static StackPanel Inline(params Control[] c) { var s = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; foreach (var x in c) s.Children.Add(x); return s; }
        private static Control Gap(double w) => new Border { Width = w };
        private static StackPanel Field(string label, Control c, string? hint = null, Control? info = null, bool bold = false)
        {
            var lab = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            lab.Children.Add(new TextBlock { Text = label, FontSize = Ui.Fs(11.5), Foreground = bold ? Ui.Text : Ui.TextDim, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center });
            if (info != null) lab.Children.Add(info);
            var sp = new StackPanel();
            sp.Children.Add(lab);
            if (c is Layoutable l) { l.HorizontalAlignment = HorizontalAlignment.Stretch; if (c is TextBox or ComboBox) { l.Width = double.NaN; l.Margin = new Thickness(0); } }
            sp.Children.Add(c);
            if (hint != null) sp.Children.Add(new TextBlock { Text = hint, FontSize = Ui.Fs(11), Foreground = Ui.TextDim, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            return sp;
        }
        private static Grid ColGrid(string defs, params Control[] cols)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions(defs), ColumnSpacing = 14, Margin = new Thickness(0, 0, 0, 6) };
            for (int i = 0; i < cols.Length; i++) { Grid.SetColumn(cols[i], i); g.Children.Add(cols[i]); }
            return g;
        }
        /// <summary>Icona ⓘ: suggerimento al passaggio del mouse, con un clic la stessa spiegazione in una finestra.</summary>
        internal Button Info(string name, Func<string> text)
        {
            var b = new Button { Name = name, Width = 20, Height = 20, Padding = new Thickness(0), Margin = new Thickness(7, 0, 0, 0), CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center,
                Background = Hex("#1E293B"), BorderBrush = Hex("#64748B"), BorderThickness = new Thickness(1.4), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Content = new TextBlock { Text = "i", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Hex("#CBD5E1"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            b.Tag = text;
            ToolTip.SetTip(b, text());
            b.PointerEntered += (o, e) => ToolTip.SetTip(b, text());
            b.Click += (o, e) => { _ = Dialogs.Show(_ctx.MainWindow, text(), "Informazioni"); };
            return b;
        }
        /// <summary>Solo test: testo dell'icona ⓘ.</summary>
        internal static string InfoText(Button b) => b.Tag is Func<string> f ? f() : "";
        private T2 ExpertOnly<T2>(T2 c) where T2 : Control { _expertOnly.Add(c); c.IsVisible = Expert; return c; }
        private T2 SimpleOnly<T2>(T2 c) where T2 : Control { _simpleOnly.Add(c); c.IsVisible = !Expert; return c; }

        internal const string LengthNormText = "Norma: TIA-568 e ISO/IEC 11801 prevedono il link permanente fino a 90 m; il canale completo, con i cordoni ai due capi, arriva a 100 m. La prova misura le prestazioni reali e la lunghezza è solo una nota informativa: l'esito non cambia.";

        // ───────────────────────── costruzione ─────────────────────────
        private void BuildSteps(StackPanel root, Control term, Control pars, Control charts, Button bSesSum, Button bSesFull, Button bClient)
        {
            Expert = StartExpertForTest;   // regola 16.10: si parte sempre in Semplice (solo i test di versioni precedenti partono in Esperto)
            // intestazione: titolo + ⓘ (avvertenza) + selettore della modalità
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 6) };
            var title = Ui.Title("Collaudo cavi/link"); title.Margin = new Thickness(0);
            head.Children.Add(Inline(title, Info("cavo-nota-info", () => CableReport.Disclaimer)));
            _modeSimple = new Button { Name = "cavo-modo-semplice", Content = "Semplice", Padding = new Thickness(16, 4), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(0) };
            _modeExpert = new Button { Name = "cavo-modo-esperto", Content = "Esperto", Padding = new Thickness(16, 4), CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(0) };
            _modeSimple.Click += (o, e) => SetMode(false); _modeExpert.Click += (o, e) => SetMode(true);
            ToolTip.SetTip(_modeSimple, "Solo i passi essenziali: parametri, flussi TCP e note tecniche restano raggiungibili dalle icone ⓘ.");
            ToolTip.SetTip(_modeExpert, "Tutte le impostazioni e le informazioni tecniche, come nelle versioni precedenti.");
            var pill = new Border { Name = "cavo-modo", Background = Ui.BgInput, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(2), Child = Inline(_modeSimple, _modeExpert) };
            var mode = Inline(T("Modalità", 12.5, Ui.TextDim), Gap(8), pill); Grid.SetColumn(mode, 1); head.Children.Add(mode);
            root.Children.Add(head);
            root.Children.Add(ExpertOnly(new TextBlock { Name = "cavo-nota", Text = CableReport.Disclaimer, Foreground = Ui.TextDim, FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -2, 0, 8) }));

            // indicatore dei passi (cliccabile)
            _stepperGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto") };
            root.Children.Add(new Border { Name = "cavo-passi", Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 4), Margin = new Thickness(0, 0, 0, 8), Child = _stepperGrid });

            _step1 = new StackPanel { Name = "cavo-passo-prepara" };
            _step2 = new StackPanel { Name = "cavo-passo-prova", IsVisible = false };
            _step3 = new StackPanel { Name = "cavo-passo-risultati", IsVisible = false };
            BuildPrepare(term, pars);
            BuildRun();
            BuildResults(charts, bSesSum, bSesFull, bClient);
            root.Children.Add(_step1); root.Children.Add(_step2); root.Children.Add(_step3);
            _host.TextChanged += (o, e) => UpdateTermRow(); _port.ValueChanged += (o, e) => UpdateTermRow(); _label.TextChanged += (o, e) => UpdateReady();
            _mode.SelectionChanged += (o, e) => UpdateReady(); _secs.ValueChanged += (o, e) => UpdateReady(); _bidir.IsCheckedChanged += (o, e) => UpdateReady(); _udp.IsCheckedChanged += (o, e) => UpdateReady();
            SetMode(Expert); GoStep(1);
            if (StartExpertForTest) { ShowDetails(true); _calDetails.IsVisible = true; FillCalDetails(); }   // pagina unica delle versioni precedenti (solo prove)
        }

        private void BuildPrepare(Control term, Control pars)
        {
            // Lavorazione (compatta)
            var left = new StackPanel { Spacing = 3 };
            left.Children.Add(T("LAVORAZIONE", 11, Ui.TextDim, true));
            _sesTitle.Margin = new Thickness(0); _sesTitle.TextWrapping = TextWrapping.NoWrap; _sesTitle.TextTrimming = TextTrimming.CharacterEllipsis; _sesTitle.FontSize = Ui.Fs(19);
            _sesCust = new TextBlock { Name = "cavo-lavorazione-cliente" }; _sesCount = new TextBlock { Name = "cavo-lavorazione-conteggio" };
            _sesCustChip = Chip(_sesCust, "#1E1B4B", "#C4B5FD", "#4C1D95"); _sesCountChip = Chip(_sesCount, "#1A2E05", "#B0FF00", "#3F6212");
            var tg = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto") };
            tg.Children.Add(_sesTitle); var c1 = Inline(Gap(12), _sesCustChip, _sesCountChip); Grid.SetColumn(c1, 1); tg.Children.Add(c1);
            left.Children.Add(tg);
            _sesInfo.FontSize = Ui.Fs(11.5); _sesInfo.Margin = new Thickness(0);
            left.Children.Add(_sesInfo);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(left);
            var change = new Button { Name = "cavo-lavorazione-cambia", Content = "Cambia…", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 5), VerticalAlignment = VerticalAlignment.Center };
            var menu = new MenuFlyout();
            void Mi(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (o, e) => a(); menu.Items.Add(m); }
            Mi("Nuova lavorazione…", () => _ = NewSession(false)); Mi("Apri / importa una lavorazione…", () => _ = OpenSession());
            Mi("Confronta con lo storico…", () => _ = CompareSessions()); Mi("Cartella delle lavorazioni…", () => _ = ChooseBase());
            change.Flyout = menu;
            ToolTip.SetTip(change, "Nuova lavorazione, apri o importa una lavorazione salvata, confronto con lo storico, cartella delle lavorazioni.");
            _bSesDir.Margin = new Thickness(0);
            var right = Inline(change, _bSesDir); right.Margin = new Thickness(12, 0, 0, 0); Grid.SetColumn(right, 1); g.Children.Add(right);
            var ses = new StackPanel(); ses.Children.Add(g);
            ses.Children.Add(ExpertOnly(Ui.Row(_bSesNew, _bSesOpen, _bSesCmp, _bSesBase)));
            _step1.Children.Add(Card(ses, 10, 8));

            // Cavo da verificare
            var cable = new StackPanel();
            cable.Children.Add(T("Cavo da verificare", 16, Ui.Lime, true));
            cable.Children.Add(new Border { Height = 4 });
            cable.Children.Add(ColGrid("*,*,*",
                Field("Nome cavo *", _label, "obbligatorio: compare nell'elenco della lavorazione"),
                Field("Presa / punto rete", _outlet, "solo il nome o numero della presa, NON la lunghezza"),
                Field("Lunghezza (m)", _len, "metri, anche con un decimale (es. 42,5), letti sul tester esterno", null, true)));
            cable.Children.Add(_labelHint); cable.Children.Add(_outletHint);
            var warnIcon = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Ui.Warn, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "!", FontWeight = FontWeight.Bold, FontSize = 13, Foreground = Hex("#1C1917"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var wg = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            wg.Children.Add(warnIcon); Grid.SetColumn(_lenWarn, 1); wg.Children.Add(_lenWarn);
            var normInfo = Info("cavo-lunghezza-norma", () => LengthNormText); Grid.SetColumn(normInfo, 2); wg.Children.Add(normInfo);
            _lenWarnStrip = new Border { Name = "cavo-lunghezza-striscia", Background = Hex("#2A2008"), BorderBrush = Hex("#92400E"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 0, 8), Child = wg, IsVisible = false };
            cable.Children.Add(_lenWarnStrip);
            var scaleRow = new StackPanel { Orientation = Orientation.Horizontal }; _scale.Width = double.NaN; _scale.MinWidth = 300; _scale.Margin = new Thickness(0, 0, 8, 0); scaleRow.Children.Add(_scale); scaleRow.Children.Add(_scaleManual);
            _expect.Margin = new Thickness(0, 3, 0, 0); _expect.FontSize = Ui.Fs(11); _expect.TextWrapping = TextWrapping.Wrap;
            var catField = Field("Categoria dichiarata", _cat); catField.Children.Add(_expect);
            cable.Children.Add(ColGrid("*,*,*", catField, Field("Ubicazione", _loc), Field("Note", _notes)));
            cable.Children.Add(ExpertOnly(ColGrid("*,2*", Field("Velocità di riferimento", scaleRow), new Border())));
            _step1.Children.Add(Card(cable, 12, 8));

            // Altro capo + Taratura: una riga ciascuno
            var rows = new StackPanel();
            _termRow = new TextBlock { Name = "cavo-altrocapo", FontSize = Ui.Fs(13), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var bTerm = new Button { Name = "cavo-altrocapo-cambia", Content = "Cambia", Padding = new Thickness(12, 4), VerticalAlignment = VerticalAlignment.Center };
            bTerm.Click += (o, e) => { _termOpen = !_termOpen; UpdateTermCard(); };
            ToolTip.SetTip(bTerm, "Tipo di server di test, ricerca, IP e porta, modello e scheda di rete di questo host.");
            var termVal = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            _termRow.Margin = new Thickness(0, 0, 4, 0); termVal.Children.Add(_termRow); var tInfo = Info("cavo-altrocapo-info", TermInfoText); tInfo.HorizontalAlignment = HorizontalAlignment.Left; Grid.SetColumn(tInfo, 1); termVal.Children.Add(tInfo);
            termVal.SizeChanged += (o, e) => _termRow.MaxWidth = Math.Max(60, e.NewSize.Width - 34);
            rows.Children.Add(Line("Altro capo", termVal, bTerm));
            rows.Children.Add(new Border { Height = 1, Background = Ui.Border, Margin = new Thickness(0, 4) });
            _calDot = new Border { Name = "cavo-taratura-pallino", Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Hex("#475569"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            _calRowState = new TextBlock { Name = "cavo-taratura-stato", FontSize = Ui.Fs(13.5), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            _calRowText = new TextBlock { Name = "cavo-taratura-riga", FontSize = Ui.Fs(13), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var bDet = new Button { Name = "cavo-taratura-dettagli", Content = "Dettagli", Padding = new Thickness(12, 4), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            bDet.Click += (o, e) => ShowCalDetails(!_calDetails.IsVisible);
            var bRedo = new Button { Name = "cavo-taratura-rifai", Content = "Rifai", Padding = new Thickness(12, 4), VerticalAlignment = VerticalAlignment.Center };
            bRedo.Click += (o, e) => _ = Run(null, true);
            ToolTip.SetTip(bRedo, "Rifà la taratura con un cordone corto noto buono (vale l'ultima valida).");
            var calVal = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
            calVal.Children.Add(_calDot); Grid.SetColumn(_calRowState, 1); calVal.Children.Add(_calRowState); _calRowText.Margin = new Thickness(10, 0, 8, 0); Grid.SetColumn(_calRowText, 2); calVal.Children.Add(_calRowText);
            rows.Children.Add(Line("Taratura", calVal, bDet, bRedo));
            _step1.Children.Add(Card(rows, 8, 8));
            _calDetails = BuildCalDetails();
            _step1.Children.Add(_calDetails);

            // Altro capo completo: sempre in Esperto, in Semplice con «Cambia»
            _termCard = Card(SectionBox("Altro capo del cavo", term), 14);
            _termCard.Name = "cavo-altrocapo-scheda";
            _step1.Children.Add(_termCard);
            _step1.Children.Add(ExpertOnly(Card(SectionBox("Parametri", pars), 14)));
            _step1.Children.Add(ExpertOnly(BlinkCard()));

            // Tutto pronto + Avvia test
            var sg = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var sl = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            _readyTitle = new TextBlock { Name = "cavo-pronto-titolo", FontSize = Ui.Fs(14.5), FontWeight = FontWeight.SemiBold, Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap };
            _readyHint = new TextBlock { Name = "cavo-pronto-info", FontSize = Ui.Fs(11.5), Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            _parInfo = Info("cavo-parametri-info", ParamsInfoText);
            sl.Children.Add(_readyTitle);
            var hintRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") }; hintRow.Children.Add(_readyHint); Grid.SetColumn(_parInfo, 1); _parInfo.HorizontalAlignment = HorizontalAlignment.Left; hintRow.Children.Add(_parInfo);
            hintRow.SizeChanged += (o, e) => _readyHint.MaxWidth = Math.Max(80, Math.Min(700, e.NewSize.Width - 34));
            sl.Children.Add(hintRow);
            sg.Children.Add(sl);
            _start.Content = "▶   Avvia test"; _start.FontSize = Ui.Fs(19); _start.FontWeight = FontWeight.SemiBold; _start.Padding = new Thickness(40, 9); _start.MinWidth = 260; _start.Margin = new Thickness(12, 0, 0, 0);
            _start.HorizontalContentAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(_start, 1); sg.Children.Add(_start);
            _step1.Children.Add(new Border { Name = "cavo-pronto", Background = Hex("#1E1B4B"), BorderBrush = Hex("#4C1D95"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 8), Margin = new Thickness(0), Child = sg });
        }
        private Border _lenWarnStrip = null!;

        private static Control SectionBox(string title, Control body)
        {
            var s = new StackPanel(); s.Children.Add(new TextBlock { Text = title, Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, FontSize = Ui.Fs(14.5), Margin = new Thickness(0, 0, 0, 8) }); s.Children.Add(body); return s;
        }
        private static Grid Line(string label, Control value, params Control[] actions)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,Auto"), MinHeight = 32 };
            var l = T(label, 13, Ui.TextDim); g.Children.Add(l);
            value.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(value, 1); g.Children.Add(value);
            var a = Inline(actions); Grid.SetColumn(a, 2); g.Children.Add(a);
            return g;
        }

        private void BuildRun()
        {
            _runCtx = new StackPanel { Name = "cavo-prova-contesto", Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 10) };
            _step2.Children.Add(_runCtx);
            var main = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14, Margin = new Thickness(0, 0, 0, 10) };
            _gauge.Margin = new Thickness(0); _gauge.VerticalAlignment = VerticalAlignment.Top;
            main.Children.Add(_gauge);
            var side = new StackPanel();
            var ph = new StackPanel();
            _phaseChip = new TextBlock { Name = "cavo-fase-n" };
            ph.Children.Add(Inline(T("Prova in corso", 16, Ui.Lime, true), Gap(10), Chip(_phaseChip, "#1E1B4B", "#C4B5FD", "#4C1D95"), Info("cavo-fasi-info", () => ParamsInfoText())));
            ph.Children.Add(new Border { Height = 6 });
            _phaseList = new StackPanel { Name = "cavo-fasi" };
            ph.Children.Add(_phaseList);
            side.Children.Add(Card(ph, 14, 10));
            var prog = new StackPanel { Spacing = 6 };
            var pr = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            pr.Children.Add(T("Avanzamento totale", 13, Ui.TextDim));
            _runTime = new TextBlock { Name = "cavo-tempo", FontFamily = Ui.Mono, FontSize = Ui.Fs(13), Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(_runTime, 1); pr.Children.Add(_runTime);
            prog.Children.Add(pr);
            _runBar = new ProgressBar { Name = "cavo-avanzamento", Minimum = 0, Maximum = 100, Height = 12, Foreground = Ui.Lime, Background = Hex("#1E293B") };
            prog.Children.Add(_runBar);
            _stop.Content = "■   Ferma la prova"; _stop.FontSize = Ui.Fs(15); _stop.HorizontalAlignment = HorizontalAlignment.Stretch; _stop.HorizontalContentAlignment = HorizontalAlignment.Center;
            _stop.Padding = new Thickness(12, 9); _stop.Margin = new Thickness(0, 8, 0, 0); _stop.Background = Brushes.Transparent; _stop.BorderBrush = Ui.Err; _stop.BorderThickness = new Thickness(1); _stop.Foreground = Ui.Err;
            prog.Children.Add(_stop);
            _toResults = new Button { Name = "cavo-vai-risultati", Content = "Vai ai risultati  →", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(12, 8), Margin = new Thickness(0, 6, 0, 0), Background = Ui.Purple, Foreground = Brushes.White };
            _toResults.Click += (o, e) => GoStep(3);
            prog.Children.Add(_toResults);
            prog.Children.Add(new TextBlock { Text = "Non scollegare il cavo né usare la rete di questo computer durante la prova. Esc interrompe.", FontSize = Ui.Fs(11.5), Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            side.Children.Add(Card(prog, 14, 0));
            Grid.SetColumn(side, 1); main.Children.Add(side);
            Ui.OnNarrow(main, 1000, narrow =>
            {
                main.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "Auto,*"); main.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
                Grid.SetColumn(side, narrow ? 0 : 1); Grid.SetRow(side, narrow ? 1 : 0);
            });
            _step2.Children.Add(main);
            var chart = new StackPanel { Spacing = 4 };
            _chartT.Margin = new Thickness(0);
            chart.Children.Add(_chartT);
            _step2.Children.Add(Card(chart, 12, 10));
            var logBox = new StackPanel(); logBox.Children.Add(T("Registro della prova", 13.5, Ui.Lime, true)); logBox.Children.Add(new Border { Height = 4 }); logBox.Children.Add(_log);
            _step2.Children.Add(ExpertOnly(Card(logBox, 12, 10)));
            _step2.Children.Add(ExpertOnly(_op));
            RenderPhases();
        }
        private static Control Dot(IBrush b) => new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Background = b, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };

        private void BuildResults(Control charts, Button bSesSum, Button bSesFull, Button bClient)
        {
            // esito
            _verdictWord = new TextBlock { Name = "cavo-esito-parola", FontSize = Ui.Fs(21), FontWeight = FontWeight.Bold, Foreground = Hex("#0F172A") };
            _verdictChip = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(16, 6), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, Background = Ui.BgInput, Child = _verdictWord, IsVisible = false };
            _verdictSub = new TextBlock { Name = "cavo-esito-dettaglio", FontSize = Ui.Fs(12.5), Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap };
            _verdict.FontSize = Ui.Fs(16.5); _verdictBox.Child = null;
            var vg = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            vg.Children.Add(_verdictChip);
            var vt = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 }; vt.Children.Add(_verdict); vt.Children.Add(_verdictSub);
            Grid.SetColumn(vt, 1); vg.Children.Add(vt);
            _verdictBox.Child = vg; _verdictBox.CornerRadius = new CornerRadius(8); _verdictBox.Padding = new Thickness(14, 10); _verdictBox.Margin = new Thickness(0, 0, 0, 10); _verdictBox.BorderThickness = new Thickness(1); _verdictBox.BorderBrush = Ui.Border;
            _step3.Children.Add(_verdictBox);
            _kpi = new Grid { Name = "cavo-kpi", ColumnDefinitions = new ColumnDefinitions("*,*,*,*"), ColumnSpacing = 10, Margin = new Thickness(0, 0, 0, 10), IsVisible = false };
            _step3.Children.Add(_kpi);

            // barra: lavorazione + azioni + Esporta
            var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 0, 0, 8) };
            _resTitle = new TextBlock { Name = "cavo-risultati-lavorazione", FontSize = Ui.Fs(15), FontWeight = FontWeight.SemiBold, Foreground = Ui.Lime, VerticalAlignment = VerticalAlignment.Center };
            _resSummary = new TextBlock { Name = "cavo-risultati-totali", FontSize = Ui.Fs(12), Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            bar.Children.Add(_resTitle); Grid.SetColumn(_resSummary, 1); bar.Children.Add(_resSummary);
            foreach (var b in new[] { _btnRepeat, _btnRename, _btnEdit, _btnDelete, _btnShow }) { b.Margin = new Thickness(0, 0, 8, 0); b.Background = Brushes.Transparent; b.BorderBrush = Hex("#475569"); b.BorderThickness = new Thickness(1); }
            _btnDelete.Foreground = Ui.Err; _btnDelete.BorderBrush = Ui.Err;
            var bNext = new Button { Name = "cavo-prossimo", Content = "+ Prossimo cavo", Padding = new Thickness(12, 5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            bNext.Click += (o, e) => NextCableStep();
            ToolTip.SetTip(bNext, "Torna al passo 1 con il nome del cavo vuoto (categoria e ubicazione restano).");
            _exportBtn = new Button { Name = "cavo-esporta", Content = "Esporta…   ▾", Background = Ui.Purple, Foreground = Brushes.White, FontWeight = FontWeight.SemiBold, Padding = new Thickness(18, 6), VerticalAlignment = VerticalAlignment.Center };
            _exportBtn.Click += (o, e) => { _exportMenu.IsVisible = !_exportMenu.IsVisible; };
            var acts = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            foreach (var c in new Control[] { _btnRepeat, _btnRename, ExpertOnly(_btnShow), _btnEdit, _btnDelete, bNext, _exportBtn }) { c.Margin = new Thickness(0, 2, 8, 2); acts.Children.Add(c); }
            _exportBtn.Margin = new Thickness(0, 2, 0, 2);
            Grid.SetColumn(acts, 2); bar.Children.Add(acts);
            // azioni sulla stessa riga del titolo se ci stanno, altrimenti sotto (a capo)
            bool two = false;
            void Fit(bool force = false)
            {
                double avail = bar.Bounds.Width; if (avail <= 0) return;
                acts.Measure(Size.Infinity); _resTitle.Measure(Size.Infinity);
                bool t2 = _resTitle.DesiredSize.Width + acts.DesiredSize.Width + 40 > avail;
                if (t2 == two && !force) return; two = t2;
                bar.ColumnDefinitions = new ColumnDefinitions(two ? "Auto,*" : "Auto,*,Auto"); bar.RowDefinitions = new RowDefinitions(two ? "Auto,Auto" : "Auto");
                Grid.SetColumn(acts, two ? 0 : 2); Grid.SetRow(acts, two ? 1 : 0); Grid.SetColumnSpan(acts, two ? 2 : 1);
                acts.HorizontalAlignment = two ? HorizontalAlignment.Left : HorizontalAlignment.Right; acts.Margin = new Thickness(0, two ? 6 : 0, 0, 0);
            }
            bar.SizeChanged += (o, e) => Fit();
            _fitBar = () => Dispatcher.UIThread.Post(() => Fit(true), DispatcherPriority.Background);
            _step3.Children.Add(bar);

            // contenuto sotto la barra, con il menu «Esporta…» sovrapposto in alto a destra
            var content = new StackPanel();
            content.Children.Add(new Border { Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 6, 6, 4), Child = _sesTable, Margin = new Thickness(0, 0, 0, 6) });
            content.Children.Add(_sesReasons);
            content.Children.Add(ExpertOnly(_sesTotals));
            _exportDoneText = new TextBlock { Name = "cavo-esportato-testo", FontSize = Ui.Fs(12.5), Foreground = Ui.Lime, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 760 };
            var bOpenF = new Button { Name = "cavo-esportato-apri", Content = "Apri file", Padding = new Thickness(10, 3), Margin = new Thickness(10, 0, 6, 0) }; bOpenF.Click += (o, e) => { if (_exportDonePath != null && File.Exists(_exportDonePath)) ExportOpener.OpenFile(_ctx, _exportDonePath); };
            var bOpenD = new Button { Name = "cavo-esportato-cartella", Content = "Apri cartella", Padding = new Thickness(10, 3) }; bOpenD.Click += (o, e) => { var d = _exportDonePath != null ? Path.GetDirectoryName(_exportDonePath) : null; if (d != null && Directory.Exists(d)) ExportOpener.OpenFolder(_ctx, d); };
            _exportDone = new StackPanel { Name = "cavo-esportato", Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 6), IsVisible = false, Children = { _exportDoneText, bOpenF, bOpenD } };
            content.Children.Add(_exportDone);
            content.Children.Add(ExpertOnly(_opSes));
            content.Children.Add(ExpertOnly(Ui.Row(_bSesFull, _bSesSyn, _bSesRel)));
            content.Children.Add(ExpertOnly(Ui.Row(bSesSum, bSesFull, bClient)));
            // dettagli della prova selezionata (motivi, grafici, registro)
            _detailsChevron = new TextBlock { Text = "▸", FontSize = Ui.Fs(14), Foreground = Ui.TextDim, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            var detHead = new Button { Name = "cavo-dettagli-prova", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Content = DetailsHeadContent() };
            _detailsBody = new StackPanel { Name = "cavo-dettagli-corpo", IsVisible = false, Margin = new Thickness(0, 10, 0, 0) };
            detHead.Click += (o, e) => ShowDetails(!_detailsBody.IsVisible);
            _detailsBody.Children.Add(_findings);
            charts.Margin = new Thickness(0, 8, 0, 0);
            _detailsBody.Children.Add(charts);
            _detailsBody.Children.Add(_chartC);
            var det = new StackPanel(); det.Children.Add(detHead); det.Children.Add(_detailsBody);
            content.Children.Add(new Border { Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10), Margin = new Thickness(0, 6, 0, 0), Child = det });

            _exportMenu = BuildExportMenu();
            var over = new Grid();
            over.Children.Add(content);
            _exportMenu.HorizontalAlignment = HorizontalAlignment.Right; _exportMenu.VerticalAlignment = VerticalAlignment.Top; _exportMenu.ZIndex = 10;
            over.Children.Add(_exportMenu);
            _step3.Children.Add(over);
        }
        private Action? _fitBar;
        internal void ShowDetails(bool open) { _detailsBody.IsVisible = open; _detailsChevron.Text = open ? "▾" : "▸"; }

        // ───────────────────────── menu «Esporta…» ─────────────────────────
        private TextBlock _expHeadTest = null!, _expHeadSes = null!, _expFolder = null!;
        private Border BuildExportMenu()
        {
            var sp = new StackPanel();
            TextBlock Head(string s) => new TextBlock { Text = s, FontSize = Ui.Fs(10.5), FontWeight = FontWeight.Bold, Foreground = Ui.TextDim, Margin = new Thickness(14, 10, 14, 3) };
            Control Item(string title, string cap, params (string label, string name, Func<Task> go)[] fmts)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(6, 1) };
                var t = new StackPanel { Margin = new Thickness(8, 5) };
                t.Children.Add(T(title, 14, Ui.Text, true)); t.Children.Add(T(cap, 11.5, Ui.TextDim));
                g.Children.Add(t);
                var r = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
                foreach (var f in fmts)
                {
                    var b = new Button { Name = f.name, Content = f.label, FontSize = Ui.Fs(11), FontWeight = FontWeight.SemiBold, Padding = new Thickness(9, 2), CornerRadius = new CornerRadius(11), Background = Ui.BgInput, BorderBrush = Hex("#475569"), BorderThickness = new Thickness(1), Foreground = Hex("#CBD5E1") };
                    var go = f.go; b.Click += async (o, e) => { _exportMenu.IsVisible = false; await go(); };
                    r.Children.Add(b);
                }
                Grid.SetColumn(r, 1); g.Children.Add(r);
                return g;
            }
            _expHeadTest = Head("QUESTA PROVA"); _expHeadSes = Head("LAVORAZIONE");
            sp.Children.Add(_expHeadTest);
            sp.Children.Add(Item("Questa prova", "tachimetro, grafici e controlli del cavo", ("PDF", "cavo-esporta-prova-pdf", () => ExportTest("pdf")), ("HTML", "cavo-esporta-prova-html", () => ExportTest("html")), ("CSV", "cavo-esporta-prova-csv", () => ExportTest("csv"))));
            sp.Children.Add(_expHeadSes);
            sp.Children.Add(Item("Riepilogo sintetico", "ridotta: tabella dei cavi su una pagina", ("PDF", "cavo-esporta-sintetico-pdf", () => ExportSes("sintetico:pdf")), ("HTML", "cavo-esporta-sintetico-html", () => ExportSes("sintetico:html")), ("CSV", "cavo-esporta-sintetico-csv", () => ExportSes("sintetico:csv"))));
            sp.Children.Add(Item("Lavorazione completa", "completa: tutti i cavi con dati e grafici", ("PDF", "cavo-esporta-completo-pdf", () => ExportSes("completo:pdf")), ("HTML", "cavo-esporta-completo-html", () => ExportSes("completo:html")), ("CSV", "cavo-esporta-completo-csv", () => ExportSes("completo:csv"))));
            sp.Children.Add(Head("PER IL CLIENTE"));
            sp.Children.Add(Item("Scheda cliente", "esito in parole semplici, logo e firma", ("PDF", "cavo-esporta-cliente-pdf", () => ExportSes("cliente:pdf")), ("HTML", "cavo-esporta-cliente-html", () => ExportSes("cliente:html"))));
            sp.Children.Add(Item("Relazione tecnica", "metodo, esito e interventi consigliati", ("PDF", "cavo-esporta-relazione-pdf", () => ExportSes("relazione:pdf")), ("HTML", "cavo-esporta-relazione-html", () => ExportSes("relazione:html"))));
            sp.Children.Add(new Border { Height = 1, Background = Ui.Border, Margin = new Thickness(0, 8, 0, 4) });
            var folder = new Button { Name = "cavo-esporta-cartella", Background = Brushes.Transparent, BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0), Padding = new Thickness(8, 4) };
            _expFolder = T("", 11.5, Ui.TextDim);
            var fs = new StackPanel(); fs.Children.Add(T("Apri cartella", 14, Ui.Text, true)); fs.Children.Add(_expFolder); folder.Content = fs;
            folder.Click += (o, e) => { _exportMenu.IsVisible = false; if (_session != null && Directory.Exists(_session.Folder)) ExportOpener.OpenFolder(_ctx, _session.Folder); };
            sp.Children.Add(folder);
            return new Border { Name = "cavo-esporta-menu", Width = 500, Background = Hex("#172033"), BorderBrush = Hex("#64748B"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 0, 0, 6), BoxShadow = BoxShadows.Parse("0 10 28 0 #CC000000"), Child = sp, IsVisible = false };
        }
        private void UpdateExportMenu()
        {
            if (_exportMenu == null) return;
            var e = Selected();
            _expHeadTest.Text = ("QUESTA PROVA" + (_last != null ? " · " + _last.Config.Label : "")).ToUpperInvariant();
            _expHeadSes.Text = ("LAVORAZIONE" + (_session != null ? $" {_session.Title} · {_session.Entries.Count} cavi" : "")).ToUpperInvariant();
            _expFolder.Text = _session != null ? _session.Folder : "";
        }
        private async Task ExportTest(string kind)
        {
            await _op.Export(kind);
            ShowExported(_op.LastExport);
        }
        private async Task ExportSes(string kind)
        {
            await _opSes.Export(kind);
            ShowExported(_opSes.LastExport);
        }
        private void ShowExported(string? path)
        {
            if (string.IsNullOrEmpty(path)) return;
            _exportDonePath = path; _exportDoneText.Text = "✓ Esportato: " + Path.GetFileName(path); _exportDone.IsVisible = true;
        }
        /// <summary>Solo test (prove UI delle versioni precedenti): la vista parte in Esperto con i tre passi visibili insieme (come la pagina unica di prima). Nell'app è sempre false.</summary>
        internal static bool StartExpertForTest;
        /// <summary>Solo test: fase, avanzamento e campioni dal vivo come li darebbe il runner.</summary>
        internal void PhaseForTest(string phase, double pct, double down, double up, double ping, CableTestResult? live = null)
        {
            var prev = ActiveFrom(_phaseText);
            if (prev == "down" && _ld > 0) _gDown = _ld; if (prev == "up" && _lu > 0) _gUp = _lu;
            _phaseText = phase; if (_op.Running) _op.Report(pct, phase);
            lock (_liveLock) { _ld = down; _lu = up; _lp = ping; }
            var a = ActiveFrom(phase); if (a.Length > 0) _gActive = a;
            _needle = a == "up" ? up : down;
            if (live != null) { lock (_liveLock) _live = live; try { RenderCharts(live); } catch { } }
            try { RenderGauge(live, _needle, ping, false); } catch { }
            _runT0 = DateTime.Now.AddSeconds(-pct / 100 * _runEst);
            RenderPhases();
        }
        /// <summary>Solo test: il pannello del menu «Esporta…».</summary>
        internal Border ExportMenuForTest => _exportMenu;
        internal string ExportedForTest => _exportDone.IsVisible ? _exportDonePath ?? "" : "";

        // ───────────────────────── modalità e passi ─────────────────────────
        internal void SetMode(bool expert)
        {
            Expert = expert;
            foreach (var c in _expertOnly) c.IsVisible = expert;
            foreach (var c in _simpleOnly) c.IsVisible = !expert;
            void Seg(Button b, bool on) { b.Background = on ? Ui.Purple : Brushes.Transparent; b.Foreground = on ? Brushes.White : Ui.TextDim; b.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal; }
            Seg(_modeSimple, !expert); Seg(_modeExpert, expert);
            // in Esperto i pulsanti di export della prova restano anche nella barra (come prima)
            _op.CsvButton.IsVisible = _op.HtmlButton.IsVisible = _op.PdfButton.IsVisible = expert;
            UpdateTermCard(); UpdateReady();
            if (_sesRows != null) ShowSession();
            _fitBar?.Invoke();
        }
        internal void GoStep(int n)
        {
            Step = Math.Clamp(n, 1, 3);
            bool all = StartExpertForTest;   // solo prove delle versioni precedenti: i tre passi insieme, come la pagina unica di prima
            _step1.IsVisible = all || Step == 1; _step2.IsVisible = all || Step == 2; _step3.IsVisible = all || Step == 3;
            if (_exportMenu != null && Step != 3) _exportMenu.IsVisible = false;
            DrawStepper();
            if (Step == 1) UpdateReady();
            if (Step == 2) RenderPhases();
            if (Step == 3) UpdateResults();
        }
        private void DrawStepper()
        {
            _stepperGrid.Children.Clear();
            string[] names = { "Prepara", "Prova", "Risultati" };
            for (int i = 0; i < 3; i++)
            {
                int k = i + 1; bool done = k < Step, on = k == Step;
                var circle = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), VerticalAlignment = VerticalAlignment.Center,
                    Background = on ? Ui.Purple : done ? Hex("#1A2E05") : Brushes.Transparent, BorderBrush = on ? Ui.Purple : done ? Ui.Lime : Hex("#475569"), BorderThickness = new Thickness(2),
                    Child = new TextBlock { Text = done ? "✓" : k.ToString(), FontSize = 14, FontWeight = FontWeight.Bold, Foreground = on ? Brushes.White : done ? Ui.Lime : Ui.TextDim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                var st = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                st.Children.Add(circle);
                st.Children.Add(new TextBlock { Text = names[i], FontSize = Ui.Fs(15.5), FontWeight = on ? FontWeight.Bold : FontWeight.SemiBold, Foreground = on ? Brushes.White : done ? Ui.Lime : Ui.TextDim, VerticalAlignment = VerticalAlignment.Center });
                var b = new Button { Name = "cavo-passo-" + k, Content = st, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(2) };
                b.Click += (o, e) => GoStep(k);
                ToolTip.SetTip(b, k == 1 ? "Passo 1: lavorazione, cavo, altro capo e taratura" : k == 2 ? "Passo 2: tachimetro e fasi della prova" : "Passo 3: esito, elenco dei cavi ed esportazione");
                Grid.SetColumn(b, i * 2); _stepperGrid.Children.Add(b);
                if (i < 2) { var line = new Border { Height = 2, Background = done ? Hex("#5B8A00") : Hex("#334155"), Margin = new Thickness(14, 0), VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(line, i * 2 + 1); _stepperGrid.Children.Add(line); }
            }
        }
        /// <summary>«+ Prossimo cavo»: passo 1 con nome (e presa, lunghezza, note) vuoti; categoria e ubicazione restano.</summary>
        internal void NextCableStep()
        {
            if (_cts != null) return;
            _label.Text = ""; _outlet.Text = ""; _len.Text = ""; _notes.Text = "";
            GoStep(1);
            _label.Focus();
        }

        // ───────────────────────── aggiornamenti ─────────────────────────
        private void UpdateTermCard() { if (_termCard != null) _termCard.IsVisible = Expert || _termOpen; }
        private void UpdateTermRow()
        {
            if (_termRow == null) return;
            var t = (CableTerminator)Math.Max(0, _term.SelectedIndex);
            var h = (_host.Text ?? "").Trim();
            if (t == CableTerminator.LinkOnly) { _termRow.Text = "Solo link (switch): nessun server di test, nessun throughput"; _termRow.Foreground = Ui.Text; return; }
            var name = t switch { CableTerminator.RaspberryPi4 => "Raspberry Pi", CableTerminator.OpenWrt => "Router OpenWrt", CableTerminator.NetworkingPc => "Host networKING", _ => "Server di test" };
            _termRow.Text = h.Length > 0 ? $"{name}  ·  {h} · porta {(int)(_port.Value ?? 5201)}" : $"{name}  ·  indirizzo da impostare (Cambia)";
            _termRow.Foreground = h.Length > 0 ? Ui.Text : Ui.Warn;
            UpdateReady();
        }
        private string TermInfoText()
        {
            var t = (CableTerminator)Math.Max(0, _term.SelectedIndex);
            var nic = _nic?.SelectedItem as string ?? "";
            return $"Tipo: {Terminators[(int)t]}\nIP e porta: {(_host.Text ?? "").Trim()} : {(int)(_port.Value ?? 5201)}" + ((_model.Text ?? "").Trim().Length > 0 ? $"\nModello: {_model.Text!.Trim()}" : "")
                + $"\nScheda di questo host: {nic}\n\n{_termHelp.Text}\n\nPer cambiare: «Cambia» qui accanto, oppure modalità Esperto.";
        }
        internal static double EstimateSeconds(CableTestConfig c)
        {
            if (c.Terminator == CableTerminator.LinkOnly) return c.LinkOnlySeconds + 4;
            int udpSecs = c.Seconds <= 5 ? 3 : Math.Max(5, c.Seconds / 2);
            double s = 2 + c.PingCount * 0.2 + 1 + 2 * (c.Seconds + 1.5);
            if (c.Bidir && c.UsesIperf3) s += c.Seconds + 1.5;
            if (c.Udp) s += 2 * (udpSecs + 1.5);
            return s + 2;
        }
        private static string Mmss(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return $"{(int)t.TotalMinutes:00}:{t.Seconds:00}"; }
        private string ParamsInfoText()
        {
            CableTestConfig c; try { c = ReadConfig(); } catch { return ""; }
            if (c.Terminator == CableTerminator.LinkOnly) return $"Parametri della prova «Solo link»: osservazione del link per {c.LinkOnlySeconds} s" + (c.Host.Length > 0 ? " e ping lungo da 1472 byte con DF" : "") + ".\n\nPer cambiarli: modalità Esperto › Parametri.";
            return $"Parametri della prova\n• Modalità: {(_mode.SelectedIndex <= 0 ? "Rapido" : "Completo")} · {c.Seconds} s per fase\n• Flussi TCP: {c.Streams}\n• Nei due sensi insieme: {(c.Bidir && c.UsesIperf3 ? "sì" : "no")}\n• UDP per perdita e jitter: {(c.Udp ? (c.UdpMbps > 0 ? c.UdpMbps + " Mbit/s" : "sì, velocità automatica") : "no")}\n• Ping a riposo: {c.PingCount}\n• Velocità di riferimento: {SpeedGauge.Short(c.ScaleMbps)}\n• Scheda: {(_nic?.SelectedItem as string ?? "")}\n\nPer cambiarli: modalità Esperto › Parametri.";
        }
        private void UpdateReady()
        {
            if (_readyTitle == null) return;
            var name = TechStamp.Clean(_label.Text, 80);
            _readyTitle.Text = name.Length > 0 ? "Tutto pronto per " + name : "Inserisci il nome del cavo, poi avvia il test";
            CableTestConfig? c = null; try { c = ReadConfig(); } catch { }
            if (c == null) return;
            _readyHint.Text = c.Terminator == CableTerminator.LinkOnly ? $"Solo link · osservazione ≈ {c.LinkOnlySeconds} s" + (_session != null ? $" · il risultato viene salvato nella lavorazione {_session.Title}" : "")
                : $"Durata prevista ≈ {Math.Round(EstimateSeconds(c) / 5) * 5:0} s · modalità {(_mode.SelectedIndex <= 0 ? "Rapido" : "Completo")}" + (_session != null ? $" · il risultato viene salvato nella lavorazione {_session.Title}" : " · prima della prova viene chiesta una lavorazione");
        }
        private void UpdateStepsSession()
        {
            if (_sesCust == null) return;
            var s = _session;
            _sesCustChip.IsVisible = s != null && s.Customer.Trim().Length > 0; _sesCust.Text = s != null ? "Cliente: " + s.Customer.Trim() : "";
            int n = s?.Entries.Count ?? 0;
            if (s != null) { var (ok, w, b, i) = s.Totals(); _sesCount.Text = n == 0 ? "nessuna prova" : (n == 1 ? "1 prova" : $"{n} prove") + " · " + (ok == 1 ? "1 conforme" : $"{ok} conformi"); }
            _sesCountChip.IsVisible = s != null;
            _resTitle.Text = s != null ? "Lavorazione " + s.Title : "Nessuna lavorazione";
            _resSummary.Text = s != null ? CountText(s) : "";
            UpdateReady(); UpdateExportMenu();
            if (Step == 3) UpdateResults();
        }
        /// <summary>«7 prove · 5 conformi · 1 da verificare · 1 non conforme» (singolare/plurale; i conteggi a zero oltre ai conformi sono omessi).</summary>
        internal static string CountText(CableSession s)
        {
            var (ok, w, b, i) = s.Totals(); var (lo, lk) = s.LinkTotals(); int n = s.Entries.Count;
            var l = new List<string> { n == 1 ? "1 prova" : $"{n} prove", ok == 1 ? "1 conforme" : $"{ok} conformi" };
            if (w > 0) l.Add($"{w} da verificare"); if (b > 0) l.Add(b == 1 ? "1 non conforme" : $"{b} non conformi"); if (i > 0) l.Add(i == 1 ? "1 non valida" : $"{i} non valide");
            if (lo > 0) l.Add($"{lo} link OK"); if (lk > 0) l.Add($"{lk} link KO");
            return string.Join(" · ", l);
        }
        internal static string LinkText(long mbps, string duplex) => (mbps >= 1000 ? SpeedMath.F(mbps / 1000.0, "0.#") + " Gbit/s" : mbps + " Mbit/s") + (duplex.Trim().Length > 0 ? (duplex.Trim().ToLowerInvariant() is "full" or "half" ? " " + duplex.Trim().ToLowerInvariant() + " duplex" : " " + duplex.Trim()) : "");
        private void UpdateCalRow()
        {
            if (_calRowText == null) return;
            var s = _session; var t = s?.Calibration;
            string dot; IBrush fg;
            if (s == null) { dot = "#475569"; fg = Ui.TextDim; _calRowState.Text = "Nessuna lavorazione"; _calRowText.Text = "creare una lavorazione, poi la taratura con un cordone corto noto buono"; }
            else if (t == null) { dot = "#F59E0B"; fg = Ui.Warn; _calRowState.Text = "Nessuna taratura"; _calRowText.Text = "consigliata prima dei cavi (soglie assolute senza taratura)"; }
            else
            {
                bool warn = t.Anomalies.Count > 0;
                dot = warn ? "#F59E0B" : "#B0FF00"; fg = warn ? Ui.Warn : Ui.Lime;
                _calRowState.Text = warn ? "Taratura con anomalie" : "Taratura valida";
                _calRowText.Text = $"·  ↓{SpeedMath.F(t.TcpDown, "0")}  ↑{SpeedMath.F(t.TcpUp, "0")} Mbit/s  ·  {t.At:dd/MM HH:mm}  ·  {s.CalibrationTag(t.Id)}";
            }
            _calDot.Background = Hex(dot); _calRowState.Foreground = fg; _calRowText.Foreground = Ui.Text;
            if (_calDetails.IsVisible) FillCalDetails();
        }

        /// <summary>Intestazione dei dettagli: freccia + titolo + sottotitolo che si accorcia (mai oltre la finestra).</summary>
        private Control DetailsHeadContent()
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
            var t = T("Dettagli della prova selezionata", 14.5, Ui.Lime, true); Grid.SetColumn(t, 1);
            var sub = T("   motivi dell'esito · grafici di latenza e confronto", 12, Ui.TextDim); sub.TextWrapping = TextWrapping.NoWrap; sub.TextTrimming = TextTrimming.CharacterEllipsis; sub.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(sub, 2);
            g.Children.Add(_detailsChevron); g.Children.Add(t); g.Children.Add(sub);
            return g;
        }

        // ───────────────────────── dettagli della taratura ─────────────────────────
        private Border BuildCalDetails()
        {
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var hl = new StackPanel { Spacing = 4 };
            var chipText = new TextBlock { Name = "cavo-taratura-stato-chip" };
            _calChip = Chip(chipText, "#14270A", "#B0FF00", "#3F6212");
            hl.Children.Add(new WrapPanel { Orientation = Orientation.Horizontal, Children = { T("Taratura della catena di misura", 18, Ui.Lime, true), Gap(14), _calChip } });
            hl.Children.Add(new TextBlock { Text = "Un cordone corto noto buono fra questo host e il server di test misura il tetto reale di host, scheda e server di test: i cavi vengono poi giudicati rispetto a quel tetto, con il valore reale sempre riportato.", FontSize = Ui.Fs(12.5), Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap });
            head.Children.Add(hl);
            var x = new Button { Name = "cavo-taratura-chiudi-x", Content = "✕", Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ui.TextDim, FontSize = 16, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
            x.Click += (o, e) => ShowCalDetails(false); Grid.SetColumn(x, 1); head.Children.Add(x);

            var left = new StackPanel { Spacing = 8 };
            _calTiles = new StackPanel { Name = "cavo-taratura-tessere", Spacing = 8 };
            left.Children.Add(_calTiles);
            _calKv = new StackPanel { Name = "cavo-taratura-condizioni", Spacing = 3 };
            left.Children.Add(Card(_calKv, 12, 0));
            // pannello di sempre: stato, cronologia (cliccabile), riuso, Wi-Fi, prestazioni, «Rifai taratura…»
            _calBox.Margin = new Thickness(0); _calBox.Background = Ui.BgPanel;
            left.Children.Add(_calBox);
            _calThr = new StackPanel { Name = "cavo-taratura-soglie", Spacing = 8 };
            var cols = new Grid { ColumnDefinitions = new ColumnDefinitions("440,*"), ColumnSpacing = 20 };
            cols.Children.Add(left); Grid.SetColumn(_calThr, 1); cols.Children.Add(_calThr);
            Ui.OnNarrow(cols, 1100, narrow =>
            {
                cols.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "440,*"); cols.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
                Grid.SetColumn(_calThr, narrow ? 0 : 1); Grid.SetRow(_calThr, narrow ? 1 : 0);
            });
            var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            var bThr = new Button { Name = "cavo-taratura-soglie-modifica", Content = "Modifica soglie…", Padding = new Thickness(12, 5) };
            bThr.Click += (o, e) => { if (_hostTabs == null) return; foreach (var it in _hostTabs.Items.OfType<TabItem>()) if ((it.Header as string) == "Soglie") { _hostTabs.SelectedItem = it; break; } };
            foot.Children.Add(bThr);
            var close = new Button { Name = "cavo-taratura-chiudi", Content = "Chiudi", Padding = new Thickness(12, 5), HorizontalAlignment = HorizontalAlignment.Right };
            close.Click += (o, e) => ShowCalDetails(false); Grid.SetColumn(close, 1); foot.Children.Add(close);
            var body = new StackPanel { Spacing = 12 };
            body.Children.Add(head); body.Children.Add(new Border { Height = 1, Background = Ui.Border }); body.Children.Add(cols); body.Children.Add(new Border { Height = 1, Background = Ui.Border }); body.Children.Add(foot);
            return new Border { Name = "cavo-taratura-dettagli-pannello", Background = Hex("#0F172A"), BorderBrush = Hex("#64748B"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 14), Margin = new Thickness(0, 0, 0, 10), Child = body, IsVisible = false };
        }
        internal void ShowCalDetails(bool open)
        {
            _calDetails.IsVisible = open;
            if (open) { FillCalDetails(); Dispatcher.UIThread.Post(() => _calDetails.BringIntoView(), DispatcherPriority.Background); }
        }
        private static Control Tile(string cap, string big, IBrush fg, string sub, string? name = null)
        {
            var s = new StackPanel { Spacing = 1 };
            s.Children.Add(T(cap, 11.5, Ui.TextDim, true));
            var b = new TextBlock { Text = big, FontFamily = Ui.Mono, FontSize = Ui.Fs(23), FontWeight = FontWeight.Bold, Foreground = fg }; if (name != null) b.Name = name; s.Children.Add(b);
            s.Children.Add(new TextBlock { Text = sub, FontSize = Ui.Fs(11), Foreground = Ui.TextDim, TextTrimming = TextTrimming.CharacterEllipsis });
            return new Border { Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8), Child = s };
        }
        private static Control Table(string cols, string[] head, IBrush[] headFg, List<string[]> rows, Func<int, int, IBrush?>? fg = null)
        {
            var host = new StackPanel();
            var hg = new Grid { ColumnDefinitions = new ColumnDefinitions(cols), Margin = new Thickness(10, 0, 10, 6) };
            for (int i = 0; i < head.Length; i++) { var h = T(head[i], 11.5, headFg[i], true); Grid.SetColumn(h, i); hg.Children.Add(h); }
            host.Children.Add(hg); host.Children.Add(new Border { Height = 1, Background = Ui.Border });
            for (int r = 0; r < rows.Count; r++)
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions(cols), Margin = new Thickness(10, 0), MinHeight = 32 };
                for (int i = 0; i < rows[r].Length; i++)
                {
                    var t = new TextBlock { Text = rows[r][i], FontSize = Ui.Fs(12.5), Foreground = fg?.Invoke(r, i) ?? (rows[r][i] == "—" ? Ui.TextDim : Ui.Text), FontWeight = i == 0 ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
                    t.Classes.Add("nojust");
                    Grid.SetColumn(t, i); g.Children.Add(t);
                }
                host.Children.Add(new Border { BorderBrush = Ui.Border, BorderThickness = new Thickness(0, 0, 0, r == rows.Count - 1 ? 0 : 1), Child = g, Background = r % 2 == 1 ? Hex("#0F172A") : Brushes.Transparent });
            }
            return new Border { Background = Ui.BgPanel, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 8, 0, 0), ClipToBounds = true, Child = host };
        }
        private void FillCalDetails()
        {
            var s = _session; var t = s?.Calibration;
            var chip = (TextBlock)_calChip.Child!;
            chip.Text = t == null ? "●  NESSUNA" : t.Anomalies.Count > 0 ? "●  CON ANOMALIE" : "●  VALIDA";
            _calChip.Background = Hex(t == null ? "#2A2008" : t.Anomalies.Count > 0 ? "#2A2008" : "#14270A"); _calChip.BorderBrush = Hex(t == null || t.Anomalies.Count > 0 ? "#92400E" : "#3F6212"); chip.Foreground = t == null || t.Anomalies.Count > 0 ? Ui.Warn : Ui.Lime;
            _calTiles.Children.Clear(); _calKv.Children.Clear();
            if (t != null && s != null)
            {
                _calTiles.Children.Add(T("TARATURA ATTIVA · " + s.CalibrationTag(t.Id), 11.5, Ui.TextDim, true));
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 8, RowSpacing = 8 };
                Control[] ts = {
                    Tile("↓ DOWNLOAD", SpeedMath.F(t.TcpDown, "0"), DownFg, $"Mbit/s · {SpeedMath.F(t.TcpDown / 8, "0.0")} MB/s"),
                    Tile("↑ UPLOAD", SpeedMath.F(t.TcpUp, "0"), UpFg, $"Mbit/s · {SpeedMath.F(t.TcpUp / 8, "0.0")} MB/s"),
                    Tile("INSIEME", t.BidirMbps > 0 ? SpeedMath.F(t.BidirMbps, "0") : "—", Ui.Text, "Mbit/s nei due sensi"),
                    Tile("LINK", t.LinkMbps > 0 ? SpeedGauge.Short(t.LinkMbps) : "—", Ui.Text, t.LinkMbps > 0 ? "negoziato a " + LinkText(t.LinkMbps, t.Duplex) : "non letto") };
                for (int i = 0; i < 4; i++) { Grid.SetColumn(ts[i], i % 2); Grid.SetRow(ts[i], i / 2); g.Children.Add(ts[i]); }
                _calTiles.Children.Add(g);
                void KV(string k, string v) { if (v.Trim().Length == 0) return; var r = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*") }; r.Children.Add(T(k, 12.5, Ui.TextDim)); var tv = T(v, 12.5, Ui.Text, false, true); Grid.SetColumn(tv, 1); r.Children.Add(tv); _calKv.Children.Add(r); }
                KV("Data", t.At.ToString("dd/MM/yyyy HH:mm")); KV("Condizioni", t.Conditions); KV("Scheda · driver", string.Join(" · ", new[] { t.Nic, t.Driver }.Where(z => z.Length > 0)));
                { var parts = new List<string>(); foreach (var z in new[] { t.Terminator, t.Model, t.TermProfile }) if (z.Trim().Length > 0 && !parts.Any(p => p.Contains(z.Trim()))) parts.Add(z.Trim()); KV("Server di test", string.Join(" · ", parts)); }
                if (t.Reused) KV("Origine", t.StatusFull);
                foreach (var a in t.Anomalies) KV("⚠ Anomalia", a);
            }
            else _calKv.Children.Add(T(s == null ? "Creare una lavorazione, poi eseguire la taratura." : "Nessuna taratura in questa lavorazione: i cavi sono valutati con le soglie assolute (massimo pratico TCP).", 12.5, Ui.Warn, false, true));
            // soglie in vigore
            var th = CableEvaluator.Current;
            string P(double v) => SpeedMath.F(v, "0") + "%"; string L(double v) => SpeedMath.F(v, "0.#") + "%"; string M(double v) => SpeedMath.F(v, "0") + " ms";
            _calThr.Children.Clear();
            _calThr.Children.Add(T("THROUGHPUT · CONFORME SE ALMENO…", 11.5, Ui.TextDim, true));
            _calThr.Children.Add(Table("*,150,190", new[] { "Misura", "Con taratura", "Senza taratura" }, new IBrush[] { Ui.TextDim, Ui.Lime, Ui.TextDim }, new List<string[]> {
                new[] { "Un senso (download o upload)", P(th.OneWayCal) + " della taratura", P(th.OneWayRef) + " del massimo pratico TCP" },
                new[] { "Due sensi insieme (prova secondaria: solo nota)", P(th.BidirCal) + " della taratura", P(th.BidirRef) + " del massimo pratico TCP" },
                new[] { "«Molto sotto le attese»", "—", "sotto " + P(th.Warn) + " del massimo pratico TCP" } }, (r, i) => i == 1 && r < 2 ? Ui.Lime : null));
            _calThr.Children.Add(T("QUALITÀ DEL COLLEGAMENTO", 11.5, Ui.TextDim, true));
            _calThr.Children.Add(Table("*,100,120,120", new[] { "Misura", "CONFORME", "DA VERIFICARE", "NON CONFORME" }, new IBrush[] { Ui.TextDim, Ui.Lime, Ui.Warn, Ui.Err }, new List<string[]> {
                new[] { "UDP · perdita di pacchetti", "fino a " + L(th.UdpLossOk), L(th.UdpLossOk) + " – " + L(th.UdpLossBad), "oltre " + L(th.UdpLossBad) },
                new[] { "UDP · jitter", "fino a " + M(th.UdpJitterMs), "oltre " + M(th.UdpJitterMs), "—" },
                new[] { "Ping a riposo · latenza mediana", "fino a " + M(th.IdleMedianMs), "oltre " + M(th.IdleMedianMs), "—" },
                new[] { "Ping a riposo · perdita", "fino a " + L(th.IdleLossBad), "—", "oltre " + L(th.IdleLossBad) },
                new[] { "Ping lungo · perdita", "fino a " + L(th.LargeLossBad), "—", "oltre " + L(th.LargeLossBad) } }));
            _calThr.Children.Add(new TextBlock { Text = "Il valore reale misurato è sempre riportato nei rapporti; le soglie personalizzate vengono marcate come tali. Per cambiarle: «Modifica soglie…».", FontSize = Ui.Fs(11.5), Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap });
        }

        // ───────────────────────── passo 2: fasi ─────────────────────────
        private void RunStarted(CableTestConfig c)
        {
            _runCtx.Children.Clear();
            _runCtx.Children.Add(T(c.IsCalibration ? "Taratura · cordone noto buono" : c.Label, 15, Ui.Lime, true)); _runCtx.Children.Add(Gap(12));
            void C(string s, string bg, string fg, string bd) => _runCtx.Children.Add(Chip(new TextBlock { Text = s }, bg, fg, bd));
            C(CableEvaluator.CategoryName(c.Category) + (c.ScaleMbps > 0 ? " · " + SpeedGauge.Short(c.ScaleMbps) : ""), "#1E293B", "#E2E8F0", "#475569");
            if (c.LengthM is double lm) C(SpeedMath.F(lm, "0.#") + " m", lm > 90 ? "#2A2008" : "#1E293B", lm > 90 ? "#F59E0B" : "#E2E8F0", lm > 90 ? "#92400E" : "#475569");
            if (c.Terminator != CableTerminator.LinkOnly && c.Host.Length > 0) C("Server di test " + c.Host, "#1E293B", "#E2E8F0", "#475569");
            var t = _session?.Calibration; if (!c.IsCalibration && t != null) C("taratura " + _session!.CalibrationTag(t.Id), "#1A2E05", "#B0FF00", "#3F6212");
            _runT0 = DateTime.Now; _runEst = EstimateSeconds(c); _toResults.IsVisible = false;
            _stepTimer?.Stop(); _stepTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; _stepTimer.Tick += (o, e) => RenderPhases(); _stepTimer.Start();
            RenderPhases();
        }
        private void RunEnded()
        {
            _stepTimer?.Stop(); _stepTimer = null;
            _toResults.IsVisible = _last != null && !(_last.Config.IsCalibration);
            RenderPhases();
        }
        private List<(string key, string title)> PlannedPhases(CableTestConfig c)
        {
            var l = new List<(string, string)>();
            if (c.Terminator == CableTerminator.LinkOnly) { l.Add(("link", "Osservazione del link")); return l; }
            l.Add(("ping", "Ping a riposo")); l.Add(("down", "Download TCP")); l.Add(("up", "Upload TCP"));
            if (c.Bidir && c.UsesIperf3) l.Add(("both", "Nei due sensi insieme"));
            if (c.Udp) l.Add(("udp", "UDP · perdita e jitter"));
            return l;
        }
        private static string PhaseKey(string ph)
        {
            var p = (ph ?? "").ToLowerInvariant();
            if (p.StartsWith("udp")) return "udp";
            if (p.Contains("due sensi")) return "both";
            if (p.StartsWith("tcp download")) return "down";
            if (p.StartsWith("tcp upload")) return "up";
            if (p.Contains("osservazione")) return "link";
            if (p.Contains("finale") || p.Contains("ripetuto") || p.Contains("completata")) return "end";
            return "ping";
        }
        private void RenderPhases()
        {
            if (_phaseList == null) return;
            var c = _liveCfg ?? _last?.Config;
            _phaseList.Children.Clear();
            if (c == null) { _phaseChip.Text = "in attesa"; _runTime.Text = "—"; _runBar.Value = 0; _stop.IsVisible = true; _phaseList.Children.Add(T("Nessuna prova in corso: inserisci il nome del cavo e premi «Avvia test» al passo 1.", 13, Ui.TextDim, false, true)); return; }
            var plan = PlannedPhases(c);
            bool running = _cts != null;
            int cur = running ? plan.FindIndex(x => x.key == PhaseKey(_phaseText)) : plan.Count;
            if (running && PhaseKey(_phaseText) == "end") cur = plan.Count;
            if (cur < 0) cur = 0;
            _phaseChip.Text = running ? (cur < plan.Count ? $"fase {cur + 1} di {plan.Count}" : "chiusura") : _last != null ? "completata" : "in attesa";
            for (int i = 0; i < plan.Count; i++)
            {
                int state = i < cur ? 0 : i == cur && running ? 1 : 2;
                string val = state == 2 ? (running ? "in attesa" : "—") : plan[i].key switch
                {
                    "ping" => double.IsNaN(_lp) || _lp < 0 ? (state == 1 ? "in corso" : "✓") : SpeedMath.F(_lp, "0.00") + " ms",
                    "down" => _gDown > 0 ? SpeedMath.F(_gDown, "0") + " Mbit/s" : running && state == 1 ? SpeedMath.F(_ld, "0") + " Mbit/s" : "—",
                    "up" => _gUp > 0 ? SpeedMath.F(_gUp, "0") + " Mbit/s" : running && state == 1 ? SpeedMath.F(_lu, "0") + " Mbit/s" : "—",
                    "both" => _gBoth > 0 ? SpeedMath.F(_gBoth, "0") + " Mbit/s" : state == 1 ? "in corso" : "—",
                    _ => state == 1 ? "in corso" : "✓"
                };
                if (!running && _last != null) val = FinalPhaseValue(plan[i].key, _last) ?? val;
                _phaseList.Children.Add(PhaseRow(state, plan[i].title, val, plan[i].key == "up" ? UpFg : plan[i].key == "down" ? DownFg : Ui.Text));
            }
            double el = running ? (DateTime.Now - _runT0).TotalSeconds : _last != null ? (_last.Finished - _last.Started).TotalSeconds : 0;
            _runTime.Text = running ? $"{Mmss(el)} / ≈ {Mmss(_runEst)}" : _last != null ? "durata " + Mmss(el) : "—";
            _runBar.Value = running ? Math.Max(0, Math.Min(100, _op.Percent)) : _last != null ? 100 : 0;
            _stop.IsVisible = running || _last == null; _toResults.IsVisible = !running && _last != null && !_last.Config.IsCalibration;
        }
        private static string? FinalPhaseValue(string key, CableTestResult r)
        {
            PhaseResult? P(Func<PhaseResult, bool> f) => r.Phases.FirstOrDefault(x => x.Ran && f(x));
            switch (key)
            {
                case "ping": return r.IdlePing?.Received > 0 ? $"{r.IdlePing.Received}/{r.IdlePing.Sent} · {SpeedMath.F(r.IdlePing.Median, "0.00")} ms" : null;
                case "down": { var p = P(x => !x.Udp && !x.Bidir && !x.Up); return p != null ? SpeedMath.F(p.Mbps, "0") + " Mbit/s" : null; }
                case "up": { var p = P(x => !x.Udp && !x.Bidir && x.Up); return p != null ? SpeedMath.F(p.Mbps, "0") + " Mbit/s" : null; }
                case "both": { var p = P(x => x.Bidir); return p != null ? SpeedMath.F(p.Mbps, "0") + " Mbit/s" : null; }
                case "udp": { var p = P(x => x.Udp); return p != null ? "✓" : null; }
                default: return null;
            }
        }
        private static Control PhaseRow(int state, string title, string value, IBrush accent)
        {
            Control icon = state == 0
                ? new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Hex("#1A2E05"), BorderBrush = Ui.Lime, BorderThickness = new Thickness(1.5), Child = new TextBlock { Text = "✓", FontSize = 12, FontWeight = FontWeight.Bold, Foreground = Ui.Lime, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }
                : state == 1 ? new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Ui.Purple, Child = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }
                : new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), BorderBrush = Hex("#475569"), BorderThickness = new Thickness(1.5) };
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*,Auto"), MinHeight = 32 };
            icon.VerticalAlignment = VerticalAlignment.Center; icon.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(icon);
            var t = T(title, 14, state == 2 ? Ui.TextDim : Ui.Text, state == 1); Grid.SetColumn(t, 1); g.Children.Add(t);
            var v = new TextBlock { Text = value, FontFamily = Ui.Mono, FontSize = Ui.Fs(12.5), Foreground = state == 2 ? Ui.TextDim : state == 1 ? accent : Ui.Text, FontWeight = state == 1 ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(v, 2); g.Children.Add(v);
            return g;
        }

        // ───────────────────────── passo 3: esito e tessere ─────────────────────────
        private void UpdateResults()
        {
            if (_kpi == null) return;
            var r = _last;
            UpdateExportMenu();
            if (r == null) { _verdictChip.IsVisible = false; _kpi.IsVisible = false; _verdictSub.Text = _session?.Entries.Count > 0 ? "Seleziona una riga dell'elenco per vederne l'esito." : "Nessuna prova ancora: torna al passo 1 e avvia il test."; return; }
            var v = r.Verdict;
            bool cal = r.Config.IsCalibration;
            var (bg, bd) = v switch { CableVerdict.Conforme => ("#14270A", "#3F6212"), CableVerdict.LinkOk => ("#0B3B39", "#0F766E"), CableVerdict.DaVerificare => ("#2A2008", "#92400E"), CableVerdict.NonValida => ("#1E293B", "#64748B"), _ => ("#3B0D0D", "#991B1B") };
            _verdictBox.Background = Hex(bg); _verdictBox.BorderBrush = Hex(bd);
            _verdictChip.IsVisible = true; _verdictChip.Background = VerdictBrush(v);
            _verdictWord.Text = (v is CableVerdict.Conforme or CableVerdict.LinkOk ? "✓  " : v == CableVerdict.DaVerificare ? "!  " : "✕  ") + (cal ? "TARATURA" : CableEvaluator.VerdictText(v));
            var e = Selected(); if (e == null || e.Result != r) e = CableSessionEntry.From(r, r.Config.Label);
            _verdictSub.Text = Summary(r, e);
            // tessere
            _kpi.Children.Clear(); _kpi.IsVisible = !r.LinkOnly;
            if (r.LinkOnly) return;
            bool bad = v is CableVerdict.NonConforme;
            string Pct(double p) => p >= 0 ? $" · {SpeedMath.F(p, "0")}% della taratura" : "";
            Control[] ts = {
                Tile("↓ DOWNLOAD", e.TcpDown >= 0 ? SpeedMath.F(e.TcpDown, "0") : "—", bad && e.PctDownShown is >= 0 and < 90 ? Ui.Err : DownFg, $"Mbit/s · {(e.TcpDown >= 0 ? SpeedMath.F(e.TcpDown / 8, "0.0") : "—")} MB/s" + Pct(e.PctDownShown), "cavo-kpi-download"),
                Tile("↑ UPLOAD", e.TcpUp >= 0 ? SpeedMath.F(e.TcpUp, "0") : "—", bad && e.PctUpShown is >= 0 and < 90 ? Ui.Err : UpFg, $"Mbit/s · {(e.TcpUp >= 0 ? SpeedMath.F(e.TcpUp / 8, "0.0") : "—")} MB/s" + Pct(e.PctUpShown), "cavo-kpi-upload"),
                Tile("PING · JITTER", e.IdlePingMs >= 0 ? SpeedMath.F(e.IdlePingMs, "0.0") + " ms" : "—", Ui.Text, (e.LoadPingMs >= 0 ? "sotto carico " + SpeedMath.F(e.LoadPingMs, "0.0") + " ms" : "a riposo") + (e.JitterMs >= 0 ? " · jitter " + SpeedMath.F(e.JitterMs, "0.00") + " ms" : ""), "cavo-kpi-ping"),
                Tile("QUALITÀ", e.UdpLossPct >= 0 ? SpeedMath.F(e.UdpLossPct, "0.00") + "%" : "—", e.UdpLossPct > CableEvaluator.Current.UdpLossOk ? Ui.Warn : Ui.Text, "UDP persi · errori scheda: " + (e.Errors >= 0 ? e.Errors.ToString() : "n.d."), "cavo-kpi-qualita") };
            for (int i = 0; i < 4; i++) { Grid.SetColumn(ts[i], i); _kpi.Children.Add(ts[i]); }
        }
        /// <summary>Frase sotto l'esito: link, duplex, errori, lunghezza e il motivo principale se non conforme.</summary>
        private static string Summary(CableTestResult r, CableSessionEntry e)
        {
            var parts = new List<string>();
            if (e.LinkMbps > 0) parts.Add("Link negoziato a " + LinkText(e.LinkMbps, e.Duplex));
            if (e.Errors == 0) parts.Add("nessun errore sulla scheda"); else if (e.Errors > 0) parts.Add($"{e.Errors} errori sulla scheda");
            var len = e.LengthM ?? r.Config.LengthM;
            if (len is double l) parts.Add("lunghezza " + SpeedMath.F(l, "0.#") + " m" + (l > 90 ? " (oltre i 90 m del link permanente: nota informativa)" : ""));
            var s = string.Join(" · ", parts);
            if (r.Verdict is not (CableVerdict.Conforme or CableVerdict.LinkOk) && e.Reason.Length > 0) s = e.Reason + (s.Length > 0 ? " · " + s : "");
            return s.Length > 0 ? s + "." : "";
        }

        /// <summary>Colonne della tabella in «Semplice»: le essenziali, come nella bozza.</summary>
        private static readonly (string h, double w)[] SimpleCols = { ("N.", 34), ("Presa / punto rete", 270), ("m", 62), ("Cat.", 66), ("↓ Download", 150), ("↑ Upload", 150), ("%", 56), ("Esito", 160), ("Ora", 60) };
        private void BuildTableHead()
        {
            var cols = Expert ? Cols : SimpleCols;
            _sesHead.ColumnDefinitions = new ColumnDefinitions(string.Join(",", cols.Select(c => c.w.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            _sesHead.Children.Clear();
            for (int i = 0; i < cols.Length; i++)
            {
                var t = new TextBlock { Text = cols[i].h, Foreground = !Expert && i == 4 ? DownFg : !Expert && i == 5 ? UpFg : Ui.Lime, FontWeight = FontWeight.SemiBold, FontSize = Ui.Fs(12) };
                Grid.SetColumn(t, i); _sesHead.Children.Add(t);
            }
        }
        private Grid SimpleRow(CableSessionEntry e, int n)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", SimpleCols.Select(c => c.w.ToString(System.Globalization.CultureInfo.InvariantCulture)))), MinHeight = 40 };
            string F(double v, string f = "0") => v < 0 || double.IsNaN(v) ? "—" : SpeedMath.F(v, f);
            var len = e.LengthM ?? e.Result?.Config.LengthM;
            double pct = new[] { e.PctDownShown, e.PctUpShown }.Where(x => x >= 0).DefaultIfEmpty(-1).Min();
            void Cell(int i, Control c) { Grid.SetColumn(c, i); g.Children.Add(c); }
            TextBlock Tx(string s, IBrush? fg = null, bool bold = false) => new TextBlock { Text = s, FontSize = Ui.Fs(12.5), Foreground = fg ?? Ui.Text, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) };
            Cell(0, Tx(n.ToString(), Ui.TextDim));
            var nm = Tx(e.Name + (e.Outlet.Length > 0 && !e.Name.Contains(e.Outlet) ? " · " + e.Outlet : "") + (e.Runs > 1 ? $" (ripetuta ×{e.Runs})" : "") + (e.Edited ? " ✎" : ""), null, true);
            if (e.Edited) ToolTip.SetTip(nm, "Misura modificata dopo la registrazione:\n" + string.Join("\n", CableEntryEditor.Lines(e)));
            Cell(1, nm);
            Cell(2, Tx(len is double l ? SpeedMath.F(l, "0.#") + (l > 90 ? " ⚠" : "") : "—", len is > 90 ? Ui.Warn : Ui.TextDim));
            Cell(3, Tx(e.CategoryText.Replace("categoria non indicata", "n.i.")));
            Control Sp(double v, IBrush fg) { var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; s.Children.Add(Inline(new TextBlock { Text = F(v), FontFamily = Ui.Mono, FontSize = Ui.Fs(13.5), FontWeight = FontWeight.Bold, Foreground = fg }, new TextBlock { Text = v >= 0 ? " Mbit/s" : "", FontSize = Ui.Fs(11), Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Bottom })); if (v >= 0) s.Children.Add(new TextBlock { Text = SpeedMath.F(v / 8.0, "0.0") + " MB/s", FontSize = Ui.Fs(11), Foreground = Ui.TextDim }); return s; }
            Cell(4, Sp(e.TcpDown, DownFg)); Cell(5, Sp(e.TcpUp, UpFg));
            Cell(6, Tx(pct >= 0 ? SpeedMath.F(pct, "0") + "%" : "—"));
            var (bg, fg, bd) = e.Verdict switch { CableVerdict.Conforme => ("#14270A", "#B0FF00", "#3F6212"), CableVerdict.LinkOk => ("#0B3B39", "#2DD4BF", "#0F766E"), CableVerdict.DaVerificare => ("#2A2008", "#F59E0B", "#92400E"), CableVerdict.NonValida => ("#1E293B", "#CBD5E1", "#64748B"), _ => ("#3B0D0D", "#F87171", "#991B1B") };
            var chipT = new TextBlock { Text = e.VerdictText };
            var chip = Chip(chipT, bg, fg, bd); chip.HorizontalAlignment = HorizontalAlignment.Left;
            if (e.Reason.Length > 0) ToolTip.SetTip(chip, e.Reason);
            Cell(7, chip);
            Cell(8, Tx(e.At.ToString("HH:mm"), Ui.TextDim));
            return g;
        }
    }
}
