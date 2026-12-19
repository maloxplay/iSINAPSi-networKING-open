// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.Report;
using SkiaSharp;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Mappa di rete interattiva (alpha14): disegno Skia in un WriteableBitmap alla risoluzione reale del monitor (DPI 125-150%
    /// nitidi), zoom con la rotella attorno al puntatore, spostamento con trascinamento destro/centrale (o sinistro su area vuota
    /// con Spazio), trascinamento dei nodi con aggancio alla griglia, selezione multipla (Ctrl+clic o rettangolo), suggerimento
    /// con MAC/produttore/latenza/ultima risposta al passaggio del mouse. Lo stesso disegno (NetMapDraw.Scene) serve PNG/SVG/PDF.
    /// </summary>
    internal sealed class NetMapView : Control
    {
        public event Action<Net.MapNode>? NewConfirmed;
        /// <summary>Clic (senza trascinamento) su un dispositivo o su un collegamento: il modulo apre il menu a tendina.</summary>
        public event Action<MapNode, Point>? DeviceClicked;
        public event Action<NetMap.MapLink, Point>? LinkClicked;
        /// <summary>Modalità «collega» (v7): due clic su due dispositivi creano il collegamento (primo = dispositivo scelto, secondo = destinazione). Parametri: origine, destinazione, true se la destinazione è obbligatoriamente l'apparato a monte.</summary>
        public event Action<MapNode, MapNode, bool>? LinkPicked;
        public event Action? LinkModeChanged;
        public bool LinkMode { get; private set; }
        public MapNode? LinkSource { get; private set; }
        private bool _linkUpstream;
        public void BeginLink(MapNode? source = null, bool upstream = false)
        {
            LinkMode = true; LinkSource = source; _linkUpstream = upstream; Cursor = new Cursor(StandardCursorType.Cross);
            LinkModeChanged?.Invoke(); InvalidateVisual();
        }
        public void CancelLink()
        {
            if (!LinkMode) return;
            LinkMode = false; LinkSource = null; _linkUpstream = false; Cursor = new Cursor(StandardCursorType.Arrow);
            LinkModeChanged?.Invoke(); InvalidateVisual();
        }
        /// <summary>Clic su un dispositivo in modalità collega: il primo sceglie l'origine, il secondo la destinazione.</summary>
        internal bool PickNode(MapNode n)
        {
            if (!LinkMode) return false;
            if (LinkSource == null) { LinkSource = n; Selected.Clear(); Selected.Add(n.Ip); SelectionChanged?.Invoke(); LinkModeChanged?.Invoke(); InvalidateVisual(); return true; }
            if (n == LinkSource) { return true; }
            var src = LinkSource; var up = _linkUpstream; CancelLink();
            LinkPicked?.Invoke(src, n, up); return true;
        }
        public NetMapDoc? Doc { get => _doc; set { _doc = value; Selected.Clear(); _hover = null; Fit(); InvalidateVisual(); } }
        private NetMapDoc? _doc;
        public double Zoom { get; private set; } = 1;
        public double PanX { get; private set; }
        public double PanY { get; private set; }
        public readonly HashSet<uint> Selected = new HashSet<uint>();
        /// <summary>Disposizione cambiata dall'utente (trascinamento): il modulo salva automaticamente.</summary>
        public event Action? LayoutChanged;
        public event Action? SelectionChanged;
        public int Renders { get; private set; }
        /// <summary>Fase dell'animazione del flusso (vista live), avanzata dal modulo con un timer.</summary>
        public double Phase { get; set; }
        public int PixelW { get; private set; }
        public double Scaling { get; private set; } = 1;
        private WriteableBitmap? _wb;
        private MapNode? _hover, _dragNode;
        private NetMap.MapLink? _linkDown, _hoverLink;
        private Point _down, _last, _cursor; private bool _panning, _band, _moved, _space;
        private Dictionary<uint, (double x, double y)> _start = new();

        public NetMapView() { Focusable = true; ClipToBounds = true; MinHeight = 320; Cursor = new Cursor(StandardCursorType.Arrow); }

        public List<MapNode> SelectedNodes => _doc == null ? new List<MapNode>() : _doc.Nodes.Where(n => Selected.Contains(n.Ip)).ToList();
        public (double x, double y) ToWorld(Point p) => ((p.X - PanX) / Zoom, (p.Y - PanY) / Zoom);
        public Point ToScreen(double x, double y) => new Point(PanX + x * Zoom, PanY + y * Zoom);

        public static (double zoom, double panX, double panY) ComputeFit(double viewW, double viewH, (double l, double t, double r, double b) b, double pad = 20)
            => NetMap.ComputeFit(viewW, viewH, b, pad);

        /// <summary>Adatta zoom e posizione perché tutta la mappa stia nella finestra.</summary>
        public void Fit()
        {
            if (_doc == null || Bounds.Width < 10 || Bounds.Height < 10) { _needFit = true; return; }
            _needFit = false;
            var b = NetMap.Bounds(_doc);
            (Zoom, PanX, PanY) = ComputeFit(Bounds.Width, Bounds.Height, b, 20);
            InvalidateVisual();
        }
        private bool _needFit = true;
        public void ZoomBy(double f, Point? at = null)
        {
            var p = at ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
            var (wx, wy) = ToWorld(p);
            Zoom = Math.Clamp(Zoom * f, 0.2, 4);
            PanX = p.X - wx * Zoom; PanY = p.Y - wy * Zoom; InvalidateVisual();
        }

        public MapNode? HitNode(Point p)
        {
            if (_doc == null) return null;
            var (x, y) = ToWorld(p);
            return _doc.Nodes.AsEnumerable().Reverse().FirstOrDefault(n => { var b = NetMap.Box(n, _doc.View); return x >= b.l - 3 && x <= b.r + 3 && y >= b.t - 3 && y <= b.b + 3; });
        }
        public NetMap.MapLink? HitLink(Point p)
        {
            if (_doc == null || HitNode(p) != null) return null;
            var (x, y) = ToWorld(p);
            return NetMap.HitLink(_doc, x, y, _doc.View, Math.Max(8, 12 / Math.Max(0.2, Zoom)));
        }
        /// <summary>Simula un clic senza trascinamento (test e menu).</summary>
        internal void ClickForTest(Point p)
        {
            var n = HitNode(p);
            if (n != null) { if (!Selected.Contains(n.Ip)) { Selected.Clear(); Selected.Add(n.Ip); } SelectionChanged?.Invoke(); DeviceClicked?.Invoke(n, p); return; }
            var l = HitLink(p);
            if (l != null) LinkClicked?.Invoke(l, p);
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); if (_needFit) Fit(); InvalidateVisual(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Space) _space = true;
            if (_doc != null && Selected.Count > 0 && e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                double s = _doc.Snap ? _doc.GridStep : 5, dx = e.Key == Key.Left ? -s : e.Key == Key.Right ? s : 0, dy = e.Key == Key.Up ? -s : e.Key == Key.Down ? s : 0;
                foreach (var n in SelectedNodes) NetMap.Move(_doc, n, n.X + dx, n.Y + dy);
                LayoutChanged?.Invoke(); InvalidateVisual(); e.Handled = true;
            }
            if (e.Key == Key.Escape && LinkMode) { CancelLink(); e.Handled = true; return; }
            if (e.Key == Key.Escape) { Selected.Clear(); SelectionChanged?.Invoke(); InvalidateVisual(); }
            if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control) && _doc != null) { foreach (var n in _doc.Nodes) Selected.Add(n.Ip); SelectionChanged?.Invoke(); InvalidateVisual(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e) { if (e.Key == Key.Space) _space = false; base.OnKeyUp(e); }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e); Focus();
            var pt = e.GetCurrentPoint(this); var p = pt.Position; _down = _last = p; _moved = false;
            if (_doc == null) return;
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            if (pt.Properties.IsRightButtonPressed || pt.Properties.IsMiddleButtonPressed) { _panning = true; e.Pointer.Capture(this); return; }
            var n = HitNode(p);
            _linkDown = null;
            if (LinkMode)
            {
                if (n != null) PickNode(n); else if (LinkSource == null) { _band = false; }
                InvalidateVisual(); return;
            }
            if (n != null)
            {
                if (n.IsNew) { n.IsNew = false; NewConfirmed?.Invoke(n); } // alpha14.2: clic = dispositivo nuovo confermato
                if (ctrl) { if (!Selected.Remove(n.Ip)) Selected.Add(n.Ip); }
                else if (!Selected.Contains(n.Ip)) { Selected.Clear(); Selected.Add(n.Ip); }
                _dragNode = n; _start = _doc.Nodes.Where(x => Selected.Contains(x.Ip)).ToDictionary(x => x.Ip, x => (x.X, x.Y));
                SelectionChanged?.Invoke();
            }
            else if ((_linkDown = HitLink(p)) != null) { /* clic sul collegamento: niente rettangolo di selezione */ }
            else if (_space) _panning = true;
            else { if (!ctrl) Selected.Clear(); _band = true; SelectionChanged?.Invoke(); }
            e.Pointer.Capture(this); InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var p = e.GetPosition(this); _cursor = p;
            if (_doc == null) return;
            if (LinkMode) { _hover = HitNode(p); InvalidateVisual(); return; }
            if (Math.Abs(p.X - _down.X) + Math.Abs(p.Y - _down.Y) > 3) _moved = true;
            if (_panning) { PanX += p.X - _last.X; PanY += p.Y - _last.Y; _last = p; InvalidateVisual(); return; }
            if (_dragNode != null && _moved)
            {
                double dx = (p.X - _down.X) / Zoom, dy = (p.Y - _down.Y) / Zoom;
                foreach (var n in _doc.Nodes.Where(x => _start.ContainsKey(x.Ip))) NetMap.Move(_doc, n, _start[n.Ip].x + dx, _start[n.Ip].y + dy);
                InvalidateVisual(); return;
            }
            if (_band) { InvalidateVisual(); return; }
            var h = HitNode(p);
            var hl = h == null ? HitLink(p) : null;
            if (h != _hover || hl != _hoverLink)
            {
                _hover = h; _hoverLink = hl;
                Cursor = new Cursor(h != null ? (h.Locked ? StandardCursorType.No : StandardCursorType.SizeAll) : hl != null ? StandardCursorType.Hand : StandardCursorType.Arrow);
            }
            if (h != null || hl != null || _hover != null || _hoverLink != null) InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            var p = e.GetPosition(this);
            if (LinkMode) { base.OnPointerReleased(e); return; }
            if (_band && _doc != null)
            {
                var (x1, y1) = ToWorld(_down); var (x2, y2) = ToWorld(p);
                double l = Math.Min(x1, x2), r = Math.Max(x1, x2), t = Math.Min(y1, y2), b = Math.Max(y1, y2);
                if (_moved) foreach (var n in _doc.Nodes.Where(n => n.X >= l && n.X <= r && n.Y >= t && n.Y <= b)) Selected.Add(n.Ip);
                SelectionChanged?.Invoke();
            }
            if (_dragNode != null && _moved) { Net.NetMap.Separate(_doc!, _dragNode); LayoutChanged?.Invoke(); } // alpha14.2: mai sovrapposti
            if (!_moved && _doc != null && e.InitialPressMouseButton == MouseButton.Left)
            {
                var n = HitNode(p) ?? _dragNode;
                if (n != null) DeviceClicked?.Invoke(n, p);
                else
                {
                    var l = HitLink(p) ?? _linkDown;
                    if (l != null) LinkClicked?.Invoke(l, p);
                }
            }
            _band = _panning = false; _dragNode = null; _linkDown = null; e.Pointer.Capture(null); InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (_hover != null) { _hover = null; InvalidateVisual(); } }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            ZoomBy(e.Delta.Y > 0 ? 1.15 : 1 / 1.15, e.GetPosition(this)); e.Handled = true;
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            double w = Bounds.Width, h = Bounds.Height; if (w < 2 || h < 2) return;
            Scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            int pw = Math.Max(1, (int)Math.Ceiling(w * Scaling)), ph = Math.Max(1, (int)Math.Ceiling(h * Scaling));
            if (_wb == null || _wb.PixelSize.Width != pw || _wb.PixelSize.Height != ph) { _wb?.Dispose(); _wb = new WriteableBitmap(new PixelSize(pw, ph), new Vector(96 * Scaling, 96 * Scaling), PixelFormat.Bgra8888, AlphaFormat.Premul); }
            using (var fb = _wb.Lock())
            {
                var info = new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var surf = SKSurface.Create(info, fb.Address, fb.RowBytes);
                if (surf != null) { surf.Canvas.Scale((float)Scaling); Draw(surf.Canvas, w, h); surf.Canvas.Flush(); }
            }
            context.DrawImage(_wb, new Rect(0, 0, pw, ph), new Rect(0, 0, w, h));
            Renders++; PixelW = pw;
        }

        /// <summary>Disegno dello schermo (anche per i test): sfondo, griglia di aggancio, scena, rettangolo di selezione, suggerimento.</summary>
        public void Draw(SKCanvas cv, double w, double h)
        {
            var t = MapTheme.Dark; var c = new SkiaMapCanvas(cv);
            c.Rect(0, 0, w, h, 0, null, 0, t.Bg);
            if (_doc == null) { c.Text("Nessuna mappa: «Rileva rete» oppure «Dati di esempio».", w / 2, h / 2, 14, t.Dim, false, 0); return; }
            double step = _doc.GridStep * Zoom;
            if (_doc.Snap && step >= 8)
            {
                double gx = PanX % step, gy = PanY % step; using var gp = new SKPaint { Color = SkiaMapCanvas.Col(t.Grid), StrokeWidth = 1 };
                for (double x = gx; x < w; x += step) cv.DrawLine((float)x, 0, (float)x, (float)h, gp);
                for (double y = gy; y < h; y += step) cv.DrawLine(0, (float)y, (float)w, (float)y, gp);
            }
            c.Push(Zoom, PanX, PanY); NetMapDraw.Scene(c, _doc, t, Selected, _hover?.Ip ?? 0, null, Phase); c.Pop();
            if (LinkMode)
            {
                var msg = LinkSource == null ? "Modalità collega: clicca il primo dispositivo, poi quello di destinazione · Esc annulla"
                    : _linkUpstream ? $"Clicca il nuovo apparato a monte di {NetMap.Short(LinkSource)} · Esc annulla"
                    : $"Clicca il dispositivo da collegare a {NetMap.Short(LinkSource)} · Esc annulla";
                double mw = c.Measure(msg, 13, true) + 24;
                c.Rect(Math.Max(6, (w - mw) / 2), 8, Math.Min(mw, w - 12), 28, 6, t.Ip, 1.4, "#0B140EF2");
                c.Text(NetMapDraw.Ellipsize(c, msg, 13, true, w - 36), w / 2, 27, 13, t.Ip, true, 0);
                if (LinkSource != null)
                {
                    var sp = ToScreen(LinkSource.X, LinkSource.Y);
                    c.Stroke(new List<(double x, double y)> { (sp.X, sp.Y), (_cursor.X, _cursor.Y) }, t.Ip, 2, true);
                    var hb = NetMap.Box(LinkSource, _doc.View); var a = ToScreen(hb.l, hb.t); var b = ToScreen(hb.r, hb.b);
                    c.Rect(a.X, a.Y, b.X - a.X, b.Y - a.Y, 6, t.Ip, 2.4, null, true);
                }
            }
            if (_band) { double l = Math.Min(_down.X, _cursor.X), tp = Math.Min(_down.Y, _cursor.Y); c.Rect(l, tp, Math.Abs(_cursor.X - _down.X), Math.Abs(_cursor.Y - _down.Y), 0, t.Sel, 1, "#FFFFFF14", true); }
            if (_hover != null && _dragNode == null && !_band && !_panning)
            {
                var lines = NetMap.Tooltip(_hover).Split('\n'); double fs = 14, lh = 19, tw = lines.Max(s => c.Measure(s, fs, false)) + 20, th = lines.Length * lh + 12;
                var hb = NetMap.Box(_hover, _doc.View); var at = ToScreen(hb.r + 8, hb.t);
                double x = Math.Min(at.X, w - tw - 6), y = Math.Clamp(at.Y, 6, Math.Max(6, h - th - 6)); if (x < 6) x = 6;
                c.Rect(x, y, tw, th, 6, NetMapDraw.StateColor(t, _hover.State), 1.2, "#0B140EF2");
                for (int i = 0; i < lines.Length; i++) c.Text(lines[i], x + 10, y + 6 + (i + 1) * lh - 4, fs, i == 0 ? t.Ip : t.Text, i == 0);
            }
            c.Text(NetMapDraw.Ellipsize(c, $"zoom {Zoom * 100:0}% · rotella = zoom · tasto destro o Spazio+trascina = sposta · Ctrl+clic / rettangolo = selezione multipla", 12.5, false, w - 16), 8, h - 8, 12.5, t.Dim, false);
        }

        internal string? HoverForTest(Point p) { _hover = HitNode(p); InvalidateVisual(); return _hover == null ? null : NetMap.Tooltip(_hover); }
    }
}
