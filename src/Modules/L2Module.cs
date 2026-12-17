// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// 16.11 (correzione del 15/12/2026) · CONFLITTI IP e VLAN. Voce propria nel menu, quindi visibile in Semplice ed Esperto.
    /// Conflitti: cattura ARP con pktmon (due MAC per lo stesso IP, anche nello stesso momento, con sonda ARP attiva) più il
    /// rilevamento di base dalla tabella ARP di Windows durante «Resta in ascolto». VLAN: schede locali (VlanID del driver),
    /// porta dello switch da LLDP/CDP (PVID/nativa, voce, nomi), frame marcati 802.1Q. Nessun dato inventato.
    /// </summary>
    internal sealed class L2Module : INkModule, IClosingModule
    {
        public string Id => "conflitti-vlan";
        public string Title => "CONFLITTI IP e VLAN";
        public int Order => 17;
        private NkContext _ctx = null!;
        public void Initialize(NkContext ctx) { _ctx = ctx; }
        public async Task OnClosingAsync()
        {
            _timer?.Stop(); _cts?.Cancel();
            if (_done is { } d && !d.Task.IsCompleted) { try { await d.Task.WaitAsync(TimeSpan.FromSeconds(20)); } catch { } }
            if (_active is { } a) { try { await Pktmon(false, a.etl, a.pcap).WaitAsync(TimeSpan.FromSeconds(15)); } catch { } _active = null; try { if (File.Exists(a.etl)) File.Delete(a.etl); } catch { } }
        }

        // stato (letto anche dai test)
        internal List<IpConflict> Conflicts = new List<IpConflict>();
        internal List<VisibleVlan> Vlans = new List<VisibleVlan>();
        internal List<(string nic, int vlan)> LocalVlans = new List<(string, int)>();
        internal List<string> LocalNoId = new List<string>();
        internal List<Neighbor> Neighbors = new List<Neighbor>();
        internal List<VlanScan.Tagged> Tagged = new List<VlanScan.Tagged>();
        internal ArpConflictScan.Result? Capture;
        internal int CaptureFrames, PriorityOnly, ProbeCount;
        internal string CaptureInfo = "";

        private Control _recheckRow = null!;
        internal StackPanel ConflictTable = null!, VlanTable = null!;
        internal TextBlock ConflictSummary = null!, VlanSummary = null!, CaptureState = null!;
        internal NumericUpDown Secs = null!; internal CheckBox ActiveProbe = null!;
        internal OperationBar Op = null!; internal Button CaptureBtn = null!, StopBtn = null!;

        // sostituzioni per i test
        internal Func<bool, string, string, Task<(bool ok, string output)>>? PktmonOverride; internal bool SkipConfirm; internal int TickMs = 1000;
        internal Func<IReadOnlyList<uint>, Task<int>>? ProbeOverride; internal Func<string, byte[]?>? ReadPcapOverride;
        /// <summary>16.11: conflitti già visti (restano in elenco anche se poi l'apparato non risponde) e controllo di risposta (ping o ARP).</summary>
        internal readonly SortedDictionary<uint, IpConflict> Known = new SortedDictionary<uint, IpConflict>();
        internal Func<uint, Task<bool>>? AliveOverride; internal bool Rechecking;
        private DispatcherTimer? _timer;
        private CancellationTokenSource? _cts; private (string etl, string pcap)? _active; private TaskCompletionSource? _done;

        private static readonly IBrush Head = new SolidColorBrush(Color.Parse("#6D28D9"));
        private static readonly IBrush RowBg = new SolidColorBrush(Color.Parse("#07080d"));

        public Control CreateView()
        {
            Secs = new NumericUpDown { Name = "l2-durata", Minimum = 20, Maximum = 300, Increment = 5, Value = 65, Width = 130, FormatString = "0" };
            ToolTip.SetTip(Secs, "Durata della cattura in secondi. 65 s copre un annuncio LLDP (ogni 30 s) e uno CDP (ogni 60 s).");
            ActiveProbe = Ui.Check("Sonda ARP attiva: interroga ogni IP della rete del PC, così rispondono tutti gli apparati con lo stesso IP", true); ActiveProbe.Name = "l2-sonda";
            CaptureBtn = Ui.Btn("Avvia cattura con pktmon", async () => await StartCaptureAsync(), true); CaptureBtn.Name = "l2-cattura";
            StopBtn = Ui.Btn("Interrompi (Esc)", () => Op.RequestCancel()); StopBtn.Name = "l2-interrompi"; StopBtn.IsEnabled = false;
            var open = Ui.Btn("Apri file di cattura (.pcap/.pcapng)…", async () =>
            {
                var f = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "File di cattura", FileTypeFilter = new[] { new FilePickerFileType("Cattura") { Patterns = new[] { "*.pcap", "*.pcapng", "*.cap" } } } });
                var p = f.FirstOrDefault()?.TryGetLocalPath(); if (p == null) return;
                try { LoadCapture(File.ReadAllBytes(p), "file " + Path.GetFileName(p)); } catch (Exception ex) { CaptureState.Text = "File non leggibile. " + SafeIo.Describe(ex, p, reading: true); }
            }); open.Name = "l2-apri";
            var arpBtn = Ui.Btn("Aggiorna dalla tabella ARP («Resta in ascolto»)", Refresh); arpBtn.Name = "l2-aggiorna-arp";
            ToolTip.SetTip(arpBtn, "Rilevamento di base senza amministratore: IP che hanno cambiato MAC mentre «Resta in ascolto» è attivo nella sezione Dispositivi.");
            var vlanBtn = Ui.Btn("Leggi le VLAN delle schede", async () => await ReadLocalVlansAsync()); vlanBtn.Name = "l2-vlan-schede";
            Op = new OperationBar(_ctx, "l2", "conflitti IP e VLAN") { Result = BuildReport };
            Op.Cancel = () => _cts?.Cancel(); Op.ShowStopButton = false;
            CaptureState = Note(""); CaptureState.Name = "l2-stato";
            ConflictSummary = Note(""); ConflictSummary.Name = "l2-conflitti-esito";
            VlanSummary = Note(""); VlanSummary.Name = "l2-vlan-esito";
            ConflictTable = new StackPanel { Name = "l2-conflitti" }; VlanTable = new StackPanel { Name = "l2-vlan" };
            Render();
            _ = ReadLocalVlansAsync();
            var reset = Ui.Btn("Azzera elenco", () => { Known.Clear(); Refresh(); }); reset.Name = "l2-azzera";
            ToolTip.SetTip(reset, "Toglie dall'elenco i conflitti già visti (per esempio dopo averli risolti). Non cancella nulla dalla rete.");
            var recheck = Ui.Btn("Ricontrolla ora", async () => await RecheckAsync()); recheck.Name = "l2-ricontrolla";
            ToolTip.SetTip(recheck, "Controllo leggero (ping o ARP) degli IP già in elenco: pallino verde = risponde, rosso = nessuna risposta. Si ripete da solo ogni 10 secondi.");
            _recheckRow = Ui.Row(recheck, reset);
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _timer.Tick += async (_, _) => { if (Known.Count > 0 && !Rechecking) await RecheckAsync(); };
            _timer.Start();
            return new ScrollViewer
            {
                Content = new StackPanel
                {
                    Margin = new Thickness(16),
                    Children =
                    {
                        Ui.TitleBox("CONFLITTI IP e VLAN"),
                        Ui.NoteBox("Una sola cattura passiva con «pktmon», lo strumento di sistema Microsoft già usato per LLDP/CDP (Windows 10 versione 2004 o successiva, serve l'amministratore, nessun Npcap): legge i pacchetti ARP per trovare due MAC che rispondono per lo stesso IP, gli annunci LLDP/CDP dello switch e i frame marcati 802.1Q. Senza cattura restano il controllo dalla tabella ARP di Windows e la VLAN letta dal driver delle schede."),
                        Ui.Card(new StackPanel { Children = { Sub("Cattura di livello 2"), Ui.Row(Ui.Label("Durata (s)"), Secs, CaptureBtn, StopBtn), ActiveProbe, Ui.Row(open), Op, Ui.Boxed(CaptureState) } }),
                        Ui.Card(new StackPanel { Children = { Sub("Conflitti di IP"), Ui.Row(arpBtn), _recheckRow, Ui.Boxed(ConflictSummary), ConflictTable, Ui.NoteBox(ArpConflictScan.Limits, true) } }),
                        Ui.Card(new StackPanel { Children = { Sub("VLAN presenti (visibili da questo PC)"), Ui.Row(vlanBtn), Ui.Boxed(VlanSummary), VlanTable, Ui.NoteBox(VlanScan.Limits, true) } }),
                        CalcModule.Footer(),
                    }
                }
            };
        }

        private static TextBlock Sub(string t) => new TextBlock { Text = t, Foreground = Ui.Lime, FontSize = Ui.Fs(15), FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 6) };
        private static TextBlock Note(string t) => new TextBlock { Text = t, Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify, Margin = new Thickness(0, 0, 0, 8) };

        /// <summary>Unisce le fonti e ridisegna le due tabelle.</summary>
        internal void Refresh()
        {
            var table = new List<(uint, List<string>)>();
            try
            {
                var dm = _ctx.Modules.OfType<DevicesModule>().FirstOrDefault();
                if (dm?.Watch != null) table.AddRange(dm.Watch.Conflicts());
            }
            catch { }
            var now = DateTime.Now;
            Conflicts = ArpConflictScan.Merge(Known.Values.ToList(), Capture?.Conflicts ?? new List<IpConflict>(), ArpConflictScan.FromArpTable(table));
            foreach (var c in Conflicts) { c.FirstSeen ??= now; Known[c.Ip] = c; }
            Vlans = VlanScan.Build(LocalVlans, Neighbors, Tagged);
            Render();
            if (Known.Count > 0 && !Rechecking && Conflicts.Any(c => c.Alive == null)) _ = RecheckAsync();
        }

        internal void Render()
        {
            if (ConflictTable == null) return;
            var nC = Conflicts.Count(c => c.Kind == "conflitto"); var nV = Conflicts.Count - nC;
            ConflictSummary.Text = Conflicts.Count == 0
                ? (Capture != null ? $"✔ Nessun conflitto di IP: {Capture.ArpFrames} pacchetti ARP letti, {Capture.Seen.Count} IP con un solo MAC." : "Nessun conflitto rilevato finora. Per vedere due MAC nello stesso momento avviare la cattura; per il controllo di base attivare «Resta in ascolto» in Dispositivi.")
                : $"⚠ {nC} " + (nC == 1 ? "conflitto" : "conflitti") + " di IP" + (nV > 0 ? $" e {nV} da verificare" : "") + (Capture != null ? $" · {Capture.ArpFrames} pacchetti ARP letti" : "");
            ConflictSummary.Foreground = Conflicts.Count == 0 ? (Capture != null ? Ui.Lime : Ui.TextDim) : Ui.Warn;
            ConflictTable.Children.Clear();
            if (Conflicts.Count > 0)
                ConflictTable.Children.Add(Table(new[] { ("IP", 125.0), ("Stato", 150.0), ("MAC coinvolti", 240.0), ("Esito", 105.0), ("Origine del dato", 200.0), ("Dettaglio", 380.0) },
                    Conflicts.Select(c => (new[] { c.IpText, "\u25CF" + (c.Alive == null ? "N" : c.Alive == true ? "G" : "R") + c.StateText + (c.Alive == false && c.LastAlive.HasValue ? "\nultima risposta " + c.LastAlive.Value.ToString("HH:mm:ss") : ""), string.Join("\n", c.Macs.Select(m => m + Vendor(m))), c.Kind, c.OriginText, c.Detail }, c.Kind == "conflitto" ? Ui.Warn : Ui.Text))));
            var noId = LocalNoId.Count > 0 ? " Schede VLAN senza ID esposto dal driver: " + string.Join(", ", LocalNoId) + "." : "";
            VlanSummary.Text = (Vlans.Count == 0 ? "Nessuna VLAN visibile finora (nessun VlanID dalle schede, nessun annuncio LLDP/CDP, nessun frame marcato letto)." : $"{Vlans.Count} VLAN visibili da questo PC.") + noId;
            VlanSummary.Foreground = Vlans.Count > 0 ? Ui.Lime : Ui.TextDim;
            VlanTable.Children.Clear();
            if (Vlans.Count > 0)
                VlanTable.Children.Add(Table(new[] { ("VLAN", 80.0), ("Nome", 150.0), ("Origine", 330.0), ("Dettaglio", 520.0) },
                    Vlans.Select(v => (new[] { v.Id.ToString(), v.Name.Length > 0 ? v.Name : "—", string.Join("\n", v.Origins), string.Join("\n", v.Details) }, Ui.Text))));
            CaptureState.Text = CaptureInfo;
        }

        private string Vendor(string mac) { try { var v = _ctx.Oui.Lookup(mac); return string.IsNullOrEmpty(v) ? "" : "\n" + v; } catch { return ""; } }

        private static Control Table((string h, double w)[] cols, IEnumerable<(string[] cells, IBrush fg)> rows)
        {
            var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var c in cols) g.ColumnDefinitions.Add(new ColumnDefinition(c.w, GridUnitType.Pixel));
            int r = 0;
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int i = 0; i < cols.Length; i++) { var b = Cell(cols[i].h, Brushes.White, Head, true); Grid.SetColumn(b, i); Grid.SetRow(b, 0); g.Children.Add(b); }
            foreach (var (cells, fg) in rows)
            {
                r++; g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                for (int i = 0; i < cols.Length && i < cells.Length; i++) { var b = Cell(cells[i], i == 0 ? Ui.Lime : fg, RowBg, false); Grid.SetColumn(b, i); Grid.SetRow(b, r); g.Children.Add(b); }
            }
            return new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = g };
        }
        private static readonly IBrush DotGreen = new SolidColorBrush(Color.Parse("#22C55E")), DotRed = new SolidColorBrush(Color.Parse("#EF4444")), DotGrey = new SolidColorBrush(Color.Parse("#94A3B8"));
        /// <summary>Cella di stato: pallino verde (risponde), rosso (nessuna risposta) o grigio (in verifica) seguito dal testo.</summary>
        private static Border StateCell(string t, IBrush bg)
        {
            var dot = t[1] == 'G' ? DotGreen : t[1] == 'R' ? DotRed : DotGrey; var text = t.Substring(2);
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = Ui.Fs(12), Foreground = Ui.Text, FontWeight = FontWeight.SemiBold, Name = "l2-stato-" + (t[1] == 'G' ? "ok" : t[1] == 'R' ? "nessuna-risposta" : "verifica") };
            tb.Inlines!.Add(new Avalonia.Controls.Documents.Run("\u25CF ") { Foreground = dot, FontSize = Ui.Fs(16) });
            tb.Inlines.Add(new Avalonia.Controls.Documents.Run(text));
            return new Border { Background = bg, BorderBrush = Ui.Border, BorderThickness = new Thickness(0.5), Padding = new Thickness(6, 4), Child = tb };
        }
        private static Border Cell(string t, IBrush fg, IBrush bg, bool head) => t.Length > 2 && t[0] == '\u25CF' && !head ? StateCell(t, bg) : new Border
        {
            Background = bg, BorderBrush = Ui.Border, BorderThickness = new Thickness(0.5), Padding = new Thickness(6, 4),
            Child = new TextBlock { Text = t, Foreground = fg, TextWrapping = TextWrapping.Wrap, TextAlignment = head ? TextAlignment.Left : TextAlignment.Justify, FontWeight = head ? FontWeight.SemiBold : FontWeight.Normal, FontSize = Ui.Fs(12) },
        };

        /// <summary>Analizza una cattura (pktmon o file): ARP, LLDP/CDP, 802.1Q.</summary>
        internal void LoadCapture(byte[] data, string from)
        {
            var frames = L2Capture.Read(data);
            Capture = ArpConflictScan.Analyze(frames);
            var nb = Discovery.FromCapture(data); if (nb.Count > 0) Neighbors = nb;
            var (tags, prio, total) = VlanScan.TaggedFrames(frames); Tagged = tags; PriorityOnly = prio; CaptureFrames = total;
            CaptureInfo = $"Cattura analizzata ({from}): frame: {total} · ARP: {Capture.ArpFrames} · vicini LLDP/CDP: {nb.Count} · frame marcati 802.1Q: {tags.Sum(t => t.Frames)}" + (prio > 0 ? $" · con tag di sola priorità (VLAN 0): {prio}" : "") + (ProbeCount > 0 ? $" · sonda ARP su {ProbeCount} IP" : "") + ".";
            Refresh();
        }

        /// <summary>VLAN delle schede locali: VlanID del driver (WMI, sola lettura) e schede VLAN senza ID esposto.</summary>
        internal async Task ReadLocalVlansAsync()
        {
            var found = new List<(string, int)>(); var noId = new List<string>();
            try
            {
                foreach (var kv in NicModule.VlanByNic) if (kv.Value is int v && v > 0) found.Add((kv.Key, v));
                if (_ctx.Os.Nic.IsAvailable)
                    foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                    {
                        int? id = null; try { id = await _ctx.Os.Nic.GetVlanIdAsync(n.Name); } catch { }
                        if (id is int v && v > 0) { if (!found.Any(x => x.Item1 == n.Name)) found.Add((n.Name, v)); }
                        else if ((n.Name + " " + n.Description).IndexOf("vlan", StringComparison.OrdinalIgnoreCase) >= 0) noId.Add(n.Name);
                    }
            }
            catch (Exception ex) { Diag.Write("CONFLITTI IP e VLAN: lettura VLAN schede", ex); }
            Dispatcher.UIThread.Post(() => { LocalVlans = found; LocalNoId = noId; Refresh(); });
        }

        /// <summary>Test e schermate: imposta le schede locali senza leggere il sistema.</summary>
        internal void SetLocalForTest(IEnumerable<(string, int)> v, IEnumerable<string>? noId = null) { LocalVlans = v.ToList(); LocalNoId = noId?.ToList() ?? new List<string>(); Refresh(); }

        private Task<(bool ok, string output)> Pktmon(bool start, string etl, string pcap) =>
            PktmonOverride != null ? PktmonOverride(start, etl, pcap) : start ? _ctx.Os.Maintenance.PktmonL2Async(etl) : _ctx.Os.Maintenance.PktmonAsync(false, etl, pcap);

        /// <summary>16.11: controllo leggero di un IP già in elenco: ping (eco ICMP, 1 s) e, se non risponde, risoluzione ARP. Nessun Npcap.</summary>
        private async Task<bool> IsAliveAsync(uint ip, bool flushed)
        {
            if (AliveOverride != null) return await AliveOverride(ip);
            try
            {
                using var p = new Ping(); var r = await p.SendPingAsync(new System.Net.IPAddress(new[] { (byte)(ip >> 24), (byte)(ip >> 16), (byte)(ip >> 8), (byte)ip }), 1000);
                if (r.Status == IPStatus.Success) return true;
            }
            catch { }
            try { if (_ctx.Os.Arp.IsAvailable) return !string.IsNullOrEmpty(await Task.Run(() => _ctx.Os.Arp.Resolve(ip))); } catch { }
            return false;
        }

        /// <summary>16.11: aggiorna lo stato (OK / nessuna risposta) di tutti gli IP già visti in conflitto. Gli elementi restano in elenco in ogni caso.</summary>
        internal async Task RecheckAsync()
        {
            if (Rechecking || Known.Count == 0) return;
            Rechecking = true;
            try
            {
                var ips = Known.Keys.ToList();
                bool flushed = false;
                if (AliveOverride == null) try { if (_ctx.Os.Maintenance.IsAvailable) { await _ctx.Os.Maintenance.FlushArpAsync(); flushed = true; } } catch { }
                foreach (var ip in ips)
                {
                    bool alive = await IsAliveAsync(ip, flushed); var now = DateTime.Now;
                    if (Known.TryGetValue(ip, out var c)) { c.Alive = alive; c.Checked = now; if (alive) c.LastAlive = now; }
                }
            }
            finally { Rechecking = false; }
            foreach (var c in Conflicts) if (Known.TryGetValue(c.Ip, out var k)) { c.Alive = k.Alive; c.Checked = k.Checked; c.LastAlive = k.LastAlive; }
            Render();
        }

        /// <summary>IP da interrogare con la sonda: rete IPv4 della scheda principale (fino a /22) più i dispositivi della scansione.</summary>
        internal List<uint> ProbeTargets()
        {
            var set = new SortedSet<uint>();
            try
            {
                var nic = CalcModule.SafePick();
                if (nic != null && nic.Ip != 0 && nic.Mask != 0)
                {
                    uint net = nic.Ip & nic.Mask, bc = net | ~nic.Mask;
                    if (bc - net <= 1024) for (uint ip = net + 1; ip < bc; ip++) if (ip != nic.Ip) set.Add(ip);
                }
                var dm = _ctx.Modules.OfType<DevicesModule>().FirstOrDefault();
                if (dm != null) foreach (var h in dm.AllHosts) if (set.Count < 4096) set.Add(h.Ip);
            }
            catch { }
            return set.ToList();
        }

        private async Task<int> ProbeAsync(IReadOnlyList<uint> targets, CancellationToken ct)
        {
            if (ProbeOverride != null) return await ProbeOverride(targets);
            if (targets.Count == 0 || !_ctx.Os.Arp.IsAvailable) return 0;
            try { if (_ctx.Os.Maintenance.IsAvailable) await _ctx.Os.Maintenance.FlushArpAsync(); } catch { }   // senza cache ogni SendARP esce davvero in rete
            using var sem = new SemaphoreSlim(32); int n = 0;
            await Task.WhenAll(targets.Select(async ip =>
            {
                try { await sem.WaitAsync(ct); } catch { return; }
                try { await Task.Run(() => _ctx.Os.Arp.Resolve(ip)); Interlocked.Increment(ref n); } catch { } finally { sem.Release(); }
            }));
            return n;
        }

        internal async Task StartCaptureAsync()
        {
            if (!OperatingSystem.IsWindows() && PktmonOverride == null) { await Dialogs.Show(_ctx.MainWindow, Discovery.NoCaptureText, Title); return; }
            var secs = (int)(Secs.Value ?? 65);
            var dir = SafeIo.EnsureDir(Path.Combine(_ctx.ExportDir, "Catture"));
            var etl = Path.Combine(dir, "l2-" + SafeIo.Stamp(DateTime.Now, true) + ".etl"); var pcap = Path.ChangeExtension(etl, ".pcapng");
            if (!SkipConfirm && await Dialogs.Show(_ctx.MainWindow, $"Cattura per {secs} s con lo strumento di sistema Microsoft «pktmon» (nessun driver di terze parti) dei pacchetti ARP, LLDP/CDP e dei frame marcati 802.1Q." + (ActiveProbe.IsChecked == true ? " La sonda ARP attiva svuota la cache ARP di Windows (si ricostruisce da sola) e interroga ogni IP della rete del PC." : "") + "\n\n" + string.Join("\n", Discovery.PktmonL2Commands(etl, pcap)) + "\n\nAvviare?", Title, yesNo: true, defaultNo: false) != DlgResult.Yes) return;
            await RunCaptureAsync(secs, etl, pcap);
        }

        internal async Task RunCaptureAsync(int secs, string etl, string pcap)
        {
            _cts?.Cancel(); var cts = _cts = new CancellationTokenSource(); var done = _done = new TaskCompletionSource();
            CaptureBtn.IsEnabled = false; StopBtn.IsEnabled = true; Op.ClearExport(); Op.Start($"cattura in corso ({secs} s)");
            bool started = false, stopped = false; ProbeCount = 0;
            try
            {
                var (ok1, o1) = await Pktmon(true, etl, pcap);
                if (!ok1) throw new InvalidOperationException(o1.Contains("riconosciuto") || o1.Contains("not recognized") || o1.Length == 0 ? "pktmon non disponibile su questo Windows." : o1.Trim());
                started = true; _active = (etl, pcap);
                Task<int>? probe = ActiveProbe.IsChecked == true ? ProbeAsync(ProbeTargets(), cts.Token) : null;
                for (int i = 0; i < secs && !cts.IsCancellationRequested; i++)
                {
                    try { await Task.Delay(TickMs, cts.Token); } catch (OperationCanceledException) { break; }
                    Op.Report(95.0 * (i + 1) / secs, $"cattura: {secs - i - 1} s");
                }
                if (probe != null) { try { ProbeCount = await probe.WaitAsync(TimeSpan.FromSeconds(10)); } catch { } }
                bool interrupted = cts.IsCancellationRequested;
                Op.Report(Op.Percent, "arresto di pktmon e lettura dei frame");
                var (ok2, o2) = await Pktmon(false, etl, pcap); stopped = true; _active = null;
                var data = ReadPcapOverride != null ? ReadPcapOverride(pcap) : File.Exists(pcap) ? File.ReadAllBytes(pcap) : null;
                if (data == null) throw new InvalidOperationException("pktmon non ha prodotto il file di cattura. " + o2.Trim());
                LoadCapture(data, "pktmon, " + Path.GetFileName(pcap));
                var res = $"{Conflicts.Count} conflitti · {Vlans.Count} VLAN";
                if (interrupted) Op.Finish("interrotto · " + res, true, interrupted: true); else Op.Finish(res);
            }
            catch (Exception ex) { CaptureInfo = ex.Message + "\n" + Discovery.NoCaptureText; CaptureState.Text = CaptureInfo; Op.Finish("cattura non riuscita", false); }
            finally
            {
                if (started && !stopped) { try { await Pktmon(false, etl, pcap); } catch { } }
                _active = null;
                try { if (File.Exists(etl)) File.Delete(etl); } catch { }
                CaptureBtn.IsEnabled = true; StopBtn.IsEnabled = false;
                if (_cts == cts) _cts = null;
                done.TrySetResult();
            }
        }

        /// <summary>Rapporto CSV/HTML/PDF: conflitti, VLAN, origini e limiti.</summary>
        internal SimpleReport BuildReport()
        {
            var r = new SimpleReport { Title = "Conflitti IP e VLAN", Subtitle = "visti da questo PC · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") };
            r.Columns.AddRange(new[] { "Voce", "IP / VLAN", "MAC / Nome", "Esito", "Stato", "Origine del dato", "Dettaglio" });
            foreach (var c in Conflicts) r.Table.Add(new List<string> { "Conflitto IP", c.IpText, string.Join(", ", c.Macs), c.Kind, "\u25CF " + c.StateText + (c.Alive == false && c.LastAlive.HasValue ? " (ultima risposta " + c.LastAlive.Value.ToString("HH:mm:ss") + ")" : ""), c.OriginText, c.Detail });
            foreach (var v in Vlans) r.Table.Add(new List<string> { "VLAN", v.Id.ToString(), v.Name, "presente", "", v.OriginText, v.DetailText });
            r.Rows.Add(("Conflitti di IP", Conflicts.Count.ToString()));
            r.Rows.Add(("VLAN visibili", Vlans.Count.ToString()));
            if (CaptureInfo.Length > 0) r.Rows.Add(("Cattura", CaptureInfo));
            if (LocalNoId.Count > 0) r.Rows.Add(("Schede VLAN senza ID esposto", string.Join(", ", LocalNoId)));
            r.Details.Add(ArpConflictScan.Limits); r.Details.Add(VlanScan.Limits);
            return r;
        }
    }
}
