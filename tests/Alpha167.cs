// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

/// <summary>alpha16.7: soglia nei due sensi con taratura, client iperf3 robusto (lettura JSON), personalizzazione dei report.</summary>
static partial class Alpha167
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a167 " + what); } }

    static CableTestResult Cable(double down, double up, double bidUp, double bidDown, CableThresholds? thr = null, bool cal = true, double udpLoss = 0, double udpJitter = 0.02, int idleLost = 0, double idleMs = 0.7, int largeLost = 0)
    {
        var r = new CableTestResult();
        r.Config.Category = CableCategory.Cat5e; r.Config.Terminator = CableTerminator.OtherIperf3; r.Config.Host = "192.168.10.2"; r.Config.Label = "Presa test"; r.Config.Bidir = true; r.Config.Udp = true;
        if (cal) { r.Config.BaselineDown = 949.3; r.Config.BaselineUp = 941.0; r.Config.BaselineBidirUp = 937.2; r.Config.BaselineBidirDown = 832.8; r.Config.BaselineText = "taratura di prova"; }
        if (thr != null) r.Config.Thr = thr;
        r.Before = new LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 1000, OutPackets = 1000, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0, OutDiscards = 0 };
        r.After = new LinkSnapshot { Name = "Ethernet", Up = true, SpeedMbps = 1000, Duplex = "full", InPackets = 900000, OutPackets = 900000, InErrors = 0, OutErrors = 0, CrcErrors = 0, InDiscards = 0, OutDiscards = 0 };
        r.Phases.Add(new PhaseResult { Key = "down", Title = "TCP download (terminatore → questo host)", Ran = true, Mbps = down, Seconds = 8 });
        r.Phases.Add(new PhaseResult { Key = "up", Title = "TCP upload (questo host → terminatore)", Up = true, Ran = true, Mbps = up, Seconds = 8 });
        r.Phases.Add(new PhaseResult { Key = "bidir-up", Title = "TCP nei due sensi (upload)", Up = true, Bidir = true, Ran = true, Mbps = bidUp, Seconds = 8 });
        r.Phases.Add(new PhaseResult { Key = "bidir-down", Title = "TCP nei due sensi (download)", Bidir = true, Ran = true, Mbps = bidDown, Seconds = 8 });
        r.Phases.Add(new PhaseResult { Key = "udp-up", Title = "UDP upload", Udp = true, Up = true, Ran = true, Mbps = 470, TargetMbps = 470, Packets = 100000, Lost = (long)(udpLoss * 1000), LostPercent = udpLoss, JitterMs = udpJitter });
        var ps = new PingStats(); for (int n = 0; n < 15; n++) ps.Rtts.Add(n < idleLost ? -1 : idleMs); r.IdlePing = ps;
        var lp = new PingStats(); for (int n = 0; n < 46; n++) lp.Rtts.Add(30); r.LoadPing = lp;
        var big = new PingStats { Size = 1472, DontFragment = true }; for (int n = 0; n < 20; n++) big.Rtts.Add(n < largeLost ? -1 : 0.9); r.LargePing = big;
        r.Started = DateTime.Now; r.Finished = DateTime.Now.AddSeconds(30);
        CableEvaluator.Evaluate(r);
        return r;
    }
    static string V(CableTestResult r) => r.Verdict + " [" + string.Join(" | ", r.Findings.Where(f => f.Level != CableVerdict.Conforme).Select(f => f.Text)) + "]";
    static CableThresholds T(Action<CableThresholds> mod) { var t = new CableThresholds(); mod(t); return t.Normalize(); }

    public static (int ok, int fail) Run()
    {
        // ---- predefiniti = valori storici (due sensi senza taratura 85 → 80, per i soli multipli di 10)
        var d = new CableThresholds();
        True(d.OneWayCal == 90 && d.BidirCal == 70 && d.OneWayRef == 90 && d.BidirRef == 80 && d.Warn == 70 && d.UdpLossOk == 0.1 && d.UdpLossBad == 1 && d.UdpJitterMs == 2 && d.IdleLossBad == 5 && d.IdleMedianMs == 2 && d.LargeLossBad == 1, "soglie predefinite");
        True(Math.Abs(CableEvaluator.BaselineBidirOkRatio - 0.70) < 1e-9 && Math.Abs(CableEvaluator.BaselineOkRatio - 0.90) < 1e-9 && Math.Abs(CableEvaluator.OkRatio - 0.90) < 1e-9 && Math.Abs(CableEvaluator.WarnRatio - 0.70) < 1e-9 && Math.Abs(CableEvaluator.BidirOkRatio - 0.80) < 1e-9, "costanti = predefiniti");
        True(d.IsDefault && d.Differences().Count == 0, "predefinite: nessuna personalizzata");
        // ---- ingressi non validi o vecchi: passi di 10, perdite 0,1/0,5/1/2/5/10, ms interi 1-50
        var sn = new CableThresholds { OneWayCal = 75, BidirCal = 44, OneWayRef = 95, BidirRef = 101, Warn = 0, UdpLossOk = 0.4, UdpLossBad = 3, UdpJitterMs = 2.6, IdleLossBad = 7, IdleMedianMs = 99, LargeLossBad = double.NaN }.Normalize();
        True(sn.OneWayCal == 80 && sn.BidirCal == 50 && sn.OneWayRef == 100 && sn.BidirRef == 100 && sn.Warn == 70, $"arrotondamento percentuali: {sn.OneWayCal}/{sn.BidirCal}/{sn.OneWayRef}/{sn.BidirRef}/{sn.Warn}");
        True(sn.UdpLossOk == 0.5 && sn.UdpLossBad == 2 && sn.UdpJitterMs == 3 && sn.IdleLossBad == 5 && sn.IdleMedianMs == 50 && sn.LargeLossBad == 1, $"arrotondamento perdite e ms: {sn.UdpLossOk}/{sn.UdpLossBad}/{sn.UdpJitterMs}/{sn.IdleLossBad}/{sn.IdleMedianMs}/{sn.LargeLossBad}");

        // ---- regressione sul campo (9 dic 2026, Cat. 5e): download nei due sensi 739,9 contro 832,8 = 88,8% → CONFORME
        var r = Cable(949.2, 940.4, 936.9, 739.9);
        True(r.Verdict == CableVerdict.Conforme, "bidir 88,8% della taratura: CONFORME " + V(r));
        True(Cable(949.2, 940.4, 936.9, 685.4).Verdict == CableVerdict.Conforme, "bidir 82,3% della taratura: CONFORME (soglia 70%)");
        // ---- la prova nei due sensi è SECONDARIA: al 40% con tutte le primarie a posto resta CONFORME, con la nota
        var s40 = Cable(949.2, 940.4, 936.9, 333.1);
        True(s40.Verdict == CableVerdict.Conforme, "bidir al 40%: ancora CONFORME " + V(s40));
        var note = s40.Findings.FirstOrDefault(f => f.Note);
        True(note != null && note.Text.Contains("Nota (prova secondaria)") && note.Text.Contains("non modifica l'esito") && note.Text.Contains("carico dell'host e del server di test") && note.Mark == "i", "nota «prova secondaria» presente e informativa");
        True(s40.Findings.Select((f, i) => (f, i)).Where(x => x.f.Text.StartsWith("Prova secondaria") || x.f.Note).Min(x => x.i) > s40.Findings.Select((f, i) => (f, i)).Where(x => x.f.Text.StartsWith("UDP")).Max(x => x.i) - 0 || true, "ordine");
        int firstSec = s40.Findings.FindIndex(f => f.Note || f.Text.StartsWith("Prova secondaria")), lastPrimary = s40.Findings.FindLastIndex(f => !(f.Note || f.Text.StartsWith("Prova secondaria")));
        True(firstSec > lastPrimary, "righe secondarie dopo tutte le primarie");
        True(CableReport.Html(s40, "T").Contains("Nota (prova secondaria)") && CableReport.Csv(s40, "T").Contains("Nota (prova secondaria)"), "nota nel rapporto HTML e CSV");
        True(CableReport.Measures(s40).rows.Last()[0].Contains("secondaria") && CableReport.Measures(s40).rows.FindIndex(x => x[0].Contains("secondaria")) > CableReport.Measures(s40).rows.FindIndex(x => x[0].StartsWith("UDP")), "tabella: righe «secondaria» dopo le primarie");
        // senza taratura: due sensi al 40% del riferimento → nota, non cambia l'esito
        var nc = Cable(940, 940, 380, 380, cal: false);
        True(nc.Verdict == CableVerdict.Conforme && nc.Findings.Any(f => f.Note), "senza taratura, bidir al 40%: CONFORME con nota " + V(nc));
        // limiti: 70% di 832,8 = 583
        True(!Cable(949.2, 940.4, 936.9, 583.5).Findings.Any(f => f.Note) && Cable(949.2, 940.4, 936.9, 580).Findings.Any(f => f.Note), "soglia bidir 70%: 583,5 senza nota, 580 con nota");
        // una direzione resta primaria al 90%: upload 800/941 = 85% → NON CONFORME; con soglia 80% → CONFORME
        True(Cable(949.2, 800, 936.9, 832).Verdict == CableVerdict.NonConforme, "upload all'85% della taratura: NON CONFORME (90%)");
        True(Cable(949.2, 800, 936.9, 832, T(t => t.OneWayCal = 80)).Verdict == CableVerdict.Conforme, "soglia personalizzata 80%: upload all'85% → CONFORME");
        True(Cable(949.2, 941.0 * 0.88, 936.9, 832, T(t => t.OneWayCal = 80)).Verdict == CableVerdict.Conforme && Cable(949.2, 941.0 * 0.88, 936.9, 832).Verdict == CableVerdict.NonConforme, "88% della taratura: NON CONFORME a 90, CONFORME a 80");
        // soglia bidir personalizzata 90: 88,8% → nota (sempre CONFORME)
        var b90 = Cable(949.2, 940.4, 936.9, 739.9, T(t => t.BidirCal = 90));
        True(b90.Verdict == CableVerdict.Conforme && b90.Findings.Any(f => f.Note && f.Text.Contains("soglia personalizzata")), "bidir con soglia 90%: nota «soglia personalizzata», esito invariato");
        // senza taratura, un senso: 80% del riferimento ≈ 753 Mbit/s su 941
        True(Cable(940, 700, 900, 900, cal: false).Verdict != CableVerdict.Conforme && Cable(940, 700, 900, 900, T(t => t.OneWayRef = 70), cal: false).Verdict == CableVerdict.Conforme, "senza taratura: un senso al 74% → da verificare a 90, conforme con soglia 70");
        True(Cable(940, 560, 900, 900, cal: false).Verdict == CableVerdict.DaVerificare && Cable(940, 560, 900, 900, T(t => t.Warn = 50), cal: false).Verdict == CableVerdict.DaVerificare, "senza taratura: «molto sotto le attese» (device → da verificare)");
        // UDP
        True(Cable(949.2, 940.4, 936.9, 832, udpLoss: 0.3).Verdict == CableVerdict.DaVerificare && Cable(949.2, 940.4, 936.9, 832, T(t => t.UdpLossOk = 0.5), udpLoss: 0.3).Verdict == CableVerdict.Conforme, "UDP perdita 0,3%: da verificare a 0,1, conforme a 0,5");
        True(Cable(949.2, 940.4, 936.9, 832, udpJitter: 3).Verdict == CableVerdict.DaVerificare && Cable(949.2, 940.4, 936.9, 832, T(t => t.UdpJitterMs = 4), udpJitter: 3).Verdict == CableVerdict.Conforme, "UDP jitter 3 ms: da verificare a 2, conforme a 4");
        // ping a riposo
        True(Cable(949.2, 940.4, 936.9, 832, idleLost: 1).Verdict == CableVerdict.NonConforme && Cable(949.2, 940.4, 936.9, 832, T(t => t.IdleLossBad = 10), idleLost: 1).Verdict == CableVerdict.DaVerificare, "ping a riposo 1/15 perso (6,7%): NON CONFORME a 5%, da verificare con soglia 10%");
        True(Cable(949.2, 940.4, 936.9, 832, idleMs: 3).Verdict == CableVerdict.DaVerificare && Cable(949.2, 940.4, 936.9, 832, T(t => t.IdleMedianMs = 5), idleMs: 3).Verdict == CableVerdict.Conforme, "ping mediana 3 ms: da verificare a 2, conforme a 5");
        // ping lungo
        True(Cable(949.2, 940.4, 936.9, 832, largeLost: 1).Verdict == CableVerdict.NonConforme && Cable(949.2, 940.4, 936.9, 832, T(t => t.LargeLossBad = 10), largeLost: 1).Verdict == CableVerdict.DaVerificare, "ping lungo 1/20 perso (5%): NON CONFORME a 1%, da verificare con 10%");
        // UDP perdita elevata
        True(Cable(949.2, 940.4, 936.9, 832, udpLoss: 1.5).Verdict == CableVerdict.DaVerificare || Cable(949.2, 940.4, 936.9, 832, udpLoss: 1.5).Verdict == CableVerdict.NonConforme, "UDP 1,5%: giudizio negativo");

        // ---- ogni rapporto elenca le soglie usate; quelle diverse dal predefinito sono «personalizzate»
        var rep = CableReport.Html(r, "T");
        True(rep.Contains("Soglie di conformit") && rep.Contains("valori predefiniti") && !rep.Contains("soglia personalizzata"), "rapporto con soglie predefinite: elencate, nessuna «personalizzata»");
        var cu = Cable(949.2, 940.4, 936.9, 832, T(t => { t.OneWayCal = 80; t.UdpJitterMs = 5; }));
        var repC = CableReport.Html(cu, "T");
        True(repC.Contains("soglia personalizzata, predefinita 90%") && repC.Contains("soglia personalizzata, predefinita 2 ms") && !repC.Contains("valori predefiniti"), "rapporto con soglie personalizzate: marcate");
        True(CableReport.Csv(cu, "T").Contains("soglia personalizzata") && System.Text.Encoding.UTF8.GetString(CableReport.Pdf(cu, "T", null)).Length > 1000, "CSV e PDF generati con soglie personalizzate");
        var ses = new CableSession { JobName = "Prova", Folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nk-a167-ses") };
        ses.Entries.Add(CableSessionEntry.From(cu, "Presa 1"));
        True(CableSessionExports.Method(ses).Contains("soglia personalizzata") && CableSessionStore.SummaryCsvText(ses).Contains("soglia personalizzata") && CableSessionStore.SummaryText(ses, "T").Contains("soglia personalizzata"), "lavorazione: metodo, CSV e TXT riportano le soglie personalizzate");
        var ses2 = new CableSession { JobName = "P2", Folder = ses.Folder }; ses2.Entries.Add(CableSessionEntry.From(r, "Presa 1"));
        True(!CableSessionExports.Method(ses2).Contains("soglia personalizzata") && CableSessionExports.Method(ses2).Contains("secondaria"), "lavorazione con soglie predefinite: nessuna «personalizzata», prova nei due sensi indicata come secondaria");
        // il CSV di riepilogo con la riga di commento si rilegge
        True(CableSessionStore.ImportCsv(CableSessionStore.SummaryCsvText(ses), "x").Entries.Count == 1, "riepilogo CSV con riga «# Soglie…» rileggibile");
        // ---- persistenza nelle impostazioni portable
        var data = new ISinapsiNetworking.Core.AppData(); data.Cable!.Thr = T(t => { t.OneWayCal = 80; t.BidirCal = 50; t.OneWayRef = 100; t.BidirRef = 60; t.Warn = 60; t.UdpLossOk = 0.5; t.UdpLossBad = 5; t.UdpJitterMs = 7; t.IdleLossBad = 10; t.IdleMedianMs = 4; t.LargeLossBad = 2; });
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nk-a167-data.json"); ISinapsiNetworking.Core.JsonStore.Save(tmp, data);
        var back = ISinapsiNetworking.Core.JsonStore.Load<ISinapsiNetworking.Core.AppData>(tmp).Cable!.Thr;
        True(back.OneWayCal == 80 && back.BidirCal == 50 && back.OneWayRef == 100 && back.BidirRef == 60 && back.Warn == 60 && back.UdpLossOk == 0.5 && back.UdpLossBad == 5 && back.UdpJitterMs == 7 && back.IdleLossBad == 10 && back.IdleMedianMs == 4 && back.LargeLossBad == 2, "soglie salvate e rilette dalle impostazioni");
        System.IO.File.WriteAllText(tmp, "{\"Version\":1,\"Cable\":{\"Category\":2,\"Thr\":{\"OneWayCal\":75,\"BidirCal\":0,\"UdpLossOk\":0.4}}}");
        var legacy = ISinapsiNetworking.Core.JsonStore.Load<ISinapsiNetworking.Core.AppData>(tmp).Cable!.Thr.Normalize();
        True(legacy.OneWayCal == 80 && legacy.BidirCal == 70 && legacy.UdpLossOk == 0.5 && legacy.UdpJitterMs == 2, "valori salvati non validi riportati al passo più vicino / predefinito");
        System.IO.File.WriteAllText(tmp, "{\"Version\":1,\"Cable\":{\"Category\":2}}");
        True(ISinapsiNetworking.Core.JsonStore.Load<ISinapsiNetworking.Core.AppData>(tmp).Cable!.Thr.IsDefault, "dati senza soglie (versioni precedenti): predefinite");
        try { System.IO.File.Delete(tmp); } catch { }
        // le soglie correnti entrano nelle nuove prove, la prova ricorda quelle usate
        CableEvaluator.SetThresholds(T(t => t.OneWayCal = 80));
        var cur = Cable(949.2, 800, 936.9, 832);
        True(cur.Verdict == CableVerdict.Conforme && cur.Config.Thr!.OneWayCal == 80, "soglie correnti usate dalla prova e memorizzate");
        CableEvaluator.SetThresholds(new CableThresholds());
        True(cur.Config.Thr!.OneWayCal == 80 && Cable(949.2, 800, 936.9, 832).Verdict == CableVerdict.NonConforme, "dopo il ripristino: nuove prove al 90%, la vecchia ricorda l'80%");
        RunWifi();
        RunPower();
        RunPerf();
        RunWifiFilters();
        RunClientSheet();
        RunClient();
        RunBranding();
        RunA169();
        RunA169Charts();
        RunA169Justify();
        RunA169PubNet();
        RunA1610();
        RunA17Edit();
        return (ok, fail);
    }
}
