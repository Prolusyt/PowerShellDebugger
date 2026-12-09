using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Rendering;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// Debugger extras drawn into the editor: values at the end of lines while paused (like IntelliJ), the line of a
/// step chosen in the step history, and line coverage after a run (green = ran, red = never ran, "×3" = how often).
/// Only drawing – the text is never changed.
/// </summary>
public partial class ScriptEditor
{
    private readonly LineAnnotationRenderer _annotations = new();
    private TestMargin? _testMargin;

    /// <summary>A ▶ mark was clicked and "run" or "debug" chosen (line 0 = all tests of the file).</summary>
    public event Action<int, bool>? TestRunRequested;
    internal void RequestTestRun(int line, bool debug) => TestRunRequested?.Invoke(line, debug);
    public IReadOnlyList<PSDebugger.Core.Execution.CoverageMap.PesterBlock> TestBlocks => _testMargin?.Blocks ?? Array.Empty<PSDebugger.Core.Execution.CoverageMap.PesterBlock>();
    public void RefreshTestMarks() => _testMargin?.Refresh();
    public IReadOnlyDictionary<int, bool> TestMarkResults => _testMargin?.Results ?? new Dictionary<int, bool>();
    public void SetTestResults(Dictionary<int, bool> results) => _testMargin?.SetResults(results);

    /// <summary>Show variable values at line ends while paused (setting; on by default).</summary>
    public bool ShowInlineValues { get; set; } = true;

    // self-test / tests
    public IReadOnlyDictionary<int, string> InlineValueLines => _annotations.Inline;
    public IReadOnlyDictionary<int, int> CoverageLines => _annotations.Coverage;
    public int HistoryLine => _annotations.HistoryLine;

    private void InitDebugExtras()
    {
        TextArea.TextView.BackgroundRenderers.Insert(0, _annotations);
        TextArea.LeftMargins.Insert(0, _testMargin = new TestMargin(this));
        TextChanged += (_, _) => _testMargin.ScheduleRefresh();
        Document.FileNameChanged += (_, _) => _testMargin.ScheduleRefresh();
        // coverage and values belong to the text as it was run: any edit makes them wrong
        Document.Changed += (_, _) =>
        {
            if (_annotations.Coverage.Count > 0 || _annotations.Inline.Count > 0 || _annotations.HistoryLine > 0)
            {
                _annotations.Coverage = new Dictionary<int, int>();
                _annotations.Inline = new Dictionary<int, string>();
                _annotations.HistoryLine = 0;
                TextArea.TextView.Redraw();
            }
        };
    }

    public void SetInlineValues(IReadOnlyDictionary<string, string> values, int stopLine)
    {
        _annotations.Inline = ShowInlineValues ? PSDebugger.Core.Editing.InlineValues.Compute(Document.Text, stopLine, values) : new Dictionary<int, string>();
        TextArea.TextView.Redraw();
    }

    public void ClearInlineValues()
    {
        if (_annotations.Inline.Count == 0) return;
        _annotations.Inline = new Dictionary<int, string>();
        TextArea.TextView.Redraw();
    }

    /// <summary>Marks the line of a step chosen in the step history (0 clears).</summary>
    public void SetHistoryLine(int line)
    {
        _annotations.HistoryLine = line >= 1 && line <= Document.LineCount ? line : 0;
        TextArea.TextView.Redraw();
        if (_annotations.HistoryLine > 0) ScrollTo(line, 1);
    }

    public void ShowCoverage(IReadOnlyDictionary<int, int> lines)
    {
        _annotations.Coverage = lines.Where(kv => kv.Key >= 1 && kv.Key <= Document.LineCount).ToDictionary(kv => kv.Key, kv => kv.Value);
        TextArea.TextView.Redraw();
    }

    public void ClearCoverage()
    {
        if (_annotations.Coverage.Count == 0) return;
        _annotations.Coverage = new Dictionary<int, int>();
        TextArea.TextView.Redraw();
    }
}

/// <summary>Draws coverage backgrounds, the history line and grey texts after line ends.</summary>
public sealed class LineAnnotationRenderer : IBackgroundRenderer
{
    public IReadOnlyDictionary<int, string> Inline { get; set; } = new Dictionary<int, string>();
    public IReadOnlyDictionary<int, int> Coverage { get; set; } = new Dictionary<int, int>();
    public int HistoryLine { get; set; }
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (!textView.VisualLinesValid || textView.Document == null) return;
        if (Inline.Count == 0 && Coverage.Count == 0 && HistoryLine == 0) return;
        double dpi = VisualTreeHelper.GetDpi(textView).PixelsPerDip;
        var typeface = new Typeface(textView.GetValue(TextElementFontFamily) as FontFamily ?? new FontFamily("Consolas"), FontStyles.Italic, FontWeights.Normal, FontStretches.Normal);
        double size = (double)textView.GetValue(TextElementFontSize) * 0.92;
        Brush ran = WithAlpha(ThemeManager.Brush("Sev.Success"), 0x2A), never = WithAlpha(ThemeManager.Brush("Sev.Error"), 0x26);
        Brush ranBar = ThemeManager.Brush("Sev.Success"), neverBar = ThemeManager.Brush("Sev.Error");
        Brush subtle = ThemeManager.Brush("Fg.Subtle"), hint = ThemeManager.Brush("Sev.Info");

        foreach (var vl in textView.VisualLines)
        {
            int line = vl.FirstDocumentLine.LineNumber;
            double top = vl.VisualTop - textView.ScrollOffset.Y;
            var rect = new Rect(0, top, textView.ActualWidth, vl.Height);
            if (Coverage.TryGetValue(line, out var hits))
            {
                dc.DrawRectangle(hits > 0 ? ran : never, null, rect);
                dc.DrawRectangle(hits > 0 ? ranBar : neverBar, null, new Rect(0, top, 3, vl.Height));
            }
            if (line == HistoryLine)
            {
                dc.DrawRectangle(WithAlpha(hint, 0x30), new Pen(hint, 1) { DashStyle = DashStyles.Dash }, new Rect(0.5, top + 0.5, Math.Max(0, textView.ActualWidth - 1), Math.Max(0, vl.Height - 1)));
            }

            string? text = null;
            if (Inline.TryGetValue(line, out var values)) text = values;
            else if (Coverage.TryGetValue(line, out var h)) text = h == 0 ? "× 0" : "× " + h.ToString(CultureInfo.CurrentCulture);
            if (text == null) continue;
            var end = vl.GetVisualPosition(vl.VisualLengthWithEndOfLineMarker, VisualYPosition.TextTop) - textView.ScrollOffset;
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, Inline.ContainsKey(line) ? hint : subtle, dpi);
            dc.DrawText(ft, new Point(end.X + 18, end.Y));
        }
    }

    private static readonly DependencyProperty TextElementFontFamily = System.Windows.Documents.TextElement.FontFamilyProperty;
    private static readonly DependencyProperty TextElementFontSize = System.Windows.Documents.TextElement.FontSizeProperty;

    private static Brush WithAlpha(Brush b, byte alpha)
    {
        if (b is not SolidColorBrush s) return b;
        var c = s.Color;
        var r = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        r.Freeze();
        return r;
    }
}
