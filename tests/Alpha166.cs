// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

static class Alpha166
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a166 " + what); } }

    static CableTestResult Mk()
    {
        var r = new CableTestResult();
        r.Config.Category = CableCategory.Cat6; r.Config.Terminator = CableTerminator.OtherIperf3; r.Config.Host = "192.168.10.2"; r.Config.Label = "Cavo 10 metri"; r.Config.Bidir = true; r.Config.Udp = true;
        r.Before = new LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 1000, OutPackets = 1000 };
        r.After = new LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 900000, OutPackets = 900000 };
        r.Phases.Add(new PhaseResult { Key = "down", Title = "TCP download (terminatore → questo host)", Ran = true, Mbps = 963, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "up", Title = "TCP upload (questo host → terminatore)", Up = true, Ran = true, Mbps = 941, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "bidir-up", Title = "TCP nei due sensi (upload)", Up = true, Bidir = true, Ran = true, Mbps = 936.3, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "bidir-down", Title = "TCP nei due sensi (download)", Bidir = true, Ran = true, Mbps = 791.5, Seconds = 5 });
        r.Phases.Add(new PhaseResult { Key = "udp-up", Title = "UDP upload", Udp = true, Up = true, Ran = true, Mbps = 470, TargetMbps = 470, Packets = 1000, JitterMs = 0.02 });
        var ps = new PingStats(); for (int n = 0; n < 15; n++) ps.Rtts.Add(0.5); r.IdlePing = ps;
        r.Started = DateTime.Now; r.Finished = DateTime.Now.AddSeconds(25);
        CableEvaluator.Evaluate(r); return r;
    }

    /// <summary>Testo visibile dell'HTML (senza tag, senza dati base64 delle immagini).</summary>
    static string VisibleText(string html)
    {
        var t = Regex.Replace(html, "base64,[A-Za-z0-9+/=]+", "base64,");
        t = Regex.Replace(t, "<style.*?</style>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        return Regex.Replace(t, "<[^>]*>", "");
    }

    public static (int ok, int fail) Run()
    {
        var r = Mk();
        var ses = new CableSession { JobName = "Prova", Folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nk-a166-ses") };
        ses.Entries.Add(CableSessionEntry.From(r, "Cavo 10 metri"));
        var docs = new Dictionary<string, string>
        {
            ["rapporto cavo"] = CableReport.Html(r, "Tecnico"),
            ["completo lavorazione"] = CableSessionExports.CompleteHtml(ses, "Tecnico"),
            ["riepilogo lavorazione"] = CableSessionReport.Html(ses, "Tecnico"),
            ["sintetico"] = CableSessionExports.SyntheticHtml(ses, "Tecnico"),
        };
        foreach (var (name, html) in docs)
        {
            var vis = VisibleText(html);
            True(!vis.Contains("\"color:") && !vis.Contains("\"font-size:") && !vis.Contains("style="), $"{name}: nessun attributo HTML nel testo visibile");
            True(!vis.Contains("andata:"), $"{name}: nessuna sequenza «andata:» (contiene «data:», che alcuni visualizzatori scambiano per un URI di dati)");
        }
        True(VisibleText(docs["rapporto cavo"]).Contains("TCP nei due sensi (upload): 936,3"), "riga «TCP nei due sensi (upload)» intera nel rapporto");
        var pdf = CableReport.Pdf(r, "Tecnico", null);
        True(pdf.Length > 5000, "PDF generato");
        // tessere del tachimetro dal risultato finale
        var g = SpeedGauge.FromCable(r);
        True(g.Up > 900 && g.Down > 900 && g.Both > 1700 && !double.IsNaN(g.Ping) && !double.IsNaN(g.Jitter), $"FromCable: tessere up {g.Up:0} down {g.Down:0} both {g.Both:0} ping {g.Ping} jit {g.Jitter}");
        r.IdlePing = null; var lp = new PingStats(); for (int n = 0; n < 5; n++) lp.Rtts.Add(1.2); r.LoadPing = lp;
        var g2 = SpeedGauge.FromCable(r);
        True(!double.IsNaN(g2.Ping) && Math.Abs(g2.Ping - 1.2) < 0.01, "senza ping a riposo: tessera PING dal ping sotto carico");
        return (ok, fail);
    }
}
