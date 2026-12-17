// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ISinapsiNetworking.Net
{
    /// <summary>Categoria dichiarata del cavo (TIA-568 / ISO/IEC 11801). Il modulo verifica le prestazioni fino a 1 Gbit/s.</summary>
    public enum CableCategory { Cat5, Cat5e, Cat6, Cat6A, Cat7, NonIndicata }

    /// <summary>Cosa c'è all'altro capo del cavo.</summary>
    public enum CableTerminator { NetworkingPc, OpenWrt, RaspberryPi4, OtherIperf3, LinkOnly }

    public enum CableVerdict { Conforme = 0, DaVerificare = 1, NonConforme = 2, /** scheda senza fili o virtuale: il cavo non è nel percorso */ NonValida = 3,
        /** «Solo link» senza misura del throughput: collegamento a posto, NON conteggiato fra i conformi */ LinkOk = 4,
        /** «Solo link»: collegamento con difetti (velocità, duplex, cadute, errori) */ LinkKo = 5 }

    public sealed class CableTestConfig
    {
        public CableCategory Category = CableCategory.Cat6;
        /// <summary>Velocità di riferimento (fondo scala) scelta per il collegamento in Mbit/s; 0 = massimo della categoria.
        /// L'esito usa questo valore limitato a 1 Gbit/s (oltre non misurato in questa versione).</summary>
        public int ScaleMbps;
        /// <summary>Prova di taratura (cordone corto noto buono): misura il tetto reale della catena host + scheda + terminatore.</summary>
        public bool IsCalibration;
        /// <summary>Taratura usata come base (Mbit/s TCP per direzione; 0 = nessuna taratura: soglie assolute).</summary>
        public double BaselineUp, BaselineDown, BaselineBidirUp, BaselineBidirDown;
        public string BaselineId = "", BaselineText = "";
        /// <summary>alpha16.7: soglie con cui la prova è stata giudicata. null = non ancora fissate (le fissa Evaluate dalle impostazioni): così ogni rapporto riporta le soglie realmente usate.</summary>
        public CableThresholds? Thr;
        public double? LengthM;
        public string Label = "", Location = "", Notes = "", Customer = "";
        /// <summary>alpha16.7: stato del Wi-Fi durante la prova («sospeso: …», «non sospeso» o «attivo durante la prova: …»); informativo, mai nell'esito.</summary>
        public string WifiState = "";
        /// <summary>alpha16.7: condizioni di alimentazione della misura («ac»/«battery»), carica %, profilo energetico; alimentazione della taratura usata come base.</summary>
        public string PowerSource = "", PowerPlan = "", BaselinePower = "";
        public int BatteryPct = -1;
        /// <summary>alpha16.8: modalità energetica usata durante la misura (es. «Prestazioni migliori») e risparmio batteria attivo (informativo).</summary>
        public string PerfMode = "";
        /// <summary>alpha16.9: modalità cambiata dal programma per le massime prestazioni («» = non cambiata, era già al massimo o l'opzione è spenta).</summary>
        public string PerfFrom = "";
        public bool BatterySaver;
        /// <summary>alpha16.3: presa / punto rete (facoltativo), distinto dal nome del cavo.</summary>
        public string Outlet = "";
        public CableTerminator Terminator = CableTerminator.OpenWrt;
        public string Host = "", Token = "", TerminatorModel = "", NicName = "";
        /// <summary>alpha16.3: profilo del server di test scelto nella scheda «server di test» (A = Raspberry Pi, B/C/D…); vuoto = non indicato.</summary>
        public string TermProfile = "";
        /// <summary>alpha16.5: identità del server di test (seriale / chiave host SSH), se nota: serve a riusare la taratura solo con lo stesso server di test.</summary>
        public string TermId = "", TermHostKey = "";
        public int Port = Iperf3Client.DefaultPort;
        /// <summary>Durata di ogni fase TCP (s).</summary>
        public int Seconds = 10;
        public int Streams = 4;
        public bool Bidir = true, Udp = true;
        /// <summary>Velocità della prova UDP in Mbit/s; 0 = automatica (metà della velocità negoziata).</summary>
        public int UdpMbps;
        public int PingCount = 20;
        /// <summary>Solo link: durata dell'osservazione (s) e dimensione del ping lungo (1472 byte = MTU 1500 con DF).</summary>
        public int LinkOnlySeconds = 60;
        public int LargePingSize = 1472;

        public bool UsesIperf3 => Terminator is CableTerminator.OpenWrt or CableTerminator.RaspberryPi4 or CableTerminator.OtherIperf3;
        public bool IsDevice => Terminator is CableTerminator.OpenWrt or CableTerminator.RaspberryPi4;

        public List<string> Validate()
        {
            var e = new List<string>();
            if (Terminator != CableTerminator.LinkOnly && Host.Trim().Length == 0) e.Add("Indicare l'IP del server di test all'altro capo.");
            if (Terminator == CableTerminator.NetworkingPc && LanProto.NormalizeToken(Token).Length != 8) e.Add("Indicare il token di 8 caratteri mostrato dal server networKING sull'altro host.");
            if (Port < 1 || Port > 65535) e.Add("Porta fra 1 e 65535.");
            if (Seconds < 3 || Seconds > 60) e.Add("Durata di ogni fase fra 3 e 60 secondi.");
            if (Streams < 1 || Streams > 8) e.Add("Flussi TCP fra 1 e 8.");
            if (UdpMbps < 0 || UdpMbps > 1000) e.Add("Velocità UDP fra 1 e 1000 Mbit/s (0 = automatica).");
            if (PingCount < 5 || PingCount > 200) e.Add("Ping fra 5 e 200.");
            if (LinkOnlySeconds < 10 || LinkOnlySeconds > 900) e.Add("Durata della verifica del link fra 10 e 900 secondi.");
            if (LengthM is < 0 or > 1000) e.Add("Lunghezza (m) non valida.");
            if (Terminator == CableTerminator.LinkOnly && Host.Trim().Length == 0 && NicName.Trim().Length == 0) e.Add("In «Solo link» scegliere la scheda di rete oppure indicare un IP raggiungibile (switch gestito o gateway).");
            return e;
        }
    }

    /// <summary>Fotografia della scheda locale: velocità e duplex negoziati, MTU, contatori di errore.</summary>
    public sealed class LinkSnapshot
    {
        public DateTime At = DateTime.Now;
        public string Name = "", Description = "", Kind = "", Mac = "", Source = "";
        public bool Up, Wireless;
        /// <summary>Scheda virtuale, VPN o tunnel (Hyper-V, VMware, VirtualBox, TAP, WireGuard, Tailscale, Bluetooth…).</summary>
        public bool Virtual;
        /// <summary>Driver della scheda (Windows: descrizione, produttore, versione, data), se leggibile.</summary>
        public string Driver = "";
        /// <summary>Mbit/s negoziati (0 = non noto).</summary>
        public long SpeedMbps;
        /// <summary>"full", "half" o "" se non leggibile.</summary>
        public string Duplex = "";
        public int Mtu;
        public long InPackets = -1, OutPackets = -1, InErrors = -1, OutErrors = -1, InDiscards = -1, OutDiscards = -1, CrcErrors = -1;

        public static long Delta(long before, long after) => before < 0 || after < 0 ? -1 : Math.Max(0, after - before);
        public string SpeedText => SpeedMbps <= 0 ? "non nota" : CableEvaluator.PlausibleSpeed(SpeedMbps) <= 0 ? $"non leggibile (il sistema riporta {SpeedMbps} Mbit/s)" : SpeedMbps >= 1000 ? (SpeedMbps / 1000.0).ToString("0.#", CultureInfo.GetCultureInfo("it-IT")) + " Gbit/s" : SpeedMbps + " Mbit/s";
        public string DuplexText => Duplex == "full" ? "full duplex" : Duplex == "half" ? "HALF duplex" : "non leggibile";
    }

    public sealed class LinkSample { public double T; public bool Up; public long SpeedMbps; }

    public sealed class PingStats
    {
        public string Label = ""; public int Size = 32; public bool DontFragment;
        /// <summary>RTT in ms; -1 = nessuna risposta.</summary>
        public List<double> Rtts = new List<double>();
        public int Sent => Rtts.Count;
        public int Received => Rtts.Count(x => x >= 0);
        public double LossPercent => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;
        private IEnumerable<double> Ok => Rtts.Where(x => x >= 0);
        public double Min => Received == 0 ? 0 : Ok.Min();
        public double Max => Received == 0 ? 0 : Ok.Max();
        public double Avg => Received == 0 ? 0 : Ok.Average();
        public double Median { get { var o = Ok.OrderBy(x => x).ToList(); return o.Count == 0 ? 0 : o.Count % 2 == 1 ? o[o.Count / 2] : (o[o.Count / 2 - 1] + o[o.Count / 2]) / 2; } }
        /// <summary>Jitter = media delle differenze assolute fra risposte consecutive (come gli speed test).</summary>
        public double Jitter { get { var o = Ok.ToList(); return o.Count < 2 ? 0 : o.Zip(o.Skip(1), (a, b) => Math.Abs(b - a)).Average(); } }
        public string Summary => Sent == 0 ? "non eseguito" : $"{Received}/{Sent} risposte ({SpeedMath.F(LossPercent, "0.#")}% perse) · min {SpeedMath.F(Min, "0.00")} · mediana {SpeedMath.F(Median, "0.00")} · max {SpeedMath.F(Max, "0.00")} ms · jitter {SpeedMath.F(Jitter, "0.00")} ms";
    }

    /// <summary>alpha16.10: nei risultati salvati prima della 16.10 i titoli delle fasi e le note dicono «terminatore»: mostrati come «server di test». Solo testo visualizzato.</summary>
    public static class TerminatorNames
    {
        public static string Fix(string? t) => string.IsNullOrEmpty(t) ? t ?? "" : System.Text.RegularExpressions.Regex.Replace(t, @"(?<![\w./-])(Pi 4 )?[Tt]erminator[ei]?(?!\.local)\b", "server di test");
    }

    public sealed class PhaseResult
    {
        public string Key = "", Title = ""; public bool Udp, Up, Ran; public string Error = "";
        public double Mbps, Seconds, TargetMbps; public long Bytes;
        public List<double> PerSecond = new List<double>();
        public long Retransmits = -1, Packets, Lost; public double LostPercent, JitterMs; public double ServerCpu = -1;
        public bool ReceiverSide, Bidir;
    }

    public sealed class CableFinding
    {
        public CableVerdict Level; public string Text = "";
        /// <summary>alpha16.7: nota informativa (prova secondaria sotto soglia): visibile nel registro e nei rapporti, non cambia l'esito.</summary>
        public bool Note;
        public CableFinding() { }   // per la lettura del file di sessione
        public CableFinding(CableVerdict l, string t) { Level = l; Text = t; }
        public string Mark => Note ? "i" : Level == CableVerdict.Conforme ? "✓" : Level == CableVerdict.DaVerificare ? "!" : Level == CableVerdict.NonValida ? "⊘" : "✗";
    }

    public sealed class CableTestResult
    {
        /// <summary>alpha16.10: titoli delle fasi e note salvati con «terminatore» mostrati come «server di test».</summary>
        public static void RenameTerminator(CableTestResult? r)
        {
            if (r == null) return;
            foreach (var p in r.Phases) p.Title = TerminatorNames.Fix(p.Title);
            foreach (var f in r.Findings) if (f != null) f.Text = TerminatorNames.Fix(f.Text);
            RenameLength(r);
        }
        /// <summary>alpha17: testi salvati con «Lunghezza dichiarata» mostrati come «Lunghezza» (etichetta «Lunghezza (m)» dell'interfaccia); solo in memoria.</summary>
        public static void RenameLength(CableTestResult? r)
        {
            if (r == null) return;
            foreach (var f in r.Findings) if (f != null && f.Text != null) f.Text = FixLengthText(f.Text);
            for (int i = 0; i < r.Log.Count; i++) if (r.Log[i] != null) r.Log[i] = FixLengthText(r.Log[i]);
        }
        public static string FixLengthText(string t) => t.Replace("Lunghezza dichiarata", "Lunghezza").Replace("lunghezza dichiarata", "lunghezza");
        public CableTestConfig Config = new CableTestConfig();
        public DateTime Started = DateTime.Now, Finished = DateTime.Now;
        public string LocalIp = "", Engine = "";
        public LinkSnapshot? Before, After;
        public List<LinkSample> LinkSamples = new List<LinkSample>();
        public List<PhaseResult> Phases = new List<PhaseResult>();
        public PingStats? IdlePing, LoadPing, LargePing;
        /// <summary>alpha16.9: primo ping a riposo con perdite, ripetuto una volta (<see cref="IdlePing"/> è il ripetuto).</summary>
        public PingStats? IdlePingFirst;
        public bool IdleRepeated;
        /// <summary>Latenza nel tempo durante tutta la prova (s dall'inizio, ms; -1 = persa).</summary>
        public List<(double t, double ms)> PingTimeline = new List<(double, double)>();
        public bool Interrupted;
        public List<string> Log = new List<string>();
        public CableVerdict Verdict;
        public List<CableFinding> Findings = new List<CableFinding>();
        public double ExpectedMbps, ReferenceTcpMbps;
        public PhaseResult? Phase(string key) => Phases.FirstOrDefault(p => p.Key == key && p.Ran);
        public bool LinkOnly => Config.Terminator == CableTerminator.LinkOnly;
    }

    /// <summary>
    /// Valori attesi e valutazione della verifica prestazionale del collegamento fino a 1 Gbit/s.
    /// Riferimenti: 100BASE-TX (IEEE 802.3 cl. 25) usa 2 coppie (1-2, 3-6) su Cat.5; 1000BASE-T (IEEE 802.3ab, cl. 40) usa tutte e
    /// 4 le coppie, previsto su Cat.5 e consigliato su Cat.5e o superiore (TIA-568-A-5); canale massimo 100 m (90 m di link permanente
    /// + 10 m di cordoni). Massimo pratico TCP con MTU 1500 (RFC 6349 §4.1.1): 1538 byte sul filo per trama, 1448 byte utili con i
    /// timestamp TCP (Linux) = 94,1% → ~941 Mbit/s a 1 Gbit/s; 1460 byte senza timestamp (predefinito di Windows) = 94,9% → ~949.
    /// </summary>
    public static class CableEvaluator
    {
        public const double TcpEfficiency = 1448.0 / 1538.0;
        public const double OkRatio = 0.90, WarnRatio = 0.70;
        /// <summary>Nei due sensi insieme gli ACK di ciascun verso viaggiano sul filo dell'altro (~3%): soglia un po' più bassa.</summary>
        public const double BidirOkRatio = 0.80;
        /// <summary>Ritrasmissioni TCP oltre questa % dei segmenti: da verificare (sotto sono normali con più flussi che saturano il link).</summary>
        public const double RetransWarnPct = 3;
        public const int MaxSpeedMbps = 1000;
        /// <summary>Con taratura: conforme se il throughput resta almeno al 90% della taratura.</summary>
        public const double BaselineOkRatio = 0.90;
        /// <summary>alpha16.7: con taratura, una fase nei due sensi insieme è conforme da questa quota in su della taratura (il download di Pi 4 + host oscilla da ~717 a ~833 Mbit/s a parità di cavo); sotto è solo DA VERIFICARE, mai NON CONFORME da sola.</summary>
        public const double BaselineBidirOkRatio = 0.70;
        public const int ThresholdStepPct = 10;
        /// <summary>alpha16.7: soglie in vigore, impostate dalle impostazioni dell'app («Avanzate › Taratura › Soglie di conformità»). Predefinite = valori della versione precedente (due sensi senza taratura 80%).</summary>
        public static CableThresholds Current { get; private set; } = new CableThresholds();
        public static void SetThresholds(CableThresholds? t) { Current = (t ?? new CableThresholds()).Clone().Normalize(); }
        /// <summary>Scorciatoie per le soglie con taratura (% della taratura).</summary>
        public static double OneWayPct => Current.OneWayCal;
        public static double BidirPct => Current.BidirCal;
        /// <summary>Testo per rapporti ed export: tutte le soglie usate; quelle diverse dal predefinito sono marcate «soglia personalizzata».</summary>
        public static string ThresholdsText(CableThresholds? t) => (t ?? Current).Text();

        public static string CategoryName(CableCategory c) => c switch { CableCategory.Cat5 => "Cat. 5", CableCategory.Cat5e => "Cat. 5e", CableCategory.Cat6 => "Cat. 6", CableCategory.Cat6A => "Cat. 6A", CableCategory.Cat7 => "Cat. 7", _ => "categoria non indicata" };
        public static string TerminatorName(CableTerminator t) => t switch
        {
            CableTerminator.NetworkingPc => "Host con iSINAPSi | networKING (server test)",
            CableTerminator.OpenWrt => "Router OpenWrt (iperf3 -s)",
            CableTerminator.RaspberryPi4 => "Raspberry Pi",
            CableTerminator.OtherIperf3 => "Altro server iperf3",
            _ => "Solo link (switch, nessun server di test)"
        };
        /// <summary>alpha16.3: nome del terminatore per registri e rapporti: il profilo scelto nella scheda «server di test» (es. A · Raspberry Pi) se indicato.</summary>
        public static string TerminatorDisplay(CableTestConfig c) => c.TermProfile.Length > 0 && c.Terminator != CableTerminator.LinkOnly
            ? c.TermProfile : TerminatorName(c.Terminator);
        /// <summary>Velocità attesa del link: Cat.5 100 Mbit/s, Cat.5e/6/6A/7 1 Gbit/s (il modulo si ferma a 1 Gbit/s).</summary>
        /// <summary>Velocità Ethernet standard (10/100/1000… Mbit/s); un valore diverso (es. 1 Mbit/s riportato da driver virtuali o
        /// emulatori) è trattato come non leggibile invece che come guasto.</summary>
        public static long PlausibleSpeed(long mbps) => mbps is 10 or 100 or 1000 or 2500 or 5000 or 10000 or 25000 or 40000 or 50000 or 100000 ? mbps : 0;
        public static int ExpectedLinkMbps(CableCategory c) => (int)Math.Min(DefaultScale(c), MaxSpeedMbps);
        /// <summary>Velocità attesa per la prova: scala scelta (o massimo della categoria) limitata a 1 Gbit/s misurabile.</summary>
        public static int ExpectedLinkMbps(CableTestConfig c) => (int)Math.Min(Scale(c), MaxSpeedMbps);

        /// <summary>Fondo scala predefinito = massimo della categoria (Cat. 6: 1 Gbit/s; il 10G vale solo fino a ~55 m).</summary>
        public static int DefaultScale(CableCategory c) => c switch { CableCategory.Cat5 => 100, CableCategory.Cat6A or CableCategory.Cat7 => 10000, _ => 1000 };
        /// <summary>Valori selezionabili per categoria (oltre al valore manuale libero).</summary>
        public static int[] ScaleOptions(CableCategory c) => c switch
        {
            CableCategory.Cat5 => new[] { 10, 100 },
            CableCategory.Cat5e => new[] { 100, 1000, 2500, 5000 },
            CableCategory.Cat6 or CableCategory.Cat6A or CableCategory.Cat7 => new[] { 1000, 2500, 5000, 10000 },
            _ => new[] { 100, 1000, 2500, 5000, 10000 },
        };
        public static int Scale(CableTestConfig c) => c.ScaleMbps > 0 ? c.ScaleMbps : DefaultScale(c.Category);
        public static string SpeedName(double mbps) => mbps >= 1000 ? (mbps / 1000).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("it-IT")) + " Gbit/s" : mbps.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " Mbit/s";
        /// <summary>Nome della scala con le note di categoria (Cat. 6 a 10G solo fino a ~55 m, Cat. 5e a 5G su tratte corte).</summary>
        public static string ScaleName(int mbps, CableCategory c)
        {
            var n = SpeedName(mbps);
            if (c == CableCategory.Cat6 && mbps >= 10000) n += " (≤55 m)";
            else if (c == CableCategory.Cat5e && mbps >= 5000) n += " (tratte corte)";
            return n;
        }
        /// <summary>Etichetta del quadrante, es. «Cat. 6 · 1G, 10G ≤55 m».</summary>
        public static string ScaleCaption(CableTestConfig c)
        {
            var cat = c.Category == CableCategory.NonIndicata ? "categoria non indicata" : CategoryName(c.Category);
            if (c.ScaleMbps > 0 && c.ScaleMbps != DefaultScale(c.Category)) return cat + " · scala " + ScaleName(c.ScaleMbps, c.Category);
            return cat + " · " + (c.Category switch { CableCategory.Cat5 => "100 Mbit/s", CableCategory.Cat5e => "1 Gbit/s", CableCategory.Cat6 => "1G, 10G ≤55 m", CableCategory.Cat6A or CableCategory.Cat7 => "10 Gbit/s", _ => "1 Gbit/s" });
        }
        public static double TcpReference(long linkMbps) => Math.Min(linkMbps, MaxSpeedMbps) * TcpEfficiency;
        /// <summary>UDP automatico: metà della velocità negoziata (500 Mbit/s a 1 Gbit/s), sotto i limiti di CPU di molti router.</summary>
        public static int AutoUdpMbps(long linkMbps) => (int)Math.Max(5, Math.Min(linkMbps > 0 ? linkMbps : 100, MaxSpeedMbps) / 2);
        /// <summary>UDP automatico con taratura: metà del link ma non oltre metà del tetto reale della catena (sotto il tetto la perdita dipende dal cavo).</summary>
        public static int AutoUdpMbps(long linkMbps, CableTestConfig c)
        {
            var a = AutoUdpMbps(linkMbps);
            var b = new[] { c.BaselineUp, c.BaselineDown }.Where(x => x > 0).DefaultIfEmpty(0).Min();
            return b > 0 ? (int)Math.Max(5, Math.Min(a, Math.Floor(b * 0.5))) : a;
        }

        public static void Evaluate(CableTestResult r)
        {
            var f = new List<CableFinding>();
            void Add(CableVerdict l, string t) => f.Add(new CableFinding(l, t));
            var c = r.Config; var cat = CategoryName(c.Category);
            c.Thr ??= Current.Clone();     // alpha16.7: soglie realmente usate, fissate nella prova (e poi riportate in ogni rapporto)
            var th = c.Thr.Normalize();
            double okOne = th.OneWayCal / 100.0, okBidir = th.BidirCal / 100.0, refOne = th.OneWayRef / 100.0, refBidir = th.BidirRef / 100.0, warnR = th.Warn / 100.0;
            int expected = ExpectedLinkMbps(c);
            var link = LinkFor(r);
            long neg = PlausibleSpeed(link?.SpeedMbps ?? 0);
            long eff = neg > 0 ? Math.Min(neg, MaxSpeedMbps) : expected;
            r.ExpectedMbps = expected; r.ReferenceTcpMbps = TcpReference(eff);
            bool device = c.IsDevice || c.Terminator == CableTerminator.OtherIperf3;
            var tcpPhases = r.Phases.Where(p => p.Ran && !p.Udp).ToList();

            if (r.LinkOnly) Add(CableVerdict.Conforme, "Modalità «Solo link»: esito LINK OK / LINK KO, non conteggiato fra conformi e non conformi (CONFORME/NON CONFORME solo con misura del throughput TCP). Verifica del collegamento senza misura del throughput (velocità e duplex negoziati, stabilità, contatori di errore" + (r.LargePing != null ? ", ping lungo con pacchetti grandi" : "") + ").");
            if (r.Interrupted) Add(CableVerdict.DaVerificare, "Prova interrotta prima della fine: i risultati sono parziali.");
            foreach (var p in r.Phases.Where(p => !p.Ran && p.Error.Length > 0)) Add(CableVerdict.DaVerificare, $"Fase «{p.Title}» non riuscita: {p.Error}");

            // --- scheda e link negoziato
            if (link == null) Add(CableVerdict.DaVerificare, "Scheda di rete locale non individuata: velocità, duplex e contatori non letti.");
            else
            {
                if (link.Wireless) Add(CableVerdict.NonValida, $"La prova passa dalla scheda senza fili «{link.Name}»: il cavo non è nel percorso misurato e il risultato non dice nulla sul cavo. Ripetere con la scheda Ethernet collegata al cavo.");
                else if (link.Virtual) Add(CableVerdict.NonValida, $"La prova passa dalla scheda virtuale o VPN «{link.Name}»: il cavo non è nel percorso misurato. Ripetere con la scheda Ethernet collegata al cavo.");
                if (neg <= 0) Add(CableVerdict.DaVerificare, "Velocità negoziata non leggibile su questo sistema: verificarla sullo switch o nelle impostazioni della scheda.");
                else if (neg < expected)
                {
                    if (expected == 1000 && neg == 100)
                        Add(CableVerdict.NonConforme, $"Link negoziato a 100 Mbit/s su cavo {cat} (atteso 1 Gbit/s). 1000BASE-T usa tutte e 4 le coppie, 100BASE-TX solo 1-2 e 3-6: sospetta coppia 4-5 o 7-8 interrotta o non terminata, connettore difettoso, oppure una porta/scheda limitata a 100 Mbit/s (verificare entrambi i capi).");
                    else if (neg <= 10)
                        Add(CableVerdict.NonConforme, $"Link negoziato a {neg} Mbit/s (atteso {expected} Mbit/s): cavo o connettori gravemente difettosi, coppie scambiate, o porta forzata a 10 Mbit/s.");
                    else Add(CableVerdict.NonConforme, $"Link negoziato a {neg} Mbit/s, sotto l'atteso di {expected} Mbit/s per {cat}.");
                }
                else if (neg > MaxSpeedMbps) Add(CableVerdict.Conforme, $"Link negoziato a {link.SpeedText}: il modulo verifica le prestazioni fino a 1 Gbit/s, i valori di riferimento usati sono quelli a 1 Gbit/s.");
                else if (c.Category == CableCategory.Cat5 && neg >= 1000) Add(CableVerdict.Conforme, "Link negoziato a 1 Gbit/s su cavo Cat. 5 (atteso 100 Mbit/s): 1000BASE-T è previsto anche su Cat. 5 con tutte e 4 le coppie; riferimenti calcolati a 1 Gbit/s.");
                else Add(CableVerdict.Conforme, $"Link negoziato a {link.SpeedText} come atteso per {cat}.");

                if (link.Duplex == "half" && (link.Wireless || link.Virtual)) Add(CableVerdict.Conforme, $"Duplex «half» riportato dalla scheda «{link.Name}»: non valutato, il duplex si giudica solo su Ethernet cablata.");
                else if (link.Duplex == "half") Add(CableVerdict.NonConforme, "Link in HALF duplex: autonegoziazione non riuscita o porta forzata da un lato (duplex mismatch). Atteso full duplex.");
                else if (link.Duplex == "full") Add(CableVerdict.Conforme, "Full duplex.");
                else Add(CableVerdict.Conforme, "Duplex non leggibile su questo sistema (con 1000BASE-T è sempre full duplex).");
                if (link.Mtu > 0 && link.Mtu != 1500) Add(CableVerdict.Conforme, $"MTU della scheda {link.Mtu} (riferimenti calcolati con MTU 1500).");
            }

            // --- stabilità del link
            var downs = r.LinkSamples.Count(s => !s.Up);
            var speeds = r.LinkSamples.Where(s => s.Up && s.SpeedMbps > 0).Select(s => s.SpeedMbps).Distinct().ToList();
            if (r.Before != null && r.After != null && r.Before.SpeedMbps > 0 && r.After.SpeedMbps > 0 && r.Before.SpeedMbps != r.After.SpeedMbps && !speeds.Contains(r.After.SpeedMbps)) speeds.Add(r.After.SpeedMbps);
            if (downs > 0) Add(CableVerdict.NonConforme, $"Il link è caduto durante la prova ({downs} letture su {r.LinkSamples.Count} senza collegamento): contatto intermittente, connettore o cavo danneggiato.");
            else if (speeds.Count > 1) Add(CableVerdict.NonConforme, "La velocità negoziata è cambiata durante la prova (" + string.Join(" → ", speeds.Select(s => s + " Mbit/s")) + "): rinegoziazione, tipica di coppie al limite.");
            else if (r.LinkSamples.Count > 1) Add(CableVerdict.Conforme, $"Link stabile per tutta la prova ({r.LinkSamples.Count} letture, nessuna caduta né cambio di velocità).");

            // --- contatori di errore
            if (r.Before != null && r.After != null)
            {
                long inE = LinkSnapshot.Delta(r.Before.InErrors, r.After.InErrors), outE = LinkSnapshot.Delta(r.Before.OutErrors, r.After.OutErrors);
                long crc = LinkSnapshot.Delta(r.Before.CrcErrors, r.After.CrcErrors), disc = LinkSnapshot.Delta(r.Before.InDiscards, r.After.InDiscards);
                long pk = LinkSnapshot.Delta(r.Before.InPackets, r.After.InPackets);
                long errs = Math.Max(0, inE) + Math.Max(0, outE) + Math.Max(0, crc > inE ? crc - Math.Max(0, inE) : 0);
                if (inE < 0 && outE < 0 && crc < 0) Add(CableVerdict.DaVerificare, "Contatori di errore della scheda non disponibili su questo sistema.");
                else if (errs == 0) Add(CableVerdict.Conforme, "Nessun nuovo errore sulla scheda durante la prova (ricezione" + (crc >= 0 ? ", CRC" : "") + ", trasmissione).");
                else
                {
                    var txt = $"Errori della scheda aumentati durante la prova: ricezione +{Math.Max(0, inE)}" + (crc >= 0 ? $", CRC/FCS +{crc}" : "") + $", trasmissione +{Math.Max(0, outE)}";
                    if (pk > 0) txt += $" su {pk:N0} pacchetti ricevuti".Replace(",", ".");
                    bool bad = errs >= 50 || (pk > 0 && errs > pk * 1e-6 && errs >= 10);
                    Add(bad ? CableVerdict.NonConforme : CableVerdict.DaVerificare, txt + (bad ? ": errori di trama in crescita indicano disturbi, coppie danneggiate o connettori (o porta/scheda) difettosi." : ": pochi errori, ripetere la prova e controllare connettori e percorso del cavo."));
                }
                if (disc > 0) Add(CableVerdict.Conforme, $"Scarti in ricezione +{disc}: pacchetti scartati per buffer pieni o protocolli non gestiti, di norma non dipendono dal cavo.");
            }

            // --- throughput TCP (con taratura: confronto con il tetto reale della catena misurato sul cordone noto buono)
            bool lowThroughput = false; CableFinding? idleInvalid = null;
            bool hasBase = !c.IsCalibration && (c.BaselineUp > 0 || c.BaselineDown > 0);
            if (!c.IsCalibration && !r.LinkOnly && tcpPhases.Count > 0)
                Add(CableVerdict.Conforme, hasBase ? $"Esito del throughput rispetto alla taratura{(c.BaselineText.Length > 0 ? " (" + c.BaselineText + ")" : "")}: conforme se almeno il {SpeedMath.F(th.OneWayCal, "0")}% della taratura in un senso{(th.IsDefault ? "" : " (soglie personalizzate: elenco completo nei dati della prova)")}; la fase nei due sensi insieme è secondaria: sotto soglia aggiunge solo una nota e non cambia l'esito; il valore assoluto resta il dato reale misurato."
                    : "Nessuna taratura nella lavorazione: throughput valutato con le soglie assolute (massimo pratico TCP). Per escludere i limiti di host, scheda e server di test eseguire prima la taratura con un cordone corto noto buono.");
            // alpha16.7: la prova nei due sensi insieme è SECONDARIA: le sue righe vengono dopo quelle delle prove primarie e, sotto soglia, aggiungono solo una nota che non cambia l'esito
            var secondary = new List<CableFinding>();
            void Sec(CableVerdict l, string t) => secondary.Add(new CableFinding(l, t));
            void SecNote(string t) => secondary.Add(new CableFinding(CableVerdict.Conforme, t) { Note = true });
            const string SecWhy = " Questa fase dipende anche dal carico dell'host e del server di test e non modifica l'esito.";
            foreach (var p in tcpPhases)
            {
                double refM = r.ReferenceTcpMbps; var ratio = refM > 0 ? p.Mbps / refM : 0;
                var t = $"{p.Title}: {SpeedMath.Both(p.Mbps)} = {PctOf(ratio * 100, "del massimo pratico TCP", "al massimo pratico TCP")} ({SpeedMath.F(refM, "0")} Mbit/s a {eff} Mbit/s con MTU 1500)";
                double ok = p.Bidir ? refBidir : refOne;
                double bl = !hasBase ? 0 : p.Bidir ? (p.Up ? c.BaselineBidirUp : c.BaselineBidirDown) : (p.Up ? c.BaselineUp : c.BaselineDown);
                bool secPhase = p.Bidir;
                void Put(CableVerdict l, string txt) { if (secPhase) Sec(CableVerdict.Conforme, "Prova secondaria · " + txt); else Add(l, txt); }
                if (ratio > 1.03 && neg > 0 && neg <= MaxSpeedMbps) { if (secPhase) SecNote(t + ": oltre il massimo fisico del link negoziato (prova secondaria)." + SecWhy); else Add(CableVerdict.DaVerificare, t + ": oltre il massimo fisico del link negoziato, il traffico potrebbe non passare dal cavo in prova (altra scheda o percorso)."); }
                else if (bl > 0)
                {
                    var br = p.Mbps / bl;
                    var tb = $"{p.Title}: {SpeedMath.Both(p.Mbps)}, valore reale = {PctOf(br * 100, "della taratura", "alla taratura")} ({SpeedMath.F(bl, "0")} Mbit/s) · {PctOf(ratio * 100, "del massimo pratico", "al massimo pratico")}";
                    if (p.Bidir)
                    {
                        if (br >= okBidir) Put(CableVerdict.Conforme, tb + ".");
                        else SecNote($"Nota (prova secondaria): {tb}: sotto la soglia del {SpeedMath.F(th.BidirCal, "0")}% della taratura{(Math.Abs(th.BidirCal - CableThresholds.Defaults.BidirCal) > 1e-9 ? " (soglia personalizzata)" : "")}." + SecWhy);
                    }
                    else if (br >= okOne) Add(CableVerdict.Conforme, tb + ".");
                    else { lowThroughput = true; Add(CableVerdict.NonConforme, tb + $": sotto il {SpeedMath.F(th.OneWayCal, "0")}% della taratura{(Math.Abs(th.OneWayCal - CableThresholds.Defaults.OneWayCal) > 1e-9 ? " (soglia personalizzata)" : "")} con la stessa catena host + scheda + server di test, la differenza dipende dal collegamento in prova."); }
                }
                else if (ratio >= ok) Put(CableVerdict.Conforme, t + ".");
                else if (c.IsCalibration) Put(CableVerdict.Conforme, t + ": tetto reale della catena di misura.");
                else if (p.Bidir)
                    SecNote($"Nota (prova secondaria): {t}: sotto la soglia del {SpeedMath.F(th.BidirRef, "0")}% del massimo pratico{(Math.Abs(th.BidirRef - CableThresholds.Defaults.BidirRef) > 1e-9 ? " (soglia personalizzata)" : "")}." + SecWhy);
                else
                {
                    lowThroughput = true;
                    bool hardFault = !device && !c.IsCalibration && ratio < warnR;
                    if (c.Category == CableCategory.Cat5 && eff >= 1000 && p.Mbps >= TcpReference(100) * refOne) hardFault = false;
                    Add(hardFault ? CableVerdict.NonConforme : CableVerdict.DaVerificare, t + (ratio < warnR ? ", molto sotto le attese." : $", sotto il {SpeedMath.F(ok * 100, "0")}%."));
                }
                if (p.Retransmits > 0 && p.Bytes > 0)
                {
                    var seg = p.Bytes / 1448.0; var pct = 100.0 * p.Retransmits / seg;
                    var rt = $"{p.Title}: {p.Retransmits} ritrasmissioni TCP del server ({SpeedMath.F(pct, "0.00")}% dei segmenti)" + (pct > RetransWarnPct ? ": molte, possibile perdita di trame sul collegamento." : ": normali con più flussi che saturano il link.");
                    if (secPhase) { if (pct > RetransWarnPct) SecNote("Nota (prova secondaria): " + rt + SecWhy); else Sec(CableVerdict.Conforme, "Prova secondaria · " + rt); }
                    else Add(pct > RetransWarnPct ? CableVerdict.DaVerificare : CableVerdict.Conforme, rt);
                }
            }
            // --- UDP
            foreach (var p in r.Phases.Where(p => p.Ran && p.Udp))
            {
                var t = $"{p.Title} a {SpeedMath.Both(p.TargetMbps, "0")}: persi {SpeedMath.F(p.LostPercent, "0.000")}% ({p.Lost}/{p.Packets}), jitter {SpeedMath.F(p.JitterMs, "0.000")} ms";
                if (p.LostPercent <= th.UdpLossOk && p.JitterMs <= th.UdpJitterMs) Add(CableVerdict.Conforme, t + ".");
                else if (c.IsCalibration) Add(CableVerdict.DaVerificare, "Taratura: " + t + ": la catena di misura perde UDP a questa velocità; nelle prove dei cavi l'UDP automatico resterà sotto metà del tetto reale.");
                else if (p.LostPercent > th.UdpLossBad && !device) Add(CableVerdict.NonConforme, t + ": perdita elevata.");
                else { Add(CableVerdict.DaVerificare, t + (p.LostPercent > th.UdpLossOk ? $": perdita sopra lo {SpeedMath.F(th.UdpLossOk, "0.#")}%." : ": jitter alto per una LAN.")); if (p.LostPercent > th.UdpLossOk) lowThroughput = true; }
                if (p.TargetMbps > 0 && p.Mbps < p.TargetMbps * 0.8)
                {
                    lowThroughput = true;
                    Add(CableVerdict.DaVerificare, $"{p.Title}: arrivati {SpeedMath.Both(p.Mbps)} sui {SpeedMath.F(p.TargetMbps, "0")} impostati: chi trasmette non ha tenuto la velocità (CPU, limite del dispositivo o errore di invio), misura UDP non significativa.");
                }
            }
            // --- latenza
            if (r.IdlePing != null && r.IdlePing.Sent > 0)
            {
                var p = r.IdlePing;
                if (p.Received == 0 && r.LoadPing != null && r.LoadPing.Received > 0)
                    Add(CableVerdict.Conforme, $"Ping a riposo senza risposte, ma sotto carico il server di test risponde ({r.LoadPing.Received}/{r.LoadPing.Sent}): non è un blocco ICMP; la latenza a riposo non è stata misurata.");
                else if (p.Received == 0 && r.Phases.Any(x => x.Ran)) Add(CableVerdict.DaVerificare, "Nessun ping ha avuto risposta, mentre il traffico dati funziona (ICMP filtrato o ping non utilizzabile su questo percorso): latenza non misurata.");
                else if (p.Received == 0) Add(CableVerdict.DaVerificare, "Il server di test non risponde al ping (ICMP bloccato?): latenza non misurata.");
                else if (p.LossPercent >= th.IdleLossBad)
                {
                    var rep = r.IdleRepeated && r.IdlePingFirst != null ? $" anche dopo averlo ripetuto (prima serie: {r.IdlePingFirst.Received}/{r.IdlePingFirst.Sent} risposte)" : "";
                    bool loadClean = r.LoadPing != null && r.LoadPing.Sent > 0 && r.LoadPing.LossPercent == 0;
                    bool restClean = !lowThroughput && tcpPhases.Count > 0 && !r.Interrupted && !r.LinkOnly && !f.Any(x => x.Level >= CableVerdict.NonConforme);
                    if (r.IdleRepeated && loadClean && restClean)
                    {
                        // alpha16.9: perdite solo nel ping a riposo, tutto il resto pulito (TCP, UDP, ping sotto carico 0% perso): collegamento non assestato, non un difetto del cavo
                        idleInvalid = new CableFinding(CableVerdict.NonValida, $"{RepeatPrefix}ping a riposo con {SpeedMath.F(p.LossPercent, "0.#")}% di risposte perse{rep}, mentre TCP, UDP e ping sotto carico ({r.LoadPing!.Received}/{r.LoadPing.Sent} risposte) sono puliti: il collegamento o il server di test non erano ancora assestati, non è un difetto del cavo. Ripetere la prova a collegamento già attivo da qualche minuto.");
                        f.Add(idleInvalid);
                    }
                    else Add(CableVerdict.NonConforme, $"Ping a riposo: {SpeedMath.F(p.LossPercent, "0.#")}% di risposte perse su un collegamento diretto{rep}.");
                }
                else if (p.LossPercent > 0 || p.Median > th.IdleMedianMs) Add(CableVerdict.DaVerificare, "Ping a riposo: " + p.Summary + (p.Median > th.IdleMedianMs ? " (latenza alta per un collegamento diretto)." : "."));
                else Add(CableVerdict.Conforme, "Ping a riposo: " + p.Summary + ".");
                if (r.IdleRepeated && r.IdlePingFirst != null && idleInvalid == null && p.LossPercent < th.IdleLossBad)
                    f.Add(new CableFinding(CableVerdict.Conforme, $"Nota: il primo ping a riposo ({r.IdlePingFirst.Summary}) è stato scartato perché il collegamento non era ancora assestato; ripetuto subito dopo (informativo, non modifica l'esito).") { Note = true });
            }
            if (r.LargePing != null && r.LargePing.Sent > 0)
            {
                var p = r.LargePing; var t = $"Ping lungo con pacchetti da {p.Size} byte" + (p.DontFragment ? " e DF" : "") + ": " + p.Summary;
                if (p.Received == 0) Add(CableVerdict.DaVerificare, t + ": nessuna risposta (ICMP bloccato o MTU inferiore a 1500 nel percorso).");
                else if (p.LossPercent >= th.LargeLossBad) Add(CableVerdict.NonConforme, t + ": perdita di pacchetti grandi, tipica di errori di trama sul cavo.");
                else if (p.LossPercent > 0 || p.Jitter > th.UdpJitterMs) Add(CableVerdict.DaVerificare, t + ".");
                else Add(CableVerdict.Conforme, t + ".");
            }
            if (r.LoadPing != null && r.LoadPing.Received > 0 && r.IdlePing != null && r.IdlePing.Received > 0)
                Add(CableVerdict.Conforme, $"Latenza sotto carico: mediana {SpeedMath.F(r.LoadPing.Median, "0.00")} ms (a riposo {SpeedMath.F(r.IdlePing.Median, "0.00")} ms); l'aumento dipende dalle code dei dispositivi, non dal cavo.");

            if (Scale(c) > MaxSpeedMbps)
                Add(CableVerdict.Conforme, $"Velocità di riferimento scelta: {ScaleName(Scale(c), c.Category)}. Oltre 1 Gbit/s non misurato in questa versione: l'esito vale fino a 1 Gbit/s.");

            // --- lunghezza
            if (c.LengthM is > 100) Add(CableVerdict.DaVerificare, $"Lunghezza {SpeedMath.F(c.LengthM.Value, "0")} m: oltre i 100 m del canale previsti da TIA-568 / ISO/IEC 11801 (90 m di link permanente + 10 m di cordoni).");

            // --- CPU del terminatore
            var cpu = r.Phases.Where(p => p.Ran && p.ServerCpu >= 0).Select(p => p.ServerCpu).DefaultIfEmpty(-1).Max();
            if (device && lowThroughput)
                Add(CableVerdict.DaVerificare, $"Il server di test è un {(c.Terminator == CableTerminator.RaspberryPi4 ? "Raspberry Pi" : c.Terminator == CableTerminator.OpenWrt ? "router OpenWrt" : "server iperf3")}" + (c.TerminatorModel.Trim().Length > 0 ? $" ({c.TerminatorModel.Trim()})" : "") +
                    ": la sua CPU può limitare il throughput (soprattutto a 1 Gbit/s) e un risultato basso senza errori sulla scheda non va scambiato per un difetto del cavo" + (cpu >= 0 ? $" (CPU del server iperf3 al {SpeedMath.F(cpu, "0")}%)" : "") + ". Ripetere con " + (c.Terminator == CableTerminator.RaspberryPi4 ? "un host con networKING" : "un host con networKING o un Raspberry Pi 4") + " come server di test per confermare.");
            else if (cpu >= 90) Add(CableVerdict.Conforme, $"CPU del server iperf3 al {SpeedMath.F(cpu, "0")}% durante la prova: vicino al limite di calcolo del server di test.");

            if (c.IsCalibration) CalibrationChecks(r, link, tcpPhases, Add);

            // alpha16.7: taratura e prova con alimentazione diversa (alimentatore / batteria): avvertenza informativa, non cambia l'esito
            var pmm = hasBase ? PowerConditions.Mismatch(c.BaselinePower, c.PowerSource) : "";
            if (pmm.Length > 0) f.Add(new CableFinding(CableVerdict.Conforme, "Nota: " + pmm + " (informativo, non modifica l'esito).") { Note = true });
            // alpha16.9: «da ripetere» solo se non c'è altro di non conforme; altrimenti le perdite sono reali
            if (idleInvalid != null && f.Any(x => x != idleInvalid && x.Level >= CableVerdict.NonConforme))
            { f.Remove(idleInvalid); f.Add(new CableFinding(CableVerdict.NonConforme, $"Ping a riposo: {SpeedMath.F(r.IdlePing!.LossPercent, "0.#")}% di risposte perse su un collegamento diretto anche dopo averlo ripetuto.")); }
            f.AddRange(secondary);   // prove secondarie dopo quelle primarie
            r.Findings = f;
            r.Verdict = f.Count == 0 ? CableVerdict.DaVerificare : f.Max(x => x.Level);
            if (!r.LinkOnly && tcpPhases.Count == 0 && r.Verdict == CableVerdict.Conforme) { r.Verdict = CableVerdict.DaVerificare; f.Add(new CableFinding(CableVerdict.DaVerificare, "Nessuna misura di throughput riuscita.")); }
            // alpha13: «Solo link» senza throughput non può dare CONFORME / NON CONFORME
            if (r.LinkOnly && !c.IsCalibration) r.Verdict = r.Verdict switch { CableVerdict.Conforme => CableVerdict.LinkOk, CableVerdict.NonConforme => CableVerdict.LinkKo, _ => r.Verdict };
        }

        /// <summary>Anomalie della catena di misura rilevate dalla taratura (throughput ben sotto il link, adattatore USB 2.0…).</summary>
        private static void CalibrationChecks(CableTestResult r, LinkSnapshot? link, List<PhaseResult> tcp, Action<CableVerdict, string> add)
        {
            long neg = PlausibleSpeed(link?.SpeedMbps ?? 0);
            var refM = TcpReference(neg > 0 ? neg : ExpectedLinkMbps(r.Config));
            double max = tcp.Where(p => !p.Bidir).Select(p => p.Mbps).DefaultIfEmpty(0).Max(), min = tcp.Where(p => !p.Bidir).Select(p => p.Mbps).DefaultIfEmpty(0).Min();
            var desc = ((link?.Description ?? "") + " " + (link?.Driver ?? "")).ToLowerInvariant();
            add(CableVerdict.Conforme, "Taratura: scheda «" + (link == null ? "non individuata" : link.Description.Trim().Length > 0 ? link.Description.Trim() : link.Name) + "»" + (link?.Driver.Length > 0 ? " · " + link!.Driver : "") + $" · link {link?.SpeedText ?? "non noto"}" + (tcp.Count > 0 ? $" · tetto reale TCP ↓ {SpeedMath.F(tcp.FirstOrDefault(p => !p.Bidir && !p.Up)?.Mbps ?? 0, "0")} / ↑ {SpeedMath.F(tcp.FirstOrDefault(p => !p.Bidir && p.Up)?.Mbps ?? 0, "0")} Mbit/s." : "."));
            if (tcp.Count == 0) return;
            if (min > 0 && refM > 0 && min < refM * 0.85)
                add(CableVerdict.DaVerificare, $"Taratura: throughput ben sotto il link ({SpeedMath.F(min, "0")} Mbit/s contro {SpeedMath.F(refM, "0")} del massimo pratico): il limite è nella catena di misura (CPU del server di test, scheda, driver, risparmio energetico), non nei cavi. I cavi saranno confrontati con questo tetto.");
            if (desc.Contains("usb") && max > 0 && max < 450)
                add(CableVerdict.DaVerificare, $"Taratura: adattatore USB con {SpeedMath.F(max, "0")} Mbit/s massimi: probabile adattatore o porta USB 2.0 (limite pratico 300-400 Mbit/s). Usare una porta USB 3 (blu/SS) o una scheda integrata.");
            else if (desc.Contains("usb")) add(CableVerdict.Conforme, "Taratura: adattatore Ethernet USB, prestazioni adeguate (porta USB 3).");
            if (tcp.Count >= 2 && max > 0 && min / max < 0.75)
                add(CableVerdict.DaVerificare, $"Taratura: forte asimmetria fra le direzioni ({SpeedMath.F(min, "0")} contro {SpeedMath.F(max, "0")} Mbit/s): tipico di CPU o scheda del server di test, controllare prima di provare i cavi.");
        }

        /// <summary>alpha16.9: inizio del motivo di una prova non valida che va solo ripetuta (non legata alla scheda o al cavo).</summary>
        public const string RepeatPrefix = "Da ripetere: ";
        /// <summary>Perdite nel ping a riposo tutte nella prima parte della serie (l'ultimo terzo, almeno 3 pacchetti, è senza perdite).</summary>
        public static bool IdleLossAtStart(PingStats p)
        {
            int n = p.Rtts.Count; if (n < 6 || p.Received == n) return false;
            int tail = Math.Max(3, n / 3);
            return p.Rtts.Skip(n - tail).All(x => x >= 0);
        }
        /// <summary>Il ping a riposo va ripetuto una volta: perdite ≥ soglia «non conforme», o qualunque perdita concentrata all'inizio.</summary>
        public static bool IdleNeedsRepeat(PingStats p, double lossBad) => p.Sent > 0 && p.Received < p.Sent && (p.LossPercent >= lossBad || IdleLossAtStart(p));
        /// <summary>La prova è «non valida» solo perché da ripetere (collegamento non assestato), non per scheda senza fili/virtuale.</summary>
        public static bool IsRepeatReason(CableVerdict v, string reason) => v == CableVerdict.NonValida && (reason ?? "").StartsWith(RepeatPrefix, StringComparison.Ordinal);

        /// <summary>alpha16.9: le percentuali mostrate non superano mai il 100% (i Mbit/s restano quelli misurati). Entro questa tolleranza sopra il 100% si scrive «pari al riferimento».</summary>
        public const double PctTolerance = 103;
        public static double PctShown(double pct) => pct > 100 ? 100 : pct;
        public static string PctF(double pct, string fmt = "0") => SpeedMath.F(PctShown(pct), fmt);
        /// <summary>«94% della taratura»; oltre il 100% «pari alla taratura (entro la tolleranza di misura)» (fino al 103%) o «100% della taratura (misurato oltre il riferimento)».</summary>
        public static string PctOf(double pct, string of, string equalTo) =>
            pct <= 100 ? (SpeedMath.F(pct, "0") + "% " + of).Trim()
            : pct <= PctTolerance ? "pari " + equalTo + " (entro la tolleranza di misura)"
            : ("100% " + of).Trim() + " (misurato oltre il riferimento)";

        public static string CalibrationStatus(CableTestResult r) =>
            r.Verdict == CableVerdict.NonValida ? "TARATURA NON VALIDA" : r.Interrupted || !r.Phases.Any(p => p.Ran && !p.Udp && p.Mbps > 0) ? "TARATURA INCOMPLETA" : r.Verdict != CableVerdict.Conforme ? "TARATURA CON ANOMALIE" : "TARATURA VALIDA";
        /// <summary>Esito da mostrare: per la taratura lo stato della taratura, altrimenti CONFORME / NON CONFORME / …</summary>
        public static string ResultTitle(CableTestResult r) => r.Config.IsCalibration ? CalibrationStatus(r) : VerdictText(r.Verdict) + (IsRepeatReason(r.Verdict, Reason(r)) ? " · DA RIPETERE" : "");

/// <summary>Lettura del link da valutare: quella iniziale, oppure la finale se solo questa ha una velocità leggibile
        /// (link negoziato durante la prova); la scheda senza fili/virtuale resta comunque segnalata.</summary>
        public static LinkSnapshot? LinkFor(CableTestResult r)
        {
            var b = r.Before; var a = r.After;
            if (b == null) return a;
            if (a != null && PlausibleSpeed(b.SpeedMbps) <= 0 && PlausibleSpeed(a.SpeedMbps) > 0 && a.Name == b.Name) return a;
            return b;
        }
        /// <summary>Prima velocità Ethernet standard (bit/s → Mbit/s) fra quelle fornite; 0 se nessuna è valida.</summary>
        public static long BestSpeed(params ulong?[] bps)
        {
            long first = 0;
            foreach (var v in bps)
            {
                if (v is not (> 0 and < ulong.MaxValue)) continue;
                var m = (long)(v.Value / 1_000_000);
                if (CableEvaluator.PlausibleSpeed(m) > 0) return m;
                if (first == 0) first = m;
            }
            return first;
        }
        public static bool IsLink(CableVerdict v) => v is CableVerdict.LinkOk or CableVerdict.LinkKo;
        /// <summary>Motivo principale dell'esito (primo rilievo del livello peggiore), per colonna e tooltip.</summary>
        public static string Reason(CableTestResult r) { var lv = r.Findings.Where(x => x.Level != CableVerdict.Conforme).OrderByDescending(x => x.Level).FirstOrDefault(); return lv?.Text ?? ""; }
        public static string VerdictText(CableVerdict v) => v switch { CableVerdict.Conforme => "CONFORME", CableVerdict.LinkOk => "LINK OK", CableVerdict.LinkKo => "LINK KO", CableVerdict.DaVerificare => "DA VERIFICARE", CableVerdict.NonValida => "PROVA NON VALIDA", _ => "NON CONFORME" };
    }
}
