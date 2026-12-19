// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// 16.21 · Parser cross-platform per l'output degli strumenti Wi-Fi nativi di macOS
    /// (networksetup -listallhardwareports, system_profiler SPAirPortDataType -json, networksetup -getairportnetwork).
    /// Separato dall'esecuzione di processo così è testabile anche su Linux/Windows.
    /// </summary>
    public static class MacWifiParser
    {
        public sealed record MacWifiDevice(string HardwarePort, string Device, string Mac);

        public sealed class MacWifiScanResult
        {
            public List<WifiAp> Aps { get; } = new List<WifiAp>();
            public WifiConnection Connection { get; set; } = new WifiConnection { State = "non connessa" };
            public bool RedactedSsid { get; set; }
        }

        /// <summary>Estrae le interfacce Wi-Fi / AirPort da «networksetup -listallhardwareports».</summary>
        public static List<MacWifiDevice> ParseHardwarePorts(string? text)
        {
            var list = new List<MacWifiDevice>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            string port = "", dev = "", mac = "";
            void Flush()
            {
                if (dev.Length > 0 && (port.Contains("Wi-Fi", StringComparison.OrdinalIgnoreCase) || port.Contains("AirPort", StringComparison.OrdinalIgnoreCase)))
                    list.Add(new MacWifiDevice(port, dev, mac));
                port = ""; dev = ""; mac = "";
            }
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0) { Flush(); continue; }
                if (line.StartsWith("Hardware Port:", StringComparison.OrdinalIgnoreCase)) port = line.Substring(14).Trim();
                else if (line.StartsWith("Device:", StringComparison.OrdinalIgnoreCase)) dev = line.Substring(7).Trim();
                else if (line.StartsWith("Ethernet Address:", StringComparison.OrdinalIgnoreCase)) mac = line.Substring(17).Trim().ToUpperInvariant();
            }
            Flush();
            return list;
        }

        /// <summary>Estrae l'elenco dei profili salvati da «networksetup -listpreferredwirelessnetworks &lt;dev&gt;».</summary>
        public static List<string> ParsePreferredNetworks(string? text)
        {
            var r = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return r;
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var l = raw.Trim();
                if (l.Length == 0 || l.StartsWith("Preferred networks on ", StringComparison.OrdinalIgnoreCase)) continue;
                r.Add(l);
            }
            return r;
        }

        /// <summary>Estrae il nome della rete corrente da «networksetup -getairportnetwork &lt;dev&gt;».</summary>
        public static string ParseCurrentNetworkName(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var m = Regex.Match(text, @"Current Wi-Fi Network:\s*(.+)", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            var s = m.Groups[1].Value.Trim();
            return s.Equals("<redacted>", StringComparison.OrdinalIgnoreCase) ? "<redacted>" : s;
        }

        /// <summary>Converte un canale macOS tipo «36 (5GHz, 80MHz)» o «11 (2GHz, 20MHz)» in (canale, banda, larghezza MHz).</summary>
        public static (int channel, string band, int widthMHz) ParseChannelSpec(string? spec)
        {
            if (string.IsNullOrWhiteSpace(spec)) return (0, "2,4 GHz", 20);
            int ch = 0, w = 20;
            var mCh = Regex.Match(spec, @"^\s*(\d+)");
            if (mCh.Success) int.TryParse(mCh.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ch);
            var mW = Regex.Match(spec, @"(\d+)\s*MHz", RegexOptions.IgnoreCase);
            if (mW.Success) int.TryParse(mW.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out w);
            string band;
            if (spec.Contains("6GHz", StringComparison.OrdinalIgnoreCase) || spec.Contains("6 GHz", StringComparison.OrdinalIgnoreCase)) band = "6 GHz";
            else if (spec.Contains("5GHz", StringComparison.OrdinalIgnoreCase) || spec.Contains("5 GHz", StringComparison.OrdinalIgnoreCase) || ch > 14) band = "5 GHz";
            else band = "2,4 GHz";
            return (ch, band, w > 0 ? w : 20);
        }

        /// <summary>Converte «-54 dBm / -92 dBm» o «-62» in RSSI dBm.</summary>
        public static int ParseRssi(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return -75;
            var m = Regex.Match(raw, @"-\d+");
            if (m.Success && int.TryParse(m.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                return Math.Clamp(v, -100, -10);
            return -75;
        }

        public static int RssiToQuality(int rssi) => Math.Clamp(2 * (rssi + 100), 0, 100);

        public static string NormalizeSecurity(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Sconosciuta";
            var s = raw.Trim();
            if (s.Contains("wpa3", StringComparison.OrdinalIgnoreCase) && s.Contains("wpa2", StringComparison.OrdinalIgnoreCase)) return "WPA2/WPA3";
            if (s.Contains("wpa3", StringComparison.OrdinalIgnoreCase)) return "WPA3";
            if (s.Contains("wpa2", StringComparison.OrdinalIgnoreCase)) return "WPA2";
            if (s.Contains("wpa", StringComparison.OrdinalIgnoreCase)) return "WPA";
            if (s.Contains("wep", StringComparison.OrdinalIgnoreCase)) return "WEP";
            if (s.Contains("none", StringComparison.OrdinalIgnoreCase) || s.Contains("open", StringComparison.OrdinalIgnoreCase)) return "Aperta";
            return s.Replace("spairport_security_mode_", "").Replace("_", " ").Trim();
        }

        /// <summary>Decodifica l'output JSON di «system_profiler SPAirPortDataType -json».</summary>
        public static MacWifiScanResult ParseSystemProfilerJson(string? json, string? targetDevice, Func<string, string>? vendorLookup = null)
        {
            var res = new MacWifiScanResult();
            if (string.IsNullOrWhiteSpace(json)) return res;
            vendorLookup ??= _ => "";
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("SPAirPortDataType", out var rootArr) || rootArr.ValueKind != JsonValueKind.Array)
                    return res;

                int synthIdx = 0;
                WifiAp BuildAp(JsonElement el, bool connected)
                {
                    var name = Str(el, "_name");
                    if (name.Equals("<redacted>", StringComparison.OrdinalIgnoreCase)) res.RedactedSsid = true;
                    var bssid = Str(el, "spairport_network_bssid");
                    if (string.IsNullOrWhiteSpace(bssid)) bssid = $"02:00:00:00:00:{(++synthIdx & 0xFF):X2}";
                    var (ch, band, width) = ParseChannelSpec(Str(el, "spairport_network_channel"));
                    var rssi = ParseRssi(Str(el, "spairport_signal_noise"));
                    var sec = NormalizeSecurity(Str(el, "spairport_security_mode"));
                    var phy = Str(el, "spairport_network_phymode");
                    var freq = WifiIe.ChannelToFreq(ch, band);
                    var ap = new WifiAp
                    {
                        Ssid = name.Equals("<redacted>", StringComparison.OrdinalIgnoreCase) ? "(SSID nascosto da macOS)" : name,
                        Hidden = string.IsNullOrWhiteSpace(name),
                        Bssid = bssid.ToUpperInvariant(),
                        Vendor = bssid.StartsWith("02:00:00:00:00:") ? "" : vendorLookup(bssid),
                        Rssi = rssi,
                        Quality = RssiToQuality(rssi),
                        Channel = ch,
                        Band = band,
                        WidthMHz = width,
                        FreqMHz = freq,
                        CenterFreqMHz = freq,
                        Security = sec,
                        Standard = phy.Length > 0 ? phy : (band == "6 GHz" ? "Wi-Fi 6E" : "Wi-Fi"),
                        Connected = connected,
                        Seen = DateTime.Now,
                    };
                    ap.AddSample(rssi);
                    return ap;
                }

                foreach (var entry in rootArr.EnumerateArray())
                {
                    if (!entry.TryGetProperty("spairport_airport_interfaces", out var ifaces) || ifaces.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var iface in ifaces.EnumerateArray())
                    {
                        var devName = Str(iface, "_name");
                        if (!string.IsNullOrWhiteSpace(targetDevice) && devName.Length > 0 && !devName.Equals(targetDevice, StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (iface.TryGetProperty("spairport_current_network_information", out var cur) && cur.ValueKind == JsonValueKind.Object)
                        {
                            var ap = BuildAp(cur, connected: true);
                            res.Aps.Add(ap);
                            int txRate = 0;
                            if (cur.TryGetProperty("spairport_network_rate", out var rEl))
                            {
                                if (rEl.ValueKind == JsonValueKind.Number && rEl.TryGetInt32(out var n)) txRate = n * 1000;
                                else if (rEl.ValueKind == JsonValueKind.String && int.TryParse(Regex.Match(rEl.GetString() ?? "", @"\d+").Value, out var ns)) txRate = ns * 1000;
                            }
                            res.Connection = new WifiConnection
                            {
                                State = "connessa",
                                Ssid = ap.Ssid,
                                Profile = ap.Ssid,
                                Bssid = ap.Bssid,
                                Auth = ap.Security,
                                Phy = ap.Standard,
                                SignalQuality = ap.Quality,
                                RxKbps = txRate,
                                TxKbps = txRate,
                            };
                        }

                        if (iface.TryGetProperty("spairport_airport_other_local_wireless_networks", out var others) && others.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var other in others.EnumerateArray())
                            {
                                if (other.ValueKind != JsonValueKind.Object) continue;
                                var ap = BuildAp(other, connected: false);
                                if (!res.Aps.Any(x => x.Bssid.Equals(ap.Bssid, StringComparison.OrdinalIgnoreCase) && x.Ssid == ap.Ssid && x.Channel == ap.Channel))
                                    res.Aps.Add(ap);
                            }
                        }
                    }
                }
            }
            catch { }
            return res;
        }

        private static string Str(JsonElement el, string prop)
        {
            if (!el.TryGetProperty(prop, out var v)) return "";
            return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? "") : v.ToString();
        }
    }
}
