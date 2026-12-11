using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using PSDebugger.Core;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Settings;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Editor;
using PSDebugger.Gui.Services;
using PSDebugger.Gui.Tools;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>
/// Main window: editor tabs (left), analysis/explanation (right), output and debugging (bottom).
/// This file: documents, files, editing, view options and tool windows.
/// MainWindow.Analysis.cs: analysis, explanation, corrections, pipeline, help, exports.
/// MainWindow.Debug.cs: running and debugging.
/// </summary>
public partial class MainWindow : Window
{
    private readonly ObservableCollection<DocumentTab> _docs = new();
    private AppSettings Settings => App.Settings;

    public MainWindow()
    {
        InitializeComponent();
        DocTabs.ItemsSource = _docs;
        _docs.CollectionChanged += (_, _) => EmptyHint.Visibility = _docs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        Width = Math.Clamp(Settings.WindowWidth, 900, 4000);
        Height = Math.Clamp(Settings.WindowHeight, 560, 3000);
        if (Settings.WindowMaximized) WindowState = WindowState.Maximized;

        Drop += OnDrop;
        DragOver += OnDragOver;
        Closing += OnClosing;
        Loc.LanguageChanged += (_, _) => Dispatcher.Invoke(OnLanguageChanged);
        Loaded += (_, _) => { LocalizeGestures(); UpdateGestureTexts(); };
        ThemeManager.ThemeChanged += (_, _) => RefreshThemeDependentViews();

        InitDebugUi();
        InitExtras();
        InitAnalysisUi();
        InitIde();
        InitExam();
        SyncMenuChecks();
        BuildRecentMenu();
        BuildEncodingMenu();
        UpdateStatusBar();
    }

    public int DocumentCount => _docs.Count;
    private DocumentTab? Current => DocTabs.SelectedItem as DocumentTab;

    // ================================================================== documents

    public DocumentTab NewDocument(string text = "", string? path = null, ScriptEncoding encoding = ScriptEncoding.Utf8Bom)
    {
        var editor = new ScriptEditor { FontSize = Settings.EditorFontSize, WordWrap = Settings.WordWrap, ShowLineNumbers = Settings.ShowLineNumbers };
        editor.IndentSize = Settings.IndentSize;
        editor.AutoSuggest = Settings.AutoSuggest;
        editor.Options.HighlightCurrentLine = Settings.HighlightCurrentLine;
        var doc = new DocumentTab(editor, path, text, encoding);
        doc.AnalysisTimer.Interval = TimeSpan.FromMilliseconds(Settings.AnalyzeDelayMs);
        doc.AnalysisTimer.Tick += (_, _) => { doc.AnalysisTimer.Stop(); if (Settings.AnalyzeWhileTyping) _ = AnalyzeAsync(doc, quiet: true); };
        editor.TextChanged += (_, _) => { doc.AnalysisTimer.Stop(); doc.AnalysisTimer.Start(); };
        editor.TextArea.Caret.PositionChanged += (_, _) => { if (ReferenceEquals(doc, Current)) UpdateStatusBar(); };
        editor.BreakpointsChanged += (_, _) => OnBreakpointsChanged(doc);
        editor.BreakpointMenuRequested += (line, el) => ShowBreakpointMenu(doc, line, el);
        editor.VariableHover += OnVariableHover;
        editor.DocsRequested += (command, anchor) => ShowMicrosoftDocs(command, anchor);
        WireEditorExtras(editor);
        editor.ZoomChanged += (_, _) => { Settings.EditorFontSize = editor.FontSize; foreach (var d in _docs) d.Editor.FontSize = editor.FontSize; };
        editor.ContextMenu = BuildEditorContextMenu(doc);
        AttachIde(doc);
        _docs.Add(doc);
        DocTabs.SelectedItem = doc;
        _ = AnalyzeAsync(doc, quiet: true);
        editor.Loaded += (_, _) => editor.TextArea.Focus();
        return doc;
    }

