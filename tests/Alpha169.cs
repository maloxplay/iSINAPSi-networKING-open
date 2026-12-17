// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

/// <summary>alpha16.9: ping a riposo assestato e ripetuto, condizioni senza doppioni, percentuali ≤ 100%, MB/s, timbro sulla stessa riga.</summary>
static partial class Alpha167
{
    /// <summary>Pinger finto: risposta (ms) o -1 per ogni chiamata, secondo una funzione del numero d'ordine (da 1).</summary>
    static CableRunner FakeRunner(Func<int, bool> reply, out List<string> log, int stableTimeoutMs = 15000)
    {
        int n = 0; var lg = new List<string>(); log = lg;
        return new CableRunner { Pinger = (h, size, to, df) => Task.FromResult(reply(Interlocked.Increment(ref n)) ? 0.8 : -1.0), Log = lg.Add, StableTimeoutMs = stableTimeoutMs, StableIntervalMs = 20 };
    }

    static CableTestResult CleanRun(CableTestConfig c)
    {
        var r = Cable(949.2, 940.4, 936.9, 780);
        r.Config.Thr = null; r.Config.Host = c.Host;
        return r;
    }

    static void RunA169()
    {
        // ---------- 1) ping a riposo: attesa di risposte stabili
        var cfg = new CableTestConfig { Host = "192.168.10.2", PingCount = 8 };
        var res = new CableTestResult { Config = cfg };
        var run = FakeRunner(k => k >= 3, out var log);   // primi due ping persi, poi sempre risposte
        run.IdlePingPhase(cfg, res, "192.168.10.2", CancellationToken.None).GetAwaiter().GetResult();
        True(log.Any(l => l.Contains("Ping di preparazione: 3 risposte di fila")) && res.IdlePing!.Sent == 8 && res.IdlePing.Received == 8 && !res.IdleRepeated, "ping a riposo: attende 3 risposte di fila e le registra (" + string.Join(" | ", log) + ")");

        // attesa non raggiunta (risposte mai consecutive): messaggio e il ping parte comunque
        var res2 = new CableTestResult { Config = cfg };
        var run2 = FakeRunner(k => k <= 1 || k % 2 == 0 && k < 40, out var log2, stableTimeoutMs: 400);
        run2.IdlePingPhase(cfg, res2, "192.168.10.2", CancellationToken.None).GetAwaiter().GetResult();
        True(log2.Any(l => l.Contains("risposte di fila non raggiunte") && l.Contains("il ping a riposo parte comunque")), "attesa limitata: «non raggiunte», il ping a riposo parte comunque (" + string.Join(" | ", log2.Take(4)) + ")");

        // ---------- 2) perdite all'inizio: serie ripetuta una volta; la seconda pulita sostituisce la prima, nota informativa
        var res3 = new CableTestResult { Config = cfg };
        var run3 = FakeRunner(k => !(k >= 5 && k <= 9), out var log3);   // 1 risposta + 3 di assestamento, poi 5 perse all'inizio della serie, poi tutto bene
        run3.IdlePingPhase(cfg, res3, "192.168.10.2", CancellationToken.None).GetAwaiter().GetResult();
        True(res3.IdleRepeated && res3.IdlePingFirst!.Received == 3 && res3.IdlePing!.Received == 8, $"perdite all'inizio: ripetuto una volta ({res3.IdlePingFirst?.Received}/{res3.IdlePingFirst?.Sent} poi {res3.IdlePing?.Received}/{res3.IdlePing?.Sent})");
        True(log3.Any(l => l.Contains("concentrate all'inizio della serie") && l.Contains("si ripete una volta")) && log3.Any(l => l.Contains("Ping a riposo (ripetuto): 8/8")), "registro: ripetizione annunciata e risultato (" + string.Join(" | ", log3) + ")");
        var ok3 = CleanRun(cfg); ok3.IdlePing = res3.IdlePing; ok3.IdlePingFirst = res3.IdlePingFirst; ok3.IdleRepeated = true; CableEvaluator.Evaluate(ok3);
        True(ok3.Verdict == CableVerdict.Conforme && ok3.Findings.Any(f => f.Note && f.Text.Contains("primo ping a riposo") && f.Text.Contains("scartato")), "seconda serie pulita: CONFORME con nota «primo ping scartato» " + V(ok3));
        True(CableReport.Html(ok3, "T").Contains("primo tentativo (scartato"), "rapporto: primo tentativo del ping a riposo indicato");

        // ---------- 3) ancora perdite dopo la ripetizione ma resto pulito: PROVA NON VALIDA · DA RIPETERE (non NON CONFORME)
        var res4 = new CableTestResult { Config = cfg };
        var run4 = FakeRunner(k => k <= 4 || k % 5 == 0, out var log4, stableTimeoutMs: 300);   // dopo l'assestamento tutte le risposte sono perse
        run4.IdlePingPhase(cfg, res4, "192.168.10.2", CancellationToken.None).GetAwaiter().GetResult();
        True(res4.IdleRepeated && log4.Count(l => l.Contains("si ripete una volta")) == 1, "ripetizione eseguita una sola volta (" + res4.IdleRepeated + " " + res4.IdlePing?.Received + " " + string.Join(" | ", log4) + ")");
        var bad = CleanRun(cfg);
        bad.IdlePing = new PingStats(); for (int i = 0; i < 20; i++) bad.IdlePing.Rtts.Add(i < 17 ? -1 : 0.8);
        bad.IdlePingFirst = new PingStats(); for (int i = 0; i < 20; i++) bad.IdlePingFirst.Rtts.Add(i < 17 ? -1 : 0.7);
        bad.IdleRepeated = true; CableEvaluator.Evaluate(bad);
        True(bad.Verdict == CableVerdict.NonValida && bad.Findings.Any(f => f.Level == CableVerdict.NonValida && f.Text.StartsWith("Da ripetere: ") && f.Text.Contains("non è un difetto del cavo")), "perdite persistenti solo nel ping a riposo, resto pulito: PROVA NON VALIDA, da ripetere " + V(bad));
        True(CableEvaluator.ResultTitle(bad) == "PROVA NON VALIDA · DA RIPETERE" && CableEvaluator.IsRepeatReason(bad.Verdict, CableEvaluator.Reason(bad)), "titolo dell'esito: PROVA NON VALIDA · DA RIPETERE");
        True(CableReport.Html(bad, "T").Contains("DA RIPETERE") && CableSessionEntry.From(bad, "P01") is { } en && en.Verdict == CableVerdict.NonValida && CableEvaluator.IsRepeatReason(en.Verdict, en.Reason), "rapporto e riga di lavorazione: motivo «da ripetere»");
        // perdite vere: anche sotto carico → NON CONFORME
        var real = CleanRun(cfg); real.IdlePing = bad.IdlePing; real.IdlePingFirst = bad.IdlePingFirst; real.IdleRepeated = true;
        real.LoadPing = new PingStats(); for (int i = 0; i < 40; i++) real.LoadPing.Rtts.Add(i % 4 == 0 ? -1 : 30); CableEvaluator.Evaluate(real);
        True(real.Verdict == CableVerdict.NonConforme, "perdite anche sotto carico: NON CONFORME " + V(real));
        // altro difetto (UDP): resta NON CONFORME e l'esito non diventa «da ripetere»
        var udp = Cable(949.2, 940.4, 936.9, 780, udpLoss: 3);
        udp.IdlePing = bad.IdlePing; udp.IdlePingFirst = bad.IdlePingFirst; udp.IdleRepeated = true; CableEvaluator.Evaluate(udp);
        True(udp.Verdict == CableVerdict.NonConforme && !udp.Findings.Any(f => f.Level == CableVerdict.NonValida), "perdita UDP vera + ping a riposo: NON CONFORME, non «da ripetere»");
        // senza ripetizione (risultato di versioni precedenti) il giudizio non cambia
        var old = Cable(949.2, 940.4, 936.9, 780, idleLost: 10);
        True(old.Verdict == CableVerdict.NonConforme, "ping a riposo con perdite senza ripetizione: NON CONFORME come prima");
        True(CableEvaluator.IdleLossAtStart(new PingStats { Rtts = { -1, -1, -1, 0.5, 0.5, 0.5, 0.5, 0.5, 0.5 } }) && !CableEvaluator.IdleLossAtStart(new PingStats { Rtts = { 0.5, 0.5, 0.5, 0.5, 0.5, 0.5, -1, -1, -1 } }), "perdite concentrate all'inizio riconosciute");
        // la taratura con ping a riposo non valido non è utilizzabile
        var cal = Cable(949.2, 940.4, 936.9, 780); cal.Config.IsCalibration = true; cal.IdlePing = bad.IdlePing; cal.IdlePingFirst = bad.IdlePingFirst; cal.IdleRepeated = true; CableEvaluator.Evaluate(cal);
        True(CableEvaluator.CalibrationStatus(cal) == "TARATURA NON VALIDA", "taratura con ping a riposo non assestato: TARATURA NON VALIDA (da rifare)");

        // ---------- 4) condizioni di misura senza doppioni
        True(PowerConditions.Text("battery", 92, "Prestazioni eccellenti", "sospeso durante la prova: Wi-Fi", "Prestazioni eccellenti", false) == "a batteria 92% · Wi-Fi sospeso · profilo Prestazioni eccellenti (già al massimo)", "condizioni: profilo già al massimo scritto una volta: " + PowerConditions.Text("battery", 92, "Prestazioni eccellenti", "sospeso durante la prova: Wi-Fi", "Prestazioni eccellenti", false));
        True(PowerConditions.Text("ac", -1, "Bilanciato", "", "Prestazioni migliori", false, "Efficienza energetica migliore") == "con alimentatore · profilo Bilanciato · prestazioni massime attivate (da Efficienza energetica migliore)", "condizioni: modalità cambiata dal programma: " + PowerConditions.Text("ac", -1, "Bilanciato", "", "Prestazioni migliori", false, "Efficienza energetica migliore"));
        True(PowerConditions.Text("ac", -1, "Bilanciato", "", "Bilanciato", false) == "con alimentatore · profilo Bilanciato", "condizioni: opzione spenta, nessun doppione");
        True(PowerConditions.Text("ac", -1, "Prestazioni elevate", "", "Prestazioni migliori", false, "Prestazioni elevate") == "con alimentatore · profilo Prestazioni elevate · prestazioni massime attivate", "condizioni: precedente = profilo, senza «da» ripetuto");
        var cc = Cable(949.2, 940.4, 936.9, 780); cc.Config.PowerPlan = "Prestazioni eccellenti"; cc.Config.PerfMode = "Prestazioni eccellenti"; cc.Config.PowerSource = "battery"; cc.Config.BatteryPct = 92; CableEvaluator.Evaluate(cc);
        var ce = CableSessionEntry.From(cc, "P"); 
        True(!CableReport.Html(cc, "T").Contains("prestazioni Prestazioni eccellenti") && ce.Conditions.Contains("(già al massimo)") && !ce.Conditions.Contains("prestazioni Prestazioni"), "rapporto e riga: condizione scritta una volta (" + ce.Conditions + ")");
        var cch = Cable(949.2, 940.4, 936.9, 780); cch.Config.PowerPlan = "Bilanciato"; cch.Config.PerfMode = "Prestazioni migliori"; cch.Config.PerfFrom = "Efficienza energetica migliore"; cch.Config.PowerSource = "ac"; CableEvaluator.Evaluate(cch);
        var ech = CableSessionEntry.From(cch, "P");
        True(ech.PerfFrom == "Efficienza energetica migliore" && ech.Conditions.Contains("prestazioni massime attivate (da Efficienza energetica migliore)") && CableReport.Html(cch, "T").Contains("prestazioni massime attivate (da Efficienza energetica migliore)"), "modalità cambiata: «prestazioni massime attivate (da …)» in riga e rapporto");
        var rec = CableCalibrations.From(ech, new CableSession { JobName = "J" }); True(CableCalibrations.ToEntry(rec, DateTime.Now).PerfFrom == "Efficienza energetica migliore", "archivio tarature: PerfFrom ritorna nella riga");
        True(rec.PerfFrom == "Efficienza energetica migliore", "archivio tarature: conserva da quale modalità si è partiti");

        // ---------- 5) percentuali mai oltre il 100%
        var hi = Cable(960.0, 950.0, 936.9, 780);   // 101,1% e 101,0% della taratura 949,3/941,0
        True(hi.Verdict == CableVerdict.Conforme, "oltre il 100%: esito invariato (CONFORME) " + V(hi));
        var txt = string.Join(" | ", hi.Findings.Select(f => f.Text));
        True(txt.Contains("960,0 Mbit/s") && txt.Contains("pari alla taratura (entro la tolleranza di misura)") && !txt.Contains("101%") && !txt.Contains("102%") && !System.Text.RegularExpressions.Regex.IsMatch(txt, @"\b10[1-9]%"), "log/valutazione: Mbit/s reali, «pari alla taratura (entro la tolleranza di misura)», nessun 101% (" + txt.Substring(0, Math.Min(260, txt.Length)) + ")");
        var way = Cable(1010.0, 1005.0, 936.9, 780);
        True(string.Join(" | ", way.Findings.Select(f => f.Text)).Contains("100% del massimo pratico TCP (misurato oltre il riferimento)"), "molto oltre la taratura: «100% … (misurato oltre il riferimento)» " + string.Join(" | ", way.Findings.Select(f => f.Text)));
        var eh = CableSessionEntry.From(hi, "P01"); eh.BaseDown = 949.3; eh.BaseUp = 941.0; eh.TcpDown = 960; eh.TcpUp = 950;
        True(eh.PctDown > 100 && eh.PctDownShown == 100 && eh.PctUpShown == 100, "riga di lavorazione: valore grezzo >100, mostrato 100");
        var ss = new CableSession { JobName = "P", Folder = Path.Combine(Path.GetTempPath(), "nk-a169-s") }; ss.Entries.Add(eh);
        var csvs = CableSessionStore.SummaryCsvText(ss);
        True(!System.Text.RegularExpressions.Regex.IsMatch(csvs, @";10[1-9];") && csvs.Contains(";100;100;"), "riepilogo CSV: % taratura al massimo 100");
        var cs = ClientSheet.Build(ss);
        True(cs.Table[0][4].StartsWith("100% / 100%"), "scheda cliente: % ≤ 100 (" + cs.Table[0][4] + ")");
        True(CableReport.Html(hi, "T").Contains("pari alla taratura") || CableReport.Html(hi, "T").Contains("101") == false, "rapporto HTML senza 101%");
        True(Math.Abs(SpeedGauge_Pct(960, 949.3) - 100) < 1e-9, "tachimetro: % tar. ≤ 100");

        True(CableEvaluator.PctOf(105, "della taratura", "alla taratura") == "100% della taratura (misurato oltre il riferimento)" && CableEvaluator.PctOf(102.9, "della taratura", "alla taratura").StartsWith("pari alla taratura") && CableEvaluator.PctOf(97.6, "della taratura", "alla taratura") == "98% della taratura" && CableEvaluator.PctShown(150) == 100, "PctOf: tolleranza e tetto");

        // ---------- 6) MB/s accanto ai Mbit/s
        True(SpeedMath.Both(949.2) == "949,2 Mbit/s (118,7 MB/s)" && SpeedMath.MB(500) == "62,5 MB/s" && SpeedMath.F(SpeedMath.MBps(941), "0.0") == "117,6", "formato «949,2 Mbit/s (118,7 MB/s)»");
        True(txt.Contains("(120,0 MB/s)") && txt.Contains("MB/s"), "valutazione: TCP con MB/s");
        True(hi.Findings.Any(f => f.Text.Contains("UDP") && f.Text.Contains("58,8 MB/s")), "valutazione: UDP con MB/s " + string.Join(" | ", hi.Findings.Where(f => f.Text.Contains("UDP")).Select(f => f.Text)));
        var rh = CableReport.Html(hi, "T"); var rc = CableReport.Csv(hi, "T");
        True(rh.Contains("MB/s") && (rh.Contains("<br>") || rh.Contains("<span class=\"hl\">")) && rc.Contains("MB/s") && rc.Contains("Fase;Secondo;Mbit/s;MB/s"), "rapporto HTML e CSV: MB/s");
        True(CableSessionStore.SummaryColumns.Length == 40 && CableSessionStore.SummaryColumns.Take(34).SequenceEqual(new[] { "N.", "Cavo", "Presa / punto rete", "Ubicazione", "Categoria", "Scala Mbit/s", "Modalità", "Server di test", "Link Mbit/s", "Duplex", "TCP upload Mbit/s", "TCP download Mbit/s", "UDP persi %", "Jitter ms", "Ping ms", "Errori scheda", "Esito", "Data e ora", "Durata s", "Note" }.Concat(new[] { "Tipo", "Taratura", "Taratura upload Mbit/s", "Taratura download Mbit/s", "% taratura upload", "% taratura download", "Scheda di rete", "Driver", "Anomalie taratura", "Motivo esito", "Prove eseguite", "Ping a riposo ms", "Ping sotto carico ms", "Condizioni di misura" }))
            && CableSessionStore.SummaryColumns[34] == "TCP upload MB/s" && CableSessionStore.SummaryColumns[37] == "Taratura download MB/s" && CableSessionStore.SummaryColumns[38] == "Lunghezza m" && CableSessionStore.SummaryColumns[39] == "Modifiche" && CableSessionStore.SummaryColumns.Length == 40, "CSV riepilogo: colonne esistenti invariate, 4 colonne MB/s, lunghezza e modifiche in coda");
        var back = CableSessionStore.ImportCsv(csvs, "x");
        True(back.Entries.Count == 1 && Math.Abs(back.Entries[0].TcpDown - 960) < 0.1, "CSV con colonne MB/s: si rilegge");
        True(csvs.Contains(";118,8;120,0;117,6;118,7"), "CSV: MB/s calcolati (" + csvs.Split("\r\n")[2].Split(';').Skip(33).Aggregate("", (a, b) => a + ";" + b) + ")");
        var csh = ClientSheet.Html(ss, "Neo · overnext");
        True(csh.Contains("1 MB/s = 8 Mbit/s; ") && SpeedMath.MBNote.Contains("è la velocità con cui si copiano i file") && csh.Contains("120,0 MB/s") && (csh.Contains("<br>") || csh.Contains("<span class=\"hl\">")), "scheda cliente: spiegazione MB/s e valori su seconda riga " + csh.Contains("1 MB/s = 8 Mbit/s; è la velocità con cui si copiano i file.") + csh.Contains("120,0 MB/s") + csh.Contains("<br>"));
        True(ClientSheet.Pdf(ss, "Neo · overnext", null) is { Length: > 1000 } pdfc && PdfText(pdfc).Contains("MB/s"), "scheda cliente PDF: MB/s");
        var syn = CableSessionExports.SyntheticPdf(ss, "T", null); var hsyn = CableSessionExports.SyntheticHtml(ss, "T");
        True(hsyn.Contains("960 (120,0)") && hsyn.Contains("MB/s") && PdfText(syn).Contains("MB/s"), "riepilogo sintetico: Mbit/s (MB/s)");
        True(CableSessionReport.Html(ss, "T").Contains("120,0 MB/s") && CableSessionStore.SummaryText(ss, "T").Contains("MB/s"), "riepilogo esteso e TXT: MB/s");

        // ---------- 6b) direzioni: «upload»/«download» al posto di «andata»/«ritorno» ovunque
        {
            var full = Cable(949.2, 940.4, 936.9, 780, udpLoss: 0);
            var docs = new Dictionary<string, string> {
                ["rapporto HTML"] = CableReport.Html(full, "T"), ["rapporto CSV"] = CableReport.Csv(full, "T"), ["valutazione"] = string.Join(" | ", full.Findings.Select(f => f.Text)),
                ["riepilogo CSV"] = csvs, ["riepilogo TXT"] = CableSessionStore.SummaryText(ss, "T"), ["scheda cliente"] = ClientSheet.Html(ss, "T"),
                ["riepilogo esteso"] = CableSessionReport.Html(ss, "T"), ["sintetico"] = CableSessionExports.SyntheticHtml(ss, "T"), ["completo"] = CableSessionExports.CompleteHtml(ss, "T") };
            foreach (var kv in docs) True(!System.Text.RegularExpressions.Regex.IsMatch(kv.Value, "andata|ritorno", System.Text.RegularExpressions.RegexOptions.IgnoreCase), kv.Key + ": nessun «andata/ritorno» (solo upload/download)");
            True(docs["valutazione"].Contains("TCP download (server di test → questo host): 949,2") || docs["valutazione"].Contains("TCP download (server di test → questo host)"), "valutazione: «TCP download (terminatore → questo host)»");
            True(docs["valutazione"].Contains("TCP upload (questo host → server di test)") && docs["valutazione"].Contains("UDP upload") && docs["valutazione"].Contains("TCP nei due sensi (upload)") && docs["valutazione"].Contains("TCP nei due sensi (download)"), "valutazione: TCP upload, UDP upload, due sensi (upload/download)");
            True(docs["riepilogo CSV"].Contains("TCP upload Mbit/s;TCP download Mbit/s") && docs["riepilogo CSV"].Contains("Taratura upload Mbit/s") && docs["riepilogo CSV"].Contains("% taratura download"), "CSV: intestazioni upload/download");
            // lavorazioni salvate con le vecchie intestazioni si leggono ancora
            var oldCsv = csvs.Replace("TCP upload", "TCP andata").Replace("TCP download", "TCP ritorno").Replace("Taratura upload", "Taratura andata").Replace("Taratura download", "Taratura ritorno").Replace("% taratura upload", "% taratura andata").Replace("% taratura download", "% taratura ritorno");
            var oldBack = CableSessionStore.ImportCsv(oldCsv, "x");
            True(oldBack.Entries.Count == 1 && Math.Abs(oldBack.Entries[0].TcpDown - 960) < 0.1 && Math.Abs(oldBack.Entries[0].TcpUp - 950) < 0.1 && Math.Abs(oldBack.Entries[0].BaseDown - 949.3) < 0.2, "CSV con vecchie intestazioni «andata/ritorno»: si rilegge");
        }

        var smp = Environment.GetEnvironmentVariable("SAMPLES_DIR");
        if (!string.IsNullOrEmpty(smp))
        {
            Directory.CreateDirectory(smp);
            var sm = new CableSession { JobName = "Studio Bianchi · prese piano 1", Customer = "Studio Bianchi", Site = "Via Roma 12", Technician = "Neo", Folder = Path.Combine(Path.GetTempPath(), "nk-a169-smp") };
            var e1 = CableSessionEntry.From(Cable(949.2, 940.4, 936.9, 780), "Presa 1.01"); var e2 = CableSessionEntry.From(hi, "Presa 1.02 (oltre la taratura)");
            var e3 = CableSessionEntry.From(bad, "Presa 1.03 (da ripetere)"); var e4 = CableSessionEntry.From(Cable(949.2, 612, 936.9, 540), "Presa 1.04 (lenta)");
            sm.Entries.AddRange(new[] { e1, e2, e3, e4 });
            var gdir = Path.Combine(smp, "..", "gauge"); Directory.CreateDirectory(gdir);
            foreach (var (nm, dn, up, bd, bu) in new[] { ("949-940", 949.2, 940.4, 949.3, 941.0), ("798-936", 798.0, 936.0, 949.3, 941.0), ("470-469", 470.0, 469.0, -1.0, -1.0) })
            {
                var gs = new GaugeState { FullScale = 1000, Value = dn, Secondary = up, Down = dn, Up = up, BaseDown = bd, BaseUp = bu, Ping = 0.9, Jitter = 0.03, Active = "done", Done = true, Phase = "completata", ScaleCaption = "Cat. 6 · 1G" };
                File.WriteAllBytes(Path.Combine(gdir, $"dopo-100-segmenti-ui-scuro-{nm}.png"), ClusterGauge.Render(gs, 1024, 736, 1));
                File.WriteAllBytes(Path.Combine(gdir, $"dopo-100-segmenti-report-chiaro-{nm}.png"), ClusterGauge.Render(gs, 560, 350, 2, false, true));
                File.WriteAllBytes(Path.Combine(gdir, $"dopo-100-segmenti-compatto-chiaro-{nm}.png"), ClusterGauge.Render(gs, 200, 150, 3, true, true));
            }
            File.WriteAllText(Path.Combine(smp, "scheda-cliente-16.9.html"), ClientSheet.Html(sm, "Neo · overnext")); File.WriteAllBytes(Path.Combine(smp, "scheda-cliente-16.9.pdf"), ClientSheet.Pdf(sm, "Neo · overnext", null));
            File.WriteAllText(Path.Combine(smp, "riepilogo-sintetico-16.9.html"), CableSessionExports.SyntheticHtml(sm, "Neo · overnext")); File.WriteAllBytes(Path.Combine(smp, "riepilogo-sintetico-16.9.pdf"), CableSessionExports.SyntheticPdf(sm, "Neo · overnext", null));
            File.WriteAllText(Path.Combine(smp, "riepilogo-lavorazione-16.9.html"), CableSessionReport.Html(sm, "Neo · overnext")); File.WriteAllText(Path.Combine(smp, "riepilogo-16.9.csv"), CableSessionStore.SummaryCsvText(sm)); File.WriteAllText(Path.Combine(smp, "riepilogo-16.9.txt"), CableSessionStore.SummaryText(sm, "Neo · overnext"));
            File.WriteAllText(Path.Combine(smp, "rapporto-prova-oltre-taratura-16.9.html"), CableReport.Html(hi, "Neo · overnext")); File.WriteAllBytes(Path.Combine(smp, "rapporto-prova-oltre-taratura-16.9.pdf"), CableReport.Pdf(hi, "Neo · overnext", null)); File.WriteAllText(Path.Combine(smp, "rapporto-prova-oltre-taratura-16.9.csv"), CableReport.Csv(hi, "Neo · overnext"));
            File.WriteAllText(Path.Combine(smp, "rapporto-prova-da-ripetere-16.9.html"), CableReport.Html(bad, "Neo · overnext")); File.WriteAllBytes(Path.Combine(smp, "rapporto-prova-da-ripetere-16.9.pdf"), CableReport.Pdf(bad, "Neo · overnext", null));
        }

        // ---------- 7) timbro sulla stessa riga
        var stamp = "Tecnico: Neo @ overnext";
        True(CableReport.KeepTogether(stamp) == stamp.Replace(' ', '\u00A0') && CableReport.KeepTogether(new string('x', 40) + " " + new string('y', 40)).Contains(' '), "timbro: spazi non separabili se corto, normale se molto lungo");
        var ch = ClientSheet.Html(ss, stamp);
        True(ch.Contains("<span class=\"nw\">Tecnico: Neo @ overnext</span>") && ch.Contains("white-space:nowrap"), "scheda cliente HTML: timbro con nowrap");
        var cp = PdfText(ClientSheet.Pdf(ss, stamp, null));
        True(cp.Contains("Neo") && cp.Contains("overnext"), "scheda cliente PDF: timbro presente");
    }

