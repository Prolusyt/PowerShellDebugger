#nullable disable
using System;
using System.Collections.Generic;
using System.Text;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Colour state of ANSI "SGR" sequences (ESC [ … m), like a terminal keeps it: it lasts until a reset.
    /// Colours are console colours, as Windows maps them: ESC[31m is DarkRed, ESC[91m is Red, and bold
    /// (ESC[1m, used by $PSStyle.Formatting) makes the 8 basic colours bright (ESC[32;1m is Green).
    /// </summary>
    internal sealed class AnsiStyle
    {
        // ANSI colour numbers 0–15 as console colours
        private static readonly ConsoleColor[] Ansi16 =
        {
            ConsoleColor.Black, ConsoleColor.DarkRed, ConsoleColor.DarkGreen, ConsoleColor.DarkYellow,
            ConsoleColor.DarkBlue, ConsoleColor.DarkMagenta, ConsoleColor.DarkCyan, ConsoleColor.Gray,
            ConsoleColor.DarkGray, ConsoleColor.Red, ConsoleColor.Green, ConsoleColor.Yellow,
            ConsoleColor.Blue, ConsoleColor.Magenta, ConsoleColor.Cyan, ConsoleColor.White,
        };

        // RGB of the console colours (classic palette), for 256-colour and true-colour sequences
        private static readonly int[][] Rgb =
        {
            new[] { 0, 0, 0 }, new[] { 0, 0, 128 }, new[] { 0, 128, 0 }, new[] { 0, 128, 128 },
            new[] { 128, 0, 0 }, new[] { 128, 0, 128 }, new[] { 128, 128, 0 }, new[] { 192, 192, 192 },
            new[] { 128, 128, 128 }, new[] { 0, 0, 255 }, new[] { 0, 255, 0 }, new[] { 0, 255, 255 },
            new[] { 255, 0, 0 }, new[] { 255, 0, 255 }, new[] { 255, 255, 0 }, new[] { 255, 255, 255 },
        };

        private readonly ConsoleColor? _baseFg, _baseBg;
        private ConsoleColor? _fg, _bg;
        private bool _fgBasic; // set by ESC[30–37m: bold makes it bright
        private bool _bold, _inverse;

        /// <summary>The normal output: no colour until a sequence sets one.</summary>
        public AnsiStyle() { }

        /// <summary>Write-Host -ForegroundColor/-BackgroundColor (console colour names or null): the text starts in
        /// these colours, and a reset inside it (ESC[0m) goes back to them.</summary>
        public AnsiStyle(string foreground, string background)
        {
            _baseFg = Parse(foreground);
            _baseBg = Parse(background);
            Reset();
        }

        public void Reset()
        {
            _fg = _baseFg; _bg = _baseBg;
            _fgBasic = _bold = _inverse = false;
        }

        /// <summary>The colours text is shown in now, as console colour names (null = normal).</summary>
        public string Foreground => Name(Effective(out _));
        public string Background { get { Effective(out var bg); return Name(bg); } }

        public bool IsNormal => Foreground == null && Background == null;

        private ConsoleColor? Effective(out ConsoleColor? bg)
        {
            var fg = _fg;
            if (_bold && _fgBasic && fg.HasValue && (int)fg.Value < 8) fg = (ConsoleColor)((int)fg.Value + 8);
            bg = _bg;
            if (!_inverse) return fg;
            // reverse video: the normal colours are Gray on Black
            var swappedBg = fg ?? ConsoleColor.Gray;
            var swappedFg = bg ?? ConsoleColor.Black;
            bg = swappedBg;
            return swappedFg;
        }

        private static string Name(ConsoleColor? c) => c.HasValue ? c.Value.ToString() : null;

        private static ConsoleColor? Parse(string name) =>
            !string.IsNullOrEmpty(name) && Enum.TryParse(name, true, out ConsoleColor c) && Enum.IsDefined(typeof(ConsoleColor), c) ? c : (ConsoleColor?)null;

        /// <summary>Applies the parameters of one SGR sequence (ESC [ params m). "38:5:n" sub-parameters are allowed.</summary>
        public void ApplySgr(string parameters)
        {
            var list = new List<string[]>();
            foreach (var p in parameters.Split(';')) list.Add(p.Split(':'));
            for (int i = 0; i < list.Count; i++)
            {
                var sub = list[i];
                int code = Number(sub[0]);
                if (code == 38 || code == 48)
                {
                    ConsoleColor? color;
                    if (sub.Length > 1) color = ExtendedColor(sub, 1, out _);          // 38:5:n / 38:2::r:g:b
                    else
                    {
                        var rest = new List<string>();
                        for (int j = i + 1; j < list.Count; j++) rest.Add(list[j][0]);
                        color = ExtendedColor(rest.ToArray(), 0, out int used);         // 38;5;n / 38;2;r;g;b
                        i += used;
                    }
                    if (code == 38) { if (color.HasValue) { _fg = color; _fgBasic = false; } }
                    else if (color.HasValue) _bg = color;
                    continue;
                }
                switch (code)
                {
                    case 0: Reset(); break;
                    case 1: _bold = true; break;
                    case 22: _bold = false; break;
                    case 7: _inverse = true; break;
                    case 27: _inverse = false; break;
                    case 39: _fg = _baseFg; _fgBasic = false; break;
                    case 49: _bg = _baseBg; break;
                    default:
                        if (code >= 30 && code <= 37) { _fg = Ansi16[code - 30]; _fgBasic = true; }
                        else if (code >= 90 && code <= 97) { _fg = Ansi16[code - 90 + 8]; _fgBasic = false; }
                        else if (code >= 40 && code <= 47) _bg = Ansi16[code - 40];
                        else if (code >= 100 && code <= 107) _bg = Ansi16[code - 100 + 8];
                        // italic, underline, blink, strike-through …: no colour, ignored
                        break;
                }
            }
        }

        /// <summary>"5;n" (256 colours) or "2;r;g;b" (true colour; an empty colour-space id before r is skipped).</summary>
        private static ConsoleColor? ExtendedColor(string[] p, int start, out int used)
        {
            used = 0;
            if (start >= p.Length) return null;
            int mode = Number(p[start]);
            if (mode == 5)
            {
                used = Math.Min(2, p.Length - start);
                return start + 1 < p.Length ? Color256(Number(p[start + 1])) : (ConsoleColor?)null;
            }
            if (mode == 2)
            {
                int first = start + 1;
                if (p.Length - first >= 4 && start > 0) first++; // 38:2:<colour space>:r:g:b
                used = Math.Min(first + 3, p.Length) - start;
                if (first + 2 >= p.Length) return null;
                return Nearest(Number(p[first]), Number(p[first + 1]), Number(p[first + 2]));
            }
            used = 1;
            return null;
        }

        private static ConsoleColor? Color256(int n)
        {
            if (n < 0 || n > 255) return null;
            if (n < 16) return Ansi16[n];
            if (n >= 232) { int g = 8 + (n - 232) * 10; return Nearest(g, g, g); }
            n -= 16;
            int[] level = { 0, 95, 135, 175, 215, 255 };
            return Nearest(level[n / 36], level[n / 6 % 6], level[n % 6]);
        }

        private static ConsoleColor Nearest(int r, int g, int b)
        {
            int best = 0; long bestDistance = long.MaxValue;
            for (int i = 0; i < Rgb.Length; i++)
            {
                long dr = r - Rgb[i][0], dg = g - Rgb[i][1], db = b - Rgb[i][2];
                long d = dr * dr + dg * dg + db * db;
                if (d < bestDistance) { bestDistance = d; best = i; }
            }
            return (ConsoleColor)best;
        }

        private static int Number(string s)
        {
            int n = 0;
            if (string.IsNullOrEmpty(s)) return 0;
            foreach (char c in s)
            {
                if (c < '0' || c > '9') return -1;
                n = n > 100000 ? n : n * 10 + (c - '0');
            }
            return n;
        }
    }

    /// <summary>
    /// Text written to the host can contain ANSI/VT escape sequences: PowerShell 7 formats table headers, list labels,
    /// file names and $PSStyle strings with them, even with $PSStyle.OutputRendering = 'PlainText' (only the console
    /// host removes them itself), and scripts or native programs can write them. The output panel and the CLI show
    /// them as raw "ESC[32;1m" text, so they are removed here: SGR colours become console colours of the pieces,
    /// everything else (cursor movement, OSC hyperlinks ESC]8;;url ESC\, window titles …) is dropped.
    /// </summary>
    internal static class AnsiText
    {
        public const char Esc = '\x1b';

        /// <summary>A piece of text in one colour (console colour names, null = normal).</summary>
        public sealed class Piece
        {
            public Piece(string text, string foreground, string background) { Text = text; Foreground = foreground; Background = background; }
            public string Text { get; }
            public string Foreground { get; }
            public string Background { get; }
        }

        /// <summary>The text without escape sequences (colours are dropped).</summary>
        public static string Strip(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf(Esc) < 0) return text;
            var sb = new StringBuilder(text.Length);
            foreach (var p in Split(text, new AnsiStyle())) sb.Append(p.Text);
            return sb.ToString();
        }

        /// <summary>
        /// Splits <paramref name="text"/> into pieces of one colour, starting in the colours of <paramref name="style"/>;
        /// colour sequences in the text change the style (it keeps them for the next text, like a terminal).
        /// </summary>
        public static List<Piece> Split(string text, AnsiStyle style)
        {
            var pieces = new List<Piece>();
            if (string.IsNullOrEmpty(text)) return pieces;
            var current = new StringBuilder();
            string fg = style.Foreground, bg = style.Background;

            void Emit()
            {
                if (current.Length > 0) pieces.Add(new Piece(current.ToString(), fg, bg));
                current.Clear();
            }

            int i = 0;
            while (i < text.Length)
            {
                int esc = text.IndexOf(Esc, i);
                if (esc < 0) { current.Append(text, i, text.Length - i); break; }
                current.Append(text, i, esc - i);
                i = Skip(text, esc, out string sgr);
                if (sgr == null) continue;
                style.ApplySgr(sgr);
                if (style.Foreground != fg || style.Background != bg)
                {
                    Emit();
                    fg = style.Foreground; bg = style.Background;
                }
            }
            Emit();
            return pieces;
        }

        /// <summary>
        /// Skips the escape sequence that starts at <paramref name="start"/> (an ESC) and returns the index after it.
        /// <paramref name="sgr"/>: the parameters when it is a colour sequence (ESC [ params m), else null.
        /// </summary>
        private static int Skip(string s, int start, out string sgr)
        {
            sgr = null;
            int i = start + 1;
            if (i >= s.Length) return i;                         // a lone ESC at the end
            char c = s[i];
            if (c == '[')                                        // CSI: parameters 0x30–0x3F, intermediates 0x20–0x2F, final 0x40–0x7E
            {
                int p = ++i;
                while (i < s.Length && s[i] >= 0x30 && s[i] <= 0x3F) i++;
                int pEnd = i;
                while (i < s.Length && s[i] >= 0x20 && s[i] <= 0x2F) i++;
                if (i >= s.Length) return i;                     // cut off: drop what there is
                char final = s[i];
                if (final < 0x40 || final > 0x7E) return i;      // malformed: drop the introducer, keep the rest
                if (final == 'm' && pEnd == i && IsSgrParameters(s, p, pEnd)) sgr = s.Substring(p, pEnd - p);
                return i + 1;
            }
            if (c == ']' || c == 'P' || c == 'X' || c == '^' || c == '_')
            {
                // OSC (hyperlinks, window title), DCS, SOS, PM, APC: a string up to BEL or ST (ESC \)
                for (i++; i < s.Length; i++)
                {
                    if (s[i] == '\x07') return i + 1;
                    if (s[i] == Esc) return i + 1 < s.Length && s[i + 1] == '\\' ? i + 2 : i;
                }
                return i;
            }
            // other sequences: intermediates 0x20–0x2F, then one final character 0x30–0x7E (ESC(B, ESC7, ESC=, ESCc …)
            while (i < s.Length && s[i] >= 0x20 && s[i] <= 0x2F) i++;
            if (i < s.Length && s[i] >= 0x30 && s[i] <= 0x7E) return i + 1;
            return i;                                            // ESC followed by something else: only the ESC is dropped
        }

        private static bool IsSgrParameters(string s, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                char c = s[i];
                if (!(c >= '0' && c <= '9') && c != ';' && c != ':') return false; // private sequences (ESC[>4;2m) are no colours
            }
            return true;
        }
    }
}
