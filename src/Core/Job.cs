// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace ISinapsiNetworking.Core
{
    /// <summary>Una verifica salvata nella lavorazione (export di una sezione): compare nella Relazione tecnica complessiva.</summary>
    public sealed class JobSection { public DateTime At; public string Section = "", Title = "", Summary = "", File = ""; }

    /// <summary>alpha14: lavorazione GLOBALE (cliente, luogo/indirizzo, tecnico, note, data automatica) con cartella comune
    /// a tutte le sezioni (cavo, Wi-Fi, speed test, Qualità rete, mappa). File «lavoro.json» nella cartella.</summary>
    public sealed class JobInfo
    {
        public string Name = "", Customer = "", Site = "", Technician = "", Notes = "", AppVersion = "";
        public DateTime Created = DateTime.Now;
        public List<JobSection> Sections = new List<JobSection>();
        [JsonIgnore] public string Folder = "";
        /// <summary>Intestazione comune degli export di ogni sezione.</summary>
        public string Header => string.Join(" · ", new[] { "Lavoro: " + Name, Customer.Length > 0 ? "Cliente: " + Customer : "", Site.Length > 0 ? "Luogo: " + Site : "",
            Technician.Length > 0 ? "Tecnico: " + Technician : "", "Data: " + Created.ToString("dd/MM/yyyy") }.Where(x => x.Length > 0));
        public string Short => Name + (Customer.Length > 0 ? " · " + Customer : "") + (Site.Length > 0 ? " · " + Site : "");
    }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
    [JsonSerializable(typeof(JobInfo))]
    internal partial class JobJson : JsonSerializerContext { }

    public static class JobStore
    {
        public const string FileName = "lavoro.json";
        public static string Clean(string? s, int max) { s = (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); return s.Length > max ? s[..max] : s; }

        /// <summary>Crea la cartella «AAAA-MM-GG_nome» nella base (accanto all'exe) e salva lavoro.json.</summary>
        public static JobInfo Create(string baseDir, string name, string customer, string site, string technician, string notes, DateTime? when = null)
        {
            var at = when ?? DateTime.Now;
            var j = new JobInfo { Name = Clean(name, 80), Customer = Clean(customer, 120), Site = Clean(site, 160), Technician = Clean(technician, 120), Notes = (notes ?? "").Trim(), Created = at, AppVersion = Brand.Version };
            if (j.Name.Length == 0) throw new ArgumentException("Indicare il nome del lavoro.");
            var stem = at.ToString("yyyy-MM-dd") + "_" + SafeIo.SafeName(j.Name, 60);
            var dir = Path.Combine(SafeIo.EnsureDir(baseDir), stem); int n = 2;
            while (Directory.Exists(dir)) dir = Path.Combine(baseDir, stem + "_" + n++);
            j.Folder = SafeIo.EnsureDir(dir);
            Save(j); return j;
        }
        public static void Save(JobInfo j) => SafeIo.WriteAllText(Path.Combine(j.Folder, FileName), System.Text.Json.JsonSerializer.Serialize(j, JobJson.Default.JobInfo), new UTF8Encoding(false));

        /// <summary>Apre una lavorazione: lavoro.json, oppure (lavorazioni del test cavo delle versioni precedenti) session.json.</summary>
        public static JobInfo? Load(string folder)
        {
            try
            {
                var p = Path.Combine(folder, FileName);
                if (File.Exists(p)) { var j = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(p, Encoding.UTF8), JobJson.Default.JobInfo); if (j != null) { j.Folder = folder; return j; } }
                var s = Path.Combine(folder, "session.json");
                if (File.Exists(s))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(s, Encoding.UTF8)); var r = doc.RootElement;
                    string G(string k) { foreach (var x in r.EnumerateObject()) if (string.Equals(x.Name, k, StringComparison.OrdinalIgnoreCase) && x.Value.ValueKind == System.Text.Json.JsonValueKind.String) return x.Value.GetString() ?? ""; return ""; }
                    var name = G("JobName"); if (name.Length == 0) name = Path.GetFileName(folder);
                    return new JobInfo { Name = name, Customer = G("Customer"), Site = G("Site"), Technician = G("Technician"), Created = Directory.GetCreationTime(folder), Folder = folder };
                }
            }
            catch { }
            return null;
        }

        /// <summary>Lavorazioni presenti nella cartella base, dalla più recente.</summary>
        public static List<JobInfo> List(string baseDir)
        {
            var l = new List<JobInfo>();
            try { foreach (var d in Directory.GetDirectories(baseDir)) if (Load(d) is { } j) l.Add(j); } catch { }
            return l.OrderByDescending(j => j.Created).ToList();
        }

        /// <summary>Registra un export di una sezione nella lavorazione (per la Relazione tecnica complessiva).</summary>
        public static void AddSection(JobInfo j, string section, string title, string summary, string file)
        {
            j.Sections.RemoveAll(x => x.File == file && file.Length > 0);
            j.Sections.Add(new JobSection { At = DateTime.Now, Section = section, Title = title, Summary = Clean(summary, 400), File = Path.GetFileName(file) });
            try { Save(j); } catch { }
        }
    }
}
