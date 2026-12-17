// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using MigraDoc.DocumentObjectModel;

namespace ISinapsiNetworking.Report
{
    /// <summary>Rapporto del rilievo Wi-Fi (PDF orizzontale e HTML) e del confronto tra due rilievi: firma del programma sempre, timbro del tecnico se impostato.</summary>
    public static class WifiReport
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public const string Note = "Rilievo delle reti Wi-Fi visibili dalla scheda dell'host (Native Wifi API di Windows): segnale, canali, sicurezza e capacità dichiarate dagli AP. Nessuna posizione geografica registrata.";
        public static readonly string[] Bands = { "2,4 GHz", "5 GHz", "6 GHz" };

        public static List<(string k, string v)> Summary(WifiSurvey s)
        {
            var r = new List<(string, string)> { ("Rilievo", s.Title) };
            if (s.Place.Trim().Length > 0) r.Add(("Luogo / punto", s.Place));
            r.Add(("Periodo", $"{s.Started:dd/MM/yyyy HH:mm:ss} – {s.Updated:HH:mm:ss} · {s.Scans} scansioni"));
            if (s.Interface.Length > 0) r.Add(("Scheda Wi-Fi", s.Interface));
            r.Add(("Reti viste", $"{s.Aps.Count} BSSID, {s.Aps.Select(a => a.SsidText).Distinct().Count()} SSID · " + string.Join(" · ", Bands.Select(b => $"{b}: {s.Aps.Count(a => a.Band == b)}"))));
            var con = s.Aps.FirstOrDefault(a => a.Connected);
            r.Add(("Connessa a", con == null ? (s.ConnectedSsid.Length > 0 ? $"{s.ConnectedSsid} ({s.ConnectedBssid})" : "nessuna rete") : $"{con.SsidText} · {con.Bssid} · canale {con.Channel} ({con.Band}, {con.WidthMHz} MHz) · {con.Rssi} dBm ({WifiAnalysis.Quality(con.Rssi)}) · {con.Standard} · {con.Security}"));
            foreach (var b in Bands) if (s.Aps.Any(a => a.Band == b)) r.Add(("Canale consigliato " + b, WifiAnalysis.BestText(s.Aps, b, s.ConnectedBssid).Substring(b.Length + 2)));
            var weak = s.Aps.Where(a => a.Security is "Aperta" or "WEP" || a.Ciphers.Contains("TKIP")).ToList();
            if (weak.Count > 0) r.Add(("Sicurezza da rivedere", string.Join(", ", weak.Select(a => $"{a.SsidText} ({a.Security}{(a.Ciphers.Contains("TKIP") ? ", TKIP" : "")})").Distinct())));
            if (s.Notes.Trim().Length > 0) r.Add(("Note", s.Notes));
            return r;
        }

        public static readonly string[] TableCols = { "SSID", "BSSID", "Produttore", "dBm", "Media", "Min/Max", "Can.", "Banda", "Largh.", "Standard", "Flussi", "Sicurezza", "Staz.", "Uso %", "k/v/r" };
        public static List<string> TableRow(WifiAp a) => new List<string> {
            (a.Connected ? "● " : "") + a.SsidText, a.Bssid, a.Vendor.Length > 22 ? a.Vendor.Substring(0, 21) + "…" : a.Vendor, a.Rssi.ToString(It), a.RssiAvg.ToString("0", It), a.Samples > 0 ? $"{a.RssiMin}/{a.RssiMax}" : "",
            a.ChannelText, a.Band, a.WidthMHz.ToString(It), a.Standard.Replace("802.11", ""), a.Streams > 0 ? a.Streams.ToString(It) : "", a.Security, a.Stations >= 0 ? a.Stations.ToString(It) : "", a.ChannelUtilPct >= 0 ? a.ChannelUtilPct.ToString("0", It) : "", a.RoamingText.Replace("802.11", "") };

        public static List<string> TopBssids(WifiSurvey s, int n = 6) =>
            s.Aps.OrderByDescending(a => a.Connected).ThenByDescending(a => a.RssiAvg).Take(n).Select(a => a.Bssid).ToList();

