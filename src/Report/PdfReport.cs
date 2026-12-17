// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using ISinapsiNetworking.Core;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using MCell = MigraDoc.DocumentObjectModel.Tables.Cell;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// Caratteri incorporati (DejaVu, licenza Bitstream Vera / pubblico dominio) per avere lo stesso PDF su ogni sistema.
    /// Qualunque famiglia richiesta viene ricondotta a DejaVu Sans (o Sans Mono per i caratteri a spaziatura fissa).
    /// </summary>
    public sealed class EmbeddedFontResolver : IFontResolver
    {
        public const string Sans = "DejaVu Sans", Mono = "DejaVu Sans Mono";
        private static readonly object Lock = new object();
        private static bool _installed;

        public static void Install()
        {
            lock (Lock)
            {
                if (_installed) return;
                if (GlobalFontSettings.FontResolver == null) GlobalFontSettings.FontResolver = new EmbeddedFontResolver();
                _installed = true;
            }
        }

        public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
        {
            bool mono = familyName.IndexOf("mono", StringComparison.OrdinalIgnoreCase) >= 0 || familyName.IndexOf("courier", StringComparison.OrdinalIgnoreCase) >= 0 || familyName.IndexOf("consolas", StringComparison.OrdinalIgnoreCase) >= 0;
            if (mono) return new FontResolverInfo("DejaVuSansMono", bold, italic);
            return bold ? new FontResolverInfo("DejaVuSans-Bold", false, italic) : new FontResolverInfo("DejaVuSans", false, italic);
        }

        public byte[]? GetFont(string faceName)
        {
            using var s = typeof(EmbeddedFontResolver).Assembly.GetManifestResourceStream("font." + faceName + ".ttf");
            if (s == null) return null;
            using var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
        }
    }

    /// <summary>Report PDF della scansione con MigraDoc (PDFsharp-MigraDoc 6.2.4, licenza MIT).</summary>
    public static class PdfReport
    {
        private static readonly Color Violet = new Color(0x6D, 0x28, 0xD9), Lime = new Color(0xB0, 0xFF, 0x00), Slate = new Color(0x47, 0x55, 0x69),
            Ink = new Color(0x0F, 0x17, 0x2A), RowAlt = new Color(0xF8, 0xFA, 0xFC), NewRow = new Color(0xF4, 0xFF, 0xD6), Line = new Color(0xE2, 0xE8, 0xF0);

        public static byte[]? LoadLogo()
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png");
            if (s == null) return null;
            using var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
        }

        public static Document Build(ScanReport r, byte[]? logoPng)
        {
            r.Normalize();
            EmbeddedFontResolver.Install();
            var doc = new Document();
            doc.Info.Title = r.Title;
            doc.Info.Subject = "Inventario di rete " + r.Range;
            doc.Info.Author = Brand.ReportFooter;
            doc.Info.Keywords = Brand.Name;

            var st = doc.Styles[StyleNames.Normal]!;
            st.Font.Name = EmbeddedFontResolver.Sans; st.Font.Size = 8.5; st.Font.Color = Ink;
            var h1 = doc.Styles[StyleNames.Heading1]!; h1.Font.Size = 17; h1.Font.Bold = true; h1.Font.Color = Violet; h1.ParagraphFormat.SpaceAfter = 2;
            var h2 = doc.Styles[StyleNames.Heading2]!; h2.Font.Size = 11.5; h2.Font.Bold = true; h2.Font.Color = Violet; h2.ParagraphFormat.SpaceBefore = 10; h2.ParagraphFormat.SpaceAfter = 4; h2.ParagraphFormat.KeepWithNext = true;
            var cst = doc.Styles.AddStyle("Cella", StyleNames.Normal); cst.Font.Size = 7.8;
            var mono = doc.Styles.AddStyle("Mono", "Cella"); mono.Font.Name = EmbeddedFontResolver.Mono; mono.Font.Size = 7.4;

            var sec = doc.AddSection();
            var ps = sec.PageSetup;
            ps.PageFormat = PageFormat.A4; ps.Orientation = Orientation.Landscape;
            ps.TopMargin = Unit.FromCentimeter(1.4); ps.BottomMargin = Unit.FromCentimeter(1.6); ps.LeftMargin = Unit.FromCentimeter(1.3); ps.RightMargin = Unit.FromCentimeter(1.3);
            ps.FooterDistance = Unit.FromCentimeter(0.6);
            double width = 29.7 - 2.6; // cm utili
            ReportBranding.AddPdfHeader(sec, width);   // alpha16.7: personalizzazione report

            // Intestazione: logo + titolo + dati
            var head = sec.AddTable(); head.Borders.Visible = false;
            head.AddColumn(Unit.FromCentimeter(2.4)); head.AddColumn(Unit.FromCentimeter(width - 2.4));
            var hr = head.AddRow();
            if (logoPng != null) { var img = hr.Cells[0].AddImage("base64:" + Convert.ToBase64String(logoPng)); img.Width = Unit.FromCentimeter(2.0); img.LockAspectRatio = true; }
            var c1 = hr.Cells[1]; c1.VerticalAlignment = VerticalAlignment.Center;
            var t = c1.AddParagraph(r.Title); t.Style = StyleNames.Heading1;
            var sub = c1.AddParagraph(); sub.Format.Font.Color = Slate; sub.Format.Font.Size = 9;
            sub.AddFormattedText(Brand.NameTm, TextFormat.Bold); sub.AddText(" · " + Brand.Tagline + " · " + Brand.Credit);
            if (r.Stamp.Length > 0) { var stp = c1.AddParagraph(r.Stamp); stp.Format.Font.Name = EmbeddedFontResolver.Mono; stp.Format.Font.Size = 8.5; stp.Format.Font.Color = Violet; stp.Format.SpaceBefore = 2; }
            var bar = sec.AddParagraph(); bar.Format.Borders.Bottom.Color = Lime; bar.Format.Borders.Bottom.Width = 2.5; bar.Format.SpaceAfter = 6; bar.Format.Font.Size = 2;

            var meta = sec.AddTable(); meta.Borders.Visible = false;
            meta.AddColumn(Unit.FromCentimeter(3.6)); meta.AddColumn(Unit.FromCentimeter(10)); meta.AddColumn(Unit.FromCentimeter(3.6)); meta.AddColumn(Unit.FromCentimeter(width - 17.2));
            var pairs = new[]
            {
                ("Cliente", r.Client.Trim().Length > 0 ? r.Client.Trim() : "-"), ("Sede", r.Site.Trim().Length > 0 ? r.Site.Trim() : "-"),
                ("Data e ora", r.Started.ToString("dd/MM/yyyy HH:mm")), ("Durata", ScanEstimate.Format(r.Duration) + (r.Interrupted ? " (interrotta)" : "")),
                ("Subnet / intervallo", r.Range), ("Tipo di scansione", r.ProfileName),
            };
            for (int i = 0; i < pairs.Length; i += 2)
            {
                var row = meta.AddRow();
                Kv(row.Cells[0], row.Cells[1], pairs[i]); Kv(row.Cells[2], row.Cells[3], pairs[i + 1]);
            }
            if (r.ProfileDescription.Length > 0) { var pd = sec.AddParagraph("Parametri: " + r.ProfileDescription); pd.Format.Font.Color = Slate; pd.Format.Font.Size = 7.5; pd.Format.SpaceBefore = 2; }

            // Riepilogo
            sec.AddParagraph("Riepilogo").Style = StyleNames.Heading2;
            var sum = sec.AddTable(); sum.Borders.Visible = false;
            var nums = new[] { (r.Scanned.ToString(), "indirizzi analizzati"), (r.Hosts.Count.ToString(), "dispositivi trovati"), (r.NewCount.ToString(), "nuovi rispetto allo storico"), (r.OpenPortCount.ToString(), "porte aperte") };
            foreach (var _ in nums) sum.AddColumn(Unit.FromCentimeter(width / 4));
            var srow = sum.AddRow();
            for (int i = 0; i < nums.Length; i++)
            {
                var cell = srow.Cells[i]; cell.Shading.Color = RowAlt; cell.Borders.Left.Color = i == 2 && r.NewCount > 0 ? Lime : Violet; cell.Borders.Left.Width = 3;
                var n = cell.AddParagraph(nums[i].Item1); n.Format.Font.Size = 16; n.Format.Font.Bold = true; n.Format.Font.Color = Violet; n.Format.LeftIndent = Unit.FromPoint(6); n.Format.SpaceBefore = 3;
                var l = cell.AddParagraph(nums[i].Item2); l.Format.Font.Color = Slate; l.Format.LeftIndent = Unit.FromPoint(6); l.Format.SpaceAfter = 3;
            }
            var types = r.ByType();
            if (types.Count > 0) { var tp = sec.AddParagraph(); tp.Format.SpaceBefore = 5; tp.AddFormattedText("Per tipo: ", TextFormat.Bold); tp.AddText(string.Join(" · ", types.Select(x => x.type + " " + x.count))); }
            var top = r.TopServices();
            if (top.Count > 0) { var sp = sec.AddParagraph(); sp.AddFormattedText("Servizi più diffusi: ", TextFormat.Bold); sp.AddText(string.Join(" · ", top.Select(x => x.port + (x.name.Length > 0 ? "/" + x.name : "") + " ×" + x.count))); }

            // Tabella dispositivi
            sec.AddParagraph("Dispositivi").Style = StyleNames.Heading2;
            var cols = new (string h, double w)[] { ("IP", 2.4), ("Nome", 3.3), ("MAC", 2.9), ("Produttore", 3.5), ("Tipo probabile", 3.8), ("Sistema", 3.4), ("RTT", 1.1), ("Porte aperte", 0) };
            cols[cols.Length - 1].w = width - cols.Take(cols.Length - 1).Sum(c => c.w);
            var tab = NewTable(sec, cols);
            int k = 0;
            foreach (var h in r.Hosts.OrderBy(x => x.Ip))
            {
                var row = tab.AddRow();
                if (h.IsNew) row.Shading.Color = NewRow; else if (k % 2 == 1) row.Shading.Color = RowAlt;
                k++;
                Cell(row, 0, h.IpText, true); Cell(row, 1, h.DisplayName + (h.IsNew ? "  [NUOVO]" : "")); Cell(row, 2, h.Mac, true); Cell(row, 3, h.Vendor);
                Cell(row, 4, h.DeviceType); Cell(row, 5, h.OsGuess); Cell(row, 6, h.RttText); Cell(row, 7, h.PortsText);
            }
            if (r.Hosts.Count == 0) { var row = tab.AddRow(); row.Cells[0].MergeRight = cols.Length - 1; row.Cells[0].AddParagraph("Nessun dispositivo trovato."); }

            // Porte e servizi
            var withSvc = r.Hosts.Where(h => h.Open.Count > 0 || h.ExtraText().Length > 0).OrderBy(h => h.Ip).ToList();
            if (withSvc.Count > 0)
            {
                sec.AddParagraph("Porte e servizi").Style = StyleNames.Heading2;
                var scols = new (string h, double w)[] { ("IP", 2.6), ("Porta", 1.6), ("Servizio", 2.6), ("Dettaglio (banner, titolo web, certificato TLS, mDNS/UPnP/SNMP/NetBIOS)", 0) };
                scols[3].w = width - 6.8;
                var st2 = NewTable(sec, scols);
                foreach (var h in withSvc)
                {
                    bool first = true;
                    var x = h.ExtraText();
                    if (x.Length > 0) { var row = st2.AddRow(); row.Shading.Color = RowAlt; Cell(row, 0, h.IpText, true); Cell(row, 1, ""); Cell(row, 2, "informazioni"); Cell(row, 3, x); first = false; }
                    foreach (var s in h.Services())
                    {
                        var row = st2.AddRow();
                        Cell(row, 0, first ? h.IpText : "", true); first = false;
                        Cell(row, 1, s.port + "/tcp", true); Cell(row, 2, s.service); Cell(row, 3, s.detail);
                    }
                }
            }

            // Note
            sec.AddParagraph("Note").Style = StyleNames.Heading2;
            var notes = r.Notes.Trim();
            foreach (var line in (notes.Length > 0 ? notes : "-").Replace("\r", "").Split('\n')) sec.AddParagraph(line);
            var disc = sec.AddParagraph("Tipo e sistema sono dedotti da produttore (OUI IEEE), porte, TTL e risposte dei servizi: sono indicativi. La scansione è in sola lettura (nessun tentativo di accesso). Righe evidenziate = dispositivi non presenti nello storico.");
            disc.Format.Font.Size = 7; disc.Format.Font.Color = Slate; disc.Format.SpaceBefore = 8;

            // Piè di pagina con firma e numeri di pagina
            var f = sec.Footers.Primary.AddParagraph();
            f.Format.Borders.Top.Color = Lime; f.Format.Borders.Top.Width = 1.5; f.Format.Font.Size = 7.5; f.Format.Font.Color = Slate;
            f.Format.TabStops.AddTabStop(Unit.FromCentimeter(width), TabAlignment.Right);
            ReportBranding.AddPdfCredit(f, Violet, "   —   " + Brand.NameTm + " " + Brand.Version + "   —   " + r.Started.ToString("dd/MM/yyyy HH:mm"));
            if (r.Stamp.Length > 0) f.AddText("   —   " + r.Stamp);
            f.AddTab(); f.AddText("Pagina "); f.AddPageField(); f.AddText(" di "); f.AddNumPagesField();
            return doc;
        }

        public static byte[] Render(ScanReport r, byte[]? logoPng)
        {
            r.Normalize();
            var pdoc = Build(r, logoPng); ReportJustify.Pdf(pdoc); var renderer = new PdfDocumentRenderer { Document = pdoc };
            renderer.RenderDocument();
            using var ms = new MemoryStream();
            renderer.PdfDocument.Save(ms, false);
            return ms.ToArray();
        }

        public static void Save(ScanReport r, string path) => SafeIo.WriteAllBytes(path, Render(r, LoadLogo()));

        private static void Kv(MCell k, MCell v, (string key, string value) p)
        {
            var a = k.AddParagraph(p.key); a.Format.Font.Color = Slate;
            var b = v.AddParagraph(p.value); b.Format.Font.Bold = true;
        }

        private static Table NewTable(Section sec, (string h, double w)[] cols)
        {
            var tab = sec.AddTable();
            tab.Borders.Bottom.Color = Line; tab.Borders.Bottom.Width = 0.5;
            tab.LeftPadding = Unit.FromPoint(3); tab.RightPadding = Unit.FromPoint(3); tab.TopPadding = Unit.FromPoint(2); tab.BottomPadding = Unit.FromPoint(2);
            foreach (var c in cols) tab.AddColumn(Unit.FromCentimeter(c.w));
            var hr = tab.AddRow(); hr.HeadingFormat = true; hr.Shading.Color = Violet;
            for (int i = 0; i < cols.Length; i++) { var p = hr.Cells[i].AddParagraph(cols[i].h); p.Format.Font.Bold = true; p.Format.Font.Color = Colors.White; }
            return tab;
        }

        private static void Cell(Row row, int i, string text, bool mono = false)
        {
            var p = row.Cells[i].AddParagraph(text ?? "");
            p.Style = mono ? "Mono" : "Cella";
        }
    }
}
