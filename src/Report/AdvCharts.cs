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
    /// alpha14.2: grafici della «Diagnostica avanzata» (stesso disegno a schermo e negli export, tema iSINAPSi):
    /// traceroute visuale (griglia salti × giri colorata per latenza, perdite in rosso), jitter RTP nel tempo per flusso,
    /// traffico SNMP per interfaccia. Testi misurati e ridotti per stare nell'immagine a ogni larghezza.
    /// </summary>
    public static class AdvCharts
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public static readonly SKColor Bg = SKColor.Parse("#050A07"), Grid = SKColor.Parse("#16241A"), Matrix = SKColor.Parse("#B0FF00"), TextC = SKColor.Parse("#C8F7C5"), Dim = SKColor.Parse("#7C9A84"),
            Lost = SKColor.Parse("#FF4D4F"), NotTried = SKColor.Parse("#1B2A20"), In = SKColor.Parse("#00E5FF"), Out = SKColor.Parse("#FFA000");
        private static SKTypeface? _sans, _bold;
        private static SKTypeface Face(bool b)
        {
            SKTypeface L(string n) { try { using var s = typeof(AdvCharts).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { } return SKTypeface.Default; }
            return b ? (_bold ??= L("DejaVuSans-Bold")) : (_sans ??= L("DejaVuSans"));
        }
        private static float M(string s, float size, bool b = false) { using var f = new SKFont(Face(b), ChartText.Size(size)); return f.MeasureText(s); }
        /// <summary>Testo con riduzione automatica (fino al 70%) e poi «…» per stare in maxW.</summary>
        private static void T(SKCanvas c, string s, float x, float y, SKColor col, float size, bool b = false, SKTextAlign a = SKTextAlign.Left, float maxW = 0)
        {
            if (maxW > 0) { float w = M(s, size, b); if (w > maxW) { var k = Math.Max(0.7f, maxW / w); size *= k; while (s.Length > 2 && M(s, size, b) > maxW) s = s[..^2] + "…"; } }
            using var f = new SKFont(Face(b), ChartText.Size(size)); using var p = new SKPaint { Color = col, IsAntialias = true }; ChartText.Draw(c, s, x, y, a, f, p);
        }
        private static byte[] Png(SKBitmap bmp) { using var img = SKImage.FromBitmap(bmp); using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray(); }
        public static SKColor LatencyColor(double ms) => LatencyColor(ms, false);
        public static SKColor LatencyColor(double ms, bool light) => light ? ChartExport.Latency(ms) : ms < 0 ? Lost : ms < 20 ? SKColor.Parse("#4ADE80") : ms < 50 ? SKColor.Parse("#B0FF00") : ms < 100 ? SKColor.Parse("#FACC15") : ms < 200 ? SKColor.Parse("#FB923C") : SKColor.Parse("#F43F5E");
        static void Pal(bool light, out SKColor bg, out SKColor grid, out SKColor matrix, out SKColor text, out SKColor dim, out SKColor lost, out SKColor notTried, out SKColor inn, out SKColor outt)
        {
            if (!light) { bg = Bg; grid = Grid; matrix = Matrix; text = TextC; dim = Dim; lost = Lost; notTried = NotTried; inn = In; outt = Out; return; }
            bg = ChartExport.Bg; grid = ChartExport.Grid; matrix = ChartExport.Lime; text = ChartExport.Text; dim = ChartExport.Dim; lost = ChartExport.Red;
            notTried = SKColor.Parse("#E2E8F0"); inn = ChartExport.Cyan; outt = ChartExport.Amber;
        }

        // ------------------------------------------------------------------ traceroute visuale
        public static byte[] Mtr(MtrTrace t, int w, int h, float scale = 2, bool light = false)
        {
            using var bmp = new SKBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            using (var c = new SKCanvas(bmp))
            {
                Pal(light, out var bg, out var grid, out var matrix, out var textc, out var dim, out var lost, out var notTried, out var inn, out var outt);
                c.Scale(scale); c.Clear(bg); float fs = Math.Clamp(w / 70f, 9.5f, 12.5f);
                T(c, "Traceroute visuale · " + (t.Target.Length > 0 ? t.Target : "—") + (t.TargetIp.Length > 0 && t.TargetIp != t.Target ? $" ({t.TargetIp})" : ""), 12, fs + 10, matrix, fs + 1.5f, true, SKTextAlign.Left, w - 24);
                T(c, $"{t.Rounds} giri · {t.Hops.Count} salti · ogni riga è un salto, ogni colonna un giro (a destra il più recente)", 12, fs * 2 + 18, dim, fs * 0.85f, false, SKTextAlign.Left, w - 24);
                // legenda
                var leg = new (string, SKColor)[] { ("<20 ms", LatencyColor(10, light)), ("<50", LatencyColor(30, light)), ("<100", LatencyColor(70, light)), ("<200", LatencyColor(150, light)), ("≥200", LatencyColor(300, light)), ("perso", lost), ("non provato", notTried) };
                float lx = 12, ly = fs * 3 + 26, sw = fs * 1.1f;
                foreach (var (txt, col) in leg)
                {
                    float tw = M(txt, fs * 0.8f) + sw + 14; if (lx + tw > w - 8) { lx = 12; ly += fs + 8; }
                    using (var p = new SKPaint { Color = col }) c.DrawRect(lx, ly - sw + 2, sw, sw, p);
                    T(c, txt, lx + sw + 4, ly, textc, fs * 0.8f); lx += tw;
                }
                float top = ly + fs + 6, bottom = h - 8; int n = Math.Max(1, t.Hops.Count);
                if (t.Hops.Count == 0) { T(c, "in attesa del primo giro", w / 2f, (top + bottom) / 2, dim, fs, false, SKTextAlign.Center); goto done; }
                float rowH = Math.Min(fs * 2.2f, (bottom - top) / n);
                float labelW = Math.Min(w * 0.34f, Math.Max(M("30  255.255.255.255", fs * 0.85f) + 10, w * 0.22f));
                float statW = Math.Min(w * 0.22f, M("100% · 9999 ms", fs * 0.85f) + 12);
                float gx0 = 12 + labelW, gx1 = w - 12 - statW;
                int maxCols = Math.Max(1, (int)((gx1 - gx0) / 5)); int rounds = t.Hops.Max(x => x.Samples.Count); int from = Math.Max(0, rounds - maxCols); int cols = Math.Max(1, rounds - from);
                float cw = (gx1 - gx0) / cols;
                for (int i = 0; i < t.Hops.Count; i++)
                {
                    var hp = t.Hops[i]; float y = top + i * rowH, cy = y + rowH / 2 + fs * 0.3f;
                    T(c, $"{hp.N,2}  {hp.Addr}", 12, cy, textc, fs * 0.85f, false, SKTextAlign.Left, labelW - 6);
                    for (int k = from; k < hp.Samples.Count; k++)
                    {
                        var v = hp.Samples[k]; var col = double.IsNaN(v) ? notTried : LatencyColor(v, light);
                        using var p = new SKPaint { Color = col }; c.DrawRect(gx0 + (k - from) * cw + 0.5f, y + 2, Math.Max(1, cw - 1), rowH - 4, p);
                    }
                    T(c, $"{MtrTrace.F(hp.LossPct, "0")}% · {MtrTrace.F(hp.Avg, "0")} ms", w - 12, cy, hp.LossPct > 0 ? lost : matrix, fs * 0.85f, false, SKTextAlign.Right, statW - 4);
                }
            done:;
            }
            return Png(bmp);
        }

        // ------------------------------------------------------------------ jitter RTP nel tempo
        public static byte[] RtpJitter(Voip.Analysis a, int w, int h, float scale = 2, bool light = false)
        {
            using var bmp = new SKBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            using (var c = new SKCanvas(bmp))
            {
                Pal(light, out var bg, out var grid, out var matrix, out var textc, out var dim, out var lost, out var notTried, out var inn, out var outt);
                c.Scale(scale); c.Clear(bg); float fs = Math.Clamp(w / 70f, 9.5f, 12.5f);
                T(c, "Jitter RTP nel tempo (RFC 3550)", 12, fs + 10, matrix, fs + 1.5f, true, SKTextAlign.Left, w - 24);
                var palette = ChartExport.Series;
                var st = a.Streams.Take(6).ToList(); float lx = 12, ly = fs * 2 + 20;
                for (int i = 0; i < st.Count; i++)
                {
                    var txt = $"{st[i].Src}:{st[i].SrcPort} → {st[i].Dst}:{st[i].DstPort} · MOS {Voip.F(st[i].Mos, "0.0")}"; float tw = Math.Min(w - 24, M(txt, fs * 0.8f) + 24);
                    if (lx + tw > w - 8) { lx = 12; ly += fs + 8; }
                    using (var p = new SKPaint { Color = palette[i], StrokeWidth = 3 }) c.DrawLine(lx, ly - 4, lx + 14, ly - 4, p);
                    T(c, txt, lx + 18, ly, textc, fs * 0.8f, false, SKTextAlign.Left, tw - 20); lx += tw + 8;
                }
                float left = 46, right = w - 12, top = ly + fs + 6, bottom = h - fs - 14;
                if (st.Count == 0 || bottom - top < 30) { T(c, "nessun flusso RTP", w / 2f, (top + bottom) / 2 + 10, dim, fs, false, SKTextAlign.Center); goto done; }
                double t0 = st.Min(s => s.First), t1 = Math.Max(t0 + 1, st.Max(s => s.Last));
                double ymax = Math.Max(5, st.SelectMany(s => s.Series).Select(x => x.jitterMs).DefaultIfEmpty(0).Max() * 1.2);
                ymax = ymax <= 10 ? 10 : ymax <= 20 ? 20 : ymax <= 50 ? 50 : ymax <= 100 ? 100 : Math.Ceiling(ymax / 100) * 100;
                float X(double t) => (float)(left + (right - left) * (t - t0) / (t1 - t0)); float Y(double v) => (float)(bottom - (bottom - top) * Math.Clamp(v, 0, ymax) / ymax);
                using (var gp = new SKPaint { Color = grid, StrokeWidth = 1 })
                    for (int k = 0; k <= 4; k++) { var v = ymax * k / 4; c.DrawLine(left, Y(v), right, Y(v), gp); T(c, v.ToString("0", It), left - 5, Y(v) + fs * 0.35f, dim, fs * 0.8f, false, SKTextAlign.Right); }
                T(c, "ms", 6, top - 4, dim, fs * 0.8f);
                int ticks = Math.Clamp((int)((right - left) / 80), 2, 8);
                for (int k = 0; k <= ticks; k++) { var tt = (t1 - t0) * k / ticks; T(c, Voip.Clock(tt), X(t0 + tt), bottom + fs + 4, dim, fs * 0.8f, false, k == 0 ? SKTextAlign.Left : k == ticks ? SKTextAlign.Right : SKTextAlign.Center); }
                using (var th = new SKPaint { Color = SKColor.Parse("#FF4D4F80"), StrokeWidth = 1, PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0) }) if (30 < ymax) c.DrawLine(left, Y(30), right, Y(30), th);
                for (int i = 0; i < st.Count; i++)
                {
                    using var path = new SKPath(); bool first = true; var s = st[i].Series; int step = Math.Max(1, s.Count / 800);
                    for (int k = 0; k < s.Count; k += step) { var pt = new SKPoint(X(s[k].t), Y(s[k].jitterMs)); if (first) { path.MoveTo(pt); first = false; } else path.LineTo(pt); }
                    using var p = new SKPaint { Color = palette[i], StrokeWidth = 1.8f, IsAntialias = true, Style = SKPaintStyle.Stroke }; c.DrawPath(path, p);
                }
            done:;
            }
            return Png(bmp);
        }

        // ------------------------------------------------------------------ traffico SNMP
        public static byte[] SnmpTraffic(Snmp.Snapshot s, int w, int h, float scale = 2, bool light = false)
        {
            using var bmp = new SKBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            using (var c = new SKCanvas(bmp))
            {
                Pal(light, out var bg, out var grid, out var matrix, out var textc, out var dim, out var lost, out var notTried, out var inn, out var outt);
                c.Scale(scale); c.Clear(bg); float fs = Math.Clamp(w / 70f, 9.5f, 12.5f);
                T(c, "Traffico per interfaccia" + (s.SysName.Length > 0 ? " · " + s.SysName : ""), 12, fs + 10, matrix, fs + 1.5f, true, SKTextAlign.Left, w - 24);
                float lx = 12, ly = fs * 2 + 20;
                foreach (var (txt, col) in new[] { ("entrata", inn), ("uscita", outt) }) { using (var p = new SKPaint { Color = col }) c.DrawRect(lx, ly - fs + 2, fs, fs * 0.8f, p); T(c, txt, lx + fs + 4, ly, textc, fs * 0.8f); lx += M(txt, fs * 0.8f) + fs + 18; }
                var l = s.Ifaces.Where(f => f.InBps >= 0).OrderByDescending(f => f.InBps + f.OutBps).Take(Math.Max(1, (int)((h - ly - 16) / (fs * 2.4f)))).ToList();
                if (l.Count == 0) { T(c, s.Ifaces.Count == 0 ? "nessuna interfaccia letta" : "servono due letture per calcolare il traffico", w / 2f, h / 2f, dim, fs, false, SKTextAlign.Center, w - 24); goto done; }
                double max = Math.Max(1, l.Max(f => Math.Max(f.InBps, f.OutBps)));
                float labelW = Math.Min(w * 0.3f, l.Max(f => M(f.Label, fs * 0.85f)) + 10), valW = Math.Min(w * 0.3f, M("999,9 Mbit/s · 999,9 Mbit/s", fs * 0.8f) + 8);
                float x0 = 12 + labelW, x1 = w - 12 - valW, rowH = fs * 2.4f, y = ly + 10;
                foreach (var f in l)
                {
                    T(c, f.Label, 12, y + rowH / 2 + fs * 0.3f, f.Oper == 1 ? textc : dim, fs * 0.85f, false, SKTextAlign.Left, labelW - 6);
                    float bh = (rowH - 6) / 2;
                    using (var p = new SKPaint { Color = inn }) c.DrawRect(x0, y + 2, (float)((x1 - x0) * f.InBps / max), bh, p);
                    using (var p = new SKPaint { Color = outt }) c.DrawRect(x0, y + 4 + bh, (float)((x1 - x0) * f.OutBps / max), bh, p);
                    T(c, $"{Snmp.Rate(f.InBps)} · {Snmp.Rate(f.OutBps)}", w - 12, y + rowH / 2 + fs * 0.3f, f.ErrDelta > 0 ? lost : textc, fs * 0.8f, false, SKTextAlign.Right, valW - 4);
                    y += rowH;
                }
            done:;
            }
            return Png(bmp);
        }
    }
}
