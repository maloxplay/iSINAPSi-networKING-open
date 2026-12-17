// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net.Cctv;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;
using LibVLCSharp.Shared;

namespace ISinapsiNetworking.Modules
{
    /// <summary>16.14 · Elenco dei risultati (telecamere e registratori utilizzabili) con pannello di dettaglio, e anteprima dal vivo.</summary>
    internal sealed partial class CctvModule
    {
        internal DataGrid ResultsGrid = null!;
        internal TextBox ResultsSearch = null!;
        internal ComboBox ResultsBrand = null!, DetailChannel = null!;
        internal CheckBox OnlyUsable = null!;
        internal TextBlock ResultsSummary = null!, DetailTitle = null!, DetailInfo = null!, DetailSnapText = null!;
        internal TextBox DetailStreams = null!;
        internal Image DetailSnap = null!;
        internal Button DetailPreviewBtn = null!, DetailTestBtn = null!, DetailAddBtn = null!, DetailGenBtn = null!;
        internal List<CctvResultRow> ResultRows = new List<CctvResultRow>();
        internal List<CctvResultRow> VisibleRows = new List<CctvResultRow>();
        internal string SortColumn = "Ip"; internal bool SortDesc;
        internal CctvResultRow? SelectedRow;
        readonly Dictionary<string, byte[]> _thumbs = new Dictionary<string, byte[]>();
        int _thumbSeq;
        /// <summary>Apparati esclusi dal generatore con «Usa nel generatore» (vuoto = tutti).</summary>
        internal readonly HashSet<string> GeneratorExcluded = new HashSet<string>();
        internal CctvPreviewWindow? PreviewWindow;

        // 16.17: colonne larghe abbastanza per intestazioni e valori interi (MAC di 17 caratteri, ONVIF, HTTP, Canali, Codec, Risoluzione, fps, Stato)
        static readonly (string header, string path, double width)[] ResultColumns =
        {
            ("", "Icon", 34), ("🔑", "KeyIcon", 30), ("Stato", "StatusText", 250), ("IP", "Ip", 120), ("MAC", "Mac", 160), ("Marca", "Brand", 130), ("Modello", "Model", 150),
            ("Firmware", "Firmware", 120), ("ONVIF", "OnvifState", 90), ("RTSP", "RtspState", 100), ("HTTP", "HttpState", 88), ("Canali", "Channels", 84), ("Codec", "Codec", 88),
            ("Risoluzione", "Resolution", 124), ("fps", "FpsText", 64), ("Accesso", "Auth", 140)
        };

