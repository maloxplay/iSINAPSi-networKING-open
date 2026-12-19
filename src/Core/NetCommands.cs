// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Comandi di manutenzione (porting della sezione RETE di iSINAPSi PCXX1): elenchi FISSI di eseguibili di System32 con argomenti
    /// documentati da Microsoft. L'istanza elevata li ricalcola da qui in base al modo: non esegue mai testo arbitrario.
    /// Regole anti-falsi positivi (come PCXX1 1.4.0-beta7): niente PowerShell nascosto o con criteri aggirati, niente lettura delle
    /// chiavi Wi-Fi, niente terminazione forzata di processi, nessuna azione all'avvio (tutto parte da un clic con conferma).
    /// </summary>
    public static class NetCommands
    {
        /// <summary>Preset DNS rapidi (come PCXX1): vuoto = DNS automatici (DHCP).</summary>
        public static readonly (string name, string dns1, string dns2)[] DnsPresets =
        {
            ("Cloudflare", "1.1.1.1", "1.0.0.1"), ("Google", "8.8.8.8", "8.8.4.4"), ("Quad9", "9.9.9.9", "149.112.112.112"), ("DNS automatici", "", ""),
        };

        /// <summary>Svuota la cache ARP (Neighbor cache IPv4): netsh interface ip delete arpcache. Richiede amministratore.</summary>
        /// <summary>alpha14: cattura LLDP/CDP passiva con pktmon (strumento di sistema Microsoft). I percorsi sono validati (cartella dati, estensione, niente virgolette).</summary>
        public static bool IsSafeCapturePath(string path, string dataRoot, string ext) =>
            path.Length > 0 && path.IndexOfAny(new[] { '"', '\r', '\n', '%', '&', '|', '<', '>', '^' }) < 0 && path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)
            && dataRoot.Length > 0 && System.IO.Path.GetFullPath(path).StartsWith(System.IO.Path.GetFullPath(dataRoot).TrimEnd('\\', '/') , StringComparison.OrdinalIgnoreCase);
        public static List<string> PktmonStart(string etl) => new List<string> { "pktmon stop", "pktmon filter remove", "pktmon filter add LLDP -d 0x88CC", "pktmon filter add CDP -m 01-00-0C-CC-CC-CC", $"pktmon start --capture --pkt-size 0 --file-name \"{etl}\"" };
        /// <summary>alpha14.2: cattura VoIP (SIP/RTP): solo UDP, pacchetti interi; l'arresto è lo stesso di LLDP/CDP.</summary>
        public static List<string> PktmonVoipStart(string etl) => new List<string> { "pktmon stop", "pktmon filter remove", "pktmon filter add iSINAPSi-VoIP -t UDP", $"pktmon start --capture --pkt-size 0 --file-name \"{etl}\"" };
        /// <summary>16.11 fix: cattura di livello 2 (conflitti IP e VLAN): ARP, LLDP, CDP e frame marcati 802.1Q/802.1ad, pacchetti interi.</summary>
        public static List<string> PktmonL2Start(string etl) => new List<string> { "pktmon stop", "pktmon filter remove", "pktmon filter add ARP -d 0x0806", "pktmon filter add LLDP -d 0x88CC", "pktmon filter add CDP -m 01-00-0C-CC-CC-CC", "pktmon filter add VLAN -d 0x8100", "pktmon filter add QinQ -d 0x88A8", $"pktmon start --capture --pkt-size 0 --file-name \"{etl}\"" };
        public static List<string> PktmonStop(string etl, string pcap) => new List<string> { "pktmon stop", $"pktmon etl2pcap \"{etl}\" --out \"{pcap}\"", "pktmon filter remove" };

        public static List<string> FlushArp() => new List<string> { "netsh interface ip delete arpcache" };

        /// <summary>
        /// Reset dello stack di rete: netsh winsock reset, netsh int ip reset, ipconfig /flushdns, /release, /renew (come PCXX1).
        /// Le impostazioni IP statiche vanno reinserite; serve il riavvio. Prima del reset l'app salva una fotografia della configurazione.
        /// </summary>
        public static List<string> NetworkReset() => new List<string> { "netsh winsock reset", "netsh int ip reset", "ipconfig /flushdns", "ipconfig /release", "ipconfig /renew" };

        /// <summary>Profili Wi-Fi salvati (sola lettura, senza chiavi): netsh wlan show profiles.</summary>
        public const string WifiProfilesArgs = "wlan show profiles";
        /// <summary>Pagina di Windows dove il proprietario vede la chiave Wi-Fi: l'app non la legge.</summary>
        public const string WifiSettingsUri = "ms-settings:network-wifisettings";

        /// <summary>Collegamenti rapidi Windows: (testo pulito, eseguibile di System32, argomento).</summary>
        public static readonly (string text, string exe, string arg)[] Shortcuts =
        {
            ("Connessioni di rete", "control.exe", "ncpa.cpl"),
            ("Windows Defender Firewall", "control.exe", "firewall.cpl"),
            ("Firewall: impostazioni avanzate", "mmc.exe", "wf.msc"),
            ("Centro connessioni di rete", "control.exe", "/name Microsoft.NetworkAndSharingCenter"),
        };

        /// <summary>16.21 · Collegamenti rapidi macOS.</summary>
        public static readonly (string text, string exe, string arg)[] MacShortcuts =
        {
            ("Impostazioni di rete", "open", "x-apple.systempreferences:com.apple.Network-Settings.extension"),
            ("Firewall macOS", "open", "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Firewall"),
            ("Impostazioni Wi-Fi", "open", "x-apple.systempreferences:com.apple.wifi-settings-extension"),
        };

        /// <summary>16.21 · Collegamenti rapidi Linux.</summary>
        public static readonly (string text, string exe, string arg)[] LinuxShortcuts =
        {
            ("Impostazioni di rete", "linux-net", ""),
            ("Stato firewall", "linux-fw", ""),
        };

        public static (string text, string exe, string arg)[] ShortcutsForPlatform() =>
            OperatingSystem.IsMacOS() ? MacShortcuts : OperatingSystem.IsLinux() ? LinuxShortcuts : Shortcuts;

        public const string MacWifiSettingsUri = "x-apple.systempreferences:com.apple.wifi-settings-extension";
        public static string WifiSettingsUriForPlatform() => OperatingSystem.IsMacOS() ? MacWifiSettingsUri : WifiSettingsUri;

        /// <summary>alpha16 · sezione STRUMENTI Windows.</summary>
        public static readonly (string id, string text, string exe, string args)[] ConsoleTools =
        {
            ("ncpa", "Connessioni di rete", "control.exe", "ncpa.cpl"),
            ("cmd", "Prompt dei comandi", "cmd.exe", ""),
            ("powershell", "Windows PowerShell", @"WindowsPowerShell\v1.0\powershell.exe", ""),
        };

        /// <summary>16.21 · sezione STRUMENTI macOS.</summary>
        public static readonly (string id, string text, string exe, string args)[] MacConsoleTools =
        {
            ("net-settings", "Impostazioni di rete", "open", "x-apple.systempreferences:com.apple.Network-Settings.extension"),
            ("firewall", "Firewall macOS", "open", "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension?Firewall"),
            ("terminal", "Terminale", "open", "-a Terminal"),
        };

        /// <summary>16.21 · sezione STRUMENTI Linux.</summary>
        public static readonly (string id, string text, string exe, string args)[] LinuxConsoleTools =
        {
            ("net-settings", "Impostazioni di rete", "linux-net", ""),
            ("terminal", "Terminale", "linux-term", ""),
            ("firewall", "Stato firewall", "linux-fw", ""),
        };

        public static (string id, string text, string exe, string args)[] ConsoleToolsForPlatform() =>
            OperatingSystem.IsMacOS() ? MacConsoleTools : OperatingSystem.IsLinux() ? LinuxConsoleTools : ConsoleTools;
        /// <summary>Cartella «Connessioni di rete» per explorer.exe (CLSID della shell), usata per aprirla senza privilegi.</summary>
        public const string NetworkConnectionsShell = "shell:::{7007ACC7-3202-11D1-AAD2-00805FC1270E}";

        // ---------------- Firewall temporaneo per lo speed test LAN
        public const string FirewallRuleName = "iSINAPSi networKING speed test LAN (temporanea)";

        public static bool IsValidPort(int port) => port >= 1024 && port <= 65535;

        /// <summary>
        /// Regole in ingresso limitate a porta, protocollo, programma e profili privato/dominio (mai pubblico):
        /// netsh advfirewall firewall add rule (Microsoft Learn, "Netsh AdvFirewall Firewall Commands").
        /// </summary>
        public static List<string> FirewallOpen(int port, string program)
        {
            if (!IsValidPort(port)) throw new ArgumentException("Porta non valida (1024-65535).");
            if (string.IsNullOrWhiteSpace(program) || program.IndexOfAny(new[] { '"', '\r', '\n', '%' }) >= 0) throw new ArgumentException("Percorso del programma non utilizzabile.");
            var p = port.ToString(CultureInfo.InvariantCulture);
            return new List<string>
            {
                $"netsh advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow protocol=TCP localport={p} profile=private,domain program=\"{program}\" enable=yes",
                $"netsh advfirewall firewall add rule name=\"{FirewallRuleName}\" dir=in action=allow protocol=UDP localport={p} profile=private,domain program=\"{program}\" enable=yes",
            };
        }

        /// <summary>Rimuove tutte le regole con il nome fisso (anche residui di sessioni precedenti).</summary>
        public static List<string> FirewallClose() => new List<string> { $"netsh advfirewall firewall delete rule name=\"{FirewallRuleName}\"" };

        // ---------------- File hosts
        public const int HostsMaxBytes = 1024 * 1024;

        /// <summary>Controlli sul nuovo contenuto del file hosts: dimensione, caratteri, righe con IP valido seguito da almeno un nome.</summary>
        public static List<string> ValidateHosts(string? text)
        {
            var e = new List<string>();
            var t = text ?? "";
            if (Encoding.UTF8.GetByteCount(t) > HostsMaxBytes) e.Add("File hosts oltre 1 MB.");
            if (t.IndexOf('\0') >= 0) e.Add("Il testo contiene caratteri nulli.");
            int n = 0;
            foreach (var raw in t.Replace("\r", "").Split('\n'))
            {
                n++;
                var l = raw; var hash = l.IndexOf('#'); if (hash >= 0) l = l.Substring(0, hash);
                l = l.Trim(); if (l.Length == 0) continue;
                var f = l.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (!System.Net.IPAddress.TryParse(f[0], out _)) { e.Add($"Riga {n}: «{f[0]}» non è un indirizzo IP."); continue; }
                if (f.Length < 2) { e.Add($"Riga {n}: manca il nome dopo l'indirizzo."); continue; }
                foreach (var name in f.Skip(1))
                    if (name.Length > 253 || name.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '-' || ch == '.' || ch == '_'))) { e.Add($"Riga {n}: nome «{name}» non valido."); break; }
                if (e.Count > 20) { e.Add("…"); break; }
            }
            return e;
        }

        /// <summary>Nome della copia di sicurezza accanto al file hosts.</summary>
        public static string HostsBackupName(DateTime when) => "hosts." + Brand.Slug + "-" + when.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".bak";

        /// <summary>Normalizza i fine riga a CRLF (formato di Windows) e termina con un a capo.</summary>
        public static string NormalizeHosts(string? text)
        {
            var t = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n").TrimEnd('\n');
            return t.Replace("\n", "\r\n") + "\r\n";
        }
    }
}
