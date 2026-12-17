// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;

namespace ISinapsiNetworking.Report
{
    /// <summary>PDF della lavorazione: riepilogativo (una tabella per tutti i cavi + totali per esito), esteso (riepilogo e poi il
    /// rapporto completo di ogni cavo con grafici e relazione tecnica) e confronto fra due lavorazioni.</summary>
    public static class CableSessionReport
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string F(double v, string f = "0.0") => v < 0 || double.IsNaN(v) ? "—" : v.ToString(f, It);
        /// <summary>alpha16.9: seconda riga «118,7 MB/s» sotto i Mbit/s (1 MB/s = 8 Mbit/s).</summary>
        private static string MBl(double mbps) => mbps < 0 || double.IsNaN(mbps) ? "" : "\n" + F(mbps / 8.0, "0.0") + " MB/s";

        private static string Detail(CableSession s) => string.Join(" · ", new[] { s.Customer.Trim().Length > 0 ? "Cliente: " + s.Customer.Trim() : "", s.Site.Trim().Length > 0 ? "Sito: " + s.Site.Trim() : "",
            s.Entries.Count > 0 ? s.Entries.Min(e => e.At).ToString("dd/MM/yyyy HH:mm") + (s.Entries.Max(e => e.At).Date != s.Entries.Min(e => e.At).Date ? " – " + s.Entries.Max(e => e.At).ToString("dd/MM/yyyy HH:mm") : " – " + s.Entries.Max(e => e.At).ToString("HH:mm")) : s.Created.ToString("dd/MM/yyyy") }.Where(x => x.Length > 0));

        private static void Totals(Section sec, CableSession s, double width)
        {
            var (ok, w, b, inv) = s.Totals();
            var t = sec.AddTable(); t.Borders.Visible = false;
            var cells = new (string label, int n, CableVerdict v)[] { ("Conformi", ok, CableVerdict.Conforme), ("Da verificare", w, CableVerdict.DaVerificare), ("Non conformi", b, CableVerdict.NonConforme), ("Prove non valide", inv, CableVerdict.NonValida) };
            double cw = width / 5;
            for (int i = 0; i < 5; i++) t.AddColumn(Unit.FromCentimeter(cw));
            var row = t.AddRow(); row.TopPadding = 4; row.BottomPadding = 4;
            var c0 = row.Cells[0]; c0.Shading.Color = CableReport.Violet; var p0 = c0.AddParagraph(s.Entries.Count == 1 ? "1 prova" : $"{s.Entries.Count} prove"); p0.Format.Font.Bold = true; p0.Format.Font.Color = Colors.White; p0.Format.Font.Size = 12; p0.Format.Alignment = ParagraphAlignment.Center;
            var q0 = c0.AddParagraph($"{ok + w + b} valide"); q0.Format.Font.Color = Colors.White; q0.Format.Font.Size = 7.5; q0.Format.Alignment = ParagraphAlignment.Center;
            for (int i = 0; i < 4; i++)
            {
                var c = row.Cells[i + 1]; c.Shading.Color = CableReport.VerdictColor(cells[i].v);
                var p = c.AddParagraph(cells[i].n.ToString(CultureInfo.InvariantCulture)); p.Format.Font.Bold = true; p.Format.Font.Size = 14; p.Format.Font.Color = Colors.White; p.Format.Alignment = ParagraphAlignment.Center;
                var q = c.AddParagraph(cells[i].label); q.Format.Font.Size = 7.5; q.Format.Font.Color = Colors.White; q.Format.Alignment = ParagraphAlignment.Center;
            }
            var (lo, lk) = s.LinkTotals();
            var note = sec.AddParagraph(string.Join(" ", new[] { lo + lk > 0 ? $"Solo link (senza throughput, fuori dai conteggi di conformità): {lo} LINK OK, {lk} LINK KO." : "", inv > 0 ? "Le prove non valide (eseguite con una scheda senza fili o virtuale: il cavo non è nel percorso) sono escluse dai conteggi di conformità." : "" }.Where(x => x.Length > 0).DefaultIfEmpty(" ")));
            note.Format.Font.Size = 7.5; note.Format.Font.Color = CableReport.Slate; note.Format.SpaceBefore = 3; note.Format.SpaceAfter = 6;
        }

