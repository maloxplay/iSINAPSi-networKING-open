// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// alpha5 → alpha13: controllo del percorso prima di «Apri file» / «Apri cartella» (solo su clic).
    /// Si apre un file solo se: esiste, ha estensione CSV/HTML/PDF/TXT, non è un collegamento, non contiene «..»,
    /// virgolette o caratteri di controllo, E l'ha scritto networKING in questa sessione (registro dei file scritti
    /// da SafeIo, ovunque: Esportazioni, cartella lavorazione, cartella di riserva, cartella scelta a mano)
    /// OPPURE sta direttamente nella cartella Esportazioni. Il confronto usa percorsi canonici: GetFullPath, maiuscole/minuscole
    /// indifferenti su Windows e macOS, nomi brevi 8.3, giunzioni e collegamenti simbolici risolti (GetFinalPathNameByHandle).
    /// Una cartella si apre se è una delle cartelle dell'app (o dentro una di esse) o se l'app vi ha scritto un file.
    /// </summary>
    public static class ExportOpen
    {
        public static readonly string[] AllowedExtensions = { ".csv", ".html", ".pdf", ".txt", ".png", ".svg" };

        private static StringComparer Cmp => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        private static StringComparison CmpS => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        private static readonly ConcurrentDictionary<string, byte> Files = new ConcurrentDictionary<string, byte>(Cmp);
        private static readonly ConcurrentDictionary<string, byte> Dirs = new ConcurrentDictionary<string, byte>(Cmp);

        /// <summary>Chiamato da SafeIo dopo ogni scrittura riuscita: il file (se di tipo apribile) e la sua cartella diventano apribili.</summary>
        public static void Register(string path)
        {
            try
            {
                var f = Path.GetFullPath(path);
                var dir = Path.GetDirectoryName(f);
                if (!string.IsNullOrEmpty(dir)) Dirs[Canonical(dir)] = 0;
                if (AllowedExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())) Files[Canonical(f)] = 0;
            }
            catch { /* il registro non deve mai far fallire un salvataggio */ }
        }

        public static bool IsRegistered(string path) { try { return Files.ContainsKey(Canonical(Path.GetFullPath(path))); } catch { return false; } }
        /// <summary>Solo per i test.</summary>
        public static void ClearRegistry() { Files.Clear(); Dirs.Clear(); }

        /// <summary>null se il file è apribile (in <paramref name="full"/> il percorso normalizzato), altrimenti il motivo in italiano.</summary>
        public static string? Validate(string? path, string exportsDir, out string full, bool checkFile = true)
        {
            full = "";
            var basic = Basic(path, out var f); if (basic != null) return basic;
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext)) return "estensione non ammessa (solo CSV, HTML, PDF, TXT, PNG, SVG)";
            if (checkFile)
            {
                var fi = new FileInfo(f);
                if (!fi.Exists) return "il file non esiste più";
                if (fi.Attributes.HasFlag(FileAttributes.ReparsePoint) || fi.LinkTarget != null) return "collegamento simbolico non ammesso";
            }
            var c = Canonical(f);
            bool registered = Files.ContainsKey(c);
            bool inExports = false;
            try
            {
                var dir = Canonical(Path.GetFullPath(exportsDir).TrimEnd('\\', '/'));
                var parent = (Path.GetDirectoryName(c) ?? "").TrimEnd('\\', '/');
                inExports = string.Equals(parent, dir, CmpS);
            }
            catch { }
            if (!registered && !inExports) return "il file non è stato creato da networKING in questa sessione né si trova nella cartella Esportazioni";
            full = f; return null;
        }

        /// <summary>null se la cartella è apribile: una cartella dell'app (o una sua sottocartella) o una cartella in cui l'app ha scritto.</summary>
        public static string? ValidateFolder(string? path, IEnumerable<string?> roots, out string full)
        {
            full = "";
            var basic = Basic(path, out var f); if (basic != null) return basic;
            f = f.TrimEnd('\\', '/'); if (f.Length == 0) return "percorso non valido";
            var di = new DirectoryInfo(f);
            if (!di.Exists) return "la cartella non esiste più";
            if (di.Attributes.HasFlag(FileAttributes.ReparsePoint) || di.LinkTarget != null) return "collegamento simbolico non ammesso";
            var c = Canonical(f).TrimEnd('\\', '/');
            bool ok = Dirs.ContainsKey(c);
            if (!ok)
                foreach (var r in roots)
                {
                    if (string.IsNullOrWhiteSpace(r)) continue;
                    string rc; try { rc = Canonical(Path.GetFullPath(r!)).TrimEnd('\\', '/'); } catch { continue; }
                    if (rc.Length < 3) continue; // mai la radice di un disco
                    if (string.Equals(c, rc, CmpS) || c.StartsWith(rc + Path.DirectorySeparatorChar, CmpS) || c.StartsWith(rc + "/", CmpS)) { ok = true; break; }
                }
            if (!ok) return "la cartella non è una cartella di networKING";
            full = f; return null;
        }

        private static string? Basic(string? path, out string f)
        {
            f = "";
            if (string.IsNullOrWhiteSpace(path)) return "percorso vuoto";
            if (path.Any(c => char.IsControl(c) || c == '"')) return "caratteri non ammessi nel percorso";
            if (!Path.IsPathFullyQualified(path)) return "percorso non assoluto";
            if (path.Split('\\', '/').Any(p => p == ".." || p == ".")) return "percorso con «..» non ammesso";
            try { f = Path.GetFullPath(path); } catch (Exception) { return "percorso non valido"; }
            return null;
        }

        /// <summary>
        /// Percorso canonico per i confronti: su Windows quello finale restituito dal sistema (nomi lunghi al posto degli 8.3,
        /// giunzioni e collegamenti risolti, unità OneDrive/subst risolte); altrove i collegamenti simbolici risolti un componente alla volta.
        /// Se il percorso non esiste si risolve la parte esistente e si aggiunge il resto.
        /// </summary>
        public static string Canonical(string fullPath)
        {
            var p = Path.GetFullPath(fullPath);
            var rest = new Stack<string>();
            var cur = p;
            while (!File.Exists(cur) && !Directory.Exists(cur))
            {
                var parent = Path.GetDirectoryName(cur.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(parent) || parent == cur) return p;
                rest.Push(Path.GetFileName(cur.TrimEnd('\\', '/'))); cur = parent;
            }
            var real = OperatingSystem.IsWindows() ? (WinFinal(cur) ?? cur) : Managed(cur);
            while (rest.Count > 0) real = Path.Combine(real, rest.Pop());
            return real;
        }

        private static string Managed(string p)
        {
            var root = Path.GetPathRoot(p) ?? "/";
            var cur = root;
            foreach (var part in p.Substring(root.Length).Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            {
                cur = Path.Combine(cur, part);
                for (int hop = 0; hop < 40; hop++)
                {
                    FileSystemInfo fi = Directory.Exists(cur) ? new DirectoryInfo(cur) : new FileInfo(cur);
                    var t = fi.LinkTarget; if (t == null) break;
                    cur = Path.GetFullPath(Path.IsPathRooted(t) ? t : Path.Combine(Path.GetDirectoryName(cur) ?? root, t));
                }
            }
            return cur;
        }

        // ---- Windows: GetFinalPathNameByHandle (risolve 8.3, giunzioni, collegamenti, maiuscole reali) ----
        private static string? WinFinal(string p)
        {
            try
            {
                var h = CreateFileW(p, 0, 7, IntPtr.Zero, 3, 0x02000000 /* BACKUP_SEMANTICS: anche cartelle */, IntPtr.Zero);
                if (h == IntPtr.Zero || h == new IntPtr(-1)) return null;
                try
                {
                    var sb = new StringBuilder(1024);
                    var n = GetFinalPathNameByHandleW(h, sb, (uint)sb.Capacity, 0);
                    if (n == 0 || n >= sb.Capacity) return null;
                    var s = sb.ToString();
                    if (s.StartsWith(@"\\?\UNC\", StringComparison.Ordinal)) s = @"\\" + s.Substring(8);
                    else if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s.Substring(4);
                    return s;
                }
                finally { CloseHandle(h); }
            }
            catch { return null; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(IntPtr h, StringBuilder path, uint len, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr h);

        /// <summary>Argomenti documentati di Esplora file: /select,"percorso" (il percorso è già validato e privo di virgolette).</summary>
        public static string ExplorerSelectArgs(string fullPath)
        {
            if (fullPath.Contains('"')) throw new ArgumentException("virgolette nel percorso", nameof(fullPath));
            return "/select,\"" + fullPath + "\"";
        }
    }

    /// <summary>
    /// alpha13: riconosce l'avvio dall'interno di uno ZIP (Esplora risorse lo estrae in %TEMP%\Temp1_nome.zip\…, cartella effimera)
    /// o da altre cartelle temporanee (7-Zip 7zO…, WinRAR Rar$EX…), e la cartella del programma non scrivibile.
    /// In questi casi non si salva nulla finché l'utente non estrae/sposta l'exe o sceglie a mano una cartella (nessuna riserva automatica).
    /// </summary>
    public static class LaunchCheck
    {
        public enum Kind { Normal, FromZip, ReadOnly, Chosen }
        private static readonly Regex TempSeg = new Regex(@"^(Temp\d+_.+\.zip|7zO[0-9A-Za-z]+|Rar\$[A-Za-z]{2}[0-9a-z.]*|wz[0-9a-f]{2,})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Vero se la cartella del programma è sotto la cartella temporanea indicata o ha un componente tipico dell'estrazione al volo da uno ZIP.</summary>
        public static bool IsTempOrZip(string exeDir, string? tempDir)
        {
            if (string.IsNullOrWhiteSpace(exeDir)) return false;
            var parts = exeDir.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Any(p => TempSeg.IsMatch(p))) return true;
            if (string.IsNullOrWhiteSpace(tempDir)) return false;
            try
            {
                var a = ExportOpen.Canonical(Path.GetFullPath(exeDir)).TrimEnd('\\', '/');
                var t = ExportOpen.Canonical(Path.GetFullPath(tempDir!)).TrimEnd('\\', '/');
                if (t.Length < 3) return false;
                var cmp = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                return string.Equals(a, t, cmp) || a.StartsWith(t + "\\", cmp) || a.StartsWith(t + "/", cmp);
            }
            catch { return false; }
        }

        /// <summary>
        /// alpha13 (decisione finale): i dati stanno SOLO accanto all'exe; nessuna riserva automatica (profilo, Documenti, Temp).
        /// Se lì non si può scrivere, messaggio breve: spostare/estrarre l'exe oppure scegliere a mano una cartella.
        /// </summary>
        public static string? Warning(Kind k, string program, string exeDir) => k switch
        {
            Kind.FromZip => $"{program} è avviato dall'interno dello ZIP: lì non può salvare nulla.\n" +
                            "Estrai lo ZIP (clic destro › «Estrai tutto…») e avvia l'exe dalla cartella estratta, oppure scegli una cartella in cui salvare i dati.",
            Kind.ReadOnly => $"Nella cartella del programma non si può scrivere:\n{exeDir}\n" +
                             "Sposta l'exe in una cartella scrivibile (per esempio C:\\iSINAPSi), oppure scegli una cartella in cui salvare i dati.",
            _ => null,
        };

        /// <summary>null se la cartella scelta a mano va bene per i dati (scrivibile, non temporanea), altrimenti il motivo in italiano.</summary>
        public static string? CheckChosen(string? dir, string? tempDir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return "Nessuna cartella scelta.";
            if (IsTempOrZip(dir!, tempDir)) return "La cartella scelta è temporanea (ZIP o %TEMP%): scegline un'altra.";
            if (!SafeIo.CanWrite(dir!)) return $"Nella cartella «{dir}» non si può scrivere: scegline un'altra.";
            return null;
        }
    }
}
