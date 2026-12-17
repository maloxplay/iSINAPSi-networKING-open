// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using ISinapsiNetworking.Core;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// Report breve (speed test Internet e LAN, verifiche DNS): coppie chiave/valore più una sezione di testo,
    /// con firma fissa iSINAPSi e timbro del tecnico. PDF con PDFsharp-MigraDoc 6.2.4 (MIT), HTML statico senza script.
    /// </summary>
    public sealed class SimpleReport
    {
        public string Title = "", Subtitle = "", Stamp = "", Notes = "";
        /// <summary>alpha14: intestazione della lavorazione attiva (comune a tutte le sezioni), vuota se nessuna.</summary>
        public string Job = "";
        public DateTime Created = DateTime.Now;
        public List<(string key, string value)> Rows = new List<(string, string)>();
        public List<string> Details = new List<string>();
        /// <summary>Tabella facoltativa (es. salti MTR, risposte ping, VLAN): intestazioni e righe.</summary>
        public List<string> Columns = new List<string>();
        public List<List<string>> Table = new List<List<string>>();
        /// <summary>alpha13: tessere in evidenza (es. PING / DOWNLOAD / UPLOAD / JITTER) con colore esadecimale.</summary>
        public List<(string cap, string value, string unit, string hex)> Tiles = new List<(string, string, string, string)>();
        /// <summary>alpha13: immagini (tachimetro finale, grafico del ping): affiancate se c'è spazio, altrimenti una sotto l'altra.</summary>
        public List<(string caption, byte[] png, double widthCm)> Images = new List<(string, byte[], double)>();

        private SimpleReport Norm()
        {
            Title ??= ""; Subtitle ??= ""; Notes ??= ""; Stamp = TechStamp.Clean(Stamp ?? "", 120);
            Rows = (Rows ?? new List<(string, string)>()).Select(r => (r.key ?? "", r.value ?? "")).ToList();
            Details = (Details ?? new List<string>()).Where(d => d != null).ToList();
            Columns = (Columns ?? new List<string>()).Select(c => c ?? "").ToList();
            Table = (Table ?? new List<List<string>>()).Where(r => r != null).Select(r => r.Select(c => c ?? "").ToList()).ToList();
            Tiles = (Tiles ?? new List<(string, string, string, string)>()).Select(t => (t.cap ?? "", t.value ?? "", t.unit ?? "", t.hex ?? "#0F172A")).ToList();
            Images = (Images ?? new List<(string, byte[], double)>()).Where(i => i.png != null && i.png.Length > 0).Select(i => (i.caption ?? "", i.png, i.widthCm > 0 ? i.widthCm : 8)).ToList();
            return this;
        }

        /// <summary>CSV con separatore «;» (Excel italiano): titolo, coppie chiave/valore, tabella, dettagli; poi timbro (solo se impostato) e firma fissa.</summary>
        public string Csv()
        {
            Norm();
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder();
            sb.Append(C(Title)).Append(";").Append(C(Subtitle.Length > 0 ? Subtitle : Created.ToString("dd/MM/yyyy HH:mm"))).Append("\r\n");
            if (Job.Length > 0) sb.Append(C(Job)).Append("\r\n");
            foreach (var (k, v) in Rows.Where(r => r.value.Length > 0)) sb.Append(C(k)).Append(";").Append(C(v)).Append("\r\n");
            if (Columns.Count > 0 || Table.Count > 0)
            {
                sb.Append("\r\n");
                if (Columns.Count > 0) sb.Append(string.Join(";", Columns.Select(C))).Append("\r\n");
                foreach (var r in Table) sb.Append(string.Join(";", r.Select(C))).Append("\r\n");
            }
            if (Details.Count > 0) { sb.Append("\r\n"); foreach (var d in Details) sb.Append(C(d)).Append("\r\n"); }
            if (Notes.Trim().Length > 0) sb.Append("\r\n").Append(C(Notes.Trim())).Append("\r\n");
            if (Stamp.Length > 0) sb.Append("\r\n").Append(C(Stamp)).Append("\r\n");
            sb.Append(C(Brand.ReportFooter)).Append("\r\n");
            return ReportBranding.ApplyText(sb.ToString());
        }

        public string FileStem(string prefix) => prefix + "-" + Created.ToString("yyyyMMdd-HHmmss");

        public string Html()
        {
            Norm();
            static string E(string s) => WebUtility.HtmlEncode(s ?? "");
            var sb = new StringBuilder("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(Title)).Append("</title><style>");
            sb.Append("body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#0f172a}h1{color:#6D28D9;margin:0}.sub{color:#475569;margin:4px 0 14px}");
            sb.Append("table{border-collapse:collapse;font-size:14px}td{border-bottom:1px solid #e2e8f0;padding:5px 14px 5px 0}td:first-child{color:#475569}td:last-child{font-weight:600}");
            sb.Append("pre{background:#f8fafc;border-left:3px solid #B0FF00;padding:8px 12px;font-size:12px;white-space:pre-wrap}");
            sb.Append("footer{margin-top:28px;border-top:3px solid #B0FF00;padding-top:8px;color:#475569;font-size:12px}footer b{color:#6D28D9}.stamp{font-family:Consolas,monospace;color:#0f172a;border:1px dashed #6D28D9;padding:1px 6px;display:inline-block;margin-top:4px}</style></head><body>");
            sb.Append("<h1>").Append(E(Title)).Append("</h1><div class=\"sub\">").Append(E(Subtitle.Length > 0 ? Subtitle : Created.ToString("dd/MM/yyyy HH:mm"))).Append("</div>");
            if (Job.Length > 0) sb.Append("<div class=\"lavoro\" style=\"color:#0f172a;font-weight:600;margin:-8px 0 12px\">").Append(E(Job)).Append("</div>");
            if (Tiles.Count > 0)
            {
                sb.Append("<div class=\"tessere\" style=\"display:flex;flex-wrap:wrap;gap:10px;margin:4px 0 14px\">");
                foreach (var (cap, val, unit, hex) in Tiles)
                    sb.Append("<div class=\"tessera\" style=\"flex:1 1 120px;min-width:110px;background:#0A140D;border-radius:8px;padding:8px 12px;text-align:center\"><div style=\"color:#7C9A84;font-size:11px;font-weight:700;letter-spacing:1px\">")
                      .Append(E(cap)).Append("</div><div style=\"font-family:Consolas,monospace;font-size:26px;font-weight:700;color:").Append(E(hex)).Append("\">").Append(E(val)).Append("</div><div style=\"color:#7C9A84;font-size:11px\">").Append(E(unit)).Append("</div></div>");
                sb.Append("</div>");
            }
            if (Images.Count > 0)
            {
                sb.Append("<div class=\"grafici\" style=\"display:flex;flex-wrap:wrap;gap:12px;align-items:flex-start;margin-bottom:14px\">");
                foreach (var (cap, png, wcm) in Images)
                    sb.Append("<figure style=\"margin:0;flex:1 1 ").Append(((int)(wcm * 38)).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append("px;max-width:100%\"><img alt=\"").Append(E(cap)).Append("\" style=\"width:100%;height:auto;border-radius:8px\" src=\"data:image/png;base64,")
                      .Append(Convert.ToBase64String(png)).Append("\"><figcaption style=\"font-size:12px;color:#475569\">").Append(E(cap)).Append("</figcaption></figure>");
                sb.Append("</div>");
            }
            sb.Append("<table>");
            foreach (var (k, v) in Rows.Where(r => r.value.Length > 0)) sb.Append("<tr><td>").Append(E(k)).Append("</td><td>").Append(E(v)).Append("</td></tr>");
            sb.Append("</table>");
            if (Columns.Count > 0 || Table.Count > 0)
            {
                sb.Append("<table class=\"grid\" style=\"margin-top:14px;font-size:12px\">");
                if (Columns.Count > 0) sb.Append("<tr>").Append(string.Concat(Columns.Select(c => "<th style=\"text-align:left;padding:4px 10px 4px 0;color:#6D28D9\">" + E(c) + "</th>"))).Append("</tr>");
                foreach (var r in Table) sb.Append("<tr>").Append(string.Concat(r.Select(c => "<td style=\"font-weight:400;padding:3px 10px 3px 0\">" + E(c) + "</td>"))).Append("</tr>");
                sb.Append("</table>");
            }
            if (Details.Count > 0) sb.Append("<h3>Dettagli</h3><pre>").Append(E(string.Join("\n", Details))).Append("</pre>");
            if (Notes.Trim().Length > 0) sb.Append("<p style=\"font-size:12px;color:#475569\">").Append(E(Notes.Trim())).Append("</p>");
            sb.Append("<footer>").Append(Brand.CreditHtml).Append(" · ").Append(E(Brand.NameTm)).Append(" ").Append(E(Brand.Version));
            if (Stamp.Length > 0) sb.Append("<br><span class=\"stamp\">").Append(E(Stamp)).Append("</span>");
            sb.Append("</footer></body></html>");
            return ReportBranding.ApplyHtml(sb.ToString());
        }

        private static Color Hex(string hex)
        {
            try { var h = (hex ?? "").TrimStart('#'); if (h.Length == 6) return new Color(Convert.ToByte(h.Substring(0, 2), 16), Convert.ToByte(h.Substring(2, 2), 16), Convert.ToByte(h.Substring(4, 2), 16)); } catch { }
            return new Color(0x0F, 0x17, 0x2A);
        }

        public byte[] Pdf(byte[]? logoPng = null)
        {
            Norm();
            EmbeddedFontResolver.Install();
            var violet = new Color(0x6D, 0x28, 0xD9); var lime = new Color(0xB0, 0xFF, 0x00); var slate = new Color(0x47, 0x55, 0x69);
            var doc = new Document(); doc.Info.Title = Title; doc.Info.Author = Brand.ReportFooter; doc.Info.Keywords = Brand.Name;
            var st = doc.Styles[StyleNames.Normal]!; st.Font.Name = EmbeddedFontResolver.Sans; st.Font.Size = 9.5;
            var sec = doc.AddSection(); var ps = sec.PageSetup; ps.PageFormat = PageFormat.A4;
            ps.TopMargin = Unit.FromCentimeter(1.6); ps.BottomMargin = Unit.FromCentimeter(1.8); ps.LeftMargin = Unit.FromCentimeter(1.8); ps.RightMargin = Unit.FromCentimeter(1.8);
            const double width = 21.0 - 3.6;
            ReportBranding.AddPdfHeader(sec, width);   // alpha16.7: personalizzazione report
            var head = sec.AddTable(); head.Borders.Visible = false; head.AddColumn(Unit.FromCentimeter(2.2)); head.AddColumn(Unit.FromCentimeter(width - 2.2));
            var hr = head.AddRow();
            if (logoPng != null) { var img = hr.Cells[0].AddImage("base64:" + Convert.ToBase64String(logoPng)); img.Width = Unit.FromCentimeter(1.8); img.LockAspectRatio = true; }
            var t = hr.Cells[1].AddParagraph(Title); t.Format.Font.Size = 17; t.Format.Font.Bold = true; t.Format.Font.Color = violet;
            var sub = hr.Cells[1].AddParagraph(Subtitle.Length > 0 ? Subtitle : Created.ToString("dd/MM/yyyy HH:mm")); sub.Format.Font.Color = slate;
            if (Job.Length > 0) { var jp = hr.Cells[1].AddParagraph(Job); jp.Format.Font.Size = 9; jp.Format.Font.Bold = true; }
            var tg = hr.Cells[1].AddParagraph(); tg.Format.Font.Size = 8.5; tg.Format.Font.Color = slate; tg.AddFormattedText(Brand.NameTm, TextFormat.Bold); tg.AddText(" · " + Brand.Credit);
            if (Stamp.Length > 0) { var sp = hr.Cells[1].AddParagraph(Stamp); sp.Format.Font.Name = EmbeddedFontResolver.Mono; sp.Format.Font.Size = 8.5; sp.Format.Font.Color = violet; sp.Format.SpaceBefore = 2; }
            var bar = sec.AddParagraph(); bar.Format.Borders.Bottom.Color = lime; bar.Format.Borders.Bottom.Width = 2.5; bar.Format.SpaceAfter = 8; bar.Format.Font.Size = 2;
            if (Tiles.Count > 0)
            {
                var tt = sec.AddTable(); tt.Borders.Visible = false; double tw = width / Tiles.Count;
                for (int i = 0; i < Tiles.Count; i++) tt.AddColumn(Unit.FromCentimeter(tw));
                var tr0 = tt.AddRow(); tr0.TopPadding = 3; tr0.BottomPadding = 3;
                for (int i = 0; i < Tiles.Count; i++)
                {
                    var (cap, val, unit, hex) = Tiles[i]; var cell = tr0.Cells[i]; cell.Shading.Color = new Color(0x0A, 0x14, 0x0D);
                    cell.Borders.Left.Color = Colors.White; cell.Borders.Left.Width = 2; cell.Borders.Right.Color = Colors.White; cell.Borders.Right.Width = 2;
                    var c1 = cell.AddParagraph(cap); c1.Format.Alignment = ParagraphAlignment.Center; c1.Format.Font.Size = 7; c1.Format.Font.Bold = true; c1.Format.Font.Color = new Color(0x7C, 0x9A, 0x84);
                    var c2 = cell.AddParagraph(val); c2.Format.Alignment = ParagraphAlignment.Center; c2.Format.Font.Size = 15; c2.Format.Font.Bold = true; c2.Format.Font.Name = EmbeddedFontResolver.Mono; c2.Format.Font.Color = Hex(hex);
                    var c3 = cell.AddParagraph(unit); c3.Format.Alignment = ParagraphAlignment.Center; c3.Format.Font.Size = 6.5; c3.Format.Font.Color = new Color(0x7C, 0x9A, 0x84);
                }
                sec.AddParagraph().Format.SpaceAfter = 4;
            }
            if (Images.Count > 0)
            {
                // affiancate se la somma delle larghezze entra nella pagina, altrimenti una per riga
                var rows = new List<List<(string caption, byte[] png, double widthCm)>>(); var cur = new List<(string, byte[], double)>(); double used = 0;
                foreach (var im in Images) { if (cur.Count > 0 && used + im.widthCm > width) { rows.Add(cur); cur = new List<(string, byte[], double)>(); used = 0; } cur.Add(im); used += Math.Min(im.widthCm, width); }
                if (cur.Count > 0) rows.Add(cur);
                foreach (var rr in rows)
                {
                    var it = sec.AddTable(); it.Borders.Visible = false; double sum = rr.Sum(x => Math.Min(x.widthCm, width)); double k = sum > width ? width / sum : 1;
                    foreach (var im in rr) it.AddColumn(Unit.FromCentimeter(Math.Min(im.widthCm, width) * k + (rr.Count > 1 ? (width - sum * k) / rr.Count : 0)));
                    var ir = it.AddRow(); var cr = it.AddRow();
                    for (int i = 0; i < rr.Count; i++)
                    {
                        var pic = ir.Cells[i].AddImage("base64:" + Convert.ToBase64String(rr[i].png)); pic.Width = Unit.FromCentimeter(Math.Min(rr[i].widthCm, width) * k - 0.2); pic.LockAspectRatio = true;
                        var cp = cr.Cells[i].AddParagraph(rr[i].caption); cp.Format.Font.Size = 7.5; cp.Format.Font.Color = slate;
                    }
                }
                sec.AddParagraph().Format.SpaceAfter = 4;
            }
            var tab = sec.AddTable(); tab.Borders.Bottom.Color = new Color(0xE2, 0xE8, 0xF0); tab.Borders.Bottom.Width = 0.5;
            tab.AddColumn(Unit.FromCentimeter(5.2)); tab.AddColumn(Unit.FromCentimeter(width - 5.2));
            foreach (var (k, v) in Rows.Where(r => r.value.Length > 0))
            {
                var row = tab.AddRow(); row.TopPadding = 2; row.BottomPadding = 2;
                var a = row.Cells[0].AddParagraph(k); a.Format.Font.Color = slate;
                var b = row.Cells[1].AddParagraph(v); b.Format.Font.Bold = true;
            }
            if (Columns.Count > 0 || Table.Count > 0)
            {
                int n = Math.Max(1, Math.Max(Columns.Count, Table.Count > 0 ? Table.Max(r => r.Count) : 0));
                var gt = sec.AddTable(); gt.Borders.Bottom.Color = new Color(0xE2, 0xE8, 0xF0); gt.Borders.Bottom.Width = 0.4; gt.Format.Font.Size = 7.5;
                gt.TopPadding = 1; gt.BottomPadding = 1;
                for (int i = 0; i < n; i++) gt.AddColumn(Unit.FromCentimeter(width / n));
                if (Columns.Count > 0)
                {
                    var hr2 = gt.AddRow(); hr2.HeadingFormat = true; hr2.Format.Font.Bold = true; hr2.Format.Font.Color = violet;
                    for (int i = 0; i < n; i++) hr2.Cells[i].AddParagraph(i < Columns.Count ? Columns[i] : "");
                }
                foreach (var tr in Table) { var trow = gt.AddRow(); for (int i = 0; i < n; i++) trow.Cells[i].AddParagraph(i < tr.Count ? tr[i] : ""); }
            }
            if (Details.Count > 0)
            {
                var h = sec.AddParagraph("Dettagli"); h.Format.Font.Bold = true; h.Format.Font.Color = violet; h.Format.SpaceBefore = 10; h.Format.SpaceAfter = 3;
                foreach (var d in Details) { var p = sec.AddParagraph(d); p.Format.Font.Name = EmbeddedFontResolver.Mono; p.Format.Font.Size = 7.5; }
            }
            if (Notes.Trim().Length > 0) { var n = sec.AddParagraph(Notes.Trim()); n.Format.Font.Size = 7.5; n.Format.Font.Color = slate; n.Format.SpaceBefore = 10; }
            var f = sec.Footers.Primary.AddParagraph();
            f.Format.Borders.Top.Color = lime; f.Format.Borders.Top.Width = 1.5; f.Format.Font.Size = 7.5; f.Format.Font.Color = slate;
            f.Format.TabStops.AddTabStop(Unit.FromCentimeter(width), TabAlignment.Right);
            ReportBranding.AddPdfCredit(f, violet, "   —   " + Brand.NameTm + " " + Brand.Version + (Stamp.Length > 0 ? "   —   " + Stamp : ""));
            f.AddTab(); f.AddText("Pagina "); f.AddPageField(); f.AddText(" di "); f.AddNumPagesField();
            ReportJustify.Pdf(doc); var r = new PdfDocumentRenderer { Document = doc }; r.RenderDocument();
            using var ms = new MemoryStream(); r.PdfDocument.Save(ms, false); return ms.ToArray();
        }
    }
}
