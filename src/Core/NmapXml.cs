// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace ISinapsiNetworking.Core
{
    /// <summary>16.11 · idea 6: prodotto e versione dai banner e dall'intestazione Server HTTP già letti (nessuna sonda in più).</summary>
    public static class ServiceGuess
    {
        static readonly (Regex rx, string product)[] Rules =
        {
            (new Regex(@"SSH-[\d.]+-OpenSSH[_-]([\w.]+)", RegexOptions.IgnoreCase), "OpenSSH"),
            (new Regex(@"SSH-[\d.]+-dropbear[_-]?([\w.]*)", RegexOptions.IgnoreCase), "Dropbear"),
            (new Regex(@"SSH-[\d.]+-ROSSSH", RegexOptions.IgnoreCase), "MikroTik RouterOS SSH"),
            (new Regex(@"SSH-[\d.]+-Cisco-([\w.]+)", RegexOptions.IgnoreCase), "Cisco SSH"),
            (new Regex(@"nginx/?([\w.]*)", RegexOptions.IgnoreCase), "nginx"),
            (new Regex(@"Apache/?([\w.]*)", RegexOptions.IgnoreCase), "Apache httpd"),
            (new Regex(@"lighttpd/?([\w.]*)", RegexOptions.IgnoreCase), "lighttpd"),
            (new Regex(@"Microsoft-IIS/?([\w.]*)", RegexOptions.IgnoreCase), "Microsoft IIS"),
            (new Regex(@"Microsoft-HTTPAPI/?([\w.]*)", RegexOptions.IgnoreCase), "Microsoft HTTPAPI"),
            (new Regex(@"mini_httpd/?([\w.]*)", RegexOptions.IgnoreCase), "mini_httpd"),
            (new Regex(@"uhttpd/?([\w.]*)", RegexOptions.IgnoreCase), "uhttpd (OpenWrt)"),
            (new Regex(@"Boa/?([\w.]*)", RegexOptions.IgnoreCase), "Boa"),
            (new Regex(@"GoAhead[-/]?([\w.-]*)", RegexOptions.IgnoreCase), "GoAhead"),
            (new Regex(@"RomPager/?([\w.]*)", RegexOptions.IgnoreCase), "RomPager"),
            (new Regex(@"micro_httpd", RegexOptions.IgnoreCase), "micro_httpd"),
            (new Regex(@"vsFTPd ([\w.]+)", RegexOptions.IgnoreCase), "vsftpd"),
            (new Regex(@"ProFTPD ([\w.]+)", RegexOptions.IgnoreCase), "ProFTPD"),
            (new Regex(@"FileZilla Server ([\w.]+)", RegexOptions.IgnoreCase), "FileZilla Server"),
            (new Regex(@"Postfix", RegexOptions.IgnoreCase), "Postfix smtpd"),
            (new Regex(@"Exim ([\w.]+)", RegexOptions.IgnoreCase), "Exim"),
            (new Regex(@"MikroTik", RegexOptions.IgnoreCase), "MikroTik"),
        };

        /// <summary>(prodotto, versione) o ("","") se non riconosciuto.</summary>
        public static (string product, string version) Guess(string text)
        {
            text ??= "";
            foreach (var (rx, prod) in Rules)
            {
                var m = rx.Match(text);
                if (m.Success) return (prod, m.Groups.Count > 1 ? m.Groups[1].Value.Trim('.', '-', '_') : "");
            }
            return ("", "");
        }

        /// <summary>Idea 7: avviso sulla scadenza del certificato TLS.</summary>
        public static string TlsNote(DateTime notAfter, DateTime now) => notAfter < now ? " · SCADUTO" : (notAfter - now).TotalDays <= 30 ? $" · scade tra {(int)(notAfter - now).TotalDays} giorni" : "";

        public static string Text(string text) { var (p, v) = Guess(text); return p.Length == 0 ? "" : v.Length > 0 ? p + " " + v : p; }

        /// <summary>Elenco «porta: prodotto versione» dell'host.</summary>
        public static List<(int port, string product, string version)> ForHost(HostResult h)
        {
            var list = new List<(int, string, string)>();
            List<(int port, string banner)> open; lock (h.Open) open = h.Open.OrderBy(o => o.port).ToList();
            foreach (var (port, banner) in open)
            {
                string d; lock (h.PortDetail) h.PortDetail.TryGetValue(port, out d!);
                var (p, v) = Guess(banner + " " + (d ?? ""));
                if (p.Length == 0 && h.HttpServer.Length > 0 && (port == 80 || port == 443 || port == 8080 || port == 8443 || port == 8000 || port == 8081)) (p, v) = Guess(h.HttpServer);
                if (p.Length > 0) list.Add((port, p, v));
            }
            return list;
        }
    }

    /// <summary>16.11 · idea 9: esportazione XML compatibile con il formato di nmap (-oX), leggibile da strumenti che importano nmap.</summary>
    public static class NmapXml
    {
        static long Unix(DateTime t) => new DateTimeOffset(t).ToUnixTimeSeconds();

        public static string Build(ScanReport r, IEnumerable<int>? scannedPorts = null)
        {
            var sb = new StringBuilder();
            var set = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false };
            using (var w = XmlWriter.Create(new StringWriterUtf8(sb), set))
            {
                w.WriteStartDocument();
                w.WriteDocType("nmaprun", null, null, null);
                w.WriteStartElement("nmaprun");
                w.WriteAttributeString("scanner", "nmap");
                w.WriteAttributeString("args", Brand.Name + " " + Brand.Version + " · " + r.ProfileName + " · " + r.Range);
                w.WriteAttributeString("start", Unix(r.Started).ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("startstr", r.Started.ToString("ddd MMM dd HH:mm:ss yyyy", CultureInfo.InvariantCulture));
                w.WriteAttributeString("version", "7.94");
                w.WriteAttributeString("xmloutputversion", "1.05");
                w.WriteComment(" Generato da " + Brand.Name + " " + Brand.Version + " (formato compatibile nmap; nessuna scansione SYN raw) · iSINAPSi · " + Brand.Powered + " ");
                var ports = (scannedPorts ?? Array.Empty<int>()).ToList();
                w.WriteStartElement("scaninfo"); w.WriteAttributeString("type", "connect"); w.WriteAttributeString("protocol", "tcp");
                w.WriteAttributeString("numservices", ports.Count.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("services", Compact(ports)); w.WriteEndElement();
                foreach (var h in r.Hosts.OrderBy(h => h.Ip))
                {
                    w.WriteStartElement("host");
                    w.WriteStartElement("status"); w.WriteAttributeString("state", h.Alive ? "up" : "down");
                    w.WriteAttributeString("reason", h.PingOk ? "echo-reply" : h.Mac.Length > 0 ? "arp-response" : h.TcpAlive ? "syn-ack" : "user-set"); w.WriteEndElement();
                    w.WriteStartElement("address"); w.WriteAttributeString("addr", h.IpText); w.WriteAttributeString("addrtype", "ipv4"); w.WriteEndElement();
                    if (h.Mac.Length > 0)
                    {
                        w.WriteStartElement("address"); w.WriteAttributeString("addr", h.Mac.Replace('-', ':').ToUpperInvariant()); w.WriteAttributeString("addrtype", "mac");
                        if (h.Vendor.Length > 0) w.WriteAttributeString("vendor", h.Vendor); w.WriteEndElement();
                    }
                    w.WriteStartElement("hostnames");
                    if (h.DisplayName.Length > 0) { w.WriteStartElement("hostname"); w.WriteAttributeString("name", h.DisplayName); w.WriteAttributeString("type", "PTR"); w.WriteEndElement(); }
                    w.WriteEndElement();
                    w.WriteStartElement("ports");
                    var svc = ServiceGuess.ForHost(h).ToDictionary(x => x.port);
                    List<(int port, string banner)> open; lock (h.Open) open = h.Open.OrderBy(o => o.port).ToList();
                    foreach (var (port, banner) in open)
                    {
                        w.WriteStartElement("port"); w.WriteAttributeString("protocol", "tcp"); w.WriteAttributeString("portid", port.ToString(CultureInfo.InvariantCulture));
                        w.WriteStartElement("state"); w.WriteAttributeString("state", "open"); w.WriteAttributeString("reason", "syn-ack"); w.WriteEndElement();
                        w.WriteStartElement("service"); w.WriteAttributeString("name", PortCatalog.Name(port).Length > 0 ? PortCatalog.Name(port).ToLowerInvariant() : "unknown");
                        if (svc.TryGetValue(port, out var s)) { w.WriteAttributeString("product", s.product); if (s.version.Length > 0) w.WriteAttributeString("version", s.version); }
                        w.WriteAttributeString("method", svc.ContainsKey(port) ? "probed" : "table"); w.WriteAttributeString("conf", svc.ContainsKey(port) ? "8" : "3");
                        w.WriteEndElement();
                        if (banner.Length > 0) { w.WriteStartElement("script"); w.WriteAttributeString("id", "banner"); w.WriteAttributeString("output", Clean(banner)); w.WriteEndElement(); }
                        w.WriteEndElement();
                    }
                    w.WriteEndElement();
                    if (h.OsGuess.Length > 0)
                    {
                        w.WriteStartElement("os"); w.WriteStartElement("osmatch"); w.WriteAttributeString("name", h.OsGuess); w.WriteAttributeString("accuracy", "50"); w.WriteEndElement(); w.WriteEndElement();
                    }
                    if (h.Rtt >= 0) { w.WriteStartElement("times"); w.WriteAttributeString("srtt", (h.Rtt * 1000).ToString(CultureInfo.InvariantCulture)); w.WriteEndElement(); }
                    w.WriteEndElement();
                }
                w.WriteStartElement("runstats");
                var end = r.Started + r.Duration;
                w.WriteStartElement("finished"); w.WriteAttributeString("time", Unix(end).ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("elapsed", r.Duration.TotalSeconds.ToString("0.00", CultureInfo.InvariantCulture));
                w.WriteAttributeString("exit", r.Interrupted ? "error" : "success"); w.WriteEndElement();
                int up = r.Hosts.Count(h => h.Alive);
                w.WriteStartElement("hosts"); w.WriteAttributeString("up", up.ToString(CultureInfo.InvariantCulture)); w.WriteAttributeString("down", Math.Max(0, r.Scanned - up).ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("total", Math.Max(r.Scanned, up).ToString(CultureInfo.InvariantCulture)); w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndDocument();
            }
            return sb.ToString();
        }

        static string Clean(string s) => new string((s ?? "").Where(c => c == '\t' || c >= ' ').ToArray()).Trim();

        public static string Compact(List<int> ports)
        {
            var p = ports.Distinct().OrderBy(x => x).ToList(); var parts = new List<string>();
            for (int i = 0; i < p.Count;)
            {
                int j = i; while (j + 1 < p.Count && p[j + 1] == p[j] + 1) j++;
                parts.Add(j > i ? p[i] + "-" + p[j] : p[i].ToString(CultureInfo.InvariantCulture)); i = j + 1;
            }
            return string.Join(",", parts);
        }

        sealed class StringWriterUtf8 : System.IO.StringWriter { public StringWriterUtf8(StringBuilder sb) : base(sb, CultureInfo.InvariantCulture) { } public override Encoding Encoding => new UTF8Encoding(false); }
    }
}
