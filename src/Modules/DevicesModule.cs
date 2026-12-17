// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Net.Cctv;

namespace ISinapsiNetworking.Modules
{
    /// <summary>Riga della tabella centrale (proprietà per i binding del DataGrid).</summary>
    internal sealed class DeviceRow
    {
        public HostResult H { get; }
        public DeviceRow(HostResult h) { H = h; }
        public string Stato => H.PingOk ? "● attivo" : H.Mac.Length > 0 ? "◐ solo ARP" : H.Multicast ? "◐ mDNS/UPnP" : H.TcpAlive && H.Open.Count == 0 ? "◐ TCP" : "○ porte";
        public string Ip => H.IpText;
        public uint IpKey => H.Ip;
        public string Nome => H.DisplayName;
        public string Mac => H.Mac;
        public string Produttore => H.Vendor;
        public string Tipo => H.DeviceType;
        public string Sistema => H.OsGuess;
        public long RttKey => H.Rtt < 0 ? long.MaxValue : H.Rtt;
        public string Rtt => H.RttText;
        public string Ttl => H.Ttl > 0 ? H.Ttl.ToString() : "";
        public string Porte => H.Partial ? "…" : H.PortsText;
        public string Nuovo => (H.Conflict.Length > 0 ? "⚠ CONFLITTO " : "") + (H.IsNew ? "NUOVO" + (H.SeenAt.HasValue ? " " + H.SeenAt.Value.ToString("HH:mm:ss") : "") : "");
    }

    /// <summary>
    /// Modulo 1 - Rilevamento e inventario: scansione Rapida/Approfondita con preset salvabili, stima del tempo e ritmo regolabile,
    /// tabella centrale dei dispositivi, menu del tasto destro con le azioni registrate dai moduli, storico per segnalare i nuovi
    /// dispositivi, esportazione CSV/HTML/PDF. Ispirato all'impostazione "tabella + azioni"
    /// tipica degli scanner di rete, con grafica, testi e icone propri.
    /// </summary>
    internal sealed partial class DevicesModule : INkModule, IClosingModule
    {
        public string Id => "dispositivi";
        public string Title => "Dispositivi (scansione)";
        public int Order => 1;
        private NkContext _ctx = null!;
        private readonly ObservableCollection<DeviceRow> _rows = new ObservableCollection<DeviceRow>();
        private readonly List<HostResult> _all = new List<HostResult>();
        /// <summary>Dispositivi dell'ultima scansione.</summary>
        internal IReadOnlyList<HostResult> AllHosts => _all;
        /// <summary>Host della scansione in corso per IP: la seconda segnalazione (dati completi) sostituisce l'istantanea del rilevamento.</summary>
        private readonly Dictionary<uint, HostResult> _byIp = new Dictionary<uint, HostResult>();

        /// <summary>Raccoglie le segnalazioni dello scanner senza toccare l'interfaccia: un timer le applica a blocchi.</summary>
        private sealed class QueueSink<T> : IProgress<T> { public readonly System.Collections.Concurrent.ConcurrentQueue<T> Items = new(); public void Report(T v) => Items.Enqueue(v); }
        /// <summary>Tiene solo l'ultimo avanzamento: l'interfaccia lo legge al suo ritmo.</summary>
        private sealed class LatestSink<T> : IProgress<T> where T : class { private T? _v; public void Report(T v) => Volatile.Write(ref _v, v); public T? Take() => Interlocked.Exchange(ref _v, null); }
        private DataGrid _grid = null!;
        private TextBox _range = null!, _filter = null!, _detail = null!;
        private Avalonia.Controls.Primitives.ToggleButton _flash = null!, _quick = null!, _deep = null!;
        private Button _presetBtn = null!, _optBtn = null!;
        private NumericUpDown _pace = null!;
        /// <summary>16.11 · preset di ritmo Prudente/Normale/Aggressivo (idea 0); parte da Normale.</summary>
        internal ComboBox PaceMode = null!;
        private TextBlock _profileInfo = null!, _estimate = null!;
        private CheckBox _onlyNew = null!;
        private OperationBar _op = null!;
        private Button _start = null!, _stop = null!;
        private TextBlock _summary = null!;
        internal Border IsolationHint = null!;
        private CancellationTokenSource? _cts;
        private DateTime _scanStart;
        /// <summary>Profilo in uso (copia di lavoro: le modifiche da "Opzioni" non toccano i predefiniti).</summary>
        private ScanProfile _cur = ScanProfile.Quick();
        private bool _curModified;
        /// <summary>Community SNMP solo in memoria per la sessione (salvata, se richiesto, nell'archivio credenziali).</summary>
        private string _snmpCommunity = "";
        private ScanReport? _lastReport;

        public void Initialize(NkContext ctx)
        {
            _ctx = ctx;
            var l = ctx.Os.Launcher;
            bool Has(HostResult h, params int[] p) => h.Open.Any(o => p.Contains(o.port));
            ctx.DeviceActions.Add(new DeviceAction { Group = "Accesso", Text = "Apri HTTP", When = h => Has(h, 80, 8080, 8000, 81, 8081), Run = h => l.OpenUrl("http://" + h.IpText + (Has(h, 80) ? "" : ":" + h.Open.First(o => new[] { 8080, 8000, 81, 8081 }.Contains(o.port)).port) + "/") });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Accesso", Text = "Apri HTTPS", When = h => Has(h, 443, 8443, 10443, 4433, 9443), Run = h => l.OpenUrl("https://" + h.IpText + (Has(h, 443) ? "" : ":" + h.Open.First(o => new[] { 8443, 10443, 4433, 9443 }.Contains(o.port)).port) + "/") });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Accesso", Text = "Apri nel browser (http://)", When = h => !Has(h, 80, 8080, 8000, 81, 8081, 443, 8443, 10443, 4433, 9443), Run = h => l.OpenUrl("http://" + h.IpText + "/") });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Copia", Text = "Copia IP", Run = h => _ = CopyMenus.Copy(ctx.MainWindow, h.IpText) });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Copia", Text = "Copia MAC", When = h => h.Mac.Length > 0, Run = h => _ = CopyMenus.Copy(ctx.MainWindow, h.Mac) });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Copia", Text = "Copia nome host", When = h => h.Name.Length > 0, Run = h => _ = CopyMenus.Copy(ctx.MainWindow, h.Name) });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Copia", Text = "Copia produttore", When = h => h.Vendor.Length > 0, Run = h => _ = CopyMenus.Copy(ctx.MainWindow, h.Vendor) });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Copia", Text = "Copia riga (testo)", Run = h => _ = CopyMenus.Copy(ctx.MainWindow, $"{h.IpText}\t{h.Name}\t{h.Mac}\t{h.Vendor}\t{h.DeviceType}\t{h.PortsText}") });
            ctx.DeviceActions.Add(new DeviceAction { Group = "Strumenti", Text = "Riscansiona questo host (approfondita)", Run = h => { _range.Text = h.IpText; SelectProfile(ScanProfile.DeepScan()); _ = StartScan(); } });
        }

