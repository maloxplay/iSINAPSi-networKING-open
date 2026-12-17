// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// alpha13: grafico a colonne del ping (una colonna per campione) per speed test e test cavo: colore per soglia, linee
    /// minimo e media, fascia del jitter attorno alla media, picchi evidenziati, richieste perse segnate. Stesse soglie della
    /// tessera JITTER del tachimetro. SkiaSharp → PNG (interfaccia ed export, alta risoluzione con scale).
    /// </summary>
    public static class PingChart
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public static readonly SKColor Good = SKColor.Parse("#B0FF00"), Warn = SKColor.Parse("#F59E0B"), Bad = SKColor.Parse("#F87171");
        public static readonly SKColor GoodInk = SKColor.Parse("#3F6B00"), WarnInk = SKColor.Parse("#B45309"), BadInk = SKColor.Parse("#B91C1C");
        /// <summary>Soglie ping (ms): fino a 30 buono, fino a 100 discreto, oltre alto.</summary>
        public const double PingGood = 30, PingWarn = 100;
        /// <summary>Soglie jitter (ms): fino a 5 buono, fino a 30 discreto, oltre alto.</summary>
        public const double JitterGood = 5, JitterWarn = 30;
        public static SKColor PingColor(double ms, bool light = false)
        {
            var c = ms < 0 ? Bad : ms <= PingGood ? Good : ms <= PingWarn ? Warn : Bad;
            return light ? Ink(c) : c;
        }
        public static SKColor JitterColor(double ms, bool light = false)
        {
            var c = double.IsNaN(ms) || ms < 0 ? (light ? ChartExport.Dim : SpeedGauge.Dim) : ms <= JitterGood ? Good : ms <= JitterWarn ? Warn : Bad;
            return light && (c == Good || c == Warn || c == Bad) ? Ink(c) : c;
        }
        static SKColor Ink(SKColor c) => c == Good ? GoodInk : c == Warn ? WarnInk : c == Bad ? BadInk : c;
        public static string Hex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
        public static string Level(double ms, bool jitter) => ms < 0 || double.IsNaN(ms) ? "—" : jitter ? (ms <= JitterGood ? "buono" : ms <= JitterWarn ? "discreto" : "alto") : (ms <= PingGood ? "buono" : ms <= PingWarn ? "discreto" : "alto");

        /// <summary>Picchi: campioni oltre media + 2·jitter (almeno +20% della media) — indici.</summary>
        public static List<int> Peaks(IReadOnlyList<double> s)
        {
            var ok = s.Where(x => x >= 0).ToList(); if (ok.Count < 3) return new List<int>();
            double avg = ok.Average(), jit = ok.Zip(ok.Skip(1), (a, b) => Math.Abs(a - b)).Average();
            double thr = Math.Max(avg + 2 * jit, avg * 1.2);
            return Enumerable.Range(0, s.Count).Where(i => s[i] > thr).ToList();
        }

        private static SKTypeface? _sans, _bold;
        private static SKTypeface Face(bool bold)
        {
            SKTypeface Load(string n) { try { using var st = typeof(PingChart).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (st != null) return SKTypeface.FromStream(st); } catch { } return SKTypeface.Default; }
            return bold ? (_bold ??= Load("DejaVuSans-Bold")) : (_sans ??= Load("DejaVuSans"));
        }
        private static void T(SKCanvas c, string s, float x, float y, SKColor col, float size, bool bold = false, SKTextAlign a = SKTextAlign.Left)
        { using var f = new SKFont(Face(bold), size); using var p = new SKPaint { Color = col, IsAntialias = true }; ChartText.Draw(c, s, x, y, a, f, p); }

        /// <summary>Differenze fra campioni consecutivi ricevuti |ping_i − ping_i−1| (NaN dove manca il precedente o il campione è perso).</summary>
        public static List<double> Diffs(IReadOnlyList<double> s)
        {
            var d = new List<double>(); double prev = double.NaN;
            foreach (var v in s) { if (v < 0) { d.Add(double.NaN); continue; } d.Add(double.IsNaN(prev) ? double.NaN : Math.Abs(v - prev)); prev = v; }
            return d;
        }
        /// <summary>Jitter RFC 3550 (J += (|D| − J)/16) sui campioni ricevuti.</summary>
        public static double Rfc3550(IReadOnlyList<double> s)
        {
            double j = 0, prev = double.NaN; int n = 0;
            foreach (var v in s) { if (v < 0) continue; if (!double.IsNaN(prev)) { j += (Math.Abs(v - prev) - j) / 16; n++; } prev = v; }
            return n == 0 ? double.NaN : j;
        }
        /// <summary>Scala Y adattiva: se ci sono valori anomali (oltre 2,5 volte il 90° percentile) la scala si ferma prima e
        /// gli anomali sono disegnati tagliati in cima con l'indicatore ▲ e il valore. Restituisce (massimo scala, limitata).</summary>
        public static (double ymax, bool capped) Scale(IReadOnlyList<double> values, double floor)
        {
            var ok = values.Where(x => x >= 0 && !double.IsNaN(x)).OrderBy(x => x).ToList();
            if (ok.Count == 0) return (Nice(Math.Max(floor, 1)), false);
            double max = ok[^1], p90 = ok[(int)Math.Floor(0.9 * (ok.Count - 1))];
            if (ok.Count >= 5 && max > 2.5 * Math.Max(p90, 1)) return (Nice(Math.Max(p90 * 1.6, floor)), true);
            return (Nice(Math.Max(max * 1.15, floor)), false);
        }

        /// <summary>samples in ms (negativo = richiesta persa). light = sfondo chiaro per i PDF. capacity = numero di campioni
        /// previsti (le colonne si riempiono al loro posto durante il test); grow 0..1 = crescita animata dell'ultima colonna.</summary>
        public static byte[] Render(IReadOnlyList<double> samples, int w, int h, float scale = 2, bool light = false, string title = "Ping per campione", int capacity = 0, float grow = 1)
            => Bars(samples ?? Array.Empty<double>(), false, w, h, scale, light, title, capacity, grow);

        /// <summary>alpha14: grafico del jitter, una colonna per campione |ping_i − ping_i−1|, linea del jitter RFC 3550 progressivo.</summary>
        public static byte[] RenderJitter(IReadOnlyList<double> samples, int w, int h, float scale = 2, bool light = false, string title = "Jitter per campione", int capacity = 0, float grow = 1)
            => Bars(samples ?? Array.Empty<double>(), true, w, h, scale, light, title, capacity, grow);

        /// <summary>alpha14.2: colore della serie, nettamente diverso fra i due grafici e dalle lancette (lime/viola):
        /// ping = ciano #00E5FF, jitter = ambra #FFA000 (palette terminale iSINAPSi), su fondo nero e negli export.</summary>
        public static readonly SKColor PingSeries = SKColor.Parse("#00E5FF"), JitterSeries = SKColor.Parse("#FFA000");
        /// <summary>Varianti scure per le scritte sugli export a fondo chiaro (stessa tinta, leggibili sul bianco).</summary>
        public static readonly SKColor PingSeriesInk = SKColor.Parse("#0E7490"), JitterSeriesInk = SKColor.Parse("#B45309");
        public static SKColor Series(bool jitter) => jitter ? JitterSeries : PingSeries;
        private static float M(string s, float size, bool bold) { using var f = new SKFont(Face(bold), size); return f.MeasureText(s); }

        private static byte[] Bars(IReadOnlyList<double> samples, bool jitter, int w, int h, float scale, bool light, string title, int capacity, float grow)
        {
            using var bmp = new SKBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            using (var c = new SKCanvas(bmp))
            {
                c.Scale(scale);
                SKColor bg = light ? SKColors.White : SpeedGauge.Bg, fg = light ? SKColor.Parse("#0F172A") : SpeedGauge.Text, dim = light ? SKColor.Parse("#475569") : SpeedGauge.Dim, grid = light ? SKColor.Parse("#E2E8F0") : SpeedGauge.Track;
                SKColor ser = Series(jitter), ink = light ? (jitter ? JitterSeriesInk : PingSeriesInk) : ser;
                SKColor refLine = light ? SKColor.Parse("#334155") : SKColor.Parse("#F1F5F9");
                c.Clear(bg);
                var vals = jitter ? Diffs(samples) : samples.ToList();
                var ok = vals.Where(x => x >= 0 && !double.IsNaN(x)).ToList();
                double min = ok.Count > 0 ? ok.Min() : 0, avg = ok.Count > 0 ? ok.Average() : 0, max = ok.Count > 0 ? ok.Max() : 0;
                double jit = Rfc3550(samples);
                int lost = samples.Count(x => x < 0);
                double high = jitter ? JitterWarn : PingWarn;
                // alpha14.2: caratteri +2/+3 pt (prima 9-12,5)
                float fs = Math.Clamp(w / 44f, 11.5f, 15f), fsS = fs * 0.88f;
                string F(double v) => v.ToString(v < 10 ? "0.0" : "0", It);
                // titolo + legenda (sulla riga del titolo se c'è spazio, altrimenti su una riga sua)
                var legend = new List<(string text, SKColor col, int kind)> { (jitter ? "jitter |Δ| ms" : "ping ms", ink, 0), ("media", refLine, 1) };
                legend.Add(jitter ? ("RFC 3550", refLine, 2) : ("min", dim, 3));
                legend.Add(($"oltre {high:0} ms", Bad, 4));
                float sw = fsS * 1.5f, gap = fsS * 0.9f;
                float legW = legend.Sum(l => sw + 4 + M(l.text, fsS, l.kind == 0) + gap) - gap;
                float titleW = M(title, fs + 1, true);
                bool legOnTitle = 10 + titleW + 24 + legW <= w - 10;
                T(c, title, 10, fs + 6, fg, fs + 1, true);
                var sub = ok.Count == 0 ? (samples.Count == 0 ? "in attesa dei campioni" : "nessun valore") :
                    $"min {F(min)} · media {F(avg)} · max {F(max)} ms" + (jitter ? $" · RFC 3550 {(double.IsNaN(jit) ? "—" : F(jit))} ms" : $" · jitter {(double.IsNaN(jit) ? "—" : F(jit))} ms") + (lost > 0 && !jitter ? $" · {lost} perse" : "");
                float subSize = fsS; while (subSize > 8 && M(sub, subSize, false) > w - 20) subSize -= 0.5f;
                float subY = fs * 2 + 12;
                T(c, sub, 10, subY, dim, subSize);
                float legY = legOnTitle ? fs + 6 : subY + fs * 1.35f;
                {
                    float lx = legOnTitle ? w - 10 - legW : 10, ls = fsS;
                    if (!legOnTitle && legW > w - 20) ls = fsS * (w - 20) / legW; // finestra molto stretta: legenda ridotta, mai tagliata
                    float lsw = ls * 1.5f, lgap = ls * 0.9f;
                    foreach (var (text, col, kind) in legend)
                    {
                        float my = legY - ls * 0.32f;
                        switch (kind)
                        {
                            case 0: using (var sp = new SKPaint { Color = ser, IsAntialias = true }) c.DrawRoundRect(new SKRect(lx, my - ls * 0.45f, lx + lsw, my + ls * 0.45f), 2, 2, sp); break;
                            case 4: using (var sp = new SKPaint { Color = Bad, IsAntialias = true }) c.DrawRect(new SKRect(lx, my - 2, lx + lsw, my + 2), sp); break;
                            default:
                                using (var lp = new SKPaint { Color = col, StrokeWidth = kind == 2 ? 2.2f : 1.6f, IsAntialias = true, PathEffect = kind == 2 ? SKPathEffect.CreateDash(new[] { 5f, 3f }, 0) : kind == 3 ? SKPathEffect.CreateDash(new[] { 2f, 3f }, 0) : null })
                                    c.DrawLine(lx, my, lx + lsw, my, lp);
                                break;
                        }
                        T(c, text, lx + lsw + 4, legY, kind == 0 ? ink : fg, ls, kind == 0);
                        lx += lsw + 4 + M(text, ls, kind == 0) + lgap;
                    }
                }
                float top = (legOnTitle ? subY : legY) + fs * 0.9f + 8, bottom = h - fs - 10, right = w - 10;
                var (ymax, capped) = Scale(vals, jitter ? 5 : 10);
                string YL(double v) => v.ToString(v < 10 ? "0.#" : "0", It);
                float left = Math.Max(34, Enumerable.Range(0, 5).Max(k => M(YL(ymax * k / 4), fsS, false)) + 14);
                if (right - left < 40 || bottom - top < 30) goto done;
                float Y(double v) => (float)(bottom - (bottom - top) * Math.Min(v, ymax) / ymax);
                using (var gp = new SKPaint { Color = grid, StrokeWidth = 1, IsAntialias = true })
                    for (int k = 0; k <= 4; k++)
                    {
                        var v = ymax * k / 4; var y = Y(v); c.DrawLine(left, y, right, y, gp);
                        T(c, YL(v), left - 6, y + fsS * 0.35f, dim, fsS, false, SKTextAlign.Right);
                    }
                T(c, "ms", 4, top - 5, dim, fsS * 0.92f);
                if (capped)
                {
                    var capTxt = $"scala limitata a {ymax.ToString("0", It)} ms · ▲ = oltre la scala";
                    if (M(capTxt, fsS * 0.9f, false) > right - left - 30) capTxt = $"▲ = oltre {ymax.ToString("0", It)} ms";
                    T(c, capTxt, right, top - 5, Warn, fsS * 0.9f, false, SKTextAlign.Right);
                }
                // soglie (tratteggio tenue)
                foreach (var (thr, col) in jitter ? new[] { (JitterGood, Good), (JitterWarn, Warn) } : new[] { (PingGood, Good), (PingWarn, Warn) })
                    if (thr < ymax) { using var tp = new SKPaint { Color = col.WithAlpha(110), StrokeWidth = 1, IsAntialias = true, PathEffect = SKPathEffect.CreateDash(new[] { 2f, 4f }, 0) }; c.DrawLine(left, Y(thr), right, Y(thr), tp); }
                int n = Math.Max(1, Math.Max(capacity, samples.Count));
                float slot = (right - left) / n, bw = Math.Max(1.5f, slot * 0.68f);
                var peaks = jitter ? new HashSet<int>() : new HashSet<int>(Peaks(samples));
                for (int i = 0; i < vals.Count; i++)
                {
                    float x = left + i * slot + (slot - bw) / 2;
                    var v = vals[i]; float g = i == vals.Count - 1 ? Math.Clamp(grow, 0, 1) : 1;
                    if (!jitter && v < 0)
                    {
                        using var lp = new SKPaint { Color = Bad, StrokeWidth = 1.8f, IsAntialias = true };
                        float mx = x + bw / 2, my = bottom - 8; c.DrawLine(mx - 4, my - 4, mx + 4, my + 4, lp); c.DrawLine(mx - 4, my + 4, mx + 4, my - 4, lp);
                        continue;
                    }
                    if (double.IsNaN(v)) continue;
                    // colonna nel colore della serie; oltre la soglia alta una fascia rossa in cima
                    using var bp = new SKPaint { Color = ser, IsAntialias = true };
                    float yTop = bottom - (bottom - Y(v)) * g;
                    var rct = new SKRect(x, Math.Min(yTop, bottom - 1), x + bw, bottom);
                    float rr = Math.Min(2.5f, bw / 3);
                    c.DrawRoundRect(rct, rr, rr, bp);
                    if (light) { using var ol = new SKPaint { Color = SKColor.Parse("#0F172A").WithAlpha(70), Style = SKPaintStyle.Stroke, StrokeWidth = 0.8f, IsAntialias = true }; c.DrawRoundRect(rct, rr, rr, ol); }
                    if (v > high && g >= 1) { using var hp = new SKPaint { Color = Bad, IsAntialias = true }; c.DrawRect(new SKRect(x, rct.Top, x + bw, Math.Min(rct.Bottom, rct.Top + 4)), hp); }
                    if (v > ymax && g >= 1) // anomalo oltre la scala: segno di taglio e valore
                    {
                        using var cut = new SKPaint { Color = bg, StrokeWidth = 2, IsAntialias = true };
                        c.DrawLine(x - 1, top + 9, x + bw + 1, top + 5, cut); c.DrawLine(x - 1, top + 13, x + bw + 1, top + 9, cut);
                        var lab = "▲ " + v.ToString("0", It); float lw = M(lab, fsS, true) / 2;
                        T(c, lab, Math.Clamp(x + bw / 2, left + lw, right - lw), top + fsS * 0.1f + 2, fg, fsS, true, SKTextAlign.Center);
                    }
                    else if (peaks.Contains(i) && g >= 1)
                    {
                        using var pk = new SKPaint { Color = fg, Style = SKPaintStyle.Stroke, StrokeWidth = 1.4f, IsAntialias = true };
                        c.DrawRect(rct, pk);
                        var lab = "▲ " + v.ToString("0", It); float lw = M(lab, fsS, true) / 2;
                        T(c, lab, Math.Clamp(x + bw / 2, left + lw, right - lw), Math.Max(top + fsS, Y(v) - 4), fg, fsS, true, SKTextAlign.Center);
                    }
                }
                if (ok.Count > 0)
                {
                    if (jitter)
                    {
                        // jitter RFC 3550 progressivo (linea tratteggiata chiara, distinta dalle colonne ambra)
                        using var jl = new SKPaint { Color = refLine, StrokeWidth = 2.2f, IsAntialias = true, Style = SKPaintStyle.Stroke, PathEffect = SKPathEffect.CreateDash(new[] { 6f, 3f }, 0) };
                        var path = new SKPath(); double j = 0, prev = double.NaN; bool first = true;
                        for (int i = 0; i < samples.Count; i++)
                        {
                            var v = samples[i]; if (v < 0) continue;
                            if (!double.IsNaN(prev)) { j += (Math.Abs(v - prev) - j) / 16; float px = left + i * slot + slot / 2; if (first) { path.MoveTo(px, Y(j)); first = false; } else path.LineTo(px, Y(j)); }
                            prev = v;
                        }
                        c.DrawPath(path, jl); path.Dispose();
                        if (!double.IsNaN(jit)) T(c, "RFC 3550 " + F(jit), right - 2, Math.Max(top + fsS, Y(jit) - 5), refLine, fsS, true, SKTextAlign.Right);
                    }
                    else
                    {
                        using var mp = new SKPaint { Color = dim, StrokeWidth = 1.4f, IsAntialias = true, PathEffect = SKPathEffect.CreateDash(new[] { 2f, 3f }, 0) };
                        c.DrawLine(left, Y(min), right, Y(min), mp);
                        T(c, "min " + F(min), right - 2, Math.Min(bottom - 2, Y(min) + fsS * 1.05f), dim, fsS, false, SKTextAlign.Right);
                    }
                    using var ap = new SKPaint { Color = refLine, StrokeWidth = 1.6f, IsAntialias = true };
                    c.DrawLine(left, Y(avg), right, Y(avg), ap);
                    T(c, "media " + F(avg), left + 4, Math.Max(top + fsS, Y(avg) - 4), refLine, fsS, true);
                }
                float xl = M(n.ToString(It), fsS * 0.92f, false) + 10;
                int step = Math.Max(1, (int)Math.Ceiling(xl / slot)); if (step > 1) step = step <= 2 ? 2 : step <= 5 ? 5 : (int)Math.Ceiling(step / 5.0) * 5;
                for (int i = 0; i < n; i += step) T(c, (i + 1).ToString(It), left + i * slot + slot / 2, bottom + fs + 2, dim, fsS * 0.92f, false, SKTextAlign.Center);
                done:
                c.Flush();
            }
            using var img = SKImage.FromBitmap(bmp); using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray();
        }

        public static double Nice(double v)
        {
            if (v <= 0) return 1;
            var e = Math.Pow(10, Math.Floor(Math.Log10(v))); var m = v / e;
            return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 2.5 ? 2.5 : m <= 5 ? 5 : 10) * e;
        }
    }
}
