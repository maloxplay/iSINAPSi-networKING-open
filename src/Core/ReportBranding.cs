// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// alpha16.7 · «Personalizzazione report»: logo, nome dell'azienda e riga di contatti (indirizzo / P.IVA / telefono / email / sito) che compaiono
    /// in cima a TUTTI i file generati dal programma (HTML, PDF, CSV, TXT/log, JSON di esportazione, SVG e PNG della mappa). L'interfaccia non cambia.
    /// Con i campi vuoti (<see cref="Active"/> falso) ogni file è identico a quello della versione predefinita. Salvata in dati.json (portable) e
    /// con il logo COPIATO nella cartella dati (<c>Personalizzazione</c>): non dipende dal percorso originale.
    /// </summary>
    [DataContract]
    public sealed class ReportBrandingData
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this);
        [DataMember(Order = 1)] public string Company { get; set; } = "";
        [DataMember(Order = 2)] public string Contacts { get; set; } = "";
        /// <summary>Nome del file del logo copiato nella cartella Personalizzazione (es. «logo.png»); vuoto = nessun logo.</summary>
        [DataMember(Order = 3)] public string LogoFile { get; set; } = "";
        /// <summary>Per un logo SVG: PNG ottenuto dall'SVG (per PDF e PNG, che non incorporano SVG).</summary>
        [DataMember(Order = 4)] public string LogoRaster { get; set; } = "";
        /// <summary>Nome del file scelto dall'utente (solo per mostrarlo).</summary>
        [DataMember(Order = 5)] public string LogoOriginalName { get; set; } = "";
        public bool IsEmpty => Company.Trim().Length == 0 && Contacts.Trim().Length == 0 && LogoFile.Trim().Length == 0;
        public ReportBrandingData Clone() => new ReportBrandingData { Company = Company, Contacts = Contacts, LogoFile = LogoFile, LogoRaster = LogoRaster, LogoOriginalName = LogoOriginalName };
    }

    public static class ReportBranding
    {
        public const string FolderName = "Personalizzazione";
        public const int MaxCompany = 100, MaxContacts = 300;
        public const long MaxLogoBytes = 3L * 1024 * 1024;
        public static readonly string[] LogoExtensions = { ".png", ".jpg", ".jpeg" };

        private static readonly object Gate = new object();
        private static ReportBrandingData? _data; private static byte[]? _logo, _png; private static string _mime = "";

        /// <summary>Vero se almeno uno dei campi è compilato: i file generati portano l'intestazione e il piè di pagina «developed by iSINAPSi».</summary>
        public static bool Active { get { lock (Gate) return _data != null && (_data.Company.Length > 0 || _data.Contacts.Length > 0 || _logo != null); } }
        public static string Company { get { lock (Gate) return _data?.Company ?? ""; } }
        public static string Contacts { get { lock (Gate) return _data?.Contacts ?? ""; } }
        /// <summary>Logo originale (PNG, JPG o SVG) e tipo MIME.</summary>
        public static byte[]? LogoBytes { get { lock (Gate) return _logo; } }
        public static string LogoMime { get { lock (Gate) return _mime; } }
        /// <summary>Logo in PNG/JPG per i PDF e le immagini (per un SVG, il PNG rasterizzato; null se non disponibile).</summary>
        public static byte[]? LogoRaster { get { lock (Gate) return _png; } }

        public static string Clean(string? s, int max)
        {
            var t = Regex.Replace(s ?? "", @"[\r\n\t]+", " · ");
            t = new string(t.Where(ch => !char.IsControl(ch)).ToArray());
            t = Regex.Replace(t, @"\s{2,}", " ").Trim();
            t = Regex.Replace(t, @"^(· )+|( ·)+$", "").Trim();
            return t.Length > max ? t.Substring(0, max).TrimEnd() : t;
        }

        /// <summary>Attiva (o, con null/vuoto, disattiva) la personalizzazione leggendo il logo da <paramref name="folder"/>.</summary>
        public static void Configure(ReportBrandingData? d, string folder)
        {
            byte[]? logo = null, png = null; var mime = "";
            if (d != null)
            {
                d.Company = Clean(d.Company, MaxCompany); d.Contacts = Clean(d.Contacts, MaxContacts);
                try
                {
                    if (d.LogoFile.Length > 0)
                    {
                        var p = Path.Combine(folder, Path.GetFileName(d.LogoFile));
                        if (File.Exists(p) && new FileInfo(p).Length <= MaxLogoBytes) { logo = File.ReadAllBytes(p); mime = MimeOf(p, logo); }
                        else d.LogoFile = "";   // file sparito: nessun logo
                    }
                    if (logo != null && mime == "image/svg+xml" && d.LogoRaster.Length > 0)
                    {
                        var rp = Path.Combine(folder, Path.GetFileName(d.LogoRaster)); if (File.Exists(rp)) png = File.ReadAllBytes(rp);
                    }
                    else if (logo != null && mime != "image/svg+xml") png = logo;
                }
                catch { logo = null; png = null; mime = ""; }
            }
            lock (Gate) { _data = d != null && !d.IsEmpty ? d.Clone() : null; _logo = _data == null ? null : logo; _png = _data == null ? null : png; _mime = _data == null ? "" : mime; }
        }

        public static void Clear() { lock (Gate) { _data = null; _logo = null; _png = null; _mime = ""; } }

        public static string MimeOf(string path, byte[] data)
        {
            if (data.Length > 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return "image/png";
            if (data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8) return "image/jpeg";
            var head = Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 2048));
            if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase) || head.Contains("<svg", StringComparison.OrdinalIgnoreCase)) return "image/svg+xml";
            return "";
        }

        /// <summary>Controlla un file logo (tipo, dimensione). null = accettabile, altrimenti il motivo in italiano.</summary>
        public static string? CheckLogo(string path)
        {
            try
            {
                if (!File.Exists(path)) return "Il file non esiste.";
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (!LogoExtensions.Contains(ext)) return "Formato non supportato: servono PNG o JPG (gli SVG vanno prima esportati in PNG).";
                var fi = new FileInfo(path);
                if (fi.Length > MaxLogoBytes) return $"Il logo è troppo grande ({fi.Length / 1024} KB): massimo {MaxLogoBytes / 1024 / 1024} MB.";
                var data = File.ReadAllBytes(path); var mime = MimeOf(path, data);
                if (mime.Length == 0) return "Il file non è un'immagine PNG, JPG o SVG valida.";
                if (ext == ".svg" && Regex.IsMatch(Encoding.UTF8.GetString(data), @"<script|onload\s*=|javascript:", RegexOptions.IgnoreCase)) return "L'SVG contiene script: non è accettato.";
                if (ext != ".svg" && mime == "image/svg+xml") return "L'estensione non corrisponde al contenuto del file.";
                return null;
            }
            catch (Exception ex) { return "File non leggibile: " + ex.Message; }
        }

        /// <summary>Copia il logo nella cartella dati (nome fisso «logo.ext»; per un SVG anche «logo-raster.png» se fornito) e aggiorna <paramref name="d"/>.</summary>
        public static void StoreLogo(ReportBrandingData d, string srcPath, string folder, byte[]? rasterPng)
        {
            RemoveLogoFiles(d, folder);
            SafeIo.EnsureDir(folder);
            var ext = Path.GetExtension(srcPath).ToLowerInvariant(); if (ext == ".jpeg") ext = ".jpg";
            var name = "logo" + ext; SafeIo.WriteAllBytes(Path.Combine(folder, name), File.ReadAllBytes(srcPath));
            d.LogoFile = name; d.LogoOriginalName = Path.GetFileName(srcPath); d.LogoRaster = "";
            if (ext == ".svg" && rasterPng != null && rasterPng.Length > 0) { SafeIo.WriteAllBytes(Path.Combine(folder, "logo-raster.png"), rasterPng); d.LogoRaster = "logo-raster.png"; }
        }

        public static void RemoveLogoFiles(ReportBrandingData d, string folder)
        {
            foreach (var n in new[] { d.LogoFile, d.LogoRaster }.Where(x => x.Length > 0)) try { File.Delete(Path.Combine(folder, Path.GetFileName(n))); } catch { }
            d.LogoFile = ""; d.LogoRaster = ""; d.LogoOriginalName = "";
        }

        // ---------------------------------------------------------------------------------------------------- HTML
        private static string E(string s) => WebUtility.HtmlEncode(s);

        /// <summary>Blocco HTML dell'intestazione (logo incorporato in base64, nome azienda, contatti); vuoto se la personalizzazione non è attiva.</summary>
        public static string HtmlHeader()
        {
            if (!Active) return "";
            string company, contacts; byte[]? logo; string mime;
            lock (Gate) { company = _data!.Company; contacts = _data.Contacts; logo = _logo; mime = _mime; }
            var sb = new StringBuilder();
            sb.Append("<div class=\"nk-brand\" style=\"display:flex;align-items:center;gap:16px;border-bottom:3px solid #0F172A;padding:0 0 10px 0;margin:0 0 16px 0;font-family:'Segoe UI',Arial,sans-serif\">");
            if (logo != null && mime.Length > 0) sb.Append("<img alt=\"").Append(E(company.Length > 0 ? company : "Logo")).Append("\" src=\"data:").Append(mime).Append(";base64,").Append(Convert.ToBase64String(logo)).Append("\" style=\"max-height:72px;max-width:240px;width:auto;height:auto\">");
            if (company.Length > 0 || contacts.Length > 0)
            {
                sb.Append("<div>");
                if (company.Length > 0) sb.Append("<div style=\"font-size:20px;font-weight:700;color:#0F172A\">").Append(E(company)).Append("</div>");
                if (contacts.Length > 0) sb.Append("<div style=\"font-size:12px;color:#475569;margin-top:2px\">").Append(E(contacts)).Append("</div>");
                sb.Append("</div>");
            }
            sb.Append("</div>");
            return sb.ToString();
        }

        private static readonly Regex BodyTag = new Regex(@"<body\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Inserisce l'intestazione subito dopo il tag &lt;body&gt;. Con la personalizzazione spenta restituisce l'HTML invariato.</summary>
        public static string ApplyHtml(string html)
        {
            html = Report.ReportJustify.Html(html);   // alpha16.9: testi a capo giustificati, senza sillabazione
            if (!Active || string.IsNullOrEmpty(html)) return html;
            var m = BodyTag.Match(html); if (!m.Success) return HtmlHeader() + html;
            return html.Substring(0, m.Index + m.Length) + HtmlHeader() + html.Substring(m.Index + m.Length);
        }

        // ---------------------------------------------------------------------------------------------------- testo
        /// <summary>Righe dell'intestazione per i formati di solo testo (azienda, contatti), ciascuna con <paramref name="prefix"/>; vuoto se non attiva.</summary>
        public static string TextHeader(string prefix = "# ", string eol = "\r\n")
        {
            if (!Active) return "";
            var sb = new StringBuilder();
            if (Company.Length > 0) sb.Append(prefix).Append(Company).Append(eol);
            if (Contacts.Length > 0) sb.Append(prefix).Append(Contacts).Append(eol);
            return sb.ToString();
        }

        /// <summary>Antepone l'intestazione al testo (CSV: righe «# …»; log/TXT: <paramref name="prefix"/> vuoto e riga vuota finale).</summary>
        public static string ApplyText(string text, string prefix = "# ", bool blankAfter = false)
        {
            if (!Active) return text;
            var h = TextHeader(prefix); if (h.Length == 0) return text;
            return h + (blankAfter ? "\r\n" : "") + text;
        }

        /// <summary>Toglie l'intestazione «# …» in testa a un CSV esportato con la personalizzazione, prima di rileggerlo.</summary>
        public static string StripTextHeader(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var t = text.TrimStart('\uFEFF'); int pos = 0;
            while (t.Length > pos + 1 && t[pos] == '#' && t[pos + 1] == ' ') { var nl = t.IndexOf('\n', pos); if (nl < 0) return ""; pos = nl + 1; }
            return pos == 0 ? text : t.Substring(pos);
        }

        /// <summary>JSON: aggiunge «report_header» (azienda, contatti) all'oggetto radice; senza personalizzazione il testo resta identico.</summary>
        public static string ApplyJson(string json)
        {
            if (!Active || string.IsNullOrWhiteSpace(json)) return json;
            try
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject; if (node == null) return json;
                var h = new System.Text.Json.Nodes.JsonObject();
                if (Company.Length > 0) h["company"] = Company;
                if (Contacts.Length > 0) h["contacts"] = Contacts;
                var copy = new System.Text.Json.Nodes.JsonObject { ["report_header"] = h };
                foreach (var kv in node.ToList()) { node.Remove(kv.Key); copy[kv.Key] = kv.Value; }
                return copy.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = json.Contains('\n'), Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            catch { return json; }
        }

        // ---------------------------------------------------------------------------------------------------- PDF
        /// <summary>alpha16.10: dati dell'intestazione personalizzata (per intestazioni di pagina ripetute).</summary>
        internal static (string company, string contacts, byte[]? png) HeaderParts() { lock (Gate) return (_data?.Company ?? "", _data?.Contacts ?? "", _png); }

        /// <summary>Intestazione personalizzata in cima alla prima pagina (logo a sinistra, azienda e contatti a destra) e filetto. Non fa nulla se non attiva.</summary>
        public static void AddPdfHeader(Section sec, double widthCm)
        {
            if (!Active) return;
            string company, contacts; byte[]? png;
            lock (Gate) { company = _data!.Company; contacts = _data.Contacts; png = _png; }
            var slate = new Color(0x47, 0x55, 0x69); var dark = new Color(0x0F, 0x17, 0x2A);
            var t = sec.AddTable(); t.Borders.Visible = false;
            bool img = png != null;
            if (img) { t.AddColumn(Unit.FromCentimeter(3.4)); t.AddColumn(Unit.FromCentimeter(widthCm - 3.4)); } else t.AddColumn(Unit.FromCentimeter(widthCm));
            var r = t.AddRow(); r.VerticalAlignment = VerticalAlignment.Center;
            if (img) { try { var im = r.Cells[0].AddImage("base64:" + Convert.ToBase64String(png!)); im.LockAspectRatio = true; im.Width = Unit.FromCentimeter(3.0); } catch { } }
            var cell = r.Cells[img ? 1 : 0];
            if (company.Length > 0) { var p = cell.AddParagraph(company); p.Format.Font.Size = 15; p.Format.Font.Bold = true; p.Format.Font.Color = dark; }
            if (contacts.Length > 0) { var p = cell.AddParagraph(contacts); p.Format.Font.Size = 8; p.Format.Font.Color = slate; }
            if (company.Length == 0 && contacts.Length == 0) cell.AddParagraph("");
            var rule = sec.AddParagraph(); rule.Format.Borders.Bottom.Color = dark; rule.Format.Borders.Bottom.Width = 1.5; rule.Format.SpaceAfter = 8; rule.Format.Font.Size = 2;
        }

        /// <summary>Piè di pagina dei PDF: predefinito «<b>iSINAPSi</b> · developed by Manuele Cesarini overnext», personalizzato «developed by iSINAPSi».</summary>
        public static void AddPdfCredit(Paragraph p, Color violet, string tail)
        {
            if (Active) { p.AddText(Brand.PoweredCustom + tail); return; }
            p.AddFormattedText(Brand.Signature, new Font { Bold = true, Color = violet });
            p.AddText(" · " + Brand.Powered + tail);
        }

        // ---------------------------------------------------------------------------------------------------- SVG
        /// <summary>Altezza (px) dell'intestazione in testa a un SVG/PNG: 0 se non attiva.</summary>
        public static double ImageHeaderHeight => Active ? 64 : 0;

        /// <summary>Gruppo SVG dell'intestazione (logo incorporato, azienda, contatti) da inserire in cima all'immagine di larghezza <paramref name="width"/>.</summary>
        public static string SvgHeader(double width)
        {
            if (!Active) return "";
            string company, contacts; byte[]? logo; string mime;
            lock (Gate) { company = _data!.Company; contacts = _data.Contacts; logo = _logo; mime = _mime; }
            var ci = CultureInfo.InvariantCulture; var sb = new StringBuilder();
            sb.Append("<g id=\"nk-brand\"><rect x=\"0\" y=\"0\" width=\"").Append(width.ToString("0.##", ci)).Append("\" height=\"64\" fill=\"#ffffff\"/>");
            double x = 12;
            if (logo != null && mime.Length > 0) { sb.Append("<image x=\"12\" y=\"6\" width=\"120\" height=\"52\" preserveAspectRatio=\"xMinYMid meet\" href=\"data:").Append(mime).Append(";base64,").Append(Convert.ToBase64String(logo)).Append("\"/>"); x = 144; }
            if (company.Length > 0) sb.Append("<text x=\"").Append(x.ToString("0.##", ci)).Append("\" y=\"28\" font-family=\"Segoe UI,Arial,sans-serif\" font-size=\"18\" font-weight=\"700\" fill=\"#0F172A\">").Append(E(company)).Append("</text>");
            if (contacts.Length > 0) sb.Append("<text x=\"").Append(x.ToString("0.##", ci)).Append("\" y=\"48\" font-family=\"Segoe UI,Arial,sans-serif\" font-size=\"11\" fill=\"#475569\">").Append(E(contacts)).Append("</text>");
            sb.Append("<line x1=\"0\" y1=\"63\" x2=\"").Append(width.ToString("0.##", ci)).Append("\" y2=\"63\" stroke=\"#0F172A\" stroke-width=\"2\"/></g>");
            return sb.ToString();
        }
    }
}
