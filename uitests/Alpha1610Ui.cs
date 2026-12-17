// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

/// <summary>alpha16.10: campo «Lunghezza (m)» con avviso oltre 90 m, Informazioni con scopo del prodotto e glossario, nome «iSINAPSi | networKING».</summary>
static class Alpha1610Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a1610ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Shot(Window w, string name)
    {
        var dir = Alpha167Ui.ShotDir; if (string.IsNullOrEmpty(dir)) return;
        try { Directory.CreateDirectory(dir); Dispatcher.UIThread.RunJobs(); var bmp = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w); bmp?.Save(Path.Combine(dir, name)); } catch (Exception ex) { Console.WriteLine("(schermata non salvata: " + ex.Message + ")"); }
    }
    static void ScrollTo(Visual w, string name)
    {
        var c = Find<Control>(w, name); if (c == null) return;
        var sv = c.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(); if (sv == null) return;
        var host = sv.Content as Visual; var pt = host != null ? c.TranslatePoint(new Point(0, 0), host) : null;
        if (pt != null) sv.Offset = new Vector(0, Math.Max(0, pt.Value.Y - 24));
        Dispatcher.UIThread.RunJobs();
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        // lunghezza
        True(CableModule.ParseLen("42,5") == 42.5 && CableModule.ParseLen("42.5") == 42.5 && CableModule.ParseLen(" 7 ") == 7 && CableModule.ParseLen("") == null && CableModule.ParseLen("abc") == null, "lunghezza: lettura con virgola o punto, vuoto = nessuna");
        var w = new Window { Width = 1500, Height = 1700 };
        var cm = new CableModule(); cm.Initialize(new NkContext(new AppData(), oui, w)); w.Content = cm.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        var labels = w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        True(labels.Contains("Lunghezza (m)") && !labels.Contains("Lunghezza dichiarata (m)"), "campo «Lunghezza (m)» nella prova cavo");
        var len = Find<TextBox>(w, "cavo-lunghezza")!; var warn = Find<TextBlock>(w, "cavo-lunghezza-avviso")!;
        len.Text = "85"; Dispatcher.UIThread.RunJobs(); True(!warn.IsVisible, "lunghezza 85 m: nessun avviso");
        len.Text = "95,5"; Dispatcher.UIThread.RunJobs(); True(warn.IsVisible && (warn.Text ?? "").Contains("90 m") && (warn.Text ?? "").Contains("non cambia"), "lunghezza 95,5 m: avviso informativo oltre 90 m");
        ScrollTo(w, "cavo-lunghezza"); Shot(w, "lunghezza-campo-avviso-95m.png");
        var texts = string.Join("\n", w.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? ""));
        True(!texts.Contains("Terminat"), "prova cavo: nessun «server di test» visibile");
        w.Close();

        // Informazioni: scopo e glossario
        var w2 = new Window { Width = 1400, Height = 1500 };
        var info = new InfoModule(); info.Initialize(new NkContext(new AppData(), oui, w2)); w2.Content = info.CreateView(); w2.Show(); Dispatcher.UIThread.RunJobs();
        var scopo = Find<TextBlock>(w2, "info-scopo");
        True(scopo != null && scopo.Text == Brand.Purpose, "Informazioni: scopo del prodotto");
        Dispatcher.UIThread.RunJobs();
        True(scopo != null && scopo.TextAlignment == TextAlignment.Justify, "Informazioni: scopo giustificato");
        var it = string.Join("\n", w2.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? ""));
        True(it.Contains("iSINAPSi | networKING") && it.Contains("0.1.0-alpha16.11-test"), "Informazioni: nome «iSINAPSi | networKING» e versione");
        Shot(w2, "informazioni-scopo.png");
        var tab = Find<TabItem>(w2, "info-tab-glossario");
        True(tab != null && (tab.Header?.ToString() ?? "") == "Glossario", "Informazioni: scheda «Glossario»");
        var tabs = tab?.Parent as TabControl ?? tab?.GetVisualAncestors().OfType<TabControl>().FirstOrDefault();
        if (tabs != null && tab != null) { tabs.SelectedItem = tab; Dispatcher.UIThread.RunJobs(); }
        var gl = Find<StackPanel>(w2, "info-glossario");
        var gt = gl == null ? "" : string.Join("\n", gl.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? ""));
        True(gt.Contains("server di test") && gt.Contains("Rete LAN") && gt.Contains("Latenza / ping") && !gt.Contains("Terminat"), "glossario: voci presenti, «server di test»");
        var body = gl?.GetVisualDescendants().OfType<TextBlock>().Where(t => t.TextWrapping == TextWrapping.Wrap).ToList() ?? new();
        True(body.Count > 5 && body.All(t => t.TextAlignment == TextAlignment.Justify), "glossario: definizioni giustificate senza sillabazione");
        ScrollTo(w2, "info-glossario"); Shot(w2, "informazioni-glossario.png");
        w2.Close();
        return (ok, fail);
    }
}
