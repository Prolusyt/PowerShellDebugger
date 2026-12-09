using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// The editor with an IntelliJ-style error stripe on the right (all findings and the occurrences
/// of the symbol at the caret, for the whole file; click to jump) and a breadcrumb bar below
/// (function › loop › if at the caret; click to jump).
/// </summary>
public sealed class EditorHost : Grid
{
    public ScriptEditor Editor { get; }
    private readonly ErrorStripe _stripe;
    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _crumbBar;

    public EditorHost(ScriptEditor editor)
    {
        Editor = editor;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Children.Add(editor);
        _stripe = new ErrorStripe(editor);
        SetColumn(_stripe, 1);
        Children.Add(_stripe);

        _crumbBar = new Border { Padding = new Thickness(6, 1, 6, 1), BorderThickness = new Thickness(0, 1, 0, 0), MinHeight = 22, Child = _crumbs };
        _crumbBar.SetResourceReference(Border.BackgroundProperty, "Bg.Header");
        _crumbBar.SetResourceReference(Border.BorderBrushProperty, "Border.Default");
        SetRow(_crumbBar, 1);
        SetColumnSpan(_crumbBar, 2);
        Children.Add(_crumbBar);

        editor.CaretIdle += (_, _) => UpdateCrumbs();
        editor.NavigatorUpdated += (_, _) => UpdateCrumbs();
    }

    public bool ShowBreadcrumbs
    {
        get => _crumbBar.Visibility == Visibility.Visible;
        set => _crumbBar.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateCrumbs()
    {
        var nav = Editor.CurrentNavigator;
        if (nav == null || !ShowBreadcrumbs) return;
        IReadOnlyList<PSDebugger.Core.Editing.Breadcrumb> crumbs;
        try { crumbs = nav.Breadcrumbs(Editor.CaretOffset); } catch { return; }
        _crumbs.Children.Clear();
        if (crumbs.Count == 0)
        {
            var t = new TextBlock { Text = Loc.T("ide.crumbs.script"), VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
            _crumbs.Children.Add(t);
            return;
        }
        for (int i = 0; i < crumbs.Count; i++)
        {
            if (i > 0)
            {
                var sep = new TextBlock { Text = "  ›  ", VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
                sep.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
                _crumbs.Children.Add(sep);
            }
            var c = crumbs[i];
            var b = new Button { Content = c.Label, Padding = new Thickness(3, 0, 3, 0), FontSize = 11.5, Focusable = false, ToolTip = Loc.T("ide.crumbs.jump") };
            b.SetResourceReference(StyleProperty, "ToolButton");
            b.Click += (_, _) =>
            {
                var loc = Editor.Document.GetLocation(Math.Min(c.Offset, Editor.Document.TextLength));
                Editor.GoTo(loc.Line, loc.Column);
            };
            _crumbs.Children.Add(b);
        }
    }
}

/// <summary>Marks for findings and occurrences over the full height of the file, like IntelliJ's right gutter.</summary>
public sealed class ErrorStripe : FrameworkElement
{
    private readonly ScriptEditor _editor;
    private const double Top = 16;
    private readonly ToolTip _tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };

    public ErrorStripe(ScriptEditor editor)
    {
        _editor = editor;
        Width = 12;
        Cursor = Cursors.Hand;
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 150);
        editor.MarkersChanged += (_, _) => InvalidateVisual();
        editor.TextArea.Caret.PositionChanged += (_, _) => InvalidateVisual();
        editor.TextChanged += (_, _) => InvalidateVisual();
        ThemeManager.ThemeChanged += (_, _) => InvalidateVisual();
        SizeChanged += (_, _) => InvalidateVisual();
        MouseLeftButtonDown += OnClick;
        MouseMove += OnMove;
    }

    private int LineCount => Math.Max(1, _editor.Document.LineCount);
    private double YOf(int line) => Top + (ActualHeight - Top - 4) * (line - 1) / LineCount;
    private int LineAt(double y) => Math.Clamp((int)Math.Round((y - Top) / Math.Max(1, ActualHeight - Top - 4) * LineCount) + 1, 1, LineCount);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(ThemeManager.Brush("Editor.Stripe"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        var sev = _editor.DiagnosticLineSeverities;
        // status square: red = errors, yellow = warnings, green = nothing serious
        var status = sev.Values.Any(v => v == 0) ? "Sev.Error" : sev.Values.Any(v => v == 1) ? "Sev.Warning" : "Sev.Success";
        dc.DrawRoundedRectangle(ThemeManager.Brush(status), null, new Rect(2, 3, ActualWidth - 4, 9), 2, 2);

        var occ = ThemeManager.Brush("Editor.StripeCaret");
        foreach (var (start, _, _) in _editor.OccurrenceRanges)
        {
            if (start > _editor.Document.TextLength) continue;
            double y = YOf(_editor.Document.GetLineByOffset(start).LineNumber);
            dc.DrawRectangle(occ, null, new Rect(ActualWidth / 2, y, ActualWidth / 2 - 1, 2));
        }
        foreach (var kv in sev.OrderByDescending(k => k.Value))
        {
            double y = YOf(kv.Key);
            dc.DrawRectangle(ThemeManager.Brush(kv.Value == 0 ? "Sev.Error" : "Sev.Warning"), null, new Rect(1, y, ActualWidth - 2, 3));
        }
        int caretLine = _editor.TextArea.Caret.Line;
        dc.DrawRectangle(ThemeManager.Brush("Accent"), null, new Rect(0, YOf(caretLine), ActualWidth, 1));
    }

    private int? MarkNear(double y)
    {
        foreach (var line in _editor.DiagnosticLineSeverities.Keys.OrderBy(l => Math.Abs(YOf(l) - y)))
            if (Math.Abs(YOf(line) - y) <= 4) return line;
        return null;
    }

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        var y = e.GetPosition(this).Y;
        if (y < Top) { _editor.GoToNextDiagnostic(true); return; }
        _editor.GoTo(MarkNear(y) ?? LineAt(y));
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        var y = e.GetPosition(this).Y;
        if (y < Top)
        {
            var sev = _editor.DiagnosticLineSeverities;
            _tip.Content = Loc.T("ide.stripe.summary", sev.Values.Count(v => v == 0), sev.Values.Count(v => v == 1));
            return;
        }
        var line = MarkNear(y);
        if (line == null) { _tip.Content = Loc.T("ide.stripe.line", LineAt(y)); return; }
        var diags = _editor.DiagnosticsOnLine(line.Value).Where(d => d.Severity is Severity.Error or Severity.Warning).Take(4)
            .Select(d => Loc.T("ide.stripe.item", line.Value, d.Title));
        _tip.Content = string.Join("\n", diags);
    }
}
