// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>Riepilogo di una prova servita dal terminatore (upload = client→server, download = server→client).</summary>
    public sealed class Iperf3ServedTest
    {
        public DateTime Started = DateTime.Now, Finished;
        public string Client = "", ClientVersion = "", Error = "";
        public bool Udp, Reverse, Bidir; public int Streams, Seconds, Length; public long BitrateBps;
        public double UpMbps = -1, DownMbps = -1, UpLossPct = -1, UpJitterMs = -1;
        public long UpBytes, DownBytes, UpPackets, UpLost;
        public bool Ok => Error.Length == 0;
        public string Mode => (Udp ? "UDP" : "TCP") + (Bidir ? " nei due sensi" : Reverse ? " inversa (-R)" : "") + $" · {Streams} flussi · {Seconds} s";
        public string Summary()
        {
            if (!Ok) return $"{Client}: {Mode} — interrotta: {Error}";
            var p = new List<string>();
            if (UpMbps >= 0) p.Add($"upload (client→server di test) {SpeedMath.F(UpMbps)} Mbit/s" + (Udp && UpLossPct >= 0 ? $", persi {SpeedMath.F(UpLossPct, "0.000")}%, jitter {SpeedMath.F(UpJitterMs, "0.000")} ms" : ""));
            if (DownMbps >= 0) p.Add($"download (server di test→client) {SpeedMath.F(DownMbps)} Mbit/s");
            return $"{Client}: {Mode} — " + string.Join(" · ", p);
        }
    }

    /// <summary>
    /// Server compatibile con il protocollo di iperf3 («iperf3 -s», porta 5201) scritto da zero, senza codice né binari di iperf3:
    /// TCP e UDP, inversa (-R), nei due sensi (--bidir), flussi paralleli (-P), contatori UDP a 32 o 64 bit. Una prova alla volta
    /// (come iperf3: chi arriva durante una prova riceve ACCESS_DENIED). Stesso dialogo usato da Iperf3Client:
    /// cookie di 37 byte, PARAM_EXCHANGE 9 + JSON, CREATE_STREAMS 10, TEST_START 1, TEST_RUNNING 2, TEST_END 4 dal client,
    /// EXCHANGE_RESULTS 13 (prima il JSON del client, poi quello del server), DISPLAY_RESULTS 14, IPERF_DONE 16.
    /// Flussi: prima quelli in cui il server riceve, poi quelli in cui trasmette; id 1, 3, 4, 5… come iperf3.
    /// UDP: datagramma di connessione di 4 byte da ogni flusso del client, risposta 987654321 (accettata da tutte le versioni).
    /// </summary>
    public sealed class Iperf3Server : IDisposable
    {
        public int Port { get; private set; }
        public bool Running => _cts != null;
        public event Action<string>? Log;
        /// <summary>Byte ricevuti (upload) e inviati (download) dall'avvio: per il grafico dal vivo.</summary>
        public long RxBytes => Interlocked.Read(ref _rx);
        public long TxBytes => Interlocked.Read(ref _tx);
        public event Action<Iperf3ServedTest>? TestStarted, TestFinished;
        public Iperf3ServedTest? Current => _active?.Info;
        /// <summary>Tempo massimo di una prova accettata (secondi).</summary>
        public int MaxSeconds = 3600;

        private TcpListener? _tcp; private Socket? _udp;
        private CancellationTokenSource? _cts;
        private long _rx, _tx;
        private Session? _active;
        private readonly object _lock = new object();

        private static readonly byte[] UdpReplyLegacy = { 0xB1, 0x68, 0xDE, 0x3A };   // 987654321 little endian, come iperf3 su x86/ARM

        private sealed class Stream
        {
            public int Id; public bool ServerSends; public TcpClient? Tcp; public EndPoint? UdpPeer;
            public long Bytes, Packets; public readonly UdpStats Stats = new UdpStats();
        }

        private sealed class Session
        {
            public byte[] Cookie = Array.Empty<byte>();
            public Iperf3ServedTest Info = new Iperf3ServedTest();
            public volatile bool Awaiting;
            public int Expected, RecvCount;
            public bool Udp, Counters64;
            public readonly List<Stream> Streams = new List<Stream>();
            public readonly Dictionary<string, Stream> ByPeer = new Dictionary<string, Stream>();
            public TaskCompletionSource AllConnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            public volatile bool Stop, Finishing;
            public CancellationTokenSource Cts = new CancellationTokenSource();
        }

        public void Start(int port = Iperf3Client.DefaultPort, IPAddress? bind = null)
        {
            if (_cts != null) return;
            bind ??= IPAddress.IPv6Any;
            var tcp = new TcpListener(bind, port);
            if (bind.AddressFamily == AddressFamily.InterNetworkV6) tcp.Server.DualMode = true;
            tcp.Start(64);
            Port = ((IPEndPoint)tcp.LocalEndpoint).Port;
            var udp = new Socket(bind.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 4 << 20, SendBufferSize = 4 << 20 };
            if (bind.AddressFamily == AddressFamily.InterNetworkV6) udp.DualMode = true;
            try { if (OperatingSystem.IsWindows()) udp.IOControl(-1744830452 /* SIO_UDP_CONNRESET */, new byte[] { 0 }, null); } catch { }
            udp.Bind(new IPEndPoint(bind, Port));
            _tcp = tcp; _udp = udp; _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => AcceptLoop(tcp, ct));
            new Thread(() => UdpLoop(udp, ct)) { IsBackground = true, Name = "iperf3-udp" }.Start();
            Say($"In ascolto sulla porta {Port} (TCP e UDP), compatibile con iperf3.");
        }

        public void Stop()
        {
            var c = _cts; if (c == null) return;
            _cts = null;
            try { c.Cancel(); } catch { }
            lock (_lock) { if (_active != null) { _active.Stop = true; try { _active.Cts.Cancel(); } catch { } } }
            try { _tcp?.Stop(); } catch { }
            try { _udp?.Dispose(); } catch { }
            _tcp = null; _udp = null;
            Say("Server fermato.");
        }
        public void Dispose() => Stop();

        private void Say(string s) { try { Log?.Invoke(DateTime.Now.ToString("HH:mm:ss") + "  " + s); } catch { } }

        internal static string Peer(EndPoint? ep)
        {
            if (ep is IPEndPoint ip) { var a = ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address; return a.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{a}]:{ip.Port}" : $"{a}:{ip.Port}"; }
            return ep?.ToString() ?? "?";
        }
        private static string Host(EndPoint? ep) { if (ep is IPEndPoint ip) { var a = ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address; return a.ToString(); } return "?"; }

        private async Task AcceptLoop(TcpListener l, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await l.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
                catch { if (ct.IsCancellationRequested) return; await Task.Delay(50).ConfigureAwait(false); continue; }
                _ = Task.Run(() => Incoming(c, ct));
            }
        }

        private static async Task<bool> ReadExact(NetworkStream s, byte[] b, CancellationToken ct)
        {
            int off = 0;
            while (off < b.Length) { var n = await s.ReadAsync(b.AsMemory(off), ct).ConfigureAwait(false); if (n == 0) return false; off += n; }
            return true;
        }

        private async Task Incoming(TcpClient c, CancellationToken ct)
        {
            c.NoDelay = true;
            var cookie = new byte[37];
            try
            {
                using (var to = CancellationTokenSource.CreateLinkedTokenSource(ct)) { to.CancelAfter(10000); if (!await ReadExact(c.GetStream(), cookie, to.Token).ConfigureAwait(false)) { c.Dispose(); return; } }
            }
            catch { c.Dispose(); return; }
            Session? s; bool mine = false;
            // la prova precedente sta chiudendo (risultati già inviati): si attende un attimo invece di rispondere «occupato»
            for (int w = 0; w < 40; w++) { lock (_lock) { if (_active == null || !_active.Finishing) break; } await Task.Delay(50).ConfigureAwait(false); }
            lock (_lock)
            {
                s = _active;
                if (s != null && s.Awaiting && !s.Udp && s.Cookie.AsSpan().SequenceEqual(cookie))
                {
                    var st = new Stream { Tcp = c };
                    st.ServerSends = s.Streams.Count >= s.RecvCount; st.Id = Iperf3Client.StreamId(s.Streams.Count);
                    s.Streams.Add(st);
                    if (s.Streams.Count >= s.Expected) { s.Awaiting = false; s.AllConnected.TrySetResult(); }
                    return;
                }
                if (s == null) { s = new Session { Cookie = cookie }; _active = s; mine = true; }
            }
            if (!mine)
            {
                try { c.GetStream().WriteByte(unchecked((byte)Iperf3Client.AccessDenied)); } catch { }
                Say($"Connessione da {Peer(c.Client.RemoteEndPoint)} rifiutata: prova già in corso (una alla volta, come iperf3).");
                c.Dispose(); return;
            }
            try { await RunTest(s, c, ct).ConfigureAwait(false); }
            finally
            {
                lock (_lock) { if (_active == s) _active = null; }
                foreach (var x in s.Streams) { try { x.Tcp?.Dispose(); } catch { } }
                try { c.Dispose(); } catch { }
                s.Cts.Dispose();
            }
        }

        private static double D(JsonNode? n, string k, double def = 0)
        {
            try { var v = n?[k]; if (v == null) return def; var e = v.GetValueKind(); if (e == System.Text.Json.JsonValueKind.True) return 1; if (e == System.Text.Json.JsonValueKind.False) return 0; return v.GetValue<double>(); } catch { return def; }
        }

        private async Task RunTest(Session s, TcpClient ctl, CancellationToken ct)
        {
            var info = s.Info; info.Client = Peer(ctl.Client.RemoteEndPoint);
            var ns = ctl.GetStream();
            using var link = CancellationTokenSource.CreateLinkedTokenSource(ct, s.Cts.Token);
            var tk = link.Token;
            var tasks = new List<Task>();
            using var data = CancellationTokenSource.CreateLinkedTokenSource(tk);
            var sw = new Stopwatch();
            var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            bool started = false;
            try
            {
                await ns.WriteAsync(new[] { unchecked((byte)Iperf3Client.ParamExchange) }, tk).ConfigureAwait(false);
                JsonNode? p;
                using (var to = CancellationTokenSource.CreateLinkedTokenSource(tk)) { to.CancelAfter(10000); p = JsonNode.Parse(await Iperf3Client.ReadJson(ns, to.Token).ConfigureAwait(false)); }
                info.Udp = D(p, "udp") != 0; info.Reverse = D(p, "reverse") != 0; info.Bidir = D(p, "bidirectional") != 0;
                info.Streams = (int)Math.Max(1, D(p, "parallel", 1)); info.Seconds = (int)D(p, "time", 10);
                info.Length = (int)D(p, "len", info.Udp ? 1460 : 128 * 1024); info.BitrateBps = (long)D(p, "bandwidth", info.Udp ? 1_048_576 : 0);   // TCP: 0 = senza limite, come iperf3
                try { info.ClientVersion = p?["client_version"]?.GetValue<string>() ?? ""; } catch { }
                s.Udp = info.Udp; s.Counters64 = D(p, "udp_counters_64bit") != 0;
                int omit = (int)D(p, "omit");
                if (info.Streams > 128 || info.Length < (info.Udp ? 16 : 1) || info.Length > 1 << 24 || info.Seconds > MaxSeconds || (info.Seconds <= 0 && D(p, "num") <= 0 && D(p, "blockcount") <= 0))
                {
                    var err = new byte[9]; err[0] = unchecked((byte)Iperf3Client.ServerError); BinaryPrimitives.WriteInt32BigEndian(err.AsSpan(1), 111);
                    await ns.WriteAsync(err, tk).ConfigureAwait(false);
                    info.Error = "parametri non accettati"; Say($"Prova da {info.Client} rifiutata: parametri non accettati."); return;
                }
                bool recv = !info.Reverse || info.Bidir, send = info.Reverse || info.Bidir;
                lock (_lock) { s.RecvCount = recv ? info.Streams : 0; s.Expected = (recv ? info.Streams : 0) + (send ? info.Streams : 0); s.Awaiting = true; }
                Say($"Prova da {info.Client}{(info.ClientVersion.Length > 0 ? " (" + info.ClientVersion + ")" : "")}: {info.Mode}" + (info.Udp ? $", {SpeedMath.F(info.BitrateBps / 1e6, "0.#")} Mbit/s per flusso" : "") + ".");
                try { TestStarted?.Invoke(info); } catch { }
                await ns.WriteAsync(new[] { unchecked((byte)Iperf3Client.CreateStreams) }, tk).ConfigureAwait(false);
                using (var to = CancellationTokenSource.CreateLinkedTokenSource(tk))
                {
                    to.CancelAfter(15000);
                    try { await s.AllConnected.Task.WaitAsync(to.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!tk.IsCancellationRequested) { throw new IOException($"il client ha aperto {s.Streams.Count} flussi su {s.Expected}" + (info.Udp ? " (UDP bloccato dal firewall?)" : "")); }
                }
                await ns.WriteAsync(new[] { unchecked((byte)Iperf3Client.TestStart), unchecked((byte)Iperf3Client.TestRunning) }, tk).ConfigureAwait(false);
                sw.Start(); started = true;
                foreach (var x in s.Streams)
                {
                    var st = x;
                    if (info.Udp) { if (st.ServerSends) tasks.Add(Task.Factory.StartNew(() => UdpSend(s, st, info), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)); }
                    else if (st.ServerSends) tasks.Add(Task.Run(() => TcpSend(s, st, info.Length, data.Token)));
                    else _ = Task.Run(() => TcpRecv(st, data.Token));   // i flussi in ricezione si chiudono con la prova: nessuna attesa
                }
                // attesa di TEST_END (o fine del client) dal canale di controllo
                var limit = TimeSpan.FromSeconds(Math.Max(5, info.Seconds) + omit + 30);
                while (true)
                {
                    sbyte stt;
                    using (var to = CancellationTokenSource.CreateLinkedTokenSource(tk))
                    {
                        to.CancelAfter(limit);
                        var b = new byte[1];
                        int n;
                        try { n = await ns.ReadAsync(b, to.Token).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (!tk.IsCancellationRequested) { throw new IOException("il client non ha chiuso la prova in tempo"); }
                        if (n == 0) throw new IOException("il client ha chiuso la connessione di controllo");
                        stt = unchecked((sbyte)b[0]);
                    }
                    if (stt == Iperf3Client.TestEnd) break;
                    if (stt == Iperf3Client.ClientTerminate) throw new IOException("prova interrotta dal client");
                    if (stt == Iperf3Client.IperfDone) throw new IOException("il client ha terminato senza risultati");
                }
                var secs = Math.Max(0.001, sw.Elapsed.TotalSeconds);
                s.Stop = true;
                try { await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); } catch { }
                try { data.Cancel(); } catch { }
                await ns.WriteAsync(new[] { unchecked((byte)Iperf3Client.ExchangeResults) }, tk).ConfigureAwait(false);
                JsonNode? cli;
                using (var to = CancellationTokenSource.CreateLinkedTokenSource(tk)) { to.CancelAfter(10000); cli = JsonNode.Parse(await Iperf3Client.ReadJson(ns, to.Token).ConfigureAwait(false)); }
                var cpu = (Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds / secs / Math.Max(1, Environment.ProcessorCount) * 100;
                await Iperf3Client.WriteJson(ns, ResultsJson(s, secs, cpu), tk).ConfigureAwait(false);
                s.Finishing = true;
                await ns.WriteAsync(new[] { unchecked((byte)Iperf3Client.DisplayResults) }, tk).ConfigureAwait(false);
                try { using var to = CancellationTokenSource.CreateLinkedTokenSource(tk); to.CancelAfter(5000); var b = new byte[1]; await ns.ReadAsync(b, to.Token).ConfigureAwait(false); } catch { }
                lock (_lock) { if (_active == s) _active = null; }   // libero subito per il client successivo
                Summarize(s, cli, secs);
                Say("Completata: " + info.Summary());
            }
            catch (Exception ex) when (ex is IOException || ex is OperationCanceledException || ex is SocketException || ex is System.Text.Json.JsonException || ex is ObjectDisposedException)
            {
                info.Error = ex is OperationCanceledException ? (ct.IsCancellationRequested ? "server fermato" : "tempo scaduto") : ex.Message;
                if (started) Summarize(s, null, Math.Max(0.001, sw.Elapsed.TotalSeconds));
                Say($"Prova da {info.Client} interrotta: {info.Error}.");
            }
            finally
            {
                s.Stop = true; try { s.Cts.Cancel(); } catch { }
                lock (_lock) { foreach (var x in s.Streams) if (x.UdpPeer != null) s.ByPeer.Remove(Peer(x.UdpPeer)); }
                info.Finished = DateTime.Now;
                if (info.Streams > 0) try { TestFinished?.Invoke(info); } catch { }
            }
        }

        private static void Summarize(Session s, JsonNode? cli, double secs)
        {
            var i = s.Info;
            var rx = s.Streams.Where(x => !x.ServerSends).ToList(); var tx = s.Streams.Where(x => x.ServerSends).ToList();
            if (rx.Count > 0)
            {
                i.UpBytes = rx.Sum(x => x.Bytes); i.UpMbps = SpeedMath.Mbps(i.UpBytes, secs);
                if (s.Udp)
                {
                    long sent = 0;
                    if (cli?["streams"] is JsonArray a) foreach (var n in a) { var id = (int)D(n, "id"); if (rx.Any(x => x.Id == id)) sent += (long)D(n, "packets"); }
                    long recv = rx.Sum(x => x.Stats.Received), exp = Math.Max(sent, rx.Sum(x => x.Stats.Received > 0 ? x.Stats.MaxSeq + 1L : 0));
                    i.UpPackets = exp; i.UpLost = Math.Max(0, exp - recv); i.UpLossPct = exp > 0 ? 100.0 * i.UpLost / exp : 0; i.UpJitterMs = rx.Max(x => x.Stats.JitterMs);
                }
            }
            if (tx.Count > 0) { i.DownBytes = tx.Sum(x => x.Bytes); i.DownMbps = SpeedMath.Mbps(i.DownBytes, secs); }
        }

        private string ResultsJson(Session s, double secs, double cpu)
        {
            var j = new JsonObject { ["cpu_util_total"] = Math.Round(cpu, 3), ["cpu_util_user"] = Math.Round(cpu, 3), ["cpu_util_system"] = 0.0, ["sender_has_retransmits"] = 0 };
            var arr = new JsonArray();
            foreach (var x in s.Streams)
            {
                long packets = x.ServerSends ? x.Packets : (x.Stats.Received > 0 ? x.Stats.MaxSeq + 1L : 0);
                long errors = x.ServerSends ? 0 : Math.Max(0, packets - x.Stats.Received);
                arr.Add(new JsonObject
                {
                    ["id"] = x.Id, ["bytes"] = x.Bytes, ["retransmits"] = -1, ["jitter"] = x.ServerSends ? 0.0 : x.Stats.JitterMs / 1000.0,
                    ["errors"] = errors, ["omitted_errors"] = 0, ["packets"] = packets, ["omitted_packets"] = 0, ["start_time"] = 0.0, ["end_time"] = Math.Round(secs, 6)
                });
            }
            j["streams"] = arr;
            return j.ToJsonString();
        }

        private async Task TcpRecv(Stream x, CancellationToken ct)
        {
            var buf = new byte[256 * 1024];
            try { var st = x.Tcp!.GetStream(); int n; while ((n = await st.ReadAsync(buf, ct).ConfigureAwait(false)) > 0) { x.Bytes += n; Interlocked.Add(ref _rx, n); } }
            catch { }
        }

        private async Task TcpSend(Session s, Stream x, int len, CancellationToken ct)
        {
            var buf = new byte[len]; new Random(7).NextBytes(buf);
            long bps = s.Info.BitrateBps; var sw = Stopwatch.StartNew();   // -b con -R/--bidir: il server rispetta il limite per flusso, come iperf3
            try
            {
                var st = x.Tcp!.GetStream();
                while (!s.Stop && !ct.IsCancellationRequested)
                {
                    await st.WriteAsync(buf, ct).ConfigureAwait(false); x.Bytes += len; Interlocked.Add(ref _tx, len);
                    if (bps > 0) { var ahead = x.Bytes * 8.0 / bps - sw.Elapsed.TotalSeconds; if (ahead > 0.002) await Task.Delay(TimeSpan.FromSeconds(Math.Min(ahead, 1)), ct).ConfigureAwait(false); }
                }
            }
            catch { }
        }

        private void UdpSend(Session s, Stream x, Iperf3ServedTest info)
        {
            var sock = _udp; if (sock == null || x.UdpPeer == null) return;
            var len = Math.Max(16, info.Length); var buf = new byte[len]; new Random(9).NextBytes(buf);
            double pps = info.BitrateBps > 0 ? info.BitrateBps / 8.0 / len : 1e9;
            UdpPacer.Run(pps, () => s.Stop || s.Cts.IsCancellationRequested, () =>
            {
                var now = DateTimeOffset.UtcNow; long us = now.ToUnixTimeMilliseconds() * 1000 + (now.Ticks / 10) % 1000;
                BinaryPrimitives.WriteUInt32BigEndian(buf, (uint)(us / 1_000_000)); BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4), (uint)(us % 1_000_000));
                if (s.Counters64) BinaryPrimitives.WriteUInt64BigEndian(buf.AsSpan(8), (ulong)(x.Packets + 1)); else BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(8), (uint)(x.Packets + 1));
                try { sock.SendTo(buf, x.UdpPeer); x.Packets++; x.Bytes += len; Interlocked.Add(ref _tx, len); } catch (SocketException) { } catch (ObjectDisposedException) { s.Stop = true; }
            });
        }

        private static long WallUs() { var now = DateTimeOffset.UtcNow; return now.ToUnixTimeMilliseconds() * 1000 + (now.Ticks / 10) % 1000; }

        private void UdpLoop(Socket sock, CancellationToken ct)
        {
            var buf = new byte[65536];
            EndPoint any = new IPEndPoint(sock.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
            sock.ReceiveTimeout = 250;
            while (!ct.IsCancellationRequested)
            {
                int n; EndPoint ep = any;
                try { n = sock.ReceiveFrom(buf, ref ep); }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut || e.SocketErrorCode == SocketError.ConnectionReset || e.SocketErrorCode == SocketError.MessageSize) { continue; }
                catch { if (ct.IsCancellationRequested) return; continue; }
                var key = Peer(ep);
                Stream? st; Session? s;
                lock (_lock)
                {
                    s = _active;
                    if (s == null || !s.Udp) continue;
                    if (!s.ByPeer.TryGetValue(key, out st))
                    {
                        if (!s.Awaiting || n != 4 || !s.Info.Client.StartsWith(Host(ep) + ":", StringComparison.Ordinal) && !s.Info.Client.StartsWith("[" + Host(ep) + "]", StringComparison.Ordinal)) continue;
                        st = new Stream { UdpPeer = ep, ServerSends = s.Streams.Count >= s.RecvCount, Id = Iperf3Client.StreamId(s.Streams.Count) };
                        s.Streams.Add(st); s.ByPeer[key] = st;
                        try { sock.SendTo(UdpReplyLegacy, ep); } catch { }
                        if (s.Streams.Count >= s.Expected) { s.Awaiting = false; s.AllConnected.TrySetResult(); }
                        continue;
                    }
                }
                if (n == 4) { try { sock.SendTo(UdpReplyLegacy, ep); } catch { } continue; }   // connessione ripetuta dal client
                if (st.ServerSends || n < 12) continue;
                long sendUs = BinaryPrimitives.ReadUInt32BigEndian(buf) * 1_000_000L + BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(4));
                ulong seq = s.Counters64 && n >= 16 ? BinaryPrimitives.ReadUInt64BigEndian(buf.AsSpan(8)) : BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(8));
                if (seq == 0 || seq > uint.MaxValue) continue;
                st.Stats.Add((uint)(seq - 1), sendUs, WallUs(), n); st.Bytes += n; Interlocked.Add(ref _rx, n);
            }
        }
    }
}
