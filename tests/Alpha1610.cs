// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

/// <summary>alpha16.10: tabella del riepilogo sintetico (colonne, presa sempre intera), lunghezza del cavo, nomi server di test e iSINAPSi | networKING, cartella dati portable, glossario.</summary>
static partial class Alpha167
{
    static CableSession Session1610(bool lengths)
    {
        var s = new CableSession { JobName = "Prova 16.10", Customer = "Cliente", Folder = Path.Combine(Path.GetTempPath(), "nk-a1610") };
        var cal = CableSessionEntry.From(Cable(949.2, 940.4, 936.9, 780), "Taratura"); cal.IsCalibration = true; s.Calibrations.Add(cal);
        string[] outs = { "Ufficio Tributi Picco", "Ufficio Ragioneria Piano Terra", "Ufficio Demografici Piano Terra - sportello certificati anagrafici e stato civile, postazione numero 3 vicino alla finestra" };
        for (int i = 0; i < 3; i++)
        {
            var e = CableSessionEntry.From(Cable(949.2, 940.4, 936.9, 780), "A1" + i);
            e.Outlet = outs[i]; e.CalibrationId = cal.Id;
            if (lengths) e.LengthM = new double?[] { 42.5, 95.5, null }[i];
            s.Entries.Add(e);
        }
        return s;
    }

