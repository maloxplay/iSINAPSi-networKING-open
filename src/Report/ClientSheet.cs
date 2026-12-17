// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;

namespace ISinapsiNetworking.Report
{
    /// <summary>
    /// alpha16.8: «Esporta scheda per il cliente»: due livelli, «In parole semplici» e «In termini tecnici», generati dai dati della lavorazione corrente.
    /// Intestazione e piè di pagina seguono le regole della personalizzazione dei report (logo/azienda del cliente se impostati; «developed by iSINAPSi» se personalizzato,
    /// altrimenti «developed by Manuele Cesarini overnext»).
    /// </summary>
    public static class ClientSheet
    {
        public const string Stem = "scheda-cliente";
        public const string Title = "Scheda per il cliente";
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        private static string F(double v, string f = "0") => v < 0 ? "—" : v.ToString(f, It);
        /// <summary>Seconda riga «118,1 MB/s» sotto i Mbit/s.</summary>
        private static string MBl(double mbps) => mbps < 0 ? "" : "\n" + (mbps / 8.0).ToString("0.0", It) + " MB/s";
        private static string E(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");

        public static readonly string[] Simple = {
            "A cosa serve questa prova: verifica prestazionale del collegamento fino a 1 Gbit/s. Misura quanta velocità di trasmissione dati il collegamento (presa, cavo e apparati ai due capi) riesce davvero a sostenere, nei due versi, e se perde dati o introduce ritardi.",
            "Come leggere le velocità: sono indicate in Mbit/s (megabit al secondo) e, a fianco, in MB/s (megabyte al secondo). " + SpeedMath.MBNote,
        };
        public static readonly (string esito, string testo)[] Meanings = {
            ("CONFORME", "Il collegamento ha dato prestazioni in linea con quanto atteso (rispetto alla taratura o alle soglie assolute)."),
            ("DA VERIFICARE", "Prestazioni un po' sotto l'atteso o qualche anomalia: conviene ricontrollare la presa, i connettori o rifare la prova."),
            ("NON CONFORME", "Prestazioni chiaramente sotto l'atteso, errori o collegamento instabile: la presa va controllata e riparata."),
            ("NON VALIDA", "La prova non è attendibile (per esempio scheda senza fili o virtuale, prova interrotta, collegamento non ancora assestato all'avvio): va ripetuta."),
        };

        /// <summary>alpha16.9: larghezze delle colonne di «Valori misurati» (frazioni della larghezza utile), scelte perché ogni intestazione stia intera sulle righe scelte (\n).</summary>
        internal static readonly double[] ColFrac = { 0.035, 0.150, 0.100, 0.090, 0.095, 0.095, 0.065, 0.065, 0.080, 0.060, 0.165 };

        /// <summary>Testo con righe scelte (\n): in PDF ogni riga è un AddLineBreak (il \n da solo non va a capo).</summary>
        private static void AddLines(Paragraph p, string s)
        {
            var parts = (s ?? "").Split('\n');
            for (int i = 0; i < parts.Length; i++) { if (i > 0) p.AddLineBreak(); p.AddText(parts[i]); }
        }

        /// <summary>HTML: larghezze di colonna fisse e a capo delle intestazioni nelle righe scelte (\n → &lt;br&gt;).</summary>
        private static string ClientTable(string html)
        {
            var cols = "<colgroup>" + string.Concat(ColFrac.Select(x => "<col style=\"width:" + (x * 100).ToString("0.###", CultureInfo.InvariantCulture) + "%\">")) + "</colgroup>";
            int a = html.IndexOf("<table>", StringComparison.Ordinal);
            if (a >= 0) html = html.Substring(0, a) + "<table class=\"vt\">" + cols + html.Substring(a + 7);
            // a capo nelle intestazioni: <th>…\n…</th>
            var sb = new StringBuilder(); int pos = 0;
            while (true)
            {
                int t0 = html.IndexOf("<th>", pos, StringComparison.Ordinal); if (t0 < 0) { sb.Append(html, pos, html.Length - pos); break; }
                int t1 = html.IndexOf("</th>", t0, StringComparison.Ordinal); if (t1 < 0) { sb.Append(html, pos, html.Length - pos); break; }
                sb.Append(html, pos, t0 - pos).Append(html.Substring(t0, t1 - t0).Replace("\n", "<br>"));
                pos = t1;
            }
            return sb.ToString();
        }

        public sealed class Model
        {
            public string Overall = "";
            public List<(string name, string esito, string azione)> Recheck = new List<(string, string, string)>();
            public List<(string k, string v)> Technical = new List<(string, string)>();
            public List<string[]> Table = new List<string[]>();
            public string[] Head = { "N.", "Cavo / presa", "Download ↓\nMbit/s\n(MB/s)", "Upload ↑\nMbit/s\n(MB/s)", "% taratura\ndownload /\nupload", "Bidir\ndownload /\nupload\n(second.)", "UDP\npersi %", "Jitter\nms", "Ping\nriposo /\ncarico ms", "Errori", "Esito" };
            public List<string> Conditions = new List<string>(), CondWarns = new List<string>();
            public string Thresholds = "";
            public string Counts = "";
        }

        private static string Action(CableSessionEntry e) => e.Verdict switch
        {
            CableVerdict.DaVerificare => "Ricontrollare connettori e presa (crimpatura, inserimento), verificare che non ci siano prolunghe o giunzioni e ripetere la prova.",
            CableVerdict.NonConforme => "Controllare e, se serve, rifare la terminazione della presa e del patch panel; verificare categoria e lunghezza del cavo; ripetere la prova.",
            CableVerdict.NonValida when CableEvaluator.IsRepeatReason(e.Verdict, e.Reason) => "Ripetere la prova a collegamento già attivo da qualche minuto: il ping iniziale non era assestato (il cavo non risulta difettoso).",
            CableVerdict.NonValida => "Ripetere la prova collegando il PC con il cavo di rete alla presa (non via Wi-Fi o schede virtuali).",
            CableVerdict.LinkKo => "Controllare il collegamento fisico: velocità negoziata o duplex non corretti, cadute del link.",
            _ => "",
        };

        public static Model Build(CableSession s)
        {
            var m = new Model();
            var (ok, w, b, inv) = s.Totals();
            int n = s.Entries.Count;
            m.Counts = $"{n} {(n == 1 ? "prova" : "prove")} · {ok} conformi · {w} da verificare · {b} non conformi" + (inv > 0 ? $" · {inv} non valide" : "");
            m.Overall = n == 0 ? "Nessuna prova nella lavorazione."
                : b > 0 ? "Ci sono collegamenti NON CONFORMI: vanno controllati prima della consegna."
                : w > 0 || inv > 0 ? "Alcuni collegamenti sono da verificare o la prova non è valida: conviene ricontrollarli."
                : "Tutti i collegamenti provati sono CONFORMI.";
            foreach (var e in s.Entries.Where(e => e.Verdict is CableVerdict.DaVerificare or CableVerdict.NonConforme or CableVerdict.NonValida or CableVerdict.LinkKo))
                m.Recheck.Add((e.Name + (e.Edited ? " (" + CableEntryEditor.Marker + ")" : ""), e.VerdictText, Action(e)));

            // tecnico
            var cal = s.Calibration;
            m.Technical.Add(("Metodo", "Client con protocollo iperf3 sul PC verso il server di test (server iperf3) all'altro capo del collegamento; MTU 1500; massimo pratico TCP 941 Mbit/s a 1 Gbit/s (RFC 6349)."));
            m.Technical.Add(("Taratura", cal == null ? "Nessuna taratura nella lavorazione: le prove sono valutate con le soglie assolute."
                : $"{s.CalibrationLabel(cal)}. La taratura (cordone corto noto buono fra PC e server di test) misura il tetto reale della catena di misura (PC, scheda, server di test): ogni cavo è giudicato in percentuale di questo tetto."));
            m.Technical.Add(("Unità: Mbit/s e MB/s", "I valori sono in Mbit/s (megabit al secondo) e, accanto, in MB/s (megabyte al secondo, decimali): " + SpeedMath.MBNote));
            m.Technical.Add(("TCP in un senso", "Velocità TCP misurata separatamente in download e in upload: è la prova principale."));
            m.Technical.Add(("TCP nei due sensi insieme (bidir)", "Prova secondaria: sotto soglia aggiunge solo una nota e non cambia l'esito (dipende anche dal carico di PC e server di test)."));
            m.Technical.Add(("UDP: perdita e jitter", "Invio a velocità costante: percentuale di pacchetti persi e variazione del ritardo (jitter)."));
            m.Technical.Add(("Ping a riposo e sotto carico", "Se il ping cresce sotto carico si tratta di code negli apparati (bufferbloat), non di un difetto del cavo."));
            m.Technical.Add(("Errori della scheda e stabilità del link", "Nuovi errori/CRC della scheda di rete durante la prova e stabilità della velocità negoziata del link."));
            var (thr, mixed, ttext) = s.ThresholdsUsed();
            m.Thresholds = ttext;
            m.Technical.Add(("Soglie usate", ttext));
            var (conds, warns) = CableSessionStore.ConditionsSummary(s);
            m.Conditions = conds; m.CondWarns = warns;

            int k = 0;
            foreach (var e in s.Entries)
            {
                k++;
                m.Table.Add(new[] { k.ToString(It), e.Name + (e.LinkMbps > 0 && e.LinkMbps != 1000 ? " (link " + e.LinkMbps + ")" : ""), F(e.TcpDown) + MBl(e.TcpDown), F(e.TcpUp) + MBl(e.TcpUp),
                    (e.PctDown >= 0 ? F(e.PctDownShown) + "%" : "—") + " / " + (e.PctUp >= 0 ? F(e.PctUpShown) + "%" : "—"),
                    (e.BidirDownMbps >= 0 || e.BidirUpMbps >= 0) ? F(e.BidirDownMbps) + " / " + F(e.BidirUpMbps) : "—",
                    F(e.UdpLossPct, "0.###"), F(e.JitterMs, "0.00"), (e.IdlePingMs >= 0 ? F(e.IdlePingMs, "0.0") : "—") + " / " + (e.LoadPingMs >= 0 ? F(e.LoadPingMs, "0.0") : "—"),
                    e.Errors >= 0 ? e.Errors.ToString(It) : "n.d.", e.VerdictText + (e.Edited ? "\n(" + CableEntryEditor.Marker + ")" : "") });
            }
            return m;
        }

        public static string Html(CableSession s, string stamp)
        { foreach (var e0 in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e0.Result);
            stamp = TechStamp.Clean(stamp, 120);
            var m = Build(s);
            return CableReport.HtmlPage(Title + " — " + s.Title, "Verifica prestazionale del collegamento fino a 1 Gbit/s", stamp, sb =>
            {
                sb.Append("<h2>1. In parole semplici</h2>");
                foreach (var p in Simple) sb.Append("<p>").Append(E(p)).Append("</p>");
                sb.Append("<h3>Cosa significano gli esiti</h3><ul>");
                foreach (var (e, t) in Meanings) sb.Append("<li><b>").Append(E(e)).Append("</b>: ").Append(E(t)).Append("</li>");
                sb.Append("</ul><h3>Esito complessivo di questa lavorazione</h3><p><b>").Append(E(m.Counts)).Append("</b><br>").Append(E(m.Overall)).Append("</p>");
                if (m.Recheck.Count > 0)
                {
                    sb.Append("<p><b>Prese da ricontrollare:</b></p><ul>");
                    foreach (var r in m.Recheck) sb.Append("<li><b>").Append(E(r.name)).Append("</b> — ").Append(E(r.esito)).Append(": ").Append(E(r.azione)).Append("</li>");
                    sb.Append("</ul>");
                }
                sb.Append("<h2>2. In termini tecnici</h2><table>");
                foreach (var (k, v) in m.Technical) sb.Append("<tr><td class=\"k\" style=\"width:28%\"><b>").Append(E(k)).Append("</b></td><td>").Append(E(v)).Append("</td></tr>");
                sb.Append("</table>");
                if (m.Conditions.Count > 0)
                {
                    sb.Append("<h3>Condizioni di misura</h3><ul>");
                    foreach (var c in m.Conditions) sb.Append("<li>").Append(E(c)).Append("</li>");
                    foreach (var c in m.CondWarns) sb.Append("<li>Avvertenza (informativa, non cambia l'esito) · ").Append(E(c)).Append("</li>");
                    sb.Append("</ul>");
                }
                if (m.Table.Count > 0) { sb.Append("<h3>Valori misurati</h3>").Append(ClientTable(CableReport.HtmlTable(m.Head, m.Table))); }
                sb.Append(CableEditsReport.SessionHtml(s, false));   // alpha17
            }).Replace("</style>", "table.vt{table-layout:fixed}table.vt th,table.vt td{overflow-wrap:normal;word-break:normal;padding-right:6px}</style>");
        }

        public static byte[] Pdf(CableSession s, string stamp, byte[]? logo)
        { foreach (var e0 in s.Entries.Concat(s.Calibrations)) CableTestResult.RenameTerminator(e0.Result);
            stamp = TechStamp.Clean(stamp, 120);
            var m = Build(s);
            var doc = CableReport.NewDoc(Title + " — " + s.Title);
            var sec = CableReport.NewSection(doc, false);
            double width = CableReport.PortraitWidth;
            CableReport.Header(sec, logo, Title + " — " + s.Title, "Verifica prestazionale del collegamento fino a 1 Gbit/s", "", stamp, width);
            void H(string t) { var p = sec.AddParagraph(t); p.Format.Font.Size = 13; p.Format.Font.Bold = true; p.Format.Font.Color = CableReport.Violet; p.Format.SpaceBefore = 8; p.Format.SpaceAfter = 3; p.Format.KeepWithNext = true; }
            void H3(string t) { var p = sec.AddParagraph(t); p.Format.Font.Size = 10.5; p.Format.Font.Bold = true; p.Format.SpaceBefore = 5; p.Format.SpaceAfter = 2; p.Format.KeepWithNext = true; }
            void P(string t) { var p = sec.AddParagraph(t); p.Format.Font.Size = 9.5; p.Format.SpaceAfter = 3; }

            H("1. In parole semplici");
            foreach (var p in Simple) P(p);
            H3("Cosa significano gli esiti");
            foreach (var (e, t) in Meanings) { var p = sec.AddParagraph(); p.Format.Font.Size = 9.5; p.Format.LeftIndent = Unit.FromCentimeter(0.4); p.AddFormattedText(e + ": ", TextFormat.Bold); p.AddText(t); }
            H3("Esito complessivo di questa lavorazione");
            var pc = sec.AddParagraph(m.Counts); pc.Format.Font.Bold = true; pc.Format.Font.Size = 10;
            P(m.Overall);
            if (m.Recheck.Count > 0)
            {
                H3("Prese da ricontrollare");
                foreach (var r in m.Recheck) { var p = sec.AddParagraph(); p.Format.Font.Size = 9.5; p.Format.LeftIndent = Unit.FromCentimeter(0.4); p.AddFormattedText("• " + r.name + " — " + r.esito + ": ", TextFormat.Bold); p.AddText(r.azione); }
            }
            H("2. In termini tecnici");
            var tb = sec.AddTable(); tb.Borders.Visible = false;
            tb.AddColumn(Unit.FromCentimeter(width * 0.28)); tb.AddColumn(Unit.FromCentimeter(width * 0.72));
            foreach (var (k, v) in m.Technical) { var r = tb.AddRow(); var a = r.Cells[0].AddParagraph(k); a.Format.Font.Bold = true; a.Format.Font.Size = 8.5; var b = r.Cells[1].AddParagraph(v); b.Format.Font.Size = 8.5; r.Borders.Bottom.Visible = true; r.Borders.Bottom.Color = Colors.LightGray; }
            if (m.Conditions.Count > 0)
            {
                H3("Condizioni di misura");
                foreach (var c in m.Conditions) P("• " + c);
                foreach (var c in m.CondWarns) P("Avvertenza (informativa, non cambia l'esito) · " + c);
            }
            if (m.Table.Count > 0)
            {
                H3("Valori misurati");
                var t = sec.AddTable(); t.Borders.Color = Colors.LightGray; t.Borders.Width = 0.25; t.LeftPadding = Unit.FromPoint(2); t.RightPadding = Unit.FromPoint(2);
                double[] fr = ColFrac;
                foreach (var f in fr) t.AddColumn(Unit.FromCentimeter(width * f));
                var hr = t.AddRow(); hr.HeadingFormat = true; hr.Format.Font.Bold = true; hr.Shading.Color = Colors.WhiteSmoke;
                for (int i = 0; i < m.Head.Length; i++) { var p = hr.Cells[i].AddParagraph(); p.Format.Font.Size = 6; AddLines(p, m.Head[i]); }
                foreach (var row in m.Table)
                {
                    var r = t.AddRow();
                    for (int i = 0; i < row.Length; i++) { var p = r.Cells[i].AddParagraph(); p.Format.Font.Size = 7; AddLines(p, row[i]); }
                }
            }
            CableEditsReport.SessionPdf(sec, s, width, false);   // alpha17: misure modificate dopo la registrazione
            CableReport.Footer(sec, stamp, width);
            return CableReport.Render(doc);
        }
    }
}
