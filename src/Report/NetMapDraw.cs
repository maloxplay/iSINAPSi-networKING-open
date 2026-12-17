// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace ISinapsiNetworking.Report
{
    /// <summary>Superficie di disegno comune: Skia (schermo, PNG, anteprima di stampa), SVG e PDF vettoriale (PDFsharp).
    /// Coordinate nell'unità corrente (dopo Push), colori «#RRGGBB» o «#RRGGBBAA».</summary>
    public interface IMapCanvas
    {
        void Push(double k, double ox, double oy);
        void Clip(double l, double t, double w, double h);
        void Pop();
        void Line(double x1, double y1, double x2, double y2, string color, double width, bool dashed = false);
        void Poly(IReadOnlyList<(double x, double y)> pts, bool closed, string? stroke, double width, string? fill);
        /// <summary>Tracciato aperto (archi, gomiti) con tratteggio facoltativo e fase (animazione del flusso nella vista live).</summary>
        void Stroke(IReadOnlyList<(double x, double y)> pts, string color, double width, bool dashed, double phase = 0, double dash = 0);
        void Circle(double cx, double cy, double r, string? stroke, double width, string? fill);
        void Rect(double l, double t, double w, double h, double radius, string? stroke, double width, string? fill, bool dashed = false);
        void Text(string s, double x, double y, double size, string color, bool bold, int align = -1);
        double Measure(string s, double size, bool bold);
        /// <summary>alpha16.7: immagine (logo della personalizzazione) adattata al riquadro mantenendo le proporzioni. <paramref name="mime"/>: image/png, image/jpeg o image/svg+xml (solo il backend SVG).</summary>
        void Image(byte[] data, string mime, double x, double y, double w, double h);
    }

    public sealed class MapTheme
    {
        public string Bg = "#050A07", Tile = "#0B140E", Ip = "#B0FF00", Text = "#C8F7C5", Dim = "#7C9A84", Grid = "#13211A", Up = "#B0FF00", Slow = "#F59E0B", Down = "#F87171", Unknown = "#7C9A84", Icon = "#D9FBD3", Sel = "#FFFFFF";
        public static readonly MapTheme Dark = new MapTheme();
        /// <summary>Stampa: sfondo bianco (niente inchiostro sprecato), testo scuro, stessi codici colore di stato più scuri.</summary>
        public static readonly MapTheme Print = new MapTheme { Bg = "#FFFFFF", Tile = "#F4F8F4", Ip = "#1F5F0A", Text = "#111827", Dim = "#4B5563", Grid = "#E5E7EB", Up = "#4D9A06", Slow = "#C27803", Down = "#DC2626", Unknown = "#6B7280", Icon = "#14361A", Sel = "#111827" };
    }

    public sealed class PrintPlan
    {
        public string Paper = "A4"; public bool Landscape; public double PageW, PageH, Margin = 22, Header = 84, Footer = 24;
        public double K; public bool Tiled; public int Cols = 1, Rows = 1;
        public (double l, double t, double r, double b) World;
        public List<(string reference, double l, double t, double w, double h)> Tiles = new();
        /// <summary>Nodi disegnati in ciascun foglio (ognuno in uno solo, intero).</summary>
        public List<HashSet<uint>> TileNodes = new();
        public int MapPages => Tiled ? Tiles.Count + 1 : 1;
        /// <summary>Fogli delle tabelle (collegamenti tra apparati, dispositivi, eventi): righe per foglio già suddivise.</summary>
        public List<List<(string title, string[] header, double[] widths, List<string[]> rows)>> TablePages = new();
        public int Pages => MapPages + TablePages.Count;
        public double ContentW => PageW - 2 * Margin; public double ContentH => PageH - 2 * Margin - Header - Footer;
        public double MinFontPt;
        public string PageText(int i) => i >= MapPages ? "tabelle" : !Tiled ? "mappa su un foglio" : i == 0 ? $"panoramica · {Tiles.Count} fogli {Cols}×{Rows}" : $"foglio {Tiles[i - 1].reference}";
    }

    public static class NetMapDraw
    {
        private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
        public const double IpPt = 13.5, NamePt = 12, LatPt = 11.5; // alpha14.2: +2 pt
        /// <summary>Carattere minimo stampato (pt) per IP e nomi: sotto questa misura la mappa si divide su più fogli.</summary>
        public const double MinPrintPt = 7;
        /// <summary>Testo principale della scheda (IP; il nome è 13 pt): è questo che in stampa deve restare ≥ MinPrintPt.</summary>
        public const double CardMainPt = IpPt - 1;

        /// <summary>Tema di stampa, PDF, PNG e SVG scelto nella mappa: bianco (predefinito) o nero (Matrix). Lo schermo resta sempre scuro.</summary>
        public static MapTheme ThemeFor(NetMapDoc d) => d.PrintDark ? MapTheme.Dark : MapTheme.Print;
        public static string StateColor(MapTheme t, MapState s) => s switch { MapState.Up => t.Up, MapState.Slow => t.Slow, MapState.Down => t.Down, _ => t.Unknown };

        // ---------------------------------------------------------------- icone (riquadro 48×48, linee)
        private static List<(double, double)> Arc(double cx, double cy, double r, double a0, double a1, int n = 14)
            => Enumerable.Range(0, n + 1).Select(i => { var a = (a0 + (a1 - a0) * i / n) * Math.PI / 180; return (cx + r * Math.Cos(a), cy + r * Math.Sin(a)); }).ToList();
        private static List<(double, double)> R(double x, double y, double w, double h) => new() { (x, y), (x + w, y), (x + w, y + h), (x, y + h) };
        private static List<(double, double)> L(params double[] v) { var l = new List<(double, double)>(); for (int i = 0; i + 1 < v.Length; i += 2) l.Add((v[i], v[i + 1])); return l; }
        public static List<(List<(double x, double y)> pts, bool closed, bool fill)> Icon(MapKind k)
        {
            var p = new List<(List<(double, double)>, bool, bool)>();
            void O(List<(double, double)> l, bool closed = false, bool fill = false) => p.Add((l, closed, fill));
            switch (k)
            {
                case MapKind.Router:
                    O(Arc(24, 24, 16, 0, 360, 28), true);
                    O(L(24, 11, 24, 37)); O(L(11, 24, 37, 24));
                    O(L(20, 15, 24, 11, 28, 15)); O(L(20, 33, 24, 37, 28, 33)); O(L(15, 20, 11, 24, 15, 28)); O(L(33, 20, 37, 24, 33, 28)); break;
                case MapKind.Switch:
                    O(R(3, 15, 42, 18), true);
                    for (int i = 0; i < 6; i++) O(R(7 + i * 6, 21, 4, 5), true, true);
                    O(L(7, 30, 41, 30)); break;
                case MapKind.AccessPoint:
                    O(R(12, 33, 24, 6), true); O(L(24, 33, 24, 27));
                    O(Arc(24, 27, 6, 200, 340, 8)); O(Arc(24, 27, 12, 205, 335, 10)); O(Arc(24, 27, 18, 210, 330, 12));
                    O(Arc(24, 27, 2, 0, 360, 8), true, true); break;
                case MapKind.Pc:
                    O(R(5, 7, 38, 25), true); O(R(9, 11, 30, 17), true); O(L(24, 32, 24, 39)); O(L(15, 40, 33, 40)); break;
                case MapKind.Printer:
                    O(R(13, 5, 22, 12), true); O(R(5, 17, 38, 17), true); O(R(12, 27, 24, 15), true); O(L(16, 32, 32, 32)); O(L(16, 37, 28, 37)); O(Arc(37, 22, 1.4, 0, 360, 6), true, true); break;
                case MapKind.Phone:
                    O(L(9, 9, 16, 9, 18, 13, 18, 35, 16, 39, 9, 39, 7, 35, 7, 13), true);
                    O(R(22, 11, 19, 27), true); O(R(25, 14, 13, 6), true);
                    for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) O(R(25.5 + c * 4.5, 24 + r * 4.5, 2.5, 2.5), true, true); break;
                case MapKind.Firewall: // muro di mattoni
                    O(R(6, 9, 36, 30), true); O(L(6, 19, 42, 19)); O(L(6, 29, 42, 29));
                    O(L(24, 9, 24, 19)); O(L(15, 19, 15, 29)); O(L(33, 19, 33, 29)); O(L(24, 29, 24, 39)); break;
                case MapKind.Smartphone:
                    O(R(14, 4, 20, 40), true, false); O(L(14, 11, 34, 11)); O(L(14, 35, 34, 35)); O(L(21, 7.5, 27, 7.5)); O(Arc(24, 39.5, 1.9, 0, 360, 8), true, true); break;
                case MapKind.Server: // tre unità rack con led
                    foreach (var y in new[] { 6.0, 19.0, 32.0 }) { O(R(8, y, 32, 10), true); O(L(14, y + 5, 26, y + 5)); O(Arc(34, y + 5, 1.6, 0, 360, 6), true, true); } break;
                case MapKind.Pbx: // centralino: cornetta sopra e quadro di prese
                    O(L(11, 17, 11, 10, 37, 10, 37, 17)); O(R(5, 17, 38, 25), true);
                    foreach (var y in new[] { 25.0, 34.0 }) foreach (var x in new[] { 13.0, 21.0, 29.0, 37.0 }) O(Arc(x - 2, y, 1.7, 0, 360, 6), true, true); break;
                case MapKind.Controller: // nodo centrale che governa quattro apparati
                    O(L(24, 24, 9, 9)); O(L(24, 24, 39, 9)); O(L(24, 24, 9, 39)); O(L(24, 24, 39, 39));
                    O(Arc(24, 24, 7, 0, 360, 16), true); O(Arc(24, 24, 2.4, 0, 360, 8), true, true);
                    foreach (var (x, y) in new[] { (9.0, 9.0), (39.0, 9.0), (9.0, 39.0), (39.0, 39.0) }) O(Arc(x, y, 4, 0, 360, 10), true); break;
                case MapKind.Nas:
                    O(R(10, 5, 28, 38), true); O(L(10, 17.5, 38, 17.5)); O(L(10, 30, 38, 30));
                    foreach (var y in new[] { 11.0, 23.5, 36 }) { O(L(15, y, 26, y)); O(Arc(33, y, 1.6, 0, 360, 6), true, true); } break;
                case MapKind.Starlink:
                    O(L(6, 30, 42, 30)); O(Arc(24, 30, 18, 180, 360, 16)); O(L(24, 30, 24, 20)); O(Arc(24, 18, 2.2, 0, 360, 8), true, true);
                    O(L(24, 30, 24, 40)); O(L(15, 42, 33, 42)); break;
                case MapKind.Camera:
                    O(R(5, 13, 27, 16), true); O(L(32, 18, 42, 14, 42, 28, 32, 24), true); O(Arc(13, 21, 3, 0, 360, 10), true); O(L(14, 29, 14, 38, 26, 38)); break;
                default:
                    O(Arc(24, 24, 17, 0, 360, 28), true);
                    O(Arc(24, 19, 6, 180, 405, 12)); O(L(28.2, 23.2, 24, 26, 24, 30)); O(Arc(24, 35, 1.6, 0, 360, 6), true, true); break;
            }
            return p;
        }

        // ---------------------------------------------------------------- scena (unità della mappa)
        public static string Ellipsize(IMapCanvas c, string s, double size, bool bold, double max)
        {
            if (c.Measure(s, size, bold) <= max) return s;
            while (s.Length > 1 && c.Measure(s + "…", size, bold) > max) s = s[..^1];
            return s + "…";
        }

        /// <summary>Colore del collegamento in base al tipo (o al colore scelto a mano). Sfondo bianco: variante scura della palette.</summary>
        public static bool LightTheme(MapTheme t) => t.Bg.Equals("#FFFFFF", System.StringComparison.OrdinalIgnoreCase);
        public static string LinkColor(NetMapDoc d, MapNode n, MapTheme t) =>
            n.State == MapState.Down ? t.Down : NetMap.EffectiveColor(d, n, LightTheme(t));
        /// <summary>Colore di un collegamento qualunque (principale o aggiuntivo): lo stile è quello del collegamento, lo stato quello del dispositivo a valle.</summary>
        public static string LinkColor(NetMapDoc d, NetMap.MapLink l, MapTheme t) =>
            l.To.State == MapState.Down ? t.Down : NetMap.EffectiveColor(d, l.Style, LightTheme(t));
        /// <summary>Voci di legenda realmente presenti: tipo (cavo / Wi-Fi / collegamento senza tipo) e colore (standard o personalizzato).</summary>
        public static (string color, string text, bool dashed)[] LinkLegend(MapTheme t, NetMapDoc d, MapView view = MapView.Cards)
        {
            bool light = LightTheme(t);
            var list = new List<(string color, string text, bool dashed)>();
            var seen = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            int Rank(LinkStyle n) { var g = NetMap.MediumGroup(n.Medium); return g == LinkMedium.Unknown ? 0 : g == LinkMedium.Cable ? 1 : 2; }
            foreach (var l in NetMap.Links(d).OrderBy(l => Rank(l.Style)).ThenBy(l => NetMap.HasCustomColor(d, l.Style) ? 1 : 0))
            {
                var n = l.Style;
                var col = NetMap.EffectiveColor(d, n, light);
                var typ = n.Medium == LinkMedium.Unknown ? "collegamento" : NetMap.Wifi(n.Medium) ? "Wi-Fi" : "cavo";
                var custom = NetMap.HasCustomColor(d, n);
                var pname = NetMap.PaletteName(col);
                string text;
                if (custom) text = typ + " · " + (pname.Length > 0 ? pname.ToLowerInvariant() : "personalizzato");
                else if (typ == "cavo")
                {
                    var b = NetMap.SpeedBucket(n.SpeedMbps);
                    text = b > 0 ? "cavo · " + NetMap.SpeedBucketLabel(b) : "cavo";
                }
                else text = typ == "collegamento" ? "predefinito (grigio tratteggiato)" : typ;
                var key = typ + "|" + col + "|" + l.Dashed + "|" + text;
                if (seen.Add(key)) list.Add((col, text, l.Dashed));
            }
            return list.ToArray();
        }

                private static (double, double) Edge(double cx, double cy, double hw, double hh, double tx, double ty)
        {
            double dx = tx - cx, dy = ty - cy; if (Math.Abs(dx) < 1e-6 && Math.Abs(dy) < 1e-6) return (cx, cy);
            double k = Math.Min(hw / Math.Max(1e-6, Math.Abs(dx)), hh / Math.Max(1e-6, Math.Abs(dy)));
            return (cx + dx * Math.Min(1, k), cy + dy * Math.Min(1, k));
        }
        private static List<(double x, double y)> Bezier((double x, double y) a, (double x, double y) c, (double x, double y) b, int n = 24)
            => Enumerable.Range(0, n + 1).Select(i => { double t = i / (double)n, u = 1 - t; return (u * u * a.x + 2 * u * t * c.x + t * t * b.x, u * u * a.y + 2 * u * t * c.y + t * t * b.y); }).ToList();
        private static double PathLen(List<(double x, double y)> p) { double tot = 0; for (int i = 1; i < p.Count; i++) tot += Dist(p[i - 1], p[i]); return tot; }
        private static (double x, double y) Along(List<(double x, double y)> p, double dist)
        {
            if (p.Count == 0) return (0, 0);
            for (int i = 1; i < p.Count; i++) { var s = Dist(p[i - 1], p[i]); if (dist <= s) { var f = s < 1e-9 ? 0 : dist / s; return (p[i - 1].x + (p[i].x - p[i - 1].x) * f, p[i - 1].y + (p[i].y - p[i - 1].y) * f); } dist -= s; }
            return p[^1];
        }
        private static (double x, double y) Mid(List<(double x, double y)> p) => Along(p, PathLen(p) / 2);
        private static double Dist((double x, double y) a, (double x, double y) b) => Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.y - b.y) * (a.y - b.y));
        private static void Pill(IMapCanvas c, string text, double x, double y, double size, string col, string bg)
        {
            double w = c.Measure(text, size, true) + size * 1.1, h = size * 1.6;
            c.Rect(x - w / 2, y - h / 2, w, h, h / 2, col, 1, bg); c.Text(text, x, y + size * 0.36, size, col, true, 0);
        }

        /// <summary>Scena completa nella vista indicata (predefinita: quella del documento). phase = fase dell'animazione del flusso (vista live).</summary>
        public static void Scene(IMapCanvas c, NetMapDoc d, MapTheme t, ISet<uint>? selected = null, uint hover = 0, MapView? view = null, double phase = 0, ISet<uint>? only = null)
        {
            var v = view ?? d.View;
            foreach (var g in d.Groups)
                if (NetMap.GroupBox(d, g, v) is { } b)
                {
                    c.Rect(b.l, b.t, b.r - b.l, b.b - b.t, 10, g.Color, 1.6, g.Color + "16", true);
                    c.Text(g.Name, b.l + 10, b.t + 19, 13, g.Color, true);
                }
            var links = NetMap.Links(d);
            if (v == MapView.Live) foreach (var l in links) LiveLink(c, d, l, t, phase);
            else foreach (var l in links) CardLink(c, d, l, t);
            foreach (var n in d.Nodes)
            {
                if (only != null && !only.Contains(n.Ip)) continue;
                if (v == MapView.Live) LiveNode(c, d, n, t, selected?.Contains(n.Ip) == true, n.Ip == hover);
                else Card(c, d, n, t, selected?.Contains(n.Ip) == true, n.Ip == hover);
            }
        }

        // ----- vista schede: riquadri con icona, nome, IP, produttore, badge di stato, porte/client, velocità
        private static void CardLink(IMapCanvas c, NetMapDoc d, NetMap.MapLink l, MapTheme t)
        {
            var b = l.To;
            // alpha14.2: percorso unico del modello (NetMap.Route), uguale per schermo, anteprima e tutti gli export
            var pts = NetMap.Route(d, l.From, b);
            var col = LinkColor(d, l, t);
            c.Stroke(pts, col, NetMap.LinkWidth(l.Style), l.Dashed);
            if (!d.Labels) return;
            var lab = NetMap.LinkCaption(l.Style);
            // etichetta sull'ultimo tratto verso la scheda (discesa), altrimenti a metà del tratto più lungo
            var endIsB = Math.Abs(pts[^1].x - b.X) < NetMap.CardW && Math.Abs(pts[^1].y - b.Y) < NetMap.CardH;
            var (p0, p1) = endIsB ? (pts[^2], pts[^1]) : (pts[1], pts[0]);
            double segLen = Math.Abs(p1.x - p0.x) + Math.Abs(p1.y - p0.y);
            (double x, double y) at = segLen >= 30 ? ((p0.x + p1.x) / 2, (p0.y + p1.y) / 2) : Mid(pts);
            if (lab.Length > 0) Pill(c, lab, at.x, at.y, 10.5, col, t.Bg);
            if (b.PortUp.Length > 0) c.Text(b.PortUp, pts[0].x + 5, pts[0].y + 13, 10, t.Dim, false);
            if (b.PortDown.Length > 0) c.Text(b.PortDown, pts[^1].x - 5, pts[^1].y - 5, 10, t.Dim, false, 1);
        }

        /// <summary>Nome su due righe prima di troncare (alpha14.2): spezza fra le parole (o dentro una parola troppo lunga);
        /// solo la seconda riga, se ancora troppo lunga, finisce con «…».</summary>
        public static (string first, string second) Wrap2(IMapCanvas c, string s, double size, bool bold, double max)
        {
            if (c.Measure(s, size, bold) <= max) return (s, "");
            int cut = -1;
            for (int i = 1; i < s.Length; i++)
                if ((s[i] == ' ' || s[i - 1] == '.' || s[i - 1] == '-' || s[i - 1] == '_' || s[i] == '(') && c.Measure(s[..i].TrimEnd(), size, bold) <= max) cut = i;
            if (cut <= 0) { cut = 1; while (cut < s.Length && c.Measure(s[..(cut + 1)], size, bold) <= max) cut++; }
            var first = s[..cut].TrimEnd(); var rest = s[cut..].TrimStart();
            return (first, Ellipsize(c, rest, size, bold, max));
        }

        /// <summary>Badge «NUOVO» (dispositivo trovato dalla rilevazione periodica): magenta, distinto dai colori di stato.</summary>
        public const string NewColor = "#FF4FD8";
        /// <summary>Larghezza utile per il testo nella scheda (a destra dell'icona).</summary>
        public const double CardTextWidth = NetMap.CardW - 66;
        public static void Card(IMapCanvas c, NetMapDoc d, MapNode n, MapTheme t, bool sel, bool hover)
        {
            double w = NetMap.CardW, h = NetMap.CardH, l = n.X - w / 2, top = n.Y - h / 2;
            var sc = StateColor(t, n.State);
            if (n.IsGateway) c.Rect(l - 4, top - 4, w + 8, h + 8, 12, sc + "60", 1.2, sc + "14");
            c.Rect(l, top, w, h, 8, hover ? sc : sc + "C0", n.IsGateway ? 2.8 : hover ? 2.6 : 1.6, t.Tile);
            c.Rect(l + 1, top + 1, 4, h - 2, 2, null, 0, sc);
            if (sel) c.Rect(l - 6, top - 6, w + 12, h + 12, 10, t.Sel, 1.4, null, true);
            double s = 0.86; foreach (var (pts, closed, fill) in Icon(n.Kind)) c.Poly(pts.Select(p => (l + 10 + p.x * s, top + 9 + p.y * s)).ToList(), closed, fill ? null : t.Icon, 1.8, fill ? t.Icon : null);
            double tx = l + 60, tw = CardTextWidth;
            var (n1, n2) = Wrap2(c, n.Label.Length > 0 ? n.Label : "(senza nome)", 13, true, tw);
            c.Text(n1, tx, top + 20, 13, n.Label.Length > 0 ? t.Text : t.Dim, true);
            double yy = top + 37; if (n2.Length > 0) { c.Text(n2, tx, top + 35, 13, t.Text, true); yy = top + 52; }
            c.Text(Ellipsize(c, n.IpText, IpPt - 1, true, tw), tx, yy, IpPt - 1, t.Ip, true);
            if (d.Labels) c.Text(Ellipsize(c, n.Vendor.Length > 0 ? n.Vendor : NetMap.KindText(n.Kind), 10.5, false, tw), tx, yy + 15, 10.5, t.Dim, false);
            // riga inferiore: badge stato · porte/client · velocità · latenza
            string st = n.State switch { MapState.Up => "UP", MapState.Slow => "LENTO", MapState.Down => "DOWN", _ => "N.D." };
            double bw = c.Measure(st, 9.5, true) + 12; c.Rect(l + 10, top + h - 23, bw, 15, 7.5, null, 0, sc); c.Text(st, l + 10 + bw / 2, top + h - 12, 9.5, t.Bg, true, 0);
            var kids = d.Children(n).Count; var info = new List<string>();
            if (n.Ports > 0) info.Add(n.Ports + " porte");
            if (NetMap.Infra(n.Kind) && kids > 0) info.Add(kids + (n.Kind == MapKind.AccessPoint ? " client" : " collegati"));
            var sp = NetMap.SpeedText(n.SpeedMbps); if (sp.Length > 0) info.Add(sp);
            info.Add(n.State == MapState.Down ? "irraggiungibile" : n.Rtt >= 0 ? n.Rtt.ToString(n.Rtt < 10 ? "0.0" : "0", It) + " ms" : "—");
            double nb = 0;
            if (n.IsNew) { nb = c.Measure("NUOVO", 9.5, true) + 12; c.Rect(l + w - 8 - nb, top + h - 23, nb, 15, 7.5, null, 0, NewColor); c.Text("NUOVO", l + w - 8 - nb / 2, top + h - 12, 9.5, "#111111", true, 0); nb += 6; }
            c.Text(Ellipsize(c, string.Join(" · ", info), 10.5, false, w - bw - 28 - nb), l + 16 + bw, top + h - 12, 10.5, n.State == MapState.Up ? t.Text : sc, false);
            if (n.Locked) { c.Rect(l + w - 15, top + 7, 9, 7, 1.5, null, 0, t.Dim); c.Stroke(Arc(l + w - 10.5, top + 7, 3, 180, 360, 8), t.Dim, 1.4, false); }
        }

        // ----- vista live: nodi circolari, archi curvi colorati per banda, flusso animato
        private static void LiveLink(IMapCanvas c, NetMapDoc d, NetMap.MapLink l, MapTheme t, double phase)
        {
            var a = l.From; var b = l.To; double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
            double off = Math.Min(60, len * 0.16); var cp = ((a.X + b.X) / 2 - dy / len * off, (a.Y + b.Y) / 2 + dx / len * off);
            var pts = Bezier((a.X, a.Y), cp, (b.X, b.Y));
            var col = LinkColor(d, l, t);
            bool wifi = l.Dashed;
            c.Stroke(pts, col + "55", 4.5, wifi);
            if (b.State == MapState.Down) c.Stroke(pts, col, 1.6, wifi);
            else if (wifi) c.Stroke(pts, col, 1.8, true, phase, 3);
            else
            {
                c.Stroke(pts, col, 2.2, false);
                var m = Along(pts, (phase * 8) % Math.Max(1, PathLen(pts)));
                c.Circle(m.x, m.y, 3.2, null, 0, col);
            }
            if (d.Labels && NetMap.Wifi(l.Style.Medium) && b.SignalDbm != 0) { var m = Mid(pts); c.Text(b.SignalDbm + " dBm", m.x, m.y - 5, 10, col, false, 0); }
        }

        public static void LiveNode(IMapCanvas c, NetMapDoc d, MapNode n, MapTheme t, bool sel, bool hover)
        {
            double r = n.IsGateway ? NetMap.LiveR + 6 : NetMap.LiveR; var sc = StateColor(t, n.State);
            if (n.IsGateway || hover) c.Circle(n.X, n.Y, r + 7, sc + "60", 1.2, sc + "18");
            c.Circle(n.X, n.Y, r, sc, n.IsGateway ? 3 : 2.2, t.Tile);
            if (sel) c.Circle(n.X, n.Y, r + 10, t.Sel, 1.3, null);
            double s = r * 1.25 / 48; foreach (var (pts, closed, fill) in Icon(n.Kind)) c.Poly(pts.Select(p => (n.X - 24 * s + p.x * s, n.Y - 24 * s + p.y * s)).ToList(), closed, fill ? null : t.Icon, 1.5, fill ? t.Icon : null);
            if (NetMap.Infra(n.Kind) && d.Children(n).Count > 0 && d.Labels) Pill(c, d.Children(n).Count.ToString(), n.X + r * 0.75, n.Y - r * 0.75, 9.5, t.Ip, t.Bg);
            if (n.Locked) c.Circle(n.X - r * 0.75, n.Y - r * 0.75, 3, null, 0, t.Dim);
            if (n.IsNew) { double nb = c.Measure("NUOVO", 9, true) + 10; c.Rect(n.X - r - nb + 10, n.Y - r - 6, nb, 14, 7, null, 0, NewColor); c.Text("NUOVO", n.X - r + 10 - nb / 2, n.Y - r + 4, 9, "#111111", true, 0); }
            c.Text(n.IpText, n.X, n.Y + r + 14, IpPt - 1.5, t.Ip, true, 0);
            var (l1, l2) = Wrap2(c, n.Label.Length > 0 ? n.Label : "(senza nome)", 11.5, false, 150);
            c.Text(l1, n.X, n.Y + r + 29, 11.5, n.Label.Length > 0 ? t.Text : t.Dim, false, 0);
            if (l2.Length > 0) c.Text(l2, n.X, n.Y + r + 43, 11.5, t.Text, false, 0);
        }

        /// <summary>Legenda della vista: icone per tipo, stato, colori dei collegamenti (velocità o banda) e tratteggio.</summary>
        public static double Legend(IMapCanvas c, MapTheme t, double x, double y, double width, double size, NetMapDoc d, MapView? view = null)
        {
            var v = view ?? d.View;
            double cx = x, cy = y, step = size * 1.9;
            void Item(Action<double, double> glyph, string text)
            {
                double wItem = size * 2.1 + c.Measure(text, size, false) + size * 1.4;
                if (cx + wItem > x + width) { cx = x; cy += step; }
                glyph(cx, cy); c.Text(text, cx + size * 2.1, cy + size * 0.35, size, t.Text, false); cx += wItem;
            }
            foreach (MapKind k in Enum.GetValues(typeof(MapKind)))
                Item((gx, gy) => { var s = size * 1.6 / 48; foreach (var (pts, closed, fill) in Icon(k)) c.Poly(pts.Select(p => (gx + p.x * s, gy - size * 0.8 + p.y * s)).ToList(), closed, fill ? null : t.Text, 0.9, fill ? t.Text : null); }, NetMap.KindText(k));
            foreach (var (st, txt) in new[] { (MapState.Up, "attivo"), (MapState.Slow, "lento"), (MapState.Down, "irraggiungibile") })
                Item((gx, gy) => c.Circle(gx + size * 0.8, gy, size * 0.45, null, 0, StateColor(t, st)), txt);
            foreach (var (col, txt, dash) in LinkLegend(t, d, v))
                Item((gx, gy) => c.Stroke(new List<(double, double)> { (gx, gy), (gx + size * 1.6, gy) }, col, 2.4, dash), txt);
            return cy + step - y;
        }

        // ---------------------------------------------------------------- piano di stampa (A4/A3, verticale/orizzontale, più fogli)
        public static PrintPlan Plan(NetMapDoc d, string paper, bool landscape, double minFontPt = MinPrintPt)
        {
            var p = new PrintPlan { Paper = paper == "A3" ? "A3" : "A4", Landscape = landscape, MinFontPt = minFontPt };
            double w = p.Paper == "A3" ? 841.89 : 595.28, h = p.Paper == "A3" ? 1190.55 : 841.89;
            (p.PageW, p.PageH) = landscape ? (h, w) : (w, h);
            p.World = NetMap.Bounds(d, d.View); // alpha14.2: stessa vista e stesse posizioni dello schermo e del PNG
            // alpha14.2: intestazione alta quanto la legenda misurata (prima 84 fissi: con la legenda su due righe la mappa
            // scendeva e la panoramica usciva dal foglio in basso)
            double legH; var rec = ChartText.Pause();
            using (var mb = new SKBitmap(1, 1)) using (var mc = new SKCanvas(mb)) legH = Legend(new SkiaMapCanvas(mc), ThemeFor(d), p.Margin, p.Margin + 48, p.ContentW, 8.4, d);
            ChartText.Resume(rec);
            p.Header = 48 + legH + 8 + BrandPrintH;
            double bw = p.World.r - p.World.l, bh = p.World.b - p.World.t;
            // UN foglio, mappa intera centrata, se il testo principale delle schede resta ≥ minFontPt (7 pt)
            double kFit = Math.Min(p.ContentW / bw, p.ContentH / bh), kMin = minFontPt / CardMainPt;
            if (kFit >= kMin) { p.K = Math.Min(kFit, 1.5); Tables(d, p); return p; }
            p.Tiled = true; p.K = kMin;
            // fogli solo oltre: tagli SOLO negli spazi fra le schede, fogli bilanciati (niente fogli quasi vuoti), fogli vuoti saltati
            // ogni scheda appartiene al foglio che contiene il suo centro e vi è disegnata INTERA (il foglio si allarga fino a
            // contenerla: per questo i tagli si calcolano su una larghezza utile ridotta di una scheda)
            var fp = d.Nodes.Select(n => NetMap.Box(n, d.View)).ToList();
            double nw = fp.Max(b => b.r - b.l) + 12, nh = fp.Max(b => b.b - b.t) + 12;
            var xs = Cuts(p.World.l, p.World.r, Math.Max(40, p.ContentW / p.K - nw), fp.Select(b => (b.l, b.r)).ToList());
            var ys = Cuts(p.World.t, p.World.b, Math.Max(40, p.ContentH / p.K - nh), fp.Select(b => (b.t, b.b)).ToList());
            p.Cols = xs.Count - 1; p.Rows = ys.Count - 1;
            for (int r = 0; r < p.Rows; r++) for (int col = 0; col < p.Cols; col++)
                {
                    double tl = xs[col], tt = ys[r], tr = xs[col + 1], tb = ys[r + 1];
                    var mine = d.Nodes.Where(n => n.X >= tl && (n.X < tr || col == p.Cols - 1) && n.Y >= tt && (n.Y < tb || r == p.Rows - 1)).ToList();
                    if (mine.Count == 0) continue; // niente fogli vuoti
                    foreach (var n in mine) { var b = NetMap.Box(n, d.View); tl = Math.Min(tl, b.l - 6); tt = Math.Min(tt, b.t - 6); tr = Math.Max(tr, b.r + 6); tb = Math.Max(tb, b.b + 6); }
                    p.Tiles.Add(($"{(char)('A' + r)}{col + 1}", tl, tt, tr - tl, tb - tt)); p.TileNodes.Add(mine.Select(n => n.Ip).ToHashSet());
                }
            Tables(d, p);
            return p;
        }

        /// <summary>Linee di taglio fra a e b, segmenti ≤ max, il più possibile uguali, mai dentro un intervallo occupato da una scheda.</summary>
        public static List<double> Cuts(double a, double b, double max, List<(double lo, double hi)> busy)
        {
            bool Libero(double x) => busy.All(z => x <= z.lo - 4 || x >= z.hi + 4);
            var cand = busy.SelectMany(z => new[] { z.lo - 6, z.hi + 6 }).Where(x => x > a && x < b && Libero(x)).Distinct().OrderBy(x => x).ToList();
            for (int n = Math.Max(1, (int)Math.Ceiling((b - a) / max)); n < 200; n++)
            {
                var cuts = new List<double> { a }; bool ok = true;
                for (int i = 1; i < n && ok; i++)
                {
                    double prev = cuts[^1], target = a + (b - a) * i / n;
                    var c = cand.Where(x => x > prev + 1 && x <= prev + max).OrderBy(x => Math.Abs(x - target)).Cast<double?>().FirstOrDefault();
                    if (c == null) c = Libero(target) ? target : prev + max; // nessuno spazio libero: una scheda più larga del foglio
                    cuts.Add(c.Value);
                }
                if (b - cuts[^1] <= max + 1e-6) { cuts.Add(b); return cuts; }
            }
            var r = new List<double>(); for (double x = a; x < b; x += max) r.Add(x); r.Add(b); return r;
        }

        public const double RowPt = 14.5;
        private static void Tables(NetMapDoc d, PrintPlan p)
        {
            var secs = new List<(string, string[], double[], List<string[]>)>
            {
                // alpha14.2: tutti i collegamenti reali (gateway/apparato → dispositivo, tipo dedotto se non verificato); prima solo
                // apparato↔apparato, quindi vuota in una rete di casa con il solo gateway
                ("Collegamenti", NetMap.LinkHeader, new[] { 0.42, 0.22, 0.12, 0.12, 0.12 }, NetMap.LinkTable(d, true)),
                ("Dispositivi", new[] { "IP", "Nome", "MAC", "Produttore", "Tipo", "Stato", "Latenza" }, new[] { 0.12, 0.2, 0.15, 0.2, 0.13, 0.11, 0.09 },
                    d.Nodes.OrderBy(n => n.Ip).Select(n => new[] { n.IpText, n.Name, n.Mac, n.Vendor, NetMap.KindText(n.Kind), NetMap.StateText(n.State), n.State != MapState.Down && n.Rtt >= 0 ? n.Rtt.ToString("0.0", It) + " ms" : "—" }).ToList()),
            };
            if (d.Events.Count > 0) secs.Add(("Allarmi (cadute e ritorni)", new[] { "Data e ora", "Evento" }, new[] { 0.2, 0.8 }, d.Events.OrderByDescending(e => e.At).Take(300).Select(e => new[] { e.At.ToString("dd/MM/yyyy HH:mm:ss"), e.Text }).ToList()));
            int per = Math.Max(5, (int)((p.ContentH - 10) / RowPt));
            var page = new List<(string, string[], double[], List<string[]>)>(); int used = 0;
            foreach (var (title, hdr, w, rows) in secs)
            {
                var list = rows.Count == 0 ? new List<string[]> { new[] { title.StartsWith("Collegamenti") ? "nessun collegamento noto: nessun dispositivo ha un apparato a monte (gateway, switch o AP)" : "nessun dato" } } : rows; int i = 0;
                while (i < list.Count)
                {
                    if (per - used < 4) { p.TablePages.Add(page); page = new(); used = 0; }
                    int take = Math.Min(list.Count - i, per - used - 3);
                    page.Add((i == 0 ? title : title + " (continua)", hdr, w, list.Skip(i).Take(take).ToList())); used += take + 3; i += take;
                }
            }
            if (page.Count > 0) p.TablePages.Add(page);
        }

        /// <summary>alpha16.7: intestazione della personalizzazione (logo, azienda, contatti) in un riquadro; non disegna nulla se non è attiva.</summary>
        internal static void BrandStrip(IMapCanvas c, MapTheme t, double x, double y, double w, double h)
        {
            if (!ReportBranding.Active) return;
            double tx = x;
            var logo = c is SvgMapCanvas ? ReportBranding.LogoBytes : ReportBranding.LogoRaster; var mime = c is SvgMapCanvas ? ReportBranding.LogoMime : (ReportBranding.LogoRaster != null && ReportBranding.LogoRaster.Length > 3 && ReportBranding.LogoRaster[0] == 0xFF ? "image/jpeg" : "image/png");
            if (logo != null) { c.Image(logo, mime, x, y, h * 2.8, h); tx = x + h * 2.8 + 12; }
            double room = Math.Max(40, w - (tx - x));
            if (ReportBranding.Company.Length > 0) c.Text(Ellipsize(c, ReportBranding.Company, h * 0.34, true, room), tx, y + h * 0.42, h * 0.34, t.Text, true);
            if (ReportBranding.Contacts.Length > 0) c.Text(Ellipsize(c, ReportBranding.Contacts, h * 0.2, false, room), tx, y + h * 0.78, h * 0.2, t.Dim, false);
            c.Line(x, y + h + 3, x + w, y + h + 3, t.Grid, 0.8);
        }
        /// <summary>Altezza riservata all'intestazione personalizzata nei fogli di stampa (punti): 0 se non attiva.</summary>
        internal static double BrandPrintH => ReportBranding.Active ? 44 : 0;

        /// <summary>Disegna un foglio del piano (coordinate in punti tipografici).</summary>
        public static void Page(IMapCanvas c, NetMapDoc d, PrintPlan p, int index, string stamp, MapTheme t)
        {
            c.Rect(0, 0, p.PageW, p.PageH, 0, null, 0, t.Bg);
            double m = p.Margin;
            double bh0 = BrandPrintH;
            if (bh0 > 0) { BrandStrip(c, t, m, m, p.ContentW, bh0 - 8); c.Push(1, 0, bh0); }
            c.Text("Mappa di rete" + (d.Name.Length > 0 ? " · " + d.Name : ""), m, m + 15, 15.5, t.Ip, true);
            c.Text($"{d.Subnet} · gateway {(d.Gateway != 0 ? Ipv4Subnet.ToIp(d.Gateway) : "—")} · {d.Nodes.Count} dispositivi · {d.Updated:dd/MM/yyyy HH:mm} · {p.Paper} {(p.Landscape ? "orizzontale" : "verticale")} · {p.PageText(index)}", m, m + 31, 9.5, t.Dim, false);
            if (stamp.Length > 0) c.Text(Ellipsize(c, stamp, 9.5, true, p.PageW * 0.45), p.PageW - m, m + 15, 9.5, t.Text, true, 1);
            Legend(c, t, m, m + 48, p.ContentW, 8.4, d);
            if (bh0 > 0) c.Pop();
            double ct = m + p.Header;
            if (index >= p.MapPages)
            {
                double y = ct + 4;
                foreach (var (title, hdr, w, rows) in p.TablePages[index - p.MapPages])
                {
                    c.Text(title, m, y + 12, 12, t.Ip, true); y += RowPt * 1.4;
                    double x = m; for (int i = 0; i < hdr.Length; i++) { c.Text(Ellipsize(c, hdr[i], 8.8, true, w[i] * p.ContentW - 4), x + 2, y + 10, 8.8, t.Dim, true); x += w[i] * p.ContentW; }
                    c.Line(m, y + 13, m + p.ContentW, y + 13, t.Grid, 0.8); y += RowPt;
                    foreach (var r in rows)
                    {
                        x = m; for (int i = 0; i < r.Length && i < w.Length; i++) { c.Text(Ellipsize(c, r[i] ?? "", 8.8, false, (r.Length == 1 ? 1 : w[i]) * p.ContentW - 4), x + 2, y + 10, 8.8, t.Text, false); x += w[i] * p.ContentW; }
                        y += RowPt;
                    }
                    y += RowPt * 0.6;
                }
                c.Text(Brand.ReportFooter + " — " + Brand.NameTm + " " + Brand.Version + (stamp.Length > 0 ? " — " + stamp : ""), m, p.PageH - m + 8, 7.5, t.Dim, false);
                c.Text($"Pagina {index + 1} di {p.Pages}", p.PageW - m, p.PageH - m + 8, 8.5, t.Dim, false, 1);
                return;
            }
            c.Rect(m, ct, p.ContentW, p.ContentH, 4, t.Grid, 0.8, null);
            (double l, double tp, double w, double h) view = !p.Tiled || index == 0 ? (p.World.l, p.World.t, p.World.r - p.World.l, p.World.b - p.World.t) : (p.Tiles[index - 1].l, p.Tiles[index - 1].t, p.Tiles[index - 1].w, p.Tiles[index - 1].h);
            double k = !p.Tiled ? p.K : index == 0 ? Math.Min(p.ContentW / view.w, p.ContentH / view.h) : p.K;
            double ox = m + (p.ContentW - view.w * k) / 2 - view.l * k, oy = ct + (p.ContentH - view.h * k) / 2 - view.tp * k;
            if (p.Tiled && index > 0) { ox = m - view.l * k; oy = ct - view.tp * k; }
            // foglio di una suddivisione: si vede SOLO la sua porzione (i tagli cadono fra le schede, nessuna scheda a metà)
            if (p.Tiled && index > 0) c.Clip(m, ct, Math.Min(p.ContentW, view.w * k), Math.Min(p.ContentH, view.h * k)); else c.Clip(m, ct, p.ContentW, p.ContentH);
            c.Push(k, ox, oy);
            Scene(c, d, t, view: d.View, only: p.Tiled && index > 0 ? p.TileNodes[index - 1] : null);
            if (p.Tiled && index == 0)
                foreach (var tl in p.Tiles)
                {
                    c.Rect(tl.l, tl.t, tl.w, tl.h, 0, t.Slow, 2 / k, null, true);
                    c.Text(tl.reference, Math.Min(tl.l + 8 / k, p.World.r - 40 / k), Math.Min(tl.t + 24 / k, p.World.b - 6 / k), 20 / k, t.Slow, true);
                }
            c.Pop(); c.Pop();
            if (p.Tiled && index > 0)
            {
                var r = p.Tiles[index - 1].reference; int row = r[0] - 'A', col = int.Parse(r[1..]) - 1;
                string Ref(int rr, int cc) => rr < 0 || cc < 0 || rr >= p.Rows || cc >= p.Cols ? "" : $"{(char)('A' + rr)}{cc + 1}";
                var nb = new[] { ("↑", Ref(row - 1, col)), ("↓", Ref(row + 1, col)), ("←", Ref(row, col - 1)), ("→", Ref(row, col + 1)) }.Where(x => x.Item2.Length > 0).Select(x => x.Item1 + " " + x.Item2);
                c.Text($"Foglio {r} (riga {r[0]}, colonna {col + 1}) · continua: {string.Join("  ", nb)}", m + 4, ct + p.ContentH + 13, 9, t.Slow, true);
            }
            c.Text(Brand.ReportFooter + " — " + Brand.NameTm + " " + Brand.Version + (stamp.Length > 0 ? " — " + stamp : ""), m, p.PageH - m + 8, 7.5, t.Dim, false);
            c.Text($"Pagina {index + 1} di {p.Pages}", p.PageW - m, p.PageH - m + 8, 8.5, t.Dim, false, 1);
        }

        // ---------------------------------------------------------------- uscite
        public static byte[] PagePng(NetMapDoc d, PrintPlan p, int index, string stamp, float scale = 1.5f)
        {
            using var bmp = new SKBitmap(Math.Max(1, (int)(p.PageW * scale)), Math.Max(1, (int)(p.PageH * scale)));
            using (var cv = new SKCanvas(bmp)) { cv.Scale(scale); var c = new SkiaMapCanvas(cv); Page(c, d, p, index, stamp, ThemeFor(d)); }
            using var img = SKImage.FromBitmap(bmp); using var data = img.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray();
        }

        public static byte[] Pdf(NetMapDoc d, PrintPlan p, string stamp)
        {
            EmbeddedFontResolver.Install();
            var doc = new PdfDocument(); doc.Info.Title = "Mappa di rete " + d.Name; doc.Info.Author = Brand.ReportFooter; doc.Info.Creator = Brand.NameTm + " " + Brand.Version;
            for (int i = 0; i < p.Pages; i++)
            {
                var pg = doc.AddPage(); pg.Width = XUnit.FromPoint(p.PageW); pg.Height = XUnit.FromPoint(p.PageH);
                using var g = XGraphics.FromPdfPage(pg);
                Page(new PdfMapCanvas(g), d, p, i, stamp, ThemeFor(d));
            }
            using var ms = new MemoryStream(); doc.Save(ms, false); return ms.ToArray();
        }

        /// <summary>Immagine della mappa (tema iSINAPSi scuro) con intestazione, legenda e firma.</summary>
        public static byte[] Png(NetMapDoc d, string stamp, float scale = 2)
        {
            var (w, h, draw) = Composite(d, stamp);
            using var bmp = new SKBitmap((int)(w * scale), (int)(h * scale));
            using (var cv = new SKCanvas(bmp)) { cv.Scale(scale); draw(new SkiaMapCanvas(cv)); }
            using var img = SKImage.FromBitmap(bmp); using var data = img.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray();
        }
        public static string Svg(NetMapDoc d, string stamp)
        {
            var (w, h, draw) = Composite(d, stamp);
            var c = new SvgMapCanvas(w, h); draw(c); return c.Finish();
        }
        public static (double w, double h, Action<IMapCanvas> draw) Composite(NetMapDoc d, string stamp)
        {
            var view = d.View; var b = NetMap.Bounds(d, view); double bw = b.r - b.l, bh = b.b - b.t, W = Math.Max(1100, bw + 60);
            // alpha14.2: intestazione alta quanto serve alla legenda (caratteri più grandi → può andare su più righe)
            var theme = ThemeFor(d);
            double legH; var rec = ChartText.Pause(); using (var mb = new SKBitmap(1, 1)) using (var mc = new SKCanvas(mb)) legH = Legend(new SkiaMapCanvas(mc), theme, 24, 80, W - 48, 11.5, d, view);
            ChartText.Resume(rec);
            double hdr = 80 + legH, H = hdr + bh + 54 + ReportBranding.ImageHeaderHeight;
            double bo = ReportBranding.ImageHeaderHeight;
            return (W, H, c =>
            {
                var t = theme;
                c.Rect(0, 0, W, H, 0, null, 0, t.Bg);
                if (bo > 0) { BrandStrip(c, t, 24, 8, W - 48, bo - 14); c.Push(1, 0, bo); }
                c.Text("Mappa di rete" + (d.Name.Length > 0 ? " · " + d.Name : "") + (view == MapView.Live ? " · vista live" : " · vista schede"), 24, 32, 20, t.Ip, true);
                c.Text($"{d.Subnet} · gateway {(d.Gateway != 0 ? Ipv4Subnet.ToIp(d.Gateway) : "—")} · {d.Nodes.Count} dispositivi · {d.Updated:dd/MM/yyyy HH:mm}", 24, 55, 13, t.Dim, false);
                if (stamp.Length > 0) c.Text(Ellipsize(c, stamp, 13, true, W * 0.4), W - 24, 32, 13, t.Text, true, 1);
                Legend(c, t, 24, 80, W - 48, 11.5, d, view);
                c.Push(1, (W - bw) / 2 - b.l, hdr + 12 - b.t); Scene(c, d, t, view: view); c.Pop();
                c.Text(Brand.ReportFooter + " — " + Brand.NameTm + " " + Brand.Version, 24, H - bo - 16, 12, t.Dim, false);
                if (bo > 0) c.Pop();
            });
        }
    }

    // ==================================================================== backend Skia
    public sealed class SkiaMapCanvas : IMapCanvas
    {
        private readonly SKCanvas _c;
        private static SKTypeface? _r, _b;
        public SkiaMapCanvas(SKCanvas c) { _c = c; }
        private static SKTypeface Face(bool b)
        {
            SKTypeface L(string n) { try { using var s = typeof(NetMapDraw).Assembly.GetManifestResourceStream("font." + n + ".ttf"); if (s != null) return SKTypeface.FromStream(s); } catch { } return SKTypeface.Default; }
            return b ? (_b ??= L("DejaVuSans-Bold")) : (_r ??= L("DejaVuSans"));
        }
        public static SKColor Col(string hex) { var h = hex.TrimStart('#'); var c = SKColor.Parse("#" + h[..6]); return h.Length >= 8 ? c.WithAlpha(Convert.ToByte(h.Substring(6, 2), 16)) : c; }
        public void Push(double k, double ox, double oy) { _c.Save(); _c.Translate((float)ox, (float)oy); _c.Scale((float)k); }
        public void Clip(double l, double t, double w, double h) { _c.Save(); _c.ClipRect(new SKRect((float)l, (float)t, (float)(l + w), (float)(t + h))); }
        public void Pop() => _c.Restore();
        private static SKPaint Stroke(string col, double w, bool dashed) => new SKPaint { Color = Col(col), StrokeWidth = (float)w, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round, PathEffect = dashed ? SKPathEffect.CreateDash(new[] { (float)(w * 3), (float)(w * 2.5) }, 0) : null };
        public void Line(double x1, double y1, double x2, double y2, string color, double width, bool dashed = false) { using var p = Stroke(color, width, dashed); _c.DrawLine((float)x1, (float)y1, (float)x2, (float)y2, p); }
        public void Poly(IReadOnlyList<(double x, double y)> pts, bool closed, string? stroke, double width, string? fill)
        {
            if (pts.Count == 0) return;
            using var path = new SKPath(); path.MoveTo((float)pts[0].x, (float)pts[0].y); foreach (var q in pts.Skip(1)) path.LineTo((float)q.x, (float)q.y); if (closed) path.Close();
            if (fill != null) { using var f = new SKPaint { Color = Col(fill), IsAntialias = true }; _c.DrawPath(path, f); }
            if (stroke != null) { using var s = Stroke(stroke, width, false); _c.DrawPath(path, s); }
        }
        public void Stroke(IReadOnlyList<(double x, double y)> pts, string color, double width, bool dashed, double phase = 0, double dash = 0)
        {
            if (pts.Count < 2) return;
            using var path = new SKPath(); path.MoveTo((float)pts[0].x, (float)pts[0].y); foreach (var q in pts.Skip(1)) path.LineTo((float)q.x, (float)q.y);
            float dl = (float)(dash > 0 ? dash * width : width * 3), gl = (float)(dash > 0 ? dash * width * 1.4 : width * 2.5);
            using var p = new SKPaint { Color = Col(color), StrokeWidth = (float)width, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeJoin = SKStrokeJoin.Round, StrokeCap = SKStrokeCap.Round, PathEffect = dashed ? SKPathEffect.CreateDash(new[] { dl, gl }, (float)(-phase % (dl + gl) + (dl + gl))) : null };
            _c.DrawPath(path, p);
        }
        public void Circle(double cx, double cy, double r, string? stroke, double width, string? fill)
        {
            if (fill != null) { using var f = new SKPaint { Color = Col(fill), IsAntialias = true }; _c.DrawCircle((float)cx, (float)cy, (float)r, f); }
            if (stroke != null) { using var s = Stroke(stroke, width, false); _c.DrawCircle((float)cx, (float)cy, (float)r, s); }
        }
        public void Rect(double l, double t, double w, double h, double radius, string? stroke, double width, string? fill, bool dashed = false)
        {
            var r = new SKRect((float)l, (float)t, (float)(l + w), (float)(t + h));
            if (fill != null) { using var f = new SKPaint { Color = Col(fill), IsAntialias = true }; _c.DrawRoundRect(r, (float)radius, (float)radius, f); }
            if (stroke != null && width > 0) { using var s = Stroke(stroke, width, dashed); _c.DrawRoundRect(r, (float)radius, (float)radius, s); }
        }
        public void Text(string s, double x, double y, double size, string color, bool bold, int align = -1)
        {
            using var f = new SKFont(Face(bold), (float)size); using var p = new SKPaint { Color = Col(color), IsAntialias = true };
            ChartText.Draw(_c, s, (float)x, (float)y, align < 0 ? SKTextAlign.Left : align == 0 ? SKTextAlign.Center : SKTextAlign.Right, f, p);
        }
        public double Measure(string s, double size, bool bold) { using var f = new SKFont(Face(bold), (float)size); return f.MeasureText(s); }
        public void Image(byte[] data, string mime, double x, double y, double w, double h)
        {
            if (mime == "image/svg+xml") return;
            try
            {
                using var bmp = SKBitmap.Decode(data); if (bmp == null || bmp.Width == 0) return;
                double r = Math.Min(w / bmp.Width, h / bmp.Height), iw = bmp.Width * r, ih = bmp.Height * r;
                using var paint = new SKPaint { IsAntialias = true };
                _c.DrawBitmap(bmp, new SKRect((float)x, (float)(y + (h - ih) / 2), (float)(x + iw), (float)(y + (h - ih) / 2 + ih)), paint);
            }
            catch { }
        }
    }

    // ==================================================================== backend SVG
    public sealed class SvgMapCanvas : IMapCanvas
    {
        private readonly StringBuilder _sb = new StringBuilder(); private int _open, _clip;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly SkiaMapCanvas _measure = new SkiaMapCanvas(new SKCanvas(new SKBitmap(1, 1)));
        public SvgMapCanvas(double w, double h) { _sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{F(w)}\" height=\"{F(h)}\" viewBox=\"0 0 {F(w)} {F(h)}\" font-family=\"DejaVu Sans, Verdana, sans-serif\">\n<title>Mappa di rete · {Brand.ReportFooter}</title>\n"); }
        private static string F(double v) => Math.Round(v, 2).ToString(Inv);
        private static string C(string hex, string attr) { var h = hex.TrimStart('#'); var s = $" {attr}=\"#{h[..6]}\""; if (h.Length >= 8) s += $" {attr}-opacity=\"{F(Convert.ToByte(h.Substring(6, 2), 16) / 255.0)}\""; return s; }
        private static string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        public void Push(double k, double ox, double oy) { _sb.Append($"<g transform=\"translate({F(ox)},{F(oy)}) scale({F(k)})\">\n"); _open++; }
        public void Clip(double l, double t, double w, double h) { _clip++; _sb.Append($"<clipPath id=\"c{_clip}\"><rect x=\"{F(l)}\" y=\"{F(t)}\" width=\"{F(w)}\" height=\"{F(h)}\"/></clipPath><g clip-path=\"url(#c{_clip})\">\n"); _open++; }
        public void Pop() { if (_open > 0) { _sb.Append("</g>\n"); _open--; } }
        private static string Dash(double w, bool d) => d ? $" stroke-dasharray=\"{F(w * 3)} {F(w * 2.5)}\"" : "";
        public void Line(double x1, double y1, double x2, double y2, string color, double width, bool dashed = false) => _sb.Append($"<line x1=\"{F(x1)}\" y1=\"{F(y1)}\" x2=\"{F(x2)}\" y2=\"{F(y2)}\"{C(color, "stroke")} stroke-width=\"{F(width)}\" stroke-linecap=\"round\"{Dash(width, dashed)}/>\n");
        public void Poly(IReadOnlyList<(double x, double y)> pts, bool closed, string? stroke, double width, string? fill)
        {
            if (pts.Count == 0) return;
            _sb.Append($"<{(closed ? "polygon" : "polyline")} points=\"{string.Join(" ", pts.Select(p => F(p.x) + "," + F(p.y)))}\"" + (fill != null ? C(fill, "fill") : " fill=\"none\"") + (stroke != null ? C(stroke, "stroke") + $" stroke-width=\"{F(width)}\" stroke-linejoin=\"round\" stroke-linecap=\"round\"" : "") + "/>\n");
        }
        public void Stroke(IReadOnlyList<(double x, double y)> pts, string color, double width, bool dashed, double phase = 0, double dash = 0)
        {
            if (pts.Count < 2) return;
            double dl = dash > 0 ? dash * width : width * 3, gl = dash > 0 ? dash * width * 1.4 : width * 2.5;
            _sb.Append($"<polyline points=\"{string.Join(" ", pts.Select(p => F(p.x) + "," + F(p.y)))}\" fill=\"none\"{C(color, "stroke")} stroke-width=\"{F(width)}\" stroke-linejoin=\"round\" stroke-linecap=\"round\"" + (dashed ? $" stroke-dasharray=\"{F(dl)} {F(gl)}\" stroke-dashoffset=\"{F(phase)}\"" : "") + "/>\n");
        }
        public void Circle(double cx, double cy, double r, string? stroke, double width, string? fill) => _sb.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"{F(r)}\"" + (fill != null ? C(fill, "fill") : " fill=\"none\"") + (stroke != null ? C(stroke, "stroke") + $" stroke-width=\"{F(width)}\"" : "") + "/>\n");
        public void Rect(double l, double t, double w, double h, double radius, string? stroke, double width, string? fill, bool dashed = false) =>
            _sb.Append($"<rect x=\"{F(l)}\" y=\"{F(t)}\" width=\"{F(w)}\" height=\"{F(h)}\" rx=\"{F(radius)}\"" + (fill != null ? C(fill, "fill") : " fill=\"none\"") + (stroke != null && width > 0 ? C(stroke, "stroke") + $" stroke-width=\"{F(width)}\"{Dash(width, dashed)}" : "") + "/>\n");
        public void Text(string s, double x, double y, double size, string color, bool bold, int align = -1) =>
            _sb.Append($"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"{F(size)}\"{(bold ? " font-weight=\"bold\"" : "")}{(align == 0 ? " text-anchor=\"middle\"" : align > 0 ? " text-anchor=\"end\"" : "")}{C(color, "fill")}>{E(s)}</text>\n");
        public double Measure(string s, double size, bool bold) => _measure.Measure(s, size, bold);
        public void Image(byte[] data, string mime, double x, double y, double w, double h) =>
            _sb.Append($"<image x=\"{F(x)}\" y=\"{F(y)}\" width=\"{F(w)}\" height=\"{F(h)}\" preserveAspectRatio=\"xMinYMid meet\" href=\"data:{mime};base64,{Convert.ToBase64String(data)}\"/>\n");
        public string Finish() { while (_open > 0) Pop(); _sb.Append("</svg>\n"); return _sb.ToString(); }
    }

    // ==================================================================== backend PDF vettoriale (PDFsharp)
    public sealed class PdfMapCanvas : IMapCanvas
    {
        private readonly XGraphics _g; private readonly Stack<XGraphicsState> _st = new();
        public PdfMapCanvas(XGraphics g) { _g = g; }
        private static XColor Col(string hex) { var h = hex.TrimStart('#'); int r = Convert.ToInt32(h[..2], 16), gg = Convert.ToInt32(h.Substring(2, 2), 16), b = Convert.ToInt32(h.Substring(4, 2), 16); var a = h.Length >= 8 ? Convert.ToInt32(h.Substring(6, 2), 16) : 255; return XColor.FromArgb(a, r, gg, b); }
        private static XPen Pen(string c, double w, bool dashed) => new XPen(Col(c), w) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round, DashStyle = dashed ? XDashStyle.Dash : XDashStyle.Solid };
        public void Push(double k, double ox, double oy) { _st.Push(_g.Save()); _g.TranslateTransform(ox, oy); _g.ScaleTransform(k); }
        public void Clip(double l, double t, double w, double h) { _st.Push(_g.Save()); _g.IntersectClip(new XRect(l, t, w, h)); }
        public void Pop() { if (_st.Count > 0) _g.Restore(_st.Pop()); }
        public void Line(double x1, double y1, double x2, double y2, string color, double width, bool dashed = false) => _g.DrawLine(Pen(color, width, dashed), x1, y1, x2, y2);
        public void Poly(IReadOnlyList<(double x, double y)> pts, bool closed, string? stroke, double width, string? fill)
        {
            if (pts.Count < 2) return;
            var a = pts.Select(p => new XPoint(p.x, p.y)).ToArray();
            if (closed || fill != null)
            {
                if (fill != null && stroke != null) _g.DrawPolygon(Pen(stroke, width, false), new XSolidBrush(Col(fill)), a, XFillMode.Winding);
                else if (fill != null) _g.DrawPolygon(new XSolidBrush(Col(fill)), a, XFillMode.Winding);
                else _g.DrawPolygon(Pen(stroke!, width, false), a);
            }
            else if (stroke != null) _g.DrawLines(Pen(stroke, width, false), a);
        }
        public void Stroke(IReadOnlyList<(double x, double y)> pts, string color, double width, bool dashed, double phase = 0, double dash = 0)
        {
            if (pts.Count < 2) return;
            var pen = Pen(color, width, false); if (dashed) { pen.DashPattern = dash > 0 ? new[] { dash, dash * 1.4 } : new[] { 3.0, 2.5 }; pen.DashOffset = phase / Math.Max(0.1, width); }
            _g.DrawLines(pen, pts.Select(p => new XPoint(p.x, p.y)).ToArray());
        }
        public void Circle(double cx, double cy, double r, string? stroke, double width, string? fill)
        {
            if (fill != null) _g.DrawEllipse(new XSolidBrush(Col(fill)), cx - r, cy - r, 2 * r, 2 * r);
            if (stroke != null) _g.DrawEllipse(Pen(stroke, width, false), cx - r, cy - r, 2 * r, 2 * r);
        }
        public void Rect(double l, double t, double w, double h, double radius, string? stroke, double width, string? fill, bool dashed = false)
        {
            var sz = new XSize(radius * 2, radius * 2);
            if (fill != null) _g.DrawRoundedRectangle(new XSolidBrush(Col(fill)), l, t, w, h, sz.Width, sz.Height);
            if (stroke != null && width > 0) _g.DrawRoundedRectangle(Pen(stroke, width, dashed), l, t, w, h, sz.Width, sz.Height);
        }
        private static XFont Font(double size, bool bold) => new XFont(EmbeddedFontResolver.Sans, Math.Max(0.5, size), bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);
        public void Text(string s, double x, double y, double size, string color, bool bold, int align = -1)
        {
            var f = Font(size, bold); var w = align < 0 ? 0 : _g.MeasureString(s, f).Width;
            _g.DrawString(s, f, new XSolidBrush(Col(color)), x - (align == 0 ? w / 2 : align > 0 ? w : 0), y);
        }
        public double Measure(string s, double size, bool bold) => _g.MeasureString(s, Font(size, bold)).Width;
        public void Image(byte[] data, string mime, double x, double y, double w, double h)
        {
            if (mime == "image/svg+xml") return;
            try
            {
                using var ms = new MemoryStream(data); using var im = XImage.FromStream(ms);
                double r = Math.Min(w / im.PointWidth, h / im.PointHeight), iw = im.PointWidth * r, ih = im.PointHeight * r;
                _g.DrawImage(im, x, y + (h - ih) / 2, iw, ih);
            }
            catch { }
        }
    }
}
