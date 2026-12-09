using System.Globalization;
using System.Text;

namespace PSDebugger.Core.Export;

/// <summary>
/// A very small PDF writer for reports: A4 pages, the built-in fonts Helvetica and Courier
/// (no font files are embedded), WinAnsi characters (German umlauts and ß work), word wrap
/// and page breaks. No external library, no network.
/// </summary>
public sealed class PdfWriter
{
    public enum Font { Regular, Bold, Mono }

    private sealed record Item(Font Font, double Size, string Text, (double R, double G, double B) Color, double Indent);
    private sealed record PageLine(Font Font, double Size, string Text, (double R, double G, double B) Color, double X, double Y);

    private const double PageWidth = 595.28, PageHeight = 841.89, Margin = 50;
    private readonly List<List<PageLine>> _pages = new() { new() };
    private double _y = PageHeight - Margin;

    public string Title { get; set; } = "";
    public string FooterText { get; set; } = "";

    public static readonly (double, double, double) Black = (0.12, 0.14, 0.16);
    public static readonly (double, double, double) Grey = (0.42, 0.45, 0.48);
    public static readonly (double, double, double) Red = (0.81, 0.13, 0.18);
    public static readonly (double, double, double) Orange = (0.60, 0.40, 0.0);
    public static readonly (double, double, double) Blue = (0.04, 0.41, 0.85);
    public static readonly (double, double, double) Green = (0.07, 0.39, 0.16);

    public int PageCount => _pages.Count;

    public PdfWriter Heading(string text, int level = 1)
    {
        var size = level <= 1 ? 17 : level == 2 ? 13.5 : 11.5;
        Space(level <= 1 ? 4 : 8);
        Write(new Item(Font.Bold, size, text, Black, 0));
        Space(3);
        return this;
    }

    public PdfWriter Paragraph(string text, (double, double, double)? color = null, double indent = 0, Font font = Font.Regular, double size = 10)
    {
        foreach (var line in Normalize(text).Split('\n'))
            Write(new Item(font, size, line, color ?? Black, indent));
        return this;
    }

    /// <summary>Monospace block; long lines wrap, indentation is kept.</summary>
    public PdfWriter Code(string text, double indent = 12, (double, double, double)? color = null, double size = 8.5)
    {
        foreach (var line in Normalize(text).Split('\n'))
            Write(new Item(Font.Mono, size, line.Replace("\t", "    "), color ?? Black, indent));
        return this;
    }

    public PdfWriter Space(double points = 6)
    {
        _y -= points;
        return this;
    }

    public PdfWriter Rule()
    {
        Space(2);
        Write(new Item(Font.Regular, 6, new string('_', 120), Grey, 0));
        Space(4);
        return this;
    }

