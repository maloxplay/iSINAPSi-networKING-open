// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using ISinapsiNetworking.Report;

namespace ISinapsiNetworking.Net.Cctv
{
    /// <summary>Rapporto TVCC (PDF/HTML/CSV tramite SimpleReport, testi giustificati senza sillabazione) e sessione XML.
    /// Mai password nei rapporti o nell'XML: gli URL sono sempre senza credenziali.</summary>
    public static class CctvReport
    {
        public const string Limits = "Dati letti dagli apparati in questa sessione: gli indirizzi vengono da ONVIF (GetStreamUri) o dai modelli del database e sono indicati come verificati solo se l'apparato ha risposto alla richiesta DESCRIBE. Codec, risoluzione e fotogrammi al secondo vengono dalla descrizione SDP o dalla configurazione ONVIF dell'apparato; il flusso video non viene ricevuto né misurato. Il controllo delle password di fabbrica, se eseguito, prova al massimo tre combinazioni per apparato e solo su conferma del tecnico.";

        public static SimpleReport Build(IReadOnlyList<CctvDevice> devices, ViewerInfo? viewer, string dbInfo, IEnumerable<(string caption, byte[] png)>? snapshots = null)
        {
            var r = new SimpleReport { Title = "TVCC · telecamere e registratori", Subtitle = "rilevati da questo PC · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") };
            var streams = devices.SelectMany(d => d.Channels.SelectMany(c => c.Streams())).ToList();
            r.Tiles.Add(("APPARATI", devices.Count.ToString(), "", "#6D28D9"));
            r.Tiles.Add(("CANALI", devices.Sum(d => d.Channels.Count).ToString(), "", "#6D28D9"));
            r.Tiles.Add(("FLUSSI VERIFICATI", streams.Count(s => s.Verified == true) + "/" + streams.Count, "", "#5B8C00"));
            r.Rows.Add(("Apparati video", devices.Count.ToString()));
            r.Rows.Add(("Registratori (NVR/DVR)", devices.Count(d => d.IsRecorder).ToString()));
            r.Rows.Add(("Canali", devices.Sum(d => d.Channels.Count).ToString()));
            r.Rows.Add(("Flussi verificati", streams.Count(s => s.Verified == true) + " su " + streams.Count));
            var warn = devices.Where(d => d.DefaultCredWarning.Length > 0).ToList();
            r.Rows.Add(("Password di fabbrica ancora attive", warn.Count == 0 ? "nessuna rilevata (o controllo non eseguito)" : string.Join(", ", warn.Select(d => d.Ip))));
            if (viewer != null) r.Rows.Add(("Dispositivo di visione", viewer.Ip + " · " + viewer.KindText));
            r.Rows.Add(("Database modelli", dbInfo));
            // 16.14: elenco degli apparati (come la schermata dei risultati), poi il dettaglio dei flussi
            var rows = CctvResults.Rows(devices);
            r.Rows.Add(("Apparati utilizzabili", rows.Count(x => x.Usable) + " su " + rows.Count));
            r.Columns.AddRange(CctvResultRow.ReportColumns);
            foreach (var x in rows) r.Table.Add(x.ReportCells());
            r.Details.Add("Flussi per canale (indirizzi senza credenziali):");
            foreach (var d in devices)
                foreach (var c in d.Channels)
                    foreach (var s in c.Streams())
                        r.Details.Add(string.Join(" · ", new[] { d.Ip + " canale " + c.Number, s.Kind == "main" ? "principale" : "secondario", CctvUrl.Strip(s.Url).Replace("{user}", "UTENTE").Replace("{pass}", "PASSWORD"), s.Codec, s.Resolution,
                            s.Fps > 0 ? s.Fps.ToString("0.##", CultureInfo.GetCultureInfo("it-IT")) + " fps" : "", OriginText(s.Source), s.Verified == true ? "verifica OK" : s.Verified == false ? "verifica NO: " + s.VerifyNote : "non verificato" }.Where(x => x.Length > 0)));
            foreach (var d in devices)
            {
                var line = d.Ip + " · " + d.Label + (d.Firmware.Length > 0 ? " · firmware " + d.Firmware : "") + (d.OpenPorts.Count > 0 ? " · porte aperte " + string.Join(", ", d.OpenPorts) : "") + ". Riconoscimento: " + (d.Evidence.Count > 0 ? string.Join("; ", d.Evidence.Distinct()) : "nessun indizio") + "." + (d.Notes.Length > 0 ? " Esito: " + d.Notes : "");
                r.Details.Add(line);
                if (d.DefaultCredWarning.Length > 0) r.Details.Add(d.Ip + ": " + d.DefaultCredWarning);
            }
            r.Details.Add(Limits);
            if (snapshots != null) foreach (var (cap, png) in snapshots.Take(8)) r.Images.Add((cap, png, 8));
            return r;
        }

        public static string OriginText(string s) => s switch { "onvif" => "ONVIF", "modello" => "database modelli", "registratore" => "regola registratore", "manuale" => "costruttore", "appreso" => "appreso", _ => s };

