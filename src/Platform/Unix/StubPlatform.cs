// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Platform.Unix
{
    /// <summary>
    /// Linux e macOS: IN ATTESA (decisione del 27/11/2026: per ora solo Windows). Stub che dichiarano "non disponibile".
    /// Implementazioni previste (PROGETTO.md §2.3): credenziali Keychain (Security.framework) / libsecret (secret-tool, segreto su stdin);
    /// schede networksetup / nmcli (ArgumentList, senza shell); ARP "arp -an" / /proc/net/arp; Wi-Fi airport/CoreWLAN / nmcli dev wifi;
    /// privilegi geteuid()==0, elevazione con osascript "with administrator privileges" / pkexec.
    /// </summary>
    internal sealed class StubPlatform : IPlatform, ICredentialStore, INicConfigurator, IArpResolver, IWifiSurvey, IPrivileges, ILauncher, ISerialPorts, INetMaintenance
    {
        public string Name { get; }
        public StubPlatform(string name) { Name = name; }
        public ICredentialStore Credentials => this;
        public INicConfigurator Nic => this;
        public IArpResolver Arp => this;
        public IWifiSurvey Wifi => this;
        public IPrivileges Privileges => this;
        public ILauncher Launcher => this;
        public ISerialPorts SerialPorts => this;
        public INetMaintenance Maintenance => this;

        bool INetMaintenance.IsAvailable => false;
        private Task<(bool, string)> Na(string f) => Task.FromResult((false, new NotAvailableException(f, Name).Message));
        public Task<(bool ok, string output)> FlushArpAsync() => Na("Svuota cache ARP");
        public Task<(bool ok, string output)> PktmonAsync(bool start, string etl, string pcap) => Na("Cattura LLDP/CDP (pktmon)");
        public Task<(bool ok, string output)> PktmonVoipAsync(string etl) => Na("Cattura VoIP (pktmon)");
        public Task<(bool ok, string output)> PktmonL2Async(string etl) => Na("Cattura conflitti IP e VLAN (pktmon)");
        public Task<(bool ok, string output)> NetworkResetAsync() => Na("Reset dello stack di rete");
        public Task<(bool ok, string output)> WifiProfilesAsync() => Task.Run(() =>
        {
            var o = RunUnix("nmcli", "-t", "-f", "NAME,TYPE", "connection", "show");
            if (string.IsNullOrWhiteSpace(o)) return (false, "nmcli non disponibile o nessun profilo Wi-Fi salvato.");
            var wifi = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(o.Split('\n'), l => l.Contains("802-11-wireless", StringComparison.OrdinalIgnoreCase)));
            return (true, wifi.Count > 0 ? string.Join("\n", System.Linq.Enumerable.Select(wifi, l => l.Split(':')[0])) : "Nessun profilo Wi-Fi salvato in NetworkManager.");
        });
        public Task<string> SnapshotAsync() => Task.FromResult("");
        public string HostsPath => "/etc/hosts";
        public string ReadHosts() { try { return System.IO.File.ReadAllText(HostsPath); } catch { return ""; } }
        public Task<(bool ok, string output)> WriteHostsAsync(string content) => Na("Modifica del file hosts");
        public Task<(bool ok, string output)> FirewallOpenAsync(int port) => Na("Regola del firewall");
        public Task<(bool ok, string output)> FirewallCloseAsync() => Na("Regola del firewall");
        public bool OpenSystemTool(string exe, string arg)
        {
            try
            {
                if (exe == "linux-net") return TryStart("nm-connection-editor") || TryStart("gnome-control-center", "network");
                if (exe == "linux-fw") return TryStart("gufw") || TryStart("x-terminal-emulator", "-e", "sh -c 'ufw status || nft list ruleset; read _'");
                return false;
            }
            catch { return false; }
        }
        public string? OpenConsoleTool(string id, bool admin)
        {
            if (id == "net-settings") return OpenSystemTool("linux-net", "") ? null : "nessun pannello di rete grafico trovato (nm-connection-editor / gnome-control-center)";
            if (id == "firewall") return OpenSystemTool("linux-fw", "") ? null : "nessun pannello firewall grafico trovato (gufw)";
            if (id == "terminal") return (TryStart("x-terminal-emulator") || TryStart("gnome-terminal") || TryStart("konsole") || TryStart("xterm")) ? null : "nessun emulatore di terminale trovato";
            return "strumento non disponibile su " + Name;
        }
        private static bool TryStart(string file, params string[] args)
        {
            try { var psi = new ProcessStartInfo(file) { UseShellExecute = false }; foreach (var a in args) psi.ArgumentList.Add(a); return Process.Start(psi) != null; } catch { return false; }
        }
        private static string? RunUnix(string file, params string[] args)
        {
            try { var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true }; foreach (var a in args) psi.ArgumentList.Add(a); using var p = Process.Start(psi); if (p == null) return null; var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000); return o; } catch { return null; }
        }
        public IReadOnlyList<(string port, string description)> List() => System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(System.IO.Ports.SerialPort.GetPortNames(), p => (p, "")));

        bool ICredentialStore.IsAvailable => false;
        public string BackendName => "non disponibile su " + Name;
        public void Save(string name, string user, string secret) => throw new NotAvailableException("Archivio credenziali", Name);
        public string? Read(string name) => null;
        public bool Delete(string name) => false;

        bool INicConfigurator.IsAvailable => false;
        public Task<int?> GetVlanIdAsync(string nic) => Task.FromResult<int?>(null);
        public Task<bool?> GetIpv6EnabledAsync(string nic) => Task.FromResult<bool?>(null);
        public Task<List<Core.NicAdapterState>?> GetAdapterStatesAsync() => Task.FromResult<List<Core.NicAdapterState>?>(null);
        public Task<(bool ok, string output)> SetAdminStateAsync(string nic, bool enable) => Task.FromResult((false, "Non disponibile su questo sistema in questa versione."));
        public IReadOnlyList<string> Preview(string nic, NicProfile p) => p.BuildLinuxCommands(nic);
        public Task<(bool ok, string output)> ApplyAsync(string nic, NicProfile p) => Task.FromResult((false, new NotAvailableException("Configurazione schede", Name).Message));
        public Task<(bool ok, string output)> RenewDhcpAsync(string nic) => Task.FromResult((false, new NotAvailableException("Rinnovo DHCP", Name).Message));
        public Task<string> FlushDnsAsync() => Task.FromResult(new NotAvailableException("Svuota cache DNS", Name).Message);

        bool IArpResolver.IsAvailable => false;
        public string Resolve(uint ip) => "";
        /// <summary>Linux (sviluppo e prove): /proc/net/arp in sola lettura.</summary>
        public System.Collections.Generic.IReadOnlyDictionary<uint, string>? ReadTable()
        {
            try { return System.IO.File.Exists("/proc/net/arp") ? ISinapsiNetworking.Core.ArpTable.ParseProcNetArp(System.IO.File.ReadAllText("/proc/net/arp")) : null; }
            catch { return null; }
        }

        bool IWifiSurvey.IsAvailable => false;
        public Task<IReadOnlyList<WifiNetwork>> ScanAsync() => Task.FromResult<IReadOnlyList<WifiNetwork>>(Array.Empty<WifiNetwork>());

        public bool IsElevated => false;
        public string HowToElevate => "";

        public void OpenUrl(string url) { try { Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open", url) { UseShellExecute = false }); } catch { } }
        public void OpenFolder(string path) => OpenUrl(path);
        public void OpenFile(string path) => Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { path }, UseShellExecute = false });
        public void RevealFile(string path) => Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { System.IO.Path.GetDirectoryName(path) ?? path }, UseShellExecute = false });
    }

