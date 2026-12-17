// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Wake-on-LAN: "magic packet" AMD (6 byte 0xFF seguiti da 16 ripetizioni del MAC), opzionale password SecureOn di 4 o 6 byte,
    /// inviato in UDP (porte usuali 9 e 7) al broadcast generale e/o al broadcast diretto della subnet.
    /// </summary>
    public static class WakeOnLan
    {
        public static byte[] ParseMac(string text)
        {
            var hex = new string((text ?? "").Where(Uri.IsHexDigit).ToArray());
            var stripped = (text ?? "").Where(c => !char.IsWhiteSpace(c) && c != ':' && c != '-' && c != '.').ToArray();
            if (hex.Length != 12 || stripped.Length != 12) throw new FormatException($"MAC non valido: {text} (attesi 12 cifre esadecimali, es. 00:11:22:AA:BB:CC)");
            var b = new byte[6];
            for (var i = 0; i < 6; i++) b[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return b;
        }

        public static string FormatMac(byte[] mac, char sep = ':') => string.Join(sep.ToString(), mac.Select(x => x.ToString("X2")));

        public static byte[] BuildPacket(byte[] mac, byte[]? secureOn = null)
        {
            if (mac == null || mac.Length != 6) throw new ArgumentException("Il MAC deve essere di 6 byte.");
            if (secureOn != null && secureOn.Length != 4 && secureOn.Length != 6) throw new ArgumentException("La password SecureOn deve essere di 4 o 6 byte.");
            var p = new byte[102 + (secureOn?.Length ?? 0)];
            for (var i = 0; i < 6; i++) p[i] = 0xFF;
            for (var r = 0; r < 16; r++) Buffer.BlockCopy(mac, 0, p, 6 + r * 6, 6);
            if (secureOn != null) Buffer.BlockCopy(secureOn, 0, p, 102, secureOn.Length);
            return p;
        }

        /// <summary>Invia il pacchetto a ogni destinazione e porta indicata. Restituisce le destinazioni usate.</summary>
        public static List<string> Send(byte[] packet, IEnumerable<IPAddress> targets, IEnumerable<int> ports)
        {
            var done = new List<string>();
            using (var udp = new UdpClient())
            {
                udp.EnableBroadcast = true;
                foreach (var t in targets.Distinct())
                    foreach (var port in ports.Distinct())
                    {
                        udp.Send(packet, packet.Length, new IPEndPoint(t, port));
                        done.Add($"{t}:{port}");
                    }
            }
            return done;
        }
    }
}
