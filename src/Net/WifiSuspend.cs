// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    public sealed class WifiAdapter { public string Name = "", Guid = "", Description = ""; public DateTime At = DateTime.Now; }

    /// <summary>Accesso alle schede Wi-Fi (reale su Windows, finto nei test).</summary>
    public interface IWifiController
    {
        /// <summary>Schede senza fili reali (non virtuali/VPN) con link attivo.</summary>
        IReadOnlyList<WifiAdapter> ActiveWifi();
        Task<(bool ok, string output)> SetEnabled(string name, bool enable);
    }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
    [JsonSerializable(typeof(List<WifiAdapter>))]
    internal partial class WifiOffJson : JsonSerializerContext { }

    /// <summary>
    /// alpha16.7: «Sospendi Wi-Fi durante prova e taratura». Disattiva le schede Wi-Fi attive subito prima della misura e riattiva ESATTAMENTE quelle
    /// disattivate (anche su errore o annullamento). Prima di ogni disattivazione la scheda viene scritta in un piccolo file di recupero (cartella dati):
    /// se il programma si chiude a metà prova, all'avvio successivo <see cref="RecoverAsync"/> le riattiva e lo scrive nel registro.
    /// Non tocca mai la scheda cablata della prova.
    /// </summary>
    public static class WifiPseudo
    {
        private static readonly string[] Words = { "lightweight filter", "light-weight filter", "filter driver", "packet scheduler", "wfp native mac", "wfp 802.3", "native wifi filter", "qos packet", "kernel debug", "teredo", "6to4", "ip-https" };
        /// <summary>alpha16.8: istanze di filtri/binding (LWF, Filter Driver, QoS Packet Scheduler, «…-0000») che Windows mostra come schede ma non sono adattatori Wi-Fi reali: vanno ignorate in silenzio.</summary>
        public static bool IsPseudo(string? name, string? description = null)
        {
            var n = (name ?? "").Trim(); var d = (description ?? "").Trim();
            if (System.Text.RegularExpressions.Regex.IsMatch(n, @"-\d{4}$")) return true;
            var t = (n + " " + d).ToLowerInvariant();
            return Words.Any(w => t.Contains(w));
        }
    }

    public sealed class WifiSuspender
    {
        public const string FileName = "wifi-sospeso-da-networking.json";
        public static string PathIn(string folder) => Path.Combine(folder, FileName);

        private readonly string _folder; private readonly IWifiController _c;
        public Action<string> Log = _ => { };
        /// <summary>Pausa dopo la disattivazione perché le rotte si assestino (0 nei test).</summary>
        public int SettleMs = 1500;
        public List<WifiAdapter> Suspended { get; } = new List<WifiAdapter>();
        public WifiSuspender(string folder, IWifiController controller) { _folder = folder; _c = controller; }

        public static List<WifiAdapter> LoadFile(string folder)
        {
            try { var p = PathIn(folder); if (File.Exists(p)) return System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(p, Encoding.UTF8), WifiOffJson.Default.ListWifiAdapter) ?? new List<WifiAdapter>(); } catch { }
            return new List<WifiAdapter>();
        }
        private static void SaveFile(string folder, List<WifiAdapter> l)
        {
            var p = PathIn(folder);
            if (l.Count == 0) { try { File.Delete(p); } catch { } return; }
            SafeIo.WriteAllText(p, System.Text.Json.JsonSerializer.Serialize(l, WifiOffJson.Default.ListWifiAdapter), new UTF8Encoding(false));
        }
        private static bool Same(WifiAdapter a, WifiAdapter b) => a.Guid.Length > 0 && b.Guid.Length > 0 ? string.Equals(a.Guid, b.Guid, StringComparison.OrdinalIgnoreCase) : string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        private static void Forget(string folder, WifiAdapter a) { var l = LoadFile(folder); l.RemoveAll(x => Same(x, a)); try { SaveFile(folder, l); } catch { } }

        /// <summary>Schede Wi-Fi attive ora, senza la scheda cablata della prova.</summary>
        public List<WifiAdapter> Candidates(string wiredNic) =>
            _c.ActiveWifi().Where(a => !string.Equals(a.Name, wiredNic, StringComparison.OrdinalIgnoreCase) && NicProfile.IsSafeInterfaceName(a.Name) && !WifiPseudo.IsPseudo(a.Name, a.Description)).ToList();

        /// <summary>Disattiva le schede Wi-Fi attive; ogni scheda è messa nel file di recupero PRIMA di essere spenta.</summary>
        public async Task<List<WifiAdapter>> SuspendAsync(string wiredNic)
        {
            foreach (var a in Candidates(wiredNic))
            {
                var l = LoadFile(_folder); l.RemoveAll(x => Same(x, a)); a.At = DateTime.Now; l.Add(a);
                try { SaveFile(_folder, l); } catch (Exception ex) { Log($"Wi-Fi «{a.Name}» NON sospeso: file di recupero non scrivibile ({ex.Message})"); continue; }
                (bool ok, string output) r;
                try { r = await _c.SetEnabled(a.Name, false).ConfigureAwait(false); } catch (Exception ex) { r = (false, ex.Message); }
                if (r.ok) { Suspended.Add(a); Log("Wi-Fi sospeso: " + a.Name); }
                else { Forget(_folder, a); Log($"Wi-Fi «{a.Name}» non sospeso: {r.output.Trim()}"); }
            }
            if (Suspended.Count > 0 && SettleMs > 0) await Task.Delay(SettleMs).ConfigureAwait(false);
            return Suspended.ToList();
        }

        /// <summary>Riattiva esattamente le schede sospese (fino a 3 tentativi ciascuna). Restituisce true se tutte sono tornate attive.</summary>
        public async Task<bool> RestoreAsync()
        {
            bool all = true;
            foreach (var a in Suspended.ToList())
            {
                bool ok = false; string o = "";
                for (int t = 0; t < 3 && !ok; t++)
                {
                    try { var r = await _c.SetEnabled(a.Name, true).ConfigureAwait(false); ok = r.ok; o = r.output; } catch (Exception ex) { o = ex.Message; }
                    if (!ok && t < 2 && SettleMs > 0) await Task.Delay(500).ConfigureAwait(false);
                }
                if (ok) { Suspended.Remove(a); Forget(_folder, a); Log("Wi-Fi ripristinato: " + a.Name); }
                else { all = false; Log($"⚠ Wi-Fi «{a.Name}» NON ripristinato ({o.Trim()}): riattivarlo da Schede di rete (verrà ritentato al prossimo avvio)."); }
            }
            return all;
        }

        /// <summary>Avvio del programma: riattiva le schede Wi-Fi lasciate spente da una prova interrotta a forza. Restituisce quante ne ha riattivate.</summary>
        public static async Task<int> RecoverAsync(string folder, IWifiController c, Action<string> log)
        {
            int n = 0;
            foreach (var a in LoadFile(folder))
            {
                if (WifiPseudo.IsPseudo(a.Name, a.Description)) { Forget(folder, a); continue; }   // alpha16.8: pseudo-scheda (filtro): ignorata in silenzio
                if (!NicProfile.IsSafeInterfaceName(a.Name)) { log($"Wi-Fi sospeso dalla prova interrotta: nome «{a.Name}» non valido, voce rimossa."); Forget(folder, a); continue; }
                log($"Prova interrotta ({a.At:dd/MM/yyyy HH:mm:ss}): riattivazione del Wi-Fi «{a.Name}».");
                (bool ok, string output) r; try { r = await c.SetEnabled(a.Name, true).ConfigureAwait(false); } catch (Exception ex) { r = (false, ex.Message); }
                if (r.ok) { Forget(folder, a); n++; log("Wi-Fi ripristinato dopo chiusura imprevista: " + a.Name); }
                else log($"⚠ Wi-Fi «{a.Name}» forse ancora disattivato ({r.output.Trim()}): riattivarlo da Schede di rete.");
            }
            return n;
        }
    }
}
