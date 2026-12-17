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
    /// <summary>Un risultato dello speed test nello storico locale (Internet o LAN).</summary>
    public sealed class SpeedHistoryEntry
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 12);
        public DateTime At = DateTime.Now;
        /// <summary>«Internet» o «LAN».</summary>
        public string Kind = "Internet";
        public string Engine = "", Server = "", Isp = "", PublicIp = "", Adapter = "", Label = "", Location = "", Notes = "";
        public double PingMs = -1, JitterMs = -1, DownMbps = -1, UpMbps = -1;
        public int Streams;
        public string AppVersion = "";

        public static SpeedHistoryEntry FromInternet(SpeedResult r, string adapter, string label, string location)
        {
            var e = new SpeedHistoryEntry { At = r.Started, Kind = "Internet", Engine = r.Engine, Server = r.Server, Adapter = adapter, Label = label, Location = location,
                PingMs = r.PingMedianMs, JitterMs = r.JitterMs, DownMbps = r.DownMbps, UpMbps = r.UpMbps, Streams = r.Streams };
            var ci = r.ClientInfo ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(ci, @"(\d{1,3}(?:\.\d{1,3}){3}|[0-9a-fA-F:]{6,}:[0-9a-fA-F:]+)");
            if (m.Success) e.PublicIp = m.Value;
            var isp = System.Text.RegularExpressions.Regex.Match(ci, @"(?:ISP|provider|isp)[:\s]+(.+)$");
            if (isp.Success) e.Isp = isp.Groups[1].Value.Trim();
            else if (ci.Contains(" - ")) e.Isp = ci.Substring(ci.IndexOf(" - ", StringComparison.Ordinal) + 3).Trim();
            return e;
        }

        public static SpeedHistoryEntry FromLan(LanResult r, string adapter, string label, string location)
        {
            var e = new SpeedHistoryEntry { At = r.Started, Kind = "LAN", Engine = r.Request.Udp ? "NKLAN1 UDP" : "NKLAN1 TCP", Server = r.Server, Adapter = adapter, Label = label, Location = location, Streams = r.Request.Streams };
            if (r.Request.Reverse) e.DownMbps = r.Mbps; else e.UpMbps = r.Mbps;
            if (r.Request.Udp) e.JitterMs = r.JitterMs;
            return e;
        }
    }

    public sealed class SpeedHistory
    {
        public const string FormatId = "iSINAPSi-networKING/storico-speedtest";
        public string Format = FormatId;
        public int Schema = 1;
        public List<SpeedHistoryEntry> Entries = new List<SpeedHistoryEntry>();
    }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
    [JsonSerializable(typeof(SpeedHistory))]
    internal partial class SpeedHistoryJson : JsonSerializerContext { }

    /// <summary>
    /// Storico locale e privato dei risultati dello speed test: speedtest-storico.json (completo) e speedtest-storico.csv (UTF-8 con
    /// BOM, separatore «;») nella cartella scelta (predefinita: «Storico» nella cartella dati, accanto all'exe se portable).
    /// Nessun invio a servizi esterni. Filtri, ordinamento, confronto e importazione (JSON o CSV, senza duplicati).
    /// </summary>
    public static class SpeedHistoryStore
    {
        public const string JsonName = "speedtest-storico.json", CsvName = "speedtest-storico.csv";
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

        public static string ToJson(SpeedHistory h) => JsonSerializer.Serialize(h, SpeedHistoryJson.Default.SpeedHistory);
        public static SpeedHistory FromJson(string json)
        {
            var h = JsonSerializer.Deserialize(json, SpeedHistoryJson.Default.SpeedHistory) ?? throw new InvalidDataException("storico vuoto");
            if (h.Format != SpeedHistory.FormatId) throw new InvalidDataException("non è uno storico speed test di networKING");
            h.Entries ??= new List<SpeedHistoryEntry>();
            return h;
        }

        public static SpeedHistory Load(string folder)
        {
            var p = Path.Combine(folder, JsonName);
            if (!File.Exists(p)) { var c = Path.Combine(folder, CsvName); return File.Exists(c) ? ImportCsv(File.ReadAllText(c)) : new SpeedHistory(); }
            try { return FromJson(File.ReadAllText(p)); }
            catch when (File.Exists(p + ".bak")) { return FromJson(File.ReadAllText(p + ".bak")); }
        }

        public static void Save(SpeedHistory h, string folder)
        {
            ISinapsiNetworking.Core.SafeIo.EnsureDir(folder);
            h.Entries = h.Entries.OrderBy(e => e.At).ToList();
            CableSessionStore.WriteAtomic(Path.Combine(folder, JsonName), new UTF8Encoding(false).GetBytes(ToJson(h)));
            var bom = new UTF8Encoding(true);
            CableSessionStore.WriteAtomic(Path.Combine(folder, CsvName), bom.GetPreamble().Concat(bom.GetBytes(Csv(h.Entries))).ToArray());
        }

        public static readonly string[] Columns = { "Data e ora", "Tipo", "Motore", "Server", "ISP", "IP pubblico", "Scheda", "Ping ms", "Jitter ms", "Download Mbit/s", "Upload Mbit/s", "Flussi", "Etichetta", "Luogo", "Note", "Id" };
        static string C(string s) => (s ?? "").IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s ?? "";
        static string F(double v, string f = "0.00") => v < 0 || double.IsNaN(v) ? "" : v.ToString(f, It);

        public static string Csv(IEnumerable<SpeedHistoryEntry> es)
        {
            var sb = new StringBuilder();
            sb.Append(string.Join(";", Columns)).Append("\r\n");
            foreach (var e in es)
                sb.Append(string.Join(";", new[] { e.At.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture), e.Kind, e.Engine, e.Server, e.Isp, e.PublicIp, e.Adapter,
                    F(e.PingMs, "0.0"), F(e.JitterMs, "0.00"), F(e.DownMbps), F(e.UpMbps), e.Streams.ToString(CultureInfo.InvariantCulture), e.Label, e.Location, e.Notes, e.Id }.Select(C))).Append("\r\n");
            return ReportBranding.ApplyText(sb.ToString());
        }

        public static SpeedHistory ImportCsv(string text)
        {
            var rows = CableSessionStore.ParseCsv(ReportBranding.StripTextHeader(text.TrimStart('\uFEFF')));
            if (rows.Count == 0) throw new InvalidDataException("CSV vuoto");
            var head = rows[0].Select(x => x.Trim()).ToList();
            int Col(string n) => head.FindIndex(h => h.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (Col("Download Mbit/s") < 0 || Col("Data e ora") < 0) throw new InvalidDataException("non è uno storico speed test (colonne «Data e ora» e «Download Mbit/s» assenti)");
            string S(List<string> r, string n) { var i = Col(n); return i >= 0 && i < r.Count ? r[i].Trim() : ""; }
            double D(List<string> r, string n) => double.TryParse(S(r, n), NumberStyles.Float, It, out var v) ? v : -1;
            var h = new SpeedHistory();
            foreach (var r in rows.Skip(1))
            {
                if (r.All(x => x.Trim().Length == 0)) continue;
                var e = new SpeedHistoryEntry { Kind = S(r, "Tipo"), Engine = S(r, "Motore"), Server = S(r, "Server"), Isp = S(r, "ISP"), PublicIp = S(r, "IP pubblico"), Adapter = S(r, "Scheda"),
                    PingMs = D(r, "Ping ms"), JitterMs = D(r, "Jitter ms"), DownMbps = D(r, "Download Mbit/s"), UpMbps = D(r, "Upload Mbit/s"), Label = S(r, "Etichetta"), Location = S(r, "Luogo"), Notes = S(r, "Note") };
                int.TryParse(S(r, "Flussi"), out e.Streams);
                if (DateTime.TryParseExact(S(r, "Data e ora"), "dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)) e.At = at;
                var id = S(r, "Id"); if (id.Length > 0) e.Id = id;
                h.Entries.Add(e);
            }
            return h;
        }

        /// <summary>Importa (JSON o CSV) e unisce senza duplicati (stesso Id, oppure stessa data/ora e stessi valori). Restituisce quanti aggiunti.</summary>
        public static int Merge(SpeedHistory into, SpeedHistory from)
        {
            int n = 0;
            foreach (var e in from.Entries)
            {
                bool dup = into.Entries.Any(x => x.Id == e.Id || (x.At == e.At && Math.Abs(x.DownMbps - e.DownMbps) < 0.005 && Math.Abs(x.UpMbps - e.UpMbps) < 0.005 && x.Server == e.Server));
                if (!dup) { into.Entries.Add(e); n++; }
            }
            into.Entries = into.Entries.OrderBy(e => e.At).ToList();
            return n;
        }

        public static SpeedHistory ImportFile(string path) =>
            path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? ImportCsv(File.ReadAllText(path)) : FromJson(File.ReadAllText(path));

        /// <summary>Filtro: testo libero (server, ISP, scheda, etichetta, luogo, note), tipo («» = tutti), intervallo di date.</summary>
        public static List<SpeedHistoryEntry> Filter(IEnumerable<SpeedHistoryEntry> es, string text, string kind, DateTime? from, DateTime? to)
        {
            var t = (text ?? "").Trim().ToLowerInvariant();
            return es.Where(e => (kind.Length == 0 || e.Kind == kind)
                && (from == null || e.At >= from.Value) && (to == null || e.At < to.Value.Date.AddDays(1))
                && (t.Length == 0 || string.Join(" ", e.Server, e.Isp, e.Adapter, e.Label, e.Location, e.Notes, e.Engine, e.PublicIp).ToLowerInvariant().Contains(t))).ToList();
        }

        public static readonly string[] SortKeys = { "Data", "Download", "Upload", "Ping", "Jitter", "Server", "Etichetta" };
        public static List<SpeedHistoryEntry> Sort(IEnumerable<SpeedHistoryEntry> es, string key, bool desc)
        {
            IOrderedEnumerable<SpeedHistoryEntry> o = key switch
            {
                "Download" => es.OrderBy(e => e.DownMbps), "Upload" => es.OrderBy(e => e.UpMbps), "Ping" => es.OrderBy(e => e.PingMs < 0 ? double.MaxValue : e.PingMs),
                "Jitter" => es.OrderBy(e => e.JitterMs < 0 ? double.MaxValue : e.JitterMs), "Server" => es.OrderBy(e => e.Server, StringComparer.OrdinalIgnoreCase),
                "Etichetta" => es.OrderBy(e => e.Label, StringComparer.OrdinalIgnoreCase), _ => es.OrderBy(e => e.At),
            };
            var l = o.ThenBy(e => e.At).ToList();
            if (desc) l.Reverse();
            return l;
        }

        /// <summary>Confronto di due o più risultati: differenze rispetto al primo (il più vecchio).</summary>
        public static List<(SpeedHistoryEntry e, double dDown, double dUp, double dPing, double dJitter)> Compare(IEnumerable<SpeedHistoryEntry> sel)
        {
            var l = sel.OrderBy(e => e.At).ToList();
            if (l.Count == 0) return new List<(SpeedHistoryEntry, double, double, double, double)>();
            var b = l[0];
            double Dl(double a, double x) => a < 0 || x < 0 ? double.NaN : x - a;
            return l.Select(e => (e, Dl(b.DownMbps, e.DownMbps), Dl(b.UpMbps, e.UpMbps), Dl(b.PingMs, e.PingMs), Dl(b.JitterMs, e.JitterMs))).ToList();
        }

        public static (double down, double up, double ping) Averages(IEnumerable<SpeedHistoryEntry> es)
        {
            var l = es.ToList();
            double A(Func<SpeedHistoryEntry, double> f) { var v = l.Select(f).Where(x => x >= 0).ToList(); return v.Count > 0 ? v.Average() : -1; }
            return (A(e => e.DownMbps), A(e => e.UpMbps), A(e => e.PingMs));
        }
    }
}
