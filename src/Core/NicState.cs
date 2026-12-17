// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ISinapsiNetworking.Core
{
    /// <summary>Stato riassuntivo di una scheda, mostrato con simbolo + testo (mai solo con il colore).</summary>
    public enum NicLinkState { Active, NoInternet, Apipa, NoIp, Unplugged, Disabled, NotPresent, Unknown }

    /// <summary>
    /// Una scheda come la descrive <c>Get-NetAdapter</c> (letta da WMI, classe MSFT_NetAdapter) più <c>IPv4Connectivity</c> del profilo di rete.
    /// Valori documentati: Status "Up" / "Disconnected" / "Disabled" / "Not Present"; AdminStatus "Up" / "Down";
    /// MediaConnectionState "Connected" / "Disconnected" / "Unknown"; IPv4Connectivity (NetConnectivityLevel)
    /// "Disconnected" / "NoTraffic" / "Subnet" / "LocalNetwork" / "Internet".
    /// </summary>
    public sealed class NicAdapterState
    {
        public string Name = "", Description = "", Status = "", Media = "", Admin = "", Mac = "", LinkSpeed = "", Connectivity = "";
        public int IfIndex;
        public bool? AdminEnabled => Admin.Equals("Up", StringComparison.OrdinalIgnoreCase) ? true : Admin.Equals("Down", StringComparison.OrdinalIgnoreCase) ? false
            : Status.Equals("Disabled", StringComparison.OrdinalIgnoreCase) ? false : (bool?)null;
        public bool? MediaConnected => Media.Equals("Connected", StringComparison.OrdinalIgnoreCase) ? true : Media.Equals("Disconnected", StringComparison.OrdinalIgnoreCase) ? false : (bool?)null;
    }

    public static class NicState
    {
        /// <summary>
        /// Una scheda letta da WMI/CIM (root\StandardCimv2, classe MSFT_NetAdapter, la stessa che usa Get-NetAdapter) più
        /// IPv4Connectivity di MSFT_NetConnectionProfile. Nessun processo esterno: niente PowerShell per leggere lo stato.
        /// Valori documentati: State 0 Unknown, 1 Present, 2 Started, 3 Disabled; MediaConnectState 0 Unknown, 1 Connected,
        /// 2 Disconnected; InterfaceAdminStatus 1 Up, 2 Down, 3 Testing; InterfaceOperationalStatus 1 Up, 2 Down, 3 Testing,
        /// 4 Unknown, 5 Dormant, 6 NotPresent, 7 LowerLayerDown; IPv4Connectivity 0 Disconnected, 1 NoTraffic, 2 Subnet,
        /// 3 LocalNetwork, 4 Internet. Restituisce gli stessi testi di Get-NetAdapter (Status "Up"/"Disconnected"/"Disabled"/"Not Present").
        /// </summary>
        public static NicAdapterState? FromCim(string? name, string? description, uint? state, uint? media, uint? admin, uint? oper, string? permanentMac, ulong? speedBps, uint? ifIndex, uint? ipv4Connectivity)
        {
            var n = (name ?? "").Trim();
            if (n.Length == 0) return null;
            string status = state == 3 ? "Disabled" : oper == 6 ? "Not Present" : oper == 1 ? "Up" : media == 2 || oper == 2 || oper == 7 ? "Disconnected" : oper == 5 ? "Dormant" : "";
            var mac = new string((permanentMac ?? "").Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
            if (mac.Length == 12) mac = string.Join(":", Enumerable.Range(0, 6).Select(i => mac.Substring(i * 2, 2))); else mac = "";
            return new NicAdapterState
            {
                Name = n, Description = (description ?? "").Trim(), Status = status,
                Media = media == 1 ? "Connected" : media == 2 ? "Disconnected" : "Unknown",
                Admin = admin == 1 ? "Up" : admin == 2 ? "Down" : "",
                Mac = mac, LinkSpeed = FormatSpeed(speedBps), IfIndex = (int)(ifIndex ?? 0),
                Connectivity = ipv4Connectivity switch { 0 => "Disconnected", 1 => "NoTraffic", 2 => "Subnet", 3 => "LocalNetwork", 4 => "Internet", _ => "" },
            };
        }

        public static string FormatSpeed(ulong? bps)
        {
            if (bps == null || bps == 0 || bps == ulong.MaxValue) return "0 bps";
            var v = (double)bps.Value;
            return v >= 1e9 ? (v / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps" : v >= 1e6 ? (v / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + " Mbps" : (v / 1e3).ToString("0.#", CultureInfo.InvariantCulture) + " Kbps";
        }

        /// <summary>alpha15: un gateway è valido per una scheda solo se è raggiungibile direttamente, cioè dentro una delle sue sottoreti IPv4.
        /// Un «gateway» fuori dalla sottorete (tipico delle schede virtuali come ZeroTier, che riportano il next-hop di una rotta gestita) non è il
        /// gateway predefinito della scheda e non va mostrato né validato come tale.</summary>
        public static bool GatewayInSubnets(uint gw, IEnumerable<(uint ip, int prefix)> addrs)
        {
            if (gw == 0) return false;
            foreach (var (ip, prefix) in addrs)
            {
                if (prefix <= 0 || prefix > 32 || ip == 0) continue;
                uint m = Ipv4Subnet.PrefixToMask(prefix);
                if ((gw & m) == (ip & m)) return true;
            }
            return false;
        }
        public static bool IsApipa(uint ip) => (ip & 0xFFFF0000u) == 0xA9FE0000u; // 169.254.0.0/16 (RFC 3927)

        /// <summary>
        /// Stato da mostrare. adminEnabled/mediaConnected/connectivity vengono da Get-NetAdapter (null se non disponibili),
        /// operUp e ipv4 da System.Net.NetworkInformation.
        /// </summary>
        public static NicLinkState Classify(bool? adminEnabled, string? status, bool? mediaConnected, bool operUp, IEnumerable<uint> ipv4, string? connectivity)
        {
            status ??= "";
            if (adminEnabled == false || status.Equals("Disabled", StringComparison.OrdinalIgnoreCase)) return NicLinkState.Disabled;
            if (status.Equals("Not Present", StringComparison.OrdinalIgnoreCase)) return NicLinkState.NotPresent;
            if (mediaConnected == false || (!operUp && (status.Length == 0 || status.Equals("Disconnected", StringComparison.OrdinalIgnoreCase)))) return NicLinkState.Unplugged;
            if (!operUp && !status.Equals("Up", StringComparison.OrdinalIgnoreCase)) return NicLinkState.Unknown;
            var ips = (ipv4 ?? Array.Empty<uint>()).Where(i => i != 0).ToList();
            if (ips.Count == 0) return NicLinkState.NoIp;
            if (ips.All(IsApipa)) return NicLinkState.Apipa;
            var c = connectivity ?? "";
            if (c.Equals("LocalNetwork", StringComparison.OrdinalIgnoreCase) || c.Equals("Subnet", StringComparison.OrdinalIgnoreCase) || c.Equals("NoTraffic", StringComparison.OrdinalIgnoreCase))
                return NicLinkState.NoInternet;
            return NicLinkState.Active; // "Internet" oppure non determinabile
        }

        /// <summary>Simbolo, testo e colore del testo (contrasto AA verificato nei test su sfondo scuro, anche con riga attenuata).</summary>
        public static (string symbol, string text, string color) Badge(NicLinkState s) => s switch
        {
            NicLinkState.Active => ("●", "Attiva", "#B0FF00"),
            NicLinkState.NoInternet => ("◐", "Connessa senza Internet", "#FBBF24"),
            NicLinkState.Apipa => ("⚠", "Nessun IP (APIPA)", "#FBBF24"),
            NicLinkState.NoIp => ("⚠", "Nessun IP", "#FBBF24"),
            NicLinkState.Unplugged => ("⚠", "Cavo scollegato", "#FBBF24"),
            NicLinkState.Disabled => ("○", "Disattivata", "#D1D5DB"),
            NicLinkState.NotPresent => ("○", "Non presente", "#D1D5DB"),
            _ => ("?", "Stato sconosciuto", "#D1D5DB"),
        };

        public static string Label(NicLinkState s) { var b = Badge(s); return b.symbol + " " + b.text; }

        /// <summary>Spiegazione breve per il pannello (tooltip / riga sotto il titolo).</summary>
        public static string Hint(NicLinkState s) => s switch
        {
            NicLinkState.Active => "La scheda è attiva e ha un indirizzo IPv4.",
            NicLinkState.NoInternet => "Connessa alla rete locale ma Windows non rileva l'accesso a Internet (NCSI).",
            NicLinkState.Apipa => "Solo indirizzo 169.254.x.x (APIPA): nessuna risposta dal server DHCP.",
            NicLinkState.NoIp => "Collegata ma senza indirizzo IPv4.",
            NicLinkState.Unplugged => "Nessun collegamento fisico (cavo scollegato o \"media disconnected\").",
            NicLinkState.Disabled => "Scheda disattivata in Windows: i campi sono in sola lettura finché non la riattivi.",
            NicLinkState.NotPresent => "Il dispositivo non è presente (es. adattatore USB scollegato).",
            _ => "Stato non determinabile.",
        };

        /// <summary>Le schede disattivate o assenti non si configurano: si possono solo riattivare.</summary>
        public static bool IsReadOnly(NicLinkState s) => s == NicLinkState.Disabled || s == NicLinkState.NotPresent;
        public static bool IsDimmed(NicLinkState s) => IsReadOnly(s);

        /// <summary>Comando documentato (netsh interface set interface) per attivare o disattivare la scheda.</summary>
        public static string AdminCommand(string nic, bool enable)
        {
            if (!NicProfile.IsSafeInterfaceName(nic)) throw new ArgumentException("Nome della scheda non utilizzabile in sicurezza in uno script.");
            return $"netsh interface set interface name=\"{nic}\" admin={(enable ? "enabled" : "disabled")}";
        }

        /// <summary>Porte locali di accesso remoto: una connessione entrante stabilita su un IP della scheda indica la sessione corrente.</summary>
        public static readonly int[] RemoteSessionPorts = { 3389, 5900, 22, 5985, 5986 };

        /// <summary>
        /// Motivi per cui la scheda è "in uso": gateway predefinito oppure una sessione remota entrante (RDP, VNC, SSH, WinRM)
        /// arrivata su uno dei suoi indirizzi. Lista vuota = nessun motivo noto.
        /// </summary>
        public static List<string> InUseReasons(bool hasDefaultGateway, IEnumerable<uint> nicIps, IEnumerable<(uint local, int localPort, uint remote)> established, bool remoteSession = false)
        {
            var r = new List<string>();
            if (hasDefaultGateway) r.Add("ha il gateway predefinito: disattivandola si perde l'accesso a Internet e alle reti remote");
            var ips = new HashSet<uint>(nicIps ?? Array.Empty<uint>());
            foreach (var (local, port, remote) in established ?? Array.Empty<(uint, int, uint)>())
            {
                if (!ips.Contains(local) || !RemoteSessionPorts.Contains(port)) continue;
                var name = port switch { 3389 => "Desktop remoto (RDP)", 5900 => "VNC", 22 => "SSH", _ => "WinRM" };
                var t = $"sessione {name} entrante da {Ipv4Subnet.ToIp(remote)}: disattivandola la sessione corrente cade";
                if (!r.Contains(t)) r.Add(t);
            }
            if (remoteSession && r.Count > 0 && !r.Any(x => x.StartsWith("sessione"))) r.Add("questo programma è in esecuzione in una sessione remota");
            return r;
        }

        public static string ChangeMessage(string nic, NicLinkState from, NicLinkState to) => $"Scheda \"{nic}\": {Label(from)} → {Label(to)}";

        // --- contrasto WCAG 2.x (per i test AA: 4,5:1 testo normale)
        public static (double r, double g, double b) ParseHex(string hex)
        {
            var h = hex.TrimStart('#');
            return (Convert.ToInt32(h.Substring(0, 2), 16) / 255.0, Convert.ToInt32(h.Substring(2, 2), 16) / 255.0, Convert.ToInt32(h.Substring(4, 2), 16) / 255.0);
        }

        public static double Luminance((double r, double g, double b) c)
        {
            static double L(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 0.2126 * L(c.r) + 0.7152 * L(c.g) + 0.0722 * L(c.b);
        }

        public static double Contrast(string fg, string bg) => Contrast(ParseHex(fg), ParseHex(bg));
        public static double Contrast((double r, double g, double b) fg, (double r, double g, double b) bg)
        {
            double a = Luminance(fg), b = Luminance(bg);
            return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
        }

        /// <summary>Colore risultante di fg con opacità alpha sopra bg (riga attenuata).</summary>
        public static (double r, double g, double b) Blend(string fg, string bg, double alpha)
        {
            var f = ParseHex(fg); var b = ParseHex(bg);
            return (f.r * alpha + b.r * (1 - alpha), f.g * alpha + b.g * (1 - alpha), f.b * alpha + b.b * (1 - alpha));
        }

        /// <summary>Opacità delle righe delle schede disattivate.</summary>
        public const double DimOpacity = 0.7;
    }
}
