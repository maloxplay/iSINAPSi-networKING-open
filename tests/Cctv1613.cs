// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ISinapsiNetworking.Net.Cctv;

/// <summary>16.13: sezione TVCC (modelli RTSP, database aggiornabile, SDP, ONVIF, Digest, generatori, registratori, rapporto).</summary>
static class Cctv1613
{
    static int ok, fail;
    static void True(bool c, string what) { if (c) ok++; else { fail++; Console.WriteLine("FAIL tvcc " + what); } }
    static void Eq<T>(T exp, T act, string what) { if (Equals(exp, act)) ok++; else { fail++; Console.WriteLine($"FAIL tvcc {what}: atteso [{exp}] ottenuto [{act}]"); } }

    public static string? FindRoot() { var d = new DirectoryInfo(AppContext.BaseDirectory); while (d != null) { if (File.Exists(Path.Combine(d.FullName, "data", "cctv-templates.json"))) return d.FullName; d = d.Parent; } return null; }

    // Risposte ONVIF nel formato di quelle reali (struttura e namespace come da WSDL ONVIF ver10), valori di esempio.
    const string XmlDevInfo = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><env:Envelope xmlns:env=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:tds=\"http://www.onvif.org/ver10/device/wsdl\"><env:Body><tds:GetDeviceInformationResponse><tds:Manufacturer>HIKVISION</tds:Manufacturer><tds:Model>DS-2CD2143G2-I</tds:Model><tds:FirmwareVersion>V5.7.3 build 220112</tds:FirmwareVersion><tds:SerialNumber>DS-2CD2143G2-I20220101AAWRG00000000</tds:SerialNumber><tds:HardwareId>88</tds:HardwareId></tds:GetDeviceInformationResponse></env:Body></env:Envelope>";
    const string XmlCaps = "<env:Envelope xmlns:env=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:tds=\"http://www.onvif.org/ver10/device/wsdl\" xmlns:tt=\"http://www.onvif.org/ver10/schema\"><env:Body><tds:GetCapabilitiesResponse><tds:Capabilities><tt:Device><tt:XAddr>http://192.0.2.10/onvif/device_service</tt:XAddr></tt:Device><tt:Media><tt:XAddr>http://192.0.2.10/onvif/Media</tt:XAddr></tt:Media></tds:Capabilities></tds:GetCapabilitiesResponse></env:Body></env:Envelope>";
    const string XmlProfiles = "<env:Envelope xmlns:env=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:trt=\"http://www.onvif.org/ver10/media/wsdl\" xmlns:tt=\"http://www.onvif.org/ver10/schema\"><env:Body><trt:GetProfilesResponse>" +
        "<trt:Profiles fixed=\"true\" token=\"Profile_1\"><tt:Name>mainStream</tt:Name><tt:VideoSourceConfiguration token=\"VideoSourceToken\"><tt:Name>VideoSourceConfig</tt:Name><tt:SourceToken>VideoSource_1</tt:SourceToken></tt:VideoSourceConfiguration><tt:VideoEncoderConfiguration token=\"VideoEncoderToken_1\"><tt:Name>VideoEncoder_1</tt:Name><tt:Encoding>H264</tt:Encoding><tt:Resolution><tt:Width>2560</tt:Width><tt:Height>1440</tt:Height></tt:Resolution><tt:RateControl><tt:FrameRateLimit>25</tt:FrameRateLimit><tt:EncodingInterval>1</tt:EncodingInterval><tt:BitrateLimit>4096</tt:BitrateLimit></tt:RateControl></tt:VideoEncoderConfiguration></trt:Profiles>" +
        "<trt:Profiles fixed=\"true\" token=\"Profile_2\"><tt:Name>subStream</tt:Name><tt:VideoSourceConfiguration token=\"VideoSourceToken\"><tt:SourceToken>VideoSource_1</tt:SourceToken></tt:VideoSourceConfiguration><tt:VideoEncoderConfiguration token=\"VideoEncoderToken_2\"><tt:Encoding>H264</tt:Encoding><tt:Resolution><tt:Width>640</tt:Width><tt:Height>360</tt:Height></tt:Resolution><tt:RateControl><tt:FrameRateLimit>12.5</tt:FrameRateLimit><tt:BitrateLimit>512</tt:BitrateLimit></tt:RateControl></tt:VideoEncoderConfiguration></trt:Profiles>" +
        "</trt:GetProfilesResponse></env:Body></env:Envelope>";
    static string XmlUri(string u) => "<env:Envelope xmlns:env=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:trt=\"http://www.onvif.org/ver10/media/wsdl\" xmlns:tt=\"http://www.onvif.org/ver10/schema\"><env:Body><trt:GetStreamUriResponse><trt:MediaUri><tt:Uri>" + u + "</tt:Uri><tt:InvalidAfterConnect>false</tt:InvalidAfterConnect><tt:Timeout>PT60S</tt:Timeout></trt:MediaUri></trt:GetStreamUriResponse></env:Body></env:Envelope>";
    const string XmlFault = "<env:Envelope xmlns:env=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:ter=\"http://www.onvif.org/ver10/error\"><env:Body><env:Fault><env:Code><env:Value>env:Sender</env:Value><env:Subcode><env:Value>ter:NotAuthorized</env:Value></env:Subcode></env:Code><env:Reason><env:Text xml:lang=\"en\">Sender not Authorized</env:Text></env:Reason></env:Fault></env:Body></env:Envelope>";
    const string XmlProbe = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><env:Envelope xmlns:env=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:wsa=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\" xmlns:dn=\"http://www.onvif.org/ver10/network/wsdl\"><env:Header><wsa:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/ProbeMatches</wsa:Action></env:Header><env:Body><d:ProbeMatches><d:ProbeMatch><wsa:EndpointReference><wsa:Address>urn:uuid:1a2b3c4d-0000-1111-2222-a1b2c3d4e5f6</wsa:Address></wsa:EndpointReference><d:Types>dn:NetworkVideoTransmitter tds:Device</d:Types>" +
        "<d:Scopes>onvif://www.onvif.org/type/video_encoder onvif://www.onvif.org/Profile/Streaming onvif://www.onvif.org/name/HIKVISION%20DS-2CD2143G2-I onvif://www.onvif.org/hardware/DS-2CD2143G2-I onvif://www.onvif.org/location/city/hangzhou</d:Scopes><d:XAddrs>http://192.0.2.10/onvif/device_service http://[fe80::1]/onvif/device_service</d:XAddrs><d:MetadataVersion>10</d:MetadataVersion></d:ProbeMatch></d:ProbeMatches></env:Body></env:Envelope>";
    const string Sdp = "v=0\r\no=- 1 1 IN IP4 192.0.2.10\r\ns=Media Presentation\r\nc=IN IP4 0.0.0.0\r\nb=AS:5050\r\nt=0 0\r\na=control:*\r\nm=video 0 RTP/AVP 96\r\nb=AS:5000\r\na=control:trackID=1\r\na=rtpmap:96 H264/90000\r\na=fmtp:96 profile-level-id=420029; packetization-mode=1; sprop-parameter-sets=Z01AKOygPAET8uAiAAADAAIAAAMAZB4wYyw=,aO48gA==\r\na=framerate:25.000\r\nm=audio 0 RTP/AVP 8\r\na=control:trackID=2\r\na=rtpmap:8 PCMA/8000\r\n";

