// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ISinapsiNetworking.Net
{
    /// <summary>alpha14.2: dati di esempio della «Diagnostica avanzata» (anteprime, schermate, test dell'interfaccia). Mai mostrati come misure reali.</summary>
    public static class AdvSamples
    {
        private static void Key(List<byte> o, int no, int wire) => Starlink.Varint(o, (ulong)(no << 3 | wire));
        private static void Str(List<byte> o, int no, string s) { var b = Encoding.UTF8.GetBytes(s); Key(o, no, 2); Starlink.Varint(o, (ulong)b.Length); o.AddRange(b); }
        private static void Vi(List<byte> o, int no, ulong v) { Key(o, no, 0); Starlink.Varint(o, v); }
        private static void Sub(List<byte> o, int no, List<byte> s) { Key(o, no, 2); Starlink.Varint(o, (ulong)s.Count); o.AddRange(s); }
        private static void F32(List<byte> o, int no, float f) { Key(o, no, 5); o.AddRange(BitConverter.GetBytes(f)); }

        public static Starlink.Result Starlink_()
        {
            var d = new List<byte>(); Str(d, 1, "ut01000000-00000000-00abcdef"); Str(d, 2, "rev4_prod2"); Str(d, 3, "2024.11.20.mr45000"); Vi(d, 7, 1);
            var al = new List<byte>(); Vi(al, 1, 0); Vi(al, 10, 1); Sub(d, 5, al); Vi(d, 6, 1);
            var loc = new List<byte>(); Vi(loc, 1, 0); Sub(d, 8, loc);
            var a = new List<byte>(); F32(a, 1, 181.5f); F32(a, 2, 63.2f); F32(a, 3, 180f); F32(a, 4, 65f); Sub(d, 9, a); Vi(d, 10, 0);
            var o = new List<byte>(); Sub(o, Starlink.RespDishDiagnostics, d);
            return Starlink.Interpret(Starlink.DishHost, Starlink.DishPort, 200, 0, "", Starlink.Frame(o.ToArray()));
        }

        public static MtuProbe.Result Mtu(int mtu = 1492) =>
            MtuProbe.SearchAsync("1.1.1.1", 1500, (pl, ct) => Task.FromResult(pl + 28 <= mtu ? (MtuProbe.Reply.Ok, 18.0) : (MtuProbe.Reply.TooBig, -1.0)), 1, null, default).GetAwaiter().GetResult();

        public static MtrTrace Mtr(int rounds = 30)
        {
            var t = new MtrTrace { Target = "esempio.it", TargetIp = "93.184.216.34" }; var rnd = new Random(3); int round = 0;
            var names = new[] { "192.168.1.1", "10.12.0.1", "172.16.40.9", "62.101.93.18", "195.22.205.116", "93.184.216.34" };
            MtrTrace.Probe p = (ttl, ct) =>
            {
                double b = new[] { 0.8, 7, 11, 24, 26, 27 }[ttl - 1] + (round % 9 == 4 && ttl >= 4 ? 60 : 0);
                bool lost = (ttl == 3 && round % 3 == 0) || (ttl >= 5 && round % 12 == 7);
                return Task.FromResult<(string?, double, bool)>((lost ? null : names[ttl - 1], lost ? -1 : b + rnd.NextDouble() * 2, ttl == 6));
            };
            for (round = 0; round < rounds; round++) t.RoundAsync(p, default).GetAwaiter().GetResult();
            return t;
        }

        public static (Snmp.Snapshot prev, Snmp.Snapshot cur) Snmp_()
        {
            Snmp.Snapshot Make(int k)
            {
                var s = new Snmp.Snapshot { SysName = "switch-ufficio", SysDescr = "Switch gestito 24 porte PoE+", UpTicks = 123456789, At = new DateTime(2026, 12, 1, 10, 0, 0).AddSeconds(10 * k) };
                for (int i = 1; i <= 12; i++)
                    s.Ifaces.Add(new Snmp.Iface { Index = i, Name = $"Gi1/0/{i}", Descr = $"GigabitEthernet1/0/{i}", Alias = i == 1 ? "uplink router" : i == 2 ? "AP sala" : i == 5 ? "NVR" : "", Type = 6, Admin = 1, Oper = i % 4 == 0 ? 2 : 1, Speed = i % 4 == 0 ? 0UL : 1_000_000_000UL,
                        InOctets = (ulong)(k * (i == 1 ? 112_000_000 : i * 1_300_000)), OutOctets = (ulong)(k * (i == 1 ? 9_000_000 : i * 600_000)), Hc = true, InErrors = (ulong)(i == 7 ? 3 * k : 0) });
                for (int i = 1; i <= 8; i++) s.Poe.Add(new Snmp.PoePort { Index = "1." + i, Admin = 1, Detection = i <= 3 ? 3 : 2, Class = i <= 3 ? (i == 2 ? 5 : 4) : 1 });
                s.PoeMain.Add(new Snmp.PoeMain { Index = "1", PowerW = 370, ConsumedW = 41, Oper = 1 });
                return s;
            }
            var a = Make(1); var b = Make(2); Snmp.Rates(a, b); return (a, b);
        }

        public static Voip.Analysis Voip_() => Voip.AnalyzeFile(Voip.SamplePcap(400, 25, 8));

        public static string[] ConsoleDemo = { "help", "ping 192.168.1.1 4", "dns esempio.it", "poe 370 4x8 3x4" };
    }
}
