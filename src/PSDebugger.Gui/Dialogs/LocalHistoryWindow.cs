using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Tools;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Earlier saved versions of a file: list, differences to the current editor text, restore into the
/// editor (one undoable step, the file itself is only written when you save).
/// </summary>
public sealed class LocalHistoryWindow : Window
{
    public sealed class Row
    {
        public required LocalHistoryEntry Entry { get; init; }
        public string Text { get; init; } = "";
        public override string ToString() => Text;
    }

    private readonly Func<string> _currentText;
    private readonly Action<string> _restore;
    private readonly Action<string, string> _compare;
    private readonly ListBox _list;
    private readonly TextBox _diff;
    private readonly Button _restoreButton, _compareButton;

    public LocalHistoryWindow(string filePath, Func<string> currentText, Action<string> restore, Action<string, string> compare)
    {
        _currentText = currentText;
        _restore = restore;
        _compare = compare;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ext.lh.title", System.IO.Path.GetFileName(filePath));
        Width = 940;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(10) };
        var intro = new TextBlock { Text = Loc.T("ext.lh.intro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(intro, Dock.Top);
        root.Children.Add(intro);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _restoreButton = new Button { Content = Loc.T("ext.lh.restore"), Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0), ToolTip = Loc.T("ext.lh.restoreTip") };
        _restoreButton.SetResourceReference(StyleProperty, "AccentButton");
        _restoreButton.Click += (_, _) => RestoreSelected();
        _compareButton = new Button { Content = Loc.T("ext.lh.compare"), Padding = new Thickness(12, 3, 12, 3) };
        _compareButton.Click += (_, _) => { if (Selected is { } r) _compare(r.Entry.ReadText(), r.Text); };
        buttons.Children.Add(_restoreButton);
        buttons.Children.Add(_compareButton);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        _list = new ListBox { Width = 300, Margin = new Thickness(0, 0, 10, 0) };
        _list.SelectionChanged += (_, _) => ShowSelected();
        DockPanel.SetDock(_list, Dock.Left);
        root.Children.Add(_list);
        _diff = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        _diff.SetResourceReference(FontFamilyProperty, "CodeFont");
        root.Children.Add(_diff);
        Content = root;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };

        var current = currentText();
        foreach (var e in LocalHistory.List(filePath))
        {
            string text;
            try
            {
                var d = TextDiff.Compare(e.ReadText(), current);
                text = $"{e.Time.ToString("g", Loc.Culture)}   {LabelText(e.Label)}   " + (d.Identical ? Loc.T("ext.lh.same") : $"+{d.Added} −{d.Removed}");
            }
            catch { text = e.Time.ToString("g", Loc.Culture) + "   ?"; }
            _list.Items.Add(new Row { Entry = e, Text = text });
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        else _diff.Text = Loc.T("ext.lh.empty");
        UpdateButtons();
    }

    public int Count => _list.Items.Count;
    private Row? Selected => _list.SelectedItem as Row;

    public static string LabelText(string label) => label switch
    {
        LocalHistory.LabelSaved => Loc.T("ext.lh.label.saved"),
        LocalHistory.LabelOriginal => Loc.T("ext.lh.label.original"),
        LocalHistory.LabelBeforeRestore => Loc.T("ext.lh.label.beforeRestore"),
        LocalHistory.LabelBeforeReload => Loc.T("ext.lh.label.beforeReload"),
        _ => label,
    };

    private void ShowSelected()
    {
        UpdateButtons();
        if (Selected is not { } r) return;
        try
        {
            var d = TextDiff.Compare(r.Entry.ReadText(), _currentText());
            _diff.Text = d.Identical ? Loc.T("ext.lh.sameLong") : d.ToUnified(3, Loc.T("ext.lh.thisVersion"), Loc.T("ext.lh.editorNow"));
        }
        catch (Exception ex) { _diff.Text = ex.Message; }
    }

    private void UpdateButtons() => _restoreButton.IsEnabled = _compareButton.IsEnabled = Selected != null;

    /// <summary>Puts the selected version into the editor (also used by the self-test).</summary>
    public bool RestoreSelected()
    {
        if (Selected is not { } r) return false;
        try { _restore(r.Entry.ReadText()); Close(); return true; }
        catch (Exception ex) { _diff.Text = ex.Message; return false; }
    }

    public void Select(int index) { if (index >= 0 && index < _list.Items.Count) _list.SelectedIndex = index; }
}