        Control ResultsCard()
        {
            ResultsGrid = new DataGrid
            {
                Name = "tvcc-risultati", AutoGenerateColumns = false, IsReadOnly = true, CanUserSortColumns = true, CanUserResizeColumns = true,
                SelectionMode = DataGridSelectionMode.Single, Height = 260, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HeadersVisibility = DataGridHeadersVisibility.Column
            };
            foreach (var (h, p, w) in ResultColumns)
                ResultsGrid.Columns.Add(new DataGridTextColumn { Header = h, Binding = new Avalonia.Data.ReflectionBinding(p), Width = new DataGridLength(w), SortMemberPath = p, Tag = p });
            ResultsGrid.Sorting += (_, e) =>
            {
                var p = e.Column.SortMemberPath; if (string.IsNullOrEmpty(p)) return;
                if (SortColumn == p) SortDesc = !SortDesc; else { SortColumn = p; SortDesc = false; }
                e.Handled = true; RefreshResults();
            };
            ResultsGrid.SelectionChanged += (_, _) => { SelectedRow = ResultsGrid.SelectedItem as CctvResultRow; ShowDetail(); if (SelectedRow != null) PrefillDetail(SelectedRow); };
            ResultsGrid.LoadingRow += (_, e) => { if (e.Row.DataContext is CctvResultRow rr) { e.Row.Opacity = rr.Unconfirmed || rr.StreamOff ? 0.6 : 1; ToolTip.SetTip(e.Row, rr.Ip + " · " + rr.StatusText + (rr.Hint.Length > 0 ? " · " + rr.Hint : "")); } }; // 16.17: stato intero nel suggerimento
            ResultsSearch = Ui.Input("", 220, "cerca IP, MAC, marca, modello…"); ResultsSearch.Name = "tvcc-risultati-cerca";
            ResultsSearch.TextChanged += (_, _) => RefreshResults();
            ResultsBrand = Ui.Combo(220, new object[] { "Tutte le marche" }, 0); ResultsBrand.Name = "tvcc-risultati-marca";
            ResultsBrand.SelectionChanged += (_, _) => RefreshResults();
            OnlyUsable = Ui.Check("Solo utilizzabili", false); OnlyUsable.Name = "tvcc-risultati-solo-ok";
            OnlyUsable.IsCheckedChanged += (_, _) => RefreshResults();
            ResultsSummary = Plain("", false); ResultsSummary.FontWeight = FontWeight.SemiBold; ResultsSummary.Foreground = Ui.Lime; ResultsSummary.FontSize = Ui.Fs(15); ResultsSummary.Name = "tvcc-risultati-riepilogo";

            DetailTitle = new TextBlock { Name = "tvcc-dettaglio-titolo", Foreground = Ui.Lime, FontSize = Ui.Fs(15), FontWeight = FontWeight.SemiBold, Text = "Scegli una riga per vedere i dettagli." };
            DetailInfo = Plain("", true); DetailInfo.Name = "tvcc-dettaglio-info";
            DetailStreams = Ui.Output(); DetailStreams.Name = "tvcc-dettaglio-flussi"; DetailStreams.Height = 120; DetailStreams.TextWrapping = TextWrapping.Wrap;
            DetailSnap = new Image { Name = "tvcc-dettaglio-istantanea", Width = 320, Height = 190, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            DetailSnapText = Plain("", true); DetailSnapText.Name = "tvcc-dettaglio-istantanea-testo";
            DetailChannel = Ui.Combo(150, Array.Empty<object>(), -1); DetailChannel.Name = "tvcc-dettaglio-canale";
            DetailPreviewBtn = Ui.Btn("Anteprima", async () => await OpenPreviewAsync(), true); DetailPreviewBtn.Name = "tvcc-dettaglio-anteprima"; ToolTip.SetTip(DetailPreviewBtn, "Apre la finestra di anteprima video dal vivo (o istantanea) del canale selezionato.");
            DetailTestBtn = Ui.Btn("Testa", async () => await TestSelectedAsync()); DetailTestBtn.Name = "tvcc-dettaglio-testa"; ToolTip.SetTip(DetailTestBtn, "Verifica subito raggiungibilità, codec e risoluzione dei flussi di questo apparato.");
            DetailAddBtn = Ui.Btn("Aggiungi alla lista", () => AddSelectedToList()); DetailAddBtn.Name = "tvcc-dettaglio-aggiungi";
            DetailGenBtn = Ui.Btn("Usa nel generatore", async () => await UseInGeneratorAsync(), true); DetailGenBtn.Name = "tvcc-dettaglio-generatore";
            ToolTip.SetTip(DetailAddBtn, "Tiene l'apparato in elenco e lo porta al passo 3 «Verifica canali» se non è ancora stato verificato.");
            ToolTip.SetTip(DetailGenBtn, "Prepara i file del passo 4 con i canali di questo apparato (premilo di nuovo su un altro apparato per aggiungerlo, oppure «Tutti» per tornare a tutti).");

            var detail = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 8, 0, 0) };
            var left = new StackPanel { Children = { DetailTitle, DetailInfo, DetailStreams, Ui.Row(Ui.Label("Canale"), DetailChannel, DetailPreviewBtn, DetailTestBtn, DetailAddBtn, DetailGenBtn), DetailCredRow() } };
            var right = new StackPanel { Margin = new Thickness(12, 0, 0, 0), Children = { DetailSnap, DetailSnapText } };
            Grid.SetColumn(right, 1); detail.Children.Add(left); detail.Children.Add(right);
            return Ui.Card(new StackPanel { Children = { Ui.TitleBox("Telecamere e registratori trovati"),
                Plain("Elenco degli apparati video trovati con le loro caratteristiche. Verde = almeno un flusso funziona. Scegli una riga per vedere i flussi, l'istantanea e l'anteprima. Le password sono sempre nascoste.", true),
                Ui.Row(Ui.Label("Marca"), ResultsBrand, ResultsSearch, OnlyUsable), ResultsSummary, ResultsGrid, detail } });
        }

