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
using ISinapsiNetworking.UI;

/// <summary>16.11: vista CALCOLATORE IP e DHCP (voce di menu propria, quindi presente in Semplice ed Esperto).</summary>
static class Calc1611Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL calc1611ui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Click(Button? b) { b?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }
    internal static void Shot(Window w, string name)
    {
        var dir = Environment.GetEnvironmentVariable("CALC_SHOTS"); if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(Alpha167Ui.ShotDir)) return;
        try { Directory.CreateDirectory(dir); for (int i = 0; i < 3; i++) Dispatcher.UIThread.RunJobs(); Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)?.Save(Path.Combine(dir, name)); } catch (Exception ex) { Console.WriteLine("shot " + name + ": " + ex.Message); }
    }
    static uint I(string s) { Ipv4Subnet.TryParseIp(s, out var v); return v; }
    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        True(NkContext.Discover().Any(m => m is CalcModule), "modulo scoperto nel menu");
        var w = new Window { Width = 1400, Height = 1500 };
        var ctx = new NkContext(new AppData(), oui, w);
        var m = new CalcModule(); m.Initialize(ctx);
        w.Content = m.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        m.IpBox.Text = "192.168.8.77"; m.MaskBox.Text = "/24"; Dispatcher.UIThread.RunJobs();
        True(m.Current?.ToString() == "192.168.8.0/24", "calcolo da CIDR");
        True((int)m.PrefixSlider.Value == 24, "cursore sul prefisso");
        m.PrefixSlider.Value = 26; Dispatcher.UIThread.RunJobs();
        True(m.MaskBox.Text == "255.255.255.192" && m.Current?.ToString() == "192.168.8.64/26", "cursore cambia la sottorete");
        True(m.PrefixInfo.Text!.Contains("62 host"), "info prefisso");
        m.CheckBox_.Text = "192.168.8.130"; Dispatcher.UIThread.RunJobs();
        True(m.CheckOut.Text!.StartsWith("✖"), "verifica IP fuori");
        m.CheckBox_.Text = "192.168.8.100"; Dispatcher.UIThread.RunJobs();
        True(m.CheckOut.Text!.StartsWith("✔"), "verifica IP dentro");
        m.SplitBox.Text = "28"; Click(Find<Button>(w, "calc-dividi-btn"));
        True(m.SplitOut.Text!.Contains("4 sottoreti /28"), "divisione");
        Click(Find<Button>(w, "calc-copia-tutto"));
        True(CopyMenus.Last.Contains("Broadcast:") && CopyMenus.Last.Contains("192.168.8.127"), "copia tutti i valori");
        Shot(w, "01-calcolatore.png");

        m.NetBox.Text = "192.168.8.0/24"; m.GwBox.Text = "192.168.8.1"; m.SelfBox.Text = "192.168.8.50";
        m.SetOccupiedForTest(new[] { "192.168.8.2", "192.168.8.10", "192.168.8.11", "192.168.8.100", "192.168.8.101", "192.168.8.200", "192.168.8.230" }.Select(I));
        Click(Find<Button>(w, "dhcp-aggiorna"));
        True(m.Plan != null && m.GridPanel.Children.Count == 26, "griglia 26 righe");
        True(m.StartBox.Text == "192.168.8.102" && m.EndBox.Text == "192.168.8.199", "pool suggerito");
        True(m.DhcpWarn.Text!.StartsWith("✔"), "pool pulito");
        m.StartBox.Text = "192.168.8.1"; Dispatcher.UIThread.RunJobs();
        True(m.DhcpWarn.Text!.Contains("gateway") && m.DhcpWarn.Text.Contains("questo PC"), "avviso gateway/PC");
        Click(Find<Button>(w, "dhcp-suggerisci"));
        True(m.StartBox.Text == "192.168.8.102", "suggerisci di nuovo");
        var rep = m.PlanReport();
        True(rep.Table.Count == 26 && rep.Html().Contains("Piano pool DHCP"), "report HTML del piano");
        var pdf = rep.Pdf(null); True(pdf.Length > 1000, "report PDF del piano");
        var sv = w.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        var card = Find<StackPanel>(w, "dhcp-griglia");
        if (sv != null && card != null) { var pt = card.TranslatePoint(new Point(0, 0), sv.Content as Visual ?? sv); if (pt.HasValue) sv.Offset = new Vector(0, Math.Max(0, pt.Value.Y - 360)); }
        Shot(w, "02-piano-dhcp-blocchi-10.png");
        return (ok, fail);
    }
}
