// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>alpha16.9: IP pubblico (IPv4/IPv6), ISP, località e nodo Cloudflare, letti da speed.cloudflare.com/meta e ipify. Nessun errore se offline.</summary>
    public sealed class PublicNetInfo
    {
        public string Ip4 = "", Ip6 = "", Isp = "", Location = "", Colo = "";
        public long Asn = -1;
        public const string NA = "non disponibile";

        public string[] Lines() => new[]
        {
            "IP pubblico IPv4: " + (Ip4.Length > 0 ? Ip4 : NA),
            "IP pubblico IPv6: " + (Ip6.Length > 0 ? Ip6 : NA),
            "ISP: " + (Isp.Length > 0 ? Isp : NA),
            "Località: " + (Location.Length > 0 ? Location : NA),
            "Nodo Cloudflare: " + (Colo.Length > 0 ? Colo : NA),
        };

        /// <summary>Legge il JSON di https://speed.cloudflare.com/meta (clientIp, asn, asOrganization, country, city, region, colo{iata,city}).</summary>
        public static PublicNetInfo ParseMeta(string json)
        {
            var r = new PublicNetInfo();
            try
            {
                using var d = JsonDocument.Parse(json);
                var o = d.RootElement;
                string S(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var ip = S(o, "clientIp");
                if (IPAddress.TryParse(ip, out var a)) { if (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) r.Ip4 = ip; else r.Ip6 = ip; }
                if (o.TryGetProperty("asn", out var an)) { if (an.ValueKind == JsonValueKind.Number && an.TryGetInt64(out var n)) r.Asn = n; else if (an.ValueKind == JsonValueKind.String && long.TryParse(an.GetString(), out var n2)) r.Asn = n2; }
                var org = S(o, "asOrganization");
                if (r.Asn == 14593) r.Isp = "Starlink" + (org.Length > 0 ? " (" + org + ", AS14593)" : " (AS14593)");
                else if (org.Length > 0 || r.Asn > 0) r.Isp = org + (r.Asn > 0 ? (org.Length > 0 ? " (AS" + r.Asn + ")" : "AS" + r.Asn) : "");
                var loc = new System.Collections.Generic.List<string>();
                foreach (var k in new[] { "city", "region", "country" }) { var v = S(o, k); if (v.Length > 0 && !loc.Contains(v)) loc.Add(v); }
                r.Location = string.Join(", ", loc);
                if (o.TryGetProperty("colo", out var c) && c.ValueKind == JsonValueKind.Object)
                {
                    var iata = S(c, "iata"); var cc = S(c, "city");
                    r.Colo = iata + (cc.Length > 0 ? (iata.Length > 0 ? " (" + cc + ")" : cc) : "");
                }
            }
            catch { }
            return r;
        }

        private static async Task<string> Get(string url, bool referer, CancellationToken ct)
        {
            try
            {
                using var h = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                if (referer) req.Headers.Referrer = new Uri("https://speed.cloudflare.com/");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(3));
                using var resp = await h.SendAsync(req, cts.Token).ConfigureAwait(false);
                return resp.IsSuccessStatusCode ? (await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false)).Trim() : "";
            }
            catch { return ""; }
        }

        /// <summary>Interroga Cloudflare e ipify (IPv4 e IPv6) in parallelo, timeout ~3 s ciascuno; non lancia eccezioni.</summary>
        public static async Task<PublicNetInfo> FetchAsync(CancellationToken ct = default)
        {
            var meta = Get("https://speed.cloudflare.com/meta", true, ct);
            var p4 = Get("https://api4.ipify.org", false, ct);
            var p6 = Get("https://api6.ipify.org", false, ct);
            await Task.WhenAll(meta, p4, p6).ConfigureAwait(false);
            var r = ParseMeta(meta.Result);
            if (IPAddress.TryParse(p4.Result, out var a4) && a4.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) r.Ip4 = p4.Result;
            if (IPAddress.TryParse(p6.Result, out var a6) && a6.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) r.Ip6 = p6.Result;
            return r;
        }
    }
}