        internal void RefreshResults()
        {
            if (ResultsGrid == null) return;
            ResultRows = CctvResults.Rows(Devices);
            try { ApplyKeyIcons(); } catch { }
            var brands = CctvResults.Brands(ResultRows);
            var cur = ResultsBrand.SelectedItem as string ?? "Tutte le marche";
            if (!(ResultsBrand.ItemsSource as IEnumerable<object>)!.Cast<string>().SequenceEqual(brands)) { ResultsBrand.ItemsSource = brands.Cast<object>().ToList(); ResultsBrand.SelectedItem = brands.Contains(cur) ? cur : brands[0]; }
            var brand = ResultsBrand.SelectedItem as string ?? "";
            var sel = SelectedRow?.Ip;
            var rows = CctvResults.Filter(ResultRows, ResultsSearch.Text ?? "", brand);
            if (OnlyUsable.IsChecked == true) rows = rows.Where(r => r.Usable).ToList();
            else rows = rows; // tutti gli apparati, anche «da verificare» e «non confermato»
            VisibleRows = CctvResults.Sort(rows, SortColumn, SortDesc);
            ResultsGrid.ItemsSource = VisibleRows;

            var ok = ResultRows.Count(r => r.Usable);
            ResultsSummary.Text = CctvSummary.Bar(ResultRows) + (ResultRows.Count > 0 ? $" · mostrati {VisibleRows.Count}" : "");
            var hints = ResultRows.Select(r => r.Hint).Where(h => h.Length > 0).Distinct().ToList();
            if (hints.Count > 0) ResultsSummary.Text += "\n" + string.Join("\n", hints);
            if (RouteWarning.Length > 0) ResultsSummary.Text += "\n" + RouteWarning;
            if (sel != null) { var again = VisibleRows.FirstOrDefault(r => r.Ip == sel); if (again != null) ResultsGrid.SelectedItem = again; }
        }

        CctvChannel? DetailCh()
        {
            var d = SelectedRow?.Device; if (d == null || d.Channels.Count == 0) return null;
            var i = DetailChannel.SelectedIndex; return i >= 0 && i < d.Channels.Count ? d.Channels[i] : d.Channels[0];
        }

        void ShowDetail()
        {
            if (DetailTitle == null) return;
            var row = SelectedRow;
            if (row == null) { DetailTitle.Text = "Scegli una riga per vedere i dettagli."; DetailInfo.Text = ""; DetailStreams.Text = ""; DetailSnap.Source = null; DetailSnapText.Text = ""; return; }
            var d = row.Device;
            DetailTitle.Text = d.Ip + " · " + (d.Vendor.Length > 0 ? d.Vendor : "marca non riconosciuta") + (d.Model.Length > 0 ? " " + d.Model : "") + (d.IsRecorder ? " · registratore" : "");
            DetailInfo.Text = $"Stato: {row.StatusText} · Accesso: {row.Auth} · Protocollo: {row.Protocol} · ONVIF: {row.Onvif} · Porta RTSP: {row.RtspPort} · MAC: {(d.Mac.Length > 0 ? d.Mac : "non letto")}" +
                (d.Firmware.Length > 0 ? " · Firmware: " + d.Firmware : "") + (d.Serial.Length > 0 ? " · Numero di serie: " + d.Serial : "") + (d.Notes.Length > 0 ? "\n" + d.Notes : "") + (d.DefaultCredWarning.Length > 0 ? "\n" + d.DefaultCredWarning : "");
            var lines = CctvResults.StreamLines(d, CredFor(d));
            DetailStreams.Text = lines.Count > 0 ? string.Join("\n", lines) : "Nessun flusso ancora noto: premi «Verifica canali» (passo 3).";
            var chans = d.Channels.Select(c => (object)("Canale " + c.Number)).ToList();
            DetailChannel.ItemsSource = chans; DetailChannel.SelectedIndex = chans.Count > 0 ? 0 : -1;
            _ = LoadThumbAsync(d);
        }

