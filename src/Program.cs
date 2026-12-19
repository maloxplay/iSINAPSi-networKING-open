// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Reflection;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking
{
    internal sealed class App : Application
    {
        public App() { Name = Brand.Name; }

        public override void Initialize()
        {
            Name = Brand.Name;
            Styles.Add(new FluentTheme());
            Styles.Add(new StyleInclude(new Uri("avares://ISinapsiNetworking/")) { Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml") });
            RequestedThemeVariant = ThemeVariant.Dark;
            // alpha14.2: +1 pt a tutti i controlli che usano il carattere base del tema (pulsanti, caselle, elenchi, menu)
            Resources["ControlContentThemeFontSize"] = UI.Ui.BaseFont;
            // alpha16.6: i pulsanti ▲▼ del NumericUpDown (tema Fluent, affiancati) occupano ~68 px: con Width 90 restavano ~22 px per il numero,
            // che non si leggeva. Larghezza minima comune a tutti i NumericUpDown dell'app (3-6 cifre ben visibili) e numero allineato a destra.
            var nud = new Avalonia.Styling.Style(x => x.OfType<Avalonia.Controls.NumericUpDown>());
            nud.Setters.Add(new Avalonia.Styling.Setter(Avalonia.Controls.Primitives.TemplatedControl.MinWidthProperty, 130.0));
            nud.Setters.Add(new Avalonia.Styling.Setter(Avalonia.Controls.NumericUpDown.TextAlignmentProperty, Avalonia.Media.TextAlignment.Right));
            var nudText = new Avalonia.Styling.Style(x => x.OfType<Avalonia.Controls.NumericUpDown>().Template().OfType<Avalonia.Controls.TextBox>().Name("PART_TextBox"));
            nudText.Setters.Add(new Avalonia.Styling.Setter(Avalonia.Controls.TextBox.TextAlignmentProperty, Avalonia.Media.TextAlignment.Right));
            Styles.Add(nudText);
            // il tema imposta TextAlignment come valore locale: uno stile non basta, si forza (priorità Style) su ogni NumericUpDown quando entra nell'albero visuale
            Avalonia.Controls.NumericUpDown.LoadedEvent.AddClassHandler<Avalonia.Controls.NumericUpDown>((n, _) =>
            {
                n.SetValue(Avalonia.Controls.NumericUpDown.TextAlignmentProperty, Avalonia.Media.TextAlignment.Right, Avalonia.Data.BindingPriority.Style);
                foreach (var tb in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(n).OfType<Avalonia.Controls.TextBox>())
                    if (tb.Name == "PART_TextBox") tb.SetValue(Avalonia.Controls.TextBox.TextAlignmentProperty, Avalonia.Media.TextAlignment.Right, Avalonia.Data.BindingPriority.Style);
            });
            Styles.Add(nud);
            // alpha16.9: testi che vanno a capo GIUSTIFICATI (senza sillabazione) in tutta l'interfaccia. Eccezioni: blocchi a spaziatura fissa (registri, colonne allineate),
            // testi già centrati o a destra, contenuti dei pulsanti, schede (intestazioni) e celle di tabella/griglia.
            Avalonia.Controls.TextBlock.LoadedEvent.AddClassHandler<Avalonia.Controls.TextBlock>((t, _) => JustifyUi.Apply(t));
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                // alpha13: accanto all'exe non si può salvare (ZIP, cartella temporanea o non scrivibile) → messaggio breve PRIMA di tutto:
                // scegliere a mano una cartella oppure uscire per estrarre/spostare l'exe. Nessuna riserva automatica.
                if (AppPaths.LaunchWarning is { } lw)
                {
                    d.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => LaunchPrompt.Ask(lw).ContinueWith(t =>
                    {
                        if (!t.Result) { d.Shutdown(2); return; }
                        Begin(d, late: true);
                    }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext()));
                }
                else Begin(d, late: false);
            }
            base.OnFrameworkInitializationCompleted();
        }

        private static void Begin(IClassicDesktopStyleApplicationLifetime d, bool late)
        {
            {
                // GPL-3.0: nessuna accettazione obbligatoria al primo avvio (la licenza è consultabile in «Informazioni»)
                StartMain(d); if (late) { d.MainWindow!.Show(); d.ShutdownMode = ShutdownMode.OnMainWindowClose; }
            }
        }

        private static void StartMain(IClassicDesktopStyleApplicationLifetime d)
        {
            {
                var data = Program.LoadData(out var warning);
                OuiDb oui;
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("oui.tsv.gz")!) oui = OuiDb.Load(s);
                var w = new MainWindow(data, oui);
                // eccezioni nei gestori dell'interfaccia: registrate e mostrate sulla barra di stato invece di chiudere il programma
                Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (s, e) =>
                {
                    Diag.Write("Interfaccia", e.Exception); FileLog.Write("Errore interfaccia: " + e.Exception.Message);
                    try { w.Context.Notify($"⚠ Errore: {e.Exception.Message} (dettagli in {Diag.FilePath})", true); } catch { }
                    e.Handled = true;
                };
                d.MainWindow = w;
                // alpha14.2: se la sessione precedente si è chiusa per un errore, lo si dice all'avvio con il percorso del registro
                if (CrashLog.PendingNotice() is string crash) w.Opened += (o, e) => w.Context.Notify(crash, true);
#if MOCKUP
                w.Opened += (o, e) => Mockup.Apply(w);
#endif
                if (warning != null) w.Opened += (o, e) => _ = Dialogs.Show(w, warning, Brand.Name, warning: true);
                // alpha16.10: riserva nei Documenti o dati copiati da una vecchia posizione nel profilo → avviso
                if (AppPaths.StartupNotice is { } sn) w.Opened += (o, e) => w.Context.Notify(sn, true);
                // unica azione di sistema all'avvio: riattiva una scheda lasciata disattivata da un lampeggio porta interrotto a forza
                if (OperatingSystem.IsWindows()) w.Opened += (o, e) => { _ = Modules.CableModule.RecoverBlinkAsync(w.Context.Os, t => w.Context.Notify(t, t.StartsWith("⚠"))); _ = Modules.CableModule.RecoverWifiAsync(w.Context.Os, t => w.Context.Notify(t, t.StartsWith("⚠"))); Modules.CableModule.RecoverPerf(t => w.Context.Notify(t, t.StartsWith("⚠"))); };   // alpha16.7: anche il Wi-Fi sospeso da una prova interrotta
#if !MOCKUP
                // alpha14: a ogni apertura, scelta della lavorazione (nuovo / riapri / salta)
                if (UI.JobDialog.AtStartup && AppPaths.Writable) w.Opened += (o, e) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = UI.JobDialog.Show(w.Context, true), Avalonia.Threading.DispatcherPriority.Background);
#endif
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // Istanza elevata per la sola configurazione della scheda (nessuna interfaccia, accetta solo profili validati).
            if (args.Length > 0 && args[0] == "--elevato")
                return OperatingSystem.IsWindows() ? Platform.Windows.Elevated.Entry(args) : 2;
#if MOCKUP
            // Solo build di prova (mai nel rilascio): scansione senza interfaccia, risultati su stdout.
            if (args.Length >= 3 && args[0] == "--prova-scansione") return ProvaScansione(args[1], args[2], args.Length > 3 ? args[3] : null);
            if (args.Length >= 2 && args[0] == "--prova-cavo") return ProvaCavo(args);
#endif
            AppDomain.CurrentDomain.UnhandledException += (s, e) => CrashLog.Fatal(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()), e.IsTerminating);
            var unobserved = new Core.LogThrottle(10, System.TimeSpan.FromMinutes(1)); // 16.16: mai raffiche di megabyte nel log (blocco della 16.15)
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                e.SetObserved();
                if (!unobserved.ShouldWrite(e.Exception, out var summary)) { if (summary != null) Diag.Write("Task non osservato", new System.Exception(summary)); return; }
                if (summary != null) Diag.Write("Task non osservato · " + summary);
                Diag.Write("Task non osservato (i successivi uguali non vengono registrati)", e.Exception);
            };
            Diag.Write("Avvio");
            FileLog.Write($"Avvio {Brand.Name} {Brand.Version} ({(AppPaths.Portable ? "portable" : "installata")}) dati={AppPaths.Data}");
            try { KnownHosts.Migrate(AppPaths.KnownHosts); } catch { }
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

