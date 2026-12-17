// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>Errore di salvataggio con messaggio già in italiano (il dettaglio tecnico è tra parentesi).</summary>
    public sealed class SaveException : IOException
    {
        public string Target { get; }
        public bool Blocked { get; }
        public SaveException(string message, string target, bool blocked, Exception? inner) : base(message, inner) { Target = target; Blocked = blocked; }
    }

    /// <summary>
    /// Scritture su disco dell'app e del server di test (alpha12): crea sempre la cartella, nomi di file validi su Windows,
    /// Documenti letti con Environment.GetFolderPath (anche con OneDrive «Spostamento cartelle note»), messaggi d'errore in
    /// italiano. «Accesso controllato alle cartelle» di Sicurezza di Windows blocca le app non consentite nei Documenti:
    /// CreateDirectory allora fallisce con ERROR_FILE_NOT_FOUND (FileNotFoundException «Could not find file» sulla cartella).
    /// </summary>
    public static class SafeIo
    {
        private const int HrFileNotFound = unchecked((int)0x80070002), HrPathNotFound = unchecked((int)0x80070003), HrAccess = unchecked((int)0x80070005),
            HrSharing = unchecked((int)0x80070020), HrLock = unchecked((int)0x80070021), HrDiskFull = unchecked((int)0x80070070), HrHandleDiskFull = unchecked((int)0x80070027),
            HrNotReady = unchecked((int)0x80070015), HrWriteProtect = unchecked((int)0x80070013), HrBadName = unchecked((int)0x8007007B), HrExists = unchecked((int)0x800700B7),
            HrCloudProvider = unchecked((int)0x8007016A), HrCloudOffline = unchecked((int)0x8007017C);

        /// <summary>Solo per i test automatici: Documenti finti (cartella vuota, con spazi, stile OneDrive).</summary>
        public static string? DocumentsOverride { get; set; }

        /// <summary>Cartella Documenti dell'utente (con OneDrive KFM è quella redirezionata, es. C:\Users\x\OneDrive\Documenti).</summary>
        public static string Documents()
        {
            if (!string.IsNullOrWhiteSpace(DocumentsOverride)) return DocumentsOverride!;
            var d = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrWhiteSpace(d)) d = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrWhiteSpace(d)) { var h = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); if (!string.IsNullOrWhiteSpace(h)) d = Path.Combine(h, "Documents"); }
            if (string.IsNullOrWhiteSpace(d)) d = AppContext.BaseDirectory;
            return d;
        }

        private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        /// <summary>Nome di file o cartella valido su Windows e macOS: niente &lt;&gt;:"/\|?*, caratteri di controllo, nomi di dispositivo, punti o spazi finali.</summary>
        public static string SafeName(string? s, int max = 60, string empty = "senza-nome")
        {
            var sb = new StringBuilder();
            foreach (var ch in (s ?? "").Normalize(NormalizationForm.FormC).Trim())
            {
                if (ch < 32 || ch == 127 || "<>:\"/\\|?*".IndexOf(ch) >= 0) sb.Append('-');
                else if (char.IsWhiteSpace(ch)) sb.Append(' ');
                else if (char.IsSurrogate(ch) || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format) continue;
                else sb.Append(ch);
            }
            var t = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"[ ]{2,}", " ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"-{2,}", "-").Trim(' ', '.', '-');
            if (t.Length > max) t = t.Substring(0, max).Trim(' ', '.', '-');
            if (t.Length == 0) t = empty;
            if (Reserved.Contains(t.Split('.')[0].Trim().ToUpperInvariant())) t = "_" + t;
            return t;
        }

        /// <summary>Data e ora per i nomi di file: «aaaa-mm-gg_hhmm» (o con i secondi), mai «:».</summary>
        public static string Stamp(DateTime t, bool seconds = false) => t.ToString(seconds ? "yyyy-MM-dd_HHmmss" : "yyyy-MM-dd_HHmm", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Unisce le parti con «_», ciascuna resa sicura.</summary>
        public static string Stem(params string?[] parts) => string.Join("_", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => SafeName(p, 60)));

        /// <summary>Percorso libero «cartella\nome.ext», poi «nome_2.ext»… Nome reso sicuro e accorciato se il percorso supera 240 caratteri.</summary>
        public static string FreeFile(string folder, string stem, string ext)
        {
            stem = SafeName(stem, 120, "file");
            ext = ext.Length > 0 && ext[0] != '.' ? "." + ext : ext;
            var room = 240 - Path.GetFullPath(folder).Length - 1 - ext.Length - 4;
            if (room < 8) room = 8;
            if (stem.Length > room) stem = stem.Substring(0, room).Trim(' ', '.', '-', '_');
            var p = Path.Combine(folder, stem + ext);
            for (int i = 2; File.Exists(p) || Directory.Exists(p); i++) p = Path.Combine(folder, $"{stem}_{i}{ext}");
            return p;
        }

        /// <summary>Crea la cartella (e le superiori) se manca; errori in italiano.</summary>
        public static string EnsureDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) throw new SaveException("Cartella di destinazione non indicata.", "", false, null);
            try
            {
                var full = Path.GetFullPath(dir);
                if (File.Exists(full)) throw new SaveException($"Non si può creare la cartella «{full}»: esiste già un file con lo stesso nome.", full, false, null);
                if (!Directory.Exists(full)) Directory.CreateDirectory(full);
                return full;
            }
            catch (SaveException) { throw; }
            catch (Exception ex) { throw Wrap(ex, dir, creatingDir: true); }
        }

        public static void WriteAllText(string path, string text) => WriteAllText(path, text, new UTF8Encoding(false));
        public static void WriteAllText(string path, string text, Encoding enc) => Write(path, () => File.WriteAllText(path, text, enc));
        public static void WriteAllBytes(string path, byte[] data) => Write(path, () => File.WriteAllBytes(path, data));
        public static void WriteAllLines(string path, System.Collections.Generic.IEnumerable<string> lines, Encoding enc) => Write(path, () => File.WriteAllLines(path, lines, enc));
        public static void AppendAllText(string path, string text) => Write(path, () => File.AppendAllText(path, text, new UTF8Encoding(false)));

        /// <summary>Scrittura atomica: file temporaneo nella stessa cartella e sostituzione (il precedente resta in .bak).</summary>
        public static void WriteAtomic(string path, byte[] data) => Write(path, () =>
        {
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { fs.Write(data, 0, data.Length); fs.Flush(true); }
            if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", true);
            else File.Move(tmp, path);
        });

        private static void Write(string path, Action a)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) EnsureDir(dir);
            try { a(); }
            catch (Exception ex) { throw Wrap(ex, path, creatingDir: false); }
            ExportOpen.Register(path); // alpha13: i file scritti dall'app sono apribili con «Apri file», ovunque siano
        }

        /// <summary>Vero se nella cartella si può creare (e cancellare) un file.</summary>
        public static bool CanWrite(string dir)
        {
            try { EnsureDir(dir); var t = Path.Combine(dir, ".scrittura-" + Guid.NewGuid().ToString("N").Substring(0, 6)); File.WriteAllText(t, ""); File.Delete(t); return true; }
            catch { return false; }
        }

        private static readonly ConcurrentDictionary<string, (string dir, string note)> Resolved = new ConcurrentDictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Cartella utente preferita (es. Documenti\iSINAPSi networKING\Lavorazioni); se Windows ne blocca la scrittura
        /// (Accesso controllato alle cartelle, permessi, OneDrive non disponibile) si usa <paramref name="fallback"/> e
        /// <paramref name="note"/> spiega il perché. Il risultato è ricordato per la sessione.
        /// </summary>
        public static string Resolve(string preferred, string? fallback, out string note)
        {
            if (Resolved.TryGetValue(preferred, out var r)) { note = r.note; return r.dir; }
            try { EnsureDir(preferred); if (!CanWrite(preferred)) throw new SaveException($"La cartella «{preferred}» non è scrivibile.", preferred, true, null); note = ""; Resolved[preferred] = (preferred, ""); return preferred; }
            catch (SaveException ex) when (!string.IsNullOrWhiteSpace(fallback))
            {
                EnsureDir(fallback!);
                note = ex.Message + Environment.NewLine + $"I file vengono salvati in: {fallback}";
                Resolved[preferred] = (fallback!, note); return fallback!;
            }
        }
        /// <summary>Cartella già risolta da <see cref="Resolve"/> (senza creare nulla); altrimenti quella preferita.</summary>
        public static string Peek(string preferred) => Resolved.TryGetValue(preferred, out var r) ? r.dir : preferred;
        /// <summary>Per i test: dimentica le cartelle già risolte.</summary>
        public static void ResetResolved() => Resolved.Clear();

        private static bool IsBlocked(Exception ex) => ex is UnauthorizedAccessException || ex.HResult == HrAccess || ex is FileNotFoundException || ex.HResult == HrFileNotFound;

        /// <summary>Messaggio italiano per un errore di scrittura su <paramref name="target"/>; dettaglio tecnico tra parentesi.</summary>
        public static SaveException Wrap(Exception ex, string target, bool creatingDir)
        {
            if (ex is SaveException se) return se;
            string full; try { full = Path.GetFullPath(target); } catch { full = target; }
            var detail = $"(dettaglio: {ex.GetType().Name}, codice 0x{ex.HResult:X8})";
            var what = creatingDir ? $"Windows non ha permesso di creare la cartella «{full}»." : $"Windows non ha permesso di scrivere il file «{full}».";
            string msg; bool blocked = false;
            if (ex is FileNotFoundException || ex.HResult == HrFileNotFound)
            {
                blocked = true;
                msg = what + " Probabile blocco di «Accesso controllato alle cartelle» (Sicurezza di Windows › Protezione ransomware): " +
                      $"consenti {ExeName()} oppure scegli un'altra cartella.";
            }
            else if (ex is UnauthorizedAccessException || ex.HResult == HrAccess)
            {
                blocked = true;
                msg = what + " Accesso negato: cartella protetta, di sola lettura o bloccata da «Accesso controllato alle cartelle». Scegli un'altra cartella o consenti il programma in Sicurezza di Windows.";
            }
            else if (ex is DirectoryNotFoundException || ex.HResult == HrPathNotFound) msg = what + " Una parte del percorso non esiste o non è raggiungibile (disco o chiavetta scollegati, cartella di rete non disponibile).";
            else if (ex is PathTooLongException) msg = what + " Il percorso è troppo lungo per Windows: scegli una cartella più vicina alla radice o un nome più corto.";
            else if (ex.HResult == HrSharing || ex.HResult == HrLock) msg = what + " Il file è aperto in un altro programma (per esempio Excel o un lettore PDF): chiudilo e riprova.";
            else if (ex.HResult == HrDiskFull || ex.HResult == HrHandleDiskFull) msg = what + " Il disco è pieno.";
            else if (ex.HResult == HrWriteProtect) msg = what + " Il disco o la chiavetta sono protetti da scrittura.";
            else if (ex.HResult == HrNotReady) msg = what + " Il disco non è pronto (chiavetta o disco di rete scollegati).";
            else if (ex.HResult == HrBadName || ex is ArgumentException || ex is NotSupportedException) msg = what + " Il nome contiene caratteri non validi.";
            else if (ex.HResult == HrExists) msg = what + " Esiste già un file o una cartella con lo stesso nome.";
            else if (ex.HResult == HrCloudProvider || ex.HResult == HrCloudOffline) msg = what + " OneDrive non è disponibile (non avviato, non connesso o in pausa): avvialo o scegli una cartella locale.";
            else msg = what + " Errore di scrittura su disco.";
            return new SaveException(msg + " " + detail, full, blocked, ex);
        }

        /// <summary>Testo italiano per qualunque errore di salvataggio/lettura mostrato all'utente (mai il messaggio inglese grezzo).</summary>
        public static string Describe(Exception ex, string? target = null, bool reading = false)
        {
            if (ex is AggregateException ag && ag.InnerExceptions.Count == 1) ex = ag.InnerExceptions[0];
            if (ex is SaveException se) return se.Message;
            if (reading)
            {
                var t = target ?? "";
                var detail = $"(dettaglio: {ex.GetType().Name}, codice 0x{ex.HResult:X8})";
                if (ex is FileNotFoundException) return $"File non trovato: «{t}». {detail}";
                if (ex is DirectoryNotFoundException) return $"Cartella non trovata: «{t}». {detail}";
                if (ex is UnauthorizedAccessException) return $"Accesso negato al file «{t}». {detail}";
                if (ex is InvalidDataException || ex is System.Text.Json.JsonException || ex is FormatException) return $"Il file «{t}» non è nel formato atteso{(ex is InvalidDataException && !HasEnglish(ex.Message) ? ": " + ex.Message : "")}. {detail}";
                if (ex.HResult == HrSharing || ex.HResult == HrLock) return $"Il file «{t}» è aperto in un altro programma. {detail}";
                return $"Il file «{t}» non è leggibile. {detail}";
            }
            if (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) return Wrap(ex, target ?? "", false).Message;
            if (!HasEnglish(ex.Message)) return ex.Message;   // messaggi già italiani del programma (InvalidOperationException ecc.)
            return $"Operazione non riuscita (dettaglio: {ex.GetType().Name}, codice 0x{ex.HResult:X8}).";
        }

        private static readonly string[] English = { " the ", "could not", "cannot", "access to", "denied", "not found", "invalid", "is not", "failed", "unable", "object reference", "value cannot", "exception" };
        /// <summary>Euristica: il testo sembra un messaggio .NET in inglese.</summary>
        public static bool HasEnglish(string? s) { var l = " " + System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\(dettaglio:[^)]*\)", "").ToLowerInvariant() + " "; return English.Any(w => l.Contains(w)); }

        private static string ExeName()
        {
            try { var p = Environment.ProcessPath; if (!string.IsNullOrEmpty(p)) return "«" + p + "»"; } catch { }
            return "l'eseguibile del programma";
        }
    }
}
