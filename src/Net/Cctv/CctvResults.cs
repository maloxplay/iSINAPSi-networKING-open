// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ISinapsiNetworking.Net.Cctv
{
    /// <summary>Stato dell'accesso di un apparato, come mostrato nell'elenco dei risultati.</summary>
    public enum CctvAuthState { DaVerificare, Ok, ServonoCredenziali, Errata, NonRaggiungibile }

    /// <summary>Una riga dell'elenco «telecamere e registratori utilizzabili» (16.14). Tutti i valori vengono dall'apparato o restano vuoti.</summary>
    public sealed class CctvResultRow
    {
        public CctvDevice Device { get; set; } = null!;
        public string Icon { get; set; } = "";
        public string StatusText { get; set; } = "";
        public string Ip { get; set; } = "";
        public string Mac { get; set; } = "";
        public string Brand { get; set; } = "";
        public string Model { get; set; } = "";
        public string Firmware { get; set; } = "";
        public string Onvif { get; set; } = "";
        public string Protocol { get; set; } = "";
        public int RtspPort { get; set; }
        public int Channels { get; set; }
        public string Codec { get; set; } = "";
        public string Resolution { get; set; } = "";
        public string FpsText { get; set; } = "";
        public string Auth { get; set; } = "";
        public CctvAuthState AuthState { get; set; }
        public bool Usable { get; set; }
        public double Fps { get; set; }
        public int Width { get; set; }
        public long IpKey { get; set; }
        public string OnvifState { get; set; } = "";
        public string RtspState { get; set; } = "";
        public string HttpState { get; set; } = "";
        public bool Camera { get; set; }
        public bool StreamOff { get; set; }
        public bool Unconfirmed { get; set; }
        public string Hint { get; set; } = "";
        public string KeyIcon { get; set; } = "";

        /// <summary>Colonne del rapporto (stesse dell'elenco, con etichette semplici).</summary>
        public List<string> ReportCells() => new List<string> { StatusText, Ip, Mac, Brand, Model, Firmware, Onvif, RtspPort.ToString(), Channels > 0 ? Channels.ToString() : "", Codec, Resolution, FpsText, Auth };
        public static readonly string[] ReportColumns = { "Stato", "IP", "MAC", "Marca", "Modello", "Firmware", "ONVIF", "Porta RTSP", "Canali", "Codec principale", "Risoluzione", "fps", "Accesso" };
    }

    public static class CctvResults
    {
        static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

        public static string AuthText(CctvAuthState s) => s switch
        {
            CctvAuthState.Ok => "ok", CctvAuthState.ServonoCredenziali => "servono credenziali", CctvAuthState.Errata => "password errata",
            CctvAuthState.NonRaggiungibile => "non raggiungibile", _ => "da verificare"
        };

        static bool Says(string t, string s) => (t ?? "").Contains(s, StringComparison.OrdinalIgnoreCase);

        /// <summary>Accesso: «ok» se almeno un flusso è verificato; «password errata» se l'apparato ha rifiutato le credenziali;
        /// «servono credenziali» se chiede l'accesso e non è stato verificato; altrimenti «da verificare».</summary>
        public static CctvAuthState Auth(CctvDevice d)
        {
            var streams = d.Channels.SelectMany(c => c.Streams()).ToList();
            if (streams.Any(s => s.Verified == true)) return CctvAuthState.Ok;
            var notes = streams.Select(s => s.VerifyNote ?? "").Append(d.Notes ?? "").ToList();
            if (notes.Any(n => Says(n, "password errata") || Says(n, "accesso negato") || Says(n, "non ha il permesso"))) return CctvAuthState.Errata;
            if (notes.Any(n => Says(n, "servono utente"))) return CctvAuthState.ServonoCredenziali;
            if (streams.Count > 0 && streams.All(s => s.Verified == false) && notes.Any(n => Says(n, "porta RTSP") || Says(n, "nessuna risposta"))) return CctvAuthState.NonRaggiungibile;
            if (streams.Count == 0 && (Says(d.Notes, "porta RTSP") || Says(d.Notes, "nessuna risposta"))) return CctvAuthState.NonRaggiungibile;
            // canali trovati ma mai provati e nessun esito negativo: spesso l'apparato chiede le credenziali
            return CctvAuthState.DaVerificare;
        }

        public static bool OnvifYes(CctvDevice d) => d.OnvifXAddr.Length > 0 || d.Channels.SelectMany(c => c.Streams()).Any(s => s.Source == "onvif") || d.Evidence.Any(e => e.StartsWith("ONVIF", StringComparison.OrdinalIgnoreCase));

        public static CctvResultRow Row(CctvDevice d)
        {
            var r = new CctvResultRow { Device = d, Ip = d.Ip, Mac = d.Mac, Brand = d.Vendor, Model = d.Model, Firmware = d.Firmware, IpKey = CctvEngine.IpKey(d.Ip) };
            r.Onvif = OnvifYes(d) || d.OnvifActive ? "sì" : "no";
            r.OnvifState = r.Onvif == "sì" ? "Attivo" : "Spento";
            r.RtspState = d.RtspActive || d.Channels.SelectMany(c => c.Streams()).Any(x => x.Verified == true) ? "Attivo (" + r.RtspPort + ")" : "Spento";
            r.HttpState = d.HttpActive || d.OpenPorts.Contains(80) || d.OpenPorts.Contains(443) ? "Attivo" : "Spento";
            r.RtspPort = d.OpenPorts.Contains(554) ? 554 : d.OpenPorts.Contains(8554) ? 8554 : d.RtspPort;
            r.Channels = d.Channels.Count;
            var main = d.Channels.Select(c => c.Main).FirstOrDefault(s => s != null && s.Verified == true) ?? d.Channels.Select(c => c.Main).FirstOrDefault(s => s != null);
            if (main != null) { r.Codec = main.Codec; r.Resolution = main.Resolution; r.Fps = main.Fps; r.Width = main.Width; r.FpsText = main.Fps > 0 ? main.Fps.ToString("0.##", It) : ""; }
            r.AuthState = Auth(d);
            r.Auth = AuthText(r.AuthState);
            var streams = d.Channels.SelectMany(c => c.Streams()).ToList();
            r.Usable = streams.Any(s => s.Verified == true);
            var protos = new List<string>();
            if (r.Onvif == "sì") protos.Add("ONVIF");
            protos.Add("RTSP");
            r.Protocol = string.Join(" + ", protos);
            if (r.Usable) { r.Icon = "\u25CF"; r.StatusText = d.IsRecorder ? "registratore utilizzabile" : "utilizzabile"; }
            else if (r.AuthState == CctvAuthState.Errata) { r.Icon = "\u2716"; r.StatusText = "password errata"; }
            else if (r.AuthState == CctvAuthState.NonRaggiungibile) { r.Icon = "\u2716"; r.StatusText = "non raggiungibile"; }
            else if (r.AuthState == CctvAuthState.ServonoCredenziali) { r.Icon = "\u25CB"; r.StatusText = "servono credenziali"; }
            else if (streams.Count > 0 && streams.All(s => s.Verified == false)) { r.Icon = "\u2716"; r.StatusText = "flussi non verificati"; }
            else { r.Icon = "\u25CB"; r.StatusText = r.AuthState == CctvAuthState.ServonoCredenziali ? "servono credenziali" : "da verificare"; }
            var ouiName = d.Evidence.FirstOrDefault(e => e.StartsWith("produttore scheda (MAC)", StringComparison.Ordinal)) ?? "";
            var (camBrand, _) = CameraOui.Match(ouiName);
            bool streamsOn = r.OnvifState == "Attivo" || r.RtspState.StartsWith("Attivo", StringComparison.Ordinal);
            r.Camera = d.Confirmed || streamsOn || d.Channels.Count > 0 || r.AuthState == CctvAuthState.ServonoCredenziali || r.AuthState == CctvAuthState.Errata || camBrand.Length > 0 || d.MacOnlyCamera || r.Usable;
            r.StreamOff = r.Camera && !streamsOn && !r.Usable;
            r.Unconfirmed = !r.Camera;
            if (r.StreamOff && d.Channels.Count == 0) { r.Icon = "\u25D0"; r.StatusText = camBrand.Length > 0 || d.MacOnlyCamera ? "Telecamera rilevata (MAC), streaming locale non attivo" : "telecamera, streaming locale non attivo"; }
            else if (r.Unconfirmed && !r.Usable) { r.Icon = "\u25CB"; r.StatusText = "porte video aperte, non confermato"; }
            if (r.Brand.Length == 0 || r.Brand == "sconosciuto") r.Brand = camBrand.Length > 0 ? camBrand : "sconosciuto";
            r.Hint = r.StreamOff ? CameraOui.Hint(r.Brand) : "";
            return r;
        }

        public static List<CctvResultRow> Rows(IEnumerable<CctvDevice> devices) => devices.Select(Row).ToList();

        /// <summary>Filtro per marca (vuoto o «Tutte» = tutte) e ricerca libera su IP, MAC, marca, modello, firmware, codec, stato.</summary>
        public static List<CctvResultRow> Filter(IEnumerable<CctvResultRow> rows, string query, string brand)
        {
            var q = (query ?? "").Trim().ToLowerInvariant();
            var b = (brand ?? "").Trim();
            return rows.Where(r => (b.Length == 0 || b.StartsWith("Tutte") || string.Equals(r.Brand, b, StringComparison.OrdinalIgnoreCase) || (b == "sconosciuto" && r.Brand == "sconosciuto")))
                .Where(r => q.Length == 0 || new[] { r.Ip, r.Mac, r.Brand, r.Model, r.Firmware, r.Codec, r.Resolution, r.StatusText, r.Auth, r.Device.Name }.Any(x => (x ?? "").ToLowerInvariant().Contains(q)))
                .ToList();
        }

        /// <summary>Ordina per colonna (nome della proprietà della riga); i valori vuoti vanno in fondo, a parità vale l'IP.</summary>
        public static List<CctvResultRow> Sort(IEnumerable<CctvResultRow> rows, string column, bool descending)
        {
            object Key(CctvResultRow r) => column switch
            {
                "Ip" => r.IpKey, "StatusText" or "Icon" => r.StatusText, "Mac" => r.Mac, "Brand" => r.Brand.ToLowerInvariant(), "Model" => r.Model.ToLowerInvariant(),
                "Firmware" => r.Firmware.ToLowerInvariant(), "Onvif" => r.Onvif, "RtspPort" => r.RtspPort, "Channels" => r.Channels, "Codec" => r.Codec,
                "Resolution" => (long)r.Width * 100000L + Pixels(r.Resolution), "FpsText" or "Fps" => r.Fps, "Auth" => r.Auth, _ => r.IpKey
            };
            bool Empty(CctvResultRow r) => column switch { "Mac" => r.Mac.Length == 0, "Brand" => r.Brand == "sconosciuto", "Model" => r.Model.Length == 0, "Firmware" => r.Firmware.Length == 0, "Codec" => r.Codec.Length == 0, "Resolution" => r.Resolution.Length == 0, "FpsText" or "Fps" => r.Fps <= 0, "Channels" => r.Channels == 0, _ => false };
            var list = rows.ToList();
            var ordered = descending ? list.OrderBy(Empty).ThenByDescending(Key) : list.OrderBy(Empty).ThenBy(Key);
            return ordered.ThenBy(r => r.IpKey).ToList();
        }

        static long Pixels(string res) { var m = Regex.Match(res ?? "", @"(\d+)x(\d+)"); return m.Success ? long.Parse(m.Groups[2].Value) : 0; }

        /// <summary>Marche presenti nell'elenco per il filtro.</summary>
        public static List<string> Brands(IEnumerable<CctvResultRow> rows)
        {
            var l = new List<string> { "Tutte le marche" };
            l.AddRange(rows.Select(r => r.Brand).Where(b => b.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(b => b, StringComparer.OrdinalIgnoreCase));
            if (rows.Any(r => r.Brand == "sconosciuto")) l.Add("sconosciuto");
            return l;
        }

        /// <summary>URL mostrato nel pannello di dettaglio: password sempre mascherata.</summary>
        public static string MaskedUrl(string url, CctvCredentials? cred)
        {
            var bare = CctvUrl.Strip(url ?? "");
            if (cred == null || cred.IsEmpty) return bare.Replace("{user}", "UTENTE").Replace("{pass}", "PASSWORD");
            return CctvUrl.Apply(bare, null, CctvUrl.EncodeUserInfo(cred.User), "\u0001").Replace("\u0001", "\u2022\u2022\u2022\u2022");
        }

        /// <summary>Righe di dettaglio dei flussi di un apparato (URL mascherati).</summary>
        public static List<string> StreamLines(CctvDevice d, CctvCredentials? cred)
        {
            var l = new List<string>();
            foreach (var c in d.Channels)
                foreach (var s in c.Streams())
                    l.Add($"Canale {c.Number}{(c.Name.Length > 0 ? " (" + c.Name + ")" : "")} · {(s.Kind == "sub" ? "secondario" : "principale")} · {MaskedUrl(s.Url, cred)}" +
                          (s.Codec.Length > 0 ? " · " + s.Codec : "") + (s.Resolution.Length > 0 ? " · " + s.Resolution : "") + (s.Fps > 0 ? " · " + s.Fps.ToString("0.##", It) + " fps" : "") +
                          (s.BitrateKbps > 0 ? " · " + s.BitrateKbps + " kbit/s" : "") + " · " + (s.Verified == true ? "funziona" : s.Verified == false ? "non funziona: " + s.VerifyNote : "non verificato"));
            return l;
        }
    }

    public static class CctvSummary
    {
        /// <summary>16.15: barra di riepilogo sopra la tabella TVCC.</summary>
        public static string Bar(IEnumerable<CctvResultRow> rows)
        {
            var all = rows.ToList();
            if (all.Count == 0) return "Nessun apparato in elenco: premi «Cerca telecamere».";
            var cams = all.Where(r => r.Camera).ToList();
            int off = cams.Count(r => r.StreamOff), on = cams.Count - off, unc = all.Count(r => r.Unconfirmed);
            return $"Trovate {cams.Count} telecamere ({on} con RTSP/ONVIF attivo, {off} con protocolli spenti)" + (unc > 0 ? $" · {unc} apparati non confermati con porte aperte" : "");
        }
    }
}