    static void RunA1610()
    {
        // versione e nomi
        True(Brand.Version == "0.1.0-alpha16.11-test", "versione 0.1.0-alpha16.11-test");
        True(Brand.Name == "iSINAPSi | networKING" && Brand.NameTm == "iSINAPSi | networKING", "nome visualizzato «iSINAPSi | networKING»");
        True(Brand.Slug == "iSINAPSi-networKING", "slug di cartelle e file invariato");
        True(Brand.Purpose.StartsWith("networKING è un software per valutare le prestazioni") && Brand.Purpose.EndsWith("cablati e wireless."), "scopo del prodotto");

        // colonne PDF: «Presa / punto rete» più larga di tutte, «Cavo» ed «Esito» strette
        foreach (var (b, bw) in new[] { (1, 27.3), (2, 13.5), (3, 8.9) })
        {
            var w = CableSessionExports.SyntheticWidths(bw, b);
            True(w.Length == 12, $"sintetico {b} blocchi: 12 colonne (con «m»)");
            True(Enumerable.Range(0, w.Length).Where(i => i != CableSessionExports.SynFlex).All(i => w[CableSessionExports.SynFlex] > w[i]), $"sintetico {b} blocchi: «Presa / punto rete» è la colonna più larga ({string.Join(" ", w.Select(x => x.ToString("0.00")))})");
            True(Math.Abs(w.Sum() - bw) < 0.01, $"sintetico {b} blocchi: le colonne riempiono la larghezza del blocco senza superarla");
            if (b == 1) True(w[1] < w[2] && w[5] < w[2] && w[1] < 5.5, $"sintetico: «Cavo» stretta ({w[1]:0.00} cm, prima 5,50) ed «Esito» stretta ({w[5]:0.00} cm, prima 3,60)");
        }
        var hc = CableSessionExports.SynHtmlCols;
        True(hc.Length == 12 && Math.Abs(hc.Sum() - 100) < 0.01 && hc[2] > hc.Where((x, i) => i != 2).Max(), "sintetico HTML: 12 larghezze, somma 100%, presa la più larga");

        var s = Session1610(true);
        var pdf = CableSessionExports.SyntheticPdf(s, "T", null);
        var txt = PdfText(pdf); File.WriteAllText(Path.Combine(Path.GetTempPath(), "nk-sint-test.txt"), txt);
        var flat = Regex.Replace(txt, @"\s+", " ");
        True(flat.Contains("Ufficio Tributi Picco") && flat.Contains("Ufficio Ragioneria Piano Terra") && flat.Contains("sportello certificati anagrafici") && flat.Contains("civile, postazione") && flat.Contains("civile, postazione numero 3") && flat.Contains("vicino alla finestra"), "sintetico PDF: presa lunga riportata per intero");
        True(!txt.Contains("…"), "sintetico PDF: nessun troncamento con «…»");
        True(txt.Contains("42,5") && txt.Contains("95,5"), "sintetico PDF: lunghezze in metri");
        True(txt.Contains("Nota sulla lunghezza") && txt.Contains("90 m") && txt.Contains("l'esito della prova non cambia"), "sintetico PDF: nota informativa oltre 90 m");
        var tmp = Path.Combine(Path.GetTempPath(), "nk-a1610-sint.pdf"); File.WriteAllBytes(tmp, pdf);
        True(PdfPages(tmp) == 1, "sintetico PDF: una pagina anche con prese lunghe");
        True(System.Text.RegularExpressions.Regex.IsMatch(txt, @"\b\d{2}/\d{2}/\d{2} \d{2}:\d{2}\b") && txt.Contains("(AA/MM/GG)"), "sintetico PDF: data breve AA/MM/GG + ora e intestazione «Data/ora (AA/MM/GG)»");
        True(!txt.Contains("12/12/2026 00") , "sintetico PDF: niente data lunga nelle righe");
        {
            var psi = new System.Diagnostics.ProcessStartInfo("python3", $"\"{System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../tools/check_sintetico_celle.py"))}\" \"{tmp}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd(); pr.WaitForExit(120000);
            True(pr.ExitCode == 0 && o.StartsWith("OK"), "sintetico PDF: nessun testo fuori dalla propria cella — " + o.Trim().Replace("\n", " | "));
        }
        var html = CableSessionExports.SyntheticHtml(s, "T");
        True(Regex.Matches(html, "<col ").Count == 12, "sintetico HTML: 12 colonne nel colgroup");
        True(html.Contains("<td class=\"p\">Ufficio Demografici Piano Terra - sportello certificati anagrafici e stato civile, postazione numero 3 vicino alla finestra</td>"), "sintetico HTML: presa lunga intera");
        True(html.Contains("</table></div><p class=\"nota-mb\""), "sintetico HTML: nota MB/s fuori dai blocchi affiancati (non ruba spazio alla tabella)");
        True(html.Contains(">42,5<") && html.Contains(">—<"), "sintetico HTML: lunghezza e «—» se mancante");

        // lunghezza: compatibilità con le lavorazioni precedenti
        var old = Session1610(false);
        var json = CableSessionStore.ToJson(old);
        var back = CableSessionStore.FromJson(json);
        True(back.Entries.All(e => CableSessionExports.LengthOf(e) == null) && CableSessionExports.LengthText(back.Entries[0]) == "—", "lavorazione senza lunghezza: «—»");
        var withRes = Session1610(false); withRes.Entries[0].Result!.Config.LengthM = 33.3;
        True(CableSessionExports.LengthText(withRes.Entries[0]) == "33,3", "lunghezza letta dalla prova salvata (lavorazioni precedenti con «Lunghezza dichiarata»)");
        var rt = CableSessionStore.FromJson(CableSessionStore.ToJson(s));
        True(rt.Entries[0].LengthM == 42.5 && rt.Entries[1].LengthM == 95.5 && rt.Entries[2].LengthM == null, "lunghezza salvata e riletta da session.json");
        var csv = CableSessionStore.SummaryCsvText(s);
        True(csv.Contains("Lunghezza m") && csv.Contains("42,5") || csv.Contains("Lunghezza m") && csv.Contains("42.5"), "CSV riepilogo: colonna «Lunghezza m»");
        var imp = CableSessionStore.ImportCsv(csv, "x");
        True(imp.Entries.Count == 3 && imp.Entries[0].LengthM == 42.5 && imp.Entries[2].LengthM == null, "CSV riepilogo: lunghezza reimportata");
        var oldCsv = string.Join("\r\n", csv.Split("\r\n").Select(l => { var i = l.LastIndexOf(';'); if (i > 0) i = l.LastIndexOf(';', i - 1); return l.StartsWith("#") || i < 0 ? l : l.Substring(0, i); }));
        var impOld = CableSessionStore.ImportCsv(oldCsv, "x");
        True(impOld.Entries.Count == 3 && impOld.Entries.All(e => e.LengthM == null), "CSV riepilogo precedente senza «Lunghezza m»: si legge, lunghezza vuota");
        True(CableReport.Html(withRes.Entries[0].Result!, "T").Contains("Lunghezza (m)") && CableReport.Html(withRes.Entries[0].Result!, "T").Contains("33,3 m"), "rapporto della prova: «Lunghezza (m)»");
        True(CableSessionReport.Html(s, "T").Contains(">m<") || CableSessionReport.Html(s, "T").Contains("m</th>"), "rapporto dettagliato: colonna «m»");
        True(CableSessionExports.LengthNote(Session1610(false)) == "", "senza lunghezze: nessuna nota");
        var v95 = Cable(949.2, 940.4, 936.9, 780); v95.Config.LengthM = 95; CableEvaluator.Evaluate(v95);
        var v10 = Cable(949.2, 940.4, 936.9, 780); v10.Config.LengthM = 10; CableEvaluator.Evaluate(v10);
        True(v95.Verdict == v10.Verdict, "lunghezza 95 m: l'esito non cambia");

        // server di test: nessun «server di test» visibile nei rapporti
        var all = CableSessionExports.SyntheticHtml(s, "T") + CableSessionReport.Html(s, "T") + CableReport.Html(s.Entries[0].Result!, "T") + ClientSheet.Html(s, "T") + CableSessionExports.ReportHtml(s, "T");
        if (all.Contains("Terminat") || Regex.IsMatch(all, "[^.\\w/-]terminatore\\b")) { foreach (Match mm in Regex.Matches(all, ".{0,40}[Tt]erminatore.{0,20}")) Console.WriteLine("   trovato: " + mm.Value); }
        True(!all.Contains("Terminat") && !Regex.IsMatch(all, "[^.\\w/-]terminatore\\b"), "rapporti: «server di test» → «server di test»");

        // glossario
        var md = Glossary.Markdown();
        foreach (var t in new[] { "Rete LAN", "Cablaggio strutturato", "Cat 5e", "Presa / punto rete", "Patch panel", "Switch", "Router", "Wi-Fi", "MB/s", "Download", "Upload", "Latenza", "Jitter", "Perdita", "TCP", "UDP", "iperf3", "Speed test", "Taratura", "Server di test", "Conforme", "IP pubblico", "ISP", "DNS", "Gateway", "VLAN", "PoE", "Lunghezza" })
            True(Glossary.Entries.Any(e => e.term.Contains(t)) && md.Contains(t), "glossario: " + t);
        var gd = Environment.GetEnvironmentVariable("SAMPLES_DIR");
        if (!string.IsNullOrEmpty(gd)) File.WriteAllText(Path.Combine(gd, "..", "..", "glossario-generato.md"), md);

    }

    static int PdfPages(string path) { using var d = PdfSharp.Pdf.IO.PdfReader.Open(path, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import); return d.PageCount; }
}
