// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

/// <summary>16.11 (correzione 15/12): vista «CONFLITTI IP e VLAN» (voce di menu propria: presente in Semplice ed Esperto).</summary>
static class L2Fix1611Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL l2fixui " + what); } }
    static T? Find<T>(Visual w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().FirstOrDefault(x => x.Name == name);
    static void Wait(Task t, int ms = 30000) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (!t.IsCompleted && sw.ElapsedMilliseconds < ms) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } Dispatcher.UIThread.RunJobs(); }
    static void ScrollTo(Window w, string name, double above)
    {
        var sv = w.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(); var c = Find<Control>(w, name);
        if (sv != null && c != null) { var pt = c.TranslatePoint(new Point(0, 0), sv.Content as Visual ?? sv); if (pt.HasValue) sv.Offset = new Vector(0, Math.Max(0, pt.Value.Y - above)); }
        Dispatcher.UIThread.RunJobs();
    }
    static void WaitRecheck(L2Module m) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (m.Rechecking && sw.ElapsedMilliseconds < 10000) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } Dispatcher.UIThread.RunJobs(); }
    public static (int, int) Run(OuiDb oui)
    {
        ok = fail = 0;
        True(NkContext.Discover().Any(m => m is L2Module && m.Title == "CONFLITTI IP e VLAN"), "voce di menu propria");
        var w = new Window { Width = 1400, Height = 760 };
        var ctx = new NkContext(new AppData(), oui, w);
        var m = new L2Module(); m.Initialize(ctx); ctx.Modules.Add(m);
        w.Content = m.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        True(m.Conflicts.Count == 0 && m.ConflictSummary.Text!.Contains("Nessun conflitto"), "nessun conflitto inventato all'avvio");
        True(m.Op.Result != null && m.BuildReport().Title == "Conflitti IP e VLAN", "barra con export");
        // cattura simulata: pktmon finto, sonda finta, file d'esempio
        int starts = 0, stops = 0;
        m.PktmonOverride = (start, etl, pcap) => { if (start) starts++; else stops++; return Task.FromResult((true, "Ok.")); };
        m.ProbeOverride = t => Task.FromResult(254); m.ReadPcapOverride = _ => L2Samples.Sample(); m.SkipConfirm = true; m.TickMs = 5;
        m.SetLocalForTest(new[] { ("Ethernet 2", 20) }, new[] { "VLAN-Camere" });
        bool answers = false; m.AliveOverride = ip => Task.FromResult(answers || ip != 0xC0A80832u);
        var dir = Path.Combine(Path.GetTempPath(), "nk-l2-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
        Wait(m.RunCaptureAsync(3, Path.Combine(dir, "l2.etl"), Path.Combine(dir, "l2.pcapng")));
        True(starts == 1 && stops == 1, $"pktmon avviato e fermato (avvii {starts}, arresti {stops})");
        True(m.Conflicts.Count == 2 && m.Conflicts.Any(c => c.IpText == "192.168.8.50" && c.Kind == "conflitto" && c.Macs.Count == 2), "conflitto dalla cattura ARP");
        True(m.ConflictSummary.Text!.Contains("1 conflitto di IP") && m.ConflictSummary.Text.Contains("1 da verificare"), "esito conflitti");
        True(m.ConflictTable.Children.Count == 1, "tabella conflitti");
        True(string.Join("|", m.Vlans.Select(v => v.Id)) == "10|20|30|100", "elenco VLAN");
        True(m.VlanSummary.Text!.Contains("4 VLAN") && m.VlanSummary.Text.Contains("VLAN-Camere"), "esito VLAN e schede senza ID");
        True(m.CaptureState.Text!.Contains("sonda ARP su 254 IP"), "sonda ARP attiva");
        // 16.11: un conflitto già visto resta in elenco e il suo stato dipende dalla risposta (pallino rosso / verde)
        WaitRecheck(m); Wait(m.RecheckAsync()); WaitRecheck(m);
        var c50 = m.Conflicts.First(c => c.IpText == "192.168.8.50");
        True(c50.Alive == false && c50.StateText == "nessuna risposta", "l2 stato: nessuna risposta");
        True(m.Conflicts.Any(c => c.IpText != "192.168.8.50" && c.Alive == true && c.StateText == "OK"), "l2 stato: OK per chi risponde");
        True(Find<TextBlock>(w, "l2-stato-nessuna-risposta") != null && Find<TextBlock>(w, "l2-stato-ok") != null, "l2 stato: pallino e testo nella tabella");
        True(m.BuildReport().Table.Any(t => t.Count > 4 && t[1] == "192.168.8.50" && t[4].Contains("nessuna risposta")), "l2 stato: nel rapporto");
        ScrollTo(w, "l2-conflitti", 140); Indici1611Ui.Shot(w, "12-conflitti-ip-stato-pallini.png");
        var rep = m.BuildReport(); var html = rep.Html();
        True(rep.Table.Count == 6 && html.Contains("192.168.8.50") && html.Contains("TELECAMERE") && html.Contains("SNMP"), "rapporto HTML con origini e limiti");
        True(rep.Pdf(null).Length > 1000, "rapporto PDF");
        // una nuova cattura senza conflitti NON cancella quelli già visti
        m.ReadPcapOverride = _ => L2Samples.Pcap(new (double, byte[])[] { (0, L2Samples.Arp(1, "AA-AA-AA-00-00-01", "192.168.8.99", "192.168.8.1")) });
        Wait(m.RunCaptureAsync(3, Path.Combine(dir, "l2b.etl"), Path.Combine(dir, "l2b.pcapng"))); WaitRecheck(m);
        True(m.Conflicts.Any(c => c.IpText == "192.168.8.50"), "l2 stato: il conflitto già visto resta in elenco");
        // riprende a rispondere: OK, pallino verde
        answers = true; Wait(m.RecheckAsync()); WaitRecheck(m);
        True(m.Conflicts.First(c => c.IpText == "192.168.8.50").Alive == true && m.Conflicts.All(c => c.StateText == "OK"), "l2 stato: ripreso a rispondere, OK");
        True(Find<TextBlock>(w, "l2-stato-nessuna-risposta") == null, "l2 stato: nessun pallino rosso rimasto");
        answers = false; Wait(m.RecheckAsync()); WaitRecheck(m);
        // pktmon non disponibile: nessun conflitto inventato, messaggio chiaro
        var m2 = new L2Module(); m2.Initialize(ctx); var w2 = new Window { Width = 900, Height = 700, Content = m2.CreateView() }; w2.Show();
        m2.PktmonOverride = (s, e, p) => Task.FromResult((false, "")); m2.SkipConfirm = true; m2.TickMs = 5;
        Wait(m2.RunCaptureAsync(3, Path.Combine(dir, "b.etl"), Path.Combine(dir, "b.pcapng")));
        True(m2.Conflicts.Count == 0 && m2.CaptureState.Text!.Contains("pktmon non disponibile"), "pktmon assente: messaggio e nessun dato");
        w2.Close();
        try { Directory.Delete(dir, true); } catch { }
        Calc1611Ui.Shot(w, "06-conflitti-ip.png");
        ScrollTo(w, "l2-conflitti", 90); Calc1611Ui.Shot(w, "07-conflitti-ip-tabella.png");
        ScrollTo(w, "l2-vlan", 110); Calc1611Ui.Shot(w, "08-vlan-presenti.png");
        return (ok, fail);
    }
}