#if MOCKUP
        private static int ProvaScansione(string range, string mode, string? ports)
        {
            OuiDb oui;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("oui.tsv.gz")!) oui = OuiDb.Load(s);
            var p = mode == "approfondita" ? ScanProfile.DeepScan() : mode == "lampo" ? ScanProfile.Lampo() : ScanProfile.Quick();
            if (ports != null) p.Ports = ports;
            var targets = IpRange.Expand(range);
            var list = new System.Collections.Generic.List<HostResult>();
            var sc = new Scanner(oui, p) { ScanDeadHosts = Environment.GetEnvironmentVariable("NK_MORTI") == "1", SnmpCommunity = Environment.GetEnvironmentVariable("NK_SNMP") ?? "" };
            var sim = Environment.GetEnvironmentVariable("NK_ARP") ?? "";
            if (sim.Length > 0) sc.ArpResolver = new Platform.Unix.ProvaArp(sim);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Console.WriteLine($"stima {ScanEstimate.Format(ScanEstimate.Before(p, targets.Count, sc.Ports.Count))}");
            double first = -1, phase1 = -1; int reports = 0, progressReports = 0;
            sc.RunAsync(targets, new SyncProgress<HostResult>(h =>
            {
                lock (list)
                {
                    reports++; if (first < 0) first = sw.Elapsed.TotalSeconds;
                    int i = list.FindIndex(x => x.Ip == h.Ip); if (i >= 0) list[i] = h; else list.Add(h); // la seconda segnalazione sostituisce l'istantanea
                }
            }), new SyncProgress<ScanProgress>(x => { System.Threading.Interlocked.Increment(ref progressReports); if (phase1 < 0 && x.Discovered >= x.Targets && x.Targets > 0) phase1 = sw.Elapsed.TotalSeconds; }), System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            list.Sort((a, b) => a.Ip.CompareTo(b.Ip));
            Console.WriteLine($"durata {sw.Elapsed.TotalSeconds:0.0} s, sonde {sc.Probes}, primo host {first:0.00} s, rilevamento finito {phase1:0.00} s, segnalazioni host {reports}, avanzamenti {progressReports}");
            foreach (var h in list) { Console.WriteLine($"{h.IpText} [{h.State}] nome={h.DisplayName} tipo={h.DeviceType} os={h.OsGuess}"); foreach (var sv in h.Services()) Console.WriteLine($"   {sv.port}/{sv.service} {sv.detail}"); Console.WriteLine("   " + h.ExtraText()); }
            var r = new ScanReport { Range = range, ProfileName = p.Name, ProfileDescription = p.Describe(sc.Ports.Count), Duration = sw.Elapsed, Scanned = targets.Count, Hosts = list };
            System.IO.File.WriteAllBytes("/tmp/nk-prova.pdf", Report.PdfReport.Render(r, Report.PdfReport.LoadLogo()));
            return 0;
        }
        // Solo build di prova: passi del test cavo uno alla volta (per Wine), uscita su stdout e file in /tmp.
        private static int ProvaCavo(string[] a)
        {
            var step = a[1]; var host = a.Length > 2 ? a[2] : "10.88.0.2";
            void P(string s) { Console.WriteLine(s); Console.Out.Flush(); }
            try
            {
                if (step == "link" || step == "tutto")
                {
                    P("wired: " + string.Join(", ", ISinapsiNetworking.LinkProbe.Wired().Select(n => n.Name + "/" + n.Speed)));
                    var ip = Net.CableRunner.LocalIpFor(host); P("ip locale " + ip);
                    var s = ISinapsiNetworking.LinkProbe.Read("", ip);
                    P(s == null ? "lettura nulla" : $"{s.Name} {s.Description} up={s.Up} {s.SpeedMbps} {s.Duplex} mtu={s.Mtu} rx={s.InPackets} err={s.InErrors} src={s.Source}");
                }
                if (step == "ping" || step == "tutto")
                {
                    for (int i = 0; i < 3; i++) P("ping32 " + Net.CableRunner.DefaultPing(host, 32, 1000, false).GetAwaiter().GetResult());
                    P("ping1472 DF " + Net.CableRunner.DefaultPing(host, 1472, 1000, true).GetAwaiter().GetResult());
                }
                if (step == "iperf" || step == "tutto")
                {
                    var r = Net.Iperf3Client.RunAsync(host, 5201, new Net.Iperf3Request { Seconds = 3, Streams = 4, Bidir = true }, P, null, System.Threading.CancellationToken.None, "prova").GetAwaiter().GetResult();
                    P($"bidir su {r.Up?.Mbps:0.0} giu {r.Down?.Mbps:0.0}");
                    var u = Net.Iperf3Client.RunAsync(host, 5201, new Net.Iperf3Request { Udp = true, Seconds = 3, Streams = 1, Reverse = true, BitrateBps = 300_000_000 }, P, null, System.Threading.CancellationToken.None, "prova").GetAwaiter().GetResult();
                    P($"udp R {u.Down?.Mbps:0.0} persi {u.Down?.LostPercent:0.000}% jitter {u.Down?.JitterMs:0.000}");
                }
                if (step == "cavo")
                {
                    var c = new Net.CableTestConfig { Host = host, Terminator = (Net.CableTerminator)int.Parse(a.Length > 3 ? a[3] : "2"), Seconds = 4, PingCount = 10, LinkOnlySeconds = 15, TerminatorModel = "Raspberry Pi 4 (banco Wine)" };
                    var run = new Net.CableRunner { ReadLink = ISinapsiNetworking.LinkProbe.Read, Log = P, ClientVersion = "iSINAPSi-networKING-" + Brand.Version };
                    if (OperatingSystem.IsWindows()) { Net.CableRunner.BoundIcmpPing ??= ISinapsiNetworking.Platform.Windows.BoundIcmp.Ping; Net.CableRunner.ArpWarm ??= ISinapsiNetworking.Platform.Windows.BoundIcmp.ArpResolve; Net.CableRunner.IcmpLastCode ??= () => ISinapsiNetworking.Platform.Windows.BoundIcmp.LastCode; }
                    var r = run.RunAsync(c, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
                    P("ESITO " + Net.CableEvaluator.VerdictText(r.Verdict)); foreach (var f in r.Findings) P($"  {f.Mark} {f.Text}");
                    var dir = a.Length > 4 ? a[4] : System.IO.Path.GetTempPath();
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, "wine-cavo.pdf"), Report.CableReport.Pdf(r, "Tecnico: prova Wine", Report.PdfReport.LoadLogo()));
                    System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "wine-cavo.html"), Report.CableReport.Html(r, "Tecnico: prova Wine"));
                    P("scritti PDF e HTML in " + dir);
                }
                return 0;
            }
            catch (Exception ex) { P("ECCEZIONE " + ex); return 3; }
        }
        private sealed class SyncProgress<T> : IProgress<T> { private readonly Action<T> _a; public SyncProgress(Action<T> a) { _a = a; } public void Report(T v) => _a(v); }
#endif

        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

        public static AppData LoadData(out string? warning)
        {
            warning = null;
            try { return JsonStore.Load<AppData>(AppPaths.DataFile); }
            catch (Exception ex)
            {
                var bad = AppPaths.DataFile + ".illeggibile-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                try { File.Copy(AppPaths.DataFile, bad, true); } catch { }
                warning = $"Il file dei dati non è leggibile ({ex.Message}). Ne è stata conservata una copia:\n{bad}\n\nSi parte con dati vuoti (eventuale copia .bak nella stessa cartella).";
                FileLog.Write(warning);
                return new AppData();
            }
        }
    }
}
