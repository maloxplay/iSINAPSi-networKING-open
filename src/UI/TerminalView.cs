// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Controllo terminale (Avalonia): disegna un VtScreen con un carattere monospazio, invia tasti e incollature, selezione con copia
    /// automatica (come PuTTY), tasto destro = incolla (conferma se più righe), rotellina o Maiusc+PagSu/PagGiù = storico.
    /// I byte ricevuti arrivano da qualsiasi thread in una coda e vengono decodificati sul thread dell'interfaccia da un timer.
    /// </summary>
    internal sealed class TerminalView : Control
    {
        public VtScreen Screen { get; } = new VtScreen(80, 24);
        public event Action<byte[]>? Input;
        public event Action<int, int>? Resized;
        public event Action<string>? TextReceived;
        public string NewLine { get; set; } = "\r";
        public bool LocalEcho { get; set; }
        public Encoding Encoding { get => _enc; set { _enc = value; _dec = value.GetDecoder(); } }

        private Encoding _enc = new UTF8Encoding(false);
        private Decoder _dec = new UTF8Encoding(false).GetDecoder();
        private readonly ConcurrentQueue<byte[]> _queue = new ConcurrentQueue<byte[]>();
        private readonly DispatcherTimer _timer;
        private long _drawnVersion = -1;
        private int _scroll;
        private double _cw = 8, _ch = 16;
        private readonly Typeface _face, _faceBold;
        private const double FontSize = 13.5 + Ui.FontBoost;
        private (int col, int row)? _selStart, _selEnd;
        private bool _blinkOn = true; private int _blinkTick;
        private static readonly IBrush BgBrush = new SolidColorBrush(Ui.CTermBg), FgBrush = new SolidColorBrush(Ui.CTermFg);

        private static readonly Color[] Palette16 =
        {
            Color.FromRgb(0x1E,0x1E,0x1E), Color.FromRgb(0xE0,0x5A,0x5A), Color.FromRgb(0x8B,0xD4,0x50), Color.FromRgb(0xE5,0xC0,0x5B),
            Color.FromRgb(0x5A,0x9B,0xE6), Color.FromRgb(0xB3,0x7C,0xF0), Color.FromRgb(0x4F,0xC6,0xD0), Color.FromRgb(0xD0,0xD6,0xE0),
            Color.FromRgb(0x6B,0x72,0x80), Color.FromRgb(0xFF,0x7B,0x7B), Color.FromRgb(0xB0,0xFF,0x00), Color.FromRgb(0xFF,0xE0,0x82),
            Color.FromRgb(0x82,0xB8,0xFF), Color.FromRgb(0xD0,0xA8,0xFF), Color.FromRgb(0x7F,0xE8,0xF0), Color.FromRgb(0xFF,0xFF,0xFF),
        };

        public TerminalView()
        {
            Focusable = true;
            ClipToBounds = true;
            Cursor = new Cursor(StandardCursorType.Ibeam);
            _face = new Typeface(Ui.Mono);
            _faceBold = new Typeface(Ui.Mono, FontStyle.Normal, FontWeight.Bold);
            var ft = Text(new string('W', 100), _face, FgBrush);
            _cw = Math.Max(1, ft.Width / 100.0); _ch = Math.Max(1, Math.Ceiling(ft.Height));
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(25), DispatcherPriority.Background, (s, e) => Pump());
            _timer.Start();
            Screen.Reply += r => Input?.Invoke(_enc.GetBytes(r));
        }

        private static FormattedText Text(string s, Typeface f, IBrush b) => new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, f, FontSize, b);

        /// <summary>Thread-safe: accoda i byte ricevuti.</summary>
        public void Enqueue(byte[] data, int count)
        {
            var copy = new byte[count];
            Buffer.BlockCopy(data, 0, copy, 0, count);
            _queue.Enqueue(copy);
        }

        public void WriteLocal(string text) { Screen.Feed(text); InvalidateVisual(); }

        private void Pump()
        {
            var sb = new StringBuilder();
            while (_queue.TryDequeue(out var b))
            {
                var chars = new char[_dec.GetCharCount(b, 0, b.Length)];
                _dec.GetChars(b, 0, b.Length, chars, 0);
                sb.Append(chars);
                if (sb.Length > 200000) break;
            }
            if (sb.Length > 0)
            {
                var text = sb.ToString();
                Screen.Feed(text);
                TextReceived?.Invoke(text);
                _scroll = 0;
            }
            if (++_blinkTick >= 20) { _blinkTick = 0; _blinkOn = !_blinkOn; if (IsFocused) InvalidateVisual(); }
            if (Screen.Version != _drawnVersion) InvalidateVisual();
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            var cols = Math.Max(20, (int)((Bounds.Width - 4) / _cw));
            var rows = Math.Max(5, (int)((Bounds.Height - 4) / _ch));
            if (cols != Screen.Cols || rows != Screen.Rows) { Screen.Resize(cols, rows); Resized?.Invoke(cols, rows); }
            InvalidateVisual();
        }

        private static Color ColorOf(short idx, Color def)
        {
            if (idx < 0) return def;
            if (idx < 16) return Palette16[idx];
            if (idx < 232)
            {
                var i = idx - 16; int r = i / 36, g = (i / 6) % 6, b = i % 6;
                static byte lv(int x) => (byte)(x == 0 ? 0 : 55 + x * 40);
                return Color.FromRgb(lv(r), lv(g), lv(b));
            }
            var gray = (byte)(8 + (idx - 232) * 10);
            return Color.FromRgb(gray, gray, gray);
        }

        private Cell[] RowAt(int visibleRow)
        {
            var sbCount = Screen.Scrollback.Count;
            var abs = sbCount - _scroll + visibleRow;
            if (abs < sbCount) return abs >= 0 ? Screen.Scrollback[abs] : Array.Empty<Cell>();
            return Screen.GetLine(abs - sbCount);
        }

        private bool Selected(int col, int absRow)
        {
            if (_selStart == null || _selEnd == null) return false;
            var a = _selStart.Value; var b = _selEnd.Value;
            if (b.row < a.row || (b.row == a.row && b.col < a.col)) (a, b) = (b, a);
            if (absRow < a.row || absRow > b.row) return false;
            if (absRow == a.row && col < a.col) return false;
            if (absRow == b.row && col > b.col) return false;
            return true;
        }

        public override void Render(DrawingContext ctx)
        {
            _drawnVersion = Screen.Version;
            ctx.FillRectangle(BgBrush, new Rect(Bounds.Size));
            for (var r = 0; r < Screen.Rows; r++)
            {
                var line = RowAt(r);
                var absRow = Screen.Scrollback.Count - _scroll + r;
                var y = 2 + r * _ch;
                var x = 0;
                while (x < line.Length && x < Screen.Cols)
                {
                    var c0 = line[x]; var sel0 = Selected(x, absRow);
                    var start = x;
                    var sb = new StringBuilder();
                    while (x < line.Length && x < Screen.Cols && line[x].Fg == c0.Fg && line[x].Bg == c0.Bg && line[x].Attr == c0.Attr && Selected(x, absRow) == sel0)
                    { sb.Append(line[x].Ch == '\0' ? ' ' : line[x].Ch); x++; }
                    var fgIdx = c0.Fg >= 0 && c0.Fg < 8 && c0.Attr.HasFlag(CellAttr.Bold) ? (short)(c0.Fg + 8) : c0.Fg;
                    var fg = ColorOf(fgIdx, Ui.CTermFg); var bg = ColorOf(c0.Bg, Ui.CTermBg);
                    if (c0.Attr.HasFlag(CellAttr.Inverse)) (fg, bg) = (bg, fg);
                    if (sel0) { bg = Ui.CPurple; fg = Colors.White; }
                    if (c0.Attr.HasFlag(CellAttr.Dim)) fg = Color.FromRgb((byte)((fg.R + bg.R) / 2), (byte)((fg.G + bg.G) / 2), (byte)((fg.B + bg.B) / 2));
                    var rect = new Rect(2 + start * _cw, y, (x - start) * _cw, _ch);
                    if (bg != Ui.CTermBg) ctx.FillRectangle(new SolidColorBrush(bg), rect);
                    var s = sb.ToString();
                    if (s.Trim().Length > 0)
                    {
                        var ft = Text(s, c0.Attr.HasFlag(CellAttr.Bold) ? _faceBold : _face, new SolidColorBrush(fg));
                        if (c0.Attr.HasFlag(CellAttr.Underline)) ft.SetTextDecorations(TextDecorations.Underline);
                        ctx.DrawText(ft, rect.TopLeft);
                    }
                }
            }
            if (Screen.CursorVisible && _scroll == 0)
            {
                var cr = new Rect(2 + Screen.CursorX * _cw, 2 + Screen.CursorY * _ch, _cw, _ch);
                if (IsFocused) { if (_blinkOn) ctx.FillRectangle(new SolidColorBrush(Ui.CLime, 0.65), cr); }
                else ctx.DrawRectangle(new Pen(Ui.Lime, 1), cr.Deflate(0.5));
            }
            if (_scroll > 0)
            {
                var ft = Text($" storico: -{_scroll} righe ", _face, Brushes.White);
                var rr = new Rect(Bounds.Width - ft.Width - 12, 4, ft.Width + 4, ft.Height + 2);
                ctx.FillRectangle(Ui.Purple, rr);
                ctx.DrawText(ft, rr.TopLeft + new Point(2, 1));
            }
        }

        // ---------- tastiera ----------
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            string? seq = null;
            if (ctrl && shift && e.Key == Key.C) { _ = CopySelection(); e.Handled = true; return; }
            if ((ctrl && shift && e.Key == Key.V) || (shift && e.Key == Key.Insert)) { _ = Paste(); e.Handled = true; return; }
            if (shift && e.Key == Key.PageUp) { ScrollBy(Screen.Rows / 2); e.Handled = true; return; }
            if (shift && e.Key == Key.PageDown) { ScrollBy(-Screen.Rows / 2); e.Handled = true; return; }
            switch (e.Key)
            {
                case Key.Enter: seq = NewLine; break;
                case Key.Tab: seq = "\t"; break;
                case Key.Escape: seq = "\x1b"; break;
                case Key.Back: seq = ctrl ? "\b" : "\x7f"; break;
                case Key.Up: case Key.Down: case Key.Left: case Key.Right: case Key.Home: case Key.End: case Key.Insert: case Key.Delete:
                case Key.F1: case Key.F2: case Key.F3: case Key.F4: case Key.F5: case Key.F6: case Key.F7: case Key.F8: case Key.F9: case Key.F10: case Key.F11: case Key.F12:
                    seq = Screen.KeySequence(e.Key.ToString()); break;
                case Key.PageUp: seq = Screen.KeySequence("PageUp"); break;
                case Key.PageDown: seq = Screen.KeySequence("PageDown"); break;
            }
            if (seq == null && ctrl && !alt)
            {
                if (e.Key >= Key.A && e.Key <= Key.Z) seq = ((char)(e.Key - Key.A + 1)).ToString(); // Ctrl+C = 0x03, Ctrl+Z = 0x1A, Ctrl+^ ecc.
                else if (e.Key == Key.Space || e.Key == Key.D2) seq = "\0";
                else if (e.Key == Key.OemOpenBrackets) seq = "\x1b";
                else if (e.Key == Key.Oem6 /* ] */) seq = "\x1d";
                else if (e.Key == Key.D6) seq = "\x1e"; // Ctrl+^ (Ctrl+Shift+6, sequenza di escape Cisco)
            }
            if (seq != null) { Send(seq); e.Handled = true; }
        }

        protected override void OnTextInput(TextInputEventArgs e)
        {
            base.OnTextInput(e);
            if (string.IsNullOrEmpty(e.Text)) return;
            Send(e.Text);
            e.Handled = true;
        }

        public void Send(string s)
        {
            if (_scroll != 0) { _scroll = 0; InvalidateVisual(); }
            if (LocalEcho) Screen.Feed(s.Replace("\r", "\r\n"));
            Input?.Invoke(_enc.GetBytes(s));
        }

        public async Task Paste()
        {
            var cb = TopLevel.GetTopLevel(this)?.Clipboard;
            if (cb == null) return;
            var t = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(cb);
            if (string.IsNullOrEmpty(t)) return;
            t = t.Replace("\r\n", "\n");
            var lines = t.Split('\n').Length;
            if (lines > 1 && await Dialogs.Show(Ui.Owner(this), $"Incollare {lines} righe nel terminale?\n\nOgni riga viene inviata all'apparato come un comando.", Brand.Name, yesNo: true) != DlgResult.Yes) return;
            Send(t.Replace("\n", NewLine));
        }

        // ---------- mouse ----------
        private (int, int) CellAt(Point p)
        {
            var col = Math.Max(0, Math.Min(Screen.Cols - 1, (int)((p.X - 2) / _cw)));
            var row = Math.Max(0, Math.Min(Screen.Rows - 1, (int)((p.Y - 2) / _ch)));
            return (col, Screen.Scrollback.Count - _scroll + row);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            Focus();
            var pt = e.GetCurrentPoint(this);
            if (pt.Properties.IsLeftButtonPressed) { _selStart = _selEnd = CellAt(pt.Position); InvalidateVisual(); }
            else if (pt.Properties.IsRightButtonPressed) _ = Paste();
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            var pt = e.GetCurrentPoint(this);
            if (pt.Properties.IsLeftButtonPressed && _selStart != null) { _selEnd = CellAt(pt.Position); InvalidateVisual(); }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_selStart != null && _selEnd != null)
            {
                if (_selStart == _selEnd) { _selStart = _selEnd = null; InvalidateVisual(); }
                else _ = CopySelection();
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { base.OnPointerWheelChanged(e); ScrollBy(e.Delta.Y > 0 ? 3 : -3); e.Handled = true; }

        private void ScrollBy(int n) { _scroll = Math.Max(0, Math.Min(Screen.Scrollback.Count, _scroll + n)); InvalidateVisual(); }

        public string SelectionText()
        {
            if (_selStart == null || _selEnd == null) return "";
            var a = _selStart.Value; var b = _selEnd.Value;
            if (b.row < a.row || (b.row == a.row && b.col < a.col)) (a, b) = (b, a);
            var sb = new StringBuilder();
            var sbCount = Screen.Scrollback.Count;
            for (var row = a.row; row <= b.row; row++)
            {
                var line = row < sbCount ? Screen.Scrollback[row] : row - sbCount < Screen.Rows ? Screen.GetLine(row - sbCount) : Array.Empty<Cell>();
                var from = row == a.row ? a.col : 0; var to = row == b.row ? b.col : line.Length - 1;
                var part = new StringBuilder();
                for (var x = from; x <= to && x < line.Length; x++) part.Append(line[x].Ch == '\0' ? ' ' : line[x].Ch);
                sb.Append(part.ToString().TrimEnd());
                if (row < b.row) sb.Append(Environment.NewLine);
            }
            return sb.ToString();
        }

        public async Task CopySelection() { var t = SelectionText(); if (t.Length > 0) await SetClipboard(this, t); }

        public static async Task SetClipboard(Control c, string text)
        {
            var cb = TopLevel.GetTopLevel(c)?.Clipboard;
            if (cb != null) try { await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(cb, text); } catch { }
        }

        public string AllText()
        {
            var sb = new StringBuilder();
            foreach (var l in Screen.Scrollback) sb.Append(VtScreen.LineText(l)).Append(Environment.NewLine);
            sb.Append(Screen.ScreenText().Replace("\n", Environment.NewLine));
            return sb.ToString();
        }

        protected override void OnGotFocus(FocusChangedEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
        protected override void OnLostFocus(FocusChangedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); }
        public void Stop() => _timer.Stop();
    }
}
