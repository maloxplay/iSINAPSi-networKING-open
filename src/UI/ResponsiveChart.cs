// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Grafico SkiaSharp che si adatta alla larghezza disponibile (alpha12): misura = larghezza del contenitore, altezza
    /// calcolata dalla larghezza (entro min/max), ridisegno a ogni cambio di dimensione con la scala dello schermo
    /// (DPI 100-200%), quindi nessun taglio orizzontale e testo sempre nitido.
    /// </summary>
    internal sealed class ResponsiveChart : Control
    {
        private Func<int, int, float, byte[]>? _render;
        private Bitmap? _bmp;
        private bool _pending, _dirty;
        public double MinChartHeight { get; set; } = 200;
        public double MaxChartHeight { get; set; } = 320;
        public double HeightRatio { get; set; } = 0.26;
        public double FallbackWidth { get; set; } = 1000;
        /// <summary>Larghezza massima (il tachimetro non cresce oltre il disegno originale).</summary>
        public double MaxChartWidth { get; set; } = double.PositiveInfinity;
        /// <summary>Disegno a dimensione fissa riscalato in proporzione (tachimetri): testo e lancetta si riducono insieme.</summary>
        public Size? Design { get; set; }
        /// <summary>Dimensioni (in punti) e scala dell'ultimo disegno: per test e diagnosi.</summary>
        public int RenderedWidth { get; private set; }
        public int RenderedHeight { get; private set; }
        public float RenderedScale { get; private set; }
        public int Renders { get; private set; }
        public Bitmap? Source => _bmp;
        /// <summary>PNG dell'ultimo disegno (test e diagnosi).</summary>
        public byte[]? LastPng { get; private set; }

        public void SetRenderer(Func<int, int, float, byte[]> render) { _render = render; RenderedWidth = 0; Schedule(); }
        /// <summary>Il contenuto è cambiato (stesso renderer, dati nuovi): ridisegna subito anche a dimensione invariata.
        /// alpha14.1: senza questo i grafici live dello speed test restavano sul primo disegno vuoto.</summary>
        public void Refresh() { _dirty = true; RenderNow(); }
        /// <summary>Contenuto da ridisegnare in attesa di una dimensione valida (per test e diagnosi).</summary>
        public bool Dirty => _dirty;

        public double HeightFor(double w) => Design is Size d ? Math.Round(d.Height * w / d.Width) : Math.Round(Math.Clamp(w * HeightRatio, MinChartHeight, MaxChartHeight));

        protected override Size MeasureOverride(Size available)
        {
            var w = double.IsInfinity(available.Width) || available.Width <= 0 ? Math.Min(FallbackWidth, MaxChartWidth) : Math.Min(available.Width, MaxChartWidth);
            if (Design is Size d) w = Math.Min(w, d.Width * 1.0);
            return new Size(w, HeightFor(w));
        }

        protected override Size ArrangeOverride(Size finalSize) { Schedule(); return finalSize; }

        private void Schedule()
        {
            if (_pending) return; _pending = true;
            Dispatcher.UIThread.Post(() => { _pending = false; RenderNow(); }, DispatcherPriority.Render);
        }

        /// <summary>Ridisegna subito alla dimensione attuale (se è cambiata o se il contenuto è nuovo).</summary>
        public void RenderNow()
        {
            if (_render == null) return;
            double bw = Math.Min(Bounds.Width > 1 ? Bounds.Width : Math.Min(FallbackWidth, MaxChartWidth), MaxChartWidth);
            if (Design is Size dd) bw = Math.Min(bw, dd.Width);
            int w = (int)Math.Floor(bw), h = (int)Math.Floor(HeightFor(w));
            float scale = (float)Math.Clamp(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0, 1.0, 4.0);
            if (!_dirty && w == RenderedWidth && h == RenderedHeight && Math.Abs(scale - RenderedScale) < 0.01 && _bmp != null) return;
            if (w < 120 || h < 40) return;   // alpha16.9: i pannelli vuoti dei grafici sono alti 64 px
            try
            {
                var png = Design is Size ds ? _render((int)ds.Width, (int)ds.Height, (float)(scale * w / ds.Width)) : _render(w, h, scale);
                using var ms = new MemoryStream(png);
                var old = _bmp; _bmp = new Bitmap(ms); old?.Dispose(); LastPng = png;
                RenderedWidth = w; RenderedHeight = h; RenderedScale = scale; Renders++; _dirty = false;
                InvalidateVisual();
            }
            catch (Exception ex) { Diag.Write("Grafico " + Name, ex); }
        }

        public override void Render(DrawingContext context)
        {
            if (_bmp == null) return;
            context.DrawImage(_bmp, new Rect(_bmp.Size), new Rect(0, 0, RenderedWidth, RenderedHeight));
        }
    }
}
