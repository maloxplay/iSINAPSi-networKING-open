// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Net;

namespace ISinapsiNetworking.Platform.Mac
{
    /// <summary>
    /// 16.21 · Backend Wi-Fi nativo macOS basato su networksetup e system_profiler SPAirPortDataType -json.
    /// Non usa la posizione: informa chiaramente se macOS oscura gli SSID (&lt;redacted&gt;) per i permessi di Localizzazione.
    /// </summary>
    [SupportedOSPlatform("macos")]
    internal sealed class MacWifiSource : IWifiSource
    {
        private readonly Func<string, string> _vendor;
        private readonly Dictionary<Guid, string> _idToDev = new Dictionary<Guid, string>();
        private WifiConnection _lastConn = new WifiConnection { State = "non connessa" };

        public string Name => "macOS Wi-Fi (system_profiler / networksetup)";
        public bool IsSample => false;
        public WifiPermission Permission { get; } = new WifiPermission();

        public MacWifiSource(Func<string, string>? vendor = null)
        {
            _vendor = vendor ?? (_ => "");
        }

        private static Guid GuidForDevice(string dev)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes("mac-wifi:" + dev));
            var b = new byte[16];
            Array.Copy(hash, b, 16);
            return new Guid(b);
        }

        private string DeviceFor(Guid id) => _idToDev.TryGetValue(id, out var d) ? d : (_idToDev.Values.FirstOrDefault() ?? "en0");

        public List<WifiInterface> Interfaces()
        {
            _idToDev.Clear();
            var list = new List<WifiInterface>();
            var ports = MacWifiParser.ParseHardwarePorts(MacPlatform.Run("/usr/sbin/networksetup", "-listallhardwareports"));
            if (ports.Count == 0)
                ports.Add(new MacWifiParser.MacWifiDevice("Wi-Fi", "en0", ""));
            foreach (var p in ports)
            {
                var id = GuidForDevice(p.Device);
                _idToDev[id] = p.Device;
                var cur = MacWifiParser.ParseCurrentNetworkName(MacPlatform.Run("/usr/sbin/networksetup", "-getairportnetwork", p.Device));
                var state = cur.Length > 0 ? "connessa" : "attiva";
                list.Add(new WifiInterface { Id = id, Description = $"{p.HardwarePort} ({p.Device})", State = state });
            }
            return list;
        }

        public Task<List<WifiAp>> ScanAsync(Guid iface, bool trigger, CancellationToken ct) => Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var dev = DeviceFor(iface);
            var json = MacPlatform.Run("/usr/sbin/system_profiler", "SPAirPortDataType", "-json") ?? "";
            var parsed = MacWifiParser.ParseSystemProfilerJson(json, dev, _vendor);

            if (parsed.RedactedSsid)
            {
                Permission.Required = true;
                Permission.Denied = true;
                Permission.CustomText = "macOS oscura i nomi delle reti Wi-Fi («<redacted>») finché non abiliti i servizi di localizzazione per l'app. " +
                    "iSINAPSi | networKING NON usa la posizione: macOS lega però la lettura degli SSID a quel permesso. " +
                    "Apri Impostazioni di Sistema › Privacy e sicurezza › Localizzazione e consenti l'accesso, poi ripeti la scansione.";
            }
            else
            {
                Permission.Required = false;
                Permission.Denied = false;
                Permission.CustomText = "";
            }

            _lastConn = parsed.Connection;
            if (!_lastConn.Connected)
            {
                var name = MacWifiParser.ParseCurrentNetworkName(MacPlatform.Run("/usr/sbin/networksetup", "-getairportnetwork", dev));
                if (name.Length > 0 && name != "<redacted>")
                    _lastConn = new WifiConnection { State = "connessa", Ssid = name, Profile = name };
            }

            return parsed.Aps;
        }, ct);

        public WifiConnection Current(Guid iface) => _lastConn;

        public List<string> Profiles(Guid iface)
        {
            var dev = DeviceFor(iface);
            return MacWifiParser.ParsePreferredNetworks(MacPlatform.Run("/usr/sbin/networksetup", "-listpreferredwirelessnetworks", dev));
        }

        public (bool ok, string msg) Connect(Guid iface, string profile, string? bssid)
            => (false, "Su macOS la connessione a un profilo Wi-Fi richiede la selezione dalle Impostazioni di Sistema o dal menu Wi-Fi.");

        public (bool ok, string msg) Disconnect(Guid iface)
            => (false, "Su macOS la disconnessione dal Wi-Fi si esegue dal menu Wi-Fi di sistema.");
    }
}