#if MOCKUP
    /// <summary>
    /// Solo banco di prova (MOCKUP), su Linux: risolutori ARP che imitano il comportamento delle piattaforme.
    /// "tabella": legge /proc/net/arp (come GetIpNetTable / arp -an letti una volta).
    /// "sendarp": imita SendARP di Windows: chiamata BLOCCANTE che attende la risposta ARP fino a NK_ARP_MS ms (predefinito 1000) se l'host non risponde.
    /// "processo": imita macOS di prima: un processo esterno per ogni host (qui "cat /proc/net/arp").
    /// </summary>
    internal sealed class ProvaArp : Platform.IArpResolver
    {
        private readonly string _mode; private readonly int _waitMs;
        public ProvaArp(string m) { _mode = m; _waitMs = int.TryParse(Environment.GetEnvironmentVariable("NK_ARP_MS"), out var w) ? w : 1000; }
        public bool IsAvailable => _mode != "senza";
        private static string Lookup(string text, uint ip)
        {
            var dotted = ISinapsiNetworking.Core.Ipv4Subnet.ToIp(ip);
            foreach (var l in text.Split('\n')) { var f = l.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (f.Length >= 4 && f[0] == dotted && f[2] == "0x2") return f[3].ToUpperInvariant(); }
            return "";
        }
        public string Resolve(uint ip)
        {
            if (_mode == "processo")
            {
                var psi = new System.Diagnostics.ProcessStartInfo("cat", "/proc/net/arp") { RedirectStandardOutput = true, UseShellExecute = false };
                using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(); return Lookup(o, ip);
            }
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                var m = Lookup(System.IO.File.ReadAllText("/proc/net/arp"), ip);
                if (m.Length > 0 || _mode != "sendarp" || sw.ElapsedMilliseconds > _waitMs) return m;
                System.Threading.Thread.Sleep(50);
            }
        }
        /// <summary>Lettura in blocco (dalla alpha8): "tabella"/"sendarp" = /proc/net/arp come GetIpNetTable; "processo" = un processo
        /// per lettura come «arp -an» su macOS; "senza" = tabella non disponibile (si usa il controllo TCP).</summary>
        public System.Collections.Generic.IReadOnlyDictionary<uint, string>? ReadTable()
        {
            if (_mode == "senza") return null;
            if (_mode == "processo")
            {
                var psi = new System.Diagnostics.ProcessStartInfo("cat", "/proc/net/arp") { RedirectStandardOutput = true, UseShellExecute = false };
                using var pr = System.Diagnostics.Process.Start(psi)!; var o = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(); return ISinapsiNetworking.Core.ArpTable.ParseProcNetArp(o);
            }
            return ISinapsiNetworking.Core.ArpTable.ParseProcNetArp(System.IO.File.ReadAllText("/proc/net/arp"));
        }
    }
#endif
}

namespace ISinapsiNetworking.Platform.Unix
{
    /// <summary>Esecuzione di un'utilità di sistema con argomenti separati (niente shell), stdout come testo. Usata dal test cavo per «ping».</summary>
    public static class UnixTool
    {
        public static async Task<string?> RunAsync(string file, IReadOnlyList<string> args)
        {
            var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return null;
            var o = await p.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            await p.WaitForExitAsync().ConfigureAwait(false);
            return o;
        }
    }
}
