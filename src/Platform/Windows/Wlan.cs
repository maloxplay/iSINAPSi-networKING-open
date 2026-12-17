// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Net;

namespace ISinapsiNetworking.Platform.Windows
{
    /// <summary>
    /// Wi-Fi su Windows con la Native Wifi API (wlanapi.dll, P/Invoke): schede, scansione, elenco BSS con gli Information Element
    /// grezzi (decodificati da WifiIe), connessione corrente, profili salvati, connessione con un profilo esistente e disconnessione.
    /// Nessuna posizione: su Windows 11 24H2+ queste chiamate rispondono ERROR_ACCESS_DENIED se il permesso di localizzazione delle
    /// app desktop è spento; il caso è riconosciuto e spiegato (WifiPermission) con il pulsante per aprire le impostazioni.
    /// </summary>
    public sealed class WlanSource : IWifiSource, IDisposable
    {
        private const int ERROR_ACCESS_DENIED = 5, ERROR_SUCCESS = 0;
        [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(uint ver, IntPtr res, out uint neg, out IntPtr h);
        [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(IntPtr h, IntPtr res);
        [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr p);
        [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(IntPtr h, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")] private static extern int WlanScan(IntPtr h, ref Guid g, IntPtr ssid, IntPtr ie, IntPtr res);
        [DllImport("wlanapi.dll")] private static extern int WlanGetNetworkBssList(IntPtr h, ref Guid g, IntPtr ssid, int bssType, [MarshalAs(UnmanagedType.Bool)] bool secEnabled, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")] private static extern int WlanQueryInterface(IntPtr h, ref Guid g, int opcode, IntPtr res, out int size, out IntPtr data, out int valueType);
        [DllImport("wlanapi.dll")] private static extern int WlanGetProfileList(IntPtr h, ref Guid g, IntPtr res, out IntPtr list);
        [DllImport("wlanapi.dll")] private static extern int WlanConnect(IntPtr h, ref Guid g, ref ConnParams p, IntPtr res);
        [DllImport("wlanapi.dll")] private static extern int WlanDisconnect(IntPtr h, ref Guid g, IntPtr res);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ConnParams
        {
            public int Mode;                                  // wlan_connection_mode_profile = 0
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid, BssidList;
            public int BssType;                               // dot11_BSS_type_infrastructure = 1
            public uint Flags;
        }

        private IntPtr _h;
        private readonly Func<string, string> _vendor;
        public string Name => "Windows (Native Wifi API)";
        public bool IsSample => false;
        public WifiPermission Permission { get; } = new WifiPermission();

        public WlanSource(Func<string, string>? vendor = null)
        {
            _vendor = vendor ?? (_ => "");
            var r = WlanOpenHandle(2, IntPtr.Zero, out _, out _h);
            if (r != ERROR_SUCCESS) throw new WifiException(r == 1062 ? "servizio «Configurazione automatica WLAN» (WlanSvc) non avviato" : "WlanOpenHandle: errore " + r, r);
            Permission.Required = WifiLocation.Is24H2OrLater();
            Permission.Detail = WifiLocation.Describe();
        }

        public void Dispose() { if (_h != IntPtr.Zero) { WlanCloseHandle(_h, IntPtr.Zero); _h = IntPtr.Zero; } }

        private void Check(int r, string what)
        {
            if (r == ERROR_SUCCESS) return;
            if (r == ERROR_ACCESS_DENIED) { Permission.Denied = true; Permission.Required = true; Permission.Detail = WifiLocation.Describe(); throw new WifiException(what + ": accesso negato (permesso di localizzazione di Windows)", r); }
            throw new WifiException($"{what}: errore {r}", r);
        }

        private static string State(int s) => s switch { 0 => "non pronta", 1 => "connessa", 2 => "ad hoc", 3 => "disconnessione", 4 => "non connessa", 5 => "associazione", 6 => "ricerca", 7 => "autenticazione", _ => "stato " + s };

        public List<WifiInterface> Interfaces()
        {
            Check(WlanEnumInterfaces(_h, IntPtr.Zero, out var p), "WlanEnumInterfaces");
            try
            {
                int n = Marshal.ReadInt32(p); var r = new List<WifiInterface>();
                for (int i = 0; i < n; i++)
                {
                    var e = p + 8 + i * 532;
                    var g = Marshal.PtrToStructure<Guid>(e);
                    r.Add(new WifiInterface { Id = g, Description = Marshal.PtrToStringUni(e + 16, 256).TrimEnd('\0'), State = State(Marshal.ReadInt32(e + 16 + 512)) });
                }
                return r;
            }
            finally { WlanFreeMemory(p); }
        }

        public async Task<List<WifiAp>> ScanAsync(Guid iface, bool trigger, CancellationToken ct)
        {
            if (trigger)
            {
                var g = iface; var r = WlanScan(_h, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (r == ERROR_ACCESS_DENIED) Check(r, "WlanScan");
                if (r == ERROR_SUCCESS) await Task.Delay(4000, ct).ConfigureAwait(false);   // la scansione termina in 2-4 s (Windows la limita a una ogni pochi secondi)
            }
            var cur = SafeCurrent(iface);
            var gg = iface;
            Check(WlanGetNetworkBssList(_h, ref gg, IntPtr.Zero, 3, false, IntPtr.Zero, out var p), "WlanGetNetworkBssList");
            var list = new List<WifiAp>();
            try
            {
                int n = Marshal.ReadInt32(p + 4);
                for (int i = 0; i < n; i++)
                {
                    var e = p + 8 + i * 360;
                    int ssidLen = Math.Min(32, Marshal.ReadInt32(e)); var ssid = new byte[ssidLen]; Marshal.Copy(e + 4, ssid, 0, ssidLen);
                    var mac = new byte[6]; Marshal.Copy(e + 40, mac, 0, 6);
                    var ap = new WifiAp
                    {
                        Bssid = string.Join(":", mac.Select(b => b.ToString("X2"))),
                        Rssi = Marshal.ReadInt32(e + 56), Quality = Marshal.ReadInt32(e + 60),
                        BeaconMs = (int)Math.Round((ushort)Marshal.ReadInt16(e + 66) * 1.024),
                        FreqMHz = Marshal.ReadInt32(e + 92) / 1000,
                        Ssid = System.Text.Encoding.UTF8.GetString(ssid)
                    };
                    var cap = (ushort)Marshal.ReadInt16(e + 88);
                    int ieOff = Marshal.ReadInt32(e + 352), ieSize = Marshal.ReadInt32(e + 356);
                    var ies = new byte[Math.Max(0, Math.Min(ieSize, 8192))]; if (ies.Length > 0) Marshal.Copy(e + ieOff, ies, 0, ies.Length);
                    WifiIe.Decode(ap, ies, cap);
                    if (ap.Ssid.Length == 0 && ssidLen > 0) ap.Ssid = System.Text.Encoding.UTF8.GetString(ssid);
                    ap.Vendor = _vendor(ap.Bssid);
                    ap.Connected = cur.Connected && cur.Bssid.Equals(ap.Bssid, StringComparison.OrdinalIgnoreCase);
                    list.Add(ap);
                }
            }
            finally { WlanFreeMemory(p); }
            Permission.Denied = false;
            return list;
        }

        private WifiConnection SafeCurrent(Guid iface) { try { return Current(iface); } catch { return new WifiConnection(); } }

        public WifiConnection Current(Guid iface)
        {
            var g = iface;
            var r = WlanQueryInterface(_h, ref g, 7 /* wlan_intf_opcode_current_connection */, IntPtr.Zero, out _, out var p, out _);
            if (r == 5023 /* ERROR_INVALID_STATE: non connessa */ || r == 1168) return new WifiConnection { State = "non connessa" };
            Check(r, "WlanQueryInterface");
            try
            {
                var c = new WifiConnection { State = State(Marshal.ReadInt32(p)), Profile = Marshal.PtrToStringUni(p + 8, 256).TrimEnd('\0') };
                var a = p + 520;
                int sl = Math.Min(32, Marshal.ReadInt32(a)); var ss = new byte[sl]; Marshal.Copy(a + 4, ss, 0, sl); c.Ssid = System.Text.Encoding.UTF8.GetString(ss);
                var mac = new byte[6]; Marshal.Copy(a + 40, mac, 0, 6); c.Bssid = string.Join(":", mac.Select(b => b.ToString("X2")));
                int phy = Marshal.ReadInt32(a + 48); c.Phy = phy switch { 4 => "802.11a", 5 => "802.11b", 6 => "802.11g", 7 => "802.11n", 8 => "802.11ac", 9 => "802.11ad", 10 => "802.11ax", 11 => "802.11be", _ => "PHY " + phy };
                c.SignalQuality = Marshal.ReadInt32(a + 56); c.RxKbps = Marshal.ReadInt32(a + 60); c.TxKbps = Marshal.ReadInt32(a + 64);
                var s = p + 588; int auth = Marshal.ReadInt32(s + 8), ciph = Marshal.ReadInt32(s + 12);
                c.Auth = auth switch { 1 => "Aperta", 2 => "Chiave condivisa", 3 => "WPA-Enterprise", 4 => "WPA-Personal", 6 => "WPA2-Enterprise", 7 => "WPA2-Personal", 8 => "WPA3-Enterprise 192", 9 => "WPA3-Personal (SAE)", 10 => "OWE", 11 => "WPA3-Enterprise", _ => "autenticazione " + auth };
                c.Cipher = ciph switch { 0 => "nessuno", 1 => "WEP-40", 2 => "TKIP", 4 => "CCMP", 5 => "WEP-104", 6 => "BIP", 8 => "GCMP", 9 => "GCMP-256", 10 => "CCMP-256", 0x100 => "WPA-gruppo", 0x101 => "WEP", _ => "cifrario " + ciph };
                if (!c.Connected) { c.Ssid = ""; c.Bssid = ""; }
                return c;
            }
            finally { WlanFreeMemory(p); }
        }

        public List<string> Profiles(Guid iface)
        {
            var g = iface; Check(WlanGetProfileList(_h, ref g, IntPtr.Zero, out var p), "WlanGetProfileList");
            try { int n = Marshal.ReadInt32(p); var r = new List<string>(); for (int i = 0; i < n; i++) r.Add(Marshal.PtrToStringUni(p + 8 + i * 516, 256).TrimEnd('\0')); return r; }
            finally { WlanFreeMemory(p); }
        }

        /// <summary>Connessione con un profilo GIÀ salvato in Windows (nessuna password gestita dal programma). bssid ignorato: Windows sceglie l'AP.</summary>
        public (bool ok, string msg) Connect(Guid iface, string profile, string? bssid)
        {
            var g = iface; var cp = new ConnParams { Mode = 0, Profile = profile, BssType = 1 };
            var r = WlanConnect(_h, ref g, ref cp, IntPtr.Zero);
            if (r == ERROR_ACCESS_DENIED) { Permission.Denied = true; return (false, "accesso negato (permesso di localizzazione di Windows o criteri di sistema)"); }
            return r == 0 ? (true, $"Connessione al profilo «{profile}» avviata (l'esito si vede dopo qualche secondo).") : (false, "WlanConnect: errore " + r);
        }

        public (bool ok, string msg) Disconnect(Guid iface)
        {
            var g = iface; var r = WlanDisconnect(_h, ref g, IntPtr.Zero);
            return r == 0 ? (true, "Disconnessione richiesta.") : (false, "WlanDisconnect: errore " + r);
        }
    }

    /// <summary>Rilevamento del requisito di localizzazione di Windows 11 24H2 (build 26100+) e stato dei consensi nel registro. Non legge la posizione.</summary>
    public static class WifiLocation
    {
        public static bool Is24H2OrLater() => OperatingSystem.IsWindows() && Environment.OSVersion.Version.Major >= 10 && Environment.OSVersion.Version.Build >= 26100;
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";

        public static string? Read(bool machine, string sub = "")
        {
            if (!OperatingSystem.IsWindows()) return null;
            try
            {
                using var root = machine ? Microsoft.Win32.Registry.LocalMachine : Microsoft.Win32.Registry.CurrentUser;
                using var k = root.OpenSubKey(Key + (sub.Length > 0 ? "\\" + sub : ""));
                return k?.GetValue("Value") as string;
            }
            catch { return null; }
        }

        /// <summary>Consenso negato in uno dei tre interruttori: servizio di localizzazione, app, app desktop.</summary>
        public static bool DeniedInRegistry() => Read(true) == "Deny" || Read(false) == "Deny" || Read(false, "NonPackaged") == "Deny";

        public static string Describe()
        {
            if (!OperatingSystem.IsWindows()) return "";
            string V(string? v) => v == "Allow" ? "attivo" : v == "Deny" ? "SPENTO" : "non impostato";
            return $"Windows build {Environment.OSVersion.Version.Build}{(Is24H2OrLater() ? " (24H2 o successiva: permesso richiesto)" : "")} · servizio di localizzazione {V(Read(true))} · accesso app {V(Read(false))} · app desktop {V(Read(false, "NonPackaged"))}";
        }

        /// <summary>Pagina delle impostazioni da aprire (con ILauncher.OpenUrl, su clic dell'utente).</summary>
        public const string SettingsUri = "ms-settings:privacy-location";
    }
}
