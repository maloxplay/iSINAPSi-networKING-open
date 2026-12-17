// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ISinapsiNetworking.Net
{
    /// <summary>Lettura delle uscite di sistema per lo stato del link (testabili senza la scheda): macOS «ifconfig», Linux sysfs.</summary>
    public static class LinkParsers
    {
        /// <summary>macOS «ifconfig en0»: "media: autoselect (1000baseT &lt;full-duplex,flow-control&gt;)" e "status: active".</summary>
        public static (long speedMbps, string duplex, bool? active) ParseMacMedia(string? ifconfig)
        {
            long speed = 0; string duplex = ""; bool? active = null;
            if (string.IsNullOrEmpty(ifconfig)) return (0, "", null);
            var st = Regex.Match(ifconfig, @"^\s*status:\s*(\w+)", RegexOptions.Multiline);
            if (st.Success) active = st.Groups[1].Value == "active";
            var m = Regex.Match(ifconfig, @"^\s*media:\s*[^\r\n]*?\(?(\d+)(G?)base-?([A-Za-z0-9]+)\s*(?:<([^>]*)>)?", RegexOptions.Multiline);
            if (m.Success)
            {
                speed = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * (m.Groups[2].Value == "G" ? 1000 : 1);
                var opts = m.Groups[4].Value;
                duplex = opts.Contains("full-duplex") ? "full" : opts.Contains("half-duplex") ? "half" : "";
            }
            return (speed, duplex, active);
        }

        /// <summary>Linux /sys/class/net/X/speed ("1000", "-1" o vuoto se il link è giù).</summary>
        public static long ParseSysSpeed(string? s) => long.TryParse((s ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 && v < 1_000_000 ? v : 0;
        public static string ParseSysDuplex(string? s) { var t = (s ?? "").Trim().ToLowerInvariant(); return t == "full" || t == "half" ? t : ""; }

        /// <summary>macOS «networksetup -listallhardwareports»: dispositivi Wi-Fi (en0, en1...).</summary>
        public static HashSet<string> ParseMacWifiPorts(string? s)
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(s)) return r;
            foreach (Match m in Regex.Matches(s, @"Hardware Port:\s*(Wi-Fi|AirPort)[^\n]*\nDevice:\s*(\S+)")) r.Add(m.Groups[2].Value);
            return r;
        }
    }
}