        async Task LoadThumbAsync(CctvDevice d)
        {
            var seq = ++_thumbSeq;
            var ch = d.Channels.FirstOrDefault();
            if (ch == null) { DetailSnap.Source = null; DetailSnapText.Text = "Istantanea disponibile dopo «Verifica canali»."; return; }
            if (!_thumbs.TryGetValue(d.Ip + "/" + ch.Number, out var png))
            {
                DetailSnapText.Text = "lettura dell'istantanea…"; DetailSnap.Source = null;
                var (jpeg, msg) = await Engine.SnapshotAsync(d, ch, CredFor(d), CancellationToken.None);
                if (jpeg == null) { if (seq == _thumbSeq) DetailSnapText.Text = msg; return; }
                try { using var ms = new MemoryStream(jpeg); var b = new Bitmap(ms); using var o = new MemoryStream(); b.Save(o); png = o.ToArray(); _thumbs[d.Ip + "/" + ch.Number] = png; }
                catch { if (seq == _thumbSeq) DetailSnapText.Text = "istantanea non leggibile"; return; }
                if (!Snapshots.Any(s => s.caption.StartsWith(d.Ip + " "))) Snapshots.Add((d.Ip + " · canale " + ch.Number + " · " + DateTime.Now.ToString("HH:mm:ss"), png));
            }
            if (seq != _thumbSeq) return;
            try { DetailSnap.Source = new Bitmap(new MemoryStream(png)); DetailSnapText.Text = "Istantanea del canale " + ch.Number; } catch { }
        }

        internal async Task OpenPreviewAsync()
        {
            var d = SelectedRow?.Device;
            if (d == null) { await Dialogs.Show(_ctx.MainWindow, "Scegli prima una telecamera nell'elenco.", Title); return; }
            var ch = DetailCh();
            if (ch == null || (ch.Main == null && ch.Sub == null)) { await Dialogs.Show(_ctx.MainWindow, "Per questa telecamera non si conosce ancora l'indirizzo del video: premi «Verifica canali» (passo 3) oppure usa il costruttore di indirizzi in «Esperto».", Title); return; }
            if (PreviewWindow != null) { try { PreviewWindow.Close(); } catch { } }
            PreviewWindow = new CctvPreviewWindow(this, d, ch);
            PreviewWindow.Show(_ctx.MainWindow);
        }

        internal async Task TestSelectedAsync()
        {
            var d = SelectedRow?.Device; var ch = DetailCh();
            if (d == null) return;
            if (ch == null) { await Engine.ResolveAsync(d, CredFor(d), new Progress<string>(Log), CancellationToken.None); RefreshDevices(); Reselect(d.Ip); return; }
            await Engine.VerifyAllAsync(d, CredFor(d), null, CancellationToken.None);
            RefreshDevices(); Reselect(d.Ip);
            var s = ch.Main ?? ch.Sub;
            _ctx.Notify(d.Ip + " canale " + ch.Number + ": " + (s?.Verified == true ? "funziona" : s?.VerifyNote ?? "non verificato"), s?.Verified != true);
        }

        void Reselect(string ip) { var r = VisibleRows.FirstOrDefault(x => x.Ip == ip); if (r != null) { ResultsGrid.SelectedItem = r; SelectedRow = r; } ShowDetail(); }

