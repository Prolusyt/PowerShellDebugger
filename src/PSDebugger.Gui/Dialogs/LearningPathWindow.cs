using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Learning;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// The learning path: lessons in order, each with topics of the offline reference and exercises.
/// Progress = read topics + solved exercises; both stay on this PC. Nothing is run from here.
/// </summary>
public sealed class LearningPathWindow : Window
{
    private readonly LearningPath _path;
    private readonly ExampleCatalog _catalog;
    private readonly KnowledgeBase _kb;
    private readonly ICollection<string> _read, _solved;
    private readonly Action<string> _showTopic;
    private readonly Action<ExampleFileEntry> _startExercise;
    private readonly Action<string> _openFile;
    private readonly Action _saveProgress;
    private readonly ListBox _lessons;
    private readonly StackPanel _detail;
    private readonly TextBlock _overall;

    public LearningLesson? SelectedLesson => (_lessons.SelectedItem as ListBoxItem)?.Tag as LearningLesson;

    public LearningPathWindow(LearningPath path, ExampleCatalog catalog, ICollection<string> readTopics, ICollection<string> solvedExercises,
                              Action<string> showTopic, Action<ExampleFileEntry> startExercise, Action<string> openFile, Action saveProgress)
    {
        _path = path; _catalog = catalog; _kb = KnowledgeBase.Default;
        _read = readTopics; _solved = solvedExercises;
        _showTopic = showTopic; _startExercise = startExercise; _openFile = openFile; _saveProgress = saveProgress;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ext.lp.title");
        Width = 900; Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(14) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var next = new Button { Content = Loc.T("ext.lp.continue"), Padding = new Thickness(12, 3, 12, 3) };
        next.SetResourceReference(StyleProperty, "AccentButton");
        next.Click += (_, _) => SelectNext();
        DockPanel.SetDock(next, Dock.Right);
        top.Children.Add(next);
        _overall = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        top.Children.Add(_overall);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var note = new TextBlock { Text = Loc.T("ext.lp.note"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 12 };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(note, Dock.Bottom);
        root.Children.Add(note);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(290) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _lessons = new ListBox { Margin = new Thickness(0, 0, 12, 0) };
        _lessons.SelectionChanged += (_, _) => ShowLesson();
        grid.Children.Add(_lessons);
        _detail = new StackPanel();
        var scroll = new ScrollViewer { Content = _detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(scroll);
        root.Children.Add(grid);
        Content = root;

        Activated += (_, _) => Refresh(); // exercises may have been solved in the main window meanwhile
        Refresh();
        SelectNext();
    }

    public int LessonCount => _lessons.Items.Count;
    public int DoneCount => _path.Lessons.Count(l => _path.Status(l, _read, _solved).Done);

    public void SelectNext()
    {
        var next = _path.NextLesson(_read, _solved) ?? _path.Lessons.LastOrDefault();
        var item = _lessons.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag == next);
        if (item != null) { _lessons.SelectedItem = item; _lessons.ScrollIntoView(item); }
    }

    public void Refresh()
    {
        var selected = SelectedLesson;
        _lessons.Items.Clear();
        int n = 0;
        foreach (var l in _path.Lessons)
        {
            n++;
            var st = _path.Status(l, _read, _solved);
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run((st.Done ? "✔ " : $"{n}. ") + l.Title));
            var pct = new System.Windows.Documents.Run("   " + st.Percent + " %") { FontSize = 11 };
            pct.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, st.Done ? "Sev.Success" : "Fg.Subtle");
            text.Inlines.Add(pct);
            var item = new ListBoxItem { Content = text, Tag = l, Padding = new Thickness(6, 4, 6, 4) };
            _lessons.Items.Add(item);
            if (l == selected) _lessons.SelectedItem = item;
        }
        _overall.Text = Loc.T("ext.lp.overall", DoneCount, _path.Lessons.Count);
        ShowLesson();
    }

    private void ShowLesson()
    {
        _detail.Children.Clear();
        var l = SelectedLesson;
        if (l == null) return;
        var st = _path.Status(l, _read, _solved);
        _detail.Children.Add(new TextBlock { Text = l.Title.ToString(), FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        _detail.Children.Add(new TextBlock { Text = l.Goal.ToString(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) });
        _detail.Children.Add(new ProgressBar { Value = st.Percent, Maximum = 100, Height = 8, Margin = new Thickness(0, 0, 0, 4) });
        _detail.Children.Add(Subtle(Loc.T("ext.lp.progress", st.TopicsRead, st.TopicsTotal, st.ExercisesSolved, st.ExercisesTotal)));

        _detail.Children.Add(Heading(Loc.T("ext.lp.read")));
        foreach (var id in l.Topics)
        {
            var topic = _kb.GetTopic(id);
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var open = new Button { Content = Loc.T("ext.lp.openTopic"), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0) };
            string topicId = id;
            open.Click += (_, _) => { MarkRead(topicId, true); _showTopic(topicId); };
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
            var check = new CheckBox { Content = topic?.Title.ToString() ?? id, IsChecked = _read.Contains(id, StringComparer.OrdinalIgnoreCase), VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("ext.lp.readTip") };
            check.Click += (_, _) => MarkRead(topicId, check.IsChecked == true);
            row.Children.Add(check);
            _detail.Children.Add(row);
        }

        if (l.Examples.Count > 0)
        {
            _detail.Children.Add(Heading(Loc.T("ext.lp.look")));
            foreach (var exId in l.Examples)
            {
                var ex = _catalog.Examples.FirstOrDefault(x => string.Equals(x.Id, exId, StringComparison.OrdinalIgnoreCase));
                if (ex == null) continue;
                var file = ex.Files.FirstOrDefault(f => f.Kind == "correct" && f.Exists) ?? ex.Files.FirstOrDefault(f => f.Exists);
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var open = new Button { Content = Loc.T("ext.lp.openExample"), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0), IsEnabled = file != null };
                open.Click += (_, _) => { if (file != null) _openFile(file.FullPath); };
                DockPanel.SetDock(open, Dock.Right);
                row.Children.Add(open);
                row.Children.Add(new TextBlock { Text = ex.Title + (file != null ? "  (" + file.File + ")" : ""), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                _detail.Children.Add(row);
            }
        }

        if (l.Exercises.Count > 0)
        {
            _detail.Children.Add(Heading(Loc.T("ext.lp.practice")));
            foreach (var key in l.Exercises)
            {
                var f = LearningPath.FindExercise(_catalog, key);
                bool solved = _solved.Contains(key, StringComparer.OrdinalIgnoreCase);
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var open = new Button { Content = Loc.T("ext.ex.openAsExercise"), Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(8, 0, 0, 0), IsEnabled = f != null };
                open.Click += (_, _) => { if (f != null) _startExercise(f); };
                DockPanel.SetDock(open, Dock.Right);
                row.Children.Add(open);
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                var mark = new System.Windows.Documents.Run(solved ? "✔ " : "○ ");
                mark.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, solved ? "Sev.Success" : "Fg.Subtle");
                text.Inlines.Add(mark);
                text.Inlines.Add(new System.Windows.Documents.Run((f?.Example.Title.ToString() ?? key) + " – " + (f?.File ?? "")));
                row.Children.Add(text);
                _detail.Children.Add(row);
            }
            _detail.Children.Add(Subtle(Loc.T("ext.lp.exerciseNote")));
        }
    }

    /// <summary>Marks a topic as read (also used by the self-test).</summary>
    public void MarkRead(string topicId, bool read)
    {
        bool has = _read.Contains(topicId, StringComparer.OrdinalIgnoreCase);
        if (read && !has) _read.Add(topicId);
        else if (!read && has) foreach (var x in _read.Where(t => string.Equals(t, topicId, StringComparison.OrdinalIgnoreCase)).ToList()) _read.Remove(x);
        else return;
        _saveProgress();
        Dispatcher.BeginInvoke(Refresh);
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(0, 14, 0, 4) };

    private static TextBlock Subtle(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        return t;
    }
}
