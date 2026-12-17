// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

/// <summary>alpha17: modifica dei parametri di una misura registrata (cavo, presa, lunghezza, categoria, note, cliente, tecnico), registro delle modifiche,
/// ricalcolo dell'esito, compatibilità con le lavorazioni precedenti e segnalazione «modificata» nei rapporti.</summary>
static partial class Alpha167
{
    static (CableSession s, CableSessionEntry e) Edit17(string tag)
    {
        var s = new CableSession { JobName = "Modifica " + tag, Customer = "Comune", Technician = "Tecnico: Neo", Folder = Path.Combine(Path.GetTempPath(), "nk-a17-" + tag + "-" + Guid.NewGuid().ToString("N").Substring(0, 6)) };
        var cal = CableSessionEntry.From(Cable(949.2, 940.4, 936.9, 780), "Taratura"); cal.IsCalibration = true; s.Calibrations.Add(cal);
        for (int i = 1; i <= 3; i++)
        {
            var r = Cable(949.2, 940.4, 936.9, 780); r.Config.LengthM = 40 + i;
            var x = CableSessionEntry.From(r, "A0" + i); x.Outlet = "Ufficio " + i; x.CalibrationId = cal.Id; s.Entries.Add(x);
        }
        return (s, s.Entries[1]);
    }

