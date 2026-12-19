// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.Net
{
    public enum MapKind { Router = 0, Switch = 1, AccessPoint = 2, Pc = 3, Printer = 4, Phone = 5, Nas = 6, Starlink = 7, Camera = 8, Unknown = 9, Firewall = 10, Smartphone = 11, Server = 12, Pbx = 13, Controller = 14 }
    public enum MapState { Unknown = 0, Up = 1, Slow = 2, Down = 3 }
    public enum MapLayout { Tree = 0, Star = 1, Grid = 2 }
    /// <summary>Vista «schede» (predefinita, usata per stampa e PDF): riquadri rettangolari con dettagli; vista «live»: nodi circolari
    /// compatti, client attorno al loro apparato, archi curvi animati colorati per banda.</summary>
    public enum MapView { Cards = 0, Live = 1 }
    public enum LinkMedium { Unknown = 0, Cable = 1, Wifi24 = 2, Wifi5 = 3, Wifi = 4 }

    public sealed class MapSample { public DateTime At; public double Ms; }

    /// <summary>Stile di un collegamento (tipo, velocità, colore, porte): condiviso dal collegamento a monte di un dispositivo (MapNode)
    /// e dai collegamenti aggiuntivi/ridondanti (MapExtraLink, formato 3).</summary>
    public class LinkStyle
    {
        public LinkMedium Medium = LinkMedium.Unknown;
        /// <summary>true se il tipo (cablato/wireless) è stato impostato a mano; non viene sovrascritto dal rilevamento.</summary>
        public bool MediumSet;
        /// <summary>Velocità del collegamento verso l'apparato a monte (Mbit/s, 0 = non specificata). Per i cavi determina il colore, salvo override manuale.</summary>
        public int SpeedMbps;
        /// <summary>Velocità impostata a mano nel menu; non viene sovrascritta dalla NIC locale.</summary>
        public bool SpeedSet;
        /// <summary>Collegamento verificato (NIC locale, o in futuro LLDP/SNMP). Il tratteggio dipende solo dal mezzo (Wi-Fi), non da questo flag.</summary>
        public bool LinkVerified;
        /// <summary>Colore del collegamento in esadecimale «#RRGGBB»; vuoto = colore standard (o quello del tipo, se impostato sulla mappa).</summary>
        public string Color = "";
        /// <summary>Etichette di porta agli estremi del collegamento («Port 3»), vuote finché non note (fase 2).</summary>
        public string PortUp = "", PortDown = "";
    }

    /// <summary>alpha15 v8 (formato 3): collegamento aggiuntivo (ridondante) tra due dispositivi, oltre a quello «a monte» di ciascuno.
    /// From = lato a monte, To = lato a valle (solo per la direzione del disegno).</summary>
    public sealed class MapExtraLink : LinkStyle
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8);
        public uint From, To;
    }

    public sealed class MapNode : LinkStyle
    {
        /// <summary>Formato 3: dispositivo senza collegamento a monte (linea eliminata a mano): non torna appeso al gateway.</summary>
        public bool NoLink;
        public uint Ip; public string Mac = "", Vendor = "", Name = "", TypeText = "";
        public MapKind Kind = MapKind.Unknown;
        /// <summary>Tipo del dispositivo impostato a mano (un nuovo rilevamento non lo sovrascrive).</summary>
        public bool KindSet;
        public bool IsGateway;
        /// <summary>Posizione nel piano della mappa (unità logiche, ~1 px a zoom 100%).</summary>
        public double X, Y;
        /// <summary>Posizione bloccata: non si trascina e i layout automatici non la spostano.</summary>
        public bool Locked;
        /// <summary>Spostato a mano (i layout automatici lo rispettano solo se bloccato).</summary>
        public bool Moved;
        /// <summary>alpha14.2: trovato dalla rilevazione periodica durante il monitoraggio; badge «NUOVO» fino a conferma (clic)
        /// o fine sessione (non salvato: alla riapertura della mappa il dispositivo c'è, il badge no).</summary>
        [JsonIgnore] public bool IsNew;
        /// <summary>Apparato a monte (0 = gateway). Oggi: impostato a mano o nei dati di esempio; in rilevamento resta 0 e si usa il gateway. LLDP/SNMP (fase 2) non è ancora collegato alla mappa.</summary>
        public uint Parent;
        /// <summary>Porte dell'apparato (switch), -1 = non note. Segnale Wi-Fi in dBm (0 = non noto).</summary>
        public int Ports = -1, SignalDbm;
        public double Rtt = -1; public DateTime? LastReply, LastCheck, FirstMiss, DownSince;
        public int Misses, Checks, Replies;
        public MapState State = MapState.Unknown;
        public List<MapSample> History = new List<MapSample>();
        public string IpText => Ipv4Subnet.ToIp(Ip);
        public string Label => Name.Length > 0 ? Name : (Vendor.Length > 0 ? Vendor : "");
        public double UptimePct => Checks == 0 ? -1 : 100.0 * Replies / Checks;
    }

    public sealed class MapGroup
    {
        public string Id = Guid.NewGuid().ToString("N").Substring(0, 8), Name = "", Color = "#29ABE2";
        public List<uint> Members = new List<uint>();
    }

    public sealed class MapEvent { public DateTime At; public uint Ip; public string Name = "", Kind = "", Text = ""; public double DownSeconds; }

    public sealed class NetMapDoc
    {
        /// <summary>Versione del formato file. Assente o 0 nelle mappe precedenti (compatibili). Alla scrittura è sempre CurrentFormat.</summary>
        public int FormatVersion;
        public string Name = "", Subnet = "", Adapter = "", Stamp = "";
        public uint Gateway;
        public DateTime Created = DateTime.Now, Updated = DateTime.Now;
        public List<MapNode> Nodes = new List<MapNode>();
        public List<MapGroup> Groups = new List<MapGroup>();
        public List<MapEvent> Events = new List<MapEvent>();
        public MapLayout Layout = MapLayout.Tree;
        public MapView View = MapView.Cards;
        /// <summary>Etichette secondarie (produttore, porte, badge velocità sui collegamenti).</summary>
        public bool Labels = true;
        public double SlowMs = 50; public int DownAfter = 3; public int IntervalS = 5;
        /// <summary>alpha14.2: durante il monitoraggio, scansione leggera periodica della subnet (ping + ARP) per i nuovi dispositivi.</summary>
        public bool DetectNew = true; public int DetectEveryS = 300;
        public bool Snap = true; public double GridStep = 20;
        /// <summary>Colore di tipo (cablato / Wi-Fi / senza tipo), «#RRGGBB»; vuoto = standard (blu / viola / grigio tratteggiato).</summary>
        public string CableColor = "", WifiColor = "", UnknownColor = "";
        /// <summary>Formato 2 (alpha15): sfondo di stampa, PDF, PNG e SVG. false = bianco (predefinito, risparmia inchiostro); true = nero (tema Matrix). Le mappe precedenti non hanno il campo: restano bianche.</summary>
        public bool PrintDark;
        /// <summary>Formato 3: collegamenti aggiuntivi (ridondanti) tra due dispositivi.</summary>
        public List<MapExtraLink> Extra = new List<MapExtraLink>();
        public MapNode? Node(uint ip) => Nodes.FirstOrDefault(n => n.Ip == ip);
        /// <summary>Apparato a monte effettivo (quello impostato se esiste ed è diverso dal nodo, altrimenti il gateway).</summary>
        public MapNode? Up(MapNode n) { if (n.IsGateway || n.NoLink) return null; var p = n.Parent != 0 && n.Parent != n.Ip ? Node(n.Parent) : null; if (p != null && !Loops(n, p)) return p; return GatewayNode == n ? null : GatewayNode; }
        private bool Loops(MapNode n, MapNode p) { var seen = new HashSet<uint> { n.Ip }; var c = p; while (c != null && !c.IsGateway) { if (!seen.Add(c.Ip)) return true; c = c.Parent != 0 ? Node(c.Parent) : null; } return false; }
        public List<MapNode> Children(MapNode p) => Nodes.Where(n => Up(n) == p).ToList();
        public MapNode? GatewayNode => Nodes.FirstOrDefault(n => n.IsGateway);
    }

    [JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(NetMapDoc))]
    [JsonSerializable(typeof(MapExtraLink))]
    internal partial class NetMapJson : JsonSerializerContext { }

    /// <summary>
    /// Mappa di rete (alpha14): nodi dai risultati del rilevamento, tipo e icona, layout automatici
    /// (albero gerarchico dal gateway, stella, griglia), allinea/distribuisci, gruppi, monitoraggio con allarmi caduta/ritorno.
    /// </summary>
    public static partial class NetMap
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public const double NodeW = 64, NodeH = 64, LabelH = 46;
        /// <summary>Scheda (vista schede): 184×80; nodo circolare (vista live): raggio 24 con IP e nome sotto.</summary>
        // alpha14.2: schede e celle più grandi per i caratteri +2 pt
        public const double CardW = 214, CardH = 104, LiveR = 24, LiveLabelH = 54, CellW = 236, CellH = 176; // alpha14.2: 22 pt fra le schede
        /// <summary>Riquadro occupato dal nodo nella vista (sinistra, alto, destra, basso) attorno al centro X,Y.</summary>
        public static (double l, double t, double r, double b) Box(MapNode n, MapView v) => v == MapView.Live
            ? (n.X - Math.Max(LiveR, 78), n.Y - LiveR - 8, n.X + Math.Max(LiveR, 78), n.Y + LiveR + LiveLabelH)
            : (n.X - CardW / 2, n.Y - CardH / 2, n.X + CardW / 2, n.Y + CardH / 2);
        public static string SpeedText(int mbps) => mbps <= 0 ? "" : mbps >= 1000 ? (mbps / 1000.0).ToString(mbps % 1000 == 0 ? "0" : "0.#", CultureInfo.InvariantCulture) + "G" : mbps + "M";
        /// <summary>Etichetta di velocità solo se è nota (niente «100M» inventati).</summary>
        public static string SpeedLabel(int mbps) => mbps <= 0 ? "" : SpeedText(mbps);
        public static string MediumText(LinkMedium m) => m switch
        {
            LinkMedium.Cable => "cavo", LinkMedium.Wifi24 => "Wi-Fi 2,4 GHz", LinkMedium.Wifi5 => "Wi-Fi 5 GHz",
            LinkMedium.Wifi => "Wi-Fi", _ => "da impostare"
        };
        public static bool Wifi(LinkMedium m) => m is LinkMedium.Wifi24 or LinkMedium.Wifi5 or LinkMedium.Wifi;
        public static LinkMedium MediumGroup(LinkMedium m) => Wifi(m) ? LinkMedium.Wifi : m == LinkMedium.Cable ? LinkMedium.Cable : LinkMedium.Unknown;
        /// <summary>Didascalia: tipo di collegamento (cavo, Wi-Fi; vuota se il tipo non è impostato) e, solo se nota, la velocità.</summary>
        public static string LinkCaption(LinkStyle n)
        {
            if (n.Medium == LinkMedium.Unknown) return "";
            var typ = Wifi(n.Medium)
                ? (n.Medium == LinkMedium.Wifi5 ? "Wi-Fi 5" : n.Medium == LinkMedium.Wifi24 ? "Wi-Fi 2,4" : "Wi-Fi")
                : "cavo";
            var sp = SpeedLabel(n.SpeedMbps);
            return sp.Length > 0 ? typ + " · " + sp : typ;
        }

        /// <summary>Palette predefinita ad alto contrasto (scuro / bianco) per la scelta manuale del colore.</summary>
        public static readonly (string Hex, string Light, string Name)[] ColorPalette =
        {
            ("#3B82F6", "#1D4ED8", "Blu"),
            ("#C084FC", "#6D28D9", "Viola"),
            ("#4ADE80", "#15803D", "Verde"),
            ("#F5A623", "#C2410C", "Arancio"),
            ("#22D3EE", "#0E7490", "Ciano"),
            ("#F87171", "#B91C1C", "Rosso"),
            ("#FACC15", "#A16207", "Giallo"),
            ("#B0FF00", "#3F6B00", "Lime"),
            ("#FF4FD8", "#A21CAF", "Magenta"),
            ("#9CA3AF", "#374151", "Grigio"),
        };
        public const string StandardCable = "#3B82F6", StandardCableLight = "#1D4ED8";
        public const string StandardWifi = "#C084FC", StandardWifiLight = "#6D28D9";
        /// <summary>Grigio neutro del collegamento ancora senza tipo (anteprima iniziale tratteggiata): ben visibile su scuro e su bianco e diverso da tutti i colori di velocità.</summary>
        public const string StandardUnknown = "#9CA3AF", StandardUnknownLight = "#4B5563";
        /// <summary>Palette velocità delle linee cablate (mai viola: il viola è il wireless). 0 = blu standard.</summary>
        public static readonly (int Mbps, string Label, string Hex, string Light)[] SpeedPalette =
        {
            (10, "10M", "#4ADE80", "#15803D"),
            (100, "100M", "#FBBF24", "#B45309"),
            (1000, "1G", "#E11D8A", "#9D174D"),
            (2500, "2,5G", "#22D3EE", "#0E7490"),
            (10000, "10G", "#F5A623", "#C2410C"),
        };
        public static int SpeedBucket(int mbps)
        {
            if (mbps <= 0) return 0;
            if (mbps < 50) return 10;
            if (mbps < 500) return 100;
            if (mbps < 1750) return 1000;
            if (mbps < 6250) return 2500;
            return 10000;
        }
        public static string SpeedBucketLabel(int mbps)
        {
            var b = SpeedBucket(mbps);
            if (b <= 0) return "non specificata";
            foreach (var p in SpeedPalette) if (p.Mbps == b) return p.Label;
            return SpeedText(b);
        }
        public static string SpeedColor(int mbps, bool light)
        {
            var b = SpeedBucket(mbps);
            if (b <= 0) return light ? StandardCableLight : StandardCable;
            foreach (var p in SpeedPalette)
                if (p.Mbps == b) return light ? p.Light : p.Hex;
            return light ? StandardCableLight : StandardCable;
        }

        public static string NormHex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return "";
            var h = hex.Trim(); if (!h.StartsWith("#")) h = "#" + h;
            if (h.Length == 4) h = "#" + h[1] + h[1] + h[2] + h[2] + h[3] + h[3];
            return h.Length >= 7 ? h[..7].ToUpperInvariant() : "";
        }
        public static string PaletteName(string hex)
        {
            var h = NormHex(hex);
            foreach (var p in ColorPalette)
                if (NormHex(p.Hex) == h || NormHex(p.Light) == h) return p.Name;
            return "";
        }
        public static string ResolveColor(string hex, bool light)
        {
            var h = NormHex(hex); if (h.Length == 0) return "";
            foreach (var p in ColorPalette)
                if (NormHex(p.Hex) == h || NormHex(p.Light) == h) return light ? p.Light : p.Hex;
            return h;
        }
        public static string StandardColor(LinkMedium m, bool light) => MediumGroup(m) switch
        {
            LinkMedium.Cable => light ? StandardCableLight : StandardCable,
            LinkMedium.Wifi => light ? StandardWifiLight : StandardWifi,
            _ => light ? StandardUnknownLight : StandardUnknown
        };
        /// <summary>Colore effettivo: override manuale (o del tipo), altrimenti per i cavi il colore della velocità (0 = blu standard), per il Wi-Fi il viola, senza tipo il grigio (tratteggiato).</summary>
        public static string EffectiveColor(NetMapDoc d, LinkStyle n, bool light)
        {
            var raw = NormHex(n.Color);
            if (raw.Length == 0)
            {
                var g = MediumGroup(n.Medium);
                raw = NormHex(g == LinkMedium.Cable ? d.CableColor : g == LinkMedium.Wifi ? d.WifiColor : d.UnknownColor);
            }
            if (raw.Length > 0) return ResolveColor(raw, light);
            if (MediumGroup(n.Medium) == LinkMedium.Cable) return SpeedColor(n.SpeedMbps, light);
            return StandardColor(n.Medium, light);
        }
        public static bool HasCustomColor(NetMapDoc d, LinkStyle n) =>
            NormHex(n.Color).Length > 0 || NormHex(MediumGroup(n.Medium) == LinkMedium.Cable ? d.CableColor : MediumGroup(n.Medium) == LinkMedium.Wifi ? d.WifiColor : d.UnknownColor).Length > 0;
        public static double LinkWidth(LinkStyle n) => 2.4;
        public static void SetLinkMedium(LinkStyle n, LinkMedium m)
        {
            var g = MediumGroup(m);
            n.Medium = g == LinkMedium.Wifi && (m == LinkMedium.Wifi24 || m == LinkMedium.Wifi5) ? m : g;
            n.MediumSet = g != LinkMedium.Unknown;
            n.LinkVerified = g != LinkMedium.Unknown;
            if (g != LinkMedium.Cable) { n.SpeedMbps = 0; n.SpeedSet = false; }
        }
        public static void SetLinkSpeed(LinkStyle n, int mbps)
        {
            n.SpeedMbps = mbps <= 0 ? 0 : SpeedBucket(mbps);
            n.SpeedSet = true;
        }
        public static void SetKind(MapNode n, MapKind k)
        {
            n.Kind = k;
            n.KindSet = true;
            n.TypeText = KindText(k);
        }
        public static MapKind[] AllKinds { get; } = ((MapKind[])Enum.GetValues(typeof(MapKind))).OrderBy(k => k == MapKind.Unknown ? 1 : 0).ThenBy(k => (int)k).ToArray();
        public static void SetLinkColor(LinkStyle n, string hex) => n.Color = NormHex(hex);
        public static void SetTypeColor(NetMapDoc d, LinkMedium m, string hex)
        {
            var h = NormHex(hex); var g = MediumGroup(m);
            if (g == LinkMedium.Cable) d.CableColor = h;
            else if (g == LinkMedium.Wifi) d.WifiColor = h;
            else d.UnknownColor = h;
        }
        /// <summary>Ripristina i colori standard (tipo e singoli collegamenti). I tipi impostati a mano restano.</summary>
        public static void ResetColors(NetMapDoc d)
        {
            d.CableColor = d.WifiColor = d.UnknownColor = "";
            foreach (var n in d.Nodes) n.Color = "";
        }

        public static string KindText(MapKind k) => k switch
        {
            MapKind.Router => "Router / gateway", MapKind.Switch => "Switch", MapKind.AccessPoint => "Access point", MapKind.Pc => "Host / client", MapKind.Printer => "Stampante",
            MapKind.Phone => "Telefono / VoIP", MapKind.Nas => "NAS", MapKind.Starlink => "Starlink", MapKind.Camera => "Telecamera",
            MapKind.Firewall => "Firewall", MapKind.Smartphone => "Smartphone", MapKind.Server => "Server", MapKind.Pbx => "Centralino (PBX)", MapKind.Controller => "Controller (Wi-Fi/AP)", _ => "Sconosciuto"
        };
        public static bool Infra(MapKind k) => k is MapKind.Router or MapKind.Switch or MapKind.AccessPoint or MapKind.Starlink or MapKind.Firewall;

        /// <summary>Icona dal tipo probabile (DeviceType), produttore e nome.</summary>
        public static MapKind KindFrom(string deviceType, string vendor, string name, bool gateway)
        {
            if (gateway) return MapKind.Router;
            var t = ((deviceType ?? "") + " " + (vendor ?? "") + " " + (name ?? "")).ToLowerInvariant();
            bool H(params string[] k) => k.Any(t.Contains);
            if (H("starlink", "space exploration", "dishy")) return MapKind.Starlink;
            if (H("stampante", "printer", "laserjet", "officejet")) return MapKind.Printer;
            if (H("pbx", "centralino", "asterisk", "3cx")) return MapKind.Pbx;
            if (H("smartphone", "iphone", "android")) return MapKind.Smartphone;
            if (H("telefono", "voip", "yealink", "snom", "fanvil", "gigaset", "polycom")) return MapKind.Phone;
            if (H("nas", "synology", "qnap", "diskstation")) return MapKind.Nas;
            if (H("telecamera", "nvr", "hikvision", "dahua", "camera")) return MapKind.Camera;
            if (H("controller", "omada", "cloud key", "cloudkey")) return MapKind.Controller;
            if (H("firewall", "fortinet", "fortigate", "pfsense", "opnsense", "sophos", "watchguard", "palo alto")) return MapKind.Firewall;
            if (H("unifi", "ubiquiti", "access point", "-ap", "ap-", "aruba", "ruckus", "eap")) return MapKind.AccessPoint;
            if (H("switch", "cisco", "procurve", "apparato di rete", "huawei", "juniper", "-sw", "sw-")) return MapKind.Switch;
            if (H("router", "mikrotik", "fritz", "draytek", "gw")) return MapKind.Router;
            if (H("server", "esxi", "proxmox")) return MapKind.Server;
            if (H("pc", "windows", "apple", "raspberry", "linux", "macchina virtuale", "tv / media")) return MapKind.Pc;
            return MapKind.Unknown;
        }

        public static NetMapDoc FromHosts(IEnumerable<HostResult> hosts, uint gateway, string subnet, string adapter)
        {
            var d = new NetMapDoc { Subnet = subnet, Gateway = gateway, Adapter = adapter };
            foreach (var h in hosts.Where(h => h.Alive).OrderBy(h => h.Ip)) Merge(d, h);
            if (gateway != 0 && d.Node(gateway) == null) d.Nodes.Insert(0, new MapNode { Ip = gateway, IsGateway = true, Kind = MapKind.Router, TypeText = "Router / gateway", Name = "gateway" });
            AutoLayout(d, d.Layout, true);
            return d;
        }

        /// <summary>
        /// alpha15 v7: la mappa non indovina più tipo e velocità, nemmeno per la scheda locale: alla prima anteprima tutti i
        /// collegamenti sono grigi tratteggiati e il tipo (cablato/wireless) e la velocità si impostano a mano dal menu.
        /// Il metodo restituisce soltanto il nodo dell'host locale (per evidenziarlo), senza modificarlo.
        /// </summary>
        public static MapNode? ApplyLocalNic(NetMapDoc d, uint localIp, bool wireless, long speedBps, bool virtualNic = false)
        {
            if (localIp == 0) return null;
            return d.Node(localIp);
        }
        public static MapNode? ApplyLocalNic(NetMapDoc d, NicCandidate nic) =>
            nic == null ? null : ApplyLocalNic(d, nic.Ip, nic.Wireless, nic.Speed, nic.Virtual);

        /// <summary>Aggiunge o aggiorna un host (nuovo rilevamento su una mappa esistente: posizioni conservate).</summary>
        public static MapNode Merge(NetMapDoc d, HostResult h)
        {
            var n = d.Node(h.Ip);
            bool isNew = n == null;
            n ??= new MapNode { Ip = h.Ip };
            if (h.Mac.Length > 0) n.Mac = h.Mac; if (h.Vendor.Length > 0) n.Vendor = h.Vendor;
            var nm = h.DisplayName; if (nm.Length > 0) n.Name = nm;
            n.IsGateway = h.Ip == d.Gateway;
            if (!n.KindSet)
            {
                n.TypeText = h.DeviceType;
                n.Kind = KindFrom(h.DeviceType, n.Vendor, n.Name, n.IsGateway);
            }
            if (h.PingOk && h.Rtt >= 0) { n.Rtt = h.Rtt; n.LastReply = DateTime.Now; n.State = h.Rtt >= d.SlowMs ? MapState.Slow : MapState.Up; }
            else if (h.Alive && n.State == MapState.Unknown) n.State = MapState.Up;
            if (isNew) d.Nodes.Add(n);
            return n;
        }

        // -------------------------------------------------------------- nuovi dispositivi (alpha14.2)
        public const string NewKind = "nuovo";
        /// <summary>Rilevazione periodica attiva e dovuta? (prima volta subito, poi ogni DetectEveryS, minimo 60 s.)</summary>
        public static bool SweepDue(NetMapDoc d, DateTime? last, DateTime now) => d.DetectNew && (last == null || (now - last.Value).TotalSeconds >= Math.Max(60, d.DetectEveryS));
        /// <summary>Profilo leggero della rilevazione periodica: solo ping + ARP + produttore, pochi host in parallelo, ritmo basso.</summary>
        public static ScanProfile SweepProfile() => new ScanProfile
        {
            Name = "Rilevazione nuovi", Builtin = true, Deep = false, Ports = "", PingTimeoutMs = 400, ConnectTimeoutMs = 250,
            Parallel = 24, PortParallel = 2, Retries = 0, RatePerSecond = 60, Dns = true, NetBios = false,
        };
        /// <summary>Aggiunge un dispositivo trovato dalla rilevazione periodica se non è già in mappa: posto nel layout corrente
        /// (vicino all'apparato a monte) senza spostare nessun altro nodo, badge NUOVO, evento «NUOVO DISPOSITIVO».</summary>
        public static MapNode? AddDiscovered(NetMapDoc d, HostResult h, DateTime now)
        {
            if (h.Ip == 0 || d.Node(h.Ip) != null || !(h.PingOk || h.Alive || h.Mac.Length > 0)) return null;
            if (d.Subnet.Length > 0 && Ipv4Subnet.TryParse(d.Subnet, out var net, out _) && net != null && (h.Ip & net.Mask) != net.Network) return null;
            var n = Merge(d, h); n.IsNew = true; n.Moved = false; n.Locked = false;
            PlaceNew(d, n);
            var who = string.Join(" · ", new[] { n.Name, n.Vendor }.Where(s => s.Length > 0));
            d.Events.Add(new MapEvent { At = now, Ip = n.Ip, Name = Short(n), Kind = NewKind, Text = $"NUOVO DISPOSITIVO {n.IpText}" + (who.Length > 0 ? " (" + who + ")" : "") });
            return n;
        }
        /// <summary>Conferma (toglie il badge NUOVO).</summary>
        public static int ConfirmNew(NetMapDoc d, IEnumerable<MapNode>? only = null) { int k = 0; foreach (var n in only ?? d.Nodes) if (n.IsNew) { n.IsNew = false; k++; } return k; }
        private static void PlaceNew(NetMapDoc d, MapNode n)
        {
            var others = d.Nodes.Where(k => k != n).ToList();
            if (others.Count == 0) { n.X = 0; n.Y = 0; return; }
            var up = d.Up(n); var sib = up == null ? new List<MapNode>() : d.Children(up).Where(k => k != n).ToList();
            double x, y;
            if (d.Layout == MapLayout.Grid || up == null)
            {
                double maxY = others.Max(k => k.Y); var row = others.Where(k => Math.Abs(k.Y - maxY) < 1).ToList();
                x = row.Max(k => k.X) + CellW; y = maxY;
            }
            else if (d.Layout == MapLayout.Star)
            {
                double rr = sib.Count > 0 ? sib.Average(k => Math.Sqrt((k.X - up.X) * (k.X - up.X) + (k.Y - up.Y) * (k.Y - up.Y))) : 280;
                var ang = sib.Select(k => Math.Atan2(k.Y - up.Y, k.X - up.X)).OrderBy(a => a).ToList(); double a0 = -Math.PI / 2;
                if (ang.Count > 0) { double gap = -1; for (int i = 0; i < ang.Count; i++) { double a = ang[i], b = i + 1 < ang.Count ? ang[i + 1] : ang[0] + 2 * Math.PI; if (b - a > gap) { gap = b - a; a0 = (a + b) / 2; } } }
                x = up.X + rr * Math.Cos(a0); y = up.Y + rr * Math.Sin(a0);
            }
            else if (sib.Count > 0) { double maxY = sib.Max(k => k.Y); x = sib.Where(k => Math.Abs(k.Y - maxY) < 1).Max(k => k.X) + CellW; y = maxY; }
            else { x = up.X; y = up.Y + CellH; }
            n.X = Math.Round(x); n.Y = Math.Round(y);
            Separate(d, new[] { n }); // si sposta SOLO il nuovo nodo, mai quelli bloccati o messi a mano
        }

        // -------------------------------------------------------------- layout
        /// <summary>Layout automatico dei nodi non bloccati. Albero: gerarchia dal gateway secondo l'apparato a monte (apparati di rete
        /// come sotto-alberi affiancati, dispositivi finali in blocchi di 3 colonne sotto il loro apparato). Stella: gateway al
        /// centro, apparati sul primo anello, client raggruppati a ventaglio attorno al loro apparato. Griglia: per IP.</summary>
        public static void AutoLayout(NetMapDoc d, MapLayout layout, bool all = false)
        {
            d.Layout = layout;
            var gw = d.GatewayNode;
            // alpha14.2: STESSA spaziatura per le due viste (prima la vista live usava celle 150×140: passando alle schede, in
            // anteprima di stampa ed export, le schede si sovrapponevano). Le posizioni valgono per schermo, anteprima e tutti gli export.
            double cw = CellW, ch = CellH;
            if (layout == MapLayout.Grid || gw == null)
            {
                var list = d.Nodes.OrderBy(n => n.IsGateway ? 0 : 1).ThenBy(n => Infra(n.Kind) ? 0 : 1).ThenBy(n => n.Ip).ToList();
                int cols = Math.Max(3, (int)Math.Ceiling(Math.Sqrt(list.Count * 1.6)));
                for (int i = 0; i < list.Count; i++) Place(d, list[i], (i % cols) * cw, (i / cols) * ch);
            }
            else if (layout == MapLayout.Star)
            {
                // settori proporzionali: ogni apparato del primo anello ha un settore ampio quanto i suoi client, che stanno
                // a ventaglio nel settore (raggruppati attorno al loro AP/switch); i client del gateway hanno un settore proprio
                double cx = gw.X, cy = gw.Y; if (!gw.Locked) { cx = 0; cy = 0; Place(d, gw, 0, 0); }
                var inf = Desc(d, gw).Where(n => Infra(n.Kind)).ToList();
                var owners = new List<MapNode?>(); if (d.Children(gw).Any(k => !Infra(k.Kind))) owners.Add(null); owners.AddRange(inf);
                var kidsOf = owners.ToDictionary(o => o?.Ip ?? 0, o => d.Children(o ?? gw).Where(k => !Infra(k.Kind)).OrderBy(k => (int)k.Kind).ThenBy(k => k.Ip).ToList());
                double W = owners.Sum(o => Math.Max(1, kidsOf[o?.Ip ?? 0].Count));
                int nRing = Math.Max(1, owners.Count);
                double r1 = Math.Max(280, nRing * cw * 1.1 / (2 * Math.PI));
                double r2 = Math.Max(r1 + Math.Max(cw, ch) * 1.08, cw * 1.05 * W / (2 * Math.PI));
                double acc = 0;
                bool flat = d.Nodes.All(n => n == gw || d.Up(n) == gw) && inf.All(i => d.Children(i).Count == 0);
                if (flat && d.Nodes.Count > 1)
                {
                    kidsOf[0] = d.Children(gw).OrderBy(k => Infra(k.Kind) ? 0 : 1).ThenBy(k => (int)k.Kind).ThenBy(k => k.Ip).ToList();
                    // alpha14.2: solo client del gateway (caso tipico di casa: 9 dispositivi) → un solo anello ellittico, il più
                    // stretto senza sovrapposizioni; prima stavano sul secondo anello (r ≈ 550) e la mappa non entrava in un foglio.
                    // Vale anche con AP/switch «foglia» (senza client propri), come l'AP .179
                    var kids = kidsOf[0]; var f = Footprint(new MapNode());
                    double fw = f.r - f.l + 12, fh = f.b - f.t + 12;
                    (double x, double y) P(int i, double rx, double ry) { var a = -Math.PI / 2 + 2 * Math.PI * (i + 0.5) / kids.Count; return (cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)); }
                    bool Ok(double rx, double ry)
                    {
                        var pts = Enumerable.Range(0, kids.Count).Select(i => P(i, rx, ry)).Append((x: cx, y: cy)).ToList();
                        for (int i = 0; i < pts.Count; i++) for (int j = i + 1; j < pts.Count; j++)
                                if (Math.Abs(pts[i].x - pts[j].x) < fw && Math.Abs(pts[i].y - pts[j].y) < fh) return false;
                        return true;
                    }
                    // raggi minimi: per ogni rx il più piccolo ry valido; si sceglie la coppia più compatta (rapporto ≈ 1,4 come lo schermo)
                    double sx = 0, sy = 0, best = double.MaxValue;
                    for (double rx = fw * 0.5; rx <= 3000; rx += 8)
                    {
                        double ry = fh * 0.5; while (ry <= 3000 && !Ok(rx, ry)) ry += 8;
                        if (ry > 3000) continue;
                        double score = Math.Max((2 * rx + fw) / 1.4, 2 * ry + fh);
                        if (score < best - 1e-9) { best = score; sx = rx; sy = ry; }
                        if ((2 * rx + fw) / 1.4 > best) break;
                    }
                    for (int i = 0; i < kids.Count; i++) { var p = P(i, Math.Round(sx), Math.Round(sy)); Place(d, kids[i], p.x, p.y); }
                    owners.Clear();
                }
                foreach (var o in owners)
                {
                    var kids = kidsOf[o?.Ip ?? 0]; double share = Math.Max(1, kids.Count) / W * 2 * Math.PI, mid = -Math.PI / 2 + acc + share / 2; acc += share;
                    if (o != null) Place(d, o, cx + r1 * Math.Cos(mid), cy + r1 * Math.Sin(mid));
                    for (int i = 0; i < kids.Count; i++)
                    {
                        var a = mid - share / 2 + share * (i + 0.5) / kids.Count;
                        Place(d, kids[i], cx + r2 * Math.Cos(a), cy + r2 * Math.Sin(a));
                    }
                }
            }
            else
            {
                // albero: per ogni nodo, sotto di lui affiancati il blocco dei dispositivi finali (≤3 colonne) e i sotto-alberi
                // degli apparati di rete: nessun collegamento attraversa una scheda (i finali sono collegati «a pettine»)
                (List<MapNode> ends, List<MapNode> inf, int cols) Parts(MapNode p)
                {
                    var kids = d.Children(p); var inf = kids.Where(k => Infra(k.Kind)).OrderBy(k => (int)k.Kind).ThenBy(k => k.Ip).ToList();
                    var ends = kids.Where(k => !Infra(k.Kind)).OrderBy(k => (int)k.Kind).ThenBy(k => k.Ip).ToList();
                    return (ends, inf, Math.Min(3, ends.Count));
                }
                double Width(MapNode p) { var (e, inf, cols) = Parts(p); return Math.Max(1, cols + inf.Sum(Width)); }
                void Lay(MapNode p, double left, double y)
                {
                    double w = Width(p); var (ends, inf, cols) = Parts(p);
                    double used = cols + inf.Sum(Width), x = left + (w - used) / 2;
                    Place(d, p, (left + w / 2 - 0.5) * cw, y);
                    for (int i = 0; i < ends.Count; i++) Place(d, ends[i], (x + i % cols) * cw, y + (i / cols + 1) * ch);
                    x += cols;
                    foreach (var k in inf) { Lay(k, x, y + ch); x += Width(k); }
                }
                var keepX = gw.Locked ? gw.X : double.NaN; var keepY = gw.Y;
                Lay(gw, 0, 0);
                if (!double.IsNaN(keepX)) { double dx = keepX - gw.X, dy = keepY - gw.Y; foreach (var n in d.Nodes) { if (!n.Locked || n == gw) { n.X += dx; n.Y += dy; } } }
            }
            if (layout != MapLayout.Grid && gw != null)
            {
                // formato 3: dispositivi senza collegamento a monte (linea eliminata): in una fila sotto la mappa collegata
                var reached = new HashSet<MapNode>(Desc(d, gw)) { gw };
                var orph = d.Nodes.Where(n => !reached.Contains(n) && !n.Locked).OrderBy(n => Infra(n.Kind) ? 0 : 1).ThenBy(n => (int)n.Kind).ThenBy(n => n.Ip).ToList();
                if (orph.Count > 0)
                {
                    double minX = reached.Min(n => n.X), maxY = reached.Max(n => n.Y);
                    int cols = Math.Max(3, (int)Math.Ceiling(Math.Sqrt(orph.Count * 1.6)));
                    for (int i = 0; i < orph.Count; i++) Place(d, orph[i], minX + (i % cols) * cw, maxY + ch * (1.2 + i / cols));
                }
            }
            foreach (var n in d.Nodes) n.Moved = false;
            Separate(d);
        }

        /// <summary>Ingombro di un nodo valido per ENTRAMBE le viste (unione scheda + nodo live con etichette).</summary>
        public static (double l, double t, double r, double b) Footprint(MapNode n)
        {
            var a = Box(n, MapView.Cards); var b = Box(n, MapView.Live);
            return (Math.Min(a.l, b.l), Math.Min(a.t, b.t), Math.Max(a.r, b.r), Math.Max(a.b, b.b));
        }
        private static bool Hit((double l, double t, double r, double b) a, (double l, double t, double r, double b) b, double m) =>
            a.l < b.r + m && b.l < a.r + m && a.t < b.b + m && b.t < a.b + m;
        /// <summary>Coppie di nodi che si sovrappongono (in una delle due viste, con margine minimo m).</summary>
        public static List<(MapNode a, MapNode b)> Overlaps(NetMapDoc d, double m = 8)
        {
            var o = new List<(MapNode, MapNode)>(); var bx = d.Nodes.Select(Footprint).ToList();
            for (int i = 0; i < d.Nodes.Count; i++) for (int j = i + 1; j < d.Nodes.Count; j++) if (Hit(bx[i], bx[j], m)) o.Add((d.Nodes[i], d.Nodes[j]));
            return o;
        }
        /// <summary>Nessuna sovrapposizione, mai: i nodi (non bloccati) che coprono un altro nodo vanno nel posto libero più vicino,
        /// a passi di mezza cella. Usato dopo ogni disposizione automatica, all'apertura di una mappa e dopo un trascinamento.
        /// Restituisce quanti nodi sono stati spostati.</summary>
        public static int Separate(NetMapDoc d, MapNode? prefer = null) => Separate(d, prefer == null ? null : new[] { prefer });
        /// <summary>Come sopra; i nodi in «move» (selezione appena allineata o trascinata) sono quelli che si spostano.</summary>
        public static int Separate(NetMapDoc d, IEnumerable<MapNode>? move)
        {
            const double m = 8; int moved = 0; var mv = move?.ToHashSet() ?? new HashSet<MapNode>();
            var order = d.Nodes.OrderBy(n => n.Locked ? 0 : mv.Contains(n) ? 2 : 1).ThenBy(n => n.Y).ThenBy(n => n.X).ToList();
            var placed = new List<(double l, double t, double r, double b)>();
            foreach (var n in order)
            {
                var f = Footprint(n);
                if (n.Locked || !placed.Any(p => Hit(p, f, m))) { placed.Add(f); continue; }
                double ox = n.X, oy = n.Y, sx = CellW / 2, sy = CellH / 2; bool done = false;
                for (int ring = 1; ring <= 40 && !done; ring++)
                {
                    var cand = new List<(double dx, double dy)>();
                    for (int i = -ring; i <= ring; i++) for (int j = -ring; j <= ring; j++) if (Math.Max(Math.Abs(i), Math.Abs(j)) == ring) cand.Add((i * sx, j * sy));
                    foreach (var (dx, dy) in cand.OrderBy(c => c.dx * c.dx + c.dy * c.dy).ThenBy(c => c.dy < 0 ? 1 : 0))
                    {
                        n.X = Math.Round(ox + dx); n.Y = Math.Round(oy + dy); var g = Footprint(n);
                        if (!placed.Any(p => Hit(p, g, m))) { placed.Add(g); done = true; moved++; break; }
                    }
                }
                if (!done) { n.X = ox; n.Y = oy; placed.Add(f); }
            }
            return moved;
        }

        /// <summary>Percorso di un collegamento nella vista schede (alpha14.2): ortogonale, con bus orizzontale nello spazio sopra la
        /// fila della scheda e discesa verticale al centro della scheda; se serve, scende in un corridoio fra le colonne. Nessun tratto
        /// attraversa una scheda diversa dai due estremi; nella disposizione a stella, linea diretta se libera.</summary>
        public static List<(double x, double y)> Route(NetMapDoc d, MapNode from, MapNode to)
        {
            double hw = CardW / 2, hh = CardH / 2, gap = Math.Max(24, (CellH - CardH) / 2);
            var rects = d.Nodes.Where(n => n != from && n != to).Select(n => Box(n, MapView.Cards)).ToList();
            bool Clear(double x1, double y1, double x2, double y2)
            {
                double l = Math.Min(x1, x2) - 1, r = Math.Max(x1, x2) + 1, t = Math.Min(y1, y2) - 1, b = Math.Max(y1, y2) + 1;
                foreach (var q in rects)
                {
                    if (x1 == x2 || y1 == y2) { if (l < q.r + 4 && q.l - 4 < r && t < q.b + 4 && q.t - 4 < b) return false; continue; }
                    // segmento obliquo: campionato
                    for (int k = 0; k <= 40; k++) { double px = x1 + (x2 - x1) * k / 40, py = y1 + (y2 - y1) * k / 40; if (px > q.l - 4 && px < q.r + 4 && py > q.t - 4 && py < q.b + 4) return false; }
                }
                return true;
            }
            bool PathClear(List<(double x, double y)> p) { for (int i = 1; i < p.Count; i++) if (!Clear(p[i - 1].x, p[i - 1].y, p[i].x, p[i].y)) return false; return true; }
            var straight = new List<(double x, double y)> { EdgePt(from.X, from.Y, hw, hh, to.X, to.Y), EdgePt(to.X, to.Y, hw, hh, from.X, from.Y) };
            if (d.Layout == MapLayout.Star && PathClear(straight)) return straight;
            var (a, b) = to.Y >= from.Y ? (from, to) : (to, from); bool flip = to.Y < from.Y;
            List<(double x, double y)> R(List<(double x, double y)> p) { if (flip) p.Reverse(); return p; }
            if (Math.Abs(b.Y - a.Y) < CardH + 2 * gap * 0.6)
            {
                // stessa fila: bus sopra la fila
                double yb = Math.Min(a.Y, b.Y) - hh - gap;
                var p0 = new List<(double x, double y)> { (a.X, a.Y - hh), (a.X, yb), (b.X, yb), (b.X, b.Y - hh) };
                if (PathClear(p0)) return R(p0);
                return R(straight);
            }
            double ya = a.Y + hh, yt = b.Y - hh, busA = ya + gap, busB = yt - gap;
            var p1 = Math.Abs(a.X - b.X) < 1 ? new List<(double x, double y)> { (a.X, ya), (b.X, yt) } : new List<(double x, double y)> { (a.X, ya), (a.X, busB), (b.X, busB), (b.X, yt) };
            if (PathClear(p1)) return R(p1);
            var cands = new List<double> { b.X - CellW / 2, b.X + CellW / 2, a.X - CellW / 2, a.X + CellW / 2, b.X - hw - 14, b.X + hw + 14 };
            double lo = Math.Min(a.X, b.X) - CellW * 3, hi = Math.Max(a.X, b.X) + CellW * 3;
            for (double x = lo; x <= hi; x += 18) cands.Add(x);
            foreach (var gx in cands.Distinct().OrderBy(x => Math.Abs(x - b.X) + Math.Abs(x - a.X) * 0.25))
            {
                var p2 = new List<(double x, double y)> { (a.X, ya), (a.X, busA), (gx, busA), (gx, busB), (b.X, busB), (b.X, yt) };
                if (PathClear(p2)) return R(p2);
            }
            return R(straight);
        }
        private static (double x, double y) EdgePt(double cx, double cy, double hw, double hh, double tx, double ty)
        {
            double dx = tx - cx, dy = ty - cy; if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) return (cx, cy);
            double k = Math.Min(Math.Abs(dx) > 1e-9 ? hw / Math.Abs(dx) : double.MaxValue, Math.Abs(dy) > 1e-9 ? hh / Math.Abs(dy) : double.MaxValue);
            return (cx + dx * k, cy + dy * k);
        }
        /// <summary>Discendenti di un nodo (visita in ampiezza, ordine per tipo e IP).</summary>
        private static List<MapNode> Desc(NetMapDoc d, MapNode root)
        {
            var o = new List<MapNode>(); var q = new Queue<MapNode>(); q.Enqueue(root);
            while (q.Count > 0) { var p = q.Dequeue(); foreach (var k in d.Children(p).OrderBy(k => (int)k.Kind).ThenBy(k => k.Ip)) { o.Add(k); q.Enqueue(k); } }
            return o;
        }
        private static void Place(NetMapDoc d, MapNode n, double x, double y) { if (n.Locked) return; n.X = Math.Round(x); n.Y = Math.Round(y); }

        public static double SnapV(NetMapDoc d, double v) => d.Snap && d.GridStep > 1 ? Math.Round(v / d.GridStep) * d.GridStep : v;
        /// <summary>Spostamento a mano (con aggancio alla griglia se attivo); false se il nodo è bloccato.</summary>
        public static bool Move(NetMapDoc d, MapNode n, double x, double y)
        {
            if (n.Locked) return false;
            n.X = SnapV(d, x); n.Y = SnapV(d, y); n.Moved = true; return true;
        }

        public static void Align(NetMapDoc d, IList<MapNode> sel, string how)
        {
            var l = sel.Where(n => !n.Locked).ToList(); if (sel.Count < 2 || l.Count == 0) return;
            // alpha14.2: l'interfaccia passa chiavi inglesi (left/vcenter/right/top/hcenter/bottom) che prima finivano tutte nel ramo
            // predefinito (riga alla Y media); ora sono tradotte
            how = how switch { "left" => "sinistra", "right" => "destra", "vcenter" => "centro", "top" => "alto", "bottom" => "basso", "hcenter" => "medio", _ => how };
            double v = how switch
            {
                "sinistra" => sel.Min(n => n.X), "destra" => sel.Max(n => n.X), "centro" => sel.Average(n => n.X),
                "alto" => sel.Min(n => n.Y), "basso" => sel.Max(n => n.Y), _ => sel.Average(n => n.Y)
            };
            bool col = how is "sinistra" or "destra" or "centro";
            foreach (var n in l) { if (col) n.X = SnapV(d, v); else n.Y = SnapV(d, v); n.Moved = true; }
            // alpha14.2: allineati MA mai sovrapposti: passo minimo lungo l'altro asse, ordine conservato
            var o = (col ? sel.OrderBy(n => n.Y) : sel.OrderBy(n => n.X)).ToList(); double pitch = col ? MinPitchY : MinPitchX;
            for (int i = 1; i < o.Count; i++)
            {
                if (o[i].Locked) continue;
                double prev = col ? o[i - 1].Y : o[i - 1].X;
                if (col ? o[i].Y < prev + pitch : o[i].X < prev + pitch) { if (col) o[i].Y = prev + pitch; else o[i].X = prev + pitch; }
            }
        }
        /// <summary>Passo minimo fra due nodi affiancati / sovrapposti in colonna (ingombro valido per entrambe le viste + margine).</summary>
        public static double MinPitchX { get { var f = Footprint(new MapNode()); return f.r - f.l + 12; } }
        public static double MinPitchY { get { var f = Footprint(new MapNode()); return f.b - f.t + 12; } }
        public static void Distribute(NetMapDoc d, IList<MapNode> sel, bool horizontal)
        {
            if (sel.Count < 3) return;
            var o = (horizontal ? sel.OrderBy(n => n.X) : sel.OrderBy(n => n.Y)).ToList();
            double a = horizontal ? o[0].X : o[0].Y, b = horizontal ? o[^1].X : o[^1].Y;
            // alpha14.2: passo almeno pari all'ingombro della scheda (se serve, l'ultimo si allontana)
            double step = Math.Max((b - a) / (o.Count - 1), horizontal ? MinPitchX : MinPitchY);
            for (int i = 1; i < o.Count; i++) { if (o[i].Locked) continue; if (i == o.Count - 1 && step * i <= b - a) continue; var v = a + step * i; if (horizontal) o[i].X = Math.Round(v); else o[i].Y = Math.Round(v); o[i].Moved = true; }
        }

        public static MapGroup AddGroup(NetMapDoc d, string name, IEnumerable<MapNode> members, string color = "#29ABE2")
        {
            var g = new MapGroup { Name = name, Color = color, Members = members.Select(m => m.Ip).Distinct().ToList() };
            foreach (var o in d.Groups) o.Members.RemoveAll(g.Members.Contains);
            d.Groups.RemoveAll(x => x.Members.Count == 0); d.Groups.Add(g); return g;
        }
        /// <summary>Riquadro del gruppo (unità della mappa): attorno ai nodi e alle etichette, con margine per il titolo.</summary>
        public static (double l, double t, double r, double b)? GroupBox(NetMapDoc d, MapGroup g, MapView? view = null)
        {
            var m = g.Members.Select(d.Node).Where(n => n != null).ToList(); if (m.Count == 0) return null;
            var bx = m.Select(n => Box(n!, view ?? d.View)).ToList();
            return (bx.Min(b => b.l) - 16, bx.Min(b => b.t) - 30, bx.Max(b => b.r) + 16, bx.Max(b => b.b) + 14);
        }
        /// <summary>Ingombro della mappa (nodi, etichette, gruppi).</summary>
        public static (double l, double t, double r, double b) Bounds(NetMapDoc d, MapView? view = null)
        {
            if (d.Nodes.Count == 0) return (0, 0, 400, 300);
            var bx = d.Nodes.Select(n => Box(n, view ?? d.View)).ToList();
            double l = bx.Min(x => x.l) - 24, t = bx.Min(x => x.t) - 24, r = bx.Max(x => x.r) + 24, b = bx.Max(x => x.b) + 24;
            foreach (var g in d.Groups) if (GroupBox(d, g, view) is { } x) { l = Math.Min(l, x.l - 6); t = Math.Min(t, x.t - 6); r = Math.Max(r, x.r + 6); b = Math.Max(b, x.b + 6); }
            return (l, t, r, b);
        }
        /// <summary>16.21 · Calcolo puro di zoom e pan per centrare perfettamente il bounding box nella viewport reale.</summary>
        public static (double zoom, double panX, double panY) ComputeFit(double viewW, double viewH, (double l, double t, double r, double b) b, double pad = 20)
        {
            double bw = Math.Max(1, b.r - b.l), bh = Math.Max(1, b.b - b.t);
            double availW = Math.Max(1, viewW - 2 * pad), availH = Math.Max(1, viewH - 2 * pad);
            double zoom = Math.Clamp(Math.Min(availW / bw, availH / bh), 0.2, 1.6);
            double panX = (viewW - bw * zoom) / 2.0 - b.l * zoom;
            double panY = (viewH - bh * zoom) / 2.0 - b.t * zoom;
            return (zoom, panX, panY);
        }

        /// <summary>Distanza minima fra due nodi (controllo «niente sovrapposizioni» del layout).</summary>
        public static double MinDistance(NetMapDoc d)
        {
            double m = double.MaxValue;
            for (int i = 0; i < d.Nodes.Count; i++) for (int j = i + 1; j < d.Nodes.Count; j++) m = Math.Min(m, Math.Max(Math.Abs(d.Nodes[i].X - d.Nodes[j].X), Math.Abs(d.Nodes[i].Y - d.Nodes[j].Y)));
            return m;
        }

        // -------------------------------------------------------------- collegamenti a mano (formato 2)
        /// <summary>Ogni dispositivo ha un solo collegamento a monte (albero): collegare B ad A imposta A come apparato a monte di B.
        /// Rifiuta il gateway come figlio, un dispositivo con se stesso e i cicli.</summary>
        public static bool CanConnect(NetMapDoc d, MapNode child, MapNode up)
        {
            if (child == null || up == null || child == up || child.IsGateway) return false;
            for (var c = up; c != null && !c.IsGateway;)
            {
                if (c == child) return false;
                c = c.Parent != 0 && c.Parent != c.Ip ? d.Node(c.Parent) : null;
            }
            return true;
        }
        /// <summary>Crea (o sposta) il collegamento: «up» diventa l'apparato a monte di «child». Il tipo e il colore del collegamento restano quelli del dispositivo.</summary>
        public static bool Connect(NetMapDoc d, MapNode child, MapNode up)
        {
            if (!CanConnect(d, child, up)) return false;
            child.Parent = up.IsGateway ? 0 : up.Ip; child.NoLink = false;
            return true;
        }
        /// <summary>Collega due dispositivi senza dire chi sta a monte: lo decide il tipo (un apparato di rete sta a monte di un host; fra pari, il secondo scelto sta a monte). Restituisce (figlio, a monte) oppure null se impossibile.</summary>
        public static (MapNode child, MapNode up)? ConnectPair(NetMapDoc d, MapNode a, MapNode b)
        {
            if (a == null || b == null || a == b) return null;
            bool ia = a.IsGateway || Infra(a.Kind), ib = b.IsGateway || Infra(b.Kind);
            (MapNode c, MapNode u)[] order = ia && !ib ? new[] { (b, a), (a, b) } : new[] { (a, b), (b, a) };
            foreach (var (c, u) in order) if (Connect(d, c, u)) return (c, u);
            return null;
        }
        /// <summary>true se il collegamento verso l'apparato a monte è stato scelto a mano (diverso dal gateway di default).</summary>
        public static bool IsManualLink(NetMapDoc d, MapNode n) => !n.IsGateway && n.Parent != 0 && n.Parent != n.Ip && d.Node(n.Parent) != null && !d.Node(n.Parent)!.IsGateway;
        /// <summary>Elimina il collegamento a mano: il dispositivo torna appeso al gateway (collegamento predefinito).</summary>
        public static bool RemoveManualLink(NetMapDoc d, MapNode n)
        {
            if (!IsManualLink(d, n)) { return false; }
            n.Parent = 0; return true;
        }

        // -------------------------------------------------------------- collegamenti
        public sealed class MapLink
        {
            public MapNode From = null!, To = null!;
            /// <summary>Stile del collegamento: il dispositivo a valle (collegamento principale) oppure il collegamento aggiuntivo (ridondante).</summary>
            private LinkStyle? _style;
            public LinkStyle Style { get => _style ?? To; set => _style = value; }
            /// <summary>Non nullo per i collegamenti aggiuntivi (formato 3).</summary>
            public MapExtraLink? Extra;
            /// <summary>Tratteggiato: wireless e collegamenti ancora senza tipo (anteprima iniziale grigia tratteggiata); pieno solo per il cablato impostato.</summary>
            public bool Dashed => MediumGroup(Style.Medium) != LinkMedium.Cable;
        }
        public static List<MapLink> Links(NetMapDoc d)
        {
            var l = d.Nodes.Select(n => (n, up: d.Up(n))).Where(x => x.up != null).Select(x => new MapLink { From = x.up!, To = x.n, Style = x.n }).ToList();
            foreach (var e in d.Extra)
            {
                var a = d.Node(e.From); var b = d.Node(e.To);
                if (a != null && b != null && a != b) l.Add(new MapLink { From = a, To = b, Style = e, Extra = e });
            }
            return l;
        }
        /// <summary>true se i due dispositivi sono già collegati (collegamento principale o aggiuntivo, in qualunque direzione).</summary>
        public static bool HasLink(NetMapDoc d, MapNode a, MapNode b) =>
            d.Up(a) == b || d.Up(b) == a || d.Extra.Any(e => (e.From == a.Ip && e.To == b.Ip) || (e.From == b.Ip && e.To == a.Ip));
        public enum LinkAdd { None, Exists, Primary, Replaced, Extra }
        /// <summary>Disegna un collegamento a mano fra due dispositivi (formato 3). Se il dispositivo a valle non ha un collegamento a monte
        /// (eliminato) o ha solo quello predefinito verso il gateway, il nuovo collegamento diventa il suo collegamento principale;
        /// se ne ha già uno scelto a mano, il nuovo è un collegamento AGGIUNTIVO (ridondante). Fra gli stessi due dispositivi non si duplica.</summary>
        public static (LinkAdd result, MapNode? child, MapNode? up, MapExtraLink? extra) AddLink(NetMapDoc d, MapNode a, MapNode b)
        {
            if (a == null || b == null || a == b) return (LinkAdd.None, null, null, null);
            if (HasLink(d, a, b)) return (LinkAdd.Exists, null, null, null);
            bool ia = a.IsGateway || Infra(a.Kind), ib = b.IsGateway || Infra(b.Kind);
            (MapNode c, MapNode u)[] order = ia && !ib ? new[] { (b, a), (a, b) } : new[] { (a, b), (b, a) };
            foreach (var (c, u) in order) if (!c.IsGateway && c.NoLink && CanConnect(d, c, u)) { Connect(d, c, u); return (LinkAdd.Primary, c, u, null); }
            foreach (var (c, u) in order) if (!c.IsGateway && !c.NoLink && (c.Parent == 0 || c.Parent == c.Ip) && CanConnect(d, c, u)) { Connect(d, c, u); return (LinkAdd.Replaced, c, u, null); }
            var e = new MapExtraLink { From = order[0].u.Ip, To = order[0].c.Ip };
            d.Extra.Add(e); return (LinkAdd.Extra, order[0].c, order[0].u, e);
        }
        /// <summary>Elimina un collegamento qualunque (anche rilevato automaticamente): il dispositivo a valle resta SENZA collegamento a monte
        /// (non torna appeso al gateway) e perde tipo, velocità e colore del collegamento.</summary>
        public static bool DeleteLink(NetMapDoc d, MapLink l)
        {
            if (l.Extra != null) return d.Extra.Remove(l.Extra);
            if (l.To.IsGateway) return false;
            ClearStyle(l.To); l.To.Parent = 0; l.To.NoLink = true; return true;
        }
        private static void ClearStyle(LinkStyle s) { s.Medium = LinkMedium.Unknown; s.MediumSet = false; s.SpeedMbps = 0; s.SpeedSet = false; s.LinkVerified = false; s.Color = ""; }
        /// <summary>Elimina tutti i collegamenti della mappa (principali e aggiuntivi) per ripartire da zero; restituisce quanti.</summary>
        public static int DeleteAllLinks(NetMapDoc d)
        {
            int n = Links(d).Count;
            foreach (var x in d.Nodes) if (!x.IsGateway) { ClearStyle(x); x.Parent = 0; x.NoLink = true; }
            d.Extra.Clear(); return n;
        }
        /// <summary>Elimina tutti i collegamenti di un dispositivo (verso monte e aggiuntivi); i dispositivi a valle restano agganciati a lui.</summary>
        public static int DeleteLinksOf(NetMapDoc d, MapNode n)
        {
            int k = d.Extra.RemoveAll(e => e.From == n.Ip || e.To == n.Ip);
            if (!n.IsGateway && !n.NoLink) { ClearStyle(n); n.Parent = 0; n.NoLink = true; k++; }
            return k;
        }
        public static string LinkType(LinkStyle n) => n.Medium == LinkMedium.Unknown
            ? "—"
            : MediumText(n.Medium) + (n.MediumSet ? " · impostato" : n.LinkVerified ? "" : "");
        /// <summary>Tabella «Collegamenti tra apparati»: link in cui entrambi gli estremi sono apparati di rete (router, switch, AP, Starlink).</summary>
        public static List<string[]> LinkTable(NetMapDoc d, bool all = false) => Links(d).Where(l => all || (Infra(l.From.Kind) && Infra(l.To.Kind)))
            .Select(l => new[] {
                $"{Short(l.From)}{(l.Style.PortUp.Length > 0 ? " (" + l.Style.PortUp + ")" : "")} ↔ {Short(l.To)}{(l.Style.PortDown.Length > 0 ? " (" + l.Style.PortDown + ")" : "")}",
                LinkType(l.Style) + (l.Extra != null ? " · ridondante" : ""), l.Style.SpeedMbps > 0 ? SpeedText(l.Style.SpeedMbps) + "bit/s" : "—",
                l.To.Rtt >= 0 && l.To.State != MapState.Down ? l.To.Rtt.ToString("0.0", It) + " ms" : "—", StateText(l.To.State) }).ToList();
        public static readonly string[] LinkHeader = { "Collegamento", "Tipo", "Velocità", "Latenza", "Stato" };
        public static string Short(MapNode n) => n.Name.Length > 0 ? n.Name : n.IpText;
        public static string Detail(MapNode n, MapNode? up)
        {
            var parts = new List<string>();
            if (n.Kind == MapKind.Switch && n.Ports > 0) parts.Add(n.Ports + " porte");
            return string.Join(" · ", parts);
        }

        // -------------------------------------------------------------- monitoraggio
        public static MapState StateFor(NetMapDoc d, double rtt) => rtt < 0 ? MapState.Down : rtt >= d.SlowMs ? MapState.Slow : MapState.Up;
        /// <summary>Applica una risposta (ms) o una mancata risposta (-1): aggiorna stato e storico; evento di caduta (dopo
        /// DownAfter mancate risposte consecutive) o di ritorno (prima risposta dopo una caduta).</summary>
        public static MapEvent? Apply(NetMapDoc d, MapNode n, double rtt, DateTime now)
        {
            n.Checks++; n.LastCheck = now;
            n.History.Add(new MapSample { At = now, Ms = rtt }); if (n.History.Count > 720) n.History.RemoveRange(0, n.History.Count - 720);
            MapEvent? ev = null;
            if (rtt >= 0)
            {
                n.Replies++; n.Rtt = rtt; n.LastReply = now;
                if (n.State == MapState.Down)
                {
                    var secs = n.DownSince.HasValue ? (now - n.DownSince.Value).TotalSeconds : 0;
                    ev = new MapEvent { At = now, Ip = n.Ip, Name = n.Label, Kind = "ritorno", DownSeconds = secs, Text = $"RITORNO {n.IpText} {n.Label} · risponde di nuovo dopo {Dur(secs)} ({rtt.ToString("0.#", It)} ms)" };
                }
                n.Misses = 0; n.FirstMiss = null; n.DownSince = null;
                n.State = rtt >= d.SlowMs ? MapState.Slow : MapState.Up;
            }
            else
            {
                n.Misses++; n.FirstMiss ??= now;
                if (n.Misses >= Math.Max(1, d.DownAfter) && n.State != MapState.Down)
                {
                    n.State = MapState.Down; n.DownSince = n.FirstMiss;
                    ev = new MapEvent { At = now, Ip = n.Ip, Name = n.Label, Kind = "caduta", Text = $"CADUTA {n.IpText} {n.Label} · nessuna risposta da {n.Misses} controlli (ultima risposta {(n.LastReply.HasValue ? n.LastReply.Value.ToString("HH:mm:ss") : "mai")})" };
                }
            }
            if (ev != null) { d.Events.Add(ev); if (d.Events.Count > 2000) d.Events.RemoveRange(0, d.Events.Count - 2000); }
            return ev;
        }
        public static string Dur(double s) => s < 60 ? $"{s:0} s" : s < 3600 ? $"{(int)(s / 60)} min {(int)(s % 60)} s" : $"{(int)(s / 3600)} h {(int)(s % 3600 / 60)} min";
        public static string StateText(MapState s) => s switch { MapState.Up => "attivo", MapState.Slow => "lento", MapState.Down => "irraggiungibile", _ => "non controllato" };

        public static string Tooltip(MapNode n) =>
            $"{n.IpText}{(n.Name.Length > 0 ? "  ·  " + n.Name : "")}\n" +
            $"Tipo: {KindText(n.Kind)}{(n.TypeText.Length > 0 && n.TypeText != KindText(n.Kind) ? " (" + n.TypeText + ")" : "")}{(n.IsGateway ? " · GATEWAY" : "")}\n" +
            $"MAC: {(n.Mac.Length > 0 ? n.Mac : "—")}\nProduttore: {(n.Vendor.Length > 0 ? n.Vendor : "—")}\n" +
            (!n.IsGateway && LinkCaption(n).Length > 0 ? $"Collegamento: {LinkCaption(n)}\n" : "") +
            (n.SignalDbm != 0 ? $"Segnale: {n.SignalDbm} dBm{(n.SignalDbm < -70 ? " (debole)" : "")}\n" : "") +
            $"Latenza: {(n.Rtt >= 0 && n.State != MapState.Down ? n.Rtt.ToString("0.#", It) + " ms" : "—")} · stato {StateText(n.State)}\n" +
            $"Ultima risposta: {(n.LastReply.HasValue ? n.LastReply.Value.ToString("dd/MM/yyyy HH:mm:ss") : "mai")}" +
            (n.UptimePct >= 0 ? $"\nDisponibilità: {n.UptimePct.ToString("0.0", It)}% su {n.Checks} controlli" : "") + (n.Locked ? "\nPosizione bloccata" : "");

        // -------------------------------------------------------------- file
        public static string Json(NetMapDoc d) { d.Updated = DateTime.Now; d.FormatVersion = CurrentFormat; return System.Text.Json.JsonSerializer.Serialize(d, NetMapJson.Default.NetMapDoc); }
        /// <summary>Apertura di una mappa salvata: le mappe delle versioni precedenti (anche senza FormatVersion) restano valide; i nodi sovrapposti vengono separati. Mai un'eccezione verso l'interfaccia.</summary>
        public static NetMapDoc? Parse(string json)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json)) return null;
                var d = System.Text.Json.JsonSerializer.Deserialize(json, NetMapJson.Default.NetMapDoc);
                if (d == null) return null;
                d.Nodes ??= new List<MapNode>();
                d.Groups ??= new List<MapGroup>();
                d.Events ??= new List<MapEvent>();
                d.Nodes.RemoveAll(n => n == null);
                if (d.FormatVersion < 0) d.FormatVersion = 0;
                if (d.FormatVersion < 2)
                {
                    // formato 1 (alpha15 fino a v6): tipo e velocità dedotti automaticamente non sono più mostrati; quelli impostati a mano restano.
                    foreach (var n in d.Nodes)
                    {
                        if (!n.MediumSet) n.Medium = LinkMedium.Unknown;
                        if (!n.SpeedSet) n.SpeedMbps = 0;
                        if (MediumGroup(n.Medium) != LinkMedium.Cable && !n.SpeedSet) n.SpeedMbps = 0;
                    }
                }
                Separate(d);
                return d;
            }
            catch { return null; }
        }
        /// <summary>Importazione con messaggio di errore (file vuoto, non JSON, o non una mappa). Le mappe vecchie senza FormatVersion sono accettate.</summary>
        public static (NetMapDoc? doc, string? error) Import(string json)
        {
            const string who = "iSINAPSi | networKING";
            if (string.IsNullOrWhiteSpace(json)) return (null, "Il file è vuoto.");
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
                    return (null, "Il file non è una mappa di rete di " + who + ".");
                var e = doc.RootElement;
                bool looks = e.TryGetProperty("Nodes", out _) || e.TryGetProperty("FormatVersion", out _) || e.TryGetProperty("Gateway", out _) || e.TryGetProperty("Subnet", out _);
                if (!looks) return (null, "Il file non è una mappa di rete di " + who + ".");
            }
            catch (System.Text.Json.JsonException) { return (null, "Il file non è un JSON valido."); }
            catch { return (null, "Il file non è una mappa di rete di " + who + ", o è danneggiato."); }
            var d = Parse(json);
            return d == null ? (null, "Il file non è una mappa di rete di " + who + ", o è danneggiato.") : (d, null);
        }
        public const int CurrentFormat = 3;
        public const string FileExt = ".mappa.json";
        public const string FileName = "mappa-rete.mappa.json";
        public static bool IsMapFile(string path)
        {
            var n = (path ?? "").ToLowerInvariant();
            return n.EndsWith(".mappa.json") || n.EndsWith(".json");
        }
        /// <summary>Collegamento più vicino al punto (unità della mappa), oppure null se nessuno è entro maxDist.</summary>
        public static MapLink? HitLink(NetMapDoc d, double x, double y, MapView? view = null, double maxDist = 10)
        {
            if (d == null) return null;
            var v = view ?? d.View;
            MapLink? best = null; double bestD = maxDist;
            foreach (var l in Links(d))
            {
                IReadOnlyList<(double x, double y)> pts = v == MapView.Live
                    ? new (double x, double y)[] { (l.From.X, l.From.Y), (l.To.X, l.To.Y) }
                    : Route(d, l.From, l.To);
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    var dist = DistToSeg(x, y, pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y);
                    if (dist < bestD) { bestD = dist; best = l; }
                }
            }
            return best;
        }
        public static double DistToSeg(double px, double py, double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1, dy = y2 - y1, len2 = dx * dx + dy * dy;
            if (len2 < 1e-12) { dx = px - x1; dy = py - y1; return Math.Sqrt(dx * dx + dy * dy); }
            double t = Math.Clamp(((px - x1) * dx + (py - y1) * dy) / len2, 0, 1);
            dx = px - (x1 + t * dx); dy = py - (y1 + t * dy);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public static string Csv(NetMapDoc d)
        {
            static string C(string s) => s.IndexOfAny(new[] { ';', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
            var sb = new StringBuilder("IP;Nome;MAC;Produttore;Tipo;Gateway;Stato;Latenza ms;Ultima risposta;Disponibilità %;Gruppo;Bloccato;Apparato a monte;Collegamento;Velocità;Segnale dBm\r\n");
            foreach (var n in d.Nodes.OrderBy(n => n.Ip))
                sb.Append(string.Join(";", new[] { n.IpText, n.Name, n.Mac, n.Vendor, KindText(n.Kind), n.IsGateway ? "sì" : "", StateText(n.State), n.Rtt >= 0 ? n.Rtt.ToString("0.#", It) : "",
                    n.LastReply?.ToString("dd/MM/yyyy HH:mm:ss") ?? "", n.UptimePct >= 0 ? n.UptimePct.ToString("0.0", It) : "", d.Groups.FirstOrDefault(g => g.Members.Contains(n.Ip))?.Name ?? "", n.Locked ? "sì" : "",
                    d.Up(n) is { } up ? up.IpText : "", d.Up(n) != null ? LinkType(n) : "", d.Up(n) != null ? SpeedLabel(n.SpeedMbps) : "", n.SignalDbm != 0 ? n.SignalDbm.ToString(It) : "" }.Select(C))).Append("\r\n");
            sb.Append("\r\n" + string.Join(";", LinkHeader) + "\r\n");
            foreach (var r in LinkTable(d, true)) sb.Append(string.Join(";", r.Select(C))).Append("\r\n");
            if (d.Events.Count > 0)
            {
                sb.Append("\r\nData e ora;IP;Nome;Evento;Durata caduta;Descrizione\r\n");
                foreach (var e in d.Events) sb.Append(string.Join(";", new[] { e.At.ToString("dd/MM/yyyy HH:mm:ss"), Ipv4Subnet.ToIp(e.Ip), e.Name, e.Kind, e.DownSeconds > 0 ? Dur(e.DownSeconds) : "", e.Text }.Select(C))).Append("\r\n");
            }
            return ReportBranding.ApplyText(sb.ToString());
        }

        // -------------------------------------------------------------- dati di esempio: LAN tipica di ~20 dispositivi
        /// <param name="typed">false (predefinito, anteprima iniziale e pulsante «Dati di esempio»): tutti i collegamenti senza tipo né velocità (grigi tratteggiati). true: esempio con tipi e velocità già impostati (test e immagini del dopo-modifica).</param>
        public static NetMapDoc Sample(bool typed = false)
        {
            var d = new NetMapDoc { Name = "Uffici Rossi – piano terra", Subnet = "192.168.10.0/24", Adapter = "Ethernet · Intel(R) Ethernet I219-LM", Created = new DateTime(2026, 12, 1, 9, 30, 0), Updated = new DateTime(2026, 12, 1, 10, 52, 30) };
            Ipv4Subnet.TryParseIp("192.168.10.1", out var gw); d.Gateway = gw;
            MapNode N(string ip, string name, string mac, string vendor, MapKind k, double rtt, string up = "", LinkMedium med = LinkMedium.Cable, int speed = 1000, bool ver = true, MapState st = MapState.Up, int sig = 0, int ports = -1)
            {
                Ipv4Subnet.TryParseIp(ip, out var u); uint pu = 0; if (up.Length > 0) Ipv4Subnet.TryParseIp(up, out pu);
                var n = new MapNode { Ip = u, Name = name, Mac = mac, Vendor = vendor, Kind = k, TypeText = KindText(k), IsGateway = u == gw, Rtt = st == MapState.Down ? -1 : rtt, State = st, Parent = pu,
                    Medium = u == gw || !typed ? LinkMedium.Unknown : med, SpeedMbps = u == gw || !typed ? 0 : speed, LinkVerified = typed && ver, SignalDbm = sig, Ports = ports,
                    LastReply = st == MapState.Down ? new DateTime(2026, 12, 1, 10, 41, 12) : new DateTime(2026, 12, 1, 10, 52, 30), Checks = 120, Replies = st == MapState.Down ? 96 : 120 };
                d.Nodes.Add(n); return n;
            }
            const string core = "192.168.10.2", p1 = "192.168.10.3", ap1 = "192.168.10.20", ap2 = "192.168.10.21";
            N("192.168.10.1", "gw-rossi", "00:13:49:3A:91:10", "Zyxel Communications", MapKind.Router, 0.6, ports: 5);
            N(core, "core-sw01", "00:00:0C:9F:F0:0A", "Cisco Systems, Inc", MapKind.Switch, 1.1, "192.168.10.1", speed: 10000, ports: 24);
            N(p1, "sw-piano1", "00:1E:C1:10:22:33", "Hewlett Packard Enterprise", MapKind.Switch, 1.4, core, speed: 2500, ports: 16);
            N(ap1, "ap-reception", "B0:B8:67:A1:B2:C3", "Hewlett Packard Enterprise", MapKind.AccessPoint, 2.8, p1, speed: 1000);
            N(ap2, "ap-sala", "B0:B8:67:A1:B2:C4", "Hewlett Packard Enterprise", MapKind.AccessPoint, 3.1, p1, speed: 1000, ver: false);
            N("192.168.10.254", "dish-satellitare", "00:26:12:45:67:89", "Space Exploration Technologies", MapKind.Starlink, 6.2, "192.168.10.1", speed: 1000);
            N("192.168.10.5", "pbx.rossi.lan", "00:0B:82:54:22:31", "Grandstream Networks", MapKind.Phone, 1.2, core);
            N("192.168.10.60", "nas.rossi.lan", "00:11:32:AB:CD:EF", "Synology Incorporated", MapKind.Nas, 0.9, core, speed: 10000);
            N("192.168.10.50", "cam-ingresso", "00:BC:99:12:34:56", "Hikvision", MapKind.Camera, 2.4, core, speed: 100);
            N("192.168.10.31", "tel-reception", "00:15:65:7E:10:44", "Xiamen Yealink Network", MapKind.Phone, 4.0, p1, speed: 100);
            N("192.168.10.32", "tel-direzione", "00:15:65:7E:10:58", "Xiamen Yealink Network", MapKind.Phone, 3.6, p1, speed: 100);
            N("192.168.10.101", "PC-AMMINISTRAZ", "00:00:97:10:20:30", "Dell Inc.", MapKind.Pc, 0.8, p1);
            N("192.168.10.103", "PC-DIREZIONE", "F8:B4:6A:44:55:66", "Hewlett Packard", MapKind.Pc, 0.7, p1);
            N("192.168.10.104", "PC-RECEPTION", "3C:52:82:77:88:99", "Hewlett Packard", MapKind.Pc, 0.9, p1);
            N("192.168.10.106", "PC-MAGAZZINO", "70:85:C2:01:23:45", "ASRock Incorporation", MapKind.Pc, 0, p1, st: MapState.Down);
            N("192.168.10.40", "stampante-uff", "00:1B:A9:66:0C:12", "Brother Industries", MapKind.Printer, 2.2, p1, speed: 100);
            N("192.168.10.41", "laser-direzione", "A0:8C:FD:11:22:33", "HP Inc.", MapKind.Printer, 58.4, ap2, LinkMedium.Wifi24, 72, st: MapState.Slow, sig: -74);
            N("192.168.10.105", "NB-TECNICO", "D8:BB:C1:AA:BB:CC", "Micro-Star INTL", MapKind.Pc, 12.5, ap1, LinkMedium.Wifi5, 866, sig: -52);
            N("192.168.10.102", "raspberrypi", "28:CD:C1:01:02:03", "Raspberry Pi Ltd", MapKind.Pc, 1.6, ap1, LinkMedium.Wifi5, 433, sig: -61);
            N("192.168.10.120", "", "5C:CF:7F:12:AB:CD", "Espressif Inc.", MapKind.Unknown, 18.3, ap2, LinkMedium.Wifi24, 65, sig: -78);
            N("192.168.10.121", "", "", "", MapKind.Unknown, 4.4, "", LinkMedium.Unknown, 0, false);
            d.Nodes.First(n => n.Name == "sw-piano1").PortUp = "Port 24"; d.Nodes.First(n => n.Name == "sw-piano1").PortDown = "Port 1";
            d.Nodes.First(n => n.Name == "core-sw01").PortUp = "Port 2"; d.Nodes.First(n => n.Name == "core-sw01").PortDown = "Port 25";
            AutoLayout(d, MapLayout.Tree, true);
            AddGroup(d, "Rack CED", d.Nodes.Where(n => n.Name is "core-sw01" or "nas.rossi.lan" or "pbx.rossi.lan" or "cam-ingresso"), "#29ABE2");
            var mag = d.Nodes.First(n => n.Name == "PC-MAGAZZINO"); mag.DownSince = new DateTime(2026, 12, 1, 10, 41, 30);
            var sala = d.Nodes.First(n => n.Name == "ap-sala");
            d.Events.Add(new MapEvent { At = new DateTime(2026, 12, 1, 10, 12, 4), Ip = sala.Ip, Name = sala.Name, Kind = "caduta", Text = "CADUTA 192.168.10.21 ap-sala · nessuna risposta da 3 controlli" });
            d.Events.Add(new MapEvent { At = new DateTime(2026, 12, 1, 10, 14, 40), Ip = sala.Ip, Name = sala.Name, Kind = "ritorno", DownSeconds = 156, Text = "RITORNO 192.168.10.21 ap-sala · risponde di nuovo dopo 2 min 36 s (3,1 ms)" });
            d.Events.Add(new MapEvent { At = new DateTime(2026, 12, 1, 10, 41, 45), Ip = mag.Ip, Name = mag.Name, Kind = "caduta", Text = "CADUTA 192.168.10.106 PC-MAGAZZINO · nessuna risposta da 3 controlli (ultima risposta 10:41:12)" });
            return d;
        }

        /// <summary>alpha14.2: esempio con i 9 dispositivi della rete reale segnalata (192.168.8.0/24, gateway GL.iNet): nomi lunghi,
        /// tutti appesi al gateway (Parent non noto). Tipo e velocità dei link remoti non misurati (non si inventano 100 Mbit/s
        /// né il Wi-Fi dal MAC). Per test e immagini. ZimaBoard è in realtà cablata a 1 Gbit/s, ma la mappa non può saperlo.</summary>
        public static NetMapDoc SampleCasa9(MapLayout layout = MapLayout.Tree, MapView view = MapView.Cards)
        {
            var d = new NetMapDoc { Name = "Rete 192.168.8.0/24", Subnet = "192.168.8.0/24", Adapter = "Wi-Fi · Intel(R) Wi-Fi 6 AX201", Created = new DateTime(2026, 12, 1, 16, 50, 0), Updated = new DateTime(2026, 12, 1, 16, 55, 0), View = view };
            Ipv4Subnet.TryParseIp("192.168.8.1", out var gw); d.Gateway = gw;
            void N(string ip, string name, string mac, string vendor, MapKind k, double rtt)
            {
                Ipv4Subnet.TryParseIp(ip, out var u);
                d.Nodes.Add(new MapNode { Ip = u, Name = name, Mac = mac, Vendor = vendor, Kind = k, TypeText = KindText(k), IsGateway = u == gw, Rtt = rtt, State = rtt > 50 ? MapState.Slow : MapState.Up,
                    Medium = LinkMedium.Unknown, LinkVerified = false, LastReply = new DateTime(2026, 12, 1, 16, 55, 0), Checks = 40, Replies = 40 });
            }
            N("192.168.8.1", "", "94:83:C4:12:34:56", "GL Technologies (Hong Kong) Limited", MapKind.Router, 1.8);
            N("192.168.8.115", "", "A4:83:E7:10:20:30", "Apple, Inc.", MapKind.Pc, 6.4);
            N("192.168.8.120", "ZimaBoard.local", "00:E0:4C:68:01:02", "Realtek Semiconductor Corp.", MapKind.Nas, 3.2);
            N("192.168.8.133", "ON.lan", "", "", MapKind.Unknown, 9.7);
            N("192.168.8.140", "SKY", "7C:4C:A5:01:02:03", "Sky UK Limited", MapKind.Unknown, 12.1);
            N("192.168.8.150", "", "DA:A1:19:5E:77:01", "MAC locale (casuale)", MapKind.Phone, 24.0);
            N("192.168.8.160", "", "", "", MapKind.Unknown, 15.3);
            N("192.168.8.170", "", "F0:F0:A4:44:55:66", "Amazon Technologies Inc.", MapKind.Unknown, 61.0);
            N("192.168.8.179", "GL 192.168.8.179", "94:83:C4:65:43:21", "GL Technologies (Hong Kong) Limited", MapKind.AccessPoint, 2.6);
            AutoLayout(d, layout, true);
            return d;
        }
    }
}
