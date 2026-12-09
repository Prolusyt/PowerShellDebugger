using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

public enum QuickOpenMode { All, Files, Symbols, Actions, Recent }

/// <summary>One entry of the quick-open popup: file, symbol or action. Choosing it never runs a script by itself.</summary>
public sealed record QuickOpenEntry(QuickOpenMode Kind, string Title, string Detail, string Glyph, Action Run, bool Recent = false);

/// <summary>"Search everywhere" / "Go to file" / "Go to symbol" / "Find action" / "Recent files" in one popup (like IntelliJ).</summary>
public sealed class QuickOpenWindow : Window
{
    private readonly List<QuickOpenEntry> _all;
    private readonly TextBox _box;
    private readonly ListBox _list;
    private readonly TabControl _tabs;
    private QuickOpenMode _mode;
    private QuickOpenEntry? _chosen;

    private static readonly QuickOpenMode[] Modes = { QuickOpenMode.All, QuickOpenMode.Files, QuickOpenMode.Symbols, QuickOpenMode.Actions, QuickOpenMode.Recent };

    private QuickOpenWindow(QuickOpenMode mode, List<QuickOpenEntry> entries, string initial)
    {
        _all = entries;
        _mode = mode;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ide.cmd.searchEverywhere");
        Width = 680;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(10) };
        _tabs = new TabControl { BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 0, 6) };
        foreach (var m in Modes) _tabs.Items.Add(new TabItem { Header = Loc.T("ide.quick." + m.ToString().ToLowerInvariant()), Tag = m });
        _tabs.SelectedIndex = Array.IndexOf(Modes, mode);
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource != _tabs || _tabs.SelectedItem is not TabItem { Tag: QuickOpenMode m }) return;
            _mode = m;
            Filter();
            _box!.Focus();
        };
        DockPanel.SetDock(_tabs, Dock.Top);
        root.Children.Add(_tabs);

        _box = new TextBox { Text = initial, Margin = new Thickness(0, 0, 0, 6), FontSize = 14 };
        _box.SetResourceReference(StyleProperty, "CodeBox");
        _box.AcceptsReturn = false;
        _box.AcceptsTab = false;
        _box.TextWrapping = TextWrapping.NoWrap;
        _box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _box.TextChanged += (_, _) => Filter();
        DockPanel.SetDock(_box, Dock.Top);
        root.Children.Add(_box);

        var hint = new TextBlock { Text = Loc.T("ide.quick.hint"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(hint, Dock.Bottom);
        root.Children.Add(hint);

        _list = new ListBox { BorderThickness = new Thickness(0) };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        _list.MouseDoubleClick += (_, _) => Accept();
        root.Children.Add(_list);
        Content = root;

        PreviewKeyDown += OnKey;
        Loaded += (_, _) => { Filter(); _box.Focus(); _box.SelectAll(); };
    }

    public static QuickOpenEntry? Show(Window owner, QuickOpenMode mode, List<QuickOpenEntry> entries, string initial = "")
    {
        var w = new QuickOpenWindow(mode, entries, initial) { Owner = owner };
        w.ShowDialog();
        return w._chosen;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); e.Handled = true; break;
            case Key.Enter: Accept(); e.Handled = true; break;
            case Key.Down: Move(+1); e.Handled = true; break;
            case Key.Up: Move(-1); e.Handled = true; break;
            case Key.PageDown: Move(+10); e.Handled = true; break;
            case Key.PageUp: Move(-10); e.Handled = true; break;
            case Key.Tab:
                int i = (_tabs.SelectedIndex + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1) + Modes.Length) % Modes.Length;
                _tabs.SelectedIndex = i;
                e.Handled = true;
                break;
        }
    }

    private void Move(int delta)
    {
        if (_list.Items.Count == 0) return;
        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + delta, 0, _list.Items.Count - 1);
        _list.ScrollIntoView(_list.SelectedItem);
    }

    private void Accept()
    {
        if (_list.SelectedItem is ListBoxItem { Tag: QuickOpenEntry entry }) { _chosen = entry; Close(); }
    }

    private IEnumerable<QuickOpenEntry> InMode() => _mode switch
    {
        QuickOpenMode.All => _all,
        QuickOpenMode.Recent => _all.Where(e => e.Recent),
        _ => _all.Where(e => e.Kind == _mode),
    };

    private void Filter()
    {
        var query = _box.Text.Trim();
        var scored = new List<(QuickOpenEntry e, int score)>();
        foreach (var e in InMode())
        {
            int s = Score(query, e.Title);
            if (s < 0 && query.Length > 0) s = Score(query, e.Detail) is >= 0 and var d ? d / 4 : -1;
            if (s >= 0) scored.Add((e, s + (e.Recent ? 5 : 0)));
        }
        var ordered = (query.Length == 0 ? scored : scored.OrderByDescending(x => x.score).ToList()).Take(300).ToList();
        _list.Items.Clear();
        string? lastGroup = null;
        foreach (var (e, _) in ordered)
        {
            if (_mode == QuickOpenMode.All && query.Length == 0)
            {
                var group = Loc.T("ide.quick." + e.Kind.ToString().ToLowerInvariant());
                if (group != lastGroup)
                {
                    var header = new ListBoxItem { Content = group, IsEnabled = false, FontWeight = FontWeights.SemiBold, Focusable = false };
                    _list.Items.Add(header);
                    lastGroup = group;
                }
            }
            _list.Items.Add(Row(e));
        }
        _list.SelectedIndex = _list.Items.OfType<ListBoxItem>().ToList().FindIndex(i => i.Tag is QuickOpenEntry);
        if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
    }

    private static ListBoxItem Row(QuickOpenEntry e)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var g = new TextBlock { Text = e.Glyph, Margin = new Thickness(0, 0, 8, 0), FontSize = 12 };
        g.SetResourceReference(StyleProperty, "Glyph");
        g.SetResourceReference(TextBlock.ForegroundProperty, e.Kind == QuickOpenMode.Actions ? "Syntax.Keyword" : e.Kind == QuickOpenMode.Symbols ? "Syntax.Command" : "Fg.Subtle");
        var t = new TextBlock { Text = e.Title, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var d = new TextBlock { Text = e.Detail, Margin = new Thickness(12, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Center };
        d.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        Grid.SetColumn(t, 1);
        Grid.SetColumn(d, 2);
        grid.Children.Add(g);
        grid.Children.Add(t);
        grid.Children.Add(d);
        return new ListBoxItem { Content = grid, Tag = e, ToolTip = e.Detail.Length > 0 ? e.Detail : null };
    }

    /// <summary>
    /// Fuzzy match like IntelliJ: all query characters in order; bonus for a contiguous match,
    /// a match at the start and at word/camel-case boundaries. -1 = no match.
    /// </summary>
    public static int Score(string query, string text)
    {
        if (query.Length == 0) return 0;
        int idx = text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0) return 1000 - idx * 2 + (idx == 0 ? 500 : 0) - (text.Length - query.Length);
        int score = 0, ti = 0, last = -2;
        foreach (char qc in query)
        {
            if (char.IsWhiteSpace(qc)) continue;
            int found = -1;
            for (int i = ti; i < text.Length; i++)
                if (char.ToLowerInvariant(text[i]) == char.ToLowerInvariant(qc)) { found = i; break; }
            if (found < 0) return -1;
            bool boundary = found == 0 || !char.IsLetterOrDigit(text[found - 1]) || (char.IsUpper(text[found]) && char.IsLower(text[found - 1]));
            score += boundary ? 30 : 5;
            if (found == last + 1) score += 15;
            last = found;
            ti = found + 1;
        }
        return score;
    }
}
