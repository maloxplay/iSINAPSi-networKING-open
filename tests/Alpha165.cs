// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Core;

static class Alpha165
{
    static int ok, fail;
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL a165 {what}: atteso [{exp}] ottenuto [{act}]"); } }
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL a165 " + what); } }

    static CableSessionEntry Cal(string nic = "Realtek PCIe GbE", string mac = "AA-BB-CC-00-11-22", string drv = "10.72.0.1", string prof = "A", string tid = "ISNK-0001", DateTime? at = null)
        => new CableSessionEntry { IsCalibration = true, Verdict = CableVerdict.Conforme, At = at ?? new DateTime(2026, 12, 9, 16, 19, 0), Nic = nic, NicMac = mac, Driver = drv, TermProfile = prof, TermId = tid, TcpUp = 940, TcpDown = 945, UdpLossPct = 0, Mode = "iperf3", Terminator = "server di test" };
    static CalKey Key(string nic = "Realtek PCIe GbE", string mac = "AA-BB-CC-00-11-22", string drv = "10.72.0.1", string prof = "A", string tid = "ISNK-0001")
        => new CalKey { Nic = "Ethernet", NicDesc = nic, NicMac = mac, Driver = drv, TermProfile = prof, TermId = tid };

    public static async Task<(int ok, int fail)> RunAsync()
    {
        var src = new CableSession { JobName = "Casa Rossi", Folder = Path.Combine(Path.GetTempPath(), "nk-a165-src") };
        var t1 = Cal(); src.Calibrations.Add(t1);
        True(t1.CalibrationStatus == "TARATURA VALIDA", "taratura di partenza valida: " + t1.CalibrationStatus);
        var rec = CableCalibrations.From(t1, src);
        var store = new List<CableCalRecord>(); CableCalibrations.Add(store, rec);
        var now = new DateTime(2026, 12, 20, 9, 0, 0);

        // corrispondenza
        var m = CableCalibrations.Find(store, Key(), now, 30);
        True(m.Ok && m.Record == rec, "stessa scheda, driver e server di test: riusabile"); Eq(10, m.DaysOld, "giorni di età"); Eq(20, m.DaysLeft, "giorni rimasti");
        // cambia qualcosa → nuova taratura
        True(!CableCalibrations.Find(store, Key(mac: "AA-BB-CC-99-99-99"), now, 30).Ok, "MAC diverso: non riusabile");
        True(CableCalibrations.Find(store, Key(mac: "AA-BB-CC-99-99-99"), now, 30).Why.Contains("scheda"), "motivo: scheda");
        True(CableCalibrations.Find(store, Key(drv: "10.73.0.0"), now, 30).Why.Contains("driver"), "driver diverso: non riusabile");
        True(CableCalibrations.Find(store, Key(tid: "ISNK-0002"), now, 30).Why.Contains("Server di test"), "server di test diverso: non riusabile");
        True(CableCalibrations.Find(store, Key(prof: "B"), now, 30).Why.Contains("profilo"), "profilo diverso: non riusabile");
        var late = CableCalibrations.Find(store, Key(), new DateTime(2027, 1, 20), 30);
        True(!late.Ok && late.Why.Contains("scaduta"), "oltre 30 giorni: scaduta (" + late.Why + ")");
        True(CableCalibrations.Find(store, Key(), new DateTime(2027, 1, 20), 60).Ok, "soglia di 60 giorni configurabile");
        True(!CableCalibrations.Find(new List<CableCalRecord>(), Key(), now, 30).Ok, "archivio vuoto: nessuna taratura");
        // senza MAC: si confronta la descrizione della scheda
        var noMac = CableCalibrations.From(Cal(mac: ""), src);
        True(CableCalibrations.Find(new[] { noMac }, Key(mac: ""), now, 30).Ok, "senza MAC: stessa descrizione scheda riusabile");
        True(!CableCalibrations.Find(new[] { noMac }, Key(mac: "", nic: "Intel I225"), now, 30).Ok, "senza MAC: altra scheda non riusabile");
        // seriale vuoto da una parte: ripiego sulla chiave host
        var hk = Cal(tid: ""); hk.TermHostKey = "SHA256:abc";
        True(CableCalibrations.Find(new[] { CableCalibrations.From(hk, src) }, new CalKey { NicDesc = "Realtek PCIe GbE", NicMac = "AA-BB-CC-00-11-22", Driver = "10.72.0.1", TermProfile = "A", TermHostKey = "SHA256:abc" }, now, 30).Ok, "chiave host SSH uguale: riusabile");
        True(!CableCalibrations.Find(new[] { CableCalibrations.From(hk, src) }, new CalKey { NicDesc = "Realtek PCIe GbE", NicMac = "AA-BB-CC-00-11-22", Driver = "10.72.0.1", TermProfile = "A", TermHostKey = "SHA256:xyz" }, now, 30).Ok, "chiave host SSH diversa: non riusabile");
        // la più recente vince; un duplicato con lo stesso Id è sostituito
        var newer = CableCalibrations.From(Cal(at: new DateTime(2026, 12, 15, 10, 0, 0)), src); newer.Id = "n2"; CableCalibrations.Add(store, newer);
        Eq("n2", CableCalibrations.Find(store, Key(), now, 30).Record!.Id, "la taratura più recente ha la precedenza"); Eq(2, store.Count, "archivio con due tarature");
        CableCalibrations.Add(store, newer); Eq(2, store.Count, "stesso Id: sostituita, non duplicata");
        for (int i = 0; i < 40; i++) { var r = CableCalibrations.From(Cal(at: new DateTime(2026, 11, 1).AddHours(i)), src); r.Id = "x" + i; CableCalibrations.Add(store, r); }
        Eq(CableCalibrations.MaxRecords, store.Count, "archivio limitato");

        // riga riusata nella nuova lavorazione ed esportazioni
        var dst = new CableSession { JobName = "Ufficio Bianchi", Folder = Path.Combine(Path.GetTempPath(), "nk-a165-dst") };
        var e = CableCalibrations.ToEntry(rec, now); dst.Calibrations.Add(e); dst.CalibrationId = e.Id;
        True(e.Reused && dst.Calibration == e, "la taratura riusata è la taratura attiva della lavorazione");
        Eq("TARATURA VALIDA", e.CalibrationStatus, "stato della riga riusata");
        True(e.Name.Contains("riusata da «Casa Rossi» del 09/12/2026"), "nome riga: " + e.Name);
        True(dst.CalibrationLabel(e).Contains("riusata da «Casa Rossi» del 09/12/2026"), "etichetta taratura");
        var csv = CableSessionStore.SummaryCsvText(dst); var det = CableSessionStore.DetailCsvText(dst);
        True(csv.Contains("riusata da «Casa Rossi» del 09/12/2026"), "riepilogo.csv riporta «riusata da … del …»");
        True(det.Length > 0, "dettaglio.csv generato senza dati completi della taratura riusata");
        True(CableSessionStore.SummaryText(dst, "Tecnico").Contains("riusata da «Casa Rossi» del 09/12/2026"), "riepilogo.txt riporta la taratura riusata");
        // salvataggio/lettura lavorazione
        var dir = Path.Combine(Path.GetTempPath(), "nk-a165-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); dst.Folder = dir;
        CableSessionStore.Save(dst, "Tecnico");
        var back = CableSessionStore.Load(Path.Combine(dir, CableSessionStore.JsonName));
        var be = back.Calibrations.Single();
        True(be.Reused && be.ReusedFromJob == "Casa Rossi" && be.ReusedFromDate == new DateTime(2026, 12, 9, 16, 19, 0) && be.TermId == "ISNK-0001" && be.NicMac == "AA-BB-CC-00-11-22", "session.json: riuso, origine e identità conservate");
        try { Directory.Delete(dir, true); } catch { }

        // l'archivio sopravvive alla chiusura del programma (dati dell'app)
        var data = new AppData(); data.Cable = new CablePrefs(); data.Cable.CalStore.AddRange(store.Take(3)); data.Cable.CalMaxDays = 45; data.Cable.CalAutoReuse = false;
        var tmp = Path.Combine(Path.GetTempPath(), "nk-a165-data.json"); JsonStore.Save(tmp, data);
        var d2 = JsonStore.Load<AppData>(tmp);
        Eq(3, d2.Cable!.CalStore.Count, "archivio tarature salvato su disco"); Eq(45, d2.Cable.CalMaxDays, "giorni configurati salvati"); True(!d2.Cable.CalAutoReuse, "riuso automatico salvato");
        Eq(store[0].Id, d2.Cable.CalStore[0].Id, "tarature riletta"); True(CableCalibrations.Find(d2.Cable.CalStore, Key(), now, 30).Ok, "taratura rilette riusabile dopo il riavvio");
        var fresh = JsonStore.Load<AppData>(Path.Combine(Path.GetTempPath(), "nk-a165-missing.json")); True((fresh.Cable?.CalStore.Count ?? 0) == 0 && (fresh.Cable?.CalMaxDays ?? 30) == 30, "primo avvio: archivio vuoto, 30 giorni");
        try { File.Delete(tmp); } catch { } 

        // lunghezza scritta nel campo presa
        True(CableText.LengthLike("10 metri") && CableText.LengthLike("12,5 m") && CableText.LengthLike(" 3 mt."), "«10 metri» riconosciuta come lunghezza");
        True(!CableText.LengthLike("Presa 1.03 – Ufficio") && !CableText.LengthLike("A12"), "nome presa non scambiato per lunghezza");

        // iperf3 reale (se presente): 4 flussi TCP, UDP -R, tempi
        {
            var isrv = new System.Diagnostics.ProcessStartInfo("iperf3", "-s -p 5322") { RedirectStandardOutput = true, RedirectStandardError = true };
            System.Diagnostics.Process? pr = null; try { pr = System.Diagnostics.Process.Start(isrv); } catch { }
            await Task.Delay(700);
            if (pr != null && !pr.HasExited)
            {
                Iperf3Client.SetSource(IPAddress.Loopback, IPAddress.Loopback);
                var logs = new List<string>(); int fails = 0;
                var plan = new (bool udp, bool rev, bool bidir, int streams)[] { (false, true, false, 4), (false, false, false, 4), (false, false, true, 4), (true, false, false, 1), (true, true, false, 1), (false, true, false, 4), (false, false, false, 4), (true, true, false, 1) };
                var times = new List<double>();
                foreach (var pl in plan)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    try { await Iperf3Client.RunAsync("127.0.0.1", 5322, new Iperf3Request { Udp = pl.udp, Seconds = 3, Streams = pl.streams, Reverse = pl.rev, Bidir = pl.bidir, BitrateBps = 100_000_000 }, s => { lock (logs) logs.Add(s); }, null, default); }
                    catch (Exception ex) { fails++; logs.Add("ERR " + ex.Message); }
                    times.Add(sw.Elapsed.TotalSeconds);
                }
                True(fails == 0, "iperf3 4 flussi a raffica: nessuna prova fallita: " + string.Join(" | ", logs.Where(l => l.StartsWith("ERR"))));
                True(!logs.Any(l => l.Contains("non riuscito")), "iperf3 4 flussi: nessun nuovo tentativo del collegamento di controllo: " + string.Join(" | ", logs.Where(l => l.Contains("non riuscito"))));
                True(times.All(t => t < 4.8), "iperf3: ogni prova da 3 s dura meno di 4,8 s (UDP -R compresa): " + string.Join(", ", times.Select(t => t.ToString("0.0"))));
                Iperf3Client.SetSource(IPAddress.Loopback, null);
                try { pr.Kill(); } catch { }
            }
            else Console.WriteLine("  (iperf3 non disponibile: prova a raffica a 4 flussi saltata)");
        }
        return (ok, fail);
    }
}