    void ShowBanner(string text, params (string label, Action action)[] buttons)
    {
        BannerText.Text = text;
        BannerButtons.Children.Clear();
        foreach (var (label, action) in buttons)
        {
            var b = new Button { Content = label, Margin = new Thickness(6, 0, 0, 0) };
            b.Click += (_, _) => { Banner.Visibility = Visibility.Collapsed; action(); };
            BannerButtons.Children.Add(b);
        }
        Banner.Visibility = Visibility.Visible;
    }

    private void OnBannerClose(object sender, RoutedEventArgs e) => Banner.Visibility = Visibility.Collapsed;

    /// <summary>Opens a file in a new tab (or activates it). Opening never runs anything.</summary>
    public void OpenFile(string path)
    {
        path = ScriptFile.NormalizeInputPath(path);
        var existing = _docs.FirstOrDefault(d => d.Path != null && string.Equals(Path.GetFullPath(d.Path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
        if (existing != null) { DocTabs.SelectedItem = existing; return; }
        try
        {
            var loaded = ScriptFile.Load(path);
            // replace a single untouched empty tab
            var blank = _docs.Count == 1 && _docs[0].Path == null && !_docs[0].IsDirty && _docs[0].Text.Length == 0 ? _docs[0] : null;
            var doc = NewDocument(loaded.Text, loaded.Path ?? path, loaded.Encoding);
            if (blank != null) _docs.Remove(blank);
            Settings.AddRecent(doc.Path!);
            SaveSettingsQuietly();
            BuildRecentMenu();
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not ".ps1" and not ".psm1" and not ".psd1" and not ".txt")
                ShowBanner(Loc.T("gui.banner.notPs1", Path.GetFileName(path)));
            else if (loaded.Encoding == ScriptEncoding.Utf8 && ScriptFile.NeedsUnicode(loaded.Text))
                ShowBanner(Loc.T("gui.banner.utf8NoBom"), (Loc.T("gui.banner.saveWithBom"), () => { doc.Encoding = ScriptEncoding.Utf8Bom; SaveDocument(doc, null); }));
            SetStatus(Loc.T("gui.status.opened", path));
        }
        catch (ScriptFileException ex) { ShowError(ex.Message); }
        catch (Exception ex) { ShowError(Loc.T("gui.error.open", path, ex.Message)); }
    }

    private bool SaveDocument(DocumentTab doc, string? path)
    {
        path ??= doc.Path;
        if (path == null)
        {
            var dlg = new SaveFileDialog
            {
                Filter = Loc.T("gui.dialog.filterPs1"),
                FileName = doc.FileName.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) ? doc.FileName : doc.FileName + ".ps1",
                InitialDirectory = Settings.RecentFiles.Select(Path.GetDirectoryName).FirstOrDefault(Directory.Exists) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                AddExtension = true,
                DefaultExt = ".ps1",
            };
            if (dlg.ShowDialog(this) != true) return false;
            path = dlg.FileName;
        }
        try
        {
            RecordHistoryBeforeSave(path);
            var used = ScriptFile.Save(path, doc.Text, doc.Encoding);
            RecordHistory(path, doc.Text, PSDebugger.Core.IO.LocalHistory.LabelSaved);
            _ = RecordMistakesAsync(doc);
            if (used != doc.Encoding)
            {
                ShowBanner(Loc.T("gui.banner.encodingChanged", EncodingName(doc.Encoding), EncodingName(used)));
                doc.Encoding = used;
            }
            doc.MarkSaved(path);
            Settings.AddRecent(path);
            SaveSettingsQuietly();
            BuildRecentMenu();
            SetStatus(Loc.T("gui.status.saved", path));
            UpdateStatusBar();
            return true;
        }
        catch (UnauthorizedAccessException) { ShowError(Loc.T("gui.error.accessDenied", path)); }
        catch (IOException ex) { ShowError(Loc.T("gui.error.save", path, ex.Message)); }
        catch (Exception ex) { ShowError(Loc.T("gui.error.save", path, ex.Message)); }
        return false;
    }

    private bool ConfirmClose(DocumentTab doc)
    {
        if (!doc.IsDirty) return true;
        DocTabs.SelectedItem = doc;
        var r = MessageBox.Show(this, Loc.T("gui.dialog.unsaved", doc.FileName), Loc.T("gui.app.title"), MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Cancel) return false;
        if (r == MessageBoxResult.Yes) return SaveDocument(doc, null);
        return true;
    }

    private void CloseDocument(DocumentTab doc)
    {
        if (IsRunActive && ReferenceEquals(doc, _runDoc))
        {
            if (MessageBox.Show(this, Loc.T("gui.dialog.closeRunning"), Loc.T("gui.app.title"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            _ = StopRunAsync();
        }
        if (!ConfirmClose(doc)) return;
        doc.AnalysisTimer.Stop();
        _docs.Remove(doc);
        if (_docs.Count == 0) ClearAnalysisViews();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        foreach (var d in _docs.ToList())
            if (!ConfirmClose(d)) { e.Cancel = true; return; }
        Settings.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal) { Settings.WindowWidth = Width; Settings.WindowHeight = Height; }
        SaveSettingsQuietly();
        ShutdownAutoSave();
        ShutdownDebugger();
        ShutdownExtras();
    }

    private void SaveSettingsQuietly()
    {
        if (SelfTestActive) return; // the self-test switches theme and language: never remember that
        try { Settings.Save(); } catch { /* read-only USB stick: settings simply are not remembered */ }
    }

    // ------------------------------------------------------------------ file menu handlers

    private void OnNew(object sender, RoutedEventArgs e) => NewDocument();

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = Loc.T("gui.dialog.filterOpen"),
            Multiselect = true,
            InitialDirectory = Current?.Path is { } p ? Path.GetDirectoryName(p) : Settings.RecentFiles.Select(Path.GetDirectoryName).FirstOrDefault(Directory.Exists) ?? "",
        };
        if (dlg.ShowDialog(this) == true) foreach (var f in dlg.FileNames) OpenFile(f);
    }

    private void OnPasteAsNew(object sender, RoutedEventArgs e)
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { text = ""; }
        if (text.Length == 0) { SetStatus(Loc.T("gui.status.clipboardEmpty")); return; }
        // pasted code is only shown and analysed – never executed
        NewDocument(text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
        SetStatus(Loc.T("gui.status.pasted"));
    }

    private void OnSave(object sender, RoutedEventArgs e) { if (Current != null) SaveDocument(Current, null); }

    private void OnSaveAs(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        var old = Current.Path;
        Current.Path = null;
        if (!SaveDocument(Current, null)) Current.Path = old;
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc?.Path == null) { SetStatus(Loc.T("gui.status.reloadNoFile")); return; }
        if (doc.IsDirty && MessageBox.Show(this, Loc.T("gui.dialog.reload", doc.FileName), Loc.T("gui.app.title"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            var loaded = ScriptFile.Load(doc.Path);
            if (doc.IsDirty) RecordHistory(doc.Path, doc.Text, PSDebugger.Core.IO.LocalHistory.LabelBeforeReload);
            doc.ReplaceText(loaded.Text);
            doc.Encoding = loaded.Encoding;
            doc.MarkSaved();
            SetStatus(Loc.T("gui.status.reloaded", doc.Path));
            UpdateStatusBar();
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void OnCloseTab(object sender, RoutedEventArgs e) { if (Current != null) CloseDocument(Current); }
    private void OnCloseTabButton(object sender, RoutedEventArgs e) { if ((sender as FrameworkElement)?.Tag is DocumentTab d) CloseDocument(d); }
    private void OnExit(object sender, RoutedEventArgs e) => Close();

    private void BuildRecentMenu()
    {
        RecentMenu.Items.Clear();
        foreach (var f in Settings.RecentFiles.Take(12))
        {
            var item = new MenuItem { Header = f.Replace("_", "__"), IsEnabled = File.Exists(f) };
            item.Click += (_, _) => OpenFile(f);
            RecentMenu.Items.Add(item);
        }
        RecentMenu.IsEnabled = RecentMenu.Items.Count > 0;
    }

    private static string EncodingName(ScriptEncoding e) => new ScriptDocument("", e, "\r\n", null).EncodingDisplayName;

    private void BuildEncodingMenu()
    {
        EncodingMenu.Items.Clear();
        foreach (var enc in new[] { ScriptEncoding.Utf8Bom, ScriptEncoding.Utf8, ScriptEncoding.Utf16LE, ScriptEncoding.Ansi })
        {
            var item = new MenuItem { Header = EncodingName(enc), IsCheckable = true, Tag = enc };
            item.Click += (_, _) =>
            {
                if (Current == null) return;
                Current.Encoding = enc;
                SetStatus(Loc.T("gui.status.encodingSet", EncodingName(enc)));
                UpdateStatusBar();
            };
            EncodingMenu.Items.Add(item);
        }
        EncodingMenu.SubmenuOpened += (_, _) =>
        {
            foreach (MenuItem i in EncodingMenu.Items) i.IsChecked = Current != null && Equals(i.Tag, Current.Encoding);
        };
    }

    // ------------------------------------------------------------------ drag & drop

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        // dropping only opens files – it never runs them
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files)
            {
                if (Directory.Exists(f)) { SetStatus(Loc.T("gui.status.dropFolder")); continue; }
                OpenFile(f);
            }
            e.Handled = true;
        }
    }

    // ================================================================== editing

    private void OnUndo(object sender, RoutedEventArgs e) { if (Current?.Editor.CanUndo == true) Current.Editor.Undo(); }
    private void OnRedo(object sender, RoutedEventArgs e) { if (Current?.Editor.CanRedo == true) Current.Editor.Redo(); }
    private void OnCut(object sender, RoutedEventArgs e) => Current?.Editor.Cut();
    private void OnCopy(object sender, RoutedEventArgs e) => Current?.Editor.Copy();
    private void OnPaste(object sender, RoutedEventArgs e) => Current?.Editor.Paste();
    private void OnSelectAll(object sender, RoutedEventArgs e) => Current?.Editor.SelectAll();
    private void OnToggleComment(object sender, RoutedEventArgs e) => Current?.Editor.ToggleComment();
    private void OnComplete(object sender, RoutedEventArgs e) => Current?.Editor.ShowCompletion(automatic: false);

    private void OnFind(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        Current.Editor.TextArea.Focus();
        ApplicationCommands.Find.Execute(null, Current.Editor.TextArea);
    }

    private FindReplaceDialog? _findReplace;
    private void OnReplace(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        if (_findReplace == null || !_findReplace.IsLoaded)
        {
            _findReplace = new FindReplaceDialog(() => Current?.Editor) { Owner = this };
        }
        var sel = Current.Editor.SelectedText;
        if (sel.Length > 0 && !sel.Contains('\n')) _findReplace.FindText = sel;
        _findReplace.Show();
        _findReplace.Activate();
    }

    private void OnGoToLine(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        var input = TextPromptDialog.Ask(this, Loc.T("gui.cmd.goToLine"), Loc.T("gui.dialog.goToLine", Current.Editor.Document.LineCount),
            Current.Editor.TextArea.Caret.Line.ToString());
        if (int.TryParse(input, out var line)) Current.Editor.GoTo(line);
    }

    private ContextMenu BuildEditorContextMenu(DocumentTab doc)
    {
        var menu = new ContextMenu();
        void Add(string key, RoutedEventHandler h, string? gesture = null)
        {
            var item = new MenuItem { InputGestureText = gesture ?? "" };
            item.SetBinding(HeaderedItemsControl.HeaderProperty, new System.Windows.Data.Binding($"[{key}]") { Source = Localization.LocSource.Instance });
            item.Click += h;
            menu.Items.Add(item);
        }
        Add("gui.cmd.cut", OnCut, "Strg+X");
        Add("gui.cmd.copy", OnCopy, "Strg+C");
        Add("gui.cmd.paste", OnPaste, "Strg+V");
        menu.Items.Add(new Separator());
        Add("gui.cmd.helpAtCaret", OnHelpAtCaret, "F1");
        Add("gui.cmd.explainSelection", OnExplainSelection);
        Add("gui.cmd.pipelineAtCaret", OnPipelineAtCaret);
        Add("gui.cmd.addWatch", (_, _) => AddWatchFromEditor(doc));
        menu.Items.Add(new Separator());
        Add("gui.cmd.toggleBreakpoint", OnToggleBreakpoint, "F9");
        Add("gui.cmd.runToCursor", OnRunToCursor);
        menu.Items.Add(new Separator());
        Add("gui.cmd.format", OnFormat, "Strg+Alt+L");
        Add("gui.cmd.toggleComment", OnToggleComment, "Strg+K");
        return menu;
    }

    // ================================================================== view

    private void OnThemeLight(object sender, RoutedEventArgs e) => SetTheme(ThemeKind.Light);
    private void OnThemeDark(object sender, RoutedEventArgs e) => SetTheme(ThemeKind.Dark);
    private void OnThemeSystem(object sender, RoutedEventArgs e) => SetTheme(ThemeKind.System);
    private void OnToggleTheme(object sender, RoutedEventArgs e) => SetTheme(ThemeManager.IsDark ? ThemeKind.Light : ThemeKind.Dark);

    private void SetTheme(ThemeKind theme)
    {
        Settings.Theme = theme;
        ThemeManager.Apply(theme);
        SaveSettingsQuietly();
        SyncMenuChecks();
    }

    private void RefreshThemeDependentViews()
    {
        // items that captured brushes (severity icons, detail panels) are rebuilt
        if (Current?.Analysis != null) ShowAnalysis(Current, Current.Analysis);
        foreach (var d in _docs) d.Editor.ApplyTheme();
    }

    private void OnLangDe(object sender, RoutedEventArgs e) => SetLanguage(AppLanguage.German);
    private void OnLangEn(object sender, RoutedEventArgs e) => SetLanguage(AppLanguage.English);
    private void OnToggleLanguage(object sender, RoutedEventArgs e) => SetLanguage(Loc.Language == AppLanguage.German ? AppLanguage.English : AppLanguage.German);

    private void SetLanguage(AppLanguage lang)
    {
        Settings.Language = lang;
        Loc.SetLanguage(lang);
        SaveSettingsQuietly();
    }

    private readonly Dictionary<MenuItem, string> _germanGestures = new();

    /// <summary>The shortcut texts in the menus are written in German ("Strg+…"); show them in English when needed.</summary>
    private void LocalizeGestures()
    {
        void Walk(ItemsControl parent)
        {
            foreach (var item in parent.Items.OfType<MenuItem>())
            {
                if (!string.IsNullOrEmpty(item.InputGestureText) || _germanGestures.ContainsKey(item))
                {
                    if (!_germanGestures.TryGetValue(item, out var de)) _germanGestures[item] = de = item.InputGestureText;
                    item.InputGestureText = Loc.Language == AppLanguage.English
                        ? de.Replace("Strg", "Ctrl").Replace("Umschalt", "Shift").Replace("Leertaste", "Space").Replace("Pause", "Break")
                        : de;
                }
                Walk(item);
            }
        }
        Walk(MainMenu);
    }

    private void OnLanguageChanged()
    {
        LocalizeGestures();
        UpdateGestureTexts();
        RefreshStructure();
        SyncMenuChecks();
        FillCombos();
        // analysis texts come from the rule files in the selected language: analyse again
        foreach (var d in _docs) { d.AnalyzedVersion = -1; }
        if (Current != null) _ = AnalyzeAsync(Current, quiet: true);
        if (ExplainList.Items.Count > 0) OnExplain(this, new RoutedEventArgs());
        UpdateStatusBar();
        UpdateDebugButtons();
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => Current?.Editor.Zoom(+1);
    private void OnZoomOut(object sender, RoutedEventArgs e) => Current?.Editor.Zoom(-1);
    private void OnZoomReset(object sender, RoutedEventArgs e) { foreach (var d in _docs) d.Editor.FontSize = 14; Settings.EditorFontSize = 14; }

    private void OnWordWrap(object sender, RoutedEventArgs e)
    {
        Settings.WordWrap = WordWrapItem.IsChecked;
        foreach (var d in _docs) d.Editor.WordWrap = Settings.WordWrap;
        SaveSettingsQuietly();
    }

    private void OnAutoScroll(object sender, RoutedEventArgs e)
    {
        Settings.MiddleClickAutoScroll = AutoScrollItem.IsChecked;
        PSDebugger.Gui.Services.AutoScroll.Enabled = Settings.MiddleClickAutoScroll;
        if (!Settings.MiddleClickAutoScroll) PSDebugger.Gui.Services.AutoScroll.Stop();
        SaveSettingsQuietly();
    }

    private void OnAutoSuggest(object sender, RoutedEventArgs e)
    {
        Settings.AutoSuggest = AutoSuggestItem.IsChecked;
        foreach (var d in _docs) d.Editor.AutoSuggest = Settings.AutoSuggest;
        SaveSettingsQuietly();
    }

    private void OnLineNumbers(object sender, RoutedEventArgs e)
    {
        Settings.ShowLineNumbers = LineNumbersItem.IsChecked;
        foreach (var d in _docs) d.Editor.ShowLineNumbers = Settings.ShowLineNumbers;
        SaveSettingsQuietly();
    }

    private void SyncMenuChecks()
    {
        ThemeLightItem.IsChecked = Settings.Theme == ThemeKind.Light;
        ThemeDarkItem.IsChecked = Settings.Theme == ThemeKind.Dark;
        ThemeSystemItem.IsChecked = Settings.Theme == ThemeKind.System;
        LangDeItem.IsChecked = Loc.Language == AppLanguage.German;
        LangEnItem.IsChecked = Loc.Language == AppLanguage.English;
        LanguageButtonText.Text = Loc.Language == AppLanguage.German ? "EN" : "DE";
        WordWrapItem.IsChecked = Settings.WordWrap;
        LineNumbersItem.IsChecked = Settings.ShowLineNumbers;
        AutoSuggestItem.IsChecked = Settings.AutoSuggest;
        AutoScrollItem.IsChecked = Settings.MiddleClickAutoScroll;
        SchoolModeItem.IsChecked = Settings.SchoolMode;
        SchoolModeToggle.IsChecked = Settings.SchoolMode;
        AnalyzeLiveItem.IsChecked = Settings.AnalyzeWhileTyping;
        Target51Item.IsChecked = Settings.TargetVersions == TargetVersions.PS51;
        Target7Item.IsChecked = Settings.TargetVersions == TargetVersions.PS7;
        TargetBothItem.IsChecked = Settings.TargetVersions == TargetVersions.Both;
        JustMyCodeItem.IsChecked = Settings.JustMyCode;
        SyncExtrasMenu();
        ApplyPresentationMode();
        VerboseItem.IsChecked = Settings.ShowVerboseStream;
        DebugStreamItem.IsChecked = Settings.ShowDebugStream;
        InformationItem.IsChecked = Settings.ShowInformationStream;
        ConfirmRunItem.IsChecked = Settings.ConfirmRealExecution;
    }

    // ================================================================== keyboard

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        ShowKeyOverlay(e);
        // all shortcuts come from the action registry (MainWindow.Ide.cs), for the active keymap
        // F1 / Ctrl+Q while the suggestion list is open: documentation of the selected entry
        if (Current?.Editor.HandleSuggestionDocKey(e) == true) { e.Handled = true; return; }
        _dispatchingShortcut = true;
        try { if (DispatchShortcut(e)) e.Handled = true; }
        finally { _dispatchingShortcut = false; }
    }

    /// <summary>true while a keyboard shortcut runs its action (a run started by Ctrl+F5 is not "Ctrl held").</summary>
    private bool _dispatchingShortcut;

    private void CycleTabs(int dir)
    {
        if (_docs.Count < 2) return;
        int i = DocTabs.SelectedIndex;
        DocTabs.SelectedIndex = (i + dir + _docs.Count) % _docs.Count;
    }

    private static bool IsDescendant(DependencyObject parent, DependencyObject child)
    {
        for (var d = child; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, parent)) return true;
        return false;
    }

