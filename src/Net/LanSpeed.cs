// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>Parametri di una prova LAN (validati: durata 1-60 s, 1-8 flussi, UDP 1-5000 Mbit/s, pacchetti 64-1472 byte).</summary>
    public sealed class LanRequest
    {
        public bool Udp; public int Seconds = 10; public int Streams = 4; public int BitrateMbps = 100; public bool Reverse; public int PacketSize = 1200;
        public List<string> Validate()
        {
            var e = new List<string>();
            if (Seconds < 1 || Seconds > 60) e.Add("Durata fra 1 e 60 secondi.");
            if (Streams < 1 || Streams > 8) e.Add("Flussi fra 1 e 8.");
            if (Udp && (BitrateMbps < 1 || BitrateMbps > 5000)) e.Add("Velocità UDP fra 1 e 5000 Mbit/s.");
            if (Udp && (PacketSize < 64 || PacketSize > 1472)) e.Add("Pacchetti UDP fra 64 e 1472 byte (1472 = MTU 1500 senza frammentazione).");
            return e;
        }
        public string Describe() => (Udp ? $"UDP {BitrateMbps} Mbit/s, pacchetti da {PacketSize} byte" : $"TCP, {Streams} flussi") + $", {Seconds} s, " + (Reverse ? "dal server al client" : "dal client al server");
    }

    public sealed class LanResult
    {
        public string Server = ""; public LanRequest Request = new LanRequest(); public DateTime Started = DateTime.Now;
        public double Mbps; public long Bytes; public double Seconds; public List<double> PerSecond = new List<double>();
        public long Sent, Received, Lost, OutOfOrder, Duplicates; public double LostPercent, JitterMs;
        public string Summary => Request.Udp
            ? $"{SpeedMath.F(Mbps)} Mbit/s · jitter {SpeedMath.F(JitterMs, "0.000")} ms · persi {Lost}/{Sent} ({SpeedMath.F(LostPercent, "0.00")}%) · fuori ordine {OutOfOrder}"
            : $"{SpeedMath.F(Mbps)} Mbit/s ({Request.Streams} flussi TCP, {SpeedMath.F(Seconds, "0.0")} s)";
    }

    /// <summary>
    /// Protocollo proprio «NKLAN1» per la misura in LAN fra due istanze di iSINAPSi networKING (NON compatibile con iperf3 e senza codice iperf).
    /// Controllo su TCP (righe di testo), dati su TCP o UDP sulla stessa porta. Ogni sessione richiede il token mostrato sul server
    /// (8 caratteri casuali da RandomNumberGenerator, confronto a tempo costante); dopo 5 token errati il server si ferma.
    /// Datagramma UDP: "NKU1" | tipo (1 = dati, 2 = saluto) | sessione u32 | sequenza u32 | invio µs i64 | riempimento (big endian).
    /// </summary>
    public static class LanProto
    {
        public const string Magic = "NKLAN1";
        public const int DefaultPort = 5299;
        public const int HeaderSize = 21;
        private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";   // senza 0/O, 1/I/L

        public static string NewToken()
        {
            var sb = new StringBuilder(8);
            for (int i = 0; i < 8; i++) sb.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
            return sb.ToString();
        }

        public static string NormalizeToken(string? t) => new string((t ?? "").Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

        public static bool TokenEquals(string? expected, string? given)
        {
            var a = Encoding.ASCII.GetBytes(NormalizeToken(expected)); var b = Encoding.ASCII.GetBytes(NormalizeToken(given));
            return a.Length > 0 && a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
        }

        public static string Hello(string token, LanRequest r) =>
            string.Join(" ", Magic, "HELLO", NormalizeToken(token), r.Udp ? "udp" : "tcp", r.Seconds, r.Streams, r.BitrateMbps, r.Reverse ? 1 : 0, r.PacketSize);

        public static bool TryParseHello(string? line, out string token, out LanRequest req, out string error)
        {
            token = ""; req = new LanRequest(); error = "";
            var f = (line ?? "").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length != 9 || f[0] != Magic || f[1] != "HELLO") { error = "richiesta non valida"; return false; }
            token = f[2];
            if (f[3] != "tcp" && f[3] != "udp") { error = "protocollo non valido"; return false; }
            int I(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1;
            req = new LanRequest { Udp = f[3] == "udp", Seconds = I(f[4]), Streams = I(f[5]), BitrateMbps = I(f[6]), Reverse = f[7] == "1", PacketSize = I(f[8]) };
            var e = req.Validate();
            if (e.Count > 0) { error = string.Join(" ", e); return false; }
            return true;
        }

        public static void WriteDatagram(Span<byte> b, byte type, uint sid, uint seq, long sendUs)
        {
            b[0] = (byte)'N'; b[1] = (byte)'K'; b[2] = (byte)'U'; b[3] = (byte)'1'; b[4] = type;
            BinaryPrimitives.WriteUInt32BigEndian(b.Slice(5), sid); BinaryPrimitives.WriteUInt32BigEndian(b.Slice(9), seq); BinaryPrimitives.WriteInt64BigEndian(b.Slice(13), sendUs);
        }

        public static bool TryReadDatagram(ReadOnlySpan<byte> b, out byte type, out uint sid, out uint seq, out long sendUs)
        {
            type = 0; sid = 0; seq = 0; sendUs = 0;
            if (b.Length < HeaderSize || b[0] != 'N' || b[1] != 'K' || b[2] != 'U' || b[3] != '1') return false;
            type = b[4]; sid = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(5)); seq = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(9)); sendUs = BinaryPrimitives.ReadInt64BigEndian(b.Slice(13));
            return type == 1 || type == 2;
        }

        internal static long NowUs() => Stopwatch.GetTimestamp() * 1_000_000 / Stopwatch.Frequency;

        internal static async Task<string?> ReadLineAsync(Stream s, CancellationToken ct, int max = 512)
        {
            var buf = new List<byte>(); var one = new byte[1];
            while (buf.Count < max)
            {
                var n = await s.ReadAsync(one.AsMemory(0, 1), ct).ConfigureAwait(false);
                if (n == 0) return buf.Count > 0 ? Encoding.ASCII.GetString(buf.ToArray()) : null;
                if (one[0] == '\n') return Encoding.ASCII.GetString(buf.ToArray()).TrimEnd('\r');
                buf.Add(one[0]);
            }
            throw new IOException("riga troppo lunga");
        }

        internal static Task WriteLineAsync(Stream s, string line, CancellationToken ct) => s.WriteAsync(Encoding.ASCII.GetBytes(line + "\n"), ct).AsTask();

        /// <summary>Invio UDP a velocità costante (a raffiche ogni ~1 ms per recuperare il ritardo del timer).</summary>
        internal static async Task<long> SendUdpAsync(Socket sock, EndPoint? to, uint sid, LanRequest r, CancellationToken ct)
        {
            var size = r.PacketSize; var buf = new byte[size];
            var pps = r.BitrateMbps * 1_000_000.0 / 8.0 / size;
            var end = TimeSpan.FromSeconds(r.Seconds); var sw = Stopwatch.StartNew(); long seq = 0;
            // alpha9-test: ritmo costante su un thread dedicato (UdpPacer) al posto delle raffiche ogni Task.Delay(1)
            await Task.Factory.StartNew(() => UdpPacer.Run(pps, () => sw.Elapsed >= end || ct.IsCancellationRequested, () =>
            {
                WriteDatagram(buf, 1, sid, (uint)seq, NowUs());
                try { if (to != null) sock.SendTo(buf, SocketFlags.None, to); else sock.Send(buf, SocketFlags.None); }
                catch (SocketException) { }   // buffer pieno (WSAENOBUFS): il pacchetto conta come inviato e perso
                seq++;
            }), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
            return seq;
        }

        /// <summary>Ricezione UDP fino a deadline; restituisce le statistiche.</summary>
        internal static async Task<(UdpStats stats, double seconds)> ReceiveUdpAsync(Socket sock, uint sid, Func<bool> done, TimeSpan max, CancellationToken ct)
        {
            var st = new UdpStats(); var buf = new byte[2048]; long firstUs = 0, lastUs = 0;
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < max && !ct.IsCancellationRequested && !done())
            {
                using var to = CancellationTokenSource.CreateLinkedTokenSource(ct); to.CancelAfter(200);
                SocketReceiveFromResult rr;
                try { rr = await sock.ReceiveFromAsync(buf, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), to.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { continue; }
                catch (SocketException) { continue; }
                var now = NowUs();
                if (!TryReadDatagram(buf.AsSpan(0, rr.ReceivedBytes), out var type, out var s, out var seq, out var sendUs) || type != 1 || s != sid) continue;
                if (st.Received == 0) firstUs = now;
                lastUs = now;
                st.Add(seq, sendUs, now, rr.ReceivedBytes);
            }
            return (st, Math.Max(0.001, (lastUs - firstUs) / 1_000_000.0));
        }
    }

    /// <summary>
    /// Server temporaneo: ascolta solo finché è avviato (Stop, fine del timeout di inattività o chiusura del programma). Nessun servizio,
    /// nessun avvio automatico, una sessione alla volta. La regola del firewall NON è gestita qui: la apre l'utente su richiesta (UAC).
    /// </summary>
    public sealed class LanSpeedServer : IDisposable
    {
        public string Token { get; }
        public int Port { get; private set; }
        public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(10);
        public event Action<string>? Log;
        public event Action? Stopped;
        public bool Running => !_cts.IsCancellationRequested;
        public int BadTokens => _bad;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();
        private TcpListener? _tcp; private Socket? _udp;
        private int _bad; private int _busy; private DateTime _lastActivity = DateTime.Now;
        private readonly ConcurrentDictionary<uint, Session> _sessions = new ConcurrentDictionary<uint, Session>();

        private sealed class Session
        {
            public uint Id; public LanRequest Req = new LanRequest(); public int Expected; public readonly List<TcpClient> Data = new List<TcpClient>();
            public readonly TaskCompletionSource AllConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            public UdpStats Udp = new UdpStats(); public long FirstUs, LastUs; public EndPoint? Peer;
            public readonly TaskCompletionSource PeerKnown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            public bool Receiving;
        }

        public LanSpeedServer(string? token = null) { Token = LanProto.NormalizeToken(token ?? LanProto.NewToken()); }

        /// <summary>Avvia TCP e UDP sulla porta (0 = porta libera scelta dal sistema, per i test).</summary>
        public void Start(int port, IPAddress? bind = null)
        {
            var ip = bind ?? IPAddress.Any;
            _tcp = new TcpListener(ip, port); _tcp.Start();
            Port = ((IPEndPoint)_tcp.LocalEndpoint).Port;
            _udp = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            _udp.ReceiveBufferSize = 4 * 1024 * 1024;
            _udp.Bind(new IPEndPoint(ip, Port));
            Say($"Server avviato sulla porta {Port} (TCP e UDP). Token: {Token}. Si ferma con Stop o dopo {IdleTimeout.TotalMinutes:0} minuti senza prove.");
            _ = AcceptLoop(); _ = UdpLoop(); _ = IdleLoop();
        }

        private void Say(string s) { try { Log?.Invoke($"[{DateTime.Now:HH:mm:ss}] {s}"); } catch { } }

        public void Stop(string why = "fermato dall'utente")
        {
            if (_cts.IsCancellationRequested) return;
            _cts.Cancel();
            try { _tcp?.Stop(); } catch { }
            try { _udp?.Dispose(); } catch { }
            foreach (var s in _sessions.Values) foreach (var c in s.Data) try { c.Dispose(); } catch { }
            Say("Server fermato: " + why + ".");
            try { Stopped?.Invoke(); } catch { }
        }

        public void Dispose() => Stop("chiusura");

        private async Task IdleLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                try { await Task.Delay(1000, _cts.Token).ConfigureAwait(false); } catch { return; }
                if (_busy == 0 && DateTime.Now - _lastActivity > IdleTimeout) { Stop("nessuna prova per " + IdleTimeout.TotalMinutes.ToString("0", CultureInfo.InvariantCulture) + " minuti"); return; }
            }
        }

        private async Task AcceptLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await _tcp!.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false); } catch { return; }
                _ = Handle(c);
            }
        }

        private async Task Handle(TcpClient c)
        {
            var peer = c.Client.RemoteEndPoint?.ToString() ?? "?";
            var keep = false;
            try
            {
                c.NoDelay = true;
                var s = c.GetStream();
                using var first = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token); first.CancelAfter(5000);
                var line = await LanProto.ReadLineAsync(s, first.Token).ConfigureAwait(false) ?? "";
                if (line.StartsWith(LanProto.Magic + " DATA ", StringComparison.Ordinal))
                {
                    if (uint.TryParse(line.Substring(LanProto.Magic.Length + 6).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var sid) && _sessions.TryGetValue(sid, out var ses))
                    {
                        lock (ses.Data) { if (ses.Data.Count < ses.Expected) { ses.Data.Add(c); keep = true; if (ses.Data.Count == ses.Expected) ses.AllConnected.TrySetResult(); } }
                    }
                    return;
                }
                if (!LanProto.TryParseHello(line, out var token, out var req, out var err))
                {
                    await LanProto.WriteLineAsync(s, "ERR " + (err.Length > 0 ? err : "richiesta non valida"), _cts.Token).ConfigureAwait(false);
                    Say($"Richiesta non valida da {peer}."); return;
                }
                if (!LanProto.TokenEquals(Token, token))
                {
                    var n = Interlocked.Increment(ref _bad);
                    await Task.Delay(800).ConfigureAwait(false);   // rallenta i tentativi
                    await LanProto.WriteLineAsync(s, "ERR token errato", _cts.Token).ConfigureAwait(false);
                    Say($"Token errato da {peer} ({n}/5).");
                    if (n >= 5) Stop("5 token errati");
                    return;
                }
                if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) { await LanProto.WriteLineAsync(s, "ERR server occupato in un'altra prova", _cts.Token).ConfigureAwait(false); return; }
                try { await RunSession(c, s, req, peer).ConfigureAwait(false); }
                finally { _lastActivity = DateTime.Now; Interlocked.Exchange(ref _busy, 0); }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException)) { Say($"Prova da {peer} interrotta: {ex.Message}"); }
            catch (OperationCanceledException) { }
            finally { if (!keep) try { c.Dispose(); } catch { } }
        }

        private async Task RunSession(TcpClient ctl, NetworkStream s, LanRequest req, string peer)
        {
            var ses = new Session { Id = (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue), Req = req, Expected = req.Udp ? 0 : req.Streams };
            _sessions[ses.Id] = ses;
            Say($"Prova da {peer}: {req.Describe()}.");
            using var lim = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token); lim.CancelAfter(TimeSpan.FromSeconds(req.Seconds + 30));
            var ct = lim.Token;
            try
            {
                await LanProto.WriteLineAsync(s, "OK " + ses.Id.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
                if (!req.Udp)
                {
                    await ses.AllConnected.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    await LanProto.WriteLineAsync(s, "GO", ct).ConfigureAwait(false);
                    if (!req.Reverse)
                    {
                        var (bytes, secs, per) = await TcpReceive(ses.Data, TimeSpan.FromSeconds(req.Seconds + 5), ct).ConfigureAwait(false);
                        await LanProto.WriteLineAsync(s, $"RES tcp {bytes} {(long)(secs * 1000)} {string.Join(",", per.Select(p => p.ToString("0.###", CultureInfo.InvariantCulture)))}", ct).ConfigureAwait(false);
                        Say($"Ricevuti {SpeedMath.F(SpeedMath.Mbps(bytes, secs))} Mbit/s da {peer}.");
                    }
                    else
                    {
                        await TcpSend(ses.Data, req.Seconds, ct).ConfigureAwait(false);
                        await LanProto.WriteLineAsync(s, "END", ct).ConfigureAwait(false);
                        Say($"Inviati dati a {peer} per {req.Seconds} s.");
                    }
                }
                else if (!req.Reverse)
                {
                    ses.Receiving = true;
                    await LanProto.WriteLineAsync(s, "GO", ct).ConfigureAwait(false);
                    var line = await LanProto.ReadLineAsync(s, ct).ConfigureAwait(false) ?? "";   // DONE <inviati>
                    await Task.Delay(500, ct).ConfigureAwait(false);   // ritardatari
                    ses.Receiving = false;
                    long sent = 0; var f = line.Split(' ');
                    if (f.Length == 2 && f[0] == "DONE") long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out sent);
                    var st = ses.Udp; var secs = Math.Max(0.001, (ses.LastUs - ses.FirstUs) / 1_000_000.0);
                    await LanProto.WriteLineAsync(s, string.Join(" ", "RES", "udp", st.Received, sent, st.Lost(sent), st.OutOfOrder, st.Duplicates, ((long)st.JitterUs).ToString(CultureInfo.InvariantCulture), st.Bytes, (long)(secs * 1000)), ct).ConfigureAwait(false);
                    Say($"UDP da {peer}: ricevuti {st.Received}/{sent}, jitter {SpeedMath.F(st.JitterMs, "0.000")} ms.");
                }
                else
                {
                    await ses.PeerKnown.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                    await LanProto.WriteLineAsync(s, "GO", ct).ConfigureAwait(false);
                    var sent = await LanProto.SendUdpAsync(_udp!, ses.Peer, ses.Id, req, ct).ConfigureAwait(false);
                    await LanProto.WriteLineAsync(s, "DONE " + sent.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
                    Say($"Inviati {sent} pacchetti UDP a {ses.Peer}.");
                }
            }
            finally
            {
                _sessions.TryRemove(ses.Id, out _);
                foreach (var c in ses.Data) try { c.Dispose(); } catch { }
            }
        }

        private async Task UdpLoop()
        {
            var buf = new byte[2048];
            while (!_cts.IsCancellationRequested)
            {
                SocketReceiveFromResult rr;
                try { rr = await _udp!.ReceiveFromAsync(buf, SocketFlags.None, new IPEndPoint(_udp.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0), _cts.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { continue; }   // ICMP port unreachable (WSAECONNRESET) su Windows
                var now = LanProto.NowUs();
                if (!LanProto.TryReadDatagram(buf.AsSpan(0, rr.ReceivedBytes), out var type, out var sid, out var seq, out var sendUs)) continue;
                if (!_sessions.TryGetValue(sid, out var ses) || !ses.Req.Udp) continue;
                if (type == 2 && ses.Req.Reverse) { ses.Peer = rr.RemoteEndPoint; ses.PeerKnown.TrySetResult(); continue; }
                if (type == 1 && !ses.Req.Reverse && ses.Receiving)
                {
                    if (ses.Udp.Received == 0) ses.FirstUs = now;
                    ses.LastUs = now;
                    ses.Udp.Add(seq, sendUs, now, rr.ReceivedBytes);
                }
            }
        }

        internal static async Task<(long bytes, double secs, List<double> perSecond)> TcpReceive(List<TcpClient> conns, TimeSpan max, CancellationToken ct, Action<int>? onBytes = null)
        {
            long total = 0; var buckets = new ConcurrentDictionary<int, long>();
            var sw = Stopwatch.StartNew(); long lastTicks = 0;
            using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct); lim.CancelAfter(max);
            await Task.WhenAll(conns.Select(async c =>
            {
                var buf = new byte[128 * 1024]; var st = c.GetStream();
                try
                {
                    int n;
                    while ((n = await st.ReadAsync(buf, lim.Token).ConfigureAwait(false)) > 0)
                    {
                        Interlocked.Add(ref total, n); onBytes?.Invoke(n);
                        buckets.AddOrUpdate((int)sw.Elapsed.TotalSeconds, n, (_, v) => v + n);
                        Interlocked.Exchange(ref lastTicks, sw.ElapsedTicks);
                    }
                }
                catch (OperationCanceledException) { }
                catch (IOException) { }
            })).ConfigureAwait(false);
            var secs = Math.Max(0.001, (double)Interlocked.Read(ref lastTicks) / Stopwatch.Frequency);
            var per = Enumerable.Range(0, (int)Math.Ceiling(secs)).Select(i => SpeedMath.Mbps(buckets.TryGetValue(i, out var b) ? b : 0, Math.Min(1.0, secs - i))).ToList();
            return (Interlocked.Read(ref total), secs, per);
        }

        internal static async Task TcpSend(List<TcpClient> conns, int seconds, CancellationToken ct, Action<int>? onBytes = null)
        {
            var data = new byte[128 * 1024]; new Random(3).NextBytes(data);
            using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct); lim.CancelAfter(TimeSpan.FromSeconds(seconds));
            await Task.WhenAll(conns.Select(async c =>
            {
                var st = c.GetStream();
                try { while (!lim.IsCancellationRequested) { await st.WriteAsync(data, lim.Token).ConfigureAwait(false); onBytes?.Invoke(data.Length); } }
                catch (OperationCanceledException) { }
                catch (IOException) { }
                try { c.Client.Shutdown(SocketShutdown.Send); } catch { }
            })).ConfigureAwait(false);
        }
    }

    /// <summary>Client della prova LAN: si collega al server indicato con il token che il server mostra.</summary>
    public static class LanSpeedClient
    {
        public static async Task<LanResult> RunAsync(string host, int port, string token, LanRequest req, Action<string> log, CancellationToken ct, Action<bool, int>? onBytes = null)
        {
            var e = req.Validate(); if (e.Count > 0) throw new ArgumentException(string.Join(" ", e));
            var addrs = IPAddress.TryParse(host, out var ip0) ? new[] { ip0 } : await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
            var ip = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.First();
            var res = new LanResult { Server = $"{ip}:{port}", Request = req, Started = DateTime.Now };
            using var ctl = new TcpClient(ip.AddressFamily) { NoDelay = true };
            using (var to = CancellationTokenSource.CreateLinkedTokenSource(ct)) { to.CancelAfter(5000); await ctl.ConnectAsync(ip, port, to.Token).ConfigureAwait(false); }
            var s = ctl.GetStream();
            using var lim = CancellationTokenSource.CreateLinkedTokenSource(ct); lim.CancelAfter(TimeSpan.FromSeconds(req.Seconds + 40));
            var tk = lim.Token;
            await LanProto.WriteLineAsync(s, LanProto.Hello(token, req), tk).ConfigureAwait(false);
            var ok = await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false) ?? "";
            if (ok.StartsWith("ERR ")) throw new IOException("Il server ha rifiutato la prova: " + ok.Substring(4));
            if (!ok.StartsWith("OK ") || !uint.TryParse(ok.Substring(3), NumberStyles.None, CultureInfo.InvariantCulture, out var sid)) throw new IOException("Risposta non valida dal server: " + ok);
            log($"Collegato a {res.Server}: {req.Describe()}.");
            if (!req.Udp)
            {
                var data = new List<TcpClient>();
                try
                {
                    for (int i = 0; i < req.Streams; i++)
                    {
                        var c = new TcpClient(ip.AddressFamily) { NoDelay = true };
                        data.Add(c);
                        await c.ConnectAsync(ip, port, tk).ConfigureAwait(false);
                        await LanProto.WriteLineAsync(c.GetStream(), LanProto.Magic + " DATA " + sid.ToString(CultureInfo.InvariantCulture), tk).ConfigureAwait(false);
                    }
                    var go = await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false);
                    if (go != "GO") throw new IOException("Il server non ha avviato la prova: " + go);
                    if (!req.Reverse)
                    {
                        await LanSpeedServer.TcpSend(data, req.Seconds, tk, onBytes == null ? null : n => onBytes(true, n)).ConfigureAwait(false);
                        var r = await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false) ?? "";
                        var f = r.Split(' ');
                        if (f.Length < 4 || f[0] != "RES" || f[1] != "tcp") throw new IOException("Risultato non valido: " + r);
                        res.Bytes = long.Parse(f[2], CultureInfo.InvariantCulture); res.Seconds = long.Parse(f[3], CultureInfo.InvariantCulture) / 1000.0;
                        if (f.Length > 4 && f[4].Length > 0) res.PerSecond = f[4].Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToList();
                    }
                    else
                    {
                        var (bytes, secs, per) = await LanSpeedServer.TcpReceive(data, TimeSpan.FromSeconds(req.Seconds + 5), tk, onBytes == null ? null : n => onBytes(false, n)).ConfigureAwait(false);
                        res.Bytes = bytes; res.Seconds = secs; res.PerSecond = per;
                        await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false);   // END
                    }
                    res.Mbps = SpeedMath.Mbps(res.Bytes, res.Seconds);
                }
                finally { foreach (var c in data) c.Dispose(); }
            }
            else
            {
                using var udp = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 4 * 1024 * 1024 };
                udp.Connect(new IPEndPoint(ip, port));
                if (!req.Reverse)
                {
                    var go = await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false);
                    if (go != "GO") throw new IOException("Il server non ha avviato la prova: " + go);
                    var sent = await LanProto.SendUdpAsync(udp, null, sid, req, tk).ConfigureAwait(false);
                    await LanProto.WriteLineAsync(s, "DONE " + sent.ToString(CultureInfo.InvariantCulture), tk).ConfigureAwait(false);
                    var r = await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false) ?? "";
                    var f = r.Split(' ');
                    if (f.Length != 10 || f[0] != "RES" || f[1] != "udp") throw new IOException("Risultato non valido: " + r);
                    long L(int i) => long.Parse(f[i], CultureInfo.InvariantCulture);
                    res.Received = L(2); res.Sent = L(3); res.Lost = L(4); res.OutOfOrder = L(5); res.Duplicates = L(6); res.JitterMs = L(7) / 1000.0; res.Bytes = L(8); res.Seconds = Math.Max(0.001, L(9) / 1000.0);
                    res.LostPercent = res.Sent > 0 ? 100.0 * res.Lost / res.Sent : 0;
                }
                else
                {
                    var hello = new byte[LanProto.HeaderSize];
                    LanProto.WriteDatagram(hello, 2, sid, 0, 0);
                    for (int i = 0; i < 3; i++) await udp.SendAsync(hello, SocketFlags.None, tk).ConfigureAwait(false);
                    var helloLoop = Task.Run(async () => { for (int i = 0; i < 20; i++) { try { await Task.Delay(300, tk).ConfigureAwait(false); await udp.SendAsync(hello, SocketFlags.None, tk).ConfigureAwait(false); } catch { return; } } });
                    var go = await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false);
                    if (go != "GO") throw new IOException("Il server non ha avviato la prova: " + go);
                    string? doneLine = null;
                    var reader = Task.Run(async () => { doneLine = await LanProto.ReadLineAsync(s, tk).ConfigureAwait(false); });
                    var finishAt = DateTime.MaxValue;
                    var (st, secs) = await LanProto.ReceiveUdpAsync(udp, sid, () => { if (reader.IsCompleted && finishAt == DateTime.MaxValue) finishAt = DateTime.Now.AddMilliseconds(500); return DateTime.Now > finishAt; }, TimeSpan.FromSeconds(req.Seconds + 10), tk).ConfigureAwait(false);
                    await reader.ConfigureAwait(false);
                    long sent = 0; var f = (doneLine ?? "").Split(' ');
                    if (f.Length == 2 && f[0] == "DONE") long.TryParse(f[1], NumberStyles.None, CultureInfo.InvariantCulture, out sent);
                    res.Sent = sent; res.Received = st.Received; res.Lost = st.Lost(sent); res.OutOfOrder = st.OutOfOrder; res.Duplicates = st.Duplicates; res.JitterMs = st.JitterMs;
                    res.Bytes = st.Bytes; res.Seconds = secs; res.LostPercent = st.LostPercent(sent);
                }
                res.Mbps = SpeedMath.Mbps(res.Bytes, res.Seconds);
            }
            log("Risultato: " + res.Summary);
            return res;
        }
    }
}
