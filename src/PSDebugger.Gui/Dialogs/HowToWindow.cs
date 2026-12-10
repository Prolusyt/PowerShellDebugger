using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PSDebugger.Core.Learning;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// "Wie mache ich …?": type a task in plain words ("Dateien größer als 1 MB", "CSV einlesen") and get
/// a matching code snippet from the built-in recipes, the reference and the cheat sheet. Works offline;
/// nothing is run, the snippet is only copied or inserted into the editor.
/// </summary>
public sealed class HowToWindow : Window
{
    private readonly HowToIndex _index;
    private readonly Action<string> _insert;
    private readonly Action<string> _showTopic;
    private readonly TextBox _query = new() { FontSize = 15, Padding = new Thickness(4, 3, 4, 3) };
    private readonly ListBox _results = new();
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _explanation = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) };
    private readonly TextBox _code = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 140 };
    private readonly TextBlock _status = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly Button _insertButton, _copyButton, _moreButton;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(180) };

    public int ResultCount => _results.Items.Count;
    public HowToRecipe? SelectedRecipe => (_results.SelectedItem as ListBoxItem)?.Tag as HowToRecipe;

    public HowToWindow(HowToIndex index, Action<string> insert, Action<string> showTopic, string? initialQuery = null)
    {
        _index = index; _insert = insert; _showTopic = showTopic;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("exam.howto.title");
        Width = 1000; Height = 660;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(14) };

        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(new TextBlock { Text = Loc.T("exam.howto.prompt"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        top.Children.Add(_query);
        var hint = new TextBlock { Text = Loc.T("exam.howto.examples"), FontSize = 12, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        top.Children.Add(hint);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var note = new TextBlock { Text = Loc.T("exam.howto.note"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(note, Dock.Bottom);
        root.Children.Add(note);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 220 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 300 });
        grid.Children.Add(_results);
        var splitter = new GridSplitter { Width = 8, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        grid.Children.Add(splitter);

        var detail = new DockPanel();
        var head = new StackPanel();
        head.Children.Add(_title);
        head.Children.Add(_explanation);
        DockPanel.SetDock(head, Dock.Top);
        detail.Children.Add(head);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _insertButton = new Button { Content = Loc.T("exam.howto.insert"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4), ToolTip = Loc.T("exam.howto.insertTip") };
        _insertButton.SetResourceReference(StyleProperty, "AccentButton");
        _insertButton.Click += (_, _) => InsertSelected();
        _copyButton = new Button { Content = Loc.T("exam.howto.copy"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
        _copyButton.Click += (_, _) => CopySelected();
        _moreButton = new Button { Content = Loc.T("exam.howto.more"), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 4) };
        _moreButton.Click += (_, _) => { if (SelectedRecipe?.Topic is { } t) _showTopic(t); };
        buttons.Children.Add(_insertButton);
        buttons.Children.Add(_copyButton);
        buttons.Children.Add(_moreButton);
        var bottom = new StackPanel();
        bottom.Children.Add(buttons);
        bottom.Children.Add(_status);
        DockPanel.SetDock(bottom, Dock.Bottom);
        detail.Children.Add(bottom);
        _code.SetResourceReference(StyleProperty, "CodeBox");
        _code.VerticalContentAlignment = VerticalAlignment.Top;
        _code.SetResourceReference(FontFamilyProperty, "CodeFont");
        detail.Children.Add(_code);
        Grid.SetColumn(detail, 2);
        grid.Children.Add(detail);
        root.Children.Add(grid);
        Content = root;

        _debounce.Tick += (_, _) => { _debounce.Stop(); Search(_query.Text); };
        _query.TextChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
        _query.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Down && _results.Items.Count > 0)
            {
                _results.SelectedIndex = Math.Min(_results.SelectedIndex + 1, _results.Items.Count - 1);
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Up && _results.Items.Count > 0)
            {
                _results.SelectedIndex = Math.Max(_results.SelectedIndex - 1, 0);
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Enter) { _debounce.Stop(); Search(_query.Text); e.Handled = true; }
        };
        _results.SelectionChanged += (_, _) => ShowSelected();
        _results.MouseDoubleClick += (_, _) => InsertSelected();
        Loaded += (_, _) => _query.Focus();

        _query.Text = initialQuery ?? "";
        _debounce.Stop();
        Search(_query.Text);
    }

    /// <summary>Searches and selects the best match (also used by the self-test).</summary>
    public void Search(string query)
    {
        if (_query.Text != query) { _query.Text = query; _debounce.Stop(); }
        _results.Items.Clear();
        foreach (var hit in _index.Search(query, 40))
        {
            var r = hit.Recipe;
            var panel = new StackPanel { Margin = new Thickness(2, 3, 2, 3) };
            var line = new DockPanel();
            var badge = new TextBlock
            {
                Text = Loc.T(r.Source switch { HowToSource.Recipe => "exam.howto.src.recipe", HowToSource.Reference => "exam.howto.src.reference", _ => "exam.howto.src.cheat" }),
                FontSize = 11, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            };
            badge.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
            DockPanel.SetDock(badge, Dock.Right);
            line.Children.Add(badge);
            line.Children.Add(new TextBlock { Text = r.Title.Get(Loc.Language), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(line);
            var firstCode = r.Code.Split('\n').Select(s => s.Trim()).FirstOrDefault(s => s.Length > 0 && !s.StartsWith("$Ordner = ", StringComparison.Ordinal) && !s.StartsWith('#')) ?? "";
            var codeLine = new TextBlock { Text = firstCode, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
            codeLine.SetResourceReference(FontFamilyProperty, "CodeFont");
            codeLine.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
            panel.Children.Add(codeLine);
            _results.Items.Add(new ListBoxItem { Content = panel, Tag = r, ToolTip = r.Title.Get(Loc.Language) });
        }
        if (_results.Items.Count > 0) _results.SelectedIndex = 0;
        else ShowSelected();
        _status.Text = _results.Items.Count == 0 && query.Trim().Length > 0 ? Loc.T("exam.howto.none") : "";
    }

    private void ShowSelected()
    {
        var r = SelectedRecipe;
        _insertButton.IsEnabled = _copyButton.IsEnabled = r != null;
        _moreButton.Visibility = r?.Topic != null ? Visibility.Visible : Visibility.Collapsed;
        _title.Text = r?.Title.Get(Loc.Language) ?? "";
        _explanation.Text = r?.Explanation.Get(Loc.Language) ?? "";
        _code.Text = r?.Code.TrimEnd() ?? "";
    }

    /// <summary>Inserts the selected snippet at the cursor of the current script (one undo step). Nothing is run.</summary>
    public bool InsertSelected()
    {
        var r = SelectedRecipe;
        if (r == null) return false;
        _insert(r.Code);
        _status.Text = Loc.T("exam.howto.inserted");
        return true;
    }

    private void CopySelected()
    {
        var r = SelectedRecipe;
        if (r == null) return;
        try { Clipboard.SetText(r.Code); _status.Text = Loc.T("exam.howto.copied"); }
        catch { _status.Text = Loc.T("exam.howto.copyFailed"); }
    }
}