    private static string Normalize(string? text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');

    private void Write(Item item)
    {
        var lineHeight = item.Size * 1.32;
        var width = PageWidth - 2 * Margin - item.Indent;
        var continuation = item.Font == Font.Mono ? Indentation(item.Text) + "  " : "";
        bool first = true;
        foreach (var piece in Wrap(item.Text, item.Font, item.Size, width))
        {
            if (_y - lineHeight < Margin + 16) NewPage();
            _y -= lineHeight;
            _pages[^1].Add(new PageLine(item.Font, item.Size, first ? piece : continuation + piece, item.Color, Margin + item.Indent, _y));
            first = false;
        }
    }

    private static string Indentation(string s) => s[..(s.Length - s.TrimStart(' ').Length)];

    private void NewPage()
    {
        _pages.Add(new List<PageLine>());
        _y = PageHeight - Margin;
    }

    /// <summary>Splits a line so that every piece fits into <paramref name="width"/> points.</summary>
    public static IEnumerable<string> Wrap(string text, Font font, double size, double width)
    {
        if (text.Length == 0) { yield return ""; yield break; }
        var rest = text;
        while (rest.Length > 0)
        {
            if (Measure(rest, font, size) <= width) { yield return rest; yield break; }
            int fit = 0;
            double w = 0;
            while (fit < rest.Length && (w += CharWidth(rest[fit], font) * size / 1000) <= width) fit++;
            fit = Math.Max(1, fit);
            int cut = rest.LastIndexOf(' ', Math.Min(fit, rest.Length - 1));
            if (cut <= 0 || cut < fit / 3) cut = fit; // no space nearby: hard break
            yield return rest[..cut].TrimEnd();
            rest = rest[cut..].TrimStart(' ');
        }
    }

    public static double Measure(string text, Font font, double size) => text.Sum(c => CharWidth(c, font)) * size / 1000;

    // Helvetica widths (Adobe AFM) for the characters 32..126.
    private static readonly short[] Helvetica =
    {
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
    };

    private static double CharWidth(char c, Font font)
    {
        if (font == Font.Mono) return 600;
        double w = c >= 32 && c <= 126 ? Helvetica[c - 32] : char.IsUpper(c) ? 722 : 556;
        return font == Font.Bold ? w * 1.06 : w;
    }

    /// <summary>Unicode → Windows-1252 byte (the WinAnsi encoding of the built-in fonts); unknown characters become '?'.</summary>
    public static byte ToWinAnsi(char c)
    {
        if (c < 0x80 || (c >= 0xA0 && c <= 0xFF)) return (byte)c;
        return c switch
        {
            '€' => 0x80, '‚' => 0x82, '„' => 0x84, '…' => 0x85, '‘' => 0x91, '’' => 0x92, '“' => 0x93, '”' => 0x94,
            '•' => 0x95, '–' => 0x96, '—' => 0x97, '™' => 0x99, '‹' => 0x8B, '›' => 0x9B, '→' => (byte)'>', '←' => (byte)'<',
            '✔' or '✓' => (byte)'+', '✖' or '✗' or '×' => 0xD7, '▶' => (byte)'>', '●' => 0x95,
            _ => (byte)'?',
        };
    }

    private static void AppendPdfString(StringBuilder sb, string text)
    {
        sb.Append('(');
        foreach (var ch in text)
        {
            var b = ToWinAnsi(ch);
            if (b is (byte)'(' or (byte)')' or (byte)'\\') sb.Append('\\').Append((char)b);
            else if (b < 32 || b > 126) sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            else sb.Append((char)b);
        }
        sb.Append(')');
    }

    private static string N(double d) => d.ToString("0.##", CultureInfo.InvariantCulture);

    public byte[] ToBytes()
    {
        var objects = new List<string>();
        int Add(string body) { objects.Add(body); return objects.Count; }

        // 1 catalog, 2 pages (filled later), 3-5 fonts, 6 info
        Add("<< /Type /Catalog /Pages 2 0 R >>");
        Add("");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>");
        var info = new StringBuilder("<< /Producer (PowerShell Debugger) /Title ");
        AppendPdfString(info, Title);
        info.Append(" /CreationDate (D:").Append(DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)).Append(") >>");
        Add(info.ToString());

        var kids = new List<int>();
        for (int p = 0; p < _pages.Count; p++)
        {
            var content = new StringBuilder();
            foreach (var l in _pages[p])
            {
                var font = l.Font switch { Font.Bold => "/F2", Font.Mono => "/F3", _ => "/F1" };
                content.Append(N(l.Color.R)).Append(' ').Append(N(l.Color.G)).Append(' ').Append(N(l.Color.B)).Append(" rg BT ")
                       .Append(font).Append(' ').Append(N(l.Size)).Append(" Tf ").Append(N(l.X)).Append(' ').Append(N(l.Y)).Append(" Td ");
                AppendPdfString(content, l.Text);
                content.Append(" Tj ET\n");
            }
            var footer = (FooterText.Length > 0 ? FooterText + "   " : "") + $"{p + 1} / {_pages.Count}";
            content.Append("0.42 0.45 0.48 rg BT /F1 8 Tf ").Append(N(Margin)).Append(' ').Append(N(Margin - 18)).Append(" Td ");
            AppendPdfString(content, footer);
            content.Append(" Tj ET\n");
            var bytes = Encoding.Latin1.GetBytes(content.ToString());
            var stream = Add($"<< /Length {bytes.Length} >>\nstream\n{content}endstream");
            kids.Add(Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {N(PageWidth)} {N(PageHeight)}] " +
                         $"/Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >> >> /Contents {stream} 0 R >>"));
        }
        objects[1] = $"<< /Type /Pages /Kids [{string.Join(" ", kids.Select(k => k + " 0 R"))}] /Count {kids.Count} >>";

        // The content uses only bytes 0..127 (everything else is escaped), so Latin1 keeps offsets exact.
        var output = new MemoryStream();
        void W(string s) { var b = Encoding.Latin1.GetBytes(s); output.Write(b, 0, b.Length); }
        W("%PDF-1.4\n%âãÏÓ\n");
        var offsets = new List<long>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            W($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = output.Position;
        W($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) W(o.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        W($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 6 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    public void Save(string path) => File.WriteAllBytes(path, ToBytes());
}
