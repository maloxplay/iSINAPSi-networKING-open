// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · developed by Manuele Cesarini overnext
using System;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace ISinapsiNetworking.UI
{
    /// <summary>16.17 · Aggiornamento in tempo reale delle reti locali (TVCC e Scanner): ascolta i cambi di indirizzo/disponibilità
    /// delle schede con un piccolo ritardo (700 ms) e richiama l'aggiornamento sul thread dell'interfaccia. Dispose per chiudere.</summary>
    internal sealed class NetLiveRefresh : IDisposable
    {
        readonly Action _refresh;
        readonly int _ms;
        readonly NetworkAddressChangedEventHandler _addr;
        readonly NetworkAvailabilityChangedEventHandler _avail;
        int _seq;
        bool _disposed;
        internal int Events;

        public NetLiveRefresh(Action refresh, int debounceMs = 700)
        {
            _refresh = refresh; _ms = debounceMs;
            _addr = (_, _) => Kick(); _avail = (_, _) => Kick();
            NetworkChange.NetworkAddressChanged += _addr; NetworkChange.NetworkAvailabilityChanged += _avail;
        }

        void Kick()
        {
            if (_disposed) return;
            Dispatcher.UIThread.Post(() => { if (_disposed) return; Events++; int n = ++_seq; _ = Debounce(n); });
        }

        async Task Debounce(int n)
        {
            await Task.Delay(_ms).ConfigureAwait(false);
            if (_disposed || n != _seq) return;
            Dispatcher.UIThread.Post(() => { if (_disposed || n != _seq) return; try { _refresh(); } catch (Exception ex) { Diag.Write("Aggiornamento reti", ex); } });
        }

        /// <summary>Simula un cambio di rete (test).</summary>
        internal void SimulateForTest() => Kick();

        public void Dispose()
        {
            if (_disposed) return; _disposed = true; _seq++;
            try { NetworkChange.NetworkAddressChanged -= _addr; } catch { }
            try { NetworkChange.NetworkAvailabilityChanged -= _avail; } catch { }
        }
    }
}
