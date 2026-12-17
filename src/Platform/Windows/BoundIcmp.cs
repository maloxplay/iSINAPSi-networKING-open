// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ISinapsiNetworking.Platform.Windows
{
    /// <summary>alpha16.3: ping ICMP con indirizzo di origine scelto (IcmpSendEcho2Ex, iphlpapi, documentata): il ping della prova cavo/link
    /// parte dalla stessa scheda Ethernet del cavo anche se Windows instraderebbe altrove (Wi-Fi, Tailscale…).</summary>
    [SupportedOSPlatform("windows")]
    public static class BoundIcmp
    {
        [DllImport("iphlpapi.dll", SetLastError = true)] private static extern IntPtr IcmpCreateFile();
        [DllImport("iphlpapi.dll", SetLastError = true)] private static extern bool IcmpCloseHandle(IntPtr handle);
        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint IcmpSendEcho2Ex(IntPtr icmpHandle, IntPtr ev, IntPtr apcRoutine, IntPtr apcContext,
            uint sourceAddress, uint destinationAddress, byte[] requestData, ushort requestSize, IntPtr requestOptions,
            byte[] replyBuffer, uint replySize, uint timeout);

        [DllImport("iphlpapi.dll", SetLastError = true)] private static extern uint SendARP(uint destIp, uint srcIp, byte[] mac, ref uint macLen);

        /// <summary>alpha16.4: risolve il MAC del terminatore con una richiesta ARP inviata dall'indirizzo di origine indicato (riempie la cache dei vicini di Windows
        /// prima del primo ping: dopo qualche minuto senza traffico la voce è scaduta). true se il terminatore ha risposto.</summary>
        public static bool ArpResolve(IPAddress source, IPAddress dest)
        {
            try
            {
                if (source.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || dest.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
                var mac = new byte[8]; uint len = 6;
                return SendARP(ToU(dest), ToU(source), mac, ref len) == 0 && len >= 6;
            }
            catch { return false; }
        }

        /// <summary>Ultimo errore di IcmpSendEcho2Ex / stato ICMP (per il registro: 11010 = tempo scaduto, 11003 = rete irraggiungibile, 11003/11004…).</summary>
        public static uint LastCode;

        private static uint ToU(IPAddress a) => BitConverter.ToUInt32(a.GetAddressBytes(), 0);

        /// <summary>RTT in ms (risoluzione ~0,1 ms con il cronometro se l'API riporta 0), -1 se nessuna risposta.</summary>
        public static double Ping(IPAddress source, IPAddress dest, int size, int timeoutMs, bool df)
        {
            if (source.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || dest.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return -1;
            var h = IcmpCreateFile();
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return -1;
            try
            {
                size = Math.Clamp(size, 0, 65000);
                var data = new byte[size]; for (int i = 0; i < size; i++) data[i] = (byte)('a' + i % 23);
                // IP_OPTION_INFORMATION: Ttl, Tos, Flags, OptionsSize (4 byte) + puntatore OptionsData
                var opt = Marshal.AllocHGlobal(16);
                var reply = new byte[size + 256];
                try
                {
                    for (int i = 0; i < 16; i++) Marshal.WriteByte(opt, i, 0);
                    Marshal.WriteByte(opt, 0, 64);          // Ttl
                    if (df) Marshal.WriteByte(opt, 2, 0x02); // IP_FLAG_DF
                    var sw = Stopwatch.StartNew();
                    uint n = IcmpSendEcho2Ex(h, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ToU(source), ToU(dest), data, (ushort)size, opt, reply, (uint)reply.Length, (uint)Math.Max(1, timeoutMs));
                    var el = sw.Elapsed.TotalMilliseconds;
                    if (n == 0) { LastCode = (uint)Marshal.GetLastWin32Error(); return -1; }
                    // ICMP_ECHO_REPLY: Address (4) Status (4) RoundTripTime (4) …
                    uint status = BitConverter.ToUInt32(reply, 4);
                    if (status != 0) { LastCode = status; return -1; }
                    uint rtt = BitConverter.ToUInt32(reply, 8);
                    return rtt >= 1 ? rtt : Math.Round(Math.Min(el, 1.0), 2);
                }
                finally { Marshal.FreeHGlobal(opt); }
            }
            catch { return -1; }
            finally { IcmpCloseHandle(h); }
        }
    }
}