        // ---------------------------------------------------------------- sessione XML
        public static XDocument ToXml(IReadOnlyList<CctvDevice> devices, ViewerInfo? viewer, string dbVersion, string appVersion)
        {
            var root = new XElement("TvccSession", new XAttribute("schema", 1), new XAttribute("app", appVersion), new XAttribute("db", dbVersion), new XAttribute("created", DateTime.Now.ToString("s", CultureInfo.InvariantCulture)));
            foreach (var d in devices)
            {
                var de = new XElement("Device", new XAttribute("ip", d.Ip), new XAttribute("vendorId", d.VendorId), new XAttribute("vendor", d.Vendor), new XAttribute("model", d.Model), new XAttribute("firmware", d.Firmware),
                    new XAttribute("mac", d.Mac), new XAttribute("name", d.Name), new XAttribute("recorder", d.IsRecorder), new XAttribute("rtspPort", d.RtspPort), new XAttribute("httpPort", d.HttpPort), new XAttribute("onvif", d.OnvifXAddr), new XAttribute("credRef", d.CredRef),
                    new XElement("Ports", string.Join(",", d.OpenPorts)));
                foreach (var e in d.Evidence) de.Add(new XElement("Evidence", e));
                if (d.Notes.Length > 0) de.Add(new XElement("Notes", d.Notes));
                if (d.DefaultCredWarning.Length > 0) de.Add(new XElement("DefaultCredWarning", d.DefaultCredWarning));
                foreach (var c in d.Channels)
                {
                    var ce = new XElement("Channel", new XAttribute("n", c.Number), new XAttribute("name", c.Name), new XAttribute("snapshot", CctvUrl.Strip(c.SnapshotUri)));
                    foreach (var s in c.Streams())
                        ce.Add(new XElement("Stream", new XAttribute("kind", s.Kind), new XAttribute("url", CctvUrl.Strip(s.Url)), new XAttribute("codec", s.Codec), new XAttribute("width", s.Width), new XAttribute("height", s.Height),
                            new XAttribute("fps", s.Fps.ToString(CultureInfo.InvariantCulture)), new XAttribute("source", s.Source), new XAttribute("verified", s.Verified?.ToString().ToLowerInvariant() ?? ""), new XAttribute("note", s.VerifyNote), new XAttribute("profile", s.ProfileToken)));
                    de.Add(ce);
                }
                root.Add(de);
            }
            if (viewer != null) root.Add(new XElement("Viewer", new XAttribute("ip", viewer.Ip), new XAttribute("kind", viewer.Kind.ToString()), new XElement("Ports", string.Join(",", viewer.OpenPorts))));
            return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
        }

        public static List<CctvDevice> FromXml(XDocument x)
        {
            var list = new List<CctvDevice>();
            string A(XElement e, string n) => (string?)e.Attribute(n) ?? "";
            int I(XElement e, string n, int def = 0) => int.TryParse(A(e, n), out var v) ? v : def;
            foreach (var de in x.Root?.Elements("Device") ?? Enumerable.Empty<XElement>())
            {
                var d = new CctvDevice { Ip = A(de, "ip"), VendorId = A(de, "vendorId"), Vendor = A(de, "vendor"), Model = A(de, "model"), Firmware = A(de, "firmware"), Mac = A(de, "mac"), Name = A(de, "name"),
                    IsRecorder = A(de, "recorder") == "true", RtspPort = I(de, "rtspPort", 554), HttpPort = I(de, "httpPort", 80), OnvifXAddr = A(de, "onvif"), CredRef = A(de, "credRef"),
                    Notes = (string?)de.Element("Notes") ?? "", DefaultCredWarning = (string?)de.Element("DefaultCredWarning") ?? "" };
                foreach (var p in ((string?)de.Element("Ports") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries)) if (int.TryParse(p, out var pi)) d.OpenPorts.Add(pi);
                d.Evidence.AddRange(de.Elements("Evidence").Select(e => e.Value));
                foreach (var ce in de.Elements("Channel"))
                {
                    var c = new CctvChannel { Number = I(ce, "n", 1), Name = A(ce, "name"), SnapshotUri = A(ce, "snapshot") };
                    foreach (var se in ce.Elements("Stream"))
                    {
                        var s = new CctvStream { Kind = A(se, "kind"), Url = A(se, "url"), Codec = A(se, "codec"), Width = I(se, "width"), Height = I(se, "height"), Source = A(se, "source"), VerifyNote = A(se, "note"), ProfileToken = A(se, "profile"),
                            Fps = double.TryParse(A(se, "fps"), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 0, Verified = A(se, "verified") switch { "true" => true, "false" => false, _ => (bool?)null } };
                        if (s.Kind == "sub") c.Sub = s; else c.Main = s;
                    }
                    d.Channels.Add(c);
                }
                list.Add(d);
            }
            return list;
        }
    }
}
