// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;

namespace ISinapsiNetworking.Core
{
    /// <summary>16.11 · idee 1 e 3: sorveglianza dopo la scansione («Resta in ascolto») e conflitti di IP.
    /// Confronta ogni lettura della tabella ARP (e i ping leggeri sugli IP liberi) con quanto già visto: segnala i nuovi dispositivi
    /// e gli IP che cambiano MAC (possibile conflitto: due apparati con lo stesso IP). Nessuna sonda raw, nessun Npcap.</summary>
    public sealed class ArpWatch
    {
        public sealed class Event
        {
            public DateTime At; public uint Ip; public string Mac = "", OldMac = ""; public string Kind = "";   // "nuovo" | "conflitto"
            public string Text => Kind == "conflitto"
                ? $"{At:HH:mm:ss} ⚠ possibile conflitto IP: {Ipv4Subnet.ToIp(Ip)} prima {OldMac}, ora {Mac}"
                : $"{At:HH:mm:ss} ● nuovo dispositivo {Ipv4Subnet.ToIp(Ip)}" + (Mac.Length > 0 ? " " + Mac : "");
        }
        private readonly Dictionary<uint, string> _mac = new Dictionary<uint, string>();
        private readonly HashSet<uint> _seen = new HashSet<uint>();
        private readonly Dictionary<uint, HashSet<string>> _history = new Dictionary<uint, HashSet<string>>();
        public Func<uint, bool> InScope = _ => true;
        public IReadOnlyCollection<uint> Seen => _seen;

        public static string NormMac(string m) => (m ?? "").Trim().Replace(':', '-').ToUpperInvariant();
        static bool Usable(string m) => m.Length >= 11 && m != "00-00-00-00-00-00" && m != "FF-FF-FF-FF-FF-FF";

        /// <summary>Base di partenza (dispositivi della scansione): nessun evento.</summary>
        public void Seed(uint ip, string mac)
        {
            _seen.Add(ip); var m = NormMac(mac);
            if (Usable(m)) { _mac[ip] = m; Hist(ip).Add(m); }
        }
        HashSet<string> Hist(uint ip) { if (!_history.TryGetValue(ip, out var h)) _history[ip] = h = new HashSet<string>(); return h; }

        /// <summary>IP visti con più MAC diversi dall'inizio della sorveglianza.</summary>
        public List<(uint ip, List<string> macs)> Conflicts() => _history.Where(kv => kv.Value.Count > 1).Select(kv => (kv.Key, kv.Value.ToList())).OrderBy(x => x.Key).ToList();

        public List<Event> Update(IReadOnlyDictionary<uint, string>? arp, IEnumerable<uint>? pingOk, DateTime now)
        {
            var ev = new List<Event>();
            if (arp != null)
                foreach (var kv in arp.OrderBy(k => k.Key))
                {
                    if (!InScope(kv.Key)) continue;
                    var m = NormMac(kv.Value); if (!Usable(m)) continue;
                    if (!_seen.Contains(kv.Key)) { _seen.Add(kv.Key); _mac[kv.Key] = m; Hist(kv.Key).Add(m); ev.Add(new Event { At = now, Ip = kv.Key, Mac = m, Kind = "nuovo" }); continue; }
                    if (_mac.TryGetValue(kv.Key, out var old) && old != m) { ev.Add(new Event { At = now, Ip = kv.Key, Mac = m, OldMac = old, Kind = "conflitto" }); }
                    _mac[kv.Key] = m; Hist(kv.Key).Add(m);
                }
            if (pingOk != null)
                foreach (var ip in pingOk.Distinct().OrderBy(x => x))
                    if (InScope(ip) && _seen.Add(ip)) ev.Add(new Event { At = now, Ip = ip, Mac = arp != null && arp.TryGetValue(ip, out var mm) ? NormMac(mm) : "", Kind = "nuovo" });
            return ev;
        }

        /// <summary>Prossimo gruppo di IP liberi da pingare (a rotazione): <paramref name="max"/> per giro.</summary>
        public List<uint> NextPingBatch(IList<uint> targets, ref int cursor, int max)
        {
            var list = new List<uint>(); if (targets.Count == 0) return list;
            for (int n = 0; n < targets.Count && list.Count < max; n++)
            {
                var ip = targets[cursor % targets.Count]; cursor = (cursor + 1) % targets.Count;
                if (!_seen.Contains(ip)) list.Add(ip);
            }
            return list;
        }
    }
}
