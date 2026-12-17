// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Text;

namespace ISinapsiNetworking.Core
{
    [Flags]
    public enum CellAttr : byte { None = 0, Bold = 1, Underline = 2, Inverse = 4, Dim = 8 }

    public struct Cell
    {
        public char Ch;
        /// <summary>Colore 0-255 (tavolozza xterm) oppure -1 = predefinito.</summary>
        public short Fg, Bg;
        public CellAttr Attr;
        public static Cell Blank(short fg = -1, short bg = -1) => new Cell { Ch = ' ', Fg = fg, Bg = bg };
    }

    /// <summary>
    /// Emulatore di terminale VT100/VT220/xterm (sottoinsieme usato da IOS, RouterOS, Junos, Linux, VRP, FortiOS):
    /// controlli C0, ESC 7/8/D/E/M/c, CSI A-H, J, K, L, M, P, @, X, d, G, f, m (SGR 16/256 colori), r, s/u, n (DSR), c (DA),
    /// modalità private ?1 (tasti cursore applicativi), ?7 (a capo automatico), ?25 (cursore), ?47/?1047/?1049 (schermo alternativo), OSC 0/2 (titolo).
    /// Riferimenti: ECMA-48, documentazione DEC VT100/VT220, "XTerm Control Sequences" (invisible-island.net).
    /// Nessuna dipendenza dall'interfaccia: è testabile anche fuori da Windows.
    /// </summary>
    public sealed class VtScreen
    {
        public int Cols { get; private set; }
        public int Rows { get; private set; }
        public int CursorX { get; private set; }
        public int CursorY { get; private set; }
        public bool CursorVisible { get; private set; } = true;
        public bool ApplicationCursorKeys { get; private set; }
        public bool AutoWrap { get; private set; } = true;
        public bool AltScreenActive => _saveMain != null;
        public string Title { get; private set; } = "";
        public int ScrollbackLimit { get; set; } = 5000;
        public List<Cell[]> Scrollback { get; } = new List<Cell[]>();
        /// <summary>Risposte che il terminale deve inviare all'host (DSR, DA).</summary>
        public event Action<string>? Reply;
        public event Action? Bell;
        public event Action<string>? TitleChanged;
        /// <summary>Incrementato a ogni modifica: il controllo ridisegna solo se cambia.</summary>
        public long Version { get; private set; }

        private Cell[][] _lines;
        private Cell[][]? _saveMain;
        private int _top, _bottom; // regione di scorrimento (inclusiva)
        private bool _wrapPending;
        private short _fg = -1, _bg = -1;
        private CellAttr _attr;
        private int _savedX, _savedY; private short _savedFg = -1, _savedBg = -1; private CellAttr _savedAttr;
        private bool _lineDrawing; // ESC ( 0: caratteri grafici DEC

        private enum St { Ground, Esc, EscInter, Csi, Osc, OscEsc }
        private St _st;
        private readonly StringBuilder _params = new StringBuilder();
        private readonly StringBuilder _osc = new StringBuilder();
        private char _csiPrivate;
        private char _escInter;

        public VtScreen(int cols = 80, int rows = 24)
        {
            Cols = Math.Max(2, cols); Rows = Math.Max(2, rows);
            _lines = NewLines(Rows, Cols);
            _top = 0; _bottom = Rows - 1;
        }

        private Cell[][] NewLines(int rows, int cols)
        {
            var l = new Cell[rows][];
            for (var i = 0; i < rows; i++) l[i] = BlankLine(cols);
            return l;
        }

        private Cell[] BlankLine(int cols)
        {
            var a = new Cell[cols];
            for (var i = 0; i < cols; i++) a[i] = Cell.Blank(-1, _bg);
            return a;
        }

        public Cell[] GetLine(int row) => _lines[row];

        public string GetLineText(int row) => LineText(_lines[row]);
        public static string LineText(Cell[] line)
        {
            var sb = new StringBuilder(line.Length);
            foreach (var c in line) sb.Append(c.Ch == '\0' ? ' ' : c.Ch);
            return sb.ToString().TrimEnd();
        }

        public string ScreenText()
        {
            var sb = new StringBuilder();
            for (var r = 0; r < Rows; r++) sb.Append(GetLineText(r)).Append('\n');
            return sb.ToString();
        }

