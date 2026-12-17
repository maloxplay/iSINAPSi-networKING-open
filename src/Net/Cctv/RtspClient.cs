// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net.Cctv
{
    /// <summary>Risposta RTSP o HTTP minima.</summary>
    public sealed class WireResponse
    {
        public int Status;
        public string Reason = "";
        public readonly List<(string name, string value)> Headers = new List<(string, string)>();
        public byte[] Body = Array.Empty<byte>();
        public string BodyText => Encoding.UTF8.GetString(Body);
        public IEnumerable<string> All(string name) => Headers.Where(h => h.name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.value);
        public string Get(string name) => All(name).FirstOrDefault() ?? "";

        /// <summary>Legge intestazioni fino alla riga vuota e il corpo secondo Content-Length (massimo 1 MB).</summary>
        public static async Task<WireResponse> ReadAsync(Stream s, CancellationToken ct, int maxBody = 1 << 20)
        {
            var head = new List<byte>(); var one = new byte[1];
            while (true)
            {
                int n = await s.ReadAsync(one, 0, 1, ct); if (n == 0) break;
                head.Add(one[0]);
                int c = head.Count; if (c >= 4 && head[c - 1] == '\n' && head[c - 2] == '\r' && head[c - 3] == '\n' && head[c - 4] == '\r') break;
                if (c > 64 * 1024) throw new InvalidDataException("intestazioni troppo lunghe");
            }
            var r = Parse(Encoding.ASCII.GetString(head.ToArray()));
            if (int.TryParse(r.Get("Content-Length"), out var len) && len > 0)
            {
                len = Math.Min(len, maxBody); var body = new byte[len]; int got = 0;
                while (got < len) { int n = await s.ReadAsync(body, got, len - got, ct); if (n == 0) break; got += n; }
                r.Body = got == len ? body : body.Take(got).ToArray();
            }
            return r;
        }

        public static WireResponse Parse(string head)
        {
            var r = new WireResponse();
            var lines = head.Replace("\r\n", "\n").Split('\n');
            if (lines.Length > 0)
            {
                var p = lines[0].Split(' ', 3);
                if (p.Length >= 2 && (p[0].StartsWith("RTSP/") || p[0].StartsWith("HTTP/")) && int.TryParse(p[1], out var st)) { r.Status = st; r.Reason = p.Length > 2 ? p[2].Trim() : ""; }
            }
            foreach (var l in lines.Skip(1)) { var i = l.IndexOf(':'); if (i > 0) r.Headers.Add((l.Substring(0, i).Trim(), l.Substring(i + 1).Trim())); }
            return r;
        }
    }

    /// <summary>Esito della verifica RTSP con un messaggio comprensibile anche senza conoscere RTSP.</summary>
    public sealed class RtspCheck
    {
        public bool Ok;
        public int Status;
        /// <summary>ok | porta-chiusa | timeout | password | percorso | non-rtsp | errore</summary>
        public string Kind = "";
        public string Message = "";
        public string Sdp = "";
        public SdpMedia? Video;
        public bool Audio;
        public string Server = "";
    }

    /// <summary>Client RTSP nativo (RFC 2326): solo OPTIONS e DESCRIBE, con autenticazione Basic e Digest. Nessun flusso video ricevuto.</summary>
    public static class RtspClient
    {
        public static int TimeoutMs = 4000;

        public static string Request(string method, string url, int cseq, string? auth, string? extra = null)
        {
            var sb = new StringBuilder();
            sb.Append(method).Append(' ').Append(url).Append(" RTSP/1.0\r\nCSeq: ").Append(cseq).Append("\r\nUser-Agent: iSINAPSi-networKING\r\n");
            if (method == "DESCRIBE") sb.Append("Accept: application/sdp\r\n");
            if (auth != null) sb.Append("Authorization: ").Append(auth).Append("\r\n");
            if (extra != null) sb.Append(extra);
            return sb.Append("\r\n").ToString();
        }

        /// <summary>DESCRIBE con autenticazione: prima senza credenziali, poi con quelle richieste dalla sfida (Digest preferito).</summary>
        public static async Task<RtspCheck> DescribeAsync(string url, CctvCredentials? cred, CancellationToken ct = default)
        {
            var res = new RtspCheck();
            if (!CctvUrl.TryParse(url, out var scheme, out var host, out var port, out _)) { res.Kind = "errore"; res.Message = "indirizzo non valido"; return res; }
            var clean = CctvUrl.Strip(url);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeoutMs * 3);
            TcpClient tcp = new TcpClient();
            try
            {
                try { await ProbeUtil.ConnectAsync(tcp, host, port, TimeoutMs, cts.Token); }
                catch (SocketException) { res.Kind = "porta-chiusa"; res.Message = $"porta RTSP {port} chiusa o apparato spento"; return res; }
                catch (TimeoutException) { res.Kind = "timeout"; res.Message = $"nessuna risposta sulla porta {port} (firewall o apparato spento)"; return res; }
                Stream s = tcp.GetStream();
                if (scheme == "rtsps")
                {
                    // apparati locali con certificato autofirmato: si accetta per la sola lettura della descrizione
                    var ssl = new SslStream(s, false, (a, b, c, d) => true);
                    await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token); s = ssl;
                }
                int cseq = 1; string? auth = null; CctvAuthChallenge? ch = null; int nc = 0;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    var req = Encoding.ASCII.GetBytes(Request("DESCRIBE", clean, cseq++, auth));
                    await s.WriteAsync(req, 0, req.Length, cts.Token);
                    var r = await WireResponse.ReadAsync(s, cts.Token);
                    res.Status = r.Status; res.Server = r.Get("Server");
                    if (r.Status == 0) { res.Kind = "non-rtsp"; res.Message = "sulla porta risponde un servizio che non è RTSP"; return res; }
                    if (r.Status == 401)
                    {
                        if (cred == null || cred.IsEmpty) { res.Kind = "password"; res.Message = "servono utente e password"; return res; }
                        var nch = CctvAuthChallenge.Pick(r.All("WWW-Authenticate"));
                        if (nch == null) { res.Kind = "password"; res.Message = "metodo di autenticazione non supportato"; return res; }
                        if (auth != null && !(nch.Stale)) { res.Kind = "password"; res.Message = "password errata (o utente senza permesso su questo canale)"; return res; }
                        ch = nch; nc = 0; auth = ch.Authorization("DESCRIBE", clean, cred, ++nc); continue;
                    }
                    if (r.Status == 200)
                    {
                        res.Ok = true; res.Kind = "ok"; res.Sdp = r.BodyText; res.Video = SdpParser.Video(res.Sdp); res.Audio = SdpParser.HasAudio(res.Sdp);
                        res.Message = "flusso disponibile" + (res.Video != null && res.Video.Codec.Length > 0 ? " (" + res.Video.Codec + (res.Video.Width > 0 ? " " + res.Video.Width + "x" + res.Video.Height : "") + ")" : "");
                        return res;
                    }
                    if (r.Status == 404 || r.Status == 400 || r.Status == 454) { res.Kind = "percorso"; res.Message = "percorso non trovato su questo apparato"; return res; }
                    if (r.Status == 403) { res.Kind = "password"; res.Message = "accesso negato: l'utente non ha il permesso di vedere questo canale"; return res; }
                    if (r.Status == 453 || r.Status == 503) { res.Kind = "errore"; res.Message = "apparato occupato (troppi collegamenti aperti)"; return res; }
                    res.Kind = "errore"; res.Message = $"risposta {r.Status} {r.Reason}"; return res;
                }
                res.Kind = "password"; res.Message = "password errata"; return res;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { res.Kind = "timeout"; res.Message = "l'apparato non ha risposto in tempo"; return res; }
            catch (Exception ex) when (ex is IOException || ex is SocketException || ex is InvalidDataException || ex is System.Security.Authentication.AuthenticationException) { res.Kind = "errore"; res.Message = "collegamento interrotto: " + ex.Message; return res; }
            finally { tcp.Dispose(); }
        }
        /// <summary>OPTIONS senza credenziali (16.15): conferma che sulla porta parla davvero RTSP. Restituisce (risposta RTSP, intestazione Server).</summary>
        public static async Task<(bool rtsp, string server)> OptionsAsync(string host, int port, CancellationToken ct = default)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeoutMs);
            using var tcp = new TcpClient();
            try
            {
                await ProbeUtil.ConnectAsync(tcp, host, port, TimeoutMs, cts.Token);
                var s = tcp.GetStream();
                var req = Encoding.ASCII.GetBytes(Request("OPTIONS", $"rtsp://{host}:{port}/", 1, null));
                await s.WriteAsync(req, 0, req.Length, cts.Token);
                var r = await WireResponse.ReadAsync(s, cts.Token);
                return (r.Status > 0, r.Get("Server"));
            }
            catch (Exception) { return (false, ""); }
        }

    }

    /// <summary>HTTP minimo con Basic/Digest (SOAP ONVIF, istantanee, banner), senza dipendenze esterne.</summary>
    public static class CctvHttp
    {
        public static int TimeoutMs = 5000;

        public static async Task<WireResponse> SendAsync(string method, string url, byte[]? body, string contentType, CctvCredentials? cred, CancellationToken ct = default, int maxBody = 4 << 20)
        {
            if (!CctvUrl.TryParse(url, out var scheme, out var host, out var port, out var pq)) throw new ArgumentException("URL non valido");
            string? auth = null; CctvAuthChallenge? ch = null; WireResponse r = new WireResponse();
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeoutMs);
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(host, port, cts.Token);
                Stream s = tcp.GetStream();
                if (scheme == "https") { var ssl = new SslStream(s, false, (a, b, c, d) => true); await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token); s = ssl; }
                var sb = new StringBuilder();
                sb.Append(method).Append(' ').Append(pq).Append(" HTTP/1.1\r\nHost: ").Append(host).Append(port == 80 || port == 443 ? "" : ":" + port).Append("\r\nUser-Agent: iSINAPSi-networKING\r\nConnection: close\r\n");
                if (auth != null) sb.Append("Authorization: ").Append(auth).Append("\r\n");
                if (body != null) sb.Append("Content-Type: ").Append(contentType).Append("\r\nContent-Length: ").Append(body.Length).Append("\r\n");
                sb.Append("\r\n");
                var hb = Encoding.ASCII.GetBytes(sb.ToString()); await s.WriteAsync(hb, 0, hb.Length, cts.Token);
                if (body != null) await s.WriteAsync(body, 0, body.Length, cts.Token);
                r = await ReadHttpAsync(s, cts.Token, maxBody);
                if (r.Status == 401 && auth == null && cred != null && !cred.IsEmpty && (ch = CctvAuthChallenge.Pick(r.All("WWW-Authenticate"))) != null) { auth = ch.Authorization(method, pq, cred); continue; }
                break;
            }
            return r;
        }

        static async Task<WireResponse> ReadHttpAsync(Stream s, CancellationToken ct, int maxBody)
        {
            var r = await WireResponse.ReadAsync(s, ct, maxBody);
            if (r.Body.Length == 0 && r.Get("Content-Length").Length == 0)
            {
                using var ms = new MemoryStream(); var buf = new byte[8192];
                while (ms.Length < maxBody) { int n; try { n = await s.ReadAsync(buf, 0, buf.Length, ct); } catch (IOException) { break; } if (n == 0) break; ms.Write(buf, 0, n); }
                var b = ms.ToArray();
                r.Body = r.Get("Transfer-Encoding").Equals("chunked", StringComparison.OrdinalIgnoreCase) ? Dechunk(b) : b;
            }
            return r;
        }

        public static byte[] Dechunk(byte[] b)
        {
            using var o = new MemoryStream(); int i = 0;
            while (i < b.Length)
            {
                int e = i; while (e + 1 < b.Length && !(b[e] == '\r' && b[e + 1] == '\n')) e++;
                var hex = Encoding.ASCII.GetString(b, i, e - i).Split(';')[0].Trim();
                if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var n) || n <= 0) break;
                i = e + 2; if (i + n > b.Length) n = b.Length - i; o.Write(b, i, n); i += n + 2;
            }
            return o.ToArray();
        }
    }
}
