// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ISinapsiNetworking.Core
{
    /// <summary>NetBIOS Name Service, richiesta "Node Status" (RFC 1002 §4.2.17-4.2.18) su UDP 137: nome dell'host, gruppo di lavoro, MAC.</summary>
    public static class NetBiosNs
    {
        public sealed class Result { public string Computer = ""; public string Workgroup = ""; public string Mac = ""; public List<(string name, int suffix, bool group)> Names = new List<(string, int, bool)>(); }

        public static byte[] BuildNodeStatusRequest(ushort id)
        {
            var p = new List<byte> { (byte)(id >> 8), (byte)id, 0x00, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0 };
            p.Add(0x20);
            var name = new byte[16]; name[0] = (byte)'*'; // "*" + 15 byte a zero (RFC 1002 §4.1, nome jolly)
            foreach (var b in name) { p.Add((byte)('A' + (b >> 4))); p.Add((byte)('A' + (b & 0x0F))); }
            p.Add(0x00);
            p.AddRange(new byte[] { 0x00, 0x21, 0x00, 0x01 }); // NBSTAT, IN
            return p.ToArray();
        }

        public static Result? Parse(byte[] d, int len)
        {
            if (d == null || len <= 0 || len > d.Length) return null;
            try
            {
                if (len < 12 || (d[2] & 0x80) == 0) return null; // deve essere una risposta
                int an = d[6] << 8 | d[7];
                if (an < 1) return null;
                int i = 12;
                i = DnsWire.SkipName(d, i, len);
                int type = d[i] << 8 | d[i + 1]; i += 2 + 2 + 4;
                if (type != 0x21) return null;
                i += 2; // RDLENGTH
                int n = d[i++];
                var r = new Result();
                for (int k = 0; k < n && i + 18 <= len; k++)
                {
                    var nm = Encoding.ASCII.GetString(d, i, 15).TrimEnd(' ', '\0');
                    int suffix = d[i + 15]; bool group = (d[i + 16] & 0x80) != 0;
                    r.Names.Add((nm, suffix, group));
                    i += 18;
                }
                if (i + 6 <= len) { var mac = d.Skip(i).Take(6).ToArray(); if (mac.Any(b => b != 0)) r.Mac = string.Join(":", mac.Select(b => b.ToString("X2"))); }
                r.Computer = r.Names.FirstOrDefault(x => x.suffix == 0x00 && !x.group).name ?? r.Names.FirstOrDefault(x => x.suffix == 0x20).name ?? "";
                r.Workgroup = r.Names.FirstOrDefault(x => x.suffix == 0x00 && x.group).name ?? "";
                return r;
            }
            catch (IndexOutOfRangeException) { return null; }
            catch (ArgumentException) { return null; }
        }
    }

    /// <summary>Lettura di nomi DNS in formato wire con compressione (RFC 1035 §4.1.4), usata da mDNS e NetBIOS.</summary>
    public static class DnsWire
    {
        public static int SkipName(byte[] d, int i, int len)
        {
            while (i < len)
            {
                int l = d[i];
                if (l == 0) return i + 1;
                if ((l & 0xC0) == 0xC0) return i + 2;
                i += 1 + l;
            }
            throw new ArgumentException("nome DNS troncato");
        }

        public static string ReadName(byte[] d, ref int i, int len)
        {
            var labels = new List<string>(); int pos = i; bool jumped = false; int guard = 0;
            while (true)
            {
                if (pos >= len || ++guard > 128) throw new ArgumentException("nome DNS non valido");
                int l = d[pos];
                if (l == 0) { pos++; break; }
                if ((l & 0xC0) == 0xC0)
                {
                    int ptr = (l & 0x3F) << 8 | d[pos + 1];
                    if (!jumped) i = pos + 2;
                    jumped = true; pos = ptr; continue;
                }
                labels.Add(Encoding.UTF8.GetString(d, pos + 1, l)); pos += 1 + l;
            }
            if (!jumped) i = pos;
            return string.Join(".", labels);
        }

        public static void WriteName(List<byte> p, string name)
        {
            foreach (var label in name.TrimEnd('.').Split('.'))
            {
                var b = Encoding.UTF8.GetBytes(label);
                if (b.Length > 63) throw new ArgumentException("etichetta DNS troppo lunga");
                p.Add((byte)b.Length); p.AddRange(b);
            }
            p.Add(0);
        }
    }

    /// <summary>mDNS / DNS-SD (RFC 6762, RFC 6763): domande PTR e lettura di PTR, SRV, TXT, A dalle risposte.</summary>
    public static class Mdns
    {
        public const string ServicesEnum = "_services._dns-sd._udp.local";
        public sealed class Record { public string Name = ""; public int Type; public string Data = ""; public int Port; }

        public static byte[] BuildQuery(params string[] names)
        {
            var p = new List<byte> { 0, 0, 0, 0, (byte)(names.Length >> 8), (byte)names.Length, 0, 0, 0, 0, 0, 0 };
            foreach (var n in names) { DnsWire.WriteName(p, n); p.AddRange(new byte[] { 0x00, 0x0C, 0x00, 0x01 }); } // PTR, IN
            return p.ToArray();
        }

        public static List<Record> Parse(byte[] d, int len)
        {
            var res = new List<Record>();
            if (d == null || len <= 0 || len > d.Length) return res;
            try
            {
                if (len < 12) return res;
                int qd = d[4] << 8 | d[5], total = (d[6] << 8 | d[7]) + (d[8] << 8 | d[9]) + (d[10] << 8 | d[11]);
                int i = 12;
                for (int q = 0; q < qd; q++) { i = DnsWire.SkipName(d, i, len); i += 4; }
                for (int k = 0; k < total && i < len; k++)
                {
                    var name = DnsWire.ReadName(d, ref i, len);
                    int type = d[i] << 8 | d[i + 1]; int rdlen = d[i + 8] << 8 | d[i + 9]; i += 10;
                    int start = i;
                    var r = new Record { Name = name, Type = type };
                    if (type == 12) { int j = i; r.Data = DnsWire.ReadName(d, ref j, len); }
                    else if (type == 1 && rdlen == 4) r.Data = $"{d[i]}.{d[i + 1]}.{d[i + 2]}.{d[i + 3]}";
                    else if (type == 33) { r.Port = d[i + 4] << 8 | d[i + 5]; int j = i + 6; r.Data = DnsWire.ReadName(d, ref j, len); }
                    else if (type == 16)
                    {
                        var parts = new List<string>(); int j = i;
                        while (j < start + rdlen) { int l = d[j]; if (l > 0) parts.Add(Encoding.UTF8.GetString(d, j + 1, Math.Min(l, start + rdlen - j - 1))); j += 1 + l; }
                        r.Data = string.Join(";", parts);
                    }
                    i = start + rdlen;
                    if (type == 12 || type == 1 || type == 33 || type == 16) res.Add(r);
                }
            }
            catch (IndexOutOfRangeException) { }
            catch (ArgumentException) { }
            return res;
        }

        /// <summary>Descrizione leggibile di un tipo di servizio DNS-SD (es. "_ipp._tcp.local" -> "IPP").</summary>
        public static string ServiceLabel(string type)
        {
            var t = type.Split('.')[0].TrimStart('_').ToLowerInvariant();
            return t switch
            {
                "ipp" or "ipps" => "stampa IPP", "printer" => "stampa LPD", "pdl-datastream" => "stampa RAW", "scanner" or "uscan" => "scanner",
                "airplay" => "AirPlay", "raop" => "AirPlay audio", "googlecast" => "Google Cast", "spotify-connect" => "Spotify Connect",
                "smb" => "condivisione SMB", "afpovertcp" => "AFP", "ssh" => "SSH", "sftp-ssh" => "SFTP", "http" => "web", "https" => "web TLS",
                "homekit" or "hap" => "HomeKit", "companion-link" => "Apple", "device-info" => "info dispositivo", "workstation" => "workstation",
                "sip" => "SIP", "rtsp" => "RTSP", "nvstream" => "streaming", "matter" or "matterc" => "Matter", "hue" => "Philips Hue",
                _ => t,
            };
        }
    }

    /// <summary>SSDP / UPnP (UPnP Device Architecture 2.0 §1.3): M-SEARCH e lettura delle intestazioni e della descrizione del dispositivo.</summary>
    public static class Ssdp
    {
        public static byte[] BuildSearch(int mx = 2) => Encoding.ASCII.GetBytes(
            "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: " + mx + "\r\nST: ssdp:all\r\nUSER-AGENT: " + Brand.Slug + "/" + Brand.Version + " UPnP/2.0\r\n\r\n");

        public static Dictionary<string, string> ParseHeaders(string text)
        {
            var h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var lines = (text ?? "").Replace("\r", "").Split('\n');
            if (lines.Length == 0 || !lines[0].StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase) && !lines[0].StartsWith("NOTIFY", StringComparison.OrdinalIgnoreCase)) return h;
            foreach (var l in lines.Skip(1))
            {
                int c = l.IndexOf(':'); if (c <= 0) continue;
                var k = l.Substring(0, c).Trim(); if (!h.ContainsKey(k)) h[k] = l.Substring(c + 1).Trim();
            }
            return h;
        }

        public static (string friendly, string manufacturer, string model) ParseDescription(string xml)
        {
            xml ??= "";
            string Tag(string t) { var m = Regex.Match(xml, "<" + t + @"\b[^>]*>\s*([^<]{1,200}?)\s*</" + t + ">", RegexOptions.IgnoreCase); return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value).Trim() : ""; }
            var model = (Tag("modelName") + " " + Tag("modelNumber")).Trim();
            return (Tag("friendlyName"), Tag("manufacturer"), model);
        }
    }

    public static class HttpInfo
    {
        public static string ExtractTitle(string html)
        {
            var m = Regex.Match(html ?? "", @"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!m.Success) return "";
            var t = Regex.Replace(WebUtility.HtmlDecode(m.Groups[1].Value), @"\s+", " ").Trim();
            return t.Length > 80 ? t.Substring(0, 79) + "…" : t;
        }

        public static string Header(string response, string name)
        {
            foreach (var l in (response ?? "").Replace("\r", "").Split('\n'))
            {
                if (l.Length == 0) break;
                if (l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) return l.Substring(name.Length + 1).Trim();
            }
            return "";
        }
    }

    /// <summary>SNMP v2c GetRequest minimo (RFC 3416, codifica BER X.690) per sysDescr/sysObjectID/sysName. Solo lettura.</summary>
    public static class SnmpLite
    {
        public const string SysDescr = "1.3.6.1.2.1.1.1.0", SysObjectId = "1.3.6.1.2.1.1.2.0", SysName = "1.3.6.1.2.1.1.5.0";

        public static byte[] BuildGet(string community, int requestId, params string[] oids)
        {
            var vbs = new List<byte>();
            foreach (var o in oids) vbs.AddRange(Tlv(0x30, Tlv(0x06, EncodeOid(o)).Concat(new byte[] { 0x05, 0x00 }).ToArray()));
            var pdu = Tlv(0xA0, Int(requestId).Concat(Int(0)).Concat(Int(0)).Concat(Tlv(0x30, vbs.ToArray())).ToArray());
            return Tlv(0x30, Int(1).Concat(Tlv(0x04, Encoding.ASCII.GetBytes(community))).Concat(pdu).ToArray()); // versione 1 = v2c
        }

        public static byte[] EncodeOid(string oid)
        {
            var a = oid.Split('.').Select(uint.Parse).ToArray();
            if (a.Length < 2) throw new ArgumentException("OID troppo corto");
            var r = new List<byte> { (byte)(a[0] * 40 + a[1]) };
            foreach (var v in a.Skip(2))
            {
                var tmp = new Stack<byte>(); var x = v; tmp.Push((byte)(x & 0x7F)); x >>= 7;
                while (x > 0) { tmp.Push((byte)(0x80 | (x & 0x7F))); x >>= 7; }
                r.AddRange(tmp);
            }
            return r.ToArray();
        }

        public static string DecodeOid(byte[] d, int i, int len)
        {
            var parts = new List<ulong> { (ulong)(d[i] / 40), (ulong)(d[i] % 40) };
            ulong v = 0;
            for (int k = i + 1; k < i + len; k++) { v = v << 7 | (uint)(d[k] & 0x7F); if ((d[k] & 0x80) == 0) { parts.Add(v); v = 0; } }
            return string.Join(".", parts);
        }

        private static byte[] Int(int v)
        {
            var b = BitConverter.GetBytes(v); if (BitConverter.IsLittleEndian) Array.Reverse(b);
            int s = 0; while (s < 3 && ((b[s] == 0 && (b[s + 1] & 0x80) == 0) || (b[s] == 0xFF && (b[s + 1] & 0x80) != 0))) s++;
            return Tlv(0x02, b.Skip(s).ToArray());
        }

        private static byte[] Tlv(byte tag, byte[] v)
        {
            var r = new List<byte> { tag };
            if (v.Length < 128) r.Add((byte)v.Length);
            else if (v.Length < 256) { r.Add(0x81); r.Add((byte)v.Length); }
            else { r.Add(0x82); r.Add((byte)(v.Length >> 8)); r.Add((byte)v.Length); }
            r.AddRange(v); return r.ToArray();
        }

        private static (int tag, int len, int start) Read(byte[] d, int i)
        {
            int tag = d[i]; int l = d[i + 1]; int s = i + 2;
            if ((l & 0x80) != 0) { int n = l & 0x7F; l = 0; for (int k = 0; k < n; k++) l = l << 8 | d[s + k]; s += n; }
            return (tag, l, s);
        }

        /// <summary>Valori della risposta (OID -> testo); vuoto se non è una GetResponse valida per requestId.</summary>
        public static Dictionary<string, string> ParseResponse(byte[] d, int len, int requestId)
        {
            var res = new Dictionary<string, string>();
            if (d == null || len <= 0 || len > d.Length) return res;
            try
            {
                var msg = Read(d, 0); if (msg.tag != 0x30 || msg.start + msg.len > len || len > d.Length) return res;
                var ver = Read(d, msg.start); var com = Read(d, ver.start + ver.len); var pdu = Read(d, com.start + com.len);
                if (pdu.tag != 0xA2) return res;
                var rid = Read(d, pdu.start); int id = 0; for (int k = 0; k < rid.len; k++) id = id << 8 | d[rid.start + k];
                if (rid.len > 0 && (d[rid.start] & 0x80) != 0) id -= 1 << (8 * rid.len);
                if (id != requestId) return res;
                var es = Read(d, rid.start + rid.len); var ei = Read(d, es.start + es.len); var list = Read(d, ei.start + ei.len);
                int i = list.start;
                while (i < list.start + list.len)
                {
                    var vb = Read(d, i); var o = Read(d, vb.start); var val = Read(d, o.start + o.len);
                    var oid = DecodeOid(d, o.start, o.len);
                    string v = val.tag switch
                    {
                        0x04 => new string(Encoding.UTF8.GetString(d, val.start, val.len).Where(c => c >= ' ' || c == '\n').ToArray()).Replace("\n", " ").Trim(),
                        0x06 => DecodeOid(d, val.start, val.len),
                        0x02 or 0x41 or 0x42 or 0x43 => d.Skip(val.start).Take(val.len).Aggregate(0L, (a, b) => a << 8 | b).ToString(),
                        _ => "",
                    };
                    if (val.tag != 0x80 && val.tag != 0x81 && val.tag != 0x82) res[oid] = v;
                    i = vb.start + vb.len;
                }
            }
            catch (IndexOutOfRangeException) { }
            catch (ArgumentException) { }
            return res;
        }
    }
}
