// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Platform.Windows
{
    [SupportedOSPlatform("windows")]
    internal sealed class WindowsPlatform : IPlatform, IPrivileges, ILauncher, IArpResolver, IWifiSurvey, ISerialPorts
    {
        public string Name => "Windows";
        public ICredentialStore Credentials { get; } = new WinCredentialStore();
        public INicConfigurator Nic { get; } = new WinNicConfigurator();
        public IArpResolver Arp => this;
        public IWifiSurvey Wifi => this;
        public IPrivileges Privileges => this;
        public ILauncher Launcher => this;
        public ISerialPorts SerialPorts => this;
        public INetMaintenance Maintenance { get; } = new WinMaintenance();

        /// <summary>
        /// Porte COM: SerialPort.GetPortNames() più il dispositivo del driver letto da HKLM\HARDWARE\DEVICEMAP\SERIALCOMM
        /// (nome valore = oggetto dispositivo, dato = COMx) per riconoscere i convertitori USB-seriale più diffusi.
        /// </summary>
        public IReadOnlyList<(string port, string description)> List()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM"))
                    if (k != null) foreach (var n in k.GetValueNames()) if (k.GetValue(n) is string com) map[com] = DriverHint(n);
            }
            catch { }
            // alpha14: nome leggibile da WMI Win32_PnPEntity (es. «USB-SERIAL CH340 (COM5) · wch.cn»), con le porte viste solo da PnP
            var pnp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try { pnp = SerialNames.FromPnp(Wmi.Query(@"root\CIMV2", "SELECT Name, Manufacturer FROM Win32_PnPEntity WHERE Name LIKE '%(COM%'").Select(mo => (Wmi.Str(mo, "Name"), Wmi.Str(mo, "Manufacturer")))); }
            catch { }
            string[] names; try { names = System.IO.Ports.SerialPort.GetPortNames(); } catch { names = Array.Empty<string>(); }
            return names.Concat(pnp.Keys).Select(p => p.Trim().ToUpperInvariant()).Distinct().OrderBy(p => p.Length).ThenBy(p => p)
                .Select(p => (p, pnp.TryGetValue(p, out var f) ? f + (map.TryGetValue(p, out var d0) && !f.Contains(d0, StringComparison.OrdinalIgnoreCase) ? " · " + d0 : "") : map.TryGetValue(p, out var d) ? d : "")).ToList();
        }

        private static string DriverHint(string dev)
        {
            var d = dev.ToLowerInvariant();
            if (d.Contains("vcp")) return "USB-seriale FTDI";
            if (d.Contains("silabser")) return "USB-seriale Silicon Labs CP210x";
            if (d.Contains("prolific")) return "USB-seriale Prolific PL2303";
            if (d.Contains("ch341") || d.Contains("wch")) return "USB-seriale WCH CH340/CH341";
            if (d.Contains("usbser")) return "USB CDC (console USB di Cisco/Aruba/Juniper, Arduino...)";
            if (d.Contains("serial")) return "porta seriale integrata";
            return dev;
        }

        public bool IsElevated { get { using (var id = WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } }
        public string HowToElevate => "Le azioni che lo richiedono chiedono l'autorizzazione di amministratore (UAC) solo al momento dell'uso.";

        // ---- ARP: SendARP (iphlpapi), documentata da Microsoft; DestIP in ordine di rete
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int SendARP(uint destIp, uint srcIp, byte[] macAddr, ref uint physAddrLen);
        bool IArpResolver.IsAvailable => true;
        public string Resolve(uint ip)
        {
            var mac = new byte[6]; uint len = 6;
            var b = Ipv4Subnet.ToIPAddress(ip).GetAddressBytes();
            if (SendARP(BitConverter.ToUInt32(b, 0), 0, mac, ref len) == 0 && len == 6 && mac.Any(x => x != 0)) return WakeOnLan.FormatMac(mac);
            return "";
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern int GetIpNetTable2(ushort family, out IntPtr table);
        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        private static extern void FreeMibTable(IntPtr table);

        /// <summary>
        /// GetIpNetTable2 (iphlpapi, documentata, Windows Vista+): tutta la cache dei vicini IPv4 in una chiamata non bloccante,
        /// nessun pacchetto inviato. Il buffer lo alloca il sistema (FreeMibTable): niente corse sulla dimensione mentre la
        /// tabella cresce durante la scansione.
        /// </summary>
        public System.Collections.Generic.IReadOnlyDictionary<uint, string>? ReadTable()
        {
            if (!Environment.Is64BitProcess) return null; // layout di MIB_IPNET_ROW2 verificato solo a 64 bit (x64/arm64)
            IntPtr t = IntPtr.Zero;
            try
            {
                int rc = GetIpNetTable2(2 /* AF_INET */, out t);
                if (rc == 1168 /* ERROR_NOT_FOUND */) return new System.Collections.Generic.Dictionary<uint, string>();
                if (rc != 0 || t == IntPtr.Zero) return null;
                int n = Marshal.ReadInt32(t);
                if (n < 0 || n > 1_000_000) return null;
                int len = 8 + n * ISinapsiNetworking.Core.ArpTable.MibIpNetRow2Size;
                var buf = new byte[len]; Marshal.Copy(t, buf, 0, len);
                return ISinapsiNetworking.Core.ArpTable.ParseMibIpNetTable2(buf, len);
            }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) { return null; }
            finally { if (t != IntPtr.Zero) FreeMibTable(t); }
        }

        // ---- Wi-Fi: previsto in 0.2 con la Native Wifi API (WlanEnumInterfaces/WlanGetNetworkBssList), non con l'output localizzato di netsh
        bool IWifiSurvey.IsAvailable => false;
        public Task<IReadOnlyList<WifiNetwork>> ScanAsync() => Task.FromResult<IReadOnlyList<WifiNetwork>>(Array.Empty<WifiNetwork>());

        // ---- Avvio di programmi esterni
        public void OpenUrl(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
        public void OpenFile(string path) { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        public void RevealFile(string path)
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            Process.Start(new ProcessStartInfo(explorer, ISinapsiNetworking.Core.ExportOpen.ExplorerSelectArgs(path)) { UseShellExecute = false });
        }
        public void OpenFolder(string path) { try { Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false }); } catch { } }
    }

    /// <summary>
    /// Gestione credenziali di Windows (advapi32 CredWriteW/CredReadW/CredDeleteW, CRED_TYPE_GENERIC, CRED_PERSIST_LOCAL_MACHINE).
    /// Windows protegge i segreti con DPAPI. L'app non scrive mai password su disco, registro, log o riga di comando.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal sealed class WinCredentialStore : ICredentialStore
    {
        public const string Prefix = Brand.Slug + ":";
        private const int CRED_TYPE_GENERIC = 1, CRED_PERSIST_LOCAL_MACHINE = 2, ERROR_NOT_FOUND = 1168;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public int Flags; public int Type; public string TargetName; public string? Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public int CredentialBlobSize; public IntPtr CredentialBlob; public int Persist; public int AttributeCount; public IntPtr Attributes;
            public string? TargetAlias; public string UserName;
        }
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredWrite(ref CREDENTIAL c, int flags);
        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredRead(string target, int type, int flags, out IntPtr c);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredDelete(string target, int type, int flags);
        [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr buffer);

        public bool IsAvailable => true;
        public string BackendName => "Gestione credenziali di Windows";

        public void Save(string name, string user, string secret)
        {
            var bytes = Encoding.Unicode.GetBytes(secret);
            var ptr = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
            try
            {
                Marshal.Copy(bytes, 0, ptr, bytes.Length);
                var c = new CREDENTIAL { Type = CRED_TYPE_GENERIC, TargetName = Prefix + name, UserName = user ?? "", CredentialBlob = ptr, CredentialBlobSize = bytes.Length, Persist = CRED_PERSIST_LOCAL_MACHINE, Comment = Brand.Name + " - sessione" };
                if (!CredWrite(ref c, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            finally
            {
                for (var i = 0; i < bytes.Length; i++) Marshal.WriteByte(ptr, i, 0);
                Marshal.FreeHGlobal(ptr); Array.Clear(bytes, 0, bytes.Length);
            }
        }

        public string? Read(string name)
        {
            if (!CredRead(Prefix + name, CRED_TYPE_GENERIC, 0, out var p))
            {
                var e = Marshal.GetLastWin32Error();
                if (e == ERROR_NOT_FOUND) return null;
                throw new Win32Exception(e);
            }
            try
            {
                var c = Marshal.PtrToStructure<CREDENTIAL>(p);
                if (c.CredentialBlobSize == 0) return "";
                var bytes = new byte[c.CredentialBlobSize];
                Marshal.Copy(c.CredentialBlob, bytes, 0, bytes.Length);
                try { return Encoding.Unicode.GetString(bytes); } finally { Array.Clear(bytes, 0, bytes.Length); }
            }
            finally { CredFree(p); }
        }

        public bool Delete(string name) => CredDelete(Prefix + name, CRED_TYPE_GENERIC, 0);
    }

    /// <summary>
    /// Profili delle schede con netsh (comandi documentati in "Netsh interface ipv4", Microsoft Learn), eseguiti da una seconda istanza
    /// dell'app avviata con UAC (Verb "runas"). L'istanza elevata accetta SOLO un profilo (JSON, validato di nuovo) + il nome di una
    /// scheda esistente, oppure il rinnovo DHCP: nessun comando arbitrario passa dalla riga di comando.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal sealed class WinNicConfigurator : INicConfigurator
    {
        public bool IsAvailable => true;
        public string BackendName => "netsh e cmdlet di Windows, con richiesta UAC";

        /// <summary>VLAN ID esposto dal driver come proprietà avanzata standard "VlanID" (WMI MSFT_NetAdapterAdvancedPropertySettingData, sola lettura). null = non esposto.</summary>
        public Task<int?> GetVlanIdAsync(string nic) => Task.Run<int?>(() =>
        {
            if (!NicProfile.IsSafeInterfaceName(nic)) return null;
            try
            {
                foreach (var mo in Wmi.Query(@"root\StandardCimv2", "SELECT Name, RegistryKeyword, RegistryValue FROM MSFT_NetAdapterAdvancedPropertySettingData"))
                    if (Wmi.Str(mo, "Name") == nic && Wmi.Str(mo, "RegistryKeyword").Equals("VlanID", StringComparison.OrdinalIgnoreCase))
                        return Wmi.Get(mo, "RegistryValue") is string[] v && v.Length > 0 && int.TryParse(v[0], out var id) ? id : (int?)null;
            }
            catch (Exception ex) { Diag.Write("Lettura VLAN da WMI", ex); }
            return null;
        });

        /// <summary>Binding ms_tcpip6 della scheda (WMI MSFT_NetAdapterBindingSettingData, sola lettura).</summary>
        public Task<bool?> GetIpv6EnabledAsync(string nic) => Task.Run<bool?>(() =>
        {
            if (!NicProfile.IsSafeInterfaceName(nic)) return null;
            try
            {
                foreach (var mo in Wmi.Query(@"root\StandardCimv2", "SELECT Name, ComponentID, Enabled FROM MSFT_NetAdapterBindingSettingData WHERE ComponentID = 'ms_tcpip6'"))
                    if (Wmi.Str(mo, "Name") == nic) return Wmi.Get(mo, "Enabled") is bool b ? b : (bool?)null;
            }
            catch (Exception ex) { Diag.Write("Lettura IPv6 da WMI", ex); }
            return null;
        });

        /// <summary>Stato di tutte le schede (anche disattivate) da WMI: MSFT_NetAdapter + MSFT_NetConnectionProfile. Nessun processo esterno.</summary>
        public Task<List<NicAdapterState>?> GetAdapterStatesAsync() => Task.Run(ReadAdapters);

        internal static List<NicAdapterState>? ReadAdapters()
        {
            try
            {
                var prof = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (var mo in Wmi.Query(@"root\StandardCimv2", "SELECT InterfaceAlias, IPv4Connectivity FROM MSFT_NetConnectionProfile"))
                    { var a = Wmi.Str(mo, "InterfaceAlias"); var c = Wmi.U32(mo, "IPv4Connectivity"); if (a.Length > 0 && c.HasValue) prof[a] = c.Value; }
                }
                catch (Exception ex) { Diag.Write("Lettura profili di rete da WMI", ex); }
                var r = new List<NicAdapterState>();
                foreach (var mo in Wmi.Query(@"root\StandardCimv2", "SELECT Name, InterfaceDescription, State, MediaConnectState, InterfaceAdminStatus, InterfaceOperationalStatus, PermanentAddress, Speed, InterfaceIndex, Hidden FROM MSFT_NetAdapter"))
                {
                    if (Wmi.Bool(mo, "Hidden") == true) continue;   // come Get-NetAdapter senza -IncludeHidden
                    var name = Wmi.Str(mo, "Name");
                    var st = NicState.FromCim(name, Wmi.Str(mo, "InterfaceDescription"), Wmi.U32(mo, "State"), Wmi.U32(mo, "MediaConnectState"), Wmi.U32(mo, "InterfaceAdminStatus"),
                        Wmi.U32(mo, "InterfaceOperationalStatus"), Wmi.Str(mo, "PermanentAddress"), Wmi.U64(mo, "Speed"), Wmi.U32(mo, "InterfaceIndex"), prof.TryGetValue(name, out var cn) ? cn : (uint?)null);
                    if (st != null) r.Add(st);
                }
                return r;
            }
            catch (Exception ex) { Diag.Write("Lettura schede da WMI", ex); return null; }
        }

        public Task<(bool ok, string output)> SetAdminStateAsync(string nic, bool enable) => Task.Run(() => RunElevated(enable ? "attiva" : "disattiva", nic, null));

        /// <summary>Esiste anche se disattivata: GetAllNetworkInterfaces non elenca le schede disattivate, MSFT_NetAdapter sì.</summary>
        internal static bool AdapterExists(string nic)
        {
            if (NetInfo.All().Any(n => n.Name == nic)) return true;
            return ReadAdapters()?.Any(x => x.Name == nic) == true;
        }

        public IReadOnlyList<string> Preview(string nic, NicProfile p) => p.BuildNetshCommands(nic);
        public Task<(bool ok, string output)> ApplyAsync(string nic, NicProfile p) => Task.Run(() => RunElevated("profilo", nic, p));
        public Task<(bool ok, string output)> RenewDhcpAsync(string nic) => Task.Run(() => RunElevated("rinnova", nic, null));

        public Task<string> FlushDnsAsync() => Task.Run(() =>
        {
            var (_, o) = Exec("ipconfig", "/flushdns");
            return o.Trim();
        });

        private static string ToB64(NicProfile p) { using (var ms = new MemoryStream()) { new DataContractJsonSerializer(typeof(NicProfile)).WriteObject(ms, p); return Convert.ToBase64String(ms.ToArray()); } }
        private static NicProfile FromB64(string b) { using (var ms = new MemoryStream(Convert.FromBase64String(b))) return (NicProfile)new DataContractJsonSerializer(typeof(NicProfile)).ReadObject(ms)!; }

        private static (bool, string) RunElevated(string mode, string nic, NicProfile? p) =>
            Elevated.Run(mode, Convert.ToBase64String(Encoding.UTF8.GetBytes(nic)), p != null ? ToB64(p) : "-");
        internal static NicProfile ProfileFromB64(string b) => FromB64(b);

        internal static (int, string) Exec(string exe, string args)
        {
            // Solo eseguibili di sistema con percorso assoluto (System32): netsh, ipconfig, PowerShell 5.1 di Windows.
            var path = exe == "powershell" ? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe") : Path.Combine(Environment.SystemDirectory, exe + ".exe");
            var psi = new ProcessStartInfo(path, args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Oem(), StandardErrorEncoding = Oem() };
            using (var pr = Process.Start(psi)!)
            {
                var o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd();
                pr.WaitForExit(120000);
                return (pr.ExitCode, o);
            }
        }

        internal static Encoding Oem()
        {
            try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
            catch { return Encoding.UTF8; }
        }
    }

    /// <summary>
    /// Lettura WMI/CIM. alpha16: nell'exe pubblicato (trimmer, BuiltInComInteropSupport=false) System.Management fallisce con
    /// «Built-in COM has been disabled» (dotnet/runtime#57406): in quel caso — riconosciuto dall'interruttore del runtime oppure
    /// dalla prima eccezione non WMI — la stessa query WQL passa a Get-CimInstance di Windows PowerShell 5.1 (PsJson), con una
    /// piccola cache di 2 s per non avviare PowerShell più volte di seguito per la stessa domanda.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class Wmi
    {
        private static volatile bool _comBroken = ComDisabledBySwitch();
        private static readonly Dictionary<string, (DateTime at, List<Dictionary<string, object?>> rows)> _cache = new Dictionary<string, (DateTime, List<Dictionary<string, object?>>)>();
        public static bool UsingPowerShell => _comBroken;

        internal static bool ComDisabledBySwitch() =>
            AppContext.TryGetSwitch("System.Runtime.InteropServices.BuiltInComInterop.IsSupported", out var on) && !on;

        public static List<Dictionary<string, object?>> Query(string scope, string wql)
        {
            if (!_comBroken)
            {
                try { return ComQuery(scope, wql); }
                catch (System.Management.ManagementException) { throw; }
                catch (Exception ex) { _comBroken = true; Diag.Write("WMI con COM non disponibile, uso Get-CimInstance di PowerShell", ex); }
            }
            var key = scope + "|" + wql;
            lock (_cache) if (_cache.TryGetValue(key, out var c) && (DateTime.Now - c.at).TotalSeconds < 2) return c.rows;
            var (json, err) = PsJson.Run(PsJson.CimScript(scope, wql), 40);
            if (json == null && err.Length > 0) throw new InvalidOperationException("Get-CimInstance: " + err);
            var rows = PsJson.Rows(json);
            lock (_cache) _cache[key] = (DateTime.Now, rows);
            return rows;
        }

        private static List<Dictionary<string, object?>> ComQuery(string scope, string wql)
        {
            var r = new List<Dictionary<string, object?>>();
            var cols = PsJson.SelectColumns(wql);
            using var s = new System.Management.ManagementObjectSearcher(scope, wql);
            s.Options.Timeout = TimeSpan.FromSeconds(10);
            foreach (var mo in s.Get())
            {
                var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                if (cols.Contains("*")) foreach (var p in mo.Properties) d[p.Name] = p.Value;
                else foreach (var c in cols) { try { d[c] = mo[c]; } catch (System.Management.ManagementException) { d[c] = null; } }
                r.Add(d);
            }
            return r;
        }
        public static object? Get(Dictionary<string, object?> mo, string p) => mo.TryGetValue(p, out var v) ? v : null;
        public static string Str(Dictionary<string, object?> mo, string p) => Get(mo, p)?.ToString() ?? "";
        public static uint? U32(Dictionary<string, object?> mo, string p) { var v = Get(mo, p); try { return v == null ? null : Convert.ToUInt32(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; } }
        public static ulong? U64(Dictionary<string, object?> mo, string p) { var v = Get(mo, p); try { return v == null ? null : Convert.ToUInt64(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; } }
        public static bool? Bool(Dictionary<string, object?> mo, string p) => Get(mo, p) is bool b ? b : null;
    }

    /// <summary>
    /// Istanza elevata (UAC, Verb="runas", finestra normale): riceve solo un MODO da un elenco chiuso più parametri validati e ricalcola
    /// i comandi da Core (NicProfile, NicState, NetCommands). Riga di comando: --elevato &lt;modo&gt; &lt;nic b64|-&gt; &lt;dato b64|-&gt; &lt;log&gt;.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class Elevated
    {
        public static readonly string[] Modes = { "profilo", "rinnova", "attiva", "disattiva", "arp", "resetrete", "hosts", "fw-apri", "fw-chiudi", "pktmon-avvia", "pktmon-voip", "pktmon-l2", "pktmon-ferma", "svc-add", "svc-del" };

        /// <summary>Da 0.1.0-alpha10-test l'exe chiede l'amministratore all'avvio (manifest requireAdministrator): se il processo è
        /// già elevato i comandi del modo si eseguono qui, senza seconda istanza né secondo UAC. L'istanza separata «--elevato»
        /// resta solo come riserva se il processo non fosse elevato (es. manifest ignorato).</summary>
        public static (bool, string) Run(string mode, string nicB64, string dataB64)
        {
            bool elevated;
            try { using var id = System.Security.Principal.WindowsIdentity.GetCurrent(); elevated = new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); }
            catch { elevated = false; }
            if (elevated && Modes.Contains(mode))
            {
                var sbIn = new StringBuilder();
                var rcIn = Execute(mode, nicB64, dataB64, sbIn);
                return (rcIn == 0, sbIn.ToString());
            }
            var log = Path.Combine(Path.GetTempPath(), $"{Brand.Slug}-{Guid.NewGuid():N}.log");
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas",
                Arguments = $"--elevato {mode} {nicB64} {dataB64} \"{log}\"" };
            try
            {
                using (var pr = Process.Start(psi)!)
                {
                    pr.WaitForExit();
                    var output = File.Exists(log) ? File.ReadAllText(log) : "";
                    return (pr.ExitCode == 0, output);
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return (false, "Richiesta di amministratore (UAC) annullata."); }
            catch (Exception ex) { return (false, "Errore: " + ex.Message); }
            finally { try { File.Delete(log); } catch { } }
        }

        public static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        private static string UnB64(string s) => s == "-" ? "" : Encoding.UTF8.GetString(Convert.FromBase64String(s));

        /// <summary>File temporaneo accettato solo se è nella cartella TEMP dell'utente e ha il prefisso del programma.</summary>
        public static bool IsOwnTemp(string path)
        {
            var tmp = Path.GetTempPath().TrimEnd('\\');
            return Path.GetFileName(path).StartsWith(Brand.Slug + "-", StringComparison.Ordinal)
                && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd('\\'), tmp, StringComparison.OrdinalIgnoreCase);
        }

        public static int Entry(string[] a)
        {
            if (a.Length != 5 || !Modes.Contains(a[1])) return 2;
            var log = a[4];
            if (!IsOwnTemp(log)) return 2;
            var sb = new StringBuilder();
            var rc = Execute(a[1], a[2], a[3], sb);
            File.WriteAllText(log, sb.ToString(), Encoding.UTF8);
            return rc;
        }

        /// <summary>Esegue un modo dell'elenco chiuso con parametri validati (nel processo elevato).</summary>
        internal static int Execute(string mode, string nicB64, string dataB64, StringBuilder sb)
        {
            if (!Modes.Contains(mode)) { sb.AppendLine("Modo non valido."); return 2; }
            var a = new[] { "--elevato", mode, nicB64, dataB64 };
            var rc = 0;
            try
            {
                var nic = UnB64(a[2]); var data = UnB64(a[3]);
                var needsNic = a[1] == "profilo" || a[1] == "rinnova" || a[1] == "attiva" || a[1] == "disattiva" || a[1] == "svc-add" || a[1] == "svc-del";
                List<string> cmds;
                if (needsNic && (!NicProfile.IsSafeInterfaceName(nic) || !WinNicConfigurator.AdapterExists(nic))) { sb.AppendLine("Scheda non trovata: " + nic); rc = 3; cmds = new List<string>(); }
                else cmds = a[1] switch
                {
                    "profilo" => WinNicConfigurator.ProfileFromB64(a[3]).BuildNetshCommands(nic),
                    "rinnova" => new List<string> { $"ipconfig /release \"{nic}\"", $"ipconfig /renew \"{nic}\"" },
                    "attiva" => new List<string> { NicState.AdminCommand(nic, true) },
                    "disattiva" => new List<string> { NicState.AdminCommand(nic, false) },
                    "arp" => NetCommands.FlushArp(),
                    "resetrete" => NetCommands.NetworkReset(),
                    "fw-apri" => NetCommands.FirewallOpen(int.Parse(data, System.Globalization.CultureInfo.InvariantCulture), Environment.ProcessPath!),
                    "fw-chiudi" => NetCommands.FirewallClose(),
                    "hosts" => WriteHosts(data, sb),
                    "pktmon-avvia" when NetCommands.IsSafeCapturePath(data, ISinapsiNetworking.AppPaths.Data, ".etl") => NetCommands.PktmonStart(data),
                    "pktmon-l2" when NetCommands.IsSafeCapturePath(data, ISinapsiNetworking.AppPaths.Data, ".etl") => NetCommands.PktmonL2Start(data),
                    "pktmon-voip" when NetCommands.IsSafeCapturePath(data, ISinapsiNetworking.AppPaths.Data, ".etl") => NetCommands.PktmonVoipStart(data),
                    "pktmon-ferma" when data.Split('|') is var pp && pp.Length == 2 && NetCommands.IsSafeCapturePath(pp[0], ISinapsiNetworking.AppPaths.Data, ".etl") && NetCommands.IsSafeCapturePath(pp[1], ISinapsiNetworking.AppPaths.Data, ".pcapng") => NetCommands.PktmonStop(pp[0], pp[1]),
                    _ => new List<string>(),
                };
                if (rc == 0 && cmds.Count == 0 && a[1] != "hosts") { sb.AppendLine("Modo non valido."); rc = 2; }
                if (a[1] == "hosts" && cmds.Count == 0) rc = 5;
                foreach (var c in cmds)
                {
                    var sp = c.IndexOf(' ');
                    sb.AppendLine("> " + c);
                    var (code, o) = WinNicConfigurator.Exec(c.Substring(0, sp), c.Substring(sp + 1));
                    sb.AppendLine(o.Trim().Length > 0 ? o.TrimEnd() : "Ok.");
                    // fw-chiudi: "nessuna regola corrispondente" non è un errore; alpha14.2: «pktmon stop» preventivo all'avvio (sessione rimasta da una chiusura imprevista) non è un errore se non c'era nulla da fermare
                    if (code != 0 && !(a[1] == "fw-chiudi") && !(a[1].StartsWith("pktmon") && c.Contains("filter remove")) && !((a[1] == "pktmon-avvia" || a[1] == "pktmon-voip" || a[1] == "pktmon-l2") && c == "pktmon stop")) { rc = code; sb.AppendLine($"(codice di uscita {code})"); }
                }
            }
            catch (Exception ex) { sb.AppendLine("Errore: " + ex.Message); rc = 4; }
            return rc;
        }

        /// <summary>Hosts: legge il nuovo testo dal file temporaneo, lo valida, fa la copia di sicurezza e lo scrive; poi flushdns.</summary>
        private static List<string> WriteHosts(string tempPath, StringBuilder sb)
        {
            if (!IsOwnTemp(tempPath) || !File.Exists(tempPath)) { sb.AppendLine("File temporaneo non valido."); return new List<string>(); }
            var text = File.ReadAllText(tempPath, Encoding.UTF8);
            var err = NetCommands.ValidateHosts(text);
            if (err.Count > 0) { sb.AppendLine("Contenuto non valido:\n" + string.Join("\n", err)); return new List<string>(); }
            var hosts = WinMaintenance.HostsFile;
            var backup = Path.Combine(Path.GetDirectoryName(hosts)!, NetCommands.HostsBackupName(DateTime.Now));
            if (File.Exists(hosts)) { File.Copy(hosts, backup, false); sb.AppendLine("Copia di sicurezza: " + backup); }
            var tmp = hosts + "." + Brand.Slug + ".tmp";
            File.WriteAllText(tmp, NetCommands.NormalizeHosts(text), new UTF8Encoding(false));
            if (File.Exists(hosts)) File.Replace(tmp, hosts, null); else File.Move(tmp, hosts);
            sb.AppendLine("File hosts aggiornato: " + hosts);
            return new List<string> { "ipconfig /flushdns" };
        }
    }

    [SupportedOSPlatform("windows")]
    internal sealed class WinMaintenance : INetMaintenance
    {
        public static string HostsFile => Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");
        public bool IsAvailable => true;
        public string HostsPath => HostsFile;
        public Task<(bool ok, string output)> FlushArpAsync() => Task.Run(() => Elevated.Run("arp", "-", "-"));
        public Task<(bool ok, string output)> NetworkResetAsync() => Task.Run(() => Elevated.Run("resetrete", "-", "-"));
        public Task<(bool ok, string output)> PktmonAsync(bool start, string etl, string pcap) => Task.Run(() => Elevated.Run(start ? "pktmon-avvia" : "pktmon-ferma", "-", Elevated.B64(start ? etl : etl + "|" + pcap)));
        public Task<(bool ok, string output)> PktmonVoipAsync(string etl) => Task.Run(() => Elevated.Run("pktmon-voip", "-", Elevated.B64(etl)));
        public Task<(bool ok, string output)> PktmonL2Async(string etl) => Task.Run(() => Elevated.Run("pktmon-l2", "-", Elevated.B64(etl)));
        public Task<(bool ok, string output)> WifiProfilesAsync() => Task.Run(() =>
        {
            try { var (code, o) = WinNicConfigurator.Exec("netsh", NetCommands.WifiProfilesArgs); return (code == 0, o.Trim()); }
            catch (Exception ex) { return (false, ex.Message); }
        });
        public Task<string> SnapshotAsync() => Task.Run(() =>
        {
            var sb = new StringBuilder();
            foreach (var (exe, args) in new[] { ("ipconfig", "/all"), ("netsh", "interface ipv4 show config"), ("route", "print -4") })
            {
                sb.AppendLine($"===== {exe} {args} =====");
                try { sb.AppendLine(WinNicConfigurator.Exec(exe, args).Item2.TrimEnd()); } catch (Exception ex) { sb.AppendLine("errore: " + ex.Message); }
                sb.AppendLine();
            }
            return sb.ToString();
        });
        public string ReadHosts() { try { return File.ReadAllText(HostsFile); } catch (Exception ex) { return "# Impossibile leggere " + HostsFile + ": " + ex.Message; } }
        public Task<(bool ok, string output)> WriteHostsAsync(string content) => Task.Run(() =>
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"{Brand.Slug}-hosts-{Guid.NewGuid():N}.txt");
            try { File.WriteAllText(tmp, content ?? "", new UTF8Encoding(false)); return Elevated.Run("hosts", "-", Elevated.B64(tmp)); }
            finally { try { File.Delete(tmp); } catch { } }
        });
        public Task<(bool ok, string output)> FirewallOpenAsync(int port) => Task.Run(() =>
            NetCommands.IsValidPort(port) ? Elevated.Run("fw-apri", "-", Elevated.B64(port.ToString(System.Globalization.CultureInfo.InvariantCulture))) : (false, "Porta non valida."));
        public Task<(bool ok, string output)> FirewallCloseAsync() => Task.Run(() => Elevated.Run("fw-chiudi", "-", "-"));

        /// <summary>Solo strumenti di sistema dell'elenco fisso NetCommands.Shortcuts, con percorso assoluto in System32.</summary>
        public bool OpenSystemTool(string exe, string arg)
        {
            if (!NetCommands.Shortcuts.Any(s => s.exe == exe && s.arg == arg)) return false;
            var path = Path.Combine(Environment.SystemDirectory, exe);
            if (!File.Exists(path)) return false;
            try { Process.Start(new ProcessStartInfo(path, arg) { UseShellExecute = false }); return true; } catch { return false; }
        }

        /// <summary>
        /// alpha16 · STRUMENTI. Solo l'elenco chiuso NetCommands.ConsoleTools, percorso assoluto in System32.
        /// Amministratore: networKING è già elevato (requireAdministrator) e il processo figlio eredita i privilegi, senza un altro UAC;
        /// se per qualche motivo non lo fosse, Verb «runas» mostra il consenso di Windows. Normale: explorer.exe del sistema apre il
        /// programma con l'utente del desktop, senza privilegi (comportamento della shell di Windows, non documentato come API).
        /// </summary>
        public string? OpenConsoleTool(string id, bool admin)
        {
            var t = NetCommands.ConsoleTools.FirstOrDefault(x => x.id == id);
            if (t.id == null) return "strumento non previsto";
            var path = Path.Combine(Environment.SystemDirectory, t.exe);
            if (!File.Exists(path)) return "non trovato: " + path;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try
            {
                if (admin)
                {
                    var psi = new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = home };
                    if (t.args.Length > 0) psi.Arguments = t.args;
                    using (var wi = WindowsIdentity.GetCurrent()) if (!new WindowsPrincipal(wi).IsInRole(WindowsBuiltInRole.Administrator)) psi.Verb = "runas";
                    Process.Start(psi);
                }
                else
                {
                    var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    Process.Start(new ProcessStartInfo(explorer) { ArgumentList = { id == "ncpa" ? NetCommands.NetworkConnectionsShell : path }, UseShellExecute = false, WorkingDirectory = home });
                }
                return null;
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) { return "annullato dall'utente (UAC)"; }
            catch (Exception ex) { return "non aperto: " + ex.Message; }
        }
    }
}
