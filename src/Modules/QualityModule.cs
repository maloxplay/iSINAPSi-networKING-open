// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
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
    /// «Qualità rete» (alpha13): test a tratte in background (15-60 min o continuo), punteggio 0-100 e MOS per tratta,
    /// bufferbloat, Wi-Fi in parallelo, chiamata simulata, diagnosi automatica, linea temporale in stile «power quality»,
    /// export CSV/HTML/PDF nella cartella dati accanto all'exe e storico confrontabile.
    /// </summary>
    internal sealed class QualityModule : INkModule, IClosingModule
    {
        public string Id => "qualita";
        public string Title => "Qualità rete";
        public int Order => 9;
        private NkContext _ctx = null!;
        private NumericUpDown _minutes = null!;
        private CheckBox _cont = null!, _bloat = null!, _call = null!;
        private ComboBox _bloatSrc = null!, _legPick = null!;
        private NicPicker _picker = null!;
        private TextBox _term = null!, _label = null!, _log = null!;
        private Button _start = null!, _stop = null!, _sample = null!;
        private OperationBar _op = null!;
        private WrapPanel _tiles = null!;
        private ResponsiveChart _timeline = null!, _wifi = null!;
        private TextBlock _diag = null!, _summary = null!, _hist = null!, _verdict = null!, _idxNotes = null!;
        private WrapPanel _idx = null!; private Border _semaforo = null!;
        private CancellationTokenSource? _cts;
        internal QualityRun? Last;
        private DateTime _lastDraw;

        public void Initialize(NkContext ctx) { _ctx = ctx; }
        public Task OnClosingAsync() { _cts?.Cancel(); return Task.CompletedTask; }

        internal static string HistoryFile => Path.Combine(AppPaths.Data, "Storico", "qualita-rete.json");

        public Control CreateView()
        {
            _minutes = new NumericUpDown { Minimum = 1, Maximum = 240, Value = Math.Clamp(_ctx.Data.QualityMinutes, 1, 240), Increment = 5, Width = 120, FormatString = "0", Name = "qr-minuti", Margin = new Thickness(0, 0, 8, 6) };
            _picker = new NicPicker(_ctx, "qualita", "qr");
            _cont = Ui.Check("Continuo (fino a «Ferma»)"); _cont.Name = "qr-continuo";
            _cont.IsCheckedChanged += (_, _) => _minutes.IsEnabled = _cont.IsChecked != true;
            _bloat = Ui.Check("Bufferbloat (latenza sotto carico)", true); _bloat.Name = "qr-bufferbloat";
            _bloatSrc = Ui.Combo(260, new object[] { "Download/upload HTTP Cloudflare", "iperf3 verso il server di test" }); _bloatSrc.Name = "qr-carico";
            _call = Ui.Check("Chiamata simulata UDP (voce e video)", true); _call.Name = "qr-chiamata";
            _term = Ui.Input(_ctx.Data.Cable?.Host ?? "", 200, "IP del server di test (facoltativo)"); _term.Name = "qr-terminatore";
            _label = Ui.Input(_ctx.Data.QualityLabel, 280, "facoltativa, es. Ufficio 2 – postazione Wi-Fi"); _label.Name = "qr-etichetta";
            _start = Ui.Btn("Avvia test qualità", () => _ = Run(), true); _start.Name = "qr-avvia"; ToolTip.SetTip(_start, "Avvia il test di stabilità e qualità della connessione (rete locale, gestore e Internet).");
            _stop = Ui.Btn("Ferma", () => _cts?.Cancel()); _stop.Name = "qr-ferma"; _stop.IsEnabled = false; ToolTip.SetTip(_stop, "Interrompe il test qualità mantenendo i campioni già raccolti.");
            _sample = Ui.Btn("Dati di esempio", () => Show(NetQuality.Sample("tutte"), true)); _sample.Name = "qr-esempio"; ToolTip.SetTip(_sample, "Carica un risultato dimostrativo per vedere come leggere punteggi e grafici.");
            ToolTip.SetTip(_sample, "Mostra un test simulato con tutte le anomalie (picco, jitter, perdita, interruzione, bufferbloat, roaming Wi-Fi).");
            _op = new OperationBar(_ctx, "qr", "Qualità rete") { CustomExport = Export }; _op.Cancel = () => _cts?.Cancel(); _op.ShowStopButton = false;
            _tiles = new WrapPanel { Name = "qr-tessere", Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
            _semaforo = new Border { Name = "qr-semaforo" };
            _idx = new WrapPanel { Name = "qr-indici", Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
            _verdict = new TextBlock { Name = "qr-verdetto", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify, Foreground = Ui.Text, FontSize = Ui.Fs(14), Margin = new Thickness(0, 2, 0, 4) };
            _idxNotes = new TextBlock { Name = "qr-indici-dettaglio", TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify, Foreground = Ui.TextDim, Margin = new Thickness(0, 2, 0, 2) };
            _legPick = Ui.Combo(380, Array.Empty<object>()); _legPick.Name = "qr-tratta"; _legPick.Width = double.NaN; _legPick.MinWidth = 200; _legPick.MaxWidth = 420;
            _legPick.SelectionChanged += (_, _) => DrawCharts();
            _timeline = new ResponsiveChart { Name = "qr-linea-temporale", HeightRatio = 0.32, ViewportCap = 0.34, MinChartHeight = 180, MaxChartHeight = 420, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 6) };
            _wifi = new ResponsiveChart { Name = "qr-grafico-wifi", HeightRatio = 0.17, ViewportCap = 0.2, MinChartHeight = 120, MaxChartHeight = 220, HorizontalAlignment = HorizontalAlignment.Stretch, IsVisible = false };
            _summary = new TextBlock { Name = "qr-riepilogo", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text, Margin = new Thickness(0, 2, 0, 4) };
            _diag = new TextBlock { Name = "qr-diagnosi", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text, Margin = new Thickness(0, 4, 0, 4) };
            _hist = new TextBlock { Name = "qr-storico", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text, FontFamily = Ui.Mono, FontSize = Ui.Fs(12) };
            _log = Ui.Output(); _log.Height = 120; _log.IsTabStop = false;
            _timeline.SetRenderer((w, h, sc) => Last != null && SelectedLeg() is { } l ? QualityCharts.Timeline(Last, l, w, h, sc) : QualityCharts.Timeline(new QualityRun(), new QualityLeg { Title = "Linea temporale", Target = "avviare il test" }, w, h, sc));
            _wifi.SetRenderer((w, h, sc) => QualityCharts.Wifi(Last ?? new QualityRun(), w, h, sc));
            ShowHistory();
            return new ScrollViewer { Name = "qr-scorrimento", HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = new StackPanel
            {
                Margin = new Thickness(0, 8, 0, 0),
                Children =
                {
                    Ui.TitleBox("Qualità rete"),
                    Ui.NoteBox("Misura in background, tratta per tratta, quanto la rete è adatta a chiamate e videochiamate: host → gateway/access point, gateway → gestore, Internet (DNS pubblici, Google Meet, Microsoft Teams, WhatsApp). Punteggio 0-100, MOS stimato e diagnosi in chiaro."),
                    Ui.Card(new StackPanel { Children = {
                        (_qrConfig = new StackPanel { Name = "qr-impostazioni", Children = {
                        _picker,
                        Ui.Row(Ui.Label("Durata minuti"), _minutes, _cont),
                        Ui.Row(_bloat, _bloatSrc),
                        Ui.Row(_call, Ui.Label("Server di test"), _term),
                        Ui.Row(Ui.Label("Etichetta / luogo"), _label),
                        } }),
                        Ui.Row(_start, _stop, _sample, CfgBtn()),
                        _op,
                    } }),
                    // 16.16: punteggi e linea temporale subito sotto i comandi (visibili durante il test), poi indici e verdetto
                    Ui.Card(new StackPanel { Name = "qr-punteggi-scheda", Children = { _tiles, Ui.Boxed(_summary), Ui.Row(Ui.Label("Tratta nel grafico"), _legPick), _timeline, _wifi } }),
                    Ui.Card(new StackPanel { Name = "qr-indici-scheda", Children = { Ui.Label("Dove sta il problema? Indici 0-100 e verdetto (solo dai campioni del test)"), _semaforo, _idx, Ui.Boxed(_verdict), Ui.Boxed(_idxNotes) } }),
                    Ui.Card(new StackPanel { Children = { Ui.Label("Diagnosi automatica"), Ui.Boxed(_diag) } }),
                    Ui.Card(new StackPanel { Children = { Ui.Label("Storico (ultimi test, dal più recente)"), new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Content = _hist } } }),
                    Ui.NoteBox("Misura la rete, non i server: campioni ICMP (eco) ogni 200 ms; servizi con la sola apertura della connessione TCP 443 (niente HTTPS) ogni secondo agli endpoint indicati nella documentazione ufficiale; jitter RFC 3550; MOS con E-model ITU-T G.107 semplificato (formula nel PDF). Il carico per il bufferbloat dura 20 s in download e 20 s in upload.", true),
                    _log,
                }
            } };
        }

        // 16.16: impostazioni richiudibili (si richiudono all'avvio del test)
        private StackPanel _qrConfig = null!; private Button _qrCfgBtn = null!;
        internal bool SettingsVisible => _qrConfig.IsVisible;
        internal void ShowSettings(bool show) { _qrConfig.IsVisible = show; _qrCfgBtn.Content = show ? "⚙ Nascondi impostazioni" : "⚙ Mostra impostazioni"; }
        private Button CfgBtn() { _qrCfgBtn = Ui.Btn("⚙ Nascondi impostazioni", () => ShowSettings(!_qrConfig.IsVisible)); _qrCfgBtn.Name = "qr-impostazioni-mostra"; ToolTip.SetTip(_qrCfgBtn, "Mostra o nasconde le opzioni del test per tenere punteggi e grafico sempre in vista."); return _qrCfgBtn; }

        /// <summary>Elenco schede (selettore comune NicPicker); simulated = schede simulate dei test.</summary>
        internal void RefreshNics(List<NicCandidate>? simulated = null) { if (simulated != null) NicPicker.Source = () => simulated; _picker.Refresh(); }
        internal NicPicker Picker => _picker;
        internal string ManualNic => _picker.Manual;
        internal NicCandidate? EffectiveNic => NicSelect.Pick(_picker.Nics, ManualNic);
        /// <summary>Ultimo motivo per cui il test non è partito (test automatici).</summary>
        internal string LastBlock = "";

        private QualityLeg? SelectedLeg()
        {
            if (Last == null) return null;
            var key = (_legPick.SelectedItem as LegItem)?.Key;
            return Last.Legs.FirstOrDefault(l => l.Key == key) ?? Last.Leg(QualityLegKind.Isp) ?? Last.Legs.FirstOrDefault();
        }
        private sealed class LegItem { public string Key = "", Text = ""; public override string ToString() => Text; }

        private void Log(string s) => Post(() => { var t = (_log.Text ?? "") + $"[{DateTime.Now:HH:mm:ss}] {s}\n"; if (t.Length > 60_000) t = t[^40_000..]; _log.Text = t; _log.CaretIndex = t.Length; });
        private static void Post(Action a) { if (Dispatcher.UIThread.CheckAccess()) a(); else Dispatcher.UIThread.Post(a); }

        private QualityWifi? ReadWifi()
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                using var src = new Platform.Windows.WlanSource(m => _ctx.Oui.Lookup(m));
                var i = src.Interfaces().FirstOrDefault(); if (i == null) return null;
                var c = src.Current(i.Id); if (!c.Connected) return null;
                return new QualityWifi { Rssi = c.SignalQuality / 2 - 100, RateMbps = Math.Max(c.RxKbps, c.TxKbps) / 1000, Bssid = c.Bssid, Ssid = c.Ssid };
            }
            catch { return null; }
        }

        internal async Task Run()
        {
            if (_cts != null) return;
            _ctx.Data.QualityMinutes = (int)(_minutes.Value ?? 15); _ctx.Data.QualityLabel = _label.Text ?? ""; _ctx.Save();
            // alpha14: schede rilette a OGNI avvio (mai la scelta fatta all'apertura del programma); motivo chiaro se nessuna è valida
            var nicNow = _picker.Resolve(out var nicWhy); _picker.Refresh();
            if (nicNow == null || nicNow.Gateway == 0)
            {
                LastBlock = "Il test non può partire: " + (nicNow == null ? nicWhy : $"la scheda «{nicNow.Name}» non ha un gateway predefinito.");
                Log(LastBlock); _ctx.Notify("⚠ " + LastBlock, true);
                await Dialogs.Show(_ctx.MainWindow, LastBlock, Title, warning: true); return;
            }
            LastBlock = "";
            var o = new NetQualityOptions
            {
                Minutes = _ctx.Data.QualityMinutes, Continuous = _cont.IsChecked == true, Bufferbloat = _bloat.IsChecked == true, BloatViaTerminator = _bloatSrc.SelectedIndex == 1,
                Terminator = _term.Text ?? "", Call = _call.IsChecked == true, Label = _label.Text ?? "", WifiRead = ReadWifi, Adapter = ManualNic.Length > 0 && nicNow.Name == ManualNic ? ManualNic : "", Nics = _picker.Nics,
                ArpLookup = ip => { try { var a = Platform.PlatformServices.Current.Arp; return a.IsAvailable ? a.Resolve(ip) : ""; } catch { return ""; } },
            };
            if (o.BloatViaTerminator && o.Terminator.Trim().Length == 0) { await Dialogs.Show(_ctx.MainWindow, "Per il carico con iperf3 indicare l'IP del server di test, oppure scegliere il carico HTTP Cloudflare.", Title); return; }
            _cts = new CancellationTokenSource(); _start.IsEnabled = false; _stop.IsEnabled = true; _sample.IsEnabled = false; _op.ClearExport(); ShowSettings(false);
            _op.Start(o.Continuous ? "Test continuo in corso (Ferma per terminare)" : $"Test di {o.Minutes} minuti in corso", o.Continuous);
            Log(o.Continuous ? "Avvio test continuo." : $"Avvio test di {o.Minutes} minuti.");
            QualityRun? res = null;
            try
            {
                res = await Task.Run(() => NetQualityRunner.RunAsync(o, (snap, pct, phase) => Post(() =>
                {
                    if (pct >= 0) _op.Report(pct, phase); else _op.Phase(phase);
                    if ((DateTime.Now - _lastDraw).TotalSeconds >= 3 || snap.Legs.Sum(l => l.Samples.Count) == 0) { _lastDraw = DateTime.Now; Show(snap, false); }
                }), _cts.Token));
                res.Stamp = _ctx.Data.Stamp?.Text() ?? "";
                foreach (var l in res.Log) Log(l);
                Show(res, false);
                bool stopped = _cts.IsCancellationRequested;
                _op.Finish(stopped && !o.Continuous ? "Test fermato prima della fine" : "Test completato", true, stopped && !o.Continuous);
                SaveHistory(res);
                _ctx.Notify($"Qualità rete: {NetQuality.Overall(res).judgment} ({NetQuality.Overall(res).score:0}/100)", NetQuality.Overall(res).score < 70);
            }
            catch (Exception ex)
            {
                Log("Errore: " + ex.Message); _op.Finish("Test non riuscito: " + ex.Message, ok: false);
                await Dialogs.Show(_ctx.MainWindow, "Test qualità non riuscito. " + SafeIo.Describe(ex), Title, warning: true);
            }
            finally { _cts?.Dispose(); _cts = null; _start.IsEnabled = true; _stop.IsEnabled = false; _sample.IsEnabled = true; }
        }

        /// <summary>Mostra un risultato (anche parziale durante la misura).</summary>
        internal void Show(QualityRun r, bool sample)
        {
            Last = r;
            if (sample) { r.Stamp = _ctx.Data.Stamp?.Text() ?? ""; _op.ClearExport(); Log("Dati di esempio caricati (test simulato con tutte le anomalie)."); }
            var keep = (_legPick.SelectedItem as LegItem)?.Key;
            var items = r.Legs.Where(l => l.Kind != QualityLegKind.Service).Select(l => new LegItem { Key = l.Key, Text = l.Title }).ToList();
            if (items.Select(i => i.Key).SequenceEqual((_legPick.ItemsSource as IEnumerable<LegItem>)?.Select(i => i.Key) ?? Array.Empty<string>()) == false)
            {
                _legPick.ItemsSource = items;
                _legPick.SelectedItem = items.FirstOrDefault(i => i.Key == keep) ?? items.FirstOrDefault(i => i.Key == "isp") ?? items.FirstOrDefault();
            }
            _tiles.Children.Clear();
            var (sc, j) = NetQuality.Overall(r);
            _tiles.Children.Add(Tile("QUALITÀ", sc.ToString("0"), "su 100 · " + j, sc));
            foreach (var l in r.Legs)
            {
                var s = NetQuality.Idle(r, l); if (s.Sent == 0) continue;
                if (l.Kind == QualityLegKind.Lan && NetQuality.GatewayIncoherent(r)) { _tiles.Children.Add(Tile(l.Title, "—", "non valutata: il gateway non risponde al ping\n(gestore e Internet rispondono)", 60)); continue; }
                _tiles.Children.Add(Tile(l.Title, s.Score.ToString("0"), $"{s.Judgment} · MOS {NetQuality.F(s.Mos, "0.0")}\nmedia {NetQuality.F(s.Avg, "0.0")} · p95 {NetQuality.F(s.P95, "0")} ms\nperdite {NetQuality.F(s.LossPct, "0.0")}% · interr. {s.Outages}", s.Score));
            }
            ShowIndices(r);
            var bb = NetQuality.Bufferbloat(r);
            _summary.Text = $"Scheda {r.Adapter}" + (r.AdapterKind.Length > 0 ? $" ({r.AdapterKind}{(r.ManualAdapter ? ", scelta a mano" : "")})" : "") + (r.Suspects.Count > 0 ? " ⚠ " + string.Join("; ", r.Suspects) : "") + $" · gateway {r.Gateway} · gestore {r.IspHop}" + (r.IspNote.Length > 0 ? " (" + r.IspNote + ")" : "") +
                (bb.grade.Length > 0 ? $"\nBufferbloat: voto {bb.grade} (a vuoto {NetQuality.F(bb.idle, "0")} ms, download {NetQuality.F(bb.down, "0")} ms, upload {NetQuality.F(bb.up, "0")} ms)" : "") +
                string.Concat(r.Calls.Select(c => $"\nChiamata simulata {c.Profile}: " + (c.Error.Length > 0 ? c.Error : $"jitter {NetQuality.F(c.JitterMs, "0.0")} ms, perdite {NetQuality.F(c.LossPct, "0.0")}%, MOS {NetQuality.F(c.Mos, "0.0")}")));
            _diag.Text = string.Join("\n\n", NetQuality.Diagnose(r).Select(f => (f.Severity == 0 ? "✓ " : f.Severity == 1 ? "⚠ " : "✖ ") + f.Area.ToUpperInvariant() + ": " + f.Text + string.Concat(f.Evidence.Select(e => "\n   · " + e))));
            _wifi.IsVisible = r.WifiUsed && r.Wifi.Count > 0;
            DrawCharts();
        }

        /// <summary>16.11: tre indici (rete locale, gestore, Internet), verdetto in chiaro e percentuale di secondi coincidenti.</summary>
        private void ShowIndices(QualityRun r)
        {
            var qi = NetQuality.Indices(r); _idx.Children.Clear();
            foreach (var ix in new[] { qi.Local, qi.Isp, qi.Internet })
            {
                var col = !ix.Evaluable ? (IBrush)Ui.Warn : ix.Problem ? Ui.Purple : Ui.Lime;
                _idx.Children.Add(new Border
                {
                    Name = "qr-indice-" + ix.Key, BorderBrush = col, BorderThickness = new Thickness(ix.Problem ? 2 : 1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 8, 8), MinWidth = 220, MaxWidth = 300,
                    Child = new StackPanel { Children = {
                        new TextBlock { Text = ix.Title.ToUpperInvariant(), Foreground = Ui.TextDim, FontSize = Ui.Fs(11), TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = ix.ValueText, Foreground = ix.Problem ? new SolidColorBrush(Color.Parse("#A78BFA")) : col, FontSize = Ui.Fs(28), FontWeight = FontWeight.Bold },
                        new TextBlock { Text = ix.Evaluable ? "su 100 · " + ix.Judgment + " · " + (ix.Problem ? "PROBLEMA" : "OK") : "non valutabile", Foreground = Ui.Text, FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap } } }
                });
            }
            ShowTraffic(qi.Traffic);
            _verdict.Inlines?.Clear();
            _verdict.Text = "VERDETTO: " + qi.Verdict.Text + "\n" + qi.Verdict.Explain + "\n" + qi.Verdict.CoincidenceText;
            _verdict.Foreground = qi.Verdict.Code is "nessuno" ? Ui.Lime : qi.Verdict.Code is "nd" ? Ui.Warn : new SolidColorBrush(Color.Parse("#A78BFA"));
            _idxNotes.Text = string.Join("\n", new[] { qi.Local, qi.Isp, qi.Internet }.Select(ix => "· " + ix.Title + ": " + (ix.Evaluable ? "" : "non valutabile — ") + string.Join("; ", ix.Notes) + "."));
        }

        /// <summary>16.11: semaforo di fine test (verde «TEST OK», arancio «TEST OK con qualche riserva», rosso «TEST KO con problemi reali») con il valore medio.</summary>
        private void ShowTraffic(QualityTraffic t)
        {
            Avalonia.Controls.Shapes.Ellipse Lamp(string name, string hex, bool on) => new Avalonia.Controls.Shapes.Ellipse { Name = name, Width = 30, Height = 30, Margin = new Thickness(0, 0, 8, 0), Fill = new SolidColorBrush(Color.Parse(hex)), Opacity = on ? 1 : 0.18, Stroke = new SolidColorBrush(Color.Parse("#07080d")), StrokeThickness = 2 };
            var col = new SolidColorBrush(Color.Parse(t.Hex));
            _semaforo.Background = new SolidColorBrush(Color.Parse("#07080d")); _semaforo.BorderBrush = col; _semaforo.BorderThickness = new Thickness(2); _semaforo.CornerRadius = new CornerRadius(8); _semaforo.Padding = new Thickness(14, 10); _semaforo.Margin = new Thickness(0, 4, 0, 8);
            var lamps = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = {
                Lamp("qr-semaforo-rosso", "#EF4444", t.Color == "rosso"), Lamp("qr-semaforo-arancio", "#F59E0B", t.Color == "arancio"), Lamp("qr-semaforo-verde", "#B0FF00", t.Color == "verde") } };
            var texts = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = {
                new TextBlock { Name = "qr-semaforo-testo", Text = t.Text, Foreground = col, FontSize = Ui.Fs(22), FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Name = "qr-semaforo-medio", Text = "valore medio " + t.MeanText + "/100", Foreground = Ui.Text, FontSize = Ui.Fs(15), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = t.Reason, Foreground = Ui.TextDim, FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap } } };
            var semGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
            Grid.SetColumn(lamps, 0); Grid.SetColumn(texts, 1);
            semGrid.Children.Add(lamps); semGrid.Children.Add(texts);
            _semaforo.Child = semGrid;
        }

        private void DrawCharts() { _timeline.SetRenderer((w, h, sc) => Last != null && SelectedLeg() is { } l ? QualityCharts.Timeline(Last, l, w, h, sc) : QualityCharts.Timeline(new QualityRun(), new QualityLeg { Title = "Linea temporale", Target = "avviare il test" }, w, h, sc)); if (_wifi.IsVisible) _wifi.SetRenderer((w, h, sc) => QualityCharts.Wifi(Last ?? new QualityRun(), w, h, sc)); }

        private static Border Tile(string cap, string value, string sub, double score)
        {
            var col = score >= 85 ? Ui.Lime : score >= 70 ? new SolidColorBrush(Color.Parse("#A3E635")) : score >= 50 ? Ui.Warn : new SolidColorBrush(Color.Parse("#F87171"));
            return new Border
            {
                BorderBrush = col, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 8, 8), MinWidth = 170, MaxWidth = 260,
                Child = new StackPanel { Children = {
                    new TextBlock { Text = cap, Foreground = Ui.TextDim, FontSize = Ui.Fs(11), TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = value, Foreground = col, FontSize = Ui.Fs(26), FontWeight = FontWeight.Bold },
                    new TextBlock { Text = sub, Foreground = Ui.Text, FontSize = Ui.Fs(11), TextWrapping = TextWrapping.Wrap },
                } }
            };
        }

        internal async Task<string?> Export(string kind)
        {
            if (Last == null || Last.Legs.All(l => l.Samples.Count == 0)) { await Dialogs.Show(_ctx.MainWindow, "Nessun risultato da esportare: eseguire prima il test «Qualità rete» (o caricare i dati di esempio).", Brand.Name); return null; }
            var r = Last; var stem = "qualita-rete_" + SafeIo.Stamp(r.Started, true);
            if (kind == "csv")
            {
                try
                {
                    var path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), stem, ".csv");
                    SafeIo.WriteAllText(path, NetQuality.Csv(r), new UTF8Encoding(true));
                    _ctx.Notify("Esportato CSV: " + path + " (non viene aperto automaticamente)", false); return path;
                }
                catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
            }
            var rep = await Task.Run(() => QualityCharts.Report(r, _ctx.Data.Stamp?.Text() ?? ""));
            return await Exporter.Save(_ctx, rep, "qualita-rete", kind);
        }

        // -------------------------------------------------------------- storico
        private void SaveHistory(QualityRun r)
        {
            try
            {
                var l = File.Exists(HistoryFile) ? NetQuality.ParseHistory(File.ReadAllText(HistoryFile)) : new List<QualityHistoryEntry>();
                l.Add(NetQuality.ToHistory(r)); if (l.Count > 500) l = l.Skip(l.Count - 500).ToList();
                SafeIo.EnsureDir(Path.GetDirectoryName(HistoryFile)!);
                SafeIo.WriteAllText(HistoryFile, NetQuality.HistoryJson(l), new UTF8Encoding(false));
            }
            catch (Exception ex) { Log("Storico non salvato. " + SafeIo.Describe(ex, HistoryFile)); }
            ShowHistory();
        }

        private void ShowHistory()
        {
            List<QualityHistoryEntry> l;
            try { l = File.Exists(HistoryFile) ? NetQuality.ParseHistory(File.ReadAllText(HistoryFile)) : new List<QualityHistoryEntry>(); } catch { l = new List<QualityHistoryEntry>(); }
            if (l.Count == 0) { _hist.Text = "Nessun test salvato. Lo storico è in " + HistoryFile; return; }
            var sb = new StringBuilder("Data              Durata  Qualità       LAN  Gest. Internet Bloat  Indici loc/ges/int  Verdetto  Etichetta\n");
            foreach (var e in l.AsEnumerable().Reverse().Take(15))
            {
                string S(QualityLegKind k) { var x = e.Legs.FirstOrDefault(h => h.Key == (k == QualityLegKind.Lan ? "lan" : "isp")); return x == null ? "  —" : x.Score.ToString("0").PadLeft(3); }
                var inet = e.Legs.Where(h => h.Key.StartsWith("dns")).Select(h => h.Score).DefaultIfEmpty(-1).Min();
                sb.Append($"{e.Started:dd/MM/yyyy HH:mm}  {QualityCharts.Clock(e.DurationS),6}  {e.OverallScore,3:0} {e.Overall,-8}  {S(QualityLegKind.Lan)}  {S(QualityLegKind.Isp)}  {(inet < 0 ? "  —" : inet.ToString("0").PadLeft(3))}      {(e.Bufferbloat.Length > 0 ? e.Bufferbloat : "—"),-5}  {(e.Verdict.Length > 0 ? string.Join("/", new[] { e.IdxLocal, e.IdxIsp, e.IdxInternet }.Select(x => x < 0 ? "—" : x.ToString("0"))).PadRight(18) + "  " + e.Verdict : "—".PadRight(18))}  {e.Label}\n");
            }
            _hist.Text = sb.ToString().TrimEnd();
        }
    }
}
