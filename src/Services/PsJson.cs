// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking
{
    /// <summary>
    /// alpha16: letture CIM/WMI con Windows PowerShell 5.1 di sistema (percorso assoluto in System32), script in chiaro dopo -Command
    /// (nessuna forma codificata: regola anti-falsi positivi), risultato su una riga «NKJSON:» in UTF-8. Serve perché nell'exe pubblicato
    /// (trimmer, BuiltInComInteropSupport=false) System.Management non funziona: «Built-in COM has been disabled» (dotnet/runtime#57406).
    /// Nei test l'eseguibile si sostituisce con pwsh (NK_PWSH) e i cmdlet con funzioni finte.
    /// </summary>
    public static class PsJson
    {
        /// <summary>Solo per i test: eseguibile PowerShell alternativo e prefisso di script (cmdlet finti).</summary>
        public static string? ExeOverride, PrefixOverride;
        public static string Exe => ExeOverride ?? Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        public static bool Available => ExeOverride != null ? File.Exists(ExeOverride) : OperatingSystem.IsWindows();

        /// <summary>Stringa PowerShell tra apici singoli (apice raddoppiato).</summary>
        public static string Q(string s) => "'" + (s ?? "").Replace("'", "''") + "'";

        public static async Task<(JsonNode? json, string error)> RunAsync(string script, int timeoutS, CancellationToken ct)
        {
            if (!Available) return (null, "PowerShell non disponibile su questo sistema");
            var full = (PrefixOverride ?? "") + "$ProgressPreference='SilentlyContinue'\n[Console]::OutputEncoding=[Text.Encoding]::UTF8\n" + script;
            var psi = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-NoLogo", "-Command", full }) psi.ArgumentList.Add(a);
            using var p = new Process { StartInfo = psi };
            try { p.Start(); } catch (Exception ex) { return (null, "PowerShell non avviato: " + ex.Message); }
            try { p.StandardInput.Close(); } catch (IOException) { }
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(timeoutS));
            try { await p.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } return (null, ct.IsCancellationRequested ? "annullato" : $"PowerShell non ha risposto entro {timeoutS} s"); }
            var stdout = await o.ConfigureAwait(false); var stderr = await e.ConfigureAwait(false);
            var line = stdout.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("NKJSON:", StringComparison.Ordinal));
            if (line == null) return (null, "risposta di PowerShell non leggibile" + (stderr.Trim().Length > 0 ? ": " + Short(stderr) : $" (codice {p.ExitCode})"));
            try { return (JsonNode.Parse(line.Substring(7)), ""); }
            catch (System.Text.Json.JsonException ex) { return (null, "JSON di PowerShell non leggibile: " + ex.Message); }
        }
        public static (JsonNode? json, string error) Run(string script, int timeoutS = 30) => RunAsync(script, timeoutS, CancellationToken.None).GetAwaiter().GetResult();
        private static string Short(string s) { s = s.Replace("\r", " ").Replace("\n", " ").Trim(); return s.Length > 240 ? s.Substring(0, 240) + "…" : s; }

        /// <summary>Colonne della SELECT di una query WQL («*» se tutte).</summary>
        public static List<string> SelectColumns(string wql)
        {
            var t = wql.Trim(); var i = t.IndexOf(" FROM ", StringComparison.OrdinalIgnoreCase);
            if (!t.StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase) || i < 0) return new List<string> { "*" };
            return t.Substring(7, i - 7).Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        /// <summary>Script per Get-CimInstance -Query (WQL invariata) con le sole colonne richieste.</summary>
        public static string CimScript(string scope, string wql)
        {
            var ns = scope.Replace('\\', '/');
            var cols = SelectColumns(wql);
            var sel = cols.Contains("*") ? "" : " | Select-Object -Property " + string.Join(",", cols.Select(Q));
            return "$r=@(Get-CimInstance -Namespace " + Q(ns) + " -Query " + Q(wql) + " -ErrorAction Stop" + sel + ")\n'NKJSON:' + (ConvertTo-Json -InputObject $r -Compress -Depth 3)";
        }

        /// <summary>Righe di una query CIM come dizionari (stringhe, numeri, bool, string[]): stessa forma dei valori di System.Management.</summary>
        public static List<Dictionary<string, object?>> Rows(JsonNode? n)
        {
            var res = new List<Dictionary<string, object?>>();
            IEnumerable<JsonNode?> items = n is JsonArray a ? a : n is JsonObject ? new[] { n } : Array.Empty<JsonNode?>();
            foreach (var it in items)
            {
                if (it is not JsonObject o) continue;
                var d = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in o) d[kv.Key] = Value(kv.Value);
                res.Add(d);
            }
            return res;
        }
        public static object? Value(JsonNode? v)
        {
            switch (v)
            {
                case null: return null;
                case JsonArray arr: return arr.Select(x => x?.ToString() ?? "").ToArray();
                case JsonObject: return v.ToJsonString();
                case JsonValue jv:
                    if (jv.TryGetValue<bool>(out var b)) return b;
                    if (jv.TryGetValue<long>(out var l)) return l;
                    if (jv.TryGetValue<ulong>(out var ul)) return ul;
                    if (jv.TryGetValue<double>(out var dd)) return dd;
                    return jv.ToString();
            }
            return v.ToString();
        }
    }
}
