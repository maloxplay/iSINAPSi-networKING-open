// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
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
    /// <summary>Riga della tabella Wi-Fi (proprietà per i binding e l'ordinamento del DataGrid).</summary>
    internal sealed class WifiRow
    {
        public WifiAp A { get; }
        public WifiRow(WifiAp a) { A = a; }
        public string Connessa => A.Connected ? "●" : "";
        public string Ssid => A.SsidText;
        public string Bssid => A.Bssid;
        public string Produttore => A.Vendor;
        public int Segnale => A.Rssi;
        public string SegnaleText => $"{A.Rssi} dBm  " + new string('▮', Math.Clamp((A.Rssi + 100) / 10, 0, 6)).PadRight(6, '▯');
        public string Qualita => WifiAnalysis.Quality(A.Rssi);
        public int Canale => A.Channel;
        public string Banda => A.Band;
        public int Larghezza => A.WidthMHz;
        public string Sicurezza => A.Security;
        public string Standard => A.Standard;
        public string Flussi => A.Streams > 0 ? A.Streams + "×" + A.Streams : "";
        public string Stazioni => A.Stations >= 0 ? A.Stations.ToString() : "";
        public double UsoKey => A.ChannelUtilPct;
        public string Uso => A.ChannelUtilPct >= 0 ? A.ChannelUtilPct.ToString("0") + "%" : "";
        public string Roaming => A.RoamingText;
        public string Media => A.Samples > 1 ? A.RssiAvg.ToString("0") + $" ({A.RssiMin}/{A.RssiMax})" : "";
    }

    /// <summary>
    /// Modulo Wi-Fi (alpha11-test): rilievo delle reti con la Native Wifi API di Windows (wlanapi.dll). Elenco degli AP con SSID,
    /// BSSID, produttore (OUI), segnale, canale, banda, larghezza, sicurezza, standard, flussi; ordinamento e filtri; AP connesso
    /// evidenziato; dettaglio degli Information Element decodificati (HT/VHT/HE/EHT, BSS Load, 802.11k/v/r); segnale nel tempo (+CSV);
    /// uso dei canali con il canale consigliato; connessione/disconnessione con i profili già salvati in Windows; rapporto PDF/HTML/CSV
    /// e storico dei rilievi nella cartella della lavorazione, con confronto tra rilievi. Nessuna geolocalizzazione.
    /// Windows 11 24H2+: rilevato e spiegato il blocco dovuto al permesso di localizzazione, con il pulsante per le impostazioni.
    /// </summary>
    internal sealed class WifiModule : INkModule, IClosingModule
    {
        public string Id => "wifi";
        public string Title => "Wi-Fi";
        public int Order => 8;

        private NkContext _ctx = null!;
        private IWifiSource? _src; private string _srcError = "";
        private List<WifiInterface> _ifaces = new List<WifiInterface>();
        private WifiSurvey _survey = new WifiSurvey();
        private readonly ObservableCollection<WifiRow> _rows = new ObservableCollection<WifiRow>();
        private DataGrid _grid = null!;
        private ComboBox _iface = null!, _band = null!, _interval = null!, _profiles = null!;
        private TextBox _filter = null!, _name = null!, _place = null!, _details = null!;
        private TextBlock _status = null!, _conn = null!, _best = null!, _source = null!, _surveyInfo = null!, _permText = null!;
        private Border _perm = null!;
        private ResponsiveChart _sigImg = null!; private StackPanel _chanPanel = null!;
        private TabControl _tabs = null!;
        private Button _scan = null!, _cont = null!, _sample = null!;
        private OperationBar _op = null!;
        private DispatcherTimer? _timer; private bool _busy; private CancellationTokenSource? _cts;
        private HashSet<string> _sel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _refilling;

        private string Stamp => _ctx.Data.Stamp?.Text() ?? "";
        private Guid IfaceId => (_iface?.SelectedItem as WifiInterface)?.Id ?? _ifaces.FirstOrDefault()?.Id ?? Guid.Empty;

        public void Initialize(NkContext ctx)
        {
            _ctx = ctx;
#if MOCKUP
            _src = new SampleWifiSource(m => _ctx.Oui.Lookup(m));
#else
            if (OperatingSystem.IsWindows())
            {
                try { _src = new Platform.Windows.WlanSource(m => _ctx.Oui.Lookup(m)); }
                catch (Exception ex) { _srcError = "Wi-Fi non disponibile: " + ex.Message; }
            }
            else if (OperatingSystem.IsMacOS())
            {
                try { _src = new Platform.Mac.MacWifiSource(m => _ctx.Oui.Lookup(m)); }
                catch (Exception ex) { _srcError = "Wi-Fi macOS non disponibile: " + ex.Message; }
            }
            else _srcError = "Il rilievo Wi-Fi nativo è disponibile su Windows e macOS: su questo sistema puoi provare l'interfaccia con «Dati di esempio».";
#endif
        }

        public Task OnClosingAsync() { _timer?.Stop(); _cts?.Cancel(); (_src as IDisposable)?.Dispose(); return Task.CompletedTask; }

        public Control CreateView()
        {
            _source = new TextBlock { Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Name = "wifi-sorgente" };
            _iface = Ui.Combo(380, Array.Empty<object>()); _iface.Name = "wifi-scheda";
            _scan = Ui.Btn("Scansiona", () => _ = ScanOnce(), true); _scan.Name = "wifi-scansiona";
            _cont = Ui.Btn("Scansione continua", ToggleContinuous); _cont.Name = "wifi-continua";
            ToolTip.SetTip(_cont, "Ripete la scansione all'intervallo scelto e registra il segnale nel tempo (utile camminando con il portatile).");
            _interval = Ui.Combo(110, new object[] { "ogni 5 s", "ogni 10 s", "ogni 30 s", "ogni 60 s" }, 1); _interval.Name = "wifi-intervallo";
            _sample = Ui.Btn("Dati di esempio", UseSample); _sample.Name = "wifi-esempio"; _sample.IsVisible = false;
            ToolTip.SetTip(_sample, "Reti inventate (con veri Information Element) per provare l'interfaccia dove non c'è una scheda Wi-Fi Windows.");
            _filter = Ui.Input("", 240, "Filtra (SSID, BSSID, produttore, sicurezza…)"); _filter.Name = "wifi-filtro"; _filter.TextChanged += (o, e) => Refill();
            _band = Ui.Combo(150, new object[] { "Tutte le bande", "2,4 GHz", "5 GHz", "6 GHz" }); _band.Name = "wifi-banda"; _band.SelectionChanged += (o, e) => Refill();
            _status = new TextBlock { Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Name = "wifi-stato" };
            _conn = new TextBlock { Foreground = Ui.Lime, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, Name = "wifi-connessione" };

            _permText = new TextBlock { Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, Name = "wifi-permesso-testo" };
            var bLoc = Ui.Btn("Apri impostazioni di localizzazione", () => _ctx.Os.Launcher.OpenUrl(Platform.Windows.WifiLocation.SettingsUri), true); bLoc.Name = "wifi-permesso-impostazioni";
            var bRetry = Ui.Btn("Riprova", () => _ = ScanOnce()); bRetry.Name = "wifi-permesso-riprova";
            _perm = new Border { Background = new SolidColorBrush(Color.Parse("#2A1E05")), BorderBrush = Ui.Warn, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8), IsVisible = false, Name = "wifi-permesso",
                Child = new StackPanel { Children = { new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "⚠ Permesso di localizzazione di Windows", Foreground = Ui.Warn, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) }, _permText, Ui.Row(bLoc, bRetry) } } };

            _grid = new DataGrid
            {
                ItemsSource = _rows, IsReadOnly = true, AutoGenerateColumns = false, CanUserSortColumns = true, CanUserResizeColumns = true, Name = "wifi-tabella",
                SelectionMode = DataGridSelectionMode.Extended, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, Height = 330,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.Parse("#1E293B")), Background = Ui.BgInput, RowBackground = Ui.BgInput, FontSize = Ui.Fs(12.5),
            };
            void Col(string header, string path, double w, string? sort = null, bool mono = false)
            {
                var c = new DataGridTextColumn { Header = header, Binding = new ReflectionBinding(path), Width = w > 0 ? new DataGridLength(w) : new DataGridLength(1, DataGridLengthUnitType.Star) };
                if (sort != null) c.SortMemberPath = sort; if (mono) c.FontFamily = Ui.Mono;
                _grid.Columns.Add(c);
            }
            Col("", nameof(WifiRow.Connessa), 26); Col("SSID", nameof(WifiRow.Ssid), 155); Col("BSSID", nameof(WifiRow.Bssid), 190, null, true); Col("Produttore", nameof(WifiRow.Produttore), 115);
            Col("Segnale", nameof(WifiRow.SegnaleText), 128, nameof(WifiRow.Segnale), true); Col("Media (min/max)", nameof(WifiRow.Media), 128, nameof(WifiRow.Segnale)); Col("Can.", nameof(WifiRow.Canale), 66); Col("Banda", nameof(WifiRow.Banda), 84);
            Col("MHz", nameof(WifiRow.Larghezza), 66); Col("Sicurezza", nameof(WifiRow.Sicurezza), 190); Col("Standard", nameof(WifiRow.Standard), 165); Col("MIMO", nameof(WifiRow.Flussi), 70);
            Col("Staz.", nameof(WifiRow.Stazioni), 66); Col("Uso can.", nameof(WifiRow.Uso), 90, nameof(WifiRow.UsoKey)); Col("Roaming", nameof(WifiRow.Roaming), 110);
            _grid.LoadingRow += (o, e) =>
            {
                if (e.Row.DataContext is WifiRow r && r.A.Connected) { e.Row.Foreground = Ui.Lime; e.Row.FontWeight = FontWeight.Bold; }
                else { e.Row.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty); e.Row.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.FontWeightProperty); }
            };
            CopyMenus.Attach(_grid, () => CopyMenus.GridItems(_grid));
            _grid.SelectionChanged += (o, e) => { if (_refilling) return; _sel = _grid.SelectedItems.OfType<WifiRow>().Select(r => r.A.Bssid).ToHashSet(StringComparer.OrdinalIgnoreCase); ShowDetails(); DrawSignal(); };

            _details = Ui.Output(); _details.Height = 260; _details.TextWrapping = TextWrapping.Wrap; _details.Name = "wifi-dettagli";
            _sigImg = new ResponsiveChart { Name = "wifi-grafico-segnale", MinChartHeight = 230, MaxChartHeight = 340, HeightRatio = 0.28, Margin = new Thickness(0, 0, 0, 6) };
            var bSigCsv = Ui.Btn("Esporta CSV segnale", () => _ = ExportSignalCsv()); bSigCsv.Name = "wifi-csv-segnale";
            ToolTip.SetTip(bSigCsv, "Campioni del segnale nel tempo (una riga per scansione e per AP; se hai selezionato delle reti, solo quelle).");
            _chanPanel = new StackPanel { Name = "wifi-canali" };
            _best = new TextBlock { Foreground = Ui.Lime, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), Name = "wifi-canale-consigliato" };
            _tabs = new TabControl { Name = "wifi-schede", Margin = new Thickness(0, 6, 0, 0) };
            _tabs.Items.Add(new TabItem { Header = "Dettagli IE", Content = _details, Name = "wifi-tab-dettagli" });
            _tabs.Items.Add(new TabItem { Header = "Segnale nel tempo", Content = new StackPanel { Children = { _sigImg, Ui.Row(bSigCsv, new TextBlock { Text = "Seleziona una o più reti nella tabella (Ctrl+clic) per vederle nel grafico; altrimenti: connessa e le più forti.", Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center }) } }, Name = "wifi-tab-segnale" });
            _tabs.Items.Add(new TabItem { Header = "Uso dei canali", Content = new StackPanel { Children = { _best, _chanPanel } }, Name = "wifi-tab-canali" });

            _profiles = Ui.Combo(240, Array.Empty<object>()); _profiles.Name = "wifi-profili";
            var bConn = Ui.Btn("Connetti", () => _ = Connect()); bConn.Name = "wifi-connetti";
            var bDisc = Ui.Btn("Disconnetti", () => _ = Disconnect()); bDisc.Name = "wifi-disconnetti";
            ToolTip.SetTip(bConn, "Connette con un profilo già salvato in Windows (nessuna password gestita dal programma). Se selezioni una rete con un profilo, usa quello.");

            _name = Ui.Input("", 220, "Nome del rilievo (es. Piano 1)"); _name.Name = "wifi-nome";
            _place = Ui.Input("", 220, "Punto / stanza (facoltativo)"); _place.Name = "wifi-luogo";
            _surveyInfo = new TextBlock { Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Name = "wifi-rilievo-info" };
            var bSave = Ui.Btn("Salva rilievo", () => _ = SaveSurvey(), true); bSave.Name = "wifi-salva";
            ToolTip.SetTip(bSave, "Salva il rilievo (JSON con reti e campioni) nella cartella della lavorazione aperta in «Collaudo cavi/link» (sottocartella Wi-Fi), altrimenti nella cartella dati accanto al programma (iSINAPSi-networKING-Dati\\Rilievi Wi-Fi).");
            var bNew = Ui.Btn("Nuovo rilievo", NewSurvey); bNew.Name = "wifi-nuovo";
            var bOpen = Ui.Btn("Apri rilievo…", () => _ = OpenSurvey()); bOpen.Name = "wifi-apri";
            var bCmp = Ui.Btn("Confronta con…", () => _ = CompareWith()); bCmp.Name = "wifi-confronta";
            ToolTip.SetTip(bCmp, "Confronta un rilievo salvato (A) con quello attuale (B): reti nuove/scomparse, canali cambiati, differenza di segnale.");
            var bDir = Ui.Btn("Apri cartella", () => { try { var d = SaveFolder(); ExportOpener.OpenFolder(_ctx, d); } catch (Exception ex) { _ = Dialogs.Show(_ctx.MainWindow, "Cartella dei rilievi non disponibile. " + SafeIo.Describe(ex), Brand.Name, warning: true); } }); bDir.Name = "wifi-cartella";
            _op = new OperationBar(_ctx, "wifi", "rilievo Wi-Fi") { CustomExport = Export }; _op.Cancel = () => { _cts?.Cancel(); _cts = null; };
            ToolTip.SetTip(_op.CsvButton, "Elenco delle reti (CSV, UTF-8, separatore ;) con canale consigliato."); ToolTip.SetTip(_op.PdfButton, "Rapporto PDF: riepilogo, segnale nel tempo, uso dei canali, tabella delle reti, dettagli IE."); ToolTip.SetTip(_op.HtmlButton, "Rapporto HTML con gli stessi contenuti del PDF.");

            var sp = new StackPanel { Margin = new Thickness(16) };
            sp.Children.Add(Ui.Title("Wi-Fi"));
            sp.Children.Add(new TextBlock { Text = "Reti visibili dalla scheda Wi-Fi dell'host, con i dati dichiarati dagli AP. Nessuna posizione geografica: si registrano solo segnale, canali e capacità.", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            sp.Children.Add(_perm);
            sp.Children.Add(Ui.Card(new StackPanel { Children = { _source, Ui.Row(Ui.Label("Scheda"), _iface, _scan, _cont, _interval, _sample), _conn, Ui.Row(Ui.Label("Profilo salvato"), _profiles, bConn, bDisc), _status } }));
            sp.Children.Add(Ui.Row(_filter, _band));
            sp.Children.Add(_grid);
            sp.Children.Add(_tabs);
            sp.Children.Add(Ui.Card(new StackPanel { Children = { new TextBlock { Text = "Rilievo e storico", Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) }, Ui.Row(_name, _place, bSave, bNew), Ui.Row(bOpen, bCmp, bDir), _surveyInfo, _op } }));
            RefreshSource();
            return new ScrollViewer { Content = sp };
        }

        private void RefreshSource()
        {
            _sample.IsVisible = _src == null || _src.IsSample == false && _ifaces.Count == 0;
            if (_src == null) { _source.Text = _srcError; _scan.IsEnabled = _cont.IsEnabled = false; _status.Text = ""; ShowSurveyInfo(); return; }
            _scan.IsEnabled = _cont.IsEnabled = true;
            try { _ifaces = _src.Interfaces(); } catch (Exception ex) { _ifaces = new List<WifiInterface>(); _status.Text = "⚠ " + SafeIo.Describe(ex); }
            _iface.ItemsSource = _ifaces; if (_ifaces.Count > 0 && _iface.SelectedIndex < 0) _iface.SelectedIndex = 0;
            _source.Text = "Fonte: " + _src.Name + (_ifaces.Count == 0 ? " · nessuna scheda Wi-Fi trovata (servizio WLAN attivo? scheda disattivata?)" : "");
            _sample.IsVisible = !_src.IsSample && _ifaces.Count == 0;
            if (_src.Permission.Required) { _permText.Text = _src.Permission.Text + (_src.Permission.Detail.Length > 0 ? "\n" + _src.Permission.Detail : ""); _perm.IsVisible = _src.Permission.Denied; }
            RefreshConnection();
            ShowSurveyInfo();
        }

        private void UseSample()
        {
            _timer?.Stop(); _src = new SampleWifiSource(m => _ctx.Oui.Lookup(m)); _survey = new WifiSurvey(); _rows.Clear(); RefreshSource(); _ = ScanOnce();
        }

        private void RefreshConnection()
        {
            if (_src == null || IfaceId == Guid.Empty) { _conn.Text = ""; return; }
            try
            {
                var c = _src.Current(IfaceId); _conn.Text = c.Text; _conn.Foreground = c.Connected ? Ui.Lime : Ui.TextDim;
                var profiles = _src.Profiles(IfaceId); var cur = _profiles.SelectedItem as string;
                _profiles.ItemsSource = profiles; _profiles.SelectedItem = cur != null && profiles.Contains(cur) ? cur : profiles.FirstOrDefault(p => p == c.Profile) ?? profiles.FirstOrDefault();
            }
            catch (WifiException ex) { _conn.Text = ex.Message; _conn.Foreground = Ui.Warn; ShowPermissionIfNeeded(ex); }
            catch (Exception ex) { _conn.Text = SafeIo.Describe(ex); _conn.Foreground = Ui.Warn; }
        }

        private void ShowPermissionIfNeeded(WifiException ex)
        {
            if (ex.Code != 5 || _src == null) return;
            _permText.Text = _src.Permission.Text + (_src.Permission.Detail.Length > 0 ? "\n" + _src.Permission.Detail : ""); _perm.IsVisible = true;
        }

        internal async Task ScanOnce(bool fromTimer = false)
        {
            if (_src == null || _busy) return;
            if (IfaceId == Guid.Empty) { _status.Text = "Nessuna scheda Wi-Fi."; return; }
            _busy = true; _cts ??= new CancellationTokenSource();
            if (!fromTimer) _op.Start("Scansione delle reti Wi-Fi…", true);
            try
            {
                var aps = await _src.ScanAsync(IfaceId, true, _cts.Token);
                _perm.IsVisible = false;
                if (_survey.Interface.Length == 0) { _survey.Interface = (_iface.SelectedItem as WifiInterface)?.Description ?? ""; _survey.Host = Environment.MachineName; _survey.AppVersion = Brand.Version; }
                _survey.Add(aps, DateTime.Now);
                RefreshConnection(); Refill(); DrawSignal(); DrawChannels(); ShowSurveyInfo();
                _status.Text = $"{DateTime.Now:HH:mm:ss} · {aps.Count} reti ({aps.Select(a => a.SsidText).Distinct().Count()} SSID) · scansione n. {_survey.Scans}" + (_src.IsSample ? " · DATI DI ESEMPIO" : "");
                if (!fromTimer) _op.Finish($"{aps.Count} reti");
            }
            catch (OperationCanceledException) { if (!fromTimer) _op.Finish("Interrotta", interrupted: true); }
            catch (WifiException ex) { _status.Text = "⚠ " + ex.Message; ShowPermissionIfNeeded(ex); if (!fromTimer) _op.Finish(ex.Message, ok: false); }
            catch (Exception ex) { Diag.Write("Wi-Fi", ex); _status.Text = "⚠ " + SafeIo.Describe(ex); if (!fromTimer) _op.Finish(SafeIo.Describe(ex), ok: false); }
            finally { _busy = false; }
        }

        private void ToggleContinuous()
        {
            if (_timer != null && _timer.IsEnabled) { _timer.Stop(); _cont.Content = "Scansione continua"; _op.Finish($"Scansione continua fermata · {_survey.Scans} scansioni"); return; }
            var s = new[] { 5, 10, 30, 60 }[Math.Max(0, _interval.SelectedIndex)];
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(s) }; _timer.Tick += (o, e) => _ = ScanOnce(true);
            _timer.Start(); _cont.Content = "Ferma scansione continua"; _op.Start($"Scansione continua ogni {s} s (segnale registrato nel rilievo)", true);
            _ = ScanOnce(true);
        }

        private void Refill()
        {
            if (_grid == null) return;
            var f = (_filter.Text ?? "").Trim(); var band = _band.SelectedIndex <= 0 ? "" : _band.SelectedItem as string ?? "";
            var list = _survey.Aps.Where(a => band.Length == 0 || a.Band == band)
                .Where(a => f.Length == 0 || new[] { a.SsidText, a.Bssid, a.Vendor, a.Security, a.Standard, a.ChannelText, a.Band }.Any(x => x.Contains(f, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(a => a.Connected).ThenByDescending(a => a.Rssi).ToList();
            _refilling = true;
            try
            {
                _rows.Clear(); foreach (var a in list) _rows.Add(new WifiRow(a));
                foreach (var r in _rows.Where(r => _sel.Contains(r.A.Bssid))) _grid.SelectedItems.Add(r);
            }
            finally { _refilling = false; }
            ShowDetails();
        }

        private void ShowDetails()
        {
            var a = _grid.SelectedItems.OfType<WifiRow>().FirstOrDefault()?.A ?? _survey.Aps.FirstOrDefault(x => x.Connected) ?? _survey.Aps.OrderByDescending(x => x.Rssi).FirstOrDefault();
            if (a == null) { _details.Text = "Nessuna rete: avvia una scansione."; return; }
            var sb = new StringBuilder();
            sb.AppendLine($"{a.SsidText}  ·  {a.Bssid}  ·  {(a.Vendor.Length > 0 ? a.Vendor : "produttore sconosciuto")}{(a.Connected ? "  ·  CONNESSA" : "")}");
            sb.AppendLine($"Segnale {a.Rssi} dBm ({WifiAnalysis.Quality(a.Rssi)}){(a.Samples > 1 ? $", media {a.RssiAvg:0} (min {a.RssiMin}, max {a.RssiMax}) su {a.Samples} scansioni" : "")} · qualità {a.Quality}%");
            sb.AppendLine($"Canale {a.ChannelText} · {a.Band} · {a.FreqMHz} MHz · larghezza {a.WidthMHz} MHz (centro {a.CenterFreqMHz} MHz) · {a.Standard}{(a.Streams > 0 ? $" · {a.Streams} flussi spaziali" : "")}");
            sb.AppendLine($"Sicurezza {a.Security}{(a.Akm.Length > 0 ? " · " + a.Akm : "")}{(a.Ciphers.Length > 0 ? " · " + a.Ciphers : "")} · PMF {(a.PmfRequired ? "obbligatorio" : a.Pmf ? "facoltativo" : "no")}");
            sb.AppendLine($"Roaming {a.RoamingText} · beacon {a.BeaconMs} ms{(a.Country.Length > 0 ? " · paese " + a.Country : "")}{(a.Stations >= 0 ? $" · {a.Stations} stazioni, canale occupato {a.ChannelUtilPct:0}%" : "")}");
            sb.AppendLine(); sb.AppendLine("Information Element decodificati:");
            foreach (var d in a.Details) sb.AppendLine("  • " + d);
            _details.Text = sb.ToString();
        }

        private static Bitmap Bmp(byte[] png) { using var ms = new MemoryStream(png); return new Bitmap(ms); }

        private List<string> SignalSelection() => _sel.Count > 0 ? _sel.ToList() : WifiReport.TopBssids(_survey);

        private void DrawSignal()
        {
            if (_sigImg == null) return;
            var s = _survey; var sel = SignalSelection();
            _sigImg.SetRenderer((w, h, sc) => WifiCharts.Signal(s, sel, w, h, CableCharts.Dark, sc));
        }

        private void DrawChannels()
        {
            if (_chanPanel == null) return;
            _chanPanel.Children.Clear();
            var bests = WifiReport.Bands.Where(b => _survey.Aps.Any(a => a.Band == b)).Select(b => WifiAnalysis.BestText(_survey.Aps, b, _survey.ConnectedBssid)).ToList();
            // una riga per banda, sempre a capo entro la larghezza della finestra (alpha12: niente testo tagliato a destra)
            _best.Text = bests.Count == 0 ? "" : "Canale consigliato (meno occupato, pesato per segnale e BSS Load):\n" + string.Join("\n", bests.Select(x => "• " + x));
            var aps = _survey.Aps.ToList(); var own = _survey.ConnectedBssid;
            foreach (var b in WifiReport.Bands.Where(b => aps.Any(a => a.Band == b)))
            {
                var band = b;
                var ch = new ResponsiveChart { Name = "wifi-canali-" + b.Replace(",", "").Replace(" ", ""), MinChartHeight = 210, MaxChartHeight = 290, HeightRatio = 0.25, Margin = new Thickness(0, 0, 0, 8) };
                ch.SetRenderer((w, h, sc) => WifiCharts.Channels(aps, band, w, h, CableCharts.Dark, own, sc));
                _chanPanel.Children.Add(ch);
            }
        }

        private void ShowSurveyInfo()
        {
            if (_surveyInfo == null) return;
            _surveyInfo.Text = $"Rilievo: {_survey.Title}{(_survey.File.Length > 0 ? " · " + _survey.File : " · non salvato")} · {_survey.Scans} scansioni · {_survey.Aps.Count} reti · {_survey.Samples.Count} campioni\nCartella: {Folder()}";
        }

        /// <summary>Cartella dei rilievi: sottocartella «Wi-Fi» della lavorazione aperta nel Collaudo cavi/link, altrimenti Lavorazioni\Rilievi Wi-Fi.</summary>
        internal string Folder(bool resolve = false)
        {
            if (_ctx.Job != null && Directory.Exists(_ctx.Job.Folder)) return Path.Combine(_ctx.Job.Folder, "Wi-Fi"); // alpha14: lavorazione globale
            var ses = _ctx.Modules.OfType<CableModule>().FirstOrDefault()?.Session;
            if (ses != null && ses.Folder.Length > 0) return Path.Combine(ses.Folder, "Wi-Fi");
            var conf = _ctx.Data.Cable?.SessionBase;
            string b;
            if (resolve) { b = CableSessionStore.ResolveBase(conf, out var note); if (note.Length > 0 && !_noteShown) { _noteShown = true; _ctx.Notify("Cartella predefinita non scrivibile: rilievi salvati in " + b, true); } }
            else b = CableSessionStore.PeekBase(conf);
            // alpha13: senza cartella scelta a mano i rilievi stanno accanto a Lavorazioni (cartella dati\Rilievi Wi-Fi)
            return (conf ?? "").Trim().Length == 0 && Path.GetDirectoryName(b.TrimEnd('\\', '/')) is { Length: > 0 } up ? Path.Combine(up, "Rilievi Wi-Fi") : Path.Combine(b, "Rilievi Wi-Fi");
        }
        private bool _noteShown;

        /// <summary>Cartella dei rilievi pronta per scrivere: creata se manca (anche le cartelle superiori); se Windows blocca i Documenti, quella di riserva.</summary>
        internal string SaveFolder() => SafeIo.EnsureDir(Folder(true));

        private void ApplyNames() { var n = (_name.Text ?? "").Trim(); var p = (_place.Text ?? "").Trim(); if (n.Length > 0) _survey.Name = n; if (p.Length > 0) _survey.Place = p; _survey.Technician = Stamp; }

        internal async Task<string?> SaveSurvey()
        {
            if (_survey.Scans == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessuna scansione da salvare.", Brand.Name); return null; }
            ApplyNames();
            try
            {
                var dir = SaveFolder();
                if (_survey.File.Length == 0 || !File.Exists(_survey.File) || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(_survey.File)), dir, StringComparison.OrdinalIgnoreCase))
                    _survey.File = SafeIo.FreeFile(dir, "rilievo-wifi_" + SafeIo.Stamp(_survey.Started.Year > 2000 ? _survey.Started : DateTime.Now) + "_" + SafeIo.SafeName(_survey.Name, 40), ".json");
                SafeIo.WriteAllText(_survey.File, WifiSurveyStore.ToJson(_survey), new UTF8Encoding(false));
                ShowSurveyInfo(); _ctx.Notify("✓ Rilievo Wi-Fi salvato: " + _survey.File, false);
                return _survey.File;
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Rilievo non salvato. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
        }

        private void NewSurvey() { _timer?.Stop(); _cont.Content = "Scansione continua"; _survey = new WifiSurvey(); _sel.Clear(); _rows.Clear(); _details.Text = ""; DrawSignal(); DrawChannels(); ShowSurveyInfo(); _status.Text = "Nuovo rilievo: avvia una scansione."; }

        private async Task<string?> Pick(string title)
        {
            var types = new List<FilePickerFileType> { new FilePickerFileType("Rilievo Wi-Fi (rilievo-wifi_*.json)") { Patterns = new[] { "*.json" } } };
            var dir = Folder(); try { dir = SaveFolder(); } catch { }
            var start = await _ctx.MainWindow.StorageProvider.TryGetFolderFromPathAsync(dir);
            var files = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = types, SuggestedStartLocation = start });
            return files.FirstOrDefault()?.TryGetLocalPath();
        }

        private async Task OpenSurvey()
        {
            try
            {
                var p = await Pick("Apri un rilievo Wi-Fi salvato"); if (string.IsNullOrEmpty(p)) return;
                _timer?.Stop(); _cont.Content = "Scansione continua";
                LoadSurvey(WifiSurveyStore.Load(p));
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Rilievo non letto. " + SafeIo.Describe(ex, null, reading: true), Brand.Name, warning: true); }
        }

        internal void LoadSurvey(WifiSurvey s)
        {
            _survey = s; _name.Text = s.Name; _place.Text = s.Place; _sel.Clear();
            Refill(); DrawSignal(); DrawChannels(); ShowSurveyInfo();
            _status.Text = $"Rilievo aperto: {s.Title} ({s.Started:dd/MM/yyyy HH:mm}). Una nuova scansione si aggiunge a questo rilievo.";
        }

        private async Task CompareWith()
        {
            if (_survey.Scans == 0) { await Dialogs.Show(_ctx.MainWindow, "Fai prima una scansione (o apri un rilievo) da confrontare.", Brand.Name); return; }
            try { var p = await Pick("Rilievo da confrontare (A) con quello attuale (B)"); if (string.IsNullOrEmpty(p)) return; ShowCompare(WifiSurveyStore.Load(p), _survey); }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Rilievo non letto. " + SafeIo.Describe(ex, null, reading: true), Brand.Name, warning: true); }
        }

        internal Window ShowCompare(WifiSurvey a, WifiSurvey b)
        {
            ApplyNames();
            var rows = WifiCompare.Compare(a, b);
            var w = Dialogs.NewWindow("Confronto rilievi Wi-Fi"); w.Width = 1180; w.Height = 680; w.Name = "wifi-confronto";
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,170,80,80,80,80,80,100,*") };
            int r = 0;
            void Cell(string t, int c, IBrush br, bool bold = false) { var tb = new TextBlock { Text = t, Foreground = br, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Margin = new Thickness(0, 2, 8, 2), FontFamily = c == 1 ? Ui.Mono : FontFamily.Default }; Grid.SetColumn(tb, c); Grid.SetRow(tb, r); grid.Children.Add(tb); }
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); for (int i = 0; i < WifiReport.CompareCols.Length; i++) Cell(WifiReport.CompareCols[i], i, Ui.Lime, true);
            foreach (var x in rows)
            {
                r++; grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); var cells = WifiReport.CompareRow(x);
                var br = x.Status == "invariata" ? Ui.Text : x.Status is "nuova" or "segnale migliorato" ? Ui.Lime : Ui.Warn;
                for (int i = 0; i < cells.Count; i++) Cell(cells[i], i, i == 8 || i == 7 ? br : Ui.Text, i == 8 && x.Status != "invariata");
            }
            var info = new TextBlock { Text = $"A: {a.Title} · {a.Started:dd/MM/yyyy HH:mm} · {a.Aps.Count} reti      B: {b.Title} · {b.Started:dd/MM/yyyy HH:mm} · {b.Aps.Count} reti\nDifferenza = segnale medio B − A; sotto 6 dB = invariata. " +
                $"Nuove {rows.Count(x => x.Status == "nuova")} · scomparse {rows.Count(x => x.Status == "scomparsa")} · canale cambiato {rows.Count(x => x.Status == "canale cambiato")} · migliorate {rows.Count(x => x.Status == "segnale migliorato")} · peggiorate {rows.Count(x => x.Status == "segnale peggiorato")}",
                Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.TextDim, VerticalAlignment = VerticalAlignment.Center };
            async Task Save(string kind)
            {
                try
                {
                    var dir = SaveFolder();
                    var p = CableSessionStore.FreeFile(dir, "confronto-wifi_" + SafeIo.Stamp(DateTime.Now), "." + kind);
                    SafeIo.WriteAllText(p, kind == "csv" ? WifiReport.CompareCsv(a, b, Stamp) : WifiReport.CompareHtml(a, b, Stamp), new UTF8Encoding(kind == "csv"));
                    msg.Text = "Salvato: " + p;
                }
                catch (Exception ex) { msg.Text = "⚠ " + SafeIo.Describe(ex); }
            }
            var bc = Ui.Btn("Esporta CSV", () => _ = Save("csv")); bc.Name = "wifi-confronto-csv";
            var bh = Ui.Btn("Esporta HTML", () => _ = Save("html")); bh.Name = "wifi-confronto-html";
            w.Content = new DockPanel { Margin = new Thickness(16), Children = { Dock(info, Avalonia.Controls.Dock.Top), Dock(Ui.Row(bc, bh, msg), Avalonia.Controls.Dock.Bottom), new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } } };
            Dialogs.ShowWindow(w, _ctx.MainWindow);
            return w;
        }
        private static T Dock<T>(T c, Avalonia.Controls.Dock d) where T : Control { DockPanel.SetDock(c, d); return c; }

        private async Task Connect()
        {
            if (_src == null || IfaceId == Guid.Empty) return;
            var sel = _grid.SelectedItems.OfType<WifiRow>().FirstOrDefault()?.A;
            var profiles = _profiles.ItemsSource as IEnumerable<string> ?? Array.Empty<string>();
            var prof = sel != null && profiles.Contains(sel.Ssid) ? sel.Ssid : _profiles.SelectedItem as string;
            if (string.IsNullOrEmpty(prof)) { await Dialogs.Show(_ctx.MainWindow, "Nessun profilo Wi-Fi salvato in Windows per questa rete. Il programma usa solo i profili esistenti: aggiungi la rete da Windows e riprova.", Brand.Name); return; }
            if (await Dialogs.Show(_ctx.MainWindow, $"Connettere la scheda Wi-Fi con il profilo «{prof}»?\nSe ora sei connesso via Wi-Fi a un'altra rete, la connessione attuale si interrompe.", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            var (ok, m) = _src.Connect(IfaceId, prof!, sel?.Bssid);
            _status.Text = (ok ? "✓ " : "⚠ ") + m; FileLog.Write("Wi-Fi: connessione al profilo " + prof + ": " + m);
            await Task.Delay(ok && !_src.IsSample ? 4000 : 100); RefreshConnection(); if (ok) await ScanOnce();
        }

        private async Task Disconnect()
        {
            if (_src == null || IfaceId == Guid.Empty) return;
            if (await Dialogs.Show(_ctx.MainWindow, "Disconnettere la scheda Wi-Fi dalla rete attuale?", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            var (ok, m) = _src.Disconnect(IfaceId); _status.Text = (ok ? "✓ " : "⚠ ") + m; FileLog.Write("Wi-Fi: disconnessione: " + m);
            await Task.Delay(ok && !_src.IsSample ? 1500 : 50); RefreshConnection(); if (ok) await ScanOnce();
        }

        private async Task ExportSignalCsv()
        {
            if (_survey.Samples.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessun campione del segnale: avvia una scansione.", Brand.Name); return; }
            ApplyNames();
            try
            {
                var dir = SaveFolder();
                var p = CableSessionStore.FreeFile(dir, "segnale-wifi_" + SafeIo.Stamp(DateTime.Now), ".csv");
                SafeIo.WriteAllText(p, WifiSurveyStore.SignalCsv(_survey, _sel.Count > 0 ? _sel : null, Stamp, Brand.ReportFooter + " · " + Brand.NameTm + " " + Brand.Version), new UTF8Encoding(true));
                _ctx.Notify("✓ CSV del segnale salvato: " + p, false);
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "CSV del segnale non salvato. " + SafeIo.Describe(ex), Brand.Name, warning: true); }
        }

        internal async Task<string?> Export(string kind)
        {
            if (_survey.Scans == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessuna scansione da esportare.", Brand.Name); return null; }
            ApplyNames(); var s = _survey; var stamp = Stamp; var sel = SignalSelection();
            try
            {
                var dir = SaveFolder();
                var stem = "rilievo-wifi_" + SafeIo.Stamp(DateTime.Now);
                string path;
                if (kind == "csv") { path = CableSessionStore.FreeFile(dir, stem, ".csv"); SafeIo.WriteAllText(path, WifiSurveyStore.ApCsv(s, stamp, Brand.ReportFooter + " · " + Brand.NameTm + " " + Brand.Version), new UTF8Encoding(true)); }
                else if (kind == "html") { path = CableSessionStore.FreeFile(dir, stem, ".html"); var html = await Task.Run(() => WifiReport.Html(s, stamp, sel)); SafeIo.WriteAllText(path, html, new UTF8Encoding(false)); }
                else { path = CableSessionStore.FreeFile(dir, stem, ".pdf"); var pdf = await Task.Run(() => WifiReport.Pdf(s, stamp, PdfReport.LoadLogo(), sel)); SafeIo.WriteAllBytes(path, pdf); }
                if (s.File.Length == 0) await SaveSurvey();
                return path;
            }
            catch (Exception ex) { Diag.Write("Esportazione Wi-Fi", ex); await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
        }

        // ---- per test e immagini dimostrative
        internal WifiSurvey SurveyForTest => _survey;
        internal async Task ScanForTest(int n, DateTime t0, int stepS = 5)
        {
            for (int i = 0; i < n; i++) { var aps = await _src!.ScanAsync(IfaceId, true, default); _survey.Add(aps, t0.AddSeconds(stepS * i)); }
            _survey.Started = t0; _survey.Interface = (_iface.SelectedItem as WifiInterface)?.Description ?? ""; _survey.AppVersion = Brand.Version;
            RefreshConnection(); Refill(); DrawSignal(); DrawChannels(); ShowSurveyInfo();
            _status.Text = $"{t0.AddSeconds(stepS * (n - 1)):HH:mm:ss} · {_survey.Aps.Count} reti · scansione n. {_survey.Scans}" + (_src.IsSample ? " · DATI DI ESEMPIO" : "");
        }
        internal void SelectForTest(params string[] bssids) { _sel = bssids.ToHashSet(StringComparer.OrdinalIgnoreCase); Refill(); DrawSignal(); }
        internal void TabForTest(int i) => _tabs.SelectedIndex = i;
        internal void NamesForTest(string n, string p) { _name.Text = n; _place.Text = p; ApplyNames(); ShowSurveyInfo(); }
        internal void PermissionDeniedForTest()
        {
            var p = new WifiPermission { Required = true, Denied = true, Detail = "Windows build 26100 (24H2 o successiva: permesso richiesto) · servizio di localizzazione attivo · accesso app attivo · app desktop SPENTO" };
            _permText.Text = p.Text + "\n" + p.Detail; _perm.IsVisible = true; _status.Text = "⚠ WlanGetNetworkBssList: accesso negato (permesso di localizzazione di Windows)";
        }
        internal IWifiSource? SourceForTest { get => _src; set { _src = value; RefreshSource(); } }
    }
}