        private static readonly (string h, double w)[] Cols =
        {
            ("N.", 0.8), ("Cavo / presa", 3.4), ("m", 1.0), ("Cat.", 1.5), ("Modalità", 1.8), ("Link", 1.2), ("TCP ↑ Mbit/s (% tar.) · MB/s", 2.3), ("TCP ↓ Mbit/s (% tar.) · MB/s", 2.3), ("UDP persi %", 1.6), ("Jitter ms", 1.4), ("Errori", 1.2), ("Esito", 3.1), ("Data e ora", 2.6), ("Note", 0)
        };

        /// <summary>alpha16.10: griglia leggera (linee sottili grigio chiaro fra righe e colonne + bordo esterno), come nel riepilogo sintetico.</summary>
        internal static void LightGrid(MigraDoc.DocumentObjectModel.Tables.Table t)
        {
            t.Borders.Color = CableSessionExports.SynGridColor; t.Borders.Width = CableSessionExports.SynGridPt;
            t.Borders.Left.Width = CableSessionExports.SynGridPt; t.Borders.Right.Width = CableSessionExports.SynGridPt; t.Borders.Top.Width = CableSessionExports.SynGridPt; t.Borders.Bottom.Width = CableSessionExports.SynGridPt;
        }

        private static void Table(Section sec, CableSession s, double width)
        {
            var t = sec.AddTable(); t.Format.Font.Size =  7.6; LightGrid(t);   // alpha16.10: stessa griglia leggera del riepilogo sintetico
            double fixedW = Cols.Sum(c => c.w);
            foreach (var c in Cols) t.AddColumn(Unit.FromCentimeter(c.w > 0 ? c.w : Math.Max(1.5, width - fixedW)));
            var h = t.AddRow(); h.HeadingFormat = true; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
            for (int i = 0; i < Cols.Length; i++) h.Cells[i].AddParagraph(Cols[i].h);
            int n = 0;
            foreach (var e in s.Entries)
            {
                n++;
                var r = t.AddRow(); r.TopPadding = 1.5; r.BottomPadding = 1.5;
                var v = new[] { n.ToString(CultureInfo.InvariantCulture), e.Name, CableSessionExports.LengthText(e), e.CategoryText.Replace("categoria non indicata", "n.i."), e.Mode, e.LinkMbps > 0 ? e.LinkMbps + (e.Duplex == "half" ? " HD" : "") : "n.d.",
                    F(e.TcpUp) + (e.PctUp >= 0 ? $" ({F(e.PctUpShown, "0")}%)" : "") + MBl(e.TcpUp), F(e.TcpDown) + (e.PctDown >= 0 ? $" ({F(e.PctDownShown, "0")}%)" : "") + MBl(e.TcpDown), F(e.UdpLossPct, "0.000"), F(e.JitterMs, "0.00"), e.Errors >= 0 ? e.Errors.ToString(CultureInfo.InvariantCulture) : "n.d.", e.VerdictText, e.At.ToString("dd/MM/yy HH:mm"), e.Notes + (e.Runs > 1 ? $" (ripetuta, {e.Runs} prove)" : "") + (e.CalibrationId.Length > 0 ? $" [{s.CalibrationTag(e.CalibrationId)}]" : e.Mode != "Solo link" ? " [senza taratura]" : "") };
                for (int i = 0; i < v.Length; i++)
                {
                    var p = r.Cells[i].AddParagraph(v[i]);
                    if (i == 1) p.Format.Font.Bold = true;
                    if (i == 11) { p.Format.Font.Bold = true; p.Format.Font.Color = CableReport.VerdictColor(e.Verdict); }
                    if (i == 11 && e.Edited) { var mp = r.Cells[i].AddParagraph(CableEntryEditor.Marker); mp.Format.Font.Size = 7; mp.Format.Font.Italic = true; mp.Format.Font.Color = CableEditsReport.MarkColor; }
                }
            }
            if (s.Entries.Count == 0) { var r = t.AddRow(); r.Cells[0].MergeRight = Cols.Length - 1; r.Cells[0].AddParagraph("Nessuna prova nella lavorazione."); }
            if (s.Entries.Any(x => x.Edited)) { var ep = sec.AddParagraph(CableEditsReport.Legend); ep.Format.Font.Size = 7; ep.Format.Font.Color = CableEditsReport.MarkColor; ep.Format.SpaceBefore = 3; }
        }

