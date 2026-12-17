// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// alpha14.2: modalità terminale interna (console di networKING). Analisi della riga di comando (virgolette comprese),
    /// aiuto, storico con frecce su/giù, trascrizione per i report della lavorazione. L'esecuzione dei comandi (rete)
    /// sta nel modulo dell'interfaccia; qui solo la logica testabile. Alcuni comandi non compaiono nell'aiuto.
    /// </summary>
    public sealed class NkConsole
    {
        public sealed class Cmd { public string Name = "", Usage = "", Help = ""; public bool Hidden; public string[] Aliases = Array.Empty<string>(); }
        public static readonly Cmd[] Commands =
        {
            new Cmd { Name = "help", Aliases = new[] { "aiuto", "?" }, Usage = "help [comando]", Help = "elenco dei comandi o aiuto di un comando" },
            new Cmd { Name = "scan", Aliases = new[] { "scansione" }, Usage = "scan <rete/CIDR o intervallo>", Help = "rilevamento rapido (ping + ARP + produttore) di una sottorete collegata, es. scan 192.168.1.0/24" },
            new Cmd { Name = "ping", Usage = "ping <host> [numero]", Help = "ping ICMP (predefinito 4), con min/media/max, perdita e jitter RFC 3550" },
            new Cmd { Name = "dns", Usage = "dns <nome> [A|AAAA|MX|TXT|NS|CNAME|SOA|PTR]", Help = "interrogazione DNS con il server di sistema" },
            new Cmd { Name = "mtu", Usage = "mtu <host> [massimo]", Help = "MTU massima sul percorso (ping con DF, ricerca binaria) e MSS TCP consigliato" },
            new Cmd { Name = "trace", Aliases = new[] { "mtr", "traceroute", "tracert" }, Usage = "trace <host> [giri]", Help = "traceroute stile MTR: perdita e latenza per salto (predefinito 3 giri)" },
            new Cmd { Name = "snmp", Usage = "snmp <host> [v1|v2c]", Help = "interfacce via SNMP (stato, velocità, errori, PoE); la community viene chiesta e non salvata" },
            new Cmd { Name = "poe", Usage = "poe <budget W> <classe>x<quantità> ...", Help = "calcolo del budget PoE, es. poe 370 4x8 3x4 (8 dispositivi classe 4 e 4 classe 3)" },
            new Cmd { Name = "wol", Usage = "wol <MAC> [indirizzo di broadcast]", Help = "Wake-on-LAN: invia il magic packet" },
            new Cmd { Name = "history", Aliases = new[] { "storico" }, Usage = "history", Help = "comandi dati in questa sessione" },
            new Cmd { Name = "clear", Aliases = new[] { "cls", "pulisci" }, Usage = "clear", Help = "pulisce lo schermo (la trascrizione per il report resta)" },
            new Cmd { Name = "export", Aliases = new[] { "esporta" }, Usage = "export [csv|html|pdf]", Help = "esporta la trascrizione della sessione nella lavorazione attiva" },
            // nascosti
            new Cmd { Name = "matrix", Hidden = true, Usage = "matrix", Help = "…" },
            new Cmd { Name = "morse", Hidden = true, Usage = "morse <testo>", Help = "fa lampeggiare il LED della porta in codice Morse" },
            new Cmd { Name = "xyzzy", Hidden = true, Usage = "xyzzy", Help = "" },
            new Cmd { Name = "caffe", Aliases = new[] { "caffè", "coffee" }, Hidden = true, Usage = "caffè", Help = "" },
            new Cmd { Name = "42", Hidden = true, Usage = "42", Help = "" },
            new Cmd { Name = "sudo", Hidden = true, Usage = "sudo …", Help = "" },
        };
        public static Cmd? Find(string name) { var n = name.ToLowerInvariant(); return Commands.FirstOrDefault(c => c.Name == n || c.Aliases.Contains(n)); }

        /// <summary>Divide la riga in parole (virgolette doppie o singole per gli spazi).</summary>
        public static List<string> Split(string line)
        {
            var r = new List<string>(); var cur = new StringBuilder(); char q = '\0'; bool any = false;
            foreach (var ch in line ?? "")
            {
                if (q != '\0') { if (ch == q) q = '\0'; else cur.Append(ch); continue; }
                if (ch is '"' or '\'') { q = ch; any = true; continue; }
                if (char.IsWhiteSpace(ch)) { if (cur.Length > 0 || any) { r.Add(cur.ToString()); cur.Clear(); any = false; } continue; }
                cur.Append(ch);
            }
            if (cur.Length > 0 || any) r.Add(cur.ToString());
            return r;
        }

        public static string Help(string? cmd = null)
        {
            if (!string.IsNullOrWhiteSpace(cmd))
            {
                var c = Find(cmd!); if (c == null || c.Hidden) return $"Comando sconosciuto: {cmd}. Scrivere «help» per l'elenco.";
                return $"{c.Usage}\n  {c.Help}" + (c.Aliases.Length > 0 ? $"\n  alias: {string.Join(", ", c.Aliases)}" : "");
            }
            var sb = new StringBuilder("Comandi della console di networKING (Tab completa, ↑/↓ storico, Esc interrompe):\n");
            foreach (var c in Commands.Where(c => !c.Hidden)) sb.AppendLine($"  {c.Usage,-46} {c.Help}");
            sb.Append("Uso autorizzato: solo sulle reti del cliente, con il suo permesso.");
            return sb.ToString();
        }
        public static string? Complete(string prefix)
        {
            var p = (prefix ?? "").Trim().ToLowerInvariant(); if (p.Length == 0 || p.Contains(' ')) return null;
            var m = Commands.Where(c => !c.Hidden).SelectMany(c => c.Aliases.Prepend(c.Name)).Where(n => n.StartsWith(p)).Distinct().ToList();
            return m.Count == 1 ? m[0] + " " : null;
        }

        // ------------------------------------------------------------------ storico e trascrizione
        public readonly List<string> History = new(); private int _pos = -1;
        public readonly List<(DateTime at, string kind, string text)> Transcript = new();
        public void Push(string line)
        {
            var l = (line ?? "").Trim(); if (l.Length == 0) return;
            if (History.Count == 0 || History[^1] != l) History.Add(l);
            if (History.Count > 500) History.RemoveAt(0);
            _pos = -1; Transcript.Add((DateTime.Now, "comando", l));
        }
        public void Output(string text) { foreach (var l in (text ?? "").Replace("\r\n", "\n").TrimEnd('\n').Split('\n')) Transcript.Add((DateTime.Now, "uscita", l)); if (Transcript.Count > 20000) Transcript.RemoveRange(0, Transcript.Count - 20000); }
        public string Prev() { if (History.Count == 0) return ""; _pos = _pos < 0 ? History.Count - 1 : Math.Max(0, _pos - 1); return History[_pos]; }
        public string Next() { if (_pos < 0) return ""; _pos++; if (_pos >= History.Count) { _pos = -1; return ""; } return History[_pos]; }

        /// <summary>Risposte dei comandi nascosti senza effetti (gli altri nascosti li gestisce l'interfaccia).</summary>
        public static string? Joke(string cmd, IList<string> args) => (Find(cmd)?.Name) switch
        {
            "xyzzy" => "Non succede niente. (Una rete ben cablata è già magia.)",
            "caffe" => "418 Sono una teiera: il caffè lo prepara il tecnico, io controllo i cavi. ☕",
            "42" => "La risposta è 42. La domanda era: «quante VLAN servono?»",
            "sudo" => "Qui non serve sudo: networKING chiede i permessi di amministratore solo quando servono davvero.",
            _ => null,
        };

        // ------------------------------------------------------------------ PoE da riga di comando
        public static bool TryPoe(IList<string> args, out double budget, out List<Poe.Device> devices, out string error)
        {
            budget = 0; devices = new(); error = "";
            if (args.Count < 2 || !double.TryParse(args[0].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out budget) || budget <= 0) { error = "uso: poe <budget W> <classe>x<quantità> ..."; return false; }
            foreach (var a in args.Skip(1))
            {
                var p = a.ToLowerInvariant().Split('x', '*'); if (p.Length != 2 || !int.TryParse(p[0], out var cl) || cl < 0 || cl > 8 || !int.TryParse(p[1], out var q) || q <= 0) { error = $"«{a}» non valido: usare <classe 0-8>x<quantità>, es. 4x8"; return false; }
                devices.Add(new Poe.Device { Name = $"classe {cl}", Class = cl, Qty = q });
            }
            return true;
        }
    }

    /// <summary>
    /// alpha14.2: codice Morse (ITU-R M.1677) e lampeggio della porta in Morse: la scheda cablata viene attivata (LED acceso)
    /// per i segni e disattivata per le pause. La riattivazione finale è SEMPRE eseguita (try/finally), come per il lampeggio
    /// porta. Il collegamento impiega qualche secondo a risalire, quindi l'unità è lunga (predefinita 4 s).
    /// </summary>
    public static class Morse
    {
        public static readonly Dictionary<char, string> Table = new()
        {
            ['A'] = ".-", ['B'] = "-...", ['C'] = "-.-.", ['D'] = "-..", ['E'] = ".", ['F'] = "..-.", ['G'] = "--.", ['H'] = "....", ['I'] = "..", ['J'] = ".---", ['K'] = "-.-", ['L'] = ".-..",
            ['M'] = "--", ['N'] = "-.", ['O'] = "---", ['P'] = ".--.", ['Q'] = "--.-", ['R'] = ".-.", ['S'] = "...", ['T'] = "-", ['U'] = "..-", ['V'] = "...-", ['W'] = ".--", ['X'] = "-..-",
            ['Y'] = "-.--", ['Z'] = "--..", ['0'] = "-----", ['1'] = ".----", ['2'] = "..---", ['3'] = "...--", ['4'] = "....-", ['5'] = ".....", ['6'] = "-....", ['7'] = "--...", ['8'] = "---..",
            ['9'] = "----.", ['.'] = ".-.-.-", [','] = "--..--", ['?'] = "..--..", ['/'] = "-..-.", ['-'] = "-....-", ['('] = "-.--.", [')'] = "-.--.-", ['@'] = ".--.-.", ['='] = "-...-", ['+'] = ".-.-.",
        };
        public static string Normalize(string s)
        {
            var d = (s ?? "").Normalize(NormalizationForm.FormD); var sb = new StringBuilder();
            foreach (var ch in d) { if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue; var u = char.ToUpperInvariant(ch); if (Table.ContainsKey(u) || u == ' ') sb.Append(u); }
            return string.Join(" ", sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }
        public static string Code(string s) => string.Join(" / ", Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => string.Join(" ", w.Select(c => Table[c]))));
        /// <summary>Sequenza (acceso, unità): punto 1, linea 3, pausa nel carattere 1, fra caratteri 3, fra parole 7.</summary>
        public static List<(bool on, int units)> Timing(string s)
        {
            var r = new List<(bool, int)>(); var words = Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int w = 0; w < words.Length; w++)
            {
                if (w > 0) r.Add((false, 7));
                for (int c = 0; c < words[w].Length; c++)
                {
                    if (c > 0) r.Add((false, 3));
                    var code = Table[words[w][c]];
                    for (int k = 0; k < code.Length; k++) { if (k > 0) r.Add((false, 1)); r.Add((true, code[k] == '.' ? 1 : 3)); }
                }
            }
            return r;
        }
        public static int Units(string s) => Timing(s).Sum(x => x.units);

        /// <summary>Esegue la sequenza sulla scheda: buio iniziale (2 unità), segni = scheda attiva. Riattiva SEMPRE alla fine.</summary>
        public static async Task<(bool restored, string error)> BlinkAsync(string nic, string text, int unitMs, Func<string, bool, Task<(bool ok, string output)>> setAdmin,
            Action<int, int, bool, string>? tick, Func<int, CancellationToken, Task>? delay, CancellationToken ct, string markerFolder = "", string guid = "", string description = "")
        {
            delay ??= (ms, c) => Task.Delay(ms, c);
            var seq = Timing(text); int total = seq.Sum(x => x.units) + 2, done = 0; string err = ""; bool restored = false;
            try
            {
                if (markerFolder.Length > 0) NicRegistry.Add(markerFolder, guid, nic, description, "morse");
                var (ok0, o0) = await setAdmin(nic, false).ConfigureAwait(false); if (!ok0) throw new InvalidOperationException("disattivazione non riuscita: " + o0.Trim());
                tick?.Invoke(done, total, false, "pausa iniziale"); await delay(2 * unitMs, ct).ConfigureAwait(false); done += 2;
                foreach (var (on, units) in seq)
                {
                    ct.ThrowIfCancellationRequested();
                    var (ok, o) = await setAdmin(nic, on).ConfigureAwait(false); if (!ok) throw new InvalidOperationException((on ? "attivazione" : "disattivazione") + " non riuscita: " + o.Trim());
                    tick?.Invoke(done, total, on, on ? (units == 1 ? "punto" : "linea") : "pausa");
                    await delay(units * unitMs, ct).ConfigureAwait(false); done += units;
                }
            }
            catch (OperationCanceledException) { err = "interrotto"; }
            catch (Exception ex) { err = ex.Message; }
            finally
            {
                for (int i = 0; i < 3 && !restored; i++) { try { restored = (await setAdmin(nic, true).ConfigureAwait(false)).ok; } catch { } if (!restored) await Task.Delay(300).ConfigureAwait(false); }
                if (restored && markerFolder.Length > 0) NicRegistry.Remove(markerFolder, guid, nic);
                tick?.Invoke(total, total, true, restored ? "fine: scheda riattivata" : "ATTENZIONE: riattivare la scheda da «Schede di rete»");
            }
            return (restored, err);
        }
    }
}
