// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>Server di uno speed test Internet, mostrato sempre all'utente prima e dopo la misura.</summary>
    public sealed class SpeedServer
    {
        public string Engine = "";       // "Cloudflare" o "LibreSpeed"
        public int Id;
        public string Name = "", Sponsor = "", BaseUrl = "", DlUrl = "", UlUrl = "", PingUrl = "", IpUrl = "";
        public double? PingMs;            // latenza misurata nella scelta del server
        public string Display => Engine == "Cloudflare" ? Name : $"{Name}{(Sponsor.Length > 0 ? " · " + Sponsor : "")} ({HostOf(BaseUrl)})";
        public override string ToString() => Display + (PingMs.HasValue ? $" · {PingMs.Value:0} ms" : "");
        public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url;
    }

    public sealed class SpeedResult
    {
        public string Engine = "", Server = "", ServerDetail = "", ClientInfo = "";
        public DateTime Started = DateTime.Now;
        public double PingMinMs, PingMedianMs, JitterMs, DownMbps, UpMbps;
        public long DownBytes, UpBytes;
        /// <summary>alpha13: latenze dei singoli campioni (ms; -1 = richiesta persa), per il grafico a colonne del ping.</summary>
        public List<double> PingSamples = new List<double>();
        public int Streams;
        public List<string> Notes = new List<string>();
        // alpha14.2: come è stata misurata la latenza e dettagli della misura adattiva
        public string LatencyMethod = "";
        public double TcpMinMs = -1, TcpMedianMs = -1, HttpNetMinMs = -1, HttpNetMedianMs = -1, ServerMs = -1, JitterRfcMs = -1;
        public int DownStreams, UpStreams; public double DownSeconds, UpSeconds; public bool DownStable, UpStable;
        public string Summary =>
            $"Download {SpeedMath.F(DownMbps)} Mbps · Upload {SpeedMath.F(UpMbps)} Mbps · Latenza {SpeedMath.F(PingMedianMs, "0")} ms (min {SpeedMath.F(PingMinMs, "0")}) · Jitter {SpeedMath.F(JitterMs)} ms";
        public List<(string k, string v)> Rows() => new List<(string, string)>
        {
            ("Motore", Engine), ("Server", Server), ("Dettagli server", ServerDetail), ("Client", ClientInfo), ("Data e ora", Started.ToString("dd/MM/yyyy HH:mm:ss")),
            ("Download", SpeedMath.F(DownMbps) + " Mbps"), ("Upload", SpeedMath.F(UpMbps) + " Mbps"),
            ("Latenza (mediana / minima)", SpeedMath.F(PingMedianMs, "0") + " / " + SpeedMath.F(PingMinMs, "0") + " ms"), ("Jitter", SpeedMath.F(JitterMs) + " ms"),
            ("Flussi paralleli", Streams.ToString(CultureInfo.InvariantCulture) + (DownStreams > 0 ? $" (download {DownStreams}, upload {UpStreams})" : "")),
            ("Metodo latenza", LatencyMethod.Length > 0 ? LatencyMethod : "richieste HTTP"),
            ("Latenza TCP connect (mediana / minima)", TcpMedianMs >= 0 ? SpeedMath.F(TcpMedianMs, "0.0") + " / " + SpeedMath.F(TcpMinMs, "0.0") + " ms" : "non misurata"),
            ("Latenza HTTP su connessione aperta, netta del server", HttpNetMedianMs >= 0 ? SpeedMath.F(HttpNetMedianMs, "0.0") + " / " + SpeedMath.F(HttpNetMinMs, "0.0") + " ms" + (ServerMs >= 0 ? $" (tempo server dichiarato {SpeedMath.F(ServerMs, "0.0")} ms, tolto)" : "") : "non misurata"),
            ("Jitter RFC 3550", JitterRfcMs >= 0 ? SpeedMath.F(JitterRfcMs) + " ms" : "—"),
            ("Durata misura download / upload", DownSeconds > 0 ? $"{SpeedMath.F(DownSeconds)} s{(DownStable ? " (stabile)" : " (durata massima)")} / {SpeedMath.F(UpSeconds)} s{(UpStable ? " (stabile)" : " (durata massima)")}" : "—"),
        };
    }

    public sealed class SpeedOptions
    {
        public int Seconds = 12;          // durata MASSIMA di download e di upload (alpha14.2: si ferma prima appena la velocità è stabile)
        public int MinSeconds = 4;        // durata minima (grazia + 3 s di finestre per la stabilità)
        public int Streams = 8;           // flussi iniziali (alpha14.2: 8, adattivi fino a MaxStreams)
        public int MaxStreams = 16;
        public bool AdaptiveStreams = true, AdaptiveDuration = true;
        /// <summary>alpha14.2: IP locale della scheda scelta (anche il TCP connect della latenza esce da lì).</summary>
        public IPAddress? Local;
        /// <summary>alpha14.2: misura di un TCP connect (ms) — sostituibile nei test.</summary>
        public Func<string, int, CancellationToken, Task<double>>? TcpProbe;
        public int PingCount = 20;
        /// <summary>alpha14: chiamato a ogni campione di latenza (ms, -1 = perso) per i grafici in tempo reale.</summary>
        public Action<double>? OnPingSample;
        public double GraceSeconds = 1.0; // primo tratto escluso (avvio TCP); alpha14.2: 1 s, la rampa successiva la esclude Sustained()
        public int UploadChunk = 4 * 1024 * 1024;
    }

    /// <summary>
    /// Speed test Internet senza binari esterni né codice di terzi (nessun Ookla: la sua EULA vieta la ridistribuzione).
    /// Cloudflare: endpoint pubblici GET https://speed.cloudflare.com/__down?bytes=N e POST /__up (gli stessi predefiniti di
    /// @cloudflare/speedtest, MIT); data center da /cdn-cgi/trace (colo=). LibreSpeed: client scritto da zero sul protocollo HTTP
    /// documentato (garbage.php?ckSize=N, empty.php, getIP.php) e sull'elenco server pubblico usato da librespeed-cli.
    /// </summary>
    public static class InternetSpeed
    {
        public const string CloudflareBase = "https://speed.cloudflare.com";
        public const string LibreSpeedList = "https://librespeed.org/backend-servers/servers.php";

        public static HttpClient NewClient(HttpMessageHandler? handler = null)
        {
            var h = handler ?? new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(2), MaxConnectionsPerServer = 16 };
            var c = new HttpClient(h, true) { Timeout = Timeout.InfiniteTimeSpan };
            c.DefaultRequestHeaders.UserAgent.ParseAdd(Brand.Slug + "/" + Brand.Version);
            c.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true, NoStore = true };
            return c;
        }

        /// <summary>alpha14: client legato all'IP della scheda scelta (le connessioni escono da quella interfaccia).</summary>
        public static HttpClient NewClientBound(IPAddress? local)
        {
            if (local == null) return NewClient();
            var h = new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(2), MaxConnectionsPerServer = 16 };
            h.ConnectCallback = async (ctx, ct) =>
            {
                var addrs = (await System.Net.Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host, ct).ConfigureAwait(false)).Where(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).ToArray();
                if (addrs.Length == 0) throw new HttpRequestException("Il server non ha un indirizzo IPv4 raggiungibile dalla scheda scelta.");
                var sock = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
                try { sock.Bind(new IPEndPoint(local, 0)); await sock.ConnectAsync(addrs, ctx.DnsEndPoint.Port, ct).ConfigureAwait(false); return new System.Net.Sockets.NetworkStream(sock, true); }
                catch { sock.Dispose(); throw; }
            };
            return NewClient(h);
        }

        // ---------------- Cloudflare
        public static SpeedServer Cloudflare() => new SpeedServer
        {
            Engine = "Cloudflare", Name = "Cloudflare speed.cloudflare.com", BaseUrl = CloudflareBase,
            DlUrl = CloudflareBase + "/__down?bytes=25000000", UlUrl = CloudflareBase + "/__up", PingUrl = CloudflareBase + "/__down?bytes=0", IpUrl = CloudflareBase + "/cdn-cgi/trace",
        };

        /// <summary>Righe chiave=valore di /cdn-cgi/trace (colo, loc, ip, http, tls...).</summary>
        public static Dictionary<string, string> ParseTrace(string? text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in (text ?? "").Split('\n'))
            {
                var l = raw.Trim(); var i = l.IndexOf('=');
                if (i > 0) d[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
            }
            return d;
        }

        public static string DescribeTrace(Dictionary<string, string> t)
        {
            string G(string k) => t.TryGetValue(k, out var v) ? v : "";
            var parts = new List<string>();
            if (G("colo").Length > 0) parts.Add("data center " + G("colo") + " (codice aeroportuale IATA)");
            if (G("loc").Length > 0) parts.Add("paese client " + G("loc"));
            if (G("http").Length > 0) parts.Add(G("http"));
            if (G("tls").Length > 0) parts.Add(G("tls"));
            return string.Join(" · ", parts);
        }

        // ---------------- LibreSpeed
        /// <summary>Elenco server LibreSpeed (JSON: id, name, server, dlURL, ulURL, pingURL, getIpURL, sponsorName). URL relativi al protocollo → https.</summary>
        public static List<SpeedServer> ParseLibreSpeedList(string? json)
        {
            var r = new List<SpeedServer>();
            if (string.IsNullOrWhiteSpace(json)) return r;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Array) return r;
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object) continue;
                    string S(string k) => e.TryGetProperty(k, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : "") : "";
                    var baseUrl = NormalizeBase(S("server"));
                    if (baseUrl.Length == 0) continue;
                    var s = new SpeedServer
                    {
                        Engine = "LibreSpeed", Name = S("name").Trim(), Sponsor = S("sponsorName").Trim(), BaseUrl = baseUrl,
                        DlUrl = Join(baseUrl, S("dlURL"), "garbage.php"), UlUrl = Join(baseUrl, S("ulURL"), "empty.php"),
                        PingUrl = Join(baseUrl, S("pingURL"), "empty.php"), IpUrl = Join(baseUrl, S("getIpURL"), "getIP.php"),
                    };
                    int.TryParse(S("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out s.Id);
                    if (s.Name.Length == 0) s.Name = SpeedServer.HostOf(baseUrl);
                    r.Add(s);
                }
            }
            catch (JsonException) { }
            return r;
        }

        /// <summary>Server LibreSpeed inserito a mano (es. https://speedtest.cliente.it/ con backend/ di LibreSpeed).</summary>
        public static SpeedServer? CustomLibreSpeed(string? url)
        {
            var b = NormalizeBase(url ?? "");
            if (b.Length == 0) return null;
            return new SpeedServer { Engine = "LibreSpeed", Name = "Server personalizzato", BaseUrl = b, DlUrl = Join(b, "", "garbage.php"), UlUrl = Join(b, "", "empty.php"), PingUrl = Join(b, "", "empty.php"), IpUrl = Join(b, "", "getIP.php") };
        }

        public static string NormalizeBase(string s)
        {
            s = (s ?? "").Trim();
            if (s.StartsWith("//")) s = "https:" + s;
            if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) || u.Host.Length == 0) return "";
            var t = u.GetLeftPart(UriPartial.Path);
            return t.EndsWith("/") ? t : t + "/";
        }

        public static string Join(string baseUrl, string rel, string fallback)
        {
            rel = (rel ?? "").Trim(); if (rel.Length == 0) rel = fallback;
            if (rel.StartsWith("//")) rel = "https:" + rel;
            return Uri.TryCreate(rel, UriKind.Absolute, out var abs) && (abs.Scheme == "http" || abs.Scheme == "https") ? abs.ToString() : new Uri(new Uri(baseUrl), rel.TrimStart('/')).ToString();
        }

        public static string WithParam(string url, string kv) => url + (url.Contains('?') ? "&" : "?") + kv;
        private static string Nonce() => "r=" + Guid.NewGuid().ToString("N").Substring(0, 12);

        public static async Task<List<SpeedServer>> LoadLibreSpeedServersAsync(HttpClient http, CancellationToken ct, string listUrl = LibreSpeedList)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(15));
            var json = await http.GetStringAsync(listUrl, cts.Token).ConfigureAwait(false);
            return ParseLibreSpeedList(json);
        }

        /// <summary>
        /// alpha14.2: server da sondare: l'ultimo usato, poi i più vicini per paese (Italia, confinanti, vicini), al più «max».
        /// Si sondano solo questi (non tutto l'elenco): meno attesa e nessun carico inutile sulla linea prima della misura.
        /// </summary>
        public static List<SpeedServer> Candidates(IEnumerable<SpeedServer> servers, string? lastBase, int max = 4)
        {
            var l = servers.ToList(); var r = new List<SpeedServer>();
            var last = l.FirstOrDefault(x => lastBase != null && lastBase.Length > 0 && NormalizeBase(x.BaseUrl) == NormalizeBase(lastBase));
            if (last != null) r.Add(last);
            r.AddRange(l.Where(x => x != last).OrderBy(x => SpeedMath.CountryRank(x.Name + " " + x.Sponsor)).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Take(Math.Max(0, max - r.Count)));
            return r;
        }

        /// <summary>Latenza di rete dei server (TCP connect, 3 prove, la minima; ripiego HTTP), al più 12 in parallelo: ordine crescente.</summary>
        public static async Task<List<SpeedServer>> RankAsync(HttpClient http, IEnumerable<SpeedServer> servers, CancellationToken ct, SpeedOptions? o = null)
        {
            var list = servers.ToList();
            using var gate = new SemaphoreSlim(12);
            await Task.WhenAll(list.Select(async s =>
            {
                await gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    double best = double.MaxValue;
                    if (Uri.TryCreate(s.PingUrl.Length > 0 ? s.PingUrl : s.BaseUrl, UriKind.Absolute, out var u))
                        for (int i = 0; i < 3; i++)
                        {
                            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(2000);
                            try { var ms = await TcpOnce(o, u.Host, u.Port, cts.Token).ConfigureAwait(false); best = Math.Min(best, ms); } catch when (!ct.IsCancellationRequested) { break; }
                        }
                    if (best == double.MaxValue)
                        for (int i = 0; i < 3; i++)
                        {
                            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(2000);
                            try { var ms = (await PingHttpAsync(http, s.PingUrl, cts.Token).ConfigureAwait(false)).net; best = Math.Min(best, ms); } catch when (!ct.IsCancellationRequested) { break; }
                        }
                    s.PingMs = best == double.MaxValue ? null : best;
                }
                finally { gate.Release(); }
            })).ConfigureAwait(false);
            return list.Where(s => s.PingMs.HasValue).OrderBy(s => s.PingMs).Concat(list.Where(s => !s.PingMs.HasValue)).ToList();
        }

        /// <summary>
        /// alpha14.2: tempo di apertura di una connessione TCP (SYN → SYN/ACK): è il tempo di andata e ritorno della RETE, senza TLS,
        /// HTTP né elaborazione del server. Nome risolto prima (fuori dal cronometro), cronometro solo attorno a ConnectAsync.
        /// </summary>
        public static async Task<double> TcpConnectMs(string host, int port, IPAddress? local, CancellationToken ct)
        {
            var addrs = await System.Net.Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            var a = addrs.FirstOrDefault(x => x.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? (local == null ? addrs.FirstOrDefault() : null);
            if (a == null) throw new IOException("nessun indirizzo raggiungibile per " + host);
            using var sock = new System.Net.Sockets.Socket(a.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true, LingerState = new System.Net.Sockets.LingerOption(true, 0) };
            if (local != null) sock.Bind(new IPEndPoint(local, 0));
            var t0 = Stopwatch.GetTimestamp();
            await sock.ConnectAsync(new IPEndPoint(a, port), ct).ConfigureAwait(false);
            var ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            try { sock.Shutdown(System.Net.Sockets.SocketShutdown.Both); } catch { }
            return ms;
        }
        private static Task<double> TcpOnce(SpeedOptions? o, string host, int port, CancellationToken ct) => o?.TcpProbe != null ? o.TcpProbe(host, port, ct) : TcpConnectMs(host, port, o?.Local, ct);

        /// <summary>Richiesta leggera su connessione già aperta (keep-alive): tempo totale e tempo netto (meno Server-Timing del server).</summary>
        private static async Task<(double total, double net, double server)> PingHttpAsync(HttpClient http, string url, CancellationToken ct)
        {
            var t0 = Stopwatch.GetTimestamp();
            using var r = await http.GetAsync(WithParam(url, Nonce()), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            r.EnsureSuccessStatusCode();
            double srv = r.Headers.TryGetValues("Server-Timing", out var v) ? SpeedMath.ServerTimingMs(string.Join(",", v)) : -1;
            return (ms, srv >= 0 && srv < ms ? ms - srv : ms, srv);
        }

        // ---------------- Misura (comune ai due motori)
        /// <summary>Esegue latenza, download e upload sul server. progress(fase, 0-100, Mbps attuali).</summary>
        public static async Task<SpeedResult> RunAsync(HttpClient http, SpeedServer s, SpeedOptions o, Action<string, int, double> progress, CancellationToken ct)
        {
            var res = new SpeedResult { Engine = s.Engine, Server = s.Display, Streams = o.Streams, Started = DateTime.Now };
            // Informazioni sul server / client
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(5000);
                var txt = await http.GetStringAsync(s.Engine == "LibreSpeed" ? WithParam(s.IpUrl, "isp=true") : s.IpUrl, cts.Token).ConfigureAwait(false);
                if (s.Engine == "Cloudflare") { var t = ParseTrace(txt); res.ServerDetail = DescribeTrace(t); res.ClientInfo = t.TryGetValue("ip", out var ip) ? "IP pubblico " + ip : ""; }
                else { res.ServerDetail = s.BaseUrl; res.ClientInfo = LibreSpeedIp(txt); }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { res.Notes.Add("Informazioni sul server non disponibili: " + Short(ex)); if (res.ServerDetail.Length == 0) res.ServerDetail = s.BaseUrl; }

            // Latenza (alpha14.2): misura la RETE, non l'elaborazione del server.
            //  1) TCP connect (SYN → SYN/ACK) verso il server: 1 di riscaldamento + PingCount;
            //  2) richieste leggere su connessione HTTP già aperta (keep-alive), meno il tempo server dichiarato (Server-Timing).
            // Si usa il TCP connect; se manca o è chiaramente falsato (proxy/antivirus locale che risponde subito) si usa l'HTTP netto.
            var lat = new List<double>(); var tcp = new List<double>(); var hnet = new List<double>(); var srvMs = new List<double>();
            Uri.TryCreate(s.PingUrl.Length > 0 ? s.PingUrl : s.BaseUrl, UriKind.Absolute, out var pu);
            int total = o.PingCount + 1 + (o.PingCount / 2 + 1);
            for (int i = 0; i <= o.PingCount && pu != null; i++)
            {
                ct.ThrowIfCancellationRequested(); progress("Latenza", i * 10 / total, 0);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(3000);
                try { var ms = await TcpOnce(o, pu.Host, pu.Port, cts.Token).ConfigureAwait(false); if (i > 0) tcp.Add(ms); }
                catch (Exception) when (!ct.IsCancellationRequested) { if (i > 0) tcp.Add(-1); }
            }
            for (int i = 0; i <= o.PingCount / 2; i++)
            {
                ct.ThrowIfCancellationRequested(); progress("Latenza", (o.PingCount + 1 + i) * 10 / total, 0);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(5000);
                try { var (_, net, sv) = await PingHttpAsync(http, s.PingUrl, cts.Token).ConfigureAwait(false); if (i > 0) { hnet.Add(net); if (sv >= 0) srvMs.Add(sv); } } // la prima apre la connessione
                catch (Exception ex) when (!ct.IsCancellationRequested) { if (i > 0) { hnet.Add(-1); res.Notes.Add("Richiesta di latenza HTTP non riuscita: " + Short(ex)); } }
            }
            var tOk = tcp.Where(x => x >= 0).ToList(); var hOk = hnet.Where(x => x >= 0).ToList();
            if (tOk.Count > 0) { var st = SpeedMath.Latency(tOk); res.TcpMinMs = st.min; res.TcpMedianMs = st.median; }
            if (hOk.Count > 0) { var sh = SpeedMath.Latency(hOk); res.HttpNetMinMs = sh.min; res.HttpNetMedianMs = sh.median; }
            if (srvMs.Count > 0) res.ServerMs = srvMs.OrderBy(x => x).ElementAt(srvMs.Count / 2);
            bool tcpFake = tOk.Count > 0 && hOk.Count > 0 && (res.TcpMedianMs < 0.5 || res.TcpMedianMs < 0.35 * res.HttpNetMinMs);
            List<double> chosen;
            if (tOk.Count >= Math.Max(1, o.PingCount / 2) && !tcpFake) { chosen = tcp; res.LatencyMethod = $"TCP connect verso {pu!.Host}:{pu.Port} ({tOk.Count} prove): tempo di rete, senza TLS né elaborazione del server"; }
            else
            {
                chosen = hnet; res.LatencyMethod = "richieste leggere su connessione HTTP già aperta" + (srvMs.Count > 0 ? ", meno il tempo di elaborazione dichiarato dal server" : "");
                if (tcpFake) res.Notes.Add("Il TCP connect risponde troppo in fretta (proxy o antivirus locale che intercetta le connessioni): latenza presa dalle richieste HTTP su connessione aperta.");
                else if (pu != null) res.Notes.Add("TCP connect non disponibile verso il server: latenza presa dalle richieste HTTP su connessione aperta.");
            }
            foreach (var ms in chosen) { res.PingSamples.Add(ms); o.OnPingSample?.Invoke(ms); }
            lat = chosen.Where(x => x >= 0).ToList();
            if (lat.Count == 0) throw new IOException("Il server non risponde (" + s.Display + ").");
            int lost = chosen.Count(x => x < 0); if (lost > 0) res.Notes.Add($"{lost} prove di latenza su {chosen.Count} senza risposta.");
            (res.PingMinMs, res.PingMedianMs, res.JitterMs) = SpeedMath.Latency(lat);
            res.JitterRfcMs = SpeedMath.Rfc3550(lat);

            // Download
            var dlUrl = s.Engine == "LibreSpeed" ? WithParam(s.DlUrl, "ckSize=100") : s.DlUrl;
            (res.DownMbps, res.DownBytes, res.DownStreams, res.DownSeconds, res.DownStable) = await TimedAsync(o, ct, (n, p) => progress("Download", 10 + p * 45 / 100, n), async (count, tk) =>
            {
                using var r = await http.GetAsync(WithParam(dlUrl, Nonce()), HttpCompletionOption.ResponseHeadersRead, tk).ConfigureAwait(false);
                r.EnsureSuccessStatusCode();
                using var st = await r.Content.ReadAsStreamAsync(tk).ConfigureAwait(false);
                var buf = new byte[65536]; int k;
                while ((k = await st.ReadAsync(buf, tk).ConfigureAwait(false)) > 0) count(k);
            }).ConfigureAwait(false);

            // Upload
            var payload = new byte[o.UploadChunk];
            new Random(7).NextBytes(payload);   // dati non comprimibili
            (res.UpMbps, res.UpBytes, res.UpStreams, res.UpSeconds, res.UpStable) = await TimedAsync(o, ct, (n, p) => progress("Upload", 55 + p * 45 / 100, n), async (count, tk) =>
            {
                using var content = new CountingContent(payload, count);
                using var r = await http.PostAsync(WithParam(s.UlUrl, Nonce()), content, tk).ConfigureAwait(false);
                r.EnsureSuccessStatusCode();
            }).ConfigureAwait(false);
            res.Streams = Math.Max(res.DownStreams, res.UpStreams);
            progress("Completato", 100, 0);
            return res;
        }

        internal static string LibreSpeedIp(string txt)
        {
            try { using var d = JsonDocument.Parse(txt); if (d.RootElement.TryGetProperty("processedString", out var p)) return p.GetString() ?? ""; } catch (JsonException) { }
            var t = (txt ?? "").Trim(); return t.Length > 120 ? t.Substring(0, 120) : t;
        }

        private static string Short(Exception ex) => (ex.InnerException ?? ex).Message;

        /// <summary>
        /// Trasferimento a tempo (alpha14.2, adattivo): parte con o.Streams flussi; ogni 1,5 s, se la velocità dell'ultimo secondo è
        /// cresciuta di oltre il 5% dopo l'ultima aggiunta, aggiunge 4 flussi fino a o.MaxStreams (la linea non era ancora piena).
        /// Si ferma appena la velocità è stabile (3 finestre di 1 s entro ±5%, almeno MinSeconds) o a o.Seconds. Risultato:
        /// velocità sostenuta (SpeedMath.Sustained) sul tratto finale, esclusa la rampa di avvio.
        /// </summary>
        private static async Task<(double mbps, long bytes, int streams, double seconds, bool stable)> TimedAsync(SpeedOptions o, CancellationToken ct, Action<double, int> progress, Func<Action<int>, CancellationToken, Task> one)
        {
            long total = 0; var sw = Stopwatch.StartNew(); var tl = new List<(double t, long bytes)> { (0, 0) };
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            void Count(int n) => Interlocked.Add(ref total, n);
            var workers = new List<Task>();
            void AddWorkers(int n)
            {
                for (int k = 0; k < n; k++)
                    workers.Add(Task.Run(async () =>
                    {
                        while (!stop.IsCancellationRequested)
                        {
                            try { await one(Count, stop.Token).ConfigureAwait(false); }
                            catch (OperationCanceledException) { break; }
                            catch (Exception) when (!stop.IsCancellationRequested) { await Task.Delay(200, CancellationToken.None).ConfigureAwait(false); }
                        }
                    }));
            }
            int streams = Math.Max(1, o.Streams), max = o.AdaptiveStreams ? Math.Max(streams, o.MaxStreams) : streams;
            AddWorkers(streams);
            double nextCheck = o.GraceSeconds + 1.5, lastRate = -1; bool stable = false; double maxS = Math.Max(1, o.Seconds), minS = Math.Min(maxS, Math.Max(o.MinSeconds, o.GraceSeconds + 3));
            while (sw.Elapsed.TotalSeconds < maxS)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(250, CancellationToken.None).ConfigureAwait(false);
                var now = sw.Elapsed.TotalSeconds; tl.Add((now, Interlocked.Read(ref total)));
                var w = SpeedMath.Windows(tl, Math.Max(0, now - 1), 1.0, 1.0); var rate = w.Count > 0 ? w[^1].mbps : 0;
                if (now >= nextCheck)
                {
                    if (streams < max && (lastRate < 0 || rate > lastRate * 1.05)) { var add = Math.Min(4, max - streams); AddWorkers(add); streams += add; }
                    lastRate = rate; nextCheck = now + 1.5;
                }
                if (o.AdaptiveDuration && now >= minS && SpeedMath.IsStable(tl, o.GraceSeconds)) { stable = true; break; }
                var shown = now > o.GraceSeconds ? rate : 0;
                progress(shown, (int)Math.Min(100, 100 * now / maxS));
            }
            var end = sw.Elapsed.TotalSeconds; tl.Add((end, Interlocked.Read(ref total)));
            var (mbps, from) = SpeedMath.Sustained(tl, o.GraceSeconds);
            progress(mbps, 100);
            stop.Cancel();
            try { await Task.WhenAll(workers).ConfigureAwait(false); } catch { }
            ct.ThrowIfCancellationRequested();
            return (mbps, Interlocked.Read(ref total), streams, end, stable);
        }

        /// <summary>Corpo dell'upload che conta i byte mentre vengono effettivamente scritti sulla connessione.</summary>
        private sealed class CountingContent : HttpContent
        {
            private readonly byte[] _data; private readonly Action<int> _count;
            public CountingContent(byte[] data, Action<int> count) { _data = data; _count = count; Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream"); }
            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context) => await SerializeToStreamAsync(stream, context, CancellationToken.None).ConfigureAwait(false);
            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
            {
                const int step = 65536;
                for (int off = 0; off < _data.Length; off += step)
                {
                    var n = Math.Min(step, _data.Length - off);
                    await stream.WriteAsync(_data.AsMemory(off, n), ct).ConfigureAwait(false);
                    _count(n);
                }
            }
            protected override bool TryComputeLength(out long length) { length = _data.Length; return true; }
        }
    }
}