        /// <summary>Sezione «Taratura»: tetto reale della catena host + scheda + terminatore, scheda e driver, anomalie.</summary>
        private static void Calibration(Section sec, CableSession s, double width)
        {
            var hd = sec.AddParagraph("Taratura"); hd.Format.Font.Bold = true; hd.Format.Font.Size = 10; hd.Format.Font.Color = CableReport.Violet; hd.Format.SpaceBefore = 4; hd.Format.SpaceAfter = 2; hd.Format.KeepWithNext = true;
            if (s.Calibrations.Count == 0)
            {
                var p = sec.AddParagraph("Nessuna taratura nella lavorazione: il throughput dei cavi è valutato con le soglie assolute (massimo pratico TCP).");
                p.Format.Font.Size = 8; p.Format.Font.Color = new Color(0xB4, 0x53, 0x09); p.Format.SpaceAfter = 6; return;
            }
            var w = new[] { 0.9, 2.6, 3.4, 1.6, 1.6, 1.7, 1.3, 1.4, 1.3, 0 };
            var t = sec.AddTable(); t.Format.Font.Size =  7.4; LightGrid(t);   // alpha16.10: stessa griglia leggera del riepilogo sintetico
            foreach (var x in w) t.AddColumn(Unit.FromCentimeter(x > 0 ? x : Math.Max(2, width - w.Sum())));
            var h = t.AddRow(); h.HeadingFormat = true; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
            var heads = new[] { "T", "Data e ora", "Stato", "TCP ↓ Mbit/s\n(MB/s)", "TCP ↑ Mbit/s\n(MB/s)", "Insieme Mbit/s\n(MB/s)", "Link", "UDP persi %", "Ping ms", "Scheda di rete e driver" };
            for (int i = 0; i < heads.Length; i++) h.Cells[i].AddParagraph(heads[i]);
            var act = s.Calibration;
            foreach (var c in s.Calibrations)
            {
                var r = t.AddRow(); r.TopPadding = 1.5; r.BottomPadding = 1.5;
                var v = new[] { s.CalibrationTag(c.Id) + (c == act ? " ★" : ""), c.At.ToString("dd/MM/yy HH:mm"), c.StatusFull, F(c.TcpDown, "0") + MBl(c.TcpDown), F(c.TcpUp, "0") + MBl(c.TcpUp), F(c.BidirMbps, "0") + MBl(c.BidirMbps), c.LinkMbps > 0 ? c.LinkMbps.ToString(CultureInfo.InvariantCulture) : "n.d.", F(c.UdpLossPct, "0.000"), F(c.PingMs, "0.00"), string.Join(" · ", new[] { c.Nic, c.Driver }.Where(x => x.Length > 0)) };
                for (int i = 0; i < v.Length; i++) { var p = r.Cells[i].AddParagraph(v[i]); if (i == 2) { p.Format.Font.Bold = true; p.Format.Font.Color = !c.UsableBaseline ? CableReport.Slate : c.Anomalies.Count > 0 ? new Color(0xB4, 0x53, 0x09) : new Color(0x4D, 0x7C, 0x0F); } }
                if (c.Anomalies.Count > 0) { var ar = t.AddRow(); ar.Cells[0].MergeRight = w.Length - 1; var ap = ar.Cells[0].AddParagraph("⚠ " + string.Join("  ⚠ ", c.Anomalies)); ap.Format.Font.Size = 7; ap.Format.Font.Color = new Color(0xB4, 0x53, 0x09); }
            }
            var note = sec.AddParagraph("★ taratura attiva. Taratura: cordone corto noto buono fra l'host del tecnico e il server di test, misura il tetto reale della catena di misura. Ogni cavo riporta il valore reale misurato e la % della taratura usata (indicata fra parentesi quadre nelle note): soglie usate: "+s.ThresholdsUsed().text+" Con le regole su perdite, ritrasmissioni ed errori.");
            note.Format.Font.Size = 7; note.Format.Font.Color = CableReport.Slate; note.Format.SpaceBefore = 3; note.Format.SpaceAfter = 6;
        }

