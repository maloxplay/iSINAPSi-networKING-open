// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// alpha14.2: prova MTU/MSS sul percorso. Ping ICMP con «non frammentare» (DF) e dimensione scelta per ricerca binaria:
    /// MTU = dati ICMP + 28 (intestazioni IPv4 20 + ICMP 8); MSS TCP consigliato = MTU − 40 (IPv4) o − 60 (IPv6).
    /// Ogni dimensione è ritentata (perdite occasionali ≠ pacchetto troppo grande). Interpretazione dei casi tipici
    /// (PPPoE, VPN, tunnel).
    /// </summary>
    public static class MtuProbe
    {
        public enum Reply { Ok, TooBig, Timeout, Unreachable, Error }
        public sealed class Step { public int Payload; public int Mtu => Payload + 28; public Reply Reply; public int Tries; public double Ms = -1; }
        public sealed class Result
        {
            public string Target = ""; public bool Reachable; public int Mtu = -1; public int MaxTested; public bool HitTop;
            public bool BlackHole; public List<Step> Steps = new(); public string Error = "";
            public int Mss4 => Mtu > 0 ? Mtu - 40 : -1; public int Mss6 => Mtu > 0 ? Mtu - 60 : -1;
            public DateTime At = DateTime.Now;
        }
        public const int Overhead = 28, MinPayload = 0;

        /// <summary>Ricerca binaria della dimensione massima che passa con DF. probe(dati) restituisce l'esito di una prova.</summary>
        public static async Task<Result> SearchAsync(string target, int maxMtu, Func<int, CancellationToken, Task<(Reply r, double ms)>> probe, int tries, Action<int, int, string>? progress, CancellationToken ct)
        {
            var res = new Result { Target = target, MaxTested = maxMtu };
            int hi = Math.Max(MinPayload, maxMtu - Overhead), lo = MinPayload;
            int steps = (int)Math.Ceiling(Math.Log2(Math.Max(2, hi - lo + 1))) + 2, done = 0;
            async Task<Step> Try(int payload)
            {
                var s = new Step { Payload = payload, Reply = Reply.Timeout }; var any = new List<Reply>(); bool decided = false;
                for (int t = 0; t < Math.Max(1, tries) && !ct.IsCancellationRequested; t++)
                {
                    s.Tries++; var (r, ms) = await probe(payload, ct);
                    any.Add(r); if (r == Reply.Ok) { s.Reply = Reply.Ok; s.Ms = ms; decided = true; break; }
                    if (r == Reply.TooBig) { s.Reply = Reply.TooBig; decided = true; break; } // risposta esplicita: inutile ritentare
                }
                if (!decided) s.Reply = any.Contains(Reply.Unreachable) ? Reply.Unreachable : any.Contains(Reply.Error) ? Reply.Error : Reply.Timeout;
                res.Steps.Add(s); done++; progress?.Invoke(Math.Min(done, steps), steps, $"{s.Mtu} byte: {Text(s.Reply)}");
                return s;
            }
            var first = await Try(lo);
            if (first.Reply != Reply.Ok) { res.Reachable = false; res.Error = "la destinazione non risponde al ping nemmeno con pacchetti piccoli (" + Text(first.Reply) + ")"; return res; }
            res.Reachable = true;
            var top = await Try(hi);
            if (top.Reply == Reply.Ok) { res.Mtu = hi + Overhead; res.HitTop = true; return res; }
            bool timeouts = top.Reply == Reply.Timeout;
            while (hi - lo > 1 && !ct.IsCancellationRequested)
            {
                int mid = lo + (hi - lo) / 2; var s = await Try(mid);
                if (s.Reply == Reply.Ok) lo = mid; else { hi = mid; if (s.Reply == Reply.Timeout) timeouts = true; }
            }
            res.Mtu = lo + Overhead;
            // nessun «troppo grande» esplicito, solo pacchetti grandi persi: ICMP «frammentazione necessaria» bloccato (black hole)
            res.BlackHole = timeouts && !res.Steps.Any(x => x.Reply == Reply.TooBig);
            steps = done; progress?.Invoke(done, done, "fatto");
            return res;
        }

        public static string Text(Reply r) => r switch { Reply.Ok => "passa", Reply.TooBig => "troppo grande (serve frammentare)", Reply.Timeout => "nessuna risposta", Reply.Unreachable => "destinazione non raggiungibile", _ => "errore" };

        /// <summary>Interpretazione del valore trovato (casi tipici).</summary>
        public static string Explain(Result r)
        {
            if (!r.Reachable) return "Prova non possibile: " + r.Error + ". Provare un'altra destinazione (gateway o 1.1.1.1) o verificare che l'ICMP non sia bloccato.";
            if (r.HitTop) return $"Passano pacchetti fino a {r.Mtu} byte (massimo provato): il percorso non riduce l'MTU.";
            var m = r.Mtu; string kind =
                m >= 1500 ? "Ethernet standard: nessuna riduzione." :
                m == 1492 ? "tipico di PPPoE (FTTC/FTTH con PPPoE: 8 byte di intestazione)." :
                m == 1480 ? "tipico di un tunnel GRE/6in4 o di PPPoE con VLAN su alcuni apparati." :
                m == 1420 || m == 1440 ? "tipico di WireGuard (1420 con trasporto IPv6, 1440 con IPv4)." :
                m > 1440 && m <= 1476 ? "riduzione moderata: PPPoE + VLAN, L2TP o tunnel con poca intestazione." :
                m >= 1360 && m < 1440 ? "tipico di VPN IPsec / OpenVPN o di più tunnel sovrapposti." :
                m >= 1280 ? "molto ridotto: VPN annidate o tunnel mobili; 1280 è il minimo IPv6." :
                "anomalo (sotto 1280): verificare apparati e tunnel lungo il percorso.";
            var s = $"MTU del percorso {m} byte → MSS TCP consigliato {r.Mss4} (IPv4) / {r.Mss6} (IPv6). {kind}";
            if (m < 1500) s += $" Sul router/firewall: «MSS clamping» a {r.Mss4} sulla WAN o sulla VPN, oppure MTU dell'interfaccia a {m}.";
            if (r.BlackHole) s += " ATTENZIONE: i pacchetti grandi spariscono senza risposta «frammentazione necessaria» (ICMP bloccato lungo il percorso): è un «black hole» PMTUD, tipico di siti che si aprono a metà o di VPN che si bloccano.";
            return s;
        }

        /// <summary>Prova reale: ping con DF e dati della dimensione indicata.</summary>
        public static Func<int, CancellationToken, Task<(Reply, double)>> PingProbe(IPAddress target, int timeoutMs = 1500) => async (payload, ct) =>
        {
            try
            {
                using var p = new Ping(); var buf = new byte[payload]; for (int i = 0; i < payload; i++) buf[i] = (byte)('a' + i % 23);
                var r = await p.SendPingAsync(target, timeoutMs, buf, new PingOptions(64, true));
                return r.Status switch
                {
                    IPStatus.Success => (Reply.Ok, (double)r.RoundtripTime),
                    IPStatus.PacketTooBig => (Reply.TooBig, -1),
                    IPStatus.TimedOut => (Reply.Timeout, -1),
                    IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable or IPStatus.DestinationUnreachable => (Reply.Unreachable, -1),
                    _ => (Reply.Error, -1),
                };
            }
            catch (PingException ex) when ((ex.InnerException as System.Net.Sockets.SocketException)?.SocketErrorCode == System.Net.Sockets.SocketError.MessageSize) { return (Reply.TooBig, -1); }
            catch { return (Reply.Error, -1); }
        };
    }
}
