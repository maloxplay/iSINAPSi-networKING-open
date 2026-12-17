// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ISinapsiNetworking.Net;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// ANTEPRIMA (non integrata): grafici del «Collaudo cavi/link» più leggibili, con la stessa tavolozza del tachimetro
    /// (<see cref="ClusterGauge"/>): DOWNLOAD verde acido, UPLOAD viola, rosso per perdite/fuori soglia, bianco (scuro nel tema
    /// chiaro) per la taratura. Stesse firme di <see cref="CableCharts"/> (+ le altezze consigliate per gli stati vuoti).
    /// Costo: nessuna animazione, solo rettangoli/linee/path semplici, un solo pennello e un solo font riusati per grafico.
    /// </summary>
    public static class CableChartsV2
    {
        public sealed class Pal
        {
            public SKColor Bg, Plot, Grid, Text, Dim, Down, Up, Rest, Load, Lost, Cal, Warn, Band, OnDown, OnUp;
        }
        private static readonly Pal D = new Pal
        {
            Bg = SKColor.Parse("#0B1220"), Plot = SKColor.Parse("#0B1220"), Grid = SKColor.Parse("#1E293B"), Text = SKColor.Parse("#E2E8F0"), Dim = SKColor.Parse("#94A3B8"),
            Down = SKColor.Parse("#B0FF00"), Up = SKColor.Parse("#8B5CF6"), Rest = SKColor.Parse("#38BDF8"), Load = SKColor.Parse("#FB923C"), Lost = SKColor.Parse("#F87171"),
            Cal = SKColor.Parse("#F8FAFC"), Warn = SKColor.Parse("#F59E0B"), Band = SKColor.Parse("#111A2E"), OnDown = SKColor.Parse("#0B1220"), OnUp = SKColors.White,
        };
        private static readonly Pal Lt = new Pal
        {
            Bg = SKColors.White, Plot = SKColor.Parse("#FBFDF7"), Grid = SKColor.Parse("#E2E8F0"), Text = SKColor.Parse("#0F172A"), Dim = SKColor.Parse("#475569"),
            Down = SKColor.Parse("#4D7C0F"), Up = SKColor.Parse("#6D28D9"), Rest = SKColor.Parse("#0369A1"), Load = SKColor.Parse("#C2410C"), Lost = SKColor.Parse("#DC2626"),
            Cal = SKColor.Parse("#0F172A"), Warn = SKColor.Parse("#B45309"), Band = SKColor.Parse("#F1F5F9"), OnDown = SKColors.White, OnUp = SKColors.White,
        };
        private static Pal For(CableCharts.Theme t) => t == CableCharts.Light ? Lt : D;

        /// <summary>Solo anteprima/benchmark: salta la codifica PNG.</summary>
        public static bool BenchNoEncode;
        /// <summary>Altezza (px logici) dei pannelli senza dati: titolo + una riga, nessuno spazio sprecato.</summary>
        public const int EmptyH = 64;

        // ------------------------------------------------------------------ risorse riusate
        private static SKTypeface? _sans, _bold;
        private static SKTypeface Face(bool bold)
        {
            SKTypeface Load(string n)
            {
                try { using var s = typeof(CableChartsV2).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { }
                return SKTypeface.Default;
            }
            return bold ? (_bold ??= Load("DejaVuSans-Bold")) : (_sans ??= Load("DejaVuSans"));
        }
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string N(double v, string f = "0") => v.ToString(f, It);
        private static readonly SKPathEffect Dash = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0);
        private static readonly SKPathEffect DashS = SKPathEffect.CreateDash(new[] { 3f, 3f }, 0);
        private static SKColor A(SKColor c, byte a) => c.WithAlpha(a);
        private static SKColor Mix(SKColor a, SKColor b, float t) => new SKColor((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

        private sealed class Ctx : IDisposable
        {
            public readonly SKBitmap Bmp; public readonly SKCanvas C; public readonly Pal P; public readonly float W, H;
            public float L = 56, R = 16, Top = 34, B = 30;
            private readonly SKPaint _p = new SKPaint { IsAntialias = true };
            private readonly SKFont _f = new SKFont { Subpixel = true };
            public Ctx(int w, int h, Pal p, float scale)
            {
                Bmp = new SKBitmap((int)(w * scale), (int)(h * scale)); C = new SKCanvas(Bmp); C.Scale(scale); P = p; W = w; H = h; C.Clear(p.Bg);
            }
            public float PW => W - L - R; public float PH => H - Top - B;
            public SKPaint Fill(SKColor c) { _p.Style = SKPaintStyle.Fill; _p.Color = c; _p.PathEffect = null; return _p; }
            public SKPaint Stroke(SKColor c, float w = 1.5f, SKPathEffect? dash = null, SKStrokeCap cap = SKStrokeCap.Butt)
            { _p.Style = SKPaintStyle.Stroke; _p.Color = c; _p.StrokeWidth = w; _p.PathEffect = dash; _p.StrokeCap = cap; _p.StrokeJoin = SKStrokeJoin.Round; return _p; }
            public void Rect(float x, float y, float w, float h, SKColor c) => C.DrawRect(x, y, w, h, Fill(c));
            public void Line(float x1, float y1, float x2, float y2, SKColor c, float w = 1, SKPathEffect? dash = null) => C.DrawLine(x1, y1, x2, y2, Stroke(c, w, dash));
            public void Text(string s, float x, float y, SKColor c, float size = 11, bool bold = false, SKTextAlign a = SKTextAlign.Left, float maxW = 0)
            {
                if (string.IsNullOrEmpty(s)) return;
                _f.Typeface = Face(bold); _f.Size = ChartText.Size(size);
                if (maxW > 0) { var mw = _f.MeasureText(s); if (mw > maxW) _f.Size = Math.Max(6, _f.Size * maxW / mw); }
                ChartText.Draw(C, s, x, y, a, _f, Fill(c));
            }
            public float Measure(string s, float size = 11, bool bold = false) { _f.Typeface = Face(bold); _f.Size = ChartText.Size(size); return _f.MeasureText(s); }
            /// <summary>Titolo a sinistra; ritorna la x finale del titolo.</summary>
            public float Title(string s) { Text(s, 12, 20, P.Text, 13, true, SKTextAlign.Left, W - 24); return 12 + Measure(s, 13, true); }
            public void Frame(double yMax, double step, string unit)
            {
                int n = (int)Math.Round(yMax / step);
                string Lab(int i) => N(step * i, step < 1 ? "0.0" : "0");
                float need = 0; for (int i = 0; i <= n; i++) need = Math.Max(need, Measure(Lab(i), 10));
                L = Math.Max(L, need + 14);
                Rect(L, Top, PW, PH, P.Plot);
                for (int i = 0; i <= n; i++)
                {
                    var y = Top + PH - (float)(PH * i / n); Line(L, y, L + PW, y, P.Grid, 1);
                    Text(Lab(i), L - 6, y + 4, P.Dim, 10, false, SKTextAlign.Right);
                }
                if (unit.Length > 0) Text(unit, 8, Top - 9, P.Dim, 10, true);
            }
            public float Y(double v, double max) => Top + PH - (float)(Math.Clamp(v / max, 0, 1.02) * PH);
            public byte[] Png()
            {
                C.Flush();
                if (BenchNoEncode) return Array.Empty<byte>();   // solo per misurare il disegno senza codifica PNG
                using var pix = Bmp.PeekPixels();
                using var d = pix.Encode(SKPngEncoderOptions.Default);
                return d.ToArray();
            }
            public void Dispose() { _p.Dispose(); _f.Dispose(); C.Dispose(); Bmp.Dispose(); }
        }

        /// <summary>Scala automatica: il passo più piccolo (1-2-2,5-5 × 10^k) che dà al massimo 6 intervalli; con link noto non oltre il +15% del link.</summary>
        private static (double max, double step) Scale(double v, double cap = 0, int maxN = 6)
        {
            double want = Math.Max(1e-9, v) * 1.08; if (cap > 0) want = Math.Min(want, cap);
            for (double e = 1e-3; e < 1e9; e *= 10)
                foreach (var m in new[] { 1.0, 2.0, 2.5, 5.0 })
                {
                    var step = m * e; var n = Math.Ceiling(want / step - 1e-9);
                    if (n <= maxN) return (n * step, step);
                }
            return (want, want / 4);
        }

        // ------------------------------------------------------------------ dati
        private sealed class Seg
        {
            public string Label = ""; public List<double>? Up, Down; public bool Udp, Bidir; public double UpMbps, DownMbps;
            public int Len => Math.Max(Up?.Count ?? 0, Down?.Count ?? 0);
        }
        private static double AvgOr(double mbps, List<double>? v) => mbps > 0 ? mbps : v != null && v.Count > 0 ? v.Average() : 0;
        private static List<Seg> Segments(CableTestResult r)
        {
            var s = new List<Seg>();
            foreach (var p in r.Phases.ToList())
            {
                var per = p.PerSecond.ToList();
                if (p.Key == "bidir-down") { var last = s.LastOrDefault(x => x.Label == "↑↓ TCP"); if (last != null) { last.Down = per; last.DownMbps = AvgOr(p.Mbps, per); continue; } }
                var label = p.Key switch { "up" => "↑ TCP", "down" => "↓ TCP", "bidir-up" => "↑↓ TCP", "udp-up" => "↑ UDP", "udp-down" => "↓ UDP", _ => p.Key };
                s.Add(new Seg { Label = label, Udp = p.Udp, Bidir = p.Bidir, Up = p.Up ? per : null, Down = p.Up ? null : per, UpMbps = p.Up ? AvgOr(p.Mbps, per) : 0, DownMbps = p.Up ? 0 : AvgOr(p.Mbps, per) });
            }
            return s.Where(x => x.Len > 0 || x.Label.Length > 0).ToList();
        }
        private static bool HasSamples(CableTestResult r) => r.Phases.Any(p => p.PerSecond.Count > 0);
        internal static (List<(double t, double ms)> rest, List<(double t, double ms)> load) SplitPing(CableTestResult r)
        {
            var all = r.PingTimeline.ToList();
            // la timeline contiene prima i ping a riposo (anche ripetuti) poi quelli sotto carico: gli ultimi N, dove N = risposte di LoadPing
            int nLoad = Math.Min(all.Count, r.LoadPing?.Rtts.Count ?? 0);
            return (all.Take(all.Count - nLoad).ToList(), all.Skip(all.Count - nLoad).ToList());
        }
        private static bool HasPing(CableTestResult r) => r.PingTimeline.Any(p => p.ms >= 0);

        public static int ThroughputHeight(CableTestResult r, int def) => HasSamples(r) ? def : EmptyH;
        public static int LatencyHeight(CableTestResult r, int def) => HasPing(r) ? def : EmptyH;
        public static int HistogramHeight(CableTestResult r, int def) => HasPing(r) || HasSamples(r) ? def : EmptyH;
        public static int CompareHeight(CableTestResult r) => 34 + 36 * Math.Max(1, r.Phases.Count(p => p.Ran));

        private static byte[] Empty(Ctx x, string title, string msg)
        {
            x.Title(title);
            x.Text(msg, 12, x.H - 16, x.P.Dim, 11);
            return x.Png();
        }

        // ------------------------------------------------------------------ throughput per secondo
        public static byte[] Throughput(CableTestResult r, int w, int h, CableCharts.Theme theme, float scale = 2)
        {
            var P = For(theme); using var x = new Ctx(w, h, P, scale);
            var segs = Segments(r); var refM = CableCharts.Reference(r);
            if (!HasSamples(r)) return Empty(x, "Throughput per secondo", "nessun campione al secondo disponibile");
            var all = segs.SelectMany(s => (s.Up ?? new List<double>()).Concat(s.Down ?? new List<double>())).DefaultIfEmpty(0).Max();
            long link = r.Before?.SpeedMbps ?? 0;
            var (max, step) = Scale(Math.Max(refM, all), link > 0 ? link * 1.15 : 0);

            // titolo + legenda con campioni colorati (a destra, da destra a sinistra)
            float tx = x.Title("Throughput per secondo");
            float lx = w - 12; bool anyUdp = segs.Any(s => s.Udp);
            void Leg(string text, SKColor c, int kind)
            {
                float tw = x.Measure(text, 11); if (lx - tw - 22 < tx + 16) return;
                x.Text(text, lx, 20, P.Text, 11, false, SKTextAlign.Right); lx -= tw + 6;
                if (kind == 0) x.Rect(lx - 12, 11, 12, 10, c);
                else { x.Line(lx - 16, 16, lx, 16, c, 2.6f, DashS); }
                lx -= 22;
            }
            Leg("taratura", P.Cal, 1); if (anyUdp) Leg("UDP", P.Dim, 1); Leg("Upload", P.Up, 0); Leg("Download", P.Down, 0);

            // intestazione per fase: etichetta + media in Mbit/s (MB/s)
            bool anyBidir = segs.Any(s => s.Bidir && s.Up != null && s.Down != null);
            float lineH = ChartText.Size(11f) + 3; int lines = anyBidir ? 4 : 3;
            x.R = w >= 560 ? 112 : 16; x.Top = 30 + lines * lineH + 6; x.B = 22;
            x.Frame(max, step, "Mbit/s");
            int total = Math.Max(1, segs.Sum(s => Math.Max(s.Len, 1)));
            float sx = x.PW / total; float cx = x.L; int idx = 0;
            foreach (var s in segs)
            {
                var len = Math.Max(s.Len, 1); float bw = len * sx;
                if (idx++ % 2 == 1) x.Rect(cx, x.Top, bw, x.PH, P.Band);
                float mid = cx + bw / 2; float y0 = 30 + ChartText.Size(11f) - 2; float mw = bw - 8;
                x.Text(s.Label, mid, y0, P.Text, 11, true, SKTextAlign.Center, mw);
                string Both(double mb) => N(mb, "0.0") + " Mbit/s";
                if (s.Bidir && s.Up != null && s.Down != null)
                {
                    x.Text("↓ " + Both(s.DownMbps), mid, y0 + lineH, P.Down, 11, true, SKTextAlign.Center, mw);
                    x.Text("↑ " + Both(s.UpMbps), mid, y0 + 2 * lineH, P.Up, 11, true, SKTextAlign.Center, mw);
                    x.Text("(" + N(s.DownMbps / 8, "0.0") + " · " + N(s.UpMbps / 8, "0.0") + " MB/s)", mid, y0 + 3 * lineH, P.Dim, 10, false, SKTextAlign.Center, mw);
                }
                else
                {
                    bool up = s.Up != null && s.Down == null; var v = up ? s.UpMbps : s.DownMbps; var col = up ? P.Up : P.Down;
                    x.Text(Both(v), mid, y0 + lineH, col, 12, true, SKTextAlign.Center, mw);
                    x.Text("(" + N(v / 8, "0.0") + " MB/s)", mid, y0 + 2 * lineH, P.Dim, 10, false, SKTextAlign.Center, mw);
                }
                x.Text(s.Len + " s", mid, x.Top + x.PH + 15, P.Dim, 10, false, SKTextAlign.Center);
                void Series(List<double>? v, SKColor c)
                {
                    if (v == null || v.Count == 0) return;
                    using var path = new SKPath(); using var area = new SKPath();
                    for (int i = 0; i < v.Count; i++) { var px = cx + (i + 0.5f) * sx; var py = x.Y(v[i], max); if (i == 0) { path.MoveTo(px, py); area.MoveTo(px, x.Top + x.PH); area.LineTo(px, py); } else { path.LineTo(px, py); area.LineTo(px, py); } }
                    area.LineTo(cx + (v.Count - 0.5f) * sx, x.Top + x.PH); area.Close();
                    if (!s.Udp) x.C.DrawPath(area, x.Fill(A(c, 0x1C)));
                    x.C.DrawPath(path, x.Stroke(c, 3.2f, s.Udp ? Dash : null, SKStrokeCap.Round));
                    if (v.Count <= 16) for (int i = 0; i < v.Count; i++)
                        {
                            float px = cx + (i + 0.5f) * sx, py = x.Y(v[i], max);
                            if (s.Udp) { x.C.DrawCircle(px, py, 3.6f, x.Fill(P.Plot)); x.C.DrawCircle(px, py, 3.6f, x.Stroke(c, 2f)); }
                            else x.C.DrawCircle(px, py, 3.6f, x.Fill(c));
                        }
                }
                Series(s.Down, P.Down); Series(s.Up, P.Up);
                cx += bw;
            }
            // taratura (massimo pratico TCP) e soglia di conformità, etichettate a destra
            var thr = (r.Config.Thr ?? CableEvaluator.Current).OneWayRef;
            float yc = x.Y(refM, max), yt = x.Y(refM * thr / 100.0, max);
            x.Line(x.L, yc, x.L + x.PW, yc, P.Cal, 1.8f, Dash); x.Line(x.L, yt, x.L + x.PW, yt, P.Dim, 1.2f, DashS);
            if (w >= 560)
            {
                float gx = x.L + x.PW + 8, gw = x.R - 10;
                x.Text("taratura", gx, yc - 1, P.Cal, 10.5f, true, SKTextAlign.Left, gw);
                x.Text(N(refM) + " Mbit/s", gx, yc + 12, P.Cal, 10, false, SKTextAlign.Left, gw);
                x.Text("soglia " + N(thr) + "%", gx, Math.Max(yt + 4, yc + 28), P.Dim, 10, false, SKTextAlign.Left, gw);
            }
            else
            {
                x.Text("taratura " + N(refM), x.L + x.PW - 4, yc - 5, P.Cal, 10, true, SKTextAlign.Right);
                x.Text(N(thr) + "%", x.L + 4, yt - 4, P.Dim, 10);
            }
            return x.Png();
        }

        // ------------------------------------------------------------------ confronto con il riferimento
        public static byte[] Compare(CableTestResult r, int w, int h, CableCharts.Theme theme, float scale = 2)
        {
            var P = For(theme); using var x = new Ctx(w, h, P, scale);
            var ph = r.Phases.Where(p => p.Ran).ToList(); var refM = CableCharts.Reference(r);
            x.Title("Confronto con il riferimento");
            if (ph.Count == 0) return Empty(x, "Confronto con il riferimento", "nessuna fase completata");
            float valW = Math.Min(236, Math.Max(150, w * 0.27f));
            x.L = Math.Min(200, Math.Max(110, w * 0.215f)); x.R = valW + 12; x.Top = 34; x.B = 4;
            var max = Scale(Math.Max(refM, ph.Max(p => Math.Max(p.Mbps, p.TargetMbps))), 0, 4).max;
            float rowH = 36; var th = r.Config.Thr ?? CableEvaluator.Current;
            float tcpX = x.L + (float)(refM / max) * x.PW;
            // riferimento TCP: una sola linea chiara per tutte le righe, etichettata in alto
            x.Text("taratura " + N(refM) + " Mbit/s", Math.Min(tcpX, x.L + x.PW - 4), 26, P.Cal, 10.5f, true, tcpX > x.L + x.PW - 120 ? SKTextAlign.Right : SKTextAlign.Center);
            for (int i = 0; i < ph.Count; i++)
            {
                var p = ph[i]; float y = x.Top + i * rowH, by = y + 5, bh = rowH - 10;
                bool sec = p.Bidir; var target = p.Udp ? p.TargetMbps : refM; var ratio = target > 0 ? p.Mbps / target : 0;
                bool ok = ratio >= th.OneWayRef / 100.0 && (!p.Udp || p.LostPercent <= th.UdpLossOk);
                var dir = p.Up ? P.Up : P.Down; var on = p.Up ? P.OnUp : P.OnDown;
                var c = ok ? dir : ratio >= th.Warn / 100.0 ? P.Warn : P.Lost;
                var title = p.Title.Replace(" (server di test → questo host)", "").Replace(" (questo host → server di test)", "");
                x.Text(title, x.L - 10, y + rowH * 0.5f + (sec || p.Udp ? -2 : 5), P.Text, 11, !sec, SKTextAlign.Right, x.L - 16);
                if (sec) x.Text("secondaria", x.L - 10, y + rowH * 0.5f + 11, P.Dim, 9.5f, false, SKTextAlign.Right);
                else if (p.Udp) x.Text("UDP · impostati " + N(p.TargetMbps) + " Mbit/s", x.L - 10, y + rowH * 0.5f + 11, P.Dim, 9.5f, false, SKTextAlign.Right, x.L - 16);
                x.Rect(x.L, by, x.PW, bh, P.Band);
                float fw = Math.Max(2, (float)(p.Mbps / max) * x.PW); var fr = new SKRect(x.L, by, x.L + fw, by + bh);
                SKColor txt;
                if (p.Udp)
                {   // UDP: riempimento tenue + strisce oblique + bordo (distinto dalle barre TCP piene)
                    x.C.DrawRect(fr, x.Fill(A(c, 0x40)));
                    x.C.Save(); x.C.ClipRect(fr);
                    for (float sx = fr.Left - bh; sx < fr.Right; sx += 7) x.C.DrawLine(sx, fr.Bottom, sx + bh, fr.Top, x.Stroke(A(c, 0xB0), 2f));
                    x.C.Restore(); x.C.DrawRect(fr, x.Stroke(c, 2f)); txt = P.Text;
                }
                else if (sec)
                {   // prova secondaria: colore attenuato, nessun bordo
                    x.C.DrawRect(fr, x.Fill(Mix(P.Band, c, 0.42f))); txt = P.Text;
                }
                else { x.C.DrawRect(fr, x.Fill(c)); txt = ok ? on : P.OnDown; }
                // percentuale grande dentro la barra (a sinistra, sul riempimento)
                var pct = N(CableEvaluator.PctShown(ratio * 100)) + "%";
                if (fw > x.Measure(pct, 12.5f, true) + 14) x.Text(pct, x.L + 7, by + bh / 2 + 5, txt, 12.5f, true);
                else x.Text(pct, x.L + fw + 6, by + bh / 2 + 5, P.Text, 12.5f, true);
                // marcatore dell'impostato (UDP): tacca bianca piena
                if (p.Udp) { float ux = x.L + (float)(target / max) * x.PW; x.Rect(ux - 1.5f, by - 3, 3, bh + 6, P.Cal); }
                // valore reale a destra della barra
                float vx = x.L + x.PW + 12;
                x.Text(N(p.Mbps, "0.0") + " Mbit/s (" + N(p.Mbps / 8, "0.0") + " MB/s)", vx, y + rowH * 0.5f - 1, P.Text, 11, true, SKTextAlign.Left, valW - 4);
                string sub = p.Udp ? "persi " + N(p.LostPercent, "0.00") + "% · jitter " + N(p.JitterMs, "0.000") + " ms" : ratio * 100 > 100 ? "pari alla taratura" : "della taratura";
                if (p.Udp && p.JitterMs <= 0) sub = "persi " + N(p.LostPercent, "0.00") + "%";
                x.Text(sub, vx, y + rowH * 0.5f + 12, p.Udp && p.LostPercent > th.UdpLossOk ? P.Lost : P.Dim, 9.5f, false, SKTextAlign.Left, valW - 4);
            }
            x.Line(tcpX, x.Top - 4, tcpX, x.Top + ph.Count * rowH, P.Cal, 1.8f, Dash);
            return x.Png();
        }

        // ------------------------------------------------------------------ latenza e jitter
        private static (double med, double jit, double mn, double mx) Stat(List<(double t, double ms)> s)
        {
            var ps = new PingStats { Rtts = s.Select(p => p.ms).ToList() };
            return (ps.Median, ps.Jitter, ps.Min, ps.Max);
        }
        public static byte[] Latency(CableTestResult r, int w, int h, CableCharts.Theme theme, float scale = 2)
        {
            var P = For(theme); using var x = new Ctx(w, h, P, scale);
            var (rest, load) = SplitPing(r);
            if (!HasPing(r)) return Empty(x, "Latenza e jitter", r.PingTimeline.Count == 0 ? "nessun ping eseguito" : "nessuna risposta al ping (" + r.PingTimeline.Count + " persi)");
            var okAll = r.PingTimeline.Where(p => p.ms >= 0).Select(p => p.ms).OrderBy(v => v).ToList();
            var p98 = okAll[(int)Math.Min(okAll.Count - 1, okAll.Count * 0.98)];
            int lost = r.PingTimeline.Count(p => p.ms < 0);
            x.Title("Latenza e jitter");
            if (lost > 0) x.Text("persi " + lost + "/" + r.PingTimeline.Count, w - 12, 20, P.Lost, 11, true, SKTextAlign.Right);
            else x.Text("persi 0/" + r.PingTimeline.Count, w - 12, 20, P.Dim, 11, false, SKTextAlign.Right);
            // legenda con mediana e jitter per serie (a capo se non c'è spazio)
            float lx = 12, ly0 = 42; int legRows = 1;
            void Leg(string name, SKColor c, List<(double t, double ms)> s)
            {
                if (s.All(p => p.ms < 0)) return;
                var st = Stat(s);
                var tt = "  mediana " + N(st.med, "0.00") + " · jitter " + N(st.jit, "0.00") + " ms"; float need = 14 + x.Measure(name, 11, true) + x.Measure(tt, 10.5f) + 6;
                if (lx > 12 && lx + need > w - 12) { lx = 12; ly0 += 17; legRows++; }
                x.C.DrawCircle(lx + 5, ly0 - 4, 4.5f, x.Fill(c)); x.Text(name, lx + 14, ly0, c, 11, true);
                lx += 14 + x.Measure(name, 11, true); x.Text(tt, lx, ly0, P.Dim, 10.5f); lx += x.Measure(tt, 10.5f) + 18;
            }
            Leg("a riposo", P.Rest, rest); Leg("sotto carico", P.Load, load);
            x.Top = 30 + legRows * 17 + 12; x.R = w >= 330 ? 70 : 16; x.B = 32;
            var (max, step) = Scale(Math.Max(0.5, p98), 0, 5);
            x.Frame(max, step, "ms");
            double t0 = r.PingTimeline.Min(p => p.t), t1 = Math.Max(t0 + 1, r.PingTimeline.Max(p => p.t));
            float X(double tt) => x.L + (float)((tt - t0) / (t1 - t0)) * x.PW;
            if (load.Count > 0) { float a = X(load.First().t) - 4, b = X(load.Last().t) + 4; x.Rect(Math.Max(x.L, a), x.Top, Math.Min(x.L + x.PW, b) - Math.Max(x.L, a), x.PH, P.Band); }
            foreach (var p in r.PingTimeline.Where(p => p.ms < 0)) { x.Rect(X(p.t) - 1, x.Top + x.PH - 14, 2.5f, 14, P.Lost); x.C.DrawCircle(X(p.t), x.Top + x.PH - 17, 2.5f, x.Fill(P.Lost)); }
            float lastLabel = -1000;
            void Series(List<(double t, double ms)> s, SKColor c)
            {
                var ok = s.Where(p => p.ms >= 0).ToList(); if (ok.Count == 0) return;
                using var path = new SKPath(); for (int i = 0; i < ok.Count; i++) { var px = X(ok[i].t); var py = x.Y(ok[i].ms, max); if (i == 0) path.MoveTo(px, py); else path.LineTo(px, py); }
                x.C.DrawPath(path, x.Stroke(A(c, 0x90), 1.4f));
                foreach (var p in ok) x.C.DrawCircle(X(p.t), x.Y(p.ms, max), ok.Count > 120 ? 2.4f : 3.2f, x.Fill(c));
                var med = Stat(s).med; float ym = x.Y(med, max);
                x.Line(x.L, ym, x.L + x.PW, ym, c, 1.6f, Dash);
                float ly = ym; if (ly - lastLabel < 26) ly = lastLabel + 26; lastLabel = ly;
                if (x.R > 40) { x.Text("mediana", x.L + x.PW + 6, ly - 1, c, 9.5f, false, SKTextAlign.Left, x.R - 8); x.Text(N(med, "0.00") + " ms", x.L + x.PW + 6, ly + 11, c, 10.5f, true, SKTextAlign.Left, x.R - 8); }
                else x.Text(N(med, "0.00") + " ms", x.L + x.PW - 4, ym - 4, c, 10, true, SKTextAlign.Right);
            }
            // dalla mediana più alta (y minore) alla più bassa, così le etichette si scaglionano verso il basso
            foreach (var (s, c) in new[] { (rest, P.Rest), (load, P.Load) }.OrderByDescending(a => a.Item1.Where(p => p.ms >= 0).DefaultIfEmpty((0, 0)).Average(p => p.ms))) Series(s, c);
            // asse x: secondi
            { var ts = Scale(t1 - t0, 0, 5).step; for (double tv = 0; tv <= t1 - t0 + 1e-6; tv += ts) x.Text(N(tv), x.L + (float)(tv / (t1 - t0)) * x.PW, x.Top + x.PH + 14, P.Dim, 10, false, tv == 0 ? SKTextAlign.Left : SKTextAlign.Center); }
            x.Text("tempo dalla partenza (s)", x.L + x.PW / 2, x.Top + x.PH + 27, P.Dim, 9.5f, false, SKTextAlign.Center);
            return x.Png();
        }

        // ------------------------------------------------------------------ istogramma
        public static byte[] Histogram(CableTestResult r, int w, int h, CableCharts.Theme theme, float scale = 2)
        {
            var P = For(theme); using var x = new Ctx(w, h, P, scale);
            bool lat = HasPing(r);
            if (!lat && !HasSamples(r)) return Empty(x, "Istogramma della latenza", "nessun campione");
            const int bins = 24;
            x.Top = 52; x.B = 32; x.R = 16; int hRows = 1;
            if (lat)
            {
                var (rest, load) = SplitPing(r);
                var ok = r.PingTimeline.Where(p => p.ms >= 0).Select(p => p.ms).OrderBy(v => v).ToList();
                var hi = Scale(Math.Max(0.5, ok[(int)Math.Min(ok.Count - 1, ok.Count * 0.98)] * 1.1), 0, 5).max;
                var cr = new int[bins]; var cl = new int[bins];
                foreach (var p in rest.Where(p => p.ms >= 0)) cr[Math.Clamp((int)(p.ms / hi * bins), 0, bins - 1)]++;
                foreach (var p in load.Where(p => p.ms >= 0)) cl[Math.Clamp((int)(p.ms / hi * bins), 0, bins - 1)]++;
                x.Title("Istogramma della latenza");
                x.Text(ok.Count + " risposte", w - 12, 20, P.Dim, 11, false, SKTextAlign.Right);
                float lx = 12, ly0 = 42;
                void Leg(string n, SKColor c, List<(double t, double ms)> s)
                {
                    int k = s.Count(p => p.ms >= 0); if (k == 0) return; var med = Stat(s).med;
                    var tt = "  " + k + " risp. · mediana " + N(med, "0.00") + " ms"; float need = 16 + x.Measure(n, 11, true) + x.Measure(tt, 10.5f) + 6;
                    if (lx > 12 && lx + need > w - 12) { lx = 12; ly0 += 17; hRows++; }
                    x.Rect(lx, ly0 - 11, 11, 11, c); x.Text(n, lx + 16, ly0, c, 11, true); lx += 16 + x.Measure(n, 11, true);
                    x.Text(tt, lx, ly0, P.Dim, 10.5f); lx += x.Measure(tt, 10.5f) + 18;
                }
                Leg("a riposo", P.Rest, rest); Leg("sotto carico", P.Load, load); x.Top = 30 + hRows * 17 + 12;
                int cmax = Math.Max(1, Math.Max(cr.Max(), cl.Max()));
                var (ym, ys) = Scale(cmax, 0, 5); if (ys < 1) { ys = 1; ym = Math.Ceiling(cmax / 1.0); }
                x.Frame(ym, ys, "n. risposte");
                float bw = x.PW / bins;
                for (int i = 0; i < bins; i++)
                {
                    if (cr[i] > 0) { float y = x.Y(cr[i], ym); x.Rect(x.L + i * bw + 1.5f, y, (bw - 3) / 2, x.Top + x.PH - y, P.Rest); }
                    if (cl[i] > 0) { float y = x.Y(cl[i], ym); x.Rect(x.L + i * bw + 1.5f + (bw - 3) / 2, y, (bw - 3) / 2, x.Top + x.PH - y, P.Load); }
                }
                float lastX = -1e6f; int row = 0;
                foreach (var (s, c, n) in new[] { (rest, P.Rest, "rip."), (load, P.Load, "car.") })
                {
                    if (!s.Any(p => p.ms >= 0)) continue; var med = Stat(s).med; float mx = x.L + (float)(med / hi) * x.PW;
                    x.Line(mx, x.Top, mx, x.Top + x.PH, c, 1.8f, Dash);
                    var lab = N(med, "0.00") + " ms"; bool right = mx + x.Measure(lab, 10.5f, true) + 8 < x.L + x.PW;
                    if (Math.Abs(mx - lastX) < 70) row++; else row = 0; lastX = mx;
                    x.Text(lab, right ? mx + 4 : mx - 4, x.Top + 13 + row * 14, c, 10.5f, true, right ? SKTextAlign.Left : SKTextAlign.Right);
                }
                for (int i = 0; i <= 4; i++) x.Text(N(hi * i / 4, hi < 10 ? "0.0" : "0"), x.L + x.PW * i / 4, x.Top + x.PH + 14, P.Dim, 10, false, i == 0 ? SKTextAlign.Left : i == 4 ? SKTextAlign.Right : SKTextAlign.Center);
                x.Text("latenza (ms)", x.L + x.PW / 2, x.Top + x.PH + 27, P.Dim, 9.5f, false, SKTextAlign.Center);
            }
            else
            {   // senza ping: campioni TCP al secondo, download verde e upload viola
                var dn = r.Phases.Where(p => !p.Udp && !p.Up).SelectMany(p => p.PerSecond).ToList(); var up = r.Phases.Where(p => !p.Udp && p.Up).SelectMany(p => p.PerSecond).ToList();
                var refM = CableCharts.Reference(r); var hi = Scale(Math.Max(refM, dn.Concat(up).DefaultIfEmpty(0).Max()), 0, 6).max;
                var cd = new int[bins]; var cu = new int[bins];
                foreach (var v in dn) cd[Math.Clamp((int)(v / hi * bins), 0, bins - 1)]++; foreach (var v in up) cu[Math.Clamp((int)(v / hi * bins), 0, bins - 1)]++;
                x.Title("Campioni TCP al secondo"); x.Top = 59; x.Text((dn.Count + up.Count) + " campioni", w - 12, 20, P.Dim, 11, false, SKTextAlign.Right);
                float lx = 12;
                foreach (var (n, c) in new[] { ("Download", P.Down), ("Upload", P.Up) }) { x.Rect(lx, 31, 11, 11, c); x.Text(n, lx + 16, 42, c, 11, true); lx += 16 + x.Measure(n, 11, true) + 18; }
                int cmax = Math.Max(1, Math.Max(cd.Max(), cu.Max())); var (ym, ys) = Scale(cmax, 0, 5); if (ys < 1) { ys = 1; ym = cmax; }
                x.Frame(ym, ys, "n."); float bw = x.PW / bins;
                for (int i = 0; i < bins; i++)
                {
                    if (cd[i] > 0) { float y = x.Y(cd[i], ym); x.Rect(x.L + i * bw + 1.5f, y, (bw - 3) / 2, x.Top + x.PH - y, P.Down); }
                    if (cu[i] > 0) { float y = x.Y(cu[i], ym); x.Rect(x.L + i * bw + 1.5f + (bw - 3) / 2, y, (bw - 3) / 2, x.Top + x.PH - y, P.Up); }
                }
                float rx = x.L + (float)(refM / hi) * x.PW; x.Line(rx, x.Top, rx, x.Top + x.PH, P.Cal, 1.8f, Dash); x.Text("taratura " + N(refM), rx - 5, x.Top + 13, P.Cal, 10.5f, true, SKTextAlign.Right);
                for (int i = 0; i <= 4; i++) x.Text(N(hi * i / 4), x.L + x.PW * i / 4, x.Top + x.PH + 14, P.Dim, 10, false, i == 0 ? SKTextAlign.Left : i == 4 ? SKTextAlign.Right : SKTextAlign.Center);
                x.Text("Mbit/s", x.L + x.PW / 2, x.Top + x.PH + 27, P.Dim, 9.5f, false, SKTextAlign.Center);
            }
            return x.Png();
        }
    }
}