        private static void Sign(Section sec, string stamp, double width)
        {
            var sign = sec.AddTable(); sign.Borders.Visible = false; sign.AddColumn(Unit.FromCentimeter(width / 2)); sign.AddColumn(Unit.FromCentimeter(width / 2));
            var srow = sign.AddRow(); srow.TopPadding = 18;
            srow.Cells[0].AddParagraph("Data: " + DateTime.Now.ToString("dd/MM/yyyy"));
            var sc = srow.Cells[1].AddParagraph("Il tecnico"); sc.Format.Alignment = ParagraphAlignment.Center;
            var sl = srow.Cells[1].AddParagraph(stamp.Length > 0 ? stamp : " "); sl.Format.Alignment = ParagraphAlignment.Center; sl.Format.Font.Name = EmbeddedFontResolver.Mono; sl.Format.Font.Color = CableReport.Violet;
            sl.Format.Borders.Top.Color = CableReport.Slate; sl.Format.Borders.Top.Width = 0.5; sl.Format.SpaceBefore = 22;
        }

        private static void SummarySection(Document doc, CableSession s, string stamp, byte[]? logo, string subtitle)
        {
            var sec = doc.AddSection(); var ps = sec.PageSetup; ps.PageFormat = PageFormat.A4; ps.Orientation = Orientation.Landscape;
            ps.TopMargin = Unit.FromCentimeter(1.3); ps.BottomMargin = Unit.FromCentimeter(1.6); ps.LeftMargin = Unit.FromCentimeter(1.7); ps.RightMargin = Unit.FromCentimeter(1.7);
            double width = CableReport.LandscapeWidth;
            ReportBranding.AddPdfHeader(sec, width);   // alpha16.7: personalizzazione report
            CableReport.Header(sec, logo, "Collaudo cavi/link — " + s.Title, subtitle, Detail(s), stamp, width);
            var d = sec.AddParagraph(CableReport.Disclaimer); d.Format.Font.Size = 7.8; d.Format.Font.Color = CableReport.Slate; d.Format.SpaceAfter = 5;
            Totals(sec, s, width);
            Calibration(sec, s, width);
            Table(sec, s, width);
            if (s.Entries.Count > 0)
            {
                var gh = sec.AddParagraph("Tachimetri (↓ download, ↑ upload)"); gh.Format.Font.Bold = true; gh.Format.Font.Color = CableReport.Violet; gh.Format.SpaceBefore = 8; gh.Format.SpaceAfter = 3; gh.Format.KeepWithNext = true;
                const int perRow = 6; double cwid = width / perRow;
                var gt = sec.AddTable(); gt.Borders.Visible = false; for (int i = 0; i < perRow; i++) gt.AddColumn(Unit.FromCentimeter(cwid));
                Row? row = null; int k = 0;
                foreach (var e in s.Entries)
                {
                    if (k % perRow == 0) { row = gt.AddRow(); row.KeepWith = 0; }
                    var cell = row!.Cells[k % perRow];
                    var ip = cell.AddParagraph(); ip.Format.Alignment = ParagraphAlignment.Center;
                    var im = ip.AddImage("base64:" + Convert.ToBase64String(ClusterGauge.Render(SpeedGauge.FromEntry(e), 200, 150, 2, true, ChartExport.Light))); im.Width = Unit.FromCentimeter(cwid - 0.25); im.LockAspectRatio = true;
                    var cp = cell.AddParagraph((k + 1) + ". " + e.Name); cp.Format.Font.Size = 7; cp.Format.Alignment = ParagraphAlignment.Center; cp.Format.Font.Bold = true;
                    var vp = cell.AddParagraph(e.VerdictText); vp.Format.Font.Size = 6.5; vp.Format.Alignment = ParagraphAlignment.Center; vp.Format.Font.Color = CableReport.VerdictColor(e.Verdict); vp.Format.SpaceAfter = 4;
                    k++;
                }
            }
            var (cs, ws) = CableSessionStore.ConditionsSummary(s);
            if (cs.Count > 0)
            {
                var ch = sec.AddParagraph("Condizioni di misura"); ch.Format.Font.Bold = true; ch.Format.Font.Color = CableReport.Violet; ch.Format.SpaceBefore = 8; ch.Format.SpaceAfter = 2; ch.Format.KeepWithNext = true;
                foreach (var x in cs) { var p = sec.AddParagraph("• " + x); p.Format.Font.Size = 8; }
                foreach (var x in ws) { var p = sec.AddParagraph("Avvertenza (informativa, non cambia l'esito) · " + x); p.Format.Font.Size = 8; p.Format.Font.Color = CableReport.Slate; }
            }
            var leg = sec.AddParagraph("Link: velocità negoziata dalla scheda (n.d. se non leggibile) · TCP: Mbit/s utili, massimo pratico 941 a 1 Gbit/s e 94 a 100 Mbit/s con MTU 1500 · UDP e jitter: prova a velocità costante (in «Solo link» jitter del ping) · Errori: nuovi errori/CRC della scheda durante la prova · " + SpeedMath.MBNote);
            leg.Format.Font.Size = 7; leg.Format.Font.Color = CableReport.Slate; leg.Format.SpaceBefore = 5;
            Sign(sec, stamp, width);
            CableReport.Footer(sec, stamp, width);
        }

