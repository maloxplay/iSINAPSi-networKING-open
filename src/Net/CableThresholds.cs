// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// alpha16.7: tutte le soglie con cui <see cref="CableEvaluator"/> giudica una prova, modificabili da «Avanzate › Taratura › Soglie di conformità».
    /// I valori predefiniti sono quelli della versione precedente (tranne il due sensi senza taratura: 85% → 80%, per avere solo multipli di 10).
    /// Salvate in dati.json; la prova ricorda le soglie con cui è stata giudicata, e ogni rapporto le elenca marcando come «personalizzate» quelle diverse dal predefinito.
    /// </summary>
    [DataContract]
    public sealed class CableThresholds
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) { OneWayCal = 90; BidirCal = 70; OneWayRef = 90; BidirRef = 80; Warn = 70; UdpLossOk = 0.1; UdpLossBad = 1; UdpJitterMs = 2; IdleLossBad = 5; IdleMedianMs = 2; LargeLossBad = 1; }

        // throughput (% della taratura / % del massimo pratico TCP), multipli di 10 da 50 a 100
        [DataMember(Order = 1)] public double OneWayCal { get; set; } = 90;
        [DataMember(Order = 2)] public double BidirCal { get; set; } = 70;
        [DataMember(Order = 3)] public double OneWayRef { get; set; } = 90;
        [DataMember(Order = 4)] public double BidirRef { get; set; } = 80;
        [DataMember(Order = 5)] public double Warn { get; set; } = 70;
        // UDP e ping: perdite in % (0,1 · 0,5 · 1 · 2 · 5 · 10), jitter e latenza in ms (interi 1-50)
        [DataMember(Order = 6)] public double UdpLossOk { get; set; } = 0.1;
        [DataMember(Order = 7)] public double UdpLossBad { get; set; } = 1;
        [DataMember(Order = 8)] public double UdpJitterMs { get; set; } = 2;
        [DataMember(Order = 9)] public double IdleLossBad { get; set; } = 5;
        [DataMember(Order = 10)] public double IdleMedianMs { get; set; } = 2;
        [DataMember(Order = 11)] public double LargeLossBad { get; set; } = 1;

        public const double MinPct = 50, MaxPct = 100, StepPct = 10, MinMs = 1, MaxMs = 50;
        public static readonly double[] LossSteps = { 0.1, 0.5, 1, 2, 5, 10 };
        public static readonly CableThresholds Defaults = new CableThresholds();

        public static double SnapPct(double v) => double.IsNaN(v) || v <= 0 ? double.NaN : Math.Max(MinPct, Math.Min(MaxPct, Math.Round(v / StepPct, MidpointRounding.AwayFromZero) * StepPct));
        public static double SnapLoss(double v) => double.IsNaN(v) || v <= 0 ? double.NaN : LossSteps.OrderBy(x => Math.Abs(x - v)).ThenBy(x => x).First();
        public static double SnapMs(double v) => double.IsNaN(v) || v <= 0 ? double.NaN : Math.Max(MinMs, Math.Min(MaxMs, Math.Round(v)));

        /// <summary>Porta ogni valore al passo consentito (anche quelli salvati da versioni precedenti, come 75 → 80); un valore mancante o non valido torna al predefinito.</summary>
        public CableThresholds Normalize()
        {
            double P(double v, double d) { var s = SnapPct(v); return double.IsNaN(s) ? d : s; }
            double L(double v, double d) { var s = SnapLoss(v); return double.IsNaN(s) ? d : s; }
            double M(double v, double d) { var s = SnapMs(v); return double.IsNaN(s) ? d : s; }
            var d0 = Defaults;
            OneWayCal = P(OneWayCal, d0.OneWayCal); BidirCal = P(BidirCal, d0.BidirCal); OneWayRef = P(OneWayRef, d0.OneWayRef); BidirRef = P(BidirRef, d0.BidirRef); Warn = P(Warn, d0.Warn);
            UdpLossOk = L(UdpLossOk, d0.UdpLossOk); UdpLossBad = L(UdpLossBad, d0.UdpLossBad); UdpJitterMs = M(UdpJitterMs, d0.UdpJitterMs);
            IdleLossBad = L(IdleLossBad, d0.IdleLossBad); IdleMedianMs = M(IdleMedianMs, d0.IdleMedianMs); LargeLossBad = L(LargeLossBad, d0.LargeLossBad);
            return this;
        }


        /// <summary>Tipo di valore di una soglia: percentuale a passi di 10 (50-100), perdita (0,1 · 0,5 · 1 · 2 · 5 · 10 %) o millisecondi interi (1-50).</summary>
        public enum FieldKind { Pct, Loss, Ms }
        public sealed class Field
        {
            public string Key = "", Group = "", Label = "", Hint = ""; public FieldKind Kind;
            public Func<CableThresholds, double> Get = t => 0; public Action<CableThresholds, double> Set = (t, v) => { };
        }
        /// <summary>Elenco delle soglie modificabili (per la pagina «Soglie»), nell'ordine di visualizzazione.</summary>
        public static readonly Field[] Fields =
        {
            new Field { Key = "OneWayCal", Group = "Throughput rispetto alla taratura", Label = "Un senso (upload o download): conforme da", Hint = "% della taratura", Kind = FieldKind.Pct, Get = t => t.OneWayCal, Set = (t, v) => t.OneWayCal = v },
            new Field { Key = "BidirCal", Group = "Throughput rispetto alla taratura", Label = "Due sensi insieme (prova SECONDARIA: sotto soglia solo una nota): da", Hint = "% della taratura", Kind = FieldKind.Pct, Get = t => t.BidirCal, Set = (t, v) => t.BidirCal = v },
            new Field { Key = "OneWayRef", Group = "Throughput senza taratura (rispetto al massimo pratico TCP)", Label = "Un senso: conforme da", Hint = "% del massimo pratico", Kind = FieldKind.Pct, Get = t => t.OneWayRef, Set = (t, v) => t.OneWayRef = v },
            new Field { Key = "BidirRef", Group = "Throughput senza taratura (rispetto al massimo pratico TCP)", Label = "Due sensi insieme (prova SECONDARIA: solo nota): da", Hint = "% del massimo pratico", Kind = FieldKind.Pct, Get = t => t.BidirRef, Set = (t, v) => t.BidirRef = v },
            new Field { Key = "Warn", Group = "Throughput senza taratura (rispetto al massimo pratico TCP)", Label = "«Molto sotto le attese»: sotto", Hint = "% del massimo pratico", Kind = FieldKind.Pct, Get = t => t.Warn, Set = (t, v) => t.Warn = v },
            new Field { Key = "UdpLossOk", Group = "UDP", Label = "Perdita massima per CONFORME", Hint = "% di pacchetti", Kind = FieldKind.Loss, Get = t => t.UdpLossOk, Set = (t, v) => t.UdpLossOk = v },
            new Field { Key = "UdpLossBad", Group = "UDP", Label = "Perdita oltre cui NON CONFORME", Hint = "% di pacchetti", Kind = FieldKind.Loss, Get = t => t.UdpLossBad, Set = (t, v) => t.UdpLossBad = v },
            new Field { Key = "UdpJitterMs", Group = "UDP", Label = "Jitter massimo", Hint = "ms", Kind = FieldKind.Ms, Get = t => t.UdpJitterMs, Set = (t, v) => t.UdpJitterMs = v },
            new Field { Key = "IdleLossBad", Group = "Ping", Label = "Ping a riposo: perdita da cui NON CONFORME", Hint = "% di risposte", Kind = FieldKind.Loss, Get = t => t.IdleLossBad, Set = (t, v) => t.IdleLossBad = v },
            new Field { Key = "IdleMedianMs", Group = "Ping", Label = "Ping a riposo: latenza mediana oltre cui DA VERIFICARE", Hint = "ms", Kind = FieldKind.Ms, Get = t => t.IdleMedianMs, Set = (t, v) => t.IdleMedianMs = v },
            new Field { Key = "LargeLossBad", Group = "Ping", Label = "Ping lungo (1472 byte): perdita da cui NON CONFORME", Hint = "% di risposte", Kind = FieldKind.Loss, Get = t => t.LargeLossBad, Set = (t, v) => t.LargeLossBad = v },
        };

        public CableThresholds Clone() => (CableThresholds)MemberwiseClone();
        public bool IsDefault => Differences().Count == 0;

        private static readonly (string label, Func<CableThresholds, double> get, bool pct, string unit)[] Defs =
        {
            ("un senso, con taratura", t => t.OneWayCal, true, "della taratura"),
            ("due sensi insieme (prova secondaria: solo nota), con taratura", t => t.BidirCal, true, "della taratura"),
            ("un senso, senza taratura", t => t.OneWayRef, true, "del massimo pratico TCP"),
            ("due sensi insieme (prova secondaria: solo nota), senza taratura", t => t.BidirRef, true, "del massimo pratico TCP"),
            ("«molto sotto le attese»", t => t.Warn, true, "del massimo pratico TCP"),
            ("UDP: perdita massima per CONFORME", t => t.UdpLossOk, false, "%"),
            ("UDP: perdita oltre cui NON CONFORME", t => t.UdpLossBad, false, "%"),
            ("UDP: jitter massimo", t => t.UdpJitterMs, false, "ms"),
            ("ping a riposo: perdita da cui NON CONFORME", t => t.IdleLossBad, false, "%"),
            ("ping a riposo: latenza mediana oltre cui DA VERIFICARE", t => t.IdleMedianMs, false, "ms"),
            ("ping lungo: perdita da cui NON CONFORME", t => t.LargeLossBad, false, "%"),
        };

        private static string Num(double v) => v.ToString(v % 1 == 0 ? "0" : "0.#", CultureInfo.GetCultureInfo("it-IT"));
        private static string Val(bool pct, string unit, double v) => pct ? Num(v) + "%" : unit == "ms" ? Num(v) + " ms" : Num(v) + "%";

        /// <summary>Soglie diverse dal predefinito: (descrizione, valore usato, valore predefinito).</summary>
        public List<(string label, string value, string def)> Differences()
        {
            var l = new List<(string, string, string)>();
            foreach (var d in Defs) { var v = d.get(this); var dv = d.get(Defaults); if (Math.Abs(v - dv) > 1e-9) l.Add((d.label, Val(d.pct, d.unit, v), Val(d.pct, d.unit, dv))); }
            return l;
        }

        /// <summary>Tutte le soglie usate, in una riga per voce: «descrizione: valore» e, se diverse dal predefinito, «(soglia personalizzata, predefinita X)».</summary>
        public List<string> Lines()
        {
            var l = new List<string>();
            foreach (var d in Defs)
            {
                var v = d.get(this); var dv = d.get(Defaults);
                var vs = Val(d.pct, d.unit, v);
                var s = d.pct ? $"Throughput {d.label}: conforme da {vs} {d.unit}" : $"{char.ToUpper(d.label[0])}{d.label.Substring(1)}: {vs}";
                if (Math.Abs(v - dv) > 1e-9) s += $" (soglia personalizzata, predefinita {Val(d.pct, d.unit, dv)})";
                l.Add(s);
            }
            return l;
        }

        /// <summary>Elenco su una riga per i rapporti.</summary>
        public string Text()
        {
            var parts = Lines();
            return string.Join("; ", parts) + (IsDefault ? " (valori predefiniti)" : "");
        }

        /// <summary>Versione breve: solo le soglie personalizzate (o «predefinite»).</summary>
        public string Summary()
        {
            var d = Differences();
            return d.Count == 0 ? "soglie predefinite" : "soglie personalizzate: " + string.Join("; ", d.Select(x => $"{x.label} {x.value} (predefinita {x.def})"));
        }

        public string Key() => string.Join("|", Defs.Select(d => d.get(this).ToString("0.###", CultureInfo.InvariantCulture)));
    }
}
