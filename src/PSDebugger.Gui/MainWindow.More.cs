using System.IO;
using System.Windows;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>Out-GridView table, and further helpers added in the third round of features.</summary>
public partial class MainWindow
{
    /// <summary>The last table window (self-test).</summary>
    public GridWindow? LastGridWindow { get; private set; }

    private void ShowGrid(GridInfo info)
    {
        var w = new GridWindow(info) { Owner = this };
        LastGridWindow = w;
        w.Show();
        SetStatus(Loc.T("ext.grid.shown", info.Title, info.Rows.Count));
    }
}

public partial class MainWindow
{
    // ================================================================== local history

    /// <summary>Before the first save of an existing file: keep its content on disk as "original".</summary>
    private void RecordHistoryBeforeSave(string path)
    {
        if (!Settings.LocalHistory) return;
        try
        {
            if (File.Exists(path) && PSDebugger.Core.IO.LocalHistory.List(path).Count == 0)
                PSDebugger.Core.IO.LocalHistory.Record(path, PSDebugger.Core.IO.ScriptFile.Load(path).Text, PSDebugger.Core.IO.LocalHistory.LabelOriginal);
        }
        catch { /* the history must never stop a save */ }
    }

    private void RecordHistory(string path, string text, string label)
    {
        if (!Settings.LocalHistory) return;
        try { PSDebugger.Core.IO.LocalHistory.Record(path, text, label); }
        catch { /* read-only user folder: no history */ }
    }

    private void OnLocalHistory(object sender, RoutedEventArgs e) => OpenLocalHistory();

    public LocalHistoryWindow? OpenLocalHistory()
    {
        var doc = Current;
        if (doc?.Path == null) { SetStatus(Loc.T("ext.lh.noFile")); return null; }
        var w = new LocalHistoryWindow(doc.Path, () => doc.Text, text =>
        {
            RecordHistory(doc.Path!, doc.Text, PSDebugger.Core.IO.LocalHistory.LabelBeforeRestore);
            doc.ReplaceText(text); // one undo step; the file is written only when saving
            SetStatus(Loc.T("ext.lh.restored"));
        }, (old, name) => new PSDebugger.Gui.Tools.CompareWindow(old, name, doc.Text, doc.FileName).Show()) { Owner = this };
        w.Show();
        return w;
    }
}

public partial class MainWindow
{
    // ================================================================== learning path

    private LearningPathWindow? _learningPath;

    private void OnLearningPath(object sender, RoutedEventArgs e) => OpenLearningPath();

    public LearningPathWindow OpenLearningPath()
    {
        if (_learningPath == null || !_learningPath.IsLoaded)
        {
            _learningPath = new LearningPathWindow(PSDebugger.Core.Learning.LearningPath.Default, PSDebugger.Core.Examples.ExampleCatalog.Load(),
                Settings.ReadTopics, Settings.SolvedExercises,
                topic => ShowReference(topic), entry => StartExercise(entry), path => OpenFile(path), SaveSettingsQuietly) { Owner = this };
            _learningPath.Show();
        }
        _learningPath.Activate();
        return _learningPath;
    }

    // ================================================================== mistake statistics

    /// <summary>Self-test: a temporary statistics file instead of the user's.</summary>
    internal string? MistakeStatsFileForTest;

    private void OnMistakeStats(object sender, RoutedEventArgs e) => OpenMistakeStats();

    public MistakeStatsWindow OpenMistakeStats()
    {
        var w = new MistakeStatsWindow(PSDebugger.Core.Examples.ExampleCatalog.Load(), Settings.SolvedExercises,
            topic => ShowReference(topic), entry => StartExercise(entry),
            Settings.MistakeStatistics, on => { Settings.MistakeStatistics = on; SaveSettingsQuietly(); }, MistakeStatsFileForTest) { Owner = this };
        w.Show();
        return w;
    }

    /// <summary>
    /// Counts the mistakes of the user's own script (after saving or an explicit analysis). Exercises and
    /// the bundled examples are left out: their mistakes are intentional.
    /// </summary>
    private async Task RecordMistakesAsync(DocumentTab doc)
    {
        if (!Settings.MistakeStatistics || _exercises.ContainsKey(doc)) return;
        if (doc.Path != null && IsUnder(doc.Path, PSDebugger.Core.DataPaths.ExamplesDirectory)) return;
        try
        {
            var a = await EnsureFreshAnalysisAsync(doc);
            if (a == null) return;
            var stats = PSDebugger.Core.Learning.MistakeStatistics.Load(MistakeStatsFileForTest);
            if (stats.Record(doc.Path ?? doc.FileName, a.Diagnostics) > 0) stats.Save(MistakeStatsFileForTest);
        }
        catch { /* statistics must never get in the way */ }
    }

