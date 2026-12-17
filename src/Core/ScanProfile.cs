// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Profilo di scansione (Rapida, Approfondita o preset dell'utente). Nessun segreto: la community SNMP, se l'utente la salva,
    /// va nell'archivio credenziali con il nome <see cref="CredentialName"/>, mai nel JSON.
    /// </summary>
    [DataContract]
    public sealed class ScanProfile
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this); // campi assenti nei dati delle versioni precedenti
        [DataMember(Order = 1)] public string Name { get; set; } = "";
        [DataMember(Order = 2)] public bool Deep { get; set; }
        [DataMember(Order = 3)] public string Ports { get; set; } = "";
        [DataMember(Order = 4)] public int PingTimeoutMs { get; set; } = 500;
        [DataMember(Order = 5)] public int ConnectTimeoutMs { get; set; } = 400;
        /// <summary>Host analizzati in parallelo.</summary>
        [DataMember(Order = 6)] public int Parallel { get; set; } = 128;
        /// <summary>Porte in parallelo per host.</summary>
        [DataMember(Order = 7)] public int PortParallel { get; set; } = 16;
        /// <summary>Ritentativi per ping e porte senza risposta (0 = nessuno).</summary>
        [DataMember(Order = 8)] public int Retries { get; set; }
        /// <summary>Ritmo massimo: nuovi pacchetti/connessioni al secondo su tutta la scansione (protegge le reti dei clienti).</summary>
        [DataMember(Order = 9)] public int RatePerSecond { get; set; } = 500;
        [DataMember(Order = 10)] public bool Dns { get; set; } = true;
        [DataMember(Order = 11)] public bool NetBios { get; set; } = true;
        [DataMember(Order = 12)] public bool Mdns { get; set; }
        [DataMember(Order = 13)] public bool Ssdp { get; set; }
        /// <summary>alpha14 (Mappa di rete): ascolto mDNS/SSDP anche senza scansione approfondita, per i nomi. Non salvato nei preset.</summary>
        public bool MulticastNames { get; set; }
        [DataMember(Order = 14)] public bool Banners { get; set; }
        [DataMember(Order = 15)] public bool HttpTitle { get; set; }
        [DataMember(Order = 16)] public bool TlsCert { get; set; }
        [DataMember(Order = 17)] public bool Snmp { get; set; }
        [DataMember(Order = 18)] public bool Builtin { get; set; }

        public string CredentialName => "preset-snmp:" + Name;
        public override string ToString() => Name;

        public const string QuickPorts = "22,23,80,443,445,3389,8080,8291,8443,8000,8081,4443,10443,7547";

        public static ScanProfile Quick() => new ScanProfile
        {
            Name = "Rapida", Builtin = true, Deep = false, Ports = QuickPorts, PingTimeoutMs = 400, ConnectTimeoutMs = 300,
            Parallel = 256, PortParallel = 8, Retries = 0, RatePerSecond = 1000, Dns = true, NetBios = true,
        };

        /// <summary>
        /// "Lampo": solo rilevamento (ping + tabella ARP + controllo TCP di riserva fuori subnet), produttore dal MAC e nome DNS
        /// con attesa breve; niente porte né NetBIOS. Per sapere in pochi secondi chi c'è in rete.
        /// </summary>
        public static ScanProfile Lampo() => new ScanProfile
        {
            Name = "Lampo", Builtin = true, Deep = false, Ports = "", PingTimeoutMs = 300, ConnectTimeoutMs = 250,
            Parallel = 256, PortParallel = 8, Retries = 0, RatePerSecond = 1000, Dns = true, NetBios = false,
        };

        /// <summary>Solo rilevamento: nessuna porta, niente NetBIOS (profilo Lampo o preset equivalenti).</summary>
        public bool DiscoveryOnly => !Deep && (Ports ?? "").Trim().Length == 0 && !NetBios;

        /// <summary>Attesa massima del DNS inverso per host (in parallelo al resto, non allunga il rilevamento).</summary>
        public int DnsTimeoutMs => DiscoveryOnly ? 800 : 1500;

        /// <summary>alpha14: rilevamento per la Mappa di rete: ping + ARP + produttore (OUI) + DNS inverso, NetBIOS e mDNS per i nomi.</summary>
        public static ScanProfile MapDiscovery() => new ScanProfile
        {
            Name = "Mappa di rete", Builtin = true, Deep = false, Ports = "", PingTimeoutMs = 400, ConnectTimeoutMs = 250,
            Parallel = 256, PortParallel = 8, Retries = 1, RatePerSecond = 1000, Dns = true, NetBios = true, Mdns = true, Ssdp = false, MulticastNames = true,
        };

        public static ScanProfile DeepScan() => new ScanProfile
        {
            Name = "Approfondita", Builtin = true, Deep = true, Ports = PortCatalog.Extended, PingTimeoutMs = 1000, ConnectTimeoutMs = 800,
            Parallel = 48, PortParallel = 32, Retries = 1, RatePerSecond = 300, Dns = true, NetBios = true, Mdns = true, Ssdp = true,
            Banners = true, HttpTitle = true, TlsCert = true, Snmp = true,
        };

        public ScanProfile Clone() { var c = (ScanProfile)MemberwiseClone(); c.Builtin = false; return c; }

        public List<string> Validate()
        {
            Name ??= ""; Ports ??= "";
            var e = new List<string>();
            if (Name.Trim().Length == 0) e.Add("Nome del profilo mancante.");
            try { if (Ports.Trim().Length > 0) IpRange.ExpandPorts(Ports); } catch (Exception ex) { e.Add("Porte: " + ex.Message); }
            if (PingTimeoutMs < 50 || PingTimeoutMs > 10000) e.Add("Timeout ping fuori intervallo (50-10000 ms).");
            if (ConnectTimeoutMs < 50 || ConnectTimeoutMs > 10000) e.Add("Timeout porte fuori intervallo (50-10000 ms).");
            if (Parallel < 1 || Parallel > 1024) e.Add("Host in parallelo fuori intervallo (1-1024).");
            if (PortParallel < 1 || PortParallel > 256) e.Add("Porte in parallelo fuori intervallo (1-256).");
            if (Retries < 0 || Retries > 5) e.Add("Ritentativi fuori intervallo (0-5).");
            if (RatePerSecond < 10 || RatePerSecond > 20000) e.Add("Ritmo fuori intervallo (10-20000 pacchetti/s).");
            return e;
        }

        public string Describe(int portCount) =>
            $"{(Deep ? "approfondita" : DiscoveryOnly ? "lampo (solo rilevamento)" : "rapida")}, {portCount} porte, timeout {PingTimeoutMs}/{ConnectTimeoutMs} ms, {Parallel} host in parallelo, " +
            $"{Retries} ritentativi, max {RatePerSecond} pacchetti/s" +
            (Deep ? ", banner" + (HttpTitle ? ", titolo HTTP" : "") + (TlsCert ? ", certificati TLS" : "") + (Snmp ? ", SNMP" : "") + (Mdns ? ", mDNS" : "") + (Ssdp ? ", SSDP" : "") : "") +
            (NetBios ? ", NetBIOS" : "");
    }

    /// <summary>Stima indicativa della durata, prima e durante la scansione.</summary>
    public static class ScanEstimate
    {
        /// <summary>Quota di host attivi ipotizzata prima di scansionare (LAN tipiche: 10-40%).</summary>
        public const double AssumedAlive = 0.25;

        public static TimeSpan Before(ScanProfile p, int hosts, int ports, double alive = AssumedAlive)
        {
            if (hosts <= 0) return TimeSpan.Zero;
            double a = Math.Max(0, Math.Min(1, alive));
            double aliveHosts = Math.Max(1, hosts * a);
            int attempts = 1 + p.Retries;
            // Ping: gli host spenti consumano l'intero timeout a ogni tentativo; quelli accesi rispondono subito.
            double ping = Math.Ceiling(hosts / (double)p.Parallel) * p.PingTimeoutMs * (1 - a) * attempts / 1000.0 + 0.05 * Math.Ceiling(hosts / (double)p.Parallel);
            // Porte: su LAN le chiuse rispondono subito (RST), le filtrate consumano il timeout. Ipotesi prudente: metà filtrate.
            double perHostPorts = Math.Ceiling(ports / (double)p.PortParallel) * p.ConnectTimeoutMs * 0.5 * (1 + 0.5 * p.Retries) / 1000.0;
            // Dalla 0.1.0-alpha8 la seconda fase (porte, NetBIOS, SNMP, DNS) parte appena un host è rilevato e procede in parallelo:
            // per host conta la più lenta tra porte ed extra, e il totale è il più lungo tra rilevamento e arricchimento.
            double extras = Math.Max(p.NetBios ? 0.3 : 0, p.Deep ? (p.HttpTitle || p.TlsCert ? 1.5 : 0) + (p.Snmp ? 1.0 : 0) : 0);
            double enrichT = Math.Ceiling(aliveHosts / p.Parallel) * Math.Max(perHostPorts, extras);
            double listen = p.Deep && (p.Mdns || p.Ssdp) ? 3.5 : 0;
            double probes = hosts * attempts + aliveHosts * ports * (1 + 0.5 * p.Retries);
            double byRate = probes / Math.Max(1, p.RatePerSecond);
            return TimeSpan.FromSeconds(Math.Max(byRate, Math.Max(ping, enrichT) + 0.1) + listen);
        }

        /// <summary>Tempo restante dal ritmo osservato: (trascorso / completati) * mancanti.</summary>
        public static TimeSpan Remaining(TimeSpan elapsed, int done, int total)
        {
            if (done <= 0 || total <= done) return TimeSpan.Zero;
            return TimeSpan.FromSeconds(elapsed.TotalSeconds / done * (total - done));
        }

        public static string Format(TimeSpan t) =>
            t.TotalSeconds < 1 ? "<1 s" : t.TotalSeconds < 60 ? $"{Math.Ceiling(t.TotalSeconds):0} s" :
            t.TotalMinutes < 60 ? $"{(int)t.TotalMinutes} min {t.Seconds:00} s" : $"{(int)t.TotalHours} h {t.Minutes:00} min";
    }

    /// <summary>Limitatore di ritmo a "secchiello di gettoni": al massimo <c>rate</c> operazioni al secondo, piccola raffica iniziale.</summary>
    public sealed class RateLimiter
    {
        private readonly object _lock = new object();
        private readonly double _rate, _burst;
        private double _tokens;
        private long _last;
        private readonly System.Diagnostics.Stopwatch _sw = System.Diagnostics.Stopwatch.StartNew();
        public long Count;

        public RateLimiter(int ratePerSecond, int burst = 0)
        {
            _rate = Math.Max(1, ratePerSecond);
            _burst = burst > 0 ? burst : Math.Max(1, Math.Min(_rate / 10, 50));
            _tokens = _burst; _last = 0;
        }

        public async Task WaitAsync(CancellationToken ct)
        {
            while (true)
            {
                int waitMs;
                lock (_lock)
                {
                    var now = _sw.ElapsedTicks;
                    _tokens = Math.Min(_burst, _tokens + (now - _last) / (double)System.Diagnostics.Stopwatch.Frequency * _rate);
                    _last = now;
                    if (_tokens >= 1) { _tokens -= 1; Count++; return; }
                    waitMs = (int)Math.Ceiling((1 - _tokens) / _rate * 1000);
                }
                await Task.Delay(Math.Max(1, waitMs), ct).ConfigureAwait(false);
            }
        }
    }
}
