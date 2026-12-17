// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    /// <summary>alpha16.5: taratura valida salvata nell'archivio globale (dati dell'app, sopravvive alla chiusura del programma) per riusarla in altre lavorazioni
    /// con la stessa scheda di rete, lo stesso driver e lo stesso server di test, entro un numero di giorni.</summary>
    [DataContract]
    public sealed class CableCalRecord
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this);
        [DataMember(Order = 1)] public string Id { get; set; } = "";
        [DataMember(Order = 2)] public string SessionId { get; set; } = "";
        [DataMember(Order = 3)] public string JobName { get; set; } = "";
        /// <summary>Data e ora della taratura originale (ISO 8601, ora locale).</summary>
        [DataMember(Order = 4)] public string At { get; set; } = "";
        [DataMember(Order = 5)] public string Nic { get; set; } = "";
        [DataMember(Order = 6)] public string NicMac { get; set; } = "";
        [DataMember(Order = 7)] public string Driver { get; set; } = "";
        [DataMember(Order = 8)] public string TermProfile { get; set; } = "";
        [DataMember(Order = 9)] public string TermId { get; set; } = "";
        [DataMember(Order = 10)] public string TermHostKey { get; set; } = "";
        [DataMember(Order = 11)] public string TermModel { get; set; } = "";
        [DataMember(Order = 12)] public string Terminator { get; set; } = "";
        [DataMember(Order = 13)] public string Host { get; set; } = "";
        [DataMember(Order = 14)] public double TcpUp { get; set; } = -1;
        [DataMember(Order = 15)] public double TcpDown { get; set; } = -1;
        [DataMember(Order = 16)] public double BidirUp { get; set; } = -1;
        [DataMember(Order = 17)] public double BidirDown { get; set; } = -1;
        [DataMember(Order = 18)] public double BidirMbps { get; set; } = -1;
        [DataMember(Order = 19)] public double UdpLossPct { get; set; } = -1;
        [DataMember(Order = 20)] public double JitterMs { get; set; } = -1;
        [DataMember(Order = 21)] public double IdlePingMs { get; set; } = -1;
        [DataMember(Order = 22)] public double LoadPingMs { get; set; } = -1;
        [DataMember(Order = 23)] public long LinkMbps { get; set; }
        [DataMember(Order = 24)] public int Scale { get; set; }
        /// <summary>alpha16.7: alimentazione della taratura («ac», «battery», vuoto = non nota), carica e profilo energetico.</summary>
        [DataMember(Order = 25)] public string PowerSource { get; set; } = "";
        [DataMember(Order = 26)] public int BatteryPct { get; set; } = -1;
        [DataMember(Order = 27)] public string PowerPlan { get; set; } = "";
        /// <summary>alpha16.8: modalità energetica usata durante la taratura, stato del Wi-Fi, risparmio batteria.</summary>
        [DataMember(Order = 28)] public string PerfMode { get; set; } = "";
        [DataMember(Order = 29)] public string WifiState { get; set; } = "";
        [DataMember(Order = 30)] public bool BatterySaver { get; set; }
        /// <summary>alpha16.9: modalità cambiata dal programma per le massime prestazioni («» = non cambiata).</summary>
        [DataMember(Order = 31)] public string PerfFrom { get; set; } = "";

        public DateTime When => DateTime.TryParse(At, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.MinValue;
        public override string ToString() => $"{When.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)} · {Nic} · ↓ {CableCompare.V(TcpDown, "0")} ↑ {CableCompare.V(TcpUp, "0")} Mbit/s";
    }

    /// <summary>Identità di chi esegue la prova: scheda di rete, driver, server di test.</summary>
    public sealed class CalKey
    {
        public string Nic = "", NicDesc = "", NicMac = "", Driver = "", TermProfile = "", TermId = "", TermHostKey = "", TermModel = "";
        /// <summary>alpha16.7: alimentazione attuale («ac»/«battery»/vuoto).</summary>
        public string PowerSource = "";
        /// <summary>Come è stato riconosciuto il server di test (per l'interfaccia): «seriale», «chiave host», «solo profilo e modello».</summary>
        public string TermBasis => TermId.Length > 0 ? "seriale/identità " + (TermId.Length > 24 ? TermId.Substring(0, 24) + "…" : TermId) : TermHostKey.Length > 0 ? "chiave host SSH" : "solo profilo e modello (seriale non noto)";
    }

    public sealed class CalMatch
    {
        public CableCalRecord? Record;
        /// <summary>true se la taratura si può riusare così com'è (tutto uguale e non scaduta).</summary>
        public bool Ok;
        /// <summary>Se non riusabile: motivo («scheda di rete diversa», «driver diverso», «server di test diverso», «scaduta: 41 giorni»); vuoto se non c'è nessuna taratura salvata.</summary>
        public string Why = "";
        public int DaysOld, DaysLeft;
        /// <summary>alpha16.7: la taratura trovata è di un'altra condizione di alimentazione (usata solo perché manca quella giusta).</summary>
        public bool PowerMismatch;
    }

    public static class CableText
    {
        private static readonly System.Text.RegularExpressions.Regex LenRx = new System.Text.RegularExpressions.Regex(@"^\s*(\d+(?:[.,]\d+)?)\s*(m|mt|metri|metro)\.?\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        /// <summary>«10 metri», «12,5 m»: una lunghezza scritta nel campo della presa.</summary>
        public static bool LengthLike(string? t) => t != null && LenRx.IsMatch(t);
        public static (string value, string text)? ParseLength(string? t) { var m = t == null ? null : LenRx.Match(t); return m != null && m.Success ? (m.Groups[1].Value, m.Value.Trim()) : null; }
    }

    public static class CableCalibrations
    {
        public const int DefaultMaxDays = 30, MaxRecords = 30;

        public static CableCalRecord From(CableSessionEntry e, CableSession s) => new CableCalRecord
        {
            Id = e.Id, SessionId = s.Id, JobName = s.Title, At = e.At.ToString("o", CultureInfo.InvariantCulture),
            Nic = e.Nic, NicMac = e.NicMac, Driver = e.Driver, TermProfile = e.TermProfile, TermId = e.TermId, TermHostKey = e.TermHostKey, TermModel = e.Model, Terminator = e.Terminator,
            TcpUp = e.TcpUp, TcpDown = e.TcpDown, BidirUp = e.BidirUpMbps, BidirDown = e.BidirDownMbps, BidirMbps = e.BidirMbps, UdpLossPct = e.UdpLossPct, JitterMs = e.JitterMs,
            IdlePingMs = e.IdlePingMs, LoadPingMs = e.LoadPingMs, LinkMbps = e.LinkMbps, Scale = e.ScaleMbps, PowerSource = e.PowerSource, BatteryPct = e.BatteryPct, PowerPlan = e.PowerPlan, PerfMode = e.PerfMode, PerfFrom = e.PerfFrom, WifiState = e.WifiState, BatterySaver = e.BatterySaver,
        };

        /// <summary>Riga di taratura per la lavorazione corrente, marcata come riusata (data originale e lavorazione di origine).</summary>
        public static CableSessionEntry ToEntry(CableCalRecord r, DateTime now, string how = "riusata")
        {
            var when = r.When;
            var e = new CableSessionEntry
            {
                IsCalibration = true, Verdict = CableVerdict.Conforme, At = when, Mode = "iperf3", Terminator = r.Terminator, Model = r.TermModel,
                Nic = r.Nic, NicMac = r.NicMac, Driver = r.Driver, TermProfile = r.TermProfile, TermId = r.TermId, TermHostKey = r.TermHostKey,
                TcpUp = r.TcpUp, TcpDown = r.TcpDown, BidirUpMbps = r.BidirUp, BidirDownMbps = r.BidirDown, BidirMbps = r.BidirMbps, UdpLossPct = r.UdpLossPct, JitterMs = r.JitterMs,
                IdlePingMs = r.IdlePingMs, LoadPingMs = r.LoadPingMs, LinkMbps = r.LinkMbps, ScaleMbps = r.Scale, PowerSource = r.PowerSource, BatteryPct = r.BatteryPct, PowerPlan = r.PowerPlan, PerfMode = r.PerfMode, PerfFrom = r.PerfFrom, WifiState = r.WifiState, BatterySaver = r.BatterySaver,
                ReusedFromJob = r.JobName.Length > 0 ? r.JobName : "lavorazione senza nome", ReusedFromSession = r.SessionId, ReusedFromDate = when, ReusedAt = now,
                Category = CableCategory.Cat6,
            };
            var txt = $"{how} da «{e.ReusedFromJob}» del {when.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
            e.Name = "Taratura " + txt; e.Outlet = how; e.Notes = "Taratura " + txt + " (non rifatta in questa lavorazione).";
            e.Reason = e.Notes;
            return e;
        }

        /// <summary>Chiave di confronto: se entrambe le schede hanno il MAC si confronta quello, altrimenti la descrizione (modello) della scheda.</summary>
        private static string? NicWhy(CableCalRecord r, CalKey k)
        {
            if (r.NicMac.Length > 0 && k.NicMac.Length > 0) return string.Equals(r.NicMac, k.NicMac, StringComparison.OrdinalIgnoreCase) ? null : "scheda di rete diversa (indirizzo MAC)";
            var a = r.Nic.Trim(); var b = (k.NicDesc.Length > 0 ? k.NicDesc : k.Nic).Trim();
            return a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ? null : "scheda di rete diversa";
        }
        private static string? DriverWhy(CableCalRecord r, CalKey k) => string.Equals(r.Driver.Trim(), k.Driver.Trim(), StringComparison.OrdinalIgnoreCase) ? null : "driver diverso";
        private static string? TermWhy(CableCalRecord r, CalKey k)
        {
            if (!string.Equals(r.TermProfile, k.TermProfile, StringComparison.OrdinalIgnoreCase)) return "profilo del server di test diverso";
            if (r.TermId.Length > 0 && k.TermId.Length > 0) return string.Equals(r.TermId, k.TermId, StringComparison.OrdinalIgnoreCase) ? null : "Server di test diverso (seriale)";
            if (r.TermHostKey.Length > 0 && k.TermHostKey.Length > 0) return string.Equals(r.TermHostKey, k.TermHostKey, StringComparison.Ordinal) ? null : "Server di test diverso (chiave host SSH)";
            return string.Equals(r.TermModel.Trim(), k.TermModel.Trim(), StringComparison.OrdinalIgnoreCase) ? null : "modello del server di test diverso";
        }

        /// <summary>La taratura più recente riusabile con questa scheda, driver e server di test, non più vecchia di <paramref name="maxDays"/> giorni; altrimenti il motivo per cui non lo è.</summary>
        public static CalMatch Find(IEnumerable<CableCalRecord> store, CalKey k, DateTime now, int maxDays)
        {
            if (maxDays <= 0) maxDays = DefaultMaxDays;
            var list = store.OrderByDescending(x => x.When).ToList();
            var m = new CalMatch();
            if (list.Count == 0) return m;
            CableCalRecord? exact = null, unknown = null, other = null; string firstWhy = ""; int dExact = 0, dUnk = 0, dOther = 0;
            foreach (var r in list)
            {
                var why = NicWhy(r, k) ?? DriverWhy(r, k) ?? TermWhy(r, k);
                if (why != null) { if (firstWhy.Length == 0) { firstWhy = why; m.Record = r; } continue; }
                var days = (int)Math.Floor((now - r.When).TotalDays);
                if (days > maxDays) { if (exact == null && unknown == null && other == null && firstWhy.Length == 0) { m.Record = r; m.DaysOld = days; firstWhy = $"scaduta: {days} giorni (massimo {maxDays})"; } continue; }
                // alpha16.7: stessa alimentazione (alimentatore/batteria) > alimentazione non nota > altra alimentazione; a parità la più recente
                if (!PowerConditions.Known(k.PowerSource) || r.PowerSource == k.PowerSource) { if (exact == null) { exact = r; dExact = days; } }
                else if (!PowerConditions.Known(r.PowerSource)) { if (unknown == null) { unknown = r; dUnk = days; } }
                else if (other == null) { other = r; dOther = days; }
            }
            var best = exact ?? unknown ?? other; var bd = exact != null ? dExact : unknown != null ? dUnk : dOther;
            if (best != null) { m.Record = best; m.DaysOld = Math.Max(0, bd); m.Ok = true; m.DaysLeft = Math.Max(0, maxDays - m.DaysOld); m.Why = ""; m.PowerMismatch = best == other && exact == null && unknown == null; }
            else m.Why = firstWhy.Length > 0 ? firstWhy : "nessuna taratura salvata per questa configurazione";
            return m;
        }

        public static void Add(List<CableCalRecord> store, CableCalRecord r)
        {
            store.RemoveAll(x => x.Id == r.Id);
            store.Insert(0, r);
            store.Sort((a, b) => b.When.CompareTo(a.When));
            while (store.Count > MaxRecords) store.RemoveAt(store.Count - 1);
        }
    
        /// <summary>alpha16.8: taratura più recente valida senza vincolo di scheda/server di test (Sessione prese quando la catena di misura non è ancora nota), con preferenza per l'alimentazione attuale.</summary>
        public static CalMatch FindAny(IEnumerable<CableCalRecord> store, string power, DateTime now, int maxDays)
        {
            if (maxDays <= 0) maxDays = DefaultMaxDays;
            var list = store.Where(r => (now - r.When).TotalDays <= maxDays).OrderByDescending(r => r.When).ToList();
            var m = new CalMatch();
            if (list.Count == 0) { m.Why = "nessuna taratura salvata"; return m; }
            var exact = list.FirstOrDefault(r => !PowerConditions.Known(power) || r.PowerSource == power);
            var unk = list.FirstOrDefault(r => !PowerConditions.Known(r.PowerSource));
            var best = exact ?? unk ?? list[0];
            m.Record = best; m.Ok = true; m.DaysOld = Math.Max(0, (int)Math.Floor((now - best.When).TotalDays)); m.DaysLeft = Math.Max(0, maxDays - m.DaysOld);
            m.PowerMismatch = best != exact && best != unk;
            return m;
        }
}
}
