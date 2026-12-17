// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    /// <summary>alpha17: una modifica fatta a una misura già registrata (registro delle modifiche, salvato in session.json).</summary>
    public sealed class CableEdit
    {
        public DateTime At = DateTime.Now;
        /// <summary>Campo modificato (es. «Lunghezza (m)»).</summary>
        public string Field = "";
        /// <summary>Valore prima («—» se vuoto).</summary>
        public string Old = "";
        /// <summary>Valore dopo («—» se vuoto).</summary>
        public string New = "";
    }

    /// <summary>
    /// alpha17: modifica dei parametri di una misura registrata. Modificabili: cavo, presa / punto rete, lunghezza, categoria, note, cliente, tecnico.
    /// I valori misurati (velocità, latenza, perdita UDP, link…) non si toccano. Ogni cambiamento va nel registro della misura;
    /// se cambiano lunghezza o categoria l'esito e le avvertenze vengono ricalcolati con gli stessi dati misurati e le stesse soglie.
    /// </summary>
    public static class CableEntryEditor
    {
        /// <summary>Categorie ammesse (elenco noto).</summary>
        public static readonly CableCategory[] Categories = { CableCategory.Cat5, CableCategory.Cat5e, CableCategory.Cat6, CableCategory.Cat6A, CableCategory.Cat7, CableCategory.NonIndicata };
        public const string FieldName = "Cavo", FieldOutlet = "Presa / punto rete", FieldLength = "Lunghezza (m)", FieldCategory = "Categoria", FieldNotes = "Note", FieldCustomer = "Cliente", FieldTech = "Tecnico", FieldVerdict = "Esito (ricalcolato)";
        public const double MaxLengthM = 1000;

        /// <summary>Valori proposti nella finestra di modifica (testi).</summary>
        public sealed class Request
        {
            public string Name = "", Outlet = "", Length = "", Notes = "", Customer = "", Technician = "";
            public CableCategory Category = CableCategory.Cat6;
        }

        public static string EffectiveCustomer(CableSession s, CableSessionEntry e) => e.Customer.Trim().Length > 0 ? e.Customer.Trim() : s.Customer.Trim();
        public static string EffectiveTechnician(CableSession s, CableSessionEntry e) => e.Technician.Trim().Length > 0 ? e.Technician.Trim() : s.Technician.Trim();

        /// <summary>Lunghezza in metri (virgola o punto); null se vuota o non numerica.</summary>
        public static double? ParseLength(string? t)
        {
            var lt = (t ?? "").Trim().Replace(',', '.');
            return lt.Length > 0 && double.TryParse(lt, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && !double.IsNaN(v) && !double.IsInfinity(v) ? v : null;
        }
        public static string LengthText(double? m) => m.HasValue ? m.Value.ToString("0.#", CultureInfo.GetCultureInfo("it-IT")) : "";

        public static Request FromEntry(CableSession s, CableSessionEntry e) => new Request
        {
            Name = e.Name, Outlet = e.Outlet, Length = LengthText(e.LengthM ?? e.Result?.Config.LengthM), Notes = e.Notes, Category = e.Category,
            Customer = EffectiveCustomer(s, e), Technician = EffectiveTechnician(s, e)
        };

        /// <summary>Errori di validazione in italiano (vuoto = valori accettabili).</summary>
        public static List<string> Validate(Request q)
        {
            var err = new List<string>();
            if (TechStamp.Clean(q.Name, 80).Length == 0) err.Add("Il nome del cavo non può essere vuoto.");
            var lt = (q.Length ?? "").Trim();
            if (lt.Length > 0)
            {
                var v = ParseLength(lt);
                if (v == null) err.Add("La lunghezza deve essere un numero in metri (es. 42,5).");
                else if (v.Value <= 0) err.Add("La lunghezza deve essere maggiore di 0 m.");
                else if (v.Value > MaxLengthM) err.Add($"La lunghezza non può superare {MaxLengthM:0} m.");
            }
            if (!Enum.IsDefined(typeof(CableCategory), q.Category) || !Categories.Contains(q.Category)) err.Add("Scegliere una categoria dall'elenco.");
            return err;
        }

        static string Dash(string? t) => string.IsNullOrWhiteSpace(t) ? "—" : t.Trim();
        static string One(string? t) => TechStamp.Clean(t, 400);

        /// <summary>Elenco dei cambiamenti che la richiesta produrrebbe (non modifica nulla).</summary>
        public static List<CableEdit> Changes(CableSession s, CableSessionEntry e, Request q, DateTime? when = null)
        {
            var at = when ?? DateTime.Now; var l = new List<CableEdit>();
            void Chk(string field, string oldV, string newV) { if (!string.Equals(oldV.Trim(), newV.Trim(), StringComparison.Ordinal)) l.Add(new CableEdit { At = at, Field = field, Old = Dash(oldV), New = Dash(newV) }); }
            Chk(FieldName, e.Name, TechStamp.Clean(q.Name, 80));
            Chk(FieldOutlet, e.Outlet, TechStamp.Clean(q.Outlet, 200));
            var oldLen = e.LengthM ?? e.Result?.Config.LengthM; var newLen = ParseLength(q.Length);
            if ((oldLen == null) != (newLen == null) || (oldLen != null && Math.Abs(oldLen.Value - newLen!.Value) > 1e-9)) l.Add(new CableEdit { At = at, Field = FieldLength, Old = Dash(LengthText(oldLen)), New = Dash(LengthText(newLen)) });
            if (q.Category != e.Category) l.Add(new CableEdit { At = at, Field = FieldCategory, Old = CableEvaluator.CategoryName(e.Category), New = CableEvaluator.CategoryName(q.Category) });
            Chk(FieldNotes, e.Notes, One(q.Notes));
            Chk(FieldCustomer, EffectiveCustomer(s, e), TechStamp.Clean(q.Customer, 120));
            Chk(FieldTech, EffectiveTechnician(s, e), TechStamp.Clean(q.Technician, 120));
            return l;
        }

        /// <summary>Applica la richiesta alla misura: aggiorna i campi, ricalcola esito e avvertenze se cambiano lunghezza o categoria, scrive il registro.
        /// Restituisce i cambiamenti registrati (vuoto = niente da fare). I valori misurati non vengono toccati.</summary>
        public static List<CableEdit> Apply(CableSession s, CableSessionEntry e, Request q, DateTime? when = null)
        {
            var errs = Validate(q); if (errs.Count > 0) throw new ArgumentException(string.Join(" ", errs));
            if (e.IsCalibration) throw new InvalidOperationException("Le tarature non si modificano.");
            var at = when ?? DateTime.Now;
            var changes = Changes(s, e, q, at);
            if (changes.Count == 0) return changes;
            var oldVerdict = e.Verdict; var oldCat = e.Category;
            bool recalc = changes.Any(c => c.Field == FieldLength || c.Field == FieldCategory);
            var name = TechStamp.Clean(q.Name, 80); var len = ParseLength(q.Length);
            e.Name = name; e.Outlet = TechStamp.Clean(q.Outlet, 200); e.Notes = One(q.Notes); e.Category = q.Category; e.LengthM = len;
            var cu = TechStamp.Clean(q.Customer, 120); var te = TechStamp.Clean(q.Technician, 120);
            e.Customer = string.Equals(cu, s.Customer.Trim(), StringComparison.Ordinal) ? "" : cu;
            e.Technician = string.Equals(te, s.Technician.Trim(), StringComparison.Ordinal) ? "" : te;
            var r = e.Result;
            if (r != null)
            {
                var c = r.Config;
                c.Label = name; c.Outlet = e.Outlet; c.Notes = e.Notes; c.LengthM = len;
                if (q.Category != c.Category)
                {
                    // la scala scelta a mano resta; se era quella predefinita della vecchia categoria passa a quella della nuova
                    if (c.ScaleMbps <= 0 || c.ScaleMbps == CableEvaluator.DefaultScale(c.Category)) c.ScaleMbps = 0;
                    c.Category = q.Category;
                }
                if (recalc) CableEvaluator.Evaluate(r);
                e.Refresh();
                e.LengthM = len;   // Refresh non azzera una lunghezza svuotata
            }
            if (e.Verdict != oldVerdict) changes.Add(new CableEdit { At = at, Field = FieldVerdict, Old = CableEvaluator.VerdictText(oldVerdict), New = CableEvaluator.VerdictText(e.Verdict) });
            e.Edits.AddRange(changes);
            s.Updated = at;
            return changes;
        }

        /// <summary>Marcatore breve per tabelle e riepiloghi.</summary>
        public const string Marker = "modificata";

        /// <summary>Elenco delle modifiche in righe di testo (una per modifica), per rapporti e CSV.</summary>
        public static string[] Lines(CableSessionEntry e) => e.Edits.Select(x => $"{x.At:dd/MM/yyyy HH:mm} · {x.Field}: {x.Old} → {x.New}").ToArray();
    }
}
