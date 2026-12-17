// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace ISinapsiNetworking.Net
{
    /// <summary>Un punto di accesso (BSS) visto in una scansione, con i dati decodificati dagli Information Element del beacon/probe response.</summary>
    public sealed class WifiAp
    {
        public string Ssid = "", Bssid = "", Vendor = "";
        public bool Hidden;
        public int Rssi = -100;            // dBm
        public int Quality;                // 0-100 (WLAN_BSS_ENTRY.uLinkQuality)
        public int FreqMHz, Channel, WidthMHz = 20, CenterFreqMHz;
        public string Band = "";
        public string Security = "Aperta", Ciphers = "", Akm = "";
        public string Standard = "", Country = "";
        public int Streams;                // flussi spaziali (MIMO) dichiarati dall'AP
        public int Stations = -1;          // BSS Load: stazioni associate
        public double ChannelUtilPct = -1; // BSS Load: occupazione del canale vista dall'AP
        public bool Ht, Vht, He, Eht, K, V, R, Pmf, PmfRequired, Wps, Wmm;
        public int BeaconMs; public ushort Capability;
        public bool Connected;
        public DateTime Seen = DateTime.Now;
        public int RssiMin = 0, RssiMax = -200, Samples; public double RssiSum;
        public List<string> Details = new List<string>();
        public string RawIeHex = "";

        [JsonIgnore] public double RssiAvg => Samples > 0 ? RssiSum / Samples : Rssi;
        [JsonIgnore] public string RoamingText => string.Join(" ", new[] { K ? "k" : "", V ? "v" : "", R ? "r" : "" }.Where(x => x.Length > 0)) is var s && s.Length > 0 ? "802.11" + s.Replace(" ", "/") : "—";
        [JsonIgnore] public string WidthText => WidthMHz + " MHz";
        [JsonIgnore] public string SsidText => Hidden || Ssid.Length == 0 ? "(nascosta)" : Ssid;
        [JsonIgnore] public string ChannelText => Channel > 0 ? Channel.ToString(CultureInfo.InvariantCulture) : "?";
        /// <summary>Banda di frequenza occupata (MHz) per il grafico dei canali e il calcolo del canale migliore.</summary>
        public (double lo, double hi) Span()
        {
            double c = CenterFreqMHz > 0 ? CenterFreqMHz : FreqMHz;
            double w = WidthMHz <= 20 && FreqMHz > 0 && FreqMHz < 3000 && !Ht ? 22 : WidthMHz;   // DSSS 802.11b: 22 MHz
            return (c - w / 2, c + w / 2);
        }
        public void AddSample(int rssi) { Samples++; RssiSum += rssi; if (rssi < RssiMin || Samples == 1) RssiMin = rssi; if (rssi > RssiMax) RssiMax = rssi; }
    }

    /// <summary>
    /// Decodifica degli Information Element 802.11 (beacon/probe response) restituiti da WlanGetNetworkBssList: SSID, canale,
    /// paese, BSS Load, HT/VHT/HE/EHT (capacità e funzionamento: larghezza di canale, flussi spaziali), RSN/WPA (sicurezza, cifrari,
    /// PMF), 802.11k (RM), 802.11v (BSS Transition), 802.11r (Mobility Domain / AKM FT), WMM e WPS. Nessuna dipendenza da Windows:
    /// è provato nei test con dati costruiti a mano.
    /// </summary>
    public static class WifiIe
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

        public static (int channel, string band) FreqToChannel(int mhz)
        {
            if (mhz == 2484) return (14, "2,4 GHz");
            if (mhz >= 2412 && mhz <= 2472) return ((mhz - 2407) / 5, "2,4 GHz");
            if (mhz >= 5955 && mhz <= 7115) return ((mhz - 5950) / 5, "6 GHz");
            if (mhz == 5935) return (2, "6 GHz");
            if (mhz >= 5160 && mhz <= 5885) return ((mhz - 5000) / 5, "5 GHz");
            if (mhz >= 4910 && mhz <= 4990) return ((mhz - 4000) / 5, "4,9 GHz");
            return (0, mhz > 0 ? (mhz / 1000.0).ToString("0.0", It) + " GHz" : "");
        }

        public static int ChannelToFreq(int ch, string band)
        {
            if (band.StartsWith("2,4")) return ch == 14 ? 2484 : 2407 + 5 * ch;
            if (band.StartsWith("6")) return ch == 2 ? 5935 : 5950 + 5 * ch;
            return 5000 + 5 * ch;
        }

        /// <summary>Elenca gli elementi (id, ext id per l'id 255, dati) saltando quelli troncati.</summary>
        public static IEnumerable<(int id, int ext, byte[] data)> Elements(byte[] ies)
        {
            int i = 0;
            while (i + 2 <= ies.Length)
            {
                int id = ies[i], len = ies[i + 1];
                if (i + 2 + len > ies.Length) yield break;
                var d = new byte[len]; Array.Copy(ies, i + 2, d, 0, len);
                if (id == 255 && len >= 1) yield return (255, d[0], d.Skip(1).ToArray());
                else yield return (id, -1, d);
                i += 2 + len;
            }
        }

        private static int Streams(ushort mcsMap)
        {
            int n = 0; for (int ss = 0; ss < 8; ss++) if (((mcsMap >> (ss * 2)) & 3) != 3) n = ss + 1; return n;
        }
        private static ushort U16(byte[] d, int o) => o + 1 < d.Length ? (ushort)(d[o] | d[o + 1] << 8) : (ushort)0;

        private static string Cipher(byte[] s, int o)
        {
            if (o + 3 >= s.Length) return "?";
            bool ieee = s[o] == 0x00 && s[o + 1] == 0x0F && s[o + 2] == 0xAC, ms = s[o] == 0x00 && s[o + 1] == 0x50 && s[o + 2] == 0xF2;
            if (!ieee && !ms) return $"{s[o]:X2}-{s[o + 1]:X2}-{s[o + 2]:X2}:{s[o + 3]}";
            return s[o + 3] switch { 1 => "WEP-40", 2 => "TKIP", 4 => "CCMP-128 (AES)", 5 => "WEP-104", 6 => "BIP-CMAC-128", 8 => "GCMP-128", 9 => "GCMP-256", 10 => "CCMP-256", 11 => "BIP-GMAC-128", 12 => "BIP-GMAC-256", 13 => "BIP-CMAC-256", _ => "tipo " + s[o + 3] };
        }

        /// <summary>Nome dell'AKM 00-0F-AC:n.</summary>
        public static string AkmName(int t) => t switch
        {
            1 => "802.1X (Enterprise)", 2 => "PSK", 3 => "FT-802.1X", 4 => "FT-PSK", 5 => "802.1X-SHA256", 6 => "PSK-SHA256", 8 => "SAE", 9 => "FT-SAE",
            11 => "802.1X Suite B", 12 => "802.1X Suite B 192", 13 => "FT-802.1X-SHA384", 18 => "OWE", 24 => "SAE-EXT-KEY", 25 => "FT-SAE-EXT-KEY", _ => "AKM " + t
        };

        /// <summary>Decodifica gli IE nell'AP. capability = usCapabilityInformation (bit 4 = Privacy: WEP se non c'è RSN/WPA).</summary>
        public static void Decode(WifiAp ap, byte[] ies, ushort capability = 0)
        {
            ap.Capability = capability; ap.Details.Clear();
            ap.RawIeHex = Convert.ToHexString(ies);
            int htPrimary = 0, htSecOffset = 0; bool htAnyWidth = false, ht40Cap = false;
            int vhtWidth = -1, vhtSeg0 = 0, vhtSeg1 = 0; int heStreams = 0, vhtStreams = 0, htStreams = 0;
            int he6Width = -1, he6Primary = 0, he6Seg0 = 0, he6Seg1 = 0; int ehtWidth = -1, ehtSeg0 = 0, ehtSeg1 = 0; bool eht320Cap = false;
            bool rsn = false, wpa1 = false; var akms = new List<int>(); bool ofdm = false, dsss = false; int dsChannel = 0;
            var ciphers = new List<string>();
            void D(string s) => ap.Details.Add(s);
            foreach (var (id, ext, d) in Elements(ies))
            {
                switch (id)
                {
                    case 0:
                        ap.Hidden = d.Length == 0 || d.All(b => b == 0);
                        if (!ap.Hidden) ap.Ssid = Encoding.UTF8.GetString(d);
                        D("SSID: " + (ap.Hidden ? "(nascosta)" : ap.Ssid)); break;
                    case 1: case 50:
                        foreach (var r in d) { var mbps = (r & 0x7F) / 2.0; if (mbps is 1 or 2 or 5.5 or 11) dsss = true; else ofdm = true; }
                        D((id == 1 ? "Velocità supportate: " : "Velocità estese: ") + string.Join(" ", d.Select(r => ((r & 0x7F) / 2.0).ToString("0.#", It) + ((r & 0x80) != 0 ? "*" : "")))); break;
                    case 3: if (d.Length >= 1) { dsChannel = d[0]; D("Canale (DS): " + d[0]); } break;
                    case 7: if (d.Length >= 2) { ap.Country = Encoding.ASCII.GetString(d, 0, 2).Trim(); D("Paese: " + ap.Country + (d.Length >= 3 && d[2] == 0x4F ? " (outdoor)" : d.Length >= 3 && d[2] == 0x49 ? " (indoor)" : "")); } break;
                    case 11:
                        if (d.Length >= 5) { ap.Stations = U16(d, 0); ap.ChannelUtilPct = d[2] * 100.0 / 255.0; D($"BSS Load: {ap.Stations} stazioni, canale occupato {ap.ChannelUtilPct.ToString("0", It)}% (visto dall'AP)"); }
                        break;
                    case 45:
                        if (d.Length >= 26)
                        {
                            ap.Ht = true; var cap = U16(d, 0); ht40Cap = (cap & 0x02) != 0;
                            for (int i = 0; i < 4; i++) if (d[3 + i] != 0) htStreams = i + 1;
                            D($"HT (802.11n): {(ht40Cap ? "20/40 MHz" : "20 MHz")}, {htStreams} flussi, SGI20 {((cap & 0x20) != 0 ? "sì" : "no")}, SGI40 {((cap & 0x40) != 0 ? "sì" : "no")}, LDPC {((cap & 0x01) != 0 ? "sì" : "no")}");
                        }
                        break;
                    case 61:
                        if (d.Length >= 2) { htPrimary = d[0]; htSecOffset = d[1] & 3; htAnyWidth = (d[1] & 4) != 0; D($"HT operation: canale primario {htPrimary}, secondario {(htSecOffset == 1 ? "sopra" : htSecOffset == 3 ? "sotto" : "nessuno")}"); }
                        break;
                    case 48:
                        rsn = true; ParseRsn(d, 0, akms, ciphers, ap, D, "RSN"); break;
                    case 54: ap.R = true; D($"Mobility Domain (802.11r): MDID {(d.Length >= 2 ? U16(d, 0).ToString("X4") : "?")}"); break;
                    case 70: ap.K = true; D("RM Enabled Capabilities (802.11k)" + (d.Length >= 1 && (d[0] & 0x02) != 0 ? ": neighbor report" : "")); break;
                    case 127:
                        if (d.Length >= 3 && (d[2] & 0x08) != 0) { ap.V = true; D("Extended Capabilities: BSS Transition (802.11v)"); }
                        else D("Extended Capabilities");
                        break;
                    case 191:
                        if (d.Length >= 12)
                        {
                            ap.Vht = true; uint cap = (uint)(d[0] | d[1] << 8 | d[2] << 16 | d[3] << 24); vhtStreams = Streams(U16(d, 4));
                            var cw = (cap >> 2) & 3;
                            D($"VHT (802.11ac): {(cw == 0 ? "fino a 80 MHz" : cw == 1 ? "160 MHz" : "160 e 80+80 MHz")}, {vhtStreams} flussi, MU-MIMO {((cap & (1u << 19)) != 0 ? "sì" : "no")}");
                        }
                        break;
                    case 192:
                        if (d.Length >= 3) { vhtWidth = d[0]; vhtSeg0 = d[1]; vhtSeg1 = d[2]; D($"VHT operation: larghezza {(vhtWidth == 0 ? "20/40" : "80/160")} MHz, centro {vhtSeg0}{(vhtSeg1 != 0 ? "/" + vhtSeg1 : "")}"); }
                        break;
                    case 221:
                        if (d.Length >= 4 && d[0] == 0x00 && d[1] == 0x50 && d[2] == 0xF2)
                        {
                            if (d[3] == 1) { wpa1 = true; ParseRsn(d, 4, akms, ciphers, ap, D, "WPA"); }
                            else if (d[3] == 2) { ap.Wmm = true; D("WMM (QoS)"); }
                            else if (d[3] == 4) { ap.Wps = true; D("WPS attivo"); }
                        }
                        else if (d.Length >= 3) D($"Elemento del produttore {d[0]:X2}-{d[1]:X2}-{d[2]:X2}");
                        break;
                    case 255:
                        if (ext == 35 && d.Length >= 6 + 11 + 4)
                        {
                            ap.He = true; heStreams = Streams(U16(d, 17)); var cws = d[6] >> 1;
                            D($"HE (802.11ax): {heStreams} flussi, larghezze {string.Join("/", new[] { (cws & 1) != 0 ? "40 (2,4)" : "", (cws & 2) != 0 ? "40/80" : "", (cws & 4) != 0 ? "160" : "", (cws & 8) != 0 ? "80+80" : "" }.Where(x => x.Length > 0).DefaultIfEmpty("20"))} MHz");
                        }
                        else if (ext == 36 && d.Length >= 6)
                        {
                            int p = d[0] | d[1] << 8 | d[2] << 16; int o = 6; var color = d[3] & 0x3F;
                            if ((p & (1 << 14)) != 0) o += 3; if ((p & (1 << 15)) != 0) o += 1;
                            if ((p & (1 << 17)) != 0 && d.Length >= o + 5) { he6Primary = d[o]; he6Width = d[o + 1] & 3; he6Seg0 = d[o + 2]; he6Seg1 = d[o + 3]; }
                            D($"HE operation: BSS color {color}" + (he6Width >= 0 ? $", 6 GHz canale {he6Primary}, {(he6Width switch { 0 => 20, 1 => 40, 2 => 80, _ => 160 })} MHz" : ""));
                        }
                        else if (ext == 108 && d.Length >= 11) { ap.Eht = true; eht320Cap = (d[2] & 0x02) != 0; D("EHT (802.11be, Wi-Fi 7)" + (eht320Cap ? ": 320 MHz" : "")); }
                        else if (ext == 106 && d.Length >= 5)
                        {
                            if ((d[0] & 1) != 0 && d.Length >= 8) { ehtWidth = d[5] & 7; ehtSeg0 = d[6]; ehtSeg1 = d[7]; }
                            D("EHT operation" + (ehtWidth >= 0 ? $": {(ehtWidth switch { 0 => 20, 1 => 40, 2 => 80, 3 => 160, _ => 320 })} MHz" : ""));
                        }
                        else if (ext == 107) D("Multi-Link (MLO, Wi-Fi 7)");
                        break;
                }
            }

            // canale e banda (la frequenza del driver prevale; altrimenti dal DS Parameter Set)
            if (ap.FreqMHz > 0) { var (ch, band) = FreqToChannel(ap.FreqMHz); ap.Channel = ch; ap.Band = band; }
            else if (dsChannel > 0) { ap.Channel = dsChannel; ap.Band = dsChannel <= 14 ? "2,4 GHz" : "5 GHz"; ap.FreqMHz = ChannelToFreq(dsChannel, ap.Band); }
            else if (he6Primary > 0) { ap.Channel = he6Primary; ap.Band = "6 GHz"; ap.FreqMHz = ChannelToFreq(he6Primary, "6 GHz"); }
            string bnd = ap.Band;

            // larghezza effettiva e frequenza centrale
            int width = 20, center = ap.FreqMHz;
            if (htAnyWidth && htSecOffset != 0) { width = 40; center = ap.FreqMHz + (htSecOffset == 1 ? 10 : -10); }
            if (vhtWidth == 1 && vhtSeg0 > 0)
            {
                if (vhtSeg1 != 0 && Math.Abs(vhtSeg1 - vhtSeg0) == 8) { width = 160; center = ChannelToFreq(vhtSeg1, bnd); }
                else if (vhtSeg1 != 0) { width = 160; center = ChannelToFreq(vhtSeg0, bnd); ap.Details.Add("Canale 80+80 MHz"); }
                else { width = 80; center = ChannelToFreq(vhtSeg0, bnd); }
            }
            else if (vhtWidth == 2 && vhtSeg0 > 0) { width = 160; center = ChannelToFreq(vhtSeg0, bnd); }
            if (he6Width >= 0)
            {
                width = he6Width switch { 0 => 20, 1 => 40, 2 => 80, _ => 160 };
                center = ChannelToFreq(he6Width == 3 && he6Seg1 != 0 ? he6Seg1 : he6Seg0, "6 GHz");
            }
            if (ehtWidth >= 0)
            {
                var w = ehtWidth switch { 0 => 20, 1 => 40, 2 => 80, 3 => 160, _ => 320 };
                if (w > width) { width = w; center = ChannelToFreq(ehtSeg1 != 0 ? ehtSeg1 : ehtSeg0, bnd.Length > 0 ? bnd : "6 GHz"); }
            }
            ap.WidthMHz = width; ap.CenterFreqMHz = center;
            ap.Streams = Math.Max(Math.Max(heStreams, vhtStreams), htStreams);

            bool six = bnd.StartsWith("6");
            ap.Standard = ap.Eht ? "802.11be (Wi-Fi 7)" : ap.He ? (six ? "802.11ax (Wi-Fi 6E)" : "802.11ax (Wi-Fi 6)") : ap.Vht ? "802.11ac (Wi-Fi 5)" : ap.Ht ? "802.11n (Wi-Fi 4)"
                : bnd.StartsWith("5") ? "802.11a" : ofdm ? "802.11g" : dsss ? "802.11b" : "?";

            // sicurezza
            ap.Akm = string.Join(", ", akms.Distinct().Select(AkmName)); ap.Ciphers = string.Join(", ", ciphers.Distinct());
            if (akms.Any(a => a is 3 or 4 or 9 or 13 or 25)) ap.R = true;
            bool ent = akms.Any(a => a is 1 or 3 or 5 or 11 or 12 or 13), sae = akms.Any(a => a is 8 or 9 or 24 or 25), psk = akms.Any(a => a is 2 or 4 or 6), owe = akms.Contains(18);
            if (rsn)
            {
                if (ent) ap.Security = akms.Any(a => a is 11 or 12) || (ap.PmfRequired && !akms.Contains(1) && !akms.Contains(3)) ? "WPA3-Enterprise" : ap.PmfRequired && akms.Contains(5) ? "WPA3-Enterprise" : "WPA2-Enterprise";
                else if (sae && psk) ap.Security = "WPA2/WPA3-Personal";
                else if (sae) ap.Security = "WPA3-Personal (SAE)";
                else if (owe) ap.Security = "OWE (Enhanced Open)";
                else if (psk) ap.Security = wpa1 ? "WPA/WPA2-Personal" : "WPA2-Personal";
                else ap.Security = "WPA2";
            }
            else if (wpa1) ap.Security = ent ? "WPA-Enterprise" : "WPA-Personal";
            else if ((capability & 0x10) != 0) ap.Security = "WEP";
            else ap.Security = "Aperta";
            if (ap.Ciphers.Contains("TKIP") || ap.Security.StartsWith("WEP") || ap.Security.StartsWith("WPA-")) ap.Details.Add("⚠ Cifratura obsoleta (WEP/TKIP): sconsigliata");
        }

        private static void ParseRsn(byte[] d, int o, List<int> akms, List<string> ciphers, WifiAp ap, Action<string> D, string label)
        {
            try
            {
                int ver = U16(d, o); o += 2;
                if (o + 4 > d.Length) { D(label + " v" + ver); return; }
                var group = Cipher(d, o); o += 4;
                var pw = new List<string>(); var ak = new List<string>();
                if (o + 2 <= d.Length) { int n = U16(d, o); o += 2; for (int i = 0; i < n && o + 4 <= d.Length; i++, o += 4) pw.Add(Cipher(d, o)); }
                if (o + 2 <= d.Length) { int n = U16(d, o); o += 2; for (int i = 0; i < n && o + 4 <= d.Length; i++, o += 4) { akms.Add(d[o + 3]); ak.Add(AkmName(d[o + 3])); } }
                if (label == "RSN" && o + 2 <= d.Length) { var caps = U16(d, o); ap.PmfRequired = (caps & 0x40) != 0; ap.Pmf = (caps & 0x80) != 0 || ap.PmfRequired; }
                ciphers.AddRange(pw);
                D($"{label}: gruppo {group}, coppia {string.Join("/", pw)}, autenticazione {string.Join("/", ak)}" + (label == "RSN" ? $", PMF {(ap.PmfRequired ? "obbligatorio" : ap.Pmf ? "facoltativo" : "no")}" : ""));
            }
            catch { D(label + " (non leggibile)"); }
        }
    }

    /// <summary>Costruzione di Information Element per i test e per i dati di esempio (stesse strutture inviate dagli AP).</summary>
    public static class WifiIeBuilder
    {
        public static byte[] Ie(int id, params byte[] d) { var r = new byte[d.Length + 2]; r[0] = (byte)id; r[1] = (byte)d.Length; d.CopyTo(r, 2); return r; }
        public static byte[] Ext(int ext, params byte[] d) => Ie(255, new[] { (byte)ext }.Concat(d).ToArray());
        public static byte[] Ssid(string s) => Ie(0, Encoding.UTF8.GetBytes(s));
        public static byte[] Rates(bool b) => b ? Ie(1, 0x82, 0x84, 0x8B, 0x96, 0x0C, 0x12, 0x18, 0x24) : Ie(1, 0x8C, 0x12, 0x98, 0x24, 0xB0, 0x48, 0x60, 0x6C);
        public static byte[] Ds(int ch) => Ie(3, (byte)ch);
        public static byte[] Country(string cc) => Ie(7, (byte)cc[0], (byte)cc[1], 0x20, 1, 13, 20);
        public static byte[] BssLoad(int stations, int utilPct) => Ie(11, (byte)(stations & 0xFF), (byte)(stations >> 8), (byte)Math.Round(utilPct * 255 / 100.0), 0, 0);
        public static byte[] HtCap(int streams, bool forty)
        {
            var d = new byte[26]; d[0] = (byte)(0x2C | (forty ? 0x02 : 0) | 0x01 | 0x20 | (forty ? 0x40 : 0)); for (int i = 0; i < streams; i++) d[3 + i] = 0xFF; return Ie(45, d);
        }
        public static byte[] HtOp(int primary, int secOffset) { var d = new byte[22]; d[0] = (byte)primary; d[1] = (byte)(secOffset | (secOffset != 0 ? 4 : 0)); return Ie(61, d); }
        public static ushort McsMap(int streams) { ushort m = 0xFFFF; for (int i = 0; i < streams; i++) m = (ushort)(m & ~(3 << (i * 2)) | (2 << (i * 2))); return m; }
        public static byte[] VhtCap(int streams, bool w160)
        {
            var d = new byte[12]; uint cap = (w160 ? 1u << 2 : 0) | (1u << 19); BitConverter.GetBytes(cap).CopyTo(d, 0);
            var m = McsMap(streams); d[4] = (byte)m; d[5] = (byte)(m >> 8); d[8] = (byte)m; d[9] = (byte)(m >> 8); return Ie(191, d);
        }
        public static byte[] VhtOp(int width, int seg0, int seg1 = 0) => Ie(192, (byte)width, (byte)seg0, (byte)seg1, 0xFC, 0xFF);
        public static byte[] HeCap(int streams, bool five)
        {
            var d = new byte[6 + 11 + 4]; d[6] = (byte)(five ? 0x04 | 0x08 : 0x02); var m = McsMap(streams); d[17] = (byte)m; d[18] = (byte)(m >> 8); d[19] = (byte)m; d[20] = (byte)(m >> 8); return Ext(35, d);
        }
        public static byte[] HeOp(int color, int sixPrimary = 0, int sixWidth = 0, int seg0 = 0, int seg1 = 0)
        {
            var l = new List<byte>(); int p = sixPrimary > 0 ? 1 << 17 : 0; l.Add((byte)p); l.Add((byte)(p >> 8)); l.Add((byte)(p >> 16)); l.Add((byte)color); l.Add(0xFC); l.Add(0xFF);
            if (sixPrimary > 0) { l.Add((byte)sixPrimary); l.Add((byte)sixWidth); l.Add((byte)seg0); l.Add((byte)seg1); l.Add(6); }
            return Ext(36, l.ToArray());
        }
        public static byte[] EhtCap(bool w320) { var d = new byte[2 + 9 + 3]; if (w320) d[2] = 0x02; return Ext(108, d); }
        public static byte[] EhtOp(int width, int seg0, int seg1) => Ext(106, 1, 0, 0, 0, 0, (byte)width, (byte)seg0, (byte)seg1);
        /// <summary>RSN con AKM 00-0F-AC:n, cifrario CCMP; mfp: 0 no, 1 facoltativo, 2 obbligatorio.</summary>
        public static byte[] Rsn(int mfp, params int[] akm)
        {
            var l = new List<byte> { 1, 0, 0x00, 0x0F, 0xAC, 4, 1, 0, 0x00, 0x0F, 0xAC, 4, (byte)akm.Length, 0 };
            foreach (var a in akm) l.AddRange(new byte[] { 0x00, 0x0F, 0xAC, (byte)a });
            l.Add((byte)(mfp == 2 ? 0xC0 : mfp == 1 ? 0x80 : 0)); l.Add(0); return Ie(48, l.ToArray());
        }
        public static byte[] Wpa1Tkip() => Ie(221, 0x00, 0x50, 0xF2, 1, 1, 0, 0x00, 0x50, 0xF2, 2, 1, 0, 0x00, 0x50, 0xF2, 2, 1, 0, 0x00, 0x50, 0xF2, 2);
        public static byte[] Wmm() => Ie(221, 0x00, 0x50, 0xF2, 2, 0, 1, 0x80);
        public static byte[] Mdie(ushort mdid) => Ie(54, (byte)mdid, (byte)(mdid >> 8), 1);
        public static byte[] RmCaps() => Ie(70, 0x73, 0, 0, 0, 0);
        public static byte[] ExtCaps(bool btm) => Ie(127, 0, 0, (byte)(btm ? 0x08 : 0), 0, 0, 0, 0, 0x40);
        public static byte[] Join(params byte[][] parts) => parts.SelectMany(x => x).ToArray();
    }
}
