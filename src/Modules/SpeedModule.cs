// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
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
    /// Speed test (alpha4). Internet: Cloudflare o LibreSpeed con client scritto da zero, server sempre mostrato (niente Ookla).
    /// LAN: protocollo proprio NKLAN1 fra due istanze (una fa da server temporaneo con token), TCP o UDP con throughput, jitter e perdita.
    /// La regola del firewall si apre solo su richiesta (UAC) e si rimuove a fine prova, all'arresto del server e alla chiusura.
    /// </summary>
    internal sealed partial class SpeedModule : INkModule, IClosingModule
    {
        public string Id => "speedtest";
        public string Title => "Speed test";
        public int Order => 6;
        private NkContext _ctx = null!;
        private TabControl _tabs = null!;
        private ScrollViewer _netScroll = null!;
        internal ScrollViewer InternetScroll => _netScroll;
        // Internet
        private ComboBox _engine = null!, _servers = null!; private CheckBox _adaptive = null!;
        private TextBox _custom = null!, _netLog = null!;
        private NumericUpDown _secs = null!, _streams = null!;
        private OperationBar _opNet = null!, _opLan = null!, _opSrv = null!;
        private DateTime _srvStarted;
        private TextBlock _phase = null!, _live = null!, _server = null!, _result = null!;
        private Button _start = null!, _stop = null!;
        private CancellationTokenSource? _cts, _lanCts;
        private SpeedResult? _last;
        private List<SpeedServer> _list = new List<SpeedServer>();
        // LAN
        private LanSpeedServer? _srv;
        private TextBox _lanLog = null!, _cHost = null!, _cToken = null!;
        private NumericUpDown _sPort = null!, _sIdle = null!, _cPort = null!, _cSecs = null!, _cStreams = null!, _cRate = null!, _cSize = null!;
        private ComboBox _cProto = null!, _cDir = null!;
        private TextBlock _token = null!, _srvState = null!, _lanResult = null!, _fwState = null!;
        private Button _sStart = null!, _sStop = null!, _fwOpen = null!, _fwClose = null!, _cStart = null!;
        private Border _residual = null!;
        private LanResult? _lastLan;
        private bool _fwOpenedByUs;

        public static string FirewallMarker => Path.Combine(AppPaths.Data, "speedtest-lan-regola-temporanea.flag");

        public void Initialize(NkContext ctx) { _ctx = ctx; }

        public Control CreateView()
        {
            _tabs = new TabControl { Margin = new Thickness(12) };
            _netScroll = new ScrollViewer { Name = "st-internet-scroll", Content = InternetView() };
            _tabs.Items.Add(new TabItem { Header = "Internet", Content = _netScroll });
            _tabs.Items.Add(new TabItem { Header = "LAN (tra due host)", Content = new ScrollViewer { Content = LanView() } });
            _tabs.Items.Add(new TabItem { Header = "Storico", Content = new ScrollViewer { Content = HistoryView() } });
            return _tabs;
        }

        internal void Select(int i) => _tabs.SelectedIndex = i;

        private static NumericUpDown Num(string name, int min, int max, int val, double w = 110) =>
            new NumericUpDown { Name = name, Minimum = min, Maximum = max, Value = val, Increment = 1, Width = w, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };

        // ======================= Internet
        private Control InternetView()
        {
            _engine = Ui.Combo(330, new object[] { "Automatico: server più vicino (Italia per primi, riserva Cloudflare)", "Cloudflare (speed.cloudflare.com)", "LibreSpeed: scegli il server", "LibreSpeed: server personalizzato (URL)" }, 0);
            _engine.Name = "st-motore";
            _servers = new ComboBox { Name = "st-server", Width = 420, Margin = new Thickness(0, 0, 8, 6), PlaceholderText = "Carica l'elenco dei server LibreSpeed", IsEnabled = false };
            var load = Ui.Btn("Carica server", () => _ = LoadServers()); load.Name = "st-carica-server"; ToolTip.SetTip(load, "Scarica l'elenco dei server LibreSpeed pubblici e misura la latenza di ciascuno.");
            _custom = Ui.Input(_ctx.Data.LibreSpeedCustom, 330, "https://speedtest.esempio.it/backend/"); _custom.Name = "st-url"; _custom.IsEnabled = false;
            _engine.SelectionChanged += (o, e) => { _servers.IsEnabled = _engine.SelectedIndex == 2; _custom.IsEnabled = _engine.SelectedIndex == 3; };
            _secs = Num("st-durata", 5, 30, 12); _streams = Num("st-flussi", 1, 16, 8);
            _adaptive = Ui.Check("Flussi e durata adattivi (8-16 flussi, fine appena la velocità è stabile)"); _adaptive.Name = "st-adattivo"; _adaptive.IsChecked = true;
            _start = Ui.Btn("▶ Avvia speed test", () => _ = RunInternet(), true); _start.Name = "st-avvia"; ToolTip.SetTip(_start, "Avvia la misura di ping, jitter, download e upload verso il server scelto.");
            _stop = Ui.Btn("■ Ferma", () => _cts?.Cancel()); _stop.Name = "st-ferma"; _stop.IsEnabled = false; ToolTip.SetTip(_stop, "Interrompe subito lo speed test in corso.");
            _opNet = new OperationBar(_ctx, "speedtest-internet", "speed test Internet") { Result = InternetReport }; _opNet.Cancel = () => _cts?.Cancel(); _opNet.ShowStopButton = false;
            _phase = Ui.Label("Pronto.", true);
            _live = new TextBlock { Text = "", FontSize = Ui.Fs(34), FontWeight = FontWeight.Bold, Foreground = Ui.Lime, Margin = new Thickness(0, 2, 0, 2) };
            _server = new TextBlock { Text = "Server: Cloudflare speed.cloudflare.com", Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4), Name = "st-server-mostrato" };
            _result = new TextBlock { Text = "", Foreground = Ui.Text, FontFamily = Ui.Mono, FontSize = Ui.Fs(14), TextWrapping = TextWrapping.Wrap, Name = "st-risultato" };
            _netLog = Ui.Output(); _netLog.Height = 160; _netLog.IsTabStop = false;
            // 16.18: l'aggiunta di righe nel log non deve mai trascinare lo ScrollViewer esterno tagliando tachimetro e grafici
            _netLog.AddHandler(Control.RequestBringIntoViewEvent, (_, e) => e.Handled = true);
            _gauge = new ResponsiveChart { Name = "st-tachimetro", Design = new Size(600, 380), ViewportCap = 0.46, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 6) };
            _picker = new NicPicker(_ctx, "speedtest", "st");
            _stLabel = Ui.Input(_ctx.Data.SpeedLabel, 300, "facoltativa, es. Ufficio 2 – Wi-Fi 5 GHz"); _stLabel.Name = "st-etichetta";
            ResetGauge();
            return new StackPanel
            {
                Margin = new Thickness(0, 8, 0, 0),
                Children =
                {
                    Ui.Card(new StackPanel { Children = {
                        (_stConfig = new StackPanel { Name = "st-impostazioni", Children = {
                        Ui.Row(Ui.Label("Motore"), _engine, Ui.Label("Durata max s"), _secs, Ui.Label("Flussi iniziali"), _streams), _adaptive,
                        Ui.Row(Ui.Label("Server LibreSpeed"), _servers, load),
                        Ui.Row(Ui.Label("URL personalizzato"), _custom, Ui.Label("cartella con garbage.php, empty.php e getIP.php", true)),
                        _picker,
                        Ui.Row(Ui.Label("Etichetta / luogo"), _stLabel, Ui.Label("salvata nello storico locale con ogni risultato", true)),
                        } }),
                        Ui.Row(_start, _stop, CfgBtn()),
                        _opNet, _phase,
                    } }),
                    Ui.Card(new StackPanel { Children = { GaugeRow(), _server, _live, _result } }),
                    Ui.Card(PublicNetCard()),
                    Ui.Label("Latenza = tempo di apertura della connessione TCP verso il server (solo rete: niente TLS né elaborazione del server; ripiego: richieste leggere su connessione già aperta meno il tempo del server). Jitter = media delle differenze fra latenze consecutive (anche RFC 3550 nel report). " +
                             "Download e upload con 8 flussi che salgono fino a 16 se la linea non è ancora piena; la prova finisce appena la velocità è stabile (al massimo la durata indicata); risultato = velocità sostenuta, esclusa la rampa di avvio. " +
                             "Cloudflare: endpoint pubblici di speed.cloudflare.com; Cloudflare dichiara di raccogliere i risultati in forma aggregata. LibreSpeed: server pubblici di volontari e sponsor o un server tuo. " +
                             "Client scritto da zero, nessun programma di misura esterno. Risultati indicativi: chiudere download e streaming durante la prova.", true),
                    _netLog,
                }
            };
        }

        // 16.16: durante il test le impostazioni si richiudono, così tachimetro, grafici e risultati restano interi a schermo
        private StackPanel _stConfig = null!; private Button _stCfgBtn = null!;
        internal bool SettingsVisible => _stConfig.IsVisible;
        internal void ShowSettings(bool show) { _stConfig.IsVisible = show; _stCfgBtn.Content = show ? "⚙ Nascondi impostazioni" : "⚙ Mostra impostazioni"; if (!show) ScrollInternetTop(); }
        internal void ScrollInternetTop() { if (_netScroll == null) return; _netScroll.Offset = new Vector(0, 0); Dispatcher.UIThread.Post(() => { if (_netScroll != null) _netScroll.Offset = new Vector(0, 0); }, DispatcherPriority.Background); }
        private Button CfgBtn() { _stCfgBtn = Ui.Btn("⚙ Nascondi impostazioni", () => ShowSettings(!_stConfig.IsVisible)); _stCfgBtn.Name = "st-impostazioni-mostra"; ToolTip.SetTip(_stCfgBtn, "Mostra o nasconde le impostazioni del test per lasciare più spazio a tachimetro e grafici."); return _stCfgBtn; }

        private void NetLog(string s) => Post(() => { var t = (_netLog.Text ?? "") + $"[{DateTime.Now:HH:mm:ss}] {s}\n"; if (t.Length > 100_000) t = t.Substring(t.Length - 80_000); _netLog.Text = t; });
        internal void NetLogForTest(string s) => NetLog(s);
        private static void Post(Action a) { if (Dispatcher.UIThread.CheckAccess()) a(); else Dispatcher.UIThread.Post(a); }

        private async Task LoadServers()
        {
            try
            {
                _phase.Text = "Caricamento dell'elenco dei server LibreSpeed…";
                _opNet.Start("Caricamento e misura della latenza dei server LibreSpeed", indeterminate: true);
                using var http = InternetSpeed.NewClient();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                var all = await InternetSpeed.LoadLibreSpeedServersAsync(http, cts.Token);
                NetLog($"Elenco LibreSpeed: {all.Count} server ({InternetSpeed.LibreSpeedList}). Misura della latenza…");
                _list = await InternetSpeed.RankAsync(http, all, cts.Token);
                _servers.ItemsSource = _list; if (_list.Count > 0) _servers.SelectedIndex = 0;
                _servers.IsEnabled = true; if (_engine.SelectedIndex < 2) _engine.SelectedIndex = 2;
                _phase.Text = $"{_list.Count(s => s.PingMs.HasValue)} server raggiungibili su {_list.Count}.";
                _opNet.Finish(_phase.Text);
            }
            catch (Exception ex) { _phase.Text = "Elenco non disponibile: " + (ex.InnerException ?? ex).Message; NetLog(_phase.Text); _opNet.Finish("elenco non disponibile", ok: false); }
        }

        private List<SpeedServer> _all = new();
        private async Task<SpeedServer?> PickServer(HttpClient http, CancellationToken ct, System.Net.IPAddress? local = null)
        {
            switch (_engine.SelectedIndex)
            {
                case 1: return InternetSpeed.Cloudflare();
                case 0:
                    {
                        // alpha14.2: ultimo server e i 3-4 più vicini (Italia per primi), sondati con TCP connect; riserva Cloudflare
                        _phase.Text = "Ricerca del server più vicino…";
                        try
                        {
                            if (_all.Count == 0) _all = await InternetSpeed.LoadLibreSpeedServersAsync(http, ct);
                            var cand = InternetSpeed.Candidates(_all, _ctx.Data.SpeedLastServer, 4);
                            NetLog("Server sondati: " + string.Join(", ", cand.Select(c => c.Name)));
                            var ranked = await InternetSpeed.RankAsync(http, cand, ct, new SpeedOptions { Local = local });
                            foreach (var c in ranked) NetLog($"  {c.Name}: {(c.PingMs.HasValue ? SpeedMath.F(c.PingMs.Value, "0.0") + " ms (TCP connect)" : "non raggiungibile")}");
                            var cf = InternetSpeed.Cloudflare(); await InternetSpeed.RankAsync(http, new[] { cf }, ct, new SpeedOptions { Local = local });
                            var best = ranked.FirstOrDefault(s => s.PingMs.HasValue);
                            NetLog($"  riserva {cf.Name}: {(cf.PingMs.HasValue ? SpeedMath.F(cf.PingMs.Value, "0.0") + " ms" : "non raggiungibile")}");
                            if (best != null && (!cf.PingMs.HasValue || best.PingMs <= cf.PingMs + 15)) return best;
                            if (best != null) NetLog("Il server LibreSpeed più vicino è molto più lontano della riserva: si usa Cloudflare.");
                            return cf;
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested) { NetLog("Elenco LibreSpeed non disponibile (" + (ex.InnerException ?? ex).Message + "): si usa la riserva Cloudflare."); return InternetSpeed.Cloudflare(); }
                    }
                case 2: return _servers.SelectedItem as SpeedServer;
                default:
                    {
                        var s = InternetSpeed.CustomLibreSpeed(_custom.Text);
                        if (s != null) { _ctx.Data.LibreSpeedCustom = s.BaseUrl; _ctx.Save(); }
                        return s;
                    }
            }
        }

        private async Task RunInternet()
        {
            _cts?.Cancel();
            var cts = _cts = new CancellationTokenSource();
            _start.IsEnabled = false; _stop.IsEnabled = true; _live.Text = ""; _result.Text = ""; ShowSettings(false); ScrollInternetTop();
            _ctx.Data.SpeedLabel = TechStamp.Clean(_stLabel.Text, 120); _ctx.Save();
            BeginGauge();
            _opNet.Start("Scelta del server", indeterminate: true);
            try
            {
                // alpha14: interfaccia riletta a ogni avvio; se scelta a mano, le connessioni escono da quella scheda
                var nic = _picker.Resolve(out var nicWhy);
                if (nic == null) { _phase.Text = "Il test non può partire: " + nicWhy; _opNet.Finish("nessuna scheda valida", ok: false); _ctx.Notify("⚠ Speed test: " + nicWhy, true); return; }
                _usedNic = nic.Name; NetLog($"Interfaccia: {nic.Name} · {nic.Kind} · {nic.IpText} → {nic.GatewayText} · {nicWhy}");
                var local = _picker.Manual.Length > 0 && nic.Name == _picker.Manual ? System.Net.IPAddress.Parse(nic.IpText) : null;
                using var http = local != null ? InternetSpeed.NewClientBound(local) : InternetSpeed.NewClient();
                var srv = await PickServer(http, cts.Token, local);
                if (srv == null) { _phase.Text = "Nessun server disponibile: caricare l'elenco o indicare un URL valido."; _opNet.Finish("nessun server", ok: false); return; }
                _server.Text = "Server: " + srv.Display + (srv.PingMs.HasValue ? $" · {srv.PingMs:0} ms" : "");
                NetLog($"Avvio: {srv.Engine} · {srv.Display} · {srv.BaseUrl}");
                var ad = _adaptive.IsChecked == true;
                var opt = new SpeedOptions { Seconds = (int)(_secs.Value ?? 12), Streams = (int)(_streams.Value ?? 8), AdaptiveStreams = ad, AdaptiveDuration = ad, MaxStreams = 16, Local = local };
                LiveReset(opt.PingCount);
                opt.OnPingSample = ms => Post(() => LiveAdd(ms));
                var res = await Task.Run(() => InternetSpeed.RunAsync(http, srv, opt, (ph, pct, mbps) => Post(() =>
                {
                    _opNet.Report(pct, ph); _phase.Text = ph + (mbps > 0 ? $": {SpeedMath.F(mbps)} Mbit/s" : "…");
                    GaugeSample(ph, mbps);
                    if (mbps > 0) _live.Text = $"{(ph == "Upload" ? "↑" : "↓")} {SpeedMath.F(mbps)} Mbit/s";
                }), cts.Token));
                _last = res;
                if (srv.Engine == "LibreSpeed" && _engine.SelectedIndex == 0) { _ctx.Data.SpeedLastServer = srv.BaseUrl; _ctx.Save(); }
                NetLog("Latenza: " + res.LatencyMethod);
                NetLog($"Flussi: download {res.DownStreams}, upload {res.UpStreams} · durata {SpeedMath.F(res.DownSeconds)} s / {SpeedMath.F(res.UpSeconds)} s{(res.DownStable && res.UpStable ? " (stabile)" : "")}");
                ShowInternet(res);
                AddHistory(SpeedHistoryEntry.FromInternet(res, _usedNic.Length > 0 ? _usedNic : DefaultAdapter(), TechStamp.Clean(_stLabel.Text, 120), ""));
                NetLog("Risultato: " + res.Summary);
                foreach (var n in res.Notes) NetLog("  nota: " + n);
            }
            catch (OperationCanceledException) { _phase.Text = "Speed test interrotto."; NetLog(_phase.Text); _opNet.Finish("interrotto", true, interrupted: true); }
            catch (Exception ex) { _phase.Text = "Speed test non riuscito: " + (ex.InnerException ?? ex).Message; NetLog(_phase.Text); Diag.Write("Speed test Internet", ex); _opNet.Finish("non riuscito", ok: false); }
            finally { _start.IsEnabled = true; _stop.IsEnabled = false; EndGauge(); }
        }

        internal void ShowInternet(SpeedResult r)
        {
            _last = r;
            _server.Text = "Server: " + r.Server + (r.ServerDetail.Length > 0 ? " · " + r.ServerDetail : "") + (r.ClientInfo.Length > 0 ? "\nClient: " + r.ClientInfo : "");
            _live.Text = $"↓ {SpeedMath.F(r.DownMbps)}   ↑ {SpeedMath.F(r.UpMbps)} Mbit/s";
            _result.Text = $"Latenza {SpeedMath.F(r.PingMedianMs, "0")} ms (minima {SpeedMath.F(r.PingMinMs, "0")}) · jitter {SpeedMath.F(r.JitterMs)} ms · {r.Streams} flussi · {r.Started:dd/MM/yyyy HH:mm}";
            if (!_opNet.Running) _opNet.Start("Speed test");
            _opNet.Finish($"↓ {SpeedMath.F(r.DownMbps)} ↑ {SpeedMath.F(r.UpMbps)} Mbit/s"); _phase.Text = "Completato.";
            FinalGauge(r);
            // a fine test i grafici restano FISSI sui campioni finali (min/medio/max) finché non parte un nuovo test
            _anim?.Stop(); if (r.PingSamples.Count > 0 || _live0.Count == 0) _live0 = r.PingSamples.ToList(); _liveCap = 0; _grow = 1;
            _pingChart?.Refresh(); _jitterChart?.Refresh();
        }

        internal SimpleReport? InternetReportForTest() => InternetReport();
        private SimpleReport? InternetReport()
        {
            if (_last == null) return null;
            var r = _last;
            var rep = new SimpleReport { Title = "Speed test Internet", Subtitle = r.Engine + " · " + r.Started.ToString("dd/MM/yyyy HH:mm"), Created = r.Started, Rows = r.Rows(),
                Details = r.Notes.ToList(), Notes = "Misura indicativa eseguita da " + Brand.Name + " senza software di terzi. " + (r.Engine == "Cloudflare" ? "Endpoint pubblici di speed.cloudflare.com." : "Server LibreSpeed indicato sopra.") };
            // alpha13: tessere, tachimetro finale (alta risoluzione) e grafico a colonne del ping anche negli export
            rep.Tiles = SpeedTiles(r);
            try { rep.Images.Add(("Tachimetro: risultato finale", ClusterGauge.Render(FinalState(r), 600, 375, 3, false, ChartExport.Light), 8.6)); } catch (Exception ex) { Diag.Write("Export tachimetro", ex); }
            if (r.PingSamples.Count > 0)
            {
                try { rep.Images.Add(($"Ping per campione ({r.PingSamples.Count} richieste)", PingChart.Render(r.PingSamples, 620, 300, 3, ChartExport.Light), 8.4)); } catch (Exception ex) { Diag.Write("Export grafico ping", ex); }
                try { rep.Images.Add(("Jitter per campione |ping i − ping i−1| e RFC 3550", PingChart.RenderJitter(r.PingSamples, 620, 300, 3, ChartExport.Light), 8.4)); } catch (Exception ex) { Diag.Write("Export grafico jitter", ex); }
                var dif = PingChart.Diffs(r.PingSamples);
                rep.Columns = new List<string> { "Campione", "Ping ms", "Valutazione", "Jitter |Δ| ms", "Valutazione jitter" };
                rep.Table = r.PingSamples.Select((v, i) => new List<string> { (i + 1).ToString(), v < 0 ? "persa" : SpeedMath.F(v, "0.0"), v < 0 ? "persa" : PingChart.Level(v, false),
                    double.IsNaN(dif[i]) ? "—" : SpeedMath.F(dif[i], "0.0"), double.IsNaN(dif[i]) ? "—" : PingChart.Level(dif[i], true) }).ToList();
            }
            return rep;
        }
        internal static List<(string, string, string, string)> SpeedTiles(SpeedResult r) => new()
        {
            ("PING", SpeedMath.F(r.PingMedianMs, "0.0"), "ms · min " + SpeedMath.F(r.PingMinMs, "0.0"), PingChart.Hex(PingChart.PingColor(r.PingMedianMs))),
            ("DOWNLOAD", SpeedMath.F(r.DownMbps), "Mbit/s", "#4D7C0F"),
            ("UPLOAD", SpeedMath.F(r.UpMbps), "Mbit/s", "#7C3AED"),
            ("JITTER", SpeedMath.F(r.JitterMs, r.JitterMs < 10 ? "0.00" : "0.0"), "ms · " + PingChart.Level(r.JitterMs, true), PingChart.Hex(PingChart.JitterColor(r.JitterMs))),
        };

        // alpha14: DUE grafici accanto al tachimetro (a lato in finestra larga, sotto in finestra stretta): ping per campione SOPRA,
        // jitter per campione SOTTO; si riempiono in tempo reale durante il test, con crescita animata dell'ultima colonna.
        private ResponsiveChart _pingChart = null!, _jitterChart = null!;
        private NicPicker _picker = null!; private string _usedNic = "";
        internal NicPicker Picker => _picker;
        private Grid _gaugeRow = null!, _chartsCol = null!;
        private List<double> _live0 = new List<double>();
        private int _liveCap; private float _grow = 1;
        private DispatcherTimer? _anim; private DateTime _animStart;
        internal const double GaugeSideBySideWidth = 980;
        internal IReadOnlyList<double> LiveSamples => _live0;
        internal void LiveReset(int capacity) { _live0 = new List<double>(); _liveCap = capacity; _grow = 1; _anim?.Stop(); _pingChart?.Refresh(); _jitterChart?.Refresh(); }
        internal void LiveAdd(double ms)
        {
            _live0.Add(ms); _grow = 0; _animStart = DateTime.UtcNow;
            _anim ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => AnimTick());
            _anim.Start(); AnimTick();
        }
        private void AnimTick()
        {
            var t = (float)Math.Clamp((DateTime.UtcNow - _animStart).TotalMilliseconds / 220.0, 0, 1);
            _grow = 1 - (1 - t) * (1 - t) * (1 - t); // ease-out
            _pingChart.Refresh(); _jitterChart.Refresh();
            if (t >= 1) _anim?.Stop();
        }
        private Control GaugeRow()
        {
            _pingChart = new ResponsiveChart { Name = "st-grafico-ping", HeightRatio = 0.4, ViewportCap = 0.22, MinChartHeight = 150, MaxChartHeight = 250, MaxChartWidth = 760, Margin = new Thickness(0, 4, 0, 4) };
            _jitterChart = new ResponsiveChart { Name = "st-grafico-jitter", HeightRatio = 0.4, ViewportCap = 0.22, MinChartHeight = 150, MaxChartHeight = 250, MaxChartWidth = 760, Margin = new Thickness(0, 4, 0, 6) };
            _pingChart.SetRenderer((w, h, sc) => PingChart.Render(_live0, w, h, sc, false, "Ping per campione", _liveCap, _grow));
            _jitterChart.SetRenderer((w, h, sc) => PingChart.RenderJitter(_live0, w, h, sc, false, "Jitter per campione |Δ ping|", _liveCap, _grow));
            _chartsCol = new Grid { Name = "st-grafici-ping-jitter", RowDefinitions = new RowDefinitions("Auto,Auto") };
            _chartsCol.Children.Add(_pingChart); _chartsCol.Children.Add(_jitterChart); Grid.SetRow(_pingChart, 0); Grid.SetRow(_jitterChart, 1);
            _gaugeRow = new Grid { Name = "st-tachimetro-e-ping" };
            _gaugeRow.Children.Add(_gauge); _gaugeRow.Children.Add(_chartsCol);
            _gaugeRow.SizeChanged += (o, e) => LayoutGaugeRow(e.NewSize.Width);
            LayoutGaugeRow(0);
            return _gaugeRow;
        }
        internal bool PingBesideGauge { get; private set; }
        private void LayoutGaugeRow(double w)
        {
            bool side = w >= GaugeSideBySideWidth;
            if (side == PingBesideGauge && _gaugeRow.ColumnDefinitions.Count + _gaugeRow.RowDefinitions.Count > 0) return;
            PingBesideGauge = side;
            _gaugeRow.ColumnDefinitions.Clear(); _gaugeRow.RowDefinitions.Clear();
            if (side) { _gaugeRow.ColumnDefinitions = new ColumnDefinitions("6*,5*"); Grid.SetColumn(_gauge, 0); Grid.SetRow(_gauge, 0); Grid.SetColumn(_chartsCol, 1); Grid.SetRow(_chartsCol, 0); _chartsCol.Margin = new Thickness(12, 0, 0, 0); }
            else { _gaugeRow.RowDefinitions = new RowDefinitions("Auto,Auto"); Grid.SetColumn(_gauge, 0); Grid.SetRow(_gauge, 0); Grid.SetColumn(_chartsCol, 0); Grid.SetRow(_chartsCol, 1); _chartsCol.Margin = new Thickness(0); }
        }
        internal ResponsiveChart JitterChartControl => _jitterChart;
        internal ResponsiveChart PingChartControl => _pingChart;

        // ======================= LAN
        private Control LanView()
        {
            _sPort = Num("lan-porta-server", 1024, 65535, _ctx.Data.LanSpeedPort is >= 1024 and <= 65535 ? _ctx.Data.LanSpeedPort : LanProto.DefaultPort, 120);
            _sIdle = Num("lan-timeout", 1, 60, 10);
            _sStart = Ui.Btn("▶ Avvia server temporaneo", StartServer, true); _sStart.Name = "lan-avvia-server"; ToolTip.SetTip(_sStart, "Avvia un server temporaneo su questo PC per misurare la velocità reale in LAN da un altro PC.");
            _sStop = Ui.Btn("■ Ferma server", () => _srv?.Stop()); _sStop.Name = "lan-ferma-server"; _sStop.IsEnabled = false; ToolTip.SetTip(_sStop, "Ferma il server LAN temporaneo.");
            _token = new TextBlock { Text = "", Margin = new Thickness(4, 0, 18, 0), FontSize = Ui.Fs(30), FontWeight = FontWeight.Bold, FontFamily = Ui.Mono, Foreground = Ui.Lime, Name = "lan-token" };
            _srvState = Ui.Label("Server fermo. Nessun servizio installato: ascolta solo mentre è avviato.", true);
            _fwOpen = Ui.Btn("Apri la porta nel firewall (temporanea, UAC)…", () => _ = OpenFirewall()); _fwOpen.Name = "lan-firewall-apri";
            _fwClose = Ui.Btn("Rimuovi la regola", () => _ = CloseFirewall()); _fwClose.Name = "lan-firewall-chiudi"; _fwClose.IsEnabled = false;
            _fwState = Ui.Label("Firewall: nessuna regola aperta dall'app. Se il client non si collega, aprire la porta qui (solo profili privato/dominio, solo questo programma).", true);
            var resText = Ui.Label("È rimasta una regola temporanea del firewall da una sessione precedente (programma chiuso in modo anomalo).", false);
            var resBtn = Ui.Btn("Rimuovi ora (UAC)", () => _ = CloseFirewall(), true);
            _residual = new Border { Background = new SolidColorBrush(Color.Parse("#3B2A05")), BorderBrush = Ui.Warn, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 0, 8),
                Child = Ui.Row(new TextBlock { Text = "⚠ ", Foreground = Ui.Warn, VerticalAlignment = VerticalAlignment.Center }, resText, resBtn), IsVisible = File.Exists(FirewallMarker) };

            _cHost = Ui.Input(_ctx.Data.LanSpeedServer, 180, "IP dell'host server"); _cHost.Name = "lan-host";
            _cPort = Num("lan-porta", 1024, 65535, _ctx.Data.LanSpeedPort is >= 1024 and <= 65535 ? _ctx.Data.LanSpeedPort : LanProto.DefaultPort, 120);
            _cToken = Ui.Input("", 140, "token"); _cToken.Name = "lan-token-client";
            _cProto = Ui.Combo(90, new object[] { "TCP", "UDP" }, 0); _cProto.Name = "lan-protocollo";
            _cDir = Ui.Combo(220, new object[] { "da questo host al server", "dal server a questo host" }, 0); _cDir.Name = "lan-direzione";
            _cSecs = Num("lan-durata", 1, 60, 10); _cStreams = Num("lan-flussi", 1, 8, 4); _cRate = Num("lan-banda", 1, 5000, 100, 120); _cSize = Num("lan-pacchetto", 64, 1472, 1200, 120);
            void ProtoUi() { var udp = _cProto.SelectedIndex == 1; _cStreams.IsEnabled = !udp; _cRate.IsEnabled = udp; _cSize.IsEnabled = udp; }
            _cProto.SelectionChanged += (o, e) => ProtoUi(); ProtoUi();
            _cStart = Ui.Btn("▶ Avvia prova", () => _ = RunClient(), true); _cStart.Name = "lan-avvia"; ToolTip.SetTip(_cStart, "Avvia la prova di velocità LAN verso il server temporaneo indicato.");
            _opLan = new OperationBar(_ctx, "speedtest-lan", "prova LAN") { Result = LanReport }; _opLan.Cancel = () => _lanCts?.Cancel();
            _opSrv = new OperationBar(_ctx, "speedtest-lan-server", "server temporaneo") { Result = () => (_lanLog.Text ?? "").Trim().Length == 0 ? null : new SimpleReport { Title = "Speed test LAN - registro del server", Subtitle = _srvStarted.ToString("dd/MM/yyyy HH:mm"), Created = _srvStarted,
                Rows = new List<(string, string)> { ("Porta", ((int)(_sPort.Value ?? LanProto.DefaultPort)).ToString()), ("Firewall", _fwState.Text ?? "") }, Details = (_lanLog.Text ?? "").Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList(), Notes = "Il token non viene salvato." } };
            _lanResult = new TextBlock { Text = "", FontSize = Ui.Fs(15), FontFamily = Ui.Mono, Foreground = Ui.Lime, TextWrapping = TextWrapping.Wrap, Name = "lan-risultato" };
            _lanLog = Ui.Output(); _lanLog.Height = 170; _lanLog.IsTabStop = false;
            var ips = string.Join("  ", NetInfo.LocalAddresses().Select(a => a.address.ToString()).Distinct());
            return new StackPanel
            {
                Margin = new Thickness(0, 8, 0, 0),
                Children =
                {
                    Ui.Label("Serve iSINAPSi | networKING su entrambi gli host: su uno si avvia il server temporaneo (mostra un token), sull'altro si avvia la prova inserendo IP e token. Protocollo proprio NKLAN1 (non compatibile con iperf3).", true),
                    _residual,
                    Ui.Card(new StackPanel { Children = {
                        Ui.Label("SERVER TEMPORANEO (questo host riceve la prova)", true),
                        Ui.Row(Ui.Label("Porta TCP/UDP"), _sPort, Ui.Label("Si ferma dopo min senza prove"), _sIdle, _sStart, _sStop),
                        Ui.Row(Ui.Label("Token"), _token, (_myIps = Ui.Label(ips.Length > 0 ? "IP di questo host: " + ips : "", true))),
                        _srvState, _opSrv,
                        Ui.Row(_fwOpen, _fwClose), _fwState,
                    } }),
                    Ui.Card(new StackPanel { Children = {
                        Ui.Label("CLIENT (questo host avvia la prova verso il server)", true),
                        Ui.Row(Ui.Label("Server"), _cHost, Ui.Label("Porta"), _cPort, Ui.Label("Token"), _cToken),
                        Ui.Row(Ui.Label("Protocollo"), _cProto, Ui.Label("Direzione"), _cDir, Ui.Label("Durata s"), _cSecs),
                        Ui.Row(Ui.Label("Flussi TCP"), _cStreams, Ui.Label("Banda UDP Mbit/s"), _cRate, Ui.Label("Pacchetto UDP byte"), _cSize),
                        Ui.Row(_cStart), _opLan,
                        _lanResult,
                    } }),
                    Ui.Label("TCP: throughput medio e per secondo. UDP: pacchetti numerati a banda costante → perdita, fuori ordine e jitter RFC 3550. Per misurare la perdita usare una banda UDP vicina a quella attesa del collegamento.", true),
                    _lanLog,
                }
            };
        }

        private void LanLog(string s) => Post(() => { var t = (_lanLog.Text ?? "") + (s.StartsWith("[") ? s : $"[{DateTime.Now:HH:mm:ss}] {s}") + "\n"; if (t.Length > 100_000) t = t.Substring(t.Length - 80_000); _lanLog.Text = t; _lanLog.CaretIndex = t.Length; });

        private void StartServer()
        {
            if (_srv != null && _srv.Running) return;
            var port = (int)(_sPort.Value ?? LanProto.DefaultPort);
            var s = new LanSpeedServer { IdleTimeout = TimeSpan.FromMinutes((double)(_sIdle.Value ?? 10)) };
            s.Log += LanLog;
            s.Stopped += () => Post(() => { _opSrv.Finish("server fermo"); _token.Text = ""; _srvState.Text = "Server fermo."; _sStart.IsEnabled = true; _sStop.IsEnabled = false; _ = AfterServerStop(); });
            try { s.Start(port); }
            catch (Exception ex) { LanLog("Impossibile avviare il server sulla porta " + port + ": " + ex.Message); s.Dispose(); return; }
            _srv = s;
            _ctx.Data.LanSpeedPort = port; _ctx.Save();
            _token.Text = s.Token.Substring(0, 4) + " " + s.Token.Substring(4);
            _srvState.Text = $"In ascolto sulla porta {s.Port} (TCP e UDP) finché non si ferma o per {s.IdleTimeout.TotalMinutes:0} minuti senza prove. Dopo 5 token errati si ferma da solo.";
            _sStart.IsEnabled = false; _sStop.IsEnabled = true;
            _srvStarted = DateTime.Now; _opSrv.Start($"server in ascolto sulla porta {s.Port} (fino a Ferma o inattività)", indeterminate: true);
            _ctx.Status($"Server speed test LAN attivo sulla porta {s.Port} · token {s.Token}");
        }

        /// <summary>Fine prova/arresto del server: la regola aperta dall'app si rimuove (UAC).</summary>
        private async Task AfterServerStop()
        {
            if (_fwOpenedByUs) { LanLog("Server fermo: rimozione della regola temporanea del firewall."); await CloseFirewall(); }
        }

        private async Task OpenFirewall()
        {
            var port = (int)(_sPort.Value ?? LanProto.DefaultPort);
            var msg = $"Aprire temporaneamente la porta {port} TCP e UDP in ingresso nel firewall di Windows?\n\n" +
                      $"Regola «{NetCommands.FirewallRuleName}»: solo questo programma, solo profili di rete privato e dominio (mai pubblico).\n" +
                      "Viene rimossa quando il server si ferma, alla chiusura del programma o con «Rimuovi la regola». Windows chiederà l'autorizzazione di amministratore.";
            if (await Dialogs.Show(_ctx.MainWindow, msg, Brand.Name, yesNo: true) != DlgResult.Yes) return;
            SafeIo.WriteAllText(FirewallMarker, $"{DateTime.Now:O} porta {port}\n");
            var (ok, o) = await _ctx.Os.Maintenance.FirewallOpenAsync(port);
            LanLog(o.Trim());
            if (ok) { _fwOpenedByUs = true; _fwClose.IsEnabled = true; _fwState.Text = $"Firewall: porta {port} aperta temporaneamente (TCP e UDP, privato/dominio, solo questo programma)."; _fwState.Foreground = Ui.Warn; }
            else { try { File.Delete(FirewallMarker); } catch { } _fwState.Text = "Firewall: regola non aggiunta."; }
        }

        private async Task CloseFirewall()
        {
            var (ok, o) = await _ctx.Os.Maintenance.FirewallCloseAsync();
            LanLog(o.Trim());
            if (ok)
            {
                _fwOpenedByUs = false; try { File.Delete(FirewallMarker); } catch { }
                Post(() => { _residual.IsVisible = false; _fwClose.IsEnabled = false; _fwState.Text = "Firewall: regola temporanea rimossa."; _fwState.Foreground = Ui.TextDim; });
            }
            else Post(() => { _fwState.Text = "Firewall: rimozione non riuscita (UAC annullato?). Riprovare con «Rimuovi la regola»."; _fwState.Foreground = Ui.Warn; _fwClose.IsEnabled = true; });
        }

        private async Task RunClient()
        {
            var host = (_cHost.Text ?? "").Trim();
            if (host.Length == 0 || (_cToken.Text ?? "").Trim().Length == 0) { _lanResult.Text = "Indicare l'IP del server e il token che mostra."; return; }
            var req = new LanRequest { Udp = _cProto.SelectedIndex == 1, Reverse = _cDir.SelectedIndex == 1, Seconds = (int)(_cSecs.Value ?? 10), Streams = (int)(_cStreams.Value ?? 4), BitrateMbps = (int)(_cRate.Value ?? 100), PacketSize = (int)(_cSize.Value ?? 1200) };
            var port = (int)(_cPort.Value ?? LanProto.DefaultPort);
            _ctx.Data.LanSpeedServer = host; _ctx.Data.LanSpeedPort = port; _ctx.Save();
            _cStart.IsEnabled = false; _lanResult.Text = "Prova in corso: " + req.Describe() + "…";
            _opLan.Start("Connessione e prova " + req.Describe());
            var t0 = DateTime.UtcNow;
            // percentuale reale sul tempo di misura dichiarato (la prova dura req.Seconds); si ferma al 99% fino al risultato
            var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            tick.Tick += (o, e) => { if (_opLan.Running) _opLan.Report(Math.Min(99, (DateTime.UtcNow - t0).TotalSeconds * 100.0 / Math.Max(1, req.Seconds + 1))); };
            tick.Start();
            try
            {
                var token = _cToken.Text ?? ""; _lanCts?.Cancel(); var lcts = _lanCts = new CancellationTokenSource(); // token letto sul thread dell'interfaccia
                var r = await Task.Run(() => LanSpeedClient.RunAsync(host, port, token, req, LanLog, lcts.Token));
                tick.Stop();
                ShowLan(r);
                _opLan.Finish(SpeedMath.F(r.Mbps) + " Mbit/s");
                AddHistory(SpeedHistoryEntry.FromLan(r, DefaultAdapter(), TechStamp.Clean(_ctx.Data.SpeedLabel, 120), ""));
            }
            catch (OperationCanceledException) when (_lanCts?.IsCancellationRequested == true) { _lanResult.Text = "Prova interrotta."; LanLog(_lanResult.Text); _opLan.Finish("interrotta", true, interrupted: true); }
            catch (Exception ex)
            {
                var m = (ex.InnerException ?? ex).Message;
                _lanResult.Text = "Prova non riuscita: " + m + (ex is System.Net.Sockets.SocketException || m.Contains("refused") || m.Contains("rifiutata") || ex is OperationCanceledException ? "\nVerificare IP, porta, che il server sia avviato e, se serve, aprire la porta nel firewall del server." : "");
                LanLog(_lanResult.Text);
                _opLan.Finish("prova non riuscita", ok: false);
            }
            finally { tick.Stop(); _cStart.IsEnabled = true; _lanCts = null; }
        }

        internal void ShowLan(LanResult r)
        {
            _lastLan = r;
            if (!_opLan.Running && _opLan.PercentText.Length == 0) { _opLan.Start("prova"); _opLan.Finish(SpeedMath.F(r.Mbps) + " Mbit/s"); }
            _lanResult.Text = r.Summary + "\n" + r.Request.Describe() + " · " + r.Server +
                (r.PerSecond.Count > 0 ? "\nper secondo: " + string.Join("  ", r.PerSecond.Select(x => SpeedMath.F(x, "0"))) + " Mbit/s" : "");
        }

        private TextBlock? _myIps;
        internal void ShowServerSample(string token, string state, string ips) { _opSrv.Start("server in ascolto sulla porta 5299 (fino a Ferma o inattività)", true); _token.Text = token; if (_myIps != null) _myIps.Text = "IP di questo host: " + ips; _srvState.Text = state; _sStart.IsEnabled = false; _sStop.IsEnabled = true; }
        internal void ShowFirewallSample(int port) { _fwClose.IsEnabled = true; _fwState.Text = $"Firewall: porta {port} aperta temporaneamente (TCP e UDP, privato/dominio, solo questo programma)."; _fwState.Foreground = Ui.Warn; }
        internal void LanLogSample(string s) => LanLog(s);
        internal void NetLogSample(string s) => NetLog(s);

        private SimpleReport? LanReport()
        {
            if (_lastLan == null) return null;
            var r = _lastLan;
            var rows = new List<(string, string)> { ("Server", r.Server), ("Prova", r.Request.Describe()), ("Data e ora", r.Started.ToString("dd/MM/yyyy HH:mm:ss")), ("Throughput", SpeedMath.F(r.Mbps) + " Mbit/s"), ("Durata misurata", SpeedMath.F(r.Seconds, "0.0") + " s") };
            if (r.Request.Udp) rows.AddRange(new[] { ("Pacchetti inviati / ricevuti", $"{r.Sent} / {r.Received}"), ("Persi", $"{r.Lost} ({SpeedMath.F(r.LostPercent, "0.00")}%)"), ("Fuori ordine / duplicati", $"{r.OutOfOrder} / {r.Duplicates}"), ("Jitter (RFC 3550)", SpeedMath.F(r.JitterMs, "0.000") + " ms") });
            var rep = new SimpleReport { Title = "Speed test LAN", Subtitle = r.Server + " · " + r.Started.ToString("dd/MM/yyyy HH:mm"), Created = r.Started, Rows = rows,
                Details = r.PerSecond.Select((x, i) => $"secondo {i + 1,2}: {SpeedMath.F(x)} Mbit/s").ToList(), Notes = "Protocollo NKLAN1 di " + Brand.Name + " fra due istanze del programma (non iperf3)." };
            return rep;
        }

        /// <summary>Chiusura del programma: si ferma il server e si rimuove la regola temporanea aperta dall'app.</summary>
        public async Task OnClosingAsync()
        {
            _cts?.Cancel(); _lanCts?.Cancel();
            var opened = _fwOpenedByUs;
            _fwOpenedByUs = false;   // evita la doppia rimozione dall'evento Stopped
            if (_srv != null && _srv.Running) _srv.Stop("chiusura del programma");
            if (opened) await CloseFirewall();
        }
    }
}
