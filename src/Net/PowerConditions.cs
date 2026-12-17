// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ISinapsiNetworking.Net
{
    /// <summary>alpha16.7: condizioni di alimentazione al momento della misura.</summary>
    public sealed class PowerState
    {
        /// <summary>«ac» (alimentatore, o computer senza batteria), «battery» (a batteria) o «» (non noto).</summary>
        public string Source = "";
        /// <summary>Carica della batteria in % (-1 = non nota / nessuna batteria).</summary>
        public int BatteryPct = -1;
        /// <summary>Profilo di risparmio energia di Windows attivo (es. «Bilanciato»), vuoto se non leggibile.</summary>
        public string Plan = "";
    }

    public interface IPowerReader { PowerState Read(); }

    /// <summary>
    /// Alimentazione e profilo energetico: la differenza fra rete elettrica e batteria cambia la prova nei due sensi (e a volte l'UDP in upload),
    /// perciò ogni taratura e ogni prova registra le condizioni e le tarature si tengono per condizione.
    /// </summary>
    public static class PowerConditions
    {
        public const string Ac = "ac", Battery = "battery";
        /// <summary>Lettore corrente (sostituibile nei test).</summary>
        public static IPowerReader Reader = new SystemPowerReader();

        public static bool Known(string s) => s == Ac || s == Battery;
        /// <summary>«con alimentatore» / «a batteria» (vuoto se non noto).</summary>
        public static string SourceText(string s) => s == Battery ? "a batteria" : s == Ac ? "con alimentatore" : "";

        /// <summary>«a batteria 78% · Wi-Fi sospeso · profilo Bilanciato»; le parti non note si omettono. <paramref name="wifi"/> è lo stato scritto nella prova.</summary>
        public static string Text(string source, int pct, string plan, string wifi) => Text(source, pct, plan, wifi, "", false);

        /// <summary>alpha16.8: come sopra, più la modalità energetica usata durante la misura e il risparmio batteria (solo informativo).</summary>
        public static string Text(string source, int pct, string plan, string wifi, string perfMode, bool batterySaver) => Text(source, pct, plan, wifi, perfMode, batterySaver, "");

        /// <summary>
        /// alpha16.9: <paramref name="perfFrom"/> è la modalità che il programma ha dovuto cambiare per portare Windows al massimo («» = non cambiata).
        /// Niente doppioni: se la modalità usata coincide col profilo si scrive una volta sola («profilo Prestazioni eccellenti (già al massimo)»);
        /// se il programma l'ha cambiata: «prestazioni massime attivate (da Bilanciato)».
        /// </summary>
        public static string Text(string source, int pct, string plan, string wifi, string perfMode, bool batterySaver, string perfFrom)
        {
            var p = new List<string>();
            var s = SourceText(source);
            if (s.Length > 0) p.Add(s + (pct >= 0 && source == Battery ? " " + pct + "%" : pct >= 0 ? " (batteria " + pct + "%)" : ""));
            var w = WifiShort(wifi); if (w.Length > 0) p.Add(w);
            var pl = (plan ?? "").Trim(); var pm = (perfMode ?? "").Trim(); var pf = (perfFrom ?? "").Trim();
            bool same = pm.Length > 0 && pl.Equals(pm, StringComparison.CurrentCultureIgnoreCase);
            if (pl.Length > 0) p.Add("profilo " + pl + (same && pf.Length == 0 && IsBestName(pm) ? " (già al massimo)" : ""));
            if (pf.Length > 0) p.Add("prestazioni massime attivate" + (pf.Equals(pl, StringComparison.CurrentCultureIgnoreCase) ? "" : " (da " + pf + ")"));
            else if (pm.Length > 0 && !same) p.Add("prestazioni " + pm);
            if (batterySaver) p.Add("⚠ risparmio batteria attivo");
            return string.Join(" · ", p);
        }

        /// <summary>Nome di una modalità/profilo già al massimo delle prestazioni (Prestazioni eccellenti/migliori/elevate, Ultimate/High/Best performance).</summary>
        public static bool IsBestName(string? n)
        {
            var t = (n ?? "").Trim().ToLowerInvariant();
            return t.Contains("eccellenti") || t.Contains("migliori") && t.Contains("prestazioni") || t.Contains("elevate") || t.Contains("ultimate") || t.Contains("high performance") || t.Contains("best performance");
        }

        public static string WifiShort(string? wifi)
        {
            var w = (wifi ?? "").Trim(); if (w.Length == 0) return "";
            if (w.StartsWith("sospeso")) return "Wi-Fi sospeso";
            if (w.StartsWith("attivo")) return "Wi-Fi attivo";
            if (w.StartsWith("non attivo")) return "Wi-Fi non attivo";
            if (w.StartsWith("sospensione richiesta")) return "Wi-Fi: nessuna scheda attiva";
            return "Wi-Fi " + w;
        }

        /// <summary>Avvertenza se taratura e prova sono state fatte con alimentazione diversa (entrambe note); vuoto altrimenti. Solo informativa.</summary>
        public static string Mismatch(string calPower, string testPower) =>
            Known(calPower) && Known(testPower) && calPower != testPower
                ? $"taratura eseguita {SourceText(calPower)}, prova {SourceText(testPower)}: confronto non alla pari" : "";

        /// <summary>Quale condizione manca, per il messaggio che propone la taratura.</summary>
        public static string MissingText(string testPower, string havePower)
            => Known(testPower) ? $"Manca una taratura {SourceText(testPower)}" + (Known(havePower) && havePower != testPower ? $" (c'è solo quella {SourceText(havePower)})" : "") + "." : "";
    }

    internal sealed class SystemPowerReader : IPowerReader
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

        private static string _plan = ""; private static DateTime _planAt = DateTime.MinValue;

        public PowerState Read()
        {
            var st = new PowerState();
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    if (GetSystemPowerStatus(out var s))
                    {
                        bool noBattery = (s.BatteryFlag & 128) != 0;
                        st.BatteryPct = noBattery || s.BatteryLifePercent > 100 ? -1 : s.BatteryLifePercent;
                        st.Source = noBattery ? PowerConditions.Ac : s.ACLineStatus == 1 ? PowerConditions.Ac : s.ACLineStatus == 0 ? PowerConditions.Battery : "";
                    }
                    st.Plan = Plan();
                }
                else if (Directory.Exists("/sys/class/power_supply"))
                {
                    bool bat = false, mains = false; int pct = -1;
                    foreach (var d in Directory.GetDirectories("/sys/class/power_supply"))
                    {
                        string T(string f) { try { return File.ReadAllText(Path.Combine(d, f)).Trim(); } catch { return ""; } }
                        var type = T("type");
                        if (type == "Battery") { bat = true; if (int.TryParse(T("capacity"), out var c)) pct = c; }
                        else if (type == "Mains" && T("online") == "1") mains = true;
                    }
                    st.Source = !bat || mains ? PowerConditions.Ac : PowerConditions.Battery; st.BatteryPct = bat ? pct : -1;
                }
            }
            catch { }
            return st;
        }

        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);
        [DllImport("powrprof.dll", CharSet = CharSet.Unicode)] private static extern uint PowerReadFriendlyName(IntPtr rootKey, IntPtr schemeGuid, IntPtr subGroup, IntPtr setting, byte[]? buffer, ref uint size);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr h);

        /// <summary>Nome del profilo energetico attivo (PowerGetActiveScheme + PowerReadFriendlyName, nessun processo esterno), con cache di 60 s. Vuoto se non leggibile.</summary>
        private static string Plan()
        {
            if ((DateTime.Now - _planAt).TotalSeconds < 60) return _plan;
            _planAt = DateTime.Now; _plan = "";
            IntPtr g = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out g) != 0 || g == IntPtr.Zero) return _plan;
                uint size = 0; PowerReadFriendlyName(IntPtr.Zero, g, IntPtr.Zero, IntPtr.Zero, null, ref size);
                if (size < 2 || size > 4096) return _plan;
                var buf = new byte[size];
                if (PowerReadFriendlyName(IntPtr.Zero, g, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) return _plan;
                _plan = System.Text.Encoding.Unicode.GetString(buf, 0, (int)Math.Min(size, (uint)buf.Length)).TrimEnd('\0').Trim();
            }
            catch { }
            finally { if (g != IntPtr.Zero) { try { LocalFree(g); } catch { } } }
            return _plan;
        }

        /// <summary>Estrae il nome fra parentesi da un'uscita tipo «… 381b…  (Prestazioni elevate)» (utile se il nome viene da un testo di powercfg).</summary>
        internal static string ParsePlan(string output)
        {
            var o = (output ?? "").Trim(); int a = o.LastIndexOf('('), b = o.LastIndexOf(')');
            return a >= 0 && b > a ? o.Substring(a + 1, b - a - 1).Trim() : "";
        }
    }
}
