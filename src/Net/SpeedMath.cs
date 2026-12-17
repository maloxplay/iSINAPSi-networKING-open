// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ISinapsiNetworking.Net
{
    /// <summary>Calcoli puri degli speed test (testati): Mbps, latenza, jitter, statistiche UDP con jitter RFC 3550.</summary>
    public static class SpeedMath
    {
        /// <summary>Microsecondi monotoni (cronometro ad alta risoluzione), condivisi da client/server iperf3 e NKLAN1.</summary>
        public static long NowUs() => System.Diagnostics.Stopwatch.GetTimestamp() * 1_000_000 / System.Diagnostics.Stopwatch.Frequency;

        /// <summary>Megabit al secondo (10^6 bit/s, come gli speed test pubblici).</summary>
        public static double Mbps(long bytes, double seconds) => seconds <= 0 || bytes <= 0 ? 0 : bytes * 8.0 / seconds / 1_000_000.0;

        /// <summary>Minimo, mediana e jitter (media delle differenze assolute tra campioni consecutivi) delle latenze in ms.</summary>
        public static (double min, double median, double jitter) Latency(IEnumerable<double>? samples)
        {
            var l = (samples ?? Array.Empty<double>()).Where(x => x >= 0 && !double.IsNaN(x)).ToList();
            if (l.Count == 0) return (0, 0, 0);
            var s = l.OrderBy(x => x).ToList();
            var median = s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2.0;
            var jitter = l.Count > 1 ? l.Zip(l.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
            return (s[0], median, jitter);
        }

        /// <summary>alpha16.9: megabyte al secondo (decimali, 1 MB/s = 8 Mbit/s): è la velocità con cui si copiano i file. Una cifra decimale.</summary>
        public static double MBps(double mbps) => mbps / 8.0;
        public static string MB(double mbps, string fmt = "0.0") => F(MBps(mbps), fmt) + " MB/s";
        /// <summary>«949,2 Mbit/s (118,7 MB/s)»; con <paramref name="fmt"/> si sceglie il formato dei Mbit/s (il MB/s ha sempre una cifra decimale).</summary>
        public static string Both(double mbps, string fmt = "0.0") => F(mbps, fmt) + " Mbit/s (" + MB(mbps) + ")";
        /// <summary>Spiegazione unica dei MB/s per i rapporti.</summary>
        public const string MBNote = "1 MB/s = 8 Mbit/s; è la velocità con cui si copiano i file.";

        public static string F(double v, string fmt = "0.0") => v.ToString(fmt, CultureInfo.GetCultureInfo("it-IT"));

        // ------------------------------------------------------------------ alpha14.2: precisione delle misure
        /// <summary>Jitter RFC 3550 §6.4.1 su latenze consecutive (J += (|D| − J)/16), campioni persi (&lt; 0) saltati.</summary>
        public static double Rfc3550(IEnumerable<double>? samples)
        {
            double j = 0, prev = double.NaN;
            foreach (var x in samples ?? Array.Empty<double>()) { if (x < 0 || double.IsNaN(x)) continue; if (!double.IsNaN(prev)) j += (Math.Abs(x - prev) - j) / 16.0; prev = x; }
            return j;
        }

        /// <summary>Tempo di elaborazione dichiarato dal server nell'intestazione Server-Timing (ms): «cfRequestDuration;dur=12.3», «app;dur=4» (somma
        /// delle voci con dur=). -1 se assente. Serve a togliere dalla latenza HTTP il lavoro del server, che non è rete.</summary>
        public static double ServerTimingMs(string? header)
        {
            if (string.IsNullOrWhiteSpace(header)) return -1; double sum = 0; bool any = false;
            foreach (var part in header!.Split(','))
                foreach (var kv in part.Split(';'))
                {
                    var t = kv.Trim(); if (!t.StartsWith("dur=", StringComparison.OrdinalIgnoreCase)) continue;
                    if (double.TryParse(t.Substring(4).Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d >= 0 && d < 60000) { sum += d; any = true; }
                }
            return any ? sum : -1;
        }

        /// <summary>Velocità per finestre di «win» secondi che terminano ogni «step» secondi a partire da «from» (linea del tempo: t, byte cumulativi).</summary>
        public static List<(double t0, double t1, double mbps)> Windows(IReadOnlyList<(double t, long bytes)> tl, double from, double win = 1.0, double step = 0.5)
        {
            var r = new List<(double, double, double)>(); if (tl.Count < 2) return r;
            long At(double t)
            {
                if (t <= tl[0].t) return tl[0].bytes; if (t >= tl[^1].t) return tl[^1].bytes;
                int lo = 0, hi = tl.Count - 1; while (hi - lo > 1) { int m = (lo + hi) / 2; if (tl[m].t <= t) lo = m; else hi = m; }
                var a = tl[lo]; var b = tl[hi]; return b.t <= a.t ? b.bytes : a.bytes + (long)((b.bytes - a.bytes) * (t - a.t) / (b.t - a.t));
            }
            for (double t1 = from + win; t1 <= tl[^1].t + 1e-9; t1 += step) r.Add((t1 - win, t1, Mbps(At(t1) - At(t1 - win), win)));
            return r;
        }

        /// <summary>Stabile: le ultime n finestre di 1 s non sovrapposte restano entro ±tol dalla loro media.</summary>
        public static bool IsStable(IReadOnlyList<(double t, long bytes)> tl, double grace, int n = 3, double tol = 0.05)
        {
            if (tl.Count < 2 || tl[^1].t - grace < n) return false;
            var w = Windows(tl, tl[^1].t - n, 1.0, 1.0); if (w.Count < n) return false;
            var last = w.Skip(w.Count - n).Select(x => x.mbps).ToList(); var mean = last.Average();
            return mean > 0 && last.All(x => Math.Abs(x - mean) <= tol * mean);
        }

        /// <summary>
        /// Velocità sostenuta: mediana delle finestre di 1 s sul tratto finale da cui tutte le finestre di 1 s restano ≥ 90% del livello finale (media degli
        /// ultimi 3 s), così la rampa di avvio TCP oltre il periodo di grazia non abbassa il risultato e i picchi isolati non lo alzano.
        /// Tratto minimo 2 s; con meno dati: media dopo il periodo di grazia.
        /// </summary>
        public static (double mbps, double from) Sustained(IReadOnlyList<(double t, long bytes)> tl, double grace)
        {
            if (tl.Count < 2) return (0, grace);
            double end = tl[^1].t; if (end - grace < 3) { var w0 = Windows(tl, grace, Math.Max(0.01, end - grace), 1); return (w0.Count > 0 ? w0[^1].mbps : 0, grace); }
            var last3 = Windows(tl, end - 3, 3, 3); var level = last3.Count > 0 ? last3[^1].mbps : 0;
            var w = Windows(tl, grace, 1.0, 0.25); double from = Math.Max(grace, end - 2);
            for (int i = w.Count - 1; i >= 0 && w[i].mbps >= 0.9 * level; i--) from = Math.Min(from, w[i].t0);
            // mediana delle finestre di 1 s del tratto sostenuto: un'unica raffica (buffer svuotato di colpo) non sposta il risultato
            var ws = w.Where(x => x.t0 >= from - 1e-9).Select(x => x.mbps).OrderBy(x => x).ToList();
            if (ws.Count >= 4) return (ws.Count % 2 == 1 ? ws[ws.Count / 2] : (ws[ws.Count / 2 - 1] + ws[ws.Count / 2]) / 2, from);
            var tot = Windows(tl, from, end - from, end - from + 1);
            return (tot.Count > 0 ? tot[0].mbps : level, from);
        }

        /// <summary>Server più adatti da sondare: ultimo usato, poi Italia, poi paesi confinanti/vicini, poi il resto (al più max).</summary>
        public static int CountryRank(string name)
        {
            var n = (name ?? "").ToLowerInvariant();
            if (n.Contains("italy") || n.Contains("italia") || n.Contains("milan") || n.Contains("roma") || n.Contains("rome") || n.Contains("torino") || n.Contains("bologna") || n.Contains("napoli")) return 0;
            if (new[] { "switzerland", "svizzera", "austria", "slovenia", "san marino", "france", "francia", "germany", "germania", "croatia", "croazia", "monaco" }.Any(n.Contains)) return 1;
            if (new[] { "czech", "netherlands", "serbia", "hungary", "belgium", "luxembourg", "poland", "slovakia", "spain", "greece", "bosnia", "malta" }.Any(n.Contains)) return 2;
            if (new[] { "england", "united kingdom", "london", "ireland", "denmark", "sweden", "finland", "norway", "portugal", "romania", "bulgaria" }.Any(n.Contains)) return 3;
            return 9;
        }
    }

    /// <summary>
    /// Statistiche di ricezione UDP: pacchetti ricevuti, persi (rispetto agli inviati dichiarati dal mittente), fuori ordine, duplicati,
    /// jitter interarrivo RFC 3550 §6.4.1: D = (Rj - Ri) - (Sj - Si); J += (|D| - J) / 16. Orologi diversi non contano: si usano differenze.
    /// </summary>
    public sealed class UdpStats
    {
        private byte[] _seen = new byte[8192];   // bitmap dei numeri di sequenza (64 Mi pacchetti = 8 MB al massimo)
        private const uint MaxTracked = 64u * 1024 * 1024;
        private long _prevTransit; private bool _hasPrev; private uint _maxSeq; private bool _any;
        public long Received { get; private set; }
        public long Bytes { get; private set; }
        public long OutOfOrder { get; private set; }
        public long Duplicates { get; private set; }
        public double JitterUs { get; private set; }
        public double JitterMs => JitterUs / 1000.0;
        public uint MaxSeq => _maxSeq;

        public void Add(uint seq, long sendUs, long arriveUs, int size)
        {
            if (seq < MaxTracked)
            {
                var i = (int)(seq >> 3);
                if (i >= _seen.Length) Array.Resize(ref _seen, Math.Max(i + 1, Math.Min((int)(MaxTracked >> 3), _seen.Length * 2)));
                var bit = (byte)(1 << (int)(seq & 7));
                if ((_seen[i] & bit) != 0) { Duplicates++; return; }
                _seen[i] |= bit;
            }
            Received++; Bytes += Math.Max(0, size);
            if (_any && seq < _maxSeq) OutOfOrder++;
            if (!_any || seq > _maxSeq) _maxSeq = seq;
            _any = true;
            var transit = arriveUs - sendUs;
            if (_hasPrev) { var d = Math.Abs(transit - _prevTransit); JitterUs += (d - JitterUs) / 16.0; }
            _prevTransit = transit; _hasPrev = true;
        }

        /// <summary>Persi = inviati dichiarati - ricevuti (mai negativo). Se il mittente non lo dichiara: numero di sequenza massimo + 1.</summary>
        public long Lost(long sent) { var exp = sent > 0 ? sent : (_any ? _maxSeq + 1L : 0); return Math.Max(0, exp - Received); }
        public double LostPercent(long sent) { var exp = sent > 0 ? sent : (_any ? _maxSeq + 1L : 0); return exp <= 0 ? 0 : 100.0 * Lost(sent) / exp; }
    }

    /// <summary>
    /// Invio UDP a ritmo costante su un thread dedicato: un pacchetto alla volta appena è «dovuto» (cronometro ad alta risoluzione,
    /// attesa attiva breve), senza le raffiche che Task.Delay(1) produce su Windows (timer da ~15,6 ms) e che i ricevitori perdono.
    /// Recupero massimo 2 ms di ritardo: oltre si riparte senza raffica.
    /// </summary>
    public static class UdpPacer
    {
        public static void Run(double pps, Func<bool> stop, Action sendOne)
        {
            if (pps <= 0) return;
            var sw = System.Diagnostics.Stopwatch.StartNew(); double sent = 0; var maxLag = Math.Max(2, pps * 0.0004);   // alpha16.4: al massimo ~0,4 ms di ritardo recuperato in raffica (prima 2 ms ≈ 80 pacchetti a 500 Mbit/s: la coda del ricevitore, ~200 KB di default sul Pi, traboccava)
            while (!stop())
            {
                var due = sw.Elapsed.TotalSeconds * pps;
                if (due - sent > maxLag) sent = due - maxLag;
                if (sent < due) { sendOne(); sent++; continue; }
                var waitUs = (sent + 1 - due) / pps * 1e6;
                if (waitUs > 3000) System.Threading.Thread.Sleep(1); else System.Threading.Thread.SpinWait(20);   // alpha16.4: attesa attiva: Sleep(1) su Windows dura fino a ~15 ms e produce raffiche
            }
        }
    }
}
