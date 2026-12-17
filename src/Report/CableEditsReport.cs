// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System;
using System.Globalization;
using System.Linq;
using System.Text;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;

namespace ISinapsiNetworking.Report
{
    /// <summary>alpha17: parti dei rapporti dedicate alle misure modificate dopo la registrazione (marcatore «modificata», legenda, elenco delle modifiche).</summary>
    internal static class CableEditsReport
    {
        public static readonly Color MarkColor = new Color(0xB4, 0x53, 0x09);
        public const string Legend = "modificata: dati della misura (cavo, presa, lunghezza, categoria, note, cliente o tecnico) modificati dopo la registrazione; i valori misurati non cambiano. Se cambiano lunghezza o categoria l'esito è ricalcolato. Le modifiche sono elencate nel Risultato test completo.";
        static string E(string? x) => System.Net.WebUtility.HtmlEncode(x ?? "");

        /// <summary>Sezione «Modifiche dopo la misura» del rapporto del cavo (PDF): elenco con data e ora, campo, valore prima e dopo.</summary>
        public static void Pdf(Section sec, CableSession s, CableSessionEntry e, double width)
        {
            var hd = sec.AddParagraph("Modifiche dopo la misura (" + CableEntryEditor.Marker + ")"); hd.Format.Font.Bold = true; hd.Format.Font.Size = 10; hd.Format.Font.Color = CableReport.Violet; hd.Format.SpaceBefore = 10; hd.Format.SpaceAfter = 2; hd.Format.KeepWithNext = true;
            var intro = sec.AddParagraph("Questa misura è stata modificata dopo la registrazione. I valori misurati (velocità, latenza, perdita UDP, link) sono quelli originali; sono cambiati solo i dati qui sotto" + (e.Edits.Any(x => x.Field == CableEntryEditor.FieldVerdict) ? " e, di conseguenza, l'esito (ricalcolato con gli stessi valori misurati e le stesse soglie)." : "."));
            intro.Format.Font.Size = 8; intro.Format.SpaceAfter = 3; intro.Format.KeepWithNext = true;
            var cu = CableEntryEditor.EffectiveCustomer(s, e); var te = CableEntryEditor.EffectiveTechnician(s, e);
            if (cu.Length > 0 || te.Length > 0) { var wp = sec.AddParagraph((cu.Length > 0 ? "Cliente: " + cu : "") + (cu.Length > 0 && te.Length > 0 ? " · " : "") + (te.Length > 0 ? "Tecnico: " + te : "")); wp.Format.Font.Size = 8; wp.Format.SpaceAfter = 3; wp.Format.KeepWithNext = true; }
            var w = new[] { 3.0, 3.4, 0.0, 0.0 };
            double rest = (width - w[0] - w[1]) / 2;
            var t = sec.AddTable(); t.Format.Font.Size = 8; CableSessionReport.LightGrid(t);
            t.LeftPadding = Unit.FromCentimeter(0.1); t.RightPadding = Unit.FromCentimeter(0.1); t.TopPadding = Unit.FromCentimeter(0.07); t.BottomPadding = Unit.FromCentimeter(0.07);
            foreach (var x in w) t.AddColumn(Unit.FromCentimeter(x > 0 ? x : rest));
            var h = t.AddRow(); h.HeadingFormat = true; h.KeepWith = 1; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
            string[] heads = { "Data e ora", "Campo", "Valore prima", "Valore dopo" };
            for (int i = 0; i < heads.Length; i++) h.Cells[i].AddParagraph(heads[i]);
            foreach (var x in e.Edits)
            {
                var r = t.AddRow(); r.HeightRule = RowHeightRule.Auto;
                var v = new[] { x.At.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), x.Field, x.Old, x.New };
                for (int i = 0; i < v.Length; i++) r.Cells[i].AddParagraph(v[i]);
            }
        }

