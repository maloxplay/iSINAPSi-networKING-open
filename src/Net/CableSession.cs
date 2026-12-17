// SPDX-License-Identifier: GPL-3.0-only
using System;
using ISinapsiNetworking.Core;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// Lavorazione del «Collaudo cavi/link»: un elenco di prove, una per cavo o presa, salvato in una cartella dedicata
    /// (session.json completo con i campioni dei grafici, riepilogo.csv, dettaglio.csv, riepilogo.txt). Il file di sessione
    /// si reimporta come storico per continuare la lavorazione o confrontarla con un'altra.
    /// </summary>
    public sealed class CableSession
    {
        public const int CurrentSchema = 1;
        public const string FormatId = "iSINAPSi-networKING/test-cavo-sessione";
        public string Format = FormatId;
        public int Schema = CurrentSchema;
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 16);
        public string JobName = "", Customer = "", Site = "", Technician = "", AppVersion = "";
        public DateTime Created = DateTime.Now, Updated = DateTime.Now;
        public List<CableSessionEntry> Entries = new List<CableSessionEntry>();
        /// <summary>Eventi della lavorazione (es. lampeggio porta), con data e ora.</summary>
        public List<string> Log = new List<string>();
        /// <summary>Tarature della lavorazione (cordone corto noto buono), in ordine; l'ultima valida è quella attiva.</summary>
        public List<CableSessionEntry> Calibrations = new List<CableSessionEntry>();
        public string CalibrationId = "";

        /// <summary>Taratura attiva (quella scelta o l'ultima eseguita), null se non c'è una taratura utilizzabile.</summary>
        [JsonIgnore] public CableSessionEntry? Calibration =>
            Calibrations.LastOrDefault(c => c.Id == CalibrationId && c.UsableBaseline) ?? Calibrations.LastOrDefault(c => c.UsableBaseline);

        /// <summary>Applica la taratura attiva alla configurazione della prova (o la azzera: soglie assolute).</summary>
        public void ApplyBaseline(CableTestConfig c)
        {
            var t = c.IsCalibration ? null : PickCalibration(c.PowerSource).cal;
            c.BaselinePower = t?.PowerSource ?? "";
            c.BaselineUp = t?.TcpUp > 0 ? t.TcpUp : 0; c.BaselineDown = t?.TcpDown > 0 ? t.TcpDown : 0;
            c.BaselineBidirUp = t?.BidirUpMbps > 0 ? t.BidirUpMbps : 0; c.BaselineBidirDown = t?.BidirDownMbps > 0 ? t.BidirDownMbps : 0;
            c.BaselineId = t?.Id ?? ""; c.BaselineText = t == null ? "" : CalibrationLabel(t);
        }
        /// <summary>alpha16.7: taratura da usare per una prova con questa alimentazione: la più recente con la stessa alimentazione; altrimenti una di alimentazione non nota;
        /// altrimenti la più recente dell'altra condizione (mismatch = true: confronto non alla pari, solo avvertenza). Con alimentazione non nota vale la taratura attiva.</summary>
        public (CableSessionEntry? cal, bool mismatch) PickCalibration(string power)
        {
            var valid = Calibrations.Where(c => c.UsableBaseline).ToList();
            if (valid.Count == 0) return (null, false);
            if (!PowerConditions.Known(power)) return (Calibration, false);
            var exact = valid.Where(c => c.PowerSource == power).OrderByDescending(c => c.At).FirstOrDefault(); if (exact != null) return (exact, false);
            var unk = valid.Where(c => !PowerConditions.Known(c.PowerSource)).OrderByDescending(c => c.At).FirstOrDefault(); if (unk != null) return (unk, false);
            return (valid.OrderByDescending(c => c.At).First(), true);
        }
        /// <summary>Alimentazione delle tarature valide presenti (per dire quale condizione manca).</summary>
        public string CalibrationPowers() => string.Join(",", Calibrations.Where(c => c.UsableBaseline).Select(c => c.PowerSource).Distinct());

        public string CalibrationLabel(CableSessionEntry t) =>
            $"taratura T{Calibrations.IndexOf(t) + 1} del {t.At.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)}: ↓ {CableCompare.V(t.TcpDown, "0")} · ↑ {CableCompare.V(t.TcpUp, "0")} Mbit/s ({CableCompare.V(t.TcpDown / 8.0, "0.0")} / {CableCompare.V(t.TcpUp / 8.0, "0.0")} MB/s)"
            + (t.Conditions.Length > 0 ? " · " + t.Conditions : "") + (t.Reused ? $" · riusata da «{t.ReusedFromJob}» del {t.ReusedFromDate:dd/MM/yyyy}" : "");
        public string CalibrationTag(string id) { var i = Calibrations.FindIndex(c => c.Id == id); return i < 0 ? "" : "T" + (i + 1); }
        /// <summary>Cartella della lavorazione (non salvata: è quella da cui il file è stato letto).</summary>
        [JsonIgnore] public string Folder = "";
        /// <summary>Importata da CSV: solo valori di riepilogo, niente campioni né relazione completa.</summary>
        [JsonIgnore] public bool FromCsv;

        public (int ok, int warn, int bad, int invalid) Totals()
        {
            int ok = 0, warn = 0, bad = 0, inv = 0;
            foreach (var e in Entries) switch (e.Verdict) { case CableVerdict.Conforme: ok++; break; case CableVerdict.DaVerificare: warn++; break; case CableVerdict.NonConforme: bad++; break; case CableVerdict.NonValida: inv++; break; }
            return (ok, warn, bad, inv);
        }
        public string TotalsText()
        {
            var (ok, w, b, i) = Totals();
            var (lo, lk) = LinkTotals();
            return $"{Entries.Count} prove · {ok} conformi · {w} da verificare · {b} non conformi" + (lo + lk > 0 ? $" · {lo} link OK · {lk} link KO (solo link, senza throughput: fuori dal conteggio conformi)" : "") + (i > 0 ? $" · {i} non valide (escluse dal conteggio)" : "");
        }
        /// <summary>Prove «Solo link»: LINK OK / LINK KO, escluse dai conteggi di conformità.</summary>
        public (int ok, int ko) LinkTotals() => (Entries.Count(e => e.Verdict == CableVerdict.LinkOk), Entries.Count(e => e.Verdict == CableVerdict.LinkKo));
        /// <summary>alpha16.7: soglie realmente usate dalle prove della lavorazione (con «soglia personalizzata» se diverse dai predefiniti). Se le prove hanno soglie diverse, «mixed» è vero e si riportano tutti i gruppi.</summary>
        public (CableThresholds thr, bool mixed, string text) ThresholdsUsed()
        {
            var groups = Calibrations.Concat(Entries).Where(e => e.Thr != null).GroupBy(e => e.Thr!.Normalize().Key()).Select(g => g.First().Thr!).ToList();
            if (groups.Count == 0) return (CableEvaluator.Current, false, CableEvaluator.ThresholdsText(CableEvaluator.Current));
            if (groups.Count == 1) return (groups[0], false, CableEvaluator.ThresholdsText(groups[0]));
            return (groups[0], true, "soglie diverse tra le prove: " + string.Join(" | ", groups.Select((g, i) => $"gruppo {i + 1}: " + g.Text())));
        }
        public string Title => JobName.Trim().Length > 0 ? JobName.Trim() : "Lavorazione senza nome";
    }

    /// <summary>Una riga della lavorazione: nome del cavo/presa e valori di riepilogo (bastano per il confronto anche da CSV).</summary>
    public sealed class CableSessionEntry
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string Name = "", Location = "", Notes = "";
        /// <summary>alpha17: cliente e tecnico propri di questa misura, se modificati dopo la registrazione (vuoto = quelli della lavorazione).</summary>
        public string Customer = "", Technician = "";
        /// <summary>alpha17: registro delle modifiche fatte dopo la misura (data e ora, campo, valore prima, valore dopo). Vuoto = misura mai modificata; manca nelle lavorazioni precedenti.</summary>
        public List<CableEdit> Edits = new List<CableEdit>();
        /// <summary>alpha17: true se i dati della misura sono stati modificati dopo la registrazione (i valori misurati restano quelli originali).</summary>
        [JsonIgnore] public bool Edited => Edits != null && Edits.Count > 0;
        /// <summary>alpha16.3: presa / punto rete.</summary>
        public string Outlet = "";
        /// <summary>alpha16.10: lunghezza in metri misurata con il tester esterno e inserita a mano (facoltativa). Nelle lavorazioni precedenti manca: si legge da Result.Config.LengthM.</summary>
        public double? LengthM;
        public CableCategory Category = CableCategory.Cat6;
        /// <summary>Fondo scala / velocità di riferimento in Mbit/s (scelta o massimo della categoria).</summary>
        public int ScaleMbps;
        public string Mode = "", Terminator = "", Model = "";
        public long LinkMbps; public string Duplex = "";
        public double TcpUp = -1, TcpDown = -1, UdpLossPct = -1, JitterMs = -1, PingMs = -1;
        /// <summary>alpha16.3: latenza a riposo e sotto carico (mediana ms, -1 = non misurata).</summary>
        public double IdlePingMs = -1, LoadPingMs = -1;
        /// <summary>Somma upload+download della fase nei due sensi insieme (-1 se non eseguita).</summary>
        public double BidirMbps = -1;
        /// <summary>alpha16.7: soglie (% della taratura) con cui la prova è stata giudicata (0 = prova senza taratura o dati di versioni precedenti).</summary>
        public CableThresholds? Thr;
        public long Errors = -1;
        public CableVerdict Verdict;
        public DateTime At = DateTime.Now;
        public double DurationS;
        public int Runs = 1;
        public bool Interrupted;
        public CableTestResult? Result;
        /// <summary>Riga di taratura (cordone noto buono) invece che di un cavo.</summary>
        public bool IsCalibration;
        /// <summary>Taratura usata dalla prova e i suoi valori TCP (Mbit/s; -1 = nessuna taratura, soglie assolute).</summary>
        public string CalibrationId = "";
        public double BaseUp = -1, BaseDown = -1;
        /// <summary>alpha16.7: condizioni di misura: alimentazione («ac»/«battery»/vuoto), carica %, profilo energetico, stato del Wi-Fi, alimentazione della taratura usata.</summary>
        public string PowerSource = "", PowerPlan = "", WifiState = "", BaselinePower = "";
        public int BatteryPct = -1;
        /// <summary>alpha16.8: modalità energetica usata durante la misura e risparmio batteria.</summary>
        public string PerfMode = "";
        /// <summary>alpha16.9: modalità cambiata dal programma per le massime prestazioni («» = non cambiata).</summary>
        public string PerfFrom = "";
        public bool BatterySaver;
        public string Conditions => PowerConditions.Text(PowerSource, BatteryPct, PowerPlan, WifiState, PerfMode, BatterySaver, PerfFrom);
        /// <summary>Fase nei due sensi insieme, per direzione (la taratura le usa come base della stessa fase).</summary>
        public double BidirUpMbps = -1, BidirDownMbps = -1;
        /// <summary>Scheda di rete e driver della prova (modello e versione, se leggibili).</summary>
        public string Nic = "", Driver = "";
        /// <summary>alpha16.5: MAC della scheda, profilo/identità/chiave host del server di test (per riusare la taratura solo con la stessa catena di misura).</summary>
        public string NicMac = "", TermProfile = "", TermId = "", TermHostKey = "";
        /// <summary>alpha16.5: taratura riusata da un'altra lavorazione (non rifatta): lavorazione e data originali, data del riuso.</summary>
        public string ReusedFromJob = "", ReusedFromSession = "";
        public DateTime? ReusedFromDate, ReusedAt;
        /// <summary>Importata a mano da un'altra lavorazione (confermata dall'utente): non viene tolta se la configurazione differisce.</summary>
        public bool ReusedManual;
        [JsonIgnore] public bool Reused => ReusedFromDate != null;
        /// <summary>alpha13: motivo principale dell'esito (es. scheda senza fili, velocità non leggibile), mostrato in tabella e negli export.</summary>
        public string Reason = "";
        /// <summary>Anomalie della catena di misura rilevate dalla taratura.</summary>
        public List<string> Anomalies = new List<string>();

        public double PctUp => BaseUp > 0 && TcpUp >= 0 ? 100 * TcpUp / BaseUp : -1;
        public double PctDown => BaseDown > 0 && TcpDown >= 0 ? 100 * TcpDown / BaseDown : -1;
        /// <summary>alpha16.9: percentuali della taratura da MOSTRARE (mai oltre il 100%; i valori grezzi restano in <see cref="PctUp"/>/<see cref="PctDown"/> per le soglie).</summary>
        [JsonIgnore] public double PctUpShown => PctUp < 0 ? PctUp : CableEvaluator.PctShown(PctUp);
        [JsonIgnore] public double PctDownShown => PctDown < 0 ? PctDown : CableEvaluator.PctShown(PctDown);
        /// <summary>Stato della taratura per i rapporti: con «riusata da <lavorazione> del <data>» se non è stata misurata in questa lavorazione.</summary>
        [JsonIgnore] public string StatusFull => CalibrationStatus + (Reused ? $" · {(ReusedManual ? "importata" : "riusata")} da «{ReusedFromJob}» del {ReusedFromDate:dd/MM/yyyy}" : "");
        public bool UsableBaseline => IsCalibration && Verdict != CableVerdict.NonValida && !Interrupted && (TcpUp > 0 || TcpDown > 0);
        public string CalibrationStatus => !IsCalibration ? "" : Verdict == CableVerdict.NonValida ? "TARATURA NON VALIDA" : !UsableBaseline ? "TARATURA INCOMPLETA" : Anomalies.Count > 0 || Verdict != CableVerdict.Conforme ? "TARATURA CON ANOMALIE" : "TARATURA VALIDA";

        public string CategoryText => CableEvaluator.CategoryName(Category);
        public string VerdictText => CableEvaluator.VerdictText(Verdict);

        public static CableSessionEntry From(CableTestResult r, string name)
        {
            var e = new CableSessionEntry { Name = name.Trim(), Result = r };
            e.Refresh();
            return e;
        }

        /// <summary>Ricalcola i valori di riepilogo dal risultato completo.</summary>
        public void Refresh()
        {
            var r = Result; if (r == null) return;
            var c = r.Config;
            if (Name.Length == 0) Name = c.Label;
            c.Label = Name;
            Location = c.Location; Outlet = c.Outlet; Notes = c.Notes; Category = c.Category; LengthM = c.LengthM ?? LengthM; ScaleMbps = CableEvaluator.Scale(c);   // alpha16.10: (ripristinata l'assegnazione di ScaleMbps, finita per errore nel commento)
            Mode = c.Terminator == CableTerminator.LinkOnly ? "Solo link" : c.UsesIperf3 ? "iperf3" : "Host networKING";
            Terminator = CableEvaluator.TerminatorDisplay(c); Model = c.TerminatorModel;
            var lk = CableEvaluator.LinkFor(r); LinkMbps = CableEvaluator.PlausibleSpeed(lk?.SpeedMbps ?? 0); Duplex = lk?.Duplex ?? "";
            Thr = c.Thr;
            var tu = r.Phases.FirstOrDefault(p => p.Ran && !p.Udp && !p.Bidir && p.Up); var td = r.Phases.FirstOrDefault(p => p.Ran && !p.Udp && !p.Bidir && !p.Up);
            TcpUp = tu?.Mbps ?? -1; TcpDown = td?.Mbps ?? -1;
            var bu = r.Phases.FirstOrDefault(p => p.Ran && p.Bidir && p.Up); var bd = r.Phases.FirstOrDefault(p => p.Ran && p.Bidir && !p.Up);
            BidirMbps = bu != null || bd != null ? (bu?.Mbps ?? 0) + (bd?.Mbps ?? 0) : -1;
            var udp = r.Phases.Where(p => p.Ran && p.Udp).ToList();
            UdpLossPct = udp.Count > 0 ? udp.Max(p => p.LostPercent) : -1;
            var ping = r.LargePing?.Received > 0 ? r.LargePing : r.IdlePing?.Received > 0 ? r.IdlePing : null;
            JitterMs = udp.Count > 0 ? udp.Max(p => p.JitterMs) : ping != null ? ping.Jitter : -1;
            PingMs = ping != null ? ping.Median : -1;
            IdlePingMs = r.IdlePing?.Received > 0 ? r.IdlePing.Median : -1;
            LoadPingMs = r.LoadPing?.Received > 0 ? r.LoadPing.Median : -1;
            Errors = -1;
            if (r.Before != null && r.After != null)
            {
                long a = LinkSnapshot.Delta(r.Before.InErrors, r.After.InErrors), b = LinkSnapshot.Delta(r.Before.OutErrors, r.After.OutErrors), crc = LinkSnapshot.Delta(r.Before.CrcErrors, r.After.CrcErrors);
                if (a >= 0 || b >= 0 || crc >= 0) Errors = Math.Max(Math.Max(a, 0) + Math.Max(b, 0), Math.Max(crc, 0));
            }
            BidirUpMbps = bu?.Mbps ?? -1; BidirDownMbps = bd?.Mbps ?? -1;
            IsCalibration = c.IsCalibration; CalibrationId = c.BaselineId;
            PowerSource = c.PowerSource; PowerPlan = c.PowerPlan; BatteryPct = c.BatteryPct; WifiState = c.WifiState; BaselinePower = c.BaselinePower; PerfMode = c.PerfMode; PerfFrom = c.PerfFrom; BatterySaver = c.BatterySaver;
            BaseUp = c.BaselineUp > 0 ? c.BaselineUp : -1; BaseDown = c.BaselineDown > 0 ? c.BaselineDown : -1;
            Nic = r.Before?.Description ?? ""; Driver = r.Before?.Driver ?? ""; NicMac = r.Before?.Mac ?? "";
            TermProfile = c.TermProfile; TermId = c.TermId; TermHostKey = c.TermHostKey;
            Anomalies = !c.IsCalibration ? new List<string>() : r.Findings.Where(f => f != null && f.Level != CableVerdict.Conforme).Select(f => f.Text.StartsWith("Taratura:") ? f.Text.Substring(9).Trim() : f.Text).ToList();
            Reason = CableEvaluator.Reason(r);
            Verdict = r.Verdict; At = r.Started; DurationS = Math.Max(0, (r.Finished - r.Started).TotalSeconds); Interrupted = r.Interrupted;
        }
    }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, UseStringEnumConverter = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
    [JsonSerializable(typeof(CableSession))]
    internal partial class CableSessionJson : JsonSerializerContext { }

    /// <summary>Cartelle, salvataggio atomico, importazione (JSON o CSV) e testi di riepilogo della lavorazione.</summary>
    public static class CableSessionStore
    {
        /// <summary>alpha16.8: righe «Condizioni di misura» della lavorazione (condizioni distinte di tarature e prove) e avvertenze «confronto non alla pari» (informative), uguali nel TXT, HTML e PDF del riepilogo.</summary>
        public static (List<string> conds, List<string> warns) ConditionsSummary(CableSession s)
        {
            var conds = s.Calibrations.Concat(s.Entries).Select(e => e.Conditions).Where(x => x.Length > 0).Distinct().ToList();
            var warns = s.Entries.Where(e => !e.IsCalibration && PowerConditions.Mismatch(e.BaselinePower, e.PowerSource).Length > 0).Select(e => e.Name + ": " + PowerConditions.Mismatch(e.BaselinePower, e.PowerSource)).ToList();
            return (conds, warns);
        }

        public const string JsonName = "session.json", SummaryCsv = "riepilogo.csv", DetailCsv = "dettaglio.csv", SummaryTxt = "riepilogo.txt";
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string F(double v, string f = "0.0") => v < 0 ? "" : v.ToString(f, It);

        /// <summary>
        /// alpha13: cartella dati dell'app (portable: «iSINAPSi-networKING-Dati» accanto all'exe; se non scrivibile o avvio da ZIP:
        /// o la cartella scelta a mano all'avvio; nessuna riserva automatica). Impostata dall'app; se manca (librerie, test) si usano i Documenti.
        /// </summary>
        public static string? DataRoot { get; set; }

        /// <summary>alpha13: cartella dati\Lavorazioni (prima: Documenti\iSINAPSi networKING\Lavorazioni, ora solo se DataRoot manca).</summary>
        public static string DefaultBase() => !string.IsNullOrWhiteSpace(DataRoot) ? Path.Combine(DataRoot!, "Lavorazioni") : Path.Combine(SafeIo.Documents(), "iSINAPSi networKING", "Lavorazioni");

        /// <summary>Cartella di riserva se Windows blocca i Documenti (impostata dall'app: cartella dati\Lavorazioni).</summary>
        public static string? FallbackBase { get; set; }

        /// <summary>
        /// Cartella base effettiva delle lavorazioni: quella scelta dall'utente, altrimenti quella predefinita nei Documenti.
        /// Se la predefinita non è scrivibile (Accesso controllato alle cartelle, OneDrive) si usa <see cref="FallbackBase"/>;
        /// <paramref name="note"/> spiega il motivo. Una cartella scelta dall'utente non viene mai sostituita in silenzio.
        /// </summary>
        public static string ResolveBase(string? configured, out string note)
        {
            note = "";
            var c = (configured ?? "").Trim();
            if (c.Length > 0) return c;
            return SafeIo.Resolve(DefaultBase(), FallbackBase, out note);
        }

        /// <summary>Come <see cref="ResolveBase"/> ma senza creare nulla (per mostrare il percorso).</summary>
        public static string PeekBase(string? configured) { var c = (configured ?? "").Trim(); return c.Length > 0 ? c : SafeIo.Peek(DefaultBase()); }

        /// <summary>Nome di cartella/file sicuro su Windows e macOS: niente caratteri riservati, nomi di dispositivo, punti finali.</summary>
        public static string SafeName(string? s, int max = 60) => SafeIo.SafeName(s, max, "lavorazione");

        /// <summary>Crea «base/aaaa-mm-gg_nome» senza mai riusare una cartella esistente (aggiunge _2, _3…).</summary>
        public static string CreateFolder(string baseDir, string jobName, DateTime when)
        {
            SafeIo.EnsureDir(baseDir);
            var stem = when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "_" + SafeName(jobName);
            var path = Path.Combine(baseDir, stem);
            for (int i = 2; Directory.Exists(path) || File.Exists(path); i++) path = Path.Combine(baseDir, stem + "_" + i);
            return SafeIo.EnsureDir(path);
        }

        /// <summary>Percorso libero per un file nuovo: «nome.ext», poi «nome_2.ext»… (non sovrascrive mai; nome reso sicuro).</summary>
        public static string FreeFile(string folder, string stem, string ext) => SafeIo.FreeFile(folder, stem, ext);

        public static string ToJson(CableSession s) => JsonSerializer.Serialize(s, CableSessionJson.Default.CableSession);
        public static CableSession FromJson(string json)
        {
            var s = JsonSerializer.Deserialize(json, CableSessionJson.Default.CableSession) ?? throw new InvalidDataException("file di sessione vuoto");
            if (s.Format != CableSession.FormatId) throw new InvalidDataException("non è un file di sessione del Collaudo cavi/link");
            foreach (var e in s.Entries.Concat(s.Calibrations)) { e.Result?.Findings.RemoveAll(f => f == null); }
            foreach (var e in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e.Result);   // alpha16.10: «terminatore» → «server di test» nei testi salvati (solo in memoria)
            foreach (var e in s.Entries.Concat(s.Calibrations)) e.Reason = CableTestResult.FixLengthText(e.Reason ?? "");
            foreach (var e in s.Calibrations) e.IsCalibration = true;
            return s;
        }

        /// <summary>Scrittura atomica: file temporaneo nella stessa cartella e sostituzione (il file precedente resta in .bak).</summary>
        public static void WriteAtomic(string path, byte[] data) => SafeIo.WriteAtomic(path, data);

        /// <summary>Salva i quattro file della lavorazione nella sua cartella. Chiamato dopo ogni prova e a ogni esportazione.</summary>
        public static void Save(CableSession s, string stamp)
        {
            if (s.Folder.Length == 0) throw new InvalidOperationException("lavorazione senza cartella");
            SafeIo.EnsureDir(s.Folder);
            s.Updated = DateTime.Now;
            WriteAtomic(Path.Combine(s.Folder, JsonName), new UTF8Encoding(false).GetBytes(ToJson(s)));
            var bom = new UTF8Encoding(true);
            WriteAtomic(Path.Combine(s.Folder, SummaryCsv), bom.GetPreamble().Concat(bom.GetBytes(SummaryCsvText(s))).ToArray());
            WriteAtomic(Path.Combine(s.Folder, DetailCsv), bom.GetPreamble().Concat(bom.GetBytes(DetailCsvText(s))).ToArray());
            WriteAtomic(Path.Combine(s.Folder, SummaryTxt), bom.GetPreamble().Concat(bom.GetBytes(SummaryText(s, stamp))).ToArray());
        }

        /// <summary>Apre session.json (o il .bak se il principale è danneggiato) oppure, in mancanza, riepilogo.csv.</summary>
        public static CableSession Load(string path)
        {
            if (Directory.Exists(path)) path = File.Exists(Path.Combine(path, JsonName)) ? Path.Combine(path, JsonName) : Path.Combine(path, SummaryCsv);
            var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            CableSession s;
            if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) { s = ImportCsv(File.ReadAllText(path), Path.GetFileName(folder)); s.FromCsv = true; }
            else
            {
                try { s = FromJson(File.ReadAllText(path)); }
                catch when (File.Exists(path + ".bak")) { s = FromJson(File.ReadAllText(path + ".bak")); }
            }
            s.Folder = folder;
            return s;
        }

        static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        public static readonly string[] SummaryColumns = { "N.", "Cavo", "Presa / punto rete", "Ubicazione", "Categoria", "Scala Mbit/s", "Modalità", "Server di test", "Link Mbit/s", "Duplex", "TCP upload Mbit/s", "TCP download Mbit/s", "UDP persi %", "Jitter ms", "Ping ms", "Errori scheda", "Esito", "Data e ora", "Durata s", "Note",
            "Tipo", "Taratura", "Taratura upload Mbit/s", "Taratura download Mbit/s", "% taratura upload", "% taratura download", "Scheda di rete", "Driver", "Anomalie taratura", "Motivo esito", "Prove eseguite", "Ping a riposo ms", "Ping sotto carico ms", "Condizioni di misura",
            "TCP upload MB/s", "TCP download MB/s", "Taratura upload MB/s", "Taratura download MB/s", "Lunghezza m", "Modifiche" };   // alpha17: «Modifiche» in coda (elenco delle modifiche dopo la misura, vuoto se mai modificata)   // alpha16.10: «Lunghezza m» aggiunta in coda (colonne esistenti invariate)

        public static string SummaryCsvText(CableSession s)
        {
            var sb = new StringBuilder();
            sb.Append("# Soglie di conformità: ").Append(s.ThresholdsUsed().text).Append("\r\n");   // alpha16.7: riga di commento (saltata alla rilettura del CSV)
            sb.Append(string.Join(";", SummaryColumns)).Append("\r\n");
            int n = 0, tn = 0;
            foreach (var e in s.Calibrations.Concat(s.Entries))
            {
                var num = e.IsCalibration ? "T" + (++tn) : (++n).ToString(CultureInfo.InvariantCulture);
                var f = new[] { num, e.Name, e.Outlet, e.Location, e.CategoryText, e.ScaleMbps > 0 ? e.ScaleMbps.ToString(CultureInfo.InvariantCulture) : "", e.Mode, e.Terminator, e.LinkMbps > 0 ? e.LinkMbps.ToString(CultureInfo.InvariantCulture) : "",
                    e.Duplex, F(e.TcpUp), F(e.TcpDown), F(e.UdpLossPct, "0.000"), F(e.JitterMs, "0.000"), F(e.PingMs, "0.00"), e.Errors >= 0 ? e.Errors.ToString(CultureInfo.InvariantCulture) : "",
                    e.IsCalibration ? e.StatusFull : e.VerdictText, e.At.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture), F(e.DurationS, "0"), e.Notes,
                    e.IsCalibration ? "Taratura" : "Cavo", e.IsCalibration ? "" : s.CalibrationTag(e.CalibrationId), F(e.BaseUp), F(e.BaseDown), F(e.PctUpShown, "0"), F(e.PctDownShown, "0"), e.Nic, e.Driver, string.Join(" | ", e.Anomalies), e.Reason, e.Runs.ToString(CultureInfo.InvariantCulture), F(e.IdlePingMs, "0.00"), F(e.LoadPingMs, "0.00"), e.Conditions,
                    e.TcpUp >= 0 ? F(e.TcpUp / 8.0, "0.0") : "", e.TcpDown >= 0 ? F(e.TcpDown / 8.0, "0.0") : "", e.BaseUp > 0 ? F(e.BaseUp / 8.0, "0.0") : "", e.BaseDown > 0 ? F(e.BaseDown / 8.0, "0.0") : "",
                    (e.LengthM ?? e.Result?.Config.LengthM) is { } lm ? F(lm, "0.#") : "", e.Edited ? "modificata: " + string.Join(" | ", CableEntryEditor.Lines(e)) : "" };
                sb.Append(string.Join(";", f.Select(C))).Append("\r\n");
            }
            return ReportBranding.ApplyText(sb.ToString());
        }

        public static string DetailCsvText(CableSession s)
        {
            var sb = new StringBuilder();
            void L(params string[] f) => sb.Append(string.Join(";", f.Select(C))).Append("\r\n");
            L("Cavo / presa", "Serie", "Indice / tempo s", "Valore", "Unità");
            foreach (var e in s.Calibrations.Concat(s.Entries))
            {
                var r = e.Result; if (r == null) continue;
                foreach (var p in r.Phases.Where(p => p.Ran))
                    for (int i = 0; i < p.PerSecond.Count; i++) L(e.Name, p.Title, (i + 1).ToString(CultureInfo.InvariantCulture), F(p.PerSecond[i]), "Mbit/s");
                foreach (var (t, ms) in r.PingTimeline.ToList()) L(e.Name, "ping", F(t, "0.0"), ms < 0 ? "perso" : F(ms, "0.00"), "ms");
                foreach (var ls in r.LinkSamples.ToList()) L(e.Name, "link", F(ls.T, "0"), ls.Up ? (ls.SpeedMbps > 0 ? ls.SpeedMbps.ToString(CultureInfo.InvariantCulture) : "su") : "giù", "Mbit/s");
            }
            return ReportBranding.ApplyText(sb.ToString());
        }

        public static string SummaryText(CableSession s, string stamp)
        {
            var sb = new StringBuilder();
            sb.AppendLine("TEST CAVO / LINK — RIEPILOGO LAVORAZIONE");
            sb.AppendLine("Verifica prestazionale del collegamento fino a 1 Gbit/s.");
            sb.AppendLine();
            sb.AppendLine("Lavorazione : " + s.Title);
            if (s.Customer.Trim().Length > 0) sb.AppendLine("Cliente     : " + s.Customer.Trim());
            if (s.Site.Trim().Length > 0) sb.AppendLine("Sito        : " + s.Site.Trim());
            if (stamp.Length > 0) sb.AppendLine("Tecnico     : " + stamp);
            sb.AppendLine("Creata      : " + s.Created.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + " · aggiornata " + s.Updated.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture));
            sb.AppendLine("Totali      : " + s.TotalsText());
            sb.AppendLine();
            sb.AppendLine("TARATURA (cordone corto noto buono: tetto reale della catena host + scheda + server di test)");
            if (s.Calibrations.Count == 0) sb.AppendLine("  Nessuna taratura: throughput valutato con le soglie assolute (massimo pratico TCP).");
            foreach (var t in s.Calibrations)
            {
                sb.AppendLine($"  T{s.Calibrations.IndexOf(t) + 1}{(t == s.Calibration ? " (attiva)" : "")} · {t.At.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} · {t.StatusFull} · TCP ↓ {F(t.TcpDown, "0")} ↑ {F(t.TcpUp, "0")} · insieme {F(t.BidirMbps, "0")} Mbit/s (↓ {F(t.TcpDown / 8.0, "0.0")} ↑ {F(t.TcpUp / 8.0, "0.0")} MB/s) · link {(t.LinkMbps > 0 ? t.LinkMbps + " Mbit/s" : "n.d.")} · UDP persi {F(t.UdpLossPct, "0.00")}% · ping {F(t.PingMs, "0.00")} ms");
                if (t.Conditions.Length > 0) sb.AppendLine("     Condizioni: " + t.Conditions);
                if (t.Nic.Length > 0 || t.Driver.Length > 0) sb.AppendLine("     Scheda: " + t.Nic + (t.Driver.Length > 0 ? " · " + t.Driver : ""));
                foreach (var a in t.Anomalies) sb.AppendLine("     Anomalia: " + a);
            }
            sb.AppendLine($"  Esito dei cavi con taratura: Soglie di conformità usate: {s.ThresholdsUsed().text}. Il valore assoluto è sempre riportato. MB/s = Mbit/s ÷ 8 (1 MB/s = 8 Mbit/s: è la velocità con cui si copiano i file).");
            sb.AppendLine();
            string P(string t, int w) => t.Length > w ? t.Substring(0, w - 1) + "…" : t.PadRight(w);
            string R(string t, int w) => t.Length > w ? t.Substring(0, w) : t.PadLeft(w);
            sb.AppendLine(P("N.", 4) + P("Cavo / presa", 28) + P("Cat.", 9) + P("Modalità", 14) + R("Link", 6) + R("TCP↑", 8) + R("TCP↓", 8) + R("MB/s↑", 7) + R("MB/s↓", 7) + R("%tar↑", 7) + R("%tar↓", 7) + R("UDP %", 8) + R("Jit ms", 8) + R("Err", 6) + "  " + P("Esito", 22) + "Ora");
            sb.AppendLine(new string('-', 158));
            int n = 0;
            foreach (var e in s.Entries)
            {
                n++;
                sb.AppendLine(P(n.ToString(CultureInfo.InvariantCulture), 4) + P(e.Name, 28) + P(e.CategoryText, 9) + P(e.Mode, 14) + R(e.LinkMbps > 0 ? e.LinkMbps.ToString(CultureInfo.InvariantCulture) : "n.d.", 6)
                    + R(F(e.TcpUp, "0"), 8) + R(F(e.TcpDown, "0"), 8) + R(e.TcpUp >= 0 ? F(e.TcpUp / 8.0, "0.0") : "", 7) + R(e.TcpDown >= 0 ? F(e.TcpDown / 8.0, "0.0") : "", 7) + R(e.PctUp >= 0 ? F(e.PctUpShown, "0") + "%" : "—", 7) + R(e.PctDown >= 0 ? F(e.PctDownShown, "0") + "%" : "—", 7) + R(F(e.UdpLossPct, "0.00"), 8) + R(F(e.JitterMs, "0.00"), 8) + R(e.Errors >= 0 ? e.Errors.ToString(CultureInfo.InvariantCulture) : "", 6)
                    + "  " + P(e.VerdictText, 22) + e.At.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture));
            }
            sb.AppendLine();
            if (s.Entries.Any(x => x.Edited))
            {
                sb.AppendLine("MISURE MODIFICATE dopo la registrazione (i valori misurati non cambiano):");
                foreach (var x in s.Entries.Where(x => x.Edited)) { sb.AppendLine("  " + (s.Entries.IndexOf(x) + 1) + ". " + x.Name + " (modificata)"); foreach (var l in CableEntryEditor.Lines(x)) sb.AppendLine("     " + l); }
                sb.AppendLine();
            }
            var (conds, warns) = ConditionsSummary(s);
            if (conds.Count > 0) { sb.AppendLine("Condizioni di misura: " + string.Join(" | ", conds)); foreach (var w in warns) sb.AppendLine("  Avvertenza (informativa, non cambia l'esito) · " + w); sb.AppendLine(); }
            if (s.Log.Count > 0) { sb.AppendLine("Eventi:"); foreach (var l in s.Log) sb.AppendLine("  " + l); sb.AppendLine(); }
            sb.AppendLine("Esiti: CONFORME · DA VERIFICARE · NON CONFORME · PROVA NON VALIDA (scheda senza fili o virtuale: il cavo non è nel percorso, esclusa dai totali).");
            sb.AppendLine(Brand.ReportFooter);
            return ReportBranding.ApplyText(sb.ToString(), "", true);
        }

        /// <summary>Importazione di riserva da riepilogo.csv (solo valori di riepilogo).</summary>
        public static CableSession ImportCsv(string text, string folderName)
        {
            var lines = ParseCsv(ReportBranding.StripTextHeader(text.TrimStart('\uFEFF')));
            if (lines.Count == 0) throw new InvalidDataException("CSV vuoto");
            var head = lines[0].Select(h => h.Trim()).ToList();
            int Col1(string n) => head.FindIndex(h => h.Equals(n, StringComparison.OrdinalIgnoreCase));
            // alpha16.9: intestazioni «upload/download» (le vecchie lavorazioni usano «andata/ritorno»: si leggono entrambe)
            int Col(string n) { var i = Col1(n); return i >= 0 ? i : Col1(n.Replace("upload", "andata").Replace("download", "ritorno")); }
            if ((Col("Cavo / presa") < 0 && Col("Cavo") < 0) || Col("Esito") < 0) throw new InvalidDataException("non è un riepilogo del Collaudo cavi/link (colonne «Cavo / presa» ed «Esito» assenti)");
            var s = new CableSession { JobName = folderName.Length > 11 && folderName[4] == '-' && folderName[10] == '_' ? folderName.Substring(11) : folderName };
            double D(List<string> row, string n) { var i = Col(n); return i >= 0 && i < row.Count && double.TryParse(row[i].Trim(), NumberStyles.Float, It, out var v) ? v : -1; }
            string S(List<string> row, string n) { var i = Col(n); return i >= 0 && i < row.Count ? row[i].Trim() : ""; }
            foreach (var row in lines.Skip(1))
            {
                if (row.All(x => x.Trim().Length == 0)) continue;
                var e = new CableSessionEntry { Name = S(row, "Cavo").Length > 0 ? S(row, "Cavo") : S(row, "Cavo / presa"), Outlet = S(row, "Presa / punto rete"), Location = S(row, "Ubicazione"), Mode = S(row, "Modalità"), Terminator = S(row, "Server di test"), Duplex = S(row, "Duplex"), Notes = S(row, "Note") };
                var cat = S(row, "Categoria"); for (int i = 0; i <= (int)CableCategory.NonIndicata; i++) if (CableEvaluator.CategoryName((CableCategory)i) == cat) e.Category = (CableCategory)i;
                e.LinkMbps = (long)Math.Max(0, D(row, "Link Mbit/s")); e.ScaleMbps = (int)Math.Max(0, D(row, "Scala Mbit/s")); e.TcpUp = D(row, "TCP upload Mbit/s"); e.TcpDown = D(row, "TCP download Mbit/s");
                e.UdpLossPct = D(row, "UDP persi %"); e.JitterMs = D(row, "Jitter ms"); e.PingMs = D(row, "Ping ms"); e.Errors = (long)D(row, "Errori scheda"); e.DurationS = Math.Max(0, D(row, "Durata s"));
                var v = S(row, "Esito"); e.Verdict = Enum.GetValues<CableVerdict>().FirstOrDefault(x => CableEvaluator.VerdictText(x) == v, CableVerdict.DaVerificare);
                if (DateTime.TryParseExact(S(row, "Data e ora"), "dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) e.At = at;
                e.BaseUp = D(row, "Taratura upload Mbit/s"); e.BaseDown = D(row, "Taratura download Mbit/s");
                { var lt = S(row, "Lunghezza m").Replace(',', '.'); if (lt.Length > 0 && double.TryParse(lt, NumberStyles.Float, CultureInfo.InvariantCulture, out var lmv) && lmv >= 0) e.LengthM = lmv; }   // alpha16.10 e.Nic = S(row, "Scheda di rete"); e.Driver = S(row, "Driver"); e.Reason = S(row, "Motivo esito"); if (int.TryParse(S(row, "Prove eseguite"), out var runs) && runs > 0) e.Runs = runs;
                if (S(row, "Tipo").Equals("Taratura", StringComparison.OrdinalIgnoreCase))
                {
                    e.IsCalibration = true; e.Anomalies = S(row, "Anomalie taratura").Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    if (v == "TARATURA NON VALIDA") e.Verdict = CableVerdict.NonValida; else if (v == "TARATURA INCOMPLETA") e.Interrupted = true;
                    s.Calibrations.Add(e);
                }
                else
                {
                    var tag = S(row, "Taratura");
                    if (tag.StartsWith("T") && int.TryParse(tag.Substring(1), out var ti) && ti >= 1 && ti <= s.Calibrations.Count) e.CalibrationId = s.Calibrations[ti - 1].Id;
                    s.Entries.Add(e);
                }
            }
            if (s.Calibrations.Count > 0) s.CalibrationId = s.Calibrations.Last().Id;
            if (s.Entries.Count > 0) { s.Created = s.Entries.Min(e => e.At); s.Updated = s.Entries.Max(e => e.At); }
            return s;
        }

        internal static List<List<string>> ParseCsv(string text)
        {
            var rows = new List<List<string>>(); var row = new List<string>(); var cell = new StringBuilder(); bool q = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (q) { if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else q = false; } else cell.Append(ch); }
                else if (ch == '"') q = true;
                else if (ch == ';') { row.Add(cell.ToString()); cell.Clear(); }
                else if (ch == '\n') { row.Add(cell.ToString().TrimEnd('\r')); cell.Clear(); rows.Add(row); row = new List<string>(); }
                else cell.Append(ch);
            }
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
            return rows;
        }
    }

    /// <summary>Confronto fra due lavorazioni per nome del cavo/presa (maiuscole e spazi ignorati).</summary>
    public sealed class CableCompareRow
    {
        public string Name = ""; public CableSessionEntry? A, B;
        public static double Delta(double a, double b) => a < 0 || b < 0 ? double.NaN : b - a;
        public double DTcpUp => A == null || B == null ? double.NaN : Delta(A.TcpUp, B.TcpUp);
        public double DTcpDown => A == null || B == null ? double.NaN : Delta(A.TcpDown, B.TcpDown);
        public double DLoss => A == null || B == null ? double.NaN : Delta(A.UdpLossPct, B.UdpLossPct);
        public double DJitter => A == null || B == null ? double.NaN : Delta(A.JitterMs, B.JitterMs);
        public double DErrors => A == null || B == null ? double.NaN : Delta(A.Errors, B.Errors);
        public bool VerdictChanged => A != null && B != null && A.Verdict != B.Verdict;
        /// <summary>Le due prove usano basi di taratura diverse (oltre il 5%) o una sola ha la taratura.</summary>
        public bool BaselineDiffers => A != null && B != null && CableCompare.DifferentBase(A.BaseUp, A.BaseDown, B.BaseUp, B.BaseDown);
        public double DPctDown => A == null || B == null ? double.NaN : Delta(A.PctDownShown, B.PctDownShown);
        public string Note => (A == null ? "solo nella seconda" : B == null ? "solo nella prima" : VerdictChanged ? (B.Verdict == CableVerdict.NonValida || A.Verdict == CableVerdict.NonValida ? "esito cambiato (una prova non valida)" : B.Verdict < A.Verdict ? "esito migliorato" : "esito peggiorato") : "esito invariato") + (BaselineDiffers ? " · ⚠ tarature diverse" : "");
    }

    public static class CableCompare
    {
        public static bool DifferentBase(double au, double ad, double bu, double bd)
        {
            bool ha = au > 0 || ad > 0, hb = bu > 0 || bd > 0;
            if (ha != hb) return true;
            if (!ha) return false;
            static bool Diff(double x, double y) => x > 0 && y > 0 && Math.Abs(x - y) / Math.Max(x, y) > 0.05;
            return Diff(au, bu) || Diff(ad, bd);
        }

        /// <summary>Avviso per lavorazioni con basi di taratura diverse (vuoto se uguali o entrambe senza taratura).</summary>
        public static string BaselineNote(CableSession a, CableSession b)
        {
            var ta = a.Calibration; var tb = b.Calibration;
            if (ta == null && tb == null) return "";
            if (ta != null && tb != null && !DifferentBase(ta.TcpUp, ta.TcpDown, tb.TcpUp, tb.TcpDown)) return "";
            string T(CableSession s, CableSessionEntry? t) => t == null ? "nessuna taratura (soglie assolute)" : $"↓ {V(t.TcpDown, "0")} · ↑ {V(t.TcpUp, "0")} Mbit/s" + (t.Nic.Length > 0 ? " · " + t.Nic : "");
            return $"⚠ Lavorazioni con tarature diverse — 1: {T(a, ta)}; 2: {T(b, tb)}. I valori assoluti risentono della catena di misura: confrontare anche le % di taratura.";
        }

        public static string Key(string n) => System.Text.RegularExpressions.Regex.Replace((n ?? "").Trim().ToLowerInvariant(), @"\s+", " ");

        public static List<CableCompareRow> Compare(CableSession a, CableSession b)
        {
            var rows = new List<CableCompareRow>(); var map = new Dictionary<string, CableCompareRow>();
            foreach (var e in a.Entries) { var k = Key(e.Name); if (!map.TryGetValue(k, out var r)) { r = new CableCompareRow { Name = e.Name }; map[k] = r; rows.Add(r); } r.A = e; }
            foreach (var e in b.Entries) { var k = Key(e.Name); if (!map.TryGetValue(k, out var r)) { r = new CableCompareRow { Name = e.Name }; map[k] = r; rows.Add(r); } r.B = e; }
            return rows;
        }

        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public static string V(double v, string f = "0.0") => v < 0 || double.IsNaN(v) ? "" : v.ToString(f, It);
        public static string D(double v, string f = "0.0") => double.IsNaN(v) ? "" : (v > 0 ? "+" : "") + v.ToString(f, It);
        public static readonly string[] Columns = { "Cavo / presa", "Esito 1", "Esito 2", "TCP↑ 1", "TCP↑ 2", "Δ TCP↑", "TCP↓ 1", "TCP↓ 2", "Δ TCP↓", "UDP % 1", "UDP % 2", "Δ UDP %", "Δ jitter ms", "Δ errori", "% tar.↓ 1", "% tar.↓ 2", "Nota" };
        public static List<string> Cells(CableCompareRow r) => new List<string>
        {
            r.Name, r.A?.VerdictText ?? "—", r.B?.VerdictText ?? "—",
            V(r.A?.TcpUp ?? -1), V(r.B?.TcpUp ?? -1), D(r.DTcpUp), V(r.A?.TcpDown ?? -1), V(r.B?.TcpDown ?? -1), D(r.DTcpDown),
            V(r.A?.UdpLossPct ?? -1, "0.000"), V(r.B?.UdpLossPct ?? -1, "0.000"), D(r.DLoss, "0.000"), D(r.DJitter, "0.000"), D(r.DErrors, "0"), V(r.A?.PctDownShown ?? -1, "0"), V(r.B?.PctDownShown ?? -1, "0"), r.Note
        };

        public static string Csv(CableSession a, CableSession b, List<CableCompareRow> rows)
        {
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder();
            sb.Append(C("Confronto lavorazioni")).Append(';').Append(C("1: " + a.Title + " (" + a.Created.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) + ")")).Append(';').Append(C("2: " + b.Title + " (" + b.Created.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) + ")")).Append("\r\n");
            var bn = BaselineNote(a, b); if (bn.Length > 0) sb.Append(C(bn)).Append("\r\n");
            sb.Append(string.Join(";", Columns.Select(C))).Append("\r\n");
            foreach (var r in rows) sb.Append(string.Join(";", Cells(r).Select(C))).Append("\r\n");
            return ReportBranding.ApplyText(sb.ToString());
        }
    }
}
