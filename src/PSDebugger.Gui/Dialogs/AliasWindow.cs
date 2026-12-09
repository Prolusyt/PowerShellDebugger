using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Searchable table of all aliases (short forms) such as gps, gsv, select, ?, %:
/// alias → command, description, and whether it exists in Windows PowerShell 5.1 / PowerShell 7.
/// Inserting text into the editor is the only action; nothing is executed.
/// </summary>
public sealed class AliasWindow : Window
{
    private readonly TextBox _box;
    private readonly ListView _list;
    private readonly TextBlock _count;
    private readonly Action<string> _insert;
    private readonly Action<string> _help;

    public AliasWindow(Action<string> insertAtCaret, Action<string> showHelp, string? initial = null)
    {
        _insert = insertAtCaret;
        _help = showHelp;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ide.alias.title");
        Width = 760;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(10) };
        var intro = new TextBlock { Text = Loc.T("ide.alias.intro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(intro);

        _box = new TextBox { Text = initial ?? "", Margin = new Thickness(0, 0, 0, 6), FontSize = 14, ToolTip = Loc.T("ide.alias.searchTip") };
        _box.SetResourceReference(StyleProperty, "CodeBox");
        _box.AcceptsReturn = false;
        _box.TextWrapping = TextWrapping.NoWrap;
        _box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _box.TextChanged += (_, _) => Filter();
        DockPanel.SetDock(_box, Dock.Top);
        root.Children.Add(_box);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button Btn(string key, RoutedEventHandler h)
        {
            var b = new Button { Content = Loc.T(key), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(10, 3, 10, 3) };
            b.Click += h;
            buttons.Children.Add(b);
            return b;
        }
        Btn("ide.alias.insertShort", (_, _) => { if (Selected is { } e) _insert(e.Alias); });
        Btn("ide.alias.insertFull", (_, _) => { if (Selected is { } e) _insert(e.Command); });
        Btn("ide.alias.help", (_, _) => { if (Selected is { } e) _help(e.Command); });
        _count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        _count.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        buttons.Children.Add(_count);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var view = new GridView();
        GridViewColumn Col(string key, string path, double width) { var c = new GridViewColumn { Header = Loc.T(key), DisplayMemberBinding = new System.Windows.Data.Binding(path), Width = width }; view.Columns.Add(c); return c; }
        Col("ide.alias.colAlias", nameof(Row.Alias), 90);
        Col("ide.alias.colCommand", nameof(Row.Command), 190);
        Col("ide.alias.colVersions", nameof(Row.Versions), 70);
        Col("ide.alias.colSynopsis", nameof(Row.Synopsis), 360);
        _list = new ListView { View = view };
        _list.MouseDoubleClick += (_, _) => { if (Selected is { } e) _insert(e.Alias); };
        root.Children.Add(_list);
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key is Key.Down or Key.Up && _box.IsKeyboardFocused && _list.Items.Count > 0)
            {
                _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, _list.Items.Count - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && Selected is { } sel)
            {
                _insert(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? sel.Command : sel.Alias);
                e.Handled = true;
            }
        };
        Loaded += (_, _) => { Filter(); _box.Focus(); _box.SelectAll(); };
    }

    /// <summary>One table row (public properties for the bindings).</summary>
    public sealed record Row(string Alias, string Command, string Versions, string Synopsis);

    private Row? Selected => _list.SelectedItem as Row;

    /// <summary>Number of rows currently shown (used by the self-test).</summary>
    public int RowCount => _list.Items.Count;
    public string? FirstAlias => (_list.Items.Count > 0 ? _list.Items[0] as Row : null)?.Alias;

    public void SetSearch(string text) { _box.Text = text; Filter(); }

    private void Filter()
    {
        var rows = ShortForms.List(_box.Text).Select(e => new Row(e.Alias, e.Command,
            e.In51 && e.In7 ? "5.1 + 7" : e.In51 ? "5.1" : "7", e.Synopsis ?? "")).ToList();
        _list.ItemsSource = rows;
        if (rows.Count > 0) _list.SelectedIndex = 0;
        _count.Text = Loc.T("ide.alias.count", rows.Count);
    }
}
