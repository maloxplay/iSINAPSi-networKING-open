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
using MigraDoc.DocumentObjectModel.Tables;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// alpha13: i tre export di ogni lavorazione (nomi definitivi di pulsanti, titoli e file):
    /// 1) RISULTATO TEST COMPLETO — tutti i cavi con dati e grafici (PDF + HTML + CSV dei dati);
    /// 2) RISULTATO TEST SINTETICO — riepilogo su UNA pagina (PDF + HTML + CSV di riepilogo), righe e caratteri adattivi;
    /// 3) RELAZIONE TECNICA TEST — documento descrittivo per il cliente (PDF + HTML).
    /// Verifica prestazionale fino a 1 Gbit/s: nessun riferimento a norme di cablaggio.
    /// </summary>
    public static class CableSessionExports
    {
        public const string CompleteTitle = "Risultato test completo", SyntheticTitle = "Risultato test sintetico", ReportTitle = "Relazione tecnica test";
        public const string CompleteStem = "risultato-test-completo", SyntheticStem = "risultato-test-sintetico", ReportStem = "relazione-tecnica-test";

        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string F(double v, string f = "0.0") => v < 0 || double.IsNaN(v) ? "—" : v.ToString(f, It);
        /// <summary>alpha16.9: «949 (118,7)» = Mbit/s e, fra parentesi, MB/s (1 MB/s = 8 Mbit/s); compatto per le tabelle a riga fissa.</summary>
        internal static string Dual(double mbps) => mbps < 0 || double.IsNaN(mbps) ? "—" : F(mbps, "0") + " (" + F(mbps / 8.0, "0.0") + ")";
        /// <summary>«↓ 118,7 ↑ 117,6 MB/s» per le righe di testo della taratura.</summary>
        internal static string CalMB(CableSessionEntry c) => $" ({F(c.TcpDown / 8.0, "0.0")} / {F(c.TcpUp / 8.0, "0.0")} MB/s)";
        private static string E(string? x) => WebUtility.HtmlEncode(x ?? "");
        private static string When(CableSession s)
        {
            if (s.Entries.Count == 0) return DateTime.Now.ToString("dd/MM/yyyy");
            var a = s.Entries.Min(e => e.At); var b = s.Entries.Max(e => e.At);
            return a.Date == b.Date ? a.ToString("dd/MM/yyyy") + " " + a.ToString("HH:mm") + "–" + b.ToString("HH:mm") : a.ToString("dd/MM/yyyy HH:mm") + " – " + b.ToString("dd/MM/yyyy HH:mm");
        }
        private static string Pct(CableSessionEntry e) => e.PctDown < 0 && e.PctUp < 0 ? "—" : $"{F(e.PctDownShown, "0")}/{F(e.PctUpShown, "0")}%";
        /// <summary>alpha16.3: latenza a riposo / sotto carico.</summary>
        private static string Lat(CableSessionEntry e) => F(e.IdlePingMs, "0.00") + " / " + F(e.LoadPingMs, "0.00");

        private static string Hour(CableSession s, CableSessionEntry e) => s.Entries.Count > 0 && s.Entries.Min(x => x.At).Date != s.Entries.Max(x => x.At).Date ? e.At.ToString("dd/MM HH:mm") : e.At.ToString("HH:mm");

        // =====================================================================  1) COMPLETO
        public static byte[] CompletePdf(CableSession s, string stamp, byte[]? logo, Action<int, int>? progress = null)
            => CableSessionReport.ExtendedPdf(s, stamp, logo, progress, CompleteTitle);

        /// <summary>HTML completo: riepilogo della lavorazione e poi, cavo per cavo, il rapporto con dati e grafici.</summary>
        public static string CompleteHtml(CableSession s, string stamp)
        {
            stamp = TechStamp.Clean(stamp, 120);
            var summary = CableSessionReport.Html(s, stamp);
            var sb = new StringBuilder("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(CompleteTitle + " — " + s.Title)).Append("</title>");
            sb.Append(Styles(summary));
            var first = s.Entries.FirstOrDefault(e => e.Result != null);
            string? cableHtml = first != null ? CableReport.Html(first.Result!, stamp) : null;
            if (cableHtml != null) sb.Append(Styles(cableHtml));
            sb.Append("<style>section.cavo{page-break-before:always;border-top:3px solid #B0FF00;margin-top:30px;padding-top:6px}</style></head><body>");
            sb.Append("<h1 style=\"color:#6D28D9\">").Append(E(CompleteTitle)).Append("</h1>");
            sb.Append(Body(summary));
            int k = 0;
            foreach (var e in s.Calibrations.Concat(s.Entries))
            {
                k++;
                sb.Append("<section class=\"cavo\" id=\"cavo-").Append(k).Append("\">");
                if (e.Result != null) sb.Append(Body(CableReport.Html(e.Result, stamp)));
                else sb.Append("<h2>").Append(E(e.Name)).Append("</h2><p>Esito: ").Append(E(e.IsCalibration ? e.StatusFull : e.VerdictText)).Append(e.Reused ? ". Taratura non rifatta in questa lavorazione: grafici e dati completi sono nella lavorazione di origine.</p>" : ". Dati completi non disponibili (lavorazione importata dal riepilogo CSV).</p>");
                if (e.Edited) sb.Append(CableEditsReport.Html(s, e));
                sb.Append("</section>");
            }
            sb.Append("</body></html>");
            return ReportBranding.ApplyHtml(sb.ToString());
        }

        /// <summary>CSV dei dati completi: riepilogo per cavo e poi tutte le serie misurate (UTF-8, separatore ;).</summary>
        public static string CompleteCsv(CableSession s) => CableSessionStore.SummaryCsvText(s) + "\r\n" + ReportBranding.StripTextHeader(CableSessionStore.DetailCsvText(s));

        private static string Styles(string html)
        {
            var sb = new StringBuilder(); int i = 0;
            while ((i = html.IndexOf("<style", i, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var j = html.IndexOf("</style>", i, StringComparison.OrdinalIgnoreCase); if (j < 0) break;
                sb.Append(html, i, j + 8 - i); i = j + 8;
            }
            return sb.ToString();
        }
        private static string Body(string html)
        {
            var b = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase); if (b < 0) return html;
            b = html.IndexOf('>', b) + 1;
            var e = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase); if (e < b) e = html.Length;
            var body = html.Substring(b, e - b);
            var hdr = ReportBranding.HtmlHeader();   // alpha16.7: l'intestazione personalizzata compare una sola volta, in cima al documento composto
            return hdr.Length > 0 ? body.Replace(hdr, "") : body;
        }

        // =====================================================================  2) SINTETICO (una pagina)
        /// <summary>alpha16.10: «Cavo» ed «Esito» stretti (bastano «Taratura T1», «NON CONFORME»; testi più lunghi vanno a capo), colonna «m» (lunghezza) stretta,
        /// «Presa / punto rete» prende tutto lo spazio libero ed è la colonna più larga. w = 0 → colonna flessibile.</summary>
        private static readonly (string h, double w)[] SynCols =
            { ("N.", 0.75), ("Cavo", 3.2), ("Presa / punto rete", 0), ("m", 0.95), ("Cat.", 0.9), ("Esito", 3.35), ("↓ Mbit/s\n(MB/s)", 2.1), ("↑ Mbit/s\n(MB/s)", 2.1), ("% tar.\n↓/↑", 1.85), ("UDP\npersi %", 1.45), ("Latenza ms\nriposo/carico", 2.35), ("Data/ora\n(AA/MM/GG)", 2.5) };
        /// <summary>alpha16.10: tutte le prove (tarature comprese) nello stesso giorno → la colonna «Data e ora» mostra solo l'ora (la data è nell'intestazione) e la larghezza liberata va a «Cavo».</summary>
        internal static bool SynSameDay(CableSession s) { var all = SynRows(s); return all.Count == 0 || all.Min(x => x.e.At).Date == all.Max(x => x.e.At).Date; }
        internal static string SynWhen(CableSession s, CableSessionEntry e) => e.At.ToString("yy/MM/dd HH:mm", CultureInfo.InvariantCulture);   // sempre data breve AA/MM/GG + ora
        /// <summary>Indice della colonna flessibile «Presa / punto rete».</summary>
        internal const int SynFlex = 2;
        /// <summary>alpha16.10: larghezze (%) delle 12 colonne del riepilogo sintetico HTML (prima erano 10 valori per 11 colonne: colonne spostate e tagliate).</summary>
        internal static readonly double[] SynHtmlCols = { 2.7, 12, 22.9, 3.5, 3.3, 12.3, 8, 8, 6.8, 5.3, 8.6, 6.6 };
        /// <summary>alpha16.10: larghezze (cm) delle colonne del riepilogo sintetico per un blocco largo <paramref name="blockW"/> cm.</summary>
        internal static double[] SyntheticWidths(double blockW, int blocks)
        {
            return SyntheticWidths(blockW, blocks, false);
        }
        internal static double[] SyntheticWidths(double blockW, int blocks, bool sameDay)
        {
            double fixedW = SynCols.Sum(c => c.w);
            double scale = blocks == 1 ? 1 : Math.Min(1, (blockW - 2.0) / fixedW);
            var widths = SynCols.Select(c => c.w > 0 ? c.w * scale : 0).ToArray();
            widths[SynFlex] = Math.Max(2.0, blockW - widths.Sum());
            return widths;
        }
        /// <summary>alpha16.10: lunghezza in metri del cavo (dal campo della prova), «—» se non indicata (anche nelle lavorazioni precedenti).</summary>
        internal static double? LengthOf(CableSessionEntry e) => e.LengthM ?? e.Result?.Config.LengthM;
        internal static string LengthText(CableSessionEntry e) { var l = LengthOf(e); return l.HasValue ? l.Value.ToString("0.#", It) : "—"; }
        /// <summary>alpha16.10: nota informativa per le lunghezze oltre 90 m (limite del link permanente TIA/ISO; canale 100 m). Non cambia l'esito.</summary>
        internal const double LengthWarnM = 90;
        internal static string LengthNote(CableSession s)
        {
            var over = SynRows(s).Where(x => LengthOf(x.e) is > LengthWarnM).Select(x => $"{x.e.Name} ({LengthText(x.e)} m)").ToList();
            return over.Count == 0 ? "" : "Nota sulla lunghezza: " + string.Join(", ", over) + (over.Count == 1 ? " supera" : " superano") + " i 90 m del link permanente previsti da TIA-568 / ISO/IEC 11801 (canale completo: 100 m con i cordoni). Nota informativa: l'esito della prova non cambia.";
        }

        /// <summary>Disposizione adattiva per stare in una pagina A4 orizzontale: blocchi affiancati, altezza riga e corpo del carattere.</summary>
        /// <summary>alpha16.3: righe del riepilogo = tarature (T1, T2…) seguite dai cavi (1, 2…).</summary>
        internal static List<(CableSessionEntry e, string num)> SynRows(CableSession s)
        {
            var l = new List<(CableSessionEntry, string)>(); int t = 0, n = 0;
            foreach (var c in s.Calibrations) l.Add((c, "T" + (++t)));
            foreach (var e in s.Entries) l.Add((e, (++n).ToString(CultureInfo.InvariantCulture)));
            return l;
        }

        /// <summary>alpha16.10: una sola tabella a tutta larghezza (niente blocchi affiancati), carattere 8,5 pt (mai sotto 8 pt), righe di almeno 0,30 cm:
        /// circa 50 righe di una riga per pagina A4 orizzontale; il riepilogo può occupare più pagine.</summary>
        public static (int blocks, int rowsPerBlock, double rowCm, double fontPt) SyntheticLayout(int n)
            => (1, Math.Max(1, n), SynRowCm, SynFontPt);
        internal const double SynFontPt = 8.5, SynRowCm = 0;   // 8,5 pt, interlinea automatica (~1,2), righe ad altezza automatica
        internal const double SynPadVCm = 0.07, SynPadHCm = 0.07;   // margine interno delle celle
        internal static readonly Color SynGridColor = new Color(0xD6, 0xD3, 0xE0);   // grigio chiaro appena violaceo
        internal const double SynGridPt = 0.4;
        internal const int SynRowsPerPage = 50;

        /// <summary>alpha16.10: intestazione di pagina del riepilogo sintetico (logo, titolo, cliente, personalizzazione report), ripetuta su ogni pagina.</summary>
        static void SyntheticPageHeader(Section sec, CableSession s, string stamp, byte[]? logo, double width)
        {
            var hd = sec.Headers.Primary;
            if (ReportBranding.Active)
            {
                // stesso contenuto dell'intestazione personalizzata, ma nel margine di ogni pagina
                var bt = hd.AddTable(); bt.Borders.Visible = false;
                var bp = ReportBranding.HeaderParts();
                bool img = bp.png != null;
                if (img) { bt.AddColumn(Unit.FromCentimeter(2.6)); bt.AddColumn(Unit.FromCentimeter(width - 2.6)); } else bt.AddColumn(Unit.FromCentimeter(width));
                var br = bt.AddRow(); br.VerticalAlignment = VerticalAlignment.Center;
                if (img) { try { var im = br.Cells[0].AddImage("base64:" + Convert.ToBase64String(bp.png!)); im.LockAspectRatio = true; im.Width = Unit.FromCentimeter(2.2); } catch { } }
                var bc = br.Cells[img ? 1 : 0];
                if (bp.company.Length > 0) { var p = bc.AddParagraph(bp.company); p.Format.Font.Size = 13; p.Format.Font.Bold = true; }
                if (bp.contacts.Length > 0) { var p = bc.AddParagraph(bp.contacts); p.Format.Font.Size = 8; p.Format.Font.Color = CableReport.Slate; }
                var rule = hd.AddParagraph(); rule.Format.Borders.Bottom.Width = 1.2; rule.Format.Font.Size = 2; rule.Format.SpaceAfter = 2;
            }
            var head = hd.AddTable(); head.Borders.Visible = false; head.AddColumn(Unit.FromCentimeter(1.2)); head.AddColumn(Unit.FromCentimeter(width - 1.2));
            var hr = head.AddRow(); hr.VerticalAlignment = VerticalAlignment.Center;
            if (logo != null) { var img = hr.Cells[0].AddImage("base64:" + Convert.ToBase64String(logo)); img.Width = Unit.FromCentimeter(1.0); img.LockAspectRatio = true; }
            var t = hr.Cells[1].AddParagraph(SyntheticTitle + " — " + s.Title); t.Format.Font.Size = 13; t.Format.Font.Bold = true; t.Format.Font.Color = CableReport.Violet;
            var d = hr.Cells[1].AddParagraph(string.Join(" · ", new[] { s.Customer.Trim().Length > 0 ? "Cliente: " + s.Customer.Trim() : "", s.Site.Trim().Length > 0 ? "Luogo: " + s.Site.Trim() : "", When(s), CableReport.Disclaimer }.Where(x => x.Length > 0)));
            d.Format.Font.Size = 7.5; d.Format.Font.Color = CableReport.Slate;
        }

        public static byte[] SyntheticPdf(CableSession s, string stamp, byte[]? logo)
        {
            stamp = TechStamp.Clean(stamp, 120);
            var doc = CableReport.NewDoc(SyntheticTitle + " — " + s.Title);
            var sec = doc.AddSection(); var ps = sec.PageSetup; ps.PageFormat = PageFormat.A4; ps.Orientation = Orientation.Landscape;
            double width = 29.7 - 2.4;
            // alpha16.10: intestazione (personalizzazione report + titolo) ripetuta su OGNI pagina, nel margine superiore
            bool branded = ReportBranding.Active;
            bool brandLogo = branded && ReportBranding.LogoRaster != null;
            ps.TopMargin = Unit.FromCentimeter(!branded ? 1.6 : brandLogo ? 3.0 : 2.4); ps.HeaderDistance = Unit.FromCentimeter(0.35);
            ps.BottomMargin = Unit.FromCentimeter(0.75); ps.LeftMargin = Unit.FromCentimeter(1.2); ps.RightMargin = Unit.FromCentimeter(1.2);
            ps.FooterDistance = Unit.FromCentimeter(0.3);
            SyntheticPageHeader(sec, s, stamp, logo, width);
            var (ok, w, b, inv) = s.Totals();
            var tot = sec.AddParagraph(); tot.Format.SpaceBefore = 0; tot.Format.SpaceAfter = 1; tot.Format.Font.Size = 8.5;
            tot.AddFormattedText($"{s.Entries.Count} cavi · ", TextFormat.Bold);
            tot.AddFormattedText($"{ok} CONFORMI", new Font { Bold = true, Color = CableReport.VerdictColor(CableVerdict.Conforme) }); tot.AddText(" · ");
            tot.AddFormattedText($"{b} NON CONFORMI", new Font { Bold = true, Color = CableReport.VerdictColor(CableVerdict.NonConforme) });
            if (w > 0) { tot.AddText(" · "); tot.AddFormattedText($"{w} da verificare", new Font { Bold = true, Color = CableReport.VerdictColor(CableVerdict.DaVerificare) }); }
            var (lo, lk) = s.LinkTotals();
            if (lo + lk > 0) { tot.AddText(" · "); tot.AddFormattedText($"{lo} LINK OK · {lk} LINK KO", new Font { Bold = true, Color = CableReport.VerdictColor(CableVerdict.LinkOk) }); tot.AddText(" (solo link, senza throughput)"); }
            if (inv > 0) { tot.AddText(" · "); tot.AddFormattedText($"{inv} prove non valide", new Font { Color = CableReport.Slate }); }
            var cal = s.Calibration; tot.AddText(cal != null ? $"   ·   Taratura {s.CalibrationTag(cal.Id)}: ↓ {F(cal.TcpDown, "0")} ↑ {F(cal.TcpUp, "0")} Mbit/s{CalMB(cal)}" : "   ·   Nessuna taratura: soglie assolute");

            var (blocks, rows, rowCm, pt) = SyntheticLayout(SynRows(s).Count);
            double blockW = width;
            bool sameDay = SynSameDay(s);
            var widths = SyntheticWidths(blockW, blocks, sameDay);   // alpha16.10
            var tb = sec.AddTable(); tb.Format.Font.Size = pt;
            // alpha16.10: griglia leggera (linee sottili grigio chiaro fra righe e colonne + bordo esterno)
            tb.Borders.Color = SynGridColor; tb.Borders.Width = SynGridPt;
            tb.Borders.Left.Width = SynGridPt; tb.Borders.Right.Width = SynGridPt; tb.Borders.Top.Width = SynGridPt; tb.Borders.Bottom.Width = SynGridPt;
            tb.LeftPadding = Unit.FromCentimeter(SynPadHCm); tb.RightPadding = Unit.FromCentimeter(SynPadHCm); tb.TopPadding = Unit.FromCentimeter(SynPadVCm); tb.BottomPadding = Unit.FromCentimeter(SynPadVCm);
            for (int bk = 0; bk < blocks; bk++) { foreach (var cw in widths) tb.AddColumn(Unit.FromCentimeter(cw)); if (bk < blocks - 1) tb.AddColumn(Unit.FromCentimeter(0.3)); }
            int per = widths.Length + 1;
            var h = tb.AddRow(); h.HeadingFormat = true; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF); h.VerticalAlignment = VerticalAlignment.Center;   // alpha16.10: intestazione ripetuta su ogni pagina
            for (int bk = 0; bk < blocks; bk++) for (int i = 0; i < SynCols.Length; i++) { var hp = h.Cells[bk * per + i].AddParagraph(); hp.Format.Alignment = ParagraphAlignment.Justify; var parts = SynCols[i].h.Split('\n'); for (int k = 0; k < parts.Length; k++) { if (k > 0) hp.AddLineBreak(); hp.AddText(parts[k]); } }
            for (int r = 0; r < rows; r++)
            {
                var row = tb.AddRow(); row.HeightRule = RowHeightRule.Auto; row.VerticalAlignment = VerticalAlignment.Center;   // alpha16.10: altezza automatica, la riga cresce se il testo va a capo   // alpha16.10: la riga cresce se «Presa / punto rete» va a capo
                for (int bk = 0; bk < blocks; bk++)
                {
                    var all = SynRows(s);
                    int idx = bk * rows + r; if (idx >= all.Count) continue;
                    var e = all[idx].e;
                    // alpha16.10: nome e presa sempre interi (mai «…»): se non ci stanno vanno a capo e la riga cresce
                    var v = new[] { all[idx].num, e.Name, e.Outlet, LengthText(e), e.CategoryText.Replace("categoria non indicata", "n.i.").Replace("Cat. ", ""), e.IsCalibration ? e.CalibrationStatus : e.VerdictText,
                        Dual(e.TcpDown), Dual(e.TcpUp), Pct(e), F(e.UdpLossPct, "0.00"), Lat(e), SynWhen(s, e) };
                    for (int i = 0; i < v.Length; i++)
                    {
                        var p = row.Cells[bk * per + i].AddParagraph(v[i] ?? "");
                        p.Format.Alignment = ParagraphAlignment.Justify;   // alpha16.10: giustificato, ultima riga a sinistra, senza sillabazione
                        if (i == 1) p.Format.Font.Bold = true;
                        if (i == 5) { p.Format.Font.Bold = true; p.Format.Font.Color = CableReport.VerdictColor(e.Verdict); }   // alpha17: l'indice era rimasto 4 (Cat.) dopo l'aggiunta della colonna «m»: in grassetto e colorato va l'esito
                        if (i == 5 && e.Edited) { var mp = row.Cells[bk * per + i].AddParagraph(CableEntryEditor.Marker); mp.Format.Font.Size = 7.5; mp.Format.Font.Italic = true; mp.Format.Font.Color = CableEditsReport.MarkColor; }   // alpha17: misura modificata dopo la registrazione
                    }
                }
            }
            if (s.Entries.Count == 0) { var r0 = tb.AddRow(); r0.Cells[0].MergeRight = widths.Length - 1; r0.Cells[0].AddParagraph("Nessuna prova nella lavorazione."); }
            var lnote = LengthNote(s);
            if (s.Entries.Any(x => x.Edited)) { var ep = sec.AddParagraph(CableEditsReport.Legend); ep.Format.SpaceBefore = 3; ep.Format.Font.Size = 7.5; ep.Format.Font.Color = CableEditsReport.MarkColor; }
            if (lnote.Length > 0) { var lp = sec.AddParagraph(lnote); lp.Format.SpaceBefore = 4; lp.Format.Font.Size = 7.5; lp.Format.Font.Color = new Color(0xB4, 0x53, 0x09); }
            var sign = sec.AddParagraph(); sign.Format.KeepTogether = true; sign.Format.SpaceBefore = 2; sign.Format.Font.Size = 7; sign.Format.LineSpacingRule = LineSpacingRule.Exactly; sign.Format.LineSpacing = Unit.FromPoint(8);   // alpha16.10: spazio recuperato per le righe che crescono
            sign.AddText("Data: " + DateTime.Now.ToString("dd/MM/yyyy") + "    Il tecnico: ");
            sign.AddFormattedText(stamp.Length > 0 ? stamp : "____________________", new Font { Name = EmbeddedFontResolver.Mono, Color = CableReport.Violet });
            sign.AddText("    % tar.: valore reale rispetto alla taratura (soglie: " + ThrText(s) + ") · Persi/Jitter: prova UDP a velocità costante · Tra parentesi MB/s: " + SpeedMath.MBNote);
            CableReport.Footer(sec, stamp, width, SyntheticTitle.ToLowerInvariant());
            return CableReport.Render(doc);
        }

        public static string SyntheticHtml(CableSession s, string stamp)
        {
            stamp = TechStamp.Clean(stamp, 120);
            var (blocks, rows, _, pt) = SyntheticLayout(SynRows(s).Count);
            double fs = Math.Round(pt * 1.25, 1); // px a schermo ≈ pt di stampa
            var (ok, w, b, inv) = s.Totals();
            var sb = new StringBuilder("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(SyntheticTitle + " — " + s.Title)).Append("</title><style>");
            sb.Append("@page{size:A4 landscape;margin:10mm}html,body{margin:0}body{font-family:Segoe UI,Arial,sans-serif;color:#0f172a;padding:10px 14px}");
            sb.Append(".pagina{max-width:277mm;margin:0 auto;page-break-inside:avoid}h1{color:#6D28D9;font-size:18px;margin:0}.sub{color:#475569;font-size:11px;margin:2px 0 6px}");
            sb.Append(".tot{font-size:12px;margin:4px 0 6px}.tot b{margin-right:8px}.blocchi{display:flex;gap:8px;align-items:flex-start}");
            sb.Append("table{border-collapse:collapse;width:100%;font-size:").Append(fs.ToString(CultureInfo.InvariantCulture)).Append("px;table-layout:fixed}");
            sb.Append("th,td{border:0.5px solid #D6D3E0;padding:3px 4px;line-height:1.2;white-space:nowrap;overflow:visible;text-overflow:clip;text-align:left;vertical-align:top}th{color:#6D28D9;background:#F5F3FF;white-space:normal;overflow:visible}");
            // alpha16.10: nome del cavo e «Presa / punto rete» sempre interi, a capo senza sillabazione; la riga cresce
            sb.Append("td.n,td.p,td.es{white-space:normal;overflow:visible;text-overflow:clip;overflow-wrap:normal;word-break:normal;hyphens:none}.blocchi>table{flex:1 1 0;min-width:0}");
            // alpha16.10: tutti i testi a capo giustificati senza sillabare (ultima riga a sinistra: una cella di una riga appare a sinistra)
            sb.Append("table.sint th,table.sint td{text-align:justify!important;text-align-last:left!important;hyphens:none!important;-webkit-hyphens:none!important;word-break:normal!important;overflow-wrap:normal!important}");
            sb.Append(".mod{font-weight:400;font-style:italic;font-size:0.85em;color:#B45309;text-align:left;text-align-last:left}td.n{font-weight:700}.firma{font-size:11px;margin-top:8px;color:#475569}.firma span{font-family:Consolas,monospace;color:#6D28D9}footer{border-top:2px solid #B0FF00;margin-top:6px;padding-top:3px;font-size:10px;color:#475569}footer b{color:#6D28D9}");
            sb.Append("</style></head><body><div class=\"pagina\" id=\"una-pagina\">");
            sb.Append("<h1>").Append(E(SyntheticTitle + " — " + s.Title)).Append("</h1><div class=\"sub\">")
              .Append(E(string.Join(" · ", new[] { s.Customer.Trim().Length > 0 ? "Cliente: " + s.Customer.Trim() : "", s.Site.Trim().Length > 0 ? "Luogo: " + s.Site.Trim() : "", When(s), CableReport.Disclaimer }.Where(x => x.Length > 0)))).Append("</div>");
            sb.Append("<div class=\"tot\"><b>").Append(s.Entries.Count).Append(" cavi</b><b style=\"color:").Append(CableReport.HexColor(CableVerdict.Conforme)).Append("\">").Append(ok).Append(" CONFORMI</b><b style=\"color:")
              .Append(CableReport.HexColor(CableVerdict.NonConforme)).Append("\">").Append(b).Append(" NON CONFORMI</b>");
            if (w > 0) sb.Append("<b style=\"color:").Append(CableReport.HexColor(CableVerdict.DaVerificare)).Append("\">").Append(w).Append(" da verificare</b>");
            var (lo2, lk2) = s.LinkTotals();
            if (lo2 + lk2 > 0) sb.Append("<b style=\"color:").Append(CableReport.HexColor(CableVerdict.LinkOk)).Append("\">").Append(lo2).Append(" LINK OK · ").Append(lk2).Append(" LINK KO</b><span>(solo link, senza throughput) </span>");
            if (inv > 0) sb.Append("<b style=\"color:#64748b\">").Append(inv).Append(" prove non valide</b>");
            var cal = s.Calibration; sb.Append(E(cal != null ? $"Taratura {s.CalibrationTag(cal.Id)}: ↓ {F(cal.TcpDown, "0")} ↑ {F(cal.TcpUp, "0")} Mbit/s{CalMB(cal)}" : "Nessuna taratura: soglie assolute")).Append("</div><div class=\"blocchi\">");
            for (int bk = 0; bk < blocks; bk++)
            {
                sb.Append("<table class=\"sint\"><colgroup>").Append(string.Concat(SynHtmlCols.Select(x => "<col style=\"width:" + x.ToString(CultureInfo.InvariantCulture) + "%\">"))).Append("</colgroup><tr>");
                foreach (var c in SynCols) sb.Append("<th>").Append(string.Join("<br>", c.h.Split('\n').Select(E))).Append("</th>");
                sb.Append("</tr>");
                for (int r = 0; r < rows; r++)
                {
                    var all = SynRows(s);
                    int idx = bk * rows + r; if (idx >= all.Count) break;
                    var e = all[idx].e;
                    sb.Append("<tr><td>").Append(E(all[idx].num)).Append("</td><td class=\"n\" title=\"").Append(E(e.Name)).Append("\">").Append(E(e.Name).Replace("-", "-<wbr>")).Append("</td><td class=\"p\">").Append(E(e.Outlet)).Append("</td><td>").Append(E(LengthText(e))).Append("</td><td>").Append(E(e.CategoryText.Replace("Cat. ", "")))
                      .Append("</td><td class=\"es\" style=\"font-weight:700;color:").Append(CableReport.HexColor(e.Verdict)).Append("\">").Append(E(e.IsCalibration ? e.CalibrationStatus : e.VerdictText)).Append(e.Edited ? "<div class=\"mod\">" + CableEntryEditor.Marker + "</div>" : "").Append("</td><td>").Append(Dual(e.TcpDown)).Append("</td><td>").Append(Dual(e.TcpUp))
                      .Append("</td><td>").Append(E(Pct(e))).Append("</td><td>").Append(F(e.UdpLossPct, "0.00")).Append("</td><td>").Append(E(Lat(e))).Append("</td><td>").Append(E(SynWhen(s, e))).Append("</td></tr>");
                }
                sb.Append("</table>");
            }
            sb.Append("</div><p class=\"nota-mb\" style=\"font-size:10px;color:#475569;margin:4px 0\">Tra parentesi i MB/s: ").Append(E(SpeedMath.MBNote)).Append("</p>");
            if (s.Entries.Any(x => x.Edited)) sb.Append("<p class=\"mod\" style=\"font-size:10px;margin:4px 0\">").Append(E(CableEditsReport.Legend)).Append("</p>");
            var lnh = LengthNote(s); if (lnh.Length > 0) sb.Append("<p style=\"font-size:10px;color:#B45309;margin:4px 0\">").Append(E(lnh)).Append("</p>");
            sb.Append("<div class=\"firma\">Data: ").Append(DateTime.Now.ToString("dd/MM/yyyy")).Append(" · Il tecnico: <span>").Append(E(stamp.Length > 0 ? stamp : "____________________")).Append("</span></div>");
            sb.Append("<footer>").Append(Brand.CreditHtml).Append(" — ").Append(E(Brand.NameTm + " " + Brand.Version)).Append("</footer></div></body></html>");
            return ReportBranding.ApplyHtml(sb.ToString());
        }

        // =====================================================================  3) RELAZIONE TECNICA
        /// <summary>Anomalie (righe non conformi / da verificare / non valide) con l'intervento consigliato per ciascuna.</summary>
        public static List<(CableSessionEntry e, string anomaly, string action)> Issues(CableSession s)
        {
            var list = new List<(CableSessionEntry, string, string)>();
            foreach (var e in s.Entries.Where(x => x.Verdict is not (CableVerdict.Conforme or CableVerdict.LinkOk)))
            {
                var finds = e.Result?.Findings.Where(f => f.Level != CableVerdict.Conforme).Select(f => f.Text).ToList() ?? new List<string>();
                var anomaly = finds.Count > 0 ? string.Join("; ", finds) : e.Reason.Length > 0 ? e.Reason : e.VerdictText.ToLowerInvariant();
                list.Add((e, anomaly, Action(e)));
            }
            return list;
        }

        public static string Action(CableSessionEntry e)
        {
            if (CableEvaluator.IsRepeatReason(e.Verdict, e.Reason)) return "Ripetere la prova a collegamento già attivo da qualche minuto (il ping iniziale non era assestato; il cavo non risulta difettoso).";
            if (e.Verdict == CableVerdict.NonValida) return "Ripetere la prova con una scheda Ethernet cablata (la prova eseguita non comprendeva il cavo).";
            var acts = new List<string>();
            bool gig = e.Category >= CableCategory.Cat5e && e.Category != CableCategory.NonIndicata;
            if (e.LinkMbps > 0 && e.LinkMbps < 1000 && gig) acts.Add("link negoziato a " + e.LinkMbps + " Mbit/s: verificare la continuità delle 4 coppie (in particolare 4-5 e 7-8), rifare le terminazioni di presa e patch panel e sostituire i cordoni");
            if (e.Duplex == "half") acts.Add("half duplex: verificare le impostazioni della porta dello switch (autonegoziazione) e il cordone");
            if (e.Errors > 0) acts.Add("errori della scheda di rete: sostituire i cordoni e ricontrollare le terminazioni");
            if (e.UdpLossPct > 0.5) acts.Add("perdite di pacchetti: controllare terminazioni, raggi di curvatura, vicinanza a cavi di alimentazione");
            { double thr = (e.Thr ?? CableEvaluator.Current).OneWayCal; if ((e.PctDown >= 0 && e.PctDown < thr) || (e.PctUp >= 0 && e.PctUp < thr)) acts.Add($"throughput sotto il {thr:0}% della taratura: ripetere la prova, poi verificare cordoni e terminazioni"); }
            if (acts.Count == 0 && e.LinkMbps <= 0) acts.Add("velocità negoziata non letta: controllare che la prova usi la scheda Ethernet collegata al cavo e che il link sia attivo, poi ripetere");
            if (acts.Count == 0) acts.Add("ripetere la prova; se l'esito resta uguale, rifare le terminazioni e sostituire i cordoni");
            return char.ToUpper(acts[0][0]) + string.Join("; ", acts).Substring(1) + ".";
        }

        private static List<(string k, string v)> Instruments(CableSession s)
        {
            var l = new List<(string, string)>();
            var any = s.Calibration ?? s.Entries.FirstOrDefault();
            var r = s.Entries.Select(e => e.Result).FirstOrDefault(x => x != null) ?? any?.Result;
            l.Add(("Programma", $"{Brand.NameTm} {Brand.Version} ({Brand.ReportFooter})"));
            var nic = any != null && any.Nic.Length > 0 ? any.Nic + (any.Driver.Length > 0 ? " · driver " + any.Driver : "") : r?.Before?.Description ?? r?.Config.NicName ?? "";
            l.Add(("Host e scheda di rete", nic.Length > 0 ? nic : "non indicata"));
            var terms = s.Entries.Select(e => e.Terminator + (e.Model.Length > 0 ? " (" + e.Model + ")" : "")).Where(x => x.Trim().Length > 0).Distinct().ToList();
            l.Add(("Server di test all'altro capo", terms.Count > 0 ? string.Join(", ", terms) : "non indicato"));
            var cal = s.Calibration;
            l.Add(("Taratura", cal != null ? $"{s.CalibrationTag(cal.Id)} del {cal.At:dd/MM/yyyy HH:mm} · {cal.StatusFull} · ↓ {F(cal.TcpDown, "0")} ↑ {F(cal.TcpUp, "0")} Mbit/s (cordone corto noto buono fra host e server di test)" + (cal.TcpDown >= 0 && cal.TcpUp >= 0 ? CalMB(cal) : "") : "non eseguita: throughput valutato con le soglie assolute"));
            return l;
        }

        public static string Overall(CableSession s)
        {
            var (ok, w, b, inv) = s.Totals(); var (lo, lk) = s.LinkTotals();
            if (b + w + inv + lk > 0) return "I collegamenti indicati al punto 5 richiedono gli interventi consigliati e una nuova prova.";
            if (lo > 0 && ok == 0) return "Tutti i collegamenti verificati hanno link regolare (verifica senza misura del throughput).";
            return lo > 0 ? "I collegamenti misurati raggiungono le prestazioni attese; quelli verificati in «Solo link» hanno link regolare." : "Tutti i collegamenti provati raggiungono le prestazioni attese.";
        }

        /// <summary>alpha16.7: soglie realmente usate dai cavi della lavorazione (con «soglia personalizzata» se diverse dai predefiniti).</summary>
        public static string ThrText(CableSession s) => s.ThresholdsUsed().text;

        public static string Method(CableSession s) =>
            "Verifica prestazionale del collegamento fino a 1 Gbit/s. Per ogni cavo o presa l'host del tecnico, collegato a un capo, misura con un " +
            "Server di test collegato all'altro capo: velocità e duplex negoziati e stabilità del link; throughput TCP in upload, in download e nei due sensi " +
            "insieme; prova UDP a velocità costante (pacchetti persi e jitter); latenza a riposo e sotto carico; contatori di errore della scheda. " +
            "Soglie di conformità: CONFORME se il throughput TCP raggiunge la soglia sul valore atteso (massimo pratico TCP con MTU 1500: circa 941 Mbit/s a 1 Gbit/s " +
            "e 94 Mbit/s a 100 Mbit/s) o, con taratura, la soglia sulla taratura (la fase TCP nei due sensi insieme è una prova SECONDARIA: sotto soglia aggiunge solo una nota, perché dipende anche dal carico di server di test e host, e non cambia l'esito); " +
            "DA VERIFICARE sotto soglia, "+
            "o con ritrasmissioni, perdite o errori anomali; NON CONFORME sotto o con link negoziato inferiore a quanto previsto per la categoria. " +
            "Una prova eseguita con una scheda senza fili o virtuale è NON VALIDA ed esclusa dai conteggi. Le prove «Solo link» (senza server di test, quindi " +
            "senza misura del throughput) danno LINK OK o LINK KO e non rientrano fra conformi e non conformi. Soglie realmente usate in questa lavorazione: " + ThrText(s) + ".";

        public static byte[] ReportPdf(CableSession s, string stamp, byte[]? logo, IReadOnlyList<JobSection>? others = null)
        { foreach (var e0 in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e0.Result);
            stamp = TechStamp.Clean(stamp, 120);
            var doc = CableReport.NewDoc(ReportTitle + " — " + s.Title);
            var sec = CableReport.NewSection(doc, false); double width = CableReport.PortraitWidth;
            CableReport.Header(sec, logo, ReportTitle, s.Title, string.Join(" · ", new[] { s.Customer.Trim().Length > 0 ? "Cliente: " + s.Customer.Trim() : "", s.Site.Trim().Length > 0 ? "Luogo: " + s.Site.Trim() : "" }.Where(x => x.Length > 0)), stamp, width);
            void H(string t) { var p = sec.AddParagraph(t); p.Format.Font.Bold = true; p.Format.Font.Size = 11; p.Format.Font.Color = CableReport.Violet; p.Format.SpaceBefore = 8; p.Format.SpaceAfter = 3; p.Format.KeepWithNext = true; }
            void P(string t) { var p = sec.AddParagraph(t); p.Format.Font.Size = 9; p.Format.SpaceAfter = 3; p.Format.Alignment = ParagraphAlignment.Justify; }
            void KV(IEnumerable<(string k, string v)> rows)
            {
                var t = sec.AddTable(); t.Borders.Visible = false; t.AddColumn(Unit.FromCentimeter(4.6)); t.AddColumn(Unit.FromCentimeter(width - 4.6)); t.Format.Font.Size = 9;
                foreach (var (k, v) in rows) { var r = t.AddRow(); r.TopPadding = 1; r.BottomPadding = 1; var a = r.Cells[0].AddParagraph(k); a.Format.Font.Color = CableReport.Slate; r.Cells[1].AddParagraph(v); }
            }
            H("1. Dati del lavoro");
            KV(new[] { ("Lavorazione", s.Title), ("Cliente", s.Customer.Trim().Length > 0 ? s.Customer.Trim() : "—"), ("Luogo", s.Site.Trim().Length > 0 ? s.Site.Trim() : "—"),
                       ("Data delle prove", When(s)), ("Tecnico", stamp.Length > 0 ? stamp : s.Technician.Trim().Length > 0 ? s.Technician.Trim() : "—") });
            H("2. Strumentazione e taratura"); KV(Instruments(s));
            H("3. Metodo di prova e soglie"); P(Method(s));
            H("4. Esito complessivo");
            var (ok, w, b, inv) = s.Totals();
            var ep = sec.AddParagraph(); ep.Format.Font.Size = 10; ep.Format.SpaceAfter = 4;
            ep.AddText($"Cavi provati: {s.Entries.Count}. ");
            ep.AddFormattedText($"{ok} conformi", new Font { Bold = true, Color = CableReport.VerdictColor(CableVerdict.Conforme) }); ep.AddText(", ");
            ep.AddFormattedText($"{b} non conformi", new Font { Bold = true, Color = CableReport.VerdictColor(CableVerdict.NonConforme) });
            var (lo3, lk3) = s.LinkTotals();
            ep.AddText($", {w} da verificare" + (lo3 + lk3 > 0 ? $", {lo3} LINK OK e {lk3} LINK KO (solo link, senza throughput)" : "") + (inv > 0 ? $", {inv} prove non valide" : "") + ".");
            P(Overall(s));
            H("5. Anomalie e interventi consigliati");
            var iss = Issues(s);
            if (iss.Count == 0) P("Nessuna anomalia rilevata.");
            else
            {
                var t = sec.AddTable(); t.Borders.Bottom.Color = CableReport.LineC; t.Borders.Bottom.Width = 0.4; t.Format.Font.Size = 8;
                foreach (var cw in new[] { 3.4, 2.4, 5.6, 0 }) t.AddColumn(Unit.FromCentimeter(cw > 0 ? cw : width - 11.4));
                var h = t.AddRow(); h.HeadingFormat = true; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
                foreach (var (x, i) in new[] { "Cavo / presa", "Esito", "Anomalia", "Intervento consigliato" }.Select((x, i) => (x, i))) h.Cells[i].AddParagraph(x);
                foreach (var (e, an, act) in iss)
                {
                    var r = t.AddRow(); r.TopPadding = 1.5; r.BottomPadding = 1.5;
                    r.Cells[0].AddParagraph(e.Name).Format.Font.Bold = true;
                    var v = r.Cells[1].AddParagraph(e.VerdictText); v.Format.Font.Bold = true; v.Format.Font.Color = CableReport.VerdictColor(e.Verdict);
                    if (e.Edited) { var mp = r.Cells[1].AddParagraph(CableEntryEditor.Marker); mp.Format.Font.Italic = true; mp.Format.Font.Size = 7; mp.Format.Font.Color = CableEditsReport.MarkColor; }
                    r.Cells[2].AddParagraph(an); r.Cells[3].AddParagraph(act);
                }
            }
            CableEditsReport.SessionPdf(sec, s, width, true);   // alpha17: misure modificate dopo la registrazione
            if (others != null && others.Count > 0)
            {
                H("6. Altre verifiche della lavorazione");
                var t = sec.AddTable(); t.Borders.Bottom.Color = CableReport.LineC; t.Borders.Bottom.Width = 0.4; t.Format.Font.Size = 8;
                foreach (var cw in new[] { 2.6, 2.8, 0, 4.0 }) t.AddColumn(Unit.FromCentimeter(cw > 0 ? cw : width - 9.4));
                var h = t.AddRow(); h.HeadingFormat = true; h.Format.Font.Bold = true; h.Format.Font.Color = CableReport.Violet; h.Shading.Color = new Color(0xF5, 0xF3, 0xFF);
                foreach (var (x, i) in new[] { "Data", "Sezione", "Esito / sintesi", "File" }.Select((x, i) => (x, i))) h.Cells[i].AddParagraph(x);
                foreach (var o in others.OrderBy(o => o.At)) { var r = t.AddRow(); r.TopPadding = 1.5; r.BottomPadding = 1.5; r.Cells[0].AddParagraph(o.At.ToString("dd/MM/yyyy HH:mm")); r.Cells[1].AddParagraph(o.Section).Format.Font.Bold = true; r.Cells[2].AddParagraph(o.Title + (o.Summary.Length > 0 ? " — " + o.Summary : "")); r.Cells[3].AddParagraph(o.File); }
            }
            // La firma non deve mai restare da sola in una pagina: il blocco firma (titolo + riquadro) resta unito al contenuto che lo precede.
            var prevObj = sec.Elements.Count > 0 ? sec.Elements[sec.Elements.Count - 1] : null;
            if (prevObj is Paragraph prevP) prevP.Format.KeepWithNext = true;
            else if (prevObj is Table prevT && prevT.Rows.Count > 0)
            {
                int back = 1;
                if (prevT.Rows.Count >= 2 && prevT.Rows[prevT.Rows.Count - 2].HeadingFormat) back = 2;
                prevT.Rows[prevT.Rows.Count - back].KeepWith = back;
            }
            Table sigHost;
            if (prevObj is Table hostT)
            {
                // blocco firma come righe finali (senza bordi) della tabella precedente: le righe unite con KeepWith lo portano con sé
                sigHost = hostT;
                var hr = sigHost.AddRow(); hr.Cells[0].MergeRight = sigHost.Columns.Count - 1;
                foreach (MigraDoc.DocumentObjectModel.Tables.Cell hc in hr.Cells) { hc.Borders.Visible = false; hc.Shading.Visible = false; }
                hr.TopPadding = 0; hr.BottomPadding = 0;
            }
            else { sigHost = sec.AddTable(); sigHost.AddColumn(Unit.FromCentimeter(width)); sigHost.AddRow(); }
            if (sigHost != prevObj) sigHost.Borders.Visible = false;
            sigHost.KeepTogether = sigHost != prevObj;
            var sigCell = sigHost.Rows[sigHost.Rows.Count - 1].Cells[0]; sigCell.Elements.Clear();
                var fh = sigCell.AddParagraph(others != null && others.Count > 0 ? "7. Firma" : "6. Firma"); fh.Format.Font.Bold = true; fh.Format.Font.Size = 11; fh.Format.Font.Color = CableReport.Violet; fh.Format.SpaceBefore = 8; fh.Format.SpaceAfter = 3; fh.Format.KeepWithNext = true;
                var sign = sigCell.Elements.AddTable(); sign.Borders.Visible = false; sign.AddColumn(Unit.FromCentimeter(width / 2)); sign.AddColumn(Unit.FromCentimeter(width / 2));
                var srow = sign.AddRow(); srow.TopPadding = 10;
                srow.Cells[0].AddParagraph("Data: " + DateTime.Now.ToString("dd/MM/yyyy"));
                var sc = srow.Cells[1].AddParagraph("Il tecnico"); sc.Format.Alignment = ParagraphAlignment.Center;
                var sl = srow.Cells[1].AddParagraph(stamp.Length > 0 ? stamp : " "); sl.Format.Alignment = ParagraphAlignment.Center; sl.Format.Font.Name = EmbeddedFontResolver.Mono; sl.Format.Font.Color = CableReport.Violet;
                sl.Format.Borders.Top.Color = CableReport.Slate; sl.Format.Borders.Top.Width = 0.5; sl.Format.SpaceBefore = 26;
            CableReport.Footer(sec, stamp, width, ReportTitle.ToLowerInvariant());
            return CableReport.Render(doc);
        }

        public static string ReportHtml(CableSession s, string stamp, IReadOnlyList<JobSection>? others = null)
        { foreach (var e0 in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e0.Result);
            stamp = TechStamp.Clean(stamp, 120);
            var sb = new StringBuilder("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(ReportTitle + " — " + s.Title)).Append("</title><style>");
            sb.Append("body{font-family:Segoe UI,Arial,sans-serif;margin:24px auto;max-width:900px;color:#0f172a;line-height:1.45}h1{color:#6D28D9;margin:0;font-size:22px}h2{color:#6D28D9;font-size:16px;margin:20px 0 6px;border-bottom:2px solid #B0FF00}");
            sb.Append("table{border-collapse:collapse;width:100%;font-size:13px}td,th{border-bottom:1px solid #e2e8f0;padding:4px 8px 4px 0;text-align:left;vertical-align:top}th{color:#6D28D9}td.k{color:#475569;width:30%}");
            sb.Append(".stamp{font-family:Consolas,monospace;color:#6D28D9}.firma{margin-top:30px;display:flex;justify-content:space-between}.firma div:last-child{text-align:center;min-width:280px;border-top:1px solid #475569;padding-top:4px}");
            sb.Append("footer{margin-top:28px;border-top:3px solid #B0FF00;padding-top:8px;color:#475569;font-size:12px}footer b{color:#6D28D9}</style></head><body>");
            sb.Append("<h1>").Append(E(ReportTitle)).Append("</h1><div>").Append(E(s.Title)).Append("</div><div style=\"color:#475569;font-size:12px\">").Append(E(Brand.NameTm + " " + Brand.Version + " · " + Brand.ReportFooter)).Append("</div>");
            if (stamp.Length > 0) sb.Append("<div class=\"stamp\">").Append(E(stamp)).Append("</div>");
            string KV(IEnumerable<(string k, string v)> rows) => "<table>" + string.Concat(rows.Select(r => "<tr><td class=\"k\">" + E(r.k) + "</td><td>" + E(r.v) + "</td></tr>")) + "</table>";
            sb.Append("<h2>1. Dati del lavoro</h2>").Append(KV(new[] { ("Lavorazione", s.Title), ("Cliente", s.Customer.Trim().Length > 0 ? s.Customer.Trim() : "—"), ("Luogo", s.Site.Trim().Length > 0 ? s.Site.Trim() : "—"),
                ("Data delle prove", When(s)), ("Tecnico", stamp.Length > 0 ? stamp : s.Technician.Trim().Length > 0 ? s.Technician.Trim() : "—") }));
            sb.Append("<h2>2. Strumentazione e taratura</h2>").Append(KV(Instruments(s)));
            sb.Append("<h2>3. Metodo di prova e soglie</h2><p>").Append(E(Method(s))).Append("</p>");
            var (ok, w, b, inv) = s.Totals();
            sb.Append("<h2>4. Esito complessivo</h2><p>Cavi provati: ").Append(s.Entries.Count).Append(". <b style=\"color:").Append(CableReport.HexColor(CableVerdict.Conforme)).Append("\">").Append(ok).Append(" conformi</b>, <b style=\"color:")
              .Append(CableReport.HexColor(CableVerdict.NonConforme)).Append("\">").Append(b).Append(" non conformi</b>, ").Append(w).Append(" da verificare").Append(s.LinkTotals() is var (lo4, lk4) && lo4 + lk4 > 0 ? $", {lo4} LINK OK e {lk4} LINK KO (solo link, senza throughput)" : "").Append(inv > 0 ? $", {inv} prove non valide" : "").Append(".</p><p>")
              .Append(Overall(s)).Append("</p>");
            sb.Append("<h2>5. Anomalie e interventi consigliati</h2>");
            var iss = Issues(s);
            if (iss.Count == 0) sb.Append("<p>Nessuna anomalia rilevata.</p>");
            else
            {
                sb.Append("<table><tr><th>Cavo / presa</th><th>Esito</th><th>Anomalia</th><th>Intervento consigliato</th></tr>");
                foreach (var (e, an, act) in iss) sb.Append("<tr><td><b>").Append(E(e.Name)).Append("</b></td><td style=\"font-weight:700;color:").Append(CableReport.HexColor(e.Verdict)).Append("\">").Append(E(e.VerdictText)).Append(e.Edited ? "<div class=\"mod\" style=\"color:#B45309;font-style:italic;font-weight:400\">" + CableEntryEditor.Marker + "</div>" : "").Append("</td><td>").Append(E(an)).Append("</td><td>").Append(E(act)).Append("</td></tr>");
                sb.Append("</table>");
            }
            sb.Append(CableEditsReport.SessionHtml(s, true));   // alpha17
            if (others != null && others.Count > 0)
            {
                sb.Append("<h2>6. Altre verifiche della lavorazione</h2><table><tr><th>Data</th><th>Sezione</th><th>Esito / sintesi</th><th>File</th></tr>");
                foreach (var o in others.OrderBy(o => o.At)) sb.Append("<tr><td>").Append(o.At.ToString("dd/MM/yyyy HH:mm")).Append("</td><td><b>").Append(E(o.Section)).Append("</b></td><td>").Append(E(o.Title + (o.Summary.Length > 0 ? " — " + o.Summary : ""))).Append("</td><td>").Append(E(o.File)).Append("</td></tr>");
                sb.Append("</table>");
            }
            sb.Append(others != null && others.Count > 0 ? "<h2>7. Firma</h2>" : "<h2>6. Firma</h2>").Append("<div class=\"firma\"><div>Data: ").Append(DateTime.Now.ToString("dd/MM/yyyy")).Append("</div><div>Il tecnico<br><span class=\"stamp\">").Append(E(stamp)).Append("</span></div></div>");
            sb.Append("<footer>").Append(Brand.CreditHtml).Append(" — ").Append(E(Brand.NameTm + " " + Brand.Version)).Append(" — ").Append(E(CableReport.Disclaimer)).Append("</footer></body></html>");
            return ReportBranding.ApplyHtml(sb.ToString());
        }
    }
}