        /// <summary>Riepilogo HTML della lavorazione: totali, taratura, tabella dei cavi e tachimetri compatti.</summary>
        public static string Html(CableSession s, string stamp)
        { foreach (var e0 in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e0.Result);
            stamp = TechStamp.Clean(stamp, 120);
            static string E(string x) => System.Net.WebUtility.HtmlEncode(x ?? "");
            return CableReport.HtmlPage("Collaudo cavi/link — " + s.Title, "Riepilogo della lavorazione · " + Detail(s), stamp, sb =>
            {
                sb.Append("<div class=\"disc\">").Append(E(CableReport.Disclaimer)).Append("</div>");
                var (ok, w, b, inv) = s.Totals();
                sb.Append("<p class=\"tot\"><span style=\"background:#6D28D9\">").Append(s.Entries.Count == 1 ? "1 prova" : s.Entries.Count + " prove").Append("</span><span style=\"background:#4D7C0F\">").Append(ok).Append(" conformi</span><span style=\"background:#B45309\">").Append(w).Append(" da verificare</span><span style=\"background:#DC2626\">").Append(b).Append(" non conformi</span><span style=\"background:#64748B\">").Append(inv).Append(" non valide</span></p>");
                sb.Append("<style>table.griglia{border-collapse:collapse}table.griglia th,table.griglia td{border:0.5px solid #D6D3E0;padding:3px 5px;text-align:justify;text-align-last:left;hyphens:none;-webkit-hyphens:none;word-break:normal;overflow-wrap:normal}</style>");   // alpha16.10: griglia leggera
                sb.Append("<h2>Taratura</h2>");
                if (s.Calibrations.Count == 0) sb.Append("<p class=\"warn\">Nessuna taratura nella lavorazione: throughput valutato con le soglie assolute (massimo pratico TCP).</p>");
                else
                {
                    var act = s.Calibration;
                    sb.Append(CableReport.HtmlTable(new[] { "T", "Data e ora", "Stato", "TCP ↓ Mbit/s\n(MB/s)", "TCP ↑ Mbit/s\n(MB/s)", "Insieme Mbit/s\n(MB/s)", "Link", "UDP persi %", "Ping ms", "Scheda e driver", "Anomalie" },
                        s.Calibrations.Select(c => new[] { s.CalibrationTag(c.Id) + (c == act ? " ★" : ""), c.At.ToString("dd/MM/yy HH:mm"), c.StatusFull, F(c.TcpDown, "0") + MBl(c.TcpDown), F(c.TcpUp, "0") + MBl(c.TcpUp), F(c.BidirMbps, "0") + MBl(c.BidirMbps), c.LinkMbps > 0 ? c.LinkMbps.ToString(CultureInfo.InvariantCulture) : "n.d.", F(c.UdpLossPct, "0.000"), F(c.PingMs, "0.00"), string.Join(" · ", new[] { c.Nic, c.Driver }.Where(x => x.Length > 0)), string.Join(" | ", c.Anomalies) }), null, "griglia"));
                    sb.Append("<p class=\"disc\">★ taratura attiva. Ogni cavo riporta il valore reale e la % della taratura: soglie usate: " + E(s.ThresholdsUsed().text) + ". " + E(SpeedMath.MBNote) + "</p>");
                }
                sb.Append("<h2>Cavi</h2>");
                int n = 0;
                sb.Append(CableReport.HtmlTable(Cols.Select(c => c.h),
                    s.Entries.Select(e => new[] { (++n).ToString(CultureInfo.InvariantCulture), e.Name + (e.Edited ? "\n(" + CableEntryEditor.Marker + ")" : ""), CableSessionExports.LengthText(e), e.CategoryText, e.Mode, e.LinkMbps > 0 ? e.LinkMbps.ToString(CultureInfo.InvariantCulture) : "n.d.",
                        F(e.TcpUp) + (e.PctUp >= 0 ? $" ({F(e.PctUpShown, "0")}%)" : "") + MBl(e.TcpUp), F(e.TcpDown) + (e.PctDown >= 0 ? $" ({F(e.PctDownShown, "0")}%)" : "") + MBl(e.TcpDown), F(e.UdpLossPct, "0.000"), F(e.JitterMs, "0.00"), e.Errors >= 0 ? e.Errors.ToString(CultureInfo.InvariantCulture) : "n.d.", e.VerdictText, e.At.ToString("dd/MM/yy HH:mm"),
                        e.Notes + (e.CalibrationId.Length > 0 ? $" [{s.CalibrationTag(e.CalibrationId)}]" : "") }),
                    (r, c) => c == 11 && r < s.Entries.Count ? "font-weight:700;color:" + CableReport.HexColor(s.Entries[r].Verdict) : "", "griglia"));
                if (s.Entries.Any(x => x.Edited)) sb.Append("<p class=\"disc\" style=\"color:#B45309\">").Append(E(CableEditsReport.Legend)).Append("</p>");
                if (s.Entries.Count > 0)
                {
                    sb.Append("<h2>Tachimetri</h2><div>");
                    int k = 0;
                    foreach (var e in s.Entries)
                    {
                        k++;
                        string img; try { img = Convert.ToBase64String(ClusterGauge.Render(SpeedGauge.FromEntry(e), 200, 150, 2, true, ChartExport.Light)); } catch { continue; }
                        sb.Append("<div class=\"g\"><img alt=\"tachimetro\" src=\"data:image/png;base64,").Append(img).Append("\"><br><b>").Append(k).Append(". ").Append(E(e.Name)).Append("</b><br><span style=\"color:").Append(CableReport.HexColor(e.Verdict)).Append("\">").Append(E(e.VerdictText)).Append("</span></div>");
                    }
                    sb.Append("</div>");
                }
                var (cs, ws) = CableSessionStore.ConditionsSummary(s);
                if (cs.Count > 0)
                {
                    sb.Append("<h2>Condizioni di misura</h2><ul>");
                    foreach (var x in cs) sb.Append("<li>").Append(E(x)).Append("</li>");
                    foreach (var x in ws) sb.Append("<li class=\"warn\">Avvertenza (informativa, non cambia l'esito) · ").Append(E(x)).Append("</li>");
                    sb.Append("</ul>");
                }
                if (s.Log.Count > 0) { sb.Append("<h2>Eventi</h2><ul>"); foreach (var l in s.Log) sb.Append("<li>").Append(E(l)).Append("</li>"); sb.Append("</ul>"); }
            });
        }

