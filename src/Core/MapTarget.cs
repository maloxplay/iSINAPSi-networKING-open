// SPDX-License-Identifier: GPL-3.0-only
using System;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// alpha16: rete da rilevare nella mappa. Di base la subnet della scheda (prefisso &lt; /22 ridotto a /24, al massimo 1024 indirizzi);
    /// con una subnet manuale in notazione CIDR (o IP + maschera) si rileva quella, utile quando scheda e gateway stanno su reti diverse.
    /// </summary>
    public static class MapTarget
    {
        public const int MinPrefix = 22;

        public static (Ipv4Subnet? net, string error, string hint) Resolve(uint nicIp, uint nicMask, uint gateway, string? manual)
        {
            var m = (manual ?? "").Trim();
            string hint = "";
            if (gateway != 0 && nicMask != 0 && (gateway & nicMask) != (nicIp & nicMask))
                hint = $"Il gateway {Ipv4Subnet.ToIp(gateway)} è fuori dalla subnet della scheda: indicare la rete da rilevare in «Subnet manuale» (es. {Ipv4Subnet.ToIp(gateway & 0xFFFFFF00)}/24).";
            if (m.Length > 0)
            {
                if (!Ipv4Subnet.TryParse(m.Contains('/') || m.Contains(' ') ? m : m + "/24", out var s, out var err)) return (null, "Subnet manuale non valida: " + err, hint);
                if (s!.Prefix < MinPrefix) return (null, $"Subnet manuale troppo grande ({s.TotalAddresses} indirizzi): al massimo /{MinPrefix} (1024 indirizzi).", hint);
                return (new Ipv4Subnet(s.Network, s.Prefix), "", "");
            }
            if (nicIp == 0 || nicMask == 0) return (null, "Nessuna scheda valida: indicare una subnet manuale.", hint);
            Ipv4Subnet.TryMaskToPrefix(nicMask, out var prefix); if (prefix < MinPrefix) prefix = 24;
            return (new Ipv4Subnet(nicIp, prefix), "", hint);
        }
    }
}
