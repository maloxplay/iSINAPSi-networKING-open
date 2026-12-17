// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ISinapsiNetworking.Net;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>Grafici del rilievo Wi-Fi (SkiaSharp, PNG): segnale nel tempo e occupazione dei canali per banda. Stessi grafici per interfaccia, HTML e PDF.</summary>
    public static class WifiCharts
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static SKTypeface? _sans, _bold;
        private static SKTypeface Face(bool bold)
        {
            SKTypeface Load(string n) { try { using var s = typeof(WifiCharts).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { } return SKTypeface.Default; }
            return bold ? (_bold ??= Load("DejaVuSans-Bold")) : (_sans ??= Load("DejaVuSans"));
        }
        public static readonly SKColor[] Palette = { SKColor.Parse("#B0FF00"), SKColor.Parse("#38BDF8"), SKColor.Parse("#F472B6"), SKColor.Parse("#F59E0B"), SKColor.Parse("#A78BFA"), SKColor.Parse("#34D399"), SKColor.Parse("#F87171"), SKColor.Parse("#E2E8F0"), SKColor.Parse("#FB923C"), SKColor.Parse("#22D3EE") };
        public static readonly SKColor[] PaletteLight = { SKColor.Parse("#4D7C0F"), SKColor.Parse("#0369A1"), SKColor.Parse("#BE185D"), SKColor.Parse("#B45309"), SKColor.Parse("#6D28D9"), SKColor.Parse("#047857"), SKColor.Parse("#DC2626"), SKColor.Parse("#334155"), SKColor.Parse("#C2410C"), SKColor.Parse("#0E7490") };
        private static SKColor Col(CableCharts.Theme t, int i) => (t == CableCharts.Light ? PaletteLight : Palette)[i % Palette.Length];

        private static void Text(SKCanvas c, string s, float x, float y, SKColor col, float size = 11, bool bold = false, SKTextAlign a = SKTextAlign.Left)
        { using var f = new SKFont(Face(bold), ChartText.Size(size)); using var p = new SKPaint { Color = col, IsAntialias = true }; ChartText.Draw(c, s, x, y, a, f, p); }
        /// <summary>Diagnostica per i test (alpha12): etichette dei canali e intestazione dell'ultimo grafico dei canali disegnato in questo thread.</summary>
        [ThreadStatic] public static List<(string text, float left, float right)>? LastTickLabels;
        [ThreadStatic] public static bool LastHeaderTwoLines;
        [ThreadStatic] public static float LastRightmost;
        private static float TW(string s, float size = 11, bool bold = false) { using var f = new SKFont(Face(bold), ChartText.Size(size)); return f.MeasureText(s); }
        private static string Fit(string s, float maxW, float size, bool bold = false)
        {
            if (TW(s, size, bold) <= maxW) return s;
            for (int n = s.Length - 1; n > 1; n--) { var t = s.Substring(0, n).TrimEnd() + "…"; if (TW(t, size, bold) <= maxW) return t; }
            return s.Length > 0 ? s.Substring(0, 1) + "…" : s;
        }
        private static SKPaint Stroke(SKColor c, float w = 1.5f, bool dash = false) => new SKPaint { Color = c, StrokeWidth = w, IsAntialias = true, Style = SKPaintStyle.Stroke, PathEffect = dash ? SKPathEffect.CreateDash(new[] { 5f, 4f }, 0) : null };
        private static byte[] Png(SKBitmap b) { using var img = SKImage.FromBitmap(b); using var d = img.Encode(SKEncodedImageFormat.Png, 90); return d.ToArray(); }

        /// <summary>Segnale (dBm) nel tempo degli AP indicati (max 10), con le fasce di qualità.</summary>
        public static byte[] Signal(WifiSurvey s, IList<string> bssids, int w, int h, CableCharts.Theme t, float scale = 1)
        {
            using var bmp = new SKBitmap((int)(w * scale), (int)(h * scale)); using var c = new SKCanvas(bmp); c.Scale(scale); c.Clear(t.Bg);
            // alpha12: legenda e tacche dell'asse dei tempi in proporzione alla larghezza (grafico adattivo, nessun taglio)
            float L = 48, R = Math.Clamp(w * 0.22f, 120, 200), Top = 30, B = 30, PW = w - L - R, PH = h - Top - B;
            Text(c, Fit("Segnale nel tempo (dBm)", w - L - 8, 13, true), L, 19, t.Text, 13, true);
            var all = bssids.Take(10).Select(b => (b, s.SamplesOf(b))).Where(x => x.Item2.Count > 0).ToList();
            DateTime t0 = all.Count > 0 ? all.Min(x => x.Item2[0].At) : s.Started, t1 = all.Count > 0 ? all.Max(x => x.Item2[^1].At) : s.Started.AddMinutes(1);
            var span = Math.Max(10, (t1 - t0).TotalSeconds);
            float Y(double dbm) => Top + (float)((-30 - Math.Clamp(dbm, -95, -30)) / 65.0) * PH;
            float X(DateTime at) => L + (float)((at - t0).TotalSeconds / span) * PW;
            (double lo, double hi, string name)[] bands = { (-55, -30, "ottimo"), (-67, -55, "buono"), (-75, -67, "sufficiente"), (-82, -75, "scarso"), (-95, -82, "insufficiente") };
            byte alpha = t == CableCharts.Light ? (byte)28 : (byte)22;
            SKColor[] bc = { SKColor.Parse("#22C55E"), SKColor.Parse("#84CC16"), SKColor.Parse("#EAB308"), SKColor.Parse("#F97316"), SKColor.Parse("#EF4444") };
            for (int i = 0; i < bands.Length; i++)
            {
                using var p = new SKPaint { Color = bc[i].WithAlpha(alpha) }; c.DrawRect(L, Y(bands[i].hi), PW, Y(bands[i].lo) - Y(bands[i].hi), p);
                if (Y(bands[i].lo) - Y(bands[i].hi) >= 13) Text(c, bands[i].name, L + PW - 4, Y(bands[i].hi) + 11, t.Dim, 8.5f, false, SKTextAlign.Right);
            }
            int dStep = PH >= 180 ? 10 : 20;
            using (var g = Stroke(t.Grid, 1)) for (int d = -30; d >= -90; d -= dStep) { c.DrawLine(L, Y(d), L + PW, Y(d), g); Text(c, d.ToString(It), L - 6, Y(d) + 4, t.Dim, 9.5f, false, SKTextAlign.Right); }
            int nt = Math.Clamp((int)(PW / 110), 1, 8);
            for (int i = 0; i <= nt; i++) { var at = t0.AddSeconds(span * i / nt); Text(c, at.ToString("HH:mm:ss"), X(at), Top + PH + 16, t.Dim, 9.5f, false, i == 0 ? SKTextAlign.Left : i == nt ? SKTextAlign.Right : SKTextAlign.Center); }
            int k = 0; float ly = Top + 6; int maxLegend = Math.Max(1, (int)((h - Top - 6) / 30));
            foreach (var (b, samples) in all)
            {
                bool inLegend = k < maxLegend;
                var col = Col(t, k++); var ap = s.Aps.FirstOrDefault(a => a.Bssid.Equals(b, StringComparison.OrdinalIgnoreCase));
                using var pen = Stroke(col, ap?.Connected == true ? 2.6f : 1.7f);
                using var path = new SKPath(); bool first = true;
                foreach (var x in samples) { if (first) path.MoveTo(X(x.At), Y(x.Rssi)); else path.LineTo(X(x.At), Y(x.Rssi)); first = false; }
                if (samples.Count == 1) { using var f = new SKPaint { Color = col, IsAntialias = true }; c.DrawCircle(X(samples[0].At), Y(samples[0].Rssi), 3, f); }
                c.DrawPath(path, pen);
                if (!inLegend) continue;
                using (var f = new SKPaint { Color = col }) c.DrawRect(L + PW + 12, ly - 8, 10, 10, f);
                float lw = R - 27 - 4;
                Text(c, Fit((ap?.SsidText ?? b) + (ap?.Connected == true ? " ●" : ""), lw, 9.8f, ap?.Connected == true), L + PW + 27, ly + 1, t.Text, 9.8f, ap?.Connected == true);
                Text(c, Fit($"{b.Substring(Math.Max(0, b.Length - 8))} · ch {ap?.ChannelText} · {samples[^1].Rssi} dBm", lw, 8.5f), L + PW + 27, ly + 13, t.Dim, 8.5f);
                ly += 30;
            }
            if (all.Count == 0) Text(c, Fit("Nessun campione: avvia una scansione (meglio continua) e seleziona una o più reti.", PW - 20, 11), L + 10, Top + PH / 2, t.Dim, 11);
            return Png(bmp);
        }

        /// <summary>Occupazione dei canali in una banda: ogni AP è una «campana» larga quanto il suo canale e alta quanto il segnale; evidenziato il canale consigliato.</summary>
        public static byte[] Channels(IEnumerable<WifiAp> aps0, string band, int w, int h, CableCharts.Theme t, string? ownBssid = null, float scale = 1)
        {
            var aps = aps0.Where(a => a.Band == band).OrderBy(a => a.Rssi).ToList();
            using var bmp = new SKBitmap((int)(w * scale), (int)(h * scale)); using var c = new SKCanvas(bmp); c.Scale(scale); c.Clear(t.Bg);
            float L = 44, R = 14, Top = 30, B = 34;
            var best = WifiAnalysis.Best(aps0, band, ownBssid);
            string title = $"Canali {band} · {aps.Count} reti", bestTxt = best != null ? $"consigliato: canale {best.Channel}" : "";
            // intestazione su due righe se titolo e canale consigliato non stanno affiancati
            bool twoLines = best != null && L + TW(title, 13, true) + 16 + TW(bestTxt, 11, true) > w - R;
            if (twoLines) Top += 15;
            float PW = w - L - R, PH = h - Top - B;
            double fLo, fHi; int[] ticks;
            if (band.StartsWith("2,4")) { fLo = 2401; fHi = 2483; ticks = Enumerable.Range(1, 13).ToArray(); }
            else if (band.StartsWith("6")) { fLo = 5945; fHi = 6425; ticks = Enumerable.Range(0, 24).Select(i => 1 + 4 * i).Where(x => x <= 93).ToArray(); }   // UE: 5945-6425 MHz (canali 1-93)
            else { fLo = 5170; fHi = 5835; ticks = new[] { 36, 40, 44, 48, 52, 56, 60, 64, 100, 104, 108, 112, 116, 120, 124, 128, 132, 136, 140, 144, 149, 153, 157, 161, 165 }; }
            if (aps.Count > 0) { fLo = Math.Min(fLo, aps.Min(a => a.Span().lo) - 5); fHi = Math.Max(fHi, aps.Max(a => a.Span().hi) + 5); }
            float X(double f) => L + (float)((f - fLo) / (fHi - fLo)) * PW;
            float Y(double dbm) => Top + (float)((-30 - Math.Clamp(dbm, -100, -30)) / 70.0) * PH;
            Text(c, Fit(title, w - L - R, 13, true), L, 19, t.Text, 13, true);
            if (best != null) { if (twoLines) Text(c, bestTxt, L, 34, t.Up, 11, true); else Text(c, bestTxt, w - R, 19, t.Up, 11, true, SKTextAlign.Right); }
            using (var g = Stroke(t.Grid, 1)) for (int d = -30; d >= -90; d -= 20) { c.DrawLine(L, Y(d), L + PW, Y(d), g); Text(c, d.ToString(It), L - 6, Y(d) + 4, t.Dim, 9.5f, false, SKTextAlign.Right); }
            if (band.StartsWith("5"))
            {
                using var dfs = new SKPaint { Color = t.Ref.WithAlpha(24) }; c.DrawRect(X(5250), Top, X(5730) - X(5250), PH, dfs);
                if (X(5730) - X(5250) > TW("DFS (radar)", 9) + 8) Text(c, "DFS (radar)", (X(5250) + X(5730)) / 2, Top + 12, t.Dim, 9, false, SKTextAlign.Center);
            }
            if (best != null)
            {
                var bf = WifiIe.ChannelToFreq(best.Channel, band);
                using var bp = new SKPaint { Color = t.Up.WithAlpha(40) }; c.DrawRect(X(bf - 10), Top, X(bf + 10) - X(bf - 10), PH, bp);
                using var bs = Stroke(t.Up, 1.2f, true); c.DrawLine(X(bf), Top, X(bf), Top + PH, bs);
            }
            // etichette dei canali senza sovrapposizioni: il consigliato sempre, gli altri solo se c'è spazio (si diradano con la finestra stretta)
            var tickPos = ticks.Select(ch => (ch, f: WifiIe.ChannelToFreq(ch, band))).Where(x => x.f >= fLo && x.f <= fHi).Select(x => (x.ch, x: X(x.f))).ToList();
            var taken = new List<(float a, float b)>(); LastTickLabels = new List<(string, float, float)>(); LastHeaderTwoLines = twoLines;
            LastRightmost = twoLines ? L + TW(bestTxt, 11, true) : (best != null ? w - R : L + TW(title, 13, true));
            bool Libero(float a, float b) => taken.All(z => b < z.a || a > z.b);
            void Tick(int ch, float x, bool hi)
            {
                var s = ch.ToString(It); float half = TW(s, 9, hi) / 2 + 3;
                if (!hi && !Libero(x - half, x + half)) return;
                if (x - half < L - 30 || x + half > w) return;
                taken.Add((x - half, x + half)); LastTickLabels!.Add((s, x - half + 3, x + half - 3)); LastRightmost = Math.Max(LastRightmost, x + half - 3); Text(c, s, x, Top + PH + 14, hi ? t.Up : t.Dim, 9, hi, SKTextAlign.Center);
                using var tk = Stroke(t.Grid, 1); c.DrawLine(x, Top + PH, x, Top + PH + 3, tk);
            }
            var bt = tickPos.FirstOrDefault(z => z.ch == best?.Channel); if (best != null && bt.ch == best.Channel) Tick(bt.ch, bt.x, true);
            int minGapPx = tickPos.Count > 1 ? (int)Math.Max(1, tickPos.Zip(tickPos.Skip(1), (p, q) => q.x - p.x).Where(d => d > 0).DefaultIfEmpty(30).Min()) : 30;
            int stride = Math.Max(1, (int)Math.Ceiling((TW("165", 9) + 6) / minGapPx));
            for (int i = 0; i < tickPos.Count; i++) if (i % stride == 0 || i == tickPos.Count - 1) Tick(tickPos[i].ch, tickPos[i].x, false);
            Text(c, "canale", L + PW, Top + PH + 28, t.Dim, 9, false, SKTextAlign.Right);
            int k = 0; var labels = new List<SKRect>();
            foreach (var a in aps)
            {
                var col = a.Connected ? t.Up : Col(t, (k++) + 1);
                var (lo, hi) = a.Span(); float x0 = X(lo), x1 = X(hi), yTop = Y(a.Rssi), yb = Top + PH;
                using var path = new SKPath(); path.MoveTo(x0, yb);
                float e = Math.Min(10, (x1 - x0) * 0.18f);
                path.CubicTo(x0 + e, yb, x0 + e, yTop, x0 + e * 2, yTop); path.LineTo(x1 - e * 2, yTop); path.CubicTo(x1 - e, yTop, x1 - e, yb, x1, yb);
                using (var fill = new SKPaint { Color = col.WithAlpha(a.Connected ? (byte)70 : (byte)38), IsAntialias = true }) c.DrawPath(path, fill);
                using (var st = Stroke(col, a.Connected ? 2.4f : 1.4f)) c.DrawPath(path, st);
                var label = Fit(a.SsidText, Math.Max(36, Math.Min(140, (x1 - x0) + 30)), 9, a.Connected);
                float lx = Math.Clamp((x0 + x1) / 2, L + TW(label, 9) / 2, L + PW - TW(label, 9) / 2), lyy = yTop - 4; var lw2 = TW(label, 9, a.Connected) / 2 + 2; var r = new SKRect(lx - lw2, lyy - 10, lx + lw2, lyy + 1);
                for (int tries = 0; tries < 6 && labels.Any(z => z.IntersectsWith(r)); tries++) { lyy += 11; r.Offset(0, 11); }
                labels.Add(r); Text(c, label, lx, lyy, col, 9, a.Connected, SKTextAlign.Center);
            }
            if (aps.Count == 0) Text(c, "Nessuna rete in questa banda.", L + PW / 2, Top + PH / 2, t.Dim, 11, false, SKTextAlign.Center);
            return Png(bmp);
        }
    }
}
