// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net.Cctv;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// 16.13 · TVCC: telecamere IP, NVR e DVR. Modulo autonomo (logica in src/Net/Cctv, nessun legame con Terminator o controllo remoto),
    /// pronto per l'edizione GPL. «Semplice» = percorso guidato in quattro passi; «Esperto» = costruttore di indirizzi, registratori,
    /// database dei modelli, password di fabbrica, istantanee, generatori, invio via SSH, sessione XML. Si parte sempre in «Semplice».
    /// </summary>
    internal sealed partial class CctvModule : INkModule, IClosingModule
    {
        public string Id => "tvcc";
        public string Title => "TVCC";
        public int Order => 18;
        private NkContext _ctx = null!;
        internal CctvTemplateStore Store = null!;
        internal CctvEngine Engine = null!;
        internal readonly List<CctvDevice> Devices = new List<CctvDevice>();
        internal readonly Dictionary<string, CctvCredentials> DeviceCreds = new Dictionary<string, CctvCredentials>();
        internal ViewerInfo? Viewer;
        internal readonly List<(string caption, byte[] png)> Snapshots = new List<(string, byte[])>();
        internal bool Expert;
        internal static bool StartExpertForTest;
        internal bool SkipConfirm;                     // test
        internal Func<string, CancellationToken, Task<(int, byte[])>>? HttpGetOverride;   // test
        private CancellationTokenSource? _cts;

        // controlli (letti dai test)
        internal CctvNetworkPicker Networks = null!; internal TextBox Range = null!, User = null!, Pass = null!, ViewerIp = null!, Preview = null!, DbUrl = null!, DbSearch = null!;
        internal TextBlock SimpleLog = null!, DbInfo = null!, DeviceText = null!, ViewerText = null!;
        internal StackPanel ExpertPanel = null!, DeviceList = null!;
        internal Button ModeSimple = null!, ModeExpert = null!, SearchBtn = null!, VerifyBtn = null!, GenBtn = null!, DbUpdateBtn = null!;
        internal CheckBox IncludeCreds = null!, DbStartup = null!;
        internal ComboBox FileCombo = null!, DbVendor = null!, DevCombo = null!;
        internal ListBox DbResults = null!;
        internal OperationBar Op = null!;
        internal Dictionary<string, string> Generated = new Dictionary<string, string>();
        internal CctvBuilderPanel Builder = null!;
        internal Image SnapImage = null!;
        // registratori
        internal TextBox RecIp = null!; internal ComboBox RecRule = null!; internal NumericUpDown RecFrom = null!, RecTo = null!, RecPort = null!;
        internal TextBox SshUser = null!, SshPass = null!, SshDir = null!;

        public void Initialize(NkContext ctx)
        {
            _ctx = ctx;
            Store = new CctvTemplateStore(Path.Combine(AppPaths.Data, "TVCC"), CctvTemplateStore.ReadEmbedded());
            Engine = new CctvEngine(Store);
            Expert = StartExpertForTest;
            if (Store.CheckAtStartup) _ = Task.Run(async () =>
            {
                var (o, m) = await Store.UpdateAsync(HttpGetOverride ?? CctvTemplateStore.HttpGet);
                if (o == CctvDbUpdateOutcome.Updated) Dispatcher.UIThread.Post(() => { _ctx.Notify("TVCC: " + m, false); RefreshDb(); });
                FileLog.Write("TVCC controllo database all'avvio: " + m);
            });
        }

        internal NetLiveRefresh? Live;
        public Task OnClosingAsync() { _cts?.Cancel(); Live?.Dispose(); Live = null; return Task.CompletedTask; }

        static TextBlock Plain(string t, bool dim = false) => new TextBlock { Text = t, Foreground = dim ? Ui.TextDim : Ui.Text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Justify, Margin = new Thickness(0, 2, 0, 6) };
        static Button Big(string text, Func<Task> click, string name)
        {
            var b = Ui.Btn(text, async () => await click(), true); b.Name = name; b.FontSize = Ui.Fs(17); b.Padding = new Thickness(22, 12); b.MinWidth = 300; b.Margin = new Thickness(0, 4, 0, 8);
            return b;
        }
        static Border Step(int n, string title, string help, params Control[] content)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = n + ". " + title, Foreground = Ui.Lime, FontSize = Ui.Fs(18), FontWeight = FontWeight.SemiBold });
            sp.Children.Add(Plain(help, true));
            foreach (var c in content) sp.Children.Add(c);
            return Ui.Card(sp);
        }

        public Control CreateView()
        {
            ModeSimple = new Button { Name = "tvcc-modo-semplice", Content = "Semplice", Padding = new Thickness(16, 4), CornerRadius = new CornerRadius(14) }; ToolTip.SetTip(ModeSimple, "Mostra solo i 4 passi guidati: cerca, credenziali, verifica canali ed esportazione.");
            ModeExpert = new Button { Name = "tvcc-modo-esperto", Content = "Esperto", Padding = new Thickness(16, 4), CornerRadius = new CornerRadius(14) }; ToolTip.SetTip(ModeExpert, "Aggiunge gli strumenti avanzati: compositore URL RTSP, NVR/DVR, credenziali salvate e database modelli.");
            ModeSimple.Click += (_, _) => SetMode(false); ModeExpert.Click += (_, _) => SetMode(true);

            Range = Ui.Input("", 260, "es. 192.168.1.0/24"); Range.Name = "tvcc-intervallo";
            Networks = new CctvNetworkPicker(Range);
            Live = new NetLiveRefresh(() => Networks.RefreshLive()); // 16.17: cambio Wi-Fi/Ethernet o IP aggiornato in tempo reale
            User = Ui.Input("admin", 160, "utente"); User.Name = "tvcc-utente";
            Pass = Ui.Input("", 180, "password"); Pass.Name = "tvcc-password"; Pass.PasswordChar = '\u2022';
            SimpleLog = Plain(""); SimpleLog.Name = "tvcc-messaggi";
            DeviceList = new StackPanel { Name = "tvcc-elenco" };
            SearchBtn = Big("Cerca telecamere", SearchAsync, "tvcc-cerca"); ToolTip.SetTip(SearchBtn, "Cerca telecamere, NVR e DVR nella rete scelta con ARP, ONVIF e porte video.");
            VerifyBtn = Big("Verifica canali", VerifyAsync, "tvcc-verifica"); ToolTip.SetTip(VerifyBtn, "Interroga ogni apparato con le credenziali del passo 2 e prova uno per uno i flussi video.");
            GenBtn = Big("Genera i file per chi guarda le telecamere", GenerateAsync, "tvcc-genera"); ToolTip.SetTip(GenBtn, "Prepara le configurazioni pronte per VLC, go2rtc, Frigate, Home Assistant, ffmpeg e NVR.");
            ViewerIp = Ui.Input("", 160, "IP del PC/NAS/NVR"); ViewerIp.Name = "tvcc-visore-ip";
            ViewerText = Plain("", true); ViewerText.Name = "tvcc-visore";
            RememberCreds = RememberBox("tvcc-ricorda");
            IncludeCreds = Ui.Check("Metti utente e password nei file (altrimenti segnaposto da sostituire)", false); IncludeCreds.Name = "tvcc-credenziali-nei-file";
            FileCombo = Ui.Combo(260, CctvGenerators.FileNames.Cast<object>(), 0); FileCombo.Name = "tvcc-file";
            FileCombo.SelectionChanged += (_, _) => ShowPreview();
            Preview = Ui.Output(); Preview.Name = "tvcc-anteprima"; Preview.Height = 220;
            Op = new OperationBar(_ctx, "tvcc", "TVCC") { Result = () => Devices.Count == 0 ? null : BuildReport() };
            Op.Cancel = () => { try { _cts?.Cancel(); } catch (ObjectDisposedException) { } }; // 16.16: «Interrompi (Esc)» durante ricerca e verifica

            var detectBtn = Ui.Btn("Riconosci", async () => await DetectViewerAsync()); ToolTip.SetTip(detectBtn, "Riconosce il dispositivo di visione dall'IP indicato per suggerire i file più adatti.");
            var viewerRow = Ui.Row(Ui.Label("Dispositivo di visione"), ViewerIp, detectBtn, ViewerText);
            var expAllBtn = Ui.Btn("Esporta tutti i file", async () => await ExportFilesAsync(), true); ToolTip.SetTip(expAllBtn, "Salva tutti i file di configurazione generati nella cartella Esportazioni.");
            var copyFileBtn = Ui.Btn("Copia il file mostrato", async () => { if (Generated.TryGetValue(FileName(), out var t)) await CopyMenus.Copy(Preview, t); _ctx.Notify("Copiato negli appunti: " + FileName(), false); }); ToolTip.SetTip(copyFileBtn, "Copia negli appunti il testo del file selezionato.");
            var pushSshBtn = Ui.Btn("Invia via SSH…", async () => await PushSshAsync()); ToolTip.SetTip(pushSshBtn, "Carica via SSH i file generati sul dispositivo di visione (NAS, server o Home Assistant).");
            var genActions = Ui.Row(expAllBtn, copyFileBtn, pushSshBtn);

            var simple = new StackPanel
            {
                Children =
                {
                    Step(1, "Cerca telecamere", "networKING cerca telecamere, NVR e DVR nella rete di questo PC: chiede alle telecamere di presentarsi (ONVIF) e prova le porte tipiche. Non serve nessuna password. Alla fine compare l'elenco degli apparati trovati: scegli una riga per vedere i dettagli e l'anteprima.", Networks.View, Ui.Row(Ui.Label("Rete da controllare"), Range), SearchBtn, Op, DeviceList, ResultsCard()), // 16.17: avanzamento subito sotto «Cerca telecamere»
                    Step(2, "Inserisci credenziali", "Utente e password delle telecamere (di solito quelli dell'NVR). Se spunti «Ricorda credenziali per questo IP» vengono salvate cifrate nella cartella dati portatile e riproposte la prossima volta.", Ui.Row(Ui.Label("Utente"), User, Ui.Label("Password"), Pass, RememberCreds)),
                    Step(3, "Verifica canali", "Per ogni apparato networKING chiede gli indirizzi dei video e li prova uno per uno. Se un percorso non funziona prova da solo le alternative; se la password è sbagliata si ferma subito, per non bloccare l'account.", VerifyBtn, SimpleLog),
                    Step(4, "Esporta / Genera", "Indica l'IP del dispositivo che guarderà le telecamere (PC, NAS, Home Assistant, NVR, box TV): networKING lo riconosce e prepara i file già pronti. Il rapporto PDF/HTML si esporta con i pulsanti qui sotto.",
                        viewerRow, IncludeCreds, GenBtn, Ui.Row(Ui.Label("File"), FileCombo), Preview, genActions, Op.DetachExports()) // 16.17: le esportazioni del rapporto restano al passo 4
                }
            };

            ExpertPanel = new StackPanel { Name = "tvcc-esperto", Children = { BuilderCard(), RecorderCard(), CredentialsCard(), DeviceCard(), DbCard(), SessionCard() } };
            var root = new StackPanel { Margin = new Thickness(16), Children = { Ui.Title("TVCC · telecamere, NVR e DVR"), Ui.Row(Ui.Label("Modalità"), ModeSimple, ModeExpert),
                Plain("Ricerca, verifica dei flussi e file pronti per VLC, go2rtc, Frigate, Home Assistant, ffmpeg e importazione negli NVR. Nessun dato inventato: ogni valore viene dall'apparato o è indicato come non verificato.", true),
                simple, ExpertPanel } };
            SetMode(Expert);
            RefreshDevices(); RefreshDb();
            root.AttachedToVisualTree += (_, _) => Networks.RefreshLive(); // 16.17: all'apertura della sezione
            return new ScrollViewer { Content = root };
        }

        internal void SetMode(bool expert)
        {
            Expert = expert; ExpertPanel.IsVisible = expert;
            ModeSimple.Background = expert ? Brushes.Transparent : Ui.Purple; ModeExpert.Background = expert ? Ui.Purple : Brushes.Transparent;
        }

        static string DefaultRange()
        {
            try
            {
                var a = NetInfo.LocalAddresses().FirstOrDefault(x => !IPAddress.IsLoopback(x.address) && !x.address.ToString().StartsWith("169.254."));
                if (a.address == null) return "";
                var b = a.address.GetAddressBytes(); return $"{b[0]}.{b[1]}.{b[2]}.0/24";
            }
            catch { return ""; }
        }

        internal CctvCredentials? CredFor(CctvDevice d) => DeviceCreds.TryGetValue(d.Ip, out var c) ? c : (User.Text ?? "").Trim().Length > 0 ? new CctvCredentials((User.Text ?? "").Trim(), Pass.Text ?? "") : null;

        void Log(string s) { if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Log(s)); return; } SimpleLog.Text = (SimpleLog.Text ?? "").Length > 6000 ? s : (SimpleLog.Text + (SimpleLog.Text!.Length > 0 ? "\n" : "") + s); }

        // ---------------------------------------------------------------- passo 1
        internal Func<IEnumerable<string>, Task<List<CctvDevice>>>? DiscoverOverride;
        internal async Task SearchAsync()
        {
            List<string> ips;
            Networks.RefreshLive(); // 16.17: prima della ricerca, sostituisce una rete non più presente
            try { ips = IpRange.Expand((Range.Text ?? "").Trim()).Select(Ipv4Subnet.ToIp).ToList(); }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Intervallo non valido: " + ex.Message + "\nEsempio: 192.168.1.0/24 oppure 192.168.1.10-60.", Title, warning: true); return; }
            _cts?.Cancel(); var cts = _cts = new CancellationTokenSource();
            SearchBtn.IsEnabled = false; Op.Start($"Ricerca telecamere: {ips.Count} indirizzi"); Op.Count(0, "dispositivi trovati");
            try
            {
                // 16.16: avanzamento reale. Scoperta 0-60 %, ricerca ONVIF/RTSP 60-100 %; tutto fuori dal thread dell'interfaccia.
                var prog = new Progress<(double pct, string msg)>(p => Op.Report(60 + 0.4 * p.pct, "Ricerca ONVIF/RTSP… " + p.msg));
                // 16.15: motore di scoperta comune con lo scanner (ARP attivo, seconda passata, ping, porte, ascolto passivo) per avere il MAC di ogni apparato
                var macs = new Dictionary<string, string>();
                if (DiscoverOverride == null)
                {
                    try
                    {
                        var hd = new Net.HostDiscovery { OuiOf = m => _ctx.Oui.Lookup(m) }; hd.ArpAvailable = _ctx.Os.Arp.IsAvailable; hd.ArpResolve = _ctx.Os.Arp.Resolve; hd.ArpTable = _ctx.Os.Arp.ReadTable;
                        hd.OnProgress = p => { Op.Report(0.6 * p.Percent, p.Phase); Op.Count(p.Found, "dispositivi trovati"); };
                        var tg = ips.Where(x => Ipv4Subnet.TryParseIp(x, out _)).Select(x => Ipv4Subnet.FromIPAddress(IPAddress.Parse(x))).ToList();
                        var locals = NetInfo.LocalSubnets().Select(x => x.subnet).ToList();
                        var (hosts, _, warn) = await Task.Run(() => hd.RunAsync(tg, locals, null, cts.Token));
                        foreach (var h in hosts) if (h.Mac.Length > 0) macs[h.IpText] = h.Mac;
                        RouteWarning = warn;
                        if (hd.TimedOut) Log("La scoperta degli apparati ha superato il tempo massimo: proseguo con quelli già trovati.");
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { Diag.Write("TVCC scoperta", ex); }
                }
                cts.Token.ThrowIfCancellationRequested();
                Op.Report(60, "Ricerca ONVIF/RTSP…");
                // 16.16: il MAC arriva SOLO dalla scoperta già fatta (prima: SendARP bloccante per ogni indirizzo muto, chiamato sul thread dell'interfaccia = programma bloccato)
                Func<string, string> macOf = ip => macs.TryGetValue(ip, out var mm) ? mm : "";
                var addrs = NetInfo.LocalAddresses().Select(x => x.address).ToList();
                var found = DiscoverOverride != null ? await DiscoverOverride(ips) :
                    await Task.Run(() => Engine.DiscoverAsync(ips, addrs, macOf, mac => mac.Length > 0 ? _ctx.Oui.Lookup(mac) : "", null, prog, cts.Token));
                cts.Token.ThrowIfCancellationRequested();
                Op.Count(found.Count, "telecamere rilevate");
                foreach (var d in found) { var old = Devices.FindIndex(x => x.Ip == d.Ip); if (old >= 0) Devices[old] = d; else Devices.Add(d); }
                Devices.Sort((a, b) => CctvEngine.IpKey(a.Ip).CompareTo(CctvEngine.IpKey(b.Ip)));
                Op.Finish(found.Count == 0 ? "nessuna telecamera trovata" : $"{found.Count} apparati video trovati");
                if (found.Count == 0) Log("Nessuna telecamera trovata in " + Range.Text + ". Controlla che il PC sia nella stessa rete delle telecamere; se conosci l'IP usa «Esperto» > «Costruttore di indirizzi».");
            }
            catch (OperationCanceledException) { Op.Finish("interrotto", true, interrupted: true); }
            catch (Exception ex) { Op.Finish("ricerca non riuscita", false); Log("Ricerca non riuscita: " + ex.Message); }
            finally { SearchBtn.IsEnabled = true; RefreshDevices(); PrefillAfterScan(); }
        }

        internal void RefreshDevices()
        {
            if (DeviceList == null) return;
            RefreshResults();
            DeviceList.Children.Clear();
            foreach (var d in Devices)
            {
                var streams = d.Channels.SelectMany(c => c.Streams()).ToList();
                var state = streams.Count == 0 ? "da verificare" : $"{streams.Count(s => s.Verified == true)} di {streams.Count} flussi funzionanti";
                var t = $"\u25CF {d.Ip}  ·  {(d.Vendor.Length > 0 ? d.Vendor : "marca non riconosciuta")}{(d.Model.Length > 0 ? " " + d.Model : "")}{(d.IsRecorder ? "  ·  registratore" : "")}  ·  {state}";
                var tb = new TextBlock { Text = t, Foreground = streams.Count > 0 && streams.All(s => s.Verified == true) ? Ui.Lime : Ui.Text, TextWrapping = TextWrapping.Wrap };
                var sp = new StackPanel { Children = { tb } };
                if (d.Notes.Length > 0) sp.Children.Add(Plain(d.Notes, true));
                if (d.DefaultCredWarning.Length > 0) sp.Children.Add(new TextBlock { Text = d.DefaultCredWarning, Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap });
                DeviceList.Children.Add(sp);
            }
            if (DevCombo != null) { var sel = DevCombo.SelectedIndex; DevCombo.ItemsSource = Devices.Select(d => (object)(d.Ip + " · " + d.Label)).ToList(); DevCombo.SelectedIndex = Math.Min(Math.Max(0, sel), Devices.Count - 1); }
            if (DeviceText != null) DeviceText.Text = Devices.Count == 0 ? "Nessun apparato in elenco." : string.Join("\n", Devices.SelectMany(d => d.Channels.SelectMany(c => c.Streams().Select(s => $"{d.Ip} c{c.Number} {(s.Kind == "main" ? "principale" : "secondario")}: {CctvUrl.Apply(s.Url, null)}  [{(s.Verified == true ? "OK" : s.Verified == false ? "NO: " + s.VerifyNote : "non verificato")}{(s.Codec.Length > 0 ? " · " + s.Codec : "")}{(s.Resolution.Length > 0 ? " " + s.Resolution : "")}{(s.Fps > 0 ? " " + s.Fps.ToString("0.#") + " fps" : "")}]"))));
        }

        // ---------------------------------------------------------------- passo 3
        internal async Task VerifyAsync()
        {
            if (Devices.Count == 0) { await Dialogs.Show(_ctx.MainWindow, "Prima cerca le telecamere (passo 1) o aggiungile dal costruttore di indirizzi.", Title); return; }
            _cts?.Cancel(); var cts = _cts = new CancellationTokenSource();
            VerifyBtn.IsEnabled = false; SimpleLog.Text = ""; Op.Start("verifica dei canali"); int i = 0;
            try
            {
                foreach (var d in Devices.ToList())
                {
                    cts.Token.ThrowIfCancellationRequested();
                    Op.Report(100.0 * i++ / Devices.Count, d.Ip);
                    if (d.IsRecorder && d.Channels.Count > 1 && d.Channels.All(c => c.Main?.Source == "registratore")) { await Engine.VerifyAllAsync(d, CredFor(d), new Progress<string>(Log), cts.Token); continue; }
                    var msg = await Engine.ResolveAsync(d, CredFor(d), new Progress<string>(Log), cts.Token);
                    Log(d.Ip + " (" + (d.Vendor.Length > 0 ? d.Vendor : "marca sconosciuta") + "): " + msg);
                    var vc = CredFor(d);
                    if (vc != null && d.Channels.SelectMany(c => c.Streams()).Any(x => x.Verified == true)) RememberIfAsked(RememberCreds, d.Ip, vc.User, vc.Password, d.Mac);
                    RefreshDevices();
                }
                var all = Devices.SelectMany(d => d.Channels.SelectMany(c => c.Streams())).ToList();
                Op.Finish($"{all.Count(s => s.Verified == true)} flussi funzionanti su {all.Count}");
            }
            catch (OperationCanceledException) { Op.Finish("interrotto", true, interrupted: true); }
            finally { VerifyBtn.IsEnabled = true; RefreshDevices(); RefreshDb(); }
        }

        // ---------------------------------------------------------------- passo 4
        internal async Task DetectViewerAsync()
        {
            var ip = (ViewerIp.Text ?? "").Trim();
            if (!IPAddress.TryParse(ip, out _)) { ViewerText.Text = "Scrivi l'IP del dispositivo che guarderà le telecamere."; return; }
            ViewerText.Text = "riconoscimento in corso…";
            Viewer = await ViewerDetect.DetectAsync(ip, null, Engine.TcpOpen, Engine.Banner, CancellationToken.None);
            ViewerText.Text = $"{Viewer.KindText} · porte aperte: {(Viewer.OpenPorts.Count > 0 ? string.Join(", ", Viewer.OpenPorts) : "nessuna")} · file consigliati: {string.Join(", ", Viewer.Suggested)}";
            if (SshDir != null && (SshDir.Text ?? "").Length == 0) SshDir.Text = Viewer.RemoteDir;
            var first = Viewer.Suggested.FirstOrDefault(); if (first != null) FileCombo.SelectedIndex = Array.IndexOf(CctvGenerators.FileNames, first);
        }

        internal Task GenerateAsync()
        {
            var es = CctvGenerators.Entries(Devices.Where(d => d.Channels.Any(c => c.Main?.Verified != false) && !GeneratorExcluded.Contains(d.Ip)));
            if (es.Count == 0) { Preview.Text = "Nessun canale da mettere nei file: verifica prima i canali (passo 3)."; Generated.Clear(); return Task.CompletedTask; }
            var byIp = Devices.ToDictionary(d => d.Ip, d => d);
            Generated = CctvGenerators.All(es, new CctvGenOptions { IncludeCredentials = IncludeCreds.IsChecked == true, CredFor = e => byIp.TryGetValue(e.Ip, out var d) ? CredFor(d) : null });
            ShowPreview();
            _ctx.Status($"TVCC: {Generated.Count} file pronti con {es.Count} canali");
            return Task.CompletedTask;
        }

        string FileName() => FileCombo.SelectedIndex >= 0 ? CctvGenerators.FileNames[FileCombo.SelectedIndex] : CctvGenerators.FileNames[0];
        void ShowPreview() { if (Preview != null) Preview.Text = Generated.TryGetValue(FileName(), out var t) ? t : "Premi «Genera» per preparare i file."; }

        internal async Task<string?> ExportFilesAsync()
        {
            if (Generated.Count == 0) await GenerateAsync();
            if (Generated.Count == 0) return null;
            if (IncludeCreds.IsChecked == true && !SkipConfirm && await Dialogs.Show(_ctx.MainWindow, "I file conterranno le password delle telecamere in chiaro. Salvarli comunque?", Title, yesNo: true, warning: true) != DlgResult.Yes) return null;
            var dir = SafeIo.EnsureDir(Path.Combine(_ctx.ExportDir, "TVCC-file_" + SafeIo.Stamp(DateTime.Now, true)));
            foreach (var (n, t) in Generated) SafeIo.WriteAllText(Path.Combine(dir, n), t, new UTF8Encoding(false));
            FileLog.Write("TVCC: file generati in " + dir);
            _ctx.Notify("File TVCC salvati in " + dir, false);
            return dir;
        }

        /// <summary>Invio via SSH/SFTP nella cartella indicata (cartella nuova con data e ora: niente sovrascritture). Chiede conferma; chiave dell'host verificata.</summary>
        internal async Task PushSshAsync()
        {
            if (Generated.Count == 0) await GenerateAsync();
            var ip = (ViewerIp.Text ?? "").Trim();
            if (Generated.Count == 0 || !IPAddress.TryParse(ip, out _)) { await Dialogs.Show(_ctx.MainWindow, "Servono i file generati e l'IP del dispositivo di visione.", Title); return; }
            if (SshUser == null || (SshUser.Text ?? "").Trim().Length == 0) { await Dialogs.Show(_ctx.MainWindow, "Inserisci utente e password SSH del dispositivo di visione nella scheda «Esperto» > «Invio via SSH».", Title); SetMode(true); return; }
            var files = Viewer?.Suggested.Where(Generated.ContainsKey).ToList() is { Count: > 0 } s ? s : Generated.Keys.ToList();
            var remote = ((SshDir.Text ?? "").Trim().Length > 0 ? SshDir.Text!.Trim() : "isinapsi-tvcc").TrimEnd('/') + "/" + SafeIo.Stamp(DateTime.Now, true);
            if (await Dialogs.Show(_ctx.MainWindow, $"Inviare a {ip} (utente {SshUser.Text}) questi file?\n\n{string.Join("\n", files)}\n\nCartella: {remote}\nNessun file esistente viene sovrascritto e nessuna configurazione viene modificata: i file vanno poi applicati a mano.", Title, yesNo: true) != DlgResult.Yes) return;
            var user = SshUser.Text!.Trim(); var pwd = SshPass.Text ?? "";
            try
            {
                await Task.Run(() =>
                {
                    var ci = new Renci.SshNet.ConnectionInfo(ip, 22, user, new Renci.SshNet.PasswordAuthenticationMethod(user, pwd), new Renci.SshNet.KeyboardInteractiveAuthenticationMethod(user)) { Timeout = TimeSpan.FromSeconds(15) };
                    foreach (var m in ci.AuthenticationMethods.OfType<Renci.SshNet.KeyboardInteractiveAuthenticationMethod>()) m.AuthenticationPrompt += (o, e) => { foreach (var p in e.Prompts) p.Response = pwd; };
                    SshAlgorithms.Apply(ci, false);
                    using var c = new Renci.SshNet.SftpClient(ci);
                    c.HostKeyReceived += (o, e) =>
                    {
                        KnownHosts.Migrate(AppPaths.KnownHosts); var offer = SshAlgorithms.ToOffer(ip, 22, e); var res = KnownHosts.Check(AppPaths.KnownHosts, offer, out _);
                        if (res == KnownHosts.Result.Known) { e.CanTrust = true; return; }
                        if (res != KnownHosts.Result.New) { e.CanTrust = false; return; }
                        var fp = KnownHosts.NormalizeFp(e.FingerPrintSHA256);
                        var okk = Dispatcher.UIThread.InvokeAsync(async () => await Dialogs.Show(_ctx.MainWindow, $"Prima connessione a {ip}:22.\nTipo di chiave: {e.HostKeyName}\nImpronta: {fp}\n\nConfermare per salvarla.", Brand.Name + " - chiave dell'host", yesNo: true) == DlgResult.Yes).GetAwaiter().GetResult();
                        if (okk) KnownHosts.Add(AppPaths.KnownHosts, offer); e.CanTrust = okk;
                    };
                    c.Connect();
                    var path = "";
                    foreach (var part in remote.Split('/'))
                    {
                        path = path.Length == 0 ? (remote.StartsWith("/") ? "/" + part : part) : path + "/" + part;
                        if (part.Length == 0) { path = ""; continue; }
                        if (!c.Exists(path)) c.CreateDirectory(path);
                    }
                    foreach (var f in files) { using var ms = new MemoryStream(Encoding.UTF8.GetBytes(Generated[f])); c.UploadFile(ms, path + "/" + f, false); }
                    c.Disconnect();
                });
                FileLog.Write($"TVCC: {files.Count} file inviati a {ip}:{remote}");
                await Dialogs.Show(_ctx.MainWindow, $"Inviati {files.Count} file in {remote} su {ip}.", Title);
            }
            catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Invio non riuscito: " + Explain(ex), Title, warning: true); }
        }

        static string Explain(Exception ex) => ex switch
        {
            Renci.SshNet.Common.SshAuthenticationException => "utente o password SSH errati",
            System.Net.Sockets.SocketException => "porta SSH 22 chiusa o dispositivo spento",
            Renci.SshNet.Common.SshConnectionException when ex.Message.Contains("key", StringComparison.OrdinalIgnoreCase) => "chiave dell'host non accettata",
            _ => ex.Message
        };

        // ---------------------------------------------------------------- Esperto: costruttore
        Control BuilderCard()
        {
            Builder = new CctvBuilderPanel(this);
            return Ui.Card(new StackPanel { Children = { Ui.TitleBox("Costruttore di indirizzi RTSP"), Plain("Scegli marca e modello (con la ricerca), scrivi IP, porta, utente, password e canale: l'indirizzo si compone mentre scrivi. «Testa» lo prova sull'apparato, «Aggiungi alla lista» lo passa ai generatori e al rapporto.", true), Builder.View } });
        }

        // ---------------------------------------------------------------- Esperto: registratori
        Control RecorderCard()
        {
            RecIp = Ui.Input("", 150, "IP dell'NVR/DVR"); RecIp.Name = "tvcc-reg-ip";
            RecRule = Ui.Combo(300, Store.Effective.Recorders.Select(r => (object)r.Name), 0); RecRule.Name = "tvcc-reg-regola";
            RecFrom = new NumericUpDown { Name = "tvcc-reg-da", Minimum = 1, Maximum = 512, Value = 1, Width = 110, FormatString = "0" };
            RecTo = new NumericUpDown { Name = "tvcc-reg-a", Minimum = 1, Maximum = 512, Value = 8, Width = 110, FormatString = "0" };
            RecPort = new NumericUpDown { Name = "tvcc-reg-porta", Minimum = 1, Maximum = 65535, Value = 554, Width = 120, FormatString = "0" };
            var go = Ui.Btn("Genera e verifica tutti i canali", async () => await RecorderAsync(), true); go.Name = "tvcc-reg-genera";
            return Ui.Card(new StackPanel { Children = { Ui.TitleBox("Registratori NVR/DVR: tutti i canali in un colpo"), Plain("Regola di numerazione dei canali per marca (dal database aggiornabile). Verifica in parallelo, al massimo 4 collegamenti per volta perché gli NVR limitano le sessioni.", true),
                Ui.Row(Ui.Label("IP"), RecIp, Ui.Label("Porta RTSP"), RecPort), Ui.Row(Ui.Label("Regola"), RecRule), Ui.Row(Ui.Label("Canali da"), RecFrom, Ui.Label("a"), RecTo), go } });
        }

        internal async Task RecorderAsync()
        {
            var ip = (RecIp.Text ?? "").Trim();
            if (!IPAddress.TryParse(ip, out _) || RecRule.SelectedIndex < 0) { await Dialogs.Show(_ctx.MainWindow, "Scrivi l'IP del registratore e scegli la regola.", Title); return; }
            var rec = Store.Effective.Recorders[RecRule.SelectedIndex];
            var d = Devices.FirstOrDefault(x => x.Ip == ip) ?? new CctvDevice { Ip = ip };
            d.IsRecorder = true; d.VendorId = rec.VendorId; d.Vendor = Store.Effective.Vendor(rec.VendorId)?.Name ?? rec.Name; d.RtspPort = (int)(RecPort.Value ?? 554);
            d.Channels.Clear(); d.Channels.AddRange(CctvEngine.RecorderChannels(ip, d.RtspPort, rec, (int)(RecFrom.Value ?? 1), (int)(RecTo.Value ?? 8)));
            if (!Devices.Contains(d)) Devices.Add(d);
            Op.Start($"verifica di {d.Channels.Count} canali di {ip}");
            await Engine.VerifyAllAsync(d, CredFor(d), new Progress<string>(Log), CancellationToken.None);
            var all = d.Channels.SelectMany(c => c.Streams()).ToList();
            d.Notes = $"Regola «{rec.Name}», canali {d.Channels.First().Number}-{d.Channels.Last().Number}: {all.Count(s => s.Verified == true)} flussi funzionanti su {all.Count}." + (all.Any(s => s.Verified == false) ? " I canali senza telecamera collegata risultano «non trovato»." : "");
            Op.Finish(d.Notes); RefreshDevices();
        }

        // ---------------------------------------------------------------- Esperto: apparati (password di fabbrica, istantanea, credenziali)
        Control DeviceCard()
        {
            DevCombo = Ui.Combo(360, Array.Empty<object>(), -1); DevCombo.Name = "tvcc-apparato";
            DeviceText = new TextBlock { Name = "tvcc-flussi", FontFamily = Ui.Mono, FontSize = Ui.Fs(12), TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text };
            SnapImage = new Image { Name = "tvcc-istantanea", MaxWidth = 480, MaxHeight = 300, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
            var creds = Ui.Btn("Usa utente e password del passo 2 solo per questo apparato", () => { var d = Sel(); if (d != null && (User.Text ?? "").Length > 0) { DeviceCreds[d.Ip] = new CctvCredentials(User.Text!.Trim(), Pass.Text ?? ""); d.CredRef = "apparato-" + d.Ip; _ctx.Notify("Credenziali dedicate a " + d.Ip + " (solo in memoria)", false); } });
            var def = Ui.Btn("Controlla password di fabbrica (solo avviso)", async () => await DefaultCheckAsync()); def.Name = "tvcc-fabbrica";
            var snap = Ui.Btn("Istantanea", async () => await SnapshotAsync()); snap.Name = "tvcc-istantanea-btn";
            SshUser = Ui.Input("", 140, "utente SSH"); SshUser.Name = "tvcc-ssh-utente"; SshPass = Ui.Input("", 160, "password SSH"); SshPass.PasswordChar = '\u2022'; SshPass.Name = "tvcc-ssh-password";
            SshDir = Ui.Input("", 260, "cartella remota"); SshDir.Name = "tvcc-ssh-cartella";
            return Ui.Card(new StackPanel { Children = { Ui.TitleBox("Apparati e flussi"), Ui.Row(Ui.Label("Apparato"), DevCombo), Ui.Row(creds), Ui.Row(def, snap),
                Plain("Il controllo delle password di fabbrica parte solo dopo la conferma che gli apparati sono del cliente, prova al massimo 3 combinazioni per apparato e non mostra mai la password: segnala soltanto il rischio.", true),
                SnapImage, DeviceText, Ui.TitleBox("Invio via SSH al dispositivo di visione"), Ui.Row(Ui.Label("Utente"), SshUser, Ui.Label("Password"), SshPass), Ui.Row(Ui.Label("Cartella"), SshDir),
                Plain("Credenziali SSH chieste ogni volta e mai salvate; chiave dell'host verificata (known_hosts). I file vanno in una cartella nuova con data e ora.", true) } });
        }

        CctvDevice? Sel() => DevCombo.SelectedIndex >= 0 && DevCombo.SelectedIndex < Devices.Count ? Devices[DevCombo.SelectedIndex] : null;

        internal async Task DefaultCheckAsync()
        {
            if (Devices.Count == 0) return;
            if (!SkipConfirm && await Dialogs.Show(_ctx.MainWindow, "Confermi che le telecamere e i registratori in elenco appartengono al cliente e che hai l'autorizzazione a controllarli?\n\nPer ogni apparato verranno provate al massimo 3 password di fabbrica note per la sua marca (nessun tentativo a tappeto).", Title, yesNo: true) != DlgResult.Yes) return;
            Op.Start("controllo password di fabbrica");
            foreach (var d in Devices) { var m = await Engine.DefaultCredCheckAsync(d, true, CancellationToken.None); Log(d.Ip + ": " + m); }
            Op.Finish($"{Devices.Count(d => d.DefaultCredWarning.Length > 0)} apparati con password di fabbrica"); RefreshDevices();
        }

        internal async Task SnapshotAsync()
        {
            var d = Sel(); var ch = d?.Channels.FirstOrDefault();
            if (d == null || ch == null) { await Dialogs.Show(_ctx.MainWindow, "Scegli un apparato già verificato.", Title); return; }
            var (jpeg, msg) = await Engine.SnapshotAsync(d, ch, CredFor(d), CancellationToken.None);
            Log(d.Ip + ": " + msg);
            if (jpeg == null) return;
            try
            {
                using var ms = new MemoryStream(jpeg); var bmp = new Bitmap(ms); SnapImage.Source = bmp;
                using var png = new MemoryStream(); bmp.Save(png); Snapshots.RemoveAll(s => s.caption.StartsWith(d.Ip + " ")); Snapshots.Add((d.Ip + " · canale " + ch.Number + " · " + DateTime.Now.ToString("HH:mm:ss"), png.ToArray()));
            }
            catch (Exception ex) { Log("istantanea non leggibile: " + ex.Message); }
        }

        // ---------------------------------------------------------------- Esperto: database dei modelli
        Control DbCard()
        {
            DbInfo = Plain(""); DbInfo.Name = "tvcc-db-info";
            DbUpdateBtn = Ui.Btn("Aggiorna database telecamere", async () => await UpdateDbAsync(), true); DbUpdateBtn.Name = "tvcc-db-aggiorna";
            DbStartup = Ui.Check("Controlla gli aggiornamenti del database all'avvio", Store.CheckAtStartup); DbStartup.Name = "tvcc-db-avvio";
            DbStartup.IsCheckedChanged += (_, _) => { Store.CheckAtStartup = DbStartup.IsChecked == true; try { Store.SaveSettings(); } catch { } };
            DbUrl = Ui.Input(Store.Url, 520, "indirizzo https del database"); DbUrl.Name = "tvcc-db-url";
            var saveUrl = Ui.Btn("Salva indirizzo", async () => { var u = (DbUrl.Text ?? "").Trim(); if (!CctvTemplateStore.IsAllowedUrl(u)) { await Dialogs.Show(_ctx.MainWindow, "Serve un indirizzo https completo.", Title, warning: true); return; } Store.Url = u; Store.SaveSettings(); _ctx.Notify("Indirizzo del database salvato", false); });
            DbVendor = Ui.Combo(260, new object[] { "Tutte le marche" }, 0); DbVendor.Name = "tvcc-db-marca";
            DbSearch = Ui.Input("", 220, "cerca marca, modello o percorso"); DbSearch.Name = "tvcc-db-cerca";
            DbResults = new ListBox { Name = "tvcc-db-risultati", Height = 200, FontFamily = Ui.Mono, FontSize = Ui.Fs(12) };
            DbVendor.SelectionChanged += (_, _) => FilterDb(); DbSearch.TextChanged += (_, _) => FilterDb();
            var contrib = Ui.Btn("Esporta per contribuire", async () => await ContributeAsync()); contrib.Name = "tvcc-db-contribuisci";
            return Ui.Card(new StackPanel { Children = { Ui.TitleBox("Database telecamere (modelli RTSP)"), DbInfo, Ui.Row(DbUpdateBtn, DbStartup), Ui.Row(Ui.Label("Indirizzo"), DbUrl, saveUrl),
                Plain("L'aggiornamento scarica il file e il suo manifesto sha256: se l'impronta o lo schema non tornano, o la rete non c'è, resta la copia attuale. I modelli personali e quelli appresi sul campo stanno in un file separato che gli aggiornamenti non toccano mai.", true),
                Ui.Row(Ui.Label("Marca"), DbVendor, DbSearch), DbResults, Ui.Row(contrib) } });
        }

        internal void RefreshDb()
        {
            if (DbInfo == null) return;
            var o = Store.Official; var u = Store.User;
            DbInfo.Text = $"Versione {o.DbVersion} del {o.Date} ({(Store.OfficialSource == "aggiornato" ? "scaricata" : "inclusa nel programma")}) · {Store.Effective.Vendors.Count} marche · {Store.Effective.Recorders.Count} regole per registratori · {u.Vendors.Sum(v => v.Templates.Count)} modelli personali o appresi" + (Store.LoadWarnings.Count > 0 ? "\nAvviso: " + string.Join("; ", Store.LoadWarnings) : "");
            var sel = DbVendor.SelectedIndex;
            DbVendor.ItemsSource = new object[] { "Tutte le marche" }.Concat(Store.Effective.Vendors.Select(v => (object)v.Name)).ToList();
            DbVendor.SelectedIndex = Math.Max(0, Math.Min(sel, Store.Effective.Vendors.Count));
            if (RecRule != null) { var rs = RecRule.SelectedIndex; RecRule.ItemsSource = Store.Effective.Recorders.Select(r => (object)r.Name).ToList(); RecRule.SelectedIndex = Math.Max(0, Math.Min(rs, Store.Effective.Recorders.Count - 1)); }
            Builder?.Reload();
            FilterDb();
        }

        internal void FilterDb()
        {
            if (DbResults == null) return;
            var vid = DbVendor.SelectedIndex > 0 && DbVendor.SelectedIndex - 1 < Store.Effective.Vendors.Count ? Store.Effective.Vendors[DbVendor.SelectedIndex - 1].Id : "";
            DbResults.ItemsSource = Store.Effective.Search(DbSearch.Text ?? "", vid).Select(x => $"{x.v.Name} · {x.t.Models} · {x.t.Main}{(x.t.Sub.Length > 0 ? " | " + x.t.Sub : "")}{(x.t.Origin != "ufficiale" ? "  [" + x.t.Origin + "]" : "")}").ToList();
        }

        internal async Task UpdateDbAsync()
        {
            DbUpdateBtn.IsEnabled = false;
            try { var (o, m) = await Store.UpdateAsync(HttpGetOverride ?? CctvTemplateStore.HttpGet); FileLog.Write("TVCC aggiornamento database: " + m); _ctx.Notify(m, o != CctvDbUpdateOutcome.Updated && o != CctvDbUpdateOutcome.AlreadyCurrent); DbInfo.Text = m; await Task.Delay(1); RefreshDb(); DbInfo.Text = m + "\n" + DbInfo.Text; }
            finally { DbUpdateBtn.IsEnabled = true; }
        }

        internal async Task<string?> ContributeAsync()
        {
            var snip = Store.ContributionSnippet();
            if (!Store.User.Vendors.Any(v => v.Templates.Any(t => t.Origin == "appreso" || t.Origin == "utente"))) { await Dialogs.Show(_ctx.MainWindow, "Non ci sono ancora percorsi appresi o personali da proporre.", Title); return null; }
            var path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), "tvcc-contributo-modelli_" + SafeIo.Stamp(DateTime.Now, true), ".json");
            SafeIo.WriteAllText(path, snip, new UTF8Encoding(false));
            await CopyMenus.Copy(DbResults, snip);
            _ctx.Notify("Contributo salvato in " + path + " e copiato negli appunti (solo marche e percorsi, niente IP né password)", false);
            return path;
        }

        // ---------------------------------------------------------------- sessione XML e rapporto
        Control SessionCard()
        {
            var save = Ui.Btn("Salva sessione XML", async () => await SaveXmlAsync()); save.Name = "tvcc-xml-salva";
            var open = Ui.Btn("Apri sessione XML…", async () =>
            {
                var f = await _ctx.MainWindow.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Sessione TVCC", FileTypeFilter = new[] { new FilePickerFileType("XML") { Patterns = new[] { "*.xml" } } } });
                var p = f.FirstOrDefault()?.TryGetLocalPath(); if (p == null) return;
                try { LoadXml(File.ReadAllText(p)); } catch (Exception ex) { await Dialogs.Show(_ctx.MainWindow, "Sessione non leggibile: " + ex.Message, Title, warning: true); }
            });
            return Ui.Card(new StackPanel { Children = { Ui.TitleBox("Sessione"), Plain("La sessione XML conserva apparati, canali, indirizzi senza credenziali ed esiti delle verifiche, per riprendere il lavoro o per il futuro assistente di migrazione tra registratori.", true), Ui.Row(save, open) } });
        }

        internal async Task<string?> SaveXmlAsync()
        {
            var x = CctvReport.ToXml(Devices, Viewer, Store.Official.DbVersion, Brand.Version);
            var path = SafeIo.FreeFile(SafeIo.EnsureDir(_ctx.ExportDir), "tvcc-sessione_" + SafeIo.Stamp(DateTime.Now, true), ".xml");
            SafeIo.WriteAllText(path, x.Declaration + "\n" + x.ToString(), new UTF8Encoding(false));
            Exporter.Record(_ctx, "tvcc", "TVCC · sessione", new[] { Devices.Count + " apparati", Devices.Sum(d => d.Channels.Count) + " canali" }, path);
            _ctx.Notify("Sessione TVCC salvata: " + path, false);
            await Task.CompletedTask; return path;
        }

        internal void LoadXml(string xml)
        {
            var list = CctvReport.FromXml(System.Xml.Linq.XDocument.Parse(xml));
            Devices.Clear(); Devices.AddRange(list); RefreshDevices();
            Log($"Sessione caricata: {list.Count} apparati. Le credenziali non sono nel file: reinserirle prima di verificare.");
        }

        internal SimpleReport BuildReport() => CctvReport.Build(Devices, Viewer, $"{Store.Official.DbVersion} del {Store.Official.Date}", Snapshots);

        internal void AddManual(CctvDevice proto, CctvChannel ch)
        {
            var d = Devices.FirstOrDefault(x => x.Ip == proto.Ip);
            if (d == null) { d = proto; Devices.Add(d); Devices.Sort((a, b) => CctvEngine.IpKey(a.Ip).CompareTo(CctvEngine.IpKey(b.Ip))); }
            var ex = d.Channels.FirstOrDefault(c => c.Number == ch.Number);
            if (ex == null) d.Channels.Add(ch);
            else { if (ch.Main != null) ex.Main = ch.Main; if (ch.Sub != null) ex.Sub = ch.Sub; }
            d.Channels.Sort((a, b) => a.Number.CompareTo(b.Number));
            RefreshDevices();
        }
        internal NkContext Ctx => _ctx;
    }

    /// <summary>Costruttore di indirizzi RTSP (Esperto): marca e modello dal database con ricerca, URL composto in tempo reale, Copia, Testa, Aggiungi alla lista.</summary>
    internal sealed class CctvBuilderPanel
    {
        readonly CctvModule _m;
        public readonly StackPanel View = new StackPanel();
        internal CheckBox RememberBuilder = null!; internal TextBox Search, Ip, User, Pass, Url, CustomPath; internal ComboBox Model; internal NumericUpDown Port, Channel; internal ComboBox StreamKind; internal TextBlock Result;
        internal List<(CctvVendor v, CctvTemplate t)> Items = new List<(CctvVendor, CctvTemplate)>();
        internal RtspCheck? LastTest; internal string LastTestedUrl = "";

        public CctvBuilderPanel(CctvModule m)
        {
            _m = m;
            Search = Ui.Input("", 200, "cerca marca o modello"); Search.Name = "tvcc-cs-cerca";
            Model = Ui.Combo(460, Array.Empty<object>(), -1); Model.Name = "tvcc-cs-modello";
            Ip = Ui.Input("", 150, "IP"); Ip.Name = "tvcc-cs-ip";
            Port = new NumericUpDown { Name = "tvcc-cs-porta", Minimum = 1, Maximum = 65535, Value = 554, Width = 120, FormatString = "0" };
            User = Ui.Input("admin", 130, "utente"); User.Name = "tvcc-cs-utente";
            Pass = Ui.Input("", 150, "password"); Pass.Name = "tvcc-cs-password"; Pass.PasswordChar = '\u2022';
            Channel = new NumericUpDown { Name = "tvcc-cs-canale", Minimum = 1, Maximum = 512, Value = 1, Width = 110, FormatString = "0" };
            StreamKind = Ui.Combo(150, new object[] { "principale", "secondario" }, 0); StreamKind.Name = "tvcc-cs-flusso";
            CustomPath = Ui.Input("", 300, "percorso personalizzato (facoltativo)"); CustomPath.Name = "tvcc-cs-percorso";
            Url = new TextBox { Name = "tvcc-cs-url", IsReadOnly = true, FontFamily = Ui.Mono, MinWidth = 520, TextWrapping = TextWrapping.Wrap };
            Result = new TextBlock { Name = "tvcc-cs-esito", TextWrapping = TextWrapping.Wrap, Foreground = Ui.Text };
            Search.TextChanged += (_, _) => Reload();
            Model.SelectionChanged += (_, _) => { var it = Cur(); if (it != null) Port.Value = it.Value.t.Port > 0 ? it.Value.t.Port : it.Value.v.RtspPort; Update(); };
            foreach (var t in new[] { Ip, User, Pass, CustomPath }) t.TextChanged += (_, _) => Update();
            Port.ValueChanged += (_, _) => Update(); Channel.ValueChanged += (_, _) => Update(); StreamKind.SelectionChanged += (_, _) => Update();
            var copy = Ui.Btn("Copia", async () => { await CopyMenus.Copy(Url, FullUrl()); m.Ctx.Notify("Indirizzo copiato negli appunti", false); }); copy.Name = "tvcc-cs-copia";
            var test = Ui.Btn("Testa", async () => await TestAsync(), true); test.Name = "tvcc-cs-testa";
            var add = Ui.Btn("Aggiungi alla lista", () => Add()); add.Name = "tvcc-cs-aggiungi";
            View.Children.Add(Ui.Row(Ui.Label("Cerca"), Search, Ui.Label("Marca e modello"), Model));
            View.Children.Add(Ui.Row(Ui.Label("IP"), Ip, Ui.Label("Porta"), Port, Ui.Label("Canale"), Channel, Ui.Label("Flusso"), StreamKind));
            RememberBuilder = _m.RememberBox("tvcc-cs-ricorda");
            View.Children.Add(Ui.Row(Ui.Label("Utente"), User, Ui.Label("Password"), Pass, CustomPath, RememberBuilder));
            Ip.LostFocus += (_, _) => { var c = _m.SavedFor((Ip.Text ?? "").Trim()); if (c != null && (Pass.Text ?? "").Length == 0) { User.Text = c.User; Pass.Text = c.Password; } };
            View.Children.Add(Url); View.Children.Add(Ui.Row(copy, test, add)); View.Children.Add(Result);
            Reload();
        }

        (CctvVendor v, CctvTemplate t)? Cur() => Model.SelectedIndex >= 0 && Model.SelectedIndex < Items.Count ? Items[Model.SelectedIndex] : null;

        public void Reload()
        {
            var keep = Cur();
            Items = _m.Store.Effective.Search(Search.Text ?? "").Where(x => !x.t.Manual).ToList();
            Model.ItemsSource = Items.Select(x => (object)$"{x.v.Name} · {x.t.Models}").ToList();
            var idx = keep == null ? 0 : Items.FindIndex(x => x.v.Id == keep.Value.v.Id && x.t.Id == keep.Value.t.Id);
            Model.SelectedIndex = Items.Count == 0 ? -1 : Math.Max(0, idx);
            Update();
        }

        CctvCredentials? Cred() => (User.Text ?? "").Trim().Length > 0 ? new CctvCredentials((User.Text ?? "").Trim(), Pass.Text ?? "") : null;
        bool Sub => StreamKind.SelectedIndex == 1;

        /// <summary>URL senza credenziali (segnaposto {user}/{pass} nel percorso se il modello li usa).</summary>
        internal string BareUrl()
        {
            var it = Cur(); var host = (Ip.Text ?? "").Trim(); if (host.Length == 0) host = "IP";
            var ch = (int)(Channel.Value ?? 1); var port = (int)(Port.Value ?? 554);
            var custom = (CustomPath.Text ?? "").Trim();
            if (custom.Length > 0) return CctvUrl.Build("rtsp", host, port, CctvTemplateDb.Expand(custom.StartsWith("/") ? custom : "/" + custom, ch));
            if (it == null) return "";
            var path = Sub && it.Value.t.Sub.Length > 0 ? it.Value.t.Sub : it.Value.t.Main;
            return CctvUrl.Build(it.Value.t.Scheme, host, port, CctvTemplateDb.Expand(path, ch));
        }
        internal string FullUrl() => CctvUrl.Apply(BareUrl(), Cred());

        void Update()
        {
            if (Url == null) return;
            var c = Cred();
            Url.Text = c == null ? CctvUrl.Apply(BareUrl(), null) : CctvUrl.Apply(BareUrl(), null, CctvUrl.EncodeUserInfo(c.User), c.Password.Length > 0 ? "\u0001" : "").Replace("\u0001", "\u2022\u2022\u2022\u2022");
            var it = Cur(); var notes = it?.t.Notes.Length > 0 ? it.Value.t.Notes : it?.v.Notes ?? "";
            if (Result != null && LastTestedUrl != BareUrl()) Result.Text = notes;
        }

        internal async Task TestAsync()
        {
            if (!IPAddress.TryParse((Ip.Text ?? "").Trim(), out _)) { Result.Text = "Scrivi l'IP dell'apparato."; return; }
            Result.Text = "prova in corso…";
            LastTest = await _m.Engine.Describe(FullUrl(), Cred(), CancellationToken.None); LastTestedUrl = BareUrl();
            _m.RememberIfAsked(RememberBuilder, (Ip.Text ?? "").Trim(), (User.Text ?? "").Trim(), Pass.Text ?? "");
            var v = LastTest.Video;
            Result.Text = (LastTest.Ok ? "\u2714 " : "\u2716 ") + LastTest.Message + (v != null && v.Fps > 0 ? $" · {v.Fps:0.#} fps" : "") + (LastTest.Audio ? " · con audio" : "");
        }

        internal void Add()
        {
            var ip = (Ip.Text ?? "").Trim(); if (!IPAddress.TryParse(ip, out _)) { Result.Text = "Scrivi l'IP dell'apparato."; return; }
            var it = Cur(); var bare = BareUrl(); var tested = LastTestedUrl == bare ? LastTest : null;
            var s = new CctvStream { Kind = Sub ? "sub" : "main", Url = bare, Source = (CustomPath.Text ?? "").Trim().Length > 0 ? "appreso" : "manuale", Verified = tested?.Ok, VerifyNote = tested?.Message ?? "" };
            if (tested?.Video is { } v) { s.Codec = v.Codec; s.Width = v.Width; s.Height = v.Height; s.Fps = v.Fps; }
            var ch = new CctvChannel { Number = (int)(Channel.Value ?? 1) }; if (s.Kind == "sub") ch.Sub = s; else ch.Main = s;
            if (s.Kind == "sub" && _m.Devices.FirstOrDefault(d => d.Ip == ip)?.Channels.FirstOrDefault(c => c.Number == ch.Number)?.Main == null) { ch.Main = s; ch.Sub = null; s.Kind = "main"; }
            var proto = new CctvDevice { Ip = ip, VendorId = it?.v.Id ?? "", Vendor = it?.v.Name ?? "", RtspPort = (int)(Port.Value ?? 554) };
            _m.AddManual(proto, ch);
            if (tested?.Ok == true && (CustomPath.Text ?? "").Trim().Length > 0 && CctvUrl.TryParse(bare, out _, out _, out _, out var pq))
                if (_m.Store.Learn(it?.v.Id ?? "sconosciuto", it?.v.Name ?? "Marca non riconosciuta", pq, ch.Number, "", s.Kind == "sub")) { _m.RefreshDb(); Result.Text += " · percorso salvato nei modelli personali"; }
            Result.Text = (Result.Text ?? "") + " · aggiunto alla lista";
        }
    }
}