    private static bool IsUnder(string path, string folder)
    {
        try
        {
            var f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(f, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Self-test hook.</summary>
    public Task RecordMistakesForTestAsync() => Current != null ? RecordMistakesAsync(Current) : Task.CompletedTask;

    // ================================================================== cheat sheet

    private void OnCheatSheet(object sender, RoutedEventArgs e)
    {
        var path = AskExportPath(Loc.T("ext.cs.fileName") + ".pdf", "ext.pdf.filter");
        if (path != null) SavePdf(path, PSDebugger.Core.Export.CheatSheet.Build(Loc.Language).ToBytes());
    }

    // ================================================================== presentation mode

    public const double PresentationScale = 1.3;
    private System.Windows.Controls.Primitives.Popup? _keyPopup;
    private System.Windows.Controls.TextBlock? _keyText;
    private System.Windows.Threading.DispatcherTimer? _keyTimer;

    /// <summary>The text the key overlay shows last (self-test).</summary>
    public string? LastKeyOverlay { get; private set; }

    private void OnPresentationMode(object sender, RoutedEventArgs e) =>
        SetPresentationMode(sender is System.Windows.Controls.MenuItem mi ? mi.IsChecked : !Settings.PresentationMode);

    public void SetPresentationMode(bool on)
    {
        Settings.PresentationMode = on;
        SaveSettingsQuietly();
        ApplyPresentationMode();
        SetStatus(Loc.T(on ? "ext.pm.on" : "ext.pm.off"));
    }

    /// <summary>Bigger everything (menus, panels, editor) and a key overlay, for projectors and screen recordings.</summary>
    private void ApplyPresentationMode()
    {
        PresentationModeItem.IsChecked = Settings.PresentationMode;
        if (Content is FrameworkElement root)
            root.LayoutTransform = Settings.PresentationMode ? new System.Windows.Media.ScaleTransform(PresentationScale, PresentationScale) : System.Windows.Media.Transform.Identity;
        if (!Settings.PresentationMode && _keyPopup != null) _keyPopup.IsOpen = false;
    }

    public double PresentationScaleNow => Content is FrameworkElement { LayoutTransform: System.Windows.Media.ScaleTransform s } ? s.ScaleX : 1.0;

    /// <summary>Shows pressed shortcuts (Ctrl/Alt combinations and function keys) with the command name.</summary>
    private void ShowKeyOverlay(System.Windows.Input.KeyEventArgs e)
    {
        if (!Settings.PresentationMode || e.IsRepeat) return;
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        if (key is System.Windows.Input.Key.LeftCtrl or System.Windows.Input.Key.RightCtrl or System.Windows.Input.Key.LeftAlt or System.Windows.Input.Key.RightAlt
            or System.Windows.Input.Key.LeftShift or System.Windows.Input.Key.RightShift or System.Windows.Input.Key.LWin or System.Windows.Input.Key.RWin) return;
        var mods = System.Windows.Input.Keyboard.Modifiers;
        bool fKey = key >= System.Windows.Input.Key.F1 && key <= System.Windows.Input.Key.F24;
        if (!fKey && (mods & (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt)) == 0) return;
        ShowKeyOverlay(new Shortcut(key, mods));
    }

    public void ShowKeyOverlay(Shortcut sc)
    {
        var action = _actions.FirstOrDefault(a => ShortcutsOf(a).Contains(sc));
        var text = sc + (action != null ? "   " + action.Title.Replace("_", "").TrimEnd('…', '.', ' ') : "");
        LastKeyOverlay = text;
        if (_keyPopup == null)
        {
            _keyText = new System.Windows.Controls.TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = System.Windows.Media.Brushes.White };
            var border = new System.Windows.Controls.Border
            {
                Child = _keyText, CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 10, 18, 10),
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xE0, 0x20, 0x24, 0x2A)),
            };
            _keyPopup = new System.Windows.Controls.Primitives.Popup
            {
                Child = border, AllowsTransparency = true, IsHitTestVisible = false, Focusable = false,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Center, PlacementTarget = (UIElement)Content,
            };
            _keyTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
            _keyTimer.Tick += (_, _) => { _keyTimer!.Stop(); _keyPopup.IsOpen = false; };
        }
        _keyText!.Text = text;
        _keyPopup.VerticalOffset = Math.Max(0, ActualHeight / 2 - 110);
        _keyPopup.IsOpen = IsActive || IsVisible;
        _keyTimer!.Stop();
        _keyTimer.Start();
    }

    // ================================================================== module scaffold

    private void OnNewModule(object sender, RoutedEventArgs e)
    {
        var dlg = new NewModuleDialog(Settings.ProjectFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        CreateModule(dlg.ParentFolder, dlg.ModuleName, dlg.Author, dlg.Description);
    }

    /// <summary>Creates the module in a new folder and opens it as project (also used by the self-test).</summary>
    public string? CreateModule(string parent, string name, string? author, string? description)
    {
        try
        {
            var dir = PSDebugger.Core.Projects.ModuleScaffold.Create(parent, name, author, description);
            LoadProject(dir);
            OpenFile(Path.Combine(dir, "Public", "Get-Greeting.ps1"));
            SetStatus(Loc.T("ext.mod.created", dir));
            return dir;
        }
        catch (IOException) { ShowError(Loc.T("ext.mod.exists", Path.Combine(parent, name))); }
        catch (ArgumentException) { ShowError(Loc.T("ext.mod.badName")); }
        catch (Exception ex) { ShowError(ex.Message); }
        return null;
    }
}