        public static byte[] SummaryPdf(CableSession s, string stamp, byte[]? logo)
        { foreach (var e0 in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e0.Result);
            stamp = TechStamp.Clean(stamp, 120);
            var doc = CableReport.NewDoc("Collaudo cavi/link — riepilogo " + s.Title);
            SummarySection(doc, s, stamp, logo, "Riepilogo della lavorazione · verifica prestazionale fino a 1 Gbit/s");
            return CableReport.Render(doc);
        }

        /// <summary>Riepilogo e poi il rapporto completo di ogni cavo. progress(i, n) per la barra di avanzamento.</summary>
        public static byte[] ExtendedPdf(CableSession s, string stamp, byte[]? logo, Action<int, int>? progress = null, string? title = null)
        { foreach (var e0 in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e0.Result);
            stamp = TechStamp.Clean(stamp, 120);
            var doc = CableReport.NewDoc((title ?? "Collaudo cavi/link — rapporto esteso") + " " + s.Title);
            SummarySection(doc, s, stamp, logo, (title ?? "Rapporto esteso della lavorazione") + " · verifica prestazionale fino a 1 Gbit/s");
            int i = 0, n = s.Entries.Count + s.Calibrations.Count;
            foreach (var e in s.Calibrations.Concat(s.Entries))
            {
                i++;
                var sec = CableReport.NewSection(doc, false);
                if (e.Result != null) CableReport.WriteTest(sec, e.Result, stamp, logo);
                else
                {
                    CableReport.Header(sec, logo, "Collaudo cavi/link", e.Name, e.At.ToString("dd/MM/yyyy HH:mm"), stamp, CableReport.PortraitWidth);
                    sec.AddParagraph($"Esito: {(e.IsCalibration ? e.StatusFull : e.VerdictText)}. {(e.Reused ? "Taratura non rifatta in questa lavorazione: i grafici e i dati completi sono nella lavorazione di origine." : "Dati completi non disponibili (lavorazione importata dal riepilogo CSV):")} TCP ↑ {F(e.TcpUp)} · TCP ↓ {F(e.TcpDown)} Mbit/s · UDP persi {F(e.UdpLossPct, "0.000")}% · jitter {F(e.JitterMs, "0.00")} ms.");
                }
                if (e.Edited) CableEditsReport.Pdf(sec, s, e, CableReport.PortraitWidth);   // alpha17: modifiche dopo la misura
                CableReport.Footer(sec, stamp, CableReport.PortraitWidth);
                progress?.Invoke(i, n + 1);
            }
            var bytes = CableReport.Render(doc);
            progress?.Invoke(n + 1, n + 1);
            return bytes;
        }

