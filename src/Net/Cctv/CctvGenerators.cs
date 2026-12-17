// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net.Cctv
{
    public enum ViewerKind { Sconosciuto, PcWindows, ServerLinux, HomeAssistant, Frigate, Go2rtc, BlueIris, NasSynology, NasQnap, Nvr, TvBox }

    /// <summary>Dispositivo che guarderà i canali (PC, NAS/server, NVR, box TV) e cosa conviene generare per lui.</summary>
    public sealed class ViewerInfo
    {
        public string Ip = "";
        public ViewerKind Kind;
        public readonly List<int> OpenPorts = new List<int>();
        public readonly List<string> Evidence = new List<string>();
        public string SshBanner = "";
        public string KindText => Kind switch
        {
            ViewerKind.PcWindows => "PC Windows", ViewerKind.ServerLinux => "server o PC Linux", ViewerKind.HomeAssistant => "Home Assistant",
            ViewerKind.Frigate => "Frigate NVR", ViewerKind.Go2rtc => "go2rtc", ViewerKind.BlueIris => "Blue Iris", ViewerKind.NasSynology => "NAS Synology",
            ViewerKind.NasQnap => "NAS QNAP", ViewerKind.Nvr => "NVR/DVR", ViewerKind.TvBox => "box TV / Android TV", _ => "non riconosciuto"
        };
        /// <summary>Nomi dei file consigliati per questo tipo (vedi <see cref="CctvGenerators.FileNames"/>).</summary>
        public string[] Suggested => Kind switch
        {
            ViewerKind.HomeAssistant => new[] { "homeassistant-telecamere.yaml", "go2rtc.yaml" },
            ViewerKind.Frigate => new[] { "frigate-cameras.yml", "go2rtc.yaml" },
            ViewerKind.Go2rtc => new[] { "go2rtc.yaml" },
            ViewerKind.BlueIris => new[] { "tvcc-canali.csv", "tvcc-canali.m3u" },
            ViewerKind.Nvr => new[] { "tvcc-canali.csv" },
            ViewerKind.NasSynology or ViewerKind.NasQnap => new[] { "tvcc-canali.csv", "go2rtc.yaml" },
            ViewerKind.ServerLinux => new[] { "tvcc-visione.sh", "tvcc-registra.sh", "go2rtc.yaml", "tvcc-canali.m3u" },
            ViewerKind.TvBox => new[] { "tvcc-canali.m3u" },
            ViewerKind.PcWindows => new[] { "tvcc-canali.m3u", "tvcc-visione.bat", "tvcc-registra.bat" },
            _ => new[] { "tvcc-canali.m3u", "tvcc-canali.csv" }
        };
        /// <summary>Cartella proposta per l'invio via SSH (sempre una cartella nuova: niente sovrascritture di configurazioni esistenti).</summary>
        public string RemoteDir => Kind switch { ViewerKind.HomeAssistant => "/config/isinapsi-tvcc", ViewerKind.Frigate => "/config/isinapsi-tvcc", _ => "isinapsi-tvcc" };
    }

    public static class ViewerDetect
    {
        public static readonly int[] Ports = { 22, 80, 81, 443, 445, 1984, 3389, 5000, 5001, 5555, 8008, 8080, 8123, 8000, 37777 };

        /// <summary>Classifica da porte aperte, banner (SSH, HTTP) e servizi mDNS già visti dalla scansione.</summary>
        public static ViewerKind Classify(IReadOnlyCollection<int> ports, IEnumerable<string> evidence)
        {
            var e = string.Join(" | ", evidence).ToLowerInvariant();
            bool P(int p) => ports.Contains(p);
            if (e.Contains("home assistant") || e.Contains("_home-assistant._tcp")) return ViewerKind.HomeAssistant;
            if (e.Contains("frigate")) return ViewerKind.Frigate;
            if (e.Contains("go2rtc")) return ViewerKind.Go2rtc;
            if (e.Contains("blue iris") || e.Contains("blueiris")) return ViewerKind.BlueIris;
            if (e.Contains("synology") || e.Contains("diskstation")) return ViewerKind.NasSynology;
            if (e.Contains("qnap") || e.Contains("qts")) return ViewerKind.NasQnap;
            if (P(8123)) return ViewerKind.HomeAssistant;
            if (P(1984)) return ViewerKind.Go2rtc;
            if (P(37777) || P(8000) && P(554) || e.Contains("nvr") || e.Contains("dvr")) return ViewerKind.Nvr;
            if (P(5555) || P(8008) || e.Contains("_googlecast._tcp") || e.Contains("_androidtvremote")) return ViewerKind.TvBox;
            if (P(3389) || (P(445) && !P(22)) || e.Contains("microsoft") || e.Contains("windows")) return ViewerKind.PcWindows;
            if (P(22) || e.Contains("openssh") || e.Contains("ubuntu") || e.Contains("debian") || e.Contains("raspbian")) return ViewerKind.ServerLinux;
            return ViewerKind.Sconosciuto;
        }

        public static async Task<ViewerInfo> DetectAsync(string ip, IEnumerable<string>? hints, Func<string, int, CancellationToken, Task<bool>> tcpOpen,
            Func<string, int, CancellationToken, Task<string>> banner, CancellationToken ct)
        {
            var v = new ViewerInfo { Ip = ip };
            if (hints != null) v.Evidence.AddRange(hints.Where(h => !string.IsNullOrEmpty(h)));
            var res = await Task.WhenAll(Ports.Select(async p => (p, await tcpOpen(ip, p, ct))));
            v.OpenPorts.AddRange(res.Where(r => r.Item2).Select(r => r.p).OrderBy(p => p));
            if (v.OpenPorts.Contains(22)) { v.SshBanner = await SshBannerAsync(ip, ct); if (v.SshBanner.Length > 0) v.Evidence.Add("ssh: " + v.SshBanner); }
            foreach (var p in new[] { 8123, 5000, 1984, 81, 80, 5001, 8080 }.Where(v.OpenPorts.Contains))
            {
                var b = await banner(ip, p, ct);
                if (b.Length > 0) v.Evidence.Add($"web {p}: " + b);
            }
            v.Kind = Classify(v.OpenPorts, v.Evidence);
            return v;
        }

        public static async Task<string> SshBannerAsync(string ip, CancellationToken ct)
        {
            try
            {
                using var c = new TcpClient(); await ProbeUtil.ConnectAsync(c, ip, 22, 2000, ct);
                using var rto = CancellationTokenSource.CreateLinkedTokenSource(ct); rto.CancelAfter(2000);
                var buf = new byte[256]; var n = await c.GetStream().ReadAsync(buf.AsMemory(0, buf.Length), rto.Token);
                return Encoding.ASCII.GetString(buf, 0, n).Split('\n')[0].Trim();
            }
            catch { return ""; }
        }
    }

    /// <summary>Un canale pronto per i generatori.</summary>
    public sealed class CctvEntry
    {
        public string Name = "", Slug = "", Vendor = "", Model = "", Ip = "";
        public int Channel = 1, RtspPort = 554, HttpPort = 80;
        public string MainUrl = "", SubUrl = "";   // senza credenziali (eventuali {user}/{pass} nel percorso)
        public int SubWidth, SubHeight;
        public string CredRef = "";
    }

    public sealed class CctvGenOptions
    {
        /// <summary>Le credenziali entrano nei file solo se il tecnico spunta l'opzione.</summary>
        public bool IncludeCredentials;
        public Func<CctvEntry, CctvCredentials?> CredFor = _ => null;
        public DateTime Created = DateTime.Now;
    }

    /// <summary>Generatori di file pronti: M3U (VLC), go2rtc.yaml, Frigate, Home Assistant, script ffplay/ffmpeg (.bat/.sh), CSV per NVR.</summary>
    public static class CctvGenerators
    {
        public static readonly string[] FileNames = { "tvcc-canali.m3u", "go2rtc.yaml", "frigate-cameras.yml", "homeassistant-telecamere.yaml", "tvcc-visione.bat", "tvcc-visione.sh", "tvcc-registra.bat", "tvcc-registra.sh", "tvcc-canali.csv" };
        const string Sign = "iSINAPSi | networKING · developed by Manuele Cesarini overnext";

        public static string Slug(string s)
        {
            var t = Regex.Replace((s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD), @"\p{Mn}", "");
            t = Regex.Replace(t, "[^a-z0-9]+", "_").Trim('_');
            return t.Length == 0 ? "cam" : t.Length > 40 ? t.Substring(0, 40) : t;
        }

        public static List<CctvEntry> Entries(IEnumerable<CctvDevice> devices)
        {
            var list = new List<CctvEntry>(); var used = new HashSet<string>();
            foreach (var d in devices)
                foreach (var ch in d.Channels.Where(c => c.Main != null))
                {
                    var baseName = (d.Label + (d.Channels.Count > 1 || d.IsRecorder ? " c" + ch.Number : "")).Trim();
                    var slug = Slug((d.VendorId.Length > 0 ? d.VendorId + "_" : "") + d.Ip.Replace('.', '_') + (d.Channels.Count > 1 || d.IsRecorder ? "_c" + ch.Number : ""));
                    var s0 = slug; int k = 2; while (!used.Add(slug)) slug = s0 + "_" + k++;
                    list.Add(new CctvEntry { Name = baseName, Slug = slug, Vendor = d.Vendor, Model = d.Model, Ip = d.Ip, Channel = ch.Number, RtspPort = d.RtspPort, HttpPort = d.HttpPort, MainUrl = ch.Main!.Url, SubUrl = ch.Sub?.Url ?? "", SubWidth = ch.Sub?.Width ?? 0, SubHeight = ch.Sub?.Height ?? 0, CredRef = d.CredRef });
                }
            return list;
        }

        /// <summary>URL con credenziali (se ammesse) oppure con i segnaposto propri del formato.</summary>
        static string U(string url, CctvEntry e, CctvGenOptions o, string userPh, string passPh)
        {
            if (url.Length == 0) return "";
            var c = o.IncludeCredentials ? o.CredFor(e) : null;
            if (c != null && !c.IsEmpty) return CctvUrl.Apply(url, c);
            return CctvUrl.Apply(url, null, userPh, passPh);
        }

        static string Q(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        static string Head(string comment, CctvGenOptions o, bool creds) =>
            comment + " Generato da " + Sign + " il " + o.Created.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) + "\n" +
            comment + (creds ? " ATTENZIONE: contiene le password delle telecamere, conservare con cura." : " Credenziali non incluse: sostituire i segnaposto prima dell'uso.") + "\n";

        public static string M3u(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder("#EXTM3U\n").Append(Head("#", o, o.IncludeCredentials));
            foreach (var e in es)
            {
                sb.Append("#EXTINF:-1,").Append(e.Name).Append(" (principale)\n").Append(U(e.MainUrl, e, o, "UTENTE", "PASSWORD")).Append('\n');
                if (e.SubUrl.Length > 0) sb.Append("#EXTINF:-1,").Append(e.Name).Append(" (secondario)\n").Append(U(e.SubUrl, e, o, "UTENTE", "PASSWORD")).Append('\n');
            }
            return sb.ToString();
        }

        public static string Go2rtc(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder(Head("#", o, o.IncludeCredentials));
            if (!o.IncludeCredentials) sb.Append("# go2rtc legge le variabili d'ambiente CCTV_USER e CCTV_PASS.\n");
            sb.Append("streams:\n");
            foreach (var e in es)
            {
                sb.Append("  ").Append(e.Slug).Append(":\n    - ").Append(Q(U(e.MainUrl, e, o, "${CCTV_USER}", "${CCTV_PASS}"))).Append('\n');
                if (e.SubUrl.Length > 0) sb.Append("  ").Append(e.Slug).Append("_sub:\n    - ").Append(Q(U(e.SubUrl, e, o, "${CCTV_USER}", "${CCTV_PASS}"))).Append('\n');
            }
            return sb.ToString();
        }

        public static string Frigate(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder(Head("#", o, o.IncludeCredentials));
            if (!o.IncludeCredentials) sb.Append("# Frigate sostituisce {FRIGATE_RTSP_USER} e {FRIGATE_RTSP_PASSWORD} con le variabili d'ambiente omonime.\n");
            sb.Append("# Sezione da unire al config.yml di Frigate. Il rilevamento è spento: attivarlo solo se serve.\ncameras:\n");
            foreach (var e in es)
            {
                sb.Append("  ").Append(e.Slug).Append(":\n    ffmpeg:\n      inputs:\n");
                sb.Append("        - path: ").Append(Q(U(e.MainUrl, e, o, "{FRIGATE_RTSP_USER}", "{FRIGATE_RTSP_PASSWORD}"))).Append("\n          roles:\n            - record\n");
                if (e.SubUrl.Length > 0) sb.Append("        - path: ").Append(Q(U(e.SubUrl, e, o, "{FRIGATE_RTSP_USER}", "{FRIGATE_RTSP_PASSWORD}"))).Append("\n          roles:\n            - detect\n");
                sb.Append("    detect:\n      enabled: false\n");
                if (e.SubWidth > 0 && e.SubHeight > 0) sb.Append("      width: ").Append(e.SubWidth).Append("\n      height: ").Append(e.SubHeight).Append('\n');
            }
            return sb.ToString();
        }

        public static string HomeAssistant(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder(Head("#", o, o.IncludeCredentials));
            sb.Append("# Da aggiungere a configuration.yaml (integrazione FFmpeg Camera). La «Generic Camera» di Home Assistant si configura invece\n");
            sb.Append("# dall'interfaccia (Impostazioni > Dispositivi e servizi > Aggiungi > Generic Camera): usare gli stessi URL riportati qui sotto.\n");
            sb.Append("camera:\n");
            foreach (var e in es)
            {
                sb.Append("  - platform: ffmpeg\n    name: ").Append(Q(e.Name)).Append("\n    input: ").Append(Q(U(e.MainUrl, e, o, "UTENTE", "PASSWORD"))).Append("\n    extra_arguments: -rtsp_transport tcp\n");
            }
            return sb.ToString();
        }

        static string Bat(string s) => s.Replace("%", "%%");

        public static string BatView(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder("@echo off\r\n").Append(Head("rem", o, o.IncludeCredentials).Replace("\n", "\r\n"));
            sb.Append("rem Apre ogni canale con ffplay (FFmpeg): ffplay.exe deve essere nel PATH o in questa cartella.\r\n");
            foreach (var e in es) sb.Append("start \"\" ffplay -hide_banner -rtsp_transport tcp -window_title \"").Append(e.Name.Replace("\"", "'")).Append("\" \"").Append(Bat(U(e.SubUrl.Length > 0 ? e.SubUrl : e.MainUrl, e, o, "UTENTE", "PASSWORD"))).Append("\"\r\n");
            return sb.ToString();
        }

        public static string ShView(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder("#!/bin/sh\n").Append(Head("#", o, o.IncludeCredentials)).Append("# Apre ogni canale con ffplay (FFmpeg).\n");
            foreach (var e in es) sb.Append("ffplay -hide_banner -rtsp_transport tcp -window_title '").Append(e.Name.Replace("'", "")).Append("' '").Append(U(e.SubUrl.Length > 0 ? e.SubUrl : e.MainUrl, e, o, "UTENTE", "PASSWORD").Replace("'", "'\\''")).Append("' &\n");
            return sb.Append("wait\n").ToString();
        }

        public static string BatRecord(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder("@echo off\r\n").Append(Head("rem", o, o.IncludeCredentials).Replace("\n", "\r\n"));
            sb.Append("rem Prova di registrazione: copia del flusso principale senza ricodifica, file da 15 minuti in .\\registrazioni\r\nif not exist registrazioni mkdir registrazioni\r\n");
            foreach (var e in es) sb.Append("start \"").Append(e.Slug).Append("\" ffmpeg -hide_banner -rtsp_transport tcp -i \"").Append(Bat(U(e.MainUrl, e, o, "UTENTE", "PASSWORD"))).Append("\" -c copy -f segment -segment_time 900 -reset_timestamps 1 -strftime 1 \"registrazioni\\").Append(e.Slug).Append("_%%Y%%m%%d_%%H%%M%%S.mkv\"\r\n");
            return sb.ToString();
        }

        public static string ShRecord(List<CctvEntry> es, CctvGenOptions o)
        {
            var sb = new StringBuilder("#!/bin/sh\n").Append(Head("#", o, o.IncludeCredentials)).Append("# Prova di registrazione: copia del flusso principale senza ricodifica, file da 15 minuti in ./registrazioni\nmkdir -p registrazioni\n");
            foreach (var e in es) sb.Append("ffmpeg -hide_banner -loglevel error -rtsp_transport tcp -i '").Append(U(e.MainUrl, e, o, "UTENTE", "PASSWORD").Replace("'", "'\\''")).Append("' -c copy -f segment -segment_time 900 -reset_timestamps 1 -strftime 1 'registrazioni/").Append(e.Slug).Append("_%Y%m%d_%H%M%S.mkv' &\n");
            return sb.Append("wait\n").ToString();
        }

        public static string Csv(List<CctvEntry> es, CctvGenOptions o)
        {
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder("N;Nome;Marca;Modello;IP;Porta RTSP;Porta HTTP;Canale;Protocollo;Utente;Password;URL principale;URL secondario\r\n");
            int n = 0;
            foreach (var e in es)
            {
                var c = o.IncludeCredentials ? o.CredFor(e) : null;
                sb.Append(string.Join(";", new[] { (++n).ToString(), e.Name, e.Vendor, e.Model, e.Ip, e.RtspPort.ToString(), e.HttpPort.ToString(), e.Channel.ToString(), "RTSP/ONVIF",
                    c?.User ?? "UTENTE", c != null ? c.Password : "PASSWORD", U(e.MainUrl, e, o, "UTENTE", "PASSWORD"), U(e.SubUrl, e, o, "UTENTE", "PASSWORD") }.Select(C))).Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>Tutti i file (nome → contenuto).</summary>
        public static Dictionary<string, string> All(List<CctvEntry> es, CctvGenOptions o) => new Dictionary<string, string>
        {
            ["tvcc-canali.m3u"] = M3u(es, o), ["go2rtc.yaml"] = Go2rtc(es, o), ["frigate-cameras.yml"] = Frigate(es, o), ["homeassistant-telecamere.yaml"] = HomeAssistant(es, o),
            ["tvcc-visione.bat"] = BatView(es, o), ["tvcc-visione.sh"] = ShView(es, o), ["tvcc-registra.bat"] = BatRecord(es, o), ["tvcc-registra.sh"] = ShRecord(es, o), ["tvcc-canali.csv"] = Csv(es, o)
        };
    }
}
