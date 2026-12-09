using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using ICSharpCode.AvalonEdit;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Non-modal find/replace window. Works on whichever editor tab is active.
/// "Replace all" is a single undo step.
/// </summary>
public sealed class FindReplaceDialog : Window
{
    private readonly Func<TextEditor?> _editor;
    private readonly TextBox _find, _replace;
    private readonly CheckBox _case, _word, _regex, _selection;
    private readonly TextBlock _status;

    public FindReplaceDialog(Func<TextEditor?> editor)
    {
        _editor = editor;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("gui.find.title");
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var grid = new Grid { Margin = new Thickness(14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < 5; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        UIElement At(UIElement e, int row, int col, int span = 1)
        {
            Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetColumnSpan(e, span);
            grid.Children.Add(e);
            return e;
        }

        At(new TextBlock { Text = Loc.T("gui.find.find"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) }, 0, 0);
        _find = new TextBox { Margin = new Thickness(0, 0, 8, 6) };
        _find.SetResourceReference(StyleProperty, "CodeBox");
        SingleLine(_find);
        At(_find, 0, 1);
        At(new TextBlock { Text = Loc.T("gui.find.replaceWith"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 6) }, 1, 0);
        _replace = new TextBox { Margin = new Thickness(0, 0, 8, 6) };
        _replace.SetResourceReference(StyleProperty, "CodeBox");
        SingleLine(_replace);
        At(_replace, 1, 1);

        var options = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        _case = new CheckBox { Content = Loc.T("gui.find.matchCase"), Margin = new Thickness(0, 0, 12, 0) };
        _word = new CheckBox { Content = Loc.T("gui.find.wholeWord"), Margin = new Thickness(0, 0, 12, 0) };
        _regex = new CheckBox { Content = Loc.T("gui.find.regex"), Margin = new Thickness(0, 0, 12, 0) };
        _selection = new CheckBox { Content = Loc.T("gui.find.inSelection") };
        options.Children.Add(_case); options.Children.Add(_word); options.Children.Add(_regex); options.Children.Add(_selection);
        At(options, 2, 1);

        var buttons = new StackPanel();
        Button Btn(string key, RoutedEventHandler h, bool accent = false)
        {
            var b = new Button { Content = Loc.T(key), Margin = new Thickness(0, 0, 0, 6), MinWidth = 130 };
            if (accent) b.SetResourceReference(StyleProperty, "AccentButton");
            b.Click += h;
            buttons.Children.Add(b);
            return b;
        }
        Btn("gui.find.next", (_, _) => FindNext(forward: true), accent: true).IsDefault = true;
        Btn("gui.find.previous", (_, _) => FindNext(forward: false));
        Btn("gui.find.replace", (_, _) => ReplaceOne());
        Btn("gui.find.replaceAll", (_, _) => ReplaceAll());
        Btn("gui.common.close", (_, _) => Close()).IsCancel = true;
        Grid.SetRowSpan(buttons, 4);
        At(buttons, 0, 2);

        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        At(_status, 3, 0, 3);

        Content = grid;
        Loaded += (_, _) => { _find.Focus(); _find.SelectAll(); };
    }

    public string FindText
    {
        get => _find.Text;
        set => _find.Text = value;
    }

    private Regex? BuildRegex()
    {
        if (string.IsNullOrEmpty(_find.Text)) return null;
        var pattern = _regex.IsChecked == true ? _find.Text : Regex.Escape(_find.Text);
        if (_word.IsChecked == true) pattern = @"\b" + pattern + @"\b";
        var opts = RegexOptions.Multiline | (_case.IsChecked == true ? RegexOptions.None : RegexOptions.IgnoreCase);
        try { return new Regex(pattern, opts, TimeSpan.FromSeconds(2)); }
        catch (ArgumentException ex) { _status.Text = Loc.T("gui.find.badRegex", ex.Message); return null; }
    }

    private (int start, int end) Range(TextEditor ed) =>
        _selection.IsChecked == true && ed.SelectionLength > 0 ? (ed.SelectionStart, ed.SelectionStart + ed.SelectionLength) : (0, ed.Document.TextLength);

    private bool FindNext(bool forward)
    {
        var ed = _editor();
        var rx = BuildRegex();
        if (ed == null || rx == null) return false;
        var text = ed.Text;
        try
        {
            Match? m = null;
            if (forward)
            {
                int from = ed.SelectionLength > 0 ? ed.SelectionStart + ed.SelectionLength : ed.CaretOffset;
                m = rx.Match(text, Math.Min(from, text.Length));
                if (!m.Success) m = rx.Match(text, 0);
            }
            else
            {
                int before = ed.SelectionLength > 0 ? ed.SelectionStart : ed.CaretOffset;
                var all = rx.Matches(text).Cast<Match>().ToList();
                m = all.LastOrDefault(x => x.Index < before) ?? all.LastOrDefault();
            }
            if (m == null || !m.Success) { _status.Text = Loc.T("gui.find.notFound", _find.Text); return false; }
            ed.Select(m.Index, m.Length);
            var loc = ed.Document.GetLocation(m.Index);
            ed.ScrollTo(loc.Line, loc.Column);
            _status.Text = Loc.T("gui.common.lineN", loc.Line);
            return true;
        }
        catch (RegexMatchTimeoutException) { _status.Text = Loc.T("gui.find.timeout"); return false; }
    }

    private void ReplaceOne()
    {
        var ed = _editor();
        var rx = BuildRegex();
        if (ed == null || rx == null) return;
        if (ed.SelectionLength > 0)
        {
            var m = rx.Match(ed.SelectedText);
            if (m.Success && m.Index == 0 && m.Length == ed.SelectionLength)
            {
                var replacement = _regex.IsChecked == true ? m.Result(_replace.Text) : _replace.Text;
                ed.Document.Replace(ed.SelectionStart, ed.SelectionLength, replacement);
            }
        }
        FindNext(forward: true);
    }

    private void ReplaceAll()
    {
        var ed = _editor();
        var rx = BuildRegex();
        if (ed == null || rx == null) return;
        var (start, end) = Range(ed);
        try
        {
            var matches = rx.Matches(ed.Text.Substring(0, end), start).Cast<Match>().Where(m => m.Index + m.Length <= end).ToList();
            if (matches.Count == 0) { _status.Text = Loc.T("gui.find.notFound", _find.Text); return; }
            using (ed.Document.RunUpdate())
            {
                foreach (var m in matches.AsEnumerable().Reverse())
                    ed.Document.Replace(m.Index, m.Length, _regex.IsChecked == true ? m.Result(_replace.Text) : _replace.Text);
            }
            _status.Text = Loc.T("gui.find.replacedCount", matches.Count);
        }
        catch (RegexMatchTimeoutException) { _status.Text = Loc.T("gui.find.timeout"); }
    }

    /// <summary>CodeBox is a multi-line style; these inputs are single-line so that Enter confirms.</summary>
    private static void SingleLine(TextBox box)
    {
        box.AcceptsReturn = false;
        box.AcceptsTab = false;
        box.TextWrapping = TextWrapping.NoWrap;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        box.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
    }
}
