using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Editor;

/// <summary>A diagnostic range in the document; offsets follow edits until the next analysis.</summary>
public sealed class DiagnosticMarker : TextSegment
{
    public DiagnosticMarker(Diagnostic d) { Diagnostic = d; }
    public Diagnostic Diagnostic { get; }
}

/// <summary>Wavy underlines for errors/warnings, dotted for information and hints.</summary>
public sealed class DiagnosticRenderer : IBackgroundRenderer
{
    private readonly TextSegmentCollection<DiagnosticMarker> _markers;
    public DiagnosticRenderer(TextSegmentCollection<DiagnosticMarker> markers) { _markers = markers; }
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (!textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        int viewStart = textView.VisualLines.First().FirstDocumentLine.Offset;
        int viewEnd = textView.VisualLines.Last().LastDocumentLine.EndOffset;
        foreach (var m in _markers.FindOverlappingSegments(viewStart, viewEnd - viewStart).OrderBy(x => x.Diagnostic.Severity).Reverse())
        {
            var sev = m.Diagnostic.Severity;
            var brush = ThemeManager.Brush(sev switch
            {
                Severity.Error => "Sev.Error",
                Severity.Warning => "Sev.Warning",
                Severity.Information => "Sev.Info",
                _ => "Sev.Hint",
            });
            var seg = m.Length > 0 ? (ISegment)m : new TextSegment { StartOffset = m.StartOffset, Length = Math.Min(1, textView.Document.TextLength - m.StartOffset) };
            foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, seg))
            {
                double y = r.Bottom - 1;
                double width = Math.Max(r.Width, 6);
                if (sev is Severity.Error or Severity.Warning)
                {
                    var g = new StreamGeometry();
                    using (var ctx = g.Open())
                    {
                        ctx.BeginFigure(new Point(r.Left, y), false, false);
                        bool up = true;
                        for (double x = r.Left + 2; x <= r.Left + width; x += 2) { ctx.LineTo(new Point(x, up ? y - 2 : y), true, false); up = !up; }
                    }
                    g.Freeze();
                    dc.DrawGeometry(null, new Pen(brush, 1.1), g);
                }
                else
                {
                    var pen = new Pen(brush, 1.2) { DashStyle = DashStyles.Dot };
                    dc.DrawLine(pen, new Point(r.Left, y), new Point(r.Left + width, y));
                }
            }
        }
    }
}

/// <summary>Highlights the statement the debugger is stopped at.</summary>
public sealed class ExecutionRenderer : IBackgroundRenderer
{
    public TextSegment? Segment { get; set; }
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (Segment == null || textView.Document == null || Segment.EndOffset > textView.Document.TextLength) return;
        var builder = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 2 };
        builder.AddSegment(textView, Segment);
        var geo = builder.CreateGeometry();
        if (geo != null) dc.DrawGeometry(ThemeManager.Brush("Editor.ExecLine"), new Pen(ThemeManager.Brush("Editor.ExecLineBorder"), 1), geo);
    }
}

/// <summary>Highlights the bracket pair at the caret.</summary>
public sealed class BracketRenderer : IBackgroundRenderer
{
    public (int open, int close)? Pair { get; set; }
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (Pair is not { } p || textView.Document == null) return;
        var brush = ThemeManager.Brush("Editor.BracketMatch");
        foreach (var off in new[] { p.open, p.close })
        {
            if (off < 0 || off >= textView.Document.TextLength) continue;
            var builder = new BackgroundGeometryBuilder { CornerRadius = 1 };
            builder.AddSegment(textView, new TextSegment { StartOffset = off, Length = 1 });
            var geo = builder.CreateGeometry();
            if (geo != null) dc.DrawGeometry(brush, null, geo);
        }
    }

    /// <summary>Finds the partner of the bracket next to <paramref name="caret"/>; skips strings and comments roughly.</summary>
    public static (int, int)? Find(string text, int caret)
    {
        if (text.Length == 0 || text.Length > 400_000) return null;
        foreach (var at in new[] { caret - 1, caret })
        {
            if (at < 0 || at >= text.Length) continue;
            char c = text[at];
            int i = "([{".IndexOf(c), j = ")]}".IndexOf(c);
            if (i >= 0 && !InStringOrComment(text, at)) { var m = Scan(text, at, c, ")]}"[i], +1); if (m >= 0) return (at, m); }
            if (j >= 0 && !InStringOrComment(text, at)) { var m = Scan(text, at, c, "([{"[j], -1); if (m >= 0) return (m, at); }
        }
        return null;
    }

    private static int Scan(string text, int from, char self, char partner, int dir)
    {
        int depth = 0, limit = 200_000;
        for (int k = from; k >= 0 && k < text.Length && limit-- > 0; k += dir)
        {
            char c = text[k];
            if (c != self && c != partner) continue;
            if (InStringOrComment(text, k)) continue;
            if (c == self) depth++;
            else if (--depth == 0) return k;
        }
        return -1;
    }

    /// <summary>Cheap line-local check: inside '…', "…" or after # on the same line.</summary>
    private static bool InStringOrComment(string text, int pos)
    {
        int lineStart = text.LastIndexOf('\n', Math.Max(0, pos - 1)) + 1;
        if (pos == 0) lineStart = 0;
        char quote = '\0';
        for (int k = lineStart; k < pos; k++)
        {
            char c = text[k];
            if (quote != '\0')
            {
                if (c == '`' && quote == '"') { k++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c == '\'' || c == '"') quote = c;
            else if (c == '#' && (k == 0 || text[k - 1] != '<')) return true;
        }
        return quote != '\0';
    }
}

/// <summary>Highlights every occurrence of the symbol at the caret (definitions in a second colour).</summary>
public sealed class OccurrenceRenderer : IBackgroundRenderer
{
    public IReadOnlyList<(int start, int length, bool definition)> Ranges { get; set; } = Array.Empty<(int, int, bool)>();
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (Ranges.Count < 2 || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        int len = textView.Document.TextLength;
        var use = ThemeManager.Brush("Editor.Occurrence");
        var def = ThemeManager.Brush("Editor.OccurrenceDef");
        foreach (var (start, length, definition) in Ranges)
        {
            if (start < 0 || start + length > len || length <= 0) continue;
            var seg = new TextSegment { StartOffset = start, Length = length };
            foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, seg))
                dc.DrawRoundedRectangle(definition ? def : use, null, new Rect(r.Location, new Size(r.Width, r.Height)), 2, 2);
        }
    }
}
