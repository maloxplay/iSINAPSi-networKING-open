// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Platform
{
    /// <summary>
    /// Astrazione delle parti che dipendono dal sistema operativo. Windows è completo; macOS (alpha7) implementa le letture
    /// senza privilegi (interfacce, ARP, seriali, Wi-Fi associato, Portachiavi) e disabilita con un messaggio chiaro ciò che
    /// richiede l'amministratore. Linux resta uno stub.
    /// </summary>
    public interface IPlatform
    {
        string Name { get; }
        ICredentialStore Credentials { get; }
        INicConfigurator Nic { get; }
        IArpResolver Arp { get; }
        IWifiSurvey Wifi { get; }
        IPrivileges Privileges { get; }
        ILauncher Launcher { get; }
        ISerialPorts SerialPorts { get; }
        INetMaintenance Maintenance { get; }
    }

    /// <summary>
    /// Manutenzione di rete (porting della sezione RETE di PCXX1). Le azioni che modificano il sistema passano dall'istanza elevata
    /// (UAC) e partono solo da un clic dell'utente con conferma: mai all'avvio.
    /// </summary>
    public interface INetMaintenance
    {
        bool IsAvailable { get; }
        Task<(bool ok, string output)> FlushArpAsync();
        Task<(bool ok, string output)> NetworkResetAsync();
        /// <summary>alpha14: cattura passiva LLDP/CDP con pktmon (Windows 10 2004+): avvio con filtri, poi arresto e conversione in pcapng.</summary>
        Task<(bool ok, string output)> PktmonAsync(bool start, string etl, string pcap);
        /// <summary>alpha14.2: avvio della cattura VoIP (solo UDP); l'arresto con conversione è PktmonAsync(false, …).</summary>
        Task<(bool ok, string output)> PktmonVoipAsync(string etl);
        /// <summary>16.11 fix: avvio della cattura di livello 2 (ARP, LLDP/CDP, 802.1Q) per conflitti IP e VLAN; arresto con PktmonAsync(false, …).</summary>
        Task<(bool ok, string output)> PktmonL2Async(string etl);
        /// <summary>Profili Wi-Fi salvati (netsh wlan show profiles): solo i nomi, mai le chiavi.</summary>
        Task<(bool ok, string output)> WifiProfilesAsync();
        /// <summary>Fotografia della configurazione (ipconfig /all, netsh interface ipv4 show config) prima di un reset.</summary>
        Task<string> SnapshotAsync();
        string HostsPath { get; }
        string ReadHosts();
        /// <summary>Scrive il file hosts (UAC) dopo una copia di sicurezza accanto all'originale, poi svuota la cache DNS.</summary>
        Task<(bool ok, string output)> WriteHostsAsync(string content);
        /// <summary>Regola temporanea del firewall per lo speed test LAN (TCP+UDP, solo profili privato/dominio, solo questo programma).</summary>
        Task<(bool ok, string output)> FirewallOpenAsync(int port);
        Task<(bool ok, string output)> FirewallCloseAsync();
        /// <summary>Apre un pannello di sistema (eseguibile di System32 con un argomento fisso).</summary>
        bool OpenSystemTool(string exe, string arg);
        /// <summary>alpha16 · STRUMENTI: apre uno strumento dell'elenco chiuso NetCommands.ConsoleTools, normale o come amministratore. null = aperto, altrimenti il motivo.</summary>
        string? OpenConsoleTool(string id, bool admin);
    }

    /// <summary>Porte seriali (System.IO.Ports è multipiattaforma) con una descrizione del driver quando il sistema la fornisce.</summary>
    public interface ISerialPorts
    {
        IReadOnlyList<(string port, string description)> List();
    }

    /// <summary>Segreti (password SSH, passphrase): Windows Credential Manager / macOS Keychain / Linux libsecret. Mai su file.</summary>
    public interface ICredentialStore
    {
        bool IsAvailable { get; }
        string BackendName { get; }
        void Save(string name, string user, string secret);
        string? Read(string name);
        bool Delete(string name);
    }

    /// <summary>Configurazione delle schede: Windows netsh (processo elevato), Linux nmcli/ip, macOS networksetup.</summary>
    public interface INicConfigurator
    {
        bool IsAvailable { get; }
        string BackendName { get; }
        /// <summary>Anteprima esatta dei comandi che verranno eseguiti (mostrata prima della conferma).</summary>
        IReadOnlyList<string> Preview(string nic, NicProfile profile);
        Task<(bool ok, string output)> ApplyAsync(string nic, NicProfile profile);
        Task<(bool ok, string output)> RenewDhcpAsync(string nic);
        Task<string> FlushDnsAsync();
        /// <summary>VLAN ID se il driver lo espone (proprietà avanzata "VlanID"), altrimenti null: il campo VLAN va nascosto.</summary>
        Task<int?> GetVlanIdAsync(string nic);
        /// <summary>Stato del protocollo IPv6 sulla scheda, null se non determinabile.</summary>
        Task<bool?> GetIpv6EnabledAsync(string nic);
        /// <summary>Stato di tutte le schede, comprese quelle disattivate (che System.Net.NetworkInformation non elenca). null = non disponibile.</summary>
        Task<List<Core.NicAdapterState>?> GetAdapterStatesAsync();
        /// <summary>Attiva o disattiva la scheda (con UAC).</summary>
        Task<(bool ok, string output)> SetAdminStateAsync(string nic, bool enable);
    }

    public interface IArpResolver
    {
        bool IsAvailable { get; }
        /// <summary>MAC "AA:BB:CC:DD:EE:FF" dell'IPv4 (stessa subnet), oppure "" se non risolto.</summary>
        string Resolve(uint ipv4);
        /// <summary>
        /// Intera tabella ARP del sistema in una sola lettura (IPv4 → MAC), oppure null se non disponibile.
        /// Usata dalla scansione al posto di Resolve per ogni host: non blocca e non avvia un processo per indirizzo.
        /// </summary>
        System.Collections.Generic.IReadOnlyDictionary<uint, string>? ReadTable();
    }

    public sealed class WifiNetwork { public string Ssid = ""; public string Bssid = ""; public int SignalPercent; public int Channel; public string Band = ""; public string Security = ""; }

    public interface IWifiSurvey
    {
        bool IsAvailable { get; }
        Task<IReadOnlyList<WifiNetwork>> ScanAsync();
    }

    public interface IPrivileges
    {
        /// <summary>Il processo corrente è amministratore/root?</summary>
        bool IsElevated { get; }
        string HowToElevate { get; }
    }

    public interface ILauncher
    {
        void OpenUrl(string url);
        void OpenFolder(string path);
        /// <summary>alpha5: apre un file esportato con l'applicazione predefinita (solo su clic; percorso già validato da ExportOpen).</summary>
        void OpenFile(string path);
        /// <summary>alpha5: apre la cartella del file esportato e lo seleziona (Windows: explorer /select).</summary>
        void RevealFile(string path);
    }

    public static class PlatformServices
    {
        private static IPlatform? _current;
        public static IPlatform Current => _current ??= Create();

        private static IPlatform Create()
        {
            if (OperatingSystem.IsWindows()) return new Windows.WindowsPlatform();
            if (OperatingSystem.IsMacOS()) return new Mac.MacPlatform();
            return new Unix.StubPlatform("Linux");
        }
    }

    public sealed class NotAvailableException : Exception
    {
        public NotAvailableException(string feature, string platform) : base($"{feature}: non disponibile su {platform} in questa versione.") { }
    }
}
