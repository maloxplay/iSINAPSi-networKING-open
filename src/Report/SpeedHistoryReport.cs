// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using MigraDoc.DocumentObjectModel;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>Storico speed test: grafico nel tempo (download, upload, ping) e PDF con tabella, medie e confronto.</summary>
    public static class SpeedHistoryReport
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string F(double v, string f = "0.0") => v < 0 || double.IsNaN(v) ? "—" : v.ToString(f, It);
        private static string D(double v, string f = "0.0") => double.IsNaN(v) ? "" : (v > 0 ? "+" : "") + v.ToString(f, It);

        private static SKTypeface? _sans, _bold;
        private static SKTypeface Face(bool b)
        {
            SKTypeface L(string n) { try { using var s = typeof(SpeedHistoryReport).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { } return SKTypeface.Default; }
            return b ? (_bold ??= L("DejaVuSans-Bold")) : (_sans ??= L("DejaVuSans"));
        }

        /// <summary>Andamento nel tempo: download (verde), upload (viola) in Mbit/s a sinistra, ping (azzurro, tratteggiato) in ms a destra.</summary>
        public static byte[] TimeChart(IReadOnlyList<SpeedHistoryEntry> es, int w, int h, bool dark = true, float scale = 2, ICollection<string>? highlight = null)
        {
            var bg = dark ? SpeedGauge.Bg : SKColors.White; var grid = dark ? SKColor.Parse("#16241A") : SKColor.Parse("#E2E8F0"); var txt = dark ? SpeedGauge.Text : SKColor.Parse("#0F172A"); var dim = dark ? SpeedGauge.Dim : SKColor.Parse("#475569");
            var cd = dark ? SpeedGauge.Accent : SKColor.Parse("#4D7C0F"); var cu = dark ? SpeedGauge.Violet : SKColor.Parse("#6D28D9"); var cp = dark ? SpeedGauge.Cyan : SKColor.Parse("#0369A1");
            using var bmp = new SKBitmap((int)(w * scale), (int)(h * scale));
            using (var c = new SKCanvas(bmp))
            {
                c.Scale(scale); c.Clear(bg);
                void T(string s, float x, float y, SKColor col, float sz, bool b = false, SKTextAlign a = SKTextAlign.Left) { using var f = new SKFont(Face(b), ChartText.Size(sz)); using var p = new SKPaint { Color = col, IsAntialias = true }; ChartText.Draw(c, s, x, y, a, f, p); }
                float L = 56, R = 52, Tp = 30, B = 34, pw = w - L - R, ph = h - Tp - B;
                T("Andamento nel tempo", L, 18, txt, 12.5f, true);
                T("● download", w - R - 210, 18, cd, 10.5f, true); T("● upload", w - R - 120, 18, cu, 10.5f, true); T("┅ ping ms", w - R - 50, 18, cp, 10.5f, true);
                var l = es.OrderBy(e => e.At).ToList();
                if (l.Count == 0) { T("Nessun risultato nello storico.", w / 2f, h / 2f, dim, 12, false, SKTextAlign.Center); }
                else
                {
                    double ymax = Math.Max(10, l.Max(e => Math.Max(e.DownMbps, e.UpMbps)) * 1.12); double nice = Math.Pow(10, Math.Floor(Math.Log10(ymax))); ymax = Math.Ceiling(ymax / nice) * nice;
                    double pmax = Math.Max(5, l.Where(e => e.PingMs >= 0).Select(e => e.PingMs).DefaultIfEmpty(10).Max() * 1.2);
                    for (int i = 0; i <= 4; i++)
                    {
                        float y = Tp + ph - ph * i / 4f;
                        using var gp = new SKPaint { Color = grid, StrokeWidth = 1 }; c.DrawLine(L, y, L + pw, y, gp);
                        T((ymax * i / 4).ToString("0.#", It), L - 6, y + 4, dim, 9.5f, false, SKTextAlign.Right);
                        T((pmax * i / 4).ToString("0", It), L + pw + 6, y + 4, cp.WithAlpha(200), 9.5f);
                    }
                    var t0 = l[0].At; var t1 = l[^1].At; double span = Math.Max(1, (t1 - t0).TotalSeconds);
                    float X(SpeedHistoryEntry e) => l.Count == 1 ? L + pw / 2 : L + (float)((e.At - t0).TotalSeconds / span) * pw;
                    float Y(double v, double m) => Tp + ph - (float)(Math.Clamp(v / m, 0, 1.02) * ph);
                    void Series(Func<SpeedHistoryEntry, double> f, SKColor col, double m, bool dash)
                    {
                        var pts = l.Where(e => f(e) >= 0).Select(e => new SKPoint(X(e), Y(f(e), m))).ToList();
                        if (pts.Count == 0) return;
                        using var sp = new SKPaint { Color = col, StrokeWidth = dash ? 1.4f : 2.2f, IsAntialias = true, Style = SKPaintStyle.Stroke, PathEffect = dash ? SKPathEffect.CreateDash(new[] { 5f, 4f }, 0) : null };
                        using var path = new SKPath(); path.MoveTo(pts[0]); foreach (var p in pts.Skip(1)) path.LineTo(p); c.DrawPath(path, sp);
                        using var dp = new SKPaint { Color = col, IsAntialias = true };
                        foreach (var p in pts) c.DrawCircle(p, dash ? 2 : 3.2f, dp);
                    }
                    Series(e => e.PingMs, cp, pmax, true);
                    Series(e => e.UpMbps, cu, ymax, false);
                    Series(e => e.DownMbps, cd, ymax, false);
                    if (highlight != null)
                        foreach (var e in l.Where(e => highlight.Contains(e.Id))) { using var hp = new SKPaint { Color = txt, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true }; c.DrawCircle(X(e), Y(Math.Max(0, e.DownMbps), ymax), 7, hp); }
                    int nl = Math.Min(6, l.Count);
                    for (int i = 0; i < nl; i++) { var e = l[nl == 1 ? 0 : (int)Math.Round((l.Count - 1) * i / (double)(nl - 1))]; T(e.At.ToString(span > 2 * 86400 ? "dd/MM" : "dd/MM HH:mm", It), X(e), h - 12, dim, 9.5f, false, SKTextAlign.Center); }
                    T("Mbit/s", 6, Tp - 8, dim, 9);
                }
                c.Flush();
            }
            using var img = SKImage.FromBitmap(bmp); using var d = img.Encode(SKEncodedImageFormat.Png, 100); return d.ToArray();
        }

        /// <summary>Storico in HTML: grafico nel tempo, medie, tabella e (con 2+ risultati scelti) confronto.</summary>
        public static string Html(IReadOnlyList<SpeedHistoryEntry> es, IReadOnlyList<SpeedHistoryEntry>? compare, string filterText, string stamp)
        {
            stamp = TechStamp.Clean(stamp, 120);
            var l = es.OrderBy(e => e.At).ToList();
            var (ad, au, ap) = SpeedHistoryStore.Averages(l);
            return CableReport.HtmlPage("Speed test — storico dei risultati", $"{l.Count} risultati" + (l.Count > 0 ? $" dal {l[0].At:dd/MM/yyyy} al {l[^1].At:dd/MM/yyyy}" : "") + (filterText.Length > 0 ? " · filtro: " + filterText : ""), stamp, sb =>
            {
                sb.Append("<div class=\"disc\">Storico locale e privato salvato sull'host: nessun risultato viene inviato a servizi esterni. Misure indicative (server, rete e carico del momento).</div>");
                sb.Append($"<p><b>Medie</b>: download {F(ad)} · upload {F(au)} Mbit/s · ping {F(ap)} ms</p>");
                try { sb.Append("<img alt=\"andamento\" style=\"width:100%;border:1px solid #e2e8f0;border-radius:6px\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(TimeChart(l, 1100, 300, !ChartExport.Light))).Append("\">"); } catch { }
                if (compare != null && compare.Count >= 2)
                {
                    sb.Append("<h2>Confronto dei risultati scelti</h2>");
                    sb.Append(CableReport.HtmlTable(new[] { "Data e ora", "Tipo", "Server", "Etichetta", "Download", "Δ", "Upload", "Δ", "Ping ms", "Δ" },
                        SpeedHistoryStore.Compare(compare).Select(x => new[] { x.e.At.ToString("dd/MM/yyyy HH:mm"), x.e.Kind, x.e.Server, x.e.Label, F(x.e.DownMbps), D(x.dDown), F(x.e.UpMbps), D(x.dUp), F(x.e.PingMs), D(x.dPing) })));
                }
                sb.Append("<h2>Risultati</h2>");
                sb.Append(CableReport.HtmlTable(new[] { "Data e ora", "Tipo", "Server", "ISP / IP pubblico", "Scheda", "Etichetta", "Luogo", "Ping ms", "Jitter ms", "Download Mbit/s", "Upload Mbit/s" },
                    l.Select(e => new[] { e.At.ToString("dd/MM/yyyy HH:mm"), e.Kind, e.Server, string.Join(" · ", new[] { e.Isp, e.PublicIp }.Where(x => x.Length > 0)), e.Adapter, e.Label, e.Location, F(e.PingMs), F(e.JitterMs), F(e.DownMbps), F(e.UpMbps) })));
            });
        }

        public static byte[] Pdf(IReadOnlyList<SpeedHistoryEntry> es, IReadOnlyList<SpeedHistoryEntry>? compare, string filterText, string stamp, byte[]? logo)
        {
            stamp = TechStamp.Clean(stamp, 120);
            var doc = CableReport.NewDoc("Speed test — storico");
            var sec = CableReport.NewSection(doc, true); double width = CableReport.LandscapeWidth;
            var l = es.OrderBy(e => e.At).ToList();
            var (ad, au, ap) = SpeedHistoryStore.Averages(l);
            CableReport.Header(sec, logo, "Speed test — storico dei risultati", $"{l.Count} risultati" + (l.Count > 0 ? $" dal {l[0].At:dd/MM/yyyy} al {l[^1].At:dd/MM/yyyy}" : ""),
                (filterText.Length > 0 ? "Filtro: " + filterText + " · " : "") + $"Medie: download {F(ad)} · upload {F(au)} Mbit/s · ping {F(ap)} ms", stamp, width);
            var note = sec.AddParagraph("Storico locale e privato salvato da " + Brand.Name + " sull'host: nessun risultato viene inviato a servizi esterni. Misure indicative (server, rete e carico del momento).");
            note.Format.Font.Size = 7.6; note.Format.Font.Color = CableReport.Slate; note.Format.SpaceAfter = 4;
            var cp = sec.AddParagraph(); var im = cp.AddImage("base64:" + Convert.ToBase64String(TimeChart(l, 1100, 300, !ChartExport.Light))); im.Width = Unit.FromCentimeter(width); im.LockAspectRatio = true;
            if (compare != null && compare.Count >= 2)
            {
                var hh = sec.AddParagraph("Confronto dei risultati selezionati (Δ rispetto al più vecchio)"); hh.Format.Font.Bold = true; hh.Format.Font.Color = CableReport.Violet; hh.Format.SpaceBefore = 6; hh.Format.SpaceAfter = 3;
                var ct = sec.AddTable(); ct.Format.Font.Size = 7.8; ct.Borders.Bottom.Color = CableReport.LineC; ct.Borders.Bottom.Width = 0.4;
                var cw = new[] { 3.0, 5.5, 2.2, 2.0, 2.2, 2.0, 1.8, 1.8, 1.8, 1.8 };
                foreach (var x in cw) ct.AddColumn(Unit.FromCentimeter(x));
                var hr = ct.AddRow(); hr.Format.Font.Bold = true; hr.Format.Font.Color = CableReport.Violet;
                var hc = new[] { "Data e ora", "Server / etichetta", "↓ Mbit/s", "Δ ↓", "↑ Mbit/s", "Δ ↑", "Ping ms", "Δ ping", "Jitter", "Δ jitter" };
                for (int i = 0; i < hc.Length; i++) hr.Cells[i].AddParagraph(hc[i]);
                foreach (var (e, dd, du, dp, dj) in SpeedHistoryStore.Compare(compare))
                {
                    var r = ct.AddRow();
                    var v = new[] { e.At.ToString("dd/MM/yyyy HH:mm"), e.Server + (e.Label.Length > 0 ? " · " + e.Label : ""), F(e.DownMbps), D(dd), F(e.UpMbps), D(du), F(e.PingMs), D(dp), F(e.JitterMs, "0.00"), D(dj, "0.00") };
                    for (int i = 0; i < v.Length; i++) r.Cells[i].AddParagraph(v[i]);
                }
            }
            var th = sec.AddParagraph("Risultati"); th.Format.Font.Bold = true; th.Format.Font.Color = CableReport.Violet; th.Format.SpaceBefore = 6; th.Format.SpaceAfter = 3;
            var t = sec.AddTable(); t.Format.Font.Size = 7.4; t.Borders.Bottom.Color = CableReport.LineC; t.Borders.Bottom.Width = 0.4;
            var w = new[] { 2.6, 1.2, 4.6, 3.2, 2.6, 3.0, 1.5, 1.5, 1.7, 1.7, 2.7 };
            foreach (var x in w) t.AddColumn(Unit.FromCentimeter(x));
            var h = t.AddRow(); h.HeadingFormat = true; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
            var hd = new[] { "Data e ora", "Tipo", "Server", "ISP / IP pubblico", "Scheda", "Etichetta · luogo", "Ping ms", "Jitter ms", "↓ Mbit/s", "↑ Mbit/s", "Note" };
            for (int i = 0; i < hd.Length; i++) h.Cells[i].AddParagraph(hd[i]);
            foreach (var e in l)
            {
                var r = t.AddRow(); r.TopPadding = 1; r.BottomPadding = 1;
                var v = new[] { e.At.ToString("dd/MM/yyyy HH:mm"), e.Kind, e.Server, string.Join(" · ", new[] { e.Isp, e.PublicIp }.Where(x => x.Length > 0)), e.Adapter, string.Join(" · ", new[] { e.Label, e.Location }.Where(x => x.Length > 0)),
                    F(e.PingMs), F(e.JitterMs, "0.00"), F(e.DownMbps), F(e.UpMbps), e.Notes };
                for (int i = 0; i < v.Length; i++) { var p = r.Cells[i].AddParagraph(v[i]); if (i == 8) { p.Format.Font.Bold = true; p.Format.Font.Color = new Color(0x4D, 0x7C, 0x0F); } if (i == 9) { p.Format.Font.Bold = true; p.Format.Font.Color = CableReport.Violet; } }
            }
            CableReport.Footer(sec, stamp, width, "storico speed test locale");
            return CableReport.Render(doc);
        }
    }
}
