// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net.Cctv
{
    /// <summary>Motore TVCC: ricerca, riconoscimento, indirizzi dei canali, verifica, password di fabbrica, istantanee. Ogni chiamata
    /// di rete è sostituibile nei test; tutti i messaggi sono in italiano semplice.</summary>
    public sealed class CctvEngine
    {
        public static readonly int[] CameraPorts = { 554, 8554, 80, 443, 8000, 8899, 37777, 9010 };
        public CctvTemplateStore Store { get; }
        public CctvTemplateDb Db => Store.Effective;
        public int ConnectTimeoutMs = 600, ParallelScan = 96, ParallelVerify = 4;
        public Func<string, CctvCredentials?, CancellationToken, Task<RtspCheck>> Describe = (u, c, ct) => RtspClient.DescribeAsync(u, c, ct);
        public Func<string, int, CancellationToken, Task<bool>> TcpOpen = TcpOpenAsync;
        public Func<string, int, CancellationToken, Task<string>> Banner = HttpBannerAsync;
        public Func<string, CctvCredentials?, Onvif.Client> OnvifFactory = (x, c) => new Onvif.Client(x, c);
        public Func<string, CctvCredentials?, CancellationToken, Task<byte[]?>> HttpGetBytes = async (u, c, ct) => { var r = await CctvHttp.SendAsync("GET", u, null, "", c, ct); return r.Status == 200 ? r.Body : null; };

        public CctvEngine(CctvTemplateStore store) { Store = store; }

        public static async Task<bool> TcpOpenAsync(string ip, int port, CancellationToken ct)
        {
            // 16.16: timeout tramite token (prima WaitAsync abbandonava il ConnectAsync: migliaia di task non osservati, blocco dopo ~1 minuto)
            return await ProbeUtil.TcpAsync(ip, port, 600, ct).ConfigureAwait(false) == TcpProbeResult.Open;
        }

        /// <summary>Server, realm e titolo della pagina web (solo lettura, nessun accesso).</summary>
        public static async Task<string> HttpBannerAsync(string ip, int port, CancellationToken ct)
        {
            try
            {
                var r = await CctvHttp.SendAsync("GET", (port == 443 ? "https://" : "http://") + ip + ":" + port + "/", null, "", null, ct, 64 * 1024);
                var parts = new List<string>();
                if (r.Get("Server").Length > 0) parts.Add("server: " + r.Get("Server"));
                foreach (var a in r.All("WWW-Authenticate")) { var m = Regex.Match(a, "realm=\"([^\"]*)\""); if (m.Success) parts.Add("realm: " + m.Groups[1].Value); }
                var t = Regex.Match(r.BodyText, "<title>([^<]{1,120})</title>", RegexOptions.IgnoreCase); if (t.Success) parts.Add("titolo: " + t.Groups[1].Value.Trim());
                return string.Join(" · ", parts);
            }
            catch { return ""; }
        }

        // ---------------------------------------------------------------- 1. ricerca
        public async Task<List<CctvDevice>> DiscoverAsync(IEnumerable<string> ips, IEnumerable<IPAddress> local, Func<string, string>? macOf, Func<string, string>? ouiOf,
            Func<IEnumerable<IPAddress>, int, CancellationToken, Task<List<OnvifProbeMatch>>>? wsd, IProgress<(double pct, string msg)>? progress, CancellationToken ct)
        {
            wsd ??= (l, ms, c) => Onvif.DiscoverAsync(l, ms, c);
            var list = ips.Distinct().ToList();
            progress?.Report((2, "cerco le telecamere ONVIF (WS-Discovery)…"));
            var wsdTask = wsd(local, 3000, ct);
            var open = new Dictionary<string, List<int>>(); var sem = new SemaphoreSlim(ParallelScan); int done = 0, total = list.Count * CameraPorts.Length;
            var jobs = list.SelectMany(ip => CameraPorts.Select(port => (ip, port))).Select(async x =>
            {
                await sem.WaitAsync(ct);
                try { if (await TcpOpen(x.ip, x.port, ct)) lock (open) { if (!open.TryGetValue(x.ip, out var l)) open[x.ip] = l = new List<int>(); l.Add(x.port); } }
                finally { sem.Release(); var d = Interlocked.Increment(ref done); if (d % 50 == 0) progress?.Report((5 + 80.0 * d / Math.Max(1, total), $"controllo delle porte: {d}/{total}")); }
            }).ToList();
            await Task.WhenAll(jobs);
            var matches = await wsdTask;
            var devices = new Dictionary<string, CctvDevice>();
            foreach (var m in matches.Where(m => m.Ip.Length > 0))
            {
                var d = Get(devices, m.Ip); d.OnvifXAddr = m.XAddrs.FirstOrDefault(x => x.Contains(m.Ip)) ?? m.XAddrs.FirstOrDefault() ?? "";
                d.IsRecorder |= m.IsRecorder;
                var name = m.ScopeValue("name"); var hw = m.ScopeValue("hardware"); var mfr = m.ScopeValue("manufacturer");
                if (hw.Length > 0) d.Model = hw; if (name.Length > 0) d.Name = name;
                d.Evidence.Add("ONVIF: " + string.Join(" ", new[] { mfr, name, hw }.Where(x => x.Length > 0)));
            }
            // 16.15: anche gli indirizzi senza porte aperte, se il MAC appartiene a un produttore di telecamere (es. EZVIZ con RTSP spento)
            foreach (var ip in list.Where(ip => !open.ContainsKey(ip)))
            {
                var mac = macOf != null ? macOf(ip) : "";
                var oui = ouiOf != null && mac.Length > 0 ? ouiOf(mac) : "";
                var (brand, dedicated) = CameraOui.Match(oui);
                if (brand.Length == 0 || !dedicated || devices.ContainsKey(ip)) continue;
                var d = Get(devices, ip); d.Mac = mac; d.Evidence.Add("produttore scheda (MAC): " + oui); d.MacOnlyCamera = true;
            }
            foreach (var (ip, ports) in open)
            {
                ports.Sort();
                bool camPort = ports.Any(p => p == 554 || p == 8554 || p == 37777 || p == 8000 || p == 8899);
                string banner = "";
                if (ports.Contains(80)) banner = await Banner(ip, 80, ct); else if (ports.Contains(443)) banner = await Banner(ip, 443, ct);
                var oui = ouiOf != null && macOf != null ? ouiOf(macOf(ip)) : "";
                var ev = new List<string> { banner, oui };
                var (camBrand, camDedicated) = CameraOui.Match(oui);
                bool vendorHit = Db.MatchVendor(ev) != null || camBrand.Length > 0;
                if (!camPort && !devices.ContainsKey(ip) && !vendorHit) continue;     // solo web e nessun indizio: non è una telecamera
                var d = Get(devices, ip); d.OpenPorts.AddRange(ports.Where(p => !d.OpenPorts.Contains(p)));
                if (banner.Length > 0) d.Evidence.Add("web: " + banner);
                if (oui.Length > 0) d.Evidence.Add("produttore scheda (MAC): " + oui);
                if (macOf != null) d.Mac = macOf(ip);
                if (ports.Contains(8554) && !ports.Contains(554)) d.RtspPort = 8554;
                if (ports.Contains(37777)) d.Evidence.Add("porta 37777 (servizio Dahua)");
                if (ports.Contains(8000)) d.Evidence.Add("porta 8000 (SDK Hikvision o simili)");
            }
            foreach (var d in devices.Values)
            {
                d.OnvifActive = d.OnvifXAddr.Length > 0 || d.Evidence.Any(e => e.StartsWith("ONVIF", StringComparison.Ordinal));
                foreach (var p in new[] { 554, 8554 }.Where(p => d.OpenPorts.Contains(p)))
                {
                    var (rtsp, server) = await RtspProbe(d.Ip, p, ct);
                    if (rtsp) { d.RtspActive = true; d.RtspPort = p; d.RtspServer = server; if (server.Length > 0) d.Evidence.Add("rtsp: " + server); break; }
                }
                d.HttpActive = d.OpenPorts.Contains(80) || d.OpenPorts.Contains(443);
                d.Confirmed = d.OnvifActive || d.RtspActive;
                Fingerprint(d);
            }
            progress?.Report((100, $"{devices.Count} apparati video trovati"));
            return devices.Values.OrderBy(d => IpKey(d.Ip)).ToList();
        }

        static CctvDevice Get(Dictionary<string, CctvDevice> d, string ip) { if (!d.TryGetValue(ip, out var x)) d[ip] = x = new CctvDevice { Ip = ip }; return x; }
        public static long IpKey(string ip) => IPAddress.TryParse(ip, out var a) && a.AddressFamily == AddressFamily.InterNetwork ? a.GetAddressBytes().Aggregate(0L, (s, b) => s * 256 + b) : long.MaxValue;

        /// <summary>Prova RTSP OPTIONS (sostituibile nei test).</summary>
        public Func<string, int, CancellationToken, Task<(bool rtsp, string server)>> RtspProbe = RtspClient.OptionsAsync;

        /// <summary>16.15: indizi forti per la marca. Le sole porte aperte (8000, 37777, 80, 443) non bastano.</summary>
        public static bool StrongEvidence(string e) =>
            e.StartsWith("ONVIF", StringComparison.Ordinal) || e.StartsWith("web", StringComparison.Ordinal) || e.StartsWith("produttore scheda (MAC)", StringComparison.Ordinal)
            || e.StartsWith("rtsp:", StringComparison.Ordinal);

        /// <summary>Marca solo con prove forti: ONVIF, banner o realm web della telecamera, produttore della scheda (MAC), intestazione Server RTSP. Altrimenti «sconosciuto».</summary>
        public void Fingerprint(CctvDevice d)
        {
            var v = Db.MatchVendor(d.Evidence.Where(StrongEvidence).Append(d.Model));
            if (v != null) { d.VendorId = v.Id; d.Vendor = v.Name; if (!d.OpenPorts.Contains(554) && !d.OpenPorts.Contains(8554) && v.RtspPort != 554) d.RtspPort = v.RtspPort; }
            if (Regex.IsMatch(d.Model + " " + d.Name, @"(?i)\b(nvr|dvr|xvr|ds-7\d|ds-9\d|nvr\d)")) d.IsRecorder = true;
        }

        // ---------------------------------------------------------------- 2. indirizzi dei canali
        /// <summary>Ricava i canali: prima ONVIF (GetProfiles + GetStreamUri), poi i modelli della marca verificati con DESCRIBE.
        /// Ferma i tentativi al primo «password errata» per non bloccare l'account.</summary>
        public async Task<string> ResolveAsync(CctvDevice d, CctvCredentials? cred, IProgress<string>? log, CancellationToken ct)
        {
            d.Channels.Clear();
            string onvifNote = "";
            var xaddr = d.OnvifXAddr.Length > 0 ? d.OnvifXAddr : d.OpenPorts.Contains(80) ? $"http://{d.Ip}/onvif/device_service" : d.OpenPorts.Contains(8899) ? $"http://{d.Ip}:8899/onvif/device_service" : "";
            if (xaddr.Length > 0)
            {
                try
                {
                    log?.Report($"{d.Ip}: chiedo gli indirizzi alla telecamera (ONVIF)…");
                    var c = OnvifFactory(xaddr, cred);
                    await c.SyncClockAsync(ct);
                    try { var info = await c.DeviceInfoAsync(ct); if (info.Manufacturer.Length > 0) { d.Evidence.Add("ONVIF GetDeviceInformation: " + info.Manufacturer + " " + info.Model); } if (info.Model.Length > 0) d.Model = info.Model; d.Firmware = info.Firmware; d.Serial = info.Serial; d.HardwareId = info.HardwareId; Fingerprint(d); }
                    catch (OnvifException ex) when (!ex.NotAuthorized) { }
                    var profiles = await c.ProfilesAsync(ct);
                    foreach (var (n, main, sub) in Onvif.GroupChannels(profiles))
                    {
                        var ch = new CctvChannel { Number = n, Name = main.Name };
                        ch.Main = await StreamFromProfile(c, main, "main", ct);
                        if (sub != null) ch.Sub = await StreamFromProfile(c, sub, "sub", ct);
                        try { ch.SnapshotUri = await c.SnapshotUriAsync(main.Token, ct); } catch (OnvifException) { }
                        if (ch.Main != null) d.Channels.Add(ch);
                    }
                    d.OnvifXAddr = xaddr;
                    if (d.Channels.Count > 0) onvifNote = $"ONVIF: {d.Channels.Count} canali";
                }
                catch (OnvifException ex) when (ex.NotAuthorized) { return Fail(d, "password errata: la telecamera ha rifiutato utente e password (ONVIF). Nessun altro tentativo, per non bloccare l'account."); }
                catch (Exception ex) when (ex is OnvifException || ex is SocketException || ex is System.IO.IOException || ex is OperationCanceledException && !ct.IsCancellationRequested || ex is ArgumentException)
                { onvifNote = "ONVIF non disponibile (" + ex.Message + "): provo i percorsi noti della marca"; log?.Report(d.Ip + ": " + onvifNote); }
            }
            if (d.Channels.Count > 0)
            {
                await VerifyAllAsync(d, cred, log, ct);
                LearnUnknownPaths(d);
                return Summary(d, onvifNote);
            }
            return await ResolveByTemplatesAsync(d, cred, log, ct, onvifNote);
        }

        static string Fail(CctvDevice d, string msg) { d.Notes = msg; return msg; }

        async Task<CctvStream?> StreamFromProfile(Onvif.Client c, OnvifProfile p, string kind, CancellationToken ct)
        {
            string uri; try { uri = await c.StreamUriAsync(p.Token, ct); } catch (OnvifException ex) when (!ex.NotAuthorized) { return null; }
            if (uri.Length == 0) return null;
            return new CctvStream { Kind = kind, Url = CctvUrl.Strip(uri), Codec = p.Encoding, Width = p.Width, Height = p.Height, Fps = p.Fps, BitrateKbps = p.BitrateKbps, Source = "onvif", ProfileToken = p.Token };
        }

        /// <summary>Ripiego con i modelli: marca riconosciuta, altrimenti modelli generici e delle marche più comuni (massimo 12 tentativi).</summary>
        async Task<string> ResolveByTemplatesAsync(CctvDevice d, CctvCredentials? cred, IProgress<string>? log, CancellationToken ct, string prefix)
        {
            var cands = new List<(CctvVendor v, CctvTemplate t)>();
            var vendor = Db.Vendor(d.VendorId);
            if (vendor != null) cands.AddRange(vendor.Templates.Where(t => !t.Manual).Select(t => (vendor, t)));
            if (vendor == null)
                foreach (var id in new[] { "onvif-generico", "hikvision", "dahua", "reolink", "uniview", "tplink-tapo", "axis" })
                    if (Db.Vendor(id) is { } gv) cands.AddRange(gv.Templates.Where(t => !t.Manual).Select(t => (gv, t)));
            cands = cands.Take(12).ToList();
            int port = d.OpenPorts.Contains(554) ? 554 : d.OpenPorts.Contains(8554) ? 8554 : d.RtspPort;
            RtspCheck? last = null;
            foreach (var (v, t) in cands)
            {
                var url = CctvUrl.Build(t.Scheme, d.Ip, t.Port > 0 ? t.Port : port, CctvTemplateDb.Expand(t.Main, 1));
                var r = await Describe(CctvUrl.Apply(url, cred), cred, ct); last = r;
                if (r.Kind == "porta-chiusa" || r.Kind == "timeout") return Fail(d, (prefix.Length > 0 ? prefix + ". " : "") + r.Message + ": niente flusso video su questa porta.");
                if (r.Kind == "password") return Fail(d, (prefix.Length > 0 ? prefix + ". " : "") + r.Message + ". Nessun altro tentativo, per non bloccare l'account.");
                if (!r.Ok) { log?.Report($"{d.Ip}: percorso non trovato ({v.Name}, {t.Id}): provo le alternative…"); continue; }
                if (vendor == null && v.Id != "onvif-generico") { d.VendorId = v.Id; d.Vendor = v.Name + " (dedotto dal percorso)"; }
                var ch = new CctvChannel { Number = 1 };
                ch.Main = Fill(new CctvStream { Kind = "main", Url = url, Source = "modello", Verified = true, VerifyNote = r.Message }, r);
                if (t.Sub.Length > 0)
                {
                    var su = CctvUrl.Build(t.Scheme, d.Ip, t.Port > 0 ? t.Port : port, CctvTemplateDb.Expand(t.Sub, 1));
                    var rs = await Describe(CctvUrl.Apply(su, cred), cred, ct);
                    ch.Sub = Fill(new CctvStream { Kind = "sub", Url = su, Source = "modello", Verified = rs.Ok, VerifyNote = rs.Message }, rs);
                }
                d.Channels.Add(ch);
                return Summary(d, prefix.Length > 0 ? prefix : "trovato con i percorsi noti della marca");
            }
            return Fail(d, (prefix.Length > 0 ? prefix + ". " : "") + (last == null ? "nessun percorso noto per questa marca" : "nessun percorso noto ha funzionato") + ": usare il «Costruttore di indirizzi» o il manuale dell'apparato.");
        }

        static CctvStream Fill(CctvStream s, RtspCheck r)
        {
            if (r.Video != null)
            {
                if (r.Video.Codec.Length > 0) s.Codec = r.Video.Codec;
                if (r.Video.Width > 0) { s.Width = r.Video.Width; s.Height = r.Video.Height; }
                if (r.Video.Fps > 0) s.Fps = r.Video.Fps;
                if (r.Video.BitrateKbps > 0 && s.BitrateKbps == 0) s.BitrateKbps = r.Video.BitrateKbps;
            }
            return s;
        }

        /// <summary>Verifica in parallelo (al massimo <see cref="ParallelVerify"/> collegamenti per volta, i registratori limitano le sessioni).</summary>
        public async Task VerifyAllAsync(CctvDevice d, CctvCredentials? cred, IProgress<string>? log, CancellationToken ct)
        {
            var sem = new SemaphoreSlim(ParallelVerify); bool passwordFail = false;
            var jobs = d.Channels.SelectMany(c => c.Streams()).Select(async s =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    if (Volatile.Read(ref passwordFail)) { s.Verified = false; s.VerifyNote = "non provato: password errata su un altro canale"; return; }
                    var r = await Describe(CctvUrl.Apply(s.Url, cred), cred, ct);
                    s.Verified = r.Ok; s.VerifyNote = r.Message; Fill(s, r);
                    if (r.Kind == "password") Volatile.Write(ref passwordFail, true);
                }
                finally { sem.Release(); }
            }).ToList();
            await Task.WhenAll(jobs);
            log?.Report($"{d.Ip}: {d.Channels.SelectMany(c => c.Streams()).Count(s => s.Verified == true)} flussi verificati");
        }

        static string Summary(CctvDevice d, string prefix)
        {
            var all = d.Channels.SelectMany(c => c.Streams()).ToList();
            var ok = all.Count(s => s.Verified == true);
            var bad = all.Where(s => s.Verified == false).Select(s => s.VerifyNote).Distinct().ToList();
            var msg = $"{prefix}. Canali: {d.Channels.Count}, flussi verificati: {ok} su {all.Count}" + (bad.Count > 0 ? " (" + string.Join("; ", bad.Take(2)) + ")" : "") + ".";
            d.Notes = msg; return msg;
        }

        /// <summary>Percorso funzionante restituito da ONVIF ma assente dal database: salvato nei modelli del tecnico.</summary>
        public int LearnUnknownPaths(CctvDevice d)
        {
            int n = 0;
            foreach (var ch in d.Channels)
                foreach (var s in ch.Streams().Where(s => s.Verified == true && s.Source == "onvif"))
                {
                    if (!CctvUrl.TryParse(s.Url, out var scheme, out _, out var port, out var pq)) continue;
                    var known = Db.Vendors.Where(v => d.VendorId.Length == 0 || v.Id == d.VendorId).SelectMany(v => v.Templates).Any(t => Matches(t.Main, pq, ch.Number) || Matches(t.Sub, pq, ch.Number));
                    if (!known && Store.Learn(d.VendorId.Length > 0 ? d.VendorId : "sconosciuto", d.Vendor.Length > 0 ? d.Vendor : "Marca non riconosciuta", pq, ch.Number, d.Model, s.Kind == "sub", scheme, port)) n++;
                }
            return n;
        }

        /// <summary>Il percorso restituito da ONVIF corrisponde al modello? Parametri aggiunti dall'apparato (es. ?transportmode=unicast) ignorati se il modello non ha «?».</summary>
        public static bool Matches(string template, string pq, int ch)
        {
            if (template.Length == 0) return false;
            var exp = CctvTemplateDb.Expand(template, ch);
            if (string.Equals(exp, pq, StringComparison.OrdinalIgnoreCase)) return true;
            return !exp.Contains('?') && string.Equals(exp, pq.Split('?')[0], StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- registratori
        /// <summary>Genera tutti i canali di un NVR/DVR da una regola di numerazione.</summary>
        public static List<CctvChannel> RecorderChannels(string ip, int port, CctvRecorder rec, int from, int to)
        {
            var list = new List<CctvChannel>();
            from = Math.Max(1, from); to = Math.Min(Math.Max(from, to), rec.MaxChannels);
            for (int n = from; n <= to; n++)
            {
                var ch = new CctvChannel { Number = n, Name = "Canale " + n };
                ch.Main = new CctvStream { Kind = "main", Url = CctvUrl.Build("rtsp", ip, port, CctvTemplateDb.Expand(rec.Main, n)), Source = "registratore" };
                if (rec.Sub.Length > 0) ch.Sub = new CctvStream { Kind = "sub", Url = CctvUrl.Build("rtsp", ip, port, CctvTemplateDb.Expand(rec.Sub, n)), Source = "registratore" };
                list.Add(ch);
            }
            return list;
        }

        // ---------------------------------------------------------------- 3. password di fabbrica (solo avviso)
        /// <summary>Prova al massimo 3 combinazioni di fabbrica della marca, solo dopo la conferma del tecnico che gli apparati sono del cliente.
        /// Si ferma al primo successo o a un segnale di blocco. Non salva e non mostra la password.</summary>
        public async Task<string> DefaultCredCheckAsync(CctvDevice d, bool confirmedCustomerOwned, CancellationToken ct)
        {
            if (!confirmedCustomerOwned) return "controllo non eseguito: manca la conferma che gli apparati sono del cliente";
            var v = Db.Vendor(d.VendorId);
            if (v == null || v.Defaults.Count == 0) return "nessuna password di fabbrica nota per questa marca";
            var url = d.Channels.FirstOrDefault()?.Main?.Url;
            if (url == null) { var t = v.Templates.FirstOrDefault(x => !x.Manual); if (t == null) return "nessun percorso per il controllo"; url = CctvUrl.Build(t.Scheme, d.Ip, t.Port > 0 ? t.Port : d.RtspPort, CctvTemplateDb.Expand(t.Main, 1)); }
            int tried = 0;
            foreach (var (user, pass) in v.Defaults.Take(3))
            {
                tried++;
                var c = new CctvCredentials(user, pass);
                var r = await Describe(CctvUrl.Apply(url, c), c, ct);
                if (r.Ok) { d.DefaultCredWarning = $"ATTENZIONE: l'apparato accetta ancora la password di fabbrica per l'utente «{user}». Va cambiata subito."; return d.DefaultCredWarning; }
                if (r.Kind == "percorso") return "controllo non concluso: percorso del flusso non valido";
                if (r.Status == 403 || r.Status == 423 || r.Status == 503 || r.Kind == "porta-chiusa" || r.Kind == "timeout") return $"controllo interrotto dopo {tried} tentativi (possibile blocco temporaneo dell'apparato)";
                await Task.Delay(400, ct);
            }
            d.DefaultCredWarning = "";
            return $"password di fabbrica non accettata ({tried} tentativi): bene";
        }

        // ---------------------------------------------------------------- 4. istantanea
        /// <summary>JPEG dal GetSnapshotUri ONVIF o dal percorso della marca. null se non disponibile.</summary>
        public async Task<(byte[]? jpeg, string message)> SnapshotAsync(CctvDevice d, CctvChannel ch, CctvCredentials? cred, CancellationToken ct)
        {
            var urls = new List<string>();
            if (ch.SnapshotUri.Length > 0) urls.Add(CctvUrl.Strip(ch.SnapshotUri));
            var v = Db.Vendor(d.VendorId);
            if (v != null && v.Snapshot.Length > 0) urls.Add($"http://{d.Ip}{(d.HttpPort != 80 ? ":" + d.HttpPort : "")}" + CctvTemplateDb.Expand(v.Snapshot, ch.Number));
            if (urls.Count == 0) return (null, "istantanea non disponibile: l'apparato non la offre via ONVIF e la marca non ha un percorso noto");
            foreach (var u in urls.Distinct())
            {
                try
                {
                    var b = await HttpGetBytes(u, cred, ct);
                    if (b != null && b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8) return (b, "istantanea letta");
                }
                catch (Exception ex) when (ex is SocketException || ex is System.IO.IOException || ex is OperationCanceledException && !ct.IsCancellationRequested || ex is ArgumentException) { }
            }
            return (null, "istantanea non riuscita (password errata o funzione disattivata)");
        }
    }
}