        public void Resize(int cols, int rows)
        {
            cols = Math.Max(2, cols); rows = Math.Max(2, rows);
            if (cols == Cols && rows == Rows) return;
            var nl = new Cell[rows][];
            // Se le righe calano, le righe in alto finiscono nello storico (come xterm), mantenendo il cursore visibile.
            var shift = Math.Max(0, (CursorY + 1) - rows);
            for (var i = 0; i < shift && !AltScreenActive; i++) PushScrollback(_lines[i]);
            for (var r = 0; r < rows; r++)
            {
                var src = r + shift;
                nl[r] = BlankLine(cols);
                if (src < Rows) Array.Copy(_lines[src], nl[r], Math.Min(cols, Cols));
            }
            _lines = nl;
            Cols = cols; Rows = rows;
            CursorY = Math.Max(0, CursorY - shift);
            CursorX = Math.Min(CursorX, Cols - 1);
            CursorY = Math.Min(CursorY, Rows - 1);
            _top = 0; _bottom = Rows - 1;
            _wrapPending = false;
            if (_saveMain != null) _saveMain = NewLines(Rows, Cols);
            Version++;
        }

        private void PushScrollback(Cell[] line)
        {
            Scrollback.Add(line);
            if (Scrollback.Count > ScrollbackLimit) Scrollback.RemoveRange(0, Scrollback.Count - ScrollbackLimit);
        }

        public void Feed(string text)
        {
            foreach (var ch in text) Process(ch);
            Version++;
        }

        private void Process(char c)
        {
            switch (_st)
            {
                case St.Ground: Ground(c); break;
                case St.Esc: Escape(c); break;
                case St.EscInter:
                    if (_escInter == '(') _lineDrawing = c == '0';
                    else if (_escInter == '#' && c == '8') { for (var r = 0; r < Rows; r++) for (var x = 0; x < Cols; x++) _lines[r][x] = new Cell { Ch = 'E', Fg = -1, Bg = -1 }; }
                    _st = St.Ground; break;
                case St.Csi: Csi(c); break;
                case St.Osc:
                    if (c == '\a') { EndOsc(); _st = St.Ground; }
                    else if (c == '\x1b') _st = St.OscEsc;
                    else if (_osc.Length < 1024) _osc.Append(c);
                    break;
                case St.OscEsc:
                    EndOsc(); _st = St.Ground; if (c != '\\') Process(c);
                    break;
            }
        }

        private void Ground(char c)
        {
            switch (c)
            {
                case '\x1b': _st = St.Esc; return;
                case '\r': CursorX = 0; _wrapPending = false; return;
                case '\n': case '\v': case '\f': LineFeed(); return;
                case '\b': if (CursorX > 0) CursorX--; _wrapPending = false; return;
                case '\t': CursorX = Math.Min(Cols - 1, (CursorX / 8 + 1) * 8); return;
                case '\a': Bell?.Invoke(); return;
                case '\x0e': case '\x0f': case '\0': case '\x7f': return; // SO/SI, NUL e DEL ignorati
            }
            if (c < ' ') return;
            if (c >= '\x80' && c < '\xa0') return; // C1 a 8 bit ignorati
            Put(_lineDrawing ? DecGraphics(c) : c);
        }

        private static char DecGraphics(char c) => c switch
        {
            'j' => '┘', 'k' => '┐', 'l' => '┌', 'm' => '└', 'n' => '┼', 'q' => '─', 't' => '├', 'u' => '┤', 'v' => '┴', 'w' => '┬', 'x' => '│',
            'a' => '▒', '`' => '◆', 'f' => '°', 'g' => '±', 'y' => '≤', 'z' => '≥', '~' => '·', _ => c
        };

        private void Put(char c)
        {
            if (_wrapPending && AutoWrap) { CursorX = 0; LineFeed(); }
            _wrapPending = false;
            _lines[CursorY][CursorX] = new Cell { Ch = c, Fg = _fg, Bg = _bg, Attr = _attr };
            if (CursorX == Cols - 1) _wrapPending = true; else CursorX++;
        }

        private void LineFeed()
        {
            _wrapPending = false;
            if (CursorY == _bottom) ScrollUp(1);
            else if (CursorY < Rows - 1) CursorY++;
        }

        private void ScrollUp(int n)
        {
            for (var k = 0; k < n; k++)
            {
                if (_top == 0 && !AltScreenActive) PushScrollback(_lines[_top]);
                for (var r = _top; r < _bottom; r++) _lines[r] = _lines[r + 1];
                _lines[_bottom] = BlankLine(Cols);
            }
        }

