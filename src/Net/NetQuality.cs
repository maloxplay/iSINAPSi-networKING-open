// SPDX-License-Identifier: GPL-3.0-only
using System;
using ISinapsiNetworking.Core;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace ISinapsiNetworking.Net
{
    /// <summary>Tratta misurata nel test «Qualità rete».</summary>
    public enum QualityLegKind { Lan = 0, Isp = 1, Internet = 2, Service = 3 }

    public sealed class QSample { public double T; public double Ms; public QSample() { } public QSample(double t, double ms) { T = t; Ms = ms; } public bool Lost => Ms < 0; }

    public sealed class QualityLeg
    {
        public string Key = "", Title = "", Target = "", Method = "ICMP", Note = "";
        public QualityLegKind Kind;
        /// <summary>Campioni (s dall'inizio, ms; -1 = perso).</summary>
        public List<QSample> Samples = new List<QSample>();
    }

    public sealed class QualityWifi { public double T; public int Rssi; public int RateMbps; public string Bssid = ""; public int Channel; public string Ssid = ""; }
    public sealed class QualityPhase { public string Key = ""; public double From, To; }
    public sealed class QualityDns { public double T; public string Resolver = "", Name = ""; public double Ms; }
    public sealed class QualityCall
    {
        public string Profile = ""; public int Pps, Bytes; public double Mbps, JitterMs = -1, LossPct = -1, RttMs = -1; public string Error = "";
        public double R => Error.Length > 0 || JitterMs < 0 ? -1 : NetQuality.RFactor(RttMs > 0 ? RttMs / 2 : 20, JitterMs, LossPct);
        public double Mos => R < 0 ? -1 : NetQuality.Mos(R);
    }

    public sealed class QualityRun
    {
        public DateTime Started = DateTime.Now;
        public double DurationS, PlannedS; public bool Continuous, Interrupted;
        public string AdapterKind = "";
        public bool ManualAdapter;
        /// <summary>alpha14: verifiche del gateway (sottorete, rotta predefinita, ARP) e motivi di sospetto sulla scheda scelta.</summary>
        public List<string> GatewayChecks = new List<string>(), Suspects = new List<string>();
        public string Adapter = "", Gateway = "", IspHop = "", IspNote = "", Terminator = "", Stamp = "", Label = "";
        public bool WifiUsed;
        public List<QualityLeg> Legs = new List<QualityLeg>();
        public List<QualityWifi> Wifi = new List<QualityWifi>();
        public List<QualityPhase> Phases = new List<QualityPhase>();
        public List<QualityDns> Dns = new List<QualityDns>();
        public List<QualityCall> Calls = new List<QualityCall>();
        public List<string> Log = new List<string>();
        public QualityLeg? Leg(QualityLegKind k) => Legs.FirstOrDefault(l => l.Kind == k);
    }

    public sealed class LegStats
    {
        public int Sent, Lost, MaxBurst, Outages; public double LossPct, Min, Avg, P50, P95, Max, Jitter, OutageS;
        public double R, Mos, Score; public string Judgment = "";
    }

    /// <summary>Anomalia sulla linea temporale (per il grafico e la diagnosi).</summary>
    public sealed class QualityEvent { public string Kind = ""; public string Leg = ""; public double T, T2, Ms; public string Text = ""; public int Count = 1, Packets; public string Extra = ""; }

    public sealed class QualityFinding { public string Area = ""; public int Severity; public string Text = ""; public List<string> Evidence = new List<string>(); }

    public sealed class QualityHistoryEntry
    {
        public DateTime Started; public double DurationS; public string Label = "", Adapter = "", Overall = "", Bufferbloat = ""; public double OverallScore;
        /// <summary>16.11: indici per tratta (-1 = non valutabile o test precedente alla 16.11) e verdetto.</summary>
        public double IdxLocal = -1, IdxIsp = -1, IdxInternet = -1; public string Verdict = "", Traffic = "";
        public List<QualityHistoryLeg> Legs = new List<QualityHistoryLeg>(); public List<string> Areas = new List<string>();
    }
    public sealed class QualityHistoryLeg { public string Key = "", Title = ""; public double Score, Mos, LossPct, Avg, P95, Jitter; public int Outages; }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(List<QualityHistoryEntry>))]
    [JsonSerializable(typeof(QualityRun))]
    internal partial class QualityJson : JsonSerializerContext { }

    /// <summary>
    /// «Qualità rete» (alpha13): statistiche per tratta, jitter RFC 3550, perdite e burst, interruzioni &gt; 1 s, punteggio 0-100,
    /// MOS stimato con l'E-model ITU-T G.107 semplificato, bufferbloat, eventi per la linea temporale e diagnosi automatica.
    /// <para>E-model semplificato (forma di Cole e Rosenbluth, 2001, derivata da G.107 con codec G.711 e R0 = 93,2):
    /// latenza efficace Le = latenza a senso unico + 2·jitter + 10 ms; Id = Le/40 se Le &lt; 160 ms, altrimenti (Le − 120)/10;
    /// Ie,eff = 2,5 · perdite %; R = 93,2 − Id − Ie,eff (limitato a 0..100); MOS = 1 + 0,035·R + 7·10⁻⁶·R·(R − 60)·(100 − R).
    /// Per un ping (andata e ritorno) la latenza a senso unico si stima come metà del tempo di risposta.</para>
    /// </summary>
    public static class NetQuality
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public static string F(double v, string f = "0.0") => double.IsNaN(v) || v < 0 ? "—" : v.ToString(f, It);

        public static string LanTitle(bool wifi) => wifi ? "Host → access point (Wi-Fi)" : "Host → gateway (LAN cablata)";

        /// <summary>alpha14: il gateway non risponde (quasi) mai mentre gestore o Internet rispondono: non è un guasto della LAN
        /// (gateway che filtra il ping, oppure scheda non coerente con la rotta effettiva).</summary>
        public static bool GatewayIncoherent(QualityRun r)
        {
            var lan = r.Leg(QualityLegKind.Lan); if (lan == null || lan.Samples.Count < 10) return false;
            var ls = Stats(lan, r.WifiUsed); if (ls.LossPct < 90) return false;
            return r.Legs.Where(l => l.Kind is QualityLegKind.Isp or QualityLegKind.Internet && l.Samples.Count >= 10).Any(l => Stats(l, r.WifiUsed).LossPct < 50);
        }

        // -------------------------------------------------------------- E-model
        public static double RFactor(double oneWayMs, double jitterMs, double lossPct)
        {
            double le = Math.Max(0, oneWayMs) + 2 * Math.Max(0, jitterMs) + 10;
            double id = le < 160 ? le / 40 : (le - 120) / 10;
            double r = 93.2 - id - 2.5 * Math.Max(0, lossPct);
            return Math.Clamp(r, 0, 100);
        }
        public static double Mos(double r) { r = Math.Clamp(r, 0, 100); return Math.Round(1 + 0.035 * r + 7e-6 * r * (r - 60) * (100 - r), 2); }
        public static string Judgment(double score) => score >= 85 ? "OTTIMA" : score >= 70 ? "BUONA" : score >= 50 ? "SCARSA" : "CRITICA";
        /// <summary>p95 atteso per tipo di tratta (ms): oltre si toglie punteggio.</summary>
        public static double ExpectedP95(QualityLegKind k, bool wifi) => k switch { QualityLegKind.Lan => wifi ? 30 : 10, QualityLegKind.Isp => 40, _ => 90 };

        // -------------------------------------------------------------- statistiche
        public static LegStats Stats(QualityLeg leg, bool wifi = false, Func<double, bool>? include = null)
        {
            var s = new LegStats();
            var all = include == null ? leg.Samples : leg.Samples.Where(x => include(x.T)).ToList();
            s.Sent = all.Count; s.Lost = all.Count(x => x.Lost);
            s.LossPct = s.Sent > 0 ? 100.0 * s.Lost / s.Sent : 0;
            var ok = all.Where(x => !x.Lost).Select(x => x.Ms).ToList();
            if (ok.Count > 0)
            {
                var o = ok.OrderBy(x => x).ToList();
                s.Min = o[0]; s.Max = o[^1]; s.Avg = ok.Average(); s.P50 = Pct(o, 50); s.P95 = Pct(o, 95);
            }
            else s.Min = s.Max = s.Avg = s.P50 = s.P95 = -1;
            s.Jitter = Rfc3550Jitter(all);
            int burst = 0; double lossStart = -1;
            foreach (var x in all)
            {
                if (x.Lost) { burst++; s.MaxBurst = Math.Max(s.MaxBurst, burst); if (lossStart < 0) lossStart = x.T; }
                else
                {
                    if (lossStart >= 0 && x.T - lossStart >= 1.0) { s.Outages++; s.OutageS += x.T - lossStart; }
                    burst = 0; lossStart = -1;
                }
            }
            if (lossStart >= 0 && all.Count > 0 && all[^1].T - lossStart >= 1.0) { s.Outages++; s.OutageS += all[^1].T - lossStart; }
            var oneWay = s.Avg > 0 ? s.Avg / 2 : 0;
            s.R = s.Sent == 0 ? 0 : RFactor(oneWay, s.Jitter, s.LossPct);
            s.Mos = s.Sent == 0 ? 0 : Mos(s.R);
            double exp = ExpectedP95(leg.Kind, wifi);
            double pen = Math.Min(40, 8 * s.Outages) + (s.MaxBurst >= 5 ? 5 : 0) + (s.P95 > exp ? Math.Min(30, (s.P95 - exp) / 2) : 0);
            s.Score = s.Sent == 0 ? 0 : Math.Round(Math.Clamp(s.R - pen, 0, 100), 0);
            s.Judgment = s.Sent == 0 ? "—" : Judgment(s.Score);
            return s;
        }
        /// <summary>Statistiche «a vuoto» di una tratta nel test: escluse le fasi di carico (il bufferbloat ha il suo voto).</summary>
        public static LegStats Idle(QualityRun r, QualityLeg l) => Stats(l, r.WifiUsed, r.Phases.Any(p => p.Key is "down" or "up") ? t => !Loaded(r, t) : null);
        public static double Pct(List<double> sorted, double p)
        {
            if (sorted.Count == 0) return -1;
            var rank = p / 100 * (sorted.Count - 1); int lo = (int)Math.Floor(rank), hi = (int)Math.Ceiling(rank);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
        }
        /// <summary>Jitter RFC 3550 §6.4.1: J = J + (|D(i−1,i)| − J)/16 sui campioni consecutivi ricevuti (D = differenza dei tempi).</summary>
        public static double Rfc3550Jitter(IEnumerable<QSample> samples)
        {
            double j = 0, prev = double.NaN; int n = 0;
            foreach (var x in samples)
            {
                if (x.Lost) continue;
                if (!double.IsNaN(prev)) { j += (Math.Abs(x.Ms - prev) - j) / 16; n++; }
                prev = x.Ms;
            }
            return n == 0 ? 0 : j;
        }

        // -------------------------------------------------------------- bufferbloat
        public static bool InPhase(QualityRun r, string key, double t) => r.Phases.Any(p => p.Key == key && t >= p.From && t <= p.To);
        public static bool Loaded(QualityRun r, double t) => r.Phases.Any(p => (p.Key == "down" || p.Key == "up") && t >= p.From && t <= p.To);
        /// <summary>Latenza a vuoto e sotto carico (download/upload) sulla tratta Internet (o gestore) e voto A-F per l'aumento.</summary>
        public static (double idle, double down, double up, string grade, string leg) Bufferbloat(QualityRun r)
        {
            var leg = r.Legs.FirstOrDefault(l => l.Kind == QualityLegKind.Internet) ?? r.Leg(QualityLegKind.Isp);
            if (leg == null || !r.Phases.Any(p => p.Key is "down" or "up")) return (-1, -1, -1, "", "");
            double Avg(Func<double, bool> f) { var v = leg.Samples.Where(x => !x.Lost && f(x.T)).Select(x => x.Ms).ToList(); return v.Count == 0 ? -1 : v.Average(); }
            var idle = Avg(t => !Loaded(r, t) && !InPhase(r, "call-voice", t) && !InPhase(r, "call-video", t));
            var dn = Avg(t => InPhase(r, "down", t)); var up = Avg(t => InPhase(r, "up", t));
            if (idle < 0) return (idle, dn, up, "", leg.Title);
            var inc = Math.Max(dn - idle, up - idle);
            var g = inc < 5 ? "A" : inc < 30 ? "B" : inc < 60 ? "C" : inc < 200 ? "D" : "F";
            return (idle, dn, up, g, leg.Title);
        }

        // -------------------------------------------------------------- eventi per il grafico
        /// <summary>Linea di base a vuoto (mediana dei campioni fuori dal carico).</summary>
        public static double Baseline(QualityRun r, QualityLeg leg)
        {
            var v = leg.Samples.Where(x => !x.Lost && !Loaded(r, x.T)).Select(x => x.Ms).OrderBy(x => x).ToList();
            if (v.Count == 0) v = leg.Samples.Where(x => !x.Lost).Select(x => x.Ms).OrderBy(x => x).ToList();
            return v.Count == 0 ? 0 : Pct(v, 50);
        }
        public static double SpikeThreshold(QualityLeg leg, double baseline) => Math.Max(baseline * 3, baseline + (leg.Kind == QualityLegKind.Lan ? 15 : 40));

        /// <summary>Anomalie: Picco, Jitter, Perdita, Interruzione, Bufferbloat, Roaming Wi-Fi.</summary>
        public static List<QualityEvent> Events(QualityRun r, QualityLeg leg)
        {
            var ev = new List<QualityEvent>();
            double b = Baseline(r, leg), thr = SpikeThreshold(leg, b);
            var s = leg.Samples;
            // perdite e interruzioni
            for (int i = 0; i < s.Count; i++)
            {
                if (!s[i].Lost) continue;
                int j = i; while (j + 1 < s.Count && s[j + 1].Lost) j++;
                double t1 = s[i].T, t2 = j + 1 < s.Count ? s[j + 1].T : s[j].T;
                ev.Add(new QualityEvent { Kind = t2 - t1 >= 1.0 ? "Interruzione" : "Perdita", Leg = leg.Key, T = t1, T2 = t2, Ms = b, Packets = j - i + 1,
                    Text = t2 - t1 >= 1.0 ? $"Interruzione {F(t2 - t1, "0.0")} s" : $"Perdita ({j - i + 1} pacchetti)" });
                i = j;
            }
            // picchi fuori dal carico (sotto carico → bufferbloat)
            for (int i = 0; i < s.Count; i++)
            {
                if (s[i].Lost || s[i].Ms < thr || Loaded(r, s[i].T)) continue;
                int j = i, best = i; while (j + 1 < s.Count && !s[j + 1].Lost && s[j + 1].Ms >= thr) { j++; if (s[j].Ms > s[best].Ms) best = j; }
                ev.Add(new QualityEvent { Kind = "Picco", Leg = leg.Key, T = s[best].T, Ms = s[best].Ms, Text = $"Picco {F(s[best].Ms, "0")} ms" });
                i = j;
            }
            // jitter: finestre di 5 s con jitter RFC 3550 alto rispetto alla base
            double win = 5; double end = s.Count > 0 ? s[^1].T : 0;
            for (double t0 = 0; t0 < end; t0 += win)
            {
                var w = s.Where(x => x.T >= t0 && x.T < t0 + win).ToList();
                if (w.Count < 8 || w.Any(x => Loaded(r, x.T))) continue;
                var j = Rfc3550Jitter(w);
                if (j > Math.Max(leg.Kind == QualityLegKind.Lan ? 5 : 10, b * 0.5) && !ev.Any(e => e.Kind == "Jitter" && t0 - e.T < 15))
                {
                    var peak = w.Where(x => !x.Lost).OrderByDescending(x => x.Ms).FirstOrDefault();
                    ev.Add(new QualityEvent { Kind = "Jitter", Leg = leg.Key, T = t0 + win / 2, T2 = t0 + win, Ms = peak?.Ms ?? b, Text = $"Jitter {F(j, "0")} ms" });
                }
            }
            // bufferbloat: fasi di carico con latenza media molto sopra la base
            foreach (var p in r.Phases.Where(p => p.Key is "down" or "up"))
            {
                var v = s.Where(x => !x.Lost && x.T >= p.From && x.T <= p.To).Select(x => x.Ms).ToList();
                if (v.Count == 0) continue;
                var avg = v.Average();
                if (avg - b >= 30) ev.Add(new QualityEvent { Kind = "Bufferbloat", Leg = leg.Key, T = p.From, T2 = p.To, Ms = v.Max(), Text = $"Bufferbloat {(p.Key == "down" ? "download" : "upload")} +{F(avg - b, "0")} ms" });
            }
            // roaming Wi-Fi (cambio di BSSID)
            for (int i = 1; i < r.Wifi.Count; i++)
                if (r.Wifi[i].Bssid.Length > 0 && r.Wifi[i - 1].Bssid.Length > 0 && !string.Equals(r.Wifi[i].Bssid, r.Wifi[i - 1].Bssid, StringComparison.OrdinalIgnoreCase))
                    ev.Add(new QualityEvent { Kind = "Roaming Wi-Fi", Leg = leg.Key, T = r.Wifi[i].T, Ms = b, Text = "Roaming Wi-Fi", Extra = r.Wifi[i].Bssid });
            return Cluster(ev.OrderBy(e => e.T).ToList(), Math.Max(3, (s.Count > 0 ? s[^1].T : 0) * 0.025));
        }

        /// <summary>Unisce le anomalie dello stesso tipo vicine nel tempo (una sola etichetta: «Picchi fino a 151 ms (×6)»).</summary>
        public static List<QualityEvent> Cluster(List<QualityEvent> ev, double gap)
        {
            var o = new List<QualityEvent>();
            foreach (var e in ev)
            {
                var last = e.Kind == "Bufferbloat" ? null : o.LastOrDefault(x => x.Kind == e.Kind && e.T - Math.Max(x.T, x.T2) <= gap);
                if (last == null) { o.Add(e); continue; }
                last.Count++; last.Packets += e.Packets; last.T2 = Math.Max(last.T2, Math.Max(e.T, e.T2));
                if (e.Kind is "Picco" or "Jitter" && e.Ms > last.Ms) { last.Ms = e.Ms; last.T = e.T; }
                if (e.Kind == "Interruzione") last.Extra = "";
            }
            foreach (var e in o.Where(x => x.Count > 1))
                e.Text = e.Kind switch
                {
                    "Picco" => $"Picchi fino a {F(e.Ms, "0")} ms (×{e.Count})",
                    "Perdita" => $"Perdite ({e.Packets} pacchetti)",
                    "Interruzione" => $"Interruzioni (×{e.Count})",
                    "Jitter" => e.Text + $" (×{e.Count})",
                    "Roaming Wi-Fi" => $"Roaming Wi-Fi (×{e.Count})",
                    _ => e.Text
                };
            return o;
        }
        /// <summary>Priorità di posizionamento delle etichette (le più importanti prima, quando lo spazio è poco).</summary>
        public static int Priority(string kind) => kind switch { "Interruzione" => 0, "Bufferbloat" => 1, "Roaming Wi-Fi" => 2, "Picco" => 3, "Jitter" => 4, _ => 5 };

        /// <summary>Secondi «cattivi» di una tratta (perdita o latenza oltre la soglia di picco), escluse le fasi di carico.</summary>
        public static HashSet<int> BadSeconds(QualityRun r, QualityLeg? leg)
        {
            var h = new HashSet<int>(); if (leg == null) return h;
            double b = Baseline(r, leg), thr = SpikeThreshold(leg, b);
            foreach (var x in leg.Samples) if (!Loaded(r, x.T) && (x.Lost || x.Ms >= thr)) h.Add((int)Math.Floor(x.T));
            return h;
        }
        /// <summary>Quota dei secondi cattivi di a che coincidono (±1 s) con secondi cattivi di b.</summary>
        public static double Overlap(HashSet<int> a, HashSet<int> b) => a.Count == 0 ? 0 : (double)a.Count(t => b.Contains(t) || b.Contains(t - 1) || b.Contains(t + 1)) / a.Count;

        // -------------------------------------------------------------- diagnosi
        public static List<QualityFinding> Diagnose(QualityRun r)
        {
            var f = new List<QualityFinding>();
            var lanL = r.Leg(QualityLegKind.Lan); var ispL = r.Leg(QualityLegKind.Isp);
            var inet = r.Legs.Where(l => l.Kind == QualityLegKind.Internet).ToList(); var svc = r.Legs.Where(l => l.Kind == QualityLegKind.Service).ToList();
            LegStats? S(QualityLeg? l) => l == null ? null : Idle(r, l);
            var lan = S(lanL); var isp = S(ispL);
            bool Bad(LegStats? s) => s != null && s.Sent > 0 && (s.Score < 70 || s.LossPct > 1 || s.Outages > 0);
            var badLan = BadSeconds(r, lanL); var badIsp = BadSeconds(r, ispL);
            var lanName = r.WifiUsed ? "Wi-Fi" : "LAN cablata";

            bool incoherent = GatewayIncoherent(r);
            bool lanBad = !incoherent && Bad(lan);
            if (incoherent)
            {
                var fi = new QualityFinding { Area = "Scheda / gateway", Severity = 1,
                    Text = $"Il gateway {r.Gateway} non risponde al ping, ma gestore e Internet rispondono: NON è un problema della rete locale. " +
                           (r.Suspects.Count > 0 ? "La scheda scelta non è coerente con la rotta effettiva: scegliere la scheda giusta nel selettore «Scheda» e ripetere il test." : "Il gateway probabilmente filtra il ping (ICMP): la tratta locale non è misurabile con questo apparato."),
                    Evidence = { $"Scheda {r.Adapter} ({(r.AdapterKind.Length > 0 ? r.AdapterKind : lanName)}): perdite verso il gateway {F(lan!.LossPct, "0")}%." } };
                fi.Evidence.AddRange(r.GatewayChecks.Select(x => "Verifica: " + x + "."));
                fi.Evidence.AddRange(r.Suspects.Select(x => "Sospetto: " + x + "."));
                f.Add(fi);
            }
            else if (Bad(lan))
            {
                var fi = new QualityFinding { Area = lanName, Severity = lan!.Score < 50 || lan.Outages > 0 ? 2 : 1 };
                fi.Evidence.Add($"Tratta host → gateway ({lanL!.Target}): perdite {F(lan.LossPct, "0.0")}%, p95 {F(lan.P95, "0.0")} ms, jitter {F(lan.Jitter, "0.0")} ms, interruzioni {lan.Outages}, punteggio {lan.Score:0}.");
                if (r.WifiUsed && r.Wifi.Count > 0)
                {
                    var minR = r.Wifi.Min(w => w.Rssi); var roam = r.Wifi.Zip(r.Wifi.Skip(1), (a, b) => !string.Equals(a.Bssid, b.Bssid, StringComparison.OrdinalIgnoreCase) && a.Bssid.Length > 0 && b.Bssid.Length > 0 ? b.T : -1).Where(t => t >= 0).ToList();
                    var weak = new HashSet<int>(r.Wifi.Where(w => w.Rssi <= -72).Select(w => (int)w.T));
                    foreach (var t in roam) for (int k = -2; k <= 2; k++) weak.Add((int)t + k);
                    var ov = Overlap(badLan, weak);
                    fi.Evidence.Add($"Segnale minimo {minR} dBm, {roam.Count} roaming (cambi di access point), velocità di collegamento {r.Wifi.Min(w => w.RateMbps)}–{r.Wifi.Max(w => w.RateMbps)} Mbit/s.");
                    if (badLan.Count > 0) fi.Evidence.Add($"Il {ov * 100:0}% dei secondi con problemi sulla tratta locale coincide con segnale debole (≤ −72 dBm) o con un roaming.");
                    fi.Text = ov >= 0.5 || minR <= -75 || roam.Count > 0
                        ? "Il problema è sul Wi-Fi: la tratta fra host e access point perde pacchetti o ha picchi quando il segnale cala o l'host cambia access point. Avvicinarsi all'access point, usare i 5 GHz, ridurre le interferenze o aggiungere un access point."
                        : "Il problema è sulla tratta Wi-Fi fra host e access point (perdite o latenza irregolare) anche con segnale accettabile: possibili interferenze o canale affollato; verificare il canale nel Rilievo Wi-Fi.";
                }
                else fi.Text = "Il problema è nella LAN cablata: già fra l'host e il gateway ci sono perdite, interruzioni o latenza irregolare. Verificare cavo, presa, porta dello switch e scheda di rete (Collaudo cavi/link).";
                f.Add(fi);
            }
            else if (r.WifiUsed && lanL != null)
            {
                // tratta locale nel complesso buona, ma i roaming coincidono con perdite o picchi: segnalarlo comunque
                var roams = new List<double>();
                for (int i = 1; i < r.Wifi.Count; i++) if (r.Wifi[i].Bssid.Length > 0 && r.Wifi[i - 1].Bssid.Length > 0 && !string.Equals(r.Wifi[i].Bssid, r.Wifi[i - 1].Bssid, StringComparison.OrdinalIgnoreCase)) roams.Add(r.Wifi[i].T);
                var hit = roams.Where(t => badLan.Any(b => Math.Abs(b - t) <= 3)).ToList();
                if (hit.Count > 0)
                    f.Add(new QualityFinding { Area = "Wi-Fi", Severity = 1,
                        Text = "Durante il roaming Wi-Fi (passaggio a un altro access point) la tratta locale ha perso pacchetti o avuto picchi: una chiamata in corso in quel momento si interrompe per qualche istante. Verificare la copertura nel punto di passaggio e le impostazioni di roaming (802.11r/k/v) degli access point.",
                        Evidence = { $"{hit.Count} roaming su {roams.Count} con problemi sulla tratta host → access point entro 3 s (alle {string.Join(", ", hit.Select(t => r.Started.AddSeconds(t).ToString("HH:mm:ss")))})." } });
            }
            if (Bad(isp))
            {
                var ov = Overlap(badIsp, badLan);
                var fi = new QualityFinding { Area = ov >= 0.5 && lanBad ? lanName : "Linea gestore", Severity = isp!.Score < 50 || isp.Outages > 0 ? 2 : 1 };
                fi.Evidence.Add($"Tratta gateway → gestore ({ispL!.Target}): perdite {F(isp.LossPct, "0.0")}%, p95 {F(isp.P95, "0.0")} ms, jitter {F(isp.Jitter, "0.0")} ms, interruzioni {isp.Outages}, punteggio {isp.Score:0}.");
                if (badIsp.Count > 0) fi.Evidence.Add($"Il {ov * 100:0}% dei secondi con problemi verso il gestore coincide con problemi sulla tratta locale.");
                fi.Text = fi.Area == "Linea gestore"
                    ? "Il problema è sulla linea del gestore: la tratta locale è pulita, ma fra il router e il primo apparato del gestore compaiono perdite, interruzioni o picchi. Segnalare al gestore orari ed evidenze (export di questo test)."
                    : "I problemi verso il gestore coincidono con quelli della tratta locale: la causa è a monte, nella rete locale, non sulla linea.";
                if (fi.Area == "Linea gestore" || !f.Any(x => x.Area == fi.Area)) f.Add(fi); else f.First(x => x.Area == fi.Area).Evidence.AddRange(fi.Evidence);
            }
            var bb = Bufferbloat(r);
            if (bb.grade is "C" or "D" or "F")
                f.Add(new QualityFinding { Area = "Linea gestore", Severity = bb.grade == "C" ? 1 : 2,
                    Text = $"Bufferbloat (voto {bb.grade}): sotto carico la latenza sale molto, quindi chiamate e videochiamate peggiorano quando qualcuno scarica o carica file. Attivare SQM/QoS (gestione delle code) sul router o chiedere al gestore.",
                    Evidence = { $"Latenza verso {bb.leg}: a vuoto {F(bb.idle, "0")} ms, in download {F(bb.down, "0")} ms, in upload {F(bb.up, "0")} ms." } });
            var inetBad = inet.Select(l => (l, s: S(l)!)).Where(x => Bad(x.s)).ToList();
            if (inetBad.Count > 0 && !Bad(isp) && !lanBad)
            {
                var fi = new QualityFinding { Area = "Internet / servizio", Severity = 1, Text = inetBad.Count == inet.Count
                    ? "Linea locale e del gestore pulite, ma la qualità verso Internet è scarsa: congestione oltre il gestore (interconnessioni) o instradamento lento."
                    : "Solo alcune destinazioni Internet hanno problemi: dipende da quei servizi o dal loro instradamento, non dalla rete locale." };
                foreach (var (l, s) in inetBad) fi.Evidence.Add($"{l.Title}: perdite {F(s.LossPct, "0.0")}%, p95 {F(s.P95, "0")} ms, punteggio {s.Score:0}.");
                f.Add(fi);
            }
            foreach (var l in svc)
            {
                var s = S(l)!;
                if (s.Sent == 0) continue;
                if (s.LossPct > 5 || s.P95 > 250)
                    f.Add(new QualityFinding { Area = "Internet / servizio", Severity = s.LossPct > 20 ? 2 : 1, Text = $"{l.Title}: connessioni lente o non riuscite verso l'endpoint ufficiale ({l.Target}).",
                        Evidence = { $"Connessione TCP 443: non riuscite {F(s.LossPct, "0")}%, tempo p95 {F(s.P95, "0")} ms." } });
            }
            foreach (var g in r.Dns.GroupBy(d => d.Resolver))
            {
                var ok = g.Where(d => d.Ms >= 0).Select(d => d.Ms).ToList(); var fail = g.Count(d => d.Ms < 0);
                if (ok.Count > 0 && (ok.Average() > 150 || fail > g.Count() / 10))
                    f.Add(new QualityFinding { Area = "Internet / servizio", Severity = 1, Text = $"Risoluzione DNS lenta o irregolare con {g.Key}.", Evidence = { $"Tempo medio {F(ok.Average(), "0")} ms, {fail} richieste non riuscite su {g.Count()}." } });
            }
            foreach (var c in r.Calls.Where(c => c.Error.Length == 0 && c.Mos > 0 && c.Mos < 3.6))
                f.Add(new QualityFinding { Area = lanBad ? lanName : "Linea gestore", Severity = c.Mos < 3.1 ? 2 : 1, Text = $"Chiamata simulata ({c.Profile}) di qualità insufficiente: MOS stimato {F(c.Mos, "0.0")}.",
                    Evidence = { $"Jitter {F(c.JitterMs, "0.0")} ms, perdite {F(c.LossPct, "0.0")}% verso il server di test." } });
            if (f.Count == 0)
                f.Add(new QualityFinding { Area = "Nessun problema", Severity = 0, Text = "Nessun problema rilevato: tratta locale, linea del gestore e Internet hanno latenza stabile, perdite trascurabili e nessuna interruzione." });
            return f;
        }

        /// <summary>16.11: tre indici (rete locale, gestore, Internet) e verdetto, calcolati solo dai campioni.</summary>
        public static QualityIndices Indices(QualityRun r) => QualityIndexCalc.Compute(r);

        public static (double score, string judgment) Overall(QualityRun r)
        {
            bool inc = GatewayIncoherent(r);
            var sc = r.Legs.Where(l => l.Samples.Count > 0 && !(inc && l.Kind == QualityLegKind.Lan)).Select(l => Idle(r, l).Score).ToList();
            if (sc.Count == 0) return (0, "—");
            // il bufferbloat pesa sul giudizio complessivo (chiamate che peggiorano quando la linea è carica)
            var v = Math.Max(0, sc.Min() - Bufferbloat(r).grade switch { "F" => 20, "D" => 12, "C" => 5, _ => 0 }); return (v, Judgment(v));
        }

        // -------------------------------------------------------------- export dati e storico
        public static string Csv(QualityRun r)
        {
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder();
            sb.Append("Tratta;Destinazione;Metodo;Campioni;Persi %;Min ms;Media ms;p95 ms;Max ms;Jitter RFC3550 ms;Burst max;Interruzioni >1 s;Punteggio;MOS;Giudizio\r\n");
            foreach (var l in r.Legs)
            {
                var s = Idle(r, l);
                sb.Append(string.Join(";", new[] { l.Title, l.Target, l.Method, s.Sent.ToString(It), F(s.LossPct, "0.00"), F(s.Min, "0.0"), F(s.Avg, "0.0"), F(s.P95, "0.0"), F(s.Max, "0.0"), F(s.Jitter, "0.00"), s.MaxBurst.ToString(It), s.Outages.ToString(It), s.Score.ToString("0", It), F(s.Mos, "0.00"), s.Judgment }.Select(C))).Append("\r\n");
            }
            sb.Append("\r\nSecondi;Tratta;ms (-1 = perso)\r\n");
            foreach (var l in r.Legs) foreach (var x in l.Samples) sb.Append(x.T.ToString("0.000", CultureInfo.InvariantCulture)).Append(';').Append(C(l.Title)).Append(';').Append(x.Ms.ToString("0.00", CultureInfo.InvariantCulture)).Append("\r\n");
            if (r.Wifi.Count > 0)
            {
                sb.Append("\r\nSecondi;RSSI dBm;Velocità Mbit/s;BSSID;Canale;SSID\r\n");
                foreach (var w in r.Wifi) sb.Append(w.T.ToString("0.0", CultureInfo.InvariantCulture)).Append(';').Append(w.Rssi).Append(';').Append(w.RateMbps).Append(';').Append(w.Bssid).Append(';').Append(w.Channel).Append(';').Append(C(w.Ssid)).Append("\r\n");
            }
            if (r.Dns.Count > 0)
            {
                sb.Append("\r\nSecondi;Resolver;Nome;ms (-1 = non riuscita)\r\n");
                foreach (var d in r.Dns) sb.Append(d.T.ToString("0.0", CultureInfo.InvariantCulture)).Append(';').Append(d.Resolver).Append(';').Append(C(d.Name)).Append(';').Append(d.Ms.ToString("0.0", CultureInfo.InvariantCulture)).Append("\r\n");
            }
            return ReportBranding.ApplyText(sb.ToString());
        }

        public static QualityHistoryEntry ToHistory(QualityRun r)
        {
            var (sc, j) = Overall(r);
            var h = new QualityHistoryEntry { Started = r.Started, DurationS = r.DurationS, Label = r.Label, Adapter = r.Adapter, Overall = j, OverallScore = sc, Bufferbloat = Bufferbloat(r).grade };
            foreach (var l in r.Legs) { var s = Idle(r, l); h.Legs.Add(new QualityHistoryLeg { Key = l.Key, Title = l.Title, Score = s.Score, Mos = s.Mos, LossPct = s.LossPct, Avg = s.Avg, P95 = s.P95, Jitter = s.Jitter, Outages = s.Outages }); }
            h.Areas = Diagnose(r).Select(x => x.Area).Distinct().ToList();
            var qi = QualityIndexCalc.Compute(r); h.IdxLocal = qi.Local.Score; h.IdxIsp = qi.Isp.Score; h.IdxInternet = qi.Internet.Score; h.Verdict = qi.Verdict.Text; h.Traffic = qi.Traffic.Text;
            return h;
        }
        public static string HistoryJson(List<QualityHistoryEntry> l) => System.Text.Json.JsonSerializer.Serialize(l, QualityJson.Default.ListQualityHistoryEntry);
        public static List<QualityHistoryEntry> ParseHistory(string json) { try { return System.Text.Json.JsonSerializer.Deserialize(json, QualityJson.Default.ListQualityHistoryEntry) ?? new List<QualityHistoryEntry>(); } catch { return new List<QualityHistoryEntry>(); } }

        /// <summary>Copia indipendente (campioni ordinati) per l'interfaccia mentre la misura continua in background.</summary>
        public static QualityRun Snapshot(QualityRun r)
        {
            var c = new QualityRun { Started = r.Started, DurationS = r.DurationS, PlannedS = r.PlannedS, Continuous = r.Continuous, Interrupted = r.Interrupted, Adapter = r.Adapter, Gateway = r.Gateway,
                IspHop = r.IspHop, IspNote = r.IspNote, Terminator = r.Terminator, Stamp = r.Stamp, Label = r.Label, WifiUsed = r.WifiUsed,
                AdapterKind = r.AdapterKind, ManualAdapter = r.ManualAdapter, GatewayChecks = r.GatewayChecks.ToList(), Suspects = r.Suspects.ToList() };
            foreach (var l in r.Legs) { var n = new QualityLeg { Key = l.Key, Title = l.Title, Target = l.Target, Method = l.Method, Note = l.Note, Kind = l.Kind, Samples = l.Samples.ToList() }; n.Samples.Sort((a, b) => a.T.CompareTo(b.T)); c.Legs.Add(n); }
            c.Wifi = r.Wifi.ToList(); c.Phases = r.Phases.Select(p => new QualityPhase { Key = p.Key, From = p.From, To = p.To }).ToList(); c.Dns = r.Dns.ToList(); c.Calls = r.Calls.ToList(); c.Log = r.Log.ToList();
            return c;
        }

        // -------------------------------------------------------------- endpoint ufficiali
        /// <summary>Endpoint dei servizi presi SOLO dalla documentazione ufficiale (verificata il 01/12/2026: Google support.google.com/a/answer/1279090, Microsoft Learn «Microsoft 365 URLs and IP address ranges» ID 12, WhatsApp faq.whatsapp.com/852892549070029), misurati con
        /// connessione TCP alla porta 443 (molti server di questi servizi non rispondono al ping).</summary>
        public static readonly (string key, string title, string host, string source)[] Services =
        {
            ("meet", "Google Meet", "meet.google.com", "Google Workspace Admin Help «Prepare your network for Meet meetings & live streams» (support.google.com/a/answer/1279090): domini per le API, porta 443"),
            ("teams", "Microsoft Teams", "teams.microsoft.com", "Microsoft Learn «Microsoft 365 URLs and IP address ranges», Microsoft Teams, ID 12: teams.microsoft.com TCP 443"),
            ("whatsapp", "WhatsApp", "web.whatsapp.com", "WhatsApp Help Center «How to fix connection issues» (faq.whatsapp.com/852892549070029): lasciar passare il traffico verso web.whatsapp.com e .whatsapp.net. WhatsApp non pubblica porte né indirizzi dei server di chiamata"),
        };
        public static readonly (string ip, string title)[] PublicDns = { ("1.1.1.1", "DNS Cloudflare 1.1.1.1"), ("8.8.8.8", "DNS Google 8.8.8.8") };

        // -------------------------------------------------------------- dati di esempio / test
        /// <summary>Dati simulati per i test e gli screenshot: case = ok, wifi, lan, isp, bufferbloat, servizio, tutte.</summary>
        public static QualityRun Sample(string kase, double seconds = 300, int seed = 7)
        {
            var rnd = new Random(seed);
            var r = new QualityRun { Started = new DateTime(2026, 12, 1, 10, 0, 0), DurationS = seconds, PlannedS = seconds, Adapter = kase is "wifi" or "tutte" ? "Wi-Fi" : "Ethernet", Gateway = "192.168.1.1", IspHop = "100.64.12.1", WifiUsed = kase is "wifi" or "tutte", Label = "Esempio " + kase };
            r.Legs.Add(new QualityLeg { Key = "lan", Title = LanTitle(r.WifiUsed), Target = "192.168.1.1", Kind = QualityLegKind.Lan });
            r.Legs.Add(new QualityLeg { Key = "isp", Title = "Gateway → primo hop del gestore", Target = "100.64.12.1", Kind = QualityLegKind.Isp });
            r.Legs.Add(new QualityLeg { Key = "dns1", Title = "Internet · DNS Cloudflare 1.1.1.1", Target = "1.1.1.1", Kind = QualityLegKind.Internet });
            r.Legs.Add(new QualityLeg { Key = "dns2", Title = "Internet · DNS Google 8.8.8.8", Target = "8.8.8.8", Kind = QualityLegKind.Internet });
            r.Legs.Add(new QualityLeg { Key = "meet", Title = "Google Meet (TCP 443)", Target = "meet.google.com", Method = "TCP 443", Kind = QualityLegKind.Service });
            if (kase is "bufferbloat" or "tutte") { r.Phases.Add(new QualityPhase { Key = "down", From = seconds * 0.55, To = seconds * 0.55 + 20 }); r.Phases.Add(new QualityPhase { Key = "up", From = seconds * 0.55 + 22, To = seconds * 0.55 + 42 }); }
            double roamT = seconds * 0.3;
            for (int si = 0; si * 0.2 < seconds; si++)
            {
                double t = si * 0.2;
                bool loaded = Loaded(r, t);
                double wifiBad = r.WifiUsed && ((t > roamT - 2 && t < roamT + 3) || (kase == "wifi" && t % 60 > 50)) ? 1 : 0;
                double lan = (r.WifiUsed ? 3 : 0.6) + rnd.NextDouble() * (r.WifiUsed ? 2 : 0.3) + wifiBad * (20 + rnd.NextDouble() * 60);
                bool lanLost = (wifiBad > 0 && rnd.NextDouble() < 0.25) || (kase == "lan" && ((t > 100 && t < 102.5) || rnd.NextDouble() < 0.02));
                if (kase == "lan" && rnd.NextDouble() < 0.05) lan += 25 + rnd.NextDouble() * 30;
                double ispX = kase == "isp" && ((t % 50) > 44) ? 60 + rnd.NextDouble() * 120 : 0;
                bool ispLost = kase == "isp" && (((t % 50) > 47 && rnd.NextDouble() < 0.5) || (t > 200 && t < 202));
                double bloat = loaded ? (kase is "bufferbloat" or "tutte" ? 180 + rnd.NextDouble() * 60 : 3) : 0;
                double isp = lan + 6 + rnd.NextDouble() * 2 + ispX + bloat;
                if (kase == "tutte" && Math.Abs(t - 60) < 0.25) isp += 140; // picco singolo
                if (kase == "tutte" && t > 120 && t < 130) isp += rnd.NextDouble() * 45; // jitter
                bool tutteLoss = kase == "tutte" && t > 240 && t < 241.6;
                double inet = isp + 7 + rnd.NextDouble() * 2;
                double svcX = kase == "servizio" ? 250 + rnd.NextDouble() * 200 : 0;
                r.Legs[0].Samples.Add(new QSample(t, lanLost ? -1 : lan));
                r.Legs[1].Samples.Add(new QSample(t, lanLost || ispLost || tutteLoss ? -1 : isp));
                r.Legs[2].Samples.Add(new QSample(t, lanLost || ispLost || tutteLoss ? -1 : inet));
                r.Legs[3].Samples.Add(new QSample(t, lanLost || ispLost || tutteLoss ? -1 : inet + 1.5));
                if (si % 5 == 0) r.Legs[4].Samples.Add(new QSample(t, lanLost || ispLost ? -1 : inet + 12 + svcX + rnd.NextDouble() * 5));
                if (r.WifiUsed && si % 10 == 0)
                    r.Wifi.Add(new QualityWifi { T = t, Rssi = wifiBad > 0 ? -78 : -58 - rnd.Next(4), RateMbps = wifiBad > 0 ? 72 : 866, Bssid = t < roamT ? "AA:BB:CC:00:00:01" : "AA:BB:CC:00:00:02", Channel = t < roamT ? 36 : 100, Ssid = "Ufficio" });
                if (si % 75 == 0) foreach (var d in PublicDns) r.Dns.Add(new QualityDns { T = t, Resolver = d.ip, Name = "meet.google.com", Ms = 12 + rnd.NextDouble() * 8 });
            }
            return r;
        }
    }
}
