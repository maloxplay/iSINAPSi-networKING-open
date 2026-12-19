// SPDX-License-Identifier: GPL-3.0-only
using System;
using ISinapsiNetworking.Net;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;
using ISinapsiNetworking.Report;

namespace ISinapsiNetworking.Modules
{
    /// <summary>Riga dell'elenco schede (anche sintetica, per i mockup).</summary>
    internal sealed class NicRow
    {
        public string Nome { get; set; } = "";
        public string Descrizione { get; set; } = "";
        public string Stato { get; set; } = "";
        public string Velocita { get; set; } = "";
        public string Mac { get; set; } = "";
        public string Ipv4 { get; set; } = "";
        public bool Up;
        public string Info = "";
        public NicProfile Current = new NicProfile();
        public NetworkInterface? Nic;
        public NicLinkState State = NicLinkState.Unknown;
        public bool HasGateway;
        public List<uint> Ips = new List<uint>();

        /// <summary>16.11: tipo (Ethernet, Wi-Fi, Virtuale/VPN, VLAN) e VLAN ID solo se esposto dal driver.</summary>
        public string Tipo => NicModule.KindOf(this);
        public string Vlan => NicModule.VlanText(this);
        public NicRow WithState(NicLinkState s) { State = s; Stato = NicState.Label(s); return this; }

        /// <summary>alpha16.2: prefisso mostrato (maschera IPv4 se disponibile; APIPA con prefisso diverso da 16 segnalato con «(?)»).</summary>
        private static string PrefixOf(System.Net.NetworkInformation.UnicastIPAddressInformation a)
        {
            System.Net.IPAddress? mask = null; int pl = 0;
            try { mask = a.IPv4Mask; } catch { }
            try { pl = a.PrefixLength; } catch { }
            return Ipv4Subnet.PrefixText(a.Address, pl, mask).text;
        }

        public static NicRow From(NetworkInterface n, NicAdapterState? ps = null)
        {
            byte[] mac; try { mac = n.GetPhysicalAddress()?.GetAddressBytes() ?? Array.Empty<byte>(); } catch { mac = Array.Empty<byte>(); }
            var v4 = "";
            try { v4 = string.Join(", ", n.GetIPProperties().UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.Address + "/" + PrefixOf(a))); } catch { }
            var up = n.OperationalStatus == OperationalStatus.Up;
            var ips = NetInfo.Ipv4Of(n);
            var st = NicState.Classify(ps?.AdminEnabled, ps?.Status ?? (up ? "Up" : ""), ps?.MediaConnected, up, ips, ps?.Connectivity);
            return new NicRow
            {
                Nome = n.Name, Descrizione = n.Description, Up = up,
                Velocita = up ? NetInfo.Speed(n.Speed) : "", Mac = mac.Length == 6 ? WakeOnLan.FormatMac(mac) : "", Ipv4 = v4,
                Info = NetInfo.Describe(n), Current = NetInfo.Snapshot(n, "Attuale " + n.Name), Nic = n, Ips = ips, HasGateway = NetInfo.HasDefaultGateway(n),
            }.WithState(st);
        }

