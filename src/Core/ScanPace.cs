// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;

namespace ISinapsiNetworking.Core
{
    /// <summary>16.11 · idea 0: preset di ritmo (Prudente/Normale/Aggressivo), rallentamento automatico per host che scarta le connessioni
    /// (sempre sul gateway) e ritentativo finale con timeout lungo delle porte senza risposta. Solo Approfondita per il ritentativo; niente Npcap né admin.</summary>
    public static class ScanPace
    {
        public static readonly string[] Names = { "Prudente", "Normale", "Aggressivo" };
        public const int Prudente = 0, Normale = 1, Aggressivo = 2;

        public static void Apply(ScanProfile p, int pace)
        {
            if (pace == Prudente)
            {
                p.RatePerSecond = Math.Min(p.RatePerSecond, 100); p.PortParallel = Math.Min(p.PortParallel, 8); p.Parallel = Math.Min(p.Parallel, 32);
                p.ConnectTimeoutMs = Math.Max(p.ConnectTimeoutMs, 1500); p.PingTimeoutMs = Math.Max(p.PingTimeoutMs, 1000);
            }
            else if (pace == Aggressivo)
            {
                p.RatePerSecond = Math.Min(p.RatePerSecond * 2, 5000); p.PortParallel = Math.Min(p.PortParallel * 2, 64); p.Parallel = Math.Min(p.Parallel * 2, 256);
            }
        }

        /// <summary>Host lento: sul gateway sempre; altrove quando, dopo almeno 24 sonde, oltre il 70% scade pur avendo l'host risposto (aperta o RST) almeno una volta.</summary>
        public static bool ShouldSlow(bool gateway, int probes, int timeouts, int answered) => gateway || (probes >= 24 && answered > 0 && timeouts * 10 >= probes * 7);

        public const int SlowParallel = 4, SlowDelayMs = 20, RetryParallel = 4, RetryDelayMs = 25;
        public static int RetryTimeoutMs(int connectTimeoutMs) => Math.Max(2000, connectTimeoutMs * 5 / 2);

        /// <summary>Porte da ritentare a fine host: solo Approfondita; sul gateway sempre (max 128), altrove solo se l'host ha risposto su TCP (max 48). Prima le porte di servizi noti.</summary>
        public static List<int> RetryPorts(IEnumerable<int> timedOut, bool deep, bool gateway, bool answered, ISet<int> priority)
        {
            if (!deep || (!gateway && !answered)) return new List<int>();
            int cap = gateway ? 128 : 48;
            return timedOut.Distinct().OrderBy(p => priority.Contains(p) ? 0 : 1).ThenBy(p => p).Take(cap).ToList();
        }
    }
}
