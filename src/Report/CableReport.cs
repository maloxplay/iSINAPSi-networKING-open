// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// Rapporto e relazione tecnica del «Collaudo cavi/link» in CSV, HTML e PDF: verifica prestazionale del collegamento fino a 1 Gbit/s.
    /// </summary>
    public static class CableReport
    {
        public const string Disclaimer = "Verifica prestazionale del collegamento fino a 1 Gbit/s.";
        public const string LinkOnlyNote = "Verifica del collegamento senza misura del throughput: all'altro capo non c'è un server di test di prova; si controllano velocità e duplex negoziati, stabilità del link, contatori di errore e, se indicato un IP, un ping lungo con pacchetti grandi.";
        public const string CpuNote = "La CPU di un router (OpenWrt) o di un piccolo computer usato come server di test può limitare il throughput, soprattutto a 1 Gbit/s: un risultato sotto le attese senza errori sulla scheda non va scambiato per un difetto del cavo.";
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string F(double v, string f = "0.0") => v.ToString(f, It);

        public static string Title(CableTestResult r) => r.LinkOnly ? "Collaudo cavi/link — verifica del collegamento (senza throughput)" : "Collaudo cavi/link — verifica prestazionale fino a 1 Gbit/s";
        public static string FileStem(CableTestResult r) => "test-cavo-" + r.Started.ToString("yyyyMMdd-HHmmss");

        public static List<(string k, string v)> Summary(CableTestResult r)
        {
            var c = r.Config; var l = r.Before; bool hasBaseRow = c.BaselineUp > 0 || c.BaselineDown > 0;
            var rows = new List<(string, string)>
            {
                ("Esito", CableEvaluator.ResultTitle(r)),
                ("Data e ora", r.Started.ToString("dd/MM/yyyy HH:mm:ss") + " – " + r.Finished.ToString("HH:mm:ss") + $" (durata {(int)(r.Finished - r.Started).TotalMinutes:00}:{(r.Finished - r.Started).Seconds:00})"),
                ("Cliente", c.Customer), ("Etichetta presa / cavo", c.Label), ("Ubicazione", c.Location),
                ("Categoria dichiarata", CableEvaluator.CategoryName(c.Category) + $" · atteso link a {CableEvaluator.ExpectedLinkMbps(c)} Mbit/s"),
                ("Velocità di riferimento", CableEvaluator.ScaleName(CableEvaluator.Scale(c), c.Category) + (c.ScaleMbps > 0 ? " (scelta manualmente)" : " (massimo della categoria)") + (CableEvaluator.Scale(c) > CableEvaluator.MaxSpeedMbps ? " · oltre 1 Gbit/s non misurato in questa versione" : "")),
                ("Lunghezza (m)", c.LengthM.HasValue ? F(c.LengthM.Value, "0.#") + " m (misurata con il tester esterno e inserita dal tecnico)" + (c.LengthM.Value > 90 ? " — oltre 90 m: supera il limite del link permanente TIA-568 / ISO/IEC 11801 (canale 100 m); nota informativa, l'esito non cambia" : "") : "non indicata"),
                ("Server di test", CableEvaluator.TerminatorDisplay(c) + (c.Host.Length > 0 ? $" · {c.Host}" + (c.Terminator == CableTerminator.LinkOnly ? " (ping)" : ":" + c.Port) : "")),
                ("Modello del server di test", c.TerminatorModel),
                ("Scheda locale", l == null ? "non individuata" : $"{l.Name} · {l.Description}"),
                ("Velocità e duplex negoziati", l == null ? "" : $"{l.SpeedText} · {l.DuplexText} · MTU {l.Mtu}" + (r.After != null && r.After.SpeedMbps != l.SpeedMbps ? $" (a fine prova {r.After.SpeedText})" : "")),
                ("IP locale", r.LocalIp),
                ("Condizioni di misura", PowerConditions.Text(c.PowerSource, c.BatteryPct, c.PowerPlan, c.WifiState, c.PerfMode, c.BatterySaver, c.PerfFrom)),
                ("Avvertenza taratura", hasBaseRow ? PowerConditions.Mismatch(c.BaselinePower, c.PowerSource) : ""),
                ("Metodo", r.Engine),
            };
            if (!r.LinkOnly) rows.Add(("Riferimento TCP", SpeedMath.Both(r.ReferenceTcpMbps, "0") + $" (massimo pratico con MTU 1500, RFC 6349; soglia di conformità {(c.Thr ?? CableEvaluator.Current).OneWayRef:0}%)"));
            if (l != null && l.Driver.Length > 0) rows.Insert(rows.FindIndex(x => x.Item1 == "Scheda locale") + 1, ("Driver della scheda", l.Driver));
            if (c.IsCalibration) rows.Insert(1, ("Tipo di prova", "Test taratura: cordone corto noto buono, tetto reale della catena host + scheda + server di test"));
            else if (!r.LinkOnly) rows.Add(("Taratura", c.BaselineUp > 0 || c.BaselineDown > 0 ? $"{c.BaselineText} · conforme se almeno la soglia: {(c.Thr ?? CableEvaluator.Current).OneWayCal:0}% in un senso, {(c.Thr ?? CableEvaluator.Current).BidirCal:0}% nei due sensi insieme (dettaglio nelle soglie sotto)" + Pct(r, c) : "nessuna taratura: soglie assolute (massimo pratico TCP)"));
            // alpha16.7: tutte le soglie realmente usate (quelle diverse dal predefinito sono marcate «soglia personalizzata»)
            if (!r.LinkOnly) rows.Add(("Soglie di conformità", CableEvaluator.ThresholdsText(c.Thr)));
            if (c.Notes.Trim().Length > 0) rows.Add(("Note", c.Notes.Trim()));
            return rows.Where(x => x.Item2.Length > 0).ToList();
        }

        private static string Pct(CableTestResult r, CableTestConfig c)
        {
            var tu = r.Phases.FirstOrDefault(p => p.Ran && !p.Udp && !p.Bidir && p.Up); var td = r.Phases.FirstOrDefault(p => p.Ran && !p.Udp && !p.Bidir && !p.Up);
            var parts = new List<string>();
            if (td != null && c.BaselineDown > 0) parts.Add($"download {SpeedMath.Both(td.Mbps, "0")} = {CableEvaluator.PctOf(100 * td.Mbps / c.BaselineDown, "", "alla taratura").Trim()}");
            if (tu != null && c.BaselineUp > 0) parts.Add($"upload {SpeedMath.Both(tu.Mbps, "0")} = {CableEvaluator.PctOf(100 * tu.Mbps / c.BaselineUp, "", "alla taratura").Trim()}");
            return parts.Count > 0 ? " · " + string.Join(" · ", parts) : "";
        }

        public static (List<string> cols, List<List<string>> rows) Measures(CableTestResult r)
        {
            var cols = new List<string> { "Misura", "Risultato", "Dettagli" };
            var rows = new List<List<string>>();
            var secRows = new List<List<string>>();   // alpha16.7: prova secondaria (TCP nei due sensi) in coda alle primarie
            foreach (var p in r.Phases)
            {
                if (!p.Ran) { rows.Add(new List<string> { p.Title, "non eseguita", p.Error }); continue; }
                if (p.Udp) rows.Add(new List<string> { p.Title, F(p.Mbps) + " Mbit/s\n" + SpeedMath.MB(p.Mbps), $"impostati {SpeedMath.Both(p.TargetMbps, "0")} · persi {p.Lost}/{p.Packets} ({F(p.LostPercent, "0.000")}%) · jitter {F(p.JitterMs, "0.000")} ms" });
                else (p.Bidir ? secRows : rows).Add(new List<string> { p.Title + (p.Bidir ? " — secondaria" : ""), F(p.Mbps) + " Mbit/s\n" + SpeedMath.MB(p.Mbps), $"{CableEvaluator.PctOf(r.ReferenceTcpMbps > 0 ? 100 * p.Mbps / r.ReferenceTcpMbps : 0, "del riferimento", "al riferimento")} · {F(p.Seconds, "0.0")} s · " + (p.Retransmits >= 0 ? $"ritrasmissioni {p.Retransmits} · " : "") + (p.ReceiverSide ? "misurato da chi riceve" : "misurato da chi invia") + (p.ServerCpu >= 0 ? $" · CPU server {F(p.ServerCpu, "0")}%" : "") });
            }
            void Ping(PingStats? p, string name) { if (p != null && p.Sent > 0) rows.Add(new List<string> { name, p.Received > 0 ? F(p.Median, "0.00") + " ms" : "nessuna risposta", p.Summary + (p.Size > 32 ? $" · {p.Size} byte" + (p.DontFragment ? " DF" : "") : "") }); }
            Ping(r.IdlePing, "Ping a riposo"); Ping(r.LoadPing, "Ping sotto carico"); Ping(r.LargePing, "Ping lungo");
            if (r.Before != null && r.After != null)
            {
                string D(long a, long b) { var d = LinkSnapshot.Delta(a, b); return d < 0 ? "n.d." : "+" + d; }
                rows.Add(new List<string> { "Contatori della scheda", "delta", $"errori ricezione {D(r.Before.InErrors, r.After.InErrors)} · CRC {D(r.Before.CrcErrors, r.After.CrcErrors)} · errori trasmissione {D(r.Before.OutErrors, r.After.OutErrors)} · scarti ricezione {D(r.Before.InDiscards, r.After.InDiscards)} · scarti trasmissione {D(r.Before.OutDiscards, r.After.OutDiscards)}" });
            }
            if (r.LinkSamples.Count > 0)
                rows.Add(new List<string> { "Stabilità del link", r.LinkSamples.All(s => s.Up) && r.LinkSamples.Where(s => s.SpeedMbps > 0).Select(s => s.SpeedMbps).Distinct().Count() <= 1 ? "stabile" : "instabile", $"{r.LinkSamples.Count} letture ogni secondo · cadute {r.LinkSamples.Count(s => !s.Up)} · velocità viste: " + string.Join(", ", r.LinkSamples.Where(s => s.SpeedMbps > 0).Select(s => s.SpeedMbps).Distinct().Select(s => s + " Mbit/s")) });
            rows.AddRange(secRows);
            return (cols, rows);
        }

        /// <summary>Relazione tecnica narrativa: oggetto, strumenti, metodo, risultati, conclusioni, limiti.</summary>
        public static List<(string head, List<string> paras)> Narrative(CableTestResult r)
        {
            var c = r.Config; var cat = CableEvaluator.CategoryName(c.Category); var l = r.Before;
            var s = new List<(string, List<string>)>();
            var where = string.Join(", ", new[] { c.Label.Trim().Length > 0 ? "presa/cavo «" + c.Label.Trim() + "»" : "", c.Location.Trim(), c.Customer.Trim().Length > 0 ? "cliente " + c.Customer.Trim() : "" }.Where(x => x.Length > 0));
            s.Add(("1. Oggetto", new List<string> {
                $"Il {r.Started:dd/MM/yyyy} alle {r.Started:HH:mm} è stato verificato il collegamento in rame dichiarato {cat}" + (where.Length > 0 ? " (" + where + ")" : "") + (c.LengthM.HasValue ? $", lunghezza {F(c.LengthM.Value, "0.#")} m" : "") + ".",
                r.LinkOnly ? LinkOnlyNote : $"Scopo: accertare che il collegamento negozi la velocità attesa per la categoria ({CableEvaluator.ExpectedLinkMbps(c)} Mbit/s) e trasporti dati vicino al massimo pratico, senza errori né perdite. Verifica prestazionale fino a 1 Gbit/s." }));
            var tools = new List<string> { $"Programma: {Brand.NameTm} {Brand.Version} ({Brand.ReportFooter}) sull'host del tecnico" + (l != null ? $", scheda «{l.Name}» ({l.Description})" : "") + "." };
            if (c.Terminator == CableTerminator.LinkOnly) tools.Add("All'altro capo: switch o apparato senza server di test di prova" + (c.Host.Length > 0 ? $"; IP usato per il ping: {c.Host}" : "") + ".");
            else tools.Add($"Server di test all'altro capo: {CableEvaluator.TerminatorDisplay(c)}" + (c.TerminatorModel.Trim().Length > 0 ? $", modello {c.TerminatorModel.Trim()}" : "") + $", indirizzo {c.Host}:{c.Port}.");
            tools.Add(c.UsesIperf3 ? "Throughput misurato con il client iperf3 integrato nel programma (protocollo di iperf3 implementato in codice proprio; sul server di test il programma iperf3 standard, licenza BSD-3-Clause, in modalità server)." :
                c.Terminator == CableTerminator.NetworkingPc ? "Throughput misurato con il protocollo NKLAN1 fra due istanze di iSINAPSi | networKING (una in modalità server test con token)." : "Nessun traffico di prova generato.");
            tools.Add("Stato della scheda letto dal sistema operativo (" + (l?.Source ?? "n.d.") + ").");
            s.Add(("2. Strumenti", tools));
            var met = new List<string>();
            met.Add("Lettura della scheda locale prima e dopo la prova (velocità e duplex negoziati, MTU, contatori di errori e scarti) e campionamento dello stato del link ogni secondo per tutta la durata.");
            if (r.LinkOnly) met.Add($"Osservazione del link per {c.LinkOnlySeconds} s" + (c.Host.Length > 0 ? $" con ping continuo (2 al secondo) di {c.LargePingSize} byte con bit DF (trama piena a MTU 1500) verso {c.Host}, per perdita, latenza e jitter." : "."));
            else
            {
                met.Add($"Ping a riposo ({c.PingCount} pacchetti) verso il server di test; poi TCP con {c.Streams} flussi paralleli per {c.Seconds} s in upload (da questo host al server di test) e in download (dal server di test a questo host)" + (c.Bidir && c.UsesIperf3 ? ", poi nei due sensi contemporaneamente (full duplex)" : "") + ", con un ping ogni 250 ms per la latenza sotto carico.");
                if (c.Udp) met.Add($"UDP a velocità costante ({(c.UdpMbps > 0 ? c.UdpMbps + " Mbit/s" : "automatica, metà della velocità negoziata")}) in upload e in download per perdita di pacchetti e jitter (RFC 3550).");
                met.Add($"Valutazione: link atteso {CableEvaluator.ExpectedLinkMbps(c)} Mbit/s full duplex; throughput TCP confrontato con il massimo pratico a MTU 1500 (1448 byte utili su 1538 sul filo = 94,1%, RFC 6349), conforme dal {(c.Thr ?? CableEvaluator.Current).OneWayRef:0}% (un senso); la prova nei due sensi insieme è secondaria (soglia {(c.Thr ?? CableEvaluator.Current).BidirRef:0}% senza taratura): sotto soglia aggiunge solo una nota e non cambia l'esito; UDP conforme fino allo {SpeedMath.F((c.Thr ?? CableEvaluator.Current).UdpLossOk, "0.#")}% di perdita; nessun errore nuovo sulla scheda.");
            }
            s.Add(("3. Metodo", met));
            var res = new List<string>();
            if (l != null) res.Add($"Link negoziato a {l.SpeedText}, {l.DuplexText}, MTU {l.Mtu}.");
            foreach (var p in r.Phases.Where(p => p.Ran))
                res.Add(p.Udp ? $"{p.Title}: {SpeedMath.Both(p.Mbps)} su {F(p.TargetMbps, "0")} impostati, persi {F(p.LostPercent, "0.000")}%, jitter {F(p.JitterMs, "0.000")} ms." :
                    $"{p.Title}: {SpeedMath.Both(p.Mbps)} ({CableEvaluator.PctOf(r.ReferenceTcpMbps > 0 ? 100 * p.Mbps / r.ReferenceTcpMbps : 0, "del massimo pratico", "al massimo pratico")}).");
            if (r.IdleRepeated && r.IdlePingFirst?.Sent > 0) res.Add("Ping a riposo, primo tentativo (scartato e ripetuto: collegamento non ancora assestato): " + r.IdlePingFirst.Summary + ".");
            if (r.IdlePing?.Sent > 0) res.Add("Ping a riposo" + (r.IdleRepeated ? " (ripetuto)" : "") + ": " + r.IdlePing.Summary + ".");
            if (r.LoadPing?.Sent > 0) res.Add("Ping sotto carico: " + r.LoadPing.Summary + ".");
            if (r.LargePing?.Sent > 0) res.Add("Ping lungo: " + r.LargePing.Summary + ".");
            s.Add(("4. Risultati", res));
            var concl = new List<string> { $"Esito: {CableEvaluator.ResultTitle(r)}." };
            concl.AddRange(r.Findings.Where(f => f.Level != CableVerdict.Conforme).Select(f => f.Text));
            if (r.Verdict is CableVerdict.Conforme or CableVerdict.LinkOk) concl.Add(r.LinkOnly ? "Il collegamento ha negoziato la velocità attesa ed è rimasto stabile senza errori: verifica del collegamento senza misura del throughput." : "Il collegamento ha negoziato la velocità attesa e ha trasportato dati vicino al massimo pratico, senza errori né perdite significative.");
            s.Add(("5. Conclusioni", concl));
            var lim = new List<string> { Disclaimer, "La prova misura l'intero percorso (schede, porte, eventuali cordoni e apparati intermedi), non il solo cavo: un esito non conforme indica dove cercare, non quale componente è guasto." };
            if (c.IsDevice || c.Terminator == CableTerminator.OtherIperf3) lim.Add(CpuNote);
            if (r.LinkOnly) lim.Add("Senza server di test non si misura il throughput: un cavo può negoziare 1 Gbit/s e degradare sotto carico.");
            lim.Add("Il modulo misura fino a 1 Gbit/s: oltre 1 Gbit/s non misurato in questa versione.");
            s.Add(("6. Limiti", lim));
            return s;
        }

        // ---------------------------------------------------------------- CSV
        public static string Csv(CableTestResult r, string stamp)
        { CableTestResult.RenameTerminator(r);
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder();
            void Line(params string[] f) => sb.Append(string.Join(";", f.Select(C))).Append("\r\n");
            Line(Title(r), r.Started.ToString("dd/MM/yyyy HH:mm"));
            Line(r.LinkOnly ? LinkOnlyNote : Disclaimer);
            foreach (var (k, v) in Summary(r)) Line(k, v);
            sb.Append("\r\n"); var (cols, rows) = Measures(r); Line(cols.ToArray()); foreach (var x in rows) Line(x.Select(v => v.Replace("\n", " · ")).ToArray());
            sb.Append("\r\n"); Line("Valutazione", "Motivo"); foreach (var f in r.Findings) Line(CableEvaluator.VerdictText(f.Level), f.Text);
            sb.Append("\r\n"); Line("Fase", "Secondo", "Mbit/s", "MB/s");
            foreach (var p in r.Phases.Where(p => p.Ran)) for (int i = 0; i < p.PerSecond.Count; i++) Line(p.Title, (i + 1).ToString(CultureInfo.InvariantCulture), F(p.PerSecond[i], "0.0"), F(SpeedMath.MBps(p.PerSecond[i]), "0.0"));
            sb.Append("\r\n"); Line("Ping", "t (s)", "ms");
            foreach (var (t, ms) in r.PingTimeline) Line("ping", F(t, "0.0"), ms < 0 ? "perso" : F(ms, "0.00"));
            sb.Append("\r\n");
            if (stamp.Length > 0) Line(stamp);
            Line(Brand.ReportFooter + " · " + Brand.NameTm + " " + Brand.Version);
            return ReportBranding.ApplyText(sb.ToString());
        }

        // ---------------------------------------------------------------- HTML
        /// <summary>Pagina HTML comune ai riepiloghi (lavorazione, storico speed test): stile dei rapporti, firma e timbro.</summary>
        internal static string HtmlPage(string title, string sub, string stamp, Action<StringBuilder> body)
        {
            static string E(string s) => WebUtility.HtmlEncode(s ?? "");
            var sb = new StringBuilder("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(title)).Append("</title><style>");
            sb.Append("body{font-family:Segoe UI,Arial,sans-serif;margin:24px auto;max-width:1200px;color:#0f172a}h1{color:#6D28D9;margin:0;font-size:22px}h2{color:#6D28D9;font-size:16px;margin:22px 0 6px;border-bottom:2px solid #B0FF00}.sub{color:#475569;margin:4px 0 12px}");
            sb.Append("table{border-collapse:collapse;font-size:12.5px;width:100%}td,th{border-bottom:1px solid #e2e8f0;padding:4px 8px 4px 0;text-align:left;vertical-align:top}th{color:#6D28D9}.warn{color:#B45309;font-weight:600}.disc{color:#475569;font-size:12px}");
            sb.Append(".tot span{display:inline-block;padding:6px 12px;margin:2px;border-radius:6px;color:#fff;font-weight:600}.g{display:inline-block;width:190px;text-align:center;font-size:11px;margin:4px}.g img{width:180px}");
            sb.Append("footer{margin-top:28px;border-top:3px solid #B0FF00;padding-top:8px;color:#475569;font-size:12px}footer b{color:#6D28D9}.stamp{font-family:Consolas,monospace;color:#0f172a;border:1px dashed #6D28D9;padding:1px 6px;display:inline-block;margin-top:4px;white-space:nowrap}.nw{white-space:nowrap}</style></head><body>");
            sb.Append("<h1>").Append(E(title)).Append("</h1><div class=\"sub\">").Append(E(sub)).Append("</div>");
            body(sb);
            sb.Append("<p style=\"margin-top:26px\">Data: ").Append(E(DateTime.Now.ToString("dd/MM/yyyy"))).Append(" &nbsp; &nbsp; Il tecnico: ").Append(stamp.Length > 0 ? "<span class=\"nw\">" + E(stamp) + "</span>" : "______________________").Append("</p>");
            sb.Append("<footer>").Append(Brand.CreditHtml).Append(" · ").Append(E(Brand.NameTm)).Append(" ").Append(E(Brand.Version));
            if (stamp.Length > 0) sb.Append("<br><span class=\"stamp\">").Append(E(stamp)).Append("</span>");
            sb.Append("</footer></body></html>");
            return ReportBranding.ApplyHtml(sb.ToString());
        }
        internal static string HtmlTable(IEnumerable<string> head, IEnumerable<IEnumerable<string>> rows, Func<int, int, string>? style = null, string cls = "")
        {
            static string E(string s) => WebUtility.HtmlEncode(s ?? "");
            var sb = new StringBuilder(cls.Length > 0 ? "<table class=\"" + cls + "\"><tr>" : "<table><tr>").Append(string.Concat(head.Select(h => "<th>" + E(h) + "</th>"))).Append("</tr>");
            int ri = 0;
            foreach (var r in rows) { int ci = 0; sb.Append("<tr>"); foreach (var v in r) { var st = style?.Invoke(ri, ci) ?? ""; sb.Append(st.Length > 0 ? "<td style=\"" + st + "\">" : "<td>").Append(E(v).Replace("\n", "<br>")).Append("</td>"); ci++; } sb.Append("</tr>"); ri++; }
            return sb.Append("</table>").ToString();
        }

        public static string Html(CableTestResult r, string stamp)
        { CableTestResult.RenameTerminator(r);
            static string E(string s) => WebUtility.HtmlEncode(s ?? "");
            string Img(byte[] png, string alt) => "<img alt=\"" + E(alt) + "\" style=\"width:100%;max-width:860px;border:1px solid #e2e8f0;border-radius:6px;margin:6px 0\" src=\"data:image/png;base64," + Convert.ToBase64String(png) + "\">";
            var vc = HexColor(r.Verdict);
            var sb = new StringBuilder("<!DOCTYPE html><html lang=\"it\"><head><meta charset=\"utf-8\"><title>").Append(E(Title(r))).Append("</title><style>");
            sb.Append("body{font-family:Segoe UI,Arial,sans-serif;margin:24px auto;max-width:900px;color:#0f172a}h1{color:#6D28D9;margin:0;font-size:22px}h2{color:#6D28D9;font-size:16px;margin:22px 0 6px;border-bottom:2px solid #B0FF00}.sub{color:#475569;margin:4px 0 12px}");
            sb.Append("table{border-collapse:collapse;font-size:13px;width:100%}td,th{border-bottom:1px solid #e2e8f0;padding:4px 10px 4px 0;text-align:left;vertical-align:top}th{color:#6D28D9}td.k{color:#475569;width:32%}");
            sb.Append(".disc{color:#475569;padding:2px 0 6px;font-size:12px}.verdict{font-size:20px;font-weight:700;color:#fff;padding:10px 14px;border-radius:6px;margin:10px 0}");
            sb.Append("li{margin:3px 0;font-size:13px}p{font-size:13.5px;line-height:1.45}footer{margin-top:28px;border-top:3px solid #B0FF00;padding-top:8px;color:#475569;font-size:12px}footer b{color:#6D28D9}.stamp{font-family:Consolas,monospace;color:#0f172a;border:1px dashed #6D28D9;padding:1px 6px;display:inline-block;margin-top:4px}</style></head><body>");
            sb.Append("<h1>").Append(E(Title(r))).Append("</h1><div class=\"sub\">").Append(E(string.Join(" · ", new[] { r.Config.Label, r.Config.Location, r.Started.ToString("dd/MM/yyyy HH:mm") }.Where(x => x.Trim().Length > 0)))).Append("</div>");
            sb.Append("<div class=\"disc\">").Append(E(r.LinkOnly ? LinkOnlyNote + " " + Disclaimer : Disclaimer)).Append("</div>");
            sb.Append("<div class=\"verdict\" style=\"background:").Append(vc).Append("\">Esito: ").Append(E(CableEvaluator.ResultTitle(r))).Append("</div>");
            try { sb.Append("<p style=\"text-align:center\"><img alt=\"Tachimetro\" style=\"width:520px;max-width:100%;border-radius:8px\" src=\"data:image/png;base64,").Append(Convert.ToBase64String(ClusterGauge.Render(SpeedGauge.FromCable(r), 560, 350, 2, false, ChartExport.Light))).Append("\"></p>"); } catch { }
            sb.Append("<ul>");
            foreach (var f in r.Findings) sb.Append("<li><b style=\"color:").Append(HexColor(f.Level)).Append("\">").Append(E(f.Mark)).Append("</b> ").Append(E(f.Text)).Append("</li>");
            sb.Append("</ul><h2>Dati della prova</h2><table>");
            foreach (var (k, v) in Summary(r)) sb.Append("<tr><td class=\"k\">").Append(E(k)).Append("</td><td>").Append(E(v)).Append("</td></tr>");
            sb.Append("</table><h2>Misure</h2><table>");
            var (cols, rows) = Measures(r);
            sb.Append("<tr>").Append(string.Concat(cols.Select(x => "<th>" + E(x) + "</th>"))).Append("</tr>");
            foreach (var x in rows) sb.Append("<tr>").Append(string.Concat(x.Select(v => "<td>" + E(v).Replace("\n", "<br>") + "</td>"))).Append("</tr>");
            sb.Append("</table><h2>Grafici</h2>");
            if (!r.LinkOnly) { sb.Append(Img(CableChartsV2.Throughput(r, 860, CableChartsV2.ThroughputHeight(r, 300), ChartExport.Theme), "Throughput per secondo")); sb.Append(Img(CableChartsV2.Compare(r, 860, CableChartsV2.CompareHeight(r), ChartExport.Theme), "Confronto con il riferimento")); }
            sb.Append(Img(CableChartsV2.Latency(r, 860, CableChartsV2.LatencyHeight(r, 240), ChartExport.Theme), "Latenza e jitter"));
            if (PingSamples(r) is { Count: > 0 } psH) { sb.Append(Img(PingChart.Render(psH, 860, 260, 2, ChartExport.Light, "Ping per campione"), "Ping per campione")); sb.Append(Img(PingChart.RenderJitter(psH, 860, 260, 2, ChartExport.Light, "Jitter per campione"), "Jitter per campione")); }
            sb.Append(Img(CableChartsV2.Histogram(r, 860, CableChartsV2.HistogramHeight(r, 220), ChartExport.Theme), "Istogramma"));
            sb.Append("<h2>Relazione tecnica</h2>");
            foreach (var (h, ps) in Narrative(r)) { sb.Append("<h3 style=\"font-size:14px;margin:12px 0 4px\">").Append(E(h)).Append("</h3>"); foreach (var p in ps) sb.Append("<p>").Append(E(p)).Append("</p>"); }
            sb.Append("<p style=\"margin-top:26px\">Data: ").Append(E(r.Finished.ToString("dd/MM/yyyy"))).Append(" &nbsp; &nbsp; Il tecnico: ").Append(stamp.Length > 0 ? E(stamp) : "______________________").Append("</p>");
            sb.Append("<footer>").Append(Brand.CreditHtml).Append(" · ").Append(E(Brand.NameTm)).Append(" ").Append(E(Brand.Version));
            if (stamp.Length > 0) sb.Append("<br><span class=\"stamp\">").Append(E(stamp)).Append("</span>");
            sb.Append("</footer></body></html>");
            return ReportBranding.ApplyHtml(sb.ToString());
        }

        // ---------------------------------------------------------------- PDF
        internal static readonly Color Violet = new Color(0x6D, 0x28, 0xD9), Lime = new Color(0xB0, 0xFF, 0x00), Slate = new Color(0x47, 0x55, 0x69), LineC = new Color(0xE2, 0xE8, 0xF0);
        /// <summary>alpha13: campioni del ping per il grafico a colonne (ping a riposo, altrimenti ping lungo in «Solo link»).</summary>
        internal static List<double> PingSamples(CableTestResult r) => (r.IdlePing?.Sent > 0 ? r.IdlePing : r.LargePing?.Sent > 0 ? r.LargePing : null)?.Rtts.ToList() ?? new List<double>();
        internal static Color VerdictColor(CableVerdict v) => v switch { CableVerdict.Conforme => new Color(0x4D, 0x7C, 0x0F), CableVerdict.LinkOk => new Color(0x0F, 0x76, 0x6E), CableVerdict.DaVerificare => new Color(0xB4, 0x53, 0x09), CableVerdict.NonValida => new Color(0x64, 0x74, 0x8B), _ => new Color(0xDC, 0x26, 0x26) };
        internal static string HexColor(CableVerdict v) => v switch { CableVerdict.Conforme => "#4D7C0F", CableVerdict.LinkOk => "#0F766E", CableVerdict.DaVerificare => "#B45309", CableVerdict.NonValida => "#64748B", _ => "#DC2626" };
        internal const double PortraitWidth = 21.0 - 3.4, LandscapeWidth = 29.7 - 3.4;

        internal static Document NewDoc(string title)
        {
            EmbeddedFontResolver.Install();
            var doc = new Document(); doc.Info.Title = title; doc.Info.Author = Brand.ReportFooter; doc.Info.Keywords = Brand.Name;
            var st = doc.Styles[StyleNames.Normal]!; st.Font.Name = EmbeddedFontResolver.Sans; st.Font.Size = 9;
            return doc;
        }
        internal static Section NewSection(Document doc, bool landscape)
        {
            var sec = doc.AddSection(); var ps = sec.PageSetup; ps.PageFormat = PageFormat.A4; ps.Orientation = landscape ? Orientation.Landscape : Orientation.Portrait;
            ps.TopMargin = Unit.FromCentimeter(1.5); ps.BottomMargin = Unit.FromCentimeter(1.8); ps.LeftMargin = Unit.FromCentimeter(1.7); ps.RightMargin = Unit.FromCentimeter(1.7);
            if (doc.Sections.Count == 1) ReportBranding.AddPdfHeader(sec, landscape ? LandscapeWidth : PortraitWidth);   // alpha16.7: personalizzazione report, solo in cima alla prima pagina
            return sec;
        }
        internal static byte[] Render(Document doc) { ReportJustify.Pdf(doc); var rr = new PdfDocumentRenderer { Document = doc }; rr.RenderDocument(); using var ms = new MemoryStream(); rr.PdfDocument.Save(ms, false); return ms.ToArray(); }

        /// <summary>Intestazione comune: logo, titolo, sottotitolo, riga di dettaglio, firma del programma e timbro del tecnico.</summary>
        /// <summary>alpha16.9: il timbro del tecnico resta su una riga (spazi non separabili) finché ci sta; se è molto lungo va a capo come testo normale.</summary>
        internal static string KeepTogether(string stamp, int maxLen = 64) => stamp.Length <= maxLen ? stamp.Replace(' ', '\u00A0') : stamp;

        internal static void Header(Section sec, byte[]? logoPng, string title, string subtitle, string detail, string stamp, double width)
        {
            var head = sec.AddTable(); head.Borders.Visible = false; head.AddColumn(Unit.FromCentimeter(2.0)); head.AddColumn(Unit.FromCentimeter(width - 2.0));
            var hr = head.AddRow();
            if (logoPng != null) { var img = hr.Cells[0].AddImage("base64:" + Convert.ToBase64String(logoPng)); img.Width = Unit.FromCentimeter(1.6); img.LockAspectRatio = true; }
            var t = hr.Cells[1].AddParagraph(title); t.Format.Font.Size = 17; t.Format.Font.Bold = true; t.Format.Font.Color = Violet;
            var t2 = hr.Cells[1].AddParagraph(subtitle); t2.Format.Font.Size = 10.5; t2.Format.Font.Bold = true;
            if (detail.Length > 0) { var sub = hr.Cells[1].AddParagraph(detail); sub.Format.Font.Color = Slate; }
            var tg = hr.Cells[1].AddParagraph(); tg.Format.Font.Size = 8; tg.Format.Font.Color = Slate; tg.AddFormattedText(Brand.NameTm, TextFormat.Bold); tg.AddText(" " + Brand.Version + " · " + Brand.Credit);
            if (stamp.Length > 0) { var sp = hr.Cells[1].AddParagraph(KeepTogether(stamp)); sp.Format.Font.Name = EmbeddedFontResolver.Mono; sp.Format.Font.Size = 8.5; sp.Format.Font.Color = Violet; }
            var bar = sec.AddParagraph(); bar.Format.Borders.Bottom.Color = Lime; bar.Format.Borders.Bottom.Width = 2.5; bar.Format.SpaceAfter = 6; bar.Format.Font.Size = 2;
        }

        internal static void Footer(Section sec, string stamp, double width, string tag = "verifica prestazionale fino a 1 Gbit/s")
        {
            var f2 = sec.Footers.Primary.AddParagraph();
            f2.Format.Borders.Top.Color = Lime; f2.Format.Borders.Top.Width = 1.5; f2.Format.Font.Size = 7; f2.Format.Font.Color = Slate;
            f2.Format.TabStops.AddTabStop(Unit.FromCentimeter(width), TabAlignment.Right);
            ReportBranding.AddPdfCredit(f2, Violet, "  —  " + Brand.NameTm + " " + Brand.Version + "  —  " + tag + (stamp.Length > 0 ? "  —\u00A0" + KeepTogether(stamp) : ""));
            f2.AddTab(); f2.AddText("Pagina "); f2.AddPageField(); f2.AddText(" di "); f2.AddNumPagesField();
        }

        public static byte[] Pdf(CableTestResult r, string stamp, byte[]? logoPng)
        { CableTestResult.RenameTerminator(r);
            stamp = TechStamp.Clean(stamp, 120);
            var doc = NewDoc(Title(r)); var sec = NewSection(doc, false);
            WriteTest(sec, r, stamp, logoPng);
            Footer(sec, stamp, PortraitWidth);
            return Render(doc);
        }

        /// <summary>Rapporto completo di una prova (usato anche, cavo per cavo, nel PDF esteso della lavorazione).</summary>
        internal static void WriteTest(Section sec, CableTestResult r, string stamp, byte[]? logoPng)
        {
            var violet = Violet; var slate = Slate; var line = LineC;
            var vcol = VerdictColor(r.Verdict);
            const double width = PortraitWidth;
            Header(sec, logoPng, "Collaudo cavi/link", r.Config.IsCalibration ? "Test taratura · tetto reale della catena di misura" : r.LinkOnly ? "Verifica del collegamento senza misura del throughput" : "Rapporto di prova · verifica prestazionale fino a 1 Gbit/s",
                string.Join(" · ", new[] { r.Config.Label, r.Config.Location, r.Started.ToString("dd/MM/yyyy HH:mm") }.Where(x => x.Trim().Length > 0)), stamp, width);

            var disc = sec.AddParagraph(r.LinkOnly ? LinkOnlyNote + " " + Disclaimer : Disclaimer);
            disc.Format.Font.Size = 7.8; disc.Format.Font.Color = slate; disc.Format.SpaceAfter = 6;

            var vt = sec.AddTable(); vt.AddColumn(Unit.FromCentimeter(width)); var vr = vt.AddRow(); vr.Shading.Color = vcol; vr.TopPadding = 5; vr.BottomPadding = 5;
            var vp = vr.Cells[0].AddParagraph((r.Config.IsCalibration ? "" : "ESITO: ") + CableEvaluator.ResultTitle(r)); vp.Format.Font.Size = 14; vp.Format.Font.Bold = true; vp.Format.Font.Color = Colors.White; vp.Format.LeftIndent = Unit.FromPoint(6);
            sec.AddParagraph().Format.SpaceAfter = 2;
            {
                var gp = sec.AddParagraph(); gp.Format.Alignment = ParagraphAlignment.Center; gp.Format.SpaceAfter = 4; gp.Format.KeepTogether = true;
                var gi = gp.AddImage("base64:" + Convert.ToBase64String(ClusterGauge.Render(SpeedGauge.FromCable(r), 560, 350, 2, false, ChartExport.Light))); gi.Width = Unit.FromCentimeter(9.2); gi.LockAspectRatio = true;
            }
            foreach (var f in r.Findings)
            {
                var p = sec.AddParagraph(); p.Format.Font.Size = 8.2; p.Format.LeftIndent = Unit.FromCentimeter(0.45); p.Format.FirstLineIndent = Unit.FromCentimeter(-0.45); p.Format.SpaceAfter = 1;
                p.AddFormattedText(f.Mark + "  ", new Font { Bold = true, Color = VerdictColor(f.Level) });
                p.AddText(f.Text);
            }
            void H(string s, bool pageBreak = false) { var h = sec.AddParagraph(s); h.Format.Font.Bold = true; h.Format.Font.Size = 11; h.Format.Font.Color = violet; h.Format.SpaceBefore = 9; h.Format.SpaceAfter = 3; h.Format.KeepWithNext = true; if (pageBreak) h.Format.PageBreakBefore = true; }
            H("Dati della prova");
            var tab = sec.AddTable(); tab.Borders.Bottom.Color = line; tab.Borders.Bottom.Width = 0.5; tab.AddColumn(Unit.FromCentimeter(4.4)); tab.AddColumn(Unit.FromCentimeter(width - 4.4));
            foreach (var (k, v) in Summary(r)) { var row = tab.AddRow(); row.TopPadding = 1.5; row.BottomPadding = 1.5; row.Cells[0].AddParagraph(k).Format.Font.Color = slate; var b = row.Cells[1].AddParagraph(v); b.Format.Font.Bold = true; }
            H("Misure");
            var (cols, rows) = Measures(r);
            var mt = sec.AddTable(); mt.Borders.Bottom.Color = line; mt.Borders.Bottom.Width = 0.4; mt.Format.Font.Size = 7.8;
            mt.AddColumn(Unit.FromCentimeter(4.4)); mt.AddColumn(Unit.FromCentimeter(2.6)); mt.AddColumn(Unit.FromCentimeter(width - 7.0));
            var mh = mt.AddRow(); mh.HeadingFormat = true; mh.Format.Font.Bold = true; mh.Format.Font.Color = violet; for (int i = 0; i < 3; i++) mh.Cells[i].AddParagraph(cols[i]);
            foreach (var x in rows) { var row = mt.AddRow(); row.TopPadding = 1; row.BottomPadding = 1; for (int i = 0; i < 3; i++) row.Cells[i].AddParagraph(i < x.Count ? x[i] : ""); }
            void Chart(byte[] png, double hcm) { var p = sec.AddParagraph(); p.Format.SpaceBefore = 4; p.Format.KeepTogether = true; var im = p.AddImage("base64:" + Convert.ToBase64String(png)); im.Width = Unit.FromCentimeter(width); im.LockAspectRatio = true; }
            H("Grafici", pageBreak: true);
            if (!r.LinkOnly) { Chart(CableChartsV2.Throughput(r, 860, CableChartsV2.ThroughputHeight(r, 300), ChartExport.Theme), 6); Chart(CableChartsV2.Compare(r, 860, CableChartsV2.CompareHeight(r), ChartExport.Theme), 4); }
            Chart(CableChartsV2.Latency(r, 860, CableChartsV2.LatencyHeight(r, 240), ChartExport.Theme), 5);
            if (PingSamples(r) is { Count: > 0 } psP) { Chart(PingChart.Render(psP, 860, 260, 2, ChartExport.Light, "Ping per campione"), 5.2); Chart(PingChart.RenderJitter(psP, 860, 260, 2, ChartExport.Light, "Jitter per campione"), 5.2); }
            Chart(CableChartsV2.Histogram(r, 860, CableChartsV2.HistogramHeight(r, 220), ChartExport.Theme), 4.5);
            H("Relazione tecnica", pageBreak: true);
            foreach (var (h, paras) in Narrative(r))
            {
                var hh = sec.AddParagraph(h); hh.Format.Font.Bold = true; hh.Format.SpaceBefore = 6; hh.Format.SpaceAfter = 2; hh.Format.KeepWithNext = true;
                foreach (var p in paras) { var pp = sec.AddParagraph(p); pp.Format.SpaceAfter = 3; pp.Format.Alignment = ParagraphAlignment.Justify; }
            }
            var sign = sec.AddTable(); sign.Borders.Visible = false; sign.AddColumn(Unit.FromCentimeter(width / 2)); sign.AddColumn(Unit.FromCentimeter(width / 2));
            var srow = sign.AddRow(); srow.TopPadding = 22;
            srow.Cells[0].AddParagraph("Data: " + r.Finished.ToString("dd/MM/yyyy"));
            var sc = srow.Cells[1].AddParagraph("Il tecnico"); sc.Format.Alignment = ParagraphAlignment.Center;
            var sl = srow.Cells[1].AddParagraph(stamp.Length > 0 ? stamp : " "); sl.Format.Alignment = ParagraphAlignment.Center; sl.Format.Font.Name = EmbeddedFontResolver.Mono; sl.Format.Font.Color = violet; sl.Format.SpaceBefore = 4;
            sl.Format.Borders.Top.Color = slate; sl.Format.Borders.Top.Width = 0.5; sl.Format.SpaceBefore = 26;
            H("Registro della prova", pageBreak: false);
            foreach (var lg in r.Log.ToList()) { var p = sec.AddParagraph(lg); p.Format.Font.Name = EmbeddedFontResolver.Mono; p.Format.Font.Size = 6.8; }
        }
    }
}