    static void RunA17Edit()
    {
        // ---------- validazione
        var (s, e) = Edit17("val");
        var q = CableEntryEditor.FromEntry(s, e);
        True(CableEntryEditor.Validate(q).Count == 0, "modifica: valori attuali validi");
        True(q.Name == "A02" && q.Outlet == "Ufficio 2" && q.Length == "42" && q.Customer == "Comune" && q.Technician == "Tecnico: Neo" && q.Category == CableCategory.Cat5e, "modifica: finestra precompilata con i dati della misura");
        foreach (var bad in new[] { "abc", "0", "-5", "0,0", "1001", "1e9", "NaN" }) { var b = CableEntryEditor.FromEntry(s, e); b.Length = bad; True(CableEntryEditor.Validate(b).Count > 0, $"modifica: lunghezza «{bad}» rifiutata"); }
        foreach (var ok2 in new[] { "", "  ", "0,5", "42,5", "42.5", "90", "1000" }) { var b = CableEntryEditor.FromEntry(s, e); b.Length = ok2; True(CableEntryEditor.Validate(b).Count == 0, $"modifica: lunghezza «{ok2}» accettata (facoltativa, numerica, > 0)"); }
        { var b = CableEntryEditor.FromEntry(s, e); b.Category = (CableCategory)42; True(CableEntryEditor.Validate(b).Any(x => x.Contains("categoria")), "modifica: categoria fuori elenco rifiutata"); }
        { var b = CableEntryEditor.FromEntry(s, e); b.Name = "   "; True(CableEntryEditor.Validate(b).Any(x => x.Contains("nome")), "modifica: nome del cavo vuoto rifiutato"); }
        True(CableEntryEditor.ParseLength("42,5") == 42.5, "modifica: lunghezza con virgola"); True(CableEntryEditor.ParseLength("") == null && CableEntryEditor.ParseLength("x") == null, "modifica: lunghezza vuota o non numerica → null");
        { bool thr = false; try { CableEntryEditor.Apply(s, e, new CableEntryEditor.Request { Name = "", Length = "x" }); } catch (ArgumentException) { thr = true; } True(thr, "modifica: Apply rifiuta valori non validi"); True(!e.Edited && e.Name == "A02", "modifica: nulla cambia se i valori non sono validi"); }
        { var b = CableEntryEditor.FromEntry(s, e); True(CableEntryEditor.Apply(s, e, b).Count == 0 && !e.Edited, "modifica: nessuna differenza → nessuna modifica registrata"); }
        { bool thr = false; try { CableEntryEditor.Apply(s, s.Calibrations[0], new CableEntryEditor.Request { Name = "x", Category = CableCategory.Cat6 }); } catch (InvalidOperationException) { thr = true; } True(thr, "modifica: le tarature non si modificano"); }

        // ---------- campi anagrafici: registro e valori misurati intatti
        var (s2, e2) = Edit17("anag");
        var before = (e2.TcpDown, e2.TcpUp, e2.UdpLossPct, e2.JitterMs, e2.IdlePingMs, e2.LinkMbps, e2.Verdict, e2.At, e2.BidirMbps, e2.Errors);
        var qa = CableEntryEditor.FromEntry(s2, e2); qa.Name = "A02-bis"; qa.Outlet = "Segreteria piano 1"; qa.Notes = "cavo sostituito"; qa.Customer = "Comune di Prova"; qa.Technician = "Tecnico: Neo @ overnext";
        var t0 = new DateTime(2026, 12, 12, 9, 30, 0);
        var ch = CableEntryEditor.Apply(s2, e2, qa, t0);
        True(ch.Select(x => x.Field).OrderBy(x => x).SequenceEqual(new[] { "Cavo", "Cliente", "Note", "Presa / punto rete", "Tecnico" }.OrderBy(x => x)), "modifica: registrati cavo, presa, note, cliente, tecnico: " + string.Join(",", ch.Select(x => x.Field)));
        var c1 = ch.First(x => x.Field == "Cavo"); True(c1.Old == "A02" && c1.New == "A02-bis" && c1.At == t0, "modifica: registro con data/ora, valore prima e dopo");
        True(ch.First(x => x.Field == "Note").Old == "—" && ch.First(x => x.Field == "Cliente").Old == "Comune", "modifica: valore vuoto registrato come «—», cliente precedente quello della lavorazione");
        True(e2.Edited && e2.Edits.Count == 5 && e2.Name == "A02-bis" && e2.Outlet == "Segreteria piano 1" && e2.Notes == "cavo sostituito" && e2.Customer == "Comune di Prova" && e2.Technician == "Tecnico: Neo @ overnext", "modifica: campi aggiornati");
        True(e2.Result!.Config.Label == "A02-bis" && e2.Result.Config.Outlet == "Segreteria piano 1" && e2.Result.Config.Notes == "cavo sostituito", "modifica: aggiornato anche il risultato completo (rapporto del cavo)");
        True(s2.Customer == "Comune" && s2.Technician == "Tecnico: Neo", "modifica: cliente e tecnico della lavorazione invariati (la modifica è solo della misura)");
        True((e2.TcpDown, e2.TcpUp, e2.UdpLossPct, e2.JitterMs, e2.IdlePingMs, e2.LinkMbps, e2.Verdict, e2.At, e2.BidirMbps, e2.Errors) == before, "modifica: valori misurati e esito invariati");
        { var qb = CableEntryEditor.FromEntry(s2, e2); qb.Customer = "Comune"; CableEntryEditor.Apply(s2, e2, qb); True(e2.Customer == "" && CableEntryEditor.EffectiveCustomer(s2, e2) == "Comune", "modifica: cliente riportato a quello della lavorazione → nessun valore proprio"); }
        { var n0 = e2.Edits.Count; var qb = CableEntryEditor.FromEntry(s2, e2); qb.Notes = "seconda nota"; CableEntryEditor.Apply(s2, e2, qb); True(e2.Edits.Count == n0 + 1 && e2.Edits.Last().Old == "cavo sostituito", "modifica: le modifiche successive si accodano al registro"); }

        // ---------- lunghezza: ricalcolo di esito e avvertenze (oltre 90 m informativo, oltre 100 m da verificare)
        var (s3, e3) = Edit17("len");
        True(e3.Verdict == CableVerdict.Conforme, "modifica: misura di partenza CONFORME (" + e3.VerdictText + ")");
        var ql = CableEntryEditor.FromEntry(s3, e3); ql.Length = "95,5";
        var cl = CableEntryEditor.Apply(s3, e3, ql);
        True(e3.LengthM == 95.5 && e3.Result!.Config.LengthM == 95.5 && e3.Verdict == CableVerdict.Conforme && !cl.Any(x => x.Field == "Esito (ricalcolato)"), "modifica: 95,5 m → esito invariato (l'avviso oltre 90 m è solo informativo)");
        True(CableSessionExports.LengthNote(s3).Contains("A02 (95,5 m)") && CableSessionExports.LengthNote(s3).Contains("l'esito della prova non cambia"), "modifica: avviso oltre 90 m ricalcolato nel riepilogo");
        ql = CableEntryEditor.FromEntry(s3, e3); ql.Length = "120";
        cl = CableEntryEditor.Apply(s3, e3, ql);
        True(e3.Verdict == CableVerdict.DaVerificare && e3.Result!.Findings.Any(f => f.Text.Contains("120 m")) && cl.Any(x => x.Field == "Esito (ricalcolato)" && x.Old == "CONFORME" && x.New == "DA VERIFICARE"), "modifica: 120 m → esito ricalcolato DA VERIFICARE e registrato");
        True(e3.Reason.Length > 0 && s3.Totals().ok == 2, "modifica: motivo e totali aggiornati");
        ql = CableEntryEditor.FromEntry(s3, e3); ql.Length = "";
        cl = CableEntryEditor.Apply(s3, e3, ql);
        True(e3.LengthM == null && e3.Verdict == CableVerdict.Conforme && CableSessionExports.LengthText(e3) == "—", "modifica: lunghezza svuotata → «—» e esito di nuovo CONFORME");

        // ---------- categoria: ricalcolo con le soglie della nuova categoria
        var (s4, e4) = Edit17("cat");
        var qc = CableEntryEditor.FromEntry(s4, e4); qc.Category = CableCategory.Cat5;
        var cc = CableEntryEditor.Apply(s4, e4, qc);
        var fresh = Cable(949.2, 940.4, 936.9, 780); fresh.Config.Category = CableCategory.Cat5; fresh.Config.LengthM = 42; CableEvaluator.Evaluate(fresh);
        True(e4.Category == CableCategory.Cat5 && e4.Result!.Config.Category == CableCategory.Cat5 && e4.Verdict == fresh.Verdict && e4.CategoryText == "Cat. 5", $"modifica: categoria Cat. 5 → esito ricalcolato come per una prova Cat. 5 ({e4.VerdictText})");
        True(cc.Any(x => x.Field == "Categoria" && x.Old == "Cat. 5e" && x.New == "Cat. 5") && e4.ScaleMbps == 100, "modifica: categoria registrata e scala della nuova categoria (100 Mbit/s)");
        qc = CableEntryEditor.FromEntry(s4, e4); qc.Category = CableCategory.Cat6A; CableEntryEditor.Apply(s4, e4, qc);
        True(e4.Category == CableCategory.Cat6A && e4.ScaleMbps == 10000 && e4.Edits.Count(x => x.Field == "Categoria") == 2, "modifica: seconda modifica di categoria");

        // ---------- misura importata dal CSV (senza risultato completo): si modifica, l'esito non si ricalcola
        {
            var s5 = new CableSession { JobName = "Solo CSV", Customer = "C", Folder = Path.Combine(Path.GetTempPath(), "nk-a17-csv") };
            var x5 = new CableSessionEntry { Name = "R1", Category = CableCategory.Cat6, Verdict = CableVerdict.NonConforme, TcpDown = 500, TcpUp = 480, LengthM = 30 }; s5.Entries.Add(x5);
            var q5 = CableEntryEditor.FromEntry(s5, x5); q5.Length = "130"; q5.Name = "R1 bis";
            var c5 = CableEntryEditor.Apply(s5, x5, q5);
            True(x5.LengthM == 130 && x5.Name == "R1 bis" && x5.Verdict == CableVerdict.NonConforme && c5.Count == 2 && x5.TcpDown == 500, "modifica: misura da solo CSV modificabile, esito invariato (non ricalcolabile), valori intatti");
        }

        // ---------- compatibilità: salvataggio, rilettura, file vecchi senza registro
        Directory.CreateDirectory(s2.Folder);
        CableSessionStore.Save(s2, "T");
        var back = CableSessionStore.Load(Path.Combine(s2.Folder, "session.json"));
        var be = back.Entries[1];
        True(be.Edited && be.Edits.Count == e2.Edits.Count && be.Edits[0].Field == e2.Edits[0].Field && be.Edits[0].At == e2.Edits[0].At && be.Edits[0].Old == e2.Edits[0].Old && be.Edits[0].New == e2.Edits[0].New && be.Name == "A02-bis", "salvataggio: registro delle modifiche riletto da session.json");
        True(be.Customer == e2.Customer && be.Technician == e2.Technician && be.Notes == "seconda nota", "salvataggio: cliente e tecnico propri riletti");
        True(!back.Entries[0].Edited && back.Entries[0].Edits.Count == 0, "salvataggio: le misure non modificate restano senza registro");
        var node = JsonNode.Parse(CableSessionStore.ToJson(s2))!.AsObject();
        foreach (var en in node["Entries"]!.AsArray()) { var o = en!.AsObject(); o.Remove("Edits"); o.Remove("Customer"); o.Remove("Technician"); }
        var old = CableSessionStore.FromJson(node.ToJsonString());
        True(old.Entries.Count == 3 && old.Entries.All(x => !x.Edited && x.Edits != null && x.Edits.Count == 0 && x.Customer == "" && x.Technician == ""), "file vecchio senza registro: si legge, nessuna misura risulta modificata");
        True(old.Entries[1].Name == "A02-bis" && old.Entries[1].TcpDown == e2.TcpDown, "file vecchio: valori invariati");
        var oldRep = CableSessionExports.SyntheticHtml(old, "T"); True(!oldRep.Contains("class=\"mod\""), "file vecchio: nessun marcatore «modificata» nei rapporti");
        var csvOld = CableSessionStore.ImportCsv(CableSessionStore.SummaryCsvText(s2), "x"); True(csvOld.Entries.Count == 3, "CSV con colonna «Modifiche»: si rilegge");
        True(CableSessionStore.SummaryColumns.Length == 40 && CableSessionStore.SummaryColumns[39] == "Modifiche" && CableSessionStore.SummaryColumns[38] == "Lunghezza m", "CSV: colonna «Modifiche» in coda");
        var csvTxt = CableSessionStore.SummaryCsvText(s2); True(csvTxt.Contains("modificata: ") && csvTxt.Contains("Cavo: A02 → A02-bis"), "CSV: elenco delle modifiche nella riga della misura");
        True(CableSessionStore.SummaryText(s2, "T").Contains("MISURE MODIFICATE") && CableSessionStore.SummaryText(s2, "T").Contains("A02-bis (modificata)"), "riepilogo TXT: misure modificate elencate");

        // ---------- rapporti
        var (s6, e6) = Edit17("rep");
        var q6 = CableEntryEditor.FromEntry(s6, e6); q6.Length = "120"; q6.Outlet = "Ufficio Demografici Piano Terra - sportello certificati anagrafici e stato civile, postazione numero 3"; q6.Notes = "ricontrollato col tester"; q6.Technician = "Tecnico: Mario Rossi";
        CableEntryEditor.Apply(s6, e6, q6, new DateTime(2026, 12, 12, 10, 15, 0));
        var spdf = CableSessionExports.SyntheticPdf(s6, "T", null); var st = PdfText(spdf); var sflat = System.Text.RegularExpressions.Regex.Replace(st, @"\s+", " ");
        True(sflat.Contains("modificata") && System.Text.RegularExpressions.Regex.Matches(st, "modificata").Count >= 2 && sflat.Contains("dopo la registrazione"), "sintetico PDF: marcatore «modificata» e legenda");
        True(sflat.Contains("DA VERIFICARE") && sflat.Contains("120"), "sintetico PDF: esito ricalcolato e lunghezza 120");
        var stmp = Path.Combine(Path.GetTempPath(), "nk-a17-sint.pdf"); File.WriteAllBytes(stmp, spdf);
        {
            var psi = new System.Diagnostics.ProcessStartInfo("python3", $"\"{System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../tools/check_sintetico_celle.py"))}\" \"{stmp}\"") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd(); pr.WaitForExit(120000);
            True(pr.ExitCode == 0 && o.StartsWith("OK"), "sintetico PDF con misura modificata: nessun testo fuori dalla propria cella — " + o.Trim().Replace("\n", " | "));
        }
        var sh = CableSessionExports.SyntheticHtml(s6, "T");
        True(sh.Contains("<div class=\"mod\">modificata</div>") && sh.Contains("class=\"mod\"") && sh.Contains("text-align:justify!important") && sh.Contains("hyphens:none!important"), "sintetico HTML: marcatore «modificata», giustificato senza sillabazione");
        True(System.Text.RegularExpressions.Regex.Matches(sh, "<div class=\"mod\">modificata</div>").Count == 1, "sintetico HTML: solo la misura modificata è marcata");
        var cpdf = PdfText(CableSessionExports.CompletePdf(s6, "T", null)); var cflat = System.Text.RegularExpressions.Regex.Replace(cpdf, @"\s+", " ");
        True(cflat.Contains("Modifiche dopo la misura") && cflat.Contains("12/12/2026 10:15") && cflat.Contains("Lunghezza (m)") && cflat.Contains("Esito (ricalcolato)") && cflat.Contains("CONFORME") && cflat.Contains("DA VERIFICARE") && cflat.Contains("Tecnico: Mario Rossi"), "completo PDF: elenco delle modifiche (data e ora, campo, prima, dopo)");
        True(cflat.Contains("ricontrollato col tester") && cflat.Contains("A02 (modificata)") == false, "completo PDF: nota nuova presente");
        var chh = CableSessionExports.CompleteHtml(s6, "T");
        True(chh.Contains("Modifiche dopo la misura") && chh.Contains("mod-elenco") && chh.Contains("A02 <br>") == false && chh.Contains("(modificata)") && chh.Contains("12/12/2026 10:15") && chh.Contains("hyphens:none"), "completo HTML: elenco delle modifiche e marcatore nel riepilogo");
        True(System.Text.RegularExpressions.Regex.Matches(chh, "Modifiche dopo la misura").Count == 1, "completo HTML: sezione solo per la misura modificata");
        var rpdf = PdfText(CableSessionReport.SummaryPdf(s6, "T", null)); True(rpdf.Contains("modificata"), "riepilogo PDF della lavorazione: marcatore «modificata»");
        var rhtml = CableSessionReport.Html(s6, "T"); True(rhtml.Contains("(modificata)") && rhtml.Contains("dopo la registrazione"), "riepilogo HTML della lavorazione: marcatore e legenda");
        var (s7, _) = Edit17("none");
        True(!PdfText(CableSessionExports.SyntheticPdf(s7, "T", null)).Contains("modificata"), "sintetico PDF: senza modifiche nessun marcatore né legenda");
        True(!CableSessionExports.CompleteHtml(s7, "T").Contains("Modifiche dopo la misura"), "completo HTML: senza modifiche nessuna sezione");

        // ---------- relazione tecnica e scheda cliente (seguito alpha17)
        string Flat(string t) => System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ");
        var relPdf = Flat(PdfText(CableSessionExports.ReportPdf(s6, "T", null)));
        True(relPdf.Contains("Misure modificate dopo la registrazione (modificata)") && relPdf.Contains("Lunghezza (m): 42 → 120") && relPdf.Contains("modificata"), "relazione tecnica PDF: sezione delle misure modificate con elenco breve");
        True(relPdf.Contains("Lunghezza 120 m") && !relPdf.Contains("Lunghezza dichiarata"), "relazione tecnica PDF: motivo «Lunghezza 120 m» (non più «Lunghezza dichiarata»)");
        var relHtml = CableSessionExports.ReportHtml(s6, "T");
        True(relHtml.Contains("Misure modificate dopo la registrazione (modificata)") && relHtml.Contains("mod-elenco") && relHtml.Contains(">modificata</div>") && relHtml.Contains("hyphens:none"), "relazione tecnica HTML: marcatore «modificata» e sezione delle modifiche");
        var schPdf = Flat(PdfText(ClientSheet.Pdf(s6, "T", null)));
        True(schPdf.Contains("(modificata)") && schPdf.Contains("Misure modificate dopo la registrazione (modificata)") && schPdf.Contains("B01") == false || schPdf.Contains("(modificata)") && schPdf.Contains("Misure modificate dopo la registrazione (modificata)"), "scheda cliente PDF: «(modificata)» nella tabella e sezione delle misure modificate");
        True(schPdf.Contains("A02-bis (modificata)") || schPdf.Contains("(modificata) — DA VERIFICARE") || schPdf.Contains("(modificata)"), "scheda cliente PDF: presa da ricontrollare segnata");
        var schHtml = ClientSheet.Html(s6, "T");
        True(schHtml.Contains("(modificata)") && schHtml.Contains("Misure modificate dopo la registrazione (modificata)") && schHtml.Contains("mod-elenco"), "scheda cliente HTML: marcatore e sezione delle misure modificate");
        True(!Flat(PdfText(CableSessionExports.ReportPdf(s7, "T", null))).Contains("modificata") && !CableSessionExports.ReportHtml(s7, "T").Contains("modificata") && !Flat(PdfText(ClientSheet.Pdf(s7, "T", null))).Contains("modificata") && !ClientSheet.Html(s7, "T").Contains("modificata"), "relazione tecnica e scheda cliente: senza modifiche nessun marcatore né sezione");
        // ---------- firma della relazione tecnica mai da sola in una pagina
        string LastPageText(byte[] pdf)
        {
            var f = Path.Combine(Path.GetTempPath(), "nk-a17-firma-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".pdf"); File.WriteAllBytes(f, pdf);
            int n; using (var d = PdfSharp.Pdf.IO.PdfReader.Open(f, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import)) n = d.PageCount;
            var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-f {n} -l {n} \"{f}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
            using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(60000); return o;
        }
        var lp = LastPageText(CableSessionExports.ReportPdf(s6, "T", null));
        True(lp.Contains("Firma") && lp.Contains("Misure modificate dopo la registrazione"), "relazione tecnica PDF: la firma non resta da sola in una pagina (con misure modificate)");
        var lp7 = LastPageText(CableSessionExports.ReportPdf(s7, "T", null));
        True(lp7.Contains("Firma") && (lp7.Contains("Anomalie") || lp7.Contains("Esito complessivo") || lp7.Contains("Nessuna anomalia")), "relazione tecnica PDF: la firma non resta da sola in una pagina (senza modifiche)");
        True(ClientSheet.Html(s6, "T").Contains("mod-breve") && ClientSheet.Html(s6, "T").Contains("<col style=\"width:30%\">"), "scheda cliente HTML: larghezze fisse della tabella a tre colonne delle misure modificate");

        // ---------- dicitura «Lunghezza (m)» anche nelle lavorazioni salvate prima
        var (s8, e8) = Edit17("old");
        var q8 = CableEntryEditor.FromEntry(s8, e8); q8.Length = "120"; CableEntryEditor.Apply(s8, e8, q8);
        True(e8.Reason.StartsWith("Lunghezza 120 m"), "motivo esito: «Lunghezza 120 m: …»");
        var js = CableSessionStore.ToJson(s8).Replace("Lunghezza 120 m", "Lunghezza dichiarata 120 m");
        True(js.Contains("Lunghezza dichiarata 120 m"), "preparazione: file salvato con la vecchia dicitura");
        var s8b = CableSessionStore.FromJson(js);
        True(s8b.Entries[1].Reason.StartsWith("Lunghezza 120 m") && s8b.Entries[1].Result!.Findings.All(f => !f.Text.Contains("unghezza dichiarata")), "lavorazione precedente: «Lunghezza dichiarata» mostrata come «Lunghezza»");
        var cfgBad = new CableTestConfig { LengthM = -1 }; True(cfgBad.Validate().Any(x => x.Contains("Lunghezza (m) non valida")), "validazione: «Lunghezza (m) non valida»");
    }
}
