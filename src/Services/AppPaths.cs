// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking
{
    /// <summary>
    /// Cartelle dei dati. Lo stesso exe vale per installazione e portable:
    /// - se accanto all'exe c'è "installato.flag" (lo scrive l'installer NSIS) i dati vanno nel profilo: %APPDATA%\iSINAPSi-networKING;
    /// - altrimenti (portable) in "iSINAPSi-networKING-Dati" accanto all'exe (su macOS: accanto al bundle .app, non dentro Contents/MacOS), se la cartella è scrivibile; se no nel profilo.
    /// Nessun segreto in queste cartelle: le password stanno solo nell'archivio credenziali del sistema.
    /// </summary>
    internal static class AppPaths
    {
        public static bool Portable { get; private set; }
        public static string Data { get; private set; } = ResolveData();
        public static string DataFile => Path.Combine(Data, "dati.json");
        public static string KnownHosts => Path.Combine(Data, "known_hosts.txt");
        public static string Logs => Ensure(Path.Combine(Data, "Log"));
        public static string SessionLogs => Ensure(Path.Combine(Data, "Sessioni"));
        public static string Exports => Ensure(Path.Combine(Data, "Esportazioni"));
        /// <summary>Percorso delle Esportazioni senza crearlo (lo crea chi scrive, con SafeIo.EnsureDir).</summary>
        public static string ExportsPath => Path.Combine(Data, "Esportazioni");

        /// <summary>alpha13: avvio normale, dall'interno di uno ZIP / cartella temporanea, da cartella non scrivibile, o cartella scelta a mano.</summary>
        public static LaunchCheck.Kind Launch { get; private set; }
        /// <summary>Messaggio breve da mostrare PRIMA di tutto (null se si può salvare accanto all'exe).</summary>
        public static string? LaunchWarning => LaunchCheck.Warning(Launch, Brand.Name, ExeDir);
        public static string ExeDir { get; private set; } = "";
        /// <summary>Vero se si può scrivere nella cartella dati (accanto all'exe o scelta a mano): prima, nessun file viene creato, nemmeno i registri.</summary>
        public static bool Writable => Launch == LaunchCheck.Kind.Normal || Launch == LaunchCheck.Kind.Chosen;

        private static string ResolveData()
        {
            var exeDir = AppContext.BaseDirectory;
#if MOCKUP
            exeDir = Environment.GetEnvironmentVariable("NK_EXE_DIR") ?? exeDir; // solo immagini/prove: avvio simulato da ZIP
#endif
            ExeDir = PortableLayout.DataSibling(exeDir);
            var d = ResolveData(exeDir, OperatingSystem.IsWindows() ? Path.GetTempPath() : null, out var k, out var portable);
            Launch = k; Portable = portable; return d;
        }

        /// <summary>Sottocartelle create subito nella cartella dati (proprietà: Data è inizializzata prima dei campi dichiarati dopo).</summary>
        /// <summary>Sottocartelle create al primo avvio accanto all'exe (alpha13: nomi indicati da Manuele).</summary>
        internal static string[] Layout => new[] { "Lavorazioni", "Esportazioni", "Sessioni", "Storico", "Rilievi Wi-Fi", "Log", "Backup" };   // alpha16.10: aggiunta «Backup»

        /// <summary>
        /// Scelta della cartella dati (testabile). Installato (installato.flag) → %APPDATA%\iSINAPSi-networKING.
        /// Portable → SOLO «iSINAPSi-networKING-Dati» accanto all'exe. Se l'exe gira da ZIP/cartella temporanea o lì non si può
        /// scrivere, nessuna riserva: si restituisce comunque quel percorso (non creato) e <paramref name="kind"/> lo segnala.
        /// </summary>
        /// <summary>alpha16.10: avviso da mostrare all'avvio (riserva nei Documenti, dati copiati da una vecchia posizione); null se niente da segnalare.</summary>
        public static string? StartupNotice { get; private set; }
        /// <summary>alpha16.10: vero se i dati sono nella cartella di riserva Documenti\iSINAPSi-networKING-Dati.</summary>
        public static bool DocumentsFallback { get; private set; }
        internal static string DocumentsData() => Path.Combine(SafeIo.Documents(), Brand.Slug + "-Dati");

        /// <summary>
        /// Scelta della cartella dati (testabile). alpha16.10, regola «sempre portable»: i dati stanno SEMPRE in «iSINAPSi-networKING-Dati» accanto all'exe,
        /// anche se c'è installato.flag (vecchie installazioni NSIS: i dati di %APPDATA%\iSINAPSi-networKING vengono COPIATI, mai spostati né cancellati).
        /// Se l'exe gira da ZIP/cartella temporanea o lì non si può scrivere, riserva in Documenti\iSINAPSi-networKING-Dati con avviso; se nemmeno i Documenti
        /// sono scrivibili resta il messaggio di avvio con «Scegli cartella…». Gli aggiornamenti non toccano mai la cartella dati (lo ZIP contiene solo exe e testi).
        /// </summary>
        internal static string ResolveData(string exeDir, string? tempDir, out LaunchCheck.Kind kind, out bool portable)
        {
            kind = LaunchCheck.Kind.Normal; portable = true; StartupNotice = null; DocumentsFallback = false;
            var sibling = PortableLayout.DataSibling(exeDir);
            var dir = Path.Combine(sibling, Brand.Slug + "-Dati");
            bool bad = LaunchCheck.IsTempOrZip(exeDir, tempDir);
            if (bad) kind = LaunchCheck.Kind.FromZip;
            else
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    var probe = Path.Combine(dir, ".scrivibile");
                    File.WriteAllText(probe, "ok"); File.Delete(probe);
                }
                catch { bad = true; kind = LaunchCheck.Kind.ReadOnly; }
            }
            if (bad)
            {
                var docs = DocumentsData();
                if (!LaunchCheck.IsTempOrZip(docs, tempDir) && SafeIo.CanWrite(docs))
                {
                    var why = kind == LaunchCheck.Kind.FromZip ? "avviato dall'interno dello ZIP o da una cartella temporanea" : "cartella del programma non scrivibile";
                    StartupNotice = $"Cartella del programma non utilizzabile per i dati ({why}): i dati vengono salvati nei Documenti, in «{docs}». Per usarli accanto al programma, estrarre/spostare l'exe in una cartella scrivibile e copiarvi questa cartella.";
                    DocumentsFallback = true; kind = LaunchCheck.Kind.Normal; dir = docs;
                }
                else return dir;   // né accanto all'exe né nei Documenti: messaggio di avvio con «Scegli cartella…»
            }
            CreateLayout(dir);
            var mig = MigrateOldProfile(dir);
            if (mig != null) StartupNotice = StartupNotice == null ? mig : StartupNotice + "\n" + mig;
            return dir;
        }

        /// <summary>alpha16.10: copia (mai sposta né cancella) nella cartella dati i file delle vecchie posizioni nel profilo (%APPDATA% e %LOCALAPPDATA%\iSINAPSi-networKING)
        /// che nella cartella dati mancano. I file già presenti non vengono sovrascritti. Registra l'operazione in Log.</summary>
        internal static string? MigrateOldProfile(string dir, params string[] oldDirs)
        {
            if (oldDirs.Length == 0)
                oldDirs = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) }
                    .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => Path.Combine(x, Brand.Slug)).ToArray();
            int copied = 0; var from = new List<string>();
            foreach (var old in oldDirs)
            {
                try
                {
                    if (!Directory.Exists(old) || Path.GetFullPath(old).TrimEnd(Path.DirectorySeparatorChar) == Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar)) continue;
                    int n0 = copied;
                    foreach (var f in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories))
                    {
                        var rel = Path.GetRelativePath(old, f);
                        var dst = Path.Combine(dir, rel);
                        if (File.Exists(dst)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        File.Copy(f, dst, false); copied++;
                    }
                    if (copied > n0) from.Add(old);
                }
                catch { }
            }
            if (copied == 0) return null;
            var msg = $"Dati della versione installata copiati da «{string.Join("», «", from)}» in «{dir}» ({copied} file). Gli originali non sono stati cancellati.";
            try { Directory.CreateDirectory(Path.Combine(dir, "Log")); File.AppendAllText(Path.Combine(dir, "Log", $"networKING_{DateTime.Now:yyyy-MM-dd}.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}"); } catch { }
            return msg;
        }

        /// <summary>Cartella scelta a mano dall'utente quando accanto all'exe non si può scrivere. null = ok, altrimenti il motivo.</summary>
        internal static string? UseFolder(string? chosen)
        {
            var why = LaunchCheck.CheckChosen(chosen, OperatingSystem.IsWindows() ? Path.GetTempPath() : null);
            if (why != null) return why;
            var d = Path.GetFullPath(chosen!);
            // se l'utente sceglie una cartella che non si chiama già «...-Dati», i dati vanno in una sottocartella dedicata
            if (!string.Equals(Path.GetFileName(d.TrimEnd('\\', '/')), Brand.Slug + "-Dati", StringComparison.OrdinalIgnoreCase)) d = Path.Combine(d, Brand.Slug + "-Dati");
            if (!SafeIo.CanWrite(d)) return $"Nella cartella «{d}» non si può scrivere: scegline un'altra.";
            Data = d; Launch = LaunchCheck.Kind.Chosen; Portable = true; CreateLayout(d);
            return null;
        }

        /// <summary>Solo per i test: ripristina la cartella dati dopo una prova di «Scegli cartella…».</summary>
        internal static void ResetForTest(string data, LaunchCheck.Kind k) { Data = data; Launch = k; }

        private static void CreateLayout(string d) { foreach (var sub in Layout) try { Directory.CreateDirectory(Path.Combine(d, sub)); } catch { } }

        public static string Ensure(string d) => SafeIo.EnsureDir(d);
    }

    internal static class FileLog
    {
        private static readonly object Gate = new object();
        public static string FilePath => Path.Combine(AppPaths.Logs, $"networKING_{DateTime.Now:yyyy-MM-dd}.log");
        public static void Write(string msg)
        {
            if (!AppPaths.Writable) return; // alpha13: mai file nella cartella temporanea o non scrivibile
            try { lock (Gate) File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}"); } catch { }
        }
    }

    /// <summary>
    /// Registro diagnostico (alpha3) in cartella dati\Log\Diagnostica\diagnostica-AAAA-MM-GG.log (alpha13: non più nel profilo locale):
    /// eccezioni complete con contesto (versione, Windows, portable/installato, schede viste). Nessun segreto, nessun dato dei clienti.
    /// </summary>
    internal static class Diag
    {
        private static readonly object Gate = new object();
        private static bool _header;
        public static string Folder
        {
            get
            {
                // alpha13: anche la diagnostica sta SOLO nella cartella dati accanto all'exe
                return Path.Combine(AppPaths.Data, "Log", "Diagnostica");
            }
        }
        public static string FilePath => Path.Combine(Folder, $"diagnostica-{DateTime.Now:yyyy-MM-dd}.log");

        public static void Write(string context, Exception? ex = null)
        {
            if (!AppPaths.Writable) return; // alpha13: mai file nella cartella temporanea o non scrivibile
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Folder);
                    if (!_header) { _header = true; File.AppendAllText(FilePath, Header()); }
                    File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{context}] {(ex != null ? ex.ToString() : "")}{Environment.NewLine}");
                }
            }
            catch { }
        }

        private static string Header()
        {
            string nics;
            try
            {
                nics = string.Join("; ", (NetworkInterface.GetAllNetworkInterfaces() ?? Array.Empty<NetworkInterface>()).Select(n =>
                {
                    try { return $"{n.Name} ({n.NetworkInterfaceType}, {n.OperationalStatus}, IPv4 {n.GetIPProperties()?.UnicastAddresses?.Count(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? 0})"; }
                    catch (Exception e) { return $"? ({e.GetType().Name})"; }
                }));
            }
            catch (Exception e) { nics = "GetAllNetworkInterfaces: " + e.Message; }
            string data; try { data = (AppPaths.Portable ? "portable " : "installato ") + AppPaths.Data; } catch (Exception e) { data = e.Message; }
            return $"===== {Brand.Name} {Brand.Version} · {Environment.OSVersion} · {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture} · .NET {Environment.Version} · {data}{Environment.NewLine}" +
                   $"      schede: {nics}{Environment.NewLine}";
        }
    }

    /// <summary>
    /// alpha14.2: registro degli arresti imprevisti. Un'eccezione su un thread di lavoro non può essere fermata da .NET (il
    /// processo termina comunque): qui si scrive SUBITO un file dedicato Log\Diagnostica\crash-AAAA-MM-GG_HHMMSS.log con lo
    /// stack completo (oltre a diagnostica-AAAA-MM-GG.log e al registro giornaliero), si mostra un messaggio su Windows e al
    /// riavvio successivo una notifica indica il file. Le eccezioni dell'interfaccia sono invece gestite senza chiudere.
    /// </summary>
    internal static class CrashLog
    {
        public static string Folder => Diag.Folder;
        public static string? LastFile { get; private set; }
        private static string Marker => Path.Combine(Folder, "ultimo-arresto.txt");
        public static string Fatal(Exception ex, bool terminating = true)
        {
            string path = "";
            try
            {
                Diag.Write(terminating ? "ARRESTO IMPREVISTO" : "Eccezione non gestita", ex);
                FileLog.Write((terminating ? "ARRESTO IMPREVISTO: " : "Eccezione non gestita: ") + ex.GetType().Name + ": " + ex.Message);
                if (AppPaths.Writable)
                {
                    Directory.CreateDirectory(Folder);
                    path = Path.Combine(Folder, $"crash-{DateTime.Now:yyyy-MM-dd_HHmmss}.log");
                    File.WriteAllText(path, $"{Brand.Name} {Brand.Version} · {Environment.OSVersion} · .NET {Environment.Version}{Environment.NewLine}{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} thread {Environment.CurrentManagedThreadId}{Environment.NewLine}{ex}{Environment.NewLine}");
                    if (terminating) File.WriteAllText(Marker, path);
                    LastFile = path;
                }
            }
            catch { }
            if (terminating && OperatingSystem.IsWindows())
                try { MessageBoxW(IntPtr.Zero, $"{Brand.Name} si è chiuso per un errore imprevisto.\n\n{ex.GetType().Name}: {ex.Message}\n\nDettagli salvati in:\n{(path.Length > 0 ? path : Diag.FilePath)}", Brand.Name, 0x10); } catch { }
            return path;
        }
        /// <summary>Messaggio da mostrare all'avvio se la sessione precedente è terminata per un errore (una sola volta).</summary>
        public static string? PendingNotice()
        {
            try
            {
                if (!File.Exists(Marker)) return null;
                var p = File.ReadAllText(Marker).Trim(); File.Delete(Marker);
                return $"⚠ La sessione precedente si è chiusa per un errore imprevisto: dettagli in {p}";
            }
            catch { return null; }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
    }
}
