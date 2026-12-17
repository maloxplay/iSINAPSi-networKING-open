// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Threading;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

/// <summary>alpha16.9: ping a riposo assestato/ripetuto, «DA RIPETERE», condizioni senza doppioni, percentuali ≤ 100% e MB/s nell'interfaccia.</summary>
static class Alpha169Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a169ui " + what); } }
    static T? Find<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Shot(Window w, string name)
    {
        var dir = Alpha167Ui.ShotDir; if (string.IsNullOrEmpty(dir)) return;
        try { Directory.CreateDirectory(dir); Dispatcher.UIThread.RunJobs(); var bmp = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w); bmp?.Save(Path.Combine(dir, name)); } catch (Exception ex) { Console.WriteLine("(schermata non salvata: " + ex.Message + ")"); }
    }

    /// <summary>Porta in vista (in alto) il controllo indicato, nella pagina scorrevole: per le schermate di esito, motivi e registro.</summary>
    static void ScrollTo(Window w, string name, double extraLog = 0)
    {
        var lg = Find<TextBox>(w, "cavo-registro"); if (lg != null && extraLog > 0) lg.Height = extraLog;
        Dispatcher.UIThread.RunJobs();
        var c = Find<Control>(w, name); if (c == null) return;
        var sv = c.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(); if (sv == null) return;
        var host = sv.Content as Visual; var pt = host != null ? c.TranslatePoint(new Point(0, 0), host) : null;
        if (pt != null) sv.Offset = new Vector(0, Math.Max(0, pt.Value.Y - 24));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Esegue davvero la fase «ping a riposo» del programma con un pinger finto e la scrive nel registro della pagina.</summary>
    static CableTestResult RealIdlePhase(Window w, CableTestConfig cfg, Func<int, bool> reply)
    {
        int n = 0; var lines = new List<string>();
        var runner = new CableRunner { Pinger = (h, s, t, d) => Task.FromResult(reply(Interlocked.Increment(ref n)) ? 0.8 : -1.0), Log = lines.Add, StableTimeoutMs = 400, StableIntervalMs = 20 };
        var r = Alpha166Ui.Mk(cfg, cfg.IsCalibration); r.IdlePing = null;
        runner.IdlePingPhase(cfg, r, "192.168.10.2", CancellationToken.None).GetAwaiter().GetResult();
        var log = Find<TextBox>(w, "cavo-registro")!; log.Text += string.Join("\n", lines) + "\n";
        var lp = new PingStats { Label = "sotto carico", Size = 32 }; for (int i = 0; i < 30; i++) lp.Rtts.Add(12 + i % 3); r.LoadPing = lp;
        CableEvaluator.Evaluate(r); return r;
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "nk-a169ui-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
        var w = new Window { Width = 1500, Height = 1700 };
        var data = new AppData(); data.Cable!.SuspendWifi = false;
        var ctx = new NkContext(data, oui, w);
        var cm = new CableModule(); cm.Initialize(ctx); w.Content = cm.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        var fp = new UiFakePower { Source = "battery", Pct = 92, Plan = "Prestazioni migliori" }; PowerConditions.Reader = fp;
        var perf = new UiFakePerf { Cur = WindowsPowerPerfController.OverlayBest };
        CableModule.PerfControllerOverride = () => perf;
        cm.NewSessionForTest(tmp, "Lavoro 16.9"); cm.SetForTest(2, 2, "192.168.10.2", 5201, "Pi");
        cm.CalibrationAskOverride = () => Task.FromResult(true);
        var log = () => Find<TextBox>(w, "cavo-registro")!.Text ?? "";
        string Esito() => Find<TextBlock>(w, "cavo-esito")?.Text ?? "";
        string Motivi() => string.Join("\n", (Find<StackPanel>(w, "cavo-motivi")?.GetVisualDescendants().OfType<TextBlock>() ?? Enumerable.Empty<TextBlock>()).Select(t => t.Text ?? ""));
        string All() => string.Join("\n", w.GetVisualDescendants().OfType<TextBlock>().Where(x => x.IsEffectivelyVisible).Select(x => x.Text ?? ""));

        // ---- taratura (con 963 / 941 Mbit/s) e condizioni di misura: profilo già al massimo, scritto una volta
        Func<CableTestConfig, CancellationToken, Task<CableTestResult>> normal = (cfg, ct) => Task.FromResult(Alpha166Ui.Mk(cfg, cfg.IsCalibration));
        cm.RunnerOverride = normal;
        Alpha166Ui.Wait(cm.Run(null, true), 30000); Dispatcher.UIThread.RunJobs();
        var condLine = log().Split('\n').FirstOrDefault(l => l.Contains("Condizioni:")) ?? "";
        True(condLine.Contains("profilo Prestazioni migliori (già al massimo)") && !condLine.Contains("prestazioni Prestazioni migliori"), "registro: condizioni senza doppione (" + condLine + ")");
        ScrollTo(w, "cavo-registro", 300); Shot(w, "condizioni-misura.png"); ScrollTo(w, "cavo-lavorazione-nome");

        // ---- modalità cambiata dal programma: «prestazioni massime attivate (da …)»
        perf.Cur = WindowsPowerPerfController.OverlayEfficiency; fp.Plan = "Bilanciato";
        Find<TextBox>(w, "cavo-etichetta")!.Text = "Presa A0"; Alpha166Ui.Wait(cm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
        var condLine2 = log().Split('\n').Last(l => l.Contains("Condizioni:"));
        True(condLine2.Contains("profilo Bilanciato · prestazioni massime attivate (da Efficienza energetica migliore)"), "registro: modalità cambiata dal programma (" + condLine2 + ")");
        True(cm.Last!.Config.PerfFrom.Length > 0 && cm.Session!.Entries.Last().Conditions.Contains("(da Efficienza energetica migliore)"), "riga di lavorazione: condizioni con «da …»");
        perf.Cur = WindowsPowerPerfController.OverlayBest; fp.Plan = "Prestazioni migliori";

        // ---- ping a riposo: attesa di risposte stabili e prova ripetuta una volta (perdite iniziali poi pulita)
        cm.RunnerOverride = (cfg, ct) => Task.FromResult(RealIdlePhase(w, cfg, k => !(k >= 5 && k <= 9)));
        Find<TextBox>(w, "cavo-etichetta")!.Text = "Presa A1"; Alpha166Ui.Wait(cm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
        True(log().Contains("Ping di preparazione: 3 risposte di fila") && log().Contains("si ripete una volta") && log().Contains("Ping a riposo (ripetuto): 15/15"), "registro: ping di preparazione, ripetizione e risultato");
        True(cm.Last!.IdleRepeated && cm.Last.Verdict == CableVerdict.Conforme && Esito().Contains("CONFORME"), "ripetizione riuscita: esito CONFORME (" + Esito() + ")");
        True(Motivi().Contains("primo ping a riposo") || All().Contains("primo ping a riposo"), "nota: primo ping a riposo scartato");
        ScrollTo(w, "cavo-esito", 330); Shot(w, "ping-riposo-assestamento.png");

        // ---- perdite persistenti solo a riposo: PROVA NON VALIDA · DA RIPETERE
        cm.RunnerOverride = (cfg, ct) => Task.FromResult(RealIdlePhase(w, cfg, k => k <= 4 || k % 5 == 0));
        Find<TextBox>(w, "cavo-etichetta")!.Text = "Presa A2"; Alpha166Ui.Wait(cm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
        True(cm.Last!.Verdict == CableVerdict.NonValida && Esito().Contains("DA RIPETERE"), "esito «DA RIPETERE» (" + Esito() + ")");
        True(Motivi().Contains("Da ripetere:") && Motivi().Contains("non è un difetto del cavo"), "motivo chiaro: da ripetere, non è un difetto del cavo");
        True(cm.Session!.Entries.Last().Verdict == CableVerdict.NonValida && CableEvaluator.IsRepeatReason(cm.Session.Entries.Last().Verdict, cm.Session.Entries.Last().Reason), "riga di lavorazione: non valida, da ripetere");
        ScrollTo(w, "cavo-esito", 330); Shot(w, "da-ripetere.png");

        // ---- percentuali ≤ 100% e MB/s: prova con 101-103% della taratura
        cm.RunnerOverride = (cfg, ct) => { var r = Alpha166Ui.Mk(cfg, cfg.IsCalibration); r.Phases.First(p => p.Key == "down").Mbps = 966; r.Phases.First(p => p.Key == "up").Mbps = 949.2; CableEvaluator.Evaluate(r); return Task.FromResult(r); };
        Find<TextBox>(w, "cavo-etichetta")!.Text = "Presa A3"; Alpha166Ui.Wait(cm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
        var mot = Motivi() + "\n" + log();
        True(cm.Last!.Verdict == CableVerdict.Conforme && Esito().Contains("CONFORME"), Esito() + string.Join(" | ", cm.Last.Findings.Where(f => f.Level != CableVerdict.Conforme).Select(f => f.Level + ":" + f.Text)) + " oltre la taratura: esito invariato CONFORME");
        True(All().Contains("949,2 Mbit/s (118,7 MB/s)") || mot.Contains("949,2 Mbit/s (118,7 MB/s)"), "interfaccia: «949,2 Mbit/s (118,7 MB/s)»");
        True(!System.Text.RegularExpressions.Regex.IsMatch(All() + "\n" + log(), @"\b10[1-9]%"), "interfaccia: nessuna percentuale oltre 100%");
        True(All().Contains("pari alla taratura (entro la tolleranza di misura)") || mot.Contains("pari alla taratura (entro la tolleranza di misura)"), "interfaccia: «pari alla taratura (entro la tolleranza di misura)»");
        // elenco delle prove: Mbit/s · MB/s e % ≤ 100
        var rows = w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Contains("MB/s") && t.Contains("%")).ToList();
        True(rows.Any(t => t.StartsWith("966 (100%)") && t.EndsWith("120,8 MB/s")), "elenco prove: «966 (100%) · 120,8 MB/s» (" + string.Join(" / ", rows) + ")");
        True(w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "TCP ↓ Mbit/s · MB/s"), "intestazione colonna con unità");
        Shot(w, "percentuali-mbs.png"); ScrollTo(w, "cavo-esito", 330); Shot(w, "percentuali-mbs-esito.png");
        ScrollTo(w, "cavo-tachimetro"); Shot(w, "tachimetro-ui-cavo-finale.png");
        cm.GaugeStateForTest(new GaugeState { FullScale = 1000, Value = 603, Down = 894, Up = 603, BaseDown = 949, BaseUp = 941, Ping = 0.31, Jitter = 0.02, LinkMbps = 1000, Active = "up", Phase = "UPLOAD · verso il terminatore", Caption = "upload", ScaleCaption = "Cat. 6 · 1G" });
        Dispatcher.UIThread.RunJobs(); ScrollTo(w, "cavo-tachimetro"); Shot(w, "tachimetro-ui-cavo-dal-vivo.png");
        // ---- giustificazione dei testi a capo nell'interfaccia
        var fnd = (Find<StackPanel>(w, "cavo-motivi")?.GetVisualDescendants().OfType<TextBlock>() ?? Enumerable.Empty<TextBlock>()).Where(t => (t.Text ?? "").Length > 60).ToList();
        True(fnd.Count > 0 && fnd.All(t => t.TextAlignment == TextAlignment.Justify), "esito/motivi: testi lunghi giustificati (" + fnd.Count + ")");
        var monoLog = Find<TextBox>(w, "cavo-registro");
        True(monoLog != null && monoLog.TextAlignment != TextAlignment.Justify, "registro (console monospazio): non giustificato");
        var btns = w.GetVisualDescendants().OfType<Button>().SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>()).ToList();
        True(btns.All(t => t.TextAlignment != TextAlignment.Justify), "pulsanti: non giustificati");
        ScrollTo(w, "cavo-tachimetro"); Shot(w, "prova-cavo-tachimetro-grafici-esito-giustificato.png");
        True(CableModule.ActiveFrom("TCP download (terminatore → questo host)") == "down" && CableModule.ActiveFrom("TCP upload (questo host → terminatore)") == "up" && CableModule.ActiveFrom("TCP ritorno") == "down" && CableModule.ActiveFrom("UDP upload") == "up" && CableModule.ActiveFrom("TCP nei due sensi (download)") == "both", "fase attiva dal testo: download/upload (e vecchi nomi)");
        True(!System.Text.RegularExpressions.Regex.IsMatch(All() + "\n" + log(), "andata|ritorno", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "interfaccia e registro: nessun «andata/ritorno»");
        True(All().Contains("TCP download (terminatore → questo host)") || log().Contains("TCP download (terminatore → questo host)"), "interfaccia: «TCP download (terminatore → questo host)»");
        w.Close(); PowerConditions.Reader = new SystemPowerReader(); CableModule.PerfControllerOverride = null;
        // alpha16.9: blocco «IP pubblico / ISP» nella sezione Speed test
        try
        {
            var w2 = new Window { Width = 1500, Height = 1500 };
            var sm = new SpeedModule(); sm.Initialize(new NkContext(new AppData(), oui, w2)); w2.Content = sm.CreateView(); w2.Show();
            for (int k = 0; k < 40; k++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(150); var t = Find<TextBlock>(w2, "st-rete-pubblica")?.Text ?? ""; if (!t.Contains("in corso")) break; }
            var pt = Find<TextBlock>(w2, "st-rete-pubblica")?.Text ?? "";
            True(pt.Contains("IP pubblico IPv4:") && pt.Contains("ISP:") && pt.Contains("Nodo Cloudflare:"), "Speed test: blocco IP pubblico/ISP presente (" + pt.Replace("\n", " | ") + ")");
            Console.WriteLine("rete pubblica:\n" + pt);
            ScrollTo(w2, "st-rete-pubblica"); Shot(w2, "speed-test-ip-pubblico-isp.png");
            w2.Close();
        }
        catch (Exception ex) { True(false, "Speed test: blocco IP pubblico/ISP errore " + ex.Message); }
        return (ok, fail);
    }
}