    static double SpeedGauge_Pct(double v, double b) => double.Parse(GaugeState.Pct(v, b).Replace("% tar.", ""), System.Globalization.CultureInfo.GetCultureInfo("it-IT"));
}

static partial class Alpha167
{
    static void RunA169Charts()
    {
        // ---------- grafici V2: altezze degli stati vuoti e separazione ping a riposo / sotto carico
        var empty = new CableTestResult { Config = new CableTestConfig { Host = "x" } };
        True(CableChartsV2.ThroughputHeight(empty, 300) == CableChartsV2.EmptyH && CableChartsV2.LatencyHeight(empty, 240) == CableChartsV2.EmptyH && CableChartsV2.HistogramHeight(empty, 220) == CableChartsV2.EmptyH, "grafici: pannelli senza dati bassi (64 px)");
        var full = Cable(949.2, 940.4, 936.9, 780);
        full.Phases.ForEach(p => { if (p.PerSecond.Count == 0) for (int i = 0; i < 5; i++) p.PerSecond.Add(p.Mbps); });
        for (int i = 0; i < 30; i++) full.PingTimeline.Add((i * 0.25, 0.8));
        True(CableChartsV2.ThroughputHeight(full, 300) == 300 && CableChartsV2.LatencyHeight(full, 240) == 240 && CableChartsV2.HistogramHeight(full, 220) == 220, "grafici: con dati altezza normale");
        int ran = full.Phases.Count(p => p.Ran);
        True(CableChartsV2.CompareHeight(full) == 34 + 36 * Math.Max(1, ran), "confronto: 34 + 36 px per riga (" + ran + " fasi)");
        // separazione: timeline = ping a riposo (poi ripetuti) + sotto carico; gli ultimi N sono sotto carico
        var sp = new CableTestResult { Config = new CableTestConfig { Host = "x" } };
        for (int i = 0; i < 10; i++) sp.PingTimeline.Add((i, 0.5));       // riposo
        for (int i = 0; i < 6; i++) sp.PingTimeline.Add((10 + i, 12));    // sotto carico
        sp.LoadPing = new PingStats(); for (int i = 0; i < 6; i++) sp.LoadPing.Rtts.Add(12);
        var (rest, load) = CableChartsV2.SplitPing(sp);
        True(rest.Count == 10 && load.Count == 6 && load.All(x => x.ms == 12) && rest.All(x => x.ms == 0.5), $"separazione ping a riposo/sotto carico ({rest.Count}/{load.Count})");
        var noLoad = new CableTestResult { Config = new CableTestConfig { Host = "x" } }; noLoad.PingTimeline.Add((0, 1));
        var (r2, l2) = CableChartsV2.SplitPing(noLoad);
        True(r2.Count == 1 && l2.Count == 0, "senza ping sotto carico: tutto a riposo");
        // rendering: PNG validi in entrambi i temi, vuoto e pieno
        foreach (var th in new[] { CableCharts.Dark, CableCharts.Light })
        {
            True(CableChartsV2.Throughput(empty, 860, CableChartsV2.ThroughputHeight(empty, 300), th).Length > 500 && CableChartsV2.Compare(full, 860, CableChartsV2.CompareHeight(full), th).Length > 500
                && CableChartsV2.Latency(full, 860, 240, th).Length > 500 && CableChartsV2.Histogram(full, 860, 220, th).Length > 500, "grafici V2: PNG generati");
        }
        var smp = Environment.GetEnvironmentVariable("SAMPLES_DIR");
        if (!string.IsNullOrEmpty(smp))
        {
            var gd = Path.Combine(smp, "..", "charts"); Directory.CreateDirectory(gd);
            File.WriteAllBytes(Path.Combine(gd, "dopo-throughput-scuro.png"), CableChartsV2.Throughput(full, 860, 300, CableCharts.Dark, 2));
            File.WriteAllBytes(Path.Combine(gd, "dopo-latenza-scuro.png"), CableChartsV2.Latency(full, 860, 240, CableCharts.Dark, 2));
            File.WriteAllBytes(Path.Combine(gd, "dopo-istogramma-scuro.png"), CableChartsV2.Histogram(full, 860, 220, CableCharts.Dark, 2));
            File.WriteAllBytes(Path.Combine(gd, "dopo-confronto-chiaro.png"), CableChartsV2.Compare(full, 860, CableChartsV2.CompareHeight(full), CableCharts.Light, 2));
            File.WriteAllBytes(Path.Combine(gd, "dopo-throughput-vuoto-chiaro.png"), CableChartsV2.Throughput(empty, 860, CableChartsV2.EmptyH, CableCharts.Light, 2));
        }
    }
}