        /// <summary>Scheda vista solo da Get-NetAdapter (disattivata o non presente): niente IP, solo riattivazione.</summary>
        public static NicRow FromAdapter(NicAdapterState a)
        {
            var st = NicState.Classify(a.AdminEnabled, a.Status, a.MediaConnected, false, Array.Empty<uint>(), a.Connectivity);
            return new NicRow
            {
                Nome = a.Name, Descrizione = a.Description, Mac = a.Mac, Velocita = "", Ipv4 = "",
                Info = $"Nome            {a.Name}\nDescrizione     {a.Description}\nStato           {NicState.Label(st)}  (Get-NetAdapter: {a.Status}, admin {a.Admin})\nMAC             {a.Mac}\nIndice          {a.IfIndex}\n\n{NicState.Hint(st)}",
                Current = new NicProfile { Name = "Attuale " + a.Name, Dhcp = true, DnsDhcp = true },
            }.WithState(st);
        }
    }

    /// <summary>Icona di stato disegnata (non dipende dai caratteri installati): pieno, vuoto barrato, triangolo, mezzo pieno.</summary>
    internal static class NicBadge
    {
        public static Control Icon(NicLinkState s, double size = 12)
        {
            var (_, _, hex) = NicState.Badge(s);
            var br = new SolidColorBrush(Color.Parse(hex));
            var c = new Canvas { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            switch (s)
            {
                case NicLinkState.Active:
                    c.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = size, Height = size, Fill = br }); break;
                case NicLinkState.NoInternet:
                    c.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = size, Height = size, Stroke = br, StrokeThickness = 1.6 });
                    c.Children.Add(new Avalonia.Controls.Shapes.Path { Fill = br, Data = Geometry.Parse(FormattableString.Invariant($"M{size / 2},0 A{size / 2},{size / 2} 0 0 0 {size / 2},{size} Z")) }); break;
                case NicLinkState.Apipa: case NicLinkState.NoIp: case NicLinkState.Unplugged:
                    c.Children.Add(new Avalonia.Controls.Shapes.Path { Stroke = br, StrokeThickness = 1.6, Data = Geometry.Parse(FormattableString.Invariant($"M{size / 2},0.8 L{size - 0.8},{size - 0.8} L0.8,{size - 0.8} Z")) });
                    c.Children.Add(new Avalonia.Controls.Shapes.Path { Stroke = br, StrokeThickness = 1.6, Data = Geometry.Parse(FormattableString.Invariant($"M{size / 2},{size * 0.38} L{size / 2},{size * 0.68} M{size / 2},{size * 0.76} L{size / 2},{size * 0.84}")) }); break;
                default: // disattivata / non presente: cerchio vuoto grigio barrato
                    c.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = size, Height = size, Stroke = br, StrokeThickness = 1.6 });
                    c.Children.Add(new Avalonia.Controls.Shapes.Line { StartPoint = new Point(size * 0.85, size * 0.15), EndPoint = new Point(size * 0.15, size * 0.85), Stroke = br, StrokeThickness = 1.6 }); break;
            }
            return c;
        }

        /// <summary>Badge: icona + simbolo e testo (mai solo il colore); nome accessibile con lo stato completo.</summary>
        public static Control Make(NicLinkState s, double fontSize = 13, bool symbol = true)
        {
            var (sym, text, hex) = NicState.Badge(s);
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(Icon(s, Ui.Fs(fontSize) - 1));
            sp.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Text = symbol ? sym + " " + text : text, Foreground = new SolidColorBrush(Color.Parse(hex)), FontSize = Ui.Fs(fontSize), FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            Avalonia.Automation.AutomationProperties.SetName(sp, "Stato: " + text);
            ToolTip.SetTip(sp, NicState.Hint(s));
            return sp;
        }
    }

    /// <summary>
    /// Modulo 3 - Configurazione rapida della scheda di rete: elenco delle interfacce e pannello modificabile per quella selezionata
    /// (IPv4 statico/DHCP con notazione CIDR, gateway, DNS, suffisso, MTU, metrica, IP aggiuntivi, IPv6, abilitazione, VLAN se il
    /// driver la espone), validazione in tempo reale con controllo dei conflitti, anteprima dei comandi, applicazione con UAC,
    /// ripristino della configurazione precedente, IP temporaneo con ritorno automatico, profili salvati e preset rapidi.
    /// </summary>
    internal sealed partial class NicModule : INkModule
    {
        public string Id => "scheda";
        public string Title => "Scheda di rete";
        public int Order => 3;
        private NkContext _ctx = null!;
        private DataGrid _grid = null!;
        private readonly ObservableCollection<NicRow> _rows = new ObservableCollection<NicRow>();
        private List<NicAddress> _addresses = new List<NicAddress>();
        private TextBox _info = null!, _log = null!, _preview = null!;
        private OperationBar _op = null!;
        private string _opWhat = ""; private DateTime _opAt = DateTime.Now;

        /// <summary>Esegue un comando di sistema con barra (durata non prevedibile: UAC e netsh) e tempo fissato alla fine.</summary>
        private async Task<(bool ok, string output)> Tracked(string what, Func<Task<(bool, string)>> run)
        {
            _opWhat = what; _opAt = DateTime.Now; _op.Start(what + " (in attesa di UAC e dei comandi)", indeterminate: true);
            try { var (ok, o) = await run(); _op.Finish(what + (ok ? ": riuscito" : ": errore"), ok); return (ok, o); }
            catch (Exception ex) { _op.Finish(what + ": " + ex.Message, ok: false); throw; }
        }
        private TextBlock _panelTitle = null!;
        private StackPanel _checks = null!;
        private ComboBox _profiles = null!, _metricMode = null!, _ipv6 = null!, _enabled = null!;
        private RadioButton _ipDhcp = null!, _ipStatic = null!, _dnsDhcp = null!, _dnsManual = null!;
        private TextBox _ip = null!, _mask = null!, _gw = null!, _dns1 = null!, _dns2 = null!, _suffix = null!, _aliases = null!, _pName = null!;
        private CheckBox _setSuffix = null!;
        private NumericUpDown _mtu = null!, _metric = null!, _vlan = null!, _tMin = null!;
        private Control _vlanBox = null!;
        private TextBlock _tState = null!, _vlanNote = null!;
        private Button _restore = null!, _keep = null!, _apply = null!, _applyTemp = null!;
        private readonly Dictionary<string, NicProfile> _previous = new Dictionary<string, NicProfile>();
        private DispatcherTimer? _timer;
        private DateTime _revertAt;
        private string _tempNic = "";
        private bool _loading;
        private bool _valid;
        private int? _vlanCurrent;
        private bool? _ipv6Current;
        // stato delle schede (badge, sola lettura, riattivazione, aggiornamento in tempo reale)
        private Border _stateBox = null!;
        private Border _stateBadge = null!;
        private TextBlock _stateHint = null!;
        private Button _reactivate = null!, _deactivate = null!;
        private CheckBox _exclude = null!; private bool _exFill;
        internal CheckBox _showSysIfaces = null!;
        private Control _editable = null!, _actionsRow = null!;
        private Control[] _editableParts = Array.Empty<Control>();
        private Button _previewBtn = null!;
        private DispatcherTimer? _poll;
        private string _sig = "";
        private DateTime _lastPs = DateTime.MinValue;
        private bool _reloading, _keepForm, _frozen;
        private Dictionary<string, NicLinkState> _lastStates = new Dictionary<string, NicLinkState>();
        private bool SelectedReadOnly => Selected is NicRow r && NicState.IsReadOnly(r.State);

        /// <summary>IP temporaneo ancora attivo (la finestra principale chiede cosa fare alla chiusura).</summary>
        public bool TemporaryActive => _timer != null;

        public void Initialize(NkContext ctx) { _ctx = ctx; }

        private static TextBlock Section(string t) => new TextBlock { Text = t, Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 4) };

        /// <summary>Preset DNS: vuoto = DNS dal DHCP. Non applica nulla: aggiorna i campi e l'anteprima.</summary>
        internal void ApplyDnsPreset(string d1, string d2)
        {
            if (d1.Length == 0) _dnsDhcp.IsChecked = true;
            else { _dnsManual.IsChecked = true; _dns1.Text = d1; _dns2.Text = d2; }
            Changed();
            _ctx.Status(d1.Length == 0 ? "DNS impostati su automatici (DHCP): Anteprima e Applica per confermare." : $"DNS {d1} / {d2} nei campi: Anteprima e Applica per confermare.");
        }

        public Control CreateView()
        {
            var cfg = _ctx.Os.Nic;
            _grid = new DataGrid
            {
                ItemsSource = _rows, IsReadOnly = true, AutoGenerateColumns = false, CanUserSortColumns = true, SelectionMode = DataGridSelectionMode.Single,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, HorizontalGridLinesBrush = new SolidColorBrush(Color.Parse("#1E293B")),
                Background = Ui.BgInput, RowBackground = Ui.BgInput, FontSize = Ui.Fs(13), Height = 236,
            };
            void Col(string h, string path, double w, bool mono = false)
            {
                var c = new DataGridTextColumn { Header = h, Binding = new ReflectionBinding(path), Width = w > 0 ? new DataGridLength(w) : new DataGridLength(1, DataGridLengthUnitType.Star) };
                if (mono) c.FontFamily = Ui.Mono; _grid.Columns.Add(c);
            }
            Col("Nome", nameof(NicRow.Nome), 160);
            _grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Stato", Width = new DataGridLength(205), SortMemberPath = nameof(NicRow.Stato),
                CellTemplate = new FuncDataTemplate<NicRow>((r, _) => r == null ? new TextBlock() : new Border { Padding = new Thickness(8, 0), Child = NicBadge.Make(r.State, 12.5, symbol: false) }),
            });
            Col("Velocità", nameof(NicRow.Velocita), 95);
            Col("Tipo", nameof(NicRow.Tipo), 110); Col("VLAN", nameof(NicRow.Vlan), 120);
            Col("MAC", nameof(NicRow.Mac), 160, true); Col("IPv4", nameof(NicRow.Ipv4), 165, true); Col("Descrizione", nameof(NicRow.Descrizione), 0);
            _grid.SelectionChanged += (o, e) => _ = OnSelected();
            CopyMenus.Attach(_grid, () => Selected is { } r ? CopyItems(r, _rows) : Enumerable.Empty<(string, string)>());
            // righe delle schede disattivate attenuate (contrasto AA verificato nei test con questa opacità)
            _grid.LoadingRow += (o, e) => { if (e.Row.DataContext is NicRow r) { e.Row.Opacity = NicState.IsDimmed(r.State) ? NicState.DimOpacity : 1; e.Row.FontStyle = NicState.IsDimmed(r.State) ? FontStyle.Italic : FontStyle.Normal; } };
            _info = Ui.Output(); _info.Height = 236; _info.FontSize = Ui.Fs(12);
            _log = Ui.Output(); _log.Height = 110;
            _op = new OperationBar(_ctx, "scheda-di-rete", "modifica della scheda") { Result = () =>
            {
                var lines = (_log.Text ?? "").Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
                if (lines.Count == 0) return null;
                return new SimpleReport { Title = "Scheda di rete - esito dei comandi", Subtitle = (Selected?.Nome ?? "") + " · " + _opAt.ToString("dd/MM/yyyy HH:mm"), Created = _opAt,
                    Rows = new List<(string, string)> { ("Scheda", Selected?.Nome ?? ""), ("Ultima operazione", _opWhat), ("Configurazione attuale", Selected?.Current?.Summary ?? "") }, Details = lines };
            } };

            // --- pannello di configurazione
            _panelTitle = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Ui.Lime, FontWeight = FontWeight.SemiBold, FontSize = Ui.Fs(15), Margin = new Thickness(0, 0, 0, 6) };
            _ipDhcp = new RadioButton { Name = "nk-ipv4-dhcp", Content = "DHCP", GroupName = "nk-ip", Margin = new Thickness(0, 0, 10, 6) };
            _ipStatic = new RadioButton { Name = "nk-ipv4-statico", Content = "Statico", GroupName = "nk-ip", Margin = new Thickness(0, 0, 14, 6) };
            _dnsDhcp = new RadioButton { Name = "nk-dns-dhcp", Content = "DNS da DHCP", GroupName = "nk-dns", Margin = new Thickness(0, 0, 10, 6) };
            _dnsManual = new RadioButton { Name = "nk-dns-manuali", Content = "Manuali", GroupName = "nk-dns", Margin = new Thickness(0, 0, 14, 6) };
            _ip = Ui.Input("", 170, "192.168.1.250/24"); _mask = Ui.Input("", 130, "255.255.255.0 o /24"); _gw = Ui.Input("", 130, "nessuno");
            _dns1 = Ui.Input("", 125, "DNS 1"); _dns2 = Ui.Input("", 125, "DNS 2");
            _setSuffix = Ui.Check("_Suffisso DNS"); _suffix = Ui.Input("", 150, "es. rossi.lan");
            _ip.Name = "nk-ip"; _mask.Name = "nk-maschera"; _gw.Name = "nk-gateway"; _dns1.Name = "nk-dns1"; _dns2.Name = "nk-dns2"; _setSuffix.Name = "nk-suffisso-attivo"; _suffix.Name = "nk-suffisso";
            _mtu = new NumericUpDown { Name = "nk-mtu", Minimum = 0, Maximum = 9216, Value = 0, Width = 130, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            ToolTip.SetTip(_mtu, "0 = non modificare");
            _metricMode = Ui.Combo(120, new object[] { "invariata", "automatica", "fissa" }, 0); _metricMode.Name = "nk-metrica-modo";
            _metric = new NumericUpDown { Name = "nk-metrica", Minimum = 1, Maximum = 9999, Value = 25, Width = 120, FormatString = "0", Margin = new Thickness(0, 0, 8, 6), IsEnabled = false };
            _ipv6 = Ui.Combo(120, new object[] { "invariato", "attivo", "disattivo" }, 0); _ipv6.Name = "nk-ipv6";
            _enabled = Ui.Combo(120, new object[] { "invariata", "abilitata", "disabilitata" }, 0); _enabled.Name = "nk-interfaccia";
            _vlan = new NumericUpDown { Name = "nk-vlan", Minimum = 0, Maximum = 4094, Value = 0, Width = 120, FormatString = "0", Margin = new Thickness(0, 0, 8, 6) };
            _vlanNote = Ui.Label("", true);
            _vlanBox = new StackPanel { Orientation = Orientation.Horizontal, Children = { AK("_VLAN ID", _vlan), _vlan, _vlanNote } }; _vlanBox.IsVisible = false;
            ToolTip.SetTip(_vlan, "Esposto dal driver (proprietà avanzata VlanID). 0 = nessuna VLAN.");
            _aliases = new TextBox { Name = "nk-alias", Width = 520, Height = 54, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, PlaceholderText = "IP aggiuntivi (alias), uno per riga o separati da virgola: 192.168.88.2/24, 10.0.0.2/24", Margin = new Thickness(0, 0, 8, 6) };
            _checks = new StackPanel { Spacing = 2, Margin = new Thickness(0, 2, 0, 6) };
            _preview = Ui.Output(); _preview.Height = 170; _preview.FontSize = Ui.Fs(12); _preview.TextWrapping = TextWrapping.Wrap; _preview.Name = "nk-anteprima-testo";
            // testi in sola lettura: selezionabili col mouse ma fuori dal giro del TAB
            foreach (var ro in new[] { _info, _log, _preview }) ro.IsTabStop = false;
            _pName = Ui.Input("", 220, "nome del profilo"); _pName.Name = "nk-profilo-nome";
            _profiles = new ComboBox { Name = "nk-profili", Width = 260, Margin = new Thickness(0, 0, 8, 6), PlaceholderText = "Profili salvati" };
            _profiles.SelectionChanged += (o, e) => { if (_profiles.SelectedItem is NicProfile p) { Load(p); _pName.Text = p.Name; } };
            RefreshProfiles(null);

            var presets = new WrapPanel { Name = "nk-preset", Margin = new Thickness(0, 0, 0, 4) };
            presets.Children.Add(Ui.Label("Preset rapidi", true));
            foreach (var (label, cidr, note) in NicPresets.All)
            {
                var b = Ui.Btn(label, () => Load(NicPresets.Build(cidr, note), keepExtras: true)); ToolTip.SetTip(b, note + " · nessun gateway, nessun DNS"); presets.Children.Add(b);
            }
            presets.Children.Add(Ui.Btn("DHCP", () => Load(new NicProfile { Name = "DHCP", Dhcp = true, DnsDhcp = true }, keepExtras: true)));
            presets.Children.Add(Ui.Btn("↺ Configurazione attuale", () => { if (Selected is NicRow r) Load(r.Current); }));
            // Preset DNS rapidi (alpha4, come PCXX1): cambiano solo i DNS, il resto del modulo resta com'è
            presets.Children.Add(Ui.Label("  DNS", true));
            foreach (var (dn, d1, d2) in NetCommands.DnsPresets)
            {
                var b = Ui.Btn(dn, () => ApplyDnsPreset(d1, d2)); b.Name = "nk-dns-preset-" + dn.Split(' ')[0].ToLowerInvariant();
                ToolTip.SetTip(b, d1.Length > 0 ? $"DNS manuali {d1} e {d2} (solo i campi DNS; poi Anteprima e Applica)" : "DNS ottenuti dal DHCP");
                presets.Children.Add(b);
            }
            // un solo punto di TAB per i preset (frecce per scorrerli), come per i gruppi di opzioni
            Keys.Group(presets);
            var ipGroup = new StackPanel { Name = "nk-gruppo-ipv4", Orientation = Orientation.Horizontal, Children = { _ipDhcp, _ipStatic } };
            var dnsGroup = new StackPanel { Name = "nk-gruppo-dns", Orientation = Orientation.Horizontal, Children = { _dnsDhcp, _dnsManual } };
            Keys.Group(ipGroup); Keys.Group(dnsGroup);
            var ipLabel = AK("IPv_4", _ipStatic); var dnsLabel = AK("D_NS", _dnsManual);
            _ipDhcp.IsCheckedChanged += (o, e) => ipLabel.Target = _ipDhcp.IsChecked == true ? _ipDhcp : _ipStatic;
            _dnsDhcp.IsCheckedChanged += (o, e) => dnsLabel.Target = _dnsDhcp.IsChecked == true ? _dnsDhcp : _dnsManual;

            foreach (var c in new Control[] { _ipDhcp, _ipStatic, _dnsDhcp, _dnsManual }) ((RadioButton)c).IsCheckedChanged += (o, e) => Changed();
            foreach (var t in new[] { _ip, _mask, _gw, _dns1, _dns2, _suffix, _aliases }) t.TextChanged += (o, e) => Changed();
            _setSuffix.IsCheckedChanged += (o, e) => Changed();
            foreach (var n in new[] { _mtu, _metric, _vlan }) n.ValueChanged += (o, e) => Changed();
            foreach (var cb in new[] { _metricMode, _ipv6, _enabled }) cb.SelectionChanged += (o, e) => Changed();
            _ip.LostFocus += (o, e) => ExpandCidr();

            _previewBtn = Ui.Btn("Ant_eprima", PreviewNow); _previewBtn.Name = "nk-anteprima";
            ToolTip.SetTip(_previewBtn, "Ricalcola verifiche e comandi senza applicare nulla (anche Invio in un campo).");
            _apply = Ui.Btn("_Applica (UAC)", () => _ = ApplyForm(), true); _apply.Name = "nk-applica";
            _tMin = new NumericUpDown { Name = "nk-minuti", Minimum = 1, Maximum = 240, Value = 15, Width = 120, FormatString = "0", Margin = new Thickness(0, 0, 4, 6) };
            _applyTemp = Ui.Btn("Applica come tem_poraneo", () => _ = StartTemporary(), false); _applyTemp.Name = "nk-applica-temporaneo";
            ToolTip.SetTip(_applyTemp, "Applica e torna da solo alla configurazione precedente allo scadere dei minuti indicati.");
            _restore = Ui.Btn("_Ripristina precedente", () => _ = RestorePrevious()); _restore.IsEnabled = false; _restore.Name = "nk-ripristina";
            _keep = Ui.Btn("Mantieni (annulla ritorno)", KeepTemporary); _keep.IsEnabled = false; _keep.Name = "nk-mantieni";
            _tState = Ui.Label("", true);

            _stateBadge = new Border { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            _stateHint = new TextBlock { Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = Ui.Fs(12.5), MaxWidth = 560 };
            _reactivate = Ui.Btn(OperatingSystem.IsWindows() ? "Riattiva scheda (UA_C)" : "Riattiva scheda", () => _ = SetAdmin(true), true); _reactivate.Name = "nk-riattiva";
            ToolTip.SetTip(_reactivate, "netsh interface set interface name=\"<scheda>\" admin=enabled, eseguito come amministratore");
            _deactivate = Ui.Btn("Disattiva scheda in Windows…", () => _ = SetAdmin(false)); _deactivate.Name = "nk-disattiva";
            ToolTip.SetTip(_deactivate, "netsh interface set interface name=\"<scheda>\" admin=disabled, eseguito come amministratore, con avviso se la scheda è in uso");
            var stateDock = new DockPanel { LastChildFill = true };
            _exclude = Ui.Check("Escludi dai test"); _exclude.Name = "nk-escludi-test"; _exclude.VerticalAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(_exclude, "La scheda non viene mai scelta in automatico da Qualità rete, speed test, test cavo e mappa (resta selezionabile a mano). Salvato nella cartella dati; Windows non viene modificato.");
            _exclude.IsCheckedChanged += (_, _) => ToggleExclude();
            var stateBtns = new WrapPanel { Orientation = Orientation.Horizontal, Children = { _reactivate, _deactivate, _exclude }, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_stateBadge, Dock.Left); DockPanel.SetDock(stateBtns, Dock.Right);
            stateDock.Children.Add(_stateBadge); stateDock.Children.Add(stateBtns); stateDock.Children.Add(_stateHint);
            _stateBox = new Border { Child = stateDock, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 6, 0), Margin = new Thickness(0, 0, 0, 8), BorderBrush = Ui.Border, Background = Ui.BgInput };

            // Ordine logico del TAB = ordine dei figli: IPv4 (gruppo) → IP → maschera → gateway → DNS (gruppo) → DNS 1 → DNS 2 →
            // suffisso → MTU → metrica → alias → IPv6 → interfaccia → VLAN → Anteprima → Applica → … → Ripristina.
            var fields = new StackPanel
            {
                Name = "nk-campi", VerticalAlignment = VerticalAlignment.Top,
                Children =
                {
                    Ui.Row(ipLabel, ipGroup, AK("_IP", _ip), _ip, AK("_Maschera", _mask), _mask, AK("_Gateway", _gw), _gw),
                    Ui.Row(dnsLabel, dnsGroup, AK("_1", _dns1), _dns1, AK("_2", _dns2), _dns2, _setSuffix, _suffix),
                    Ui.Row(AK("MT_U", _mtu), _mtu, AK("Me_trica", _metricMode), _metricMode, _metric),
                    Ui.Row(AK("A_lias", _aliases), _aliases),
                    Ui.Row(AK("IPv_6", _ipv6), _ipv6, AK("Inter_faccia", _enabled), _enabled, _vlanBox),
                }
            };
            var right = new StackPanel
            {
                Width = 520, Margin = new Thickness(14, 0, 0, 0), Name = "nk-verifica",
                Children = { Ui.Label("Verifica in tempo reale", true), _checks, Ui.Label("Anteprima dei comandi (eseguiti come amministratore)", true), _preview }
            };
            var actions = Ui.Row(_previewBtn, _apply, _applyTemp, _tMin, Ui.Label("min", true), _restore, _keep); _actionsRow = actions;
            var profRow = Ui.Row(Ui.Label("Profili"), _profiles, Ui.Btn("Elimina", () => _ = DeleteProfile()), Ui.Label("   Salva come"), _pName, Ui.Btn("Salva come profilo", SaveProfile));
            var panelGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto,Auto") };
            void Put(Control c, int row, int col = 0, int colSpan = 1, int rowSpan = 1) { Grid.SetRow(c, row); Grid.SetColumn(c, col); Grid.SetColumnSpan(c, colSpan); Grid.SetRowSpan(c, rowSpan); panelGrid.Children.Add(c); }
            Put(_panelTitle, 0); Put(fields, 3); Put(actions, 4, 0, 2); Put(_stateBox, 1); Put(presets, 2); Put(_tState, 5, 0, 2); Put(profRow, 6, 0, 2); Put(right, 0, 1, 1, 4);
            // alpha12: pannello stretto → verifica e anteprima sotto i campi invece che a destra
            Ui.OnNarrow(panelGrid, 1100, narrow =>
            {
                if (narrow) { right.Width = double.NaN; right.Margin = new Thickness(0, 10, 0, 0); Grid.SetRow(right, 7); Grid.SetColumn(right, 0); Grid.SetColumnSpan(right, 2); Grid.SetRowSpan(right, 1); if (panelGrid.RowDefinitions.Count < 8) panelGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); }
                else { right.Width = 520; right.Margin = new Thickness(14, 0, 0, 0); Grid.SetRow(right, 0); Grid.SetColumn(right, 1); Grid.SetColumnSpan(right, 1); Grid.SetRowSpan(right, 4); }
            });
            _editable = new Panel(); // segnaposto: la sola lettura vale per campi e preset
            _editableParts = new Control[] { fields, presets };
            var panel = Ui.Card(panelGrid);

            var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,430") };
            var gridBorder = new Border { Child = _grid, BorderBrush = Ui.Border, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 0) };
            var infoCard = new Border { Child = _info }; Grid.SetColumn(infoCard, 1);
            topGrid.Children.Add(gridBorder); topGrid.Children.Add(infoCard);
            Ui.OnNarrow(topGrid, 1000, narrow =>
            {
                topGrid.ColumnDefinitions = new ColumnDefinitions(narrow ? "*" : "*,430"); topGrid.RowDefinitions = new RowDefinitions(narrow ? "Auto,Auto" : "Auto");
                Grid.SetColumn(infoCard, narrow ? 0 : 1); Grid.SetRow(infoCard, narrow ? 1 : 0); gridBorder.Margin = new Thickness(0, 0, narrow ? 0 : 10, narrow ? 10 : 0);
            });

            var content = new StackPanel
            {
                Children =
                {
                    Ui.Title("Scheda di rete"),
                    Ui.Row(Ui.Btn("Aggiorna", ReloadNics), IpPropsBtn(), Ui.Btn("Rinnova DHCP", () => _ = Renew()), Ui.Btn("Svuota cache DNS", () => _ = Flush()),
                        cfg.IsAvailable || Mockup ? Ui.Label($"Modifiche tramite {(Mockup ? "netsh e PowerShell (Windows), con richiesta UAC" : cfg.BackendName)}: Windows chiede la conferma amministratore a ogni applicazione.", true)
                                        : new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Modifica della scheda non disponibile su {_ctx.Os.Name} in questa versione: anteprima e profili sì, applicazione no.", Foreground = Ui.Warn, Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center }),
                    BuildTiles(), topGrid, Section("Configurazione rapida"), panel, Ui.Label("Esito dei comandi", true), _log, _op,
                }
            };
            foreach (var t in new[] { _ip, _mask, _gw, _dns1, _dns2, _suffix }) Keys.Field(t, () => t.Text, v => t.Text = (string?)v, PreviewNow);
            Keys.Field(_aliases, () => _aliases.Text, v => _aliases.Text = (string?)v, PreviewNow, enterIsNewLine: true);
            foreach (var n in new[] { _mtu, _metric, _vlan, _tMin }) Keys.Field(n, () => n.Value, v => n.Value = (decimal?)v, PreviewNow);
            foreach (var c in new[] { _metricMode, _ipv6, _enabled }) Keys.Field(c, () => c.SelectedIndex, v => c.SelectedIndex = (int)(v ?? 0), PreviewNow);
            content.Styles.Add(Keys.FocusStyle());
            ReloadNics();
#if !MOCKUP
            // aggiornamento in tempo reale: eventi NetworkChange + controllo leggero ogni 3 s (impronta locale) e stato completo
            // (Get-NetAdapter, che vede anche le schede disattivate) al massimo ogni 15 s mentre la vista è aperta
            NetworkChange.NetworkAddressChanged += (o, e) => Dispatcher.UIThread.Post(() => _ = ReloadAsync(true));
            NetworkChange.NetworkAvailabilityChanged += (o, e) => Dispatcher.UIThread.Post(() => _ = ReloadAsync(true));
            _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _poll.Tick += (o, e) =>
            {
                var sig = NetInfo.Signature();
                var visible = TopLevel.GetTopLevel(_grid) != null;
                if (sig != _sig || (visible && _ctx.Os.Nic.IsAvailable && (DateTime.Now - _lastPs).TotalSeconds >= 15)) { _sig = sig; _ = ReloadAsync(true); }
            };
            _sig = NetInfo.Signature(); _poll.Start();
#endif
            return new ScrollViewer { Content = new Border { Padding = new Thickness(12), Child = content } };
        }

        /// <summary>Voci «Copia» della scheda selezionata: nome, descrizione, IP, MAC, gateway, DNS, riga con tabulazioni e tutte le schede.</summary>
        internal static List<(string label, string value)> CopyItems(NicRow r, IEnumerable<NicRow> all)
        {
            string Gw(NicRow x) { try { return x.Nic != null ? NetInfo.OwnGateway(x.Nic)?.ToString() ?? "" : x.Current.Gateway; } catch { return ""; } }
            string Dns(NicRow x) { try { return x.Nic != null ? string.Join(", ", x.Nic.GetIPProperties().DnsAddresses.Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.ToString())) : (x.Current.Dns1 + (x.Current.Dns2.Length > 0 ? ", " + x.Current.Dns2 : "")).Trim(' ', ','); } catch { return ""; } }
            string Row(NicRow x) => string.Join("\t", x.Nome, x.Descrizione, x.Stato, x.Velocita, x.Mac, x.Ipv4, Gw(x), Dns(x));
            var ip = string.Join(", ", r.Ips.Select(Ipv4Subnet.ToIp));
            return new List<(string, string)>
            {
                ("Copia nome: " + r.Nome, r.Nome), ("Copia descrizione", r.Descrizione), ("Copia IP: " + ip, ip), ("Copia IP/prefisso", r.Ipv4), ("Copia MAC: " + r.Mac, r.Mac),
                ("Copia gateway: " + Gw(r), Gw(r)), ("Copia DNS: " + Dns(r), Dns(r)), ("Copia riga (tabulazioni)", Row(r)),
                ("Copia tutte le schede (tabella)", string.Join("\n", new[] { string.Join("\t", "Nome", "Descrizione", "Stato", "Velocità", "MAC", "IPv4", "Gateway", "DNS") }.Concat(all.Select(Row)))),
            };
        }
        private NicRow? Selected => _grid.SelectedItem as NicRow;

        /// <summary>Etichetta con tasto di accesso (Alt+lettera sottolineata) che porta il focus sul controllo.</summary>
        private static Label AK(string text, Control target) =>
            new Label { Content = text, Target = target, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(0), Focusable = false, IsTabStop = false };

        /// <summary>Anteprima (pulsante o Invio in un campo): ricalcola verifiche e comandi, non applica nulla.</summary>
        private void PreviewNow()
        {
            ExpandCidr(); Changed();
            var n = _valid ? _preview.Text?.Split('\n').Count(l => l.StartsWith("netsh") || l.StartsWith("powershell") || l.StartsWith("networksetup") || l.StartsWith("nmcli") || l.StartsWith("ip ")) ?? 0 : 0;
            _preview.BorderBrush = Ui.Lime; _preview.BorderThickness = new Thickness(2);
            DispatcherTimer.RunOnce(() => { _preview.ClearValue(TextBox.BorderBrushProperty); _preview.ClearValue(TextBox.BorderThicknessProperty); }, TimeSpan.FromSeconds(1.5));
            _ctx.Status(_valid ? $"Anteprima aggiornata: {n} comandi. Nulla è stato applicato (\"Applica\" li esegue con UAC)." : "Anteprima: correggere gli errori indicati nella verifica.");
            PreviewCount++;
        }

        /// <summary>Per i test: quante volte è stata calcolata l'anteprima da tastiera o pulsante.</summary>
        internal int PreviewCount { get; private set; }
        /// <summary>Solo test dell'interfaccia (UiTests): abilita i pulsanti come su Windows senza schede reali. Mai impostato dal programma.</summary>
        internal static bool TestCanApply;
        internal int ApplyRequests { get; private set; }
