// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using ISinapsiNetworking.UI;

/// <summary>16.11: «Qualità rete» con tre indici, verdetto e semaforo; testi nelle caselle; menu a scomparsa.</summary>
static class Indici1611Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL indiciui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    internal static void Shot(Window w, string name)
    {
        var dir = Environment.GetEnvironmentVariable("INDICI_SHOTS"); if (string.IsNullOrEmpty(dir)) return;
        try { Directory.CreateDirectory(dir); for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)?.Save(Path.Combine(dir, name)); } catch (Exception ex) { Console.WriteLine("shot " + name + ": " + ex.Message); }
    }
    static void ScrollTo(Window w, string name, double above)
    {
        var sv = w.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(); var c = Find<Control>(w, name);
        if (sv != null && c != null) { var pt = c.TranslatePoint(new Point(0, 0), sv.Content as Visual ?? sv); if (pt.HasValue) sv.Offset = new Vector(0, Math.Max(0, pt.Value.Y - above)); }
        Dispatcher.UIThread.RunJobs();
    }
    static string Lit(Window w) => new[] { "rosso", "arancio", "verde" }.FirstOrDefault(c => Find<Avalonia.Controls.Shapes.Ellipse>(w, "qr-semaforo-" + c)?.Opacity > 0.9) ?? "";
    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        foreach (var expert in new[] { false, true })
        {
            CableModule.StartExpertForTest = expert;
            var w = new Window { Width = 1400, Height = 900 };
            var ctx = new NkContext(new AppData(), oui, w);
            var m = new QualityModule(); m.Initialize(ctx); ctx.Modules.Add(m);
            w.Content = m.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
            m.Show(NetQuality.Sample("tutte"), true); Dispatcher.UIThread.RunJobs();
            string mode = expert ? "Esperto" : "Semplice";
            var idx = Find<WrapPanel>(w, "qr-indici"); var v = Find<TextBlock>(w, "qr-verdetto");
            True(idx != null && idx.Children.Count == 3, mode + ": tre indici nella vista");
            True(Find<Border>(w, "qr-indice-lan") != null && Find<Border>(w, "qr-indice-isp") != null && Find<Border>(w, "qr-indice-internet") != null, mode + ": tessere rete locale, gestore, Internet");
            True(v != null && v.Text!.StartsWith("VERDETTO: problema sulla linea del gestore") && v.Text.Contains("Secondi in cui i problemi coincidono: 42%"), mode + ": verdetto e coincidenza");
            True(Find<TextBlock>(w, "qr-indici-dettaglio")!.Text!.Contains("Indice gestore"), mode + ": dettaglio dei fattori");
            True(Find<TextBlock>(w, "qr-semaforo-testo")!.Text == "TEST KO con problemi reali" && Lit(w) == "rosso" && Find<TextBlock>(w, "qr-semaforo-medio")!.Text!.StartsWith("valore medio 79/100"), mode + ": semaforo rosso con valore medio");
            // testi nelle caselle: i testi della sezione stanno dentro riquadri (Border) con sfondo e bordo
            True(Find<TextBlock>(w, "qr-diagnosi")!.GetVisualAncestors().OfType<Border>().Any(b => b.Background == Ui.BoxBg && b.BorderBrush == Ui.Purple), mode + ": diagnosi in una casella");
            True(Find<TextBlock>(w, "qr-verdetto")!.GetVisualAncestors().OfType<Border>().Any(b => b.Background == Ui.BoxBg), mode + ": verdetto in una casella");
            if (!expert)
            {
                w.Height = 1000; Dispatcher.UIThread.RunJobs(); ScrollTo(w, "qr-indici-scheda", 100000); Shot(w, "13-testi-nelle-caselle.png");
                ScrollTo(w, "qr-indici-scheda", 20); Shot(w, "09-qualita-rete-indici-verdetto-semaforo-rosso.png");
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("INDICI_PDF"))) File.WriteAllBytes(Environment.GetEnvironmentVariable("INDICI_PDF")!, QualityCharts.Report(NetQuality.Sample("tutte"), "").Pdf(null));
            }
            m.Show(NetQuality.Sample("bufferbloat"), true); Dispatcher.UIThread.RunJobs();
            True(Find<TextBlock>(w, "qr-semaforo-testo")!.Text == "TEST OK con qualche riserva" && Lit(w) == "arancio", mode + ": semaforo arancio");
            if (!expert) { ScrollTo(w, "qr-indici-scheda", 20); Shot(w, "11-semaforo-arancio.png"); }
            m.Show(NetQuality.Sample("lan"), true); Dispatcher.UIThread.RunJobs();
            True(Find<TextBlock>(w, "qr-verdetto")!.Text!.StartsWith("VERDETTO: problema nella rete locale") && Lit(w) == "rosso", mode + ": verdetto con problema locale e semaforo rosso");
            m.Show(NetQuality.Sample("ok"), true); Dispatcher.UIThread.RunJobs();
            True(Find<TextBlock>(w, "qr-verdetto")!.Text!.StartsWith("VERDETTO: nessun problema"), mode + ": nessun problema");
            True(Find<TextBlock>(w, "qr-semaforo-testo")!.Text == "TEST OK" && Lit(w) == "verde", mode + ": semaforo verde");
            if (!expert) { ScrollTo(w, "qr-indici-scheda", 20); Shot(w, "10-semaforo-verde.png"); }
            var inc = NetQuality.Sample("ok"); foreach (var s in inc.Legs[0].Samples) s.Ms = -1; m.Show(inc, true); Dispatcher.UIThread.RunJobs();
            True(Find<TextBlock>(w, "qr-indici-dettaglio")!.Text!.Contains("non valutabile") && Find<Border>(w, "qr-indice-lan") != null, mode + ": rete locale non valutabile, detto chiaramente");
            True(Lit(w) == "arancio", mode + ": rete locale non valutabile, semaforo arancio");
            w.Close();
        }
        // menu a scomparsa: scelta di una voce -> la colonna si nasconde; il pulsante in alto a sinistra la riapre
        CableModule.StartExpertForTest = false;
        var data = new AppData();
        var mw = new MainWindow(data, oui) { Width = 1400, Height = 900 }; mw.WindowState = WindowState.Normal; mw.Show(); Dispatcher.UIThread.RunJobs();
        var nav = Find<Border>(mw, "menu-colonna"); var btn = Find<Button>(mw, "menu-pulsante");
        True(nav != null && btn != null && nav.IsVisible && mw.MenuVisible, "menu: all'avvio visibile, pulsante presente");
        var q = mw.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string) == "Qualità rete");
        q.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); mw.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        True(!nav!.IsVisible && !mw.MenuVisible, "menu: dopo la scelta di una voce si nasconde");
        True(btn!.IsVisible && btn.Bounds.X < 300 && btn.Bounds.Y < 80, "menu: pulsante sempre in alto a sinistra");
        mw.Context.Modules.OfType<QualityModule>().First().Show(NetQuality.Sample("tutte"), true); Dispatcher.UIThread.RunJobs();
        ScrollTo(mw, "qr-indici-scheda", 100000); Shot(mw, "14-menu-nascosto-pulsante-per-riaprirlo.png");
        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); mw.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        True(nav.IsVisible && mw.MenuVisible, "menu: il pulsante lo fa riapparire");
        ScrollTo(mw, "qr-indici-scheda", 100000); Shot(mw, "15-menu-riaperto.png");
        btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs();
        True(!nav.IsVisible, "menu: il pulsante lo nasconde di nuovo");
        mw.Show(mw.Context.Modules[0].Id); Dispatcher.UIThread.RunJobs();
        True(!nav.IsVisible, "menu: la navigazione da programma non lo riapre");
        mw.Close();
        CableModule.StartExpertForTest = true;
        return (ok, fail);
    }
}
