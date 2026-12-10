using System.IO;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// "Testdaten-Ordner per Klick": creates a disposable folder with sample files (sizes, dates, extensions,
/// CSV/JSON/XML, names with spaces and umlauts, hidden and read-only files) to try file tasks safely.
/// Only folders created here are ever deleted or refilled.
/// </summary>
public sealed class TestDataWindow : Window
{
    private readonly Action<string> _insertCode;
    private readonly Action<string?> _remember;
    private readonly Action<string> _openInShell;
    private readonly string? _parent;
    private readonly TextBox _path = new() { IsReadOnly = true, FontSize = 13, Padding = new Thickness(4, 3, 4, 3) };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4), FontWeight = FontWeights.SemiBold };
    private readonly TextBox _listing = new() { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.NoWrap };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
    private readonly List<Button> _folderButtons = new();

    public string? Folder { get; private set; }

    /// <param name="parent">null = the program's temp folder (the self-test passes its own folder).</param>
    public TestDataWindow(string? existingFolder, Action<string> insertCode, Action<string?> remember, Action<string> openInShell, string? parent = null)
    {
        _insertCode = insertCode; _remember = remember; _openInShell = openInShell; _parent = parent;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("exam.td.title");
        Width = 760; Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(14) };
        var top = new StackPanel();
        top.Children.Add(new TextBlock { Text = Loc.T("exam.td.intro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        top.Children.Add(new TextBlock { Text = Loc.T("exam.td.path"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 3) });
        _path.SetResourceReference(FontFamilyProperty, "CodeFont");
        top.Children.Add(_path);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button Add(string key, Action click, bool needsFolder = true, string? tip = null)
        {
            var b = new Button { Content = Loc.T(key), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6), ToolTip = tip == null ? null : Loc.T(tip) };
            b.Click += (_, _) =>
            {
                try { click(); }
                catch (Exception ex) { _status.Text = Loc.T("exam.td.error", ex.Message); }
            };
            buttons.Children.Add(b);
            if (needsFolder) _folderButtons.Add(b);
            return b;
        }
        Add("exam.td.insert", () => { if (Folder != null) { _insertCode(VariableLine(Folder)); _status.Text = Loc.T("exam.td.inserted"); } }, tip: "exam.td.insertTip")
            .SetResourceReference(StyleProperty, "AccentButton");
        Add("exam.td.explorer", () => { if (Folder != null) _openInShell(Folder); });
        Add("exam.td.copy", () => { if (Folder != null) { Clipboard.SetText(Folder); _status.Text = Loc.T("exam.td.copied"); } });
        Add("exam.td.refill", () => Refill(), tip: "exam.td.refillTip");
        Add("exam.td.new", () => CreateNew(), needsFolder: false);
        Add("exam.td.delete", () =>
        {
            if (Folder == null) return;
            if (MessageBox.Show(this, Loc.T("exam.td.deleteAsk", Folder), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            DeleteFolder();
        });
        top.Children.Add(buttons);
        top.Children.Add(_summary);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new StackPanel();
        bottom.Children.Add(_status);
        var note = new TextBlock { Text = Loc.T("exam.td.note"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        bottom.Children.Add(note);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        _listing.SetResourceReference(StyleProperty, "CodeBox");
        _listing.VerticalContentAlignment = VerticalAlignment.Top;
        _listing.SetResourceReference(FontFamilyProperty, "CodeFont");
        root.Children.Add(_listing);
        Content = root;

        if (existingFolder != null && Directory.Exists(existingFolder) && TestDataFolder.IsTestDataFolder(existingFolder, _parent))
            Show(existingFolder);
        else
            CreateNew();
    }

    /// <summary>The line inserted into the script: <c>$Ordner = '…'</c>.</summary>
    public static string VariableLine(string folder) => "$Ordner = '" + folder.Replace("'", "''") + "'" + Environment.NewLine;

    public void CreateNew()
    {
        var folder = TestDataFolder.Create(_parent);
        _remember(folder);
        Show(folder);
        _status.Text = Loc.T("exam.td.created");
    }

    public bool Refill()
    {
        if (Folder == null || !TestDataFolder.Recreate(Folder, _parent)) return false;
        Show(Folder);
        _status.Text = Loc.T("exam.td.refilled");
        return true;
    }

    public bool DeleteFolder()
    {
        if (Folder == null || !TestDataFolder.Delete(Folder, _parent)) return false;
        Folder = null;
        _remember(null);
        _path.Text = "";
        _summary.Text = Loc.T("exam.td.deleted");
        _listing.Text = "";
        _status.Text = "";
        foreach (var b in _folderButtons) b.IsEnabled = false;
        return true;
    }

    private void Show(string folder)
    {
        Folder = folder;
        _path.Text = folder;
        var s = TestDataFolder.Describe(folder);
        _summary.Text = Loc.T("exam.td.summary", s.Files, s.Folders, TestDataFolder.FormatSize(s.Bytes));
        var readme = Path.Combine(folder, "LIESMICH.txt");
        string text = string.Join(Environment.NewLine, s.Lines);
        try { if (File.Exists(readme)) text += Environment.NewLine + Environment.NewLine + File.ReadAllText(readme); } catch { }
        _listing.Text = text;
        foreach (var b in _folderButtons) b.IsEnabled = true;
    }
}
