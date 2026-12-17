// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>Risultato per un host. Tutti i dati sono raccolti in sola lettura (nessun tentativo di accesso).</summary>
    public sealed class HostResult
    {
        public uint Ip;
        public string IpText => Ipv4Subnet.ToIp(Ip);
        public bool PingOk;
        public long Rtt = -1;
        public int Ttl = -1;
        public string Mac = "";
        public string Vendor = "";
        /// <summary>Nome da DNS inverso.</summary>
        public string Name = "";
        public string NetBiosName = "", Workgroup = "";
        public string MdnsName = "";
        public readonly List<string> MdnsServices = new List<string>();
        public string SsdpServer = "", SsdpFriendly = "", SsdpManufacturer = "", SsdpModel = "";
        public string SnmpDescr = "", SnmpName = "", SnmpObjectId = "";
        public string HttpTitle = "", HttpServer = "";
        public string TlsSubject = "", TlsIssuer = "";
        public DateTime? TlsNotAfter;
        public readonly List<(int port, string banner)> Open = new List<(int, string)>();
        /// <summary>Dettagli aggiuntivi per porta (titolo HTTP, certificato TLS...).</summary>
        public readonly Dictionary<int, string> PortDetail = new Dictionary<int, string>();
        public bool IsNew;
        /// <summary>16.11: ora di comparsa durante «Resta in ascolto».</summary>
        public DateTime? SeenAt;
        /// <summary>16.11: possibile conflitto IP (stesso IP, MAC cambiato) durante l'ascolto.</summary>
        public string Conflict = "";
        /// <summary>Trovato solo da mDNS/SSDP (non risponde al ping, es. firewall che filtra ICMP).</summary>
        public bool Multicast;
        /// <summary>Ping senza risposta ma una porta TCP di controllo (80, 443, 445, 22, 3389) ha risposto (aperta o rifiutata): host acceso.</summary>
        public bool TcpAlive;
        public readonly List<string> FoundBy = new List<string>();   // 16.15: metodi che hanno trovato l'apparato (ARP, ping, porta, UDP, mDNS...)
        /// <summary>Copia mostrata appena l'host è rilevato: nome, NetBIOS e porte arrivano dopo (seconda fase).</summary>
        public bool Partial;

        public bool Alive => PingOk || Mac.Length > 0 || Multicast || TcpAlive;
        public string State => (PingOk ? "attivo" : Mac.Length > 0 ? "attivo (solo ARP)" : Multicast ? "attivo (mDNS/UPnP)" : Open.Count > 0 ? "porte aperte (ping filtrato)" : TcpAlive ? "attivo (risponde su TCP, ping filtrato)" : "nessuna risposta") + (FoundBy.Count > 0 ? " · trovato con: " + string.Join(", ", FoundBy) : "");

        /// <summary>Istantanea della fase di rilevamento (oggetto separato: l'originale continua a essere arricchito in parallelo).</summary>
        public HostResult Snapshot() => new HostResult { Ip = Ip, PingOk = PingOk, Rtt = Rtt, Ttl = Ttl, Mac = Mac, Vendor = Vendor, Name = Name, Multicast = Multicast, TcpAlive = TcpAlive, IsNew = IsNew, Partial = true };
        /// <summary>Nome migliore disponibile: DNS, poi NetBIOS, mDNS, SNMP sysName, SSDP friendlyName.</summary>
        public string DisplayName => new[] { Name, NetBiosName, MdnsName, SnmpName, SsdpFriendly }.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";
        public string Hints
        {
            get
            {
                var sb = new StringBuilder();
                lock (Open) foreach (var o in Open) sb.Append(o.banner).Append(' ');
                lock (PortDetail) foreach (var d in PortDetail.Values) sb.Append(d).Append(' ');
                foreach (var s in new[] { HttpServer, HttpTitle, TlsSubject, TlsIssuer, SnmpDescr, SsdpServer, SsdpManufacturer, SsdpModel, SsdpFriendly }) sb.Append(s).Append(' ');
                lock (MdnsServices) foreach (var s in MdnsServices) sb.Append(s).Append(' ');
                if (NetBiosName.Length > 0) sb.Append("windows-netbios ");
                return sb.ToString().Trim();
            }
        }
        public string OsGuess => Core.DeviceType.GuessOs(Ttl, Hints.Replace("windows-netbios", ""));
        public string OsHint => OsGuess;
        public string DeviceType { get { List<int> p; lock (Open) p = Open.Select(o => o.port).ToList(); return Core.DeviceType.Infer(Vendor, p, Ttl, Hints.Replace("windows-netbios", NetBiosName.Length > 0 && !p.Contains(22) ? "windows" : "")); } }
        public string RttText => Rtt >= 0 ? Rtt + " ms" : "";
        public string PortsText { get { lock (Open) return string.Join(", ", Open.OrderBy(o => o.port).Select(o => o.port + (PortCatalog.Name(o.port).Length > 0 ? "/" + PortCatalog.Name(o.port) : ""))); } }

        /// <summary>Righe "porta, servizio, dettaglio" per il report.</summary>
        public List<(int port, string service, string detail)> Services()
        {
            lock (Open)
                return Open.OrderBy(o => o.port).Select(o =>
                {
                    string extra; lock (PortDetail) PortDetail.TryGetValue(o.port, out extra!);
                    var d = string.Join(" · ", new[] { o.banner, extra ?? "" }.Where(s => s.Length > 0));
                    return (o.port, PortCatalog.Name(o.port), d);
                }).ToList();
        }

        /// <summary>Informazioni aggiuntive (scansione approfondita) in una riga.</summary>
        public string ExtraText()
        {
            var p = new List<string>();
            if (NetBiosName.Length > 0) p.Add("NetBIOS " + NetBiosName + (Workgroup.Length > 0 ? " (" + Workgroup + ")" : ""));
            if (MdnsName.Length > 0 || MdnsServices.Count > 0) p.Add("mDNS " + string.Join(" ", new[] { MdnsName, MdnsServices.Count > 0 ? "[" + string.Join(", ", MdnsServices.Distinct().Select(Mdns.ServiceLabel)) + "]" : "" }.Where(s => s.Length > 0)));
            if (SsdpServer.Length > 0 || SsdpModel.Length > 0) p.Add("UPnP " + string.Join(" ", new[] { SsdpManufacturer, SsdpModel, SsdpFriendly.Length > 0 ? "\"" + SsdpFriendly + "\"" : "", SsdpModel.Length == 0 ? SsdpServer : "" }.Where(s => s.Length > 0)));
            if (SnmpDescr.Length > 0) p.Add("SNMP " + (SnmpDescr.Length > 90 ? SnmpDescr.Substring(0, 89) + "…" : SnmpDescr));
            if (HttpTitle.Length > 0) p.Add("Web \"" + HttpTitle + "\"");
            if (TlsSubject.Length > 0) p.Add("TLS " + TlsSubject + (TlsNotAfter.HasValue ? " scade " + TlsNotAfter.Value.ToString("dd/MM/yyyy") : ""));
            return string.Join(" · ", p);
        }
    }

    /// <summary>Dati di un report di scansione (intestazione + host), indipendenti dal formato.</summary>
    public sealed class ScanReport
    {
        public string Client = "", Site = "", Notes = "", Range = "", ProfileName = "", ProfileDescription = "";
        /// <summary>Timbro del tecnico (TechStamp.Text()), vuoto = nessun timbro. La firma fissa iSINAPSi resta sempre.</summary>
        public string Stamp = "";
        public DateTime Started = DateTime.Now;
        public TimeSpan Duration;
        public bool Interrupted;
        public int Scanned;
        public List<HostResult> Hosts = new List<HostResult>();

        /// <summary>Null → vuoti (report generati da codice esterno o dati incompleti): chiamata da CSV/HTML/PDF.</summary>
        public ScanReport Normalize()
        {
            Client ??= ""; Site ??= ""; Stamp = TechStamp.Clean(Stamp ?? "", 120); Notes ??= ""; Range ??= ""; ProfileName ??= ""; ProfileDescription ??= "";
            Hosts = (Hosts ?? new List<HostResult>()).Where(h => h != null).ToList();
            return this;
        }

        public string Title => "Inventario di rete" + (Client.Trim().Length > 0 ? " - " + Client.Trim() : "");
        public int NewCount => Hosts.Count(h => h.IsNew);
        public int OpenPortCount => Hosts.Sum(h => h.Open.Count);
        public List<(string type, int count)> ByType() =>
            Hosts.GroupBy(h => h.DeviceType.Length > 0 ? h.DeviceType : "non determinato").Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Key).ToList();
        public List<(int port, string name, int count)> TopServices(int max = 12) =>
            Hosts.SelectMany(h => h.Open.Select(o => o.port)).GroupBy(p => p).Select(g => (g.Key, PortCatalog.Name(g.Key), g.Count())).OrderByDescending(x => x.Item3).ThenBy(x => x.Key).Take(max).ToList();
        public string FileStem()
        {
            var who = string.Join("_", new[] { Client.Trim(), Site.Trim() }.Where(s => s.Length > 0));
            var safe = string.Concat((who.Length > 0 ? who : "rete").Split(System.IO.Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':' }).ToArray())).Replace(' ', '_');
            return $"{Started:yyyy-MM-dd_HHmm}_{safe}_dispositivi";
        }
    }

    public static class ReportText
    {
        public static string Csv(ScanReport r)
        {
            r.Normalize();
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder("Stato;IP;Nome;NetBIOS;MAC;Produttore;Tipo probabile;Sistema probabile;RTT ms;TTL;Porte aperte;Dettagli;Nuovo\r\n");
            foreach (var h in r.Hosts.OrderBy(h => h.Ip))
                sb.Append(string.Join(";", new[] { h.State, h.IpText, h.DisplayName, h.NetBiosName, h.Mac, h.Vendor, h.DeviceType, h.OsGuess, h.Rtt >= 0 ? h.Rtt.ToString(CultureInfo.InvariantCulture) : "", h.Ttl > 0 ? h.Ttl.ToString(CultureInfo.InvariantCulture) : "", h.PortsText, h.ExtraText(), h.IsNew ? "sì" : "" }.Select(C))).Append("\r\n");
            if (r.Stamp.Length > 0) sb.Append("\r\n").Append(C(r.Stamp)).Append("\r\n");
            sb.Append(C(Brand.ReportFooter)).Append("\r\n");
            return ReportBranding.ApplyText(sb.ToString());
        }

        public static string Html(ScanReport r)
        {
            r.Normalize();
            static string E(string s) => WebUtility.HtmlEncode(s ?? "");
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(r.Title)).Append("</title><style>");
            sb.Append("body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#0f172a}h1{color:#6D28D9;margin:0}h2{color:#6D28D9;font-size:16px;margin:22px 0 6px}.sub{color:#475569;margin:4px 0 14px}");
            sb.Append(".meta td{border:none;padding:2px 14px 2px 0;font-size:13px}.meta td:first-child{color:#475569}");
            sb.Append("table{border-collapse:collapse;width:100%;font-size:13px}th{background:#6D28D9;color:#fff;text-align:left;padding:6px}td{border-bottom:1px solid #e2e8f0;padding:5px 6px;vertical-align:top}");
            sb.Append("tr.new td{background:#f4ffd6}.mono{font-family:Consolas,monospace}.notes{white-space:pre-wrap;border-left:3px solid #B0FF00;padding:6px 10px;background:#f8fafc}");
            sb.Append("footer{margin-top:28px;border-top:3px solid #B0FF00;padding-top:8px;color:#475569;font-size:12px}footer b{color:#6D28D9}.stamp{font-family:Consolas,monospace;color:#0f172a;border:1px dashed #6D28D9;padding:1px 6px;display:inline-block;margin-top:4px}</style></head><body>");
            sb.Append("<h1>").Append(E(r.Title)).Append("</h1>");
            sb.Append("<table class=\"meta\">");
            void M(string k, string v) { if (v.Length > 0) sb.Append("<tr><td>").Append(E(k)).Append("</td><td>").Append(E(v)).Append("</td></tr>"); }
            M("Cliente", r.Client.Trim()); M("Sede", r.Site.Trim()); M("Data e ora", r.Started.ToString("dd/MM/yyyy HH:mm")); M("Intervallo / subnet", r.Range);
            M("Tipo di scansione", r.ProfileName + (r.ProfileDescription.Length > 0 ? " (" + r.ProfileDescription + ")" : ""));
            M("Durata", ScanEstimate.Format(r.Duration) + (r.Interrupted ? " - interrotta dall'utente" : ""));
            sb.Append("</table>");
            sb.Append("<h2>Riepilogo</h2><div class=\"sub\">").Append(r.Scanned).Append(" indirizzi analizzati · ").Append(r.Hosts.Count).Append(" dispositivi · ").Append(r.NewCount).Append(" nuovi · ").Append(r.OpenPortCount).Append(" porte aperte</div>");
            sb.Append("<div class=\"sub\">").Append(string.Join(" · ", r.ByType().Select(t => E(t.type) + ": " + t.count))).Append("</div>");
            sb.Append("<h2>Dispositivi</h2><table><tr><th>IP</th><th>Nome</th><th>MAC</th><th>Produttore</th><th>Tipo probabile</th><th>Sistema</th><th>RTT</th><th>Porte aperte</th></tr>");
            foreach (var h in r.Hosts.OrderBy(h => h.Ip))
                sb.Append(h.IsNew ? "<tr class=\"new\">" : "<tr>").Append("<td class=\"mono\">").Append(E(h.IpText)).Append("</td><td>").Append(E(h.DisplayName)).Append("</td><td class=\"mono\">").Append(E(h.Mac))
                  .Append("</td><td>").Append(E(h.Vendor)).Append("</td><td>").Append(E(h.DeviceType)).Append("</td><td>").Append(E(h.OsGuess)).Append("</td><td>").Append(E(h.RttText)).Append("</td><td>").Append(E(h.PortsText)).Append("</td></tr>");
            sb.Append("</table>");
            var withSvc = r.Hosts.Where(h => h.Open.Count > 0 || h.ExtraText().Length > 0).OrderBy(h => h.Ip).ToList();
            if (withSvc.Count > 0)
            {
                sb.Append("<h2>Porte e servizi</h2><table><tr><th>IP</th><th>Porta</th><th>Servizio</th><th>Dettaglio (banner, titolo, certificato)</th></tr>");
                foreach (var h in withSvc)
                {
                    var x = h.ExtraText();
                    if (x.Length > 0) sb.Append("<tr><td class=\"mono\">").Append(E(h.IpText)).Append("</td><td></td><td>info</td><td>").Append(E(x)).Append("</td></tr>");
                    foreach (var s in h.Services())
                        sb.Append("<tr><td class=\"mono\">").Append(E(h.IpText)).Append("</td><td>").Append(s.port).Append("/tcp</td><td>").Append(E(s.service)).Append("</td><td>").Append(E(s.detail)).Append("</td></tr>");
                }
                sb.Append("</table>");
            }
            if (r.Notes.Trim().Length > 0) sb.Append("<h2>Note</h2><div class=\"notes\">").Append(E(r.Notes.Trim())).Append("</div>");
            sb.Append("<p style=\"font-size:12px;color:#475569\">Tipo e sistema sono dedotti da produttore (OUI IEEE), porte, TTL e risposte dei servizi: sono indicativi. Righe evidenziate = dispositivi non presenti nello storico.</p>");
            sb.Append("<footer>").Append(Brand.CreditHtml).Append(" · Report generato con ").Append(E(Brand.NameTm)).Append(" ").Append(E(Brand.Version));
            if (r.Stamp.Length > 0) sb.Append("<br><span class=\"stamp\">").Append(E(r.Stamp)).Append("</span>");
            sb.Append("</footer></body></html>");
            return ReportBranding.ApplyHtml(sb.ToString());
        }
    }
}