        internal void AddSelectedToList()
        {
            var d = SelectedRow?.Device; if (d == null) return;
            if (!Devices.Contains(d)) Devices.Add(d);
            RefreshDevices(); Reselect(d.Ip);
            _ctx.Notify(d.Ip + (d.Channels.Count == 0 ? " in elenco: premi «Verifica canali» (passo 3)" : " già in elenco"), false);
        }

        internal async Task UseInGeneratorAsync()
        {
            var d = SelectedRow?.Device; if (d == null) return;
            // primo uso: solo questo apparato; usi successivi: lo si aggiunge
            if (GeneratorExcluded.Count == 0 && !GeneratorOnlyMode) { GeneratorExcluded.UnionWith(Devices.Select(x => x.Ip)); GeneratorOnlyMode = true; }
            GeneratorExcluded.Remove(d.Ip);
            await GenerateAsync();
            _ctx.Status("TVCC: generatore con " + string.Join(", ", Devices.Where(x => !GeneratorExcluded.Contains(x.Ip)).Select(x => x.Ip)));
        }
        internal bool GeneratorOnlyMode;
        internal void UseAllInGenerator() { GeneratorExcluded.Clear(); GeneratorOnlyMode = false; }

        // ---------------------------------------------------------------- libvlc
        internal Func<Task<bool>>? ConfirmDownloadOverride;          // test
        internal Func<string, IProgress<double>?, CancellationToken, Task<byte[]>>? DownloadOverride;   // test
        internal Func<bool>? LibVlcReadyOverride;                    // test
        internal string LibVlcDir => LibVlcRuntime.Dir(AppPaths.Data);
        static bool _vlcCoreInit; static string _vlcInitError = "";

        internal bool LibVlcReady()
        {
            if (LibVlcReadyOverride != null) return LibVlcReadyOverride();
            if (!OperatingSystem.IsWindows() || !LibVlcRuntime.IsInstalled(LibVlcDir)) return false;
            if (_vlcCoreInit) return _vlcInitError.Length == 0;
            _vlcCoreInit = true;
            try { LibVLCSharp.Shared.Core.Initialize(LibVlcDir); }
            catch (Exception ex) { _vlcInitError = ex.GetType().Name; FileLog.Write("TVCC: libvlc non caricabile (" + ex.GetType().Name + ")"); }
            return _vlcInitError.Length == 0;
        }

