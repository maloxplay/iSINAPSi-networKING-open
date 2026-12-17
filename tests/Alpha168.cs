// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;

using ISinapsiNetworking.Report;

static partial class Alpha167
{
    sealed class FakePerf : IPowerPerfController
    {
        public string Kind = "overlay";
        public Guid Cur = Guid.Empty;      // modalità attuale
        public bool Saver;
        public bool FailSet, FailRestore;
        public List<string> Calls = new List<string>();
        public Func<bool>? FileExistsAtSet;
        string Name(Guid g) => Kind == "overlay" ? WindowsPowerPerfController.OverlayName(g) : g == WindowsPowerPerfController.SchemeHigh ? "Prestazioni elevate" : "Bilanciato";
        public PowerModeState Read() => new PowerModeState { Kind = Kind, Id = Cur.ToString(), Name = Name(Cur), BatterySaver = Saver };
        public (bool ok, PowerModeState prev, string msg) SetBest()
        {
            var prev = Read(); Calls.Add("set-best");
            if (FileExistsAtSet != null) FileSeenBeforeSet = FileExistsAtSet();
            if (FailSet) return (false, prev, "errore simulato");
            Cur = Kind == "overlay" ? WindowsPowerPerfController.OverlayBest : WindowsPowerPerfController.SchemeHigh;
            return (true, prev, "");
        }
        public bool FileSeenBeforeSet;
        public (bool ok, string msg) Restore(PowerModeState prev)
        {
            Calls.Add("restore " + prev.Name);
            if (FailRestore) return (false, "errore simulato");
            Cur = Guid.Parse(prev.Id); return (true, "");
        }
    }