        private void ScrollDown(int n)
        {
            for (var k = 0; k < n; k++)
            {
                for (var r = _bottom; r > _top; r--) _lines[r] = _lines[r - 1];
                _lines[_top] = BlankLine(Cols);
            }
        }

        private void Escape(char c)
        {
            _st = St.Ground;
            switch (c)
            {
                case '[': _params.Clear(); _csiPrivate = '\0'; _st = St.Csi; break;
                case ']': _osc.Clear(); _st = St.Osc; break;
                case '(': case ')': case '*': case '+': case '#': _escInter = c; _st = St.EscInter; break;
                case '7': SaveCursor(); break;
                case '8': RestoreCursor(); break;
                case 'D': LineFeed(); break;
                case 'E': CursorX = 0; LineFeed(); break;
                case 'M': if (CursorY == _top) ScrollDown(1); else if (CursorY > 0) CursorY--; _wrapPending = false; break;
                case 'c': FullReset(); break;
                case '=': case '>': break; // tastierino applicativo/numerico: non usato
            }
        }

        private void FullReset()
        {
            _fg = _bg = -1; _attr = CellAttr.None; _lineDrawing = false;
            _saveMain = null;
            _lines = NewLines(Rows, Cols);
            _top = 0; _bottom = Rows - 1; CursorX = CursorY = 0; _wrapPending = false;
            CursorVisible = true; ApplicationCursorKeys = false; AutoWrap = true;
        }

        private void SaveCursor() { _savedX = CursorX; _savedY = CursorY; _savedFg = _fg; _savedBg = _bg; _savedAttr = _attr; }
        private void RestoreCursor() { CursorX = Math.Min(_savedX, Cols - 1); CursorY = Math.Min(_savedY, Rows - 1); _fg = _savedFg; _bg = _savedBg; _attr = _savedAttr; _wrapPending = false; }

        private void EndOsc()
        {
            var s = _osc.ToString();
            var semi = s.IndexOf(';');
            if (semi > 0 && (s.StartsWith("0;") || s.StartsWith("2;")))
            {
                Title = s.Substring(semi + 1);
                TitleChanged?.Invoke(Title);
            }
        }

