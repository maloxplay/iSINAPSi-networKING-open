// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    /// <summary>Stato del risparmio energetico di Windows: modalità (overlay di Windows 11, oppure profilo energetico su Windows 10) e risparmio batteria.</summary>
    public sealed class PowerModeState
    {
        /// <summary>«overlay» (modalità di alimentazione di Windows 11), «scheme» (profilo energetico, Windows 10) o «» (non leggibile / non Windows).</summary>
        public string Kind = "";
        /// <summary>GUID della modalità/profilo attuale.</summary>
        public string Id = "";
        /// <summary>Nome leggibile (es. «Prestazioni migliori», «Bilanciato», «Prestazioni elevate»).</summary>
        public string Name = "";
        /// <summary>Risparmio batteria attivo (solo letto: il programma non lo modifica).</summary>
        public bool BatterySaver;
        /// <summary>alpha16.8: profilo energetico di base attivo (GUID e nome), anche quando la modalità è l'overlay: serve a riconoscere «Prestazioni eccellenti» (Ultimate Performance).</summary>
        public string SchemeId = "", SchemeName = "";
        public bool Known => Kind.Length > 0;
    }

    public interface IPowerPerfController
    {
        PowerModeState Read();
        /// <summary>Passa a «Prestazioni migliori» (overlay) o al profilo «Prestazioni elevate» se non c'è overlay. Restituisce (riuscito, stato precedente, messaggio).</summary>
        (bool ok, PowerModeState prev, string msg) SetBest();
        /// <summary>Ripristina esattamente la modalità/profilo precedente.</summary>
        (bool ok, string msg) Restore(PowerModeState prev);
    }

    public sealed class PerfRecovery
    {
        public string Kind = "", Id = "", Name = "";
        public DateTime At = DateTime.Now;
    }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
    [JsonSerializable(typeof(PerfRecovery))]
    internal partial class PerfJson : JsonSerializerContext { }

    /// <summary>
    /// alpha16.8: «Massime prestazioni durante prova e taratura». Subito prima della misura mette Windows in «Prestazioni migliori» (overlay di Windows 11, anche a batteria)
    /// o, se non c'è overlay (Windows 10), nel profilo «Prestazioni elevate»; alla fine (anche su errore o annullamento) ripristina ESATTAMENTE lo stato precedente.
    /// Prima di cambiare scrive un piccolo file di recupero: se il programma si chiude a metà, all'avvio successivo ripristina e lo scrive nel registro.
    /// Il risparmio batteria non viene mai modificato.
    /// </summary>
    public sealed class PowerPerfBooster
    {
        public const string FileName = "prestazioni-da-networking.json";
        public static string PathIn(string folder) => Path.Combine(folder, FileName);

        private readonly string _folder; private readonly IPowerPerfController _c;
        public Action<string> Log = _ => { };
        public PowerModeState? Previous { get; private set; }
        /// <summary>Modalità effettivamente attiva durante la misura (dopo l'eventuale cambio).</summary>
        public PowerModeState? Used { get; private set; }
        public bool BatterySaver { get; private set; }

        public PowerPerfBooster(string folder, IPowerPerfController c) { _folder = folder; _c = c; }

        public static string KindText(string kind) => kind == "overlay" ? "modalità" : kind == "scheme" ? "profilo" : "modalità";

        /// <summary>Legge lo stato attuale (anche con l'opzione spenta) e, se richiesto, attiva le massime prestazioni.</summary>
        public PowerModeState Before(bool enable)
        {
            PowerModeState cur;
            try { cur = _c.Read(); } catch { cur = new PowerModeState(); }
            BatterySaver = cur.BatterySaver; Used = cur;
            if (!enable || !cur.Known) { if (enable && !cur.Known) Log("Prestazioni: modalità non leggibile su questo sistema: nessuna modifica."); return cur; }
            if (IsBest(cur))
            {
                // alpha16.8: se il massimo è il profilo di base (es. «Prestazioni eccellenti»), la modalità registrata è quella del profilo
                if (!cur.Id.Equals(WindowsPowerPerfController.OverlayBest.ToString(), StringComparison.OrdinalIgnoreCase) && cur.SchemeName.Length > 0 && cur.Kind == "overlay") Used = new PowerModeState { Kind = cur.Kind, Id = cur.Id, Name = cur.SchemeName, SchemeId = cur.SchemeId, SchemeName = cur.SchemeName, BatterySaver = cur.BatterySaver };
                Log($"Prestazioni: già in {(Used?.Name.Length > 0 ? Used.Name : cur.Name)} (nessuna modifica)"); return cur;
            }
            var rec = new PerfRecovery { Kind = cur.Kind, Id = cur.Id, Name = cur.Name };
            try { SafeIo.WriteAllText(PathIn(_folder), System.Text.Json.JsonSerializer.Serialize(rec, PerfJson.Default.PerfRecovery), new UTF8Encoding(false)); }
            catch (Exception ex) { Log($"Prestazioni: NON attivata: file di recupero non scrivibile ({ex.Message})"); return cur; }
            (bool ok, PowerModeState prev, string msg) r;
            try { r = _c.SetBest(); } catch (Exception ex) { r = (false, cur, ex.Message); }
            if (r.ok)
            {
                Previous = cur;
                try { Used = _c.Read(); } catch { }
                if (Used == null || !Used.Known) Used = new PowerModeState { Kind = cur.Kind };
                Log($"Prestazioni: {KindText(cur.Kind)} {BestName(cur.Kind)} attivata (precedente: {(cur.Name.Length > 0 ? cur.Name : "non nota")})");
            }
            else { try { File.Delete(PathIn(_folder)); } catch { } Log("Prestazioni: NON attivata (" + r.msg.Trim() + ")"); }
            return cur;
        }

        /// <summary>Già al massimo: overlay «Prestazioni migliori», profilo «Prestazioni elevate» o profilo «Prestazioni eccellenti» (Ultimate Performance, anche come profilo di base sotto l'overlay).</summary>
        public static bool IsBest(PowerModeState s)
        {
            bool Scheme(string id) => id.Equals(WindowsPowerPerfController.SchemeHigh.ToString(), StringComparison.OrdinalIgnoreCase) || id.Equals(WindowsPowerPerfController.SchemeUltimate.ToString(), StringComparison.OrdinalIgnoreCase)
                ;
            bool NameUltimate(string n) { var t = (n ?? "").ToLowerInvariant(); return t.Contains("eccellenti") || t.Contains("ultimate"); }
            return s.Id.Equals(WindowsPowerPerfController.OverlayBest.ToString(), StringComparison.OrdinalIgnoreCase)
                || Scheme(s.SchemeId) || (s.Kind == "scheme" && Scheme(s.Id))
                || NameUltimate(s.SchemeName) || (s.Kind == "scheme" && NameUltimate(s.Name));
        }
        public static string BestName(string kind) => kind == "scheme" ? "Prestazioni elevate" : "Prestazioni migliori";

        /// <summary>A fine misura (anche su errore o annullamento): ripristina lo stato precedente.</summary>
        public void After()
        {
            var p = Previous; if (p == null) return;
            (bool ok, string msg) r; try { r = _c.Restore(p); } catch (Exception ex) { r = (false, ex.Message); }
            if (r.ok) { Previous = null; try { File.Delete(PathIn(_folder)); } catch { } Log($"Prestazioni: ripristinata (precedente: {(p.Name.Length > 0 ? p.Name : "non nota")})"); }
            else Log($"⚠ Prestazioni: stato precedente ({p.Name}) NON ripristinato ({r.msg.Trim()}): verrà ritentato al prossimo avvio.");
        }

        /// <summary>Avvio del programma: ripristina la modalità energetica lasciata cambiata da una prova interrotta a forza.</summary>
        public static bool Recover(string folder, IPowerPerfController c, Action<string> log)
        {
            var p = PathIn(folder); if (!File.Exists(p)) return false;
            PerfRecovery? rec = null;
            try { rec = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(p, Encoding.UTF8), PerfJson.Default.PerfRecovery); } catch { }
            if (rec == null || rec.Kind.Length == 0) { try { File.Delete(p); } catch { } return false; }
            log($"Prova interrotta ({rec.At:dd/MM/yyyy HH:mm:ss}): ripristino della {KindText(rec.Kind)} energetica precedente ({(rec.Name.Length > 0 ? rec.Name : "non nota")}).");
            (bool ok, string msg) r;
            try { r = c.Restore(new PowerModeState { Kind = rec.Kind, Id = rec.Id, Name = rec.Name }); } catch (Exception ex) { r = (false, ex.Message); }
            if (r.ok) { try { File.Delete(p); } catch { } log("Prestazioni ripristinate dopo chiusura imprevista (precedente: " + (rec.Name.Length > 0 ? rec.Name : "non nota") + ")"); return true; }
            log($"⚠ Prestazioni: stato precedente NON ripristinato ({r.msg.Trim()}): controllare la modalità di alimentazione di Windows.");
            return false;
        }
    }

    /// <summary>Strumento reale su Windows (powrprof.dll, nessun processo esterno). Fuori da Windows non fa nulla.</summary>
    public sealed class WindowsPowerPerfController : IPowerPerfController
    {
        public static readonly Guid OverlayBest = new Guid("ded574b5-45a0-4f42-8737-46345c09c238");
        public static readonly Guid OverlayBalanced = Guid.Empty;
        public static readonly Guid OverlayEfficiency = new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a");
        public static readonly Guid SchemeHigh = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        /// <summary>«Prestazioni eccellenti» (Ultimate Performance).</summary>
        public static readonly Guid SchemeUltimate = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");

        [DllImport("powrprof.dll")] private static extern uint PowerGetEffectiveOverlayScheme(out Guid g);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(ref Guid g);
        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr k, out IntPtr g);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr k, ref Guid g);
        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] private static extern uint PowerReadFriendlyName(IntPtr rootKey, IntPtr schemeGuid, IntPtr subGroup, IntPtr setting, byte[]? buffer, ref uint size);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr h);
        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

        public static string OverlayName(Guid g) => g == OverlayBest ? "Prestazioni migliori" : g == OverlayEfficiency ? "Efficienza energetica migliore" : g == OverlayBalanced ? "Bilanciato" : "modalità " + g.ToString("D").Substring(0, 8);

        private static bool Saver()
        {
            try { return GetSystemPowerStatus(out var s) && (s.SystemStatusFlag & 1) != 0; } catch { return false; }
        }

        private static bool TryOverlay(out Guid g)
        {
            g = Guid.Empty;
            try { return PowerGetEffectiveOverlayScheme(out g) == 0; } catch { return false; }
        }
        private static bool TryScheme(out Guid g)
        {
            g = Guid.Empty; IntPtr p = IntPtr.Zero;
            try { if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return false; g = Marshal.PtrToStructure<Guid>(p); return true; }
            catch { return false; }
            finally { if (p != IntPtr.Zero) { try { LocalFree(p); } catch { } } }
        }
        private static string SchemeName(Guid g)
        {
            IntPtr p = Marshal.AllocHGlobal(16);
            try
            {
                Marshal.StructureToPtr(g, p, false);
                uint size = 0; PowerReadFriendlyName(IntPtr.Zero, p, IntPtr.Zero, IntPtr.Zero, null, ref size);
                if (size < 2 || size > 4096) return "";
                var buf = new byte[size];
                if (PowerReadFriendlyName(IntPtr.Zero, p, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) return "";
                return Encoding.Unicode.GetString(buf, 0, (int)Math.Min(size, (uint)buf.Length)).TrimEnd('\0').Trim();
            }
            catch { return ""; }
            finally { Marshal.FreeHGlobal(p); }
        }

        public PowerModeState Read()
        {
            var st = new PowerModeState();
            if (!OperatingSystem.IsWindows()) return st;
            st.BatterySaver = Saver();
            bool hasScheme = TryScheme(out var s);
            if (hasScheme) { st.SchemeId = s.ToString(); st.SchemeName = SchemeName(s); }
            if (TryOverlay(out var o)) { st.Kind = "overlay"; st.Id = o.ToString(); st.Name = OverlayName(o); }
            else if (hasScheme) { st.Kind = "scheme"; st.Id = s.ToString(); st.Name = st.SchemeName; if (st.Name.Length == 0) st.Name = "profilo " + s.ToString("D").Substring(0, 8); }
            return st;
        }

        public (bool ok, PowerModeState prev, string msg) SetBest()
        {
            var prev = Read();
            if (!prev.Known) return (false, prev, "modalità energetica non leggibile");
            try
            {
                if (prev.Kind == "overlay") { var g = OverlayBest; uint r = PowerSetActiveOverlayScheme(ref g); return (r == 0, prev, r == 0 ? "" : "errore " + r); }
                var h = SchemeHigh; uint r2 = PowerSetActiveScheme(IntPtr.Zero, ref h); return (r2 == 0, prev, r2 == 0 ? "" : "errore " + r2);
            }
            catch (Exception ex) { return (false, prev, ex.Message); }
        }

        public (bool ok, string msg) Restore(PowerModeState prev)
        {
            if (!OperatingSystem.IsWindows()) return (false, "non Windows");
            if (!Guid.TryParse(prev.Id, out var g)) return (false, "identificativo non valido");
            try
            {
                uint r = prev.Kind == "overlay" ? PowerSetActiveOverlayScheme(ref g) : PowerSetActiveScheme(IntPtr.Zero, ref g);
                return (r == 0, r == 0 ? "" : "errore " + r);
            }
            catch (Exception ex) { return (false, ex.Message); }
        }
    }
}