        /// <summary>Chiede se scaricare il runtime libvlc ufficiale (circa 145 MB) nella cartella dati. true se poi è pronto.</summary>
        internal async Task<bool> EnsureLibVlcAsync(Window owner)
        {
            if (LibVlcReady()) return true;
            if (!OperatingSystem.IsWindows() && LibVlcReadyOverride == null) return false;
            bool yes;
            if (ConfirmDownloadOverride != null) yes = await ConfirmDownloadOverride();
            else yes = await Dialogs.Show(owner, "Per vedere il video dal vivo serve il componente video di VLC (libvlc di VideoLAN, licenza LGPL, circa 145 MB).\n\nScaricarlo ora dal sito ufficiale e salvarlo nella cartella dati del programma (cartella libvlc)? Il file viene controllato con l'impronta sha256.\n\nSe scegli No, l'anteprima mostra le istantanee aggiornate ogni secondo.", "TVCC · anteprima", yesNo: true, defaultNo: false) == DlgResult.Yes;
            if (!yes) return false;
            _ctx.Notify("Scaricamento del componente video in corso…", false);
            var (o, msg) = await LibVlcRuntime.InstallAsync(LibVlcDir, DownloadOverride ?? LibVlcRuntime.HttpDownload, null, CancellationToken.None);
            FileLog.Write("TVCC libvlc: " + msg);
            _ctx.Notify(msg, o != LibVlcOutcome.Ready);
            _vlcCoreInit = false;
            return o == LibVlcOutcome.Ready && LibVlcReady();
        }
    }

    /// <summary>Finestra ridimensionabile di anteprima di un canale (principale o secondario): LibVLC se disponibile, altrimenti istantanee ogni secondo.</summary>
    internal sealed class CctvPreviewWindow : Window
    {
        readonly CctvModule _m; readonly CctvDevice _d; readonly CctvChannel _ch;
        internal ComboBox StreamSel = null!, Transport = null!;
        internal Button PlayBtn = null!, StopBtn = null!, VlcBtn = null!;
        internal TextBlock Overlay = null!, Status = null!;
        internal Image SnapView = null!;
        internal LibVLCSharp.Avalonia.VideoView? Video;
        LibVLC? _lib; MediaPlayer? _player;
        internal PreviewMode Mode;
        internal bool Playing;
        CancellationTokenSource? _snapCts;
        DispatcherTimer? _stats;
        long _lastBytes; DateTime _lastStats = DateTime.MinValue;
        internal int SnapCount; internal string LastSnapMessage = "";
        internal bool SnapshotsOnly;   // test: niente finestre di conferma

        public CctvPreviewWindow(CctvModule m, CctvDevice d, CctvChannel ch)
        {
            _m = m; _d = d; _ch = ch;
            Title = "TVCC · anteprima " + d.Ip + " · canale " + ch.Number;
            Width = 900; Height = 600; MinWidth = 480; MinHeight = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = new SolidColorBrush(Color.Parse("#07080d"));
            StreamSel = Ui.Combo(150, new object[] { "principale", "secondario" }, ch.Main == null ? 1 : 0); StreamSel.Name = "tvcc-prev-flusso";
            Transport = Ui.Combo(110, new object[] { "TCP", "UDP" }, 0); Transport.Name = "tvcc-prev-trasporto";
            PlayBtn = Ui.Btn("▶ Avvia", async () => await PlayAsync(), true); PlayBtn.Name = "tvcc-prev-avvia"; ToolTip.SetTip(PlayBtn, "Avvia la riproduzione video del canale selezionato.");
            StopBtn = Ui.Btn("■ Ferma", () => Stop()); StopBtn.Name = "tvcc-prev-ferma"; ToolTip.SetTip(StopBtn, "Ferma la riproduzione video in corso.");
            VlcBtn = Ui.Btn("Apri in VLC", () => OpenInVlc()); VlcBtn.Name = "tvcc-prev-vlc"; ToolTip.SetTip(VlcBtn, "Apre l'indirizzo RTSP del canale nel programma VLC installato sul PC.");
            VlcBtn.IsVisible = VlcPath().Length > 0;
            StreamSel.SelectionChanged += async (_, _) => { if (Playing) { Stop(); await PlayAsync(); } };
            Transport.SelectionChanged += async (_, _) => { if (Playing && Mode == PreviewMode.LibVlc) { Stop(); await PlayAsync(); } };
            Overlay = new TextBlock { Name = "tvcc-prev-overlay", Foreground = new SolidColorBrush(Color.Parse("#B0FF00")), FontFamily = Ui.Mono, FontSize = Ui.Fs(13), Margin = new Thickness(8) };
            Status = new TextBlock { Name = "tvcc-prev-stato", Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 4) };
            SnapView = new Image { Name = "tvcc-prev-istantanea", Stretch = Stretch.Uniform };
            var stage = new Panel { Background = Brushes.Black, Children = { SnapView } };
            var ov = new Border { Background = new SolidColorBrush(Color.FromArgb(150, 7, 8, 13)), CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8), Child = Overlay };
            stage.Children.Add(ov);
            var top = new DockPanel { Margin = new Thickness(8, 8, 8, 4) };
            top.Children.Add(Ui.Row(Ui.Label("Flusso"), StreamSel, Ui.Label("Trasporto"), Transport, PlayBtn, StopBtn, VlcBtn));
            DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(Status, Dock.Bottom);
            Content = new DockPanel { Children = { top, Status, stage } };
            Opened += async (_, _) => await PlayAsync();
            Closing += (_, _) => Stop();
            Closed += (_, _) => { try { _player?.Dispose(); _lib?.Dispose(); } catch { } };
        }

        internal bool Sub => StreamSel.SelectedIndex == 1;
        internal CctvStream? Current => PreviewLogic.Pick(_ch, Sub);
        CctvCredentials? Cred => _m.CredFor(_d);

        string VlcPath()
        {
            if (!OperatingSystem.IsWindows()) return "";
            return LibVlcRuntime.FindVlc(k => Environment.GetEnvironmentVariable(k), File.Exists);
        }

        internal async Task PlayAsync()
        {
            var s = Current;
            if (s == null) { Status.Text = "Nessun flusso per questo canale."; return; }
            Playing = true;
            var ready = SnapshotsOnly ? false : _m.LibVlcReady();
            if (!ready && !SnapshotsOnly) ready = await _m.EnsureLibVlcAsync(this);
            Mode = PreviewLogic.Choose(ready);
            if (Mode == PreviewMode.LibVlc && StartLibVlc(s)) return;
            Mode = PreviewMode.Snapshots;
            StartSnapshots();
        }

        bool StartLibVlc(CctvStream s)
        {
            try
            {
                _lib ??= new LibVLC("--no-video-title-show", "--quiet", "--no-osd");
                if (_player == null)
                {
                    _player = new MediaPlayer(_lib);
                    _player.EncounteredError += (_, _) => Dispatcher.UIThread.Post(() => { Status.Text = "Il video non parte: passo alle istantanee aggiornate ogni secondo."; Stop(); Mode = PreviewMode.Snapshots; Playing = true; StartSnapshots(); });
                    Video = new LibVLCSharp.Avalonia.VideoView { MediaPlayer = _player };
                    ((Panel)((DockPanel)Content!).Children[2]).Children.Insert(0, Video);
                }
                Video!.IsVisible = true; SnapView.IsVisible = false;
                var media = new Media(_lib, CctvUrl.Strip(s.Url), FromType.FromLocation);
                foreach (var o in PreviewLogic.MediaOptions(Transport.SelectedIndex == 1)) media.AddOption(o);
                var c = Cred;
                if (c != null && !c.IsEmpty) { media.AddOption(":rtsp-user=" + c.User); media.AddOption(":rtsp-pwd=" + c.Password); }
                _player.Play(media);
                media.Dispose();
                Status.Text = "Video dal vivo (" + (Transport.SelectedIndex == 1 ? "UDP" : "TCP") + ") · flusso " + (s.Kind == "sub" ? "secondario" : "principale");
                _lastBytes = 0; _lastStats = DateTime.MinValue;
                _stats ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _stats.Tick -= StatsTick; _stats.Tick += StatsTick; _stats.Start();
                UpdateOverlay(s, null);
                return true;
            }
            catch (Exception ex) { FileLog.Write("TVCC anteprima: libvlc non utilizzabile (" + ex.GetType().Name + ")"); Status.Text = "Componente video non utilizzabile: anteprima con istantanee."; return false; }
        }

        void StatsTick(object? sender, EventArgs e)
        {
            if (_player == null || Mode != PreviewMode.LibVlc) return;
            try
            {
                var s = Current; double? kbps = null;
                var media = _player.Media;
                if (media != null)
                {
                    var st = media.Statistics;
                    var now = DateTime.UtcNow;
                    long bytes = st.ReadBytes;
                    if (_lastStats != DateTime.MinValue && bytes >= _lastBytes) { var dt = (now - _lastStats).TotalSeconds; if (dt > 0) kbps = (bytes - _lastBytes) * 8.0 / 1000.0 / dt; }
                    _lastBytes = bytes; _lastStats = now;
                    media.Dispose();
                }
                float fps = _player.Fps;
                uint w = 0, h = 0; _player.Size(0, ref w, ref h);
                UpdateOverlay(s, kbps, fps, (int)w, (int)h);
            }
            catch { }
        }

        void UpdateOverlay(CctvStream? s, double? kbps, float liveFps = 0, int liveW = 0, int liveH = 0)
        {
            var parts = new List<string> { _d.Ip + " · canale " + _ch.Number + " · " + (s?.Kind == "sub" ? "secondario" : "principale") };
            var codec = s?.Codec ?? ""; if (codec.Length > 0) parts.Add(codec);
            if (liveW > 0 && liveH > 0) parts.Add(liveW + "x" + liveH); else if (s != null && s.Resolution.Length > 0) parts.Add(s.Resolution);
            if (liveFps > 0) parts.Add(liveFps.ToString("0.#") + " fps"); else if (s != null && s.Fps > 0) parts.Add(s.Fps.ToString("0.#") + " fps");
            if (kbps.HasValue && kbps.Value > 0) parts.Add(kbps.Value.ToString("0") + " kbit/s"); else if (s != null && s.BitrateKbps > 0) parts.Add(s.BitrateKbps + " kbit/s");
            Overlay.Text = string.Join(" · ", parts);
        }

        internal Func<Task<(byte[]? jpeg, string message)>>? SnapshotOverride;   // test
        void StartSnapshots()
        {
            _stats?.Stop();
            if (Video != null) Video.IsVisible = false;
            SnapView.IsVisible = true;
            Status.Text = "Anteprima con istantanee aggiornate ogni secondo (il video dal vivo richiede il componente di VLC).";
            UpdateOverlay(Current, null);
            _snapCts?.Cancel(); var cts = _snapCts = new CancellationTokenSource();
            _ = SnapshotLoopAsync(cts.Token);
        }

        async Task SnapshotLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                var t0 = Stopwatch.StartNew();
                try
                {
                    var (jpeg, msg) = SnapshotOverride != null ? await SnapshotOverride() : await _m.Engine.SnapshotAsync(_d, _ch, Cred, ct);
                    LastSnapMessage = msg;
                    if (jpeg != null)
                    {
                        using var ms = new MemoryStream(jpeg); var bmp = new Bitmap(ms);
                        var old = SnapView.Source as Bitmap; SnapView.Source = bmp; old?.Dispose(); SnapCount++;
                    }
                    else if (SnapCount == 0) Status.Text = "Anteprima non disponibile: " + msg;
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { LastSnapMessage = ex.GetType().Name; }
                try { await Task.Delay(PreviewLogic.NextDelayMs(t0.ElapsedMilliseconds), ct); } catch (OperationCanceledException) { break; }
            }
        }

        internal void Stop()
        {
            Playing = false;
            _snapCts?.Cancel(); _snapCts = null;
            _stats?.Stop();
            try { if (_player != null && _player.IsPlaying) { var p = _player; Task.Run(() => { try { p.Stop(); } catch { } }); } } catch { }
            Status.Text = "Fermo.";
        }

        void OpenInVlc()
        {
            var s = Current; var path = VlcPath();
            if (s == null || path.Length == 0) return;
            try
            {
                // File M3U temporaneo nella cartella dati, aperto con il programma predefinito (VLC se installato) e cancellato dopo 2 minuti:
                // così la password non compare tra i processi né nei registri.
                var dir = SafeIo.EnsureDir(Path.Combine(_m.Ctx.ExportDir, "TVCC-anteprima"));
                foreach (var f in Directory.GetFiles(dir, "*.m3u")) try { if (File.GetLastWriteTime(f) < DateTime.Now.AddMinutes(-2)) File.Delete(f); } catch { }
                var m3u = Path.Combine(dir, "anteprima-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".m3u");
                SafeIo.WriteAllText(m3u, "#EXTM3U\n#EXTVLCOPT:rtsp-" + (Transport.SelectedIndex == 1 ? "udp" : "tcp") + "\n" + CctvUrl.Apply(s.Url, Cred) + "\n", new System.Text.UTF8Encoding(false));
                ExportOpener.OpenFile(_m.Ctx, m3u);
                _ = Task.Delay(TimeSpan.FromMinutes(2)).ContinueWith(_ => { try { File.Delete(m3u); } catch { } });
            }
            catch (Exception ex) { Status.Text = "VLC non avviato: " + ex.GetType().Name; }
        }
    }
}
