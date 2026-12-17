// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ISinapsiNetworking.UI
{
    /// <summary>Grafico RTT a barre del ping continuo: verde = risposta, rosso = perso. Ultimi N campioni.</summary>
    internal sealed class PingGraph : Control
    {
        private readonly List<long> _samples = new List<long>(); // -1 = perso
        public int Capacity { get; set; } = 300;
        private static readonly IPen Grid = new Pen(new SolidColorBrush(Color.Parse("#1E293B")), 1);
        private static readonly IBrush Lost = new SolidColorBrush(Color.Parse("#F87171"));
        private static readonly Typeface Face = new Typeface("Inter, Segoe UI, DejaVu Sans");

        public void Add(long rtt) { _samples.Add(rtt); if (_samples.Count > Capacity) _samples.RemoveAt(0); InvalidateVisual(); }
        public void Clear() { _samples.Clear(); InvalidateVisual(); }

        public override void Render(DrawingContext dc)
        {
            var w = Bounds.Width; var h = Bounds.Height;
            dc.FillRectangle(Ui.BgInput, new Rect(0, 0, w, h));
            var ok = _samples.Where(s => s >= 0).ToList();
            double max = Math.Max(10, ok.Count > 0 ? ok.Max() * 1.2 : 10);
            for (int i = 1; i <= 4; i++)
            {
                var y = h - h * i / 4.0;
                dc.DrawLine(Grid, new Point(0, y), new Point(w, y));
                var t = new FormattedText($"{max * i / 4:0} ms", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, 10, Ui.TextDim);
                dc.DrawText(t, new Point(4, y + 1));
            }
            if (_samples.Count == 0) return;
            double bw = w / Capacity;
            for (int i = 0; i < _samples.Count; i++)
            {
                var x = w - (_samples.Count - i) * bw;
                var s = _samples[i];
                if (s < 0) dc.FillRectangle(Lost, new Rect(x, 0, Math.Max(1, bw - 0.5), h));
                else { var bh = Math.Max(1, h * s / max); dc.FillRectangle(Ui.Lime, new Rect(x, h - bh, Math.Max(1, bw - 0.5), bh)); }
            }
        }
    }
}
