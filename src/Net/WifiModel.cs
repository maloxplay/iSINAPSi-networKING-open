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
    public sealed class WifiSample { public DateTime At; public string Bssid = ""; public int Rssi; }

    /// <summary>Rilievo Wi-Fi: elenco degli AP (con statistiche del segnale) e campioni nel tempo. Nessuna posizione geografica.</summary>
    public sealed class WifiSurvey
    {
        public const string FormatId = "iSINAPSi-networKING/rilievo-wifi";
        public string Format = FormatId; public int Schema = 1;
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 12);
        public string Name = "", Place = "", Notes = "", Technician = "", AppVersion = "", Interface = "", Host = "";
        public DateTime Started = DateTime.Now, Updated = DateTime.Now;
        public string ConnectedSsid = "", ConnectedBssid = "";
        public int Scans;
        public List<WifiAp> Aps = new List<WifiAp>();
        public List<WifiSample> Samples = new List<WifiSample>();
        [JsonIgnore] public string File = "";
        public string Title => Name.Trim().Length > 0 ? Name.Trim() : "Rilievo del " + Started.ToString("dd/MM/yyyy HH:mm");

        /// <summary>Aggiunge una scansione: aggiorna gli AP già visti (per BSSID), aggiunge i nuovi e registra i campioni.</summary>
        public void Add(IEnumerable<WifiAp> scan, DateTime at)
        {
            Scans++; Updated = at;
            foreach (var a in scan)
            {
                var key = a.Bssid.ToUpperInvariant();
                var ex = Aps.FirstOrDefault(x => x.Bssid.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (ex == null) { ex = a; ex.Bssid = key; ex.Samples = 0; ex.RssiSum = 0; ex.RssiMax = -200; Aps.Add(ex); }
                else
                {
                    int n = ex.Samples, mn = ex.RssiMin, mx = ex.RssiMax; double sum = ex.RssiSum;
                    Copy(a, ex); ex.Samples = n; ex.RssiMin = mn; ex.RssiMax = mx; ex.RssiSum = sum;
                }
                ex.Seen = at; ex.AddSample(a.Rssi);
                Samples.Add(new WifiSample { At = at, Bssid = key, Rssi = a.Rssi });
            }
            var con = scan.FirstOrDefault(x => x.Connected);
            foreach (var x in Aps) x.Connected = con != null && x.Bssid.Equals(con.Bssid, StringComparison.OrdinalIgnoreCase);
            if (con != null) { ConnectedSsid = con.Ssid; ConnectedBssid = con.Bssid.ToUpperInvariant(); }
            if (Samples.Count > 200_000) Samples.RemoveRange(0, Samples.Count - 200_000);
        }

        private static void Copy(WifiAp s, WifiAp d)
        {
            d.Ssid = s.Ssid; d.Hidden = s.Hidden; d.Vendor = s.Vendor; d.Rssi = s.Rssi; d.Quality = s.Quality; d.FreqMHz = s.FreqMHz; d.Channel = s.Channel; d.WidthMHz = s.WidthMHz; d.CenterFreqMHz = s.CenterFreqMHz;
            d.Band = s.Band; d.Security = s.Security; d.Ciphers = s.Ciphers; d.Akm = s.Akm; d.Standard = s.Standard; d.Country = s.Country; d.Streams = s.Streams; d.Stations = s.Stations; d.ChannelUtilPct = s.ChannelUtilPct;
            d.Ht = s.Ht; d.Vht = s.Vht; d.He = s.He; d.Eht = s.Eht; d.K = s.K; d.V = s.V; d.R = s.R; d.Pmf = s.Pmf; d.PmfRequired = s.PmfRequired; d.Wps = s.Wps; d.Wmm = s.Wmm; d.BeaconMs = s.BeaconMs; d.Capability = s.Capability;
            d.Details = s.Details; d.RawIeHex = s.RawIeHex;
        }

        public List<WifiSample> SamplesOf(string bssid) => Samples.Where(s => s.Bssid.Equals(bssid, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>Valutazione di un canale candidato (più basso = più libero).</summary>
    public sealed class WifiChannelScore
    {
        public string Band = ""; public int Channel; public double Score; public int Aps; public bool Dfs; public string Note = "";
    }

    public static class WifiAnalysis
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        /// <summary>Canali candidati da 20 MHz: 2,4 GHz solo 1/6/11 (non sovrapposti), 5 GHz UNII-1/2/2e/3, 6 GHz i canali PSC.</summary>
        public static int[] Candidates(string band) => band.StartsWith("2,4") ? new[] { 1, 6, 11 }
            : band.StartsWith("5") ? new[] { 36, 40, 44, 48, 52, 56, 60, 64, 100, 104, 108, 112, 116, 120, 124, 128, 132, 136, 140, 149, 153, 157, 161, 165 }
            : band.StartsWith("6") ? Enumerable.Range(0, 15).Select(i => 5 + 16 * i).ToArray() : Array.Empty<int>();
        public static bool IsDfs(int ch) => ch >= 52 && ch <= 144;

        /// <summary>Peso di un AP sul canale: segnale lineare relativo (−40 dBm ≈ 1, −90 dBm ≈ 0,003) aumentato dall'occupazione del canale (BSS Load).</summary>
        public static double Weight(WifiAp a) => Math.Pow(10, (Math.Clamp(a.Rssi, -100, -20) + 40) / 20.0) * (1 + Math.Max(0, a.ChannelUtilPct) / 100.0);

        public static List<WifiChannelScore> Score(IEnumerable<WifiAp> aps, string band, string? ownBssid = null)
        {
            var list = aps.Where(a => a.Band == band).ToList();
            var r = new List<WifiChannelScore>();
            foreach (var ch in Candidates(band))
            {
                var f = WifiIe.ChannelToFreq(ch, band); double lo = f - 10, hi = f + 10;
                var over = list.Where(a => !a.Bssid.Equals(ownBssid ?? "", StringComparison.OrdinalIgnoreCase)).Where(a => { var (l, h) = a.Span(); return l < hi && h > lo; }).ToList();
                var s = new WifiChannelScore { Band = band, Channel = ch, Aps = over.Count, Score = over.Sum(Weight), Dfs = band.StartsWith("5") && IsDfs(ch) };
                if (s.Dfs) s.Note = "DFS (radar: possibile cambio di canale)";
                if (band.StartsWith("5") && ch >= 149) s.Note = "UNII-3 (in Italia/UE uso limitato: SRD 25 mW)";
                r.Add(s);
            }
            return r;
        }

        /// <summary>Canale consigliato: minimo punteggio; a parità prima i non-DFS (36-48), poi i DFS (52-144), per ultimi gli UNII-3 (149-165, limitati in Italia/UE).</summary>
        public static WifiChannelScore? Best(IEnumerable<WifiAp> aps, string band, string? ownBssid = null)
        {
            var s = Score(aps, band, ownBssid); if (s.Count == 0) return null;
            return s.OrderBy(x => Math.Round(x.Score, 4)).ThenBy(x => x.Channel >= 149 && x.Band.StartsWith("5") ? 2 : x.Dfs ? 1 : 0).ThenBy(x => x.Channel).First();
        }

        public static string BestText(IEnumerable<WifiAp> aps, string band, string? ownBssid = null)
        {
            var b = Best(aps, band, ownBssid); if (b == null) return "";
            var n = aps.Count(a => a.Band == band);
            if (n == 0) return $"{band}: nessuna rete vista, qualsiasi canale ({string.Join("/", Candidates(band).Take(3))}).";
            return $"{band}: canale {b.Channel} consigliato ({(b.Aps == 0 ? "nessuna rete sovrapposta" : b.Aps + " reti sovrapposte, deboli")}{(b.Note.Length > 0 ? "; " + b.Note : "")}).";
        }

        public static string Quality(int rssi) => rssi >= -55 ? "ottimo" : rssi >= -67 ? "buono" : rssi >= -75 ? "sufficiente" : rssi >= -82 ? "scarso" : "insufficiente";
    }

    public sealed class WifiCompareRow
    {
        public string Ssid = "", Bssid = "", Band = "", Status = ""; public int ChA, ChB; public double RssiA = double.NaN, RssiB = double.NaN;
        public double Delta => double.IsNaN(RssiA) || double.IsNaN(RssiB) ? double.NaN : RssiB - RssiA;
    }

    public static class WifiCompare
    {
        public static List<WifiCompareRow> Compare(WifiSurvey a, WifiSurvey b)
        {
            var r = new List<WifiCompareRow>();
            foreach (var k in a.Aps.Select(x => x.Bssid).Union(b.Aps.Select(x => x.Bssid), StringComparer.OrdinalIgnoreCase))
            {
                var x = a.Aps.FirstOrDefault(p => p.Bssid.Equals(k, StringComparison.OrdinalIgnoreCase)); var y = b.Aps.FirstOrDefault(p => p.Bssid.Equals(k, StringComparison.OrdinalIgnoreCase));
                var row = new WifiCompareRow { Bssid = k.ToUpperInvariant(), Ssid = (y ?? x)!.SsidText, Band = (y ?? x)!.Band, ChA = x?.Channel ?? 0, ChB = y?.Channel ?? 0, RssiA = x?.RssiAvg ?? double.NaN, RssiB = y?.RssiAvg ?? double.NaN };
                row.Status = x == null ? "nuova" : y == null ? "scomparsa" : x.Channel != y.Channel ? "canale cambiato" : Math.Abs(row.Delta) >= 6 ? (row.Delta > 0 ? "segnale migliorato" : "segnale peggiorato") : "invariata";
                r.Add(row);
            }
            return r.OrderBy(x => x.Status == "invariata" ? 1 : 0).ThenByDescending(x => double.IsNaN(x.RssiB) ? x.RssiA : x.RssiB).ToList();
        }
    }

    [JsonSourceGenerationOptions(WriteIndented = true, IncludeFields = true)]
    [JsonSerializable(typeof(WifiSurvey))]
    internal partial class WifiSurveyJson : JsonSerializerContext { }

    public static class WifiSurveyStore
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public static string ToJson(WifiSurvey s) => JsonSerializer.Serialize(s, WifiSurveyJson.Default.WifiSurvey);
        public static WifiSurvey FromJson(string json)
        {
            var s = JsonSerializer.Deserialize(json, WifiSurveyJson.Default.WifiSurvey) ?? throw new InvalidDataException("file vuoto");
            if (s.Format != WifiSurvey.FormatId) throw new InvalidDataException("non è un rilievo Wi-Fi di iSINAPSi | networKING");
            return s;
        }
        public static WifiSurvey Load(string path) { var s = FromJson(File.ReadAllText(path)); s.File = path; return s; }

        private static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        public static readonly string[] ApColumns = { "SSID", "BSSID", "Produttore", "Segnale dBm", "Media dBm", "Min dBm", "Max dBm", "Qualità %", "Canale", "Banda", "Frequenza MHz", "Larghezza MHz", "Sicurezza", "Autenticazione", "Cifrari", "Standard", "Flussi", "Stazioni", "Uso canale %", "802.11k/v/r", "PMF", "Paese", "Connessa", "Ultima volta" };
        public static List<string> ApRow(WifiAp a) => new List<string> {
            a.SsidText, a.Bssid, a.Vendor, a.Rssi.ToString(It), a.RssiAvg.ToString("0.0", It), a.Samples > 0 ? a.RssiMin.ToString(It) : "", a.Samples > 0 ? a.RssiMax.ToString(It) : "", a.Quality.ToString(It), a.ChannelText, a.Band,
            a.FreqMHz.ToString(It), a.WidthMHz.ToString(It), a.Security, a.Akm, a.Ciphers, a.Standard, a.Streams > 0 ? a.Streams.ToString(It) : "", a.Stations >= 0 ? a.Stations.ToString(It) : "",
            a.ChannelUtilPct >= 0 ? a.ChannelUtilPct.ToString("0", It) : "", a.RoamingText, a.PmfRequired ? "obbligatorio" : a.Pmf ? "facoltativo" : "no", a.Country, a.Connected ? "sì" : "", a.Seen.ToString("dd/MM/yyyy HH:mm:ss") };

        public static string ApCsv(WifiSurvey s, string stamp, string footer)
        {
            var sb = new StringBuilder();
            void Line(IEnumerable<string> f) => sb.Append(string.Join(";", f.Select(C))).Append("\r\n");
            Line(new[] { "Rilievo Wi-Fi", s.Title, s.Place, s.Started.ToString("dd/MM/yyyy HH:mm"), $"{s.Scans} scansioni", s.Interface });
            Line(ApColumns);
            foreach (var a in s.Aps.OrderByDescending(x => x.Rssi)) Line(ApRow(a));
            sb.Append("\r\n"); Line(new[] { "Canale consigliato" });
            foreach (var b in new[] { "2,4 GHz", "5 GHz", "6 GHz" }) { var t = WifiAnalysis.BestText(s.Aps, b, s.ConnectedBssid); if (t.Length > 0 && s.Aps.Any(a => a.Band == b)) Line(new[] { t }); }
            sb.Append("\r\n"); if (stamp.Length > 0) Line(new[] { stamp }); Line(new[] { footer });
            return ReportBranding.ApplyText(sb.ToString());
        }

        /// <summary>CSV del segnale nel tempo: una riga per campione (ora, BSSID, SSID, canale, dBm).</summary>
        public static string SignalCsv(WifiSurvey s, IEnumerable<string>? bssids, string stamp, string footer)
        {
            var set = bssids?.Select(b => b.ToUpperInvariant()).ToHashSet();
            var sb = new StringBuilder();
            void Line(IEnumerable<string> f) => sb.Append(string.Join(";", f.Select(C))).Append("\r\n");
            Line(new[] { "Segnale nel tempo", s.Title, s.Started.ToString("dd/MM/yyyy HH:mm") });
            Line(new[] { "Data e ora", "Secondi dall'inizio", "BSSID", "SSID", "Canale", "Banda", "Segnale dBm" });
            var map = s.Aps.ToDictionary(a => a.Bssid.ToUpperInvariant(), a => a);
            foreach (var x in s.Samples.Where(x => set == null || set.Contains(x.Bssid.ToUpperInvariant())))
            {
                map.TryGetValue(x.Bssid.ToUpperInvariant(), out var a);
                Line(new[] { x.At.ToString("dd/MM/yyyy HH:mm:ss"), (x.At - s.Started).TotalSeconds.ToString("0", It), x.Bssid, a?.SsidText ?? "", a?.ChannelText ?? "", a?.Band ?? "", x.Rssi.ToString(It) });
            }
            sb.Append("\r\n"); if (stamp.Length > 0) Line(new[] { stamp }); Line(new[] { footer });
            return ReportBranding.ApplyText(sb.ToString());
        }
    }
}
