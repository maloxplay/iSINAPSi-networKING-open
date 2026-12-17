// SPDX-License-Identifier: GPL-3.0-only
using System;
using ISinapsiNetworking.Core;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// «Lampeggio porta»: disattiva e riattiva la scheda cablata scelta ogni 2 secondi finché il tecnico preme STOP, così il LED della
    /// porta dello switch lampeggia e si ritrova la presa corrispondente. La scheda viene SEMPRE riattivata alla fine (STOP, errore,
    /// chiusura del programma: try/finally); un file segnaposto nella cartella dati permette di riattivarla al riavvio se il programma
    /// fosse stato terminato a forza mentre la scheda era disattivata.
    /// </summary>
    public sealed class PortBlink
    {
        public const int IntervalMs = 2000;
        public const string MarkerName = "lampeggio-porta-in-corso.txt";

        /// <summary>Attiva (true) o disattiva (false) la scheda; restituisce esito e testo.</summary>
        public Func<string, bool, Task<(bool ok, string output)>> SetAdmin = (n, e) => Task.FromResult((false, "non disponibile"));
        public Action<string>? Log;
        /// <summary>Ciclo, secondi trascorsi, scheda attiva in questo momento.</summary>
        public Action<int, double, bool>? Tick;
        public string MarkerFolder = "";
        /// <summary>alpha14: GUID e descrizione dell'interfaccia, per il registro delle schede spente da networKING.</summary>
        public string Guid = "", Description = "";
        public Func<int, CancellationToken, Task> Delay = (ms, ct) => Task.Delay(ms, ct);

        public int Cycles { get; private set; }
        public bool Restored { get; private set; }
        public string Error { get; private set; } = "";

        private string Marker => Path.Combine(MarkerFolder, MarkerName);

        public static string? PendingRecovery(string folder)
        {
            try { var p = Path.Combine(folder, MarkerName); return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8).Trim() : null; } catch { return null; }
        }
        public static void ClearMarker(string folder) { try { File.Delete(Path.Combine(folder, MarkerName)); } catch { } }

        public async Task RunAsync(string nic, CancellationToken ct)
        {
            var t0 = DateTime.UtcNow; bool disabled = false;
            Cycles = 0; Restored = false; Error = "";
            try
            {
                if (MarkerFolder.Length > 0) NicRegistry.Add(MarkerFolder, Guid, nic, Description, "lampeggio");
                Log?.Invoke($"Lampeggio porta su «{nic}»: scheda disattivata e riattivata ogni {IntervalMs / 1000} s fino a STOP.");
                while (!ct.IsCancellationRequested)
                {
                    var (ok, o) = await SetAdmin(nic, false).ConfigureAwait(false);
                    if (!ok) { Error = "Disattivazione non riuscita: " + o.Trim(); break; }
                    disabled = true; Cycles++;
                    Tick?.Invoke(Cycles, (DateTime.UtcNow - t0).TotalSeconds, false);
                    try { await Delay(IntervalMs, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
                    (ok, o) = await SetAdmin(nic, true).ConfigureAwait(false);
                    if (!ok) { Error = "Riattivazione non riuscita: " + o.Trim(); break; }
                    disabled = false;
                    Tick?.Invoke(Cycles, (DateTime.UtcNow - t0).TotalSeconds, true);
                    if (ct.IsCancellationRequested) break;
                    try { await Delay(IntervalMs, ct).ConfigureAwait(false); } catch (OperationCanceledException) { }
                }
            }
            catch (Exception ex) { Error = ex.Message; }
            finally
            {
                // sempre: la scheda torna attiva (anche se lo stato non è certo, il comando «attiva» è idempotente)
                for (int i = 0; i < 3 && !Restored; i++)
                {
                    try { var (ok, o) = await SetAdmin(nic, true).ConfigureAwait(false); Restored = ok; if (!ok) Log?.Invoke("Riattivazione: " + o.Trim()); }
                    catch (Exception ex) { Log?.Invoke("Riattivazione: " + ex.Message); }
                    if (!Restored) await Task.Delay(500).ConfigureAwait(false);
                }
                if (Restored && MarkerFolder.Length > 0) NicRegistry.Remove(MarkerFolder, Guid, nic);
                Log?.Invoke($"Lampeggio porta terminato dopo {Cycles} cicli in {(DateTime.UtcNow - t0).TotalSeconds:0} s" + (Error.Length > 0 ? " · " + Error : "") +
                    (Restored ? " · scheda riattivata." : disabled ? " · ATTENZIONE: scheda forse ancora disattivata, riattivarla da Schede di rete." : "."));
            }
        }
    }
}
