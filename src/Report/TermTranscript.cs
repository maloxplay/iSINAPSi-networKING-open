// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Report
{
    /// <summary>16.11 · idea 10: esportazione della sessione del terminale in TXT, HTML e PDF IDENTICA allo schermo:
    /// carattere a spaziatura fissa, a capo e allineamenti originali, nessuna riformattazione (eccezione voluta alla regola del testo giustificato, decisa da Manuele il 14/12).</summary>
    public static class TermTranscript
    {
        public static List<string> Clean(string all)
        {
            var lines = (all ?? "").Replace("\r\n", "\n").Replace("\r", "\n").Split('\n').Select(l => l.TrimEnd()).ToList();
            while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
            return lines;
        }

        public static string Header(string session, string link, DateTime at) => $"{Brand.Name} · Sessione {session} · {link} · {at:dd/MM/yyyy HH:mm}";

        public static string Txt(IList<string> lines, string header) =>
            header + Environment.NewLine + new string('-', Math.Min(100, Math.Max(20, header.Length))) + Environment.NewLine + string.Join(Environment.NewLine, lines) + Environment.NewLine + Environment.NewLine + "iSINAPSi · " + Brand.Powered + Environment.NewLine;

        public static string Html(IList<string> lines, string header)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(WebUtility.HtmlEncode(header)).Append("</title><style>");
            sb.Append("body{background:#07080d;color:#e2e8f0;font-family:'DejaVu Sans',Arial,sans-serif;margin:24px}h1{color:#B0FF00;font-size:16px}");
            sb.Append("pre{font-family:'DejaVu Sans Mono',Consolas,'Cascadia Mono',monospace;font-size:13px;line-height:1.25;white-space:pre;text-align:left;hyphens:none;background:#0B0F19;color:#D8DEE9;border:1px solid #6D28D9;border-radius:6px;padding:12px;overflow-x:auto}");
            sb.Append("footer{color:#94a3b8;font-size:11px;text-align:center;margin-top:16px}</style></head><body>");
            sb.Append("<h1>").Append(WebUtility.HtmlEncode(header)).Append("</h1><pre>");
            sb.Append(WebUtility.HtmlEncode(string.Join("\n", lines)));
            sb.Append("</pre><footer>iSINAPSi · ").Append(WebUtility.HtmlEncode(Brand.Powered)).Append("</footer></body></html>");
            return sb.ToString();
        }

        /// <summary>Dimensione del carattere (pt) perché la riga più lunga stia nella larghezza utile senza andare a capo.</summary>
        public static double FontSize(int maxCols, double widthPt) => Math.Max(4.0, Math.Min(9.0, widthPt / (Math.Max(1, maxCols) * 0.602)));

        public static byte[] Pdf(IList<string> lines, string header)
        {
            EmbeddedFontResolver.Install();
            int maxCols = lines.Count == 0 ? 80 : lines.Max(l => l.Length);
            bool landscape = maxCols > 110;
            var doc = new Document(); doc.Info.Title = header; doc.Info.Author = "iSINAPSi · " + Brand.Powered;
            var st = doc.Styles[StyleNames.Normal]!; st.Font.Name = EmbeddedFontResolver.Mono;
            var sec = doc.AddSection(); var ps = sec.PageSetup; ps.PageFormat = PageFormat.A4; ps.Orientation = landscape ? Orientation.Landscape : Orientation.Portrait;
            ps.TopMargin = ps.BottomMargin = Unit.FromCentimeter(1.5); ps.LeftMargin = ps.RightMargin = Unit.FromCentimeter(1.5);
            double widthPt = (landscape ? 29.7 : 21.0) * 28.3465 - 2 * 1.5 * 28.3465;
            double fs = FontSize(maxCols, widthPt);
            var h = sec.AddParagraph(header); h.Format.Font.Name = EmbeddedFontResolver.Sans; h.Format.Font.Size = 10; h.Format.Font.Bold = true; h.Format.Font.Color = new Color(0x6D, 0x28, 0xD9); h.Format.SpaceAfter = 6; h.Format.Alignment = ParagraphAlignment.Left;
            foreach (var l in lines)
            {
                var p = sec.AddParagraph(l.Length == 0 ? "\u00A0" : l.Replace(' ', '\u00A0').Replace('\t', '\u00A0'));
                p.Format.Font.Size = fs; p.Format.Alignment = ParagraphAlignment.Left; p.Format.SpaceAfter = 0; p.Format.SpaceBefore = 0; p.Format.LineSpacingRule = LineSpacingRule.Single;
            }
            var f = sec.Footers.Primary.AddParagraph("iSINAPSi · " + Brand.Powered); f.Format.Font.Name = EmbeddedFontResolver.Sans; f.Format.Font.Size = 8; f.Format.Alignment = ParagraphAlignment.Center;
            var r = new PdfDocumentRenderer { Document = doc }; r.RenderDocument();
            using var ms = new System.IO.MemoryStream(); r.PdfDocument.Save(ms); return ms.ToArray();
        }
    }
}
