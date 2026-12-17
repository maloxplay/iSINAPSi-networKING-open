// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace ISinapsiNetworking.Net.Cctv
{
    public sealed class OnvifProbeMatch
    {
        public string Ip = "", Endpoint = "";
        public List<string> XAddrs = new List<string>();
        public List<string> Scopes = new List<string>();
        public string Types = "";
        public string ScopeValue(string kind) { var pre = "onvif://www.onvif.org/" + kind + "/"; var s = Scopes.FirstOrDefault(x => x.StartsWith(pre, StringComparison.OrdinalIgnoreCase)); return s == null ? "" : Uri.UnescapeDataString(s.Substring(pre.Length)); }
        public bool IsRecorder => Types.Contains("NetworkVideoDisplay") || Scopes.Any(s => s.EndsWith("/type/NVR", StringComparison.OrdinalIgnoreCase) || s.Contains("/type/Network_Video_Recorder"));
    }

    public sealed class OnvifDeviceInfo { public string Manufacturer = "", Model = "", Firmware = "", Serial = "", HardwareId = ""; }

    public sealed class OnvifProfile
    {
        public string Token = "", Name = "", SourceToken = "", Encoding = "";
        public int Width, Height; public double Fps; public int BitrateKbps;
    }

    /// <summary>Errore SOAP ONVIF tradotto in un messaggio semplice.</summary>
    public sealed class OnvifException : Exception
    {
        public bool NotAuthorized { get; }
        public OnvifException(string msg, bool notAuthorized) : base(msg) { NotAuthorized = notAuthorized; }
    }

    /// <summary>ONVIF: WS-Discovery (UDP 3702) e chiamate SOAP 1.2 con WS-Security UsernameToken (PasswordDigest).</summary>
    public static class Onvif
    {
        public const string NsSoap = "http://www.w3.org/2003/05/soap-envelope";
        public const string NsDevice = "http://www.onvif.org/ver10/device/wsdl", NsMedia = "http://www.onvif.org/ver10/media/wsdl", NsSchema = "http://www.onvif.org/ver10/schema";
        const string NsWsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd", NsWsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

        // ---------------------------------------------------------------- WS-Discovery
        public static string ProbeMessage(Guid id) =>
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><e:Envelope xmlns:e=\"" + NsSoap + "\" xmlns:w=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\" xmlns:dn=\"http://www.onvif.org/ver10/network/wsdl\">" +
            "<e:Header><w:MessageID>uuid:" + id + "</w:MessageID><w:To e:mustUnderstand=\"true\">urn:schemas-xmlsoap-org:ws:2005:04:discovery</w:To><w:Action e:mustUnderstand=\"true\">http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</w:Action></e:Header>" +
            "<e:Body><d:Probe><d:Types>dn:NetworkVideoTransmitter</d:Types></d:Probe></e:Body></e:Envelope>";

        public static List<OnvifProbeMatch> ParseProbeMatches(string xml, string fromIp = "")
        {
            var list = new List<OnvifProbeMatch>();
            XDocument d; try { d = XDocument.Parse(xml); } catch { return list; }
            foreach (var pm in d.Descendants().Where(e => e.Name.LocalName == "ProbeMatch"))
            {
                var m = new OnvifProbeMatch { Ip = fromIp };
                m.Endpoint = pm.Descendants().FirstOrDefault(e => e.Name.LocalName == "Address")?.Value.Trim() ?? "";
                m.Types = pm.Elements().FirstOrDefault(e => e.Name.LocalName == "Types")?.Value.Trim() ?? "";
                m.Scopes = (pm.Elements().FirstOrDefault(e => e.Name.LocalName == "Scopes")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
                m.XAddrs = (pm.Elements().FirstOrDefault(e => e.Name.LocalName == "XAddrs")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (m.Ip.Length == 0) foreach (var x in m.XAddrs) if (Uri.TryCreate(x, UriKind.Absolute, out var u) && IPAddress.TryParse(u.Host, out var a) && a.AddressFamily == AddressFamily.InterNetwork) { m.Ip = u.Host; break; }
                list.Add(m);
            }
            return list;
        }

        /// <summary>Invia il Probe da ogni indirizzo IPv4 locale e raccoglie le risposte per <paramref name="ms"/> millisecondi.</summary>
        public static async Task<List<OnvifProbeMatch>> DiscoverAsync(IEnumerable<IPAddress> localAddresses, int ms = 3000, CancellationToken ct = default)
        {
            var found = new Dictionary<string, OnvifProbeMatch>();
            var tasks = new List<Task>();
            foreach (var la in localAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Distinct())
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        using var u = new UdpClient(new IPEndPoint(la, 0));
                        u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2);
                        var msg = Encoding.UTF8.GetBytes(ProbeMessage(Guid.NewGuid()));
                        var ep = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 3702);
                        await u.SendAsync(msg, msg.Length, ep); await Task.Delay(150, ct); await u.SendAsync(msg, msg.Length, ep);
                        var until = DateTime.UtcNow.AddMilliseconds(ms);
                        while (DateTime.UtcNow < until && !ct.IsCancellationRequested)
                        {
                            var left = until - DateTime.UtcNow; if (left <= TimeSpan.Zero) break;
                            var rr = await ProbeUtil.ReceiveAsync(u, (int)Math.Ceiling(left.TotalMilliseconds), ct).ConfigureAwait(false); // 16.16: timeout tramite token, ricezione sempre attesa
                            if (rr == null) break;
                            var r = rr.Value;
                            foreach (var m in ParseProbeMatches(Encoding.UTF8.GetString(r.Buffer), r.RemoteEndPoint.Address.ToString()))
                                lock (found) found[m.Ip] = m;
                        }
                    }
                    catch (Exception ex) when (ex is SocketException || ex is OperationCanceledException || ex is ObjectDisposedException) { }
                }, ct));
            await Task.WhenAll(tasks);
            return found.Values.ToList();
        }

        // ---------------------------------------------------------------- SOAP
        public static string PasswordDigest(byte[] nonce, string created, string password)
        {
            var c = Encoding.UTF8.GetBytes(created); var p = Encoding.UTF8.GetBytes(password ?? "");
            var all = new byte[nonce.Length + c.Length + p.Length];
            Buffer.BlockCopy(nonce, 0, all, 0, nonce.Length); Buffer.BlockCopy(c, 0, all, nonce.Length, c.Length); Buffer.BlockCopy(p, 0, all, nonce.Length + c.Length, p.Length);
            return Convert.ToBase64String(SHA1.HashData(all));
        }

        static string X(string s) => System.Security.SecurityElement.Escape(s ?? "") ?? "";

        /// <summary>Busta SOAP 1.2; con credenziali aggiunge UsernameToken digest. <paramref name="clockOffset"/> corregge l'ora dell'apparato.</summary>
        public static string Envelope(string body, CctvCredentials? cred, TimeSpan clockOffset = default, byte[]? nonce = null, DateTime? now = null)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><s:Envelope xmlns:s=\"" + NsSoap + "\">");
            if (cred != null && !cred.IsEmpty)
            {
                nonce ??= RandomNumberGenerator.GetBytes(16);
                var created = ((now ?? DateTime.UtcNow) + clockOffset).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
                sb.Append("<s:Header><Security s:mustUnderstand=\"1\" xmlns=\"").Append(NsWsse).Append("\"><UsernameToken><Username>").Append(X(cred.User)).Append("</Username>")
                  .Append("<Password Type=\"http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest\">").Append(PasswordDigest(nonce, created, cred.Password)).Append("</Password>")
                  .Append("<Nonce EncodingType=\"http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary\">").Append(Convert.ToBase64String(nonce)).Append("</Nonce>")
                  .Append("<Created xmlns=\"").Append(NsWsu).Append("\">").Append(created).Append("</Created></UsernameToken></Security></s:Header>");
            }
            return sb.Append("<s:Body>").Append(body).Append("</s:Body></s:Envelope>").ToString();
        }

        public static string BodyGetSystemDateAndTime => "<GetSystemDateAndTime xmlns=\"" + NsDevice + "\"/>";
        public static string BodyGetDeviceInformation => "<GetDeviceInformation xmlns=\"" + NsDevice + "\"/>";
        public static string BodyGetCapabilities => "<GetCapabilities xmlns=\"" + NsDevice + "\"><Category>All</Category></GetCapabilities>";
        public static string BodyGetProfiles => "<GetProfiles xmlns=\"" + NsMedia + "\"/>";
        public static string BodyGetStreamUri(string token) => "<GetStreamUri xmlns=\"" + NsMedia + "\"><StreamSetup><Stream xmlns=\"" + NsSchema + "\">RTP-Unicast</Stream><Transport xmlns=\"" + NsSchema + "\"><Protocol>RTSP</Protocol></Transport></StreamSetup><ProfileToken>" + X(token) + "</ProfileToken></GetStreamUri>";
        public static string BodyGetSnapshotUri(string token) => "<GetSnapshotUri xmlns=\"" + NsMedia + "\"><ProfileToken>" + X(token) + "</ProfileToken></GetSnapshotUri>";

        static XElement? D(XContainer x, string local) => x.Descendants().FirstOrDefault(e => e.Name.LocalName == local);
        static string V(XContainer x, string local) => D(x, local)?.Value.Trim() ?? "";

        /// <summary>Controlla il Fault SOAP e restituisce il Body.</summary>
        public static XElement CheckFault(string xml)
        {
            XDocument d;
            try { d = XDocument.Parse(xml); } catch (Exception ex) { throw new OnvifException("risposta ONVIF non leggibile: " + ex.Message, false); }
            var f = D(d, "Fault");
            if (f != null)
            {
                var all = string.Join(" ", f.Descendants().Where(e => e.Name.LocalName == "Value" || e.Name.LocalName == "Text").Select(e => e.Value));
                bool na = all.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase) || all.Contains("FailedAuthentication", StringComparison.OrdinalIgnoreCase) || all.Contains("Sender not Authorized", StringComparison.OrdinalIgnoreCase);
                throw new OnvifException(na ? "password errata (ONVIF)" : "l'apparato ha rifiutato la richiesta ONVIF: " + all.Trim(), na);
            }
            return D(d, "Body") ?? d.Root!;
        }

        public static DateTime? ParseSystemDateAndTime(string xml)
        {
            var b = CheckFault(xml); var u = D(b, "UTCDateTime"); if (u == null) return null;
            int G(string n) => int.TryParse(V(u, n), out var i) ? i : 0;
            try { return new DateTime(G("Year"), G("Month"), G("Day"), G("Hour"), G("Minute"), G("Second"), DateTimeKind.Utc); } catch { return null; }
        }

        public static OnvifDeviceInfo ParseDeviceInformation(string xml)
        {
            var b = CheckFault(xml);
            return new OnvifDeviceInfo { Manufacturer = V(b, "Manufacturer"), Model = V(b, "Model"), Firmware = V(b, "FirmwareVersion"), Serial = V(b, "SerialNumber"), HardwareId = V(b, "HardwareId") };
        }

        /// <summary>Indirizzo del servizio Media da GetCapabilities.</summary>
        public static string ParseMediaXAddr(string xml)
        {
            var b = CheckFault(xml); var m = D(b, "Media");
            return m == null ? "" : V(m, "XAddr");
        }

        public static List<OnvifProfile> ParseProfiles(string xml)
        {
            var b = CheckFault(xml); var list = new List<OnvifProfile>();
            foreach (var p in b.Descendants().Where(e => e.Name.LocalName == "Profiles"))
            {
                var pr = new OnvifProfile { Token = (string?)p.Attribute("token") ?? "", Name = p.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value.Trim() ?? "" };
                var vsc = p.Elements().FirstOrDefault(e => e.Name.LocalName == "VideoSourceConfiguration");
                if (vsc != null) pr.SourceToken = V(vsc, "SourceToken");
                var vec = p.Elements().FirstOrDefault(e => e.Name.LocalName == "VideoEncoderConfiguration");
                if (vec != null)
                {
                    pr.Encoding = V(vec, "Encoding").ToUpperInvariant() switch { "H264" => "H264", "H265" => "H265", "JPEG" => "MJPEG", var x => x };
                    var res = D(vec, "Resolution"); if (res != null) { int.TryParse(V(res, "Width"), out pr.Width); int.TryParse(V(res, "Height"), out pr.Height); }
                    var rc = D(vec, "RateControl"); if (rc != null) { double.TryParse(V(rc, "FrameRateLimit"), NumberStyles.Float, CultureInfo.InvariantCulture, out pr.Fps); int.TryParse(V(rc, "BitrateLimit"), out pr.BitrateKbps); }
                }
                if (pr.Token.Length > 0) list.Add(pr);
            }
            return list;
        }

        public static string ParseUri(string xml) { var b = CheckFault(xml); var mu = D(b, "MediaUri"); return mu == null ? "" : V(mu, "Uri"); }

        /// <summary>Raggruppa i profili per sorgente video (= canale): principale = risoluzione maggiore, secondario = la successiva.</summary>
        public static List<(int channel, OnvifProfile main, OnvifProfile? sub)> GroupChannels(List<OnvifProfile> profiles)
        {
            var res = new List<(int, OnvifProfile, OnvifProfile?)>(); int n = 0;
            foreach (var g in profiles.GroupBy(p => p.SourceToken.Length > 0 ? p.SourceToken : "_"))
            {
                var ordered = g.OrderByDescending(p => (long)p.Width * p.Height).ThenBy(p => p.Token).ToList();
                var main = ordered[0];
                var sub = ordered.Skip(1).FirstOrDefault(p => (long)p.Width * p.Height < (long)main.Width * main.Height) ?? ordered.Skip(1).FirstOrDefault();
                res.Add((++n, main, sub));
            }
            return res;
        }

        /// <summary>Client SOAP: invio con HTTP (Basic/Digest in più al token, per gli apparati che lo chiedono).</summary>
        public sealed class Client
        {
            public string DeviceXAddr; public string MediaXAddr = ""; public CctvCredentials? Cred; public TimeSpan ClockOffset;
            public Func<string, string, CancellationToken, Task<string>>? PostOverride;   // test
            public Client(string deviceXAddr, CctvCredentials? cred) { DeviceXAddr = deviceXAddr; Cred = cred; }

            public async Task<string> PostAsync(string url, string body, bool auth, CancellationToken ct)
            {
                var env = Envelope(body, auth ? Cred : null, ClockOffset);
                if (PostOverride != null) return await PostOverride(url, env, ct);
                var r = await CctvHttp.SendAsync("POST", url, Encoding.UTF8.GetBytes(env), "application/soap+xml; charset=utf-8", auth ? Cred : null, ct);
                if (r.Status == 401) throw new OnvifException("password errata (ONVIF)", true);
                if (r.Status != 200 && r.Status != 400 && r.Status != 500) throw new OnvifException($"servizio ONVIF non disponibile (HTTP {r.Status})", false);
                return r.BodyText;
            }

            public async Task SyncClockAsync(CancellationToken ct)
            {
                try { var t = ParseSystemDateAndTime(await PostAsync(DeviceXAddr, BodyGetSystemDateAndTime, false, ct)); if (t.HasValue) ClockOffset = t.Value - DateTime.UtcNow; } catch (OnvifException) { }
            }
            public async Task<OnvifDeviceInfo> DeviceInfoAsync(CancellationToken ct) => ParseDeviceInformation(await PostAsync(DeviceXAddr, BodyGetDeviceInformation, true, ct));
            public async Task<string> MediaAsync(CancellationToken ct) { if (MediaXAddr.Length == 0) MediaXAddr = ParseMediaXAddr(await PostAsync(DeviceXAddr, BodyGetCapabilities, true, ct)); if (MediaXAddr.Length == 0) MediaXAddr = DeviceXAddr; return MediaXAddr; }
            public async Task<List<OnvifProfile>> ProfilesAsync(CancellationToken ct) => ParseProfiles(await PostAsync(await MediaAsync(ct), BodyGetProfiles, true, ct));
            public async Task<string> StreamUriAsync(string token, CancellationToken ct) => ParseUri(await PostAsync(await MediaAsync(ct), BodyGetStreamUri(token), true, ct));
            public async Task<string> SnapshotUriAsync(string token, CancellationToken ct) => ParseUri(await PostAsync(await MediaAsync(ct), BodyGetSnapshotUri(token), true, ct));
        }
    }
}
