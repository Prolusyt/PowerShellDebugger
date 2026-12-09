using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Manage your own live templates (abbreviation + Tab). Saved only to the user data folder
/// (templates.json). Own templates replace a built-in one with the same abbreviation.
/// </summary>
public sealed class TemplatesWindow : Window
{
    public sealed class Row
    {
        public string Abbreviation { get; set; } = "";
        public string Description { get; set; } = "";
        public string Body { get; set; } = "";
        public override string ToString() => Description.Length > 0 ? $"{Abbreviation}  –  {Description}" : Abbreviation;
    }

    private readonly ObservableCollection<Row> _rows = new();
    private readonly ListBox _list;
    private readonly TextBox _abbr, _desc, _body;
    private readonly TextBlock _error;
    private bool _loading;

    public TemplatesWindow(string? initialBody = null)
    {
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ext.tpl.title");
        Width = 820;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        foreach (var t in LiveTemplates.User)
            _rows.Add(new Row { Abbreviation = t.Abbreviation, Description = t.DescriptionDe, Body = t.Body });

        var root = new DockPanel { Margin = new Thickness(10) };
        var intro = new TextBlock { Text = Loc.T("ext.tpl.intro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(intro);

        var buttons = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var save = new Button { Content = Loc.T("ext.tpl.save"), Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        save.SetResourceReference(StyleProperty, "AccentButton");
        save.Click += (_, _) => { if (Save()) Close(); };
        var cancel = new Button { Content = Loc.T("ext.tpl.cancel"), Padding = new Thickness(14, 3, 14, 3), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(save, Dock.Right);
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        _error = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Sev.Error");
        buttons.Children.Add(_error);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        // left: list + new/copy/delete
        var left = new DockPanel { Width = 260, Margin = new Thickness(0, 0, 10, 0) };
        var listButtons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        Button Btn(string key, RoutedEventHandler h)
        {
            var b = new Button { Content = Loc.T(key), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(8, 2, 8, 2) };
            b.Click += h;
            listButtons.Children.Add(b);
            return b;
        }
        Btn("ext.tpl.new", (_, _) => AddRow(new Row { Abbreviation = UniqueName("meins"), Body = initialBody ?? "$END$" }));
        Btn("ext.tpl.delete", (_, _) => { if (_list.SelectedItem is Row r) { _rows.Remove(r); _list.Items.Refresh(); } });
        var copy = new ComboBox { Width = 240, Margin = new Thickness(0, 4, 0, 0), ToolTip = Loc.T("ext.tpl.copyTip") };
        copy.Items.Add(Loc.T("ext.tpl.copy"));
        foreach (var b in LiveTemplates.BuiltIn) copy.Items.Add(b.Abbreviation + "  –  " + b.Description);
        copy.SelectedIndex = 0;
        copy.SelectionChanged += (_, _) =>
        {
            if (copy.SelectedIndex > 0)
            {
                var t = LiveTemplates.BuiltIn[copy.SelectedIndex - 1];
                AddRow(new Row { Abbreviation = UniqueName(t.Abbreviation), Description = t.Description, Body = t.Body });
                copy.SelectedIndex = 0;
            }
        };
        listButtons.Children.Add(copy);
        DockPanel.SetDock(listButtons, Dock.Bottom);
        left.Children.Add(listButtons);
        _list = new ListBox { ItemsSource = _rows };
        _list.SelectionChanged += (_, _) => ShowSelected();
        left.Children.Add(_list);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left);

        // right: editor for the selected template
        var form = new DockPanel();
        StackPanel Field(string key, TextBox box)
        {
            var p = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            p.Children.Add(new TextBlock { Text = Loc.T(key), Margin = new Thickness(0, 0, 0, 2) });
            p.Children.Add(box);
            return p;
        }
        _abbr = new TextBox();
        _desc = new TextBox();
        var head = new StackPanel();
        head.Children.Add(Field("ext.tpl.abbr", _abbr));
        head.Children.Add(Field("ext.tpl.desc", _desc));
        head.Children.Add(new TextBlock { Text = Loc.T("ext.tpl.body"), Margin = new Thickness(0, 0, 0, 2) });
        DockPanel.SetDock(head, Dock.Top);
        form.Children.Add(head);
        var hint = new TextBlock { Text = Loc.T("ext.tpl.bodyHint"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(hint, Dock.Bottom);
        form.Children.Add(hint);
        _body = new TextBox { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        _body.SetResourceReference(FontFamilyProperty, "CodeFont");
        form.Children.Add(_body);
        root.Children.Add(form);
        Content = root;

        _abbr.TextChanged += (_, _) => Store();
        _desc.TextChanged += (_, _) => Store();
        _body.TextChanged += (_, _) => Store();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };

        if (initialBody != null) AddRow(new Row { Abbreviation = UniqueName("meins"), Body = initialBody });
        else if (_rows.Count > 0) _list.SelectedIndex = 0;
        ShowSelected();
    }

    /// <summary>The templates as currently edited (also used by the self-test).</summary>
    public IReadOnlyList<Row> Rows => _rows;

    public void AddRow(Row r)
    {
        _rows.Add(r);
        _list.SelectedItem = r;
        _abbr.Focus();
        _abbr.SelectAll();
    }

    private string UniqueName(string baseName)
    {
        var name = baseName;
        for (int i = 2; _rows.Any(r => string.Equals(r.Abbreviation, name, StringComparison.OrdinalIgnoreCase)); i++) name = baseName + i;
        return name;
    }

    private void ShowSelected()
    {
        _loading = true;
        var r = _list.SelectedItem as Row;
        _abbr.IsEnabled = _desc.IsEnabled = _body.IsEnabled = r != null;
        _abbr.Text = r?.Abbreviation ?? "";
        _desc.Text = r?.Description ?? "";
        _body.Text = (r?.Body ?? "").Replace("\n", Environment.NewLine);
        _loading = false;
    }

    private void Store()
    {
        if (_loading || _list.SelectedItem is not Row r) return;
        r.Abbreviation = _abbr.Text.Trim();
        r.Description = _desc.Text.Trim();
        r.Body = _body.Text.Replace("\r\n", "\n");
        _error.Text = "";
        var index = _list.SelectedIndex;
        _list.Items.Refresh();
        _list.SelectedIndex = index;
    }

    /// <summary>Validates and writes templates.json. Returns false (and shows why) when something is wrong.</summary>
    public bool Save()
    {
        foreach (var r in _rows)
        {
            if (!LiveTemplates.IsValidAbbreviation(r.Abbreviation)) { _list.SelectedItem = r; _error.Text = Loc.T("ext.tpl.badAbbr", r.Abbreviation); return false; }
            if (r.Body.Trim().Length == 0) { _list.SelectedItem = r; _error.Text = Loc.T("ext.tpl.emptyBody", r.Abbreviation); return false; }
            if (_rows.Count(x => string.Equals(x.Abbreviation, r.Abbreviation, StringComparison.OrdinalIgnoreCase)) > 1) { _list.SelectedItem = r; _error.Text = Loc.T("ext.tpl.duplicate", r.Abbreviation); return false; }
        }
        try
        {
            LiveTemplates.SaveUser(_rows.Select(r => new LiveTemplate(r.Abbreviation, r.Description, r.Description, r.Body, IsUser: true)));
            return true;
        }
        catch (Exception ex) { _error.Text = ex.Message; return false; }
    }
}