    static void RunPerf()
    {
        var dir = TmpDir();
        try
        {
            // overlay Windows 11: attiva, registra, ripristina lo stato precedente
            var log = new List<string>();
            var f = new FakePerf(); f.Cur = WindowsPowerPerfController.OverlayEfficiency;
            var b = new PowerPerfBooster(dir, f) { Log = log.Add };
            f.FileExistsAtSet = () => File.Exists(PowerPerfBooster.PathIn(dir));
            b.Before(true);
            True(f.Cur == WindowsPowerPerfController.OverlayBest && f.FileSeenBeforeSet, "prestazioni: overlay portato a «Prestazioni migliori»; file di recupero scritto PRIMA del cambio");
            True(log.Any(l => l == "Prestazioni: modalità Prestazioni migliori attivata (precedente: Efficienza energetica migliore)"), "registro: «Prestazioni: modalità Prestazioni migliori attivata (precedente: X)» (" + string.Join(" | ", log) + ")");
            True(b.Used != null && b.Used.Name == "Prestazioni migliori", "modalità usata durante la misura: Prestazioni migliori");
            b.After();
            True(f.Cur == WindowsPowerPerfController.OverlayEfficiency && !File.Exists(PowerPerfBooster.PathIn(dir)) && log.Any(l => l == "Prestazioni: ripristinata (precedente: Efficienza energetica migliore)"), "fine prova: stato precedente esatto ripristinato, file di recupero rimosso, registrato");
            b.After(); True(f.Calls.Count(c => c.StartsWith("restore")) == 1, "ripristino ripetuto: nessuna azione in più");

            // già in prestazioni migliori: nessuna modifica, nessun file
            var f2 = new FakePerf(); f2.Cur = WindowsPowerPerfController.OverlayBest; var l2 = new List<string>(); var b2 = new PowerPerfBooster(dir, f2) { Log = l2.Add };
            b2.Before(true); b2.After();
            True(f2.Calls.Count == 0 && !File.Exists(PowerPerfBooster.PathIn(dir)) && l2.Any(l => l.Contains("già in Prestazioni migliori")), "già in «Prestazioni migliori»: nessuna modifica");

            // opzione spenta: nessuna modifica ma la modalità viene letta e registrata
            var f3 = new FakePerf(); f3.Cur = Guid.Empty; var b3 = new PowerPerfBooster(dir, f3) { Log = _ => { } };
            b3.Before(false); b3.After();
            True(f3.Calls.Count == 0 && b3.Used!.Name == "Bilanciato" && !File.Exists(PowerPerfBooster.PathIn(dir)), "opzione spenta: nessuna modifica, modalità letta (Bilanciato)");

            // Windows 10 (nessun overlay): profilo «Prestazioni elevate», ripristino del profilo precedente
            var f4 = new FakePerf { Kind = "scheme" }; f4.Cur = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"); var l4 = new List<string>(); var b4 = new PowerPerfBooster(dir, f4) { Log = l4.Add };
            b4.Before(true);
            True(f4.Cur == WindowsPowerPerfController.SchemeHigh && l4.Any(l => l == "Prestazioni: profilo Prestazioni elevate attivata (precedente: Bilanciato)"), "Windows 10: profilo «Prestazioni elevate» attivato (" + string.Join(" | ", l4) + ")");
            b4.After(); True(f4.Cur == new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"), "Windows 10: profilo precedente ripristinato");

            // attivazione fallita: nessun file residuo, nessuna modifica
            var f5 = new FakePerf { FailSet = true }; var l5 = new List<string>(); var b5 = new PowerPerfBooster(dir, f5) { Log = l5.Add };
            b5.Before(true); b5.After();
            True(!File.Exists(PowerPerfBooster.PathIn(dir)) && l5.Any(l => l.Contains("NON attivata")) && f5.Calls.Count(c => c.StartsWith("restore")) == 0, "attivazione fallita: segnalata, nessun file di recupero residuo");

            // annullamento / errore a metà (try/finally come in CableModule.Run)
            var f6 = new FakePerf(); f6.Cur = WindowsPowerPerfController.OverlayEfficiency; var b6 = new PowerPerfBooster(dir, f6) { Log = _ => { } };
            try { try { b6.Before(true); throw new OperationCanceledException(); } finally { b6.After(); } } catch (OperationCanceledException) { }
            True(f6.Cur == WindowsPowerPerfController.OverlayEfficiency && !File.Exists(PowerPerfBooster.PathIn(dir)), "annullamento a metà prova: stato precedente ripristinato");

            // crash: file lasciato, al riavvio ripristina e registra
            var f7 = new FakePerf(); f7.Cur = WindowsPowerPerfController.OverlayEfficiency; var b7 = new PowerPerfBooster(dir, f7) { Log = _ => { } };
            b7.Before(true);
            True(File.Exists(PowerPerfBooster.PathIn(dir)) && f7.Cur == WindowsPowerPerfController.OverlayBest, "crash simulato: file di recupero presente, sistema ancora in «Prestazioni migliori»");
            var l7 = new List<string>();
            True(PowerPerfBooster.Recover(dir, f7, l7.Add) && f7.Cur == WindowsPowerPerfController.OverlayEfficiency && !File.Exists(PowerPerfBooster.PathIn(dir)) && l7.Any(l => l.Contains("ripristinate dopo chiusura imprevista")), "riavvio dopo crash: stato precedente ripristinato e registrato (" + string.Join(" | ", l7) + ")");
            True(!PowerPerfBooster.Recover(dir, f7, _ => { }), "nessun file di recupero: nessuna azione");
            // ripristino fallito al riavvio: file conservato
            var b8 = new PowerPerfBooster(dir, f7) { Log = _ => { } }; f7.Cur = WindowsPowerPerfController.OverlayEfficiency; b8.Before(true); f7.FailRestore = true;
            True(!PowerPerfBooster.Recover(dir, f7, _ => { }) && File.Exists(PowerPerfBooster.PathIn(dir)), "ripristino fallito al riavvio: file conservato per il tentativo successivo");
            f7.FailRestore = false; PowerPerfBooster.Recover(dir, f7, _ => { });
            // file di recupero non valido
            File.WriteAllText(PowerPerfBooster.PathIn(dir), "{non json"); var f9 = new FakePerf();
            True(!PowerPerfBooster.Recover(dir, f9, _ => { }) && f9.Calls.Count == 0 && !File.Exists(PowerPerfBooster.PathIn(dir)), "file di recupero non valido: ignorato e rimosso");

            // risparmio batteria: solo letto e segnalato, mai modificato
            var fs = new FakePerf { Saver = true }; var ls = new List<string>(); var bs = new PowerPerfBooster(dir, fs) { Log = ls.Add };
            bs.Before(true);
            True(bs.BatterySaver && fs.Calls.SequenceEqual(new[] { "set-best" }), "risparmio batteria: letto, il programma non lo modifica");
            bs.After();
            True(PowerConditions.Text("battery", 78, "Bilanciato", "sospeso durante la prova: Wi-Fi", "Prestazioni migliori", true) == "a batteria 78% · Wi-Fi sospeso · profilo Bilanciato · prestazioni Prestazioni migliori · ⚠ risparmio batteria attivo", "condizioni: modalità prestazioni e risparmio batteria");
            True(PowerConditions.Text("battery", 78, "", "", "", false) == "a batteria 78%", "condizioni: senza modalità nota nessuna aggiunta");

            // rapporto della prova: modalità usata e risparmio batteria
            var r = Cable(949.2, 940.4, 936.9, 832); var v = r.Verdict;
            r.Config.PowerSource = "battery"; r.Config.BatteryPct = 70; r.Config.PerfMode = "Prestazioni migliori"; r.Config.BatterySaver = true; CableEvaluator.Evaluate(r);
            var h = CableReport.Html(r, "T");
            True(h.Contains("prestazioni Prestazioni migliori") && h.Contains("risparmio batteria attivo") && CableReport.Csv(r, "T").Contains("prestazioni Prestazioni migliori") && r.Verdict == v, "rapporto prova: modalità usata e risparmio batteria, esito invariato");
            var e = CableSessionEntry.From(r, "Presa 1");
            True(e.PerfMode == "Prestazioni migliori" && e.BatterySaver && e.Conditions.Contains("prestazioni Prestazioni migliori"), "riga di lavorazione: condizioni con modalità prestazioni");

            // riepilogo della lavorazione: sezione condizioni in TXT, HTML e PDF
            var ses = new CableSession { JobName = "P", Folder = Path.Combine(Path.GetTempPath(), "nk-a168-s") };
            ses.Entries.Add(e);
            var html = CableSessionReport.Html(ses, "T"); var txt = CableSessionStore.SummaryText(ses, "T");
            True(html.Contains("<h2>Condizioni di misura</h2>") && html.Contains("prestazioni Prestazioni migliori") && txt.Contains("Condizioni di misura"), "riepilogo lavorazione HTML: sezione «Condizioni di misura»");
            byte[] pdf = CableSessionReport.SummaryPdf(ses, "T", null);
            var ptxt = PdfText(pdf);
            True(ptxt.Contains("Condizioni di misura") && ptxt.Contains("Prestazioni migliori"), "riepilogo lavorazione PDF: sezione «Condizioni di misura» (" + ptxt.Length + " caratteri)");
            var empty = new CableSession { JobName = "V" };
            True(!CableSessionReport.Html(empty, "T").Contains("<h2>Condizioni di misura</h2>"), "lavorazione senza condizioni note: nessuna sezione");

            // impostazione ricordata, default acceso
            var data = new AppData(); True(data.Cable!.MaxPerformance, "«Massime prestazioni»: acceso di default");
            data.Cable.MaxPerformance = false; var fj = Path.Combine(dir, "d.json"); JsonStore.Save(fj, data);
            True(!JsonStore.Load<AppData>(fj).Cable!.MaxPerformance, "casella spenta salvata nelle impostazioni portable");
            File.WriteAllText(fj, "{\"Version\":1,\"Cable\":{\"Category\":2}}"); True(JsonStore.Load<AppData>(fj).Cable!.MaxPerformance, "impostazioni di versioni precedenti (senza il campo): acceso");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static string PdfText(byte[] pdf)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "nk-a168-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            File.WriteAllBytes(tmp, pdf);
            var psi = new System.Diagnostics.ProcessStartInfo("pdftotext", $"-layout \"{tmp}\" -") { RedirectStandardOutput = true, UseShellExecute = false };
            using var p = System.Diagnostics.Process.Start(psi)!; var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(20000); return o;
        }
        catch { return ""; }
        finally { try { File.Delete(tmp); } catch { } }
    }
}


static partial class Alpha167
{
    static void RunWifiFilters()
    {
        var pseudo = new[] { "Wi-Fi-WFP Native MAC Layer LightWeight Filter-0000", "Wi-Fi-Native WiFi Filter Driver-0000", "Wi-Fi-QoS Packet Scheduler-0000", "Wi-Fi-WFP 802.3 MAC Layer LightWeight Filter-0000" };
        True(pseudo.All(n => WifiPseudo.IsPseudo(n)), "pseudo-schede (filtri LWF, Filter Driver, QoS Packet Scheduler, «-0000») riconosciute");
        True(!WifiPseudo.IsPseudo("Wi-Fi") && !WifiPseudo.IsPseudo("Wi-Fi 2") && !WifiPseudo.IsPseudo("WLAN"), "le schede Wi-Fi reali non sono pseudo-schede");
        var dir = TmpDir();
        try
        {
            var f = new FakeWifi { Folder = dir }; f.Up["Wi-Fi"] = true; foreach (var n in pseudo) f.Up[n] = true;
            var log = new List<string>(); var s = new WifiSuspender(dir, f) { Log = log.Add, SettleMs = 0 };
            var done = s.SuspendAsync("Ethernet").Result;
            True(done.Select(a => a.Name).SequenceEqual(new[] { "Wi-Fi" }) && f.Calls.SequenceEqual(new[] { "off Wi-Fi" }), "sospensione: solo la scheda Wi-Fi reale, nessuna azione sui filtri (" + string.Join(",", f.Calls) + ")");
            True(log.Count(l => l.Contains("non sospeso")) == 0 && !log.Any(l => pseudo.Any(p => l.Contains(p))), "nessuna riga di registro per le pseudo-schede (" + string.Join(" | ", log) + ")");
            s.RestoreAsync().Wait();
            True(f.Calls.SequenceEqual(new[] { "off Wi-Fi", "on Wi-Fi" }), "ripristino: solo la scheda reale");
            // file di recupero di una versione precedente con pseudo-schede: rimosse in silenzio
            File.WriteAllText(WifiSuspender.PathIn(dir), "[{\"Name\":\"Wi-Fi-QoS Packet Scheduler-0000\",\"Guid\":\"\",\"Description\":\"\",\"At\":\"2026-12-09T10:00:00\"}]");
            var l2 = new List<string>(); var f2 = new FakeWifi();
            True(WifiSuspender.RecoverAsync(dir, f2, l2.Add).Result == 0 && f2.Calls.Count == 0 && l2.Count == 0 && !File.Exists(WifiSuspender.PathIn(dir)), "riavvio: pseudo-scheda nel file di recupero ignorata senza registro");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // prestazioni: «Prestazioni eccellenti» (Ultimate Performance) è già il massimo
        var d2 = TmpDir();
        try
        {
            var fu = new FakePerfUlt(); var lu = new List<string>(); var b = new PowerPerfBooster(d2, fu) { Log = lu.Add };
            b.Before(true); b.After();
            True(fu.Calls.Count == 0 && !File.Exists(PowerPerfBooster.PathIn(d2)) && lu.Any(l => l.Contains("già in Prestazioni eccellenti")), "profilo «Prestazioni eccellenti» (Ultimate): nessuna modifica (" + string.Join(" | ", lu) + ")");
            True(b.Used != null && b.Used.Name == "Prestazioni eccellenti", "modalità registrata: Prestazioni eccellenti");
            True(PowerPerfBooster.IsBest(new PowerModeState { Kind = "scheme", Id = WindowsPowerPerfController.SchemeUltimate.ToString(), Name = "x" }) && !PowerPerfBooster.IsBest(new PowerModeState { Kind = "overlay", Id = Guid.Empty.ToString(), Name = "Bilanciato", SchemeId = "381b4222-f694-41f0-9685-ff5bb260df2e", SchemeName = "Bilanciato" }), "riconoscimento del profilo Ultimate per GUID; Bilanciato non è il massimo");
        }
        finally { try { Directory.Delete(d2, true); } catch { } }
    }

    sealed class FakePerfUlt : IPowerPerfController
    {
        public List<string> Calls = new List<string>();
        public PowerModeState Read() => new PowerModeState { Kind = "overlay", Id = Guid.Empty.ToString(), Name = "Bilanciato", SchemeId = WindowsPowerPerfController.SchemeUltimate.ToString(), SchemeName = "Prestazioni eccellenti" };
        public (bool ok, PowerModeState prev, string msg) SetBest() { Calls.Add("set-best"); return (true, Read(), ""); }
        public (bool ok, string msg) Restore(PowerModeState prev) { Calls.Add("restore"); return (true, ""); }
    }
}

static partial class Alpha167
{}

static partial class Alpha167
{
    static void RunClientSheet()
    {
        var s = new CableSession { JobName = "Cliente Rossi", Folder = Path.Combine(Path.GetTempPath(), "nk-a168-cli") };
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        var cal = Cal("ac", now, 941, 949, 100); s.Calibrations.Add(cal);
        CableSessionEntry Mk(string name, CableVerdict v, double dn, double up)
        {
            var e = new CableSessionEntry { Name = name, Verdict = v, TcpDown = dn, TcpUp = up, BaseDown = 949, BaseUp = 941, LinkMbps = 1000, BidirDownMbps = 820, BidirUpMbps = 930, UdpLossPct = 0.02, JitterMs = 0.03, IdlePingMs = 0.4, LoadPingMs = 1.2, Errors = 0, PowerSource = "battery", BatteryPct = 63, PowerPlan = "Prestazioni eccellenti", WifiState = "sospeso durante la prova: Wi-Fi" };
            return e;
        }
        s.Entries.Add(Mk("P01", CableVerdict.Conforme, 945, 938));
        s.Entries.Add(Mk("P02", CableVerdict.DaVerificare, 800, 790));
        s.Entries.Add(Mk("P03", CableVerdict.NonConforme, 400, 380));
        var m = ClientSheet.Build(s);
        True(m.Counts.StartsWith("3 prove · 1 conformi · 1 da verificare · 1 non conformi") && m.Recheck.Count == 2 && m.Recheck.Any(r => r.name == "P02") && m.Recheck.Any(r => r.name == "P03"), "scheda cliente: conteggi e prese da ricontrollare (" + m.Counts + ")");
        True(m.Table.Count == 3 && m.Conditions.Any(c => c.Contains("a batteria 63%")), "scheda cliente: tabella valori e condizioni");
        ReportBranding.Clear();
        var html = ClientSheet.Html(s, "Neo · overnext");
        True(html.Contains("In parole semplici") && html.Contains("In termini tecnici")  && !html.Contains("Fluke") && html.Contains("941 Mbit/s") && html.Contains("bufferbloat") && html.Contains("secondaria"), "HTML: due livelli e contenuti richiesti");
        True(html.Contains("developed by Manuele Cesarini overnext") && !html.Contains("developed by iSINAPSi"), "HTML senza personalizzazione: developed by Manuele Cesarini overnext");
        var pdf = ClientSheet.Pdf(s, "T", null); // il timbro del campione viene sostituito sotto
        var txt = PdfText(pdf);
        int pages = System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(pdf), @"/Type\s*/Page[^s]").Count;
        True(txt.Contains("In parole semplici") && txt.Contains("In termini tecnici") && txt.Contains("P02") && pages >= 1 && pages <= 3, $"PDF: contenuti presenti, {pages} pagine (max 3)");
        // personalizzazione
        var dir = TmpDir();
        try
        {
            var d = new ReportBrandingData { Company = "Rossi Impianti S.r.l.", Contacts = "tel. 075 123456" };
            ReportBranding.Configure(d, dir);
            var hb = ClientSheet.Html(s, "T"); var pb = PdfText(ClientSheet.Pdf(s, "T", null));
            True(hb.Contains("Rossi Impianti") && hb.Contains("developed by iSINAPSi") && pb.Contains("developed by iSINAPSi"), "con personalizzazione: intestazione cliente e piè di pagina «developed by iSINAPSi»");
        }
        finally { ReportBranding.Clear(); try { Directory.Delete(dir, true); } catch { } }
        var o = Environment.GetEnvironmentVariable("SAMPLES_DIR");
        if (!string.IsNullOrEmpty(o)) { Directory.CreateDirectory(o); File.WriteAllText(Path.Combine(o, "scheda-cliente.html"), ClientSheet.Html(s, "Neo · overnext")); File.WriteAllBytes(Path.Combine(o, "scheda-cliente.pdf"), ClientSheet.Pdf(s, "Neo · overnext", null)); }
    }
}
