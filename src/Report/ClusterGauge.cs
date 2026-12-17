// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Globalization;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// ANTEPRIMA (non in release): tachimetro doppio a segmenti, stile quadro digitale sportivo semplificato, tavolozza iSINAPSi.
    /// Semicerchio SUPERIORE = DOWNLOAD (verde acido), semicerchio INFERIORE = UPLOAD (viola iSINAPSi); entrambi riempiti da
    /// sinistra a destra (0 a sinistra, 1000 a destra), zona alta 900–1000 rossa, segno di taratura su ciascun arco.
    /// Al centro DOWNLOAD (verde) sopra e UPLOAD (viola) sotto, ciascuno con Mbit/s e (MB/s). Tutti i numeri in stile
    /// 7 segmenti disegnato con poligoni (nessun font esterno). Stessa firma di SpeedGauge.Render.
    /// Prestazioni: livello statico (sfondo, cornice, segmenti spenti, linee interne, numeri di scala, etichette fisse) in una
    /// SKPicture registrata una volta; per aggiornamento solo segmenti attivi, valori centrali e segni di taratura.
    /// Piatto: niente bagliori, sfocature, ombre o gradienti. SKPaint/SKPath riusati.
    /// </summary>
    public static class ClusterGauge
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

        private sealed class Pal
        {
            public SKColor Bg, Face, Frame, Inactive, InactiveRed, Down, Up, Red, RedText, Text, Dim, Cal;
        }
        // tavolozza iSINAPSi: UI/Ui.cs (#0F172A, #0B1220, #334155, #6D28D9, #B0FF00, #E2E8F0, #94A3B8), CableReport.VerdictColor (#DC2626, #4D7C0F)
        private static readonly Pal Dark = new Pal
        {
            Bg = SKColor.Parse("#0F172A"), Face = SKColor.Parse("#0B1220"), Frame = SKColor.Parse("#334155"),
            Inactive = SKColor.Parse("#334155"), InactiveRed = SKColor.Parse("#5B2330"),
            Down = SKColor.Parse("#B0FF00"), Up = SKColor.Parse("#8B5CF6"), Red = SKColor.Parse("#DC2626"), RedText = SKColor.Parse("#F87171"),
            Text = SKColor.Parse("#E2E8F0"), Dim = SKColor.Parse("#94A3B8"), Cal = SKColor.Parse("#F8FAFC"),
        };
        private static readonly Pal Light = new Pal
        {
            Bg = SKColors.White, Face = SKColors.White, Frame = SKColor.Parse("#CBD5E1"),
            Inactive = SKColor.Parse("#E2E8F0"), InactiveRed = SKColor.Parse("#FECACA"),
            Down = SKColor.Parse("#4D7C0F"), Up = SKColor.Parse("#6D28D9"), Red = SKColor.Parse("#DC2626"), RedText = SKColor.Parse("#DC2626"),
            Text = SKColor.Parse("#0F172A"), Dim = SKColor.Parse("#475569"), Cal = SKColor.Parse("#0F172A"),
        };

        // un solo arco superiore di 200° (170° → 370°), da sinistra a destra; due fasce concentriche parallele
        private const float Start = 170f, ArcSweep = 200f;
        private const int SegFull = 100;     // 1 segmento ogni 10 Mbit/s su scala 1000 (100 segmenti per arco)
        private const float R0Below = 0.42f;      // estensione del contenuto sotto il centro, in raggi          // per fascia (40 Mbit/s ciascuno su scala 1000)

        // ---- risorse riusate ----
        private static SKTypeface? _face;
        private static SKTypeface Face()
        {
            if (_face != null) return _face;
            try { using var s = typeof(SpeedGauge).Assembly.GetManifestResourceStream("font.DejaVuSans-Bold.ttf"); if (s != null) _face = SKTypeface.FromStream(s); } catch { }
            return _face ??= SKTypeface.Default;
        }
        [ThreadStatic] private static SKPaint? _fill, _stroke, _text;
        [ThreadStatic] private static SKFont? _font;
        [ThreadStatic] private static SKPath? _pa, _pr, _seg;
        [ThreadStatic] private static SKBitmap? _outBmp;
        [ThreadStatic] private static SKCanvas? _outCanvas;
        private static SKPaint Fill => _fill ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        private static SKPaint Stroke => _stroke ??= new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Miter };
        private static SKPaint TextP => _text ??= new SKPaint { IsAntialias = true };
        private static SKFont Font => _font ??= new SKFont(Face()) { Subpixel = true };

        private static SKPoint P(float cx, float cy, float r, float deg) { var a = deg * Math.PI / 180; return new SKPoint(cx + r * (float)Math.Cos(a), cy + r * (float)Math.Sin(a)); }
        private static double Frac(double v, double fs) => fs <= 0 || double.IsNaN(v) || v <= 0 ? 0 : Math.Min(1.0, v / fs);
        private static string Short(double mbps) => mbps >= 1000 ? (mbps / 1000).ToString("0.#", It) + "G" : mbps.ToString("0.#", It);

        /// <summary>Testo (etichette, unità): DejaVu Sans Bold incorporato nell'app. ls = spaziatura extra fra lettere (in em).</summary>
        private static void T(SKCanvas c, string s, float x, float y, SKColor col, float size, SKTextAlign a = SKTextAlign.Center)
        {
            if (string.IsNullOrEmpty(s)) return;
            var f = Font; f.Size = size; var p = TextP; p.Color = col; p.Style = SKPaintStyle.Fill;
            c.DrawText(s, x, y, a, f, p);
        }
        private static float TW(string s, float size) { var f = Font; f.Size = size; return f.MeasureText(s); }

        // ------------------------------------------------------------------ cifre a 7 segmenti
        // bit: 1=a (alto) 2=b (alto dx) 4=c (basso dx) 8=d (basso) 16=e (basso sx) 32=f (alto sx) 64=g (centro)
        private static readonly int[] SegMap = { 0x3F, 0x06, 0x5B, 0x4F, 0x66, 0x6D, 0x7D, 0x07, 0x7F, 0x6F };
        private const float DigitW = 0.58f, DigitGap = 0.16f, CommaW = 0.30f;

        private static void HSeg(SKPath p, float x0, float x1, float yc, float t)
        {
            float h = t / 2;
            p.MoveTo(x0, yc); p.LineTo(x0 + h, yc - h); p.LineTo(x1 - h, yc - h); p.LineTo(x1, yc); p.LineTo(x1 - h, yc + h); p.LineTo(x0 + h, yc + h); p.Close();
        }
        private static void VSeg(SKPath p, float xc, float y0, float y1, float t)
        {
            float h = t / 2;
            p.MoveTo(xc, y0); p.LineTo(xc + h, y0 + h); p.LineTo(xc + h, y1 - h); p.LineTo(xc, y1); p.LineTo(xc - h, y1 - h); p.LineTo(xc - h, y0 + h); p.Close();
        }

        /// <summary>Aggiunge una cifra 7 segmenti al percorso; origine (x, y) = angolo alto-sinistra; altezza h.</summary>
        private static void Digit(SKPath p, int d, float x, float y, float h)
        {
            if (d == 1) { One(p, x, y, h); return; }
            int m = SegMap[d]; float w = DigitW * h, t = 0.135f * h, s = 0.035f * h;
            float xl = x + t / 2, xr = x + w - t / 2;
            if ((m & 1) != 0) HSeg(p, x + s, x + w - s, y + t / 2, t);                       // a
            if ((m & 64) != 0) HSeg(p, x + s, x + w - s, y + h / 2, t);                      // g
            if ((m & 8) != 0) HSeg(p, x + s, x + w - s, y + h - t / 2, t);                   // d
            if ((m & 32) != 0) VSeg(p, xl, y + s, y + h / 2 - s, t);                         // f
            if ((m & 2) != 0) VSeg(p, xr, y + s, y + h / 2 - s, t);                          // b
            if ((m & 16) != 0) VSeg(p, xl, y + h / 2 + s, y + h - s, t);                     // e
            if ((m & 4) != 0) VSeg(p, xr, y + h / 2 + s, y + h - s, t);                      // c
        }

        /// <summary>«1» più leggibile: asta centrata un po' più spessa e piccola bandierina obliqua in alto a sinistra (a piccole dimensioni il solo lato destro sembrava un trattino).</summary>
        private static void One(SKPath p, float x, float y, float h)
        {
            float w = DigitW * h, t = 0.135f * h * 1.35f, s = 0.035f * h, xc = x + w * 0.60f, hh = t / 2;
            p.MoveTo(xc - hh, y + s); p.LineTo(xc + hh, y + s); p.LineTo(xc + hh, y + h - s); p.LineTo(xc - hh, y + h - s); p.Close();
            float fy = y + 0.30f * h;
            p.MoveTo(xc - hh, y + s); p.LineTo(xc - hh, y + s + t * 1.15f); p.LineTo(x + w * 0.06f, fy + t * 0.55f); p.LineTo(x + w * 0.06f, fy - t * 0.45f); p.Close();
        }

        private static float NumWidth(string s, float h)
        {
            float w = 0;
            foreach (var ch in s) w += ch == ',' ? CommaW * h : (DigitW + DigitGap) * h;
            return w - DigitGap * h;
        }

        /// <summary>Numero 7 segmenti. a: allineamento orizzontale rispetto a x; yTop = bordo superiore.</summary>
        private static void Num(SKCanvas c, string s, float x, float yTop, float h, SKColor col, SKTextAlign a = SKTextAlign.Center)
        {
            var p = _seg ??= new SKPath(); p.Reset();
            float w = NumWidth(s, h);
            float cx = a == SKTextAlign.Center ? x - w / 2 : a == SKTextAlign.Right ? x - w : x;
            foreach (var ch in s)
            {
                if (ch == ',')
                {
                    float cw = 0.13f * h;
                    p.MoveTo(cx + 0.04f * h, yTop + h - cw); p.LineTo(cx + 0.04f * h + cw, yTop + h - cw);
                    p.LineTo(cx + 0.04f * h + cw * 0.7f, yTop + h + cw * 0.9f); p.LineTo(cx + 0.04f * h - cw * 0.2f, yTop + h + cw * 0.9f); p.Close();
                    cx += CommaW * h;
                }
                else if (ch >= '0' && ch <= '9') { Digit(p, ch - '0', cx, yTop, h); cx += (DigitW + DigitGap) * h; }
                else if (ch == '—') { HSeg(p, cx, cx + DigitW * h, yTop + h / 2, 0.135f * h); cx += (DigitW + DigitGap) * h; }
            }
            var f = Fill; f.Color = col; c.DrawPath(p, f);
        }

        private static string Val(double v) => v < 0 || double.IsNaN(v) ? "—" : v == 0 ? "0" : v >= 100 ? v.ToString("0", It) : v.ToString("0.0", It);
        private static string MBs(double v) => v < 0 || double.IsNaN(v) ? "—" : (v / 8.0).ToString("0.0", It);
        private static string ScaleNum(double v, double fs) => fs > 1000 ? (v / 1000).ToString("0.#", It) : v.ToString("0", It);

        // ------------------------------------------------------------------ geometria
        private sealed class Geo
        {
            public int W, H; public bool Compact;
            public float Cx, Cy;
            public float RoOut, RiOut;   // fascia esterna = DOWNLOAD
            public float RoIn, RiIn;     // fascia interna = UPLOAD
            public float Rlab; public int Seg = SegFull; public float GapFrac = 0.22f;           // raggio dei numeri di scala (dentro la fascia interna)
        }

        private static Geo Layout(int w, int h, bool compact)
        {
            var g = new Geo { W = w, H = h, Compact = compact }; g.GapFrac = compact ? 0.30f : 0.22f;
            float top = compact ? 4 : 14, bottom = h - (compact ? 3 : 6);
            float side = compact ? w * 0.03f : w * 0.125f;          // spazio laterale per PING / JITTER (versione completa)
            float k = (float)Math.Sin(10 * Math.PI / 180);          // l'arco di 200° scende di sin(10°)·R sotto il centro
            float cos10 = (float)Math.Cos(10 * Math.PI / 180);
            // altezza: dal bordo superiore agli estremi dell'arco = R (1 + k); sotto gli estremi resta spazio per il blocco UPLOAD
            // il blocco centrale (DOWNLOAD sopra, UPLOAD sotto) scende sotto gli estremi dell'arco: ~0,42 R sotto il centro
            // altezza disponibile dal bordo superiore alla base del contenuto (cy + R0Below·R); margine per le didascalie in alto
            float capTop = compact ? 0 : 4;
            float rByH = (bottom - top - capTop) / (1 + R0Below);
            float rByW = (w / 2f - side) / cos10;
            float R = Math.Min(rByH, rByW);
            g.RoOut = R;
            // centra verticalmente l'insieme (arco + blocco centrale)
            float contentH = R * (1 + R0Below);
            top += capTop + Math.Max(0, (bottom - top - capTop - contentH) / 2f);
            float tOut = Math.Max(compact ? 5f : 9f, R * 0.085f);
            float gap = Math.Max(compact ? 2f : 4f, R * 0.03f);
            float tIn = Math.Max(compact ? 4.5f : 8f, R * 0.075f);
            g.RiOut = R - tOut;
            g.RoIn = g.RiOut - gap;
            g.RiIn = g.RoIn - tIn;
            float nh = compact ? 5.5f : Math.Max(8f, R * 0.055f);
            g.Rlab = g.RiIn - (compact ? 3f : 6f) - nh * 0.7f;
            g.Cx = w / 2f; g.Cy = top + R;
            return g;
        }

        private static void SegQuad(SKPath path, Geo g, float a0, float a1, float ri, float ro)
        {
            path.MoveTo(P(g.Cx, g.Cy, ri, a0)); path.LineTo(P(g.Cx, g.Cy, ro, a0)); path.LineTo(P(g.Cx, g.Cy, ro, a1)); path.LineTo(P(g.Cx, g.Cy, ri, a1)); path.Close();
        }

        /// <summary>Angolo del valore v sull'arco: top = semicerchio superiore (da sinistra 185° in senso orario fino a 355°),
        /// bottom = semicerchio inferiore (da sinistra 175° in senso antiorario fino a 5°). Entrambi da sinistra a destra.</summary>
        /// <summary>Angolo del valore (frazione 0..1): da sinistra (170°) verso destra (370°) passando sopra. Uguale per le due fasce.</summary>
        private static float Ang(double frac)
        {
            float f = (float)Math.Max(0, Math.Min(1, frac));
            return Start + ArcSweep * f;
        }

        private static SKPath FramePath(int w, int h, bool compact)
        {
            float inset = compact ? 2 : 6, cut = Math.Min(w, h) * 0.07f;
            var p = new SKPath();
            p.MoveTo(inset + cut * 1.6f, inset);
            p.LineTo(w - inset - cut * 1.6f, inset);
            p.LineTo(w - inset, inset + cut);
            p.LineTo(w - inset, h - inset - cut);
            p.LineTo(w - inset - cut * 1.6f, h - inset);
            p.LineTo(inset + cut * 1.6f, h - inset);
            p.LineTo(inset, h - inset - cut);
            p.LineTo(inset, inset + cut);
            p.Close();
            return p;
        }

        // ------------------------------------------------------------------ livello statico (cache)
        private sealed class StaticLayer { public SKPicture Pic = null!; public Geo G = null!; public string Key = ""; public double RedFrom; }
        [ThreadStatic] private static StaticLayer? _cache;

        private static StaticLayer Static(GaugeState s, int w, int h, float scale, bool compact, bool light)
        {
            double fs = s.FullScale > 0 ? s.FullScale : 1000;
            double redFrom = fs * 0.9;
            if (s.MeasuredLimit > 0 && s.MeasuredLimit < fs) redFrom = s.MeasuredLimit;
            var key = string.Join("|", w, h, scale.ToString("0.###", CultureInfo.InvariantCulture), compact, light, fs.ToString("0", CultureInfo.InvariantCulture),
                redFrom.ToString("0", CultureInfo.InvariantCulture), compact ? "" : s.ScaleCaption);
            if (_cache != null && _cache.Key == key) return _cache;
            var pal = light ? Light : Dark;
            var g = Layout(w, h, compact);
            using var rec = new SKPictureRecorder();
            var c = rec.BeginRecording(new SKRect(0, 0, w, h));
            c.Clear(pal.Bg);
            DrawStatic(c, g, s, pal, fs, redFrom);
            var pic = rec.EndRecording();
            _cache?.Pic.Dispose();
            _cache = new StaticLayer { Pic = pic, G = g, Key = key, RedFrom = redFrom };
            return _cache;
        }

        private static void DrawStatic(SKCanvas c, Geo g, GaugeState s, Pal pal, double fs, double redFrom)
        {
            bool compact = g.Compact;
            using (var fp = FramePath(g.W, g.H, compact))
            {
                var f = Fill; f.Color = pal.Face; c.DrawPath(fp, f);
                var st = Stroke; st.Color = pal.Frame; st.StrokeWidth = compact ? 1 : 1.6f; c.DrawPath(fp, st);
            }
            if (!compact && s.ScaleCaption.Length > 0) T(c, s.ScaleCaption, 16, 20, pal.Dim, 11.5f, SKTextAlign.Left);

            // segmenti spenti delle due fasce concentriche (normale + zona rossa)
            var pn = new SKPath(); var pr = new SKPath();
            float step = ArcSweep / g.Seg, gap = step * g.GapFrac;
            for (int ring = 0; ring < 2; ring++)
            {
                float ro = ring == 0 ? g.RoOut : g.RoIn, ri = ring == 0 ? g.RiOut : g.RiIn;
                for (int i = 0; i < g.Seg; i++)
                {
                    double vMid = fs * (i + 0.5) / g.Seg;
                    float lo = Ang((double)i / g.Seg) + gap / 2, hi = Ang((double)(i + 1) / g.Seg) - gap / 2;
                    SegQuad(vMid >= redFrom ? pr : pn, g, lo, hi, ri, ro);
                }
            }
            var fill = Fill; fill.Color = pal.Inactive; c.DrawPath(pn, fill); fill.Color = pal.InactiveRed; c.DrawPath(pr, fill);
            pn.Dispose(); pr.Dispose();

            // numeri di scala 7 segmenti, una sola volta, dentro la fascia interna: 0 a sinistra … fondo scala a destra
            int nt = compact ? 5 : 10;
            float nh = compact ? 5.5f : Math.Max(8f, g.RoOut * 0.055f);
            for (int i = 0; i <= nt; i++)
            {
                double v = fs * i / nt;
                var q = P(g.Cx, g.Cy, g.Rlab, Ang((double)i / nt));
                bool red = v >= redFrom - 1e-6 && i > 0;
                Num(c, ScaleNum(v, fs), q.X, q.Y - nh / 2, nh, red ? pal.RedText : pal.Text);
            }
        }

        // ------------------------------------------------------------------ disegno dinamico
        /// <summary>Disegna il tachimetro su una tela già scalata (coordinate logiche w×h).</summary>
        public static void Draw(SKCanvas c, GaugeState s, int w, int h, float scale = 1, bool compact = false, bool light = false)
        {
            var st = Static(s, w, h, scale, compact, light);
            var g = st.G; var pal = light ? Light : Dark;
            double fs = s.FullScale > 0 ? s.FullScale : 1000;
            c.DrawPicture(st.Pic);

            double down = s.LinkOnly ? -1 : s.Down, up = s.LinkOnly ? -1 : s.Up;
            if (!s.LinkOnly && down < 0 && s.Secondary >= 0 && s.Active != "up") down = s.Value;
            if (!s.LinkOnly && up < 0 && s.Secondary >= 0 && s.Active != "up") up = s.Secondary;
            if (!s.LinkOnly && s.Value >= 0 && !s.Done)
            {
                if (s.Active == "down") down = s.Value; else if (s.Active == "up") up = s.Value;
            }

            DrawActive(c, g, pal, true, down, fs, st.RedFrom, pal.Down);
            DrawActive(c, g, pal, false, up, fs, st.RedFrom, pal.Up);

            // segni di taratura su ciascun arco (tratto chiaro che attraversa la fascia dei segmenti)
            if (!s.LinkOnly)
            {
                CalMark(c, g, pal, true, s.BaseDown, fs, compact);
                CalMark(c, g, pal, false, s.BaseUp, fs, compact);
            }

            if (!compact && s.Phase.Length > 0) T(c, s.Phase, w - 16, 20, s.Done ? pal.Down : pal.Text, 11.5f, SKTextAlign.Right);

            // ---- centro: DOWNLOAD sopra (verde), UPLOAD sotto (viola)
            float rIn = g.Rlab - (compact ? 3 : 9);                  // spazio libero dentro i numeri di scala
            float halfH = rIn * 0.80f;                               // metà altezza utile del centro
            float lab = compact ? 6.5f : Math.Max(9f, g.RoOut * 0.058f);
            float unit = compact ? 5.5f : Math.Max(8.5f, g.RoOut * 0.05f);
            float big = compact ? 15f : g.RoOut * 0.20f;
            // vincolo verticale: etichetta + valore + Mbit/s + (MB/s) in ogni metà
            float need = lab + big + unit * 2 + (compact ? 4 : 12);
            if (need > halfH) big *= Math.Max(0.5f, (halfH - lab - unit * 2 - (compact ? 4 : 12)) / big);
            float maxW = rIn * 1.35f;
            float bw = NumWidth("1000", big); if (bw > maxW) big *= maxW / bw;

            CenterBlock(c, g.Cx, g.Cy, -1, "DOWNLOAD", down, pal.Down, pal, lab, big, unit, compact);
            CenterBlock(c, g.Cx, g.Cy, +1, "UPLOAD", up, pal.Up, pal, lab, big, unit, compact);

            // separatore orizzontale sottile fra le due metà
            var stk = Stroke; stk.Color = pal.Frame; stk.StrokeWidth = 1f;
            float sep = rIn * 0.55f;
            c.DrawLine(g.Cx - sep, g.Cy, g.Cx + sep, g.Cy, stk);

            // ---- laterali (versione completa): PING a sinistra, JITTER a destra, numeri 7 segmenti
            if (!compact)
            {
                float lx = (g.Cx - g.RoOut) / 2f, rx = (g.Cx + g.RoOut + w) / 2f;
                float sh = Math.Max(14f, g.RoOut * 0.11f);
                SideStat(c, lx, g.Cy, "PING", double.IsNaN(s.Ping) ? "—" : s.Ping < 0 ? "perso" : s.Ping.ToString("0.0", It), "ms", sh, pal, g.Cx - g.RoOut - 24);
                SideStat(c, rx, g.Cy, "JITTER", double.IsNaN(s.Jitter) || s.Jitter < 0 ? "—" : s.Jitter.ToString(s.Jitter < 10 ? "0.00" : "0.0", It), "ms", sh, pal, w - (g.Cx + g.RoOut) - 24);
            }
        }

        private static void CenterBlock(SKCanvas c, float cx, float cy, int sign, string label, double v, SKColor col, Pal pal, float lab, float big, float unit, bool compact)
        {
            float gp = compact ? 1.5f : 4f;
            if (sign < 0)
            {
                // blocco sopra il centro: dal separatore verso l'alto → (MB/s), Mbit/s, valore, etichetta
                float y = cy - gp * 1.5f;
                y -= unit; T(c, "(" + MBs(v) + " MB/s)", cx, y + unit * 0.8f, pal.Dim, unit);
                y -= gp * 0.5f + unit; T(c, "Mbit/s", cx, y + unit * 0.8f, pal.Text, unit);
                y -= gp * 1.6f + big; Num(c, Val(v), cx, y, big, col);
                y -= gp + lab; T(c, label, cx, y + lab * 0.8f, col, lab);
            }
            else
            {
                float y = cy + gp * 1.5f;
                T(c, label, cx, y + lab * 0.8f, col, lab); y += lab + gp;
                Num(c, Val(v), cx, y, big, col); y += big + gp * 1.6f;
                T(c, "Mbit/s", cx, y + unit * 0.8f, pal.Text, unit); y += unit + gp * 0.5f;
                T(c, "(" + MBs(v) + " MB/s)", cx, y + unit * 0.8f, pal.Dim, unit);
            }
        }

        private static void SideStat(SKCanvas c, float x, float cy, string cap, string val, string unit, float h, Pal pal, float maxW)
        {
            T(c, cap, x, cy - h * 0.9f, pal.Dim, Math.Max(8f, h * 0.55f));
            float hh = h; float nw = NumWidth(val, hh); if (maxW > 0 && nw > maxW) hh *= maxW / nw;
            Num(c, val, x, cy - hh * 0.5f, hh, pal.Text);
            T(c, unit, x, cy + h * 1.4f, pal.Dim, Math.Max(8f, h * 0.5f));
        }

        private static void DrawActive(SKCanvas c, Geo g, Pal pal, bool outer, double v, double fs, double redFrom, SKColor col)
        {
            if (!(v > 0)) return;
            float step = ArcSweep / g.Seg, gap = step * g.GapFrac;
            double fv = Frac(v, fs) * g.Seg;
            int full = (int)Math.Floor(fv + 1e-6);
            var pa = _pa ??= new SKPath(); var pr = _pr ??= new SKPath(); pa.Reset(); pr.Reset();
            for (int i = 0; i < g.Seg && i <= full; i++)
            {
                double f0 = (double)i / g.Seg, f1 = (double)(i + 1) / g.Seg;
                if (i == full) { float part = (float)(fv - full); if (part < 0.08f) break; f1 = f0 + (f1 - f0) * part; }
                float a0 = Ang(f0), a1 = Ang(f1);
                float lo = Math.Min(a0, a1) + gap / 2, hi = Math.Max(a0, a1) - gap / 2;
                if (hi <= lo) continue;
                double vMid = fs * (i + 0.5) / g.Seg;
                SegQuad(vMid >= redFrom ? pr : pa, g, lo, hi, outer ? g.RiOut : g.RiIn, outer ? g.RoOut : g.RoIn);
            }
            var fill = Fill; fill.Color = col; c.DrawPath(pa, fill); fill.Color = pal.Red; c.DrawPath(pr, fill);
        }

        /// <summary>Segno di taratura: tratto radiale chiaro che attraversa solo la fascia corrispondente (esterna DOWNLOAD, interna UPLOAD).</summary>
        private static void CalMark(SKCanvas c, Geo g, Pal pal, bool outer, double b, double fs, bool compact)
        {
            if (!(b > 0)) return;
            float a = Ang(Frac(b, fs));
            var stk = Stroke; stk.Color = pal.Cal; stk.StrokeWidth = compact ? 1.3f : 2.4f;
            float r0 = outer ? g.RiOut : g.RiIn, r1 = outer ? g.RoOut : g.RoIn;
            c.DrawLine(P(g.Cx, g.Cy, r0 - 0.5f, a), P(g.Cx, g.Cy, r1 + 0.5f, a), stk);
        }

        /// <summary>Stessa firma di SpeedGauge.Render: PNG del tachimetro.</summary>
        public static byte[] Render(GaugeState s, int w, int h, float scale = 2, bool compact = false, bool light = false)
        {
            int pw = (int)(w * scale), ph = (int)(h * scale);
            if (_outBmp == null || _outBmp.Width != pw || _outBmp.Height != ph) { _outBmp?.Dispose(); _outBmp = new SKBitmap(pw, ph); _outCanvas?.Dispose(); _outCanvas = new SKCanvas(_outBmp); }
            var c = _outCanvas!;
            c.Save(); c.Scale(scale); Draw(c, s, w, h, scale, compact, light); c.Restore(); c.Flush();
            using var px = _outBmp.PeekPixels(); using var d = px.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray();
        }
    }
}
