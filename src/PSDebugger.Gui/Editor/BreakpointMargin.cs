using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// Left margin: click toggles a breakpoint, right click opens the breakpoint menu (condition, disable).
/// Also shows the current execution position (arrow) and diagnostic markers.
/// </summary>
public sealed class BreakpointMargin : AbstractMargin
{
    private readonly ScriptEditor _editor;
    private const double MarginWidth = 18;

    public BreakpointMargin(ScriptEditor editor)
    {
        _editor = editor;
        Cursor = Cursors.Hand;
        ToolTip = "";
        ToolTipService.SetInitialShowDelay(this, 300);
    }

    protected override Size MeasureOverride(Size availableSize) => new(MarginWidth, 0);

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
        if (view == null || !view.VisualLinesValid) return;
        dc.DrawRectangle(ThemeManager.Brush("Editor.Background"), null, new Rect(0, 0, RenderSize.Width, RenderSize.Height));
        var bpBrush = ThemeManager.Brush("Editor.Breakpoint");
        var bpOff = ThemeManager.Brush("Editor.BreakpointDisabled");
        var arrowBrush = ThemeManager.Brush("Editor.ExecLineBorder");
        var errBrush = ThemeManager.Brush("Sev.Error");
        var warnBrush = ThemeManager.Brush("Sev.Warning");
        var bpLines = _editor.Breakpoints.Items.Where(b => b.Line > 0).GroupBy(b => b.Line).ToDictionary(g => g.Key, g => g.First());
        var diagLines = _editor.DiagnosticLineSeverities;

        foreach (var vl in view.VisualLines)
        {
            int line = vl.FirstDocumentLine.LineNumber;
            double top = vl.GetTextLineVisualYPosition(vl.TextLines[0], VisualYPosition.LineTop) - view.VerticalOffset;
            double h = vl.GetTextLineVisualYPosition(vl.TextLines[0], VisualYPosition.LineBottom) - view.VerticalOffset - top;
            double cy = top + h / 2;
            if (diagLines.TryGetValue(line, out var sev) && !bpLines.ContainsKey(line))
            {
                var b = sev == 0 ? errBrush : warnBrush;
                dc.DrawRectangle(b, null, new Rect(1, top + 1, 2.5, Math.Max(2, h - 2)));
            }
            if (bpLines.TryGetValue(line, out var bp))
            {
                double r = Math.Min(6, h / 2 - 1);
                if (bp.IsLogpoint)
                {
                    // logpoint: a diamond (writes a message, does not stop)
                    var d = new StreamGeometry();
                    using (var ctx = d.Open())
                    {
                        double cx = MarginWidth / 2;
                        ctx.BeginFigure(new Point(cx, cy - r - 1), true, true);
                        ctx.LineTo(new Point(cx + r + 1, cy), true, false);
                        ctx.LineTo(new Point(cx, cy + r + 1), true, false);
                        ctx.LineTo(new Point(cx - r - 1, cy), true, false);
                    }
                    d.Freeze();
                    var logBrush = ThemeManager.Brush("Sev.Info");
                    dc.DrawGeometry(bp.Enabled ? logBrush : null, new Pen(bp.Enabled ? logBrush : bpOff, 1.5), d);
                }
                else
                dc.DrawEllipse(bp.Enabled ? bpBrush : null, new Pen(bp.Enabled ? bpBrush : bpOff, 1.5), new Point(MarginWidth / 2, cy), r, r);
                if (!string.IsNullOrEmpty(bp.Condition) && !bp.IsLogpoint)
                {
                    var ft = new FormattedText("?", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), Math.Max(8, r * 1.5), Brushes.White, 1.0);
                    dc.DrawText(ft, new Point(MarginWidth / 2 - ft.Width / 2, cy - ft.Height / 2));
                }
            }
            if (_editor.ExecutionLine == line)
            {
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(new Point(3, cy - 5), true, true);
                    ctx.LineTo(new Point(MarginWidth - 3, cy), true, false);
                    ctx.LineTo(new Point(3, cy + 5), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(arrowBrush, new Pen(Brushes.Black, 0.5), g);
            }
        }
    }

    private int LineAt(MouseEventArgs e)
    {
        var view = TextView;
        if (view == null) return -1;
        var pos = e.GetPosition(view);
        var vl = view.GetVisualLineFromVisualTop(pos.Y + view.VerticalOffset);
        return vl?.FirstDocumentLine.LineNumber ?? -1;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        int line = LineAt(e);
        if (line < 1) return;
        _editor.Breakpoints.Toggle(line);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        int line = LineAt(e);
        if (line < 1) return;
        _editor.RaiseBreakpointMenu(line, this);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int line = LineAt(e);
        var bp = line > 0 ? _editor.Breakpoints.At(line) : null;
        ToolTip = bp == null
            ? PSDebugger.Core.Localization.Loc.T("gui.bp.tooltip.add")
            : PSDebugger.Core.Localization.Loc.T("gui.bp.tooltip.existing", line, string.IsNullOrEmpty(bp.Condition) ? "" : " – " + bp.Condition);
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) => new PointHitTestResult(this, hitTestParameters.HitPoint);
}
