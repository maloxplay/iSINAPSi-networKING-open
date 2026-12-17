// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ISinapsiNetworking.Net
{
    /// <summary>Indice 0-100 di una tratta («Qualità rete», 16.11). Score &lt; 0 = non valutabile.</summary>
    public sealed class QualityIndex
    {
        public string Key = "", Title = "", Status = "", Judgment = "";
        public double Score = -1; public bool Evaluable, Problem;
        /// <summary>Fattori che hanno inciso sul valore, in italiano.</summary>
        public List<string> Notes = new List<string>();
        /// <summary>Secondi della tratta tolti dal conteggio perché coincidono con problemi a monte.</summary>
        public int ExcludedSeconds;
        public string ValueText => Evaluable ? Score.ToString("0", CultureInfo.GetCultureInfo("it-IT")) : "—";
    }

    public sealed class QualityVerdict
    {
        public string Code = "", Text = "", Explain = "";
        /// <summary>Quota (0-100) dei secondi con problemi sul gestore che coincidono (±1 s) con secondi con problemi sulla rete locale; -1 se non calcolabile.</summary>
        public double CoincidentPct = -1; public int IspBadSeconds, CoincidentSeconds, LanBadSeconds;
        public string CoincidenceText => CoincidentPct < 0
            ? (IspBadSeconds == 0 ? "Secondi con problemi sul gestore: 0, nessuna coincidenza da calcolare." : "Coincidenza fra i problemi: non calcolabile (tratta locale non valutabile).")
            : $"Secondi in cui i problemi coincidono: {CoincidentPct.ToString("0", CultureInfo.GetCultureInfo("it-IT"))}% ({CoincidentSeconds} su {IspBadSeconds} secondi con problemi sul gestore coincidono con la rete locale).";
    }

    /// <summary>Semaforo di fine test: verde «TEST OK», arancio «TEST OK con qualche riserva», rosso «TEST KO con problemi reali», con il valore medio degli indici valutabili.</summary>
    public sealed class QualityTraffic
    {
        public string Color = "", Text = "", Reason = "", Hex = "", Short = ""; public double Mean = -1; public string MeanJudgment = "";
        public string MeanText => Mean < 0 ? "—" : Mean.ToString("0", CultureInfo.GetCultureInfo("it-IT"));
        public string Full => Text + " · valore medio " + MeanText + "/100" + "";
    }

    public sealed class QualityIndices
    {
        public QualityIndex Local = new QualityIndex(), Isp = new QualityIndex(), Internet = new QualityIndex(); public QualityVerdict Verdict = new QualityVerdict();
        public QualityTraffic Traffic = new QualityTraffic();
    }

    /// <summary>
    /// Indici di qualità per tratta e verdetto (16.11): derivano SOLO dai campioni del test (nessuna misura aggiunta).
    /// Problema = indice sotto 70. Indice = punteggio della tratta («Qualità rete»: R meno penalità) meno penalità per picchi (max 15),
    /// limitato a 69 se perdite &gt; 1% o interruzioni ≥ 1 s (come la diagnosi).
    /// </summary>
    public static class QualityIndexCalc
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public const double ProblemBelow = 70;

        private static bool Near(HashSet<int> s, double t) { int k = (int)Math.Floor(t); return s.Contains(k) || s.Contains(k - 1) || s.Contains(k + 1); }

        /// <summary>Penalità picchi: quota dei secondi (inclusi) con latenza ≥ soglia di picco; 1 punto ogni 1% (max 15).</summary>
        private static double SpikePen(QualityRun r, QualityLeg leg, Func<double, bool> inc, List<string> notes)
        {
            double b = NetQuality.Baseline(r, leg), thr = NetQuality.SpikeThreshold(leg, b);
            var all = new HashSet<int>(); var sp = new HashSet<int>();
            foreach (var x in leg.Samples) { if (!inc(x.T)) continue; int s = (int)Math.Floor(x.T); all.Add(s); if (!x.Lost && x.Ms >= thr) sp.Add(s); }
            if (all.Count == 0 || sp.Count == 0) return 0;
            double pen = Math.Min(15, 100.0 * sp.Count / all.Count);
            notes.Add($"picchi oltre {NetQuality.F(thr, "0")} ms in {sp.Count} secondi su {all.Count} (−{pen.ToString("0.#", It)})");
            return pen;
        }

        private static void Finish(QualityIndex ix, LegStats st, double pen, bool capBloat, List<string> notes)
        {
            double v = st.Score - pen; bool cap = st.LossPct > 1 || st.Outages > 0 || capBloat;
            if (st.LossPct > 1) notes.Add($"perdite {NetQuality.F(st.LossPct, "0.0")}% (oltre 1%: indice limitato a 69)");
            if (st.Outages > 0) notes.Add($"{st.Outages} interruzioni ≥ 1 s (indice limitato a 69)");
            if (cap) v = Math.Min(v, 69);
            ix.Score = Math.Round(Math.Clamp(v, 0, 100), 0); ix.Evaluable = true; ix.Problem = ix.Score < ProblemBelow;
            ix.Judgment = NetQuality.Judgment(ix.Score); ix.Status = ix.Problem ? "problema" : "ok";
            ix.Notes.Insert(0, $"perdite {NetQuality.F(st.LossPct, "0.0")}%, jitter {NetQuality.F(st.Jitter, "0.0")} ms, p95 {NetQuality.F(st.P95, "0")} ms, interruzioni {st.Outages}, punteggio di tratta {st.Score:0}");
            ix.Notes.AddRange(notes);
        }

        private static QualityIndex NotEvaluable(string key, string title, string why)
        { var i = new QualityIndex { Key = key, Title = title, Status = "non valutabile", Judgment = "—" }; i.Notes.Add(why); return i; }

        public static QualityIndices Compute(QualityRun r)
        {
            var res = new QualityIndices();
            bool wifi = r.WifiUsed;
            var lanL = r.Leg(QualityLegKind.Lan); var ispL = r.Leg(QualityLegKind.Isp);
            var bb = NetQuality.Bufferbloat(r); bool bloat = bb.grade is "C" or "D" or "F";
            var empty = new HashSet<int>();

            // ------------------------------------------------ rete locale
            var badLan = empty; bool lanBloat = false;
            string lanTitle = "Indice rete locale";
            if (lanL == null || lanL.Samples.Count < 10) res.Local = NotEvaluable("lan", lanTitle, "campioni insufficienti sulla tratta PC → gateway/access point");
            else if (NetQuality.GatewayIncoherent(r)) res.Local = NotEvaluable("lan", lanTitle, "non valutabile: il gateway " + r.Gateway + " non risponde al ping ma gestore e Internet rispondono (gateway che filtra il ping o scheda non coerente con la rotta); nessun indice, per non darne uno falso");
            else
            {
                var ix = new QualityIndex { Key = "lan", Title = lanTitle }; var notes = new List<string>();
                var st = NetQuality.Idle(r, lanL);
                double pen = SpikePen(r, lanL, t => !NetQuality.Loaded(r, t), notes);
                if (wifi && r.Wifi.Count > 0)
                {
                    double weak = 100.0 * r.Wifi.Count(w => w.Rssi <= -72) / r.Wifi.Count;
                    int roam = 0; for (int i = 1; i < r.Wifi.Count; i++) if (r.Wifi[i].Bssid.Length > 0 && r.Wifi[i - 1].Bssid.Length > 0 && !string.Equals(r.Wifi[i].Bssid, r.Wifi[i - 1].Bssid, StringComparison.OrdinalIgnoreCase)) roam++;
                    double pw = Math.Min(15, 0.3 * weak), pr = Math.Min(10, 3.0 * roam);
                    if (pw > 0) { pen += pw; notes.Add($"segnale debole (≤ −72 dBm) nel {weak.ToString("0", It)}% delle letture Wi-Fi (−{pw.ToString("0.#", It)})"); }
                    if (pr > 0) { pen += pr; notes.Add($"{roam} roaming (cambi di access point) (−{pr.ToString("0.#", It)})"); }
                    if (pw == 0 && pr == 0) notes.Add("Wi-Fi: segnale sempre sopra −72 dBm, nessun roaming");
                }
                if (bloat)
                {
                    double A(Func<double, bool> f) { var v = lanL.Samples.Where(x => !x.Lost && f(x.T)).Select(x => x.Ms).ToList(); return v.Count == 0 ? -1 : v.Average(); }
                    double idle = A(t => !NetQuality.Loaded(r, t)), load = A(t => NetQuality.Loaded(r, t));
                    lanBloat = idle >= 0 && load >= 0 && load - idle >= 30;
                    if (lanBloat) notes.Add($"sotto carico la latenza verso il gateway sale di {NetQuality.F(load - idle, "0")} ms: bufferbloat nella rete locale (indice limitato a 69)");
                }
                Finish(ix, st, pen, lanBloat, notes); res.Local = ix; badLan = NetQuality.BadSeconds(r, lanL);
            }

            // ------------------------------------------------ gestore
            var badIsp = ispL == null ? empty : NetQuality.BadSeconds(r, ispL);
            string ispTitle = "Indice gestore";
            if (ispL == null || ispL.Samples.Count < 10) res.Isp = NotEvaluable("isp", ispTitle, "campioni insufficienti sulla tratta gateway → primo apparato del gestore");
            else
            {
                Func<double, bool> inc = t => !NetQuality.Loaded(r, t) && !Near(badLan, t);
                int kept = ispL.Samples.Count(x => inc(x.T));
                if (kept < 10) res.Isp = NotEvaluable("isp", ispTitle, "quasi tutti i campioni coincidono con problemi della rete locale: sulla linea del gestore non resta nulla da valutare");
                else
                {
                    var ix = new QualityIndex { Key = "isp", Title = ispTitle }; var notes = new List<string>();
                    int idleSec = ispL.Samples.Where(x => !NetQuality.Loaded(r, x.T)).Select(x => (int)Math.Floor(x.T)).Distinct().Count();
                    int keptSec = ispL.Samples.Where(x => inc(x.T)).Select(x => (int)Math.Floor(x.T)).Distinct().Count();
                    ix.ExcludedSeconds = Math.Max(0, idleSec - keptSec);
                    var st = NetQuality.Stats(ispL, wifi, inc);
                    double pen = SpikePen(r, ispL, inc, notes);
                    if (ix.ExcludedSeconds > 0) notes.Add($"{ix.ExcludedSeconds} secondi tolti dal conteggio perché coincidono con problemi della rete locale (arrivano da monte)");
                    bool capB = false;
                    if (bloat && !lanBloat)
                    {
                        double bp = bb.grade == "F" ? 20 : bb.grade == "D" ? 12 : 5; pen += bp; capB = true;
                        notes.Add($"bufferbloat voto {bb.grade}: a vuoto {NetQuality.F(bb.idle, "0")} ms, download {NetQuality.F(bb.down, "0")} ms, upload {NetQuality.F(bb.up, "0")} ms (−{bp:0}, indice limitato a 69)");
                    }
                    else if (bb.grade.Length > 0 && !bloat) notes.Add($"bufferbloat voto {bb.grade}: nessuna penalità");
                    Finish(ix, st, pen, capB, notes); res.Isp = ix;
                }
            }

            // ------------------------------------------------ Internet
            string inTitle = "Indice Internet";
            var upstream = new HashSet<int>(badLan); upstream.UnionWith(badIsp);
            Func<double, bool> incI = t => !NetQuality.Loaded(r, t) && !Near(upstream, t);
            var inetLegs = r.Legs.Where(l => l.Kind == QualityLegKind.Internet && l.Samples.Count(x => incI(x.T)) >= 10).ToList();
            if (inetLegs.Count == 0) res.Internet = NotEvaluable("internet", inTitle, "campioni insufficienti verso Internet (DNS pubblici) nei secondi in cui rete locale e gestore sono puliti");
            else
            {
                var ix = new QualityIndex { Key = "internet", Title = inTitle }; var notes = new List<string>();
                LegStats? worst = null; double worstPen = 0, worstV = 101; var wn = new List<string>(); string wt = "";
                foreach (var l in inetLegs)
                {
                    var ln = new List<string>(); var st = NetQuality.Stats(l, wifi, incI); double pen = SpikePen(r, l, incI, ln);
                    double v = st.Score - pen; if (st.LossPct > 1 || st.Outages > 0) v = Math.Min(v, 69);
                    if (v < worstV) { worstV = v; worst = st; worstPen = pen; wn = ln; wt = l.Title; }
                }
                notes.Add("tratta peggiore: " + wt); notes.AddRange(wn);
                double extra = 0;
                var svcLoss = 0.0; string svcName = "";
                foreach (var l in r.Legs.Where(l => l.Kind == QualityLegKind.Service))
                {
                    var s = NetQuality.Stats(l, wifi, incI); if (s.Sent < 3) continue;
                    double p = s.LossPct > 20 ? 20 : (s.LossPct > 5 || s.P95 > 250) ? 10 : 0; if (p > svcLoss) { svcLoss = p; svcName = $"{l.Title}: non riuscite {NetQuality.F(s.LossPct, "0")}%, p95 {NetQuality.F(s.P95, "0")} ms"; }
                }
                if (svcLoss > 0) { extra += svcLoss; notes.Add("servizi: " + svcName + $" (−{svcLoss:0})"); }
                bool dnsBad = false;
                foreach (var g in r.Dns.Where(d => incI(d.T)).GroupBy(d => d.Resolver))
                {
                    var okv = g.Where(d => d.Ms >= 0).Select(d => d.Ms).ToList(); int fail = g.Count(d => d.Ms < 0);
                    if (okv.Count > 0 && (okv.Average() > 150 || fail > g.Count() / 10)) { dnsBad = true; notes.Add($"risoluzione DNS lenta o irregolare con {g.Key}"); }
                }
                if (dnsBad) extra += 10; if (dnsBad) notes[^1] += " (−10)";
                ix.ExcludedSeconds = Math.Max(0, inetLegs[0].Samples.Where(x => !NetQuality.Loaded(r, x.T)).Select(x => (int)Math.Floor(x.T)).Distinct().Count() - inetLegs[0].Samples.Where(x => incI(x.T)).Select(x => (int)Math.Floor(x.T)).Distinct().Count());
                if (ix.ExcludedSeconds > 0) notes.Add($"{ix.ExcludedSeconds} secondi tolti dal conteggio perché rete locale o gestore avevano problemi (non attribuibili a Internet)");
                if (svcLoss > 0 || dnsBad) notes.Add("servizio o DNS con problemi: indice limitato a 69, come nella diagnosi");
                Finish(ix, worst!, worstPen + extra, svcLoss > 0 || dnsBad, notes);
                res.Internet = ix;
            }

            // ------------------------------------------------ verdetto
            var v2 = res.Verdict; var L = res.Local; var I = res.Isp; var N = res.Internet;
            v2.LanBadSeconds = badLan.Count; v2.IspBadSeconds = badIsp.Count;
            if (L.Evaluable && badIsp.Count > 0)
            { v2.CoincidentSeconds = badIsp.Count(t => Near(badLan, t)); v2.CoincidentPct = 100.0 * v2.CoincidentSeconds / badIsp.Count; }
            if (!L.Evaluable && !I.Evaluable && !N.Evaluable) { v2.Code = "nd"; v2.Text = "non valutabile"; v2.Explain = "Campioni insufficienti per calcolare gli indici: ripetere il test più a lungo."; }
            else if (L.Problem && I.Problem) { v2.Code = "entrambi"; v2.Text = "entrambi"; v2.Explain = $"Rete locale ({L.ValueText}/100) e linea del gestore ({I.ValueText}/100) hanno problemi propri: per il gestore sono già stati tolti i {I.ExcludedSeconds} secondi coincidenti con la rete locale."; }
            else if (L.Problem) { v2.Code = "locale"; v2.Text = "problema nella rete locale"; v2.Explain = $"L'indice della rete locale è {L.ValueText}/100 (sotto 70). Il gestore, una volta tolti i secondi coincidenti, è " + (I.Evaluable ? I.ValueText + "/100" : "non valutabile") + "; Internet non viene attribuito finché la rete locale ha problemi."; }
            else if (I.Problem) { v2.Code = "gestore"; v2.Text = "problema sulla linea del gestore"; v2.Explain = $"La rete locale è " + (L.Evaluable ? "pulita (" + L.ValueText + "/100)" : "non valutabile") + $" mentre l'indice del gestore è {I.ValueText}/100 (sotto 70)" + (I.ExcludedSeconds > 0 ? $", dopo aver tolto {I.ExcludedSeconds} secondi coincidenti con la rete locale" : "") + "."; }
            else if (N.Problem) { v2.Code = "internet"; v2.Text = "problema oltre il gestore"; v2.Explain = $"Rete locale e gestore sono puliti ({(L.Evaluable ? L.ValueText : "—")}/100 e {(I.Evaluable ? I.ValueText : "—")}/100): l'indice Internet è {N.ValueText}/100 (sotto 70), quindi la causa sta oltre il gestore o nel servizio."; }
            else { v2.Code = "nessuno"; v2.Text = "nessun problema"; v2.Explain = "Tutti gli indici valutabili sono 70 o più."; }
            if (!L.Evaluable && v2.Code != "nd") v2.Explain += " Tratta locale non valutabile: il verdetto si basa solo su gestore e Internet.";
            if (N.Evaluable && !(L.Problem || I.Problem)) N.Notes.Add("attribuito a Internet perché rete locale e gestore sono puliti");
            else if (N.Evaluable) N.Notes.Add("calcolato solo sui secondi in cui rete locale e gestore erano puliti; il verdetto non lo attribuisce a Internet");
            res.Traffic = Traffic(res);
            return res;
        }

        /// <summary>
        /// Semaforo (coerente con OTTIMA ≥ 85, BUONA ≥ 70, SCARSA ≥ 50, CRITICA sotto). Valore medio = media degli indici valutabili.
        /// ROSSO se il verdetto indica un problema e l'indice peggiore è sotto 60 (SCARSA bassa o CRITICA), oppure «entrambi»;
        /// VERDE se «nessun problema», tutti gli indici sono ≥ 85 (OTTIMA) e la rete locale è valutabile;
        /// ARANCIO in tutti gli altri casi (problema lieve 50-69, indici solo BUONI 70-84, rete locale non valutabile, test non valutabile).
        /// </summary>
        public static QualityTraffic Traffic(QualityIndices q)
        {
            var t = new QualityTraffic(); var ev = new[] { q.Local, q.Isp, q.Internet }.Where(x => x.Evaluable).ToList();
            if (ev.Count > 0) { t.Mean = Math.Round(ev.Average(x => x.Score), 0); t.MeanJudgment = NetQuality.Judgment(t.Mean); }
            double worst = ev.Count > 0 ? ev.Min(x => x.Score) : -1; string code = q.Verdict.Code;
            if (ev.Count == 0 || code == "nd") { t.Color = "arancio"; t.Reason = "campioni insufficienti per valutare la rete: ripetere il test più a lungo"; }
            else if (code == "entrambi" || (code is "locale" or "gestore" or "internet" && worst < 60)) { t.Color = "rosso"; t.Reason = "verdetto «" + q.Verdict.Text + "» con indice peggiore " + worst.ToString("0", It) + "/100 (" + NetQuality.Judgment(worst) + ")"; }
            else if (code is "locale" or "gestore" or "internet") { t.Color = "arancio"; t.Reason = "verdetto «" + q.Verdict.Text + "» con indice peggiore " + worst.ToString("0", It) + "/100 (" + NetQuality.Judgment(worst) + "): problema non grave (sotto 70 ma da 60 in su)"; }
            else if (!q.Local.Evaluable) { t.Color = "arancio"; t.Reason = "nessun problema trovato, ma la rete locale non è valutabile (gateway senza risposta al ping)"; }
            else if (worst < 85) { t.Color = "arancio"; t.Reason = "nessun problema, ma un indice è solo " + NetQuality.Judgment(worst) + " (" + worst.ToString("0", It) + "/100)"; }
            else { t.Color = "verde"; t.Reason = "nessun problema e tutti gli indici sono OTTIMA (85 o più)"; }
            t.Text = t.Color == "verde" ? "TEST OK" : t.Color == "arancio" ? "TEST OK con qualche riserva" : "TEST KO con problemi reali";
            t.Short = t.Color == "verde" ? "TEST OK" : t.Color == "arancio" ? "CON RISERVA" : "TEST KO";
            t.Hex = t.Color == "verde" ? "#B0FF00" : t.Color == "arancio" ? "#F59E0B" : "#EF4444";
            return t;
        }
    }
}
