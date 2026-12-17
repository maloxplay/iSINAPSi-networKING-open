// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.UI;

/// <summary>16.17 · TVCC: avanzamento subito sotto «Cerca telecamere» (passo 1), esportazioni al passo 4, colonne della tabella intere; scanner: avanzamento sotto i comandi.</summary>
static class Polish1617Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL 1617ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Pump(int n = 4) { for (int i = 0; i < n; i++) Dispatcher.UIThread.RunJobs(); }
    static double Top(Window w, Control c) => c.TranslatePoint(new Point(0, 0), w)?.Y ?? double.NaN;
    static double Bottom(Window w, Control c) => c.TranslatePoint(new Point(0, c.Bounds.Height), w)?.Y ?? double.NaN;
    static bool InView(Window w, Control c)
    {
        var sv = c.FindAncestorOfType<ScrollViewer>();
        double b = sv != null ? c.TranslatePoint(new Point(0, c.Bounds.Height), sv)?.Y ?? double.MaxValue : Bottom(w, c);
        double t = sv != null ? c.TranslatePoint(new Point(0, 0), sv)?.Y ?? -1 : Top(w, c);
        double vh = sv?.Viewport.Height ?? w.Bounds.Height;
        return c.IsEffectivelyVisible && c.Bounds.Height > 0 && t >= -1 && b <= vh + 1 && Bottom(w, c) <= w.Bounds.Height + 1;
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        foreach (var (W, H) in new[] { (1280, 720), (1366, 768) })
        {
            string s = $"{W}×{H}";
            var mw = new MainWindow(new AppData(), oui) { Width = W, Height = H }; mw.Show(); Pump();
            var m = mw.Context.Modules.OfType<CctvModule>().First(); mw.Show(m.Id); m.SetMode(false); Pump(); mw.UpdateLayout(); Pump();
            var release = new TaskCompletionSource<List<ISinapsiNetworking.Net.Cctv.CctvDevice>>();
            m.DiscoverOverride = ips => release.Task;
            m.Range.Text = "192.0.2.0/24";
            var search = m.SearchAsync(); Pump(); mw.UpdateLayout(); Pump();
            var btn = Find<Button>(mw, "tvcc-cerca");
            var bar = Find<ProgressBar>(mw, "tvcc-barra");
            var pct = Find<TextBlock>(mw, "tvcc-percentuale");
            var time = Find<TextBlock>(mw, "tvcc-tempo");
            var cnt = Find<TextBlock>(mw, "tvcc-trovati");
            var stop = m.Op.StopButton;
            True(m.Op.Running && btn != null, s + " TVCC: ricerca in corso");
            if (btn != null)
            {
                True(btn.FindAncestorOfType<Border>() == m.Op.FindAncestorOfType<Border>() && m.Op.GetVisualAncestors().Contains(btn.Parent!), s + " TVCC: avanzamento nello stesso passo 1 del pulsante");
                foreach (var (c, n) in new (Control?, string)[] { (bar, "barra"), (pct, "percentuale"), (time, "tempo"), (cnt, "contatore"), (stop, "Interrompi") })
                {
                    if (c == null) { True(false, s + " TVCC: " + n + " assente"); continue; }
                    double gap = Top(mw, c) - Bottom(mw, btn);
                    True(gap >= -1 && gap < 80, s + $" TVCC: {n} subito sotto «Cerca telecamere» (distanza {gap:0})");
                    True(InView(mw, c), s + " TVCC: " + n + " nell'area visibile senza scorrere");
                }
                True(stop.IsVisible && (cnt?.IsVisible ?? false) && (time?.Text ?? "").Length == 5, s + " TVCC: Interrompi, contatore e tempo visibili durante la ricerca");
            }
            // esportazioni del rapporto ancora al passo 4
            var csv = Find<Button>(mw, "tvcc-csv"); var gen = Find<Button>(mw, "tvcc-genera");
            True(csv != null && gen != null && !m.Op.Children.Contains(m.Op.ExportsRow) && Top(mw, csv) > Top(mw, gen), s + " TVCC: esportazioni CSV/HTML/PDF al passo 4");
            // colonne della tabella intere
            var widths = m.ResultsGrid.Columns.ToDictionary(c => c.SortMemberPath ?? "", c => c.Width.Value);
            foreach (var (p, min) in new[] { ("Mac", 150.0), ("OnvifState", 84), ("HttpState", 84), ("Channels", 78), ("Codec", 82), ("Resolution", 118), ("FpsText", 60), ("StatusText", 220) })
                True(widths.TryGetValue(p, out var wv) && wv >= min, s + $" TVCC: colonna {p} larga almeno {min} ({(widths.TryGetValue(p, out var w2) ? w2 : 0)})");
            m.Op.RequestCancel(); Pump();
            release.TrySetResult(new List<ISinapsiNetworking.Net.Cctv.CctvDevice>());
            for (int i = 0; i < 50 && !search.IsCompleted; i++) { Pump(); Thread.Sleep(10); }
            True(search.IsCompleted, s + " TVCC: ricerca conclusa");

            // Scanner di rete: avanzamento subito sotto i comandi di scansione, senza scorrere
            var dm = mw.Context.Modules.OfType<DevicesModule>().First(); mw.Show(dm.Id); Pump(); mw.UpdateLayout(); Pump();
            var sop = Find<OperationBar>(mw, "scansione-operazione"); var start = mw.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == "▶ Scansiona");
            var sbar = Find<ProgressBar>(mw, "scansione-barra"); var stime = Find<TextBlock>(mw, "scansione-tempo"); var sstop = mw.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string) == "■ Ferma");
            True(sop != null && start != null && sbar != null && stime != null && sstop != null, s + " scanner: comandi e avanzamento presenti");
            if (sop != null && start != null && sbar != null && stime != null && sstop != null)
            {
                double gap = Top(mw, sbar) - Bottom(mw, start);
                True(gap >= -1 && gap < 80, s + $" scanner: barra subito sotto «Scansiona» (distanza {gap:0})");
                foreach (var (c, n) in new (Control, string)[] { (sbar, "barra"), (stime, "tempo"), (sstop, "Ferma"), (sop, "avanzamento") })
                    True(InView(mw, c), s + " scanner: " + n + " nell'area visibile senza scorrere");
            }
            mw.Close();
        }
        return (ok, fail);
    }
}
