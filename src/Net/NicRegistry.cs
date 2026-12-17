// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    public sealed class NicOffEntry { public string Guid = "", Name = "", Description = "", Reason = "lampeggio"; public DateTime At; }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
    [JsonSerializable(typeof(List<NicOffEntry>))]
    internal partial class NicOffJson : JsonSerializerContext { }

    /// <summary>
    /// alpha14: registro persistente (cartella dati) delle schede SPENTE DA networKING con il lampeggio porta: GUID dell'interfaccia,
    /// nome, ora. Al riavvio si riattivano SOLO queste voci (motivo «lampeggio»), mai schede virtuali/VPN, mai schede spente
    /// dall'utente o da altri programmi; la voce si cancella dopo la riattivazione riuscita.
    /// </summary>
    public static class NicRegistry
    {
        public const string FileName = "schede-spente-da-networking.json";
        public static string PathIn(string folder) => Path.Combine(folder, FileName);

        public static List<NicOffEntry> Load(string folder)
        {
            var l = new List<NicOffEntry>();
            try { var p = PathIn(folder); if (File.Exists(p)) l = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(p, Encoding.UTF8), NicOffJson.Default.ListNicOffEntry) ?? l; } catch { }
            // versioni precedenti: segnaposto di testo con il solo nome
            try
            {
                var old = PortBlink.PendingRecovery(folder);
                if (!string.IsNullOrWhiteSpace(old) && !l.Any(e => e.Name == old)) l.Add(new NicOffEntry { Name = old!, Reason = "lampeggio", At = File.GetLastWriteTime(Path.Combine(folder, PortBlink.MarkerName)) });
            }
            catch { }
            return l;
        }
        private static void Save(string folder, List<NicOffEntry> l)
        {
            var p = PathIn(folder);
            if (l.Count == 0) { try { File.Delete(p); } catch { } return; }
            SafeIo.WriteAllText(p, System.Text.Json.JsonSerializer.Serialize(l, NicOffJson.Default.ListNicOffEntry), new UTF8Encoding(false));
        }
        public static void Add(string folder, string guid, string name, string description, string reason = "lampeggio", DateTime? at = null)
        {
            var l = Load(folder); l.RemoveAll(e => Same(e, guid, name));
            l.Add(new NicOffEntry { Guid = guid ?? "", Name = name, Description = description ?? "", Reason = reason, At = at ?? DateTime.Now }); Save(folder, l);
        }
        public static void Remove(string folder, string guid, string name)
        {
            var l = Load(folder); int n = l.RemoveAll(e => Same(e, guid, name));
            if (l.All(e => e.Name != PortBlink.PendingRecovery(folder))) PortBlink.ClearMarker(folder);
            Save(folder, l);
        }
        private static bool Same(NicOffEntry e, string? guid, string name) => (guid ?? "").Length > 0 && e.Guid.Length > 0 ? string.Equals(e.Guid, guid, StringComparison.OrdinalIgnoreCase) : string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase);

        /// <summary>Schede da riattivare all'avvio: solo voci del lampeggio, nome attuale ricavato dal GUID se la scheda è visibile,
        /// mai virtuali/VPN, mai nomi non sicuri. Le voci scartate vengono comunque tolte dal registro (motivo nel testo).</summary>
        public static List<(NicOffEntry entry, string name, string skip)> Plan(IEnumerable<NicOffEntry> entries, IReadOnlyList<NicCandidate> current)
        {
            var o = new List<(NicOffEntry, string, string)>();
            foreach (var e in entries)
            {
                var now = e.Guid.Length > 0 ? current.FirstOrDefault(c => string.Equals(c.Id, e.Guid, StringComparison.OrdinalIgnoreCase)) : null;
                var name = now?.Name ?? e.Name;
                string skip = e.Reason != "lampeggio" ? "non spenta dal lampeggio di networKING"
                    : NicSelect.IsVirtualText(name, now?.Description ?? e.Description) ? "scheda virtuale/VPN: mai riattivata in automatico"
                    : !NicProfile.IsSafeInterfaceName(name) ? "nome della scheda non valido" : "";
                o.Add((e, name, skip));
            }
            return o;
        }

        // ------------------------------------------------------------ schede gestite da un servizio (ZeroTier One)
        /// <summary>Processi del servizio ZeroTier One (lettura dell'elenco processi, nessuna azione sui servizi).</summary>
        public static Func<bool> ZeroTierRunning = () =>
        {
            try { return new[] { "zerotier-one_x64", "zerotier-one_x86", "zerotier-one" }.Any(n => Process.GetProcessesByName(n).Length > 0); } catch { return false; }
        };
        public static bool IsZeroTier(NicCandidate c) => (c.Name + " " + c.Description).IndexOf("zerotier", StringComparison.OrdinalIgnoreCase) >= 0;
        /// <summary>Spiegazione (suggerimento) quando una scheda virtuale è gestita da un servizio che la riattiva da solo.</summary>
        public static string ServiceHint(NicCandidate c)
        {
            if (!IsZeroTier(c)) return "";
            return ZeroTierRunning()
                ? "Questa scheda virtuale è gestita dal servizio ZeroTier One, che è in esecuzione: il servizio la ricrea o la riattiva da solo (all'avvio del servizio, al riavvio di Windows o alla riconnessione alla rete ZeroTier), anche se è stata disattivata in Windows. networKING non la riattiva e non tocca i servizi: per tenerla spenta lasciare la rete dal client ZeroTier o fermare il servizio da «Servizi» di Windows; per ignorarla nei test usare «Escludi dai test»."
                : "Scheda virtuale ZeroTier: se il servizio ZeroTier One viene avviato, può riattivarla da solo. networKING non la riattiva mai in automatico.";
        }
    }
}