        /// <summary>Sezione «Modifiche dopo la misura» del rapporto del cavo (HTML).</summary>
        public static string Html(CableSession s, CableSessionEntry e)
        {
            var sb = new StringBuilder();
            sb.Append("<h2>Modifiche dopo la misura (").Append(CableEntryEditor.Marker).Append(")</h2>");
            sb.Append("<p>Questa misura è stata modificata dopo la registrazione. I valori misurati (velocità, latenza, perdita UDP, link) sono quelli originali; sono cambiati solo i dati qui sotto")
              .Append(e.Edits.Any(x => x.Field == CableEntryEditor.FieldVerdict) ? " e, di conseguenza, l'esito (ricalcolato con gli stessi valori misurati e le stesse soglie)." : ".").Append("</p>");
            var cu = CableEntryEditor.EffectiveCustomer(s, e); var te = CableEntryEditor.EffectiveTechnician(s, e);
            if (cu.Length > 0 || te.Length > 0) sb.Append("<p>").Append(E((cu.Length > 0 ? "Cliente: " + cu : "") + (cu.Length > 0 && te.Length > 0 ? " · " : "") + (te.Length > 0 ? "Tecnico: " + te : ""))).Append("</p>");
            sb.Append("<style>table.mod-elenco{border-collapse:collapse;width:100%;font-size:12px}table.mod-elenco th,table.mod-elenco td{border:0.5px solid #D6D3E0;padding:3px 5px;vertical-align:top;text-align:justify;text-align-last:left;hyphens:none;-webkit-hyphens:none;word-break:normal;overflow-wrap:normal}table.mod-elenco th{color:#6D28D9;background:#F5F3FF}table.mod-breve{table-layout:fixed}</style>");
            sb.Append("<table class=\"mod-elenco\"><tr><th>Data e ora</th><th>Campo</th><th>Valore prima</th><th>Valore dopo</th></tr>");
            foreach (var x in e.Edits) sb.Append("<tr><td>").Append(E(x.At.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture))).Append("</td><td>").Append(E(x.Field)).Append("</td><td>").Append(E(x.Old)).Append("</td><td>").Append(E(x.New)).Append("</td></tr>");
            sb.Append("</table>");
            return sb.ToString();
        }
    
        // ---------------------------------------------------------------- alpha17 (seguito): relazione tecnica e scheda cliente
        public static List<(CableSessionEntry e, int n)> Edited(CableSession s)
        {
            var l = new List<(CableSessionEntry, int)>(); int k = 0;
            foreach (var e in s.Entries) { k++; if (e.Edited) l.Add((e, k)); }
            return l;
        }
        const string SessionIntro = "Misure con dati (cavo, presa, lunghezza, categoria, note, cliente o tecnico) modificati dopo la registrazione. I valori misurati non cambiano; se sono cambiate lunghezza o categoria l'esito è ricalcolato.";

        /// <summary>Sezione «Misure modificate» della relazione tecnica / scheda cliente (PDF). withList: elenco breve delle modifiche per misura.</summary>
        public static void SessionPdf(Section sec, CableSession s, double width, bool withList)
        {
            var ed = Edited(s); if (ed.Count == 0) return;
            var hd = sec.AddParagraph("Misure modificate dopo la registrazione (" + CableEntryEditor.Marker + ")"); hd.Format.Font.Bold = true; hd.Format.Font.Size = 10; hd.Format.Font.Color = CableReport.Violet; hd.Format.SpaceBefore = 8; hd.Format.SpaceAfter = 2; hd.Format.KeepWithNext = true;
            var intro = sec.AddParagraph(SessionIntro); intro.Format.Font.Size = 8; intro.Format.SpaceAfter = 3; intro.Format.KeepWithNext = true;
            var t = sec.AddTable(); t.Format.Font.Size = 7.6; CableSessionReport.LightGrid(t);
            t.LeftPadding = Unit.FromCentimeter(0.1); t.RightPadding = Unit.FromCentimeter(0.1); t.TopPadding = Unit.FromCentimeter(0.07); t.BottomPadding = Unit.FromCentimeter(0.07);
            double[] w = withList ? new[] { 1.0, 4.2, 3.0, 0.0 } : new[] { 1.0, 6.0, 0.0 };
            foreach (var x in w) t.AddColumn(Unit.FromCentimeter(x > 0 ? x : width - w.Where(y => y > 0).Sum()));
            var h = t.AddRow(); h.HeadingFormat = true; h.KeepWith = 1; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
            string[] heads = withList ? new[] { "N.", "Cavo", "Ultima modifica", "Modifiche (campo: prima → dopo)" } : new[] { "N.", "Cavo", "Ultima modifica" };
            for (int i = 0; i < heads.Length; i++) h.Cells[i].AddParagraph(heads[i]);
            foreach (var (e, n) in ed)
            {
                var r = t.AddRow(); r.HeightRule = RowHeightRule.Auto;
                var v = new List<string> { n.ToString(CultureInfo.InvariantCulture), e.Name, e.Edits.Max(x => x.At).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) };
                if (withList) v.Add(string.Join("\n", CableEntryEditor.Lines(e).Select(StripDate)));
                for (int i = 0; i < v.Count; i++)
                {
                    var parts = v[i].Split('\n');
                    for (int j = 0; j < parts.Length; j++) r.Cells[i].AddParagraph(parts[j]);
                }
            }
        }
        static string StripDate(string line) { int i = line.IndexOf(" · ", StringComparison.Ordinal); return i >= 0 ? line.Substring(i + 3) : line; }

        /// <summary>Sezione «Misure modificate» della relazione tecnica / scheda cliente (HTML).</summary>
        public static string SessionHtml(CableSession s, bool withList)
        {
            var ed = Edited(s); if (ed.Count == 0) return "";
            var sb = new StringBuilder();
            sb.Append("<h3>Misure modificate dopo la registrazione (").Append(CableEntryEditor.Marker).Append(")</h3><p>").Append(E(SessionIntro)).Append("</p>");
            sb.Append("<style>table.mod-elenco{border-collapse:collapse;width:100%;font-size:12px}table.mod-elenco th,table.mod-elenco td{border:0.5px solid #D6D3E0;padding:3px 5px;vertical-align:top;text-align:justify;text-align-last:left;hyphens:none;-webkit-hyphens:none;word-break:normal;overflow-wrap:normal}table.mod-elenco th{color:#6D28D9;background:#F5F3FF}.mod{color:#B45309;font-style:italic}</style>");
            sb.Append(withList ? "<table class=\"mod-elenco\"><tr><th>N.</th>" : "<table class=\"mod-elenco mod-breve\"><colgroup><col style=\"width:8%\"><col style=\"width:62%\"><col style=\"width:30%\"></colgroup><tr><th>N.</th><th>Cavo</th><th>Ultima modifica</th>").Append(withList ? "<th>Modifiche (campo: prima → dopo)</th>" : "").Append("</tr>");
            foreach (var (e, n) in ed)
            {
                sb.Append("<tr><td>").Append(n).Append("</td><td>").Append(E(e.Name)).Append("</td><td>").Append(e.Edits.Max(x => x.At).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)).Append("</td>");
                if (withList) sb.Append("<td>").Append(string.Join("<br>", CableEntryEditor.Lines(e).Select(x => E(StripDate(x))))).Append("</td>");
                sb.Append("</tr>");
            }
            sb.Append("</table>");
            return sb.ToString();
        }
}
}
