// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>Parametri di una prova verso un server iperf3 (iperf3 -s, porta 5201): TCP con flussi paralleli (-P), inversa (-R),
    /// bidirezionale (--bidir), oppure UDP a velocità costante (-u -b).</summary>
    public sealed class Iperf3Request
    {
        public bool Udp; public int Seconds = 10; public int Streams = 4; public bool Reverse; public bool Bidir;
        /// <summary>Solo UDP: bit/s per flusso (come -b).</summary>
        public long BitrateBps = 100_000_000;
        /// <summary>0 = predefinito di iperf3 (TCP 128 KiB, UDP 1460 byte).</summary>
        public int Length;
        public List<string> Validate()
        {
            var e = new List<string>();
            if (Seconds < 1 || Seconds > 300) e.Add("Durata fra 1 e 300 secondi.");
            if (Streams < 1 || Streams > 16) e.Add("Flussi fra 1 e 16.");
            if (Udp && Bidir) e.Add("UDP bidirezionale non previsto in questa versione.");
            if (Udp && (BitrateBps < 50_000 || BitrateBps > 2_000_000_000)) e.Add("Velocità UDP fra 0,05 e 2000 Mbit/s.");
            if (Udp && Length != 0 && (Length < 64 || Length > 1472)) e.Add("Pacchetti UDP fra 64 e 1472 byte.");
            return e;
        }
        public string Describe() => (Udp ? $"UDP {BitrateBps / 1e6:0.#} Mbit/s" : $"TCP, {Streams} flussi") + $", {Seconds} s, " +
            (Bidir ? "nei due sensi contemporaneamente" : Reverse ? "dal server al client (-R)" : "dal client al server");
    }

    /// <summary>Misura di un senso di trasmissione (upload = client→server, download = server→client).</summary>
    public sealed class Iperf3Direction
    {
        public double Mbps; public long Bytes; public double Seconds; public long Retransmits = -1;
        /// <summary>UDP: pacchetti attesi (sequenza massima), persi, fuori ordine, jitter RFC 1889/3550.</summary>
        public long Packets, Lost, OutOfOrder; public double JitterMs, LostPercent;
        /// <summary>true se i byte e le perdite vengono dal lato che riceve (il server, per l'upload).</summary>
        public bool ReceiverSide;
    }

    public sealed class Iperf3Result
    {
        public string Server = ""; public Iperf3Request Request = new Iperf3Request(); public DateTime Started = DateTime.Now;
        public Iperf3Direction? Up, Down;
        /// <summary>CPU del server (percentuale totale riportata da iperf3, -1 se assente): con router e Raspberry indica un limite di calcolo.</summary>
        public double ServerCpu = -1, ClientCpu = -1;
        public string Congestion = "";
    }

    /// <summary>
    /// Client del protocollo di controllo di iperf3 scritto da zero (nessun codice né binario di iperf3 incluso; iperf3 è di ESnet/LBNL,
    /// licenza BSD-3-Clause; qui si implementa solo il protocollo di rete per dialogare con un «iperf3 -s» standard, ad esempio su OpenWrt
    /// o Raspberry Pi OS). Sequenza: cookie di 37 byte, stati di un byte (PARAM_EXCHANGE 9, CREATE_STREAMS 10, TEST_START 1,
    /// TEST_RUNNING 2, TEST_END 4, EXCHANGE_RESULTS 13, DISPLAY_RESULTS 14, IPERF_DONE 16, ACCESS_DENIED -1, SERVER_ERROR -2),
    /// JSON preceduto dalla lunghezza a 32 bit big endian. Flussi TCP: connessione + cookie. Flussi UDP: datagramma "9876" e
    /// risposta "6789" (o la vecchia 987654321), poi datagrammi con secondi, microsecondi e sequenza a 32 bit big endian.
    /// Id dei flussi come in iperf3: 1, 3, 4, 5, ...
    /// </summary>
    public static class Iperf3Client
    {
        public const int DefaultPort = 5201;
        public const sbyte TestStart = 1, TestRunning = 2, TestEnd = 4, ParamExchange = 9, CreateStreams = 10, ServerTerminate = 11, ClientTerminate = 12,
            ExchangeResults = 13, DisplayResults = 14, IperfStart = 15, IperfDone = 16, AccessDenied = -1, ServerError = -2;
        internal static readonly byte[] UdpConnectMsg = { 0x39, 0x38, 0x37, 0x36 };
        private static readonly byte[] UdpReply = { 0x36, 0x37, 0x38, 0x39 }, UdpReplyLegacy = { 0xB1, 0x68, 0xDE, 0x3A };
        private const string CookieChars = "abcdefghijklmnopqrstuvwxyz234567";

        public static byte[] NewCookie()
        {
            var b = new byte[37];
            for (int i = 0; i < 36; i++) b[i] = (byte)CookieChars[RandomNumberGenerator.GetInt32(CookieChars.Length)];
            return b;
        }

        /// <summary>Id iperf3 del flusso n (0-based): 1, 3, 4, 5...</summary>
        public static int StreamId(int index) => index == 0 ? 1 : index + 2;

        public static string ParamsJson(Iperf3Request r, string clientVersion)
        {
            var j = new JsonObject();
            j[r.Udp ? "udp" : "tcp"] = true;
            j["omit"] = 0; j["time"] = r.Seconds; j["num"] = 0; j["blockcount"] = 0; j["parallel"] = r.Streams;
            if (r.Reverse && !r.Bidir) j["reverse"] = true;
            if (r.Bidir) j["bidirectional"] = true;
            j["len"] = r.Length > 0 ? r.Length : (r.Udp ? 1460 : 128 * 1024);
            if (r.Udp) j["bandwidth"] = r.BitrateBps;
            j["pacing_timer"] = 1000;
            j["client_version"] = clientVersion;
            return j.ToJsonString();
        }

        public static string StateName(int s) => s switch
        {
            1 => "TEST_START", 2 => "TEST_RUNNING", 4 => "TEST_END", 9 => "PARAM_EXCHANGE", 10 => "CREATE_STREAMS", 11 => "SERVER_TERMINATE", 12 => "CLIENT_TERMINATE",
            13 => "EXCHANGE_RESULTS", 14 => "DISPLAY_RESULTS", 15 => "IPERF_START", 16 => "IPERF_DONE", -1 => "ACCESS_DENIED", -2 => "SERVER_ERROR", _ => "stato " + s
        };

        /// <summary>Messaggi di errore di iperf3 più comuni (i_errno) in italiano.</summary>
        public static string ServerErrorText(int ierr) => ierr switch
        {
            5 => "durata troppo lunga", 7 => "dimensione del blocco non valida", 13 => "il server non accetta questo numero di flussi",
            100 => "il server non riesce ad accettare la connessione", 111 => "il server ha rifiutato i parametri", 125 => "flusso non riconosciuto",
            _ => "codice iperf3 " + ierr
        };

        internal sealed class Flow
        {
            public int Id; public bool Sender; public TcpClient? Tcp; public Socket? Udp;
            public long Bytes; public long Packets; public readonly UdpStats Stats = new UdpStats(); public long FirstUs, LastUs;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IPAddress> SourceHints = new System.Collections.Concurrent.ConcurrentDictionary<string, IPAddress>();
        /// <summary>alpha16.2: ricorda da quale indirizzo locale (scheda) un server è stato raggiunto: ogni collegamento vi si lega prima di connettere, perché Windows può instradare 169.254/16 su un altro adattatore (Tailscale/VPN, anche disattivato). null = percorso predefinito.</summary>
        public static IPAddress? SourceFor(IPAddress target)
        {
            if (SourceHints.TryGetValue(target.ToString(), out var v)) return v;
            // alpha16.3: verso la sottorete di servizio, se il PC ha un indirizzo 198.18.37.x su una scheda, usarlo come origine anche senza sonda precedente
            var b = target.GetAddressBytes();
            if (b.Length == 4 && b[0] == 198 && (b[1] == 18 || b[1] == 19))
            {
                try
                {
                    foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                    {
                        if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                        foreach (var u in n.GetIPProperties().UnicastAddresses)
                        {
                            var c = u.Address.GetAddressBytes();
                            if (c.Length == 4 && c[0] == 198 && (c[1] == 18 || c[1] == 19) && !u.Address.Equals(target)) return u.Address;
                        }
                    }
                }
                catch { }
            }
            return null;
        }
        public static void SetSource(IPAddress target, IPAddress? via) { if (via != null) SourceHints[target.ToString()] = via; else SourceHints.TryRemove(target.ToString(), out _); }

        public static async Task<Iperf3Result> RunAsync(string host, int port, Iperf3Request req, Action<string> log, Action<bool, int>? onBytes, CancellationToken ct,
            string clientVersion = "networKING")
        {
            var e = req.Validate(); if (e.Count > 0) throw new ArgumentException(string.Join(" ", e));
            var addrs = IPAddress.TryParse(host, out var ip0) ? new[] { ip0 } : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            var ip = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.First();
            var res = new Iperf3Result { Server = $"{ip}:{port}", Request = req, Started = DateTime.Now };
            var src = SourceFor(ip);
            if (src != null) log("Connessione legata alla scheda " + src + " (percorso predefinito di Windows non usato)");
            TcpClient ctl = NewCtl();
            TcpClient NewCtl() => src != null ? new TcpClient(new IPEndPoint(src, 0)) { NoDelay = true } : new TcpClient(ip.AddressFamily) { NoDelay = true };
            // alpha16.4: il server iperf3 (uno alla volta) chiude e riapre il socket di ascolto tra una prova e l'altra: un nuovo client che arriva
            // subito dopo la fine della prova precedente trova la porta chiusa/azzerata per qualche millisecondo. Si lascia un breve intervallo e
            // si ritenta subito (senza attese di secondi): collegamento + cookie + primo messaggio del server fanno parte dello stesso tentativo.
            var key = ip + ":" + port;
            // alpha16.7: attesa di «server pronto» silenziosa. Se questa prova segue da vicino un'altra sullo stesso server (che sta ancora chiudendo la sessione precedente
            // e rimettendosi in ascolto) i primi collegamenti falliti sono normali: non si scrive nulla nel giornale finché l'attesa resta breve (ReadyQuietMs);
            // un'attesa più lunga viene scritta una volta sola, e un errore vero (tutti i tentativi falliti) resta un errore.
            bool afterPrevious = false;
            if (LastEnd.TryGetValue(key, out var lastEnd))
            {
                afterPrevious = Environment.TickCount64 - lastEnd < 20_000;
                var wait = 150 - (int)(Environment.TickCount64 - lastEnd);
                if (wait > 0) await Task.Delay(wait, ct).ConfigureAwait(false);
            }
            bool waitLogged = false;
            using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct); lim.CancelAfter(TimeSpan.FromSeconds(req.Seconds + 40));
            var tk = lim.Token;
            var cookie = NewCookie();
            Exception? lastErr = null; NetworkStream? s = null; sbyte? pending = null;
            // alpha16.5: su una LAN diretta un collegamento che non si completa entro ~0,4 s è andato perso (SYN senza risposta: Windows lo ritrasmetterebbe solo dopo 1-3 s):
            // tentativi brevi con un socket nuovo (nuovo SYN), pausa di 50 ms; il primo messaggio del server, a collegamento stabilito, ha invece un tempo proprio (la richiesta è già
            // nella coda del server, che la serve appena torna in ascolto: abbandonarla troppo presto accumulerebbe collegamenti inutili).
            int[] connectMs = { 400, 400, 600, 800, 1200, 2000, 3000, 4000 };
            var swHs = Stopwatch.StartNew();
            for (int attempt = 1; attempt <= connectMs.Length; attempt++)
            {
                try
                {
                    using (var toC = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        toC.CancelAfter(connectMs[attempt - 1]);
                        await ctl.ConnectAsync(ip, port, toC.Token).ConfigureAwait(false);
                    }
                    using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    to.CancelAfter(4000);
                    s = ctl.GetStream();
                    await s.WriteAsync(cookie, to.Token).ConfigureAwait(false);
                    var first = await ReadState(s, to.Token).ConfigureAwait(false);
                    if (first == AccessDenied) throw new IOException("server occupato");
                    pending = first; lastErr = null; break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { try { ctl.Dispose(); } catch { } throw; }
                catch (Exception ex)
                {
                    lastErr = ex; s = null;
                    try { ctl.Dispose(); } catch { }
                    ctl = NewCtl();   // un TcpClient fallito non si può riusare
                    if (attempt < connectMs.Length)
                    {
                        if (afterPrevious)
                        {
                            if (!waitLogged && swHs.ElapsedMilliseconds >= ReadyQuietMs) { waitLogged = true; log($"iperf3: il server {ip}:{port} non è ancora pronto dopo la prova precedente ({Reason(ex)}), attendo…"); }
                        }
                        else if (attempt == 1 || attempt == 4) log($"iperf3: collegamento di controllo a {ip}:{port} non riuscito ({Reason(ex)}), nuovo tentativo…");
                        try { await Task.Delay(attempt <= 4 ? 50 : (s == null ? 300 : 400), ct).ConfigureAwait(false); } catch (OperationCanceledException) { try { ctl.Dispose(); } catch { } throw; }
                    }
                }
            }
            if (lastErr != null || s == null)
            {
                try { ctl.Dispose(); } catch { }
                if (lastErr is IOException { Message: "server occupato" }) throw new IOException("Il server iperf3 è occupato con un'altra prova (accetta un client alla volta): riprovare tra poco.");
                throw new IOException($"Collegamento TCP a {ip}:{port} non riuscito in {connectMs.Length} tentativi" + (src != null ? $" dalla scheda {src}" : "") + ": " +
                    (lastErr == null ? "errore sconosciuto." : Reason(lastErr) + (lastErr is OperationCanceledException ? ": link appena ristabilito, indirizzo non ancora utilizzabile o server di test non raggiungibile." : ".")));
            }
            var streams = new List<Flow>();
            var dataCts = CancellationTokenSource.CreateLinkedTokenSource(tk);
            var tasks = new List<Task>();
            var sw = new Stopwatch(); long tHs = 0, tStreams = 0, tRun = 0;
            bool sendUp = !req.Reverse || req.Bidir, recvDown = req.Reverse || req.Bidir;
            int len = req.Length > 0 ? req.Length : (req.Udp ? 1460 : 128 * 1024);
            JsonNode? server = null;
            string waitingFor = "il server";
            try
            {
                while (true)
                {
                    sbyte st;
                    if (pending.HasValue) { st = pending.Value; pending = null; } else st = await Timed(c => ReadState(s, c), tk, StageTimeoutMs).ConfigureAwait(false);
                    switch (st)
                    {
                        case ParamExchange:
                            await WriteJson(s, ParamsJson(req, clientVersion), tk).ConfigureAwait(false);
                            log($"iperf3: collegato a {res.Server}, {req.Describe()}.");
                            break;
                        case CreateStreams:
                            tHs = swHs.ElapsedMilliseconds; int idx = 0;
                            if (sendUp) for (int i = 0; i < req.Streams; i++) streams.Add(await Connect(ip, port, cookie, true, StreamId(idx++), req, len, tk).ConfigureAwait(false));
                            if (recvDown) for (int i = 0; i < req.Streams; i++) streams.Add(await Connect(ip, port, cookie, false, StreamId(idx++), req, len, tk).ConfigureAwait(false));
                            tStreams = swHs.ElapsedMilliseconds;
                            break;
                        case TestStart:
                            break;
                        case TestRunning:
                            sw.Start();
                            var stop = new StopFlag();
                            foreach (var x in streams)
                                tasks.Add(x.Sender ? Task.Run(() => SendLoop(x, req, len, onBytes, stop, tk)) : Task.Run(() => RecvLoop(x, req, onBytes, dataCts.Token)));
                            try { await Task.Delay(TimeSpan.FromSeconds(req.Seconds), tk).ConfigureAwait(false); }
                            finally { stop.Set = true; }
                            await Task.WhenAll(tasks.Where((t, i) => streams[i].Sender)).ConfigureAwait(false);
                            await s.WriteAsync(new[] { unchecked((byte)TestEnd) }, tk).ConfigureAwait(false);
                            waitingFor = "i risultati del server dopo la fine della prova";
                            tRun = swHs.ElapsedMilliseconds;
                            break;
                        case ExchangeResults:
                            var secs = Math.Max(0.001, sw.Elapsed.TotalSeconds);
                            dataCts.Cancel();
                            try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
                            await WriteJson(s, ResultsJson(streams, secs), tk).ConfigureAwait(false);
                            waitingFor = "il JSON dei risultati del server";
                            var txt = await Timed(c => ReadJson(s, c), tk, StageTimeoutMs).ConfigureAwait(false);
                            server = JsonNode.Parse(txt);
                            Fill(res, streams, server, req, secs);
                            break;
                        case DisplayResults:
                            await s.WriteAsync(new[] { unchecked((byte)IperfDone) }, tk).ConfigureAwait(false);
                            // alpha16.4: chiusura ordinata: si attende che sia il server a chiudere il collegamento di controllo (ha finito di salvare la prova
                            // e sta per rimettersi in ascolto), poi si chiude; la prova successiva parte dopo un breve intervallo
                            try { using var fin = CancellationTokenSource.CreateLinkedTokenSource(ct); fin.CancelAfter(800); var junk = new byte[16]; while (await s.ReadAsync(junk, fin.Token).ConfigureAwait(false) > 0) { } } catch { }
                            log("iperf3: prova completata.");
                            // alpha16.5: dove vanno i secondi (collegamento, creazione flussi, prova, chiusura): scritto solo se la prova dura molto più del previsto
                            { long tot = swHs.ElapsedMilliseconds; if (tot > req.Seconds * 1000L + 1500) log($"iperf3: tempi — collegamento {tHs} ms, flussi {Math.Max(0, tStreams - tHs)} ms, prova {Math.Max(0, tRun - tStreams)} ms, scambio risultati e chiusura {Math.Max(0, tot - tRun)} ms (totale {tot} ms per {req.Seconds} s)."); }
                            return res;
                        case IperfDone:
                            return res;
                        case AccessDenied:
                            throw new IOException("Il server iperf3 è occupato con un'altra prova (accetta un client alla volta): riprovare tra poco.");
                        case ServerError:
                            var b = new byte[8]; await ReadExact(s, b, tk).ConfigureAwait(false);
                            int ie = BinaryPrimitives.ReadInt32BigEndian(b), en = BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(4));
                            throw new IOException($"Errore del server iperf3: {ServerErrorText(ie)} (errno {en}).");
                        case ServerTerminate:
                            throw new IOException("Il server iperf3 ha interrotto la prova.");
                        default:
                            throw new IOException("Messaggio iperf3 inatteso: " + StateName(st));
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException($"Il server iperf3 non risponde (tempo scaduto in attesa di: {waitingFor})."); }
            finally
            {
                dataCts.Cancel();
                foreach (var x in streams) { try { x.Tcp?.Dispose(); } catch { } try { x.Udp?.Dispose(); } catch { } }
                dataCts.Dispose();
                try { ctl.Dispose(); } catch { }
                LastEnd[key] = Environment.TickCount64;
            }
        }

        /// <summary>alpha16.7: durata (ms) dell'attesa «server non ancora pronto» dopo una prova precedente prima di scriverla nel giornale.</summary>
        internal const int ReadyQuietMs = 2500;
        /// <summary>alpha16.7: tempo massimo per ogni risposta di controllo del server (stato o JSON): in condizioni normali arriva in millisecondi.</summary>
        internal const int StageTimeoutMs = 10_000;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, long> LastEnd = new System.Collections.Concurrent.ConcurrentDictionary<string, long>();

        private static string Reason(Exception ex) => ex switch
        {
            OperationCanceledException => "nessuna risposta, tempo scaduto",
            SocketException se when se.SocketErrorCode == SocketError.ConnectionRefused => "porta chiusa",
            SocketException se => se.SocketErrorCode.ToString(),
            IOException io when io.InnerException is SocketException se2 => se2.SocketErrorCode == SocketError.ConnectionReset ? "collegamento azzerato dal server" : se2.SocketErrorCode.ToString(),
            _ => ex.Message
        };

        private static async Task<Flow> Connect(IPAddress ip, int port, byte[] cookie, bool sender, int id, Iperf3Request req, int len, CancellationToken tk)
        {
            var x = new Flow { Id = id, Sender = sender };
            if (!req.Udp)
            {
                var bsrc = SourceFor(ip);
                x.Tcp = bsrc != null ? new TcpClient(new IPEndPoint(bsrc, 0)) { NoDelay = false, SendBufferSize = 1 << 20, ReceiveBufferSize = 1 << 20 } : new TcpClient(ip.AddressFamily) { NoDelay = false, SendBufferSize = 1 << 20, ReceiveBufferSize = 1 << 20 };
                using (var to = CancellationTokenSource.CreateLinkedTokenSource(tk)) { to.CancelAfter(5000); await x.Tcp.ConnectAsync(ip, port, to.Token).ConfigureAwait(false); }
                await x.Tcp.GetStream().WriteAsync(cookie, tk).ConfigureAwait(false);
                return x;
            }
            x.Udp = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 4 << 20, SendBufferSize = 1 << 20 };
            var usrc = SourceFor(ip); if (usrc != null) x.Udp.Bind(new IPEndPoint(usrc, 0));
            x.Udp.Connect(new IPEndPoint(ip, port));
            var buf = new byte[2048];
            // alpha16.5: il primo datagramma di collegamento può perdersi (ARP, server che sta rimettendosi in ascolto): invece di attendere 3 s si ritenta ogni 0,5-1 s
            int[] udpMs = { 500, 500, 700, 1000, 1000, 1500, 1500 };
            for (int attempt = 0; attempt < udpMs.Length; attempt++)
            {
                await x.Udp.SendAsync(UdpConnectMsg, SocketFlags.None, tk).ConfigureAwait(false);
                using var to = CancellationTokenSource.CreateLinkedTokenSource(tk); to.CancelAfter(udpMs[attempt]);
                try
                {
                    for (int n = 0; n < 4; n++)
                    {
                        var r = await x.Udp.ReceiveAsync(buf, SocketFlags.None, to.Token).ConfigureAwait(false);
                        if (r == 4 && (buf.AsSpan(0, 4).SequenceEqual(UdpReply) || buf.AsSpan(0, 4).SequenceEqual(UdpReplyLegacy))) return x;
                    }
                }
                catch (OperationCanceledException) when (!tk.IsCancellationRequested) { }
            }
            throw new IOException("Il server iperf3 non ha risposto sul canale UDP: verificare il firewall (UDP " + port + ").");
        }

        private sealed class StopFlag { public volatile bool Set; }

        /// <summary>Invio fino allo stop: l'ultima scrittura si completa (niente annullamento a metà, che chiuderebbe il flusso con un errore sul server).</summary>
        private static async Task SendLoop(Flow x, Iperf3Request req, int len, Action<bool, int>? onBytes, StopFlag stop, CancellationToken ct)
        {
            var buf = new byte[len]; new Random(5).NextBytes(buf);
            if (!req.Udp)
            {
                var st = x.Tcp!.GetStream();
                try { while (!stop.Set && !ct.IsCancellationRequested) { await st.WriteAsync(buf, ct).ConfigureAwait(false); x.Bytes += len; onBytes?.Invoke(true, len); } }
                catch (OperationCanceledException) { } catch (IOException) { } catch (ObjectDisposedException) { }
                return;
            }
            var pps = req.BitrateBps / 8.0 / len;
            await Task.Factory.StartNew(() => UdpPacer.Run(pps, () => stop.Set || ct.IsCancellationRequested, () =>
            {
                var now = DateTimeOffset.UtcNow; var us = now.ToUnixTimeMilliseconds() * 1000 + (now.Ticks / 10) % 1000;
                BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)(us / 1_000_000)); BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4), (uint)(us % 1_000_000));
                BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8), (uint)(x.Packets + 1));
                try { x.Udp!.Send(buf, SocketFlags.None); x.Packets++; x.Bytes += len; onBytes?.Invoke(true, len); }
                catch (SocketException) { }   // buffer pieno: iperf3 non conta il pacchetto e lo ritenta con lo stesso numero
            }), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
        }

        private static async Task RecvLoop(Flow x, Iperf3Request req, Action<bool, int>? onBytes, CancellationToken ct)
        {
            var buf = new byte[256 * 1024];
            try
            {
                if (!req.Udp)
                {
                    var st = x.Tcp!.GetStream(); int n;
                    while ((n = await st.ReadAsync(buf, ct).ConfigureAwait(false)) > 0) { x.Bytes += n; onBytes?.Invoke(false, n); }
                    return;
                }
                await Task.Factory.StartNew(() =>
                {
                    x.Udp!.ReceiveTimeout = 200;
                    while (!ct.IsCancellationRequested)
                    {
                        int n;
                        try { n = x.Udp.Receive(buf); } catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut) { continue; } catch (SocketException) { if (ct.IsCancellationRequested) break; continue; } catch (ObjectDisposedException) { break; }
                        if (n < 12) continue;
                        var now = SpeedMath.NowUs();
                        long sendUs = BinaryPrimitives.ReadUInt32BigEndian(buf) * 1_000_000L + BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(4));
                        var seq = BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(8));
                        if (seq == 0) continue;
                        if (x.FirstUs == 0) x.FirstUs = now; x.LastUs = now;
                        x.Stats.Add(seq - 1, sendUs, now, n); x.Bytes += n; onBytes?.Invoke(false, n);
                    }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { } catch (IOException) { } catch (SocketException) { } catch (ObjectDisposedException) { }
        }

        internal static string ResultsJson(IEnumerable<Flow> streams, double secs)
        {
            var j = new JsonObject { ["cpu_util_total"] = 0.0, ["cpu_util_user"] = 0.0, ["cpu_util_system"] = 0.0, ["sender_has_retransmits"] = 0 };
            var arr = new JsonArray();
            foreach (var x in streams)
            {
                long packets = x.Sender ? x.Packets : (x.Stats.Received > 0 ? x.Stats.MaxSeq + 1L : 0);
                arr.Add(new JsonObject
                {
                    ["id"] = x.Id, ["bytes"] = x.Bytes, ["retransmits"] = -1, ["jitter"] = x.Sender ? 0.0 : x.Stats.JitterMs / 1000.0,
                    ["errors"] = x.Sender ? 0 : x.Stats.Lost(0), ["omitted_errors"] = 0, ["packets"] = packets, ["omitted_packets"] = 0,
                    ["start_time"] = 0.0, ["end_time"] = secs
                });
            }
            j["streams"] = arr;
            return j.ToJsonString();
        }

        private static void Fill(Iperf3Result res, List<Flow> streams, JsonNode? server, Iperf3Request req, double secs)
        {
            double D(JsonNode? n, string k, double def = 0) { try { var v = n?[k]; return v == null ? def : v.GetValue<double>(); } catch { return def; } }
            res.ServerCpu = D(server, "cpu_util_total", -1);
            try { res.Congestion = server?["congestion_used"]?.GetValue<string>() ?? ""; } catch { }
            var byId = new Dictionary<int, JsonNode>();
            if (server?["streams"] is JsonArray a) foreach (var n in a) if (n != null) byId[(int)D(n, "id")] = n;
            var up = streams.Where(x => x.Sender).ToList(); var down = streams.Where(x => !x.Sender).ToList();
            if (up.Count > 0)
            {
                var d = new Iperf3Direction { ReceiverSide = true };
                long bytes = 0; double end = 0, jit = 0; long lost = 0, pk = 0; bool all = true;
                foreach (var x in up)
                {
                    if (!byId.TryGetValue(x.Id, out var n)) { all = false; continue; }
                    bytes += (long)D(n, "bytes"); end = Math.Max(end, D(n, "end_time")); jit = Math.Max(jit, D(n, "jitter") * 1000); lost += (long)D(n, "errors"); pk += (long)D(n, "packets");
                }
                if (!all || bytes <= 0) { d.ReceiverSide = false; bytes = up.Sum(x => x.Bytes); end = secs; pk = up.Sum(x => x.Packets); }
                d.Bytes = bytes; d.Seconds = end > 0 ? end : secs; d.Mbps = SpeedMath.Mbps(bytes, d.Seconds);
                if (req.Udp) { d.Packets = Math.Max(pk, up.Sum(x => x.Packets)); d.Lost = lost; d.JitterMs = jit; d.LostPercent = d.Packets > 0 ? 100.0 * lost / d.Packets : 0; }
                res.Up = d;
            }
            if (down.Count > 0)
            {
                var d = new Iperf3Direction { ReceiverSide = true };
                long rt = 0; bool anyRt = false;
                foreach (var x in down) if (byId.TryGetValue(x.Id, out var n)) { var r = (long)D(n, "retransmits", -1); if (r >= 0) { rt += r; anyRt = true; } }
                d.Retransmits = anyRt ? rt : -1;
                d.Bytes = down.Sum(x => x.Bytes); d.Seconds = secs; d.Mbps = SpeedMath.Mbps(d.Bytes, secs);
                if (req.Udp)
                {
                    long sent = 0; foreach (var x in down) if (byId.TryGetValue(x.Id, out var n)) sent += (long)D(n, "packets");
                    long recv = down.Sum(x => x.Stats.Received), exp = Math.Max(sent, down.Sum(x => x.Stats.Received > 0 ? x.Stats.MaxSeq + 1L : 0));
                    d.Packets = exp; d.Lost = Math.Max(0, exp - recv); d.LostPercent = exp > 0 ? 100.0 * d.Lost / exp : 0;
                    d.OutOfOrder = down.Sum(x => x.Stats.OutOfOrder); d.JitterMs = down.Max(x => x.Stats.JitterMs);
                }
                res.Down = d;
            }
        }

        private static async Task<sbyte> ReadState(NetworkStream s, CancellationToken ct)
        {
            var b = new byte[1];
            var n = await s.ReadAsync(b, ct).ConfigureAwait(false);
            if (n == 0) throw new IOException("Il server iperf3 ha chiuso la connessione di controllo.");
            return unchecked((sbyte)b[0]);
        }

        private static async Task ReadExact(NetworkStream s, byte[] b, CancellationToken ct)
        {
            int off = 0;
            while (off < b.Length) { var n = await s.ReadAsync(b.AsMemory(off), ct).ConfigureAwait(false); if (n == 0) throw new IOException("Connessione di controllo chiusa."); off += n; }
        }

        internal static async Task WriteJson(NetworkStream s, string json, CancellationToken ct)
        {
            var body = Encoding.UTF8.GetBytes(json); var buf = new byte[4 + body.Length];
            BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)body.Length); body.CopyTo(buf, 4);
            await s.WriteAsync(buf, ct).ConfigureAwait(false);
        }

        /// <summary>Dimensione massima di un JSON del protocollo di controllo: 16 MiB (la lunghezza è a 32 bit ma il primo byte deve essere 0). I risultati di iperf3,
        /// anche con molti flussi e intervalli, sono di qualche KiB; un valore più alto significa che al posto della lunghezza è arrivato un byte di stato.</summary>
        internal const int MaxJsonBytes = (16 << 20) - 1;

        internal static async Task<string> ReadJson(NetworkStream s, CancellationToken ct)
        {
            var h = new byte[4]; await ReadExact(s, h, ct).ConfigureAwait(false);
            // alpha16.7: un byte di stato (0x0E DISPLAY_RESULTS, 0x0B SERVER_TERMINATE, 0xFE SERVER_ERROR...) al posto della lunghezza veniva letto come lunghezza
            // enorme («Risposta JSON troppo grande») e nascondeva la vera causa. Ora il messaggio del server viene interpretato e riportato.
            if (h[0] != 0) await ThrowUnexpected(s, h, ct).ConfigureAwait(false);
            var n = BinaryPrimitives.ReadUInt32BigEndian(h);
            if (n > MaxJsonBytes) throw new IOException($"Risposta JSON di iperf3 troppo grande ({n} byte).");
            var b = new byte[n]; await ReadExact(s, b, ct).ConfigureAwait(false);
            return Encoding.UTF8.GetString(b);
        }

        private static async Task ThrowUnexpected(NetworkStream s, byte[] h, CancellationToken ct)
        {
            var st = unchecked((sbyte)h[0]);
            if (st == ServerError)
            {
                var rest = new byte[5]; await ReadExact(s, rest, ct).ConfigureAwait(false);
                var all = new byte[8]; Array.Copy(h, 1, all, 0, 3); Array.Copy(rest, 0, all, 3, 5);
                int ie = BinaryPrimitives.ReadInt32BigEndian(all), en = BinaryPrimitives.ReadInt32BigEndian(all.AsSpan(4));
                throw new IOException($"Errore del server iperf3 durante lo scambio dei risultati: {ServerErrorText(ie)} (errno {en}).");
            }
            throw new IOException($"Il server iperf3 ha inviato «{StateName(st)}» al posto dei risultati (la prova è stata interrotta dal server).");
        }

        /// <summary>Esegue un'attesa con un tempo massimo proprio, senza toccare il token principale.</summary>
        private static async Task<T> Timed<T>(Func<CancellationToken, Task<T>> f, CancellationToken tk, int ms)
        {
            using var c = CancellationTokenSource.CreateLinkedTokenSource(tk); c.CancelAfter(ms);
            return await f(c.Token).ConfigureAwait(false);
        }
    }
}