        private void Csi(char c)
        {
            if (c >= '0' && c <= '9' || c == ';' || c == ':') { if (_params.Length < 64) _params.Append(c); return; }
            if ((c == '?' || c == '>' || c == '<' || c == '=') && _params.Length == 0) { _csiPrivate = c; return; }
            if (c >= ' ' && c <= '/') return; // byte intermedi (es. "!p", " q"): ignorati
            if (c == '\x1b') { _st = St.Esc; return; } // sequenza interrotta
            if (c < ' ') { Ground(c); return; }    // i controlli C0 valgono anche dentro una CSI
            _st = St.Ground;
            var p = ParseParams();
            int P(int i, int def) => i < p.Count && p[i] > 0 ? p[i] : def;
            int P0(int i) => i < p.Count ? p[i] : 0;

            if (_csiPrivate == '?') { PrivateMode(c, p); return; }
            if (_csiPrivate != '\0') { if (c == 'c' && _csiPrivate == '>') Reply?.Invoke("\x1b[>0;10;0c"); return; }

            switch (c)
            {
                case 'A': CursorY = Math.Max(CursorY >= _top ? _top : 0, CursorY - P(0, 1)); _wrapPending = false; break;
                case 'B': case 'e': CursorY = Math.Min(CursorY <= _bottom ? _bottom : Rows - 1, CursorY + P(0, 1)); _wrapPending = false; break;
                case 'C': case 'a': CursorX = Math.Min(Cols - 1, CursorX + P(0, 1)); _wrapPending = false; break;
                case 'D': CursorX = Math.Max(0, CursorX - P(0, 1)); _wrapPending = false; break;
                case 'E': CursorY = Math.Min(Rows - 1, CursorY + P(0, 1)); CursorX = 0; _wrapPending = false; break;
                case 'F': CursorY = Math.Max(0, CursorY - P(0, 1)); CursorX = 0; _wrapPending = false; break;
                case 'G': case '`': CursorX = Clamp(P(0, 1) - 1, 0, Cols - 1); _wrapPending = false; break;
                case 'd': CursorY = Clamp(P(0, 1) - 1, 0, Rows - 1); _wrapPending = false; break;
                case 'H': case 'f': CursorY = Clamp(P(0, 1) - 1, 0, Rows - 1); CursorX = Clamp(P(1, 1) - 1, 0, Cols - 1); _wrapPending = false; break;
                case 'J': EraseDisplay(P0(0)); break;
                case 'K': EraseLine(P0(0)); break;
                case 'L': if (CursorY >= _top && CursorY <= _bottom) { var t = _top; _top = CursorY; ScrollDown(Math.Min(P(0, 1), _bottom - CursorY + 1)); _top = t; } break;
                case 'M': if (CursorY >= _top && CursorY <= _bottom) { var t = _top; _top = CursorY; ScrollUpNoHistory(Math.Min(P(0, 1), _bottom - CursorY + 1)); _top = t; } break;
                case 'P': DeleteChars(P(0, 1)); break;
                case '@': InsertChars(P(0, 1)); break;
                case 'X': for (var i = 0; i < P(0, 1) && CursorX + i < Cols; i++) _lines[CursorY][CursorX + i] = Cell.Blank(-1, _bg); break;
                case 'S': ScrollUpNoHistory(P(0, 1)); break;
                case 'T': ScrollDown(P(0, 1)); break;
                case 'm': Sgr(p); break;
                case 'r':
                    var top = P(0, 1) - 1; var bot = P(1, Rows) - 1;
                    if (top < bot && bot < Rows) { _top = top; _bottom = bot; CursorX = 0; CursorY = 0; _wrapPending = false; }
                    break;
                case 's': SaveCursor(); break;
                case 'u': RestoreCursor(); break;
                case 'n':
                    if (P0(0) == 6) Reply?.Invoke($"\x1b[{CursorY + 1};{CursorX + 1}R");
                    else if (P0(0) == 5) Reply?.Invoke("\x1b[0n");
                    break;
                case 'c': Reply?.Invoke("\x1b[?1;2c"); break; // VT100 con opzioni avanzate
                case 'h': case 'l': if (P0(0) == 4) { /* modalità inserimento: non supportata */ } break;
                case 'g': break; // tabulazioni: fisse ogni 8 colonne
            }
        }

        private void ScrollUpNoHistory(int n)
        {
            for (var k = 0; k < n; k++)
            {
                for (var r = _top; r < _bottom; r++) _lines[r] = _lines[r + 1];
                _lines[_bottom] = BlankLine(Cols);
            }
        }

        private List<int> ParseParams()
        {
            var res = new List<int>();
            if (_params.Length == 0) return res;
            foreach (var s in _params.ToString().Split(';', ':'))
                res.Add(int.TryParse(s, out var v) ? Math.Min(v, 9999) : 0);
            return res;
        }

        private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;

        private void PrivateMode(char c, List<int> p)
        {
            if (c != 'h' && c != 'l') return;
            var on = c == 'h';
            foreach (var m in p)
                switch (m)
                {
                    case 1: ApplicationCursorKeys = on; break;
                    case 7: AutoWrap = on; break;
                    case 25: CursorVisible = on; break;
                    case 47: case 1047: case 1049:
                        if (on && _saveMain == null)
                        {
                            if (m == 1049) SaveCursor();
                            _saveMain = _lines; _lines = NewLines(Rows, Cols);
                        }
                        else if (!on && _saveMain != null)
                        {
                            _lines = _saveMain; _saveMain = null;
                            if (m == 1049) RestoreCursor();
                        }
                        break;
                }
        }

        private void EraseDisplay(int mode)
        {
            if (mode == 0) { EraseLine(0); for (var r = CursorY + 1; r < Rows; r++) _lines[r] = BlankLine(Cols); }
            else if (mode == 1) { EraseLine(1); for (var r = 0; r < CursorY; r++) _lines[r] = BlankLine(Cols); }
            else if (mode == 2 || mode == 3) { for (var r = 0; r < Rows; r++) _lines[r] = BlankLine(Cols); if (mode == 3) Scrollback.Clear(); }
            _wrapPending = false;
        }

        private void EraseLine(int mode)
        {
            int a = 0, b = Cols - 1;
            if (mode == 0) a = CursorX; else if (mode == 1) b = CursorX;
            for (var x = a; x <= b; x++) _lines[CursorY][x] = Cell.Blank(-1, _bg);
            _wrapPending = false;
        }