#if MOCKUP
        private const bool Mockup = true;
#else
        private const bool Mockup = false;
#endif

        private void ReloadNics() => _ = ReloadAsync(false);

        /// <summary>Elenco unito: System.Net.NetworkInformation (IP, DNS, gateway) + Get-NetAdapter (anche schede disattivate, cavo, NCSI).</summary>
        private static List<NicRow> BuildRows(List<NicAdapterState>? ps, bool showMacSystem = false)
        {
            var rows = new List<NicRow>();
            foreach (var n in NetInfo.List())
            {
                try { rows.Add(NicRow.From(n.Nic, ps?.FirstOrDefault(a => a.Name == n.Nic.Name))); } catch { }
            }
            if (ps != null)
                foreach (var a in ps.Where(a => rows.All(r => r.Nome != a.Name)))
                {
                    var st = NicState.Classify(a.AdminEnabled, a.Status, a.MediaConnected, false, Array.Empty<uint>(), a.Connectivity);
                    if (NicState.IsReadOnly(st)) rows.Add(NicRow.FromAdapter(a));
                }
            if (OperatingSystem.IsMacOS() && !showMacSystem)
                rows = rows.Where(r => !ISinapsiNetworking.Net.NicSelect.IsMacSystemInterface(r.Nome)).ToList();
            return rows.OrderBy(r => NicState.IsReadOnly(r.State) ? 1 : 0).ThenBy(r => ISinapsiNetworking.Net.NicSelect.InterfacePriority(r.Nome, r.Descrizione)).ThenBy(r => r.Up ? 0 : 1).ThenBy(r => r.Nome).ToList();
        }

        private static string Key(IEnumerable<NicRow> rows) => string.Join(";", rows.Select(r => $"{r.Nome}|{r.Stato}|{r.Velocita}|{r.Ipv4}|{r.Mac}|{r.HasGateway}"));

        private async Task ReloadAsync(bool auto)
        {
            if (_reloading || _frozen) return;
            _reloading = true;
            try
            {
                List<NicAdapterState>? ps = null;
                if (_ctx.Os.Nic.IsAvailable) { ps = await _ctx.Os.Nic.GetAdapterStatesAsync(); _lastPs = DateTime.Now; }
                if (_frozen) return;
                var rows = BuildRows(ps, _showSysIfaces?.IsChecked == true);
                Notify(rows);
                _addresses = NetInfo.AllAddresses();
                if (auto && Key(rows) == Key(_rows)) { if (Selected is NicRow sr && rows.FirstOrDefault(x => x.Nome == sr.Nome) is NicRow nr) { sr.Nic = nr.Nic; sr.Info = nr.Info; sr.Current = nr.Current; sr.Ips = nr.Ips; } return; }
                var cur = Selected?.Nome;
                _keepForm = auto && cur != null && rows.Any(r => r.Nome == cur);
                _rows.Clear();
                foreach (var r in rows) _rows.Add(r);
                _grid.SelectedItem = _rows.FirstOrDefault(r => r.Nome == cur) ?? _rows.FirstOrDefault();
                if (_grid.SelectedItem != null) _grid.ScrollIntoView(_grid.SelectedItem, null);
                if (!auto) _ = ReadVlansAsync();
                if (_rows.Count == 0) { _info.Text = "Nessuna interfaccia di rete utilizzabile trovata.\nSe una scheda è disattivata e non compare, riattivarla da Impostazioni › Connessioni di rete."; _panelTitle.Text = "Nessuna scheda selezionata"; }
            }
            catch (Exception ex)
            {
                Diag.Write("Scheda di rete: aggiornamento elenco", ex);
                if (!auto) _info.Text = $"Elenco delle schede non leggibile: {ex.Message}\nDettagli in {Diag.FilePath}";
            }
            finally { _reloading = false; _keepForm = false; }
        }

        /// <summary>Notifica sulla barra di stato (e nell'esito) di ogni cambio di stato rispetto al controllo precedente.</summary>
        private void Notify(List<NicRow> rows)
        {
            var now = rows.GroupBy(r => r.Nome).ToDictionary(g => g.Key, g => g.First().State);
            if (_lastStates.Count > 0)
            {
                var msgs = new List<(string text, bool warn)>();
                foreach (var r in rows)
                    if (_lastStates.TryGetValue(r.Nome, out var old) && old != r.State) msgs.Add((NicState.ChangeMessage(r.Nome, old, r.State), r.State != NicLinkState.Active));
                    else if (!_lastStates.ContainsKey(r.Nome)) msgs.Add(($"Nuova scheda \"{r.Nome}\": {NicState.Label(r.State)}", false));
                foreach (var gone in _lastStates.Keys.Where(k => !now.ContainsKey(k))) msgs.Add(($"⚠ Scheda \"{gone}\" non più presente", true));
                foreach (var m in msgs) { Log(m.text); FileLog.Write(m.text); }
                if (msgs.Count > 0) _ctx.Notify(msgs.Count == 1 ? msgs[0].text : msgs[^1].text + $"  (+{msgs.Count - 1} altri cambi, vedere l'esito)", msgs.Any(m => m.warn));
            }
            _lastStates = now;
        }

        private void UpdateStateUi(NicRow r)
        {
            var (_, _, hex) = NicState.Badge(r.State);
            _stateBadge.Child = NicBadge.Make(r.State, 14, symbol: false);
            var ro = NicState.IsReadOnly(r.State);
            var cand = new NicCandidate { Name = r.Nome, Description = r.Descrizione, Id = r.Nic?.Id ?? "" };
            var userOff = NicRegistry.Load(AppPaths.Data).Any(e => e.Reason == "utente" && (e.Name == r.Nome || (cand.Id.Length > 0 && e.Guid == cand.Id)));
            var svc = NicRegistry.ServiceHint(cand);
            _stateHint.Text = NicState.Hint(r.State) + (r.HasGateway && !ro ? "  È la scheda con il gateway predefinito." : "") +
                (userOff && r.State == NicLinkState.Disabled ? "  Disattivata con «Disattiva scheda in Windows»: resta spenta finché non si riattiva (networKING non la riattiva mai da solo)." : "") +
                (userOff && r.State != NicLinkState.Disabled && svc.Length > 0 ? "  ⚠ Era stata disattivata, ma risulta di nuovo attiva: la riattiva il servizio ZeroTier One (vedi suggerimento), non networKING." : "");
            ToolTip.SetTip(_stateHint, svc.Length > 0 ? svc : null);
            _exFill = true; _exclude.IsChecked = NicSelect.IsExcluded(cand); _exFill = false;
            _stateBox.BorderBrush = new SolidColorBrush(Color.Parse(hex));
            _reactivate.IsVisible = r.State == NicLinkState.Disabled;
            _deactivate.IsVisible = !ro;
            foreach (var part in _editableParts) part.IsEnabled = !ro;
            _actionsRow.IsEnabled = !ro; _profiles.IsEnabled = !ro;
        }

        /// <summary>Solo per i mockup (build MOCKUP): schede inventate.</summary>
        internal void ShowSample(List<NicRow> rows, List<NicAddress> addresses, int select, NicProfile? edit, int? vlan)
        {
            _frozen = true; _lastStates = rows.GroupBy(r => r.Nome).ToDictionary(g => g.Key, g => g.First().State);
            _rows.Clear(); foreach (var r in rows) _rows.Add(r);
            _addresses = addresses;
            _grid.SelectedItem = _rows[select]; _grid.ScrollIntoView(_rows[select], null);
            if (edit == null) return;
            _vlanCurrent = vlan; _vlanBox.IsVisible = vlan.HasValue; _vlan.Value = vlan ?? 0; _vlanNote.Text = vlan.HasValue ? $"esposto dal driver (attuale {vlan})" : "";
            Load(edit); _pName.Text = edit.Name;
            _previous[rows[select].Nome] = rows[select].Current; _restore.IsEnabled = true;
        }

        private async Task OnSelected()
        {
            if (Selected is not NicRow r) return;
            _info.Text = r.Info;
            _panelTitle.Text = $"Scheda \"{r.Nome}\"  ·  {NicState.Badge(r.State).text}{(r.Velocita.Length > 0 ? " · " + r.Velocita : "")}";
            UpdateStateUi(r);
            if (_keepForm) { Changed(); return; } // aggiornamento automatico: non toccare ciò che si sta scrivendo
            Load(r.Current);
            _vlanBox.IsVisible = false; _vlanCurrent = null; _ipv6Current = null;
            if (r.Nic != null && _ctx.Os.Nic.IsAvailable)
            {
                var name = r.Nome;
                var vlan = await _ctx.Os.Nic.GetVlanIdAsync(name);
                var v6 = await _ctx.Os.Nic.GetIpv6EnabledAsync(name);
                if (Selected?.Nome != name) return;
                _vlanCurrent = vlan; _ipv6Current = v6;
                _vlanBox.IsVisible = vlan.HasValue;
                if (vlan.HasValue) { _loading = true; _vlan.Value = vlan.Value; _loading = false; _vlanNote.Text = $"esposto dal driver (attuale {vlan.Value})"; }
                Changed();
            }
        }

        private void Load(NicProfile p, bool keepExtras = false)
        {
            _loading = true;
            try
            {
                _ipStatic.IsChecked = !p.Dhcp; _ipDhcp.IsChecked = p.Dhcp;
                _ip.Text = p.Dhcp ? "" : p.Address; _mask.Text = p.Dhcp ? "" : p.Mask; _gw.Text = p.Dhcp ? "" : p.Gateway;
                _dnsDhcp.IsChecked = p.DnsDhcp; _dnsManual.IsChecked = !p.DnsDhcp; _dns1.Text = p.Dns1; _dns2.Text = p.Dns2;
                if (!keepExtras)
                {
                    _setSuffix.IsChecked = p.DnsSuffix != null && p.Name.StartsWith("Attuale") == false; _suffix.Text = p.DnsSuffix ?? "";
                    _mtu.Value = p.Name.StartsWith("Attuale") ? 0 : p.Mtu;
                    _metricMode.SelectedIndex = p.Metric == 0 ? 0 : p.Metric == -1 ? 1 : 2; if (p.Metric > 0) _metric.Value = p.Metric;
                    _ipv6.SelectedIndex = p.Ipv6 == null ? 0 : p.Ipv6 == true ? 1 : 2;
                    _enabled.SelectedIndex = p.Enabled == null ? 0 : p.Enabled == true ? 1 : 2;
                    if (p.VlanId.HasValue) _vlan.Value = p.VlanId.Value; else _vlan.Value = _vlanCurrent ?? 0;
                }
                _aliases.Text = string.Join("\n", p.AliasList);
            }
            finally { _loading = false; }
            Changed();
        }

        /// <summary>"192.168.1.250/24" nel campo IP: separa indirizzo e maschera.</summary>
        private void ExpandCidr()
        {
            var t = (_ip.Text ?? "").Trim();
            if (t.Contains('/') && NicProfile.TryParseAddress(t, "", out var ip, out var p, out _))
            { _loading = true; _ip.Text = Ipv4Subnet.ToIp(ip); _mask.Text = Ipv4Subnet.ToIp(Ipv4Subnet.PrefixToMask(p)); _loading = false; Changed(); }
        }

        private NicProfile FromForm()
        {
            var p = new NicProfile
            {
                Name = (_pName.Text ?? "").Trim(), Dhcp = _ipDhcp.IsChecked == true, Address = (_ip.Text ?? "").Trim(), Mask = (_mask.Text ?? "").Trim(), Gateway = (_gw.Text ?? "").Trim(),
                DnsDhcp = _dnsDhcp.IsChecked == true, Dns1 = (_dns1.Text ?? "").Trim(), Dns2 = (_dns2.Text ?? "").Trim(), Mtu = (int)(_mtu.Value ?? 0),
                DnsSuffix = _setSuffix.IsChecked == true ? (_suffix.Text ?? "").Trim() : null,
                Metric = _metricMode.SelectedIndex switch { 1 => -1, 2 => (int)(_metric.Value ?? 25), _ => 0 },
                Ipv6 = _ipv6.SelectedIndex switch { 1 => true, 2 => false, _ => (bool?)null },
                Enabled = _enabled.SelectedIndex switch { 1 => true, 2 => false, _ => (bool?)null },
                Aliases = (_aliases.Text ?? "").Split(new[] { '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList(),
            };
            if (_vlanBox.IsVisible && (int)(_vlan.Value ?? 0) != (_vlanCurrent ?? -1)) p.VlanId = (int)(_vlan.Value ?? 0);
            if (p.Address.Contains('/') && p.Mask.Length == 0) p.Mask = "";
            return p.Dhcp ? p : p.Normalized();
        }

        private void Changed()
        {
            if (_loading || _checks == null) return;
            bool st = _ipStatic.IsChecked == true;
            foreach (var c in new Control[] { _ip, _mask, _gw, _aliases }) c.IsEnabled = st;
            foreach (var c in new Control[] { _dns1, _dns2 }) c.IsEnabled = _dnsManual.IsChecked == true;
            _suffix.IsEnabled = _setSuffix.IsChecked == true;
            _metric.IsEnabled = _metricMode.SelectedIndex == 2;
            if (SelectedReadOnly)
            {
                _checks.Children.Clear();
                _checks.Children.Add(new TextBlock { Text = "○  " + NicState.Hint(Selected!.State), Foreground = Ui.Text, TextWrapping = TextWrapping.Wrap, FontSize = Ui.Fs(12) });
                _preview.Text = Selected!.State == NicLinkState.Disabled ? "Comando di \"Riattiva\" (eseguito come amministratore):\n" + NicState.AdminCommand(Selected!.Nome, true) : "(scheda non presente)";
                _apply.IsEnabled = _applyTemp.IsEnabled = false; _valid = false;
                return;
            }
            var p = FromForm(); if (p.Name.Length == 0) p.Name = "(senza nome)";
            var nic = Selected?.Nome ?? "Ethernet";
            var issues = NicCheck.Check(p, nic, _addresses);
            _checks.Children.Clear();
            foreach (var (lvl, text) in issues)
            {
                var (sym, br) = lvl switch { NicIssueLevel.Ok => ("✔", Ui.Lime), NicIssueLevel.Info => ("ℹ", Ui.TextDim), NicIssueLevel.Warning => ("⚠", Ui.Warn), _ => ("✖", (IBrush)new SolidColorBrush(Color.Parse("#F87171"))) };
                _checks.Children.Add(new TextBlock { Text = sym + "  " + text, Foreground = br, TextWrapping = TextWrapping.Wrap, FontSize = Ui.Fs(12) });
            }
            _valid = issues.All(i => i.level != NicIssueLevel.Error);
            try { _preview.Text = _valid ? string.Join("\n", p.BuildPlatformCommands(nic)) : "(correggere gli errori per vedere i comandi)"; }
            catch (Exception ex) { _preview.Text = ex.Message; _valid = false; }
#if MOCKUP
            var canApply = _valid; // solo immagini di esempio: pulsanti come su Windows
#else
            var canApply = _valid && ((_ctx.Os.Nic.IsAvailable && Selected?.Nic != null) || TestCanApply);
#endif
            _apply.IsEnabled = canApply; _applyTemp.IsEnabled = canApply && !TemporaryActive && !p.Dhcp;
        }

        private void SaveProfile()
        {
            var p = FromForm();
            if (p.Name.Length == 0) { _ = Dialogs.Show(_ctx.MainWindow, "Indicare il nome del profilo.", Brand.Name, warning: true); return; }
            var errs = p.Validate();
            if (errs.Count > 0) { _ = Dialogs.Show(_ctx.MainWindow, string.Join("\n", errs), Brand.Name, warning: true); return; }
            if (p.VlanId == null && _vlanBox.IsVisible) p.VlanId = null;
            var i = _ctx.Data.NicProfiles.FindIndex(x => x.Name.Equals(p.Name, StringComparison.CurrentCultureIgnoreCase));
            if (i >= 0) _ctx.Data.NicProfiles[i] = p; else _ctx.Data.NicProfiles.Add(p);
            _ctx.Save(); RefreshProfiles(p);
            _ctx.Status($"Profilo \"{p.Name}\" salvato");
        }

        private void RefreshProfiles(NicProfile? sel)
        {
            _profiles.ItemsSource = null; _profiles.ItemsSource = _ctx.Data.NicProfiles.OrderBy(x => x.Name).ToList();
            if (sel != null) _profiles.SelectedItem = ((IEnumerable<NicProfile>)_profiles.ItemsSource).FirstOrDefault(x => x.Name == sel.Name);
        }

        private async Task DeleteProfile()
        {
            if (_profiles.SelectedItem is not NicProfile p) return;
            if (await Dialogs.Show(_ctx.MainWindow, $"Eliminare il profilo \"{p.Name}\"?", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            _ctx.Data.NicProfiles.RemoveAll(x => x.Name == p.Name); _ctx.Save(); RefreshProfiles(null);
        }

        private void Log(string text) { _log.Text = $"[{DateTime.Now:HH:mm:ss}] {text.TrimEnd()}\n" + _log.Text; }

        /// <summary>Istantanea per "Ripristina precedente": IPv4/DNS/alias/MTU/suffisso più, se il profilo li cambia, IPv6, VLAN, metrica e stato.</summary>
        private NicProfile PreviousOf(NicRow r, NicProfile applying)
        {
            var prev = r.Nic != null ? NetInfo.Snapshot(r.Nic, "Precedente " + r.Nome) : r.Current;
            if (applying.Ipv6.HasValue && _ipv6Current.HasValue) prev.Ipv6 = _ipv6Current;
            if (applying.VlanId.HasValue && _vlanCurrent.HasValue) prev.VlanId = _vlanCurrent;
            if (applying.Metric != 0) prev.Metric = -1; // valore originale non leggibile in modo portabile: si torna alla metrica automatica
            if (applying.Enabled.HasValue) prev.Enabled = true;
            if (applying.DnsSuffix == null) prev.DnsSuffix = null;
            if (applying.Mtu == 0) prev.Mtu = 0;
            return prev;
        }

        /// <summary>Anteprima, conferma, istantanea della configurazione attuale, applicazione.</summary>
        private async Task<bool> Apply(NicProfile p, bool confirm, bool snapshot, string? nicName = null)
        {
            var cfg = _ctx.Os.Nic;
            var r = nicName != null ? _rows.FirstOrDefault(x => x.Nome == nicName) : Selected;
            if (r == null) return false;
            if (!cfg.IsAvailable) { await Dialogs.Show(_ctx.MainWindow, $"Modifica della scheda non disponibile su {_ctx.Os.Name} in questa versione.", Brand.Name); return false; }
            IReadOnlyList<string> cmds;
            try { cmds = cfg.Preview(r.Nome, p); }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, ex.Message, Brand.Name, warning: true); return false; }
            if (confirm && p.Enabled == false && !await ConfirmDisable(r, cmds)) return false;
            var warn = NicCheck.Check(p, r.Nome, _addresses).Where(i => i.level == NicIssueLevel.Warning).Select(i => "⚠ " + i.text).ToList();
            if (confirm && await Dialogs.Show(_ctx.MainWindow, $"Applicare \"{(p.Name.Length > 0 ? p.Name : p.Summary)}\" alla scheda \"{r.Nome}\"?\n\n" + (warn.Count > 0 ? string.Join("\n", warn) + "\n\n" : "") +
                "Comandi che verranno eseguiti come amministratore:\n\n" + string.Join("\n", cmds), Brand.Name, yesNo: true, defaultNo: false) != DlgResult.Yes) return false;
            if (snapshot) { _previous[r.Nome] = PreviousOf(r, p); _restore.IsEnabled = true; }
            _ctx.Status($"Applicazione a {r.Nome}...");
            var (ok, output) = await Tracked("Applica " + (p.Name.Length > 0 ? p.Name : p.Summary) + " → " + r.Nome, () => cfg.ApplyAsync(r.Nome, p));
            Log((ok ? "OK " : "ERRORE ") + (p.Name.Length > 0 ? p.Name : p.Summary) + " → " + r.Nome + "\n" + output);
            FileLog.Write($"Profilo {p.Name} su {r.Nome}: {(ok ? "ok" : "errore")}");
            _ctx.Status(ok ? $"Configurazione applicata a {r.Nome}" : "Applicazione non riuscita: vedere l'esito dei comandi");
            await Task.Delay(1500); ReloadNics();
            return ok;
        }

        /// <summary>Sessione Desktop remoto: Windows imposta SESSIONNAME a "RDP-Tcp#n" (in console vale "Console").</summary>
        private static bool RemoteSession => (Environment.GetEnvironmentVariable("SESSIONNAME") ?? "").StartsWith("RDP-", StringComparison.OrdinalIgnoreCase);

        private static string DisableWarning(NicRow r, List<string> reasons, IEnumerable<string> cmds) =>
            (reasons.Count > 0
                ? $"⚠ ATTENZIONE: la scheda \"{r.Nome}\" è IN USO:\n• " + string.Join("\n• ", reasons) +
                  "\n\nSe stai lavorando da remoto potresti non riuscire più a raggiungere questo host. Per riattivarla: \"Riattiva\" in questa vista oppure Impostazioni › Connessioni di rete.\n\n"
                : "") +
            $"Disattivare la scheda \"{r.Nome}\"?\n\nComandi eseguiti come amministratore:\n" + string.Join("\n", cmds);

        /// <summary>Avviso prima di disattivare la scheda in uso (gateway predefinito o sessione remota corrente); predefinito "No".</summary>
        private async Task<bool> ConfirmDisable(NicRow r, IEnumerable<string> cmds)
        {
            var reasons = NicState.InUseReasons(r.HasGateway, r.Ips, NetInfo.EstablishedTcp(), RemoteSession);
            return await Dialogs.Show(_ctx.MainWindow, DisableWarning(r, reasons, cmds), Brand.Name + (reasons.Count > 0 ? " · scheda in uso" : ""), yesNo: true, warning: reasons.Count > 0, defaultNo: true) == DlgResult.Yes;
        }

        /// <summary>Solo mockup: mostra l'avviso di disattivazione della scheda selezionata.</summary>
        internal void ShowDisableWarningSample(List<string> reasons)
        {
            if (Selected is not NicRow r) return;
            _ = Dialogs.Show(_ctx.MainWindow, DisableWarning(r, reasons, new[] { NicState.AdminCommand(r.Nome, false) }), Brand.Name + " · scheda in uso", yesNo: true, warning: true, defaultNo: true);
        }

        private void ToggleExclude()
        {
            if (_exFill || Selected is not NicRow r) return;
            var l = _ctx.Data.ExcludedNics ??= new List<string>(); var id = r.Nic?.Id ?? "";
            l.RemoveAll(x => x == r.Nome || (id.Length > 0 && x == id));
            if (_exclude.IsChecked == true) { l.Add(r.Nome); if (id.Length > 0) l.Add(id); }
            _ctx.Save(); FileLog.Write($"Scheda «{r.Nome}» {(_exclude.IsChecked == true ? "esclusa dai test" : "di nuovo usabile nei test")}");
            _ctx.Notify($"Scheda «{r.Nome}» {(_exclude.IsChecked == true ? "esclusa dai test (mai scelta in automatico)" : "di nuovo usabile nei test")}.", false);
        }

        private async Task SetAdmin(bool enable)
        {
            if (Selected is not NicRow r) return;
            var cfg = _ctx.Os.Nic;
            if (!cfg.IsAvailable) { await Dialogs.Show(_ctx.MainWindow, $"Non disponibile su {_ctx.Os.Name} in questa versione.", Brand.Name); return; }
            var cmd = NicState.AdminCommand(r.Nome, enable);
            if (enable)
            {
                if (await Dialogs.Show(_ctx.MainWindow, $"Riattivare la scheda \"{r.Nome}\"?\n\nComando eseguito come amministratore:\n{cmd}", Brand.Name, yesNo: true, defaultNo: false) != DlgResult.Yes) return;
            }
            else if (!await ConfirmDisable(r, new[] { cmd })) return;
            _ctx.Status((enable ? "Riattivazione di " : "Disattivazione di ") + r.Nome + "...");
            var (ok, output) = await Tracked((enable ? "Riattiva " : "Disattiva ") + r.Nome, () => cfg.SetAdminStateAsync(r.Nome, enable));
            // alpha14: registro schede spente: disattivata dall'utente = MAI riattivata in automatico all'avvio; riattivata = voce tolta
            try { if (ok && enable) NicRegistry.Remove(AppPaths.Data, r.Nic?.Id ?? "", r.Nome); else if (ok) NicRegistry.Add(AppPaths.Data, r.Nic?.Id ?? "", r.Nome, r.Descrizione, "utente"); } catch (Exception ex) { FileLog.Write("Registro schede spente: " + ex.Message); }
            Log((ok ? "OK " : "ERRORE ") + (enable ? "riattiva " : "disattiva ") + r.Nome + "\n" + output);
            FileLog.Write($"{(enable ? "Riattiva" : "Disattiva")} {r.Nome}: {(ok ? "ok" : "errore")}");
            if (!ok) _ctx.Notify($"⚠ {(enable ? "Riattivazione" : "Disattivazione")} di \"{r.Nome}\" non riuscita: vedere l'esito dei comandi", true);
            await Task.Delay(2500); await ReloadAsync(false);
        }

        private async Task ApplyForm()
        {
            ApplyRequests++;
            var p = FromForm();
            var errs = p.Validate().Where(e => !e.StartsWith("Nome del profilo")).ToList();
            if (errs.Count > 0) { await Dialogs.Show(_ctx.MainWindow, string.Join("\n", errs), Brand.Name, warning: true); return; }
            if (p.Name.Length == 0) p.Name = "Configurazione manuale";
            await Apply(p, true, true);
        }

        private async Task RestorePrevious()
        {
            if (Selected is not NicRow r || !_previous.TryGetValue(r.Nome, out var prev)) { await Dialogs.Show(_ctx.MainWindow, "Nessuna configurazione precedente salvata per questa scheda in questa sessione.", Brand.Name); return; }
            if (await Apply(prev, true, false)) { _previous.Remove(r.Nome); _restore.IsEnabled = _previous.Count > 0; StopTimer("Configurazione precedente ripristinata."); }
        }

        private async Task StartTemporary()
        {
            if (TemporaryActive) { await Dialogs.Show(_ctx.MainWindow, "Un IP temporaneo è già attivo.", Brand.Name); return; }
            if (Selected is not NicRow r) return;
            var p = FromForm(); if (p.Name.Length == 0) p.Name = "IP temporaneo";
            var errs = p.Validate().Where(e => !e.StartsWith("Nome del profilo")).ToList();
            if (errs.Count > 0) { await Dialogs.Show(_ctx.MainWindow, string.Join("\n", errs), Brand.Name, warning: true); return; }
            var minutes = (int)(_tMin.Value ?? 15);
            if (!await Apply(p, true, true)) return;
            _tempNic = r.Nome;
            _revertAt = DateTime.Now.AddMinutes(minutes);
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += async (o, e) =>
            {
                var left = _revertAt - DateTime.Now;
                if (left > TimeSpan.Zero) { _tState.Text = $"IP temporaneo {p.Address} attivo su \"{_tempNic}\": ritorno automatico tra {left:mm\\:ss}"; _tState.Foreground = Ui.Warn; return; }
                _timer?.Stop();
                await RevertTemporary();
            };
            _timer.Start();
            _keep.IsEnabled = true; Changed();
        }

        private async Task RevertTemporary()
        {
            if (_rows.Any(x => x.Nome == _tempNic) && _previous.TryGetValue(_tempNic, out var prev))
            {
                var ok = await Apply(prev, false, false, _tempNic);
                StopTimer(ok ? "Tempo scaduto: configurazione precedente ripristinata." : "Ripristino automatico NON riuscito: usare \"Ripristina precedente\".");
                if (ok) { _previous.Remove(_tempNic); _restore.IsEnabled = _previous.Count > 0; }
            }
            else StopTimer("Scheda non trovata: ripristino automatico non eseguito.");
        }

        /// <summary>Usata alla chiusura del programma se l'IP temporaneo è ancora attivo.</summary>
        public Task RevertNow() { _timer?.Stop(); return RevertTemporary(); }

        private void KeepTemporary() => StopTimer("Ritorno automatico annullato: l'IP temporaneo resta impostato (\"Ripristina precedente\" resta disponibile).");

        private void StopTimer(string msg)
        {
            _timer?.Stop(); _timer = null; _keep.IsEnabled = false;
            _tState.Text = msg; _tState.Foreground = Ui.TextDim;
            _ctx.Status(msg); Changed();
        }

        private async Task Renew()
        {
            if (Selected is not NicRow r) return;
            if (!_ctx.Os.Nic.IsAvailable) { await Dialogs.Show(_ctx.MainWindow, $"Non disponibile su {_ctx.Os.Name} in questa versione.", Brand.Name); return; }
            var (ok, output) = await Tracked("Rinnovo DHCP " + r.Nome, () => _ctx.Os.Nic.RenewDhcpAsync(r.Nome));
            Log((ok ? "OK rinnovo DHCP " : "ERRORE rinnovo DHCP ") + r.Nome + "\n" + output);
            await Task.Delay(1000); ReloadNics();
        }

        private async Task Flush()
        {
            if (!_ctx.Os.Nic.IsAvailable) { await Dialogs.Show(_ctx.MainWindow, $"Non disponibile su {_ctx.Os.Name} in questa versione.", Brand.Name); return; }
            var (_, fo) = await Tracked("Svuota cache DNS", async () => (true, await _ctx.Os.Nic.FlushDnsAsync()));
            Log(fo);
        }
    }
}
