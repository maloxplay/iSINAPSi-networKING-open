// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ISinapsiNetworking.Net.Cctv
{
    /// <summary>Flusso video di un canale (principale o secondario), con l'origine del dato: niente valori inventati.</summary>
    public sealed class CctvStream
    {
        public string Kind = "main";            // main | sub
        public string Url = "";                 // senza credenziali
        public string Codec = "";
        public int Width, Height;
        public double Fps;
        public int BitrateKbps;
        /// <summary>onvif | modello | manuale | registratore | appreso</summary>
        public string Source = "";
        /// <summary>null = non verificato; true = DESCRIBE 200; false = verifica fallita.</summary>
        public bool? Verified;
        public string VerifyNote = "";
        public string ProfileToken = "";
        public string Resolution => Width > 0 && Height > 0 ? Width + "x" + Height : "";
    }

    public sealed class CctvChannel
    {
        public int Number = 1;
        public string Name = "";
        public CctvStream? Main, Sub;
        public string SnapshotUri = "";
        public IEnumerable<CctvStream> Streams() { if (Main != null) yield return Main; if (Sub != null) yield return Sub; }
    }

    /// <summary>Telecamera, NVR o DVR trovato (o inserito a mano).</summary>
    public sealed class CctvDevice
    {
        public string Ip = "";
        public string Mac = "";
        public string VendorId = "";            // id nel database dei modelli
        public string Vendor = "";              // nome leggibile
        public string Model = "", Firmware = "", Serial = "", HardwareId = "";
        public string Name = "";
        public bool IsRecorder;
        public int RtspPort = 554, HttpPort = 80;
        public string OnvifXAddr = "";
        public readonly List<int> OpenPorts = new List<int>();
        public readonly List<string> Evidence = new List<string>();   // da dove viene il riconoscimento
        public readonly List<CctvChannel> Channels = new List<CctvChannel>();
        /// <summary>Riferimento alle credenziali (es. «cred1»), mai la password: serve al futuro assistente di migrazione.</summary>
        public string CredRef = "";
        public bool Confirmed;                   // 16.15: ONVIF ha risposto oppure RTSP risponde sulla porta 554/8554
        public string RtspServer = "";
        public bool MacOnlyCamera;               // 16.15: riconosciuta dal MAC di un produttore di telecamere, senza streaming locale attivo
        public bool OnvifActive, RtspActive, HttpActive;           // intestazione Server della risposta RTSP
        public string DefaultCredWarning = "";  // avviso password di fabbrica (solo testo, mai la password)
        public string Notes = "";
        public string Label => (Name.Length > 0 ? Name : (Vendor.Length > 0 ? Vendor + " " : "") + (Model.Length > 0 ? Model : "")).Trim() is var s && s.Length > 0 ? s : Ip;
    }

    /// <summary>Credenziali inserite dal tecnico: tenute solo in memoria, mai salvate su disco.</summary>
    public sealed class CctvCredentials
    {
        public string User = "", Password = "";
        public bool IsEmpty => User.Length == 0;
        public CctvCredentials() { }
        public CctvCredentials(string u, string p) { User = u ?? ""; Password = p ?? ""; }
    }

    public static class CctvUrl
    {
        /// <summary>Codifica solo i caratteri riservati nelle credenziali (RFC 3986 userinfo).</summary>
        public static string EncodeUserInfo(string s)
        {
            var sb = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(s ?? ""))
            {
                char c = (char)b;
                if (b < 128 && (char.IsLetterOrDigit(c) || "-._~!$&'()*+,;=".IndexOf(c) >= 0)) sb.Append(c);
                else sb.Append('%').Append(b.ToString("X2"));
            }
            return sb.ToString();
        }

        /// <summary>Compone l'URL; con <paramref name="cred"/> nullo restituisce l'URL senza credenziali.</summary>
        public static string Build(string scheme, string host, int port, string path, CctvCredentials? cred = null, int defaultPort = 554)
        {
            if (string.IsNullOrEmpty(path)) path = "/";
            if (!path.StartsWith("/")) path = "/" + path;
            var ui = cred != null && !cred.IsEmpty ? EncodeUserInfo(cred.User) + ":" + EncodeUserInfo(cred.Password) + "@" : "";
            var h = host.Contains(':') && !host.StartsWith("[") ? "[" + host + "]" : host;
            return scheme + "://" + ui + h + (port > 0 && port != defaultPort ? ":" + port : port == defaultPort && scheme == "rtsp" ? ":" + port : "") + path;
        }

        /// <summary>Inserisce credenziali (o segnaposto) in un URL che non le ha.</summary>
        public static string WithUserInfo(string url, string userEnc, string passEnc)
        {
            var i = url.IndexOf("://", StringComparison.Ordinal); if (i < 0) return url;
            var rest = url.Substring(i + 3);
            var at = rest.IndexOf('@'); var slash = rest.IndexOf('/');
            if (at >= 0 && (slash < 0 || at < slash)) rest = rest.Substring(at + 1);
            return url.Substring(0, i + 3) + userEnc + ":" + passEnc + "@" + rest;
        }

        /// <summary>URL pronto all'uso: credenziali (o segnaposto già codificati) nell'host e nei segnaposto {user}/{pass} del percorso.
        /// <paramref name="cred"/> nullo e segnaposto vuoti = URL senza credenziali.</summary>
        public static string Apply(string url, CctvCredentials? cred, string userPh = "", string passPh = "")
        {
            string u = cred != null && !cred.IsEmpty ? EncodeUserInfo(cred.User) : userPh, p = cred != null && !cred.IsEmpty ? EncodeUserInfo(cred.Password) : passPh;
            var bare = Strip(url);
            var withPath = bare.Replace("{user}", u.Length > 0 ? u : "UTENTE").Replace("{pass}", p.Length > 0 || u.Length > 0 ? p : "PASSWORD");
            return u.Length > 0 ? WithUserInfo(withPath, u, p) : withPath;
        }

        /// <summary>Toglie le credenziali da un URL (per log, rapporti e XML).</summary>
        public static string Strip(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            var i = url.IndexOf("://", StringComparison.Ordinal); if (i < 0) return url;
            var rest = url.Substring(i + 3); var at = rest.IndexOf('@'); var slash = rest.IndexOf('/');
            if (at >= 0 && (slash < 0 || at < slash)) return url.Substring(0, i + 3) + rest.Substring(at + 1);
            return url;
        }

        public static bool TryParse(string url, out string scheme, out string host, out int port, out string pathAndQuery)
        {
            scheme = host = pathAndQuery = ""; port = 0;
            try
            {
                var u = new Uri(Strip(url));
                scheme = u.Scheme; host = u.Host.Trim('[', ']'); port = u.IsDefaultPort || u.Port <= 0 ? (scheme == "rtsps" ? 322 : scheme == "rtsp" ? 554 : scheme == "https" ? 443 : 80) : u.Port;
                pathAndQuery = u.PathAndQuery; return true;
            }
            catch { return false; }
        }
    }

    /// <summary>Autenticazione Basic e Digest (RFC 2617 / RFC 7616, MD5 e SHA-256, qop=auth) per RTSP e HTTP.</summary>
    public sealed class CctvAuthChallenge
    {
        public string Scheme = "";              // Basic | Digest
        public string Realm = "", Nonce = "", Opaque = "", Algorithm = "MD5", Qop = "";
        public bool Stale;

        /// <summary>Legge una o più intestazioni WWW-Authenticate e preferisce Digest a Basic.</summary>
        public static CctvAuthChallenge? Pick(IEnumerable<string> headers)
        {
            var all = headers.Where(h => !string.IsNullOrWhiteSpace(h)).Select(Parse).Where(c => c != null).Select(c => c!).ToList();
            return all.FirstOrDefault(c => c.Scheme == "Digest" && c.Algorithm.StartsWith("SHA-256", StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(c => c.Scheme == "Digest") ?? all.FirstOrDefault(c => c.Scheme == "Basic");
        }

        public static CctvAuthChallenge? Parse(string header)
        {
            header = header.Trim();
            var sp = header.IndexOf(' ');
            var scheme = sp < 0 ? header : header.Substring(0, sp);
            var c = new CctvAuthChallenge();
            if (scheme.Equals("Digest", StringComparison.OrdinalIgnoreCase)) c.Scheme = "Digest";
            else if (scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)) c.Scheme = "Basic";
            else return null;
            var p = Params(sp < 0 ? "" : header.Substring(sp + 1));
            p.TryGetValue("realm", out c.Realm!); c.Realm ??= "";
            p.TryGetValue("nonce", out c.Nonce!); c.Nonce ??= "";
            p.TryGetValue("opaque", out c.Opaque!); c.Opaque ??= "";
            if (p.TryGetValue("algorithm", out var a) && a.Length > 0) c.Algorithm = a;
            if (p.TryGetValue("qop", out var q)) c.Qop = q.Split(',').Select(x => x.Trim()).Contains("auth") ? "auth" : "";
            c.Stale = p.TryGetValue("stale", out var st) && st.Equals("true", StringComparison.OrdinalIgnoreCase);
            return c;
        }

        static Dictionary<string, string> Params(string s)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            while (i < s.Length)
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == ',')) i++;
                int eq = s.IndexOf('=', i); if (eq < 0) break;
                var key = s.Substring(i, eq - i).Trim(); i = eq + 1;
                string val;
                if (i < s.Length && s[i] == '"')
                {
                    var sb = new StringBuilder(); i++;
                    while (i < s.Length && s[i] != '"') { if (s[i] == '\\' && i + 1 < s.Length) i++; sb.Append(s[i]); i++; }
                    i++; val = sb.ToString();
                }
                else { int e = s.IndexOf(',', i); if (e < 0) e = s.Length; val = s.Substring(i, e - i).Trim(); i = e; }
                d[key] = val;
            }
            return d;
        }

        public static string Hex(HashAlgorithm h, string s) => Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

        /// <summary>Valore dell'intestazione Authorization. <paramref name="uri"/> = URI della richiesta senza credenziali.</summary>
        public string Authorization(string method, string uri, CctvCredentials cred, int nc = 1, string? cnonce = null)
        {
            if (Scheme == "Basic") return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(cred.User + ":" + cred.Password));
            using HashAlgorithm h = Algorithm.StartsWith("SHA-256", StringComparison.OrdinalIgnoreCase) ? SHA256.Create() : MD5.Create();
            cnonce ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            var ha1 = Hex(h, cred.User + ":" + Realm + ":" + cred.Password);
            if (Algorithm.EndsWith("-sess", StringComparison.OrdinalIgnoreCase)) ha1 = Hex(h, ha1 + ":" + Nonce + ":" + cnonce);
            var ha2 = Hex(h, method + ":" + uri);
            var ncs = nc.ToString("x8");
            var resp = Qop == "auth" ? Hex(h, ha1 + ":" + Nonce + ":" + ncs + ":" + cnonce + ":auth:" + ha2) : Hex(h, ha1 + ":" + Nonce + ":" + ha2);
            var sb = new StringBuilder("Digest ");
            sb.Append("username=\"").Append(cred.User).Append("\", realm=\"").Append(Realm).Append("\", nonce=\"").Append(Nonce).Append("\", uri=\"").Append(uri).Append("\", response=\"").Append(resp).Append('"');
            if (!Algorithm.Equals("MD5", StringComparison.OrdinalIgnoreCase)) sb.Append(", algorithm=").Append(Algorithm);
            if (Opaque.Length > 0) sb.Append(", opaque=\"").Append(Opaque).Append('"');
            if (Qop == "auth") sb.Append(", qop=auth, nc=").Append(ncs).Append(", cnonce=\"").Append(cnonce).Append('"');
            return sb.ToString();
        }
    }

    /// <summary>Una traccia della descrizione SDP.</summary>
    public sealed class SdpMedia
    {
        public string Type = "";                // video | audio | application
        public int PayloadType = -1;
        public string Codec = "";               // H264, H265, MJPEG, PCMA, AAC...
        public int ClockRate;
        public string Fmtp = "", Control = "";
        public int Width, Height;
        public double Fps;
        public int BitrateKbps;
    }

    /// <summary>Parser SDP (RFC 4566) con lettura di risoluzione da a=framesize / a=x-dimensions o dagli SPS H.264/H.265 in fmtp.</summary>
    public static class SdpParser
    {
        public static List<SdpMedia> Parse(string sdp)
        {
            var list = new List<SdpMedia>(); SdpMedia? cur = null; double sessionFps = 0;
            foreach (var raw in (sdp ?? "").Split('\n'))
            {
                var line = raw.TrimEnd('\r').Trim(); if (line.Length < 2 || line[1] != '=') continue;
                var v = line.Substring(2);
                if (line[0] == 'm')
                {
                    var p = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    cur = new SdpMedia { Type = p.Length > 0 ? p[0] : "" };
                    if (p.Length > 3 && int.TryParse(p[3], out var pt)) { cur.PayloadType = pt; if (pt == 26) { cur.Codec = "MJPEG"; cur.ClockRate = 90000; } else if (pt == 0) cur.Codec = "PCMU"; else if (pt == 8) cur.Codec = "PCMA"; }
                    list.Add(cur); continue;
                }
                if (line[0] == 'b' && cur != null && v.StartsWith("AS:") && int.TryParse(v.Substring(3), out var bw)) { cur.BitrateKbps = bw; continue; }
                if (line[0] != 'a') continue;
                var colon = v.IndexOf(':'); var key = colon < 0 ? v : v.Substring(0, colon); var val = colon < 0 ? "" : v.Substring(colon + 1).Trim();
                if (cur == null) { if ((key == "framerate" || key == "x-framerate") && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var sf)) sessionFps = sf; continue; }
                switch (key)
                {
                    case "rtpmap":
                    {
                        var sp = val.IndexOf(' '); if (sp < 0) break;
                        if (!int.TryParse(val.Substring(0, sp), out var pt) || (cur.PayloadType >= 0 && pt != cur.PayloadType)) break;
                        var enc = val.Substring(sp + 1).Split('/');
                        cur.Codec = Normalize(enc[0]); if (enc.Length > 1 && int.TryParse(enc[1], out var cr)) cur.ClockRate = cr; break;
                    }
                    case "fmtp": { var sp = val.IndexOf(' '); if (sp > 0) cur.Fmtp = val.Substring(sp + 1).Trim(); break; }
                    case "control": cur.Control = val; break;
                    case "framerate": case "x-framerate": if (double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out var fr)) cur.Fps = fr; break;
                    case "framesize": { var sp = val.IndexOf(' '); var wh = (sp > 0 ? val.Substring(sp + 1) : val).Split('-'); if (wh.Length == 2 && int.TryParse(wh[0], out var w) && int.TryParse(wh[1], out var h)) { cur.Width = w; cur.Height = h; } break; }
                    case "x-dimensions": { var wh = val.Split(','); if (wh.Length == 2 && int.TryParse(wh[0].Trim(), out var w) && int.TryParse(wh[1].Trim(), out var h)) { cur.Width = w; cur.Height = h; } break; }
                    case "cliprect": { var c = val.Split(','); if (c.Length == 4 && cur.Width == 0 && int.TryParse(c[2], out var h) && int.TryParse(c[3], out var w)) { cur.Width = w; cur.Height = h; } break; }
                }
            }
            foreach (var m in list.Where(x => x.Type == "video"))
            {
                if (m.Fps == 0) m.Fps = sessionFps;
                if (m.Width == 0 && m.Fmtp.Length > 0)
                {
                    try
                    {
                        var f = FmtpParams(m.Fmtp);
                        if (m.Codec == "H264" && f.TryGetValue("sprop-parameter-sets", out var sps)) { var (w, h) = H264Sps(Convert.FromBase64String(sps.Split(',')[0])); m.Width = w; m.Height = h; }
                        else if (m.Codec == "H265" && f.TryGetValue("sprop-sps", out var s5)) { var (w, h) = H265Sps(Convert.FromBase64String(s5)); m.Width = w; m.Height = h; }
                    }
                    catch { }
                }
            }
            return list;
        }

        static string Normalize(string enc) => enc.ToUpperInvariant() switch { "HEVC" => "H265", "JPEG" => "MJPEG", "MPEG4-GENERIC" => "AAC", var x => x };

        public static Dictionary<string, string> FmtpParams(string fmtp)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in fmtp.Split(';')) { var e = part.IndexOf('='); if (e > 0) d[part.Substring(0, e).Trim()] = part.Substring(e + 1).Trim(); }
            return d;
        }

        /// <summary>Prima traccia video (codec, risoluzione, fps).</summary>
        public static SdpMedia? Video(string sdp) => Parse(sdp).FirstOrDefault(m => m.Type == "video");
        public static bool HasAudio(string sdp) => Parse(sdp).Any(m => m.Type == "audio");

        sealed class Bits
        {
            readonly byte[] _b; int _pos;
            public Bits(byte[] nal) { var l = new List<byte>(nal.Length); int z = 0; foreach (var x in nal) { if (z >= 2 && x == 3) { z = 0; continue; } l.Add(x); z = x == 0 ? z + 1 : 0; } _b = l.ToArray(); }
            public uint U(int n) { uint v = 0; for (int i = 0; i < n; i++) { if (_pos >= _b.Length * 8) throw new InvalidOperationException("SPS troncato"); v = (v << 1) | (uint)((_b[_pos >> 3] >> (7 - (_pos & 7))) & 1); _pos++; } return v; }
            public void Skip(int n) { _pos += n; }
            public uint Ue() { int z = 0; while (U(1) == 0) { z++; if (z > 31) throw new InvalidOperationException("ue"); } return (uint)((1L << z) - 1 + U(z)); }
            public int Se() { var k = Ue(); return (k & 1) == 1 ? (int)((k + 1) / 2) : -(int)(k / 2); }
        }

        /// <summary>Larghezza e altezza da un SPS H.264 (ITU-T H.264 §7.3.2.1.1), NAL con intestazione.</summary>
        public static (int w, int h) H264Sps(byte[] nal)
        {
            var b = new Bits(nal);
            b.U(8); // intestazione NAL
            var profile = b.U(8); b.U(8); b.U(8); b.Ue();
            uint chroma = 1; bool sep = false;
            if (new uint[] { 100, 110, 122, 244, 44, 83, 86, 118, 128, 138, 139, 134, 135 }.Contains(profile))
            {
                chroma = b.Ue(); if (chroma == 3) sep = b.U(1) == 1;
                b.Ue(); b.Ue(); b.U(1);
                if (b.U(1) == 1)
                    for (int i = 0; i < (chroma != 3 ? 8 : 12); i++)
                        if (b.U(1) == 1) { int size = i < 6 ? 16 : 64, last = 8, next = 8; for (int j = 0; j < size; j++) { if (next != 0) next = (last + b.Se() + 256) % 256; last = next == 0 ? last : next; } }
            }
            b.Ue();
            var poc = b.Ue();
            if (poc == 0) b.Ue();
            else if (poc == 1) { b.U(1); b.Se(); b.Se(); var n = b.Ue(); for (int i = 0; i < n; i++) b.Se(); }
            b.Ue(); b.U(1);
            var wmb = b.Ue() + 1; var hmu = b.Ue() + 1; var frameOnly = b.U(1);
            if (frameOnly == 0) b.U(1);
            b.U(1);
            uint cl = 0, cr = 0, ct = 0, cb = 0;
            if (b.U(1) == 1) { cl = b.Ue(); cr = b.Ue(); ct = b.Ue(); cb = b.Ue(); }
            uint arr = sep ? 0 : chroma;
            uint cux = arr == 0 ? 1u : (arr == 3 ? 1u : 2u);
            uint cuy = (arr == 0 ? 1u : (arr == 1 ? 2u : 1u)) * (2 - frameOnly);
            return ((int)(wmb * 16 - (cl + cr) * cux), (int)((2 - frameOnly) * hmu * 16 - (ct + cb) * cuy));
        }

        /// <summary>Larghezza e altezza da un SPS H.265 (ITU-T H.265 §7.3.2.2), NAL con intestazione di 2 byte.</summary>
        public static (int w, int h) H265Sps(byte[] nal)
        {
            var b = new Bits(nal);
            b.U(16); b.U(4);
            var maxSub = (int)b.U(3); b.U(1);
            b.Skip(88); b.U(8);
            var prof = new bool[maxSub]; var lev = new bool[maxSub];
            for (int i = 0; i < maxSub; i++) { prof[i] = b.U(1) == 1; lev[i] = b.U(1) == 1; }
            if (maxSub > 0) for (int i = maxSub; i < 8; i++) b.U(2);
            for (int i = 0; i < maxSub; i++) { if (prof[i]) b.Skip(88); if (lev[i]) b.U(8); }
            b.Ue();
            var chroma = b.Ue(); if (chroma == 3) b.U(1);
            var w = b.Ue(); var h = b.Ue();
            if (b.U(1) == 1)
            {
                var l = b.Ue(); var r = b.Ue(); var t = b.Ue(); var bo = b.Ue();
                uint sw = chroma == 1 || chroma == 2 ? 2u : 1u, sh = chroma == 1 ? 2u : 1u;
                w -= (l + r) * sw; h -= (t + bo) * sh;
            }
            return ((int)w, (int)h);
        }
    }
}
