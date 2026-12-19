// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    public sealed class WifiInterface { public Guid Id; public string Description = "", State = ""; public override string ToString() => Description + (State.Length > 0 ? " · " + State : ""); }

    public sealed class WifiConnection
    {
        public string State = "", Profile = "", Ssid = "", Bssid = "", Auth = "", Cipher = "", Phy = "";
        public int SignalQuality, RxKbps, TxKbps;
        public bool Connected => State == "connessa";
        public string Text => Connected ? $"Connessa a «{Ssid}» ({Bssid}) · profilo «{Profile}» · segnale {SignalQuality}% · {(RxKbps / 1000.0):0} / {(TxKbps / 1000.0):0} Mbit/s (rx/tx) · {Auth}" : "Non connessa" + (State.Length > 0 && State != "non connessa" ? $" ({State})" : "");
    }

    /// <summary>Stato del permesso di localizzazione richiesto da Windows 11 24H2 per leggere le reti Wi-Fi (non usiamo la posizione).</summary>
    public sealed class WifiPermission
    {
        public bool Required, Denied; public string Detail = ""; public string CustomText = "";
        public string Text => !string.IsNullOrEmpty(CustomText) ? CustomText : !Required ? "" : Denied
            ? "Windows 11 24H2 e successivi: l'elenco delle reti Wi-Fi è bloccato perché il permesso di localizzazione per le app desktop è disattivato. " +
              "Il programma NON usa la posizione (nessuna geolocalizzazione): Windows però lega la lettura delle reti Wi-Fi a quel permesso. " +
              "Attiva Impostazioni › Privacy e sicurezza › Posizione › «Consenti alle app desktop di accedere alla posizione», poi ripeti la scansione."
            : "Windows 11 24H2: la lettura delle reti Wi-Fi richiede il permesso di localizzazione (attivo). Il programma non usa la posizione.";
    }

    public sealed class WifiException : Exception { public int Code; public WifiException(string m, int code) : base(m) { Code = code; } }

    public interface IWifiSource
    {
        string Name { get; }
        bool IsSample { get; }
        WifiPermission Permission { get; }
        List<WifiInterface> Interfaces();
        Task<List<WifiAp>> ScanAsync(Guid iface, bool trigger, CancellationToken ct);
        WifiConnection Current(Guid iface);
        List<string> Profiles(Guid iface);
        (bool ok, string msg) Connect(Guid iface, string profile, string? bssid);
        (bool ok, string msg) Disconnect(Guid iface);
    }

    /// <summary>
    /// Dati di esempio (build dimostrativa, Linux/macOS, Wine): AP inventati ma descritti con veri Information Element costruiti da
    /// WifiIeBuilder e decodificati dallo stesso WifiIe usato su Windows; il segnale varia nel tempo in modo riproducibile.
    /// </summary>
    public sealed class SampleWifiSource : IWifiSource
    {
        public string Name => "DATI DI ESEMPIO (nessuna scheda reale)";
        public bool IsSample => true;
        public WifiPermission Permission { get; } = new WifiPermission();
        private readonly Func<string, string> _vendor;
        private string _connected = "iSINAPSi-Ufficio"; private int _tick;
        public static readonly Guid Iface = new Guid("6c1f0e8a-0000-4000-8000-00000000a11e");
        public SampleWifiSource(Func<string, string>? vendor = null) { _vendor = vendor ?? (_ => ""); }

        private sealed record Def(string Ssid, string Bssid, int Ch, string Band, int Rssi, int Width, string Kind, string Sec, int Sta, int Util, bool Kvr);

        private static readonly Def[] Defs =
        {
            new("iSINAPSi-Ufficio", "24:A4:3C:51:0E:12", 36, "5 GHz", -48, 80, "ax", "wpa3t", 14, 22, true),
            new("iSINAPSi-Ufficio", "24:A4:3C:51:0E:11", 6, "2,4 GHz", -52, 20, "ax", "wpa3t", 9, 41, true),
            new("iSINAPSi-Ufficio", "24:A4:3C:52:7A:31", 100, "5 GHz", -71, 80, "ax", "wpa3t", 3, 12, true),
            new("iSINAPSi-Ufficio-6E", "24:A4:3C:51:0E:13", 37, "6 GHz", -63, 160, "ax6", "wpa3", 2, 4, true),
            new("Ospiti-Cliente", "C8:0E:14:7B:22:90", 1, "2,4 GHz", -58, 20, "n", "wpa2", 6, 55, false),
            new("Ospiti-Cliente", "C8:0E:14:7B:22:91", 44, "5 GHz", -61, 80, "ac", "wpa2", 4, 18, false),
            new("FRITZ!Box 7590 XY", "C8:0E:14:10:AA:01", 11, "2,4 GHz", -67, 40, "n", "wpa2", -1, -1, false),
            new("TIM-28461937", "00:E0:FC:3A:19:77", 6, "2,4 GHz", -72, 20, "n", "wpa2", -1, -1, false),
            new("TIM-28461937", "00:E0:FC:3A:19:78", 52, "5 GHz", -78, 80, "ac", "wpa2", -1, -1, false),
            new("Vodafone-A1B2C3", "A0:40:A0:5C:00:21", 1, "2,4 GHz", -80, 20, "n", "wpa2", -1, -1, false),
            new("", "A0:40:A0:5C:00:22", 1, "2,4 GHz", -83, 20, "n", "wpa2", -1, -1, false),
            new("Magazzino", "50:C7:BF:8E:31:0C", 6, "2,4 GHz", -76, 20, "g", "tkip", -1, -1, false),
            new("Stampante-HP-Diretta", "B8:EC:A3:20:01:5F", 11, "2,4 GHz", -69, 20, "n", "wpa2", -1, -1, false),
            new("Linkem_5G", "4C:5E:0C:12:34:56", 149, "5 GHz", -82, 80, "ac", "wpa2", -1, -1, false),
            new("Bar-Ospiti-WiFi", "04:D9:F5:44:12:A0", 11, "2,4 GHz", -86, 20, "b", "open", -1, -1, false),
            new("AzCorp-Staff", "94:B4:0F:0A:22:10", 40, "5 GHz", -74, 40, "ax", "ent", 21, 35, true),
            new("AzCorp-Staff", "94:B4:0F:0A:22:00", 6, "2,4 GHz", -79, 20, "ax", "ent", 17, 60, true),
            new("WiFi7-Lab", "24:A4:3C:77:70:01", 69, "6 GHz", -66, 320, "be", "wpa3", 1, 2, true),
        };

        public List<WifiInterface> Interfaces() => new List<WifiInterface> { new WifiInterface { Id = Iface, Description = "Intel(R) Wi-Fi 6E AX211 160MHz (esempio)", State = _connected.Length > 0 ? "connessa" : "non connessa" } };

        public static byte[] BuildIes(string ssid, int ch, string band, int width, string kind, string sec, int sta, int util, bool kvr)
        {
            var parts = new List<byte[]> { WifiIeBuilder.Ssid(ssid), WifiIeBuilder.Rates(kind == "b"), WifiIeBuilder.Ds(band.StartsWith("6") ? 0 : ch), WifiIeBuilder.Country("IT") };
            if (sta >= 0) parts.Add(WifiIeBuilder.BssLoad(sta, util));
            bool five = !band.StartsWith("2,4");
            int sec2 = width >= 40 && !band.StartsWith("6") ? (((ch / 4) % 2 == 1 && five) || (!five && ch <= 7) ? 1 : 3) : 0;
            if (kind is "n" or "ac" or "ax" or "be" && !band.StartsWith("6")) { parts.Add(WifiIeBuilder.HtCap(kind == "n" ? 2 : kind == "ac" ? 3 : 2, width >= 40)); parts.Add(WifiIeBuilder.HtOp(ch, sec2)); }
            if ((kind is "ac" or "ax" or "be") && five && !band.StartsWith("6"))
            {
                parts.Add(WifiIeBuilder.VhtCap(kind == "ac" ? 3 : 2, width >= 160));
                int c80 = ch >= 149 ? ((ch - 149) / 16) * 16 + 155 : ((ch - 36) / 16) * 16 + 42, c160 = ((ch - 36) / 32) * 32 + 50;
                parts.Add(WifiIeBuilder.VhtOp(width >= 80 ? 1 : 0, width >= 80 ? c80 : 0, width == 160 ? c160 : 0));
            }
            if (kind is "ax" or "ax6" or "be")
            {
                parts.Add(WifiIeBuilder.HeCap(kind == "be" ? 4 : 2, five));
                if (band.StartsWith("6"))
                {
                    int w = width >= 160 ? 3 : width == 80 ? 2 : width == 40 ? 1 : 0; int c160 = ((ch - 1) / 32) * 32 + 15, c80 = ((ch - 1) / 16) * 16 + 7;
                    parts.Add(WifiIeBuilder.HeOp(17, ch, w, w == 3 ? c80 : w == 2 ? c80 : ch, w == 3 ? c160 : 0));
                }
                else parts.Add(WifiIeBuilder.HeOp(23));
            }
            if (kind == "be") { parts.Add(WifiIeBuilder.EhtCap(width == 320)); parts.Add(WifiIeBuilder.EhtOp(width == 320 ? 4 : 3, ((ch - 1) / 32) * 32 + 15, ((ch - 1) / 64) * 64 + 31)); }
            parts.Add(sec switch
            {
                "wpa3t" => WifiIeBuilder.Rsn(1, 2, 8, 4, 9),
                "wpa3" => WifiIeBuilder.Rsn(2, 8),
                "ent" => WifiIeBuilder.Rsn(1, 1, 3, 5),
                "wpa2" => WifiIeBuilder.Rsn(0, 2),
                "tkip" => WifiIeBuilder.Wpa1Tkip(),
                _ => Array.Empty<byte>()
            });
            if (kvr) { parts.Add(WifiIeBuilder.Mdie(0x1A2B)); parts.Add(WifiIeBuilder.RmCaps()); parts.Add(WifiIeBuilder.ExtCaps(true)); }
            parts.Add(WifiIeBuilder.Wmm());
            return WifiIeBuilder.Join(parts.ToArray());
        }

        public Task<List<WifiAp>> ScanAsync(Guid iface, bool trigger, CancellationToken ct)
        {
            _tick++; var t = _tick;
            var list = new List<WifiAp>();
            for (int i = 0; i < Defs.Length; i++)
            {
                var d = Defs[i];
                var ies = BuildIes(d.Ssid, d.Ch, d.Band, d.Width, d.Kind, d.Sec, d.Sta, d.Util, d.Kvr);
                var drift = (int)Math.Round(3 * Math.Sin(t * 0.45 + i * 1.7) + ((t * 7 + i * 13) % 5 - 2) * 0.6);
                if (d.Bssid.EndsWith("31") && t > 6) drift -= Math.Min(12, (t - 6) * 2);     // AP che si allontana (camminata)
                var ap = new WifiAp { Bssid = d.Bssid, Rssi = Math.Clamp(d.Rssi + drift, -95, -30), FreqMHz = WifiIe.ChannelToFreq(d.Ch, d.Band), BeaconMs = 102, Vendor = _vendor(d.Bssid) };
                ap.Quality = Math.Clamp(2 * (ap.Rssi + 100), 0, 100);
                WifiIe.Decode(ap, ies, (ushort)(0x0401 | (d.Sec == "open" ? 0 : 0x10)));
                ap.Connected = _connected.Length > 0 && d.Bssid == "24:A4:3C:51:0E:12" && _connected == "iSINAPSi-Ufficio" || (_connected == "Ospiti-Cliente" && d.Bssid == "C8:0E:14:7B:22:91");
                list.Add(ap);
            }
            return Task.FromResult(list);
        }

        public WifiConnection Current(Guid iface) => _connected.Length == 0 ? new WifiConnection { State = "non connessa" } :
            new WifiConnection { State = "connessa", Profile = _connected, Ssid = _connected, Bssid = _connected == "iSINAPSi-Ufficio" ? "24:A4:3C:51:0E:12" : "C8:0E:14:7B:22:91", SignalQuality = 92, RxKbps = 1_201_000, TxKbps = 960_700, Auth = _connected == "iSINAPSi-Ufficio" ? "WPA3-Personal" : "WPA2-Personal", Cipher = "CCMP", Phy = "802.11ax" };
        public List<string> Profiles(Guid iface) => new List<string> { "iSINAPSi-Ufficio", "Ospiti-Cliente" };
        public (bool ok, string msg) Connect(Guid iface, string profile, string? bssid) { _connected = profile; return (true, $"Connessione al profilo «{profile}» richiesta (dati di esempio)."); }
        public (bool ok, string msg) Disconnect(Guid iface) { _connected = ""; return (true, "Disconnessa (dati di esempio)."); }
    }
}