static partial class Alpha167
{
    static void RunA169Justify()
    {
        // ---------- giustificazione dei testi a capo (PDF e HTML), senza sillabazione
        var h = ClientSheet.Html(new CableSession { JobName = "J", Folder = Path.Combine(Path.GetTempPath(), "nk-j") }, "Neo · overnext");
        True(h.Contains("nk-giustificato") && h.Contains("text-align:justify") && h.Contains("hyphens:none") && h.Contains("text-align-last:left") && h.Contains("overflow-wrap:normal"), "HTML scheda cliente: CSS di giustificazione senza sillabazione");
        var doc = CableReport.NewDoc("t"); var sec = CableReport.NewSection(doc, false);
        var body = sec.AddParagraph("Testo di prova abbastanza lungo da andare a capo più volte nella pagina, con molte parole normali.");
        var title = sec.AddParagraph("Titolo grande"); title.Format.Font.Size = 17;
        var tb = sec.AddTable(); tb.AddColumn("5cm"); tb.AddColumn("5cm");
        var hr = tb.AddRow(); hr.HeadingFormat = true; hr.Cells[0].AddParagraph("Intestazione lunga di tabella che va a capo");
        var dr = tb.AddRow(); dr.Cells[0].AddParagraph("949,2"); dr.Cells[1].AddParagraph("Descrizione lunga della prova che occupa più righe nella cella della tabella dei valori misurati e spiega il risultato.");
        ReportJustify.Pdf(doc);
        True(body.Format.Alignment == MigraDoc.DocumentObjectModel.ParagraphAlignment.Justify && title.Format.Alignment == MigraDoc.DocumentObjectModel.ParagraphAlignment.Justify, "PDF: paragrafo di testo e titolo giustificati (regola: tutti i testi a capo)");
        True(hr.Cells[0].Elements[0] is MigraDoc.DocumentObjectModel.Paragraph hp && hp.Format.Alignment == MigraDoc.DocumentObjectModel.ParagraphAlignment.Justify, "PDF: intestazione di tabella giustificata (regola: tutti i testi a capo)");
        True(dr.Cells[0].Elements[0] is MigraDoc.DocumentObjectModel.Paragraph np && np.Format.Alignment == MigraDoc.DocumentObjectModel.ParagraphAlignment.Justify && dr.Cells[1].Elements[0] is MigraDoc.DocumentObjectModel.Paragraph dp && dp.Format.Alignment == MigraDoc.DocumentObjectModel.ParagraphAlignment.Justify, "PDF: cella numerica e cella descrittiva giustificate (una riga sola appare a sinistra)");
    }
}

