// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

/// <summary>alpha16.7: pagina «Soglie» (soglie della prova cavo/link) e «Personalizzazione report» sotto Avanzate.</summary>
sealed class UiFakePerf : IPowerPerfController
{
    public Guid Cur = Guid.Empty; public bool Saver; public List<string> Calls = new List<string>();
    static string Name(Guid g) => WindowsPowerPerfController.OverlayName(g);
    public PowerModeState Read() => new PowerModeState { Kind = "overlay", Id = Cur.ToString(), Name = Name(Cur), BatterySaver = Saver };
    public (bool ok, PowerModeState prev, string msg) SetBest() { var p = Read(); Calls.Add("set-best"); Cur = WindowsPowerPerfController.OverlayBest; return (true, p, ""); }
    public (bool ok, string msg) Restore(PowerModeState prev) { Calls.Add("restore " + prev.Name); Cur = Guid.Parse(prev.Id); return (true, ""); }
}
sealed class UiFakePower : IPowerReader
{
    public string Source = "", Plan = ""; public int Pct = -1;
    public PowerState Read() => new PowerState { Source = Source, BatteryPct = Pct, Plan = Plan };
}
sealed class UiFakeWifi : IWifiController
{
    public System.Collections.Generic.Dictionary<string, bool> Up = new System.Collections.Generic.Dictionary<string, bool>();
    public System.Collections.Generic.List<string> Calls = new System.Collections.Generic.List<string>();
    public System.Collections.Generic.IReadOnlyList<WifiAdapter> ActiveWifi() => Up.Where(k => k.Value).Select(k => new WifiAdapter { Name = k.Key, Guid = "{" + k.Key + "}" }).ToList();
    public Task<(bool ok, string output)> SetEnabled(string name, bool enable) { Calls.Add((enable ? "on " : "off ") + name); Up[name] = enable; return Task.FromResult((true, "")); }
}