        public Control CreateView()
        {
            var subs = NetInfo.LocalSubnets() ?? new List<(string nic, Ipv4Subnet subnet)>();
            var local = subs.FirstOrDefault();
            var lastRange = _ctx.Data.LastScanRange ?? "";
            var def = lastRange.Length > 0 ? lastRange : local.subnet != null ? local.subnet.ToString() : "192.168.1.0/24";
            _range = Ui.Input(def, 230, "192.168.1.0/24 o 10.0.0.1-50");
            // 16.17: stesso selettore reti della TVCC (elenco aggiornato in tempo reale, rete connessa in lime con «connessa»)
            Networks = new CctvNetworkPicker(_range);
            if (lastRange.Length > 0 && Networks.Nets.All(n => !string.Equals(n.Cidr, lastRange, StringComparison.OrdinalIgnoreCase))) { _range.Text = lastRange; if (lastRange.Contains('/')) Networks.MarkSeen(lastRange); } // ultimo intervallo di rete non più presente: sostituito al primo aggiornamento
            else Networks.ProposeInitial(lastRange);
            Live = new NetLiveRefresh(() => Networks.RefreshLive());
            _flash = new Avalonia.Controls.Primitives.ToggleButton { Content = "✦ Lampo", Margin = new Thickness(0, 0, 4, 6), MinWidth = 86 }; ToolTip.SetTip(_flash, "Scansione lampo: solo scoperta rapida ARP/ping senza controllo approfondito delle porte.");
            ToolTip.SetTip(_flash, "Solo rilevamento, in pochi secondi: ping, tabella ARP del sistema (anche chi blocca il ping), controllo TCP fuori subnet, produttore dal MAC e nome DNS. Niente porte né NetBIOS.");
            _flash.Click += (o, e) => SelectProfile(ScanProfile.Lampo());
            _quick = new Avalonia.Controls.Primitives.ToggleButton { Content = "⚡ Rapida", Margin = new Thickness(0, 0, 4, 6), MinWidth = 96 }; ToolTip.SetTip(_quick, "Scansione rapida: scopre tutti i dispositivi e controlla le porte principali (SSH, web, RDP, RTSP…).");
            _deep = new Avalonia.Controls.Primitives.ToggleButton { Content = "🔍 Approfondita", Margin = new Thickness(0, 0, 8, 6), MinWidth = 126 }; ToolTip.SetTip(_deep, "Scansione approfondita: controlla molte più porte, servizi e banner (più lenta ma completa).");
            ToolTip.SetTip(_quick, "Ping/ARP, nome DNS e NetBIOS, produttore (OUI), porte principali (" + ScanProfile.QuickPorts + "), timeout brevi, alto parallelismo.");
            ToolTip.SetTip(_deep, "In più: ~1000 porte comuni, banner, titolo HTTP e certificato TLS, SNMP (se c'è una community), mDNS, SSDP/UPnP, NetBIOS, tipo e sistema migliorati, ritentativi.");
            _quick.Click += (o, e) => SelectProfile(ScanProfile.Quick());
            _deep.Click += (o, e) => SelectProfile(ScanProfile.DeepScan());
            _presetBtn = Ui.Btn("Preset ▾"); ToolTip.SetTip(_presetBtn, "Sceglie o salva profili di scansione personalizzati."); _presetBtn.Click += (o, e) => { var m = BuildPresetMenu(); _presetBtn.ContextMenu = m; m.Open(_presetBtn); };
            _optBtn = Ui.Btn("Opzioni…", () => _ = EditOptions()); ToolTip.SetTip(_optBtn, "Modifica porte, timeout, SNMP e parametri avanzati del profilo di scansione.");
            _pace = new NumericUpDown { Minimum = 10, Maximum = 20000, Increment = 50, Value = _cur.RatePerSecond, Width = 130, FormatString = "0", Margin = new Thickness(0, 0, 4, 6), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(_pace, "Ritmo massimo: nuovi pacchetti/connessioni al secondo su tutta la scansione. Abbassarlo su reti di clienti delicate (VPN, radio, firewall con IPS).");
            _pace.ValueChanged += (o, e) => { var v = (int)(_pace.Value ?? _cur.RatePerSecond); if (v != _cur.RatePerSecond) { _cur.RatePerSecond = v; _curModified = true; UpdateProfileInfo(); } };
            PaceMode = Ui.Combo(130, ScanPace.Names, ScanPace.Normale); PaceMode.Name = "scan-ritmo-preset";
            ToolTip.SetTip(PaceMode, "Prudente: ritmo massimo 100/s, poche porte in parallelo e timeout lunghi (reti delicate, router con anti-raffica). Normale: valori del profilo. Aggressivo: ritmo e parallelismo doppi. In ogni caso il gateway viene sondato più piano e, in Approfondita, le porte senza risposta vengono ritentate a fine host con timeout lungo.");
            _profileInfo = Ui.Label("", true); _estimate = Ui.Label("", true); _estimate.Margin = new Thickness(0, 0, 0, 6); _estimate.FontWeight = FontWeight.SemiBold; _profileInfo.FontSize = Ui.Fs(12); _estimate.FontSize = Ui.Fs(12); _profileInfo.TextWrapping = TextWrapping.NoWrap; _profileInfo.TextTrimming = TextTrimming.CharacterEllipsis;
            _start = Ui.Btn("▶ Scansiona", () => _ = StartScan(), true); ToolTip.SetTip(_start, "Avvia la scansione della rete o dell'intervallo indicato.");
            _stop = Ui.Btn("■ Ferma", () => _cts?.Cancel()); _stop.IsEnabled = false; ToolTip.SetTip(_stop, "Interrompe la scansione in corso mantenendo i dispositivi già trovati.");
            _op = new OperationBar(_ctx, "scansione", "scansione") { CustomExport = Export }; _op.Cancel = () => { try { _cts?.Cancel(); } catch (ObjectDisposedException) { } }; _op.ShowStopButton = false;
            _summary = Ui.Label("", true);
            _range.TextChanged += (o, e) => UpdateEstimate();
            // alpha2 su Windows: con un dati.json della 0.1.0-alpha ScanPresets era null (DataContractJsonSerializer non esegue gli
            // inizializzatori) e FirstOrDefault lanciava "Value cannot be null. (Parameter 'source')". Ora JsonStore ripristina i
            // predefiniti; qui si resta comunque difensivi.
            var startPreset = _ctx.Data.LastScanPreset ?? "";
            SelectProfile(startPreset == "Approfondita" ? ScanProfile.DeepScan() : startPreset == "Lampo" ? ScanProfile.Lampo() : (_ctx.Data.ScanPresets ?? new List<ScanProfile>()).FirstOrDefault(x => x != null && x.Name == startPreset)?.Clone() ?? ScanProfile.Quick());
            _filter = Ui.Input("", 220, "Filtra (IP, nome, produttore, porta...)");
            _filter.TextChanged += (o, e) => Refill();
            _onlyNew = Ui.Check("Solo nuovi"); _onlyNew.IsCheckedChanged += (o, e) => Refill();

            _grid = new DataGrid
            {
                ItemsSource = _rows, IsReadOnly = true, AutoGenerateColumns = false, CanUserSortColumns = true, CanUserResizeColumns = true,
                SelectionMode = DataGridSelectionMode.Extended, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                HorizontalGridLinesBrush = new SolidColorBrush(Color.Parse("#1E293B")), Background = Ui.BgInput, RowBackground = Ui.BgInput, FontSize = Ui.Fs(13),
            };
            void Col(string header, string path, double w, string? sort = null, bool mono = false)
            {
                var c = new DataGridTextColumn { Header = header, Binding = new ReflectionBinding(path), Width = w > 0 ? new DataGridLength(w) : new DataGridLength(1, DataGridLengthUnitType.Star) };
                if (sort != null) c.SortMemberPath = sort;
                if (mono) c.FontFamily = Ui.Mono;
                _grid.Columns.Add(c);
            }
            Col("Stato", nameof(DeviceRow.Stato), 100);
            Col("IP", nameof(DeviceRow.Ip), 128, nameof(DeviceRow.IpKey));
            Col("Nome", nameof(DeviceRow.Nome), 150);
            Col("MAC", nameof(DeviceRow.Mac), 182, null, true);
            Col("Produttore", nameof(DeviceRow.Produttore), 150);
            Col("Tipo probabile", nameof(DeviceRow.Tipo), 165);
            Col("Sistema", nameof(DeviceRow.Sistema), 150);
            Col("RTT", nameof(DeviceRow.Rtt), 72, nameof(DeviceRow.RttKey));
            Col("TTL", nameof(DeviceRow.Ttl), 64);
            Col("Nuovo", nameof(DeviceRow.Nuovo), 150);
            Col("Porte aperte", nameof(DeviceRow.Porte), 0);
            _grid.LoadingRow += (o, e) => { if (e.Row.DataContext is DeviceRow r && r.H.IsNew) e.Row.Foreground = Ui.Lime; else e.Row.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.ForegroundProperty); };
            _grid.AddHandler(InputElement.PointerPressedEvent, (o, e) =>
            {
                if (!e.GetCurrentPoint(_grid).Properties.IsRightButtonPressed) return;
                var row = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>(true);
                if (row?.DataContext is DeviceRow r && !_grid.SelectedItems.Contains(r)) _grid.SelectedItem = r;
            }, RoutingStrategies.Tunnel);
            _grid.ContextRequested += (o, e) => { BuildMenu(); if (_grid.ContextMenu != null) { _grid.ContextMenu.Open(_grid); e.Handled = true; } };
            _grid.SelectionChanged += (o, e) => ShowDetail();
            _grid.DoubleTapped += (o, e) => { if (_grid.SelectedItem is DeviceRow r) ShowDetail(); };
            _detail = Ui.Output(); _detail.Height = 110; _detail.Name = "scansione-dettaglio"; _detail.IsVisible = false; // 16.16: solo con un dispositivo selezionato (più spazio all'elenco)
            _grid.Name = "scansione-elenco"; _grid.MinHeight = 200;

            var bar1 = Ui.Row(Ui.Label("Intervallo"), _range, Ui.Label("  Scansione"), _flash, _quick, _deep, _presetBtn, _optBtn, Ui.Label("  Ritmo"), PaceMode, _pace, Ui.Label("pacchetti/s", true));
            var bar2 = Ui.Row(_start, _stop, _summary);
            var bar2b = new DockPanel { LastChildFill = true }; DockPanel.SetDock(_estimate, Dock.Left); bar2b.Children.Add(_estimate); bar2b.Children.Add(_profileInfo);
            BuildWatch();
            var xmlBtn = Ui.Btn("Esporta XML (nmap)", () => _ = ExportNmapXml()); xmlBtn.Name = "scansione-xml"; ToolTip.SetTip(xmlBtn, "Esporta i risultati della scansione in formato XML compatibile con nmap.");
            var clearHistBtn = Ui.Btn("Cancella storico nuovi", () => _ = ClearHistory()); ToolTip.SetTip(clearHistBtn, "Azzera l'elenco dei dispositivi già conosciuti così la prossima scansione riparte da zero.");
            var bar3 = Ui.Row(_filter, _onlyNew, clearHistBtn, Listen, xmlBtn);
            IsolationHint = new Border
            {
                Name = "scansione-avviso-isolamento", IsVisible = false,
                BorderBrush = Ui.Warn, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6), Margin = new Thickness(0, 2, 0, 6),
                Child = new TextBlock
                {
                    Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify,
                    Text = "Trovati solo il router e questo PC: verifica se sull'SSID Wi-Fi è attivo il Client / AP Isolation (tipico delle reti ospiti o IoT).",
                },
            };
            var top = new StackPanel { Children = { Ui.Title("Dispositivi in rete"), Networks.View, bar1, bar2b, bar2, _op, bar3, WatchLog, IsolationHint } };
            top.AttachedToVisualTree += (_, _) => Networks.RefreshLive(); // 16.17: all'apertura della sezione
            if (subs.Count == 0)
                top.Children.Insert(1, new Border
                {
                    BorderBrush = Ui.Warn, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 0, 8),
                    Child = new TextBlock
                    {
                        Foreground = Ui.Warn, TextWrapping = TextWrapping.Wrap,
                        Text = "⚠ Nessuna interfaccia di rete utilizzabile: nessuna scheda attiva con un indirizzo IPv4 (escluso 169.254.x.x). " +
                               "Collega il cavo o il Wi-Fi, oppure riattiva una scheda in \"Scheda di rete\". Puoi comunque scrivere a mano un intervallo da scansionare (es. via VPN).",
                    },
                });
            var root = new DockPanel { Margin = new Thickness(12) };
            DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
            var note = Ui.Label("Tasto destro su un dispositivo per le azioni (SSH, Telnet, web, ping continuo, traceroute, Wake-on-LAN...). Scansionare solo reti di cui si ha l'autorizzazione.", true);
            note.FontSize = Ui.Fs(11);
            DockPanel.SetDock(note, Dock.Bottom); root.Children.Add(note);
            DockPanel.SetDock(_detail, Dock.Bottom); root.Children.Add(_detail);
            root.Children.Add(new Border { Child = _grid, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Margin = new Thickness(0, 4, 0, 6) });
            return root;
        }

        /// <summary>Solo per i mockup (build con simbolo MOCKUP): mostra dati di esempio senza scansionare.</summary>
        internal void ShowSample(IEnumerable<HostResult> hosts, string range, string summary)
        {
            _range.Text = range; _all.Clear(); _all.AddRange(hosts); Refill();
            _op.Start("Scansione"); _op.Finish("13 dispositivi"); _summary.Text = summary; _summary.Foreground = Ui.Warn;
            _lastReport = SampleData.Report(_ctx.Oui);
            if (_rows.Count > 2) _grid.SelectedItem = _rows[2];
        }

        /// <summary>Solo per i mockup: barra di scansione "in corso" con profilo approfondito personalizzato.</summary>
        internal void ShowScanSample()
        {
            var p = ScanProfile.DeepScan().Clone(); p.Name = "Cliente Rossi - prudente"; p.RatePerSecond = 150; p.Builtin = false;
            if (!_ctx.Data.ScanPresets.Any(x => x.Name == p.Name)) { _ctx.Data.ScanPresets.Add(p.Clone()); _ctx.Data.ScanPresets[^1].Name = p.Name; var q = ScanProfile.Quick().Clone(); q.Name = "Solo ping (VPN lenta)"; q.Ports = ""; q.RatePerSecond = 40; _ctx.Data.ScanPresets.Add(q); }
            SelectProfile(p); _snmpCommunity = "x"; UpdateProfileInfo(); _deep.IsChecked = true;
            if (IsolationHint != null) IsolationHint.IsVisible = false;
            _start.IsEnabled = false; _stop.IsEnabled = true; _flash.IsEnabled = _quick.IsEnabled = _deep.IsEnabled = _presetBtn.IsEnabled = _optBtn.IsEnabled = true;
            _op.Start("Indirizzi"); _op.Report(131 * 100.0 / 254, "131/254 indirizzi · 11 trovati");
            _summary.Text = "131/254 indirizzi · 11 trovati · trascorso 1 min 02 s · restante ≈ 58 s"; _summary.Foreground = Ui.TextDim;
            _all.RemoveAll(h => h.Ip > _all.OrderBy(x => x.Ip).ElementAt(Math.Min(10, _all.Count - 1)).Ip); Refill();
        }

        private List<HostResult> SelectedHosts() => _grid.SelectedItems.OfType<DeviceRow>().Select(r => r.H).ToList();

        private void BuildMenu()
        {
            var hosts = SelectedHosts();
            if (hosts.Count == 0) { _grid.ContextMenu = null; return; }
            var h = hosts[0];
            var m = new ContextMenu();
            m.Items.Add(new MenuItem { Header = $"{h.IpText}{(h.Name.Length > 0 ? "  " + h.Name : "")}" + (hosts.Count > 1 ? $"  (+{hosts.Count - 1})" : ""), IsEnabled = false });
            foreach (var g in _ctx.DeviceActions.Where(a => a.AppliesTo(h)).GroupBy(a => a.Group).OrderBy(g => Array.IndexOf(new[] { "Accesso", "Diagnostica", "Strumenti", "Copia" }, g.Key) is var i && i < 0 ? 99 : i))
            {
                m.Items.Add(new Separator());
                foreach (var a in g)
                {
                    var mi = new MenuItem { Header = a.Text };
                    var act = a;
                    mi.Click += (o, e) =>
                    {
                        try { act.Execute(h); }
                        catch (Exception ex) { _ = Dialogs.Show(_ctx.MainWindow, act.Text + ": " + ex.Message, Brand.Name, warning: true); }
                    };
                    m.Items.Add(mi);
                }
            }
            _grid.ContextMenu = m;
        }

        private void ShowDetail()
        {
            if (_grid.SelectedItem is not DeviceRow r) { _detail.Text = ""; _detail.IsVisible = false; return; }
            _detail.IsVisible = true;
            var h = r.H;
            var sb = new StringBuilder();
            sb.AppendLine($"{h.IpText}   {h.DisplayName}   {h.State}   {(h.Mac.Length > 0 ? h.Mac + " " + h.Vendor : "MAC non disponibile (host fuori dalla subnet locale)")}");
            sb.AppendLine($"Tipo: {h.DeviceType}   Sistema: {(h.OsGuess.Length > 0 ? h.OsGuess : "-")}{(h.Ttl > 0 ? "   TTL " + h.Ttl : "")}");
            var x = h.ExtraText(); if (x.Length > 0) sb.AppendLine(x);
            if (h.Conflict.Length > 0) sb.AppendLine("⚠ Possibile conflitto IP durante l'ascolto: " + h.Conflict);
            if (h.SeenAt.HasValue) sb.AppendLine("Comparso durante «Resta in ascolto» alle " + h.SeenAt.Value.ToString("HH:mm:ss"));
            var ver = ServiceGuess.ForHost(h); if (ver.Count > 0) sb.AppendLine("Servizi/versioni (stima da banner e intestazioni): " + string.Join(" · ", ver.Select(v => v.port + " " + v.product + (v.version.Length > 0 ? " " + v.version : ""))));
            foreach (var sv in h.Services())
                sb.AppendLine($"  {sv.port,5}/tcp {sv.service,-14} {sv.detail}");
            _detail.Text = sb.ToString();
        }

        private void Refill()
        {
            var f = (_filter.Text ?? "").Trim();
            _rows.Clear();
            foreach (var h in _all.OrderBy(x => x.Ip))
            {
                if (_onlyNew.IsChecked == true && !h.IsNew) continue;
                if (f.Length > 0 && $"{h.IpText} {h.DisplayName} {h.Mac} {h.Vendor} {h.DeviceType} {h.OsGuess} {h.PortsText}".IndexOf(f, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                _rows.Add(new DeviceRow(h));
            }
        }

        // ------------------------------------------------------------------ profili e preset

        internal void SelectProfile(ScanProfile p)
        {
            _cur = p; _curModified = false;
            if (_pace != null) _pace.Value = p.RatePerSecond;
            _flash.IsChecked = p.Builtin && p.Name == "Lampo"; _quick.IsChecked = p.Builtin && !p.Deep && p.Name != "Lampo"; _deep.IsChecked = p.Builtin && p.Deep;
            _presetBtn.Content = p.Builtin ? "Preset ▾" : "Preset: " + p.Name + " ▾";
            var cred = _ctx.Os.Credentials;
            _snmpCommunity = "";
            if (p.Deep && p.Snmp && cred.IsAvailable) { try { _snmpCommunity = cred.Read(p.CredentialName) ?? ""; } catch { } }
            UpdateProfileInfo();
        }

        private List<int> CurrentPorts() { try { return _cur.Ports.Trim().Length > 0 ? IpRange.ExpandPorts(_cur.Ports) : new List<int>(); } catch { return new List<int>(); } }

        private void UpdateProfileInfo()
        {
            var ports = CurrentPorts().Count;
            _profileInfo.Text = $"{_cur.Name}{(_curModified ? " (modificato)" : "")}: {_cur.Describe(ports)}" +
                (_cur.Deep && _cur.Snmp ? (_snmpCommunity.Length > 0 ? " · community SNMP impostata" : " · SNMP saltato (nessuna community)") : "");
            UpdateEstimate();
        }

        private void UpdateEstimate()
        {
            if (_estimate == null) return;
            try
            {
                var n = IpRange.Expand(_range.Text ?? "").Count;
                _estimate.Text = $"Stima ≈ {ScanEstimate.Format(ScanEstimate.Before(_cur, n, CurrentPorts().Count))} per {n} indirizzi · ";
                _estimate.Foreground = Ui.TextDim;
            }
            catch { _estimate.Text = "Intervallo non valido · "; _estimate.Foreground = Ui.Warn; }
        }

        private ContextMenu BuildPresetMenu()
        {
            var m = new ContextMenu();
            void Item(string text, Action a, bool enabled = true) { var mi = new MenuItem { Header = text, IsEnabled = enabled }; mi.Click += (o, e) => a(); m.Items.Add(mi); }
            Item("✦ Lampo (predefinita, solo rilevamento)", () => SelectProfile(ScanProfile.Lampo()));
            Item("⚡ Rapida (predefinita)", () => SelectProfile(ScanProfile.Quick()));
            Item("🔍 Approfondita (predefinita)", () => SelectProfile(ScanProfile.DeepScan()));
            if (_ctx.Data.ScanPresets.Count > 0) m.Items.Add(new Separator());
            foreach (var p in _ctx.Data.ScanPresets.OrderBy(x => x.Name)) { var pp = p; Item((pp.Name == _cur.Name && !_cur.Builtin ? "● " : "") + pp.Name + "  —  " + (pp.Deep ? "approfondita" : pp.DiscoveryOnly ? "lampo" : "rapida") + $", {pp.RatePerSecond} pacchetti/s", () => SelectProfile(pp.Clone())); }
            m.Items.Add(new Separator());
            Item("Salva le impostazioni attuali come preset…", () => _ = SavePreset());
            Item(_cur.Builtin ? "Elimina preset…" : $"Elimina il preset \"{_cur.Name}\"", () => _ = DeletePreset(), !_cur.Builtin);
            return m;
        }

        private async Task SavePreset()
        {
            var (ok, name, _) = await Dialogs.Prompt(_ctx.MainWindow, "Salva preset di scansione", "Nome del preset (es. \"Cliente Rossi - lento\"):", false);
            name = name.Trim();
            if (!ok || name.Length == 0) return;
            if (name == "Lampo" || name == "Rapida" || name == "Approfondita") { await Dialogs.Show(_ctx.MainWindow, "Nome riservato ai profili predefiniti: sceglierne un altro.", Brand.Name, warning: true); return; }
            var p = _cur.Clone(); p.Name = name;
            var err = p.Validate();
            if (err.Count > 0) { await Dialogs.Show(_ctx.MainWindow, string.Join("\n", err), Brand.Name, warning: true); return; }
            var old = _ctx.Data.ScanPresets.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (old != null)
            {
                if (await Dialogs.Show(_ctx.MainWindow, $"Il preset \"{old.Name}\" esiste già. Sovrascriverlo?", Brand.Name, yesNo: true) != DlgResult.Yes) return;
                _ctx.Data.ScanPresets.Remove(old);
            }
            _ctx.Data.ScanPresets.Add(p);
            if (_snmpCommunity.Length > 0 && p.Snmp && _ctx.Os.Credentials.IsAvailable &&
                await Dialogs.Show(_ctx.MainWindow, $"Salvare anche la community SNMP per questo preset in {_ctx.Os.Credentials.BackendName}? (Mai nel file dei preset.)", Brand.Name, yesNo: true) == DlgResult.Yes)
                _ctx.Os.Credentials.Save(p.CredentialName, "snmp", _snmpCommunity);
            _ctx.Save();
            var comm = _snmpCommunity;
            SelectProfile(p.Clone()); if (_snmpCommunity.Length == 0) _snmpCommunity = comm; UpdateProfileInfo();
            _ctx.Status($"Preset \"{name}\" salvato");
        }

        private async Task DeletePreset()
        {
            var p = _ctx.Data.ScanPresets.FirstOrDefault(x => x.Name == _cur.Name);
            if (p == null) return;
            if (await Dialogs.Show(_ctx.MainWindow, $"Eliminare il preset \"{p.Name}\" (e l'eventuale community SNMP salvata)?", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            _ctx.Data.ScanPresets.Remove(p);
            try { _ctx.Os.Credentials.Delete(p.CredentialName); } catch { }
            _ctx.Save();
            SelectProfile(ScanProfile.Quick());
        }

        private async Task EditOptions()
        {
            var w = Dialogs.NewWindow("Opzioni di scansione - " + _cur.Name);
            var p = _cur;
            NumericUpDown Num(int v, int min, int max, int inc = 1) => new NumericUpDown { Value = v, Minimum = min, Maximum = max, Increment = inc, Width = 140, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            var deep = Ui.Check("Approfondita (abilita le sonde qui sotto)", p.Deep);
            var ports = Ui.Input(p.Ports, 520, "es. 22,80,443 oppure 1-1024"); ports.AcceptsReturn = false; ports.TextWrapping = TextWrapping.Wrap; ports.Height = 60;
            var portBtns = Ui.Row(Ui.Btn("Porte rapide", () => ports.Text = ScanProfile.QuickPorts), Ui.Btn("Porte comuni (~1000)", () => ports.Text = PortCatalog.Extended), Ui.Btn("Nessuna (solo ping/ARP)", () => ports.Text = ""));
            var pingT = Num(p.PingTimeoutMs, 50, 10000, 50); var connT = Num(p.ConnectTimeoutMs, 50, 10000, 50);
            var par = Num(p.Parallel, 1, 1024, 8); var ppar = Num(p.PortParallel, 1, 256, 4); var retr = Num(p.Retries, 0, 5); var rate = Num(p.RatePerSecond, 10, 20000, 50);
            var dns = Ui.Check("Nome DNS inverso", p.Dns); var nb = Ui.Check("NetBIOS (UDP 137)", p.NetBios);
            var mdns = Ui.Check("mDNS / Bonjour", p.Mdns); var ssdp = Ui.Check("SSDP / UPnP", p.Ssdp); var ban = Ui.Check("Banner su tutte le porte", p.Banners);
            var title = Ui.Check("Titolo HTTP", p.HttpTitle); var tls = Ui.Check("Certificato TLS", p.TlsCert); var snmp = Ui.Check("SNMP v2c sysDescr", p.Snmp);
            var comm = new TextBox { Width = 220, PasswordChar = '●', Text = _snmpCommunity, PlaceholderText = "community (sola lettura)", Margin = new Thickness(0, 0, 8, 6) };
            var commSave = Ui.Check(_ctx.Os.Credentials.IsAvailable ? $"Salva in {_ctx.Os.Credentials.BackendName}" : "Salvataggio non disponibile su questo sistema"); commSave.IsEnabled = _ctx.Os.Credentials.IsAvailable && !p.Builtin;
            if (p.Builtin) ToolTip.SetTip(commSave, "Per salvare la community, salvare prima le impostazioni come preset.");
            var err = Ui.Label("", false); err.Foreground = Ui.Warn;
            var est = Ui.Label("", true);
            ScanProfile Collect()
            {
                var c = p.Clone(); c.Name = p.Name; c.Builtin = false;
                c.Deep = deep.IsChecked == true; c.Ports = (ports.Text ?? "").Trim();
                c.PingTimeoutMs = (int)(pingT.Value ?? 500); c.ConnectTimeoutMs = (int)(connT.Value ?? 400); c.Parallel = (int)(par.Value ?? 64); c.PortParallel = (int)(ppar.Value ?? 16);
                c.Retries = (int)(retr.Value ?? 0); c.RatePerSecond = (int)(rate.Value ?? 300);
                c.Dns = dns.IsChecked == true; c.NetBios = nb.IsChecked == true; c.Mdns = mdns.IsChecked == true; c.Ssdp = ssdp.IsChecked == true; c.Banners = ban.IsChecked == true;
                c.HttpTitle = title.IsChecked == true; c.TlsCert = tls.IsChecked == true; c.Snmp = snmp.IsChecked == true;
                return c;
            }
            void Refresh()
            {
                var c = Collect(); var e = c.Validate();
                err.Text = string.Join("  ", e);
                if (e.Count == 0) { int n = 254; try { n = IpRange.Expand(_range.Text ?? "").Count; } catch { } est.Text = $"Stima per {n} indirizzi: ≈ {ScanEstimate.Format(ScanEstimate.Before(c, n, IpRange.ExpandPorts(c.Ports.Length > 0 ? c.Ports : "0").Count(x => x > 0)))}"; }
                foreach (var cb in new Control[] { mdns, ssdp, ban, title, tls, snmp, comm }) cb.IsEnabled = c.Deep;
            }
            foreach (var cb in new[] { deep, dns, nb, mdns, ssdp, ban, title, tls, snmp }) cb.IsCheckedChanged += (o, e) => Refresh();
            foreach (var n in new[] { pingT, connT, par, ppar, retr, rate }) n.ValueChanged += (o, e) => Refresh();
            ports.TextChanged += (o, e) => Refresh();
            bool ok = false;
            var okB = Ui.Btn("Applica", () => { if (Collect().Validate().Count == 0) { ok = true; w.Close(); } }, true); okB.IsDefault = true;
            var cancel = Ui.Btn("Annulla", () => w.Close()); cancel.IsCancel = true;
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
            void G(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); grid.Children.Add(c); }
            G(Ui.Label("Timeout ping (ms)"), 0, 0); G(pingT, 0, 1); G(Ui.Label("Timeout porte (ms)"), 0, 2); G(connT, 0, 3);
            G(Ui.Label("Host in parallelo"), 1, 0); G(par, 1, 1); G(Ui.Label("Porte in parallelo per host"), 1, 2); G(ppar, 1, 3);
            G(Ui.Label("Ritentativi"), 2, 0); G(retr, 2, 1); G(Ui.Label("Ritmo max (pacchetti/s)"), 2, 2); G(rate, 2, 3);
            w.Content = new StackPanel
            {
                Margin = new Thickness(18), Spacing = 4, MaxWidth = 640,
                Children =
                {
                    deep, Ui.Label("Porte TCP"), ports, portBtns, grid,
                    Ui.Row(dns, nb), Ui.Row(mdns, ssdp, ban), Ui.Row(title, tls, snmp),
                    Ui.Row(Ui.Label("Community SNMP"), comm, commSave),
                    Ui.Label("Tutte le sonde sono in sola lettura: nessun tentativo di accesso, nessuna credenziale predefinita provata. La community non finisce mai nel file dei preset.", true),
                    est, err,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { okB, cancel } },
                }
            };
            Refresh();
            await Dialogs.ShowWindow(w, _ctx.MainWindow);
            var community = comm.Text ?? ""; comm.Text = "";
            if (!ok) return;
            var np = Collect();
            _cur = np; _curModified = true; _snmpCommunity = community;
            if (commSave.IsChecked == true && community.Length > 0) { _ctx.Os.Credentials.Save(np.CredentialName, "snmp", community); }
            _pace.Value = np.RatePerSecond;
            _flash.IsChecked = false; _quick.IsChecked = false; _deep.IsChecked = false;
            UpdateProfileInfo();
        }

        // ------------------------------------------------------------------ scansione

        /// <summary>Alla chiusura del programma: ferma la scansione in corso (le sonde in volo terminano da sole).</summary>
        /// <summary>16.18 · Avviso Client/AP Isolation quando una scansione Wi-Fi trova al più 2 host composti solo da questo PC e/o dal gateway.</summary>
        internal static bool ShouldShowWifiIsolationHint(IReadOnlyList<HostResult> hosts, IReadOnlyList<LocalNet> nets, int selectedIdx, string scannedRange)
        {
            if (hosts == null || hosts.Count == 0 || hosts.Count > 2 || nets == null || nets.Count == 0) return false;
            var r = (scannedRange ?? "").Trim();
            LocalNet? net = (selectedIdx >= 0 && selectedIdx < nets.Count) ? nets[selectedIdx] : null;
            if (net == null || (r.Length > 0 && !string.Equals(net.Cidr, r, StringComparison.OrdinalIgnoreCase)))
                net = nets.FirstOrDefault(n => string.Equals(n.Cidr, r, StringComparison.OrdinalIgnoreCase)) ?? net;
            if (net == null || net.Kind != NetKind.WiFi) return false;
            foreach (var h in hosts)
            {
                var ip = h.IpText;
                bool isSelf = net.Ip.Length > 0 && string.Equals(ip, net.Ip, StringComparison.Ordinal);
                bool isGw = net.Gateway.Length > 0 && string.Equals(ip, net.Gateway, StringComparison.Ordinal);
                if (!isSelf && !isGw) return false;
            }
            return true;
        }
        internal void UpdateIsolationHint(bool cancelled = false)
        {
            if (IsolationHint == null || Networks == null) return;
            IsolationHint.IsVisible = !cancelled && ShouldShowWifiIsolationHint(_all, Networks.Nets, Networks.Selected, _range?.Text ?? "");
        }
        internal CctvNetworkPicker Networks = null!;
        internal NetLiveRefresh? Live;
        public Task OnClosingAsync() { Live?.Dispose(); Live = null; _watchTimer?.Stop(); try { _cts?.Cancel(); } catch (ObjectDisposedException) { } return Task.CompletedTask; }

        public async Task StartScan()
        {
            List<uint> targets; List<int> ports;
            try
            {
                Networks?.RefreshLive(); // 16.17: rete vecchia dopo un cambio Wi-Fi/Ethernet sostituita prima della scansione
                targets = IpRange.Expand(_range.Text ?? "");
                var errs = _cur.Validate(); if (errs.Count > 0) throw new InvalidOperationException(string.Join(" ", errs));
                ports = CurrentPorts();
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, ex.Message, Brand.Name, warning: true); return; }
            if (targets.Count > 4096 && await Dialogs.Show(_ctx.MainWindow, $"Saranno scansionati {targets.Count} indirizzi. Continuare?", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            var profile = _cur.Clone(); profile.Name = _cur.Name + (_curModified ? " (modificato)" : ""); profile.Builtin = _cur.Builtin;
            var paceIdx = Math.Max(0, PaceMode?.SelectedIndex ?? ScanPace.Normale); ScanPace.Apply(profile, paceIdx); if (paceIdx != ScanPace.Normale) profile.Name += " · " + ScanPace.Names[paceIdx];
            var estimate = ScanEstimate.Before(profile, targets.Count, ports.Count);
            if (estimate.TotalMinutes > 15 && await Dialogs.Show(_ctx.MainWindow, $"Durata stimata ≈ {ScanEstimate.Format(estimate)} ({targets.Count} indirizzi × {ports.Count} porte, ritmo {profile.RatePerSecond}/s). Continuare?", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            _ctx.Data.LastScanRange = (_range.Text ?? "").Trim();
            _ctx.Data.LastScanPreset = _cur.Builtin ? _cur.Name : _ctx.Data.ScanPresets.Any(x => x.Name == _cur.Name) ? _cur.Name : "Rapida";
            _cts = new CancellationTokenSource();
            _all.Clear(); _rows.Clear();
            _start.IsEnabled = false; _stop.IsEnabled = true; _flash.IsEnabled = _quick.IsEnabled = _deep.IsEnabled = _presetBtn.IsEnabled = _optBtn.IsEnabled = false;
            _op.Start($"Scansione {profile.Name}: {targets.Count} indirizzi");
            _scanStart = DateTime.Now;
            var known = _ctx.Data.KnownDevices.ToDictionary(k => k.Key, StringComparer.OrdinalIgnoreCase);
            bool firstEver = known.Count == 0;
            var scanner = new Scanner(_ctx.Oui, profile, ports) { SnmpCommunity = profile.Deep && profile.Snmp ? _snmpCommunity : "" };
            try { foreach (var g in ISinapsiNetworking.Net.NicSelect.Read().Where(n => n.Gateway != 0)) scanner.Gateways.Add(g.Gateway); } catch { }
            FileLog.Write($"Scansione {profile.Name} {_range.Text} ({targets.Count} indirizzi, {ports.Count} porte, ritmo {profile.RatePerSecond}/s, stima {ScanEstimate.Format(estimate)})");
            _summary.Foreground = Ui.TextDim;
            _summary.Text = $"Avvio · stima ≈ {ScanEstimate.Format(estimate)}";
            _byIp.Clear();
            var onHost = new QueueSink<HostResult>();
            var onProgress = new LatestSink<ScanProgress>();
            double shownPct = 0; ScanProgress? lastP = null;
            void ApplyHost(HostResult h)
            {
                var key = h.Mac.Length > 0 ? h.Mac : "ip:" + h.IpText;
                h.IsNew = !firstEver && !known.ContainsKey(key);
                var f = (_filter.Text ?? "").Trim();
                bool show = (f.Length == 0 || $"{h.IpText} {h.DisplayName} {h.Mac} {h.Vendor} {h.DeviceType} {h.OsGuess} {h.PortsText}".IndexOf(f, StringComparison.CurrentCultureIgnoreCase) >= 0) && (_onlyNew.IsChecked != true || h.IsNew);
                if (_byIp.TryGetValue(h.Ip, out var old))
                {
                    if (ReferenceEquals(old, h)) return;
                    _byIp[h.Ip] = h;
                    var ai = _all.IndexOf(old); if (ai >= 0) _all[ai] = h; else _all.Add(h);
                    int ri = -1; for (int i = 0; i < _rows.Count; i++) if (ReferenceEquals(_rows[i].H, old)) { ri = i; break; }
                    if (ri >= 0)
                    {
                        bool sel = _grid.SelectedItem is DeviceRow sr && ReferenceEquals(sr.H, old);
                        if (show) { _rows[ri] = new DeviceRow(h); if (sel) _grid.SelectedItem = _rows[ri]; } else _rows.RemoveAt(ri);
                    }
                    else if (show) _rows.Add(new DeviceRow(h));
                    return;
                }
                _byIp[h.Ip] = h; _all.Add(h);
                if (show) _rows.Add(new DeviceRow(h));
            }
            void Flush()
            {
                int n = 0;
                while (n < 400 && onHost.Items.TryDequeue(out var h)) { ApplyHost(h); n++; } // a blocchi: l'interfaccia resta reattiva
                var p = onProgress.Take() ?? lastP; lastP = p;
                var el = DateTime.Now - _scanStart;
                if (p == null) { _summary.Text = $"Avvio · trascorso {ScanEstimate.Format(el)}"; return; }
                if (p.Phase == "mDNS/SSDP") { _op.Phase("ascolto mDNS/SSDP"); _summary.Text = $"ascolto mDNS/SSDP · {p.Found} trovati · trascorso {ScanEstimate.Format(el)}"; return; }
                if (p.Phase == "scoperta")
                {
                    // 16.16: ricerca completa (ARP 1/2 e 2/2, porte e servizi) = ultimo 30 % della barra
                    shownPct = Math.Max(shownPct, Math.Min(99.5, 70 + 0.295 * Math.Max(0, p.Percent)));
                    _op.Report(shownPct, p.Detail); _op.Count(p.Found, "dispositivi trovati");
                    _summary.Text = $"{p.Detail} · {p.Found} trovati · trascorso {ScanEstimate.Format(el)}";
                    return;
                }
                var pct = p.Total > 0 ? 70.0 * p.Done / p.Total : 0;
                shownPct = Math.Max(shownPct, Math.Min(99.5, pct)); // reale e mai all'indietro (il totale cresce con gli host trovati)
                var what = p.Discovered < p.Targets ? $"rilevamento {p.Discovered}/{p.Targets} indirizzi" : $"dettagli {p.Enriched}/{p.ToEnrich} host";
                _op.Report(shownPct, what); _op.Count(p.Found, "dispositivi trovati");
                var rem = ScanEstimate.Remaining(el, p.Done, p.Total);
                _summary.Text = $"{what} · {p.Found} trovati · trascorso {ScanEstimate.Format(el)} · restante ≈ {ScanEstimate.Format(rem)}";
                _ctx.Status($"Scansione {profile.Name}: {p.Discovered}/{p.Targets} indirizzi, {p.Found} trovati");
            }
            var ui = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            ui.Tick += (o, e) => Flush();
            ui.Start();
            bool cancelled = false;
            try { await Task.Run(() => scanner.RunAsync(targets, onHost, onProgress, _cts.Token)); }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Scansione interrotta: " + ex.Message, Brand.Name, warning: true); }
            ui.Stop();
            while (!onHost.Items.IsEmpty) Flush(); // ultime segnalazioni
            cancelled = _cts.IsCancellationRequested;
            var now = DateTime.Now; int news = 0;
            foreach (var h in _all)
            {
                var key = h.Mac.Length > 0 ? h.Mac : "ip:" + h.IpText;
                if (!known.TryGetValue(key, out var k)) { k = new KnownDevice { Mac = h.Mac, Ip = h.IpText, FirstSeen = now }; _ctx.Data.KnownDevices.Add(k); known[key] = k; if (h.IsNew) news++; }
                k.Ip = h.IpText; k.LastSeen = now; if (h.DisplayName.Length > 0) k.Name = h.DisplayName; if (h.Vendor.Length > 0) k.Vendor = h.Vendor;
            }
            _ctx.Save();
            Refill();
            _start.IsEnabled = true; _stop.IsEnabled = false; _flash.IsEnabled = _quick.IsEnabled = _deep.IsEnabled = _presetBtn.IsEnabled = _optBtn.IsEnabled = true;
            var dur = DateTime.Now - _scanStart;
            _lastReport = new ScanReport
            {
                Range = _ctx.Data.LastScanRange, ProfileName = profile.Name, ProfileDescription = profile.Describe(ports.Count) + (profile.Deep && profile.Snmp && scanner.SnmpCommunity.Length == 0 ? " (SNMP non interrogato: nessuna community)" : ""),
                Started = _scanStart, Duration = dur, Interrupted = cancelled, Scanned = targets.Count,
            };
            _op.Count(_all.Count, "dispositivi trovati");
            _op.Finish($"{_all.Count} dispositivi" + (cancelled ? " (interrotta)" : ""), true, cancelled);
            if (scanner.RetryFound > 0) FileLog.Write($"Ritentativo finale: {scanner.RetryFound} porte trovate solo con timeout lungo");
            var msg = $"{_all.Count} dispositivi in {ScanEstimate.Format(dur)} (stima era ≈ {ScanEstimate.Format(estimate)}, {scanner.Probes} sonde)" + (cancelled ? " (interrotta)" : "") + (news > 0 ? $" · {news} NUOVI rispetto allo storico" : firstEver && _all.Count > 0 ? " · primo inventario salvato" : "") + (scanner.DiscoveryWarning.Length > 0 ? "\n" + scanner.DiscoveryWarning : "");
            try
            {
                var pn = ISinapsiNetworking.Net.NicSelect.Pick(ISinapsiNetworking.Net.NicSelect.Read());
                if (pn != null && _ctx.Os.Nic.IsAvailable)
                {
                    var vv = await _ctx.Os.Nic.GetVlanIdAsync(pn.Name); NicModule.VlanByNic[pn.Name] = vv;
                    if (vv > 0) { msg += $" · scheda {pn.Name} su VLAN {vv}"; _lastReport.ProfileDescription += $" · scheda {pn.Name} su VLAN {vv} (letta dal driver)"; }
                }
            }
            catch { }
            UpdateIsolationHint(cancelled);
            _summary.Text = msg; _summary.Foreground = news > 0 ? Ui.Warn : Ui.TextDim;
            _ctx.Status(msg);
            FileLog.Write("Scansione terminata: " + msg);
        }

        private async Task ClearHistory()
        {
            if (await Dialogs.Show(_ctx.MainWindow, $"Cancellare lo storico dei dispositivi già visti ({_ctx.Data.KnownDevices.Count})? Alla prossima scansione nessun dispositivo verrà segnalato come nuovo.", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            _ctx.Data.KnownDevices.Clear(); _ctx.Save();
            foreach (var h in _all) h.IsNew = false;
            Refill();
        }

        /// <summary>Chiede cliente, sede e note per il report. Restituisce null se annullato.</summary>
        private async Task<(string client, string site, string notes)?> AskReportInfo(string kind)
        {
            var w = Dialogs.NewWindow("Esporta " + kind);
            var client = Ui.Input(_lastClient, 380, "es. Rossi S.r.l."); var site = Ui.Input(_lastSite, 380, "es. Sede di Pescara");
            var notes = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 110, Width = 380, PlaceholderText = "Note per il cliente (facoltative)" };
            bool ok = false;
            var okB = Ui.Btn("Esporta", () => { ok = true; w.Close(); }, true); okB.IsDefault = true;
            var cancel = Ui.Btn("Annulla", () => w.Close()); cancel.IsCancel = true;
            w.Content = new StackPanel
            {
                Margin = new Thickness(18), Spacing = 4,
                Children = { Ui.Label("Cliente"), client, Ui.Label("Sede / sito"), site, Ui.Label("Note"), notes,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { okB, cancel } } }
            };
            w.Opened += (s, e) => client.Focus();
            await Dialogs.ShowWindow(w, _ctx.MainWindow);
            if (!ok) return null;
            _lastClient = (client.Text ?? "").Trim(); _lastSite = (site.Text ?? "").Trim();
            return (_lastClient, _lastSite, notes.Text ?? "");
        }
        private string _lastClient = "", _lastSite = "";

        private async Task<string?> Export(string kind)
        {
            if (_all.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Nessun dato: eseguire prima una scansione.", Brand.Name); return null; }
            var info = await AskReportInfo(kind.ToUpperInvariant());
            if (info == null) return null;
            var baseR = _lastReport ?? new ScanReport { Range = _ctx.Data.LastScanRange, ProfileName = _cur.Name, Started = _scanStart, Scanned = _all.Count };
            var r = new ScanReport
            {
                Client = info.Value.client, Site = info.Value.site, Notes = info.Value.notes, Range = baseR.Range, ProfileName = baseR.ProfileName, ProfileDescription = baseR.ProfileDescription,
                Started = baseR.Started, Duration = baseR.Duration, Interrupted = baseR.Interrupted, Scanned = baseR.Scanned, Hosts = _all.OrderBy(h => h.Ip).ToList(),
                Stamp = _ctx.Data.Stamp?.Text() ?? "",
            };
            string path;
            try
            {
                path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), r.FileStem(), "." + kind);
                if (kind == "csv") SafeIo.WriteAllText(path, ReportText.Csv(r), new UTF8Encoding(true)); // BOM: Excel italiano apre correttamente gli accenti
                else if (kind == "html") SafeIo.WriteAllText(path, ReportText.Html(r), new UTF8Encoding(false));
                else { var bytes = await Task.Run(() => Report.PdfReport.Render(r, Report.PdfReport.LoadLogo())); SafeIo.WriteAllBytes(path, bytes); }
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
            FileLog.Write("Esportato " + path);
            _ctx.Status("Esportato: " + path);
            _ctx.Notify("Esportato " + kind.ToUpperInvariant() + ": " + path + " (non viene aperto automaticamente)", false);
            return path;
        }
    }
}
