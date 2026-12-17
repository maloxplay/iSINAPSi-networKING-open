// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

/// <summary>16.10 · interfaccia ridotta della prova cavo: tre passi, Semplice/Esperto, taratura in una riga, menu «Esporta…», «Prossimo cavo», avviso 90 m breve.</summary>
static class Ridotta1610Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL rid1610ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Click(Button? b) { b?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
    static string Dir => Environment.GetEnvironmentVariable("RIDOTTA_SHOTS") ?? Alpha167Ui.ShotDir ?? "";
    static void Shot(Window w, string name)
    {
        var dir = Dir; if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(Alpha167Ui.ShotDir)) return;
        try { Directory.CreateDirectory(dir); for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); var bmp = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w); bmp?.Save(Path.Combine(dir, name)); } catch (Exception ex) { Console.WriteLine("shot " + name + ": " + ex.Message); }
    }
    static void Top(Visual w) { foreach (var sv in w.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible)) sv.Offset = new Vector(sv.Offset.X, 0); Dispatcher.UIThread.RunJobs(); }
    static string All(Visual w) => string.Join("\n", w.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(x => x.Text ?? ""));
    static bool Vis(Visual w, string name) => Find<Control>(w, name)?.IsEffectivelyVisible == true;

    static CableTestResult Mk(CableTestConfig cfg, bool cal, double down = 963, double up = 941)
    {
        var r = Alpha166Ui.Mk(cfg, cal);
        r.Phases.First(p => p.Key == "down").Mbps = down; r.Phases.First(p => p.Key == "up").Mbps = up;
        foreach (var p in r.Phases.Where(p => !p.Udp)) { p.PerSecond.Clear(); for (int i = 0; i < 6; i++) p.PerSecond.Add(p.Mbps * (i == 0 ? 0.35 : i == 1 ? 0.8 : 0.995 + (i % 2) * 0.004)); }
        CableEvaluator.Evaluate(r); return r;
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "nk-rid1610-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
        bool oldStart = CableModule.StartExpertForTest; CableModule.StartExpertForTest = false;
        var oldReader = PowerConditions.Reader; PowerConditions.Reader = new UiFakePower { Source = "ac", Pct = 100, Plan = "Prestazioni elevate" };
        var oldPerf = CableModule.PerfControllerOverride; CableModule.PerfControllerOverride = () => new UiFakePerf { Cur = WindowsPowerPerfController.OverlayBest };
        try
        {
            // finestra principale vera (barra laterale, intestazione, piè di pagina), dimensione di un portatile 13"
            var data = new AppData(); data.Cable!.SuspendWifi = false;
            var mw = new MainWindow(data, oui) { Width = 1470, Height = 920 }; mw.WindowState = WindowState.Normal; mw.Show(); Dispatcher.UIThread.RunJobs();
            var cm = mw.Context.Modules.OfType<CableModule>().First();
            mw.Show(cm.Id); Dispatcher.UIThread.RunJobs(); mw.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            Visual w = mw;
            var errV = mw.GetVisualDescendants().OfType<SelectableTextBlock>().FirstOrDefault(x => (x.Text ?? "").StartsWith("Errore nel modulo"));
            if (errV != null) Console.WriteLine("ERRORE VISTA: " + errV.Text + "\n" + string.Concat(File.ReadAllText(Diag.FilePath).Split("Apertura modulo").Last().Take(3000)));
            cm.CalibrationAskOverride = () => Task.FromResult(true);

            // ---- avvio: sempre Semplice, passo 1, parametri nascosti ma raggiungibili da ⓘ
            True(!cm.Expert && cm.Step == 1, "avvio in Semplice al passo 1");
            True(Vis(w, "cavo-modo-semplice") && Vis(w, "cavo-modo-esperto") && Vis(w, "cavo-passo-1") && Vis(w, "cavo-passo-2") && Vis(w, "cavo-passo-3"), "selettore Semplice/Esperto e i tre passi visibili");
            True(Vis(w, "cavo-passo-prepara") && !Vis(w, "cavo-passo-prova") && !Vis(w, "cavo-passo-risultati"), "solo il passo «Prepara» visibile");
            True(!Vis(w, "cavo-durata") && !Vis(w, "cavo-flussi") && !Vis(w, "cavo-nota") && !Vis(w, "cavo-registro"), "Semplice: parametri, flussi TCP e note tecniche nascosti");
            var pi = Find<Button>(w, "cavo-parametri-info")!;
            True(pi.IsEffectivelyVisible && CableModule.InfoText(pi).Contains("Flussi TCP") && CableModule.InfoText(pi).Contains("UDP"), "ⓘ parametri: flussi TCP e UDP raggiungibili");
            True(CableModule.InfoText(Find<Button>(w, "cavo-nota-info")!) == CableReport.Disclaimer, "ⓘ accanto al titolo: nota tecnica (avvertenza)");
            True(Find<Button>(w, "cavo-avvia")!.IsEffectivelyVisible, "pulsante «Avvia test» visibile");

            cm.NewSessionForTest(tmp, "Wifi2", "Studio Rossi Srl"); cm.SetForTest(2, 2, "192.168.10.2", 5201, "Pi");
            cm.RunnerOverride = (cfg, ct) => Task.FromResult(Mk(cfg, cfg.IsCalibration));
            Dispatcher.UIThread.RunJobs();
            True((Find<TextBlock>(w, "cavo-altrocapo")!.Text ?? "").Contains("192.168.10.2 · porta 5201"), "riga «Altro capo»: server di test, IP e porta");
            True(!Vis(w, "cavo-altrocapo-scheda"), "Semplice: configurazione completa dell'altro capo chiusa");
            Click(Find<Button>(w, "cavo-altrocapo-cambia")); True(Vis(w, "cavo-altrocapo-scheda") && Vis(w, "cavo-ip"), "«Cambia» apre la configurazione dell'altro capo");
            Click(Find<Button>(w, "cavo-altrocapo-cambia")); True(!Vis(w, "cavo-altrocapo-scheda"), "«Cambia» di nuovo la richiude");
            True((Find<TextBlock>(w, "cavo-taratura-stato")!.Text ?? "") == "Nessuna taratura", "taratura: «Nessuna taratura» prima della taratura");

            // ---- taratura: una riga con pallino verde, dettagli espandibili
            Alpha166Ui.Wait(cm.Run(null, true), 30000); Dispatcher.UIThread.RunJobs();
            True(cm.Step == 1, "dopo la taratura si torna a «Prepara»");
            var dot = Find<Border>(w, "cavo-taratura-pallino")!;
            True((Find<TextBlock>(w, "cavo-taratura-stato")!.Text ?? "") == "Taratura valida" && dot.Background is ISolidColorBrush sb && sb.Color == Color.Parse("#B0FF00"), "taratura valida: pallino verde");
            var row = Find<TextBlock>(w, "cavo-taratura-riga")!.Text ?? "";
            True(row.Contains("↓963") && row.Contains("↑941") && row.Contains("T1"), "riga taratura: ↓963 ↑941 e T1 (" + row + ")");
            True(!Vis(w, "cavo-taratura-dettagli-pannello") && !Vis(w, "cavo-taratura-info"), "dettagli della taratura chiusi");
            Click(Find<Button>(w, "cavo-taratura-dettagli"));
            var calTxt = All(w);
            True(Vis(w, "cavo-taratura-dettagli-pannello") && calTxt.Contains("90% della taratura") && calTxt.Contains("Ping lungo · perdita") && calTxt.Contains("CRONOLOGIA") == false, "dettagli: soglie in vigore");
            True(Vis(w, "cavo-taratura-T1") && Vis(w, "cavo-taratura-auto") && Vis(w, "cavo-sospendi-wifi") && Vis(w, "cavo-massime-prestazioni") && Vis(w, "cavo-taratura-avvia"), "dettagli: cronologia, riuso, Wi-Fi, prestazioni e «Rifai taratura…»");
            True(calTxt.Contains("TARATURA ATTIVA · T1") && calTxt.Contains("963") && calTxt.Contains("Mbit/s nei due sensi"), "dettagli: tessere della taratura attiva");
            Top(w); { var pnl = Find<Control>(w, "cavo-taratura-dettagli-pannello")!; var sv0 = pnl.GetVisualAncestors().OfType<ScrollViewer>().First(); var pt = pnl.TranslatePoint(new Point(0, 0), (Visual)sv0.Content!); if (pt != null) sv0.Offset = new Vector(0, Math.Max(0, pt.Value.Y - 150)); Dispatcher.UIThread.RunJobs(); }
            Shot(mw, "E-taratura-dettagli.png");
            Click(Find<Button>(w, "cavo-taratura-chiudi")); True(!Vis(w, "cavo-taratura-dettagli-pannello"), "«Chiudi» richiude i dettagli");

            // ---- campi del cavo e avviso 90 m breve con la norma nell'ⓘ
            Find<TextBox>(w, "cavo-etichetta")!.Text = "Presa P2 – Sala riunioni"; Find<TextBox>(w, "cavo-presa")!.Text = "P2";
            Find<TextBox>(w, "cavo-lunghezza")!.Text = "95,5"; Find<TextBox>(w, "cavo-ubicazione")!.Text = "Sala riunioni, piano terra"; Find<TextBox>(w, "cavo-note")!.Text = "Cavo nel controsoffitto";
            Dispatcher.UIThread.RunJobs();
            var warn = Find<TextBlock>(w, "cavo-lunghezza-avviso")!;
            True(Vis(w, "cavo-lunghezza-striscia") && warn.IsEffectivelyVisible && (warn.Text ?? "").Contains("90 m") && (warn.Text ?? "").Contains("non cambia") && !(warn.Text ?? "").Contains("TIA") && (warn.Text ?? "").Length < 120, "avviso 90 m breve, senza la norma nel testo");
            var norm = CableModule.InfoText(Find<Button>(w, "cavo-lunghezza-norma")!);
            True(norm.Contains("TIA-568") && norm.Contains("ISO/IEC 11801") && norm.Contains("100 m"), "ⓘ dell'avviso: norma TIA-568 / ISO/IEC 11801");
            True((Find<TextBlock>(w, "cavo-pronto-titolo")!.Text ?? "") == "Tutto pronto per Presa P2 – Sala riunioni", "«Tutto pronto per …» con il nome del cavo");
            True((Find<TextBlock>(w, "cavo-pronto-info")!.Text ?? "").Contains("Durata prevista") && (Find<TextBlock>(w, "cavo-pronto-info")!.Text ?? "").Contains("Wifi2"), "durata prevista e lavorazione");
            Top(w);
            var sv = Find<Control>(w, "cavo-passo-prepara")!.GetVisualAncestors().OfType<ScrollViewer>().First();
            var ready = Find<Control>(w, "cavo-pronto")!; var rb = ready.TranslatePoint(new Point(0, ready.Bounds.Height), sv);
            True(rb != null && rb.Value.Y <= sv.Viewport.Height + 1, $"Semplice, passo 1 a 1470×920: tutto visibile senza scorrere, «Avvia test» compreso ({rb?.Y:0} ≤ {sv.Viewport.Height:0}; contenuto {sv.Extent.Height:0})");
            Shot(mw, "A-prepara-semplice.png");

            // ---- passo 2: prova in corso (fasi, avanzamento, Ferma)
            var tcs = new TaskCompletionSource<CableTestResult>();
            cm.RunnerOverride = (cfg, ct) => tcs.Task;
            var run = cm.Run(null, false); Dispatcher.UIThread.RunJobs();
            { var sw0 = System.Diagnostics.Stopwatch.StartNew(); while (cm.Step != 2 && !run.IsCompleted && sw0.ElapsedMilliseconds < 5000) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); } }
            if (cm.Step != 2) Console.WriteLine($"DBG run: step={cm.Step} done={run.IsCompleted} hint={cm.LabelHintForTest} nocal={cm._lastNoCalMsg}");
            True(cm.Step == 2 && Vis(w, "cavo-passo-prova") && Vis(w, "cavo-tachimetro") && Vis(w, "cavo-ferma"), "Avvia test → passo 2 con tachimetro e «Ferma la prova»");
            var live = Mk(cm.ReadConfig(), false, 963, 937);
            cm.PhaseForTest("preparazione del collegamento e ping a riposo (15 pacchetti)", 8, 0, 0, 0.3, live);
            cm.PhaseForTest("TCP download (server di test → questo host), 4 flussi, 5 s", 30, 963, 0, 0.3, live);
            cm.PhaseForTest("TCP upload (questo host → server di test), 4 flussi, 5 s", 52, 963, 937, 0.3, live);
            var ph = All(Find<Control>(w, "cavo-fasi")!);
            True(ph.Contains("Download TCP") && ph.Contains("963 Mbit/s") && ph.Contains("Upload TCP") && ph.Contains("937 Mbit/s") && ph.Contains("in attesa"), "fasi: download fatto, upload in corso, le altre in attesa");
            True((Find<TextBlock>(w, "cavo-fase-n")!.Text ?? "") == "fase 3 di 5", "chip «fase 3 di 5»");
            True((Find<TextBlock>(w, "cavo-tempo")!.Text ?? "").Contains("/ ≈"), "tempo trascorso e durata prevista");
            Top(w); Shot(mw, "B-prova-in-corso.png");
            tcs.SetResult(Mk(cm.ReadConfig(), false, 957, 938)); Alpha166Ui.Wait(run, 30000); Dispatcher.UIThread.RunJobs();

            // ---- passo 3: esito, tessere, elenco, Esporta…
            True(cm.Step == 3 && Vis(w, "cavo-passo-risultati"), "a prova finita → passo 3 «Risultati»");
            True((Find<TextBlock>(w, "cavo-esito-parola")!.Text ?? "").Contains("CONFORME") && (Find<TextBlock>(w, "cavo-esito")!.Text ?? "").Contains("CONFORME"), "esito CONFORME nel riquadro");
            var sub = Find<TextBlock>(w, "cavo-esito-dettaglio")!.Text ?? "";
            True(sub.Contains("Link negoziato a 1 Gbit/s full duplex") && sub.Contains("lunghezza 95,5 m") && sub.Contains("90 m"), "sotto l'esito: link e lunghezza (" + sub + ")");
            True((Find<TextBlock>(w, "cavo-kpi-download")!.Text ?? "") == "957" && (Find<TextBlock>(w, "cavo-kpi-upload")!.Text ?? "") == "938", "tessere ↓957 ↑938");
            True(Find<TextBlock>(w, "cavo-kpi-download")!.Foreground is ISolidColorBrush d1 && d1.Color == Color.Parse("#B0FF00") && Find<TextBlock>(w, "cavo-kpi-upload")!.Foreground is ISolidColorBrush u1 && u1.Color == Color.Parse("#6D28D9"), "colori: download #B0FF00, upload #6D28D9");
            True((Find<TextBlock>(w, "cavo-risultati-totali")!.Text ?? "") == "1 prova · 1 conforme", "totali al singolare: «1 prova · 1 conforme»");
            True(Vis(w, "cavo-riga-1") && Vis(w, "cavo-riga-ripeti") && Vis(w, "cavo-riga-rinomina") && Vis(w, "cavo-riga-elimina") && Vis(w, "cavo-prossimo") && Vis(w, "cavo-esporta"), "elenco e azioni: Ripeti, Rinomina, Elimina, Prossimo cavo, Esporta…");
            True(!Vis(w, "cavo-lavorazione-completo") && !Vis(w, "cavo-scheda-cliente") && !Vis(w, "cavo-lavorazione-riepilogo"), "Semplice: un solo pulsante «Esporta…» (niente file di pulsanti)");
            var tab = All(Find<Control>(w, "cavo-tabella-scorrevole")!);
            True(tab.Contains("Presa / punto rete") && tab.Contains("↓ Download") && tab.Contains("95,5 ⚠") && tab.Contains("CONFORME") && !tab.Contains("Jitter ms"), "Semplice: tabella con le colonne essenziali");
            Top(w); Shot(mw, "C-risultati.png");
            var menu = Find<Border>(w, "cavo-esporta-menu")!;
            Click(Find<Button>(w, "cavo-esporta"));
            var mt = All(menu);
            True(menu.IsEffectivelyVisible && mt.Contains("Questa prova") && mt.Contains("Riepilogo sintetico") && mt.Contains("Lavorazione completa") && mt.Contains("Scheda cliente") && mt.Contains("Relazione tecnica") && mt.Contains("Apri cartella"), "menu «Esporta…»: tutti i tipi di rapporto");
            True(new[] { "prova-pdf", "prova-html", "prova-csv", "sintetico-pdf", "sintetico-html", "sintetico-csv", "completo-pdf", "cliente-pdf", "cliente-html", "relazione-pdf", "relazione-html" }.All(k => Vis(w, "cavo-esporta-" + k)), "menu «Esporta…»: formati PDF/HTML/CSV per ogni tipo");
            Top(w); Shot(mw, "C-risultati-esporta-menu.png");
            var folder = cm.Session!.Folder;
            var before = Directory.GetFiles(folder).ToHashSet();
            Click(Find<Button>(w, "cavo-esporta-sintetico-pdf"));
            var sw = System.Diagnostics.Stopwatch.StartNew(); while (cm.ExportedForTest.Length == 0 && sw.ElapsedMilliseconds < 60000) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }
            var added = Directory.GetFiles(folder).Where(f => !before.Contains(f) && !f.EndsWith("session.json") && !Path.GetFileName(f).StartsWith("riepilogo") && !Path.GetFileName(f).StartsWith("dettaglio")).ToList();
            True(!menu.IsVisible && cm.ExportedForTest.EndsWith(".pdf") && File.Exists(cm.ExportedForTest) && added.Count == 1 && added[0].EndsWith(".pdf"), "Riepilogo sintetico · PDF: solo il PDF (" + string.Join(", ", added.Select(Path.GetFileName)) + ")");
            True(Vis(w, "cavo-esportato") && (Find<TextBlock>(w, "cavo-esportato-testo")!.Text ?? "").Contains(".pdf"), "riga «Esportato: …» con Apri file / Apri cartella");
            before = Directory.GetFiles(folder).ToHashSet();
            Click(Find<Button>(w, "cavo-esporta")); Click(Find<Button>(w, "cavo-esporta-relazione-html"));
            sw.Restart(); while (!(cm.ExportedForTest.EndsWith(".html")) && sw.ElapsedMilliseconds < 60000) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }
            added = Directory.GetFiles(folder).Where(f => !before.Contains(f) && !f.EndsWith("session.json") && !Path.GetFileName(f).StartsWith("riepilogo") && !Path.GetFileName(f).StartsWith("dettaglio")).ToList();
            True(added.Count == 1 && added[0].EndsWith(".html") && Path.GetFileName(added[0]).StartsWith(CableSessionExports.ReportStem), "Relazione tecnica · HTML: solo l'HTML");
            Click(Find<Button>(w, "cavo-esporta")); Click(Find<Button>(w, "cavo-esporta-prova-csv"));
            sw.Restart(); while (!(cm.ExportedForTest.EndsWith(".csv")) && sw.ElapsedMilliseconds < 30000) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }
            True(cm.ExportedForTest.EndsWith(".csv") && File.Exists(cm.ExportedForTest), "Questa prova · CSV");

            // ---- prova non conforme (bozza C2)
            cm.NextCableStep(); Dispatcher.UIThread.RunJobs();
            True(cm.Step == 1 && (Find<TextBox>(w, "cavo-etichetta")!.Text ?? "") == "" && (Find<TextBox>(w, "cavo-lunghezza")!.Text ?? "") == "" && (Find<TextBox>(w, "cavo-presa")!.Text ?? "") == "", "«Prossimo cavo»: passo 1, nome (presa, lunghezza) vuoti");
            True(Find<ComboBox>(w, "cavo-categoria")!.SelectedIndex == 2, "«Prossimo cavo»: la categoria resta");
            cm.RunnerOverride = (cfg, ct) => Task.FromResult(Mk(cfg, false, 412, 398));
            Find<TextBox>(w, "cavo-etichetta")!.Text = "Presa D7 – Magazzino"; Find<TextBox>(w, "cavo-lunghezza")!.Text = "61";
            Alpha166Ui.Wait(cm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
            True(cm.Step == 3 && (Find<TextBlock>(w, "cavo-esito-parola")!.Text ?? "").Contains("NON CONFORME"), "seconda prova: NON CONFORME");
            True(Find<TextBlock>(w, "cavo-kpi-download")!.Foreground is ISolidColorBrush d2 && d2.Color == Color.Parse("#F87171"), "non conforme: download sotto soglia in rosso");
            Top(w); Shot(mw, "C2-risultati-non-conforme.png");

            // ---- Esperto: tutto come prima
            Click(Find<Button>(w, "cavo-modo-esperto"));
            True(cm.Expert, "Esperto attivato");
            True(Vis(w, "cavo-lavorazione-completo") && Vis(w, "cavo-lavorazione-sintetico") && Vis(w, "cavo-lavorazione-relazione") && Vis(w, "cavo-scheda-cliente") && Vis(w, "cavo-riga-mostra"), "Esperto: tutti i pulsanti di esportazione di prima");
            var tabE = All(Find<Control>(w, "cavo-tabella-scorrevole")!);
            True(tabE.Contains("TCP ↓ Mbit/s · MB/s") && tabE.Contains("Jitter ms") && tabE.Contains("UDP persi %"), "Esperto: tabella con tutte le colonne");
            cm.GoStep(1); Dispatcher.UIThread.RunJobs();
            True(Vis(w, "cavo-durata") && Vis(w, "cavo-flussi") && Vis(w, "cavo-modalita") && Vis(w, "cavo-scheda") && Vis(w, "cavo-nota") && Vis(w, "cavo-altrocapo-scheda") && Vis(w, "cavo-scala") && Vis(w, "cavo-lavorazione-nuova"), "Esperto: parametri, scheda di rete, nota, altro capo, velocità di riferimento");
            Find<TextBox>(w, "cavo-etichetta")!.Text = "Presa P3 – Ufficio"; Dispatcher.UIThread.RunJobs();
            Top(w); Shot(mw, "D-prepara-esperto.png");
            cm.GoStep(2); Dispatcher.UIThread.RunJobs();
            True(Vis(w, "cavo-registro"), "Esperto: registro della prova al passo 2");
            Click(Find<Button>(w, "cavo-modo-semplice")); True(!cm.Expert && !Vis(w, "cavo-registro"), "di nuovo Semplice");

            // ---- giustificazione: testi a capo giustificati
            cm.GoStep(1); Dispatcher.UIThread.RunJobs();
            var wrapped = w.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.TextWrapping == TextWrapping.Wrap && !t.Classes.Contains("nojust") && (t.Text ?? "").Length > 0 && t.TextAlignment != TextAlignment.Center && t.TextAlignment != TextAlignment.Right).ToList();
            True(wrapped.Count > 3 && wrapped.All(t => t.TextAlignment == TextAlignment.Justify), "testi a capo giustificati (" + string.Join(" | ", wrapped.Where(t => t.TextAlignment != TextAlignment.Justify).Select(t => t.Name + ":" + t.Text).Take(3)) + ")");
            True(!All(w).Contains("Terminat"), "nessun «server di test» visibile");
            mw.Close(); Dispatcher.UIThread.RunJobs();

            // ---- la modalità non viene ricordata: nuova finestra di nuovo in Semplice
            var w2 = new Window { Width = 1400, Height = 900 };
            var cm2 = new CableModule(); cm2.Initialize(new NkContext(data, oui, w2)); w2.Content = cm2.CreateView(); w2.Show(); Dispatcher.UIThread.RunJobs();
            True(!cm2.Expert && cm2.Step == 1, "riavvio: di nuovo Semplice (modalità non ricordata)");
            w2.Close();
        }
        finally
        {
            CableModule.StartExpertForTest = oldStart; PowerConditions.Reader = oldReader; CableModule.PerfControllerOverride = oldPerf;
            try { Directory.Delete(tmp, true); } catch { }
        }
        return (ok, fail);
    }
}
