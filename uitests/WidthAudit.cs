// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.UI;

static class WidthAudit
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL larghezza " + what); } }

    static IEnumerable<TabControl> Nested(Control root) => root.GetVisualDescendants().OfType<TabControl>();

    /// <summary>Visita ogni modulo e ogni scheda (anche annidata) e restituisce i controlli visibili.</summary>
    static List<(string where, Control c)> Walk(MainWindow mw, NkContext ctx)
    {
        var res = new List<(string, Control)>();
        void Collect(string where, Visual root)
        {
            foreach (var c in root.GetVisualDescendants().OfType<Control>())
                if (c is NumericUpDown || c is TextBox) res.Add((where, c));
        }
        foreach (var m in ctx.Modules)
        {
            try { mw.Show(m.Id); } catch { continue; }
            Dispatcher.UIThread.RunJobs();
            // schede: prova tutte le combinazioni di selezione (max 60)
            var tabs = mw.GetVisualDescendants().OfType<TabControl>().ToList();
            var seen = new HashSet<string>();
            int combos = 0;
            void Rec(int depth)
            {
                if (combos++ > 80) return;
                Dispatcher.UIThread.RunJobs();
                Collect(m.Id, mw);
                var tl = mw.GetVisualDescendants().OfType<TabControl>().ToList();
                if (depth >= tl.Count) return;
                var t = tl[depth]; int n = t.ItemCount;
                for (int i = 0; i < n; i++) { t.SelectedIndex = i; Dispatcher.UIThread.RunJobs(); Rec(depth + 1); }
            }
            Rec(0);
        }
        return res;
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        var w = new MainWindow(new AppData(), oui) { Width = 1600, Height = 1200 }; w.Show(); Dispatcher.UIThread.RunJobs();
        var ctx = (NkContext)typeof(MainWindow).GetField("_ctx", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(w)!;
        var all = Walk(w, ctx);
        var seen = new HashSet<Control>();
        foreach (var (where, c) in all)
        {
            if (!seen.Add(c)) continue;
            if (!c.IsEffectivelyVisible || c.Bounds.Width < 1) continue;   // nascosti (es. parametri «Solo link», token)
            if (c is TextBox pt && pt.Name == "PART_TextBox") continue;      // casella interna di un NumericUpDown: controllata con il NumericUpDown
            double aw = c.Bounds.Width;
            if (c is NumericUpDown n)
            {
                var tb = n.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "PART_TextBox");
                double tw = tb?.Bounds.Width ?? -1;
                Console.WriteLine($"NUD {where,-22} {(n.Name ?? "-"),-28} ctrl {aw,6:0.0} testo {tw,6:0.0} width={n.Width:0} min={n.MinWidth:0} max={n.Maximum:0} align={n.TextAlignment}");
                var itb = n.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "PART_TextBox");
                var tp = itb?.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault();
                True(tp != null && tp.TextAlignment == Avalonia.Media.TextAlignment.Right, $"NumericUpDown {n.Name} in {where}: numero allineato a destra (nud {n.TextAlignment}, tb {itb?.TextAlignment}, presenter {tp?.TextAlignment})");
                True(tw >= 44, $"NumericUpDown {n.Name} in {where}: area del numero {tw:0} px (>= 44)");
            }
            else if (c is TextBox t && !t.AcceptsReturn && !t.IsReadOnly)
            {
                double tw = t.Bounds.Width - t.Padding.Left - t.Padding.Right - 2;
                Console.WriteLine($"TXT {where,-22} {(t.Name ?? "-"),-28} ctrl {aw,6:0.0} testo {tw,6:0.0} width={t.Width:0} min={t.MinWidth:0}");
                True(tw >= 44, $"TextBox {t.Name} in {where}: area del testo {tw:0} px (>= 44)");
            }
        }
        return (ok, fail);
    }
}
