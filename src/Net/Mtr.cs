// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>Un salto del traceroute visuale: storico per giro (ms, −1 = perso, NaN = non provato in quel giro).</summary>
    public sealed class MtrHop
    {
        public int N; public string Addr = "*", Name = "";
        public int Sent, Recv; public double Last = -1, Best = double.MaxValue, Worst, Sum, SumSq, Jitter; private double _prev = -1;
        public List<double> Samples = new();
        public double LossPct => Sent == 0 ? 0 : 100.0 * (Sent - Recv) / Sent;
        public double Avg => Recv == 0 ? -1 : Sum / Recv;
        public double StDev => Recv < 2 ? 0 : Math.Sqrt(Math.Max(0, (SumSq - Sum * Sum / Recv) / (Recv - 1)));
        internal void Add(double ms)
        {
            Sent++; Samples.Add(ms);
            if (ms < 0) return;
            Recv++; Last = ms; Best = Math.Min(Best, ms); Worst = Math.Max(Worst, ms); Sum += ms; SumSq += ms * ms;
            if (_prev >= 0) Jitter += (Math.Abs(ms - _prev) - Jitter) / 16.0; // RFC 3550 §6.4.1
            _prev = ms;
        }
    }

    /// <summary>
    /// alpha14.2: traceroute visuale stile MTR. Ogni giro manda un ping per TTL 1..N (N = salto della destinazione appena
    /// raggiunta); per ogni salto conserva perdita e latenza nel tempo (griglia colorata nel grafico) e statistiche
    /// (ultimo, media, min, max, deviazione standard, jitter RFC 3550). Logica separata dalla rete: testabile.
    /// </summary>
    public sealed class MtrTrace
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public string Target = "", TargetIp = ""; public int MaxTtl = 30; public int Rounds; public bool Reached; public int DestTtl = -1;
        public List<MtrHop> Hops = new(); public List<DateTime> RoundAt = new(); public DateTime Started = DateTime.Now;

        public delegate Task<(string? addr, double ms, bool reached)> Probe(int ttl, CancellationToken ct);

        public async Task RoundAsync(Probe probe, CancellationToken ct)
        {
            Rounds++; RoundAt.Add(DateTime.Now);
            int last = DestTtl > 0 ? DestTtl : MaxTtl;
            for (int ttl = 1; ttl <= last && !ct.IsCancellationRequested; ttl++)
            {
                var (addr, ms, reached) = await probe(ttl, ct);
                Record(ttl, addr, ms);
                if (reached) { Reached = true; if (DestTtl < 0 || ttl < DestTtl) { DestTtl = ttl; if (Hops.Count > ttl) Hops.RemoveRange(ttl, Hops.Count - ttl); } break; }
            }
            foreach (var h in Hops) while (h.Samples.Count < Rounds) { h.Samples.Add(double.NaN); }
        }
        public void Record(int ttl, string? addr, double ms)
        {
            while (Hops.Count < ttl) { var h = new MtrHop { N = Hops.Count + 1 }; for (int i = 0; i < Rounds - 1; i++) h.Samples.Add(double.NaN); Hops.Add(h); }
            var hop = Hops[ttl - 1];
            if (!string.IsNullOrEmpty(addr) && hop.Addr != addr) { hop.Addr = addr; hop.Name = ""; }
            hop.Add(ms);
        }

        public static string F(double v, string f = "0.0") => v < 0 || double.IsNaN(v) || v == double.MaxValue ? "—" : v.ToString(f, It);
        public static readonly string[] Columns = { "#", "Indirizzo", "Nome", "Persi %", "Inviati", "Ultimo ms", "Media ms", "Min ms", "Max ms", "Dev. std ms", "Jitter ms" };
        public List<List<string>> Table() => Hops.Select(h => new List<string> { h.N.ToString(), h.Addr, h.Name, F(h.LossPct, "0.0"), h.Sent.ToString(), F(h.Last), F(h.Avg), F(h.Best), F(h.Worst), F(h.StDev), F(h.Jitter) }).ToList();

        /// <summary>Lettura dei risultati: perdita sulla destinazione, salto da cui la perdita prosegue fino in fondo, salto con il maggior aumento di latenza.</summary>
        public string Verdict()
        {
            if (Hops.Count == 0) return "Nessun dato.";
            var dest = Hops[^1]; var l = new List<string>();
            if (!Reached) l.Add($"Destinazione non raggiunta entro {MaxTtl} salti (filtro ICMP o percorso interrotto dopo il salto {Hops.FindLastIndex(h => h.Recv > 0) + 1}).");
            if (Reached && dest.LossPct < 1) l.Add("Nessuna perdita sulla destinazione: le perdite sui salti intermedi (se presenti) sono router che limitano le risposte ICMP, non un guasto.");
            else if (Reached)
            {
                // primo salto da cui tutti i successivi perdono almeno quanto la destinazione (×0,5)
                int from = Hops.Count; for (int i = Hops.Count - 1; i >= 0; i--) { if (Hops[i].LossPct >= dest.LossPct * 0.5 && Hops[i].Recv + (Hops[i].Sent - Hops[i].Recv) > 0) from = i + 1; else break; }
                l.Add($"Perdita sulla destinazione {F(dest.LossPct, "0.#")}%: inizia al salto {from} ({Hops[from - 1].Addr}) e prosegue fino in fondo, il problema è lì o nel collegamento che lo precede.");
            }
            double prev = 0; int jump = -1; double best = 0;
            foreach (var h in Hops.Where(h => h.Avg >= 0)) { var d = h.Avg - prev; if (d > best) { best = d; jump = h.N; } prev = h.Avg; }
            if (jump > 0 && best >= 20) l.Add($"Aumento di latenza maggiore al salto {jump} (+{F(best, "0")} ms): tratta lunga (es. dorsale o satellite) o congestione.");
            return string.Join(" ", l);
        }

        /// <summary>Prova reale: ping con TTL; il cronometro sostituisce RoundtripTime che vale 0 per le risposte «TTL scaduto».</summary>
        public static Probe PingProbe(IPAddress target, int timeoutMs = 1500) => async (ttl, ct) =>
        {
            try
            {
                using var p = new Ping(); var sw = System.Diagnostics.Stopwatch.StartNew();
                var r = await p.SendPingAsync(target, timeoutMs, new byte[32], new PingOptions(ttl, true)); sw.Stop();
                if (r.Status == IPStatus.Success) return (r.Address.ToString(), r.RoundtripTime > 0 ? r.RoundtripTime : sw.Elapsed.TotalMilliseconds, true);
                if (r.Status == IPStatus.TtlExpired) return (r.Address.ToString(), sw.Elapsed.TotalMilliseconds, false);
                return (null, -1, false);
            }
            catch { return (null, -1, false); }
        };
    }
}