        public static byte[] ComparePdf(CableSession a, CableSession b, List<CableCompareRow> rows, string stamp, byte[]? logo)
        {
            stamp = TechStamp.Clean(stamp, 120);
            var doc = CableReport.NewDoc("Collaudo cavi/link — confronto");
            var sec = doc.AddSection(); var ps = sec.PageSetup; ps.PageFormat = PageFormat.A4; ps.Orientation = Orientation.Landscape;
            ps.TopMargin = Unit.FromCentimeter(1.3); ps.BottomMargin = Unit.FromCentimeter(1.6); ps.LeftMargin = Unit.FromCentimeter(1.5); ps.RightMargin = Unit.FromCentimeter(1.5);
            double width = 29.7 - 3.0;
            ReportBranding.AddPdfHeader(sec, width);   // alpha16.7: personalizzazione report
            CableReport.Header(sec, logo, "Collaudo cavi/link — confronto lavorazioni", "1: " + a.Title + " (" + a.Created.ToString("dd/MM/yyyy") + ")  →  2: " + b.Title + " (" + b.Created.ToString("dd/MM/yyyy") + ")",
                $"Cavi abbinati per nome: {rows.Count(r => r.A != null && r.B != null)} · solo nella prima: {rows.Count(r => r.B == null)} · solo nella seconda: {rows.Count(r => r.A == null)} · esiti cambiati: {rows.Count(r => r.VerdictChanged)}", stamp, width);
            var d = sec.AddParagraph("Δ = valore della seconda lavorazione meno quello della prima. " + CableReport.Disclaimer); d.Format.Font.Size = 7.6; d.Format.Font.Color = CableReport.Slate; d.Format.SpaceAfter = 5;
            var bn = CableCompare.BaselineNote(a, b);
            if (bn.Length > 0) { var bp = sec.AddParagraph(bn); bp.Format.Font.Size = 8; bp.Format.Font.Bold = true; bp.Format.Font.Color = new Color(0xB4, 0x53, 0x09); bp.Format.SpaceAfter = 5; }
            var w = new[] { 3.6, 2.2, 2.2, 1.2, 1.2, 1.3, 1.2, 1.2, 1.3, 1.2, 1.2, 1.3, 1.4, 1.1, 1.2, 1.2, 0 };
            var t = sec.AddTable(); t.Borders.Bottom.Color = CableReport.LineC; t.Borders.Bottom.Width = 0.4; t.Format.Font.Size = 7.2;
            foreach (var x in w) t.AddColumn(Unit.FromCentimeter(x > 0 ? x : Math.Max(1.5, width - w.Sum())));
            var h = t.AddRow(); h.HeadingFormat = true; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
            for (int i = 0; i < CableCompare.Columns.Length; i++) h.Cells[i].AddParagraph(CableCompare.Columns[i]);
            foreach (var r in rows)
            {
                var row = t.AddRow(); row.TopPadding = 1.2; row.BottomPadding = 1.2;
                var c = CableCompare.Cells(r);
                for (int i = 0; i < c.Count; i++)
                {
                    var p = row.Cells[i].AddParagraph(c[i]);
                    if (i == 0) p.Format.Font.Bold = true;
                    if (i == 1 && r.A != null) p.Format.Font.Color = CableReport.VerdictColor(r.A.Verdict);
                    if (i == 2 && r.B != null) p.Format.Font.Color = CableReport.VerdictColor(r.B.Verdict);
                    if (i == c.Count - 1 && (r.VerdictChanged || r.BaselineDiffers)) p.Format.Font.Bold = true;
                    if (i == c.Count - 1 && r.BaselineDiffers) p.Format.Font.Color = new Color(0xB4, 0x53, 0x09);
                }
            }
            Sign(sec, stamp, width);
            CableReport.Footer(sec, stamp, width);
            return CableReport.Render(doc);
        }
    }
}
