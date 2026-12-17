// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;

static partial class Alpha167
{
    // 1x1 PNG
    static readonly byte[] TinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>Server finto: accetta una connessione, invia i byte dati e (se richiesto) li tiene aperti.</summary>
    static async Task<string> Fake(byte[] send, int hold = 0, int cancelMs = 0)
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port;
        var srv = Task.Run(async () => { using var c = await l.AcceptTcpClientAsync(); if (send.Length > 0) await c.GetStream().WriteAsync(send); await Task.Delay(hold); });
        using var cl = new TcpClient(); await cl.ConnectAsync(IPAddress.Loopback, port);
        using var cts = new CancellationTokenSource(); if (cancelMs > 0) cts.CancelAfter(cancelMs);
        try { return await Iperf3Client.ReadJson(cl.GetStream(), cts.Token); }
        catch (Exception ex) { return "ERR " + ex.GetType().Name + ": " + ex.Message; }
        finally { l.Stop(); try { await srv; } catch { } }
    }
    static byte[] Frame(string json) { var b = Encoding.UTF8.GetBytes(json); var h = new byte[] { (byte)(b.Length >> 24), (byte)(b.Length >> 16), (byte)(b.Length >> 8), (byte)b.Length }; return h.Concat(b).ToArray(); }

    static void RunClient()
    {
        True(Fake(Frame("{\"a\":1}")).Result == "{\"a\":1}", "lettura JSON normale");
        var big = "{\"x\":\"" + new string('a', 6 << 20) + "\"}";
        True(Fake(Frame(big)).Result.Length == big.Length, "JSON da 6 MiB (molti flussi/intervalli) letto senza errore");
        var disp = Fake(new byte[] { 14, 0, 0, 0 }).Result;   // DISPLAY_RESULTS al posto della lunghezza: prima «troppo grande»
        True(disp.StartsWith("ERR") && !disp.Contains("troppo grande") && disp.Contains("server iperf3"), "stato inatteso al posto della lunghezza: messaggio chiaro (" + disp + ")");
        var se = Fake(new byte[] { 0xFE, 0, 0, 0, 0, 0, 0, 0, 0 }).Result;   // SERVER_ERROR + codici
        True(se.StartsWith("ERR") && se.Contains("Errore del server iperf3") && !se.Contains("troppo grande"), "SERVER_ERROR riportato come errore del server (" + se + ")");
        var sw = Stopwatch.StartNew(); var to = Fake(Array.Empty<byte>(), 700, 300).Result; sw.Stop();
        True(to.StartsWith("ERR") && sw.ElapsedMilliseconds < 1500, "nessuna risposta: l'attesa si interrompe con il tempo massimo (" + sw.ElapsedMilliseconds + " ms)");
        True(Iperf3Client.StageTimeoutMs <= 10_000 && Iperf3Client.ReadyQuietMs >= 1000, "limiti di attesa per fase");

        // prova viva con iperf3 3.22.1 (la stessa versione dell'immagine Pi) se disponibile
        var bin = Environment.GetEnvironmentVariable("IPERF") ?? "/usr/bin/iperf3";
        if (!File.Exists(bin)) { Console.WriteLine("(alpha16.7: prova viva con iperf3 saltata: " + bin + " non presente)"); return; }
        Iperf3Client.SetSource(IPAddress.Loopback, IPAddress.Loopback);
        int ipPort; { var pl = new TcpListener(IPAddress.Loopback, 0); pl.Start(); ipPort = ((IPEndPoint)pl.LocalEndpoint).Port; pl.Stop(); }   // porta libera: nessuna collisione con un server rimasto da una prova interrotta
        var pr = Process.Start(new ProcessStartInfo(bin, "-s -p " + ipPort) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
        try
        {
            Thread.Sleep(600);
            var lines = new List<string>(); var all = Stopwatch.StartNew(); int good = 0; var errs = new List<string>();
            // sequenza della taratura sul campo: TCP -R, TCP, bidir, UDP, UDP -R
            foreach (var (udp, rev, bidir) in new[] { (false, true, false), (false, false, false), (false, false, true), (true, false, false), (true, true, false) })
            {
                var sp = Stopwatch.StartNew();
                try
                {
                    var r = Iperf3Client.RunAsync("127.0.0.1", ipPort, new Iperf3Request { Udp = udp, Reverse = rev, Bidir = bidir, Seconds = 2, Streams = udp ? 1 : 4, BitrateBps = 500_000_000 }, s => { lock (lines) lines.Add(s); }, null, default).Result;
                    good++;
                }
                catch (Exception ex) { errs.Add($"udp={udp} rev={rev} bidir={bidir}: {ex.GetBaseException().Message}"); }
            }
            all.Stop();
            True(good == 5, "iperf3 3.22.1 in loopback: 5 fasi su 5 (" + string.Join(" | ", errs) + ")");
            True(!lines.Any(x => x.Contains("collegamento di controllo")), "nessuna riga «collegamento di controllo… nuovo tentativo» tra una fase e l'altra (" + string.Join(" | ", lines.Where(x => x.Contains("collegamento")).Take(2)) + ")");
            True(all.Elapsed.TotalSeconds < 5 * 2 + 12, $"5 fasi da 2 s in {all.Elapsed.TotalSeconds:0.0} s (nessuna attesa inutile)");
        }
        finally { try { pr.Kill(); } catch { } }
    }

    /// <summary>Con SAMPLES_DIR genera i rapporti di esempio (con e senza personalizzazione) per la verifica visiva.</summary>
    static void Samples(string dir)
    {
        var o = Environment.GetEnvironmentVariable("SAMPLES_DIR"); if (string.IsNullOrEmpty(o)) return;
        Directory.CreateDirectory(o);
        var logo = Path.Combine(dir, "esempio-logo.png");
        using (var bmp = new SkiaSharp.SKBitmap(360, 120)) { using (var cv = new SkiaSharp.SKCanvas(bmp)) { cv.Clear(SkiaSharp.SKColors.White); using var p = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(0x1E, 0x66, 0xC8), IsAntialias = true }; cv.DrawRoundRect(4, 4, 352, 112, 18, 18, p); p.Color = SkiaSharp.SKColors.White; p.TextSize = 54; cv.DrawText("ROSSI", 28, 76, p); p.TextSize = 20; cv.DrawText("impianti & reti", 30, 104, p); } using var im = SkiaSharp.SKImage.FromBitmap(bmp); File.WriteAllBytes(logo, im.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100).ToArray()); }
        var r = Cable(949.2, 940.4, 936.9, 333.1);   // prova nei due sensi sotto soglia: nota «prova secondaria», esito CONFORME
        r.Config.PowerSource = "battery"; r.Config.BatteryPct = 78; r.Config.PowerPlan = "Bilanciato"; r.Config.WifiState = "sospeso durante la prova: Wi-Fi"; r.Config.BaselinePower = "ac"; CableEvaluator.Evaluate(r);
        var rep = new ScanReport { Client = "Cliente di prova", Stamp = "" }; rep.Hosts.Add(new HostResult { Ip = 0xC0A80101 });
        ReportBranding.Clear();
        File.WriteAllText(Path.Combine(o, "rapporto-cavo-predefinito.html"), CableReport.Html(r, "Tecnico: Mario Rossi")); File.WriteAllBytes(Path.Combine(o, "rapporto-cavo-predefinito.pdf"), CableReport.Pdf(r, "Tecnico: Mario Rossi", null));
        File.WriteAllText(Path.Combine(o, "rapporto-cavo-predefinito.csv"), CableReport.Csv(r, "Tecnico: Mario Rossi")); File.WriteAllText(Path.Combine(o, "scansione-predefinita.html"), ReportText.Html(rep));
        var d = new ReportBrandingData { Company = "Rossi Impianti S.r.l.", Contacts = "Via Roma 1, 06121 Perugia · P.IVA 01234567890 · tel. 075 123456 · info@rossi.example · www.rossi.example" };
        ReportBranding.StoreLogo(d, logo, dir, null); ReportBranding.Configure(d, dir);
        File.WriteAllText(Path.Combine(o, "rapporto-cavo-personalizzato.html"), CableReport.Html(r, "Tecnico: Mario Rossi")); File.WriteAllBytes(Path.Combine(o, "rapporto-cavo-personalizzato.pdf"), CableReport.Pdf(r, "Tecnico: Mario Rossi", null));
        File.WriteAllText(Path.Combine(o, "rapporto-cavo-personalizzato.csv"), CableReport.Csv(r, "Tecnico: Mario Rossi")); File.WriteAllText(Path.Combine(o, "scansione-personalizzata.html"), ReportText.Html(rep));
        // alpha16.8: riepilogo della lavorazione con la sezione «Condizioni di misura»
        var ses = new CableSession { JobName = "Lavorazione di esempio", Folder = Path.Combine(Path.GetTempPath(), "nk-a168-camp") };
        r.Config.PerfMode = "Prestazioni migliori"; r.Config.BatterySaver = true; CableEvaluator.Evaluate(r);
        ses.Entries.Add(CableSessionEntry.From(r, "Presa 1"));
        var cal = new CableSessionEntry { IsCalibration = true, Verdict = CableVerdict.Conforme, TcpUp = 941, TcpDown = 949, PowerSource = "ac", BatteryPct = 100, PowerPlan = "Bilanciato", PerfMode = "Prestazioni migliori", Name = "Taratura T1" };
        ses.Calibrations.Add(cal);
        File.WriteAllText(Path.Combine(o, "riepilogo-lavorazione-condizioni.html"), CableSessionReport.Html(ses, "Tecnico: Mario Rossi"));
        File.WriteAllBytes(Path.Combine(o, "riepilogo-lavorazione-condizioni.pdf"), CableSessionReport.SummaryPdf(ses, "Tecnico: Mario Rossi", null));
        ReportBranding.Clear();
    }

    sealed class FakeWifi : IWifiController
    {
        public Dictionary<string, bool> Up = new Dictionary<string, bool>();   // nome → attiva
        public List<string> Calls = new List<string>(); public HashSet<string> FailDisable = new HashSet<string>(), FailEnable = new HashSet<string>();
        public string? Folder; public List<string> FileSeenBeforeDisable = new List<string>();
        public IReadOnlyList<WifiAdapter> ActiveWifi() => Up.Where(k => k.Value).Select(k => new WifiAdapter { Name = k.Key, Guid = "{" + k.Key + "}", Description = "Wi-Fi " + k.Key }).ToList();
        public Task<(bool ok, string output)> SetEnabled(string name, bool enable)
        {
            Calls.Add((enable ? "on " : "off ") + name);
            if (!enable && Folder != null) FileSeenBeforeDisable.Add(string.Join(",", WifiSuspender.LoadFile(Folder).Select(a => a.Name)));
            if (enable ? FailEnable.Contains(name) : FailDisable.Contains(name)) return Task.FromResult((false, "accesso negato"));
            Up[name] = enable; return Task.FromResult((true, ""));
        }
    }

    static void RunWifi()
    {
        var dir = TmpDir();
        try
        {
            var log = new List<string>();
            var f = new FakeWifi { Folder = dir }; f.Up["Wi-Fi"] = true; f.Up["Wi-Fi 2"] = true; f.Up["Wi-Fi spento dall'utente"] = false;
            var s = new WifiSuspender(dir, f) { Log = log.Add, SettleMs = 0 };
            var done = s.SuspendAsync("Ethernet").Result;
            True(done.Select(a => a.Name).OrderBy(x => x).SequenceEqual(new[] { "Wi-Fi", "Wi-Fi 2" }), "sospende solo le schede Wi-Fi attive");
            True(!f.Up["Wi-Fi"] && !f.Up["Wi-Fi 2"] && !f.Calls.Any(c => c.Contains("utente")) && !f.Calls.Any(c => c.Contains("Ethernet")), "non tocca la scheda già spenta dall'utente né la cablata");
            True(f.FileSeenBeforeDisable[0].Contains("Wi-Fi") && File.Exists(WifiSuspender.PathIn(dir)) && WifiSuspender.LoadFile(dir).Count == 2, "file di recupero scritto PRIMA della disattivazione e presente durante la prova");
            True(log.Contains("Wi-Fi sospeso: Wi-Fi") && log.Contains("Wi-Fi sospeso: Wi-Fi 2"), "registro «Wi-Fi sospeso: <nome>»");
            f.Up["Un'altra che si accende durante la prova"] = true;
            True(s.RestoreAsync().Result && f.Up["Wi-Fi"] && f.Up["Wi-Fi 2"] && !f.Up["Wi-Fi spento dall'utente"] && !f.Calls.Any(c => c == "on Un'altra che si accende durante la prova"), "ripristino: riattiva esattamente quelle disattivate");
            True(log.Any(l => l.StartsWith("Wi-Fi ripristinato")) && !File.Exists(WifiSuspender.PathIn(dir)) && s.Suspended.Count == 0, "registro «Wi-Fi ripristinato», file di recupero cancellato");
            True(s.RestoreAsync().Result && f.Calls.Count(c => c.StartsWith("on ")) == 2, "ripristino ripetuto: nessuna azione in più");
            // scheda cablata mai toccata anche se per assurdo risultasse Wi-Fi attiva con lo stesso nome
            var f2 = new FakeWifi(); f2.Up["Ethernet"] = true; var s2 = new WifiSuspender(dir, f2) { Log = log.Add, SettleMs = 0 };
            True(s2.SuspendAsync("Ethernet").Result.Count == 0 && f2.Calls.Count == 0, "la scheda della prova è esclusa");
            // disattivazione fallita: non entra fra le sospese, nessuna voce residua
            var f3 = new FakeWifi(); f3.Up["Wi-Fi"] = true; f3.Up["Wi-Fi 2"] = true; f3.FailDisable.Add("Wi-Fi");
            var l3 = new List<string>(); var s3 = new WifiSuspender(dir, f3) { Log = l3.Add, SettleMs = 0 };
            True(s3.SuspendAsync("Ethernet").Result.Select(a => a.Name).SequenceEqual(new[] { "Wi-Fi 2" }) && WifiSuspender.LoadFile(dir).Select(a => a.Name).SequenceEqual(new[] { "Wi-Fi 2" }) && l3.Any(l => l.Contains("non sospeso")), "disattivazione fallita: scheda non registrata come sospesa");
            s3.RestoreAsync().Wait();
            // ripristino fallito: la voce resta nel file e il programma lo dice
            var f4 = new FakeWifi(); f4.Up["Wi-Fi"] = true; var l4 = new List<string>(); var s4 = new WifiSuspender(dir, f4) { Log = l4.Add, SettleMs = 0 };
            s4.SuspendAsync("Ethernet").Wait(); f4.FailEnable.Add("Wi-Fi");
            True(!s4.RestoreAsync().Result && WifiSuspender.LoadFile(dir).Count == 1 && l4.Any(l => l.Contains("NON ripristinato")), "ripristino fallito: segnalato e voce conservata per il riavvio");
            // chiusura imprevista a metà prova: al prossimo avvio le schede tornano attive
            var f5 = new FakeWifi(); f5.Up["Wi-Fi"] = false; var l5 = new List<string>();
            True(WifiSuspender.RecoverAsync(dir, f5, l5.Add).Result == 1 && f5.Up["Wi-Fi"] && !File.Exists(WifiSuspender.PathIn(dir)) && l5.Any(l => l.Contains("Wi-Fi ripristinato dopo chiusura imprevista")), "riavvio dopo crash: Wi-Fi riattivato, registrato e file rimosso");
            True(WifiSuspender.RecoverAsync(dir, f5, l5.Add).Result == 0, "nessun file di recupero: nessuna azione");
            // flusso con errore o annullamento a metà (try/finally come in CableModule.Run)
            var f6 = new FakeWifi(); f6.Up["Wi-Fi"] = true; var s6 = new WifiSuspender(dir, f6) { SettleMs = 0 };
            try { try { s6.SuspendAsync("Ethernet").Wait(); throw new OperationCanceledException(); } finally { s6.RestoreAsync().Wait(); } } catch (OperationCanceledException) { }
            True(f6.Up["Wi-Fi"] && !File.Exists(WifiSuspender.PathIn(dir)), "annullamento a metà prova: Wi-Fi ripristinato");
            // nome non sicuro nel file di recupero: non viene mai passato al sistema
            File.WriteAllText(WifiSuspender.PathIn(dir), "[{\"Name\":\"x\\\"; calc\",\"Guid\":\"\",\"Description\":\"\",\"At\":\"2026-12-09T10:00:00\"}]");
            var f7 = new FakeWifi(); True(WifiSuspender.RecoverAsync(dir, f7, _ => { }).Result == 0 && f7.Calls.Count == 0 && !File.Exists(WifiSuspender.PathIn(dir)), "nome non valido nel file di recupero: ignorato");
            // rapporto: lo stato del Wi-Fi è registrato e non cambia l'esito
            var rr = Cable(949.2, 940.4, 936.9, 832); var verdict = rr.Verdict;
            foreach (var st in new[] { "sospeso durante la prova: Wi-Fi", "attivo durante la prova (non sospeso): Wi-Fi", "non attivo" })
            {
                var r2 = Cable(949.2, 940.4, 936.9, 832); r2.Config.WifiState = st; CableEvaluator.Evaluate(r2);
                True(r2.Verdict == verdict && CableReport.Html(r2, "T").Contains(">Condizioni di misura<") && CableReport.Html(r2, "T").Contains(PowerConditions.WifiShort(st)) && CableReport.Csv(r2, "T").Contains(PowerConditions.WifiShort(st)), "rapporto: Wi-Fi «" + st + "», esito invariato");
            }
            True(!CableReport.Html(rr, "T").Contains(">Condizioni di misura<"), "senza condizioni note nessuna riga nel rapporto (come prima)");
            // impostazione ricordata
            var data = new AppData(); True(data.Cable!.SuspendWifi, "Wi-Fi: acceso di default");
            data.Cable.SuspendWifi = false; var fj = Path.Combine(dir, "d.json"); JsonStore.Save(fj, data);
            True(!JsonStore.Load<AppData>(fj).Cable!.SuspendWifi, "casella Wi-Fi spenta salvata nelle impostazioni portable");
            File.WriteAllText(fj, "{\"Version\":1,\"Cable\":{\"Category\":2}}"); True(JsonStore.Load<AppData>(fj).Cable!.SuspendWifi, "impostazioni di versioni precedenti (senza il campo): Wi-Fi acceso");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static CableSessionEntry Cal(string power, DateTime at, double up = 941, double down = 949, int pct = -1)
        => new CableSessionEntry { IsCalibration = true, Verdict = CableVerdict.Conforme, TcpUp = up, TcpDown = down, BidirUpMbps = 937, BidirDownMbps = 833, PowerSource = power, BatteryPct = pct, At = at, Id = Guid.NewGuid().ToString("N").Substring(0, 8), Nic = "Ethernet", Driver = "d1", TermProfile = "A", TermId = "T1" };
    static CalKey Key(string power) => new CalKey { Nic = "Ethernet", NicDesc = "Ethernet", Driver = "d1", TermProfile = "A", TermId = "T1", PowerSource = power };

    static void RunPower()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        // testo delle condizioni
        True(PowerConditions.Text("battery", 78, "Bilanciato", "sospeso durante la prova: Wi-Fi") == "a batteria 78% · Wi-Fi sospeso · profilo Bilanciato", "testo condizioni: " + PowerConditions.Text("battery", 78, "Bilanciato", "sospeso durante la prova: Wi-Fi"));
        True(PowerConditions.Text("ac", 100, "", "attivo durante la prova (non sospeso): X") == "con alimentatore (batteria 100%) · Wi-Fi attivo" && PowerConditions.Text("ac", -1, "Prestazioni elevate", "") == "con alimentatore · profilo Prestazioni elevate" && PowerConditions.Text("", -1, "", "") == "", "testo condizioni: alimentatore, parti non note omesse");
        True(SystemPowerReader.ParsePlan("GUID dello schema di risparmio energia: 381b4222-f694-41f0-9685-ff5bb260df2e  (Bilanciato)") == "Bilanciato" && SystemPowerReader.ParsePlan("") == "", "profilo energetico letto da powercfg");
        True(PowerConditions.Mismatch("ac", "battery") == "taratura eseguita con alimentatore, prova a batteria: confronto non alla pari" && PowerConditions.Mismatch("battery", "ac") == "taratura eseguita a batteria, prova con alimentatore: confronto non alla pari" && PowerConditions.Mismatch("ac", "ac") == "" && PowerConditions.Mismatch("", "battery") == "" && PowerConditions.Mismatch("ac", "") == "", "avvertenza solo con alimentazioni note e diverse");
        True(PowerConditions.MissingText("battery", "ac") == "Manca una taratura a batteria (c'è solo quella con alimentatore)." && PowerConditions.MissingText("ac", "") == "Manca una taratura con alimentatore." && PowerConditions.MissingText("", "ac") == "", "messaggio: quale condizione manca");

        // scelta della taratura della sessione
        var s = new CableSession();
        True(s.PickCalibration("battery").cal == null, "nessuna taratura: nessuna scelta");
        var acOld = Cal("ac", now.AddDays(-3)); var acNew = Cal("ac", now.AddDays(-1)); var bat = Cal("battery", now.AddDays(-2), 940, 947, 78);
        s.Calibrations.Add(acOld); s.Calibrations.Add(bat); s.Calibrations.Add(acNew);
        var pb = s.PickCalibration("battery"); var pa = s.PickCalibration("ac");
        True(pb.cal == bat && !pb.mismatch, "prova a batteria: usa la taratura a batteria (anche se non è l'ultima)");
        True(pa.cal == acNew && !pa.mismatch, "prova con alimentatore: la più recente con alimentatore");
        var s2 = new CableSession(); s2.Calibrations.Add(acNew);
        var pm = s2.PickCalibration("battery"); True(pm.cal == acNew && pm.mismatch, "solo taratura con alimentatore, prova a batteria: si usa, con avvertenza");
        var s3 = new CableSession(); s3.Calibrations.Add(Cal("", now.AddDays(-1))); s3.Calibrations.Add(Cal("ac", now.AddDays(-2)));
        True(s3.PickCalibration("battery").mismatch == false && s3.PickCalibration("battery").cal!.PowerSource == "", "taratura di alimentazione non nota (versioni precedenti): preferita all'altra condizione, nessuna avvertenza");
        True(!PowerConditions.Known(s.PickCalibration("").cal!.PowerSource) || s.PickCalibration("").cal == s.Calibration, "alimentazione della prova non nota: vale la taratura attiva");
        var inv = new CableSession(); var bad = Cal("battery", now); bad.Interrupted = true; inv.Calibrations.Add(bad); inv.Calibrations.Add(acOld);
        True(inv.PickCalibration("battery").cal == acOld && inv.PickCalibration("battery").mismatch, "una taratura non utilizzabile della condizione giusta non viene scelta");
        // applicazione alla prova
        var cfg = new CableTestConfig { PowerSource = "battery" }; s.ApplyBaseline(cfg);
        True(cfg.BaselineDown == 947 && cfg.BaselineUp == 940 && cfg.BaselinePower == "battery" && cfg.BaselineId == bat.Id, "ApplyBaseline usa la taratura della condizione e ne registra l'alimentazione");
        var cfg2 = new CableTestConfig { PowerSource = "battery" }; s2.ApplyBaseline(cfg2);
        True(cfg2.BaselinePower == "ac" && cfg2.BaselineDown == 949, "ApplyBaseline con solo l'altra condizione: la usa e registra «ac»");
        True(s.CalibrationLabel(bat).Contains("a batteria 78%") && s.CalibrationLabel(acNew).Contains("con alimentatore"), "elenco tarature: condizione di ciascuna");

        // archivio globale: preferenza per l'alimentazione
        string P(CableCalRecord? r) => r?.PowerSource ?? "-";
        var store = new List<CableCalRecord>();
        CableCalibrations.Add(store, CableCalibrations.From(Cal("ac", now.AddDays(-1)), s)); CableCalibrations.Add(store, CableCalibrations.From(Cal("battery", now.AddDays(-5), 938, 944, 60), s)); CableCalibrations.Add(store, CableCalibrations.From(Cal("ac", now.AddDays(-7)), s));
        var m1 = CableCalibrations.Find(store, Key("battery"), now, 30); True(m1.Ok && P(m1.Record) == "battery" && !m1.PowerMismatch, "archivio, prova a batteria: taratura a batteria, anche se più vecchia");
        var m2 = CableCalibrations.Find(store, Key("ac"), now, 30); True(m2.Ok && P(m2.Record) == "ac" && m2.DaysOld == 1 && !m2.PowerMismatch, "archivio, prova con alimentatore: la più recente con alimentatore");
        var onlyAc = store.Where(r => r.PowerSource == "ac").ToList();
        var m3 = CableCalibrations.Find(onlyAc, Key("battery"), now, 30); True(m3.Ok && P(m3.Record) == "ac" && m3.PowerMismatch, "archivio con solo alimentatore, prova a batteria: usata con segnalazione di condizione diversa");
        var m4 = CableCalibrations.Find(store, Key("battery"), now.AddDays(40), 30); True(!m4.Ok && m4.Why.Contains("scadut"), "taratura scaduta: non riusabile");
        var m5 = CableCalibrations.Find(store, Key(""), now, 30); True(m5.Ok && !m5.PowerMismatch, "alimentazione attuale non nota: nessuna preferenza e nessuna avvertenza");
        var kd = Key("battery"); kd.Driver = "d2"; True(!CableCalibrations.Find(store, kd, now, 30).Ok, "driver diverso: nessuna taratura, anche se l'alimentazione coincide");
        // persistenza dell'archivio con l'alimentazione
        var data = new AppData(); data.Cable!.CalStore = store; var dir = TmpDir(); var fj = Path.Combine(dir, "d.json");
        try { JsonStore.Save(fj, data); var back = JsonStore.Load<AppData>(fj).Cable!.CalStore; True(back.Any(r => r.PowerSource == "battery" && r.BatteryPct == 60) && back.Count(r => r.PowerSource == "ac") == 2, "archivio tarature: alimentazione salvata e riletta"); }
        finally { try { Directory.Delete(dir, true); } catch { } }
        // la taratura rimessa in lavorazione conserva la condizione
        var rec = store.First(r => r.PowerSource == "battery"); var ent = CableCalibrations.ToEntry(rec, now, "riusata");
        True(ent.PowerSource == "battery" && ent.BatteryPct == 60 && ent.Conditions.Contains("a batteria 60%"), "taratura riusata: condizione conservata");

        // avvertenza nella prova: informativa, non cambia l'esito; nessuna se l'alimentazione coincide
        var rBase = Cable(949.2, 940.4, 936.9, 832); var vBase = rBase.Verdict;
        var rM = Cable(949.2, 940.4, 936.9, 832); rM.Config.PowerSource = "battery"; rM.Config.BaselinePower = "ac"; rM.Config.BatteryPct = 78; rM.Config.PowerPlan = "Bilanciato"; CableEvaluator.Evaluate(rM);
        var wn = rM.Findings.FirstOrDefault(f => f.Text.Contains("confronto non alla pari"));
        True(wn != null && wn.Note && wn.Level == CableVerdict.Conforme && rM.Verdict == vBase && wn.Text.Contains("taratura eseguita con alimentatore, prova a batteria"), "avvertenza «confronto non alla pari»: nota informativa, esito invariato");
        var hm = CableReport.Html(rM, "T"); True(hm.Contains("confronto non alla pari") && hm.Contains("a batteria 78%") && hm.Contains("profilo Bilanciato") && CableReport.Csv(rM, "T").Contains("confronto non alla pari"), "avvertenza e condizioni nel rapporto HTML e CSV");
        var rS = Cable(949.2, 940.4, 936.9, 832); rS.Config.PowerSource = "battery"; rS.Config.BaselinePower = "battery"; CableEvaluator.Evaluate(rS);
        True(!rS.Findings.Any(f => f.Text.Contains("confronto non alla pari")) && !CableReport.Html(rS, "T").Contains("confronto non alla pari"), "stessa alimentazione: nessuna avvertenza");
        var rN = Cable(949.2, 940.4, 936.9, 832, cal: false); rN.Config.PowerSource = "battery"; rN.Config.BaselinePower = "ac"; CableEvaluator.Evaluate(rN);
        True(!rN.Findings.Any(f => f.Text.Contains("confronto non alla pari")), "senza taratura nessuna avvertenza");
        // verdetto anche con un cavo davvero fuori soglia: l'avvertenza non lo cambia
        var rBad = Cable(949.2, 800, 936.9, 832); var vb = rBad.Verdict; rBad.Config.PowerSource = "battery"; rBad.Config.BaselinePower = "ac"; CableEvaluator.Evaluate(rBad);
        True(rBad.Verdict == vb && vb == CableVerdict.NonConforme, "esito NON CONFORME invariato con l'avvertenza");
        // riga della lavorazione: condizioni nei CSV/TXT e nella rilettura
        var ses = new CableSession { JobName = "P", Folder = Path.Combine(Path.GetTempPath(), "nk-a167-pw") };
        ses.Entries.Add(CableSessionEntry.From(rM, "Presa 1")); ses.Calibrations.Add(Cal("ac", now, 941, 949, 100));
        var csv = CableSessionStore.SummaryCsvText(ses); var txt = CableSessionStore.SummaryText(ses, "T");
        True(csv.Contains("Condizioni di misura") && csv.Contains("a batteria 78%") && txt.Contains("Condizioni di misura") && txt.Contains("confronto non alla pari") && txt.Contains("con alimentatore"), "lavorazione: condizioni e avvertenza in CSV e TXT");
        True(CableSessionStore.ImportCsv(csv, "x").Entries.Count == 1, "CSV con la colonna condizioni rileggibile");
        // lettore reale: non lancia eccezioni e dà valori coerenti
        var ps = new SystemPowerReader().Read(); True(ps.Source == "" || PowerConditions.Known(ps.Source), "lettore alimentazione di sistema: valore valido (" + (ps.Source.Length == 0 ? "non noto" : ps.Source) + ")");
    }

    static string TmpDir() { var d = Path.Combine(Path.GetTempPath(), "nk-a167-" + Guid.NewGuid().ToString("N").Substring(0, 6)); Directory.CreateDirectory(d); return d; }

    static void RunBranding()
    {
        var dir = TmpDir();
        try
        {
            ReportBranding.Clear(); Samples(dir);
            var r0 = Cable(949.2, 940.4, 936.9, 832);
            var rep = new ScanReport { Client = "Cliente", Stamp = "" };
            rep.Hosts.Add(new HostResult { Ip = 0xC0A80101 });
            string[] D() => new[] { ReportText.Csv(rep), ReportText.Html(rep), CableReport.Html(r0, "T"), CableReport.Csv(r0, "T") };
            var plain = D();
            True(plain.All(t => t.Contains("developed by Manuele Cesarini overnext") || t.Contains("Manuele Cesarini overnext")) && !plain.Any(t => t.Contains("powered by")), "predefinito: «developed by Manuele Cesarini overnext», nessun «powered by»");
            // logo + azienda
            var d = new ReportBrandingData { Company = "Rossi Impianti S.r.l.", Contacts = "Via Roma 1, Perugia · P.IVA 01234567890 · tel. 075 123456 · info@rossi.example" };
            ReportBranding.StoreLogo(d, WritePng(dir), dir, null); ReportBranding.Configure(d, dir);
            True(ReportBranding.Active && ReportBranding.LogoBytes != null && ReportBranding.LogoMime == "image/png", "personalizzazione attiva con logo PNG");
            var b = D();
            True(b[0].StartsWith("# Rossi Impianti S.r.l.") && b[0].Contains("# Via Roma 1") && b[3].StartsWith("# Rossi Impianti S.r.l."), "CSV: intestazione «# azienda / contatti» in testa");
            True(b[1].Contains("Rossi Impianti S.r.l.") && b[1].Contains("data:image/png;base64,") && b[1].Contains("P.IVA 01234567890") && b[2].Contains("data:image/png;base64,") && b[2].Contains("Rossi Impianti S.r.l."), "HTML: logo base64, azienda e contatti");
            True(b[1].IndexOf("Rossi Impianti") < b[1].IndexOf("Cliente") || b[1].IndexOf("<body") < b[1].IndexOf("Rossi"), "HTML: intestazione in cima");
            True(b.All(t => t.Contains("developed by iSINAPSi") && !t.Contains("Manuele Cesarini overnext") && !t.Contains("powered by")), "piè di pagina personalizzato: «developed by iSINAPSi» in tutti i formati");
            True(CableReport.Pdf(r0, "T", null).Length > 3000 && PdfReport.Render(rep, null).Length > 3000, "PDF generati con intestazione");
            True(CableSessionStore.ImportCsv(CableSessionStore.SummaryCsvText(new CableSession { JobName = "J", Folder = dir }), "x") != null, "CSV riepilogo con intestazione rileggibile");
            // rilettura CSV storico con intestazione
            var h = new SpeedHistory(); h.Entries.Add(new SpeedHistoryEntry { At = DateTime.Now, Server = "s", DownMbps = 100, UpMbps = 20 });
            True(SpeedHistoryStore.ImportCsv(SpeedHistoryStore.Csv(h.Entries)).Entries.Count == 1, "CSV storico velocità con intestazione rileggibile");
            // vuoto → identico al predefinito
            ReportBranding.Configure(new ReportBrandingData(), dir);
            True(!ReportBranding.Active && D().SequenceEqual(plain), "campi vuoti: file identici a quelli predefiniti");
            // solo nome azienda, senza logo
            ReportBranding.Configure(new ReportBrandingData { Company = "Solo Nome" }, dir);
            var s1 = D(); True(s1[0].StartsWith("# Solo Nome") && !s1[1].Contains("data:image") && s1[1].Contains("Solo Nome"), "solo azienda: testo senza immagine");
            // SVG
            File.WriteAllText(Path.Combine(dir, "l.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"20\"><rect width=\"40\" height=\"20\" fill=\"#c00\"/></svg>");
            True(ReportBranding.CheckLogo(Path.Combine(dir, "l.svg")) != null, "SVG rifiutato (solo PNG o JPG)");
            File.WriteAllText(Path.Combine(dir, "x.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>");
            True(ReportBranding.CheckLogo(Path.Combine(dir, "x.svg")) != null && ReportBranding.CheckLogo(Path.Combine(dir, "nuovo.gif")) != null, "SVG con script e formati non supportati rifiutati");
            var d2 = new ReportBrandingData { Company = "Svg Srl" }; ReportBranding.StoreLogo(d2, Path.Combine(dir, "l.svg"), dir, TinyPng); ReportBranding.Configure(d2, dir);
            True(CableReport.Html(r0, "T").Contains("data:image/svg+xml;base64,") && CableReport.Pdf(r0, "T", null).Length > 3000, "logo SVG: base64 in HTML, PNG di supporto nel PDF");
            // persistenza nelle impostazioni
            var data = new AppData(); data.Branding = new ReportBrandingData { Company = "Persist Srl", Contacts = "c", LogoFile = "logo.png", LogoOriginalName = "orig.png" };
            var f = Path.Combine(dir, "dati.json"); JsonStore.Save(f, data); var back = JsonStore.Load<AppData>(f).Branding;
            True(back.Company == "Persist Srl" && back.Contacts == "c" && back.LogoFile == "logo.png" && back.LogoOriginalName == "orig.png", "personalizzazione salvata e riletta nelle impostazioni portable");
            // azzera
            ReportBranding.RemoveLogoFiles(d2, dir); True(!File.Exists(Path.Combine(dir, "logo.svg")) && d2.LogoFile == "", "rimozione del logo: file copiato eliminato");
            True(Brand.Version == "0.1.0-alpha16.11-test" && Brand.Powered == "developed by Manuele Cesarini overnext" && Brand.PoweredCustom == "developed by iSINAPSi", "versione e crediti");
        }
        finally { ReportBranding.Clear(); try { Directory.Delete(dir, true); } catch { } }
    }

    static string WritePng(string dir) { var p = Path.Combine(dir, "src-logo.png"); File.WriteAllBytes(p, TinyPng); return p; }
}
