// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// alpha16.9: testi che vanno a capo GIUSTIFICATI, senza sillabazione (le parole non vengono mai spezzate), nei rapporti PDF e HTML.
    /// Restano come sono: titoli e intestazioni, elementi centrati/a destra, piè di pagina, intestazioni di tabella,
    /// celle numeriche/brevi, blocchi a spaziatura fissa (colonne allineate) e didascalie delle immagini.
    /// </summary>
    public static class ReportJustify
    {
        /// <summary>CSS comune: giustificato, nessuna sillabazione, parole mai spezzate (overflow-wrap solo per URL/percorsi lunghissimi), ultima riga a sinistra.</summary>
        public const string Css =
            "p,li,dd,blockquote,td,th,div.disc,footer,.sub,.tot,.verdict,.stamp,.nw,.g,.firma,.tessera{text-align:justify;text-align-last:left;hyphens:none;-webkit-hyphens:none;word-break:normal;overflow-wrap:normal}" +
            "h1,h2,h3,h4,h5,h6,caption{text-align:justify;text-align-last:left;hyphens:none;-webkit-hyphens:none;word-break:normal;overflow-wrap:normal}" +
            "pre,code{text-align:left;hyphens:none;-webkit-hyphens:none}" +
            "th .hl,td .hl{display:block}" +
            "[style*=\"text-align:center\"],[align=\"center\"]{text-align:center}";

        /// <summary>Inserisce il CSS comune prima di ogni &lt;/style&gt; (così vince sulle regole precedenti a parità di specificità); se non c'è alcuno stile lo aggiunge in &lt;head&gt;.</summary>
        public static string Html(string html)
        {
            if (string.IsNullOrEmpty(html) || html.Contains(Marker)) return html;
            html = BlockLines(html);
            var add = "<style id=\"" + Marker + "\">" + Css + "</style>";
            if (html.IndexOf("</style>", StringComparison.OrdinalIgnoreCase) >= 0)
                return ReplaceAllIgnoreCase(html, "</style>", "/*" + Marker + "*/" + Css + "</style>");
            int h = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
            return h >= 0 ? html.Substring(0, h) + add + html.Substring(h) : html;
        }

        /// <summary>alpha16.10: un &lt;br&gt; dentro un testo giustificato allarga la riga che lo precede. Ogni riga scelta diventa un blocco (&lt;span class="hl"&gt;),
        /// così se sta su una riga sola resta a sinistra. I &lt;br&gt; dentro &lt;pre&gt; restano invariati.</summary>
        private static string BlockLines(string html)
        {
            if (html.IndexOf("<br", StringComparison.OrdinalIgnoreCase) < 0) return html;
            var rx = new System.Text.RegularExpressions.Regex(@"<(td|th|p|li|div|footer|h[1-6]|span|dd|blockquote)\b[^>]*>|</(td|th|p|li|div|footer|h[1-6]|span|dd|blockquote)\s*>|<br\s*/?>|<pre\b|</pre\s*>",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var sb = new System.Text.StringBuilder();
            // pila: per ogni elemento aperto, numero di span "hl" aperti al suo interno
            var stack = new Stack<(string tag, int open)>();
            int pos = 0; bool inPre = false;
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(html))
            {
                sb.Append(html, pos, m.Index - pos); pos = m.Index + m.Length;
                string tok = m.Value;
                if (tok.StartsWith("<pre", StringComparison.OrdinalIgnoreCase)) { inPre = true; sb.Append(tok); continue; }
                if (tok.StartsWith("</pre", StringComparison.OrdinalIgnoreCase)) { inPre = false; sb.Append(tok); continue; }
                if (inPre) { sb.Append(tok); continue; }
                if (tok.StartsWith("<br", StringComparison.OrdinalIgnoreCase))
                {
                    if (stack.Count == 0) { sb.Append(tok); continue; }
                    var top = stack.Pop();
                    if (top.open > 0) sb.Append("</span>");
                    sb.Append("<span class=\"hl\">");
                    stack.Push((top.tag, top.open + 1));
                    continue;
                }
                if (m.Groups[1].Success) { stack.Push((m.Groups[1].Value.ToLowerInvariant(), 0)); sb.Append(tok); continue; }
                if (m.Groups[2].Success)
                {
                    string tag = m.Groups[2].Value.ToLowerInvariant();
                    // chiude gli span aperti fino all'elemento corrispondente
                    while (stack.Count > 0)
                    {
                        var top = stack.Pop();
                        for (int k = 0; k < top.open; k++) sb.Append("</span>");
                        if (top.tag == tag) break;
                    }
                    sb.Append(tok); continue;
                }
                sb.Append(tok);
            }
            sb.Append(html, pos, html.Length - pos);
            return sb.ToString();
        }

        private const string Marker = "nk-giustificato";
        /// <summary>alpha16.10: Tag dei paragrafi di cella che devono restare allineati a sinistra.</summary>
        public const string LeftCellTag = "cella-sinistra";

        private static string ReplaceAllIgnoreCase(string s, string find, string repl)
        {
            var sb = new System.Text.StringBuilder(); int pos = 0;
            while (true)
            {
                int i = s.IndexOf(find, pos, StringComparison.OrdinalIgnoreCase);
                if (i < 0) { sb.Append(s, pos, s.Length - pos); break; }
                sb.Append(s, pos, i - pos).Append(repl); pos = i + find.Length;
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------ PDF
        /// <summary>Applica la giustificazione ai paragrafi di testo del documento PDF (da chiamare prima del rendering).</summary>
        public static void Pdf(Document doc)
        {
            // alpha16.10: un «a capo» scelto (AddLineBreak) dentro un paragrafo giustificato allarga l'ultima riga prima dell'a capo
            // (es. intestazioni «↓ Mbit/s» / «(MB/s)»): ogni riga scelta diventa un paragrafo a sé, così resta allineata a sinistra se sta su una riga.
            foreach (Section sec0 in doc.Sections)
            {
                SplitBreaks(sec0.Elements);
                foreach (var hf in new[] { sec0.Headers.Primary, sec0.Headers.FirstPage, sec0.Headers.EvenPage, sec0.Footers.Primary, sec0.Footers.FirstPage, sec0.Footers.EvenPage })
                    if (hf != null) SplitBreaks(hf.Elements);
            }
            foreach (Section sec in doc.Sections)
            {
                Walk(sec.Elements, false);
                foreach (var hf in new[] { sec.Headers.Primary, sec.Headers.FirstPage, sec.Headers.EvenPage, sec.Footers.Primary, sec.Footers.FirstPage, sec.Footers.EvenPage })
                    if (hf != null) Walk(hf.Elements, true);
            }
        }


        private static void SplitBreaks(DocumentElements els)
        {
            for (int i = 0; i < els.Count; i++)
            {
                var o = els[i];
                if (o is Table t)
                {
                    foreach (Row row in t.Rows) foreach (Cell cell in row.Cells) SplitBreaks(cell.Elements);
                }
                else if (o is Paragraph p)
                {
                    var a = p.Format.Alignment;
                    if (a == ParagraphAlignment.Center || a == ParagraphAlignment.Right) continue;
                    if (HasImage(p) || IsMono(p)) continue;
                    bool hasBreak = false;
                    foreach (DocumentObject e in p.Elements) if (e is Character ch && ch.SymbolName == SymbolName.LineBreak) { hasBreak = true; break; }
                    if (!hasBreak) continue;
                    // raccoglie i segmenti fra gli a capo
                    var segs = new List<List<DocumentObject>> { new List<DocumentObject>() };
                    foreach (DocumentObject e in p.Elements)
                    {
                        if (e is Character ch && ch.SymbolName == SymbolName.LineBreak) segs.Add(new List<DocumentObject>());
                        else segs[^1].Add(e);
                    }
                    if (segs.Count < 2) continue;
                    var clones = new List<Paragraph>();
                    foreach (var seg in segs)
                    {
                        var np = p.Clone();
                        while (np.Elements.Count > 0) np.Elements.RemoveObjectAt(0);
                        foreach (var e in seg) np.Elements.Add((DocumentObject)e.Clone());
                        clones.Add(np);
                    }
                    // spaziature: il primo paragrafo tiene lo spazio prima, l'ultimo quello dopo
                    for (int k = 0; k < clones.Count; k++)
                    {
                        if (k > 0) clones[k].Format.SpaceBefore = 0;
                        if (k < clones.Count - 1) clones[k].Format.SpaceAfter = 0;
                    }
                    els.RemoveObjectAt(i);
                    for (int k = 0; k < clones.Count; k++) els.InsertObject(i + k, clones[k]);
                    i += clones.Count - 1;
                }
            }
        }

        private static void Walk(DocumentElements els, bool inHeaderFooter)
        {
            foreach (DocumentObject o in els)
            {
                if (o is Paragraph p) Apply(p, inHeaderFooter, false, false);
                else if (o is Table t) WalkTable(t);
            }
        }

        private static void WalkTable(Table t)
        {
            foreach (Row row in t.Rows)
            {
                bool head = row.HeadingFormat;
                foreach (Cell cell in row.Cells)
                    foreach (DocumentObject o in cell.Elements)
                    {
                        if (o is Paragraph p) Apply(p, false, true, head);
                        else if (o is Table inner) WalkTable(inner);
                    }
            }
        }

        private static void Apply(Paragraph p, bool inHeaderFooter, bool inCell, bool headerRow)
        {
            var a = p.Format.Alignment;
            if (a == ParagraphAlignment.Center || a == ParagraphAlignment.Right || a == ParagraphAlignment.Justify) return;
            // alpha16.10 (regola di Manuele): TUTTI i testi che vanno a capo sono giustificati senza sillabazione, in ogni situazione:
            // celle e intestazioni di tabella, note, piè di pagina, titoli. L'ultima riga resta a sinistra, quindi una riga sola appare a sinistra.
            // Restano come sono solo i paragrafi centrati o a destra, le immagini e i blocchi a spaziatura fissa (colonne allineate).
            if (HasImage(p)) return;
            if (IsMono(p)) return;
            if (TextOf(p).Trim().Length == 0) return;
            p.Format.Alignment = ParagraphAlignment.Justify;
        }

        private static bool HasImage(Paragraph p)
        {
            foreach (DocumentObject o in p.Elements) if (o is MigraDoc.DocumentObjectModel.Shapes.Image) return true;
            return false;
        }

        private static bool IsMono(Paragraph p)
        {
            var n = p.Format.Font.Name ?? "";
            if (n.IndexOf("Mono", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Consol", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (DocumentObject o in p.Elements)
                if (o is FormattedText ft)
                {
                    var fn = ft.Font.Name ?? "";
                    if (fn.IndexOf("Mono", StringComparison.OrdinalIgnoreCase) >= 0 || fn.IndexOf("Consol", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            return false;
        }

        private static string TextOf(Paragraph p)
        {
            var sb = new System.Text.StringBuilder();
            foreach (DocumentObject o in p.Elements)
            {
                if (o is Text t) sb.Append(t.Content);
                else if (o is FormattedText ft) foreach (DocumentObject q in ft.Elements) if (q is Text t2) sb.Append(t2.Content);
            }
            return sb.ToString();
        }

        /// <summary>Cella breve o numerica: poche lettere, oppure testo corto (≤ 28 caratteri), oppure prevalentemente cifre.</summary>
        private static bool IsShortOrNumeric(string s)
        {
            if (s.Length <= 28) return true;
            int letters = 0, digits = 0;
            foreach (var c in s) { if (char.IsLetter(c)) letters++; else if (char.IsDigit(c)) digits++; }
            return letters < 12 || digits > letters;
        }
    }
}
