// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Linq;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

/// <summary>16.11: indici di qualità (rete locale, gestore, Internet) e verdetto.</summary>
static class Indices1611
{
    static int ok, fail;
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL indici {what}: atteso [{exp}] ottenuto [{act}]"); } }
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL indici " + what); } }
    public static (int, int) Run()
    {
        ok = fail = 0;
        if (Environment.GetEnvironmentVariable("DUMP_IDX") == "1")
            foreach (var k in new[] { "ok", "wifi", "lan", "isp", "bufferbloat", "servizio", "tutte" })
            { var q = NetQuality.Indices(NetQuality.Sample(k)); Console.WriteLine($"{k}: loc {q.Local.ValueText} ges {q.Isp.ValueText} int {q.Internet.ValueText} -> {q.Verdict.Text} | semaforo {q.Traffic.Color} ({q.Traffic.Full}) | {q.Verdict.CoincidenceText}"); }
        var qq = NetQuality.Indices(NetQuality.Sample("ok"));
        Eq("nessun problema", qq.Verdict.Text, "ok: nessun problema");
        True(qq.Local.Score >= 85 && qq.Isp.Score >= 85 && qq.Internet.Score >= 85, "ok: indici alti");
        Eq("problema nella rete locale", NetQuality.Indices(NetQuality.Sample("lan")).Verdict.Text, "lan: rete locale");
        Eq("problema sulla linea del gestore", NetQuality.Indices(NetQuality.Sample("isp")).Verdict.Text, "isp: gestore");
        var bl = NetQuality.Indices(NetQuality.Sample("bufferbloat"));
        Eq("problema sulla linea del gestore", bl.Verdict.Text, "bufferbloat: gestore"); True(bl.Isp.Score <= 69, "bufferbloat limita l'indice del gestore");
        var wf = NetQuality.Indices(NetQuality.Sample("wifi"));
        Eq("problema nella rete locale", wf.Verdict.Text, "wifi: rete locale");
        // i problemi della rete locale NON sono contati come problemi del gestore
        var lanQ = NetQuality.Indices(NetQuality.Sample("lan"));
        True(lanQ.Isp.ExcludedSeconds > 0 && lanQ.Isp.Score > lanQ.Local.Score, "lan: secondi coincidenti tolti dal gestore");
        True(lanQ.Verdict.CoincidentPct > 50, "lan: coincidenza alta");
        True(NetQuality.Indices(NetQuality.Sample("isp")).Verdict.CoincidentPct < 50, "isp: coincidenza bassa");
        // gateway che non risponde al ping, gestore e Internet sì: tratta locale non valutabile, nessun indice falso
        var inc = NetQuality.Sample("ok"); foreach (var s in inc.Legs[0].Samples) s.Ms = -1;
        True(NetQuality.GatewayIncoherent(inc), "gateway incoerente riconosciuto");
        var iq = NetQuality.Indices(inc);
        True(!iq.Local.Evaluable && iq.Local.Score < 0 && iq.Local.ValueText == "—" && iq.Local.Notes[0].Contains("non valutabile"), "gateway incoerente: nessun indice locale");
        Eq("nessun problema", iq.Verdict.Text, "gateway incoerente: verdetto sul resto");
        True(iq.Verdict.Explain.Contains("non valutabile"), "gateway incoerente: lo dice");
        // Internet attribuito solo con rete locale e gestore puliti
        var inet = NetQuality.Sample("ok"); var rnd = new Random(3);
        foreach (var l in inet.Legs.Where(l => l.Kind == QualityLegKind.Internet)) foreach (var s in l.Samples) { if (rnd.NextDouble() < 0.15) s.Ms = -1; else if (rnd.NextDouble() < 0.2) s.Ms += 150; }
        var nq = NetQuality.Indices(inet);
        Eq("problema oltre il gestore", nq.Verdict.Text, "Internet: oltre il gestore"); True(nq.Local.Score >= 85 && nq.Isp.Score >= 85 && nq.Internet.Score < 70, "Internet: solo Internet basso");
        var both = NetQuality.Sample("lan"); foreach (var l in both.Legs.Where(l => l.Kind == QualityLegKind.Isp)) for (int i = 0; i < l.Samples.Count; i++) if (l.Samples[i].T % 20 > 14 && l.Samples[i].T % 20 < 17) l.Samples[i].Ms = l.Samples[i].Ms < 0 ? -1 : l.Samples[i].Ms + 200;
        Eq("entrambi", NetQuality.Indices(both).Verdict.Text, "entrambi");
        // semaforo: verde / arancio / rosso, coerente con OTTIMA/BUONA/SCARSA/CRITICA
        var tg = NetQuality.Indices(NetQuality.Sample("ok")).Traffic;
        Eq("verde", tg.Color, "semaforo verde con dati puliti"); Eq("TEST OK", tg.Text, "testo verde"); True(tg.Mean >= 85 && tg.Full.Contains("valore medio"), "valore medio nel semaforo verde");
        Eq("rosso", NetQuality.Indices(NetQuality.Sample("lan")).Traffic.Color, "semaforo rosso: rete locale critica");
        Eq("TEST KO con problemi reali", NetQuality.Indices(NetQuality.Sample("lan")).Traffic.Text, "testo rosso");
        var ta = NetQuality.Indices(NetQuality.Sample("bufferbloat")).Traffic;
        Eq("arancio", ta.Color, "semaforo arancio: bufferbloat, problema non grave"); Eq("TEST OK con qualche riserva", ta.Text, "testo arancio");
        Eq("arancio", iq.Traffic.Color, "gateway incoerente: arancio, tratta locale non valutabile");
        True(NetQuality.Indices(NetQuality.Sample("ok")).Traffic.Hex == "#B0FF00" && ta.Hex == "#F59E0B" && NetQuality.Indices(NetQuality.Sample("lan")).Traffic.Hex == "#EF4444", "colori del semaforo");
        True(NetQuality.Indices(new QualityRun()).Traffic.Color == "arancio", "senza campioni: arancio, mai verde");
        // senza dati: nessun indice inventato
        var vuoto = NetQuality.Indices(new QualityRun());
        True(!vuoto.Local.Evaluable && !vuoto.Isp.Evaluable && !vuoto.Internet.Evaluable && vuoto.Verdict.Code == "nd", "senza campioni: non valutabile");
        // report e storico
        var rep = QualityCharts.Report(NetQuality.Sample("lan"), "x"); var html = rep.Html();
        var html0 = 0; True(rep.Tiles.Any(t => t.cap == "INDICE RETE LOCALE") && rep.Tiles.Any(t => t.cap == "INDICE GESTORE") && rep.Tiles.Any(t => t.cap == "INDICE INTERNET"), "report: tre tessere indice");
        True(rep.Rows.Any(x => x.key == "Semaforo" && x.value.Contains("TEST KO con problemi reali")) && rep.Tiles.Any(t => t.cap == "SEMAFORO") && html.Contains("TEST KO con problemi reali"), "report: semaforo in HTML");
        True(rep.Rows.Any(x => x.key == "Verdetto" && x.value.Contains("PROBLEMA NELLA RETE LOCALE") && x.value.Contains("coincidono")), "report: verdetto e coincidenza");
        True(html.Contains("INDICE GESTORE") && html.Contains("Verdetto"), "HTML con indici");
        True(rep.Pdf(null).Length > 1000, "PDF con indici");
        var h = NetQuality.ToHistory(NetQuality.Sample("lan"));
        True(h.IdxLocal >= 0 && h.Verdict == "problema nella rete locale", "storico con indici");
        var back = NetQuality.ParseHistory(NetQuality.HistoryJson(new System.Collections.Generic.List<QualityHistoryEntry> { h }));
        True(back.Count == 1 && back[0].Verdict == h.Verdict && Math.Abs(back[0].IdxIsp - h.IdxIsp) < 1e-9, "storico: salvataggio e lettura");
        var old = NetQuality.ParseHistory("[{\"Label\":\"vecchio\"}]");
        True(old.Count == 1 && old[0].IdxLocal == -1 && old[0].Verdict == "", "storico vecchio senza indici");
        return (ok, fail);
    }
}
