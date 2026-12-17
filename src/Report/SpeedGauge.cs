// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ISinapsiNetworking.Net;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>Stato del tachimetro: valore della lancetta, fase, letture finali, link negoziato e fondo scala.</summary>
    public sealed class GaugeState
    {
        public double FullScale = 1000;
        /// <summary>Limite misurabile in questa versione: sopra c'è la zona ombreggiata «non misurato».</summary>
        public double MeasuredLimit = CableEvaluator.MaxSpeedMbps;
        public string ScaleCaption = "";
        public double Value = -1, Secondary = -1;
        public string Phase = "", Caption = "";
        public double Down = -1, Up = -1, Both = -1, Ping = double.NaN, Jitter = double.NaN;
        /// <summary>fase attiva: ping, down, up, both, done, idle</summary>
        public string Active = "idle";
        public long LinkMbps;
        public bool LinkOnly, Done;
        public string Footer = "";
        /// <summary>alpha13: tessera ENTRAMBI (full duplex) solo nelle prove verso server di test / iperf3; altrimenti si mostra il JITTER.</summary>
        public bool ShowBoth;
        public double PingMin = double.NaN;
        /// <summary>Base di taratura TCP (Mbit/s, -1 = nessuna): segno sull'arco e percentuali accanto ai valori reali.</summary>
        public double BaseDown = -1, BaseUp = -1, BaseBoth = -1;
        public double BaseFor(string k) => k == "up" ? BaseUp : k == "both" ? BaseBoth : BaseDown > 0 ? BaseDown : BaseUp;
        public static string Pct(double v, double b) => v >= 0 && b > 0 ? Math.Min(100, 100 * v / b).ToString("0", CultureInfo.GetCultureInfo("it-IT")) + "% tar." : "";
    }

    /// <summary>
    /// Tachimetro in stile speed test (0 → fondo scala) condiviso da «Collaudo cavi/link» e «Speed test»: lancetta, arco
    /// illuminato, lettura numerica grande, tacche non lineari (più risoluzione in basso), segno del link negoziato e zona
    /// ombreggiata oltre il limite misurabile (1 Gbit/s). Disegno SkiaSharp → PNG, usato dal vivo nell'interfaccia e nei rapporti.
    /// </summary>
    public static class SpeedGauge
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public static readonly SKColor Bg = SKColor.Parse("#050A07"), Panel = SKColor.Parse("#0A140D"), Track = SKColor.Parse("#16241A"), Accent = SKColor.Parse("#B0FF00"),
            Violet = SKColor.Parse("#A78BFA"), Cyan = SKColor.Parse("#38BDF8"), Text = SKColor.Parse("#E2FBE0"), Dim = SKColor.Parse("#7C9A84"), Shade = SKColor.Parse("#3A2A08");

        private const float Start = 135f, Sweep = 270f;

        public static double[] Ticks(double fs) => new[] { 0, .01, .05, .1, .25, .5, .75, 1 }.Select(x => x * fs).ToArray();

        /// <summary>Posizione 0..1 sull'arco: tacche equidistanti, lineare fra una tacca e l'altra.</summary>
        public static double Frac(double v, double fs)
        {
            if (fs <= 0 || double.IsNaN(v) || v <= 0) return 0;
            var t = Ticks(fs); int n = t.Length - 1;
            if (v >= fs) return Math.Min(1.02, 1 + (v - fs) / fs * 0.1);
            for (int i = 0; i < n; i++) if (v <= t[i + 1]) return (i + (v - t[i]) / (t[i + 1] - t[i])) / n;
            return 1;
        }

        public static string Short(double mbps) => mbps >= 1000 ? (mbps / 1000).ToString("0.#", It) + "G" : mbps.ToString("0.#", It);
        private static string N(double v) => v < 0 || double.IsNaN(v) ? "—" : v >= 100 ? v.ToString("0", It) : v.ToString("0.0", It);

        private static SKTypeface? _sans, _bold, _mono;
        private static SKTypeface Face(int k)
        {
            SKTypeface Load(string n)
            {
                try { using var s = typeof(SpeedGauge).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { }
                return SKTypeface.Default;
            }
            return k == 1 ? (_bold ??= Load("DejaVuSans-Bold")) : k == 2 ? (_mono ??= Load("DejaVuSansMono")) : (_sans ??= Load("DejaVuSans"));
        }
        [ThreadStatic] private static bool _small;
        /// <summary>Testo del tachimetro: +2,5 pt sulle scritte piccole (non nella versione compatta); maxW = larghezza
        /// disponibile (tessere): il corpo si riduce quanto basta per non uscire dal riquadro.</summary>
        private static void T(SKCanvas c, string s, float x, float y, SKColor col, float size, int face = 0, SKTextAlign a = SKTextAlign.Center, float maxW = 0)
        {
            using var f = new SKFont(Face(face), _small ? size : ChartText.Size(size)); using var p = new SKPaint { Color = col, IsAntialias = true };
            if (maxW > 0) { var mw = f.MeasureText(s); if (mw > maxW) f.Size = Math.Max(6, f.Size * maxW / mw); }
            ChartText.Draw(c, s, x, y, a, f, p);
        }
        private static SKPoint P(float cx, float cy, float r, float deg) { var a = deg * Math.PI / 180; return new SKPoint(cx + r * (float)Math.Cos(a), cy + r * (float)Math.Sin(a)); }

        /// <summary>Disegna il tachimetro. compact = versione piccola per tabelle e riepiloghi (niente riquadro letture).</summary>
        public static byte[] Render(GaugeState s, int w, int h, float scale = 2, bool compact = false, bool light = false)
        {
            _small = compact;
            SKColor BgC = light ? SKColors.White : Bg, PanelC = light ? SKColor.Parse("#F4F7F2") : Panel, TrackC = light ? SKColor.Parse("#CBD5E1") : Track;
            SKColor AccentC = light ? SKColor.Parse("#3F6B00") : Accent, VioletC = light ? SKColor.Parse("#5B21B6") : Violet, CyanC = light ? SKColor.Parse("#0369A1") : Cyan;
            SKColor TextC = light ? SKColor.Parse("#0F172A") : Text, DimC = light ? SKColor.Parse("#334155") : Dim;
            SKColor ShadeC = light ? SKColor.Parse("#B45309") : Shade, OrangeC = light ? SKColor.Parse("#B45309") : SKColor.Parse("#F59E0B");
            SKColor LimitTickC = light ? SKColor.Parse("#92400E") : SKColor.Parse("#B7791F");
            using var bmp = new SKBitmap((int)(w * scale), (int)(h * scale));
            using (var c = new SKCanvas(bmp))
            {
                c.Scale(scale); c.Clear(BgC);
                double fs = s.FullScale > 0 ? s.FullScale : 1000;
                float stripH = compact ? 0 : Math.Min(86, h * 0.24f);
                float top = compact ? 16 : 44;
                float r = Math.Min(w * (compact ? 0.40f : 0.36f), (h - stripH - top - (compact ? 4 : 8)) / (compact ? 1.80f : 1.92f));
                float cx = w / 2f, cy = top + r;
                float thick = Math.Max(6, r * 0.13f);
                var rect = new SKRect(cx - r, cy - r, cx + r, cy + r);

                // matrice: righe sottili di sfondo
                using (var gp = new SKPaint { Color = new SKColor(0xB0, 0xFF, 0x00, 10), StrokeWidth = 1 })
                    for (float y = 0; y < h; y += 4) c.DrawLine(0, y, w, y, gp);

                if (!compact && s.ScaleCaption.Length > 0) T(c, s.ScaleCaption, 12, 18, DimC, 11.5f, 0, SKTextAlign.Left);
                if (!compact && s.Phase.Length > 0) T(c, s.Phase, w - 12, 18, s.Done ? AccentC : TextC, 11.5f, 1, SKTextAlign.Right);

                using (var tp = new SKPaint { Color = TrackC, Style = SKPaintStyle.Stroke, StrokeWidth = thick, IsAntialias = true, StrokeCap = SKStrokeCap.Butt })
                    c.DrawArc(rect, Start, Sweep, false, tp);

                // zona oltre il limite misurabile
                bool over = fs > s.MeasuredLimit + 0.5;
                if (over)
                {
                    float a0 = Start + Sweep * (float)Frac(s.MeasuredLimit, fs);
                    using var sp = new SKPaint { Color = ShadeC, Style = SKPaintStyle.Stroke, StrokeWidth = thick, IsAntialias = true };
                    c.DrawArc(rect, a0, Start + Sweep - a0, false, sp);
                    using var hp = new SKPaint { Color = new SKColor(0xF5, 0x9E, 0x0B, 110), Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f, IsAntialias = true };
                    for (float a = a0 + 4; a < Start + Sweep; a += 5) c.DrawLine(P(cx, cy, r - thick / 2, a), P(cx, cy, r + thick / 2, a - 3), hp);
                    using var lp = new SKPaint { Color = OrangeC, StrokeWidth = 2.5f, IsAntialias = true };
                    c.DrawLine(P(cx, cy, r - thick * 0.9f, a0), P(cx, cy, r + thick * 0.9f, a0), lp);
                }

                // arco illuminato fino al valore
                var val = s.Value;
                if (val > 0)
                {
                    float sw = Sweep * (float)Math.Min(1.0, Frac(val, fs));
                    var col = s.Active == "up" ? VioletC : AccentC;
                    using var glow = new SKPaint { Color = col.WithAlpha(90), Style = SKPaintStyle.Stroke, StrokeWidth = thick * 1.25f, IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 5) };
                    c.DrawArc(rect, Start, sw, false, glow);
                    using var ap = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = thick, IsAntialias = true,
                        Shader = SKShader.CreateSweepGradient(new SKPoint(cx, cy), new[] { col.WithAlpha(120), col, col }, new[] { 0f, 0.5f, 1f }, SKShaderTileMode.Clamp, Start - 5, Start + Sweep) };
                    c.DrawArc(rect, Start, sw, false, ap);
                }

                // tacche ed etichette
                var ticks = Ticks(fs);
                for (int i = 0; i < ticks.Length; i++)
                {
                    float a = Start + Sweep * i / (ticks.Length - 1);
                    using var kp = new SKPaint { Color = DimC, StrokeWidth = 1.6f, IsAntialias = true };
                    c.DrawLine(P(cx, cy, r - thick / 2 - 2, a), P(cx, cy, r - thick / 2 - (compact ? 5 : 9), a), kp);
                    if (i < ticks.Length - 1)
                        for (int k = 1; k < 5; k++) { float b = a + Sweep / (ticks.Length - 1) * k / 5; using var mp = new SKPaint { Color = DimC.WithAlpha(110), StrokeWidth = 1, IsAntialias = true }; c.DrawLine(P(cx, cy, r - thick / 2 - 2, b), P(cx, cy, r - thick / 2 - 5, b), mp); }
                    var lpnt = P(cx, cy, r - thick / 2 - (compact ? 13 : 22), a);
                    bool beyond = over && ticks[i] > s.MeasuredLimit + 0.5;
                    T(c, Short(ticks[i]), lpnt.X, lpnt.Y + (compact ? 3 : 4), beyond ? LimitTickC : TextC, compact ? 7.5f : Math.Max(9, r * 0.075f), 0);
                }
                if (over && !compact)
                {
                    var a0 = Start + Sweep * (float)Frac(s.MeasuredLimit, fs);
                    var q = P(cx, cy, r + thick + 8, a0);
                    T(c, s.LinkMbps == (long)s.MeasuredLimit ? "link 1G · limite misura" : "limite misura 1G", q.X, q.Y, OrangeC, 9.5f, 1);
                }

                // segno del link negoziato
                if (s.LinkMbps > 0)
                {
                    float a = Start + Sweep * (float)Math.Min(1.0, Frac(s.LinkMbps, fs));
                    var tip = P(cx, cy, r + thick / 2 + 1, a); var b1 = P(cx, cy, r + thick / 2 + 11, a - 3.5f); var b2 = P(cx, cy, r + thick / 2 + 11, a + 3.5f);
                    using var path = new SKPath(); path.MoveTo(tip); path.LineTo(b1); path.LineTo(b2); path.Close();
                    using var fp = new SKPaint { Color = CyanC, IsAntialias = true }; c.DrawPath(path, fp);
                    if (!compact && !(over && s.LinkMbps == (long)s.MeasuredLimit)) { var q = P(cx, cy, r + thick / 2 + 24, a); T(c, "link " + Short(s.LinkMbps), q.X, q.Y + 4, CyanC, 9.5f, 1); }
                }

                // segno della taratura (tetto reale della catena di misura)
                var baseV = s.LinkOnly ? -1 : s.BaseFor(s.Active == "up" || s.Active == "both" ? s.Active : s.Value >= 0 && s.Value == s.Up && s.Down < 0 ? "up" : "down");
                if (baseV > 0)
                {
                    float a = Start + Sweep * (float)Math.Min(1.0, Frac(baseV, fs));
                    using var bp = new SKPaint { Color = SKColors.White, StrokeWidth = compact ? 2 : 3, IsAntialias = true };
                    c.DrawLine(P(cx, cy, r - thick / 2 - 3, a), P(cx, cy, r + thick / 2 + 3, a), bp);
                    using var bd = new SKPaint { Color = SKColors.White, IsAntialias = true };
                    c.DrawCircle(P(cx, cy, r - thick / 2 - (compact ? 4 : 6), a), compact ? 2 : 3, bd);
                    if (!compact)
                    {
                        bool nearLink = s.LinkMbps > 0 && Math.Abs(Frac(baseV, fs) - Math.Min(1.0, Frac(s.LinkMbps, fs))) < 0.07;
                        var q = P(cx, cy, r + thick / 2 + (nearLink ? 40 : 20), a);
                        T(c, "taratura " + Short(baseV), q.X, q.Y + 4, SKColors.White, 9.5f, 1);
                    }
                }

                // lancette: vedi DrawNeedle (stessa sagoma per download e upload); perno circolare pieno
                float Ang(double v) => Start + Sweep * (float)Math.Min(1.02, Frac(Math.Max(0, v), fs));
                // alpha14.1: UNA sola funzione per entrambe le lancette (stessa sagoma); download più corta (82%) per vedere entrambe
                // anche con valori uguali; prima l'upload (sotto), poi il download.
                foreach (var nd in Needles(s).Select(n => (n.kind, n.value, color: light ? (n.kind == NeedleKind.Upload ? VioletC : AccentC) : n.color)).OrderBy(x => x.kind == NeedleKind.Download ? 1 : 0)) DrawNeedle(c, cx, cy, r, Ang(nd.value), nd.kind, nd.color);
                using (var hs = new SKPaint { Color = new SKColor(0, 0, 0, 120), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(1f, r * 0.01f)) }) c.DrawCircle(cx + 1, cy + 1.5f, r * 0.075f, hs);
                using (var hub = new SKPaint { IsAntialias = true, Shader = SKShader.CreateRadialGradient(new SKPoint(cx - r * 0.02f, cy - r * 0.02f), r * 0.08f, new[] { SKColor.Parse("#E5ECE6"), SKColor.Parse("#7E8B82") }, SKShaderTileMode.Clamp) })
                    c.DrawCircle(cx, cy, r * 0.07f, hub);
                using (var hub2 = new SKPaint { Color = PanelC, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, r * 0.008f) }) c.DrawCircle(cx, cy, r * 0.07f, hub2);
                // marcatore «perno» ex-anello: anello sottile del colore principale attorno al perno pieno
                using (var ring = new SKPaint { Color = AccentC.WithAlpha(160), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1f, r * 0.01f) }) c.DrawCircle(cx, cy, r * 0.095f, ring);

                // lettura numerica
                var orange = OrangeC;
                if (compact)
                {
                    float vy = cy + r * 0.40f;
                    if (s.LinkOnly) { T(c, s.LinkMbps > 0 ? Short(s.LinkMbps) : "—", cx, vy, CyanC, r * 0.27f, 2); T(c, "throughput n.m.", cx, vy + r * 0.21f, orange, 6.8f, 1); }
                    else
                    {
                        T(c, s.Value >= 0 ? N(s.Value) : "—", cx, vy, s.Active == "up" ? VioletC : AccentC, r * 0.25f, 2);
                        T(c, s.Up >= 0 || s.Down >= 0 ? "↓" + N(s.Down) + "  ↑" + N(s.Up) : "Mbit/s", cx, vy + r * 0.21f, TextC, 6.8f, 1);
                    }
                    if (over) T(c, "oltre 1 Gbit/s non misurato", cx, h - 4, orange, 6.6f, 0);
                }
                else
                {
                    float ry = cy + r * 0.46f, fs1 = Math.Max(10, r * 0.072f);
                    if (s.LinkOnly)
                    {
                        T(c, s.LinkMbps > 0 ? Short(s.LinkMbps).Replace("G", "") : "—", cx, ry, CyanC, r * 0.32f, 2);
                        T(c, s.LinkMbps >= 1000 ? "Gbit/s negoziati" : "Mbit/s negoziati", cx, ry + r * 0.16f, DimC, fs1, 0);
                        T(c, "throughput non misurato: serve un server di test", cx, ry + r * 0.31f, orange, fs1, 1);
                    }
                    else
                    {
                        T(c, s.Value >= 0 ? N(s.Value) : "—", cx, ry, s.Active == "up" ? VioletC : AccentC, r * 0.34f, 2);
                        var pc = baseV > 0 ? GaugeState.Pct(s.Value, baseV) : "";
                        T(c, "Mbit/s" + (s.Caption.Length > 0 ? " · " + s.Caption : "") + (pc.Length > 0 ? " · " + pc.Replace("tar.", "taratura") : ""), cx, ry + r * 0.24f, DimC, fs1, 0);
                    }
                    if (over) T(c, "oltre 1 Gbit/s non misurato in questa versione", cx, ry + r * (s.LinkOnly ? 0.45f : 0.38f), orange, fs1 * 0.95f, 0);
                }

                // riquadro letture
                if (!compact)
                {
                    // alpha13: PING · DOWNLOAD · UPLOAD · JITTER (colore per soglia, come il grafico del ping); ENTRAMBI solo verso server di test/iperf3
                    var list = new List<(string k, string cap, string v, string unit, SKColor col)>
                    {
                        ("ping", "PING", double.IsNaN(s.Ping) ? "—" : s.Ping < 0 ? "perso" : s.Ping.ToString("0.0", It), "ms" + (double.IsNaN(s.PingMin) ? "" : " · min " + s.PingMin.ToString("0.0", It)), CyanC),
                        ("down", "DOWNLOAD", s.LinkOnly ? "n.m." : N(s.Down), s.BaseDown > 0 && s.Down >= 0 ? "Mbit/s · " + GaugeState.Pct(s.Down, s.BaseDown) : "Mbit/s · download", AccentC),
                        ("up", "UPLOAD", s.LinkOnly ? "n.m." : N(s.Up), s.BaseUp > 0 && s.Up >= 0 ? "Mbit/s · " + GaugeState.Pct(s.Up, s.BaseUp) : "Mbit/s · upload", VioletC),
                        ("jitter", "JITTER", double.IsNaN(s.Jitter) || s.Jitter < 0 ? "—" : s.Jitter.ToString(s.Jitter < 10 ? "0.00" : "0.0", It), "ms · " + PingChart.Level(s.Jitter, true), PingChart.JitterColor(s.Jitter, light)),
                    };
                    if (s.ShowBoth) list.Add(("both", "ENTRAMBI", s.LinkOnly ? "n.m." : N(s.Both), "Mbit/s · full duplex", TextC));
                    var cells = list.ToArray();
                    float y0 = h - stripH + 4, cw = (w - 24) / (float)cells.Length;
                    for (int i = 0; i < cells.Length; i++)
                    {
                        float x = 12 + i * cw; var cc = cells[i];
                        bool act = s.Active == cc.k;
                        using var bp = new SKPaint { Color = act ? cc.col.WithAlpha(40) : PanelC, IsAntialias = true };
                        c.DrawRoundRect(new SKRect(x + 3, y0, x + cw - 3, h - 8), 6, 6, bp);
                        if (act) { using var bo = new SKPaint { Color = cc.col, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true }; c.DrawRoundRect(new SKRect(x + 3, y0, x + cw - 3, h - 8), 6, 6, bo); }
                        float hh = h - 8 - y0;
                        T(c, cc.cap, x + cw / 2, y0 + hh * 0.26f, act ? cc.col : DimC, Math.Min(11, hh * 0.15f), 1, SKTextAlign.Center, cw - 8);
                        T(c, cc.v, x + cw / 2, y0 + hh * 0.66f, cc.col, Math.Min(26, hh * 0.36f), 2, SKTextAlign.Center, cw - 8);
                        T(c, cc.unit, x + cw / 2, y0 + hh * 0.90f, DimC, Math.Min(9.5f, hh * 0.12f), 0, SKTextAlign.Center, cw - 8);
                    }
                }
                if (!compact && s.Footer.Length > 0) T(c, s.Footer, w - 12, h - stripH - 6, DimC, 9, 0, SKTextAlign.Right);
                c.Flush();
            }
            using var img = SKImage.FromBitmap(bmp); using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray();
        }

        /// <summary>Lancetta di download (verde lime) o di upload (viola).</summary>
        public enum NeedleKind { Download, Upload }
        /// <summary>Rapporto di lunghezza download/upload (alpha14.1): stessa forma, download un po' più corta.</summary>
        public const float DownloadRatio = 0.82f;
        public static float NeedleLength(float r, NeedleKind k) => r * 0.84f * (k == NeedleKind.Download ? DownloadRatio : 1f);
        public static SKColor NeedleColor(NeedleKind k) => k == NeedleKind.Upload ? Violet : Accent;

        /// <summary>Lancette da disegnare: la principale (download, o upload durante la fase upload / se c'è solo l'upload)
        /// e la secondaria (sempre l'upload del risultato). Colore per misura: download lime, upload viola.</summary>
        public static List<(NeedleKind kind, double value, SKColor color)> Needles(GaugeState s)
        {
            var l = new List<(NeedleKind, double, SKColor)>();
            if (s.LinkOnly) return l;
            bool mainUp = s.Active == "up" || (s.Down < 0 && s.Up >= 0 && Math.Abs(s.Value - s.Up) < 1e-9);
            var mk = mainUp ? NeedleKind.Upload : NeedleKind.Download;
            l.Add((mk, s.Value, NeedleColor(mk)));
            if (s.Secondary >= 0 && mk == NeedleKind.Download) l.Add((NeedleKind.Upload, s.Secondary, NeedleColor(NeedleKind.Upload)));
            return l;
        }

        /// <summary>Sagoma unica in stile altimetro aeronautico (alpha14): sottile e dritta a lati paralleli, punta leggermente
        /// appuntita, piccola coda oltre il perno. Coordinate locali: x lungo la lancetta (0 = perno), y di lato. Solo la lunghezza
        /// cambia fra download e upload; larghezza, punta e coda sono identiche. In funzione del raggio: uguale a ogni DPI.</summary>
        public static SKPoint[] NeedleShape(float r, NeedleKind k)
        {
            float len = NeedleLength(r, k), hw = Math.Max(1.3f, r * 0.0135f), tail = r * 0.17f, shoulder = len - hw * 3.2f;
            return new[] { new SKPoint(-tail, -hw * 1.25f), new SKPoint(shoulder, -hw), new SKPoint(len, -hw * 0.35f), new SKPoint(len, hw * 0.35f), new SKPoint(shoulder, hw), new SKPoint(-tail, hw * 1.25f) };
        }
        public static SKPath NeedlePath(float cx, float cy, float r, float angleDeg, NeedleKind k)
        {
            var rad = angleDeg * Math.PI / 180; float ux = (float)Math.Cos(rad), uy = (float)Math.Sin(rad);
            var pts = NeedleShape(r, k).Select(p => new SKPoint(cx + ux * p.X - uy * p.Y, cy + uy * p.X + ux * p.Y)).ToArray();
            var path = new SKPath(); path.AddPoly(pts, true); return path;
        }
        /// <summary>Unico punto di disegno delle lancette (schermo, speed test, test cavo, immagini di PDF/HTML): ombra, riempimento, bordo.</summary>
        public static void DrawNeedle(SKCanvas c, float cx, float cy, float r, float angleDeg, NeedleKind k, SKColor col)
        {
            using var path = NeedlePath(cx, cy, r, angleDeg, k);
            using (var sh = new SKPaint { Color = new SKColor(0, 0, 0, 110), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, Math.Max(1.2f, r * 0.012f)) })
            { c.Save(); c.Translate(r * 0.012f + 0.8f, r * 0.018f + 1f); c.DrawPath(path, sh); c.Restore(); }
            using var np = new SKPaint { Color = col, IsAntialias = true }; c.DrawPath(path, np);
            using var edge = new SKPaint { Color = new SKColor(0, 0, 0, 90), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(0.6f, r * 0.004f) }; c.DrawPath(path, edge);
        }

        public static GaugeState FromEntry(CableSessionEntry e)
        {
            if (e.Result != null) { var g0 = FromCable(e.Result); return g0; }
            var g = new GaugeState { FullScale = e.ScaleMbps > 0 ? e.ScaleMbps : CableEvaluator.DefaultScale(e.Category), LinkOnly = e.Mode == "Solo link", LinkMbps = e.LinkMbps, Down = e.TcpDown, Up = e.TcpUp, Both = e.BidirMbps,
                Ping = e.PingMs >= 0 ? e.PingMs : double.NaN, Jitter = e.JitterMs >= 0 ? e.JitterMs : double.NaN, ShowBoth = e.Mode != "Solo link", Done = true, Active = "done", Phase = "completata", BaseDown = e.BaseDown, BaseUp = e.BaseUp };
            g.Value = g.Down >= 0 ? g.Down : g.Up; g.Secondary = g.Down >= 0 ? g.Up : -1; g.Caption = g.Down >= 0 ? "download" : "";
            return g;
        }

        /// <summary>Stato finale di un test cavo: lancetta sul download, seconda lancetta sull'upload, letture ferme.</summary>
        public static GaugeState FromCable(CableTestResult r)
        {
            var c = r.Config;
            var g = new GaugeState { FullScale = CableEvaluator.Scale(c), ScaleCaption = CableEvaluator.ScaleCaption(c), LinkOnly = r.LinkOnly, Done = true, Active = "done",
                ShowBoth = !r.LinkOnly, LinkMbps = CableEvaluator.PlausibleSpeed(CableEvaluator.LinkFor(r)?.SpeedMbps ?? 0), Phase = r.Interrupted ? "interrotta" : "completata",
                BaseDown = c.BaselineDown > 0 ? c.BaselineDown : -1, BaseUp = c.BaselineUp > 0 ? c.BaselineUp : -1 };
            var td = r.Phases.FirstOrDefault(p => p.Ran && !p.Udp && !p.Bidir && !p.Up); var tu = r.Phases.FirstOrDefault(p => p.Ran && !p.Udp && !p.Bidir && p.Up);
            var bu = r.Phases.FirstOrDefault(p => p.Ran && p.Bidir && p.Up); var bd = r.Phases.FirstOrDefault(p => p.Ran && p.Bidir && !p.Up);
            g.Down = td?.Mbps ?? -1; g.Up = tu?.Mbps ?? -1; g.Both = bu != null || bd != null ? (bu?.Mbps ?? 0) + (bd?.Mbps ?? 0) : -1;
            var ping = r.IdlePing?.Received > 0 ? r.IdlePing : r.LoadPing?.Received > 0 ? r.LoadPing : r.LargePing?.Received > 0 ? r.LargePing : null;   // alpha16.6: ripiego sul ping sotto carico
            if (ping != null) { g.Ping = ping.Median; g.Jitter = ping.Jitter; g.PingMin = ping.Rtts.Where(x => x >= 0).DefaultIfEmpty(double.NaN).Min(); }
            var udpJ = r.Phases.Where(p => p.Ran && p.Udp && p.JitterMs >= 0).Select(p => p.JitterMs).DefaultIfEmpty(-1).Max();
            if (udpJ >= 0) g.Jitter = udpJ; // jitter UDP della prova, quando c'è (stesso valore della tabella)
            g.Value = g.Down >= 0 ? g.Down : g.Up; g.Secondary = g.Down >= 0 ? g.Up : -1; g.Caption = g.Down >= 0 ? "download" : g.Up >= 0 ? "upload" : "";
            return g;
        }
    }
}
