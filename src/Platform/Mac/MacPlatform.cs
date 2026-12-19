// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Platform.Mac
{
    /// <summary>
    /// macOS (alpha7): letture senza privilegi (interfacce, ARP, porte /dev/cu.*, eventuale rete Wi-Fi associata).
    /// Le modifiche allo stack, al file hosts, al firewall e alla configurazione delle schede restano disabilitate
    /// (richiedono l'amministratore) con un messaggio chiaro. Credenziali nel Portachiavi via Security.framework
    /// (nessun segreto in riga di comando).
    /// </summary>
    [SupportedOSPlatform("macos")]
    internal sealed class MacPlatform : IPlatform, IPrivileges, ILauncher, IArpResolver, IWifiSurvey, ISerialPorts, INicConfigurator, INetMaintenance
    {
        public string Name => "macOS";
        public ICredentialStore Credentials { get; } = new MacCredentialStore();
        public INicConfigurator Nic => this;
        public IArpResolver Arp => this;
        public IWifiSurvey Wifi => this;
        public IPrivileges Privileges => this;
        public ILauncher Launcher => this;
        public ISerialPorts SerialPorts => this;
        public INetMaintenance Maintenance => this;

        public bool IsElevated { get { try { return geteuid() == 0; } catch { return false; } } }
        public string HowToElevate => "Su macOS le modifiche di sistema (schede, hosts, firewall, reset) richiedono l'amministratore; in questa versione sono disabilitate. Le interfacce e la tabella ARP si possono consultare in sola lettura.";

        [DllImport("libc")] private static extern uint geteuid();

        // ---- seriali: /dev/cu.* (chiamate in uscita; /dev/tty.* è l'equivalente «in ingresso»)
        public IReadOnlyList<(string port, string description)> List()
        {
            var r = new List<(string, string)>();
            try
            {
                foreach (var p in Directory.GetFiles("/dev", "cu.*").OrderBy(x => x, StringComparer.Ordinal))
                    r.Add((p, "seriale " + Path.GetFileName(p)));
            }
            catch { }
            return r;
        }

        // ---- ARP in sola lettura: «arp -an» (sysctl net.link.ether.inet se arp non c'è)
        bool IArpResolver.IsAvailable => true;
        public string Resolve(uint ip)
        {
            var dotted = Ipv4Subnet.ToIPAddress(ip).ToString();
            var outp = Run("/usr/sbin/arp", "-an") ?? Run("/usr/sbin/arp", "-n", dotted) ?? "";
            foreach (var line in outp.Split('\n'))
            {
                // ? (192.168.1.1) at aa:bb:cc:dd:ee:ff on en0 ...
                var m = Regex.Match(line, @"\(" + Regex.Escape(dotted) + @"\)\s+at\s+([0-9a-fA-F:.-]+)");
                if (!m.Success) m = Regex.Match(line, Regex.Escape(dotted) + @"\s+.*?([0-9a-fA-F]{1,2}([:\-])(?:[0-9a-fA-F]{1,2}\2){4}[0-9a-fA-F]{1,2})");
                if (!m.Success) continue;
                var raw = m.Groups[1].Value.Replace("-", ":");
                if (raw.IndexOf("incomplete", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                try { return WakeOnLan.FormatMac(raw.Split(':').Select(b => Convert.ToByte(b, 16)).ToArray()); } catch { }
            }
            return "";
        }

        /// <summary>Un solo «arp -an» per tutta la scansione (prima: un processo per ogni host).</summary>
        public System.Collections.Generic.IReadOnlyDictionary<uint, string>? ReadTable()
        {
            var outp = Run("/usr/sbin/arp", "-an");
            return outp == null ? null : ISinapsiNetworking.Core.ArpTable.ParseArpAn(outp);
        }

        // ---- Wi-Fi: rete associata da system_profiler / wdutil (la scansione completa può richiedere il permesso Posizione)
        bool IWifiSurvey.IsAvailable => File.Exists("/usr/sbin/system_profiler") || File.Exists("/usr/bin/wdutil");
        public Task<IReadOnlyList<WifiNetwork>> ScanAsync() => Task.Run(() => (IReadOnlyList<WifiNetwork>)ReadWifi().ToList());

        private static IEnumerable<WifiNetwork> ReadWifi()
        {
            var text = Run("/usr/sbin/system_profiler", "SPAirPortDataType", "-detailLevel", "basic")
                    ?? Run("/usr/bin/wdutil", "info")
                    ?? "";
            if (text.Length == 0) yield break;
            string ssid = "", bssid = "", sec = "", band = "";
            int ch = 0, signal = 0;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.Trim();
                var kv = line.Split(':', 2);
                if (kv.Length != 2) continue;
                var k = kv[0].Trim(); var v = kv[1].Trim();
                if (k.Equals("SSID", StringComparison.OrdinalIgnoreCase) || k.Equals("Current Network", StringComparison.OrdinalIgnoreCase)) ssid = v;
                else if (k.Equals("BSSID", StringComparison.OrdinalIgnoreCase) || k.Equals("MAC Address", StringComparison.OrdinalIgnoreCase)) bssid = v;
                else if (k.StartsWith("Channel", StringComparison.OrdinalIgnoreCase)) int.TryParse(Regex.Match(v, @"\d+").Value, out ch);
                else if (k.IndexOf("Signal", StringComparison.OrdinalIgnoreCase) >= 0 || k.IndexOf("RSSI", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var n = Regex.Match(v, @"-?\d+");
                    if (n.Success && int.TryParse(n.Value, out var rssi))
                        signal = rssi <= 0 ? Math.Max(0, Math.Min(100, 2 * (rssi + 100))) : Math.Max(0, Math.Min(100, rssi));
                }
                else if (k.IndexOf("Security", StringComparison.OrdinalIgnoreCase) >= 0 || k.IndexOf("PHY", StringComparison.OrdinalIgnoreCase) >= 0) sec = v;
                else if (k.Equals("Band", StringComparison.OrdinalIgnoreCase) || k.IndexOf("GHz", StringComparison.Ordinal) >= 0) band = v;
            }
            if (ssid.Length > 0) yield return new WifiNetwork { Ssid = ssid, Bssid = bssid, Channel = ch, SignalPercent = signal, Security = sec, Band = band };
        }

        // ---- schede: sola lettura. Le modifiche (networksetup) richiedono admin: disabilitate.
        bool INicConfigurator.IsAvailable => false;
        public string BackendName => "disabilitata su macOS in questa versione (networksetup richiede l'amministratore)";
        public IReadOnlyList<string> Preview(string nic, NicProfile p) => p.BuildMacCommands(nic);
        public Task<(bool ok, string output)> ApplyAsync(string nic, NicProfile p) => Deny("Configurazione della scheda di rete");
        public Task<(bool ok, string output)> RenewDhcpAsync(string nic) => Deny("Rinnovo DHCP");
        public Task<string> FlushDnsAsync() => Task.FromResult("Svuota cache DNS su macOS richiede l'amministratore (dscacheutil / mDNSResponder). In questa versione è disabilitato.");
        public Task<int?> GetVlanIdAsync(string nic) => Task.FromResult<int?>(null);
        public Task<bool?> GetIpv6EnabledAsync(string nic) => Task.FromResult<bool?>(null);
        public Task<List<NicAdapterState>?> GetAdapterStatesAsync() => Task.FromResult<List<NicAdapterState>?>(null);
        public Task<(bool ok, string output)> SetAdminStateAsync(string nic, bool enable) => Deny("Attivazione o disattivazione della scheda");

        // ---- manutenzione: stesse modifiche di sistema, disabilitate
        bool INetMaintenance.IsAvailable => false;
        public string HostsPath => "/etc/hosts";
        public string ReadHosts() { try { return File.ReadAllText(HostsPath); } catch { return ""; } }
        public Task<(bool ok, string output)> FlushArpAsync() => Deny("Svuota cache ARP");
        public Task<(bool ok, string output)> PktmonAsync(bool start, string etl, string pcap) => Deny("Cattura LLDP/CDP (pktmon)");
        public Task<(bool ok, string output)> PktmonVoipAsync(string etl) => Deny("Cattura VoIP (pktmon)");
        public Task<(bool ok, string output)> PktmonL2Async(string etl) => Deny("Cattura conflitti IP e VLAN (pktmon)");
        public Task<(bool ok, string output)> NetworkResetAsync() => Deny("Reset dello stack di rete");
        public Task<(bool ok, string output)> WifiProfilesAsync() => Task.Run(() =>
        {
            var ports = ISinapsiNetworking.Net.MacWifiParser.ParseHardwarePorts(Run("/usr/sbin/networksetup", "-listallhardwareports"));
            var dev = ports.FirstOrDefault()?.Device ?? "en0";
            var outp = Run("/usr/sbin/networksetup", "-listpreferredwirelessnetworks", dev);
            if (string.IsNullOrWhiteSpace(outp)) return (false, "Nessun profilo Wi-Fi letto da networksetup su " + dev + ".");
            return (true, outp.Trim());
        });
        public Task<string> SnapshotAsync() => Task.FromResult("");
        public Task<(bool ok, string output)> WriteHostsAsync(string content) => Deny("Modifica del file hosts");
        public Task<(bool ok, string output)> FirewallOpenAsync(int port) => Deny("Regola del firewall");
        public Task<(bool ok, string output)> FirewallCloseAsync() => Deny("Regola del firewall");
        public bool OpenSystemTool(string exe, string arg)
        {
            try
            {
                if (exe == "open" && !string.IsNullOrWhiteSpace(arg))
                {
                    if (arg.StartsWith("-a ", StringComparison.Ordinal)) Open("-a", arg.Substring(3).Trim());
                    else Open(arg);
                    return true;
                }
                return false;
            }
            catch { return false; }
        }
        public string? OpenConsoleTool(string id, bool admin)
        {
            try
            {
                switch (id)
                {
                    case "net-settings": Open("x-apple.systempreferences:com.apple.Network-Settings.extension"); return null;
                    case "firewall": Open("x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Firewall"); return null;
                    case "terminal": Open("-a", "Terminal"); return null;
                    default: return "strumento non riconosciuto su macOS";
                }
            }
            catch (Exception ex) { return ex.Message; }
        }

        private static Task<(bool, string)> Deny(string what) =>
            Task.FromResult((false, what + " su macOS richiede privilegi di amministratore e in questa versione è disabilitata. Le interfacce e la tabella ARP si possono consultare in sola lettura."));

        // ---- apertura file/cartelle: «open» / «open -R» (equivalente di Explorer /select)
        public void OpenUrl(string url) => Open(url);
        public void OpenFolder(string path) => Open(path);
        public void OpenFile(string path) => Open(path);
        public void RevealFile(string path) => Open("-R", path);

        private static void Open(params string[] args)
        {
            var psi = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            Process.Start(psi);
        }

        internal static string? Run(string file, params string[] args)
        {
            try
            {
                if (!File.Exists(file)) return null;
                var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi);
                if (p == null) return null;
                var o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(4000);
                return o;
            }
            catch { return null; }
        }
    }

    /// <summary>Portachiavi utente (Security.framework). I segreti non passano mai per la riga di comando.</summary>
    [SupportedOSPlatform("macos")]
    internal sealed class MacCredentialStore : ICredentialStore
    {
        private const string Framework = "/System/Library/Frameworks/Security.framework/Security";
        public const string Prefix = Brand.Slug + ":";
        public bool IsAvailable => OperatingSystem.IsMacOS();
        public string BackendName => "Portachiavi di macOS";

        [DllImport(Framework, CallingConvention = CallingConvention.Cdecl)]
        private static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLen, byte[] service, uint accountLen, byte[] account, uint passLen, byte[] pass, IntPtr item);

        [DllImport(Framework, CallingConvention = CallingConvention.Cdecl)]
        private static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLen, byte[] service, uint accountLen, byte[] account, out uint passLen, out IntPtr pass, out IntPtr item);

        [DllImport(Framework, CallingConvention = CallingConvention.Cdecl)]
        private static extern int SecKeychainItemDelete(IntPtr item);

        [DllImport(Framework, CallingConvention = CallingConvention.Cdecl)]
        private static extern int SecKeychainItemFreeContent(IntPtr attr, IntPtr data);

        [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation", CallingConvention = CallingConvention.Cdecl)]
        private static extern void CFRelease(IntPtr cf);

        private static readonly int errSecSuccess = 0, errSecItemNotFound = -25300, errSecDuplicateItem = -25299;

        public void Save(string name, string user, string secret)
        {
            var svc = Enc(Prefix + name); var acc = Enc("nk"); var pwd = Enc(secret);
            var st = SecKeychainAddGenericPassword(IntPtr.Zero, (uint)svc.Length, svc, (uint)acc.Length, acc, (uint)pwd.Length, pwd, IntPtr.Zero);
            if (st == errSecDuplicateItem)
            {
                Delete(name);
                st = SecKeychainAddGenericPassword(IntPtr.Zero, (uint)svc.Length, svc, (uint)acc.Length, acc, (uint)pwd.Length, pwd, IntPtr.Zero);
            }
            Array.Clear(pwd, 0, pwd.Length);
            if (st != errSecSuccess) throw new InvalidOperationException("Impossibile salvare nel Portachiavi (codice " + st + ").");
        }

        public string? Read(string name)
        {
            var svc = Enc(Prefix + name); var acc = Enc("nk");
            var st = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)svc.Length, svc, (uint)acc.Length, acc, out var len, out var ptr, out var item);
            if (st == errSecItemNotFound) return null;
            if (st != errSecSuccess) throw new InvalidOperationException("Impossibile leggere dal Portachiavi (codice " + st + ").");
            try
            {
                if (ptr == IntPtr.Zero || len == 0) return "";
                var bytes = new byte[len];
                Marshal.Copy(ptr, bytes, 0, (int)len);
                var v = Encoding.UTF8.GetString(bytes);
                Array.Clear(bytes, 0, bytes.Length);
                return v;
            }
            finally
            {
                if (ptr != IntPtr.Zero) SecKeychainItemFreeContent(IntPtr.Zero, ptr);
                if (item != IntPtr.Zero) CFRelease(item);
            }
        }

        public bool Delete(string name)
        {
            var svc = Enc(Prefix + name); var acc = Enc("nk");
            var st = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)svc.Length, svc, (uint)acc.Length, acc, out var len, out var ptr, out var item);
            if (st == errSecItemNotFound) return false;
            if (st != errSecSuccess) return false;
            try
            {
                SecKeychainItemDelete(item);
                if (ptr != IntPtr.Zero) SecKeychainItemFreeContent(IntPtr.Zero, ptr);
                if (item != IntPtr.Zero) CFRelease(item);
                return true;
            }
            catch { return false; }
        }

        private static byte[] Enc(string s) => Encoding.UTF8.GetBytes(s ?? "");
    }
}