        public static string Html(WifiSurvey s, string stamp, IList<string>? selected = null)
        {
            static string E(string x) => WebUtility.HtmlEncode(x ?? "");
            string Img(byte[] png, string alt) => "<img alt=\"" + E(alt) + "\" style=\"width:100%;max-width:1100px;border:1px solid #e2e8f0;border-radius:6px;margin:6px 0\" src=\"data:image/png;base64," + Convert.ToBase64String(png) + "\">";
            return CableReport.HtmlPage("Rilievo Wi-Fi — " + s.Title, string.Join(" · ", new[] { s.Place, s.Started.ToString("dd/MM/yyyy HH:mm") }.Where(x => x.Trim().Length > 0)), TechStamp.Clean(stamp, 120), sb =>
            {
                sb.Append("<div class=\"disc\">").Append(E(Note)).Append("</div><h2>Riepilogo</h2>");
                sb.Append(CableReport.HtmlTable(new[] { "Voce", "Valore" }, Summary(s).Select(x => new[] { x.k, x.v })));
                sb.Append("<h2>Segnale nel tempo</h2>").Append(Img(WifiCharts.Signal(s, selected ?? TopBssids(s), 1100, 340, ChartExport.Theme, 1.5f), "Segnale nel tempo"));
                sb.Append("<h2>Uso dei canali</h2>");
                foreach (var b in Bands) if (s.Aps.Any(a => a.Band == b)) sb.Append(Img(WifiCharts.Channels(s.Aps, b, 1100, 280, ChartExport.Theme, s.ConnectedBssid, 1.5f), "Canali " + b));
                sb.Append("<h2>Reti viste</h2>");
                var rows = s.Aps.OrderBy(a => a.Band).ThenByDescending(a => a.Rssi).ToList();
                sb.Append(CableReport.HtmlTable(TableCols, rows.Select(TableRow), (ri, ci) => rows[ri].Connected ? "font-weight:600;color:#4D7C0F" : ci == 11 && (rows[ri].Security is "Aperta" or "WEP" || rows[ri].Ciphers.Contains("TKIP")) ? "color:#B45309;font-weight:600" : ""));
                var con = s.Aps.FirstOrDefault(a => a.Connected);
                foreach (var a in s.Aps.Where(a => a.Connected).Concat(s.Aps.Where(a => !a.Connected).OrderByDescending(a => a.Rssi)).Take(8))
                    sb.Append("<h2>Dettagli IE · ").Append(E(a.SsidText + " · " + a.Bssid)).Append("</h2><ul>").Append(string.Concat(a.Details.Select(d => "<li>" + E(d) + "</li>"))).Append("</ul>");
            });
        }

        public static byte[] Pdf(WifiSurvey s, string stamp, byte[]? logo, IList<string>? selected = null)
        {
            stamp = TechStamp.Clean(stamp, 120);
            var doc = CableReport.NewDoc("Rilievo Wi-Fi " + s.Title); var sec = CableReport.NewSection(doc, true); var width = CableReport.LandscapeWidth;
            CableReport.Header(sec, logo, "Rilievo Wi-Fi", s.Title, string.Join(" · ", new[] { s.Place, s.Started.ToString("dd/MM/yyyy HH:mm") }.Where(x => x.Trim().Length > 0)), stamp, width);
            CableReport.Footer(sec, stamp, width, "rilievo Wi-Fi");
            var n = sec.AddParagraph(Note); n.Format.Font.Size = 8; n.Format.Font.Color = CableReport.Slate; n.Format.SpaceAfter = 6;
            void H(string t, bool pb = false) { var h = sec.AddParagraph(t); h.Format.Font.Bold = true; h.Format.Font.Size = 11; h.Format.Font.Color = CableReport.Violet; h.Format.SpaceBefore = 8; h.Format.SpaceAfter = 3; h.Format.KeepWithNext = true; if (pb) h.Format.PageBreakBefore = true; }
            var tab = sec.AddTable(); tab.Borders.Bottom.Color = CableReport.LineC; tab.Borders.Bottom.Width = 0.5; tab.AddColumn(Unit.FromCentimeter(5)); tab.AddColumn(Unit.FromCentimeter(width - 5));
            foreach (var (k, v) in Summary(s)) { var row = tab.AddRow(); row.TopPadding = 1.5; row.BottomPadding = 1.5; row.Cells[0].AddParagraph(k).Format.Font.Color = CableReport.Slate; row.Cells[1].AddParagraph(v).Format.Font.Bold = true; }
            void Chart(byte[] png, double wcm) { var p = sec.AddParagraph(); p.Format.SpaceBefore = 4; p.Format.KeepTogether = true; var im = p.AddImage("base64:" + Convert.ToBase64String(png)); im.Width = Unit.FromCentimeter(wcm); im.LockAspectRatio = true; }
            H("Segnale nel tempo"); Chart(WifiCharts.Signal(s, selected ?? TopBssids(s), 1100, 330, ChartExport.Theme, 2), width);
            H("Uso dei canali", true);
            foreach (var b in Bands) if (s.Aps.Any(a => a.Band == b)) Chart(WifiCharts.Channels(s.Aps, b, 1100, 250, ChartExport.Theme, s.ConnectedBssid, 2), width * 0.92);
            H("Reti viste", true);
            var t = sec.AddTable(); t.Format.Font.Size = 6.8; t.Borders.Bottom.Color = CableReport.LineC; t.Borders.Bottom.Width = 0.4;
            double[] w = { 3.4, 2.6, 2.6, 0.9, 1.0, 1.3, 0.9, 1.3, 1.0, 2.6, 0.9, 3.0, 0.9, 0.9, 1.0 };
            var scale = width / w.Sum(); foreach (var x in w) t.AddColumn(Unit.FromCentimeter(x * scale));
            var hr = t.AddRow(); hr.HeadingFormat = true; hr.Format.Font.Bold = true; hr.Format.Font.Color = CableReport.Violet; for (int i = 0; i < TableCols.Length; i++) hr.Cells[i].AddParagraph(TableCols[i]);
            foreach (var a in s.Aps.OrderBy(a => a.Band).ThenByDescending(a => a.Rssi))
            {
                var row = t.AddRow(); row.TopPadding = 0.8; row.BottomPadding = 0.8; var cells = TableRow(a);
                for (int i = 0; i < cells.Count; i++) { var p = row.Cells[i].AddParagraph(cells[i]); if (a.Connected) { p.Format.Font.Bold = true; p.Format.Font.Color = new Color(0x4D, 0x7C, 0x0F); } }
            }
            H("Dettagli degli Information Element (rete connessa e le più forti)", true);
            foreach (var a in s.Aps.Where(a => a.Connected).Concat(s.Aps.Where(a => !a.Connected).OrderByDescending(a => a.Rssi)).Take(6))
            {
                var hh = sec.AddParagraph(a.SsidText + " · " + a.Bssid + " · " + a.Vendor); hh.Format.Font.Bold = true; hh.Format.SpaceBefore = 5; hh.Format.KeepWithNext = true;
                foreach (var d in a.Details) { var p = sec.AddParagraph("• " + d); p.Format.Font.Size = 7.4; p.Format.LeftIndent = Unit.FromCentimeter(0.3); }
            }
            var sign = sec.AddParagraph("Data: " + DateTime.Now.ToString("dd/MM/yyyy") + "        Il tecnico: " + (stamp.Length > 0 ? stamp : "______________________")); sign.Format.SpaceBefore = 18;
            return CableReport.Render(doc);
        }