static partial class Alpha167
{
    static void RunA169PubNet()
    {
        var j = "{\"hostname\":\"speed.cloudflare.com\",\"clientIp\":\"2a09:bac1:3940:10::50d:c2\",\"asn\":13335,\"asOrganization\":\"Cloudflare London, LLC\",\"country\":\"IT\",\"city\":\"Rome\",\"region\":\"Lazio\",\"colo\":{\"iata\":\"FCO\",\"city\":\"Rome\"}}";
        var i = PublicNetInfo.ParseMeta(j);
        True(i.Ip6 == "2a09:bac1:3940:10::50d:c2" && i.Ip4 == "" && i.Isp == "Cloudflare London, LLC (AS13335)" && i.Location == "Rome, Lazio, IT" && i.Colo == "FCO (Rome)", "IP pubblico: lettura del JSON di Cloudflare (" + i.Isp + " | " + i.Location + " | " + i.Colo + ")");
        var st = PublicNetInfo.ParseMeta("{\"clientIp\":\"1.2.3.4\",\"asn\":\"14593\",\"asOrganization\":\"SpaceX Services, Inc.\"}");
        True(st.Ip4 == "1.2.3.4" && st.Isp.StartsWith("Starlink") && st.Isp.Contains("AS14593") && st.Lines().Length == 5 && st.Lines()[1].EndsWith("non disponibile"), "IP pubblico: ASN 14593 = Starlink; IPv6 mancante = «non disponibile»");
        var bad = PublicNetInfo.ParseMeta("non json");
        True(bad.Lines()[0].EndsWith("non disponibile") && bad.Lines()[2].EndsWith("non disponibile"), "IP pubblico: risposta non valida senza errori");
    }
}
