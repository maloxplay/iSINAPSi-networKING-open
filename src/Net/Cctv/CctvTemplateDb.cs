// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net.Cctv
{
    public sealed class CctvTemplate
    {
        public string Id = "", Models = "", Main = "", Sub = "", Notes = "";
        public string Scheme = "rtsp";
        public int Port;                        // 0 = porta RTSP della marca
        public bool Manual;                     // URL da copiare dall'apparato (es. token UniFi Protect)
        /// <summary>ufficiale | utente | appreso</summary>
        public string Origin = "ufficiale";
        public string Learned = "";             // data e modello per i percorsi appresi
    }

    public sealed class CctvVendor
    {
        public string Id = "", Name = "", Snapshot = "", Notes = "";
        public int RtspPort = 554;
        public List<string> Aliases = new List<string>();
        public List<CctvTemplate> Templates = new List<CctvTemplate>();
        public List<(string user, string pass)> Defaults = new List<(string, string)>();
    }

    /// <summary>Regola di numerazione dei canali di un registratore (NVR/DVR).</summary>
    public sealed class CctvRecorder
    {
        public string Id = "", VendorId = "", Name = "", Main = "", Sub = "", Notes = "";
        public int FirstChannel = 1, MaxChannels = 64;
        public string Origin = "ufficiale";
    }

    /// <summary>Database dei modelli RTSP: file JSON versionato (schema, versione, data). Ufficiale incorporato nell'exe, copia
    /// aggiornata nella cartella dati, modelli del tecnico in un file separato che gli aggiornamenti non toccano mai.</summary>
    public sealed class CctvTemplateDb
    {
        public const int SupportedSchema = 1;
        public static readonly string[] Placeholders = { "{ch}", "{ch0}", "{ch2}", "{ch3}", "{user}", "{pass}", "{token}" };
        public int Schema = 1;
        public string DbVersion = "", Date = "", Name = "", Notes = "";
        public List<CctvVendor> Vendors = new List<CctvVendor>();
        public List<CctvRecorder> Recorders = new List<CctvRecorder>();

        public CctvVendor? Vendor(string id) => Vendors.FirstOrDefault(v => v.Id.Equals(id ?? "", StringComparison.OrdinalIgnoreCase));

        // ------------------------------------------------------------------ lettura e convalida
        /// <summary>Legge e convalida. <paramref name="userFile"/>: il file del tecnico può essere senza marche e senza data.</summary>
        public static CctvTemplateDb? Parse(string json, out List<string> errors, bool userFile = false)
        {
            errors = new List<string>();
            JsonDocument doc;
            try { doc = JsonDocument.Parse(json ?? "", new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
            catch (Exception ex) { errors.Add("JSON non valido: " + ex.Message); return null; }
            using (doc)
            {
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object) { errors.Add("la radice deve essere un oggetto"); return null; }
                var db = new CctvTemplateDb { Origin = userFile ? "utente" : "ufficiale" };
                if (!r.TryGetProperty("schema", out var sc) || sc.ValueKind != JsonValueKind.Number || !sc.TryGetInt32(out db.Schema)) errors.Add("manca «schema»");
                else if (db.Schema < 1 || db.Schema > SupportedSchema) errors.Add($"schema {db.Schema} non supportato da questa versione (massimo {SupportedSchema})");
                db.DbVersion = Str(r, "dbVersion"); db.Date = Str(r, "date"); db.Name = Str(r, "name"); db.Notes = Str(r, "notes");
                if (!userFile)
                {
                    if (!Regex.IsMatch(db.DbVersion, @"^\d+(\.\d+){1,4}$")) errors.Add("«dbVersion» mancante o non nel formato numerico a punti");
                    if (!DateTime.TryParseExact(db.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) errors.Add("«date» mancante o non nel formato AAAA-MM-GG");
                }
                if (r.TryGetProperty("vendors", out var vs) && vs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var v in vs.EnumerateArray())
                    {
                        var ve = new CctvVendor { Id = Str(v, "id"), Name = Str(v, "name"), Snapshot = Str(v, "snapshot"), Notes = Str(v, "notes"), RtspPort = Int(v, "rtspPort", 554) };
                        if (!Regex.IsMatch(ve.Id, "^[a-z0-9][a-z0-9-]{0,40}$")) { errors.Add($"marca con id non valido «{ve.Id}»"); continue; }
                        if (db.Vendors.Any(x => x.Id == ve.Id)) { errors.Add($"marca duplicata «{ve.Id}»"); continue; }
                        if (ve.Name.Length == 0) ve.Name = ve.Id;
                        if (ve.RtspPort < 1 || ve.RtspPort > 65535) errors.Add($"{ve.Id}: rtspPort non valida");
                        if (v.TryGetProperty("aliases", out var al) && al.ValueKind == JsonValueKind.Array) ve.Aliases = al.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String).Select(a => a.GetString()!.ToLowerInvariant()).Where(a => a.Length > 0).ToList();
                        if (v.TryGetProperty("defaults", out var de) && de.ValueKind == JsonValueKind.Array) foreach (var d in de.EnumerateArray()) if (d.ValueKind == JsonValueKind.Object) ve.Defaults.Add((Str(d, "user"), Str(d, "pass")));
                        if (v.TryGetProperty("templates", out var ts) && ts.ValueKind == JsonValueKind.Array)
                            foreach (var t in ts.EnumerateArray())
                            {
                                var te = new CctvTemplate { Id = Str(t, "id"), Models = Str(t, "models"), Main = Str(t, "main"), Sub = Str(t, "sub"), Notes = Str(t, "notes"), Scheme = Str(t, "scheme") is { Length: > 0 } s ? s : "rtsp", Port = Int(t, "port", 0), Manual = t.TryGetProperty("manual", out var m) && m.ValueKind == JsonValueKind.True, Origin = Str(t, "origin") is { Length: > 0 } o ? o : (userFile ? "utente" : "ufficiale"), Learned = Str(t, "learned") };
                                var bad = CheckPath(te.Main) ?? (te.Sub.Length > 0 ? CheckPath(te.Sub) : null);
                                if (bad != null) { errors.Add($"{ve.Id}/{te.Id}: {bad}"); continue; }
                                if (te.Scheme != "rtsp" && te.Scheme != "rtsps") { errors.Add($"{ve.Id}/{te.Id}: schema «{te.Scheme}» non ammesso"); continue; }
                                if (te.Id.Length == 0) te.Id = "t" + (ve.Templates.Count + 1);
                                ve.Templates.Add(te);
                            }
                        if (ve.Templates.Count == 0 && !userFile) errors.Add($"{ve.Id}: nessun modello di percorso");
                        db.Vendors.Add(ve);
                    }
                }
                else if (!userFile) errors.Add("manca l'elenco «vendors»");
                if (!userFile && db.Vendors.Count == 0) errors.Add("nessuna marca");
                if (r.TryGetProperty("recorders", out var rs) && rs.ValueKind == JsonValueKind.Array)
                    foreach (var x in rs.EnumerateArray())
                    {
                        var re = new CctvRecorder { Id = Str(x, "id"), VendorId = Str(x, "vendor"), Name = Str(x, "name"), Main = Str(x, "main"), Sub = Str(x, "sub"), Notes = Str(x, "notes"), FirstChannel = Int(x, "firstChannel", 1), MaxChannels = Int(x, "maxChannels", 64), Origin = userFile ? "utente" : "ufficiale" };
                        var bad = CheckPath(re.Main) ?? (re.Sub.Length > 0 ? CheckPath(re.Sub) : null);
                        if (re.Id.Length == 0 || bad != null) { errors.Add($"registratore «{re.Id}»: {bad ?? "id mancante"}"); continue; }
                        if (!re.Main.Contains("{ch")) { errors.Add($"registratore «{re.Id}»: il percorso deve contenere il canale"); continue; }
                        if (re.FirstChannel < 0 || re.FirstChannel > 1 || re.MaxChannels < 1 || re.MaxChannels > 512) { errors.Add($"registratore «{re.Id}»: canali non validi"); continue; }
                        db.Recorders.Add(re);
                    }
                return errors.Count == 0 ? db : null;
            }
        }

        /// <summary>ufficiale | utente | unito</summary>
        public string Origin = "ufficiale";

        static string? CheckPath(string p)
        {
            if (string.IsNullOrWhiteSpace(p)) return "percorso vuoto";
            if (!p.StartsWith("/")) return "il percorso deve iniziare con /";
            if (p.Length > 300 || p.Any(c => c < 32 || c == ' ')) return "percorso con caratteri non ammessi";
            foreach (Match m in Regex.Matches(p, @"\{[^}]*\}")) if (!Placeholders.Contains(m.Value)) return "segnaposto sconosciuto " + m.Value;
            return null;
        }
        static string Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        static int Int(JsonElement e, string n, int def) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : def;

        // ------------------------------------------------------------------ scrittura
        public string ToJson(bool userFile = false)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                w.WriteNumber("schema", Schema);
                if (DbVersion.Length > 0 || !userFile) w.WriteString("dbVersion", DbVersion);
                if (Date.Length > 0 || !userFile) w.WriteString("date", Date);
                if (Name.Length > 0) w.WriteString("name", Name);
                if (Notes.Length > 0) w.WriteString("notes", Notes);
                w.WriteStartArray("vendors");
                foreach (var v in Vendors)
                {
                    w.WriteStartObject(); w.WriteString("id", v.Id); w.WriteString("name", v.Name);
                    w.WriteStartArray("aliases"); foreach (var a in v.Aliases) w.WriteStringValue(a); w.WriteEndArray();
                    w.WriteNumber("rtspPort", v.RtspPort);
                    w.WriteStartArray("templates");
                    foreach (var t in v.Templates)
                    {
                        w.WriteStartObject(); w.WriteString("id", t.Id); if (t.Models.Length > 0) w.WriteString("models", t.Models); w.WriteString("main", t.Main); if (t.Sub.Length > 0) w.WriteString("sub", t.Sub);
                        if (t.Notes.Length > 0) w.WriteString("notes", t.Notes); if (t.Scheme != "rtsp") w.WriteString("scheme", t.Scheme); if (t.Port > 0) w.WriteNumber("port", t.Port); if (t.Manual) w.WriteBoolean("manual", true);
                        if (userFile) w.WriteString("origin", t.Origin); if (t.Learned.Length > 0) w.WriteString("learned", t.Learned);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    if (v.Snapshot.Length > 0) w.WriteString("snapshot", v.Snapshot);
                    w.WriteStartArray("defaults"); foreach (var d in v.Defaults) { w.WriteStartObject(); w.WriteString("user", d.user); w.WriteString("pass", d.pass); w.WriteEndObject(); } w.WriteEndArray();
                    if (v.Notes.Length > 0) w.WriteString("notes", v.Notes);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteStartArray("recorders");
                foreach (var r in Recorders)
                {
                    w.WriteStartObject(); w.WriteString("id", r.Id); w.WriteString("vendor", r.VendorId); w.WriteString("name", r.Name); w.WriteString("main", r.Main); if (r.Sub.Length > 0) w.WriteString("sub", r.Sub);
                    w.WriteNumber("firstChannel", r.FirstChannel); w.WriteNumber("maxChannels", r.MaxChannels); if (r.Notes.Length > 0) w.WriteString("notes", r.Notes);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
        }

        // ------------------------------------------------------------------ uso
        /// <summary>Sostituisce i segnaposto del percorso. Con <paramref name="cred"/> nullo {user}/{pass} restano segnaposto (li sostituisce <see cref="CctvUrl.Apply"/>).</summary>
        public static string Expand(string path, int channel, CctvCredentials? cred = null, string token = "")
        {
            return (path ?? "").Replace("{ch0}", Math.Max(0, channel - 1).ToString(CultureInfo.InvariantCulture))
                .Replace("{ch2}", channel.ToString("00", CultureInfo.InvariantCulture)).Replace("{ch3}", channel.ToString("000", CultureInfo.InvariantCulture))
                .Replace("{ch}", channel.ToString(CultureInfo.InvariantCulture))
                .Replace("{user}", cred != null ? CctvUrl.EncodeUserInfo(cred.User) : "{user}").Replace("{pass}", cred != null ? CctvUrl.EncodeUserInfo(cred.Password) : "{pass}")
                .Replace("{token}", token.Length > 0 ? token : "TOKEN");
        }

        /// <summary>URL completo di un modello (senza credenziali nell'host: le aggiunge chi lo usa).</summary>
        public string BuildUrl(CctvVendor v, CctvTemplate t, string host, int channel, bool sub, int port = 0, CctvCredentials? pathCred = null)
        {
            var path = sub && t.Sub.Length > 0 ? t.Sub : t.Main;
            var p = port > 0 ? port : t.Port > 0 ? t.Port : v.RtspPort;
            return CctvUrl.Build(t.Scheme, host, p, Expand(path, channel, pathCred));
        }

        /// <summary>Unisce il file del tecnico sopra il database ufficiale: i modelli del tecnico vengono prima, nessuna voce ufficiale va persa.</summary>
        public static CctvTemplateDb Merge(CctvTemplateDb official, CctvTemplateDb? user)
        {
            var m = new CctvTemplateDb { Schema = official.Schema, DbVersion = official.DbVersion, Date = official.Date, Name = official.Name, Notes = official.Notes, Origin = user == null ? official.Origin : "unito" };
            foreach (var v in official.Vendors)
                m.Vendors.Add(new CctvVendor { Id = v.Id, Name = v.Name, Snapshot = v.Snapshot, Notes = v.Notes, RtspPort = v.RtspPort, Aliases = v.Aliases.ToList(), Templates = v.Templates.ToList(), Defaults = v.Defaults.ToList() });
            m.Recorders.AddRange(official.Recorders);
            if (user == null) return m;
            foreach (var uv in user.Vendors)
            {
                var ex = m.Vendor(uv.Id);
                if (ex == null) { m.Vendors.Add(new CctvVendor { Id = uv.Id, Name = uv.Name, Snapshot = uv.Snapshot, Notes = uv.Notes, RtspPort = uv.RtspPort, Aliases = uv.Aliases.ToList(), Templates = uv.Templates.ToList(), Defaults = uv.Defaults.ToList() }); continue; }
                var mine = uv.Templates.Where(t => !ex.Templates.Any(o => o.Main == t.Main && o.Scheme == t.Scheme)).ToList();
                ex.Templates.InsertRange(0, mine);
                foreach (var a in uv.Aliases) if (!ex.Aliases.Contains(a)) ex.Aliases.Add(a);
                if (ex.Snapshot.Length == 0) ex.Snapshot = uv.Snapshot;
            }
            foreach (var ur in user.Recorders)
            {
                var i = m.Recorders.FindIndex(r => r.Id == ur.Id);
                if (i >= 0) m.Recorders[i] = ur; else m.Recorders.Add(ur);
            }
            return m;
        }

        /// <summary>Confronto di versioni numeriche a punti (2026.12.17.1).</summary>
        public static int CompareVersion(string a, string b)
        {
            var pa = (a ?? "").Split('.'); var pb = (b ?? "").Split('.');
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                long x = i < pa.Length && long.TryParse(pa[i], out var xa) ? xa : 0, y = i < pb.Length && long.TryParse(pb[i], out var yb) ? yb : 0;
                if (x != y) return x.CompareTo(y);
            }
            return 0;
        }

        /// <summary>Riconosce la marca da testi raccolti (ONVIF, banner HTTP, ambito ONVIF, produttore dall'OUI del MAC). Vince l'alias più lungo.</summary>
        public CctvVendor? MatchVendor(IEnumerable<string> evidence)
        {
            var text = string.Join(" | ", evidence.Where(e => !string.IsNullOrEmpty(e))).ToLowerInvariant();
            if (text.Length == 0) return null;
            CctvVendor? best = null; int len = 0;
            foreach (var v in Vendors.Where(v => v.Id != "onvif-generico"))
                foreach (var a in v.Aliases.Append(v.Id))
                    if (a.Length >= 3 && a.Length > len && Regex.IsMatch(text, @"(^|[^a-z0-9])" + Regex.Escape(a) + @"($|[^a-z0-9])")) { best = v; len = a.Length; }
            return best;
        }

        /// <summary>Ricerca con filtro per marca: nome, alias, modelli, percorso.</summary>
        public List<(CctvVendor v, CctvTemplate t)> Search(string query, string vendorId = "")
        {
            var q = (query ?? "").Trim().ToLowerInvariant();
            return Vendors.Where(v => vendorId.Length == 0 || v.Id == vendorId)
                .SelectMany(v => v.Templates.Select(t => (v, t)))
                .Where(x => q.Length == 0 || x.v.Name.ToLowerInvariant().Contains(q) || x.v.Aliases.Any(a => a.Contains(q)) || x.t.Models.ToLowerInvariant().Contains(q) || x.t.Main.ToLowerInvariant().Contains(q) || x.t.Id.Contains(q))
                .ToList();
        }
    }

    /// <summary>Esito dell'aggiornamento del database.</summary>
    public enum CctvDbUpdateOutcome { Updated, AlreadyCurrent, NetworkError, ManifestError, HashMismatch, SchemaError, Older }

    /// <summary>File del database nella cartella dati (sottocartella TVCC) e aggiornamento dal repository pubblico.</summary>
    public sealed class CctvTemplateStore
    {
        public const string DefaultUrl = "https://raw.githubusercontent.com/maloxplay/iSINAPSi-networKING-open/main/data/cctv-templates.json";
        public const string FileName = "cctv-templates.json", UserFileName = "cctv-templates-utente.json", SettingsFileName = "tvcc-impostazioni.json";
        public string Dir { get; }
        public string OfficialPath => Path.Combine(Dir, FileName);
        public string UserPath => Path.Combine(Dir, UserFileName);
        public string SettingsPath => Path.Combine(Dir, SettingsFileName);
        public string Url = DefaultUrl;
        /// <summary>Controllo all'avvio: spento di base (la regola del programma è «aggiornamenti solo a richiesta»).</summary>
        public bool CheckAtStartup;
        public CctvTemplateDb Baseline { get; private set; } = new CctvTemplateDb();
        public CctvTemplateDb Official { get; private set; } = new CctvTemplateDb();
        public CctvTemplateDb User { get; private set; } = new CctvTemplateDb { Origin = "utente" };
        public CctvTemplateDb Effective { get; private set; } = new CctvTemplateDb();
        /// <summary>incorporato | aggiornato</summary>
        public string OfficialSource { get; private set; } = "incorporato";
        public List<string> LoadWarnings { get; } = new List<string>();
        readonly string _embedded;

        public CctvTemplateStore(string dir, string embeddedJson) { Dir = dir; _embedded = embeddedJson; Reload(); }

        public static string ReadEmbedded()
        {
            using var s = typeof(CctvTemplateStore).Assembly.GetManifestResourceStream(FileName);
            if (s == null) return "";
            using var r = new StreamReader(s, Encoding.UTF8); return r.ReadToEnd();
        }

        public void Reload()
        {
            LoadWarnings.Clear();
            Baseline = CctvTemplateDb.Parse(_embedded, out var be) ?? new CctvTemplateDb { DbVersion = "0", Date = "" };
            if (be.Count > 0) LoadWarnings.Add("database incorporato non valido: " + string.Join("; ", be.Take(3)));
            Official = Baseline; OfficialSource = "incorporato";
            try
            {
                if (File.Exists(OfficialPath))
                {
                    var cached = CctvTemplateDb.Parse(File.ReadAllText(OfficialPath), out var ce);
                    if (cached == null) LoadWarnings.Add("copia aggiornata non valida, uso quella incorporata: " + string.Join("; ", ce.Take(3)));
                    else if (CctvTemplateDb.CompareVersion(cached.DbVersion, Baseline.DbVersion) > 0) { Official = cached; OfficialSource = "aggiornato"; }
                }
            }
            catch (Exception ex) { LoadWarnings.Add("copia aggiornata illeggibile: " + ex.Message); }
            User = new CctvTemplateDb { Origin = "utente" };
            try
            {
                if (File.Exists(UserPath))
                {
                    var u = CctvTemplateDb.Parse(File.ReadAllText(UserPath), out var ue, userFile: true);
                    if (u != null) User = u; else LoadWarnings.Add("file dei modelli personali non valido (non modificato): " + string.Join("; ", ue.Take(3)));
                }
            }
            catch (Exception ex) { LoadWarnings.Add("file dei modelli personali illeggibile: " + ex.Message); }
            LoadSettings();
            Effective = CctvTemplateDb.Merge(Official, User.Vendors.Count + User.Recorders.Count > 0 ? User : null);
        }

        void LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                using var d = JsonDocument.Parse(File.ReadAllText(SettingsPath));
                if (d.RootElement.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String && IsAllowedUrl(u.GetString() ?? "")) Url = u.GetString()!;
                if (d.RootElement.TryGetProperty("checkAtStartup", out var c)) CheckAtStartup = c.ValueKind == JsonValueKind.True;
            }
            catch { }
        }

        public void SaveSettings()
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true })) { w.WriteStartObject(); w.WriteString("url", Url); w.WriteBoolean("checkAtStartup", CheckAtStartup); w.WriteEndObject(); }
            AtomicWrite(SettingsPath, ms.ToArray());
        }

        public static bool IsAllowedUrl(string u) => Uri.TryCreate(u, UriKind.Absolute, out var x) && x.Scheme == Uri.UriSchemeHttps;

        static void AtomicWrite(string path, byte[] data)
        {
            var tmp = path + ".tmp"; SafeIo.WriteAllBytes(tmp, data);   // SafeIo crea la cartella e traduce gli errori
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        /// <summary>Riga del manifesto: «&lt;sha256 esadecimale&gt;  cctv-templates.json».</summary>
        public static string? ManifestHash(string manifest)
        {
            foreach (var line in (manifest ?? "").Split('\n'))
            {
                var p = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (p.Length >= 1 && Regex.IsMatch(p[0], "^[0-9a-fA-F]{64}$") && (p.Length == 1 || p[1].TrimStart('*') == FileName)) return p[0].ToLowerInvariant();
            }
            return null;
        }

        public static string Sha256Hex(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

        /// <summary>Scarica database e manifesto (&lt;url&gt;.sha256), controlla impronta, schema e versione. In ogni errore la copia attuale resta com'è.</summary>
        public async Task<(CctvDbUpdateOutcome outcome, string message)> UpdateAsync(Func<string, CancellationToken, Task<(int status, byte[] body)>> get, CancellationToken ct = default)
        {
            if (!IsAllowedUrl(Url)) return (CctvDbUpdateOutcome.NetworkError, "Indirizzo di aggiornamento non valido (serve https). Database invariato.");
            (int status, byte[] body) j, m;
            try { j = await get(Url, ct); m = await get(Url + ".sha256", ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return (CctvDbUpdateOutcome.NetworkError, "Rete non raggiungibile o server non disponibile (" + ex.Message + "). Database invariato."); }
            if (j.status != 200) return (CctvDbUpdateOutcome.NetworkError, $"Il server ha risposto {j.status} per il database. Database invariato.");
            if (m.status != 200) return (CctvDbUpdateOutcome.ManifestError, $"Manifesto sha256 non disponibile (risposta {m.status}). Database invariato.");
            var hash = ManifestHash(Encoding.UTF8.GetString(m.body));
            if (hash == null) return (CctvDbUpdateOutcome.ManifestError, "Manifesto sha256 non leggibile. Database invariato.");
            if (Sha256Hex(j.body) != hash) return (CctvDbUpdateOutcome.HashMismatch, "L'impronta sha256 del file scaricato non corrisponde al manifesto: file scartato, database invariato.");
            var db = CctvTemplateDb.Parse(Encoding.UTF8.GetString(j.body), out var errs);
            if (db == null) return (CctvDbUpdateOutcome.SchemaError, "Il file scaricato non supera il controllo dello schema (" + string.Join("; ", errs.Take(3)) + "). Database invariato.");
            var cmp = CctvTemplateDb.CompareVersion(db.DbVersion, Official.DbVersion);
            if (cmp == 0) return (CctvDbUpdateOutcome.AlreadyCurrent, $"Database già aggiornato (versione {Official.DbVersion} del {Official.Date}).");
            if (cmp < 0) return (CctvDbUpdateOutcome.Older, $"Il server ha una versione più vecchia ({db.DbVersion}) di quella in uso ({Official.DbVersion}): ignorata.");
            try { AtomicWrite(OfficialPath, j.body); }
            catch (Exception ex) { return (CctvDbUpdateOutcome.NetworkError, "Impossibile salvare il database nella cartella dati: " + ex.Message); }
            var old = Official.DbVersion; Reload();
            return (CctvDbUpdateOutcome.Updated, $"Database telecamere aggiornato da {old} a {Official.DbVersion} ({Official.Date}). I modelli personali sono rimasti invariati.");
        }

        /// <summary>Scaricamento reale via HTTPS (al massimo 2 MB).</summary>
        public static async Task<(int, byte[])> HttpGet(string url, CancellationToken ct)
        {
            using var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("iSINAPSi-networKING");
            using var r = await h.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            var len = r.Content.Headers.ContentLength; if (len > 2_000_000) throw new InvalidOperationException("file troppo grande");
            var b = await r.Content.ReadAsByteArrayAsync(ct); if (b.Length > 2_000_000) throw new InvalidOperationException("file troppo grande");
            return ((int)r.StatusCode, b);
        }

        // ------------------------------------------------------------------ modelli del tecnico
        public void SaveUser()
        {
            User.Schema = CctvTemplateDb.SupportedSchema;
            AtomicWrite(UserPath, Encoding.UTF8.GetBytes(User.ToJson(userFile: true)));
            Effective = CctvTemplateDb.Merge(Official, User);
        }

        /// <summary>Generalizza un percorso funzionante (es. channel=3 → channel={ch}) solo quando il numero del canale è riconoscibile.</summary>
        public static string Generalize(string pathAndQuery, int channel)
        {
            var p = pathAndQuery; var c = channel.ToString(CultureInfo.InvariantCulture);
            var r = Regex.Replace(p, @"(?i)(channel=|camera=|line=|/ch|/c)" + c + @"(?=$|[^0-9])", m => m.Groups[1].Value + "{ch}");
            return r;
        }

        /// <summary>Salva nel file del tecnico un percorso trovato funzionante ma assente dal database. false = già presente.</summary>
        public bool Learn(string vendorId, string vendorName, string pathAndQuery, int channel, string model, bool sub = false, string scheme = "rtsp", int port = 0)
        {
            var path = Generalize(pathAndQuery, channel);
            if (!path.StartsWith("/")) return false;
            path = Regex.Replace(path, @"\{(?!ch\}|ch0\}|ch2\}|ch3\}|user\}|pass\}|token\})", "%7B");
            vendorId = Regex.IsMatch(vendorId ?? "", "^[a-z0-9][a-z0-9-]{0,40}$") ? vendorId! : "sconosciuto";
            var eff = Effective.Vendor(vendorId);
            if (eff != null && eff.Templates.Any(t => t.Main == path || t.Sub == path)) return false;
            var uv = User.Vendor(vendorId);
            if (uv == null) { uv = new CctvVendor { Id = vendorId, Name = vendorName.Length > 0 ? vendorName : vendorId, RtspPort = port > 0 ? port : eff?.RtspPort ?? 554 }; User.Vendors.Add(uv); }
            if (uv.Templates.Any(t => t.Main == path || t.Sub == path)) return false;
            uv.Templates.Insert(0, new CctvTemplate { Id = "appreso-" + DateTime.Now.ToString("yyyyMMddHHmmss") + "-" + uv.Templates.Count, Models = model, Main = path, Notes = sub ? "trovato come flusso secondario" : "", Scheme = scheme, Origin = "appreso", Learned = DateTime.Now.ToString("yyyy-MM-dd") });
            SaveUser();
            return true;
        }

        /// <summary>Frammento JSON da proporre al database pubblico: solo marche e percorsi, niente IP, nomi o credenziali.</summary>
        public string ContributionSnippet()
        {
            var c = new CctvTemplateDb { Schema = CctvTemplateDb.SupportedSchema, Name = "contributo al database modelli RTSP", Notes = "generato da iSINAPSi | networKING il " + DateTime.Now.ToString("yyyy-MM-dd") + "; percorsi verificati sul campo" };
            foreach (var v in User.Vendors)
            {
                var ts = v.Templates.Where(t => t.Origin == "appreso" || t.Origin == "utente").Select(t => new CctvTemplate { Id = t.Id, Models = t.Models, Main = t.Main, Sub = t.Sub, Notes = t.Notes, Scheme = t.Scheme, Port = t.Port, Origin = t.Origin, Learned = t.Learned }).ToList();
                if (ts.Count > 0) c.Vendors.Add(new CctvVendor { Id = v.Id, Name = v.Name, RtspPort = v.RtspPort, Aliases = v.Aliases.ToList(), Templates = ts });
            }
            c.Recorders.AddRange(User.Recorders);
            return c.ToJson(userFile: true);
        }
    }
}
