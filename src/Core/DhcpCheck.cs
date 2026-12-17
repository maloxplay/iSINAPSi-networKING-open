// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Core
{
    /// <summary>16.11 · idea 4: controllo DHCP. Invia un DHCPDISCOVER (RFC 2131, flag broadcast) e raccoglie le DHCPOFFER per qualche secondo:
    /// quale server risponde, IP proposto, maschera, gateway, DNS e durata. Non invia mai DHCPREQUEST: nessun indirizzo viene preso in prestito.
    /// Più server che rispondono = possibile DHCP non autorizzato (rogue).</summary>
    public static class DhcpCheck
    {
        public sealed class Offer
        {
            public uint Server, Offered, Mask, Relay; public List<uint> Routers = new List<uint>(), Dns = new List<uint>();
            public int LeaseSeconds = -1; public string Domain = "";
            public string Text =>
                $"Server DHCP {Ipv4Subnet.ToIp(Server)} · offre {Ipv4Subnet.ToIp(Offered)}" + (Mask != 0 ? "/" + (Ipv4Subnet.TryMaskToPrefix(Mask, out var p) ? p : 0) : "") +
                $" · gateway {(Routers.Count > 0 ? string.Join(", ", Routers.Select(Ipv4Subnet.ToIp)) : "-")} · DNS {(Dns.Count > 0 ? string.Join(", ", Dns.Select(Ipv4Subnet.ToIp)) : "-")}" +
                (LeaseSeconds > 0 ? " · lease " + LeaseText(LeaseSeconds) : "") + (Domain.Length > 0 ? " · dominio " + Domain : "") + (Relay != 0 ? " · tramite relay " + Ipv4Subnet.ToIp(Relay) : "");
        }

        public static string LeaseText(int s) { var t = TimeSpan.FromSeconds(s); return t.TotalDays >= 1 ? $"{(int)t.TotalDays} g {t.Hours} h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{t.Minutes} min"; }

        public static byte[] BuildDiscover(uint xid, byte[] mac)
        {
            var b = new byte[300];
            b[0] = 1; b[1] = 1; b[2] = 6; b[3] = 0;
            b[4] = (byte)(xid >> 24); b[5] = (byte)(xid >> 16); b[6] = (byte)(xid >> 8); b[7] = (byte)xid;
            b[10] = 0x80; // flag broadcast: la risposta arriva in broadcast anche senza IP
            Array.Copy(mac, 0, b, 28, Math.Min(6, mac.Length));
            b[236] = 99; b[237] = 130; b[238] = 83; b[239] = 99;   // magic cookie
            int i = 240;
            b[i++] = 53; b[i++] = 1; b[i++] = 1;                    // DHCPDISCOVER
            b[i++] = 61; b[i++] = 7; b[i++] = 1; Array.Copy(mac, 0, b, i, 6); i += 6;   // client id
            b[i++] = 55; b[i++] = 5; b[i++] = 1; b[i++] = 3; b[i++] = 6; b[i++] = 15; b[i++] = 51;  // richiesti: mask, router, DNS, dominio, lease
            b[i++] = 255;
            return b;
        }

        static uint U(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];

        /// <summary>DHCPOFFER valida per <paramref name="xid"/>, altrimenti null.</summary>
        public static Offer? ParseOffer(byte[] b, int len, uint xid)
        {
            if (len < 244 || b[0] != 2 || U(b, 4) != xid || b[236] != 99 || b[237] != 130 || b[238] != 83 || b[239] != 99) return null;
            var o = new Offer { Offered = U(b, 16), Relay = U(b, 24) };
            int type = 0; int i = 240;
            while (i < len)
            {
                int code = b[i++]; if (code == 255) break; if (code == 0) continue;
                if (i >= len) break; int l = b[i++]; if (i + l > len) break;
                switch (code)
                {
                    case 53: if (l >= 1) type = b[i]; break;
                    case 54: if (l >= 4) o.Server = U(b, i); break;
                    case 1: if (l >= 4) o.Mask = U(b, i); break;
                    case 3: for (int k = 0; k + 4 <= l; k += 4) o.Routers.Add(U(b, i + k)); break;
                    case 6: for (int k = 0; k + 4 <= l; k += 4) o.Dns.Add(U(b, i + k)); break;
                    case 51: if (l >= 4) o.LeaseSeconds = (int)U(b, i); break;
                    case 15: o.Domain = System.Text.Encoding.ASCII.GetString(b, i, l).TrimEnd('\0'); break;
                }
                i += l;
            }
            if (type != 2) return null;
            if (o.Server == 0) o.Server = U(b, 20);
            return o;
        }

        /// <summary>Esegue il controllo: null + motivo se la porta 68 non è disponibile.</summary>
        public static async Task<(List<Offer> offers, string error)> RunAsync(uint localIp, byte[] mac, int waitMs, CancellationToken ct)
        {
            var offers = new List<Offer>();
            var xid = (uint)Random.Shared.Next(1, int.MaxValue);
            try
            {
                using var u = new UdpClient(AddressFamily.InterNetwork);
                u.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                u.EnableBroadcast = true;
                u.Client.Bind(new IPEndPoint(IPAddress.Any, 68));
                var pkt = BuildDiscover(xid, mac);
                await u.SendAsync(pkt, pkt.Length, new IPEndPoint(IPAddress.Broadcast, 67)).ConfigureAwait(false);
                var end = DateTime.UtcNow.AddMilliseconds(waitMs);
                while (DateTime.UtcNow < end && !ct.IsCancellationRequested)
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(Math.Max(1, (int)(end - DateTime.UtcNow).TotalMilliseconds));
                    UdpReceiveResult r;
                    try { r = await u.ReceiveAsync(cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
                    var o = ParseOffer(r.Buffer, r.Buffer.Length, xid);
                    if (o != null && !offers.Any(x => x.Server == o.Server)) offers.Add(o);
                }
                return (offers, "");
            }
            catch (SocketException ex) { return (offers, "Porta UDP 68 non disponibile (" + ex.SocketErrorCode + "): avviare networKING come amministratore o riprovare."); }
        }
    }
}
