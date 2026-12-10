using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// "Abgabe-Check": one button checks the formal points a teacher usually looks at before a script is
/// handed in, shown as a green/yellow/red list with a button to fix a point where that is possible.
/// It checks form, not whether the task is solved, and it cannot prove that a script is safe.
/// </summary>
public sealed class SubmissionCheckWindow : Window
{
    private readonly Func<SubmissionInput?> _input;
    private readonly Func<string?> _fileName;
    private readonly Action<SubmissionItem> _runAction;
    private readonly Action<int> _goToLine;
    private readonly StackPanel _list = new();
    private readonly TextBlock _header = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _score = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };

    public IReadOnlyList<SubmissionItem> Items { get; private set; } = Array.Empty<SubmissionItem>();

    /// <param name="input">Current state of the checked script (null when its tab was closed).</param>
    public SubmissionCheckWindow(Func<SubmissionInput?> input, Func<string?> fileName, Action<SubmissionItem> runAction, Action<int> goToLine)
    {
        _input = input; _fileName = fileName; _runAction = runAction; _goToLine = goToLine;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("exam.sc.title");
        Width = 780; Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(14) };
        var top = new StackPanel();
        top.Children.Add(_header);
        top.Children.Add(_score);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var close = new Button { Content = Loc.T("exam.common.close"), Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(6, 0, 0, 0), IsCancel = true };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        bottom.Children.Add(close);
        var again = new Button { Content = Loc.T("exam.sc.again"), Padding = new Thickness(12, 3, 12, 3), IsDefault = true };
        again.Click += (_, _) => Refresh();
        DockPanel.SetDock(again, Dock.Right);
        bottom.Children.Add(again);
        var note = new TextBlock { Text = Loc.T("exam.sc.note"), TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        bottom.Children.Add(note);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Refresh();
    }

    /// <summary>Runs the check again (after a change in the editor or an action).</summary>
    public void Refresh()
    {
        _list.Children.Clear();
        var input = _input();
        if (input == null)
        {
            Items = Array.Empty<SubmissionItem>();
            _header.Text = Loc.T("exam.sc.noDocument");
            _score.Text = "";
            return;
        }
        Items = SubmissionCheck.Run(input);
        _header.Text = Loc.T("exam.sc.header", _fileName() ?? "");
        var (ok, total) = SubmissionCheck.Score(Items);
        int failed = Items.Count(i => i.Status == SubmissionStatus.Failed);
        _score.Text = failed == 0 && ok == total ? Loc.T("exam.sc.allOk", total) : Loc.T("exam.sc.score", ok, total, failed, total - ok - failed);
        _score.Foreground = ThemeManager.Brush(failed > 0 ? "Sev.Error" : ok == total ? "Sev.Success" : "Sev.Warning");
        foreach (var item in Items.OrderBy(i => i.Status == SubmissionStatus.Ok ? 1 : 0))
            _list.Children.Add(BuildRow(item));
    }

    private UIElement BuildRow(SubmissionItem item)
    {
        var (glyph, brush) = item.Status switch
        {
            SubmissionStatus.Ok => ("✔", "Sev.Success"),
            SubmissionStatus.Warning => ("⚠", "Sev.Warning"),
            _ => ("✖", "Sev.Error"),
        };
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new TextBlock { Text = glyph, FontSize = 16, Foreground = ThemeManager.Brush(brush), VerticalAlignment = VerticalAlignment.Top };
        grid.Children.Add(icon);

        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        var detail = new TextBlock { Text = item.Detail, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        if (item.Status == SubmissionStatus.Ok) detail.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        text.Children.Add(detail);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
        if (item.Status != SubmissionStatus.Ok && item.Action != null)
        {
            var b = new Button { Content = ActionLabel(item.Action), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0), Tag = item.Action };
            b.Click += (_, _) => Execute(item);
            buttons.Children.Add(b);
        }
        if (item.Status != SubmissionStatus.Ok && item.Line > 0)
        {
            var g = new Button { Content = Loc.T("exam.sc.line", item.Line), Padding = new Thickness(8, 2, 8, 2) };
            g.Click += (_, _) => _goToLine(item.Line);
            buttons.Children.Add(g);
        }
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);

        var border = new Border { Child = grid, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(3, 0, 0, 0), CornerRadius = new CornerRadius(2) };
        border.BorderBrush = ThemeManager.Brush(brush);
        border.SetResourceReference(Border.BackgroundProperty, "Bg.Panel");
        AutomationNameFor(border, item);
        return border;
    }

    private static void AutomationNameFor(FrameworkElement e, SubmissionItem item) =>
        System.Windows.Automation.AutomationProperties.SetName(e, item.Status + ": " + item.Title + ". " + item.Detail);

    private static string ActionLabel(string action) => action switch
    {
        SubmissionActions.ExpandShortForms => Loc.T("exam.sc.action.expand"),
        SubmissionActions.InsertHeader => Loc.T("exam.sc.action.header"),
        SubmissionActions.SaveWithBom => Loc.T("exam.sc.action.bom"),
        SubmissionActions.Save => Loc.T("exam.sc.action.save"),
        SubmissionActions.Run => Loc.T("exam.sc.action.run"),
        _ => Loc.T("exam.sc.action.analysis"),
    };

    /// <summary>Runs the fix of one item and checks again (also used by the self-test).</summary>
    public void Execute(SubmissionItem item)
    {
        _runAction(item);
        Refresh();
    }

    public SubmissionItem? Find(string id) => Items.FirstOrDefault(i => i.Id == id);
}