        public static readonly string[] CompareCols = { "SSID", "BSSID", "Banda", "Canale A", "Canale B", "dBm A", "dBm B", "Differenza", "Stato" };
        public static List<string> CompareRow(WifiCompareRow r) => new List<string> { r.Ssid, r.Bssid, r.Band, r.ChA > 0 ? r.ChA.ToString(It) : "", r.ChB > 0 ? r.ChB.ToString(It) : "",
            double.IsNaN(r.RssiA) ? "" : r.RssiA.ToString("0", It), double.IsNaN(r.RssiB) ? "" : r.RssiB.ToString("0", It), double.IsNaN(r.Delta) ? "" : r.Delta.ToString("+0;-0;0", It) + " dB", r.Status };

        public static string CompareCsv(WifiSurvey a, WifiSurvey b, string stamp)
        {
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder(); void Line(IEnumerable<string> f) => sb.Append(string.Join(";", f.Select(C))).Append("\r\n");
            Line(new[] { "Confronto rilievi Wi-Fi", "A: " + a.Title + " " + a.Started.ToString("dd/MM/yyyy HH:mm"), "B: " + b.Title + " " + b.Started.ToString("dd/MM/yyyy HH:mm") });
            Line(CompareCols); foreach (var r in WifiCompare.Compare(a, b)) Line(CompareRow(r));
            sb.Append("\r\n"); if (stamp.Length > 0) Line(new[] { stamp }); Line(new[] { Brand.ReportFooter + " · " + Brand.NameTm + " " + Brand.Version });
            return ReportBranding.ApplyText(sb.ToString());
        }

        public static string CompareHtml(WifiSurvey a, WifiSurvey b, string stamp)
        {
            var rows = WifiCompare.Compare(a, b);
            return CableReport.HtmlPage("Confronto rilievi Wi-Fi", $"A: {a.Title} ({a.Started:dd/MM/yyyy HH:mm}) · B: {b.Title} ({b.Started:dd/MM/yyyy HH:mm})", TechStamp.Clean(stamp, 120), sb =>
            {
                sb.Append("<div class=\"disc\">Differenza = segnale medio B − A. «nuova»/«scomparsa»: BSSID visto in un solo rilievo; variazioni sotto 6 dB considerate invariate.</div>");
                sb.Append(CableReport.HtmlTable(CompareCols, rows.Select(CompareRow), (ri, ci) => ci == 8 && rows[ri].Status != "invariata" ? "font-weight:600;color:" + (rows[ri].Status is "segnale migliorato" or "nuova" ? "#4D7C0F" : "#B45309") : ""));
            });
        }
    }
}
