using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// Margin with ▶ next to Pester blocks (Describe / Context / It), like IntelliJ's run icons. A click asks what to
/// do (run or debug this test); nothing runs without that choice. After a run the mark shows ✔ or ✖.
/// Only visible in files that contain Pester tests.
/// </summary>
public sealed class TestMargin : AbstractMargin
{
    private readonly ScriptEditor _editor;
    private List<CoverageMap.PesterBlock> _blocks = new();
    private Dictionary<int, bool> _results = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    public TestMargin(ScriptEditor editor)
    {
        _editor = editor;
        Cursor = Cursors.Hand;
        _timer.Tick += (_, _) => { _timer.Stop(); Refresh(); };
    }

    public IReadOnlyList<CoverageMap.PesterBlock> Blocks => _blocks;

    /// <summary>Line → passed (true) / failed (false) after the last test run.</summary>
    public IReadOnlyDictionary<int, bool> Results => _results;
    public void SetResults(Dictionary<int, bool> results) { _results = results; InvalidateVisual(); }

    public void ScheduleRefresh() { _timer.Stop(); _timer.Start(); }

    public void Refresh()
    {
        List<CoverageMap.PesterBlock> blocks;
        try { blocks = CoverageMap.IsPesterFile(_editor.Document.FileName, _editor.Document.Text) ? CoverageMap.PesterBlocks(_editor.Document.Text) : new(); }
        catch { blocks = new(); }
        bool changedShape = (blocks.Count == 0) != (_blocks.Count == 0);
        if (!blocks.Select(b => b.Line).SequenceEqual(_blocks.Select(b => b.Line))) _results = new();
        _blocks = blocks;
        if (changedShape) InvalidateMeasure();
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(_blocks.Count > 0 ? 16 : 0, 0);

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView != null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView != null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
        InvalidateVisual();
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var view = TextView;
        if (view == null || !view.VisualLinesValid || _blocks.Count == 0) return;
        dc.DrawRectangle(ThemeManager.Brush("Editor.Background"), null, new Rect(0, 0, RenderSize.Width, RenderSize.Height));
        var lines = _blocks.ToDictionary(b => b.Line, b => b);
        foreach (var vl in view.VisualLines)
        {
            int line = vl.FirstDocumentLine.LineNumber;
            if (!lines.ContainsKey(line)) continue;
            double top = vl.GetTextLineVisualYPosition(vl.TextLines[0], VisualYPosition.LineTop) - view.VerticalOffset;
            double h = vl.GetTextLineVisualYPosition(vl.TextLines[0], VisualYPosition.LineBottom) - view.VerticalOffset - top;
            double cy = top + h / 2;
            if (_results.TryGetValue(line, out var ok))
            {
                var brush = ThemeManager.Brush(ok ? "Sev.Success" : "Sev.Error");
                var ft = new FormattedText(ok ? "✔" : "✖", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Symbol"), 11, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new Point(8 - ft.Width / 2, cy - ft.Height / 2));
            }
            else
            {
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(4, cy - 5), true, true);
                    ctx.LineTo(new Point(12, cy), true, false);
                    ctx.LineTo(new Point(4, cy + 5), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(ThemeManager.Brush("Sev.Success"), null, g);
            }
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var view = TextView;
        if (view == null) return;
        var pos = view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset);
        if (pos == null) return;
        var block = _blocks.FirstOrDefault(b => b.Line == pos.Value.Line);
        if (block == null) return;
        e.Handled = true;
        var menu = new ContextMenu();
        var run = new MenuItem { Header = "▶  " + Loc.T("ext.tests.runThis", block.Kind, block.Name) };
        run.Click += (_, _) => _editor.RequestTestRun(block.Line, debug: false);
        var dbg = new MenuItem { Header = "🐞  " + Loc.T("ext.tests.debugThis", block.Kind, block.Name) };
        dbg.Click += (_, _) => _editor.RequestTestRun(block.Line, debug: true);
        var all = new MenuItem { Header = Loc.T("ext.tests.runAll") };
        all.Click += (_, _) => _editor.RequestTestRun(0, debug: false);
        menu.Items.Add(run);
        menu.Items.Add(dbg);
        menu.Items.Add(new Separator());
        menu.Items.Add(all);
        menu.PlacementTarget = this;
        menu.IsOpen = true;
    }
}