    // ================================================================== tab switching & status bar

    private void OnDocTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != DocTabs) return;
        var doc = Current;
        UpdateStatusBar();
        if (doc == null) { ClearAnalysisViews(); return; }
        if (doc.Analysis != null && doc.AnalyzedVersion == doc.TextVersion) ShowAnalysis(doc, doc.Analysis);
        else _ = AnalyzeAsync(doc, quiet: true);
        RefreshBreakpointList();
        RefreshStructure();
        if (BottomTabs.SelectedItem == TodoTab && TodoScopeFile.IsChecked == true) RefreshTodos();
        Dispatcher.BeginInvoke(() => doc.Editor.TextArea.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void UpdateStatusBar()
    {
        var doc = Current;
        if (doc == null)
        {
            StatusPosition.Text = StatusEncoding.Text = "";
        }
        else
        {
            var caret = doc.Editor.TextArea.Caret;
            StatusPosition.Text = Loc.T("gui.status.position", caret.Line, caret.Column);
            StatusEncoding.Text = EncodingName(doc.Encoding);
        }
        StatusEngine.Text = SelectedEngine?.DisplayName ?? Loc.T("gui.status.noEngine");
        UpdateStateDisplay();
    }

    private void SetStatus(string message) => StatusMessage.Text = message;

    private void ShowError(string message)
    {
        SetStatus(message);
        // a message box would wait for a click and block the self-test: there it is only logged
        if (SelfTestActive) { SelfTestLog.Add("      message: " + message); return; }
        MessageBox.Show(this, message, Loc.T("gui.app.title"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ================================================================== tool windows

    private void InsertIntoEditor(string code)
    {
        var doc = Current ?? NewDocument();
        var ed = doc.Editor;
        var line = ed.Document.GetLineByOffset(ed.CaretOffset);
        bool lineEmpty = ed.Document.GetText(line).Trim().Length == 0;
        var text = lineEmpty ? code : Environment.NewLine + code;
        ed.Document.Insert(lineEmpty ? line.Offset : line.EndOffset, text);
        ed.TextArea.Focus();
        Activate();
    }

    private ReferenceWindow? _reference;
    private void ShowReference(string? query)
    {
        if (_reference == null || !_reference.IsLoaded)
        {
            _reference = new ReferenceWindow(InsertIntoEditor);
            _reference.Show();
        }
        _reference.ShowQuery(query);
        _reference.Activate();
    }

    private MicrosoftDocsWindow? _msDocs;
    /// <summary>The complete Microsoft documentation (offline), opened at the command / about_ topic at the caret.</summary>
    private void ShowMicrosoftDocs(string? query, string? anchor = null)
    {
        if (_msDocs == null || !_msDocs.IsLoaded)
        {
            _msDocs = new MicrosoftDocsWindow(InsertIntoEditor, query, anchor);
            _msDocs.Show();
        }
        else if (!string.IsNullOrWhiteSpace(query)) _msDocs.ShowQuery(query, anchor);
        _msDocs.Activate();
    }

    private void OnMicrosoftDocs(object sender, RoutedEventArgs e)
    {
        string? query = sender == HelpSearch || (sender is FrameworkElement fe && fe.Parent is DockPanel dp && dp.Children.Contains(HelpSearch)) ? HelpSearch.Text.Trim() : null;
        if (string.IsNullOrEmpty(query)) query = Current?.Editor.WordAtCaret() is { Length: > 1 } w ? w : null;
        ShowMicrosoftDocs(query);
    }

    private void OnReference(object sender, RoutedEventArgs e) => ShowReference(Current?.Editor.WordAtCaret() is { Length: > 1 } w ? w : null);
    private void OnExamples(object sender, RoutedEventArgs e) => new ExamplesWindow(OpenFile, entry => StartExercise(entry)).Show();
    private void OnPatternTester(object sender, RoutedEventArgs e) => new PatternTesterWindow(Current?.Editor.SelectedText is { Length: > 0 and < 200 } s && !s.Contains('\n') ? s.Trim('\'', '"') : null).Show();
    private void OnEvaluator(object sender, RoutedEventArgs e) => new EvaluatorWindow(EvaluateForToolAsync).Show();
    private void OnPipelineBuilder(object sender, RoutedEventArgs e) => new PipelineBuilderWindow(InsertIntoEditor).Show();
    private void OnObjectInspector(object sender, RoutedEventArgs e) => new ObjectInspectorWindow().Show();

    private void OnPathHelper(object sender, RoutedEventArgs e)
    {
        var baseDir = Current?.WorkingDirectory ?? (Current?.Path is { } p ? Path.GetDirectoryName(p) : null) ?? Settings.LastWorkingDirectory;
        new PathHelperWindow(baseDir, Current?.Editor.SelectedText is { Length: > 0 and < 400 } s && !s.Contains('\n') ? s.Trim('\'', '"') : null).Show();
    }

    private void OnCompare(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        string? savedText = null;
        if (doc?.Path != null && File.Exists(doc.Path)) { try { savedText = ScriptFile.Load(doc.Path).Text; } catch { } }
        // default: compare the saved file (left) with the editor content (right)
        new CompareWindow(savedText, savedText != null ? Loc.T("gui.compare.saved", doc!.FileName) : null, doc?.Text, doc != null ? Loc.T("gui.compare.editor", doc.FileName) : null).Show();
    }

    private void OnEngines(object sender, RoutedEventArgs e)
    {
        var all = EngineLocator.FindAll();
        var text = all.Count == 0 ? Loc.T("gui.engines.none") : string.Join(Environment.NewLine, all.Select(x => "• " + x.DisplayName + Environment.NewLine + "   " + x.Path));
        if (all.All(x => x.Kind != EngineKind.PowerShell7)) text += Environment.NewLine + Environment.NewLine + Loc.T("gui.engines.no7");
        MessageBox.Show(this, text, Loc.T("gui.cmd.engines"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnOpenDataFolder(object sender, RoutedEventArgs e) => OpenInShell(DataPaths.UserDataDirectory);

    private void OnUserGuide(object sender, RoutedEventArgs e)
    {
        var name = Loc.Language == AppLanguage.English ? "UserGuide-en" : "Benutzerhandbuch-de";
        var candidates = new[] { ".html", ".md" }.Select(x => Path.Combine(DataPaths.DocumentationDirectory, name + x));
        var file = candidates.FirstOrDefault(File.Exists);
        if (file != null) OpenInShell(file);
        else ShowReference(null);
    }

    private void OnShortcuts(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, ShortcutHelpText(), Loc.T("gui.cmd.shortcuts"), MessageBoxButton.OK, MessageBoxImage.Information);

    private void OnLimitations(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, Loc.T("gui.help.limitations"), Loc.T("gui.cmd.limitations"), MessageBoxButton.OK, MessageBoxImage.Information);

    private void OnAbout(object sender, RoutedEventArgs e)
    {
        var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        MessageBox.Show(this, Loc.T("gui.help.about", version, DataPaths.Home, DataPaths.UserDataDirectory), Loc.T("gui.cmd.about"), MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OpenInShell(string path)
    {
        try
        {
            if (Directory.Exists(path) || File.Exists(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else ShowError(Loc.T("gui.error.notFound", path));
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }
}
