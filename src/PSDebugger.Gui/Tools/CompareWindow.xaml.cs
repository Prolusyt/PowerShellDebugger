using System.IO;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Tools;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Compares two scripts or texts line by line (<see cref="TextDiff"/>): coloured result list,
/// counts and a unified diff for the clipboard.
/// </summary>
public partial class CompareWindow : ToolWindow
{
    public sealed record DiffRow(string Left, string Right, string Sign, string Text, DiffKind Kind);

    private readonly Debouncer _debounce;
    private string? _leftName;
    private string? _rightName;
    private DiffResult? _last;
    private int _version;
    private bool _ready;

    public CompareWindow(string? leftText = null, string? leftName = null, string? rightText = null, string? rightName = null)
    {
        InitializeComponent();
        _leftName = leftName;
        _rightName = rightName;
        LeftBox.Text = leftText ?? "";
        RightBox.Text = rightText ?? "";
        UpdateNames();
        _debounce = new Debouncer(400, () => _ = UpdateAsync());

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(() => { UpdateNames(); _ = UpdateAsync(); });
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => { Loc.LanguageChanged -= onLanguage; _debounce.Stop(); };
        _ready = true;
        _ = UpdateAsync();
    }

    private string LeftName => string.IsNullOrWhiteSpace(_leftName) ? Loc.T("tools.cmp.left") : _leftName!;
    private string RightName => string.IsNullOrWhiteSpace(_rightName) ? Loc.T("tools.cmp.right") : _rightName!;

    private void UpdateNames()
    {
        LeftNameText.Text = LeftName;
        LeftNameText.ToolTip = LeftName;
        RightNameText.Text = RightName;
        RightNameText.ToolTip = RightName;
    }

    private bool IsLeft(object sender) => (sender as FrameworkElement)?.Tag as string == "left";

    // ------------------------------------------------------------------ input

    private void OnTextChanged(object sender, TextChangedEventArgs e) { if (_ready) _debounce.Trigger(); }

    private void OnOptionChanged(object sender, RoutedEventArgs e) { if (_ready) _ = UpdateAsync(); }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("tools.cmp.openTitle"),
            Filter = Loc.T("tools.cmp.openFilter"),
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true) LoadFile(dialog.FileName, IsLeft(sender));
    }

    private void LoadFile(string path, bool left)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Length > 20 * 1024 * 1024) { StatusText.Text = Loc.T("tools.cmp.tooLarge", info.Name); return; }
            var doc = ScriptFile.Load(path);
            if (left) { _leftName = Path.GetFileName(path); LeftBox.Text = doc.Text; }
            else { _rightName = Path.GetFileName(path); RightBox.Text = doc.Text; }
            UpdateNames();
            StatusText.Text = Loc.T("tools.cmp.loaded", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ScriptFileException or ArgumentException or NotSupportedException)
        {
            StatusText.Text = Loc.T("tools.cmp.openError", ex.Message);
        }
    }

    private void OnPaste(object sender, RoutedEventArgs e)
    {
        var text = ToolUi.TryPaste();
        if (text == null) { StatusText.Text = Loc.T("tools.cmp.clipboardEmpty"); return; }
        if (IsLeft(sender)) { LeftBox.Text = text; _leftName = null; }
        else { RightBox.Text = text; _rightName = null; }
        UpdateNames();
    }

    private void OnClearText(object sender, RoutedEventArgs e)
    {
        if (IsLeft(sender)) { LeftBox.Clear(); _leftName = null; LeftBox.Focus(); }
        else { RightBox.Clear(); _rightName = null; RightBox.Focus(); }
        UpdateNames();
    }

    private void OnSwap(object sender, RoutedEventArgs e)
    {
        _ready = false;
        (LeftBox.Text, RightBox.Text) = (RightBox.Text, LeftBox.Text);
        (_leftName, _rightName) = (_rightName, _leftName);
        _ready = true;
        UpdateNames();
        _ = UpdateAsync();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files) return;
        e.Handled = true;
        LoadFile(files[0], IsLeft(sender));
        if (files.Length > 1 && IsLeft(sender)) LoadFile(files[1], left: false);
    }

    // ------------------------------------------------------------------ compare

    private async Task UpdateAsync()
    {
        _debounce.Stop();
        var version = ++_version;
        var left = LeftBox.Text;
        var right = RightBox.Text;
        var options = new DiffOptions
        {
            IgnoreCase = IgnoreCase.IsChecked == true,
            IgnoreWhitespace = IgnoreWhitespace.IsChecked == true,
            IgnoreEmptyLines = IgnoreEmptyLines.IsChecked == true,
        };
        bool onlyChanges = OnlyChanges.IsChecked == true;

        if (left.Length == 0 && right.Length == 0)
        {
            _last = null;
            DiffList.ItemsSource = null;
            AddedBadge.Visibility = RemovedBadge.Visibility = Visibility.Collapsed;
            SummaryText.Text = Loc.T("tools.cmp.empty");
            return;
        }

        SummaryText.Text = Loc.T("tools.cmp.comparing");
        DiffResult diff;
        try
        {
            diff = await Task.Run(() => TextDiff.Compare(left, right, options));
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            SummaryText.Text = Loc.T("tools.common.error", ex.Message);
            return;
        }
        if (version != _version) return;
        _last = diff;

        var rows = diff.Lines
            .Where(l => !onlyChanges || l.Kind != DiffKind.Equal)
            .Select(l => new DiffRow(
                l.LeftLine?.ToString() ?? "",
                l.RightLine?.ToString() ?? "",
                l.Kind switch { DiffKind.Added => "+", DiffKind.Removed => "−", _ => "" },
                l.Text.Replace("\t", "    "),
                l.Kind))
            .ToList();
        DiffList.ItemsSource = rows;

        AddedBadge.Visibility = RemovedBadge.Visibility = diff.Identical ? Visibility.Collapsed : Visibility.Visible;
        AddedText.Text = Loc.T("tools.cmp.added", diff.Added);
        RemovedText.Text = Loc.T("tools.cmp.removed", diff.Removed);
        int equal = diff.Lines.Count(l => l.Kind == DiffKind.Equal);
        SummaryText.Text = diff.Identical ? Loc.T("tools.cmp.identical") : Loc.T("tools.cmp.equalCount", equal);
        if (diff.Identical) SummaryText.SetResourceReference(TextBlock.ForegroundProperty, "Sev.Success");
        else SummaryText.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Default");
        if (options.IgnoreCase || options.IgnoreWhitespace || options.IgnoreEmptyLines)
            SummaryText.Text += "  " + Loc.T("tools.cmp.optionsActive");
    }

    private void OnCopyUnified(object sender, RoutedEventArgs e)
    {
        if (_last == null) { StatusText.Text = Loc.T("tools.cmp.nothingToCopy"); return; }
        var text = _last.Identical ? Loc.T("tools.cmp.identical") : _last.ToUnified(3, LeftName, RightName);
        StatusText.Text = ToolUi.TryCopy(text) ? Loc.T("tools.cmp.unifiedCopied") : Loc.T("tools.common.copyFailed");
    }
}
