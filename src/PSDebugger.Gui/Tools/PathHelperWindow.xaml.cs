using System.IO;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Tools;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Explains a path the way PowerShell sees it (<see cref="PathHelper.Analyze"/>): absolute or
/// relative, resolved path, existence, typical mistakes and ready-to-copy snippets. Only reads the
/// file system; never creates or changes anything.
/// </summary>
public partial class PathHelperWindow : ToolWindow
{
    private readonly Debouncer _debounce;
    private int _version;
    private bool _ready;

    public PathHelperWindow(string? baseDirectory = null, string? path = null)
    {
        InitializeComponent();
        BaseBox.Text = !string.IsNullOrWhiteSpace(baseDirectory) ? baseDirectory : Environment.CurrentDirectory;
        PathBox.Text = path ?? "";
        PathBox.CaretIndex = PathBox.Text.Length;
        _debounce = new Debouncer(250, () => _ = UpdateAsync());

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(() => _ = UpdateAsync());
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => { Loc.LanguageChanged -= onLanguage; _debounce.Stop(); };
        _ready = true;
        _ = UpdateAsync();
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) { if (_ready) _debounce.Trigger(); }

    private void OnExample(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string example }) return;
        PathBox.Text = example;
        PathBox.CaretIndex = example.Length;
        PathBox.Focus();
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("tools.path.browseTitle") };
        try
        {
            if (Directory.Exists(BaseBox.Text.Trim())) dialog.InitialDirectory = BaseBox.Text.Trim();
        }
        catch (ArgumentException) { /* invalid characters: start anywhere */ }
        if (dialog.ShowDialog(this) == true) BaseBox.Text = dialog.FolderName;
    }

    private async Task UpdateAsync()
    {
        _debounce.Stop();
        var version = ++_version;
        var input = PathBox.Text;
        var baseDir = BaseBox.Text.Trim();
        if (input.Trim().Length == 0)
        {
            EmptyHint.Visibility = Visibility.Visible;
            ResultPanel.Visibility = Visibility.Collapsed;
            return;
        }
        EmptyHint.Visibility = Visibility.Collapsed;

        PathAnalysis a;
        try
        {
            // the existence check can hang on unreachable network paths: never on the UI thread
            a = await Task.Run(() => PathHelper.Analyze(input, baseDir.Length > 0 ? baseDir : null));
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            ResultPanel.Visibility = Visibility.Visible;
            KindText.Text = Loc.T("tools.common.error", ex.Message);
            return;
        }
        if (version != _version) return;
        Show(a, baseDir);
    }

    private void Show(PathAnalysis a, string baseDir)
    {
        ResultPanel.Visibility = Visibility.Visible;
        var kindKey = "tools.path.kind." + a.Kind;
        var kind = Loc.Has(kindKey) ? Loc.T(kindKey) : a.Kind;
        KindText.Text = kind + "  ·  " + (a.IsAbsolute ? Loc.T("tools.path.absolute") : Loc.T("tools.path.relative"));

        if (a.Exists == true)
        {
            ExistsText.Text = a.IsDirectory == true ? Loc.T("tools.path.existsFolder") : Loc.T("tools.path.existsFile");
            ExistsText.SetResourceReference(TextBlock.ForegroundProperty, "Sev.Success");
        }
        else if (a.Exists == false)
        {
            ExistsText.Text = Loc.T("tools.path.notExists");
            ExistsText.SetResourceReference(TextBlock.ForegroundProperty, "Sev.Warning");
        }
        else
        {
            ExistsText.Text = a.HasWildcards ? Loc.T("tools.path.notCheckedWildcards")
                : a.Kind is "FileSystem" or "UNC" && !a.IsAbsolute && baseDir.Length == 0 ? Loc.T("tools.path.notCheckedRelative")
                : Loc.T("tools.path.notChecked");
            ExistsText.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        }

        var none = Loc.T("tools.path.none");
        FullPathText.Text = a.FullPath ?? (a.IsAbsolute ? a.Input.Trim().Trim('"', '\'') : none);
        DriveText.Text = a.Drive ?? none;
        ParentText.Text = string.IsNullOrEmpty(a.Parent) ? none : a.Parent;
        LeafText.Text = string.IsNullOrEmpty(a.Leaf) ? none : a.Leaf;
        ExtensionText.Text = a.Extension ?? none;
        WildcardText.Text = a.HasWildcards ? Loc.T("tools.path.hasWildcards") : Loc.T("tools.path.noWildcards");

        ProblemList.ItemsSource = a.Problems.ToList();
        NoProblems.Visibility = a.Problems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SnippetList.ItemsSource = a.Snippets.ToList();
        StatusText.Text = "";
    }

    private void OnCopySnippet(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string snippet })
            StatusText.Text = ToolUi.TryCopy(snippet) ? Loc.T("tools.common.copied") : Loc.T("tools.common.copyFailed");
    }
}
