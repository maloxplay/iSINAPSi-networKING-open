// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// 16.16 · Limitatore del registro degli errori ripetuti (task non osservati): ogni errore diverso è scritto UNA volta,
    /// al massimo MaxPerWindow errori nuovi per finestra; gli altri sono solo contati e riassunti in una riga alla finestra successiva.
    /// Nella 16.15 una raffica di task non osservati ha scritto 3 MB (19.759 righe) in un minuto e ha bloccato il programma.
    /// </summary>
    public sealed class LogThrottle
    {
        readonly object _gate = new object();
        readonly HashSet<string> _seen = new HashSet<string>();
        readonly Func<DateTime> _now;
        public int MaxPerWindow { get; }
        public TimeSpan Window { get; }
        DateTime _windowStart = DateTime.MinValue;
        int _written, _suppressed;
        public long TotalSuppressed { get; private set; }

        public LogThrottle(int maxPerWindow = 10, TimeSpan? window = null, Func<DateTime>? now = null)
        { MaxPerWindow = Math.Max(1, maxPerWindow); Window = window ?? TimeSpan.FromMinutes(1); _now = now ?? (() => DateTime.UtcNow); }

        /// <summary>Chiave di raggruppamento: tipo e messaggio dell'eccezione più interna.</summary>
        public static string KeyOf(Exception? ex)
        {
            if (ex == null) return "";
            var e = ex; while (e.InnerException != null) e = e.InnerException;
            if (ex is AggregateException ag && ag.InnerExceptions.Count > 0) { e = ag.InnerExceptions[0]; while (e.InnerException != null) e = e.InnerException; }
            return e.GetType().FullName + ": " + e.Message;
        }

        /// <summary>Decide se scrivere. summary ≠ null: riga di riepilogo da scrivere prima (errori soppressi nella finestra precedente).</summary>
        public bool ShouldWrite(Exception? ex, out string? summary)
        {
            summary = null;
            lock (_gate)
            {
                var now = _now();
                if (now - _windowStart >= Window)
                {
                    if (_suppressed > 0) summary = $"{_suppressed} errori ripetuti non registrati nell'ultimo intervallo (registro limitato per non rallentare il programma)";
                    _windowStart = now; _written = 0; _suppressed = 0;
                }
                var key = KeyOf(ex);
                if (_seen.Contains(key) || _written >= MaxPerWindow) { _suppressed++; TotalSuppressed++; return false; }
                if (_seen.Count < 1000) _seen.Add(key);
                _written++;
                return true;
            }
        }
    }
}
