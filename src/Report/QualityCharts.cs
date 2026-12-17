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
    /// Linea temporale di «Qualità rete» in stile «power quality» (alpha13): riferimento a vuoto azzurro liscio, latenza reale
    /// arancione spessa e smussata, anomalie annotate sulla curva (Picco, Jitter, Perdita, Interruzione, Bufferbloat, Roaming Wi-Fi)
    /// con etichette che non si sovrappongono. Tema iSINAPSi (sfondo nero, testo «Matrix»), stesso disegno a schermo e negli export.
    /// </summary>
    public static class QualityCharts
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public static readonly SKColor Bg = SKColor.Parse("#050A07"), Grid = SKColor.Parse("#16241A"), Matrix = SKColor.Parse("#B0FF00"), TextC = SKColor.Parse("#C8F7C5"), Dim = SKColor.Parse("#7C9A84"),
            Reference = SKColor.Parse("#29ABE2"), Real = SKColor.Parse("#F5A623");
        public static SKColor EventColor(string kind) => kind switch
        {
            "Picco" => SKColor.Parse("#FF5C5C"), "Jitter" => SKColor.Parse("#FFD43B"), "Perdita" => SKColor.Parse("#FF7A45"), "Interruzione" => SKColor.Parse("#E11D48"),
            "Bufferbloat" => SKColor.Parse("#F59E0B"), "Roaming Wi-Fi" => SKColor.Parse("#FF2D2D"), _ => SKColors.White
        };

        private static SKTypeface? _sans, _bold;
        private static SKTypeface Face(bool b)
        {
            SKTypeface L(string n) { try { using var s = typeof(QualityCharts).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { } return SKTypeface.Default; }
            return b ? (_bold ??= L("DejaVuSans-Bold")) : (_sans ??= L("DejaVuSans"));
        }
        private static float Measure(string s, float size, bool b) { using var f = new SKFont(Face(b), ChartText.Size(size)); return f.MeasureText(s); }
        private static void T(SKCanvas c, string s, float x, float y, SKColor col, float size, bool b = false, SKTextAlign a = SKTextAlign.Left)
        { using var f = new SKFont(Face(b), ChartText.Size(size)); using var p = new SKPaint { Color = col, IsAntialias = true }; ChartText.Draw(c, s, x, y, a, f, p); }
        public static string Clock(double s) => s >= 3600 ? $"{(int)(s / 3600)}:{(int)(s % 3600 / 60):00}:{(int)(s % 60):00}" : $"{(int)(s / 60)}:{(int)(s % 60):00}";

        /// <summary>Etichette posizionate (per i test: nessuna sovrapposizione).</summary>
        public static List<SKRect> LastLabels { get; private set; } = new List<SKRect>();

        public static byte[] Timeline(QualityRun r, QualityLeg leg, int w, int h, float scale = 2, bool light = false)
        {
            using var bmp = new SKBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            var labels = new List<SKRect>();
            using (var c = new SKCanvas(bmp))
            {
                var bg = light ? ChartExport.Bg : Bg; var grid = light ? ChartExport.Grid : Grid; var matrix = light ? ChartExport.Lime : Matrix;
                var textc = light ? ChartExport.Text : TextC; var dim = light ? ChartExport.Dim : Dim; var reference = light ? ChartExport.Sky : Reference; var real = light ? ChartExport.Orange : Real;
                SKColor Ev(string k) => light ? ChartExport.Event(k) : EventColor(k);
                c.Scale(scale); c.Clear(bg);
                float fs = Math.Clamp(w / 70f, 9f, 13f);
                T(c, leg.Title + " · " + leg.Target, 12, fs + 8, matrix, fs + 1.5f, true);
                var s = leg.Samples;
                double base0 = NetQuality.Baseline(r, leg);
                // legenda (a destra del titolo, oppure sotto se la finestra è stretta)
                float titleW = Measure(leg.Title + " · " + leg.Target, fs + 1.5f, true);
                string l2p = "latenza reale", l1p = $"riferimento a vuoto {NetQuality.F(base0, "0.0")} ms";
                bool wrapLeg = titleW + Measure(l1p + l2p, fs * 0.85f, false) + 110 > w;
                float ly = wrapLeg ? fs * 2 + 14 : fs + 8;
                float lx = w - 12; string l2 = "latenza reale", l1 = $"riferimento a vuoto {NetQuality.F(base0, "0.0")} ms";
                float w2 = Measure(l2, fs * 0.85f, false), w1 = Measure(l1, fs * 0.85f, false);
                using (var lp = new SKPaint { Color = real, StrokeWidth = 3, IsAntialias = true, StrokeCap = SKStrokeCap.Round }) c.DrawLine(lx - w2 - 30, ly - 4, lx - w2 - 8, ly - 4, lp);
                T(c, l2, lx, ly, textc, fs * 0.85f, false, SKTextAlign.Right);
                using (var lp = new SKPaint { Color = reference, StrokeWidth = 2, IsAntialias = true }) c.DrawLine(lx - w2 - w1 - 70, ly - 4, lx - w2 - w1 - 48, ly - 4, lp);
                T(c, l1, lx - w2 - 40, ly, textc, fs * 0.85f, false, SKTextAlign.Right);
                float left = 50, right = w - 14, top = (wrapLeg ? fs * 3 + 26 : fs * 2 + 26), bottom = h - fs - 16;
                if (s.Count == 0 || right - left < 60 || bottom - top < 40) { T(c, "nessun campione", w / 2f, h / 2f, dim, fs, false, SKTextAlign.Center); goto done; }
                double t0 = 0, t1 = Math.Max(s[^1].T, Math.Max(r.DurationS, 1));
                var ok = s.Where(x => !x.Lost).Select(x => x.Ms).OrderBy(x => x).ToList();
                double ymax = Nice(Math.Max(base0 * 2.5, ok.Count > 0 ? NetQuality.Pct(ok, 99.5) * 1.25 : 10));
                float X(double t) => (float)(left + (right - left) * (t - t0) / (t1 - t0));
                float Y(double v) => (float)(bottom - (bottom - top) * Math.Clamp(v, 0, ymax) / ymax);
                using (var gp = new SKPaint { Color = grid, StrokeWidth = 1, IsAntialias = true })
                {
                    for (int k = 0; k <= 4; k++) { var v = ymax * k / 4; c.DrawLine(left, Y(v), right, Y(v), gp); T(c, v.ToString(v < 10 ? "0.#" : "0", It), left - 5, Y(v) + fs * 0.35f, dim, fs * 0.82f, false, SKTextAlign.Right); }
                    int nt = Math.Clamp((int)((right - left) / 90), 2, 10);
                    var step = TimeStep(t1 - t0, nt);
                    for (var t = t0; t <= t1 + 0.001; t += step) { c.DrawLine(X(t), top, X(t), bottom, gp); T(c, Clock(t), X(t), bottom + fs + 3, dim, fs * 0.8f, false, X(t) > right - 20 ? SKTextAlign.Right : SKTextAlign.Center); }
                }
                T(c, "ms", 8, top - 6, dim, fs * 0.8f);
                var events = NetQuality.Events(r, leg);
                // zone di bufferbloat (carico) evidenziate
                foreach (var p in r.Phases.Where(p => p.Key is "down" or "up"))
                {
                    bool bloat = events.Any(e => e.Kind == "Bufferbloat" && Math.Abs(e.T - p.From) < 0.01);
                    using var zp = new SKPaint { Color = (bloat ? Ev("Bufferbloat") : Dim).WithAlpha(bloat ? (byte)46 : (byte)22), IsAntialias = true };
                    c.DrawRect(new SKRect(X(p.From), top, X(p.To), bottom), zp);
                    var cap = p.Key == "down" ? "carico ↓" : "carico ↑";
                    if (X(p.To) - X(p.From) > Measure(cap, fs * 0.72f, false) + 4) T(c, cap, (X(p.From) + X(p.To)) / 2, top + fs * 0.8f, dim, fs * 0.72f, false, SKTextAlign.Center);
                }
                // curva reale arancione smussata: un punto ogni ~3 px (media del gruppo, il massimo se c'è un picco), buchi sulle perdite
                double thr = NetQuality.SpikeThreshold(leg, base0);
                int buckets = Math.Max(10, (int)((right - left) / 3));
                var pts = new List<(float x, float y, bool gap, bool spike)>();
                double bw = (t1 - t0) / buckets; int si = 0;
                for (int b = 0; b < buckets && si < s.Count; b++)
                {
                    double bt1 = t0 + (b + 1) * bw; var grp = new List<QSample>();
                    while (si < s.Count && s[si].T < bt1) grp.Add(s[si++]);
                    if (grp.Count == 0) continue;
                    var good = grp.Where(x => !x.Lost).Select(x => x.Ms).ToList();
                    if (good.Count == 0 || grp.Count(x => x.Lost) * 2 > grp.Count) { pts.Add((X(grp.Average(x => x.T)), Y(0), true, false)); continue; }
                    bool spike = good.Max() >= thr; double v = spike ? good.Max() : good.Average();
                    var tx = spike ? grp.Where(x => !x.Lost).OrderByDescending(x => x.Ms).First().T : grp.Average(x => x.T);
                    pts.Add((X(tx), Y(v), false, spike));
                }
                using (var cp = new SKPaint { Color = real, StrokeWidth = Math.Clamp(w / 380f, 2.2f, 3.6f), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round })
                using (var gap = new SKPaint { Color = Ev("Perdita").WithAlpha(150), StrokeWidth = 2, IsAntialias = true, Style = SKPaintStyle.Stroke, PathEffect = SKPathEffect.CreateDash(new[] { 3f, 3f }, 0) })
                {
                    var path = new SKPath(); bool open = false, prevSpike = false; (float x, float y) prev = default;
                    foreach (var p in pts)
                    {
                        if (p.gap)
                        {
                            if (open) { c.DrawPath(path, cp); path.Dispose(); path = new SKPath(); open = false; c.DrawLine(prev.x, prev.y, p.x, bottom, gap); }
                            prev = (p.x, bottom); continue;
                        }
                        if (!open) { if (prev != default && prev.y == bottom) c.DrawLine(prev.x, bottom, p.x, p.y, gap); path.MoveTo(p.x, p.y); open = true; }
                        else if (p.spike || prevSpike) path.LineTo(p.x, p.y); // il picco arriva al valore reale
                        else path.QuadTo(prev.x, prev.y, (prev.x + p.x) / 2, (prev.y + p.y) / 2);
                        prev = (p.x, p.y); prevSpike = p.spike;
                    }
                    if (open) { path.LineTo(prev.x, prev.y); c.DrawPath(path, cp); }
                    path.Dispose();
                }
                // riferimento azzurro liscio, sopra la curva (sottile) così resta visibile anche dove la latenza è a vuoto
                using (var rp = new SKPaint { Color = reference, StrokeWidth = 1.8f, IsAntialias = true, Style = SKPaintStyle.Stroke })
                    c.DrawLine(left, Y(base0), right, Y(base0), rp);
                // roaming: linee verticali tratteggiate rosse
                foreach (var e in events.Where(e => e.Kind == "Roaming Wi-Fi"))
                {
                    using var vp = new SKPaint { Color = Ev(e.Kind), StrokeWidth = 1.6f, IsAntialias = true, PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0) };
                    c.DrawLine(X(e.T), top, X(e.T), bottom, vp);
                }
                // annotazioni: pallino sulla curva + etichetta senza sovrapposizioni (posizioni candidate sopra/sotto, livelli crescenti)
                var occupied = new List<SKRect> { new SKRect(0, 0, w, top - 4) };
                float lf = fs * 0.85f, ph = lf + 8; var anchors = new List<(string kind, float x)>();
                foreach (var e in events.OrderBy(e => NetQuality.Priority(e.Kind)).ThenByDescending(e => e.Ms).Take(40))
                {
                    var col = Ev(e.Kind);
                    float px = X(e.Kind is "Perdita" or "Interruzione" ? (e.T + e.T2) / 2 : e.T);
                    float py = e.Kind is "Perdita" or "Interruzione" ? bottom - 3 : e.Kind == "Roaming Wi-Fi" ? top + 10 : Y(e.Ms);
                    using (var dp = new SKPaint { Color = col, IsAntialias = true }) c.DrawCircle(px, py, 4.5f, dp);
                    using (var dr = new SKPaint { Color = Bg, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f }) c.DrawCircle(px, py, 4.5f, dr);
                    if (anchors.Any(a => a.kind == e.Kind && Math.Abs(a.x - px) < 40 && w < 700)) continue;
                    anchors.Add((e.Kind, px));
                    var txt = e.Text; float tw = Measure(txt, lf, true) + 22;
                    SKRect? place = null;
                    for (int lvl = 0; lvl < 14 && place == null; lvl++)
                        foreach (var dir in new[] { -1, 1 })
                        {
                            float cy = py + dir * (16 + lvl * (ph + 3)) - (dir < 0 ? ph : 0);
                            foreach (var dx in new[] { 6f, -tw - 6, -tw / 2 })
                            {
                                var rc = new SKRect(px + dx, cy, px + dx + tw, cy + ph);
                                if (rc.Left < left || rc.Right > right || rc.Top < top || rc.Bottom > bottom) continue;
                                if (occupied.Any(o => o.IntersectsWith(rc))) continue;
                                place = rc; break;
                            }
                            if (place != null) break;
                        }
                    if (place is not SKRect pr) continue;
                    occupied.Add(SKRect.Inflate(pr, 2, 2)); labels.Add(pr);
                    using (var ll = new SKPaint { Color = col.WithAlpha(200), StrokeWidth = 1.2f, IsAntialias = true })
                        c.DrawLine(px, py, Math.Clamp(px, pr.Left, pr.Right), py < pr.Top ? pr.Top : pr.Bottom, ll);
                    using (var bgp = new SKPaint { Color = (light ? ChartExport.LabelBg : SKColor.Parse("#0B140E")).WithAlpha(235), IsAntialias = true }) c.DrawRoundRect(pr, 4, 4, bgp);
                    using (var bo = new SKPaint { Color = col, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1.2f }) c.DrawRoundRect(pr, 4, 4, bo);
                    using (var dot = new SKPaint { Color = col, IsAntialias = true }) c.DrawCircle(pr.Left + 7, pr.MidY, 3, dot);
                    T(c, txt, pr.Left + 13, pr.MidY + lf * 0.36f, textc, lf, true);
                }
                done:
                c.Flush();
            }
            LastLabels = labels;
            using var img = SKImage.FromBitmap(bmp); using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray();
        }

        /// <summary>Andamento del Wi-Fi (RSSI) sotto la linea temporale, con i roaming.</summary>
        public static byte[] Wifi(QualityRun r, int w, int h, float scale = 2, bool light = false)
        {
            using var bmp = new SKBitmap(Math.Max(1, (int)(w * scale)), Math.Max(1, (int)(h * scale)));
            using (var c = new SKCanvas(bmp))
            {
                var bg = light ? ChartExport.Bg : Bg; var grid = light ? ChartExport.Grid : Grid; var matrix = light ? ChartExport.Lime : Matrix;
                var textc = light ? ChartExport.Text : TextC; var dim = light ? ChartExport.Dim : Dim;
                SKColor Ev(string k) => light ? ChartExport.Event(k) : EventColor(k);
                c.Scale(scale); c.Clear(bg);
                float fs = Math.Clamp(w / 70f, 9f, 12f);
                T(c, "Wi-Fi in parallelo: segnale (dBm) e roaming", 12, fs + 6, matrix, fs + 1, true);
                float left = 50, right = w - 14, top = fs + 18, bottom = h - fs - 10;
                if (r.Wifi.Count == 0 || right <= left) { T(c, "nessun dato Wi-Fi (connessione cablata)", w / 2f, h / 2f, dim, fs, false, SKTextAlign.Center); goto end; }
                double t1 = Math.Max(r.DurationS, r.Wifi[^1].T); if (t1 <= 0) t1 = 1;
                float X(double t) => (float)(left + (right - left) * t / t1); float Y(double v) => (float)(bottom - (bottom - top) * (Math.Clamp(v, -95, -30) + 95) / 65);
                using (var gp = new SKPaint { Color = grid, StrokeWidth = 1 }) foreach (var v in new[] { -90, -70, -50, -30 }) { c.DrawLine(left, Y(v), right, Y(v), gp); T(c, v.ToString(It), left - 5, Y(v) + 4, dim, fs * 0.8f, false, SKTextAlign.Right); }
                using (var wp = new SKPaint { Color = (light ? ChartExport.Sky : SKColor.Parse("#22D3EE")), StrokeWidth = 2, IsAntialias = true, Style = SKPaintStyle.Stroke })
                { var p = new SKPath(); p.MoveTo(X(r.Wifi[0].T), Y(r.Wifi[0].Rssi)); foreach (var x in r.Wifi.Skip(1)) p.LineTo(X(x.T), Y(x.Rssi)); c.DrawPath(p, wp); p.Dispose(); }
                for (int i = 1; i < r.Wifi.Count; i++)
                    if (!string.Equals(r.Wifi[i].Bssid, r.Wifi[i - 1].Bssid, StringComparison.OrdinalIgnoreCase))
                    { using var vp = new SKPaint { Color = Ev("Roaming Wi-Fi"), StrokeWidth = 1.5f, PathEffect = SKPathEffect.CreateDash(new[] { 6f, 4f }, 0) }; c.DrawLine(X(r.Wifi[i].T), top, X(r.Wifi[i].T), bottom, vp); T(c, "Roaming → canale " + r.Wifi[i].Channel, X(r.Wifi[i].T) + 4, top + fs, textc, fs * 0.8f, true); }
                end:
                c.Flush();
            }
            using var img = SKImage.FromBitmap(bmp); using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray();
        }

        /// <summary>Passo «tondo» delle etichette di tempo (5 s … 1 h) con al massimo n intervalli.</summary>
        public static double TimeStep(double span, int n)
        {
            foreach (var st in new double[] { 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200 }) if (span / st <= n) return st;
            return Math.Ceiling(span / n / 3600) * 3600;
        }
        private static double Nice(double v) { if (v <= 0) return 1; var e = Math.Pow(10, Math.Floor(Math.Log10(v))); var m = v / e; return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 2.5 ? 2.5 : m <= 5 ? 5 : 10) * e; }

        /// <summary>Report (CSV/HTML/PDF tramite SimpleReport) con tessere, linee temporali, tabella delle tratte e diagnosi.</summary>
        public static SimpleReport Report(QualityRun r, string stamp)
        {
            var (sc, j) = NetQuality.Overall(r); var bb = NetQuality.Bufferbloat(r);
            var rep = new SimpleReport { Title = "Qualità rete", Subtitle = (r.Label.Length > 0 ? r.Label + " · " : "") + r.Started.ToString("dd/MM/yyyy HH:mm") + " · durata " + Clock(r.DurationS) + (r.Interrupted ? " (fermato prima della fine)" : ""), Created = r.Started, Stamp = stamp };
            string Hex(double score) => score >= 85 ? "#4D7C0F" : score >= 70 ? "#65A30D" : score >= 50 ? "#B45309" : "#DC2626";
            rep.Tiles.Add(("QUALITÀ", sc.ToString("0", It), "su 100 · " + j, Hex(sc)));
            var qi = NetQuality.Indices(r);
            rep.Subtitle += " · " + qi.Traffic.Text + " (valore medio " + qi.Traffic.MeanText + "/100) · verdetto: " + qi.Verdict.Text;
            foreach (var ix in new[] { qi.Local, qi.Isp, qi.Internet })
                rep.Tiles.Add((ix.Title.ToUpperInvariant(), ix.ValueText, ix.Evaluable ? ix.Judgment + " · " + (ix.Problem ? "PROBLEMA" : "OK") : "non valutabile", ix.Evaluable ? (ix.Problem ? "#DC2626" : "#B0FF00") : "#B45309"));
            rep.Tiles.Insert(0, ("SEMAFORO", qi.Traffic.MeanText, qi.Traffic.Short, qi.Traffic.Hex));
            rep.Rows.Add(("Semaforo", "\u25CF " + qi.Traffic.Full + " — " + qi.Traffic.Reason + "."));
            rep.Rows.Add(("Verdetto", qi.Verdict.Text.ToUpperInvariant() + ". " + qi.Verdict.Explain + " " + qi.Verdict.CoincidenceText));
            foreach (var ix in new[] { qi.Local, qi.Isp, qi.Internet })
                rep.Rows.Add((ix.Title, (ix.Evaluable ? ix.ValueText + "/100 · " + (ix.Problem ? "problema" : "ok") + ". " : "Non valutabile. ") + string.Join("; ", ix.Notes) + "."));
            rep.Rows.Add(("Scheda di rete", r.Adapter + (r.AdapterKind.Length > 0 ? " (" + r.AdapterKind + (r.ManualAdapter ? ", scelta a mano" : ", automatica: rotta predefinita") + ")" : "")));
            foreach (var g in r.GatewayChecks) rep.Rows.Add(("Verifica gateway", g));
            foreach (var g in r.Suspects) rep.Rows.Add(("Scheda sospetta", g));
            rep.Rows.Add(("Gateway / access point", r.Gateway));
            rep.Rows.Add(("Primo hop del gestore", r.IspHop + (r.IspNote.Length > 0 ? " — " + r.IspNote : "")));
            if (bb.grade.Length > 0) rep.Rows.Add(("Bufferbloat", $"voto {bb.grade} · a vuoto {NetQuality.F(bb.idle, "0")} ms · download {NetQuality.F(bb.down, "0")} ms · upload {NetQuality.F(bb.up, "0")} ms"));
            foreach (var cl in r.Calls) rep.Rows.Add(("Chiamata simulata " + cl.Profile, cl.Error.Length > 0 ? cl.Error : $"{cl.Pps} pacchetti/s da {cl.Bytes} B · jitter {NetQuality.F(cl.JitterMs, "0.0")} ms · perdite {NetQuality.F(cl.LossPct, "0.0")}% · MOS {NetQuality.F(cl.Mos, "0.0")}"));
            foreach (var f in NetQuality.Diagnose(r)) rep.Rows.Add(("Diagnosi · " + f.Area, f.Text + (f.Evidence.Count > 0 ? " Evidenze: " + string.Join(" ", f.Evidence) : "")));
            foreach (var l in r.Legs.Where(l => l.Kind != QualityLegKind.Service && l.Samples.Count > 0))
                try { rep.Images.Add(("Linea temporale · " + l.Title, Timeline(r, l, 1100, 380, 2, ChartExport.Light), 17.4)); } catch { }
            if (r.WifiUsed && r.Wifi.Count > 0) try { rep.Images.Add(("Wi-Fi in parallelo", Wifi(r, 1100, 200, 2, ChartExport.Light), 17.4)); } catch { }
            rep.Columns = new List<string> { "Tratta · destinazione", "Persi %", "Media ms", "p95 ms", "Max ms", "Jitter ms", "Interr.", "Punti", "MOS", "Giudizio" };
            foreach (var l in r.Legs)
            {
                var s = NetQuality.Idle(r, l);
                rep.Table.Add(new List<string> { l.Title + " · " + l.Target + (l.Method != "ICMP" ? " (" + l.Method + ")" : ""), NetQuality.F(s.LossPct, "0.00"), NetQuality.F(s.Avg, "0.0"), NetQuality.F(s.P95, "0.0"), NetQuality.F(s.Max, "0.0"), NetQuality.F(s.Jitter, "0.00"), s.Outages.ToString(It), s.Score.ToString("0", It), NetQuality.F(s.Mos, "0.0"), s.Judgment });
            }
            rep.Details.Add("Indici (0-100, solo dai campioni del test, escluse le fasi di carico): rete locale = tratta host → gateway o access point; gestore = tratta gateway → primo apparato del gestore, senza i secondi (±1 s) in cui anche la rete locale ha perdite o picchi, più il bufferbloat; Internet = DNS pubblici, servizi e DNS, solo sui secondi in cui rete locale e gestore sono puliti. Indice = punteggio della tratta meno penalità per picchi (max 15), sul Wi-Fi anche segnale debole (≤ −72 dBm, max 15) e roaming (3 punti ciascuno, max 10); limitato a 69 con perdite oltre 1% o interruzioni. Problema = indice sotto 70.");
            rep.Details.Add("Verdetto: «problema nella rete locale» (solo la rete locale sotto 70), «problema sulla linea del gestore» (solo il gestore), «entrambi», «problema oltre il gestore» (solo Internet, con rete locale e gestore puliti), «nessun problema». Se il gateway non risponde al ping ma gestore e Internet rispondono, la tratta locale non è valutabile e non ha indice. Coincidenza = quota dei secondi con problemi sul gestore che cadono anche su secondi con problemi della rete locale (±1 s).");
            rep.Details.Add("Metodo: campioni ICMP ogni 200 ms su gateway, primo hop del gestore e DNS pubblici; endpoint ufficiali dei servizi con connessione TCP 443 ogni secondo; tempi DNS ogni 15 s verso 1.1.1.1 e 8.8.8.8.");
            rep.Details.Add("Jitter secondo RFC 3550 (J = J + (|D| − J)/16). Interruzione = perdite consecutive per almeno 1 s.");
            rep.Details.Add("Precisione (alpha14.2): si misura la rete, non l'elaborazione dei server. Latenze ICMP = tempo di andata e ritorno dell'eco (nessuna richiesta HTTP); servizi = solo apertura della connessione TCP (SYN → SYN/ACK), cronometrata attorno alla sola connessione, senza TLS né risposta del server; perdita = eco senza risposta entro 1 s. I tempi DNS sono l'unica misura che include il lavoro del server (il resolver), e sono indicati a parte.");
            rep.Details.Add("MOS stimato con E-model ITU-T G.107 semplificato: Le = latenza a senso unico (metà del ping) + 2·jitter + 10 ms; Id = Le/40 se Le < 160, altrimenti (Le − 120)/10; R = 93,2 − Id − 2,5·perdite%; MOS = 1 + 0,035R + 7·10⁻⁶·R(R − 60)(100 − R).");
            rep.Details.Add("Punteggio 0-100 = R meno penalità per interruzioni (8 punti ciascuna, max 40), burst di perdite ≥ 5 e p95 oltre l'atteso della tratta. OTTIMA ≥ 85, BUONA ≥ 70, SCARSA ≥ 50, CRITICA sotto.");
            foreach (var sv in NetQuality.Services) rep.Details.Add($"Endpoint {sv.title}: {sv.host} — fonte: {sv.source}.");
            rep.Notes = "Misura eseguita da " + Brand.Name + " senza software di terzi.";
            return rep;
        }
    }
}
