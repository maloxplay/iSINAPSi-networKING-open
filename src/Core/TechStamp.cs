// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Linq;
using System.Runtime.Serialization;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Timbro del tecnico (porting di TechStamp.cs di iSINAPSi PCXX1 1.4.0-beta8): nome o nickname e gruppo, stampati su PDF, HTML e CSV
    /// accanto alla firma fissa «iSINAPSi · developed by Manuele Cesarini overnext», che resta sempre. Salvato in dati.json (nessuna credenziale).
    /// Easter egg: il codice Konami (↑ ↑ ↓ ↓ ← → ← → B A) nel modulo Informazioni sblocca il badge del gruppo «overnext».
    /// </summary>
    [DataContract]
    public sealed class TechStamp
    {
        public const string OvernextGroup = "overnext";
        public const int MaxLen = 40;
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this);
        [DataMember(Order = 1)] public string Nick { get; set; } = "";
        [DataMember(Order = 2)] public string Group { get; set; } = "";
        [DataMember(Order = 3)] public bool Enabled { get; set; } = true;
        [DataMember(Order = 4)] public bool OvernextUnlocked { get; set; }

        /// <summary>Toglie caratteri di controllo e separatori di CSV/HTML pericolosi, taglia a 40 caratteri.</summary>
        public static string Clean(string? s, int max = MaxLen)
        {
            var t = new string((s ?? "").Where(ch => !char.IsControl(ch) && ch != '<' && ch != '>' && ch != ';' && ch != '"').ToArray()).Trim();
            while (t.Contains("  ")) t = t.Replace("  ", " ");
            return t.Length > max ? t.Substring(0, max).TrimEnd() : t;
        }

        public bool HasBadge => OvernextUnlocked && Clean(Group).Equals(OvernextGroup, StringComparison.OrdinalIgnoreCase);

        /// <summary>Testo del timbro (vuoto se disattivato o senza nome). Il badge compare solo se sbloccato e il gruppo è «overnext».</summary>
        public string Text()
        {
            var n = Clean(Nick); var g = Clean(Group);
            if (!Enabled || n.Length == 0) return "";
            return "Tecnico: " + n + (g.Length > 0 ? " @ " + g : "") + (HasBadge ? "  [◆ badge overnext]" : "");
        }

        public TechStamp Clone() => new TechStamp { Nick = Nick, Group = Group, Enabled = Enabled, OvernextUnlocked = OvernextUnlocked };
    }

    /// <summary>Riconoscitore del codice Konami: ↑ ↑ ↓ ↓ ← → ← → B A (logica pura, testata). I tasti sono i nomi di Avalonia.Input.Key.</summary>
    public sealed class Konami
    {
        public static readonly string[] Sequence = { "Up", "Up", "Down", "Down", "Left", "Right", "Left", "Right", "B", "A" };
        private int _pos;
        public int Position => _pos;

        /// <summary>true quando l'ultimo tasto completa la sequenza.</summary>
        public bool Feed(string? key)
        {
            var k = key ?? "";
            if (k == Sequence[_pos]) { _pos++; if (_pos == Sequence.Length) { _pos = 0; return true; } return false; }
            _pos = k == Sequence[0] ? (_pos >= 2 && Sequence[_pos - 1] == "Up" ? 2 : 1) : 0;   // ↑ ↑ ↑ ... resta allineato
            return false;
        }

        public void Reset() => _pos = 0;
    }
}
