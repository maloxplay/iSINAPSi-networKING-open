// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// alpha14.2: analisi VoIP da cattura (.pcap/.pcapng, anche da pktmon). SIP: chiamate (Call-ID, da/a, stato finale,
    /// durata), codec offerti/scelti dall'SDP, punti media. RTP: flussi per SSRC con pacchetti, perdita (dalla sequenza),
    /// fuori ordine, duplicati, jitter RFC 3550 §6.4.1 (in unità del clock del codec, convertito in ms), e MOS stimato con
    /// l'E-model ITU-T G.107 (forma semplificata: valori di default, ritardo dalla stima del jitter buffer, Ie/Bpl G.113).
    /// </summary>
    public static class Voip
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

        public sealed class SipMsg
        {
            public double Ts; public string Src = "", Dst = ""; public int SrcPort, DstPort; public bool Request; public string Method = ""; public int Status; public string Reason = "";
            public Dictionary<string, string> H = new(StringComparer.OrdinalIgnoreCase); public string Body = "";
            public string CallId => Get("Call-ID", "i"); public string From => Get("From", "f"); public string To => Get("To", "t");
            public string CSeqMethod => (Get("CSeq", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault() ?? "").ToUpperInvariant();
            public string Get(string a, string b) => H.TryGetValue(a, out var v) ? v : b.Length > 0 && H.TryGetValue(b, out var w) ? w : "";
        }
        public sealed class Sdp { public string Ip = ""; public int Port; public List<(int pt, string name, int rate)> Codecs = new(); }
        public sealed class Call
        {
            public string CallId = "", From = "", To = ""; public double Start = -1, Answer = -1, End = -1; public int Final; public string FinalReason = "";
            public List<Sdp> Media = new(); public List<string> Codecs = new(); public int Messages;
            public string State => Final >= 200 && Final < 300 ? (End >= 0 ? "conclusa" : "in corso / fine non catturata") : Final >= 300 ? $"non riuscita ({Final} {FinalReason})" : Final > 0 ? "in corso" : "solo richiesta";
            public double DurationS => Answer >= 0 && End >= Answer ? End - Answer : -1;
        }
        public sealed class RtpStream
        {
            public string Src = "", Dst = ""; public int SrcPort, DstPort; public uint Ssrc; public int Pt; public string Codec = ""; public int Clock = 8000; public bool ClockGuessed;
            public string CallId = "";
            public int Packets, Duplicates, OutOfOrder; public long Expected, Lost; public double First, Last;
            public double JitterMs, MaxJitterMs; public double PacketMs; public double BurstLen = 1;
            public List<(double t, double jitterMs, bool lost)> Series = new();
            public double LossPct => Expected <= 0 ? 0 : 100.0 * Lost / Expected;
            public double R = -1, Mos = -1; public string MosNote = "";
            // stato del calcolo
            internal ushort MaxSeq; internal long Cycles; internal long BaseSeq = -1; internal HashSet<long> Seen = new(); internal double PrevTransit = double.NaN, J;
            internal List<double> Arrivals = new();
        }
        public sealed class Analysis
        {
            public List<Call> Calls = new(); public List<RtpStream> Streams = new(); public int Packets, Udp, SipMessages; public double Start, End; public List<string> Notes = new();
        }

        // ------------------------------------------------------------------ SIP / SDP
        private static readonly string[] Methods = { "INVITE", "ACK", "BYE", "CANCEL", "REGISTER", "OPTIONS", "PRACK", "UPDATE", "INFO", "SUBSCRIBE", "NOTIFY", "REFER", "MESSAGE", "PUBLISH" };
        public static SipMsg? ParseSip(Pcap.Udp u)
        {
            if (u.Payload.Length < 12) return null;
            var head = Encoding.ASCII.GetString(u.Payload, 0, Math.Min(16, u.Payload.Length));
            bool resp = head.StartsWith("SIP/2.0 "); var m0 = Methods.FirstOrDefault(m => head.StartsWith(m + " "));
            if (!resp && m0 == null) return null;
            var text = Encoding.UTF8.GetString(u.Payload); int sep = text.IndexOf("\r\n\r\n", StringComparison.Ordinal); if (sep < 0) sep = text.IndexOf("\n\n", StringComparison.Ordinal);
            var hdr = sep >= 0 ? text[..sep] : text; var lines = hdr.Replace("\r\n", "\n").Split('\n');
            var s = new SipMsg { Ts = u.Ts, Src = u.Src, Dst = u.Dst, SrcPort = u.SrcPort, DstPort = u.DstPort, Request = !resp, Body = sep >= 0 ? text[(sep + (text[sep] == '\r' ? 4 : 2))..] : "" };
            if (resp) { var p = lines[0].Split(' ', 3); int.TryParse(p.ElementAtOrDefault(1), out s.Status); s.Reason = p.ElementAtOrDefault(2) ?? ""; }
            else { s.Method = m0!; if (!lines[0].Contains("SIP/2.0")) return null; }
            string? lastKey = null;
            foreach (var l in lines.Skip(1))
            {
                if (l.Length > 0 && (l[0] == ' ' || l[0] == '\t') && lastKey != null) { s.H[lastKey] += " " + l.Trim(); continue; }
                int c = l.IndexOf(':'); if (c <= 0) continue; lastKey = l[..c].Trim(); var v = l[(c + 1)..].Trim();
                if (!s.H.ContainsKey(lastKey)) s.H[lastKey] = v;
            }
            return s.CallId.Length > 0 ? s : null;
        }
        public static Sdp? ParseSdp(string body)
        {
            if (!body.Contains("m=audio")) return null;
            var sdp = new Sdp(); string sessIp = "", medIp = ""; bool inAudio = false; var pts = new List<int>();
            foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
            {
                var l = raw.Trim(); if (l.Length < 2 || l[1] != '=') continue;
                if (l.StartsWith("m=")) { inAudio = l.StartsWith("m=audio"); if (inAudio) { var p = l[2..].Split(' ', StringSplitOptions.RemoveEmptyEntries); int.TryParse(p.ElementAtOrDefault(1), out sdp.Port); pts = p.Skip(3).Select(x => int.TryParse(x, out var n) ? n : -1).Where(n => n >= 0).ToList(); } }
                else if (l.StartsWith("c=")) { var ip = l.Split(' ').LastOrDefault() ?? ""; ip = ip.Split('/')[0]; if (inAudio) medIp = ip; else sessIp = ip; }
                else if (l.StartsWith("a=rtpmap:") && inAudio)
                {
                    var p = l[9..].Split(' ', 2); if (p.Length < 2 || !int.TryParse(p[0], out var pt)) continue; var nr = p[1].Split('/');
                    int.TryParse(nr.ElementAtOrDefault(1), out var rate); sdp.Codecs.Add((pt, nr[0], rate > 0 ? rate : 8000));
                }
            }
            foreach (var pt in pts) if (sdp.Codecs.All(c => c.pt != pt) && Static(pt) is { } st) sdp.Codecs.Add((pt, st.name, st.rate));
            sdp.Codecs = sdp.Codecs.OrderBy(c => pts.IndexOf(c.pt) < 0 ? 999 : pts.IndexOf(c.pt)).ToList();
            sdp.Ip = medIp.Length > 0 ? medIp : sessIp; return sdp.Port > 0 ? sdp : null;
        }
        public static (string name, int rate)? Static(int pt) => pt switch
        {
            0 => ("PCMU", 8000), 3 => ("GSM", 8000), 4 => ("G723", 8000), 8 => ("PCMA", 8000), 9 => ("G722", 8000), 13 => ("CN", 8000), 18 => ("G729", 8000), _ => null,
        };

        // ------------------------------------------------------------------ E-model (G.107 semplificato) e codec (G.113)
        public static (double ie, double bpl, string note) CodecImpairment(string codec)
        {
            var c = codec.ToUpperInvariant();
            if (c is "PCMU" or "PCMA" or "G711" || c.StartsWith("G711")) return (0, 25.1, "G.711 con mascheramento delle perdite");
            if (c.StartsWith("G729")) return (11, 19, "G.729A");
            if (c.StartsWith("G723")) return (15, 16.1, "G.723.1 6,3 kbit/s");
            if (c == "GSM") return (20, 10, "GSM-FR (stima)");
            if (c == "G722") return (0, 25.1, "G.722 valutato come banda stretta (stima prudente)");
            if (c == "OPUS") return (0, 20, "Opus: valori di stima (non tabellati in G.113 per banda stretta)");
            return (0, 25.1, "codec non tabellato: valori come G.711 (stima)");
        }
        /// <summary>Fattore R e MOS. pplPct = perdita %, burstR = rapporto di raffica (1 = perdite casuali), delayMs = ritardo bocca-orecchio stimato.</summary>
        public static (double r, double mos) EModel(double pplPct, double burstR, double delayMs, double ie, double bpl)
        {
            const double RoMinusIs = 93.2; // valori di default G.107
            double ta = Math.Max(0, delayMs);
            double id = 0.024 * ta + (ta > 177.3 ? 0.11 * (ta - 177.3) : 0); // approssimazione di Id (Cole & Rosenbluth) valida per l'eco controllata
            double br = Math.Max(1, burstR), ppl = Math.Clamp(pplPct, 0, 100);
            double ieEff = ie + (95 - ie) * ppl / (ppl / br + bpl);
            double r = Math.Clamp(RoMinusIs - id - ieEff, 0, 100);
            return (r, Mos(r));
        }
        public static double Mos(double r) => r <= 0 ? 1 : r >= 100 ? 4.5 : 1 + 0.035 * r + r * (r - 60) * (100 - r) * 7e-6;
        public static string MosGrade(double mos) => mos < 0 ? "—" : mos >= 4.3 ? "eccellente" : mos >= 4.0 ? "buona" : mos >= 3.6 ? "accettabile" : mos >= 3.1 ? "scarsa" : "pessima";

        // ------------------------------------------------------------------ analisi
        public static bool LooksRtp(byte[] p, out int pt, out ushort seq, out uint ts, out uint ssrc)
        {
            pt = 0; seq = 0; ts = 0; ssrc = 0;
            if (p.Length < 12 || (p[0] >> 6) != 2) return false;
            int b1 = p[1]; if (b1 >= 200 && b1 <= 204) return false; // RTCP
            pt = b1 & 0x7F; if (pt >= 72 && pt <= 76) return false;
            int cc = p[0] & 0x0F; if (12 + cc * 4 > p.Length) return false;
            seq = (ushort)(p[2] << 8 | p[3]); ts = (uint)(p[4] << 24 | p[5] << 16 | p[6] << 8 | p[7]); ssrc = (uint)(p[8] << 24 | p[9] << 16 | p[10] << 8 | p[11]);
            return true;
        }

        public static Analysis Analyze(List<Pcap.Udp> udp, int totalPackets)
        {
            var a = new Analysis { Packets = totalPackets, Udp = udp.Count };
            if (udp.Count > 0) { a.Start = udp.Min(u => u.Ts); a.End = udp.Max(u => u.Ts); }
            var calls = new Dictionary<string, Call>(); var media = new Dictionary<string, (string callId, int pt, string name, int rate)>();
            var sipPorts = new HashSet<int> { 5060, 5061 };
            foreach (var u in udp.OrderBy(x => x.Ts))
            {
                var s = ParseSip(u); if (s == null) continue;
                a.SipMessages++; sipPorts.Add(u.SrcPort); sipPorts.Add(u.DstPort);
                if (!calls.TryGetValue(s.CallId, out var c)) calls[s.CallId] = c = new Call { CallId = s.CallId, From = Uri(s.From), To = Uri(s.To) };
                c.Messages++;
                if (s.Request && s.Method == "INVITE" && c.Start < 0) c.Start = s.Ts;
                if (s.Request && s.Method is "BYE" or "CANCEL") c.End = s.Ts;
                if (!s.Request && s.CSeqMethod == "INVITE" && s.Status >= 180) { if (s.Status >= 200 && c.Final < 200 || c.Final == 0 || s.Status >= 300) { c.Final = s.Status; c.FinalReason = s.Reason; } if (s.Status >= 200 && s.Status < 300 && c.Answer < 0) c.Answer = s.Ts; }
                if (ParseSdp(s.Body) is { } sdp)
                {
                    c.Media.Add(sdp);
                    foreach (var k in sdp.Codecs) if (!c.Codecs.Contains(k.name)) c.Codecs.Add(k.name);
                    foreach (var k in sdp.Codecs) media.TryAdd($"{sdp.Ip}:{sdp.Port}/{k.pt}", (c.CallId, k.pt, k.name, k.rate));
                    media.TryAdd($"{sdp.Ip}:{sdp.Port}", (c.CallId, sdp.Codecs.FirstOrDefault().pt, sdp.Codecs.FirstOrDefault().name ?? "", sdp.Codecs.FirstOrDefault().rate));
                }
            }
            a.Calls = calls.Values.Where(c => c.Start >= 0 || c.Media.Count > 0).OrderBy(c => c.Start).ToList();
            var streams = new Dictionary<string, RtpStream>();
            foreach (var u in udp.OrderBy(x => x.Ts))
            {
                if (sipPorts.Contains(u.SrcPort) || sipPorts.Contains(u.DstPort) || u.SrcPort < 1024 || u.DstPort < 1024) continue;
                if (!LooksRtp(u.Payload, out var pt, out var seq, out var ts, out var ssrc)) continue;
                var key = $"{u.Src}:{u.SrcPort}>{u.Dst}:{u.DstPort}#{ssrc:X8}";
                if (!streams.TryGetValue(key, out var st))
                {
                    st = streams[key] = new RtpStream { Src = u.Src, SrcPort = u.SrcPort, Dst = u.Dst, DstPort = u.DstPort, Ssrc = ssrc, Pt = pt, First = u.Ts };
                    if (media.TryGetValue($"{u.Dst}:{u.DstPort}/{pt}", out var mm) || media.TryGetValue($"{u.Src}:{u.SrcPort}/{pt}", out mm)) { st.CallId = mm.callId; st.Codec = mm.name; st.Clock = mm.rate; }
                    else if (media.TryGetValue($"{u.Dst}:{u.DstPort}", out mm) || media.TryGetValue($"{u.Src}:{u.SrcPort}", out mm)) { st.CallId = mm.callId; }
                    if (st.Codec.Length == 0) { if (Static(pt) is { } sc) { st.Codec = sc.name; st.Clock = sc.rate; } else { st.Codec = "PT " + pt; st.Clock = 8000; st.ClockGuessed = true; } }
                    if (st.Codec.Equals("opus", StringComparison.OrdinalIgnoreCase)) st.Clock = 48000;
                }
                if (pt != st.Pt) continue; // comfort noise / DTMF con altro PT: esclusi dalle statistiche del flusso
                Add(st, seq, ts, u.Ts);
            }
            // flussi validi: almeno 10 pacchetti o associati a una chiamata
            foreach (var st in streams.Values.Where(s => s.Packets >= 10 || s.CallId.Length > 0)) { Finish(st); a.Streams.Add(st); }
            a.Streams = a.Streams.OrderBy(s => s.First).ToList();
            if (a.SipMessages == 0 && a.Streams.Count > 0) a.Notes.Add("Nessun messaggio SIP nella cattura (segnalazione cifrata TLS/5061, su porta diversa o catturata altrove): codec dedotti dal tipo di payload RTP.");
            if (a.Streams.Any(s => s.ClockGuessed)) a.Notes.Add("Alcuni flussi usano un payload dinamico senza SDP: clock assunto 8000 Hz, jitter da verificare.");
            if (a.Calls.Count == 0 && a.Streams.Count == 0) a.Notes.Add("Nessuna chiamata SIP né flusso RTP riconosciuto nella cattura.");
            return a;
        }
        private static string Uri(string h) { int a = h.IndexOf('<'), b = h.IndexOf('>'); var u = a >= 0 && b > a ? h[(a + 1)..b] : h.Split(';')[0]; return u.Trim(); }

        private static void Add(RtpStream s, ushort seq, uint ts, double arrival)
        {
            s.Packets++; s.Last = arrival; s.Arrivals.Add(arrival);
            if (s.BaseSeq < 0) { s.BaseSeq = seq; s.MaxSeq = seq; }
            else
            {
                int delta = (ushort)(seq - s.MaxSeq);
                if (delta == 0) { s.Duplicates++; return; }
                if (delta < 0x8000) { if (seq < s.MaxSeq) s.Cycles += 65536; s.MaxSeq = seq; }
                else s.OutOfOrder++;
            }
            long ext = s.Cycles + seq; if (!s.Seen.Add(ext)) { s.Duplicates++; return; }
            // jitter RFC 3550: D(i,j) = (Rj − Ri) − (Sj − Si) in unità del timestamp RTP
            double transit = arrival * s.Clock - ts;
            if (!double.IsNaN(s.PrevTransit)) { var d = transit - s.PrevTransit; if (Math.Abs(d) < s.Clock * 10) s.J += (Math.Abs(d) - s.J) / 16.0; }
            s.PrevTransit = transit;
            var jms = s.J * 1000.0 / s.Clock; s.JitterMs = jms; s.MaxJitterMs = Math.Max(s.MaxJitterMs, jms);
            s.Series.Add((arrival, jms, false));
        }
        private static void Finish(RtpStream s)
        {
            long maxExt = s.Cycles + s.MaxSeq; s.Expected = s.BaseSeq < 0 ? 0 : maxExt - s.BaseSeq + 1; s.Lost = Math.Max(0, s.Expected - s.Seen.Count);
            // lunghezza media delle raffiche di perdita (per BurstR)
            var seqs = s.Seen.OrderBy(x => x).ToList(); int bursts = 0; long lostRun = 0;
            for (int i = 1; i < seqs.Count; i++) { var gap = seqs[i] - seqs[i - 1] - 1; if (gap > 0) { bursts++; lostRun += gap; } }
            double p = s.Expected > 0 ? (double)s.Lost / s.Expected : 0;
            s.BurstLen = bursts > 0 ? (double)lostRun / bursts : 1;
            double burstR = p > 0 && p < 1 ? s.BurstLen * (1 - p) : 1; // per perdite casuali la raffica media è 1/(1−p)
            var gaps = new List<double>(); for (int i = 1; i < s.Arrivals.Count; i++) gaps.Add((s.Arrivals[i] - s.Arrivals[i - 1]) * 1000);
            s.PacketMs = gaps.Count > 0 ? gaps.OrderBy(x => x).ElementAt(gaps.Count / 2) : 20;
            var (ie, bpl, note) = CodecImpairment(s.Codec);
            // ritardo bocca-orecchio stimato: pacchettizzazione + jitter buffer (2 × jitter massimo, almeno 20 ms) + 30 ms di rete e codifica
            double delay = s.PacketMs + Math.Max(20, 2 * s.MaxJitterMs) + 30;
            (s.R, s.Mos) = EModel(s.LossPct, burstR, delay, ie, bpl);
            s.MosNote = $"E-model G.107 semplificato · {note} · ritardo stimato {delay:0} ms · BurstR {burstR:0.0}";
            s.Arrivals.Clear(); s.Seen.Clear();
        }

        public static string F(double v, string f = "0.0") => v < 0 || double.IsNaN(v) ? "—" : v.ToString(f, It);
        public static readonly string[] CallColumns = { "Inizio", "Da", "A", "Stato", "Durata", "Codec", "Messaggi SIP", "Call-ID" };
        public static readonly string[] StreamColumns = { "Sorgente", "Destinazione", "SSRC", "Codec", "Pacchetti", "Persi", "Perdita %", "Fuori ordine", "Duplicati", "Jitter ms", "Jitter max ms", "MOS", "Qualità" };
        public static List<List<string>> CallTable(Analysis a) => a.Calls.Select(c => new List<string> { c.Start >= 0 ? Clock(c.Start - a.Start) : "—", c.From, c.To, c.State, c.DurationS >= 0 ? Clock(c.DurationS) : "—", string.Join(", ", c.Codecs), c.Messages.ToString(), c.CallId }).ToList();
        public static List<List<string>> StreamTable(Analysis a) => a.Streams.Select(s => new List<string> { $"{s.Src}:{s.SrcPort}", $"{s.Dst}:{s.DstPort}", s.Ssrc.ToString("X8"), s.Codec, s.Packets.ToString(), s.Lost.ToString(), F(s.LossPct, "0.00"), s.OutOfOrder.ToString(), s.Duplicates.ToString(), F(s.JitterMs, "0.00"), F(s.MaxJitterMs, "0.00"), F(s.Mos, "0.00"), MosGrade(s.Mos) }).ToList();
        public static string Clock(double s) => s < 0 ? "—" : s >= 3600 ? $"{(int)(s / 3600)}:{(int)(s % 3600 / 60):00}:{(int)(s % 60):00}" : $"{(int)(s / 60)}:{s % 60:00.0}".Replace('.', ',');

        // pktmon (Windows): comandi in NetCommands.PktmonVoipStart / PktmonStop, eseguiti con l'helper amministratore.

        // ------------------------------------------------------------------ dati di esempio / test: chiamata SIP + 2 flussi RTP
        public static byte[] SamplePcap(int packets = 250, int lostEvery = 0, double jitterMs = 3, bool ng = false, int seed = 7)
        {
            var rnd = new Random(seed); var fr = new List<(double, byte[])>(); double t0 = 1764600000;
            string A = "192.168.8.115", B = "192.168.8.1"; const string cid = "a84b4c76e66710@pc33.esempio.lan";
            string Sdp(string ip, int port) => $"v=0\r\no=- 1 1 IN IP4 {ip}\r\ns=-\r\nc=IN IP4 {ip}\r\nt=0 0\r\nm=audio {port} RTP/AVP 8 0 101\r\na=rtpmap:8 PCMA/8000\r\na=rtpmap:0 PCMU/8000\r\na=rtpmap:101 telephone-event/8000\r\n";
            byte[] Sip(string first, string extra, string body) => Encoding.UTF8.GetBytes($"{first}\r\nVia: SIP/2.0/UDP {A}:5060;branch=z9hG4bK776asdhds\r\nFrom: \"Interno 201\" <sip:201@{B}>;tag=1928301774\r\nTo: <sip:0612345678@{B}>{extra}\r\nCall-ID: {cid}\r\nCSeq: {(first.StartsWith("BYE") ? "2 BYE" : "1 INVITE")}\r\nContent-Type: application/sdp\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}");
            fr.Add((t0, Pcap.UdpFrame(A, 5060, B, 5060, Sip($"INVITE sip:0612345678@{B} SIP/2.0", "", Sdp(A, 40000)))));
            fr.Add((t0 + 0.4, Pcap.UdpFrame(B, 5060, A, 5060, Sip("SIP/2.0 180 Ringing", ";tag=a6c85cf", ""))));
            fr.Add((t0 + 2.0, Pcap.UdpFrame(B, 5060, A, 5060, Sip("SIP/2.0 200 OK", ";tag=a6c85cf", Sdp(B, 50000)))));
            double start = t0 + 2.05;
            for (int dir = 0; dir < 2; dir++)
                for (int i = 0; i < packets; i++)
                {
                    if (lostEvery > 0 && i % lostEvery == lostEvery - 1) continue;
                    var p = new byte[12 + 160]; p[0] = 0x80; p[1] = 8; ushort sq = (ushort)(1000 + i + dir * 30000); p[2] = (byte)(sq >> 8); p[3] = (byte)sq;
                    uint ts = (uint)(i * 160 + dir * 777); p[4] = (byte)(ts >> 24); p[5] = (byte)(ts >> 16); p[6] = (byte)(ts >> 8); p[7] = (byte)ts;
                    uint ss = dir == 0 ? 0x1A2B3C4Du : 0x5E6F7081u; p[8] = (byte)(ss >> 24); p[9] = (byte)(ss >> 16); p[10] = (byte)(ss >> 8); p[11] = (byte)ss;
                    double at = start + i * 0.020 + (rnd.NextDouble() * 2 - 1) * jitterMs / 1000.0;
                    fr.Add((at, dir == 0 ? Pcap.UdpFrame(A, 40000, B, 50000, p) : Pcap.UdpFrame(B, 50000, A, 40000, p)));
                }
            fr.Add((start + packets * 0.02 + 0.1, Pcap.UdpFrame(A, 5060, B, 5060, Sip($"BYE sip:0612345678@{B} SIP/2.0", ";tag=a6c85cf", ""))));
            var ordered = fr.OrderBy(x => x.Item1).ToList();
            return ng ? Pcap.WritePcapNg(ordered) : Pcap.WritePcap(ordered);
        }
        public static Analysis AnalyzeFile(byte[] data) { var pk = Pcap.Read(data); return Analyze(Pcap.UdpOf(pk), pk.Count); }
    }
}
