using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

public sealed record FindInFilesOptions(string Query, string Folder, bool Regex, bool MatchCase, bool WholeWord);

/// <summary>Input for "find in files". Only reads files; nothing is changed.</summary>
public sealed class FindInFilesDialog : Window
{
    private readonly TextBox _query, _folder;
    private readonly CheckBox _regex, _case, _word;

    private FindInFilesDialog(string folder, string query, bool regex, bool matchCase, bool wholeWord)
    {
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ide.cmd.findInFiles");
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = Loc.T("ide.find.query"), Margin = new Thickness(0, 0, 0, 4) });
        _query = Box(query);
        panel.Children.Add(_query);

        var opts = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        _case = new CheckBox { Content = Loc.T("ide.find.matchCase"), IsChecked = matchCase, Margin = new Thickness(0, 0, 16, 0) };
        _word = new CheckBox { Content = Loc.T("ide.find.wholeWord"), IsChecked = wholeWord, Margin = new Thickness(0, 0, 16, 0) };
        _regex = new CheckBox { Content = Loc.T("ide.find.regex"), IsChecked = regex };
        opts.Children.Add(_case);
        opts.Children.Add(_word);
        opts.Children.Add(_regex);
        panel.Children.Add(opts);

        panel.Children.Add(new TextBlock { Text = Loc.T("ide.find.folder"), Margin = new Thickness(0, 12, 0, 4) });
        var folderRow = new DockPanel();
        var browse = new Button { Content = "…", MinWidth = 36, Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(_folder!.Text) ? _folder.Text : "" };
            if (dlg.ShowDialog(this) == true) _folder.Text = dlg.FolderName;
        };
        DockPanel.SetDock(browse, Dock.Right);
        folderRow.Children.Add(browse);
        _folder = Box(folder);
        folderRow.Children.Add(_folder);
        panel.Children.Add(folderRow);

        var note = new TextBlock { Text = Loc.T("ide.find.note"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        panel.Children.Add(note);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Loc.T("ide.find.search"), IsDefault = true, MinWidth = 90 };
        ok.SetResourceReference(StyleProperty, "AccentButton");
        ok.Click += (_, _) =>
        {
            if (_query.Text.Length == 0) { _query.Focus(); return; }
            if (!Directory.Exists(_folder.Text)) { MessageBox.Show(this, Loc.T("ide.project.missing", _folder.Text), Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            if (_regex.IsChecked == true)
            {
                try { _ = new System.Text.RegularExpressions.Regex(_query.Text); }
                catch (ArgumentException ex) { MessageBox.Show(this, Loc.T("ide.find.badRegex", ex.Message), Title, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            }
            DialogResult = true;
        };
        var cancel = new Button { Content = Loc.T("gui.common.cancel"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => { _query.Focus(); _query.SelectAll(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; } };
    }

    private static TextBox Box(string text)
    {
        var b = new TextBox { Text = text };
        b.SetResourceReference(StyleProperty, "CodeBox");
        b.AcceptsReturn = false;
        b.AcceptsTab = false;
        b.TextWrapping = TextWrapping.NoWrap;
        b.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        b.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
        return b;
    }

    public static FindInFilesOptions? Ask(Window owner, string folder, string query, bool regex, bool matchCase, bool wholeWord)
    {
        var dlg = new FindInFilesDialog(folder, query, regex, matchCase, wholeWord) { Owner = owner };
        if (dlg.ShowDialog() != true) return null;
        return new FindInFilesOptions(dlg._query.Text, dlg._folder.Text, dlg._regex.IsChecked == true, dlg._case.IsChecked == true, dlg._word.IsChecked == true);
    }
}
