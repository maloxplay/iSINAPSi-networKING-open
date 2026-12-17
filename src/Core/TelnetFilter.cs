// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System.IO;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Negoziazione Telnet minima (RFC 854): accetta ECHO (RFC 857) e SUPPRESS-GO-AHEAD (RFC 858) dal server, accetta di inviare
    /// il tipo di terminale (RFC 1091, "XTERM") e la dimensione della finestra (NAWS, RFC 1073); rifiuta tutto il resto.
    /// Separa i dati utente dalle sequenze IAC e prepara le risposte da inviare al server.
    /// </summary>
    public sealed class TelnetFilter
    {
        public const byte IAC = 255, DONT = 254, DO = 253, WONT = 252, WILL = 251, SB = 250, SE = 240, GA = 249;
        public const byte OPT_ECHO = 1, OPT_SGA = 3, OPT_TTYPE = 24, OPT_NAWS = 31;

        private enum St { Data, Iac, Opt, Sb, SbIac }
        private St _st = St.Data;
        private byte _cmd;
        private readonly List<byte> _sb = new List<byte>();
        public int Cols { get; set; } = 80;
        public int Rows { get; set; } = 24;
        public bool NawsEnabled { get; private set; }

        /// <summary>Elabora i byte ricevuti: restituisce i dati da mostrare e scrive in "reply" le risposte di negoziazione.</summary>
        public byte[] Process(byte[] input, int count, MemoryStream reply)
        {
            var output = new MemoryStream(count);
            for (var i = 0; i < count; i++)
            {
                var b = input[i];
                switch (_st)
                {
                    case St.Data:
                        if (b == IAC) _st = St.Iac; else output.WriteByte(b);
                        break;
                    case St.Iac:
                        if (b == IAC) { output.WriteByte(IAC); _st = St.Data; }
                        else if (b == DO || b == DONT || b == WILL || b == WONT) { _cmd = b; _st = St.Opt; }
                        else if (b == SB) { _sb.Clear(); _st = St.Sb; }
                        else _st = St.Data; // GA, NOP e altri comandi senza opzione
                        break;
                    case St.Opt:
                        Negotiate(_cmd, b, reply);
                        _st = St.Data;
                        break;
                    case St.Sb:
                        if (b == IAC) _st = St.SbIac; else _sb.Add(b);
                        break;
                    case St.SbIac:
                        if (b == SE) { Subneg(reply); _st = St.Data; }
                        else { _sb.Add(b); _st = St.Sb; }
                        break;
                }
            }
            return output.ToArray();
        }

        private void Negotiate(byte cmd, byte opt, MemoryStream reply)
        {
            switch (cmd)
            {
                case WILL: // il server propone di attivare l'opzione dal suo lato
                    Send(reply, (opt == OPT_ECHO || opt == OPT_SGA) ? DO : DONT, opt);
                    break;
                case WONT:
                    Send(reply, DONT, opt);
                    break;
                case DO: // il server ci chiede di attivare l'opzione
                    if (opt == OPT_TTYPE || opt == OPT_SGA) Send(reply, WILL, opt);
                    else if (opt == OPT_NAWS) { Send(reply, WILL, opt); NawsEnabled = true; WriteNaws(reply); }
                    else Send(reply, WONT, opt);
                    break;
                case DONT:
                    if (opt == OPT_NAWS) NawsEnabled = false;
                    Send(reply, WONT, opt);
                    break;
            }
        }

        private void Subneg(MemoryStream reply)
        {
            // TTYPE SEND (1) -> IAC SB TTYPE IS(0) "XTERM" IAC SE
            if (_sb.Count >= 2 && _sb[0] == OPT_TTYPE && _sb[1] == 1)
            {
                reply.Write(new byte[] { IAC, SB, OPT_TTYPE, 0 }, 0, 4);
                var name = System.Text.Encoding.ASCII.GetBytes("XTERM");
                reply.Write(name, 0, name.Length);
                reply.Write(new byte[] { IAC, SE }, 0, 2);
            }
        }

        public void WriteNaws(MemoryStream reply)
        {
            reply.Write(new byte[] { IAC, SB, OPT_NAWS }, 0, 3);
            foreach (var v in new[] { Cols >> 8, Cols & 255, Rows >> 8, Rows & 255 })
            {
                reply.WriteByte((byte)v);
                if (v == IAC) reply.WriteByte(IAC); // raddoppio del byte 255
            }
            reply.Write(new byte[] { IAC, SE }, 0, 2);
        }

        private static void Send(MemoryStream r, byte cmd, byte opt) => r.Write(new[] { IAC, cmd, opt }, 0, 3);

        /// <summary>Raddoppia i byte 255 nei dati utente (RFC 854).</summary>
        public static byte[] EscapeOutgoing(byte[] data)
        {
            var ms = new MemoryStream(data.Length + 4);
            foreach (var b in data) { ms.WriteByte(b); if (b == IAC) ms.WriteByte(IAC); }
            return ms.ToArray();
        }
    }
}
