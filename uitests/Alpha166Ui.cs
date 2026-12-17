// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Modules;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

static class Alpha166Ui
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a166ui " + what); } }
    internal static void Wait(Task t, int ms = 60000) { var sw = System.Diagnostics.Stopwatch.StartNew(); while (!t.IsCompleted && sw.ElapsedMilliseconds < ms) { Dispatcher.UIThread.RunJobs(); System.Threading.Thread.Sleep(10); } Dispatcher.UIThread.RunJobs(); }

    internal static CableTestResult Mk(CableTestConfig cfg, bool calibration)
    {
        var r = new CableTestResult { Config = cfg, Started = DateTime.Now };
        r.Before = new LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 1000, OutPackets = 1000, InErrors = 0, OutErrors = 0, CrcErrors = 0 };
        r.After = new LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 900000, OutPackets = 900000, InErrors = 0, OutErrors = 0, CrcErrors = 0 };
        r.Phases.Add(new PhaseResult { Key = "down", Title = "TCP download (terminatore → questo host)", Ran = true, Mbps = 963, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "up", Title = "TCP upload (questo host → terminatore)", Up = true, Ran = true, Mbps = 941, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "bidir-up", Title = "TCP nei due sensi (upload)", Up = true, Bidir = true, Ran = true, Mbps = 936.3, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "bidir-down", Title = "TCP nei due sensi (download)", Bidir = true, Ran = true, Mbps = 791.5, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "udp-up", Title = "UDP upload", Udp = true, Up = true, Ran = true, Mbps = 470, TargetMbps = 470, Packets = 1000, JitterMs = 0.021 });
        var ps = new PingStats(); for (int i = 0; i < 15; i++) ps.Rtts.Add(0.5 + i * 0.01); r.IdlePing = ps;
        r.Finished = DateTime.Now.AddSeconds(25);
        CableEvaluator.Evaluate(r); return r;
    }

    public static (int ok, int fail) Run(OuiDb oui)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "nk-a166-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(tmp);
        var w = new Window { Width = 1500, Height = 2200 };
        var ctx = new NkContext(new AppData(), oui, w);
        var cm = new CableModule(); cm.Initialize(ctx); w.Content = cm.CreateView(); w.Show(); Dispatcher.UIThread.RunJobs();
        cm.CalibrationAskOverride = () => Task.FromResult(true);
        cm.NewSessionForTest(tmp, "Tessere");
        cm.SetForTest(2, 2, "192.168.10.2", 5201, "Pi");
        cm.RunnerOverride = (cfg, ct) => Task.FromResult(Mk(cfg, cfg.IsCalibration));

        foreach (var rapid in new[] { true, false })
        {
            var mode = w.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(x => x.Name == "cavo-modalita");
            if (mode != null) mode.SelectedIndex = rapid ? 0 : 1;
            string md = rapid ? "Rapido" : "Completo";
            // taratura
            Wait(cm.Run(null, true)); Dispatcher.UIThread.RunJobs();
            var g = cm.LastGaugeForTest;
            True(g != null && g.Up > 900, $"{md} taratura: tessera UPLOAD = {g?.Up:0}");
            True(g != null && g.Down > 900, $"{md} taratura: tessera DOWNLOAD = {g?.Down:0}");
            True(g != null && g.Both > 1700, $"{md} taratura: tessera ENTRAMBI = {g?.Both:0}");
            True(g != null && !double.IsNaN(g.Ping) && g.Ping > 0, $"{md} taratura: tessera PING = {g?.Ping}");
            True(g != null && !double.IsNaN(g.Jitter) && g.Jitter >= 0, $"{md} taratura: tessera JITTER = {g?.Jitter}");
            True(g != null && g.Done, $"{md} taratura: tachimetro nello stato finale");
            // prova cavo
            Wait(cm.Run(null, false)); Dispatcher.UIThread.RunJobs();
            g = cm.LastGaugeForTest;
            True(g != null && g.Up > 900 && g.Down > 900 && g.Both > 1700 && !double.IsNaN(g.Ping) && !double.IsNaN(g.Jitter), $"{md} prova cavo: tutte le tessere valorizzate (up {g?.Up:0} down {g?.Down:0} both {g?.Both:0} ping {g?.Ping} jit {g?.Jitter})");
        }
        // immagine della riga «Riusa automaticamente … entro [N] giorni» (NumericUpDown allargato)
        try
        {
            var tabs = w.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(x => x.Name == "cavo-schede"); if (tabs != null) tabs.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            var days = w.GetVisualDescendants().OfType<NumericUpDown>().First(x => x.Name == "cavo-taratura-giorni");
            var row = days.Parent as Control ?? days;
            var px = new Avalonia.PixelSize((int)Math.Ceiling(row.Bounds.Width) + 8, (int)Math.Ceiling(row.Bounds.Height) + 8);
            using var rtb = new Avalonia.Media.Imaging.RenderTargetBitmap(px, new Avalonia.Vector(96, 96));
            rtb.Render(row);
            var shotPath = Path.Combine(Path.GetTempPath(), "alpha16.6-numericupdown-giorni.png"); rtb.Save(shotPath);
            Console.WriteLine($"screenshot: {shotPath} ({px.Width}x{px.Height})");
        }
        catch (Exception ex) { Console.WriteLine("screenshot non riuscito: " + ex.Message); }
        return (ok, fail);
    }
}