    public static (int, int) Run()
    {
        ok = 0; fail = 0;
        var root = FindRoot();
        var json = root != null ? File.ReadAllText(Path.Combine(root, "data", "cctv-templates.json")) : "";
        True(json.Length > 0, "data/cctv-templates.json presente");

        // ---- database: convalida
        var db = CctvTemplateDb.Parse(json, out var errs);
        True(db != null && errs.Count == 0, "database ufficiale valido: " + string.Join("; ", errs));
        if (db == null) return (ok, fail);
        foreach (var id in new[] { "hikvision", "dahua", "axis", "reolink", "uniview", "hanwha", "foscam", "tplink-tapo", "ezviz", "amcrest", "ubiquiti", "bosch", "vivotek", "annke", "onvif-generico" })
            True(db.Vendor(id) != null, "marca richiesta presente: " + id);
        True(db.Recorders.Any(r => r.Id == "hikvision-nvr") && db.Recorders.Any(r => r.Id == "dahua-nvr"), "sezione registratori");
        True(CctvTemplateDb.Parse(json.Replace("\"schema\": 1", "\"schema\": 99"), out var e99) == null && e99.Any(e => e.Contains("non supportato")), "schema futuro rifiutato");
        True(CctvTemplateDb.Parse("{\"schema\":1,\"dbVersion\":\"x\",\"date\":\"2026-12-17\",\"vendors\":[]}", out var ev) == null && ev.Count >= 2, "versione e marche obbligatorie");
        True(CctvTemplateDb.Parse("{\"schema\":1,\"dbVersion\":\"1.0\",\"date\":\"2026-12-17\",\"vendors\":[{\"id\":\"x\",\"templates\":[{\"main\":\"/a/{canale}\"}]}]}", out var ep) == null && ep.Any(e => e.Contains("segnaposto")), "segnaposto sconosciuto rifiutato");
        True(CctvTemplateDb.Parse("{\"schema\":1,\"dbVersion\":\"1.0\",\"date\":\"2026-12-17\",\"vendors\":[{\"id\":\"x\",\"templates\":[{\"main\":\"rtsp://host/a\"}]}]}", out _) == null, "percorso non relativo rifiutato");
        True(CctvTemplateDb.Parse("non json", out var ej) == null && ej[0].StartsWith("JSON non valido"), "JSON rotto");
        var round = CctvTemplateDb.Parse(db.ToJson(), out var er);
        True(round != null && round.Vendors.Count == db.Vendors.Count && round.Recorders.Count == db.Recorders.Count && round.DbVersion == db.DbVersion, "scrittura e rilettura: " + string.Join(";", er));

        // manifesto sha256 nel repository coerente con il file
        var man = root != null ? Path.Combine(root, "data", "cctv-templates.json.sha256") : "";
        True(File.Exists(man) && CctvTemplateStore.ManifestHash(File.ReadAllText(man)) == CctvTemplateStore.Sha256Hex(File.ReadAllBytes(Path.Combine(root!, "data", "cctv-templates.json"))), "manifesto sha256 del repository aggiornato");
        Eq("a" + new string('0', 63), CctvTemplateStore.ManifestHash("A" + new string('0', 63) + "  cctv-templates.json\n"), "manifesto: riga sha256sum");
        Eq(null, CctvTemplateStore.ManifestHash("abc  cctv-templates.json"), "manifesto: impronta corta");

        // ---- espansione dei modelli
        var hik = db.Vendor("hikvision")!; var dah = db.Vendor("dahua")!; var reo = db.Vendor("reolink")!;
        Eq("/Streaming/Channels/101", CctvTemplateDb.Expand(hik.Templates[0].Main, 1), "Hikvision canale 1 principale");
        Eq("/Streaming/Channels/1202", CctvTemplateDb.Expand(hik.Templates[0].Sub, 12), "Hikvision canale 12 secondario");
        Eq("/cam/realmonitor?channel=3&subtype=1", CctvTemplateDb.Expand(dah.Templates[0].Sub, 3), "Dahua canale 3 secondario");
        Eq("/h264Preview_07_main", CctvTemplateDb.Expand(reo.Templates[0].Main, 7), "Reolink canale a due cifre");
        Eq("/0/profile2/media.smp", CctvTemplateDb.Expand(db.Vendor("hanwha")!.Templates[1].Main, 1), "Hanwha canale da 0");
        Eq("/user=admin&password=p%40ss&channel=1&stream=0.sdp?real_stream", CctvTemplateDb.Expand(db.Vendor("xiongmai")!.Templates[0].Main, 1, new CctvCredentials("admin", "p@ss")), "credenziali nel percorso codificate");
        Eq("rtsp://192.0.2.10:554/Streaming/Channels/101", db.BuildUrl(hik, hik.Templates[0], "192.0.2.10", 1, false), "URL costruito");
        Eq("rtsp://192.0.2.20:88/videoSub", db.BuildUrl(db.Vendor("foscam")!, db.Vendor("foscam")!.Templates[0], "192.0.2.20", 1, true), "porta della marca");
        Eq("rtsp://ad%40min:p%3Aw%23@192.0.2.10:554/x", CctvUrl.Apply("rtsp://192.0.2.10:554/x", new CctvCredentials("ad@min", "p:w#")), "credenziali codificate nell'host");
        Eq("rtsp://192.0.2.10:554/x", CctvUrl.Strip("rtsp://a:b@192.0.2.10:554/x"), "credenziali tolte");
        Eq("rtsp://192.0.2.10:554/user=UTENTE&password=PASSWORD&channel=1", CctvUrl.Apply("rtsp://192.0.2.10:554/user={user}&password={pass}&channel=1", null), "segnaposto leggibili senza credenziali");

        // ---- riconoscimento marca e ricerca
        Eq("hikvision", db.MatchVendor(new[] { "web: server: App-webs/" })?.Id, "Hikvision dal banner web");
        Eq("dahua", db.MatchVendor(new[] { "produttore scheda (MAC): Zhejiang Dahua Technology Co., Ltd." })?.Id, "Dahua dall'OUI");
        Eq("tplink-vigi", db.MatchVendor(new[] { "ONVIF: TP-Link VIGI C340" })?.Id, "alias più lungo vince (VIGI su TP-Link)");
        Eq(null, db.MatchVendor(new[] { "web: server: nginx" })?.Id, "nessuna marca da un banner generico");
        True(db.Search("tapo").All(x => x.v.Id == "tplink-tapo") && db.Search("tapo").Count > 0, "ricerca per nome");
        True(db.Search("", "dahua").Count == dah.Templates.Count, "filtro per marca");
        True(db.Search("realmonitor").Select(x => x.v.Id).Distinct().Count() >= 3, "ricerca per percorso su più marche");

        // ---- unione con i modelli del tecnico
        var user = CctvTemplateDb.Parse("{\"schema\":1,\"vendors\":[{\"id\":\"hikvision\",\"name\":\"Hikvision\",\"aliases\":[\"miohik\"],\"templates\":[{\"id\":\"mio\",\"main\":\"/mio/{ch}\"},{\"id\":\"doppio\",\"main\":\"/Streaming/Channels/{ch}01\"}]},{\"id\":\"nuova\",\"name\":\"Marca nuova\",\"templates\":[{\"main\":\"/live/{ch}\"}]}],\"recorders\":[{\"id\":\"dahua-nvr\",\"vendor\":\"dahua\",\"name\":\"mio\",\"main\":\"/x/{ch}\",\"firstChannel\":1,\"maxChannels\":8}]}", out var eu, userFile: true);
        True(user != null, "file utente valido: " + string.Join(";", eu));
        var merged = CctvTemplateDb.Merge(db, user);
        Eq("/mio/{ch}", merged.Vendor("hikvision")!.Templates[0].Main, "modello del tecnico prima di quelli ufficiali");
        Eq(hik.Templates.Count + 1, merged.Vendor("hikvision")!.Templates.Count, "doppione non aggiunto, ufficiali conservati");
        True(merged.Vendor("hikvision")!.Aliases.Contains("miohik") && merged.Vendor("nuova") != null, "alias e marca nuova uniti");
        Eq("mio", merged.Recorders.First(r => r.Id == "dahua-nvr").Name, "registratore del tecnico sostituisce quello ufficiale");
        Eq(hik.Templates.Count, db.Vendor("hikvision")!.Templates.Count, "database ufficiale non modificato dall'unione");

        // ---- archivio: copia aggiornata, ripiego, file utente intatto
        var dir = Path.Combine(Path.GetTempPath(), "tvcc-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, CctvTemplateStore.UserFileName), "{\"schema\":1,\"vendors\":[{\"id\":\"nuova\",\"name\":\"Nuova\",\"templates\":[{\"main\":\"/n/{ch}\"}]}]}");
            var st = new CctvTemplateStore(dir, json);
            Eq("incorporato", st.OfficialSource, "senza copia aggiornata usa l'incorporato");
            True(st.Effective.Vendor("nuova") != null, "file del tecnico unito all'avvio");
            File.WriteAllText(st.OfficialPath, "{ rotto");
            st.Reload();
            True(st.OfficialSource == "incorporato" && st.LoadWarnings.Any(w => w.Contains("non valida")), "copia rovinata: ripiego sull'incorporato");
            var newer = json.Replace("\"dbVersion\": \"" + db.DbVersion + "\"", "\"dbVersion\": \"2099.1.1\"").Replace("\"/stream1\"", "\"/stream1\"");
            var nb = Encoding.UTF8.GetBytes(newer); var good = Encoding.UTF8.GetBytes(CctvTemplateStore.Sha256Hex(nb) + "  cctv-templates.json\n");
            Func<string, CancellationToken, Task<(int, byte[])>> Srv(byte[] j, byte[] m, int sj = 200, int sm = 200) => (u, ct) => Task.FromResult(u.EndsWith(".sha256") ? (sm, m) : (sj, j));
            var userBefore = File.ReadAllText(st.UserPath);
            var r1 = st.UpdateAsync((u, ct) => throw new System.Net.Http.HttpRequestException("rete assente")).GetAwaiter().GetResult();
            True(r1.outcome == CctvDbUpdateOutcome.NetworkError && st.Official.DbVersion == db.DbVersion, "rete assente: database invariato");
            var r2 = st.UpdateAsync(Srv(nb, Encoding.UTF8.GetBytes(new string('0', 64) + "  cctv-templates.json"))).GetAwaiter().GetResult();
            True(r2.outcome == CctvDbUpdateOutcome.HashMismatch && st.Official.DbVersion == db.DbVersion, "impronta errata: scartato");
            var bad = Encoding.UTF8.GetBytes("{\"schema\":1,\"dbVersion\":\"2099.1.2\",\"date\":\"2099-01-01\",\"vendors\":[]}");
            var r3 = st.UpdateAsync(Srv(bad, Encoding.UTF8.GetBytes(CctvTemplateStore.Sha256Hex(bad)))).GetAwaiter().GetResult();
            True(r3.outcome == CctvDbUpdateOutcome.SchemaError && st.Official.DbVersion == db.DbVersion, "schema non valido: scartato");
            var r4 = st.UpdateAsync(Srv(nb, good, 200, 404)).GetAwaiter().GetResult();
            True(r4.outcome == CctvDbUpdateOutcome.ManifestError, "manifesto mancante: scartato");
            var r5 = st.UpdateAsync(Srv(nb, good)).GetAwaiter().GetResult();
            True(r5.outcome == CctvDbUpdateOutcome.Updated && st.Official.DbVersion == "2099.1.1" && st.OfficialSource == "aggiornato", "aggiornamento valido applicato: " + r5.message);
            Eq(userBefore, File.ReadAllText(st.UserPath), "file del tecnico mai sovrascritto dall'aggiornamento");
            True(st.Effective.Vendor("nuova") != null, "modelli del tecnico ancora uniti dopo l'aggiornamento");
            var r6 = st.UpdateAsync(Srv(nb, good)).GetAwaiter().GetResult();
            Eq(CctvDbUpdateOutcome.AlreadyCurrent, r6.outcome, "stessa versione: niente da fare");
            var ob = Encoding.UTF8.GetBytes(json);
            var r7 = st.UpdateAsync(Srv(ob, Encoding.UTF8.GetBytes(CctvTemplateStore.Sha256Hex(ob)))).GetAwaiter().GetResult();
            True(r7.outcome == CctvDbUpdateOutcome.Older && st.Official.DbVersion == "2099.1.1", "versione più vecchia ignorata");
            st.Url = "http://esempio.invalid/x.json";
            Eq(CctvDbUpdateOutcome.NetworkError, st.UpdateAsync(Srv(nb, good)).GetAwaiter().GetResult().outcome, "solo https");
            True(!new CctvTemplateStore(dir, json).CheckAtStartup, "controllo all'avvio spento di base");

            // apprendimento e contributo
            Eq("/cam/realmonitor?channel={ch}&subtype=0", CctvTemplateStore.Generalize("/cam/realmonitor?channel=3&subtype=0", 3), "generalizza il canale");
            Eq("/media/live1", CctvTemplateStore.Generalize("/media/live1", 2), "nessun canale riconoscibile: percorso intatto");
            True(st.Learn("hikvision", "Hikvision", "/nuovo/percorso/1", 1, "DS-TEST"), "percorso sconosciuto salvato");
            True(!st.Learn("hikvision", "Hikvision", "/nuovo/percorso/1", 1, "DS-TEST"), "nessun doppione");
            True(!st.Learn("hikvision", "Hikvision", "/Streaming/Channels/101", 1, "X") || st.Effective.Vendor("hikvision")!.Templates.Count(t => t.Main == "/Streaming/Channels/{ch}01") == 1, "percorso già noto non duplicato");
            var reread = CctvTemplateDb.Parse(File.ReadAllText(st.UserPath), out _, userFile: true);
            True(reread != null && reread.Vendor("hikvision")!.Templates.Any(t => t.Origin == "appreso" && t.Models == "DS-TEST"), "salvato nel file del tecnico con origine «appreso»");
            var snip = st.ContributionSnippet();
            True(snip.Contains("/nuovo/percorso/1") && !snip.Contains("192.") && CctvTemplateDb.Parse(snip, out _, userFile: true) != null, "frammento per contribuire valido e senza IP");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        // ---- Digest e Basic
        var ch = CctvAuthChallenge.Parse("Digest realm=\"testrealm@host.com\", qop=\"auth,auth-int\", nonce=\"dcd98b7102dd2f0e8b11d0f600bfb0c093\", opaque=\"5ccc069c403ebaf9f0171e9517f40e41\"")!;
        var auth = ch.Authorization("GET", "/dir/index.html", new CctvCredentials("Mufasa", "Circle Of Life"), 1, "0a4f113b");
        True(auth.Contains("response=\"6629fae49393a05397450978507c4ef1\"") && auth.Contains("qop=auth, nc=00000001") && auth.Contains("opaque=\"5ccc069c403ebaf9f0171e9517f40e41\""), "Digest RFC 2617 (vettore ufficiale)");
        var noqop = CctvAuthChallenge.Parse("Digest realm=\"IP Camera(12345)\", nonce=\"abc\", stale=\"FALSE\"")!;
        using (var md5 = MD5.Create())
        {
            var exp = CctvAuthChallenge.Hex(md5, CctvAuthChallenge.Hex(md5, "admin:IP Camera(12345):pw") + ":abc:" + CctvAuthChallenge.Hex(md5, "DESCRIBE:rtsp://192.0.2.10:554/Streaming/Channels/101"));
            True(noqop.Authorization("DESCRIBE", "rtsp://192.0.2.10:554/Streaming/Channels/101", new CctvCredentials("admin", "pw")).Contains("response=\"" + exp + "\""), "Digest senza qop (tipico RTSP)");
        }
        Eq("Basic YWRtaW46cGFzc3dvcmQ=", CctvAuthChallenge.Parse("Basic realm=\"x\"")!.Authorization("DESCRIBE", "/", new CctvCredentials("admin", "password")), "Basic");
        Eq("Digest", CctvAuthChallenge.Pick(new[] { "Basic realm=\"a\"", "Digest realm=\"a\", nonce=\"n\"" })!.Scheme, "Digest preferito a Basic");
        var sha = CctvAuthChallenge.Parse("Digest realm=\"r\", nonce=\"n\", algorithm=SHA-256, qop=\"auth\"")!;
        True(sha.Authorization("GET", "/", new CctvCredentials("u", "p"), 1, "c").Contains("algorithm=SHA-256"), "Digest SHA-256");

        // ---- SDP e SPS
        var v = SdpParser.Video(Sdp)!;
        True(v.Codec == "H264" && v.Width == 1920 && v.Height == 1080 && v.Fps == 25 && v.BitrateKbps == 5000, $"SDP H.264 con SPS 1080p (letto {v.Codec} {v.Width}x{v.Height} {v.Fps})");
        True(SdpParser.HasAudio(Sdp) && SdpParser.Parse(Sdp).First(m => m.Type == "audio").Codec == "PCMA", "SDP audio G.711");
        Eq((1280, 720), SdpParser.H264Sps(Convert.FromBase64String("Z/QAH5GbKAoAt2AiAAADAAIAAAMAZB4wYyw=")), "SPS H.264 High 4:4:4 720p");
        Eq((1920, 1080), SdpParser.H265Sps(Convert.FromBase64String("QgEBBAgAAAMAnggAAAMAAHiQAHgQAhyyys0kmV4C3AgIABAAAAMAEAAAAwGQgA==")), "SPS H.265 1080p");
        Eq((1280, 720), SdpParser.H265Sps(Convert.FromBase64String("QgEBAWAAAAMAkAAAAwAAAwBdoAKAgC0WWVmkkyvAWgIAAAMAAgAAAwAyEA==")), "SPS H.265 720p");
        var sdp5 = "m=video 0 RTP/AVP 98\na=rtpmap:98 H265/90000\na=fmtp:98 sprop-vps=QAEMAf//AWAAAAMAkAAAAwAAAwBdlZgJ; sprop-sps=QgEBAWAAAAMAkAAAAwAAAwBdoAKAgC0WWVmkkyvAWgIAAAMAAgAAAwAyEA==\na=x-dimensions:0,0\n";
        var v5 = SdpParser.Video(sdp5)!; True(v5.Codec == "H265" && v5.Width == 1280, "SDP H.265 da sprop-sps");
        var vj = SdpParser.Video("m=video 0 RTP/AVP 26\na=framesize:26 704-576\na=x-framerate:12\n")!;
        True(vj.Codec == "MJPEG" && vj.Width == 704 && vj.Height == 576 && vj.Fps == 12, "SDP MJPEG con framesize");
        Eq(null, SdpParser.Video("v=0\r\nm=audio 0 RTP/AVP 0\r\n"), "SDP senza video");

        // ---- ONVIF
        var pm = Onvif.ParseProbeMatches(XmlProbe);
        True(pm.Count == 1 && pm[0].Ip == "192.0.2.10" && pm[0].ScopeValue("name") == "HIKVISION DS-2CD2143G2-I" && pm[0].ScopeValue("hardware") == "DS-2CD2143G2-I", "WS-Discovery ProbeMatch");
        True(Onvif.ProbeMessage(Guid.Empty).Contains("dn:NetworkVideoTransmitter"), "messaggio Probe");
        var di = Onvif.ParseDeviceInformation(XmlDevInfo);
        True(di.Manufacturer == "HIKVISION" && di.Model == "DS-2CD2143G2-I" && di.Firmware.StartsWith("V5.7.3"), "GetDeviceInformation");
        Eq("http://192.0.2.10/onvif/Media", Onvif.ParseMediaXAddr(XmlCaps), "GetCapabilities Media");
        var profs = Onvif.ParseProfiles(XmlProfiles);
        True(profs.Count == 2 && profs[0].Width == 2560 && profs[1].Fps == 12.5 && profs[1].BitrateKbps == 512 && profs[0].SourceToken == "VideoSource_1", "GetProfiles");
        var grp = Onvif.GroupChannels(profs); True(grp.Count == 1 && grp[0].main.Token == "Profile_1" && grp[0].sub?.Token == "Profile_2", "profili raggruppati per canale");
        Eq("rtsp://192.0.2.10:554/Streaming/Channels/101?transportmode=unicast&profile=Profile_1", Onvif.ParseUri(XmlUri("rtsp://192.0.2.10:554/Streaming/Channels/101?transportmode=unicast&amp;profile=Profile_1")), "GetStreamUri");
        try { Onvif.CheckFault(XmlFault); True(false, "Fault non riconosciuto"); } catch (OnvifException ex) { True(ex.NotAuthorized && ex.Message.Contains("password errata"), "Fault NotAuthorized tradotto"); }
        Eq("tuOSpGlFlIXsozq4HFNeeGeFLEI=", Onvif.PasswordDigest(Convert.FromBase64String("LKqI6G/AikKCQrN0zqZFlg=="), "2010-09-16T07:50:45Z", "userpassword"), "WS-Security PasswordDigest (esempio della guida ONVIF)");
        var env = Onvif.Envelope(Onvif.BodyGetProfiles, new CctvCredentials("admin", "x<y"), default, new byte[16], new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc));
        True(env.Contains("<Username>admin</Username>") && env.Contains("#PasswordDigest") && env.Contains("2026-12-17T10:00:00.000Z") && !env.Contains("x<y"), "busta con UsernameToken, password mai in chiaro");

        // ---- motore con risposte registrate
        var st2dir = Path.Combine(Path.GetTempPath(), "tvcc-eng-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CctvTemplateStore(st2dir, json);
            var eng = new CctvEngine(store);
            var describes = new List<string>();
            const string SdpSub = "m=video 0 RTP/AVP 26\r\na=framesize:26 640-360\r\na=framerate:12.5\r\n";
            eng.Describe = (u, c, ct) => { describes.Add(u); if (u.Contains("Channels/102")) return Task.FromResult(new RtspCheck { Ok = true, Kind = "ok", Status = 200, Sdp = SdpSub, Video = SdpParser.Video(SdpSub), Message = "flusso disponibile" }); return Task.FromResult(u.Contains("Channels/1") || u.Contains("/onvif-nuovo") ? new RtspCheck { Ok = true, Kind = "ok", Status = 200, Sdp = Sdp, Video = SdpParser.Video(Sdp), Message = "flusso disponibile" } : new RtspCheck { Kind = "percorso", Status = 404, Message = "percorso non trovato su questo apparato" }); };
            eng.OnvifFactory = (x, c) => new Onvif.Client(x, c) { PostOverride = (url, body, ct) => Task.FromResult(body.Contains("GetDeviceInformation") ? XmlDevInfo : body.Contains("GetCapabilities") ? XmlCaps : body.Contains("GetProfiles") ? XmlProfiles : body.Contains("GetStreamUri") ? XmlUri(body.Contains("Profile_1") ? "rtsp://192.0.2.10:554/Streaming/Channels/101?transportmode=unicast" : "rtsp://192.0.2.10:554/Streaming/Channels/102?transportmode=unicast") : body.Contains("GetSnapshotUri") ? XmlUri("http://192.0.2.10/onvif/snapshot") : "<x/>") };
            var dev = new CctvDevice { Ip = "192.0.2.10", OnvifXAddr = "http://192.0.2.10/onvif/device_service" };
            var msg = eng.ResolveAsync(dev, new CctvCredentials("admin", "pw"), null, default).GetAwaiter().GetResult();
            True(dev.Channels.Count == 1 && dev.Channels[0].Main!.Source == "onvif" && dev.Channels[0].Main!.Verified == true && dev.Channels[0].Sub!.Width == 640, "ONVIF: canali, profili e verifica (" + msg + ")");
            True(dev.VendorId == "hikvision" && dev.Model == "DS-2CD2143G2-I", "marca riconosciuta da GetDeviceInformation");
            True(!dev.Channels[0].Main!.Url.Contains("admin"), "URL salvato senza credenziali");
            Eq("http://192.0.2.10/onvif/snapshot", dev.Channels[0].SnapshotUri, "GetSnapshotUri");
            // ripiego sui modelli con alternative
            eng.OnvifFactory = (x, c) => new Onvif.Client(x, c) { PostOverride = (u, b, ct) => throw new System.IO.IOException("connessione rifiutata") };
            describes.Clear();
            var dv2 = new CctvDevice { Ip = "192.0.2.11", VendorId = "hikvision", Vendor = "Hikvision" }; dv2.OpenPorts.Add(554); dv2.OpenPorts.Add(80);
            eng.Describe = (u, c, ct) => { describes.Add(u); return Task.FromResult(u.Contains("/h264/ch1/main") || u.Contains("/h264/ch1/sub") ? new RtspCheck { Ok = true, Kind = "ok", Sdp = Sdp, Video = SdpParser.Video(Sdp), Message = "ok" } : new RtspCheck { Kind = "percorso", Status = 404, Message = "percorso non trovato" }); };
            var m2 = eng.ResolveAsync(dv2, new CctvCredentials("admin", "pw"), null, default).GetAwaiter().GetResult();
            True(dv2.Channels.Count == 1 && dv2.Channels[0].Main!.Url.EndsWith("/h264/ch1/main/av_stream") && dv2.Channels[0].Main!.Width == 1920, "ripiego: seconda alternativa trovata (" + m2 + ")");
            True(describes[0].Contains("Streaming/Channels/101") && describes[0].Contains("admin:pw@"), "prima prova con il modello principale: " + string.Join(" | ", describes.Take(2)));
            // password errata: stop immediato
            describes.Clear();
            eng.Describe = (u, c, ct) => { describes.Add(u); return Task.FromResult(new RtspCheck { Kind = "password", Status = 401, Message = "password errata" }); };
            var dv3 = new CctvDevice { Ip = "192.0.2.12", VendorId = "dahua", Vendor = "Dahua" }; dv3.OpenPorts.Add(554);
            var m3 = eng.ResolveAsync(dv3, new CctvCredentials("admin", "sbagliata"), null, default).GetAwaiter().GetResult();
            True(describes.Count == 1 && m3.Contains("password errata") && m3.Contains("bloccare"), "password errata: un solo tentativo");
            // porta chiusa
            eng.Describe = (u, c, ct) => Task.FromResult(new RtspCheck { Kind = "porta-chiusa", Message = "porta RTSP 554 chiusa o apparato spento" });
            var dv4 = new CctvDevice { Ip = "192.0.2.13" };
            True(eng.ResolveAsync(dv4, null, null, default).GetAwaiter().GetResult().Contains("porta RTSP 554 chiusa"), "porta chiusa spiegata");
            // password di fabbrica: al massimo 3 e solo con conferma
            describes.Clear();
            eng.Describe = (u, c, ct) => { describes.Add(c?.User + ":" + c?.Password); return Task.FromResult(new RtspCheck { Kind = "password", Status = 401, Message = "password errata" }); };
            var dv5 = new CctvDevice { Ip = "192.0.2.14", VendorId = "dahua" };
            True(eng.DefaultCredCheckAsync(dv5, false, default).GetAwaiter().GetResult().Contains("non eseguito") && describes.Count == 0, "senza conferma nessun tentativo");
            var m5 = eng.DefaultCredCheckAsync(dv5, true, default).GetAwaiter().GetResult();
            True(describes.Count <= 3 && describes.Count == db.Vendor("dahua")!.Defaults.Count && m5.Contains("non accettata"), "al massimo 3 combinazioni");
            eng.Describe = (u, c, ct) => Task.FromResult(c?.Password == "admin" ? new RtspCheck { Ok = true, Kind = "ok" } : new RtspCheck { Kind = "password", Status = 401 });
            var m6 = eng.DefaultCredCheckAsync(dv5, true, default).GetAwaiter().GetResult();
            True(dv5.DefaultCredWarning.Contains("ATTENZIONE") && !dv5.DefaultCredWarning.Contains("admin\u00bb e password") && !m6.Contains("admin/admin"), "avviso senza mostrare la password");
            // registratore: canali generati e verificati in parallelo con limite
            var rec = db.Recorders.First(r => r.Id == "hikvision-nvr");
            var chs = CctvEngine.RecorderChannels("192.0.2.30", 554, rec, 1, 16);
            True(chs.Count == 16 && chs[0].Main!.Url.EndsWith("/Streaming/Channels/101") && chs[1].Sub!.Url.EndsWith("/Streaming/Channels/202") && chs[15].Main!.Url.EndsWith("/1601"), "NVR Hikvision 16 canali");
            var dchs = CctvEngine.RecorderChannels("192.0.2.31", 554, db.Recorders.First(r => r.Id == "dahua-nvr"), 5, 8);
            True(dchs.Count == 4 && dchs[0].Number == 5 && dchs[3].Sub!.Url.EndsWith("channel=8&subtype=1"), "NVR Dahua intervallo 5-8");
            Eq(9, CctvEngine.RecorderChannels("192.0.2.32", 554, db.Recorders.First(r => r.Id == "reolink-nvr"), 30, 99).Count > 0 ? CctvEngine.RecorderChannels("192.0.2.32", 554, db.Recorders.First(r => r.Id == "reolink-nvr"), 28, 99).Count : 0, "intervallo limitato ai canali massimi");
            int cur = 0, peak = 0;
            eng.ParallelVerify = 4;
            eng.Describe = async (u, c, ct) => { var n = Interlocked.Increment(ref cur); lock (describes) peak = Math.Max(peak, n); await Task.Delay(20); Interlocked.Decrement(ref cur); return u.Contains("1601") ? new RtspCheck { Kind = "percorso", Message = "percorso non trovato" } : new RtspCheck { Ok = true, Kind = "ok" }; };
            var nvr = new CctvDevice { Ip = "192.0.2.30", IsRecorder = true }; nvr.Channels.AddRange(chs);
            eng.VerifyAllAsync(nvr, new CctvCredentials("admin", "pw"), null, default).GetAwaiter().GetResult();
            True(peak <= 4 && peak >= 2, $"verifica in parallelo con limite 4 (massimo {peak})");
            True(nvr.Channels.SelectMany(c => c.Streams()).Count(s => s.Verified == true) == 31 && chs[15].Main!.Verified == false, "31 flussi verificati, 1 assente");
            // apprendimento automatico da ONVIF
            var dv6 = new CctvDevice { Ip = "192.0.2.15", VendorId = "hikvision", Vendor = "Hikvision", Model = "DS-NUOVO" };
            dv6.Channels.Add(new CctvChannel { Number = 1, Main = new CctvStream { Url = "rtsp://192.0.2.15:554/onvif-nuovo/1", Source = "onvif", Verified = true } });
            Eq(1, eng.LearnUnknownPaths(dv6), "percorso ONVIF sconosciuto appreso");
            Eq(0, eng.LearnUnknownPaths(dev), "percorso ONVIF già noto non appreso");
            True(CctvEngine.Matches("/Streaming/Channels/{ch}01", "/Streaming/Channels/101?transportmode=unicast&profile=Profile_1", 1) && !CctvEngine.Matches("/cam/realmonitor?channel={ch}&subtype=0", "/cam/realmonitor?channel=1&subtype=1", 1), "confronto con i parametri aggiunti da ONVIF");

            // ---- generatori
            var devs = new List<CctvDevice> { dev, nvr };
            nvr.Vendor = "Hikvision"; nvr.VendorId = "hikvision"; nvr.Model = "DS-7616NI";
            var es = CctvGenerators.Entries(devs);
            True(es.Count == 17 && es.Select(e => e.Slug).Distinct().Count() == 17, "voci con nomi univoci");
            var o0 = new CctvGenOptions { Created = new DateTime(2026, 12, 17, 10, 0, 0) };
            var o1 = new CctvGenOptions { Created = o0.Created, IncludeCredentials = true, CredFor = e => new CctvCredentials("admin", "p@ss") };
            var all0 = CctvGenerators.All(es, o0); var all1 = CctvGenerators.All(es, o1);
            True(all0.Count == 9 && CctvGenerators.FileNames.All(all0.ContainsKey), "nove file generati");
            True(all0.Values.All(t => !t.Contains("p@ss") && !t.Contains("p%40ss")), "senza spunta nessuna password nei file");
            True(all1["tvcc-canali.m3u"].Contains("rtsp://admin:p%40ss@192.0.2.10:554/Streaming/Channels/101") && all1["tvcc-canali.m3u"].Contains("ATTENZIONE"), "M3U con credenziali codificate e avviso");
            var m3u = all0["tvcc-canali.m3u"];
            True(m3u.StartsWith("#EXTM3U\n") && m3u.Contains("#EXTINF:-1,") && m3u.Contains("rtsp://UTENTE:PASSWORD@192.0.2.30:554/Streaming/Channels/1602") && m3u.Split("#EXTINF").Length - 1 == 34, "M3U per VLC: 34 voci");
            var g2 = all0["go2rtc.yaml"];
            True(g2.Contains("streams:\n") && g2.Contains("  hikvision_192_0_2_10:\n    - \"rtsp://" + "$" + "{CCTV_USER}:" + "$" + "{CCTV_PASS}@192.0.2.10:554/Streaming/Channels/101?transportmode=unicast\"") && g2.Contains("_sub:"), "go2rtc.yaml con variabili d'ambiente");
            var fr = all0["frigate-cameras.yml"];
            True(fr.Contains("cameras:\n") && fr.Contains("{FRIGATE_RTSP_USER}:{FRIGATE_RTSP_PASSWORD}@") && fr.Contains("- record") && fr.Contains("- detect") && fr.Contains("width: 640") && fr.Contains("enabled: false"), "Frigate: ingressi, ruoli e misure del secondario");
            var ha = all0["homeassistant-telecamere.yaml"];
            True(ha.Contains("camera:\n  - platform: ffmpeg\n    name: \"") && ha.Contains("extra_arguments: -rtsp_transport tcp") && ha.Contains("Generic Camera"), "Home Assistant");
            var bat = all1["tvcc-visione.bat"]; True(bat.StartsWith("@echo off\r\n") && bat.Contains("start \"\" ffplay") && bat.Contains("p%%40ss") && bat.Contains("Channels/102"), "ffplay .bat: % raddoppiato, flusso secondario per la visione");
            var sh = all0["tvcc-visione.sh"]; True(sh.StartsWith("#!/bin/sh\n") && sh.Contains("ffplay -hide_banner -rtsp_transport tcp") && sh.TrimEnd().EndsWith("wait"), "ffplay .sh");
            var rb = all0["tvcc-registra.bat"]; True(rb.Contains("-c copy -f segment -segment_time 900") && rb.Contains("%%Y%%m%%d"), "ffmpeg .bat registrazione");
            var rs = all0["tvcc-registra.sh"]; True(rs.Contains("mkdir -p registrazioni") && rs.Contains("_%Y%m%d_%H%M%S.mkv"), "ffmpeg .sh registrazione");
            var csv = all0["tvcc-canali.csv"].Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
            True(csv.Length == 18 && csv[0].StartsWith("N;Nome;Marca;Modello;IP") && csv[1].Contains(";UTENTE;PASSWORD;"), "CSV per importazione NVR");
            True(CctvGenerators.Csv(es, o1).Contains(";admin;p@ss;"), "CSV con credenziali solo se richiesto");
            var xm = new CctvDevice { Ip = "192.0.2.40", VendorId = "xiongmai" }; xm.Channels.Add(new CctvChannel { Main = new CctvStream { Url = "rtsp://192.0.2.40:554/user={user}&password={pass}&channel=1&stream=0.sdp?real_stream" } });
            var xmm = CctvGenerators.M3u(CctvGenerators.Entries(new[] { xm }), o0);
            True(xmm.Contains("/user=UTENTE&password=PASSWORD&channel=1") && !xmm.Contains("{user}"), "segnaposto nel percorso sostituiti");
            Eq("telecamera_ingresso_ce", CctvGenerators.Slug("Telecamera ingresso (cé)"), "nomi semplici per i file YAML");

            // ---- rapporto e XML
            var rep = CctvReport.Build(devs, new ViewerInfo { Ip = "192.0.2.50", Kind = ViewerKind.HomeAssistant }, "2026.12.17.1 del 2026-12-17");
            True(rep.Details.Count(x => x.Contains(" · verifica ")) == 34 && rep.Table.Count == 2 && rep.Rows.Any(r => r.key == "Dispositivo di visione" && r.value.Contains("Home Assistant")), "rapporto con elenco apparati e dettaglio dei flussi");
            True(!rep.Html().Contains("p@ss") && rep.Html().Contains("TVCC"), "HTML del rapporto senza password");
            var pdf = rep.Pdf(null); True(pdf.Length > 1000 && Encoding.ASCII.GetString(pdf, 0, 5) == "%PDF-", "PDF del rapporto");
            var x = CctvReport.ToXml(devs, null, "2026.12.17.1", "0.1.0-alpha16.13-test");
            var back = CctvReport.FromXml(System.Xml.Linq.XDocument.Parse(x.ToString()));
            True(back.Count == 2 && back[1].Channels.Count == 16 && back[0].Channels[0].Sub!.Width == 640 && back[0].Channels[0].Main!.Verified == true && back[0].Model == "DS-2CD2143G2-I", "sessione XML: scrittura e rilettura");
            True(!x.ToString().Contains("pw") || !x.ToString().Contains("admin:pw"), "sessione XML senza credenziali");

            // ---- dispositivo di visione
            Eq(ViewerKind.HomeAssistant, ViewerDetect.Classify(new[] { 22, 8123 }, new string[0]), "Home Assistant dalla porta 8123");
            Eq(ViewerKind.Frigate, ViewerDetect.Classify(new[] { 5000 }, new[] { "web 5000: titolo: Frigate" }), "Frigate dal titolo");
            Eq(ViewerKind.NasSynology, ViewerDetect.Classify(new[] { 5000, 5001 }, new[] { "web 5000: titolo: Synology DiskStation" }), "Synology sulla 5000");
            Eq(ViewerKind.Go2rtc, ViewerDetect.Classify(new[] { 1984 }, new string[0]), "go2rtc dalla 1984");
            Eq(ViewerKind.BlueIris, ViewerDetect.Classify(new[] { 81 }, new[] { "web 81: titolo: Blue Iris Login" }), "Blue Iris");
            Eq(ViewerKind.PcWindows, ViewerDetect.Classify(new[] { 445, 3389 }, new string[0]), "PC Windows");
            Eq(ViewerKind.ServerLinux, ViewerDetect.Classify(new[] { 22 }, new[] { "ssh: SSH-2.0-OpenSSH_9.2p1 Debian-2" }), "server Linux dal banner SSH");
            Eq(ViewerKind.TvBox, ViewerDetect.Classify(new[] { 5555 }, new string[0]), "box Android TV");
            Eq(ViewerKind.Nvr, ViewerDetect.Classify(new[] { 554, 8000, 80 }, new string[0]), "NVR");
            Eq(ViewerKind.HomeAssistant, ViewerDetect.Classify(new int[0], new[] { "mdns: _home-assistant._tcp" }), "Home Assistant da mDNS");
            True(new ViewerInfo { Kind = ViewerKind.Frigate }.Suggested.Contains("frigate-cameras.yml"), "file consigliati per Frigate");
        }
        finally { try { Directory.Delete(st2dir, true); } catch { } }
        return (ok, fail);
    }
}
