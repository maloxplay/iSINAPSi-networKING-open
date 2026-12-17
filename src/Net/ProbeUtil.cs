// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>Esito di una connessione TCP di prova.</summary>
    public enum TcpProbeResult { NoAnswer, Open, Refused }

    /// <summary>
    /// 16.16 · Sonde di rete con timeout SEMPRE tramite CancellationToken (mai Task.WhenAny + Dispose, mai WaitAsync che abbandona il task):
    /// ogni operazione sul socket viene attesa fino in fondo, quindi nessun task resta «non osservato».
    /// Causa del blocco della 16.15: migliaia di ConnectAsync/ReceiveAsync abbandonati al timeout e poi chiusi con Dispose fallivano
    /// con SocketException 995; il GC li finalizzava a raffica e il registro dei task non osservati scriveva megabyte nel log.
    /// Le chiamate BLOCCANTI (SendARP) girano su thread dedicati limitati, mai sui thread del pool (niente fame del ThreadPool).
    /// </summary>
    public static class ProbeUtil
    {
        public static async Task<TcpProbeResult> TcpAsync(IPAddress ip, int port, int timeoutMs, CancellationToken ct)
        {
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(Math.Max(1, timeoutMs));
            using var c = new TcpClient(AddressFamily.InterNetwork);
            try { await c.ConnectAsync(ip, port, to.Token).ConfigureAwait(false); return TcpProbeResult.Open; }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { return TcpProbeResult.Refused; }
            catch { return TcpProbeResult.NoAnswer; }
        }

        public static Task<TcpProbeResult> TcpAsync(string host, int port, int timeoutMs, CancellationToken ct) =>
            IPAddress.TryParse(host, out var a) ? TcpAsync(a, port, timeoutMs, ct) : TcpHostAsync(host, port, timeoutMs, ct);

        static async Task<TcpProbeResult> TcpHostAsync(string host, int port, int timeoutMs, CancellationToken ct)
        {
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(Math.Max(1, timeoutMs));
            using var c = new TcpClient();
            try { await c.ConnectAsync(host, port, to.Token).ConfigureAwait(false); return TcpProbeResult.Open; }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionRefused) { return TcpProbeResult.Refused; }
            catch { return TcpProbeResult.NoAnswer; }
        }

        /// <summary>Connessione con timeout per chi poi usa il socket (RTSP, banner): l'eccezione (timeout = TimeoutException) arriva al chiamante.</summary>
        public static async Task ConnectAsync(TcpClient c, string host, int port, int timeoutMs, CancellationToken ct)
        {
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(Math.Max(1, timeoutMs));
            try { await c.ConnectAsync(host, port, to.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("Timeout di connessione a " + host + ":" + port); }
        }

        /// <summary>Ricezione UDP con timeout: null se non arriva nulla in tempo o se annullata. Il ReceiveAsync è sempre atteso.</summary>
        public static async Task<UdpReceiveResult?> ReceiveAsync(UdpClient u, int timeoutMs, CancellationToken ct)
        {
            if (timeoutMs <= 0) return null;
            using var to = CancellationTokenSource.CreateLinkedTokenSource(ct);
            to.CancelAfter(timeoutMs);
            try { return await u.ReceiveAsync(to.Token).ConfigureAwait(false); }
            catch { return null; }
        }

        /// <summary>Segna come osservato un task lasciato andare (nessun «Task non osservato» nel log).</summary>
        public static void Observe(this Task t) { if (t.IsCompleted) { _ = t.Exception; return; } t.ContinueWith(x => _ = x.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default); }

        /// <summary>
        /// Esegue una chiamata BLOCCANTE (es. SendARP, fino a ~3 s per indirizzo muto) su un thread dedicato, al massimo «gate» insieme.
        /// L'attesa del chiamante è limitata da timeoutMs e dall'annullamento; il posto nel limitatore si libera solo quando la chiamata
        /// finisce davvero, così i thread bloccati non crescono mai oltre il limite. Mai eccezioni non osservate.
        /// </summary>
        public static async Task<T> RunBlockingAsync<T>(Func<T> f, T fallback, SemaphoreSlim gate, int timeoutMs, CancellationToken ct)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            Task<T> t;
            try
            {
                t = Task.Factory.StartNew(() => { try { return f(); } catch { return fallback; } }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            catch { gate.Release(); throw; }
            _ = t.ContinueWith(_ => gate.Release(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            try { return await t.WaitAsync(TimeSpan.FromMilliseconds(Math.Max(1, timeoutMs)), ct).ConfigureAwait(false); }
            catch (TimeoutException) { return fallback; }
        }
    }
}
