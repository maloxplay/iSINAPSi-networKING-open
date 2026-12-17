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
    /// Grafici del «Collaudo cavi/link» disegnati con SkiaSharp (MIT, già incluso con Avalonia) in PNG: gli stessi per l'interfaccia
    /// (tema scuro), l'HTML e il PDF (tema chiaro). Throughput per secondo (upload e download) con il riferimento a 1 Gbit/s, latenza
    /// e jitter nel tempo, istogramma dei campioni, confronto con il riferimento per fase.
    /// </summary>
    public static class CableCharts
    {
        public sealed class Theme
        {
            public SKColor Bg, Plot, Grid, Text, Dim, Up, Down, Ping, Lost, Ref, Band;
        }
        public static readonly Theme Dark = new Theme { Bg = SKColor.Parse("#0B1220"), Plot = SKColor.Parse("#0B1220"), Grid = SKColor.Parse("#1E293B"), Text = SKColor.Parse("#E2E8F0"), Dim = SKColor.Parse("#94A3B8"),
            Up = SKColor.Parse("#B0FF00"), Down = SKColor.Parse("#A78BFA"), Ping = SKColor.Parse("#38BDF8"), Lost = SKColor.Parse("#F87171"), Ref = SKColor.Parse("#F59E0B"), Band = SKColor.Parse("#111A2E") };
        public static readonly Theme Light = new Theme { Bg = SKColors.White, Plot = SKColor.Parse("#FBFDF7"), Grid = SKColor.Parse("#E2E8F0"), Text = SKColor.Parse("#0F172A"), Dim = SKColor.Parse("#475569"),
            Up = SKColor.Parse("#4D7C0F"), Down = SKColor.Parse("#6D28D9"), Ping = SKColor.Parse("#0369A1"), Lost = SKColor.Parse("#DC2626"), Ref = SKColor.Parse("#B45309"), Band = SKColor.Parse("#F1F5F9") };

        private static SKTypeface? _sans, _bold;
        private static SKTypeface Face(bool bold)
        {
            SKTypeface Load(string n)
            {
                try { using var s = typeof(CableCharts).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { }
                return SKTypeface.Default;
            }
            return bold ? (_bold ??= Load("DejaVuSans-Bold")) : (_sans ??= Load("DejaVuSans"));
        }
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string N(double v, string f = "0") => v.ToString(f, It);

        private sealed class Ctx : IDisposable
        {
            public SKBitmap Bmp; public SKCanvas C; public Theme T; public float W, H;
            public float L = 58, R = 16, Top = 34, B = 34;
            public Ctx(int w, int h, Theme t, float scale)
            {
                Bmp = new SKBitmap((int)(w * scale), (int)(h * scale)); C = new SKCanvas(Bmp); C.Scale(scale); T = t; W = w; H = h;
                C.Clear(t.Bg);
            }
            public float PW => W - L - R; public float PH => H - Top - B;
            public SKPaint Stroke(SKColor c, float w = 1.5f, bool dash = false) => new SKPaint { Color = c, StrokeWidth = w, IsAntialias = true, Style = SKPaintStyle.Stroke, PathEffect = dash ? SKPathEffect.CreateDash(new[] { 6f, 4f }, 0) : null };
            public SKPaint Fill(SKColor c) => new SKPaint { Color = c, IsAntialias = true, Style = SKPaintStyle.Fill };
            public void Text(string s, float x, float y, SKColor c, float size = 11, bool bold = false, SKTextAlign a = SKTextAlign.Left, float maxW = 0)
            {
                using var f = new SKFont(Face(bold), ChartText.Size(size)); using var p = Fill(c);
                if (maxW > 0) { var mw = f.MeasureText(s); if (mw > maxW) f.Size = Math.Max(6, f.Size * maxW / mw); }
                ChartText.Draw(C, s, x, y, a, f, p);
            }
            public float Measure(string s, float size = 11, bool bold = false) { using var f = new SKFont(Face(bold), ChartText.Size(size)); return f.MeasureText(s); }
            public void Title(string s, string? sub = null)
            {
                // alpha14.2: titolo dal margine (non dall'asse, che nel confronto è molto rientrato); sottotitolo a destra solo se c'è spazio
                float tx = L > 80 ? 12 : L, tw = Measure(s, 13, true);
                Text(s, tx, 20, T.Text, 13, true, SKTextAlign.Left, W - tx - 8);
                if (sub != null)
                {
                    float sw = Measure(sub, 10.5f);
                    if (tx + tw + 16 + sw <= W - R) Text(sub, W - R, 20, T.Dim, 10.5f, false, SKTextAlign.Right);
                    else { Text(sub, W - R, 20 + ChartText.Size(13f) + 2, T.Dim, 10.5f, false, SKTextAlign.Right, W - R - tx); Top = Math.Max(Top, 20 + ChartText.Size(13f) * 2 + 8); }
                }
            }
            public void Frame(double yMax, string unit, int ticks = 4)
            {
                // alpha14.2: margine sinistro misurato sulle etichette (caratteri più grandi); unità sopra l'asse, mai tagliata
                string Lab(int i) => N(yMax * i / ticks, yMax < 10 ? "0.0" : "0");
                float need = 0; for (int i = 0; i <= ticks; i++) need = Math.Max(need, Measure(Lab(i), 10));
                L = Math.Max(L, need + 14);
                using (var bg = Fill(T.Plot)) C.DrawRect(L, Top, PW, PH, bg);
                using var g = Stroke(T.Grid, 1);
                for (int i = 0; i <= ticks; i++)
                {
                    var y = Top + PH - PH * i / ticks; C.DrawLine(L, y, L + PW, y, g);
                    Text(Lab(i), L - 6, y + 4, T.Dim, 10, false, SKTextAlign.Right);
                }
                if (unit.Length > 0) Text(unit, 6, Top - 5, T.Dim, 9.5f);
            }
            public float Y(double v, double max) => Top + PH - (float)(Math.Clamp(v / max, 0, 1.02) * PH);
            public byte[] Png() { C.Flush(); using var img = SKImage.FromBitmap(Bmp); using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray(); }
            public void Dispose() { C.Dispose(); Bmp.Dispose(); }
        }

        private static double NiceMax(double v)
        {
            if (v <= 0) return 1;
            var e = Math.Pow(10, Math.Floor(Math.Log10(v))); var m = v / e;
            return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 2.5 ? 2.5 : m <= 5 ? 5 : 10) * e;
        }

        private sealed class Seg { public string Label = ""; public List<double>? Up, Down; public bool Udp; public int Len => Math.Max(Up?.Count ?? 0, Down?.Count ?? 0); }

        private static List<Seg> Segments(CableTestResult r)
        {
            var s = new List<Seg>();
            foreach (var p in r.Phases.ToList())
            {
                var per = p.PerSecond.ToList();
                if (p.Key == "bidir-down") { var last = s.LastOrDefault(x => x.Label == "↑↓ TCP"); if (last != null) { last.Down = per; continue; } }
                var label = p.Key switch { "up" => "↑ TCP", "down" => "↓ TCP", "bidir-up" => "↑↓ TCP", "udp-up" => "↑ UDP", "udp-down" => "↓ UDP", _ => p.Key };
                s.Add(new Seg { Label = label, Udp = p.Udp, Up = p.Up ? per : null, Down = p.Up ? null : per });
            }
            return s.Where(x => x.Len > 0 || x.Label.Length > 0).ToList();
        }

        public static double Reference(CableTestResult r)
        {
            if (r.ReferenceTcpMbps > 0) return r.ReferenceTcpMbps;
            var neg = r.Before?.SpeedMbps ?? 0; return CableEvaluator.TcpReference(neg > 0 ? neg : CableEvaluator.ExpectedLinkMbps(r.Config));
        }

        /// <summary>Throughput per secondo, fase per fase (upload e download), con il massimo pratico TCP e la soglia di conformità.</summary>
        public static byte[] Throughput(CableTestResult r, int w, int h, Theme t, float scale = 2)
        {
            using var x = new Ctx(w, h, t, scale);
            var segs = Segments(r); var refM = Reference(r);
            var all = segs.SelectMany(s => (s.Up ?? new List<double>()).Concat(s.Down ?? new List<double>())).DefaultIfEmpty(0).Max();
            var max = NiceMax(Math.Max(refM * 1.08, all * 1.05));
            x.Title("Throughput per secondo", "↑ upload   ↓ download   Mbit/s");
            x.Frame(max, "Mbit/s");
            int total = Math.Max(1, segs.Sum(s => Math.Max(s.Len, 1)));
            float sx = x.PW / total; float cx = x.L; int idx = 0;
            foreach (var s in segs)
            {
                var len = Math.Max(s.Len, 1);
                if (idx++ % 2 == 1) using (var b = x.Fill(t.Band)) x.C.DrawRect(cx, x.Top, len * sx, x.PH, b);
                x.Text(s.Label, cx + len * sx / 2, x.Top + x.PH + 14, t.Dim, 10, false, SKTextAlign.Center);
                void Line(List<double>? v, SKColor c)
                {
                    if (v == null || v.Count == 0) return;
                    using var p = x.Stroke(c, 2.2f); using var path = new SKPath();
                    for (int i = 0; i < v.Count; i++) { var px = cx + (i + 0.5f) * sx; var py = x.Y(v[i], max); if (i == 0) path.MoveTo(px, py); else path.LineTo(px, py); }
                    x.C.DrawPath(path, p);
                    using var dot = x.Fill(c); foreach (var (val, i) in v.Select((val, i) => (val, i))) x.C.DrawCircle(cx + (i + 0.5f) * sx, x.Y(val, max), 2.4f, dot);
                }
                Line(s.Up, t.Up); Line(s.Down, t.Down);
                cx += len * sx;
            }
            using (var rp = x.Stroke(t.Ref, 1.3f, true)) { var y = x.Y(refM, max); x.C.DrawLine(x.L, y, x.L + x.PW, y, rp); x.Text("massimo pratico TCP " + N(refM) + " Mbit/s", x.L + x.PW - 4, y - 4, t.Ref, 9.5f, false, SKTextAlign.Right); }
            using (var rp = x.Stroke(t.Dim, 1f, true)) { var thr = (r.Config.Thr ?? CableEvaluator.Current).OneWayRef; var y = x.Y(refM * thr / 100.0, max); x.C.DrawLine(x.L, y, x.L + x.PW, y, rp); x.Text(thr.ToString("0") + "%", x.L + 4, y - 4, t.Dim, 9.5f); }
            if (segs.Count == 0) x.Text("nessun campione", x.L + x.PW / 2, x.Top + x.PH / 2, t.Dim, 12, false, SKTextAlign.Center);
            return x.Png();
        }

        /// <summary>Latenza (ping) nel tempo con le risposte perse in rosso e il jitter (differenza fra risposte consecutive).</summary>
        public static byte[] Latency(CableTestResult r, int w, int h, Theme t, float scale = 2)
        {
            using var x = new Ctx(w, h, t, scale);
            var pts = r.PingTimeline.ToList();
            var ok = pts.Where(p => p.ms >= 0).Select(p => p.ms).OrderBy(v => v).ToList();
            var p95 = ok.Count == 0 ? 1 : ok[(int)Math.Min(ok.Count - 1, ok.Count * 0.98)];
            var max = NiceMax(Math.Max(1, p95 * 1.4));
            var all = new PingStats { Rtts = pts.Select(p => p.ms).ToList() };
            x.Title("Latenza e jitter", ok.Count > 0 ? $"mediana {N(all.Median, "0.00")} ms · jitter {N(all.Jitter, "0.00")} ms · persi {all.Sent - all.Received}/{all.Sent}" : "nessuna risposta");
            x.Frame(max, "ms");
            if (pts.Count == 0) { x.Text("nessun ping", x.L + x.PW / 2, x.Top + x.PH / 2, t.Dim, 12, false, SKTextAlign.Center); return x.Png(); }
            double t0 = pts.Min(p => p.t), t1 = Math.Max(t0 + 1, pts.Max(p => p.t));
            float X(double tt) => x.L + (float)((tt - t0) / (t1 - t0)) * x.PW;
            using (var lost = x.Fill(t.Lost)) foreach (var p in pts.Where(p => p.ms < 0)) x.C.DrawRect(X(p.t) - 1, x.Top, 2.5f, x.PH, lost);
            using (var pj = x.Stroke(t.Ref, 1.2f)) using (var path = new SKPath())
            {
                double? prev = null; bool first = true;
                foreach (var p in pts) { if (p.ms < 0) continue; if (prev != null) { var jy = x.Y(Math.Abs(p.ms - prev.Value), max); if (first) { path.MoveTo(X(p.t), jy); first = false; } else path.LineTo(X(p.t), jy); } prev = p.ms; }
                x.C.DrawPath(path, pj);
            }
            using (var dot = x.Fill(t.Ping)) foreach (var p in pts.Where(p => p.ms >= 0)) x.C.DrawCircle(X(p.t), x.Y(p.ms, max), 2.2f, dot);
            { float lx = x.L + 6; foreach (var (lt, lc) in new[] { ("● RTT", t.Ping), ("— jitter", t.Ref), ("▮ perso", t.Lost) }) { x.Text(lt, lx, x.Top + 16, lc, 10); lx += x.Measure(lt, 10) + 14; } }
            x.Text(N(t1 - t0) + " s", x.L + x.PW, x.Top + x.PH + 14, t.Dim, 10, false, SKTextAlign.Right); x.Text("0 s", x.L, x.Top + x.PH + 14, t.Dim, 10);
            return x.Png();
        }

        /// <summary>Istogramma: campioni al secondo del TCP (o RTT del ping in «Solo link»).</summary>
        public static byte[] Histogram(CableTestResult r, int w, int h, Theme t, float scale = 2)
        {
            using var x = new Ctx(w, h, t, scale);
            bool rtt = r.LinkOnly || !r.Phases.Any(p => !p.Udp && p.PerSecond.Count > 0);
            List<double> v; double lo, hi; int bins = 20; string unit;
            if (!rtt)
            {
                v = r.Phases.Where(p => !p.Udp).SelectMany(p => p.PerSecond).ToList();
                hi = NiceMax(Math.Max(Reference(r) * 1.06, v.DefaultIfEmpty(0).Max())); lo = 0; unit = "Mbit/s";
                x.Title("Istogramma dei campioni TCP al secondo", $"{v.Count} campioni");
            }
            else
            {
                v = r.PingTimeline.Where(p => p.ms >= 0).Select(p => p.ms).ToList();
                var s = v.OrderBy(a => a).ToList();
                hi = NiceMax(Math.Max(0.5, s.Count == 0 ? 1 : s[(int)Math.Min(s.Count - 1, s.Count * 0.98)] * 1.2)); lo = 0; unit = "ms";
                x.Title("Istogramma della latenza", $"{v.Count} risposte");
            }
            var counts = new int[bins];
            foreach (var a in v) counts[Math.Clamp((int)((a - lo) / (hi - lo) * bins), 0, bins - 1)]++;
            var cmax = Math.Max(1, counts.Max());
            x.Frame(NiceMax(cmax), "n.", 4);
            var ymax = NiceMax(cmax); float bw = x.PW / bins;
            using (var b = x.Fill(rtt ? t.Ping : t.Up))
                for (int i = 0; i < bins; i++) if (counts[i] > 0) { var y = x.Y(counts[i], ymax); x.C.DrawRect(x.L + i * bw + 1, y, bw - 2, x.Top + x.PH - y, b); }
            for (int i = 0; i <= 4; i++) x.Text(N(lo + (hi - lo) * i / 4, hi < 10 ? "0.0" : "0"), x.L + x.PW * i / 4, x.Top + x.PH + 14, t.Dim, 10, false, i == 0 ? SKTextAlign.Left : i == 4 ? SKTextAlign.Right : SKTextAlign.Center);
            x.Text(unit, x.L + x.PW / 2, x.Top + x.PH + 27, t.Dim, 9.5f, false, SKTextAlign.Center);
            if (!rtt) using (var rp = x.Stroke(t.Ref, 1.3f, true)) { var rx = x.L + (float)(Reference(r) / hi) * x.PW; x.C.DrawLine(rx, x.Top, rx, x.Top + x.PH, rp); }
            if (v.Count == 0) x.Text("nessun campione", x.L + x.PW / 2, x.Top + x.PH / 2, t.Dim, 12, false, SKTextAlign.Center);
            return x.Png();
        }

        /// <summary>Confronto per fase: misurato contro il massimo pratico (TCP) o contro la velocità impostata (UDP).</summary>
        public static byte[] Compare(CableTestResult r, int w, int h, Theme t, float scale = 2)
        {
            using var x = new Ctx(w, h, t, scale);
            x.L = Math.Min(190, Math.Max(120, w * 0.4f)); x.B = 16;
            var ph = r.Phases.Where(p => p.Ran).ToList(); var refM = Reference(r);
            x.Title("Confronto con il riferimento", "riferimento TCP " + N(refM) + " Mbit/s");
            if (ph.Count == 0) { x.Text("nessuna fase completata", x.W / 2, x.H / 2, t.Dim, 12, false, SKTextAlign.Center); return x.Png(); }
            var max = NiceMax(Math.Max(refM, ph.Max(p => Math.Max(p.Mbps, p.TargetMbps))) * 1.05);
            float rowH = Math.Min(30, x.PH / ph.Count);
            for (int i = 0; i < ph.Count; i++)
            {
                var p = ph[i]; var y = x.Top + i * rowH;
                var target = p.Udp ? p.TargetMbps : refM; var ratio = target > 0 ? p.Mbps / target : 0;
                var th = r.Config.Thr ?? CableEvaluator.Current; var c = ratio >= th.OneWayRef / 100.0 && (!p.Udp || p.LostPercent <= th.UdpLossOk) ? (p.Up ? t.Up : t.Down) : ratio >= th.Warn / 100.0 ? t.Ref : t.Lost;
                x.Text(p.Title.Replace(" (server di test → questo host)", "").Replace(" (questo host → server di test)", ""), x.L - 8, y + rowH * 0.62f, t.Text, 10, false, SKTextAlign.Right, x.L - 14);
                using (var bg = x.Fill(t.Band)) x.C.DrawRect(x.L, y + 4, x.PW, rowH - 8, bg);
                using (var b = x.Fill(c)) x.C.DrawRect(x.L, y + 4, (float)(p.Mbps / max) * x.PW, rowH - 8, b);
                using (var rp = x.Stroke(t.Text, 1.2f, true)) { var rx = x.L + (float)(target / max) * x.PW; x.C.DrawLine(rx, y + 2, rx, y + rowH - 2, rp); }
                x.Text(N(p.Mbps, "0.0") + " Mbit/s (" + N(p.Mbps / 8.0, "0.0") + " MB/s) · " + N(CableEvaluator.PctShown(ratio * 100)) + "%" + (p.Udp ? " · persi " + N(p.LostPercent, "0.00") + "%" : ""), x.L + 6, y + rowH * 0.62f, t.Bg == SKColors.White ? SKColors.White : SKColor.Parse("#0B1220"), 10, true, SKTextAlign.Left, x.PW - 10);
            }
            return x.Png();
        }
    }
}