        private void DeleteChars(int n)
        {
            var line = _lines[CursorY];
            n = Math.Min(n, Cols - CursorX);
            Array.Copy(line, CursorX + n, line, CursorX, Cols - CursorX - n);
            for (var x = Cols - n; x < Cols; x++) line[x] = Cell.Blank(-1, _bg);
            _wrapPending = false;
        }

        private void InsertChars(int n)
        {
            var line = _lines[CursorY];
            n = Math.Min(n, Cols - CursorX);
            Array.Copy(line, CursorX, line, CursorX + n, Cols - CursorX - n);
            for (var x = CursorX; x < CursorX + n; x++) line[x] = Cell.Blank(-1, _bg);
            _wrapPending = false;
        }

        private void Sgr(List<int> p)
        {
            if (p.Count == 0) { _fg = _bg = -1; _attr = CellAttr.None; return; }
            for (var i = 0; i < p.Count; i++)
            {
                var v = p[i];
                if (v == 0) { _fg = _bg = -1; _attr = CellAttr.None; }
                else if (v == 1) _attr |= CellAttr.Bold;
                else if (v == 2) _attr |= CellAttr.Dim;
                else if (v == 4) _attr |= CellAttr.Underline;
                else if (v == 7) _attr |= CellAttr.Inverse;
                else if (v == 22) _attr &= ~(CellAttr.Bold | CellAttr.Dim);
                else if (v == 24) _attr &= ~CellAttr.Underline;
                else if (v == 27) _attr &= ~CellAttr.Inverse;
                else if (v >= 30 && v <= 37) _fg = (short)(v - 30);
                else if (v == 39) _fg = -1;
                else if (v >= 40 && v <= 47) _bg = (short)(v - 40);
                else if (v == 49) _bg = -1;
                else if (v >= 90 && v <= 97) _fg = (short)(v - 90 + 8);
                else if (v >= 100 && v <= 107) _bg = (short)(v - 100 + 8);
                else if ((v == 38 || v == 48) && i + 1 < p.Count)
                {
                    short col = -1;
                    if (p[i + 1] == 5 && i + 2 < p.Count) { col = (short)Clamp(p[i + 2], 0, 255); i += 2; }
                    else if (p[i + 1] == 2 && i + 4 < p.Count) { col = Nearest256(p[i + 2], p[i + 3], p[i + 4]); i += 4; }
                    else i++;
                    if (v == 38) _fg = col; else _bg = col;
                }
            }
        }

        /// <summary>Colore RGB a 24 bit approssimato al cubo 6x6x6 della tavolozza xterm.</summary>
        public static short Nearest256(int r, int g, int b)
        {
            int q(int x) => x < 48 ? 0 : x < 115 ? 1 : (x - 35) / 40;
            return (short)(16 + 36 * Clamp(q(r), 0, 5) + 6 * Clamp(q(g), 0, 5) + Clamp(q(b), 0, 5));
        }

        /// <summary>Sequenze da inviare per i tasti speciali (xterm). Restituisce null per i tasti normali.</summary>
        public string? KeySequence(string key)
        {
            var app = ApplicationCursorKeys;
            switch (key)
            {
                case "Up": return app ? "\x1bOA" : "\x1b[A";
                case "Down": return app ? "\x1bOB" : "\x1b[B";
                case "Right": return app ? "\x1bOC" : "\x1b[C";
                case "Left": return app ? "\x1bOD" : "\x1b[D";
                case "Home": return app ? "\x1bOH" : "\x1b[H";
                case "End": return app ? "\x1bOF" : "\x1b[F";
                case "Insert": return "\x1b[2~";
                case "Delete": return "\x1b[3~";
                case "PageUp": return "\x1b[5~";
                case "PageDown": return "\x1b[6~";
                case "F1": return "\x1bOP"; case "F2": return "\x1bOQ"; case "F3": return "\x1bOR"; case "F4": return "\x1bOS";
                case "F5": return "\x1b[15~"; case "F6": return "\x1b[17~"; case "F7": return "\x1b[18~"; case "F8": return "\x1b[19~";
                case "F9": return "\x1b[20~"; case "F10": return "\x1b[21~"; case "F11": return "\x1b[23~"; case "F12": return "\x1b[24~";
            }
            return null;
        }
    }
}