static class Alpha167Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a167ui " + what); } }
    static T? Find<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Click(Button b) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
    static void Select(TabControl tc, Func<TabItem, bool> pick) { var t = tc.Items.OfType<TabItem>().First(pick); tc.SelectedItem = t; Dispatcher.UIThread.RunJobs(); Dispatcher.UIThread.RunJobs(); }
    public static string? ShotDir = Environment.GetEnvironmentVariable("SHOT_DIR");
    static void Shot(Window w, string name)
    {
        if (string.IsNullOrEmpty(ShotDir)) return;
        try { Directory.CreateDirectory(ShotDir); Dispatcher.UIThread.RunJobs(); var bmp = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w); bmp?.Save(Path.Combine(ShotDir, name)); } catch (Exception ex) { Console.WriteLine("(schermata " + name + " non salvata: " + ex.Message + ")"); }
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "nk-a167ui-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
        var w = new Window { Width = 1500, Height = 1500 };
        var data = new AppData();
        var ctx = new NkContext(data, oui, w);
        var cm = new CableModule(); cm.Initialize(ctx); w.Content = cm.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        var host = Find<TabControl>(w, "cavo-schede")!;
        True(host != null, "schede della sezione trovate");

        // ---- Soglie
        Select(host, t => (t.Header as string) == "Soglie");
        True(w.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Prova cavo/link (rispetto alla taratura e assolute)"), "sezione «Prova cavo/link (rispetto alla taratura e assolute)»");
        True(Find<Button>(w, "soglie-cavo-salva") != null && Find<Button>(w, "soglie-cavo-predefiniti") != null, "ogni sezione ha il proprio salva e ripristino");
        foreach (var f in CableThresholds.Fields)
        {
            if (f.Kind == CableThresholds.FieldKind.Loss) { var c = Find<ComboBox>(w, "soglie-cavo-" + f.Key); True(c != null && c.SelectedIndex >= 0, "combo soglia " + f.Key); continue; }
            var n = Find<NumericUpDown>(w, "soglie-cavo-" + f.Key);
            True(n != null, "campo soglia " + f.Key); if (n == null) continue;
            bool pct = f.Kind == CableThresholds.FieldKind.Pct;
            True(n.Minimum == (pct ? 50 : 1) && n.Maximum == (pct ? 100 : 50) && n.Increment == (pct ? 10 : 1), $"{f.Key}: intervallo {n.Minimum}-{n.Maximum} passo {n.Increment}");
            True(n.MinWidth >= 130, $"{f.Key}: larghezza minima {n.MinWidth}");
            True(n.Value == (decimal)f.Get(CableThresholds.Defaults), $"{f.Key}: valore predefinito {n.Value}");
        }
        True(Find<NumericUpDown>(w, "soglie-cavo-OneWayCal")!.Value == 90 && Find<NumericUpDown>(w, "soglie-cavo-BidirCal")!.Value == 70 && Find<NumericUpDown>(w, "soglie-cavo-BidirRef")!.Value == 80, "predefiniti 90 / 70 / 80");
        Shot(w, "soglie.png");
        Find<NumericUpDown>(w, "soglie-cavo-OneWayCal")!.Value = 80; Find<NumericUpDown>(w, "soglie-cavo-BidirCal")!.Value = 75;
        Find<ComboBox>(w, "soglie-cavo-UdpLossOk")!.SelectedIndex = 1; Find<NumericUpDown>(w, "soglie-cavo-UdpJitterMs")!.Value = 4;
        Click(Find<Button>(w, "soglie-cavo-salva")!);
        var thr = data.Cable!.Thr;
        True(thr.OneWayCal == 80 && thr.BidirCal == 80 && thr.UdpLossOk == 0.5 && thr.UdpJitterMs == 4, $"salvataggio: {thr.OneWayCal}/{thr.BidirCal}/{thr.UdpLossOk}/{thr.UdpJitterMs} (75 → 80)");
        True(CableEvaluator.Current.OneWayCal == 80 && CableEvaluator.Current.UdpJitterMs == 4, "soglie attive subito per le nuove prove");
        True(Find<NumericUpDown>(w, "soglie-cavo-BidirCal")!.Value == 80, "campo riallineato al valore valido");
        True(Find<TextBlock>(w, "soglie-cavo-info")!.Text!.Contains("personalizzate"), "riga di stato: soglie personalizzate");
        Shot(w, "soglie-personalizzate.png");
        // riapertura: valori letti dai dati salvati
        var w2 = new Window { Width = 1500, Height = 1500 }; var cm2 = new CableModule(); var ctx2 = new NkContext(data, oui, w2); cm2.Initialize(ctx2); w2.Content = cm2.CreateView(); w2.Show(); Dispatcher.UIThread.RunJobs();
        Select(Find<TabControl>(w2, "cavo-schede")!, t => (t.Header as string) == "Soglie");
        True(Find<NumericUpDown>(w2, "soglie-cavo-OneWayCal")!.Value == 80 && Find<ComboBox>(w2, "soglie-cavo-UdpLossOk")!.SelectedIndex == 1, "riaprendo la pagina i valori salvati sono mostrati");
        w2.Close();
        Click(Find<Button>(w, "soglie-cavo-predefiniti")!);
        True(data.Cable!.Thr.IsDefault && CableEvaluator.Current.IsDefault && Find<NumericUpDown>(w, "soglie-cavo-OneWayCal")!.Value == 90 && Find<ComboBox>(w, "soglie-cavo-UdpLossOk")!.SelectedIndex == 0, "un solo ripristino: tutte le soglie predefinite");

        // ---- Sospendi Wi-Fi durante prova e taratura
        {
            var wtmp = Path.Combine(tmp, "wifi"); Directory.CreateDirectory(wtmp);
            CheckBox? cw = null;
            True(data.Cable!.SuspendWifi, "«Sospendi Wi-Fi durante prova e taratura»: acceso di default");
            var fp = new UiFakePower { Source = "ac", Pct = 100, Plan = "Prestazioni elevate" }; PowerConditions.Reader = fp;
            var wcm = new CableModule(); var wctx = new NkContext(data, oui, w); wcm.Initialize(wctx);
            var ww = new Window { Width = 1500, Height = 1500 }; ww.Content = wcm.CreateView(); ww.Show(); Dispatcher.UIThread.RunJobs();
            wcm.NewSessionForTest(wtmp, "Wifi"); wcm.SetForTest(2, 2, "192.168.10.2", 5201, "Pi");
            wcm.CalibrationAskOverride = () => Task.FromResult(true);
            var fake = new UiFakeWifi(); fake.Up["Wi-Fi"] = true; fake.Up["Wi-Fi 2"] = true;
            CableModule.WifiControllerOverride = () => fake; CableModule.WifiFolderOverride = wtmp; CableModule.WifiSettleMs = 0;
            string seenState = ""; bool throwNext = false; var wlog = () => Find<TextBox>(ww, "cavo-registro")!.Text ?? "";
            wcm.RunnerOverride = (cfg, ct) => { seenState = cfg.WifiState; if (throwNext) throw new InvalidOperationException("errore simulato"); return Task.FromResult(Alpha166Ui.Mk(cfg, cfg.IsCalibration)); };
            var cb = Find<CheckBox>(ww, "cavo-sospendi-wifi")!;
            True(cb != null && cb.IsChecked == true, "casella «Sospendi Wi-Fi durante prova e taratura» presente nella pagina Prova cavo/link e accesa di default");
            Dispatcher.UIThread.RunJobs(); Shot(ww, "prova-cavo-sospendi-wifi.png");
            // taratura (prima di ogni altra prova, come richiede la lavorazione)
            Alpha166Ui.Wait(wcm.Run(null, true), 30000); Dispatcher.UIThread.RunJobs();
            True(fake.Calls.SequenceEqual(new[] { "off Wi-Fi", "off Wi-Fi 2", "on Wi-Fi", "on Wi-Fi 2" }) && fake.Up["Wi-Fi"] && fake.Up["Wi-Fi 2"], "taratura: Wi-Fi sospeso prima e riattivato dopo (" + string.Join(",", fake.Calls) + ")");
            True(seenState.StartsWith("sospeso durante la prova") && wlog().Contains("Wi-Fi sospeso: Wi-Fi") && wlog().Contains("Wi-Fi ripristinato") && !File.Exists(WifiSuspender.PathIn(wtmp)), "registro e stato nella configurazione; file di recupero rimosso (" + seenState + ")");
            // prova normale
            fake.Calls.Clear();
            Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa W1"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
            True(fake.Calls.Count == 4 && fake.Calls[0].StartsWith("off") && fake.Up["Wi-Fi"] && fake.Up["Wi-Fi 2"] && wcm.Last?.Config.WifiState.StartsWith("sospeso") == true, "prova: Wi-Fi sospeso e ripristinato, stato nel risultato (" + string.Join(",", fake.Calls) + ")");
            // errore a metà prova
            fake.Calls.Clear(); throwNext = true;
            Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa W2"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
            True(fake.Up["Wi-Fi"] && fake.Up["Wi-Fi 2"] && fake.Calls.Count(c => c.StartsWith("on ")) == 2 && !File.Exists(WifiSuspender.PathIn(wtmp)), "errore durante la prova: Wi-Fi ripristinato (" + string.Join(",", fake.Calls) + ")");
            throwNext = false;
            // ---- condizioni di misura e tarature per alimentazione
            fake.Calls.Clear();
            True(wlog().Contains("Condizioni: con alimentatore (batteria 100%) · Wi-Fi sospeso · profilo Prestazioni elevate"), "registro: «Condizioni: …» (" + wlog().Split('\n').FirstOrDefault(l => l.Contains("Condizioni:")) + ")");
            True(wcm.Last!.Config.PowerSource == "ac" && wcm.Last.Config.BaselinePower == "ac" && !wlog().Contains("confronto non alla pari"), "prova con alimentatore: taratura con alimentatore, nessuna avvertenza");
            fp.Source = "battery"; fp.Pct = 78; fp.Plan = "Bilanciato"; string asked = ""; wcm.NoCalAskOverride = m => { asked = m; return Task.FromResult(false); };
            Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa B1"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
            True(asked.Contains("Manca una taratura a batteria") && asked.Contains("solo dell'altra condizione"), "richiesta di taratura: dice quale condizione manca (" + asked.Replace('\n', ' ') + ")");
            True(wlog().Contains("Condizioni: a batteria 78% · Wi-Fi sospeso · profilo Bilanciato") && wlog().Contains("taratura eseguita con alimentatore, prova a batteria: confronto non alla pari"), "registro: condizioni a batteria e avvertenza «confronto non alla pari»");
            True(wcm.Last!.Config.BaselinePower == "ac" && wcm.Last.Findings.Any(f => f.Text.Contains("confronto non alla pari") && f.Note), "prova a batteria con taratura da alimentatore: avvertenza nei risultati (nota informativa)");
            True(CableReport.Html(wcm.Last, "T").Contains("confronto non alla pari") && wcm.Last.Verdict == CableVerdict.Conforme, "avvertenza nel rapporto, esito invariato");
            var calLbl = Find<TextBlock>(ww, "cavo-taratura-riuso")?.Text ?? ""; Shot(ww, "prova-cavo-condizioni.png");
            True(calLbl.Contains("Manca una taratura a batteria"), "pannello taratura: avverte che manca la condizione (" + calLbl.Replace('\n', ' ') + ")");
            asked = ""; Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa B2"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
            True(asked.Length == 0, "la richiesta non si ripete per la stessa condizione nella stessa lavorazione");
            wcm.NoCalAskOverride = m => Task.FromResult(true); fp.Source = "ac"; fp.Pct = 100; _ = 0;
            fp.Source = "battery"; fp.Pct = 78; wcm.NewSessionForTest(Path.Combine(tmp, "wifi2"), "Wifi2"); Directory.CreateDirectory(Path.Combine(tmp, "wifi2")); wcm.SetForTest(2, 2, "192.168.10.2", 5201, "Pi");
            Alpha166Ui.Wait(wcm.Run(null, true), 30000); Dispatcher.UIThread.RunJobs();
            True(wcm.Session!.Calibrations.Count == 1 && wcm.Session.Calibrations[0].PowerSource == "battery" && wcm.Session.CalibrationLabel(wcm.Session.Calibrations[0]).Contains("a batteria 78%"), "taratura a batteria: condizione registrata ed elencata (" + string.Join(";", wcm.Session.Calibrations.Select(c => c.PowerSource + "/" + c.Reused)) + ")");
            fp.Source = "ac"; fp.Pct = 100; fp.Plan = "Prestazioni elevate";
            Alpha166Ui.Wait(wcm.Run(null, true), 30000); Dispatcher.UIThread.RunJobs();
            fp.Source = "battery"; fp.Pct = 70; fake.Calls.Clear(); asked = "";
            Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa B3"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
            True(asked.Length == 0 && wcm.Last!.Config.BaselinePower == "battery" && !wcm.Last.Findings.Any(f => f.Text.Contains("confronto non alla pari")), "con le due tarature, la prova a batteria usa quella a batteria senza avvertenza");
            PowerConditions.Reader = new SystemPowerReader(); wcm.NoCalAskOverride = null;
            // casella spenta: nessuna azione, solo informazione nel registro, esito invariato
            cb.IsChecked = false; Dispatcher.UIThread.RunJobs(); fake.Calls.Clear();
            True(!data.Cable!.SuspendWifi, "casella spenta: salvata");
            Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa W3"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
            True(fake.Calls.Count == 0 && wlog().Contains("Informazione: Wi-Fi attivo") && seenState.StartsWith("attivo durante la prova"), "casella spenta con Wi-Fi attivo: nessuna sospensione, riga informativa nel registro (" + seenState + ")");
            True(wcm.Last != null && wcm.Last.Findings.All(f => !f.Text.Contains("Wi-Fi attivo")) && wcm.Last.Verdict == CableVerdict.Conforme, "la riga informativa non entra nei risultati dell'esito (" + string.Join(" | ", wcm.Last!.Findings.Select(f => f.Text)) + ")");
            // ---- Massime prestazioni durante prova e taratura (alpha16.8)
            {
                var pf = new UiFakePerf(); pf.Cur = WindowsPowerPerfController.OverlayEfficiency; pf.Saver = true;
                CableModule.PerfControllerOverride = () => pf; CableModule.PerfFolderOverride = wtmp;
                var pcb = Find<CheckBox>(ww, "cavo-massime-prestazioni")!;
                True(pcb != null && pcb.IsChecked == true && data.Cable!.MaxPerformance, "casella «Massime prestazioni durante prova e taratura» presente e accesa di default");
                var lastCfg = () => wcm.Last?.Config;
                Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa P1"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
                True(pf.Calls.SequenceEqual(new[] { "set-best", "restore Efficienza energetica migliore" }) && pf.Cur == WindowsPowerPerfController.OverlayEfficiency && !File.Exists(PowerPerfBooster.PathIn(wtmp)), "prova: «Prestazioni migliori» attivata e stato precedente ripristinato a fine prova (" + string.Join(",", pf.Calls) + ")");
                True(wlog().Contains("Prestazioni: modalità Prestazioni migliori attivata (precedente: Efficienza energetica migliore)") && wlog().Contains("Prestazioni: ripristinata (precedente: Efficienza energetica migliore)"), "registro: prestazioni attivate / ripristinate");
                True(lastCfg()!.PerfMode == "Prestazioni migliori" && lastCfg()!.BatterySaver, "la prova registra la modalità usata durante la misura e il risparmio batteria");
                True(wlog().Contains("prestazioni massime attivate (da Efficienza energetica migliore)") && wlog().Contains("risparmio batteria attivo"), "registro «Condizioni: … prestazioni massime attivate (da …) · ⚠ risparmio batteria attivo»");
                Shot(ww, "prova-cavo-prestazioni.png");
                // errore a metà prova
                pf.Calls.Clear(); throwNext = true;
                Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa P2"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
                True(pf.Cur == WindowsPowerPerfController.OverlayEfficiency && !File.Exists(PowerPerfBooster.PathIn(wtmp)) && pf.Calls.Count == 2, "errore a metà prova: stato energetico precedente ripristinato");
                throwNext = false;
                // taratura
                pf.Calls.Clear();
                Alpha166Ui.Wait(wcm.Run(null, true), 30000); Dispatcher.UIThread.RunJobs();
                True(pf.Calls.Count == 2 && pf.Cur == WindowsPowerPerfController.OverlayEfficiency && wcm.Session!.Calibrations.Last().PerfMode == "Prestazioni migliori", "taratura: prestazioni attivate e ripristinate, modalità registrata nella taratura");
                // casella spenta: nessuna modifica, la modalità viene comunque registrata
                pcb.IsChecked = false; Dispatcher.UIThread.RunJobs(); pf.Calls.Clear();
                True(!data.Cable!.MaxPerformance, "casella prestazioni spenta: salvata nelle impostazioni");
                Find<TextBox>(ww, "cavo-etichetta")!.Text = "Presa P3"; Alpha166Ui.Wait(wcm.Run(null, false), 30000); Dispatcher.UIThread.RunJobs();
                True(pf.Calls.Count == 0 && lastCfg()!.PerfMode == "Efficienza energetica migliore", "casella spenta: nessuna modifica, modalità letta e registrata");
                CableModule.PerfControllerOverride = null; CableModule.PerfFolderOverride = null;
            }
            CableModule.WifiControllerOverride = null; CableModule.WifiFolderOverride = null; CableModule.WifiSettleMs = 1500;
            ww.Close();
        }

        // ---- Personalizzazione report (finestra nuova: il gancio di prova punta all'ultimo pannello costruito)
        w.Close(); w = new Window { Width = 1500, Height = 1500 }; cm = new CableModule(); ctx = new NkContext(data, oui, w); cm.Initialize(ctx); w.Content = cm.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs(); host = Find<TabControl>(w, "cavo-schede")!;
        Select(host, t => (t.Header as string)?.StartsWith("Avanzate") == true);
        var adv = Find<TabControl>(w, "cavo-avanzate")!;
        True(adv != null && adv.Items.OfType<TabItem>().Any(t => (t.Header as string) == "Personalizzazione report"), "scheda «Personalizzazione report» sotto Avanzate");
        Select(adv!, t => (t.Header as string) == "Personalizzazione report");
        True(Find<TextBox>(w, "personalizza-azienda") != null && Find<TextBox>(w, "personalizza-contatti") != null && Find<Button>(w, "personalizza-logo-scegli") != null && Find<Button>(w, "personalizza-logo-rimuovi") != null && Find<Button>(w, "personalizza-azzera") != null && Find<Image>(w, "personalizza-anteprima") != null, "campi: logo, azienda, contatti, azzera, anteprima");
        True(!ReportBranding.Active && !Find<Image>(w, "personalizza-anteprima")!.IsVisible, "di partenza: nessuna personalizzazione");
        var logo = Path.Combine(tmp, "mio logo.png");
        using (var bmp = new SkiaSharp.SKBitmap(240, 80)) { using (var cv = new SkiaSharp.SKCanvas(bmp)) { cv.Clear(new SkiaSharp.SKColor(0x1E, 0x66, 0xC8)); using var p = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White, TextSize = 36, IsAntialias = true }; cv.DrawText("ROSSI", 20, 56, p); } using var im = SkiaSharp.SKImage.FromBitmap(bmp); File.WriteAllBytes(logo, im.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray()); }
        ReportBrandingPanel.LoadLogoHook!(logo); Dispatcher.UIThread.RunJobs();
        Find<TextBox>(w, "personalizza-azienda")!.Text = "Rossi Impianti S.r.l."; Find<TextBox>(w, "personalizza-contatti")!.Text = "Via Roma 1, Perugia · P.IVA 01234567890\ntel. 075 123456 · info@rossi.example";
        Click(Find<Button>(w, "personalizza-salva")!);
        True(ReportBranding.Active && data.Branding.Company == "Rossi Impianti S.r.l." && data.Branding.LogoFile == "logo.png" && File.Exists(Path.Combine(ReportBrandingPanel.Folder, "logo.png")), "salvato: azienda, logo copiato nei dati del programma");
        True(data.Branding.Contacts.Contains("P.IVA 01234567890") && !data.Branding.Contacts.Contains('\n'), "contatti salvati (testo libero su una riga)");
        True(Find<Image>(w, "personalizza-anteprima")!.IsVisible && Find<Image>(w, "personalizza-anteprima")!.Source != null, "anteprima del logo");
        True(Brand.Credit == "developed by iSINAPSi" && Brand.UiFooter == "iSINAPSi · developed by Manuele Cesarini overnext" && !w.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("Rossi Impianti") && t.Name == null), "l'interfaccia non è personalizzata (solo la sezione)");
        Shot(w, "personalizzazione.png");
        Click(Find<Button>(w, "personalizza-logo-rimuovi")!);
        True(data.Branding.LogoFile == "" && !File.Exists(Path.Combine(ReportBrandingPanel.Folder, "logo.png")) && ReportBranding.LogoBytes == null && ReportBranding.Active && !Find<Image>(w, "personalizza-anteprima")!.IsVisible, "rimuovi logo: file eliminato, azienda resta");
        // SVG non accettato (edizione GPL: nessuna libreria SVG MS-PL)
        var svg = Path.Combine(tmp, "logo.svg"); File.WriteAllText(svg, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"40\"><rect width=\"120\" height=\"40\"/></svg>");
        True(ReportBranding.CheckLogo(svg) != null, "logo SVG: non accettato (servono PNG o JPG)");
        Click(Find<Button>(w, "personalizza-azzera")!);
        True(!ReportBranding.Active && data.Branding.IsEmpty && Find<TextBox>(w, "personalizza-azienda")!.Text == "" && Find<TextBox>(w, "personalizza-contatti")!.Text == "" , "azzera: tutto vuoto, nessun file residuo");
        // ---- alpha16.8: pulsante «Esporta scheda per il cliente»
        {
            var host0 = Find<TabControl>(w, "cavo-schede"); if (host0 != null) Select(host0, t => (t.Header as string) == "Prova cavo/link");
            var bc = w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "cavo-scheda-cliente") ?? w.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == "Esporta scheda per il cliente");
            True(bc != null && (bc.Content as string) == "Esporta scheda per il cliente", "pulsante «Esporta scheda per il cliente» presente in Prova cavo/link");
            var bs = Find<Button>(w, "cavo-lavorazione-riepilogo");
            True(bc != null && bs != null && bc.Parent == bs.Parent, "il pulsante è accanto ai pulsanti di esportazione della lavorazione");
            bc?.BringIntoView(); Dispatcher.UIThread.RunJobs();
            Shot(w, "prova-cavo-scheda-cliente-pulsante.png");
        }
        w.Close(); try { Directory.Delete(tmp, true); } catch { }
        return (ok, fail);
    }
}
