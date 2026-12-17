// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>
    /// alpha14.2: Tester Starlink LOCALE. Usa SOLO la chiamata diagnostica documentata dall'API locale ufficiale (gRPC
    /// «SpaceX.API.Device.Device/Handle» con richiesta get_diagnostics) verso la parabola (192.168.100.1:9200) o il router
    /// Starlink (192.168.1.1:9000). Definizione dei messaggi scritta da noi (solo i numeri di campo necessari, per
    /// interoperabilità): nessun file della documentazione ufficiale è incluso. Niente richiesta di stato, mappa delle ostruzioni,
    /// riavvio, latenza, uptime, throughput o percentuale di ostruzione: non fanno parte dell'API locale documentata.
    /// Ogni valore mostrato è letto dalla risposta; un campo assente resta «non riportato».
    /// </summary>
    public static class Starlink
    {
        public const string DishHost = "192.168.100.1", RouterHost = "192.168.1.1";
        public const int DishPort = 9200, RouterPort = 9000;
        public const string Method = "/SpaceX.API.Device.Device/Handle";
        /// <summary>Numeri di campo (Request.get_diagnostics, Response.wifi_get_diagnostics / dish_get_diagnostics).</summary>
        public const int ReqGetDiagnostics = 6000, RespWifiDiagnostics = 6000, RespDishDiagnostics = 6001;
        public const string MinDish = "2023.51.0", MinRouter = "2023.55";

        // ------------------------------------------------------------------ protobuf minimo (varint, lunghezza, 32/64 bit)
        public static void Varint(List<byte> o, ulong v) { while (v >= 0x80) { o.Add((byte)(v | 0x80)); v >>= 7; } o.Add((byte)v); }
        /// <summary>Corpo protobuf di Request { get_diagnostics: GetDiagnosticsRequest {} }.</summary>
        public static byte[] DiagnosticsRequest() { var o = new List<byte>(); Varint(o, ((ulong)ReqGetDiagnostics << 3) | 2); Varint(o, 0); return o.ToArray(); }
        /// <summary>Messaggio gRPC: 1 byte compressione (0) + lunghezza big-endian 4 byte + messaggio.</summary>
        public static byte[] Frame(byte[] msg)
        {
            var f = new byte[5 + msg.Length]; f[1] = (byte)(msg.Length >> 24); f[2] = (byte)(msg.Length >> 16); f[3] = (byte)(msg.Length >> 8); f[4] = (byte)msg.Length;
            Buffer.BlockCopy(msg, 0, f, 5, msg.Length); return f;
        }
        public static List<byte[]> Unframe(byte[] body)
        {
            var r = new List<byte[]>(); int i = 0;
            while (i + 5 <= body.Length)
            {
                if (body[i] != 0) throw new InvalidDataException("risposta gRPC compressa: non gestita");
                int len = body[i + 1] << 24 | body[i + 2] << 16 | body[i + 3] << 8 | body[i + 4];
                if (len < 0 || i + 5 + len > body.Length) throw new InvalidDataException("risposta gRPC troncata");
                r.Add(body.AsSpan(i + 5, len).ToArray()); i += 5 + len;
            }
            return r;
        }

        public sealed class Field { public int No, Wire; public ulong V; public byte[] Bytes = Array.Empty<byte>(); }
        public static List<Field> Fields(byte[] d)
        {
            var r = new List<Field>(); int i = 0;
            ulong Rv() { ulong v = 0; int s = 0; while (true) { if (i >= d.Length || s > 63) throw new InvalidDataException("varint non valido"); byte b = d[i++]; v |= (ulong)(b & 0x7F) << s; if ((b & 0x80) == 0) return v; s += 7; } }
            while (i < d.Length)
            {
                var key = Rv(); var f = new Field { No = (int)(key >> 3), Wire = (int)(key & 7) };
                switch (f.Wire)
                {
                    case 0: f.V = Rv(); break;
                    case 1: if (i + 8 > d.Length) throw new InvalidDataException("campo troncato"); f.V = BitConverter.ToUInt64(d, i); i += 8; break;
                    case 2: { var n = (int)Rv(); if (n < 0 || i + n > d.Length) throw new InvalidDataException("campo troncato"); f.Bytes = d.AsSpan(i, n).ToArray(); i += n; break; }
                    case 5: if (i + 4 > d.Length) throw new InvalidDataException("campo troncato"); f.V = BitConverter.ToUInt32(d, i); i += 4; break;
                    default: throw new InvalidDataException("tipo di campo protobuf non gestito: " + f.Wire);
                }
                r.Add(f);
            }
            return r;
        }
        private static string S(Field f) => Encoding.UTF8.GetString(f.Bytes);
        private static float F32(Field f) => BitConverter.Int32BitsToSingle((int)(uint)f.V);
        private static double F64(Field f) => BitConverter.Int64BitsToDouble((long)f.V);

        // ------------------------------------------------------------------ modello letto
        public sealed class Diagnostics
        {
            public string Device = ""; // "parabola" o "router"
            public string Id = "", Hardware = "", Software = "";
            public int? UtcOffsetS;
            public int? SelfTest; public List<int> SelfTestCodes = new();
            public Dictionary<string, bool> Alerts = new();
            public bool HasAlerts;
            public int? Disablement;
            public bool? LocationEnabled; public double? Lat, Lon, Alt;
            public float? Az, El, DesiredAz, DesiredEl;
            public bool? Stowed, OverageLimited;
            public List<(string domain, string ipv4, uint eth, uint g2, uint g5)> Networks = new();
        }

        public static readonly string[] AlertNames = { "", "dish_is_heating", "dish_thermal_throttle", "dish_thermal_shutdown", "power_supply_thermal_throttle", "motors_stuck",
            "mast_not_near_vertical", "slow_ethernet_speeds", "software_install_pending", "moving_too_fast_for_policy", "obstructed" };
        public static string AlertText(string k) => k switch
        {
            "dish_is_heating" => "la parabola sta riscaldando (neve/ghiaccio)",
            "dish_thermal_throttle" => "CPU rallentata per temperatura alta",
            "dish_thermal_shutdown" => "parabola spenta per temperatura molto alta",
            "power_supply_thermal_throttle" => "alimentatore rallentato per temperatura alta",
            "motors_stuck" => "motori bloccati: la parabola potrebbe non essere allineata",
            "mast_not_near_vertical" => "palo non abbastanza verticale",
            "slow_ethernet_speeds" => "velocità Ethernet negoziata bassa verso la parabola",
            "software_install_pending" => "aggiornamento installato, attivo al prossimo riavvio",
            "moving_too_fast_for_policy" => "in movimento troppo veloce per il piano",
            "obstructed" => "OSTRUITA: campo visivo da liberare (prestazioni ridotte)",
            _ => k,
        };
        public static string SelfTestText(int? v) => v switch { 1 => "superato", 2 => "NON superato", 0 => "nessun risultato", null => "non riportato", _ => "codice " + v };
        public static readonly string[] SelfTestCodeNames = { "GENERAL", "BOOT_UP", "CPU_VOLTAGE", "DBF_AAP_CS", "DBF_NUM_FEMS", "DBF_READ_ERRORS", "DBF_T_DIE_0", "DBF_T_DIE_1", "DBF_T_DIE_0_VALID", "DBF_T_DIE_1_VALID", "ETH_PRIME", "EIRP", "FEM_CUT", "FUSE_AVS", "GPS", "IMU", "PHY", "SCP_ERROR", "TEMPERATURE", "VTSENS" };
        public static string DisablementText(int? v) => v switch
        {
            null => "non riportato", 0 => "sconosciuto (stato in caricamento o non supportato)", 1 => "nessuno: servizio attivo",
            2 => "nessun abbonamento attivo o scaduto", 3 => "troppo lontano dall'indirizzo di servizio", 4 => "in mare, non consentito", 6 => "paese bloccato",
            7 => "quota dati superata (limitazione)", 8 => "cella disattivata", 10 => "roaming limitato", 11 => "posizione sconosciuta", 12 => "account disattivato",
            13 => "versione del terminale non più supportata", 14 => "in movimento troppo veloce per il piano", _ => "codice " + v,
        };

        public static Diagnostics Decode(byte[] responseMsg)
        {
            var top = Fields(responseMsg);
            var dish = top.FirstOrDefault(f => f.No == RespDishDiagnostics && f.Wire == 2);
            var wifi = top.FirstOrDefault(f => f.No == RespWifiDiagnostics && f.Wire == 2);
            var d = new Diagnostics();
            if (dish != null)
            {
                d.Device = "parabola";
                foreach (var f in Fields(dish.Bytes))
                    switch (f.No)
                    {
                        case 1: d.Id = S(f); break;
                        case 2: d.Hardware = S(f); break;
                        case 3: d.Software = S(f); break;
                        case 4: d.UtcOffsetS = (int)(uint)f.V; break;
                        case 7: d.SelfTest = (int)f.V; break;
                        case 11:
                            if (f.Wire == 0) d.SelfTestCodes.Add((int)f.V);
                            else { int i = 0; var b = f.Bytes; while (i < b.Length) { ulong v = 0; int s = 0; while (i < b.Length) { var x = b[i++]; v |= (ulong)(x & 0x7F) << s; if ((x & 0x80) == 0) break; s += 7; } d.SelfTestCodes.Add((int)v); } }
                            break;
                        case 5:
                            d.HasAlerts = true;
                            foreach (var a in Fields(f.Bytes)) if (a.Wire == 0 && a.No > 0 && a.No < AlertNames.Length) d.Alerts[AlertNames[a.No]] = a.V != 0;
                            break;
                        case 6: d.Disablement = (int)f.V; break;
                        case 8:
                            d.LocationEnabled = false;
                            foreach (var l in Fields(f.Bytes)) switch (l.No) { case 1: d.LocationEnabled = l.V != 0; break; case 2: d.Lat = F64(l); break; case 3: d.Lon = F64(l); break; case 4: d.Alt = F64(l); break; }
                            if (d.LocationEnabled != true) { d.Lat = d.Lon = d.Alt = null; } // posizione non abilitata: il resto non è valido
                            break;
                        case 9:
                            foreach (var a in Fields(f.Bytes)) switch (a.No) { case 1: d.Az = F32(a); break; case 2: d.El = F32(a); break; case 3: d.DesiredAz = F32(a); break; case 4: d.DesiredEl = F32(a); break; }
                            break;
                        case 10: d.Stowed = f.V != 0; break;
                        case 14: d.OverageLimited = f.V != 0; break;
                    }
            }
            else if (wifi != null)
            {
                d.Device = "router";
                foreach (var f in Fields(wifi.Bytes))
                    switch (f.No)
                    {
                        case 1: d.Id = S(f); break;
                        case 2: d.Hardware = S(f); break;
                        case 3: d.Software = S(f); break;
                        case 4:
                            string dom = "", ip = ""; uint e = 0, g2 = 0, g5 = 0;
                            foreach (var n in Fields(f.Bytes)) switch (n.No) { case 1: dom = S(n); break; case 2: ip = S(n); break; case 10: e = (uint)n.V; break; case 11: g2 = (uint)n.V; break; case 12: g5 = (uint)n.V; break; }
                            d.Networks.Add((dom, ip, e, g2, g5)); break;
                    }
            }
            else throw new InvalidDataException("risposta senza diagnostica di parabola o router");
            return d;
        }

        // ------------------------------------------------------------------ esito e messaggi
        public enum Outcome { Ok, Unreachable, Unimplemented, NotStarlink, Error }
        public sealed class Result
        {
            public Outcome Outcome; public string Host = ""; public int Port; public string Message = ""; public Diagnostics? Data; public double Ms; public int GrpcStatus = -1;
            public DateTime At = DateTime.Now;
        }
        public static string GrpcText(int code) => code switch
        {
            0 => "OK", 1 => "annullata", 2 => "errore sconosciuto", 3 => "argomento non valido", 4 => "tempo scaduto", 5 => "non trovato", 7 => "permesso negato",
            8 => "risorse esaurite", 12 => "UNIMPLEMENTED (metodo non disponibile)", 13 => "errore interno", 14 => "servizio non disponibile", 16 => "non autenticato", _ => "codice " + code,
        };
        public static string UnimplementedText(bool dish) =>
            "Il dispositivo ha risposto UNIMPLEMENTED: la richiesta diagnostica ufficiale (get_diagnostics) non è disponibile su questo " + (dish ? "terminale" : "router") +
            $". Serve un software più recente (parabola successiva a {MinDish}, router successivo a {MinRouter}): l'aggiornamento avviene in automatico da Starlink. Nessun dato è stato letto.";
        public static string UnreachableText(string host, int port, string why) =>
            $"{host}:{port} non raggiungibile ({why}). Verificare il collegamento alla rete Starlink (Wi-Fi del router Starlink o cavo). " +
            (host == DishHost ? "La parabola risponde a 192.168.100.1: con un router di terze parti (Starlink in modalità «ponte», senza router Wi-Fi) serve una rotta verso 192.168.100.0/24 sulla WAN." : "Il router Starlink risponde a 192.168.1.1 solo se non è in modalità «ponte».") +
            " Nessun dato è stato letto.";

        /// <summary>Esito da stato HTTP/gRPC e corpo (separato dalla rete: testabile).</summary>
        public static Result Interpret(string host, int port, int httpStatus, int grpcStatus, string grpcMessage, byte[] body)
        {
            var r = new Result { Host = host, Port = port, GrpcStatus = grpcStatus };
            bool dish = host == DishHost || port == DishPort;
            if (grpcStatus == 12) { r.Outcome = Outcome.Unimplemented; r.Message = UnimplementedText(dish); return r; }
            if (grpcStatus > 0) { r.Outcome = Outcome.Error; r.Message = $"Il dispositivo ha risposto con l'errore gRPC «{GrpcText(grpcStatus)}»" + (grpcMessage.Length > 0 ? ": " + grpcMessage : "") + ". Nessun dato è stato letto."; return r; }
            if (httpStatus != 200) { r.Outcome = Outcome.NotStarlink; r.Message = $"Risposta HTTP {httpStatus}: all'indirizzo {host}:{port} non c'è l'API locale Starlink. Nessun dato è stato letto."; return r; }
            try
            {
                var frames = Unframe(body);
                if (frames.Count == 0) { r.Outcome = Outcome.Error; r.Message = "Risposta vuota dal dispositivo. Nessun dato è stato letto."; return r; }
                r.Data = Decode(frames[0]); r.Outcome = Outcome.Ok; r.Message = $"Diagnostica letta {(r.Data.Device == "parabola" ? "dalla parabola" : "dal router")} {host}:{port}.";
            }
            catch (Exception ex) { r.Outcome = Outcome.NotStarlink; r.Message = $"La risposta di {host}:{port} non è la diagnostica Starlink attesa ({ex.Message}). Nessun dato è stato letto."; }
            return r;
        }

        /// <summary>Chiamata get_diagnostics (gRPC su HTTP/2 in chiaro). Prima una prova TCP breve per distinguere «irraggiungibile».</summary>
        public static async Task<Result> QueryAsync(string host, int port, int timeoutMs, CancellationToken ct)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                using var tcp = new TcpClient();
                using var cto = CancellationTokenSource.CreateLinkedTokenSource(ct); cto.CancelAfter(Math.Min(timeoutMs, 3000));
                await tcp.ConnectAsync(host, port, cto.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new Result { Outcome = Outcome.Unreachable, Host = host, Port = port, Message = UnreachableText(host, port, "nessuna risposta entro 3 s") }; }
            catch (SocketException ex) { return new Result { Outcome = Outcome.Unreachable, Host = host, Port = port, Message = UnreachableText(host, port, ex.SocketErrorCode == SocketError.ConnectionRefused ? "connessione rifiutata" : ex.SocketErrorCode.ToString()) }; }
            try
            {
                using var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromMilliseconds(timeoutMs), UseProxy = false };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
                var req = new HttpRequestMessage(HttpMethod.Post, $"http://{host}:{port}{Method}") { Version = HttpVersion.Version20, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
                req.Content = new ByteArrayContent(Frame(DiagnosticsRequest())); req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/grpc");
                req.Headers.TryAddWithoutValidation("te", "trailers");
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
                var body = await resp.Content.ReadAsByteArrayAsync(ct);
                int gs = -1; string gm = "";
                string? H(string n) => resp.TrailingHeaders.TryGetValues(n, out var v) ? v.FirstOrDefault() : resp.Headers.TryGetValues(n, out var w) ? w.FirstOrDefault() : null;
                if (int.TryParse(H("grpc-status"), out var g)) gs = g;
                gm = Uri.UnescapeDataString(H("grpc-message") ?? "");
                var r = Interpret(host, port, (int)resp.StatusCode, gs, gm, body); r.Ms = sw.Elapsed.TotalMilliseconds; return r;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new Result { Outcome = Outcome.Unreachable, Host = host, Port = port, Message = UnreachableText(host, port, "la porta risponde ma la richiesta non ha avuto risposta in tempo") }; }
            catch (HttpRequestException ex) { return new Result { Outcome = Outcome.NotStarlink, Host = host, Port = port, Message = $"{host}:{port} risponde ma non come API gRPC Starlink ({(ex.InnerException ?? ex).Message}). Nessun dato è stato letto." }; }
        }

        /// <summary>Righe chiave/valore SOLO con i campi letti (gli assenti dicono «non riportato»).</summary>
        public static List<(string, string)> Rows(Result r)
        {
            var it = CultureInfo.GetCultureInfo("it-IT"); var l = new List<(string, string)> { ("Dispositivo interrogato", $"{r.Host}:{r.Port}"), ("Esito", r.Message) };
            var d = r.Data; if (d == null) return l;
            string N(string s) => s.Length > 0 ? s : "non riportato";
            l.Add(("Tipo", d.Device)); l.Add(("Identificativo", N(d.Id))); l.Add(("Versione hardware", N(d.Hardware))); l.Add(("Versione software", N(d.Software)));
            if (d.Device == "parabola")
            {
                l.Add(("Autotest hardware", SelfTestText(d.SelfTest) + (d.SelfTestCodes.Count > 0 ? " · codici: " + string.Join(", ", d.SelfTestCodes.Select(c => c >= 0 && c < SelfTestCodeNames.Length ? SelfTestCodeNames[c] : c.ToString())) : "")));
                var on = d.Alerts.Where(a => a.Value).Select(a => AlertText(a.Key)).ToList();
                l.Add(("Allarmi", !d.HasAlerts ? "non riportati" : on.Count == 0 ? "nessun allarme attivo" : string.Join("; ", on)));
                l.Add(("Ostruzione (allarme)", !d.HasAlerts ? "non riportato" : d.Alerts.TryGetValue("obstructed", out var ob) && ob ? "SÌ: ostruita" : "no"));
                l.Add(("Disattivazione", DisablementText(d.Disablement)));
                l.Add(("Allineamento", d.Az == null && d.El == null ? "non riportato" : $"azimut {d.Az?.ToString("0.0", it) ?? "—"}° (ideale {d.DesiredAz?.ToString("0.0", it) ?? "—"}°) · elevazione {d.El?.ToString("0.0", it) ?? "—"}° (ideale {d.DesiredEl?.ToString("0.0", it) ?? "—"}°)"));
                l.Add(("In posizione di riposo (stowed)", d.Stowed == null ? "no / non riportato" : d.Stowed.Value ? "sì" : "no"));
                l.Add(("Limitazione per dati esauriti", d.OverageLimited == null ? "no / non riportato" : d.OverageLimited.Value ? "sì" : "no"));
                l.Add(("Posizione GPS", d.LocationEnabled == true ? $"{d.Lat?.ToString("0.00000", it)}, {d.Lon?.ToString("0.00000", it)} · {d.Alt?.ToString("0", it)} m" : "non abilitata (le query locali della posizione sono disattivate)"));
                if (d.UtcOffsetS != null) l.Add(("Fuso orario stimato", $"UTC{(d.UtcOffsetS >= 0 ? "+" : "")}{d.UtcOffsetS / 3600.0:0.#} h"));
            }
            else foreach (var n in d.Networks) l.Add(($"Rete {N(n.domain)}", $"{N(n.ipv4)} · client cablati {n.eth} · 2,4 GHz {n.g2} · 5 GHz {n.g5}"));
            l.Add(("Nota", "Dati letti dall'API locale ufficiale (diagnostica). Latenza, uptime, velocità e percentuale di ostruzione non sono disponibili da questa API e non vengono mostrati."));
            return l;
        }
    }
}
