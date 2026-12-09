using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Learning;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Shows which mistakes the analysis found most often in the user's own scripts, with a link to
/// the explanation and to a matching exercise. The numbers exist only on this PC.
/// </summary>
public sealed class MistakeStatsWindow : Window
{
    private readonly MistakeStatistics _stats;
    private readonly string? _file;
    private readonly ExampleCatalog _catalog;
    private readonly ICollection<string> _solved;
    private readonly Action<string> _showTopic;
    private readonly Action<ExampleFileEntry> _startExercise;
    private readonly StackPanel _list;
    private readonly TextBlock _header;

    public int RowCount { get; private set; }

    /// <param name="file">null = the user's mistake-stats.json (the self-test passes a temporary file).</param>
    public MistakeStatsWindow(ExampleCatalog catalog, ICollection<string> solvedExercises, Action<string> showTopic, Action<ExampleFileEntry> startExercise,
                              bool enabled, Action<bool> setEnabled, string? file = null)
    {
        _file = file;
        _stats = MistakeStatistics.Load(file);
        _catalog = catalog; _solved = solvedExercises; _showTopic = showTopic; _startExercise = startExercise;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ext.ms.title");
        Width = 760; Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(14) };
        _header = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(_header, Dock.Top);
        root.Children.Add(_header);

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var reset = new Button { Content = Loc.T("ext.ms.reset"), Padding = new Thickness(10, 3, 10, 3) };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, Loc.T("ext.ms.resetAsk"), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ResetStatistics();
        };
        DockPanel.SetDock(reset, Dock.Right);
        bottom.Children.Add(reset);
        var on = new CheckBox { Content = Loc.T("ext.ms.enabled"), IsChecked = enabled, VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("ext.ms.enabledTip") };
        on.Click += (_, _) => setEnabled(on.IsChecked == true);
        bottom.Children.Add(on);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var note = new TextBlock { Text = Loc.T("ext.ms.note"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(note, Dock.Bottom);
        root.Children.Add(note);

        _list = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Build();
    }

    public void ResetStatistics()
    {
        _stats.Reset();
        try { _stats.Save(_file); } catch { }
        Build();
    }

    private void Build()
    {
        _list.Children.Clear();
        var top = _stats.Top(15);
        RowCount = top.Count;
        _header.Text = top.Count == 0 ? Loc.T("ext.ms.empty") : Loc.T("ext.ms.header", _stats.Since ?? "", _stats.Total);
        int max = top.Count > 0 ? top[0].Value : 1;
        foreach (var (rule, count) in top)
        {
            var def = RuleCatalog.Default.Get(rule);
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Margin = new Thickness(0, 2, 8, 0) };
            left.Children.Add(new TextBlock { Text = count + "×", FontWeight = FontWeights.SemiBold, FontSize = 15 });
            left.Children.Add(new ProgressBar { Value = count, Maximum = max, Height = 5 });
            row.Children.Add(left);

            var mid = new StackPanel();
            Grid.SetColumn(mid, 1);
            mid.Children.Add(new TextBlock { Text = def.Title.ToString(), TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold });
            var sub = new TextBlock { Text = rule + (_stats.LastSeen.TryGetValue(rule, out var last) ? "  ·  " + Loc.T("ext.ms.last", last) : ""), FontSize = 12 };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
            mid.Children.Add(sub);
            if (!string.IsNullOrWhiteSpace(def.Why.ToString()))
                mid.Children.Add(new TextBlock { Text = def.Why.ToString(), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(mid);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(buttons, 2);
            if (!string.IsNullOrEmpty(def.KbTopic))
            {
                var explain = new Button { Content = Loc.T("ext.ms.explain"), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 6, 0) };
                var topic = def.KbTopic!;
                explain.Click += (_, _) => _showTopic(topic);
                buttons.Children.Add(explain);
            }
            var exercises = MistakeStatistics.ExercisesFor(rule, _catalog);
            if (exercises.Count > 0)
            {
                var pick = exercises.FirstOrDefault(f => !_solved.Contains(f.Example.Id + "/" + f.File, StringComparer.OrdinalIgnoreCase)) ?? exercises[0];
                var practice = new Button { Content = Loc.T("ext.ms.practice", exercises.Count), Padding = new Thickness(8, 1, 8, 1), ToolTip = pick.Example.Title + " – " + pick.File };
                practice.Click += (_, _) => _startExercise(pick);
                buttons.Children.Add(practice);
            }
            row.Children.Add(buttons);
            _list.Children.Add(row);
        }
    }
}
