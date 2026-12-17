// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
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
    /// <summary>Speed test: tachimetro condiviso con il Collaudo cavi/link e storico locale dei risultati (filtri, ordinamento, grafico, confronto, CSV/PDF, importazione).</summary>
    internal sealed partial class SpeedModule
    {
        private ResponsiveChart _gauge = null!;
        private TextBox _stLabel = null!;
        private DispatcherTimer? _gAnim;
        private double _gTarget, _gNeedle, _gDown = -1, _gUp = -1, _gPing = double.NaN;
        private string _gActive = "idle";
        private double _gScale = 1000;

        private static Bitmap Bmp(byte[] png) { using var ms = new MemoryStream(png); return new Bitmap(ms); }

        /// <summary>Scheda che porta la rotta predefinita (prima scheda attiva con gateway), per lo storico e il fondo scala.</summary>
        internal static string DefaultAdapter() => NicSelect.Pick(NicSelect.Read())?.Name ?? DefaultNic()?.Name ?? ""; // alpha14: rotta predefinita effettiva, escluse virtuali/VPN
        private static NetworkInterface? DefaultNic()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .OrderBy(n => LinkProbe.IsVirtual(n) ? 1 : 0)
                    .FirstOrDefault(n => { try { return n.GetIPProperties().GatewayAddresses.Any(g => g.Address != null && !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)); } catch { return false; } });
            }
            catch { return null; }
        }
        /// <summary>Fondo scala automatico dalla velocità della scheda (100 M, 1 G, 2,5 G, 10 G); 1 G se non leggibile.</summary>
        internal static double AutoScale(long linkMbps) => linkMbps <= 0 ? 1000 : linkMbps <= 100 ? 100 : linkMbps <= 1000 ? 1000 : linkMbps <= 2500 ? 2500 : linkMbps <= 5000 ? 5000 : 10000;

        private GaugeState Gs() => new GaugeState { FullScale = _gScale, MeasuredLimit = double.MaxValue, ScaleCaption = "Internet · scala " + SpeedGauge.Short(_gScale) + "bit/s", Value = _gNeedle, Down = _gDown, Up = _gUp,
            Ping = _gPing, Active = _gActive, Jitter = double.NaN, Phase = _gActive switch { "ping" => "PING · latenza", "down" => "DOWNLOAD", "up" => "UPLOAD", "done" => "completato", _ => "pronto" },
            Caption = _gActive == "up" ? "upload" : _gActive == "down" ? "download" : "" };
        private void DrawGauge(GaugeState g) { try { _gauge.SetRenderer((w, h, sc) => ClusterGauge.Render(g, w, h, sc)); } catch (Exception ex) { Diag.Write("Tachimetro speed test", ex); } }

        private void ResetGauge()
        {
            var nic = DefaultNic(); long sp = 0; try { sp = nic != null && nic.Speed > 0 ? nic.Speed / 1_000_000 : 0; } catch { }
            _gScale = AutoScale(CableEvaluator.PlausibleSpeed(sp));
            _gNeedle = 0; _gTarget = 0; _gDown = _gUp = -1; _gPing = double.NaN; _gActive = "idle";
            DrawGauge(Gs());
        }
        private void BeginGauge()
        {
            ResetGauge(); _gActive = "ping";
            _gAnim?.Stop();
            _gAnim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _gAnim.Tick += (o, e) => { _gNeedle += (_gTarget - _gNeedle) * 0.35; DrawGauge(Gs()); };
            _gAnim.Start();
        }
        private void GaugeSample(string ph, double mbps)
        {
            var a = ph == "Download" ? "down" : ph == "Upload" ? "up" : ph == "Latenza" ? "ping" : _gActive;
            if (a != _gActive && a == "up") _gTarget = 0;
            _gActive = a;
            if (mbps > 0) { _gTarget = mbps; if (a == "down") _gDown = mbps; else if (a == "up") _gUp = mbps; }
        }
        private void EndGauge() { _gAnim?.Stop(); _gAnim = null; }
        internal void FinalGauge(SpeedResult r)
        {
            EndGauge();
            _gDown = r.DownMbps; _gUp = r.UpMbps; _gPing = r.PingMedianMs; _gActive = "done";
            DrawGauge(FinalState(r));
        }
        /// <summary>Stato finale del tachimetro (schermo ed export): stessa lancetta, tessere PING/DOWNLOAD/UPLOAD/JITTER.</summary>
        internal GaugeState FinalState(SpeedResult r)
        {
            var g = new GaugeState { FullScale = _gScale, MeasuredLimit = double.MaxValue, ScaleCaption = "Internet · scala " + SpeedGauge.Short(_gScale) + "bit/s", Down = r.DownMbps, Up = r.UpMbps,
                Ping = r.PingMedianMs, PingMin = r.PingMinMs, Jitter = r.JitterMs, Active = "done", Phase = "completato", Value = r.DownMbps, Secondary = r.UpMbps, Done = true, Caption = "download", Footer = r.Server };
            return g;
        }
        /// <summary>Solo test e banco: tachimetro a metà prova.</summary>
        internal void GaugeForTest(string ph, double needle, double down, double up, double ping) { _gActive = ph; _gNeedle = needle; _gDown = down; _gUp = up; _gPing = ping; DrawGauge(Gs()); }

        // ================================================================== storico
        private SpeedHistory _hist = new SpeedHistory();
        private bool _histLoaded;
        private TextBox _hFilter = null!; private ComboBox _hKind = null!, _hSort = null!; private CheckBox _hDesc = null!;
        private CalendarDatePicker _hFrom = null!, _hTo = null!;
        private StackPanel _hRows = null!; private ResponsiveChart _hChart = null!; private TextBlock _hInfo = null!, _hFolder = null!, _hCmp = null!;
        private readonly HashSet<string> _hSel = new HashSet<string>();
        private OperationBar _opHist = null!;

        internal string HistoryFolder()
        {
            var f = _ctx.Data.SpeedHistoryFolder ?? "";
            return f.Trim().Length > 0 ? f : Path.Combine(AppPaths.Data, "Storico");
        }
        internal SpeedHistory History { get { EnsureHistory(); return _hist; } }
        private void EnsureHistory()
        {
            if (_histLoaded) return;
            _histLoaded = true;
            try { _hist = SpeedHistoryStore.Load(HistoryFolder()); }
            catch (Exception ex) { Diag.Write("Storico speed test", ex); _hist = new SpeedHistory(); }
        }
        internal void AddHistory(SpeedHistoryEntry e)
        {
            EnsureHistory();
            e.AppVersion = Brand.Version;
            if (SpeedHistoryStore.Merge(_hist, new SpeedHistory { Entries = { e } }) == 0) return;
            SaveHistory();
            RefreshHistory();
        }
        private void SaveHistory()
        {
            try { SpeedHistoryStore.Save(_hist, HistoryFolder()); }
            catch (Exception ex) { Diag.Write("Storico speed test", ex); _ctx.Notify("⚠ Storico speed test non salvato. " + SafeIo.Describe(ex), true); }
        }

        private static readonly (string h, double w)[] HCols = { ("", 30), ("Data e ora", 128), ("Tipo", 70), ("Server", 230), ("ISP / IP", 170), ("Scheda", 120), ("Etichetta · luogo", 170), ("Ping", 60), ("Jitter", 60), ("↓ Mbit/s", 84), ("↑ Mbit/s", 84) };

        private Control HistoryView()
        {
            _hFolder = new TextBlock { Name = "st-storico-cartella", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap };
            var chg = Ui.Btn("Cambia cartella…", () => _ = ChangeFolder()); chg.Name = "st-storico-cambia";
            var open = Ui.Btn("Apri cartella", () => { try { ExportOpener.OpenFolder(_ctx, SafeIo.EnsureDir(HistoryFolder())); } catch (Exception ex) { _ = Dialogs.Show(_ctx.MainWindow, "Cartella dello storico non disponibile. " + SafeIo.Describe(ex), Brand.Name, warning: true); } }); open.Name = "st-storico-apri";
            var imp = Ui.Btn("Importa storico…", () => _ = ImportHistory()); imp.Name = "st-storico-importa";
            ToolTip.SetTip(imp, "Unisce uno storico salvato (speedtest-storico.json o .csv) senza duplicati.");
            _hFilter = Ui.Input("", 240, "cerca server, ISP, scheda, etichetta…"); _hFilter.Name = "st-storico-filtro"; _hFilter.TextChanged += (o, e) => RefreshHistory();
            _hKind = Ui.Combo(120, new object[] { "Tutti", "Internet", "LAN" }, 0); _hKind.Name = "st-storico-tipo"; _hKind.SelectionChanged += (o, e) => RefreshHistory();
            _hFrom = new CalendarDatePicker { Name = "st-storico-dal", Width = 140, Margin = new Thickness(0, 0, 8, 6), Watermark = "dal" }; _hFrom.SelectedDateChanged += (o, e) => RefreshHistory();
            _hTo = new CalendarDatePicker { Name = "st-storico-al", Width = 140, Margin = new Thickness(0, 0, 8, 6), Watermark = "al" }; _hTo.SelectedDateChanged += (o, e) => RefreshHistory();
            _hSort = Ui.Combo(130, SpeedHistoryStore.SortKeys.Cast<object>(), 0); _hSort.Name = "st-storico-ordina"; _hSort.SelectionChanged += (o, e) => RefreshHistory();
            _hDesc = Ui.Check("decrescente", true); _hDesc.Name = "st-storico-decrescente"; _hDesc.IsCheckedChanged += (o, e) => RefreshHistory();
            _hRows = new StackPanel { Name = "st-storico-righe" };
            _hChart = new ResponsiveChart { Name = "st-storico-grafico", MinChartHeight = 200, MaxChartHeight = 300, HeightRatio = 0.24, Margin = new Thickness(0, 4, 0, 6) };
            _hInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Name = "st-storico-info", Foreground = Ui.Text, FontFamily = Ui.Mono, Margin = new Thickness(0, 4, 0, 4) };
            _hCmp = new TextBlock { Name = "st-storico-confronto", Foreground = Ui.Text, FontFamily = Ui.Mono, FontSize = Ui.Fs(12.5), TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 4, 0, 4) };
            var cmp = Ui.Btn("Confronta selezionati", ShowCompare, true); cmp.Name = "st-storico-confronta";
            var none = Ui.Btn("Deseleziona", () => { _hSel.Clear(); RefreshHistory(); });
            var del = Ui.Btn("Elimina selezionati…", () => _ = DeleteSelected()); del.Name = "st-storico-elimina";
            _opHist = new OperationBar(_ctx, "speedtest-storico", "storico speed test", progress: false) { CustomExport = HistoryExport };
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", HCols.Select(c => c.w.ToString(System.Globalization.CultureInfo.InvariantCulture)))) };
            for (int i = 0; i < HCols.Length; i++) { var t = new TextBlock { Text = HCols[i].h, Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, FontSize = Ui.Fs(12) }; Grid.SetColumn(t, i); head.Children.Add(t); }
            var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            sp.Children.Add(Ui.Card(new StackPanel { Children = {
                new TextBlock { Text = "Storico locale dei risultati", Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) },
                Ui.Label("Ogni speed test (Internet e LAN) viene salvato solo su questo host, in JSON e CSV: data e ora, server, ISP e IP pubblico se disponibili, scheda, ping, jitter, download, upload, etichetta. Nessun invio a servizi esterni.", true),
                _hFolder, Ui.Row(chg, open, imp) } }));
            sp.Children.Add(Ui.Row(Ui.Label("Filtro"), _hFilter, _hKind, _hFrom, _hTo, Ui.Label("Ordina per"), _hSort, _hDesc));
            sp.Children.Add(_hChart);
            sp.Children.Add(_hInfo);
            // alpha12: tabella a colonne fisse → in finestra stretta scorre in orizzontale invece di essere tagliata
            sp.Children.Add(new ScrollViewer { Name = "st-storico-tabella-scorrevole", HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = new StackPanel { Children = { new Border { BorderBrush = Ui.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 2), Child = head }, _hRows } } });
            sp.Children.Add(Ui.Row(cmp, none, del));
            sp.Children.Add(_hCmp);
            sp.Children.Add(_opHist);
            RefreshHistory();
            return sp;
        }

        private List<SpeedHistoryEntry> Visible()
        {
            var kind = _hKind?.SelectedIndex switch { 1 => "Internet", 2 => "LAN", _ => "" };
            var f = SpeedHistoryStore.Filter(History.Entries, _hFilter?.Text ?? "", kind, _hFrom?.SelectedDate, _hTo?.SelectedDate);
            return SpeedHistoryStore.Sort(f, _hSort?.SelectedItem as string ?? "Data", _hDesc?.IsChecked == true);
        }

        internal void RefreshHistory()
        {
            if (_hRows == null) return;
            _hFolder.Text = "Cartella: " + HistoryFolder() + (AppPaths.Portable && (_ctx.Data.SpeedHistoryFolder ?? "").Length == 0 ? "  (accanto al programma portable)" : "");
            var vis = Visible();
            _hRows.Children.Clear();
            string F(double v, string f = "0.0") => v < 0 || double.IsNaN(v) ? "—" : SpeedMath.F(v, f);
            int k = 0;
            foreach (var e in vis.Take(500))
            {
                k++;
                var id = e.Id;
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", HCols.Select(c => c.w.ToString(System.Globalization.CultureInfo.InvariantCulture)))) };
                var cb = new CheckBox { IsChecked = _hSel.Contains(id), Name = "st-storico-sel-" + k, Margin = new Thickness(0), MinWidth = 0, Padding = new Thickness(0) };
                cb.IsCheckedChanged += (o, ev) => { if (cb.IsChecked == true) _hSel.Add(id); else _hSel.Remove(id); UpdateChart(); };
                g.Children.Add(cb);
                var cells = new[] { e.At.ToString("dd/MM/yyyy HH:mm"), e.Kind, e.Server, string.Join(" · ", new[] { e.Isp, e.PublicIp }.Where(x => x.Length > 0)), e.Adapter, string.Join(" · ", new[] { e.Label, e.Location }.Where(x => x.Length > 0)), F(e.PingMs), F(e.JitterMs, "0.00"), F(e.DownMbps), F(e.UpMbps) };
                for (int i = 0; i < cells.Length; i++)
                {
                    var t = new TextBlock { Text = cells[i], FontSize = Ui.Fs(12.5), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                        Foreground = i == 8 ? Ui.Lime : i == 9 ? new SolidColorBrush(Color.Parse("#A78BFA")) : Ui.Text, FontWeight = i >= 8 ? FontWeight.SemiBold : FontWeight.Normal };
                    Grid.SetColumn(t, i + 1); g.Children.Add(t);
                }
                _hRows.Children.Add(new Border { Child = g, Padding = new Thickness(4, 2), Background = k % 2 == 0 ? new SolidColorBrush(Color.Parse("#0B1220")) : Brushes.Transparent });
            }
            if (vis.Count == 0) _hRows.Children.Add(Ui.Label(History.Entries.Count == 0 ? "Storico vuoto: i risultati compaiono qui dopo ogni speed test." : "Nessun risultato con questo filtro.", true));
            var (ad, au, ap) = SpeedHistoryStore.Averages(vis);
            _hInfo.Text = $"{vis.Count} di {History.Entries.Count} risultati · medie ↓ {F(ad)}  ↑ {F(au)} Mbit/s · ping {F(ap)} ms" + (vis.Count > 500 ? " · elenco limitato ai primi 500" : "");
            UpdateChart();
        }

        private void UpdateChart()
        {
            try { var hv = Visible(); var hs = _hSel.ToHashSet(); _hChart.SetRenderer((w, h, sc) => SpeedHistoryReport.TimeChart(hv, w, h, true, sc, hs)); } catch (Exception ex) { Diag.Write("Grafico storico", ex); }
        }

        internal void ShowCompare()
        {
            var sel = History.Entries.Where(e => _hSel.Contains(e.Id)).ToList();
            if (sel.Count < 2) { _hCmp.Text = "Selezionare almeno due risultati da confrontare (casella a sinistra)."; _hCmp.Foreground = Ui.Warn; return; }
            string F(double v, string f = "0.0") => v < 0 || double.IsNaN(v) ? "—" : SpeedMath.F(v, f);
            string D(double v, string f = "0.0") => double.IsNaN(v) ? "" : (v > 0 ? "+" : "") + SpeedMath.F(v, f);
            var sb = new StringBuilder();
            sb.AppendLine("Confronto (Δ rispetto al più vecchio)");
            sb.AppendLine($"{"Data e ora",-17} {"Server / etichetta",-34} {"↓ Mbit/s",10} {"Δ ↓",9} {"↑ Mbit/s",10} {"Δ ↑",9} {"Ping",7} {"Δ ping",8}");
            foreach (var (e, dd, du, dp, _) in SpeedHistoryStore.Compare(sel))
            {
                var name = (e.Server + (e.Label.Length > 0 ? " · " + e.Label : "")); if (name.Length > 34) name = name.Substring(0, 33) + "…";
                sb.AppendLine($"{e.At:dd/MM/yyyy HH:mm} {name,-34} {F(e.DownMbps),10} {D(dd),9} {F(e.UpMbps),10} {D(du),9} {F(e.PingMs),7} {D(dp),8}");
            }
            _hCmp.Text = sb.ToString().TrimEnd(); _hCmp.Foreground = Ui.Text;
            UpdateChart();
        }
        internal void SelectForTest(params int[] visibleIdx) { var v = Visible(); _hSel.Clear(); foreach (var i in visibleIdx) if (i < v.Count) _hSel.Add(v[i].Id); RefreshHistory(); }

        private async Task<string?> HistoryExport(string kind)
        {
            var vis = Visible();
            if (vis.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessun risultato da esportare.", Brand.Name); return null; }
            string path;
            try
            {
                var dir = SafeIo.EnsureDir(HistoryFolder());
                path = SafeIo.FreeFile(dir, "storico-speedtest_" + SafeIo.Stamp(DateTime.Now), "." + kind);
                if (kind == "csv") SafeIo.WriteAllText(path, SpeedHistoryStore.Csv(vis.OrderBy(e => e.At)), new UTF8Encoding(true));
                else
                {
                    var html = kind == "html";
                    var sel = History.Entries.Where(e => _hSel.Contains(e.Id)).ToList();
                    var filt = string.Join(" · ", new[] { (_hFilter.Text ?? "").Trim(), _hKind.SelectedIndex > 0 ? _hKind.SelectedItem as string ?? "" : "", _hFrom.SelectedDate?.ToString("dd/MM/yyyy") is string a ? "dal " + a : "", _hTo.SelectedDate?.ToString("dd/MM/yyyy") is string b ? "al " + b : "" }.Where(x => x.Length > 0));
                    var stamp = _ctx.Data.Stamp?.Text() ?? "";
                    if (html) SafeIo.WriteAllText(path, await Task.Run(() => SpeedHistoryReport.Html(vis, sel.Count >= 2 ? sel : null, filt, stamp)), new UTF8Encoding(false));
                    else SafeIo.WriteAllBytes(path, await Task.Run(() => SpeedHistoryReport.Pdf(vis, sel.Count >= 2 ? sel : null, filt, stamp, PdfReport.LoadLogo())));
                }
            }
            catch (Exception ex) { Diag.Write("Esportazione storico", ex); await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
            FileLog.Write("Esportato " + path);
            _ctx.Notify("Esportato: " + path, false);
            return path;
        }

        private async Task ImportHistory()
        {
            try
            {
                var types = new List<FilePickerFileType> { new FilePickerFileType("Storico speed test (JSON, CSV)") { Patterns = new[] { "*.json", "*.csv" } } };
                var files = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Importa storico speed test", AllowMultiple = true, FileTypeFilter = types });
                int n = 0;
                foreach (var f in files) { var p = f.TryGetLocalPath(); if (p == null) continue; n += SpeedHistoryStore.Merge(History, SpeedHistoryStore.ImportFile(p)); }
                if (files.Count == 0) return;
                SaveHistory(); RefreshHistory();
                _ctx.Notify($"Storico importato: {n} risultati aggiunti (duplicati ignorati).", false);
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Importazione non riuscita. " + SafeIo.Describe(ex, null, reading: true), Brand.Name, warning: true); }
        }
        internal int ImportForTest(string path) { var n = SpeedHistoryStore.Merge(History, SpeedHistoryStore.ImportFile(path)); SaveHistory(); RefreshHistory(); return n; }
        internal void SetHistoryFolderForTest(string dir) { _ctx.Data.SpeedHistoryFolder = dir; _histLoaded = false; RefreshHistory(); }

        private async Task ChangeFolder()
        {
            try
            {
                // alpha13: il selettore parte dalla cartella dati accanto all'exe
                var start = await _ctx.MainWindow.StorageProvider.TryGetFolderFromPathAsync(System.IO.Directory.Exists(AppPaths.Data) ? AppPaths.Data : AppPaths.ExeDir);
                var r = await _ctx.MainWindow.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Cartella dello storico speed test", AllowMultiple = false, SuggestedStartLocation = start });
                var p = r.FirstOrDefault()?.TryGetLocalPath(); if (string.IsNullOrEmpty(p)) return;
                EnsureHistory();
                var cur = _hist;
                _ctx.Data.SpeedHistoryFolder = p; _ctx.Save();
                _histLoaded = false; EnsureHistory();
                SpeedHistoryStore.Merge(_hist, cur);   // i risultati non si perdono cambiando cartella
                SaveHistory(); RefreshHistory();
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Cartella non utilizzabile. " + SafeIo.Describe(ex), Brand.Name, warning: true); }
        }

        private async Task DeleteSelected()
        {
            if (_hSel.Count == 0) return;
            if (await Dialogs.Show(_ctx.MainWindow, $"Eliminare dallo storico {_hSel.Count} risultati selezionati?", Brand.Name, yesNo: true, warning: true, defaultNo: true) != DlgResult.Yes) return;
            History.Entries.RemoveAll(e => _hSel.Contains(e.Id)); _hSel.Clear(); SaveHistory(); RefreshHistory();
        }
    }
}
