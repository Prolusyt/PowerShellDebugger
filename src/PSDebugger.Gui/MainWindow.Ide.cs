using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Editor;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>A keyboard shortcut (key + modifiers) with a display text in the current language.</summary>
public readonly record struct Shortcut(Key Key, ModifierKeys Mods)
{
    public override string ToString()
    {
        bool de = Loc.Language == AppLanguage.German;
        var parts = new List<string>();
        if (Mods.HasFlag(ModifierKeys.Control)) parts.Add(de ? "Strg" : "Ctrl");
        if (Mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Mods.HasFlag(ModifierKeys.Shift)) parts.Add(de ? "Umschalt" : "Shift");
        parts.Add(Key switch
        {
            Key.Left => "←", Key.Right => "→", Key.Up => "↑", Key.Down => "↓",
            Key.Enter => de ? "Eingabe" : "Enter", Key.Space => de ? "Leertaste" : "Space",
            Key.Back => de ? "Rücktaste" : "Backspace", Key.Escape => "Esc",
            Key.Add => "Num +", Key.Subtract => "Num -", Key.OemPlus => "+", Key.OemMinus => "-",
            Key.OemPeriod => ".", Key.OemComma => ",", Key.OemQuestion => de ? "#" : "/", Key.Divide => "Num /",
            Key.Pause or Key.Cancel => de ? "Pause" : "Break", Key.LeftShift or Key.RightShift => de ? "Umschalt" : "Shift",
            >= Key.D0 and <= Key.D9 => ((int)(Key - Key.D0)).ToString(),
            _ => Key.ToString(),
        });
        return string.Join("+", parts);
    }
}

/// <summary>A command of the IDE: menu entry, shortcut (per keymap) and entry in "Find action".</summary>
public sealed class IdeAction
{
    public string Id { get; init; } = "";
    public string TitleKey { get; init; } = "";
    public string Category { get; init; } = "";
    public Action Run { get; init; } = () => { };
    public Shortcut[] Standard { get; init; } = Array.Empty<Shortcut>();
    public Shortcut[] IntelliJ { get; init; } = Array.Empty<Shortcut>();
    /// <summary>Only when the keyboard focus is in the editor (line operations and the like).</summary>
    public bool EditorOnly { get; init; }
    /// <summary>The key is handled by the editor itself (undo, copy, …): shown, not dispatched by the window.</summary>
    public bool DisplayOnly { get; init; }
    public string Title => Loc.T(TitleKey);
}

public partial class MainWindow
{
    private readonly List<IdeAction> _actions = new();
    private readonly Dictionary<string, IdeAction> _actionById = new(StringComparer.Ordinal);
    private DateTime _lastShift = DateTime.MinValue;
    private readonly List<(DocumentTab doc, int offset)> _back = new();
    private readonly List<(DocumentTab doc, int offset)> _forward = new();
    private MenuItem? _keymapStandardItem, _keymapIntelliJItem, _breadcrumbsItem, _leftPanelItem, _autoPairsItem, _occurrencesItem;

    private bool IntelliJKeys => string.Equals(Settings.Keymap, "IntelliJ", StringComparison.OrdinalIgnoreCase);

    // ================================================================== actions and keymaps

    private static Shortcut K(Key key, ModifierKeys mods = ModifierKeys.None) => new(key, mods);
    private const ModifierKeys C = ModifierKeys.Control, S = ModifierKeys.Shift, A = ModifierKeys.Alt;

    private void InitIde()
    {
        void Add(string id, string titleKey, string category, Action run, Shortcut[] std, Shortcut[]? ij = null, bool editorOnly = false, bool displayOnly = false)
        {
            var a = new IdeAction { Id = id, TitleKey = titleKey, Category = category, Run = run, Standard = std, IntelliJ = ij ?? std, EditorOnly = editorOnly, DisplayOnly = displayOnly };
            _actions.Add(a);
            _actionById[id] = a;
        }
        Action R(RoutedEventHandler h) => () => h(this, new RoutedEventArgs());
        Action Ed(Action<ScriptEditor> f) => () => { if (Current != null) f(Current.Editor); };
        Shortcut[] N() => Array.Empty<Shortcut>();

        // file
        Add("OnNew", "gui.cmd.new", "file", R(OnNew), new[] { K(Key.N, C) });
        Add("OnOpen", "gui.cmd.open", "file", R(OnOpen), new[] { K(Key.O, C) });
        Add("OnOpenFolder", "ide.cmd.openFolder", "file", R(OnOpenFolder), N());
        Add("OnSave", "gui.cmd.save", "file", R(OnSave), new[] { K(Key.S, C) });
        Add("OnSaveAs", "gui.cmd.saveAs", "file", R(OnSaveAs), new[] { K(Key.S, C | S) });
        Add("OnPasteAsNew", "gui.cmd.pasteAsNew", "file", R(OnPasteAsNew), new[] { K(Key.V, C | S) });
        Add("OnCloseTab", "gui.cmd.closeTab", "file", R(OnCloseTab), new[] { K(Key.W, C), K(Key.F4, C) }, new[] { K(Key.F4, C) });
        Add("NextTab", "ide.cmd.nextTab", "file", () => CycleTabs(+1), new[] { K(Key.Tab, C) });
        Add("PrevTab", "ide.cmd.prevTab", "file", () => CycleTabs(-1), new[] { K(Key.Tab, C | S) });

        // edit (handled by the editor itself, listed for menus and help)
        Add("OnUndo", "gui.cmd.undo", "edit", R(OnUndo), new[] { K(Key.Z, C) }, displayOnly: true);
        Add("OnRedo", "gui.cmd.redo", "edit", R(OnRedo), new[] { K(Key.Y, C) }, new[] { K(Key.Z, C | S) }, editorOnly: true);
        Add("OnCut", "gui.cmd.cut", "edit", R(OnCut), new[] { K(Key.X, C) }, displayOnly: true);
        Add("OnCopy", "gui.cmd.copy", "edit", R(OnCopy), new[] { K(Key.C, C) }, displayOnly: true);
        Add("OnPaste", "gui.cmd.paste", "edit", R(OnPaste), new[] { K(Key.V, C) }, displayOnly: true);
        Add("OnSelectAll", "gui.cmd.selectAll", "edit", R(OnSelectAll), new[] { K(Key.A, C) }, displayOnly: true);
        Add("OnFind", "gui.cmd.find", "edit", R(OnFind), new[] { K(Key.F, C) }, displayOnly: true);
        Add("OnReplace", "gui.cmd.replace", "edit", R(OnReplace), new[] { K(Key.H, C) }, new[] { K(Key.R, C), K(Key.H, C) });
        Add("OnGoToLine", "gui.cmd.goToLine", "edit", R(OnGoToLine), new[] { K(Key.G, C) });
        Add("OnComplete", "gui.cmd.complete", "edit", R(OnComplete), new[] { K(Key.Space, C) }, displayOnly: true);
        Add("Duplicate", "ide.cmd.duplicate", "edit", Ed(e => e.DuplicateLineOrSelection()), new[] { K(Key.D, C) }, editorOnly: true);
        Add("DeleteLine", "ide.cmd.deleteLine", "edit", Ed(e => e.DeleteLines()), new[] { K(Key.K, C | S) }, new[] { K(Key.Y, C) }, editorOnly: true);
        Add("MoveLineUp", "ide.cmd.moveLineUp", "edit", Ed(e => e.MoveLines(-1)), new[] { K(Key.Up, A | S), K(Key.Up, A) }, new[] { K(Key.Up, A | S) }, editorOnly: true);
        Add("MoveLineDown", "ide.cmd.moveLineDown", "edit", Ed(e => e.MoveLines(+1)), new[] { K(Key.Down, A | S), K(Key.Down, A) }, new[] { K(Key.Down, A | S) }, editorOnly: true);
        Add("ExpandSelection", "ide.cmd.expandSelection", "edit", Ed(e => e.ExpandSelection()), new[] { K(Key.Right, A | S) }, new[] { K(Key.W, C) }, editorOnly: true);
        Add("ShrinkSelection", "ide.cmd.shrinkSelection", "edit", Ed(e => e.ShrinkSelection()), new[] { K(Key.Left, A | S) }, new[] { K(Key.W, C | S) }, editorOnly: true);

        // code
        Add("OnToggleComment", "gui.cmd.toggleComment", "code", R(OnToggleComment), new[] { K(Key.K, C), K(Key.OemQuestion, C) }, new[] { K(Key.OemQuestion, C), K(Key.Divide, C) }, editorOnly: true);
        Add("OnFormat", "gui.cmd.format", "code", R(OnFormat), new[] { K(Key.L, C | A) });
        Add("ExpandShortForms", "ide.cmd.expandShortForms", "code", () => ApplyShortForms(expand: true), N(), editorOnly: true);
        Add("ShortenCommands", "ide.cmd.shortenCommands", "code", () => ApplyShortForms(expand: false), N(), editorOnly: true);
        Add("AliasTable", "ide.cmd.aliasTable", "code", () => ShowAliasTable(null), N());
        Add("QuickFix", "ide.cmd.quickFix", "code", () => ShowQuickFixes(), new[] { K(Key.OemPeriod, C) }, new[] { K(Key.Enter, A) }, editorOnly: true);
        Add("Templates", "ide.cmd.templates", "code", Ed(e => e.ShowTemplates()), new[] { K(Key.J, C) }, editorOnly: true);
        Add("SurroundWith", "ide.cmd.surround", "code", Ed(e => e.ShowSurroundWith()), new[] { K(Key.T, C | A) }, editorOnly: true);
        Add("ParameterInfo", "ide.cmd.parameterInfo", "code", ShowParameterInfo, new[] { K(Key.Space, C | S) }, new[] { K(Key.P, C) }, editorOnly: true);
        Add("OnHelpAtCaret", "gui.cmd.helpAtCaret", "code", R(OnHelpAtCaret), new[] { K(Key.F1) }, new[] { K(Key.F1) });
        Add("QuickDoc", "ide.cmd.quickDoc", "code", () => { if (Current?.Editor.ShowQuickDocAtCaret() == false) SetStatus(Loc.T("ide.status.noCommand")); }, new[] { K(Key.Q, C) }, new[] { K(Key.Q, C) }, editorOnly: true);
        Add("Rename", "ide.cmd.rename", "code", RenameAtCaret, new[] { K(Key.F2) }, new[] { K(Key.F6, S) }, editorOnly: true);
        Add("FoldCollapse", "ide.cmd.foldCollapse", "code", Ed(e => e.FoldAtCaret(true)), new[] { K(Key.Subtract, C) }, editorOnly: true);
        Add("FoldExpand", "ide.cmd.foldExpand", "code", Ed(e => e.FoldAtCaret(false)), new[] { K(Key.Add, C) }, editorOnly: true);
        Add("FoldCollapseAll", "ide.cmd.foldCollapseAll", "code", Ed(e => e.FoldAll(true)), new[] { K(Key.Subtract, C | S) }, editorOnly: true);
        Add("FoldExpandAll", "ide.cmd.foldExpandAll", "code", Ed(e => e.FoldAll(false)), new[] { K(Key.Add, C | S) }, editorOnly: true);

        // navigate
        Add("SearchEverywhere", "ide.cmd.searchEverywhere", "navigate", () => ShowQuickOpen(QuickOpenMode.All), N());
        Add("GoToFile", "ide.cmd.goToFile", "navigate", () => ShowQuickOpen(QuickOpenMode.Files), new[] { K(Key.P, C) }, new[] { K(Key.N, C | S) });
        Add("GoToSymbol", "ide.cmd.goToSymbol", "navigate", () => ShowQuickOpen(QuickOpenMode.Symbols), new[] { K(Key.O, C | S) }, new[] { K(Key.N, C | A | S), K(Key.F12, C) });
        Add("FindAction", "ide.cmd.findAction", "navigate", () => ShowQuickOpen(QuickOpenMode.Actions), new[] { K(Key.P, C | S) }, new[] { K(Key.A, C | S) });
        Add("RecentFiles", "ide.cmd.recentFiles", "navigate", () => ShowQuickOpen(QuickOpenMode.Recent), new[] { K(Key.E, C) });
        Add("GoToDeclaration", "ide.cmd.goToDeclaration", "navigate", () => GoToDeclaration(null), new[] { K(Key.F12) }, new[] { K(Key.B, C) }, editorOnly: true);
        Add("FindUsages", "ide.cmd.findUsages", "navigate", FindUsages, new[] { K(Key.F12, S) }, new[] { K(Key.F7, A) }, editorOnly: true);
        Add("FindInFiles", "ide.cmd.findInFiles", "navigate", R(OnFindInFiles), new[] { K(Key.F, C | S) });
        Add("NextError", "ide.cmd.nextError", "navigate", () => { if (Current?.Editor.GoToNextDiagnostic(true) == false) SetStatus(Loc.T("ide.status.noFindings")); }, new[] { K(Key.F4) }, new[] { K(Key.F2) });
        Add("PrevError", "ide.cmd.prevError", "navigate", () => { if (Current?.Editor.GoToNextDiagnostic(false) == false) SetStatus(Loc.T("ide.status.noFindings")); }, new[] { K(Key.F4, S) }, new[] { K(Key.F2, S) });
        Add("Back", "ide.cmd.back", "navigate", () => NavigateHistory(back: true), new[] { K(Key.Left, A) }, new[] { K(Key.Left, C | A) });
        Add("Forward", "ide.cmd.forward", "navigate", () => NavigateHistory(back: false), new[] { K(Key.Right, A) }, new[] { K(Key.Right, C | A) });
        Add("ProjectWindow", "ide.cmd.projectWindow", "navigate", () => ShowLeftTab(ProjectTab), new[] { K(Key.D1, A) });
        Add("StructureWindow", "ide.cmd.structureWindow", "navigate", () => ShowLeftTab(StructureTab), new[] { K(Key.D7, A) });
        Add("FindWindow", "ide.cmd.findWindow", "navigate", () => BottomTabs.SelectedItem = FindTab, new[] { K(Key.D3, A) });
        Add("TodoWindow", "ide.cmd.todoWindow", "navigate", () => { BottomTabs.SelectedItem = TodoTab; RefreshTodos(); }, new[] { K(Key.D6, A) });
        Add("ToggleLeftPanel", "ide.cmd.toggleLeftPanel", "navigate", () => SetLeftPanel(!Settings.ShowLeftPanel), N());

        // analyse
        Add("OnAnalyze", "gui.cmd.analyze", "analyze", R(OnAnalyze), new[] { K(Key.F7) }, new[] { K(Key.I, C | A | S) });
        Add("OnExplain", "gui.cmd.explain", "analyze", R(OnExplain), new[] { K(Key.F8) }, new[] { K(Key.E, C | A | S) });
        Add("OnReference", "gui.cmd.reference", "analyze", R(OnReference), new[] { K(Key.F1, S) });
        Add("OnMicrosoftDocs", "gui.cmd.msdocs", "analyze", R(OnMicrosoftDocs), new[] { K(Key.F1, C) });
        Add("OnSubmissionCheck", "exam.cmd.submissionCheck", "analyze", R(OnSubmissionCheck), new[] { K(Key.F7, C | S) });
        Add("OnScanFolder", "scan.menu", "analyze", R(OnScanFolder), N());
        Add("OnScanReport", "scan.reportMenu", "analyze", R(OnScanReport), N());
        Add("OnHowTo", "exam.cmd.howTo", "tools", R(OnHowTo), new[] { K(Key.H, C | S) });
        Add("OnTestData", "exam.cmd.testData", "tools", R(OnTestData), N());
        Add("OnExplainErrorText", "errtext.menu", "tools", R(OnExplainErrorText), N());

        // run / debug
        Add("OnDebugStart", "gui.cmd.debugStart", "debug", () => { if (IsPaused) OnContinue(this, new RoutedEventArgs()); else OnDebugStart(this, new RoutedEventArgs()); },
            new[] { K(Key.F5) }, new[] { K(Key.F9, S), K(Key.F5) });
        Add("OnContinue", "gui.cmd.continue", "debug", () => { if (IsPaused) OnContinue(this, new RoutedEventArgs()); else OnDebugStart(this, new RoutedEventArgs()); },
            new[] { K(Key.F5) }, new[] { K(Key.F9) });
        Add("OnRunNoDebug", "gui.cmd.runNoDebug", "debug", R(OnRunNoDebug), new[] { K(Key.F5, C) }, new[] { K(Key.F10, S), K(Key.F5, C) });
        Add("OnStop", "gui.cmd.stop", "debug", R(OnStop), new[] { K(Key.F5, S) }, new[] { K(Key.F2, C), K(Key.F5, S) });
        Add("OnRestart", "gui.cmd.restart", "debug", R(OnRestart), new[] { K(Key.F5, C | S) });
        Add("OnRestartToCursor", "ext.cmd.restartToCursor", "debug", R(OnRestartToCursor), new[] { K(Key.F10, C | S) }, new[] { K(Key.F10, C | S) });
        Add("OnPause", "gui.cmd.pause", "debug", R(OnPause), new[] { K(Key.Pause, C), K(Key.Cancel, C) });
        Add("OnToggleBreakpoint", "gui.cmd.toggleBreakpoint", "debug", R(OnToggleBreakpoint), new[] { K(Key.F9) }, new[] { K(Key.F8, C) });
        Add("OnStepOver", "gui.cmd.stepOver", "debug", R(OnStepOver), new[] { K(Key.F10) }, new[] { K(Key.F8) });
        Add("OnStepInto", "gui.cmd.stepInto", "debug", R(OnStepInto), new[] { K(Key.F11) }, new[] { K(Key.F7) });
        Add("OnStepOut", "gui.cmd.stepOut", "debug", R(OnStepOut), new[] { K(Key.F11, S) }, new[] { K(Key.F8, S) });
        Add("OnRunToCursor", "gui.cmd.runToCursor", "debug", R(OnRunToCursor), new[] { K(Key.F10, C) }, new[] { K(Key.F9, A) });
        Add("ViewBreakpoints", "ide.cmd.viewBreakpoints", "debug", () => BottomTabs.SelectedItem = BreakpointsTab, N(), new[] { K(Key.F8, C | S) });
        Add("OnEvaluator", "gui.cmd.evaluator", "debug", R(OnEvaluator), N(), new[] { K(Key.F8, A) });

        // view (editor handles zoom keys itself)
        Add("OnZoomIn", "gui.cmd.zoomIn", "view", R(OnZoomIn), new[] { K(Key.OemPlus, C) }, displayOnly: true);
        Add("OnZoomOut", "gui.cmd.zoomOut", "view", R(OnZoomOut), new[] { K(Key.OemMinus, C) }, displayOnly: true);
        Add("OnZoomReset", "gui.cmd.zoomReset", "view", R(OnZoomReset), new[] { K(Key.D0, C) }, displayOnly: true);
        foreach (var name in new[] { "OnThemeLight", "OnThemeDark", "OnToggleTheme", "OnToggleLanguage", "OnExamples", "OnPatternTester", "OnPipelineBuilder", "OnObjectInspector", "OnPathHelper", "OnCompare", "OnPipelineAtCaret", "OnEstimate", "OnUserGuide", "OnShortcuts", "OnAbout" })
        {
            var mi = GetType().GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (mi == null) continue;
            var key = "gui.cmd." + char.ToLowerInvariant(name[2]) + name[3..];
            if (!Loc.Has(key)) continue;
            Add(name, key, "tools", () => mi.Invoke(this, new object[] { this, new RoutedEventArgs() }), N());
        }
        foreach (var name in new[] { "OnLocalHistory", "OnQuiz", "OnTemplates", "OnLearningPath", "OnMistakeStats", "OnCheatSheet", "OnPresentationMode", "OnNewModule" })
        {
            var mi = GetType().GetMethod(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (mi == null) continue;
            var key = "ext.cmd." + char.ToLowerInvariant(name[2]) + name[3..];
            if (!Loc.Has(key)) continue;
            Add(name, key, "tools", () => mi.Invoke(this, new object[] { this, new RoutedEventArgs() }), N());
        }

        BuildIdeMenus();
        Settings.Keymap = IntelliJKeys ? "IntelliJ" : "Standard";
        SetLeftPanel(Settings.ShowLeftPanel, save: false);
        LeftColumn.Width = new GridLength(Math.Clamp(Settings.LeftPanelWidth, 150, 600));
        if (!string.IsNullOrEmpty(Settings.ProjectFolder) && Directory.Exists(Settings.ProjectFolder)) LoadProject(Settings.ProjectFolder, save: false);
        BuildRecentFoldersMenu();
    }

    private Shortcut[] ShortcutsOf(IdeAction a) => IntelliJKeys ? a.IntelliJ : a.Standard;

    /// <summary>Window-level key dispatch for the active keymap. true = handled.</summary>
    private bool DispatchShortcut(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        // double Shift = search everywhere (IntelliJ)
        if (key is Key.LeftShift or Key.RightShift)
        {
            if (!e.IsRepeat && mods == ModifierKeys.Shift)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastShift).TotalMilliseconds < 400) { _lastShift = DateTime.MinValue; ShowQuickOpen(QuickOpenMode.All); return true; }
                _lastShift = now;
            }
            return false;
        }
        _lastShift = DateTime.MinValue;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return false;

        bool inEditor = Keyboard.FocusedElement is DependencyObject fe && Current != null && IsDescendant(Current.Editor, fe);
        var sc = new Shortcut(key, mods);
        foreach (var a in _actions)
        {
            if (a.DisplayOnly || (a.EditorOnly && !inEditor)) continue;
            if (!ShortcutsOf(a).Contains(sc)) continue;
            // F5 is listed for "start" and "continue": the first match decides (it handles both)
            a.Run();
            return true;
        }
        return false;
    }

    // ================================================================== menus

    private MenuItem ActionItem(string id)
    {
        var a = _actionById[id];
        var item = new MenuItem { Tag = id };
        item.SetBinding(HeaderedItemsControl.HeaderProperty, new System.Windows.Data.Binding($"[{a.TitleKey}]") { Source = Localization.LocSource.Instance });
        item.Click += (_, _) => a.Run();
        return item;
    }

    private MenuItem LocItem(string key, RoutedEventHandler click, bool checkable = false)
    {
        var item = new MenuItem { IsCheckable = checkable };
        item.SetBinding(HeaderedItemsControl.HeaderProperty, new System.Windows.Data.Binding($"[{key}]") { Source = Localization.LocSource.Instance });
        item.Click += click;
        return item;
    }

    private void BuildIdeMenus()
    {
        // Edit: line operations
        EditMenu.Items.Add(new Separator());
        foreach (var id in new[] { "Duplicate", "DeleteLine", "MoveLineUp", "MoveLineDown", "ExpandSelection", "ShrinkSelection" })
            EditMenu.Items.Add(ActionItem(id));

        // Code (IntelliJ: Code + Refactor)
        var code = new MenuItem();
        code.SetBinding(HeaderedItemsControl.HeaderProperty, new System.Windows.Data.Binding("[ide.menu.code]") { Source = Localization.LocSource.Instance });
        foreach (var id in new[] { "QuickFix", "Rename", null, "Templates", "SurroundWith", "ParameterInfo", "OnHelpAtCaret", null, "OnFormat", "OnToggleComment", null, "ExpandShortForms", "ShortenCommands", "AliasTable", null, "FoldCollapse", "FoldExpand", "FoldCollapseAll", "FoldExpandAll" })
            code.Items.Add(id == null ? new Separator() : ActionItem(id));

        // Navigate
        var nav = new MenuItem();
        nav.SetBinding(HeaderedItemsControl.HeaderProperty, new System.Windows.Data.Binding("[ide.menu.navigate]") { Source = Localization.LocSource.Instance });
        foreach (var id in new[] { "SearchEverywhere", "GoToFile", "GoToSymbol", "RecentFiles", "FindAction", null, "GoToDeclaration", "FindUsages", "FindInFiles", null, "NextError", "PrevError", "Back", "Forward", null, "ProjectWindow", "StructureWindow", "FindWindow", "TodoWindow" })
            nav.Items.Add(id == null ? new Separator() : ActionItem(id));

        int editIndex = MainMenu.Items.IndexOf(EditMenu);
        MainMenu.Items.Insert(editIndex + 1, code);
        MainMenu.Items.Insert(editIndex + 2, nav);

        // View: tool windows, editor options, keymap
        ViewMenu.Items.Add(new Separator());
        _leftPanelItem = LocItem("ide.cmd.toggleLeftPanel", (_, _) => SetLeftPanel(_leftPanelItem!.IsChecked), checkable: true);
        _breadcrumbsItem = LocItem("ide.cmd.breadcrumbs", (_, _) => { Settings.ShowBreadcrumbs = _breadcrumbsItem!.IsChecked; ApplyEditorOptions(); SaveSettingsQuietly(); }, checkable: true);
        _autoPairsItem = LocItem("ide.cmd.autoPairs", (_, _) => { Settings.AutoClosePairs = _autoPairsItem!.IsChecked; ApplyEditorOptions(); SaveSettingsQuietly(); }, checkable: true);
        _occurrencesItem = LocItem("ide.cmd.occurrences", (_, _) => { Settings.HighlightOccurrences = _occurrencesItem!.IsChecked; ApplyEditorOptions(); SaveSettingsQuietly(); }, checkable: true);
        ViewMenu.Items.Add(_leftPanelItem);
        ViewMenu.Items.Add(_breadcrumbsItem);
        ViewMenu.Items.Add(_autoPairsItem);
        ViewMenu.Items.Add(_occurrencesItem);
        var keymap = new MenuItem();
        keymap.SetBinding(HeaderedItemsControl.HeaderProperty, new System.Windows.Data.Binding("[ide.cmd.keymap]") { Source = Localization.LocSource.Instance });
        _keymapStandardItem = LocItem("ide.keymap.standard", (_, _) => SetKeymap("Standard"), checkable: true);
        _keymapIntelliJItem = LocItem("ide.keymap.intellij", (_, _) => SetKeymap("IntelliJ"), checkable: true);
        keymap.Items.Add(_keymapStandardItem);
        keymap.Items.Add(_keymapIntelliJItem);
        ViewMenu.Items.Add(keymap);
        SyncIdeChecks();
    }

    private void SyncIdeChecks()
    {
        if (_keymapStandardItem == null) return;
        _keymapStandardItem.IsChecked = !IntelliJKeys;
        _keymapIntelliJItem!.IsChecked = IntelliJKeys;
        _leftPanelItem!.IsChecked = Settings.ShowLeftPanel;
        _breadcrumbsItem!.IsChecked = Settings.ShowBreadcrumbs;
        _autoPairsItem!.IsChecked = Settings.AutoClosePairs;
        _occurrencesItem!.IsChecked = Settings.HighlightOccurrences;
    }

    private void SetKeymap(string keymap)
    {
        Settings.Keymap = keymap;
        SaveSettingsQuietly();
        SyncIdeChecks();
        UpdateGestureTexts();
        SetStatus(Loc.T("ide.status.keymap", Loc.T(IntelliJKeys ? "ide.keymap.intellij" : "ide.keymap.standard")));
    }

    /// <summary>Shortcut texts of all menu items with an action id, for the active keymap and language.</summary>
    private void UpdateGestureTexts()
    {
        void Walk(ItemsControl parent)
        {
            foreach (var item in parent.Items.OfType<MenuItem>())
            {
                if (item.Tag is string id && _actionById.TryGetValue(id, out var a))
                    item.InputGestureText = ShortcutsOf(a).FirstOrDefault() is { Key: not Key.None } sc ? sc.ToString() : "";
                Walk(item);
            }
        }
        Walk(MainMenu);
        if (_actionById.TryGetValue("SearchEverywhere", out _))
            foreach (var item in MainMenu.Items.OfType<MenuItem>().SelectMany(m => m.Items.OfType<MenuItem>()).Where(m => (m.Tag as string) == "SearchEverywhere"))
                item.InputGestureText = Loc.Pick("Umschalt, Umschalt", "Shift, Shift");
    }

    private void ApplyEditorOptions()
    {
        foreach (var d in _docs) ApplyEditorOptions(d);
        SyncIdeChecks();
    }

    private void ApplyEditorOptions(DocumentTab d)
    {
        d.Editor.AutoClosePairs = Settings.AutoClosePairs;
        d.Editor.HighlightOccurrences = Settings.HighlightOccurrences;
        d.View.ShowBreadcrumbs = Settings.ShowBreadcrumbs;
    }

    /// <summary>Called for every new document tab.</summary>
    private void AttachIde(DocumentTab doc)
    {
        ApplyEditorOptions(doc);
        doc.Editor.CtrlClick += offset => { doc.Editor.CaretOffset = offset; GoToDeclaration(doc); };
        doc.Editor.NavigatorUpdated += (_, _) => { if (ReferenceEquals(doc, Current)) { RefreshStructure(); if (TodoScopeFile.IsChecked == true && BottomTabs.SelectedItem == TodoTab) RefreshTodos(); } };
    }

    // ================================================================== left panel

    private void SetLeftPanel(bool visible, bool save = true)
    {
        Settings.ShowLeftPanel = visible;
        if (visible)
        {
            LeftTabs.Visibility = Visibility.Visible;
            LeftSplitter.Visibility = Visibility.Visible;
            LeftColumn.Width = new GridLength(Math.Clamp(Settings.LeftPanelWidth, 150, 600));
            LeftSplitterColumn.Width = new GridLength(5);
        }
        else
        {
            if (LeftColumn.ActualWidth > 0) Settings.LeftPanelWidth = LeftColumn.ActualWidth;
            LeftTabs.Visibility = Visibility.Collapsed;
            LeftSplitter.Visibility = Visibility.Collapsed;
            LeftColumn.Width = new GridLength(0);
            LeftSplitterColumn.Width = new GridLength(0);
        }
        if (save) SaveSettingsQuietly();
        SyncIdeChecks();
    }

    private void ShowLeftTab(TabItem tab)
    {
        if (!Settings.ShowLeftPanel) SetLeftPanel(true);
        LeftTabs.SelectedItem = tab;
        if (tab == StructureTab) RefreshStructure();
        Dispatcher.BeginInvoke(() => (tab == ProjectTab ? (UIElement)ProjectTree : StructureTree).Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    // ================================================================== project (folder tree)

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = Loc.T("ide.cmd.openFolder"),
            InitialDirectory = Settings.ProjectFolder ?? (Current?.Path is { } p ? Path.GetDirectoryName(p) : null) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) == true) LoadProject(dlg.FolderName);
    }

    private void OnCloseFolder(object sender, RoutedEventArgs e)
    {
        Settings.ProjectFolder = null;
        SaveSettingsQuietly();
        ProjectTree.Items.Clear();
        ProjectHint.Visibility = Visibility.Visible;
        _projectFiles = null;
    }

    private List<string>? _projectFiles;

    /// <summary>Shows a folder as project. Only lists files: nothing is opened, changed or run.</summary>
    public void LoadProject(string folder, bool save = true)
    {
        if (!Directory.Exists(folder)) { ShowError(Loc.T("ide.project.missing", folder)); return; }
        folder = Path.GetFullPath(folder);
        Settings.ProjectFolder = folder;
        Settings.RecentFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        Settings.RecentFolders.Insert(0, folder);
        if (Settings.RecentFolders.Count > 10) Settings.RecentFolders.RemoveRange(10, Settings.RecentFolders.Count - 10);
        if (save) SaveSettingsQuietly();
        BuildRecentFoldersMenu();
        ProjectTree.Items.Clear();
        var root = FolderNode(folder, isRoot: true);
        ProjectTree.Items.Add(root);
        root.IsExpanded = true;
        ProjectHint.Visibility = Visibility.Collapsed;
        _projectFiles = null;
        if (!Settings.ShowLeftPanel && save) SetLeftPanel(true);
        if (save) LeftTabs.SelectedItem = ProjectTab;
    }

    private void BuildRecentFoldersMenu()
    {
        RecentFoldersMenu.Items.Clear();
        foreach (var f in Settings.RecentFolders.Where(Directory.Exists))
        {
            var item = new MenuItem { Header = f.Replace("_", "__") };
            item.Click += (_, _) => LoadProject(f);
            RecentFoldersMenu.Items.Add(item);
        }
        RecentFoldersMenu.IsEnabled = RecentFoldersMenu.Items.Count > 0;
    }

    private static readonly HashSet<string> ScriptExtensions = new(ProjectSearch.ScriptExtensions, StringComparer.OrdinalIgnoreCase);

    private TreeViewItem FolderNode(string path, bool isRoot = false)
    {
        var item = new TreeViewItem { Header = NodeHeader(isRoot ? path : Path.GetFileName(path), "", null), Tag = path };
        item.Items.Add(new TreeViewItem { Header = Loc.T("tools.common.loading") }); // placeholder until expanded
        item.Expanded += (_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, item)) return;
            if (item.Items.Count == 1 && item.Items[0] is TreeViewItem { Tag: null }) FillFolder(item, path);
        };
        item.ContextMenu = ProjectContextMenu(path, isFolder: true);
        return item;
    }

    private void FillFolder(TreeViewItem item, string path)
    {
        item.Items.Clear();
        try
        {
            foreach (var d in Directory.GetDirectories(path).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(d);
                try { if ((File.GetAttributes(d) & (FileAttributes.Hidden | FileAttributes.System)) != 0 && name.StartsWith('.')) continue; } catch { continue; }
                if (name is ".git" or ".vs" or ".idea") continue;
                item.Items.Add(FolderNode(d));
            }
            foreach (var f in Directory.GetFiles(path).OrderBy(f => ScriptExtensions.Contains(Path.GetExtension(f)) ? 0 : 1).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                bool script = ScriptExtensions.Contains(Path.GetExtension(f));
                var node = new TreeViewItem { Header = NodeHeader(Path.GetFileName(f), script ? "" : "", script ? "Syntax.Command" : null), Tag = f, ToolTip = f };
                node.ContextMenu = ProjectContextMenu(f, isFolder: false);
                item.Items.Add(node);
            }
        }
        catch (Exception ex)
        {
            item.Items.Add(new TreeViewItem { Header = Loc.T("ide.project.unreadable", ex.Message), IsEnabled = false });
        }
    }

    private static object NodeHeader(string text, string glyph, string? glyphBrush)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var g = new TextBlock { Text = glyph, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        g.SetResourceReference(StyleProperty, "Glyph");
        if (glyphBrush != null) g.SetResourceReference(TextBlock.ForegroundProperty, glyphBrush);
        panel.Children.Add(g);
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return panel;
    }

    private ContextMenu ProjectContextMenu(string path, bool isFolder)
    {
        var menu = new ContextMenu();
        void Add(string key, Action a)
        {
            var mi = new MenuItem { Header = Loc.T(key) };
            mi.Click += (_, _) => a();
            menu.Items.Add(mi);
        }
        if (!isFolder) Add("ide.project.open", () => OpenFile(path));
        var folder = isFolder ? path : Path.GetDirectoryName(path)!;
        Add("ide.project.newFile", () => NewProjectFile(folder));
        Add("ide.project.newFolder", () => NewProjectFolder(folder));
        menu.Items.Add(new Separator());
        Add("ide.project.findInFolder", () => FindInFiles(folder));
        Add("ide.project.copyPath", () => { try { Clipboard.SetText(path); SetStatus(Loc.T("tools.common.copied")); } catch { SetStatus(Loc.T("tools.common.copyFailed")); } });
        Add("ide.project.showInExplorer", () =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", isFolder ? $"\"{path}\"" : $"/select,\"{path}\"") { UseShellExecute = true }); }
            catch (Exception ex) { ShowError(ex.Message); }
        });
        Add("ide.project.refresh", RefreshProject);
        return menu;
    }

    private void NewProjectFile(string folder)
    {
        var name = TextPromptDialog.Ask(this, Loc.T("ide.project.newFile"), Loc.T("ide.project.newFilePrompt", folder), "Neues-Skript.ps1");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (!Path.HasExtension(name)) name += ".ps1";
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { ShowError(Loc.T("ide.project.invalidName", name)); return; }
        var path = Path.Combine(folder, name);
        if (File.Exists(path)) { ShowError(Loc.T("ide.project.exists", path)); return; } // never overwrite
        try
        {
            PSDebugger.Core.IO.ScriptFile.Save(path, "", PSDebugger.Core.IO.ScriptEncoding.Utf8Bom);
            RefreshProject();
            OpenFile(path);
        }
        catch (Exception ex) { ShowError(Loc.T("gui.error.save", path, ex.Message)); }
    }

    private void NewProjectFolder(string folder)
    {
        var name = TextPromptDialog.Ask(this, Loc.T("ide.project.newFolder"), Loc.T("ide.project.newFolderPrompt", folder), "Neuer Ordner");
        if (string.IsNullOrWhiteSpace(name)) return;
        name = name.Trim();
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { ShowError(Loc.T("ide.project.invalidName", name)); return; }
        try { Directory.CreateDirectory(Path.Combine(folder, name)); RefreshProject(); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void RefreshProject()
    {
        if (Settings.ProjectFolder == null) return;
        // keep expanded folders expanded
        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Collect(ItemsControl c) { foreach (var i in c.Items.OfType<TreeViewItem>()) if (i.IsExpanded && i.Tag is string p) { expanded.Add(p); Collect(i); } }
        Collect(ProjectTree);
        LoadProject(Settings.ProjectFolder, save: false);
        void Restore(ItemsControl c) { foreach (var i in c.Items.OfType<TreeViewItem>().ToList()) if (i.Tag is string p && expanded.Contains(p)) { i.IsExpanded = true; Restore(i); } }
        Restore(ProjectTree);
    }

    private void OnRefreshProject(object sender, RoutedEventArgs e) => RefreshProject();

    private void OnCollapseProject(object sender, RoutedEventArgs e)
    {
        foreach (var i in ProjectTree.Items.OfType<TreeViewItem>())
            foreach (var c in i.Items.OfType<TreeViewItem>()) c.IsExpanded = false;
    }

    /// <summary>Selects the current file in the project tree (expanding its folders).</summary>
    private void OnRevealCurrentFile(object sender, RoutedEventArgs e)
    {
        var file = Current?.Path;
        if (file == null || Settings.ProjectFolder == null || !file.StartsWith(Settings.ProjectFolder, StringComparison.OrdinalIgnoreCase)) { SetStatus(Loc.T("ide.project.notInProject")); return; }
        ItemsControl parent = ProjectTree;
        TreeViewItem? node = ProjectTree.Items.OfType<TreeViewItem>().FirstOrDefault();
        while (node != null)
        {
            node.IsExpanded = true;
            if (node.Tag is string p && string.Equals(p, file, StringComparison.OrdinalIgnoreCase)) { node.IsSelected = true; node.BringIntoView(); return; }
            node = node.Items.OfType<TreeViewItem>().FirstOrDefault(c => c.Tag is string cp && (string.Equals(cp, file, StringComparison.OrdinalIgnoreCase)
                || file.StartsWith(cp.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)));
        }
    }

    private void OnProjectDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ProjectTree.SelectedItem is TreeViewItem { Tag: string path } && File.Exists(path)) { OpenFile(path); e.Handled = true; }
    }

    private void OnProjectKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ProjectTree.SelectedItem is TreeViewItem { Tag: string path } && File.Exists(path)) { OpenFile(path); e.Handled = true; }
    }

    private List<string> ProjectFiles()
    {
        if (_projectFiles != null) return _projectFiles;
        _projectFiles = Settings.ProjectFolder != null && Directory.Exists(Settings.ProjectFolder)
            ? ProjectSearch.Files(Settings.ProjectFolder, max: 20000).ToList()
            : new List<string>();
        return _projectFiles;
    }

    // ================================================================== structure view

    private void RefreshStructure()
    {
        if (LeftTabs.SelectedItem != StructureTab || !Settings.ShowLeftPanel) return;
        var doc = Current;
        StructureTree.Items.Clear();
        var nav = doc?.Editor.CurrentNavigator;
        if (doc == null || nav == null) { StructureHint.Visibility = Visibility.Visible; return; }
        IReadOnlyList<OutlineItem> outline;
        try { outline = nav.Outline(); } catch { return; }
        StructureHint.Visibility = outline.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in outline) StructureTree.Items.Add(OutlineNode(item));
    }

    private static TreeViewItem OutlineNode(OutlineItem item)
    {
        var (glyph, brush) = item.Kind switch
        {
            OutlineKind.Function or OutlineKind.Filter or OutlineKind.Workflow => ("", "Syntax.Command"),
            OutlineKind.Class or OutlineKind.Enum => ("", "Syntax.Type"),
            OutlineKind.Method => ("", "Syntax.Keyword"),
            OutlineKind.Property => ("", "Syntax.Variable"),
            OutlineKind.Region => ("", "Fg.Subtle"),
            OutlineKind.Parameter => ("", "Syntax.Variable"),
            _ => ("", "Syntax.Keyword"),
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        var g = new TextBlock { Text = glyph, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        g.SetResourceReference(StyleProperty, "Glyph");
        g.SetResourceReference(TextBlock.ForegroundProperty, brush);
        panel.Children.Add(g);
        panel.Children.Add(new TextBlock { Text = item.Name, VerticalAlignment = VerticalAlignment.Center });
        if (item.Detail.Length > 0)
        {
            var d = new TextBlock { Text = " " + item.Detail, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
            d.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
            panel.Children.Add(d);
        }
        var node = new TreeViewItem { Header = panel, Tag = item, IsExpanded = item.Kind != OutlineKind.Script, ToolTip = Loc.T("ide.structure.line", item.Line) };
        foreach (var c in item.Children) node.Items.Add(OutlineNode(c));
        return node;
    }

    private void OnStructureActivate(object sender, MouseButtonEventArgs e) => JumpToStructureItem();
    private void OnStructureKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { JumpToStructureItem(); e.Handled = true; } }

    private void JumpToStructureItem()
    {
        if (StructureTree.SelectedItem is not TreeViewItem { Tag: OutlineItem item } || Current == null) return;
        JumpTo(Current, item.NameOffset);
    }

    // ================================================================== navigation (history)

    private void RecordPosition()
    {
        if (Current == null) return;
        var here = (Current, Current.Editor.CaretOffset);
        if (_back.Count > 0 && ReferenceEquals(_back[^1].doc, here.Item1) && Math.Abs(_back[^1].offset - here.Item2) < 2) return;
        _back.Add(here);
        if (_back.Count > 100) _back.RemoveAt(0);
        _forward.Clear();
    }

    /// <summary>Activates the document and puts the caret at the offset (remembered for Back/Forward).</summary>
    private void JumpTo(DocumentTab doc, int offset, int selectLength = 0)
    {
        RecordPosition();
        DocTabs.SelectedItem = doc;
        offset = Math.Clamp(offset, 0, doc.Editor.Document.TextLength);
        var loc = doc.Editor.Document.GetLocation(offset);
        doc.Editor.GoTo(loc.Line, loc.Column, selectLength);
    }

    private void JumpToFile(string path, int line, int column, int length)
    {
        RecordPosition();
        OpenFile(path);
        var doc = _docs.FirstOrDefault(d => d.Path != null && string.Equals(Path.GetFullPath(d.Path), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
        if (doc == null) return;
        DocTabs.SelectedItem = doc;
        Dispatcher.BeginInvoke(() => doc.Editor.GoTo(line, column, length), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void NavigateHistory(bool back)
    {
        var from = back ? _back : _forward;
        var to = back ? _forward : _back;
        while (from.Count > 0)
        {
            var (doc, offset) = from[^1];
            from.RemoveAt(from.Count - 1);
            if (!_docs.Contains(doc)) continue;
            if (Current != null) to.Add((Current, Current.Editor.CaretOffset));
            DocTabs.SelectedItem = doc;
            var loc = doc.Editor.Document.GetLocation(Math.Min(offset, doc.Editor.Document.TextLength));
            doc.Editor.GoTo(loc.Line, loc.Column);
            return;
        }
        SetStatus(Loc.T(back ? "ide.status.noBack" : "ide.status.noForward"));
    }

    // ================================================================== declaration, usages, rename

    private void GoToDeclaration(DocumentTab? doc)
    {
        doc ??= Current;
        if (doc == null) return;
        var nav = doc.Editor.GetNavigator();
        int caret = doc.Editor.CaretOffset;
        var sym = nav.SymbolAt(caret);
        if (sym == null) { SetStatus(Loc.T("ide.status.noSymbol")); return; }
        if (sym.Kind == SymbolKind.Command)
        {
            // a cmdlet has no code in this file: show its help instead
            OnHelpAtCaret(this, new RoutedEventArgs());
            SetStatus(Loc.T("ide.status.commandHelp", sym.Name));
            return;
        }
        var def = nav.Definition(caret);
        if (def == null) { SetStatus(Loc.T("ide.status.noDefinition", (sym.Kind == SymbolKind.Variable ? "$" : "") + sym.Name)); return; }
        if (def.StartOffset <= caret && caret <= def.EndOffset)
        {
            // already on the declaration: like IntelliJ, show the usages instead
            FindUsages();
            return;
        }
        JumpTo(doc, def.StartOffset, def.Length);
        SetStatus(Loc.T("ide.status.declaration", def.Line));
    }

    private void FindUsages()
    {
        var doc = Current;
        if (doc == null) return;
        var nav = doc.Editor.GetNavigator();
        var sym = nav.SymbolAt(doc.Editor.CaretOffset);
        if (sym == null) { SetStatus(Loc.T("ide.status.noSymbol")); return; }
        var occ = nav.Occurrences(doc.Editor.CaretOffset);
        var display = (sym.Kind == SymbolKind.Variable ? "$" : "") + sym.Name;
        FindTree.Items.Clear();
        var fileNode = new TreeViewItem { Header = doc.FileName + "  (" + occ.Count + ")", IsExpanded = true };
        foreach (var o in occ)
        {
            var lineText = doc.Editor.Document.GetText(doc.Editor.Document.GetLineByNumber(o.Line)).Trim();
            var label = $"{o.Line,5}: {lineText}" + (o.IsDefinition ? "   ← " + Loc.T("ide.find.definition") : "");
            fileNode.Items.Add(new TreeViewItem { Header = label, Tag = new FindTarget(doc, null, o.Line, o.Column, o.Length) });
        }
        FindTree.Items.Add(fileNode);
        FindSummary.Text = Loc.T("ide.find.usagesSummary", display, occ.Count, doc.FileName);
        FindTabHeader.Text = Loc.T("ide.tab.find") + " (" + occ.Count + ")";
        BottomTabs.SelectedItem = FindTab;
        SetStatus(FindSummary.Text);
    }

    private void RenameAtCaret()
    {
        var doc = Current;
        if (doc == null) return;
        var ed = doc.Editor;
        var nav = ed.GetNavigator();
        var sym = nav.SymbolAt(ed.CaretOffset);
        if (sym == null) { SetStatus(Loc.T("ide.status.noSymbol")); return; }
        var prefix = sym.Kind == SymbolKind.Variable ? "$" : "";
        var check = nav.Rename(ed.CaretOffset, sym.Name);
        if (!check.Ok) { ShowError(Loc.T(check.MessageKey!, check.MessageArg ?? sym.Name)); return; }
        int count = nav.Occurrences(ed.CaretOffset).Count;
        var input = TextPromptDialog.Ask(this, Loc.T("ide.cmd.rename"), Loc.T("ide.rename.prompt", prefix + sym.Name, count), sym.Name);
        if (input == null || input.Trim().TrimStart('$') == sym.Name) return;
        var result = nav.Rename(ed.CaretOffset, input);
        if (!result.Ok) { ShowError(Loc.T(result.MessageKey!, result.MessageArg ?? input)); return; }
        if (result.MessageKey != null
            && MessageBox.Show(this, Loc.T(result.MessageKey, prefix + result.MessageArg), Loc.T("ide.cmd.rename"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        int caret = ed.CaretOffset;
        using (ed.Document.RunUpdate())
            foreach (var edit in result.Edits.OrderByDescending(x => x.StartOffset))
                ed.Document.Replace(edit.StartOffset, edit.Length, edit.NewText);
        ed.CaretOffset = Math.Min(caret, ed.Document.TextLength);
        SetStatus(Loc.T("ide.rename.done", prefix + sym.Name, prefix + input.Trim().TrimStart('$'), result.Edits.Count));
    }

    private void ShowParameterInfo()
    {
        if (Current?.Editor.ShowParameterInfo() == false) SetStatus(Loc.T("ide.status.noCommand"));
    }

    // ================================================================== Alt+Enter: quick fixes and intentions

    private ContextMenu? ShowQuickFixes()
    {
        var doc = Current;
        if (doc == null) return null;
        var ed = doc.Editor;
        int caret = ed.CaretOffset;
        var line = ed.TextArea.Caret.Line;
        var diags = ed.DiagnosticsAt(caret).ToList();
        if (diags.Count == 0) diags = ed.DiagnosticsOnLine(line).ToList();
        var menu = new ContextMenu { PlacementTarget = ed.TextArea.TextView, Placement = System.Windows.Controls.Primitives.PlacementMode.Relative };
        var r = ed.TextArea.Caret.CalculateCaretRectangle();
        menu.HorizontalOffset = r.Left - ed.TextArea.TextView.ScrollOffset.X;
        menu.VerticalOffset = r.Bottom - ed.TextArea.TextView.ScrollOffset.Y;
        void Item(string text, string glyph, string? brush, Action a)
        {
            var icon = new TextBlock { Text = glyph };
            icon.SetResourceReference(StyleProperty, "Glyph");
            if (brush != null) icon.SetResourceReference(TextBlock.ForegroundProperty, brush);
            var mi = new MenuItem { Header = text, Icon = icon };
            mi.Click += (_, _) => a();
            menu.Items.Add(mi);
        }
        foreach (var d in diags.Where(d => d.HasFix).Take(8))
            Item(Loc.T("ide.quickfix.apply", d.Title + (d.FixIsSuggestion ? " (" + Loc.T("gui.diag.suggestionTag") + ")" : "")), "", d.FixIsSuggestion ? "Sev.Warning" : "Sev.Success", () => _ = ApplyFixesAsync(new[] { d }));
        foreach (var d in diags.Take(8))
            Item(Loc.T("ide.quickfix.explain", d.Title), "", d.Severity == Severity.Error ? "Sev.Error" : "Sev.Warning", () => ShowDiagnosticInList(d));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var sym = ed.GetNavigator().SymbolAt(caret);
        if (sym != null && sym.Kind != SymbolKind.Command)
        {
            Item(Loc.T("ide.quickfix.rename", (sym.Kind == SymbolKind.Variable ? "$" : "") + sym.Name), "", null, RenameAtCaret);
            Item(Loc.T("ide.cmd.findUsages"), "", null, FindUsages);
        }
        if (ed.CommandAtCaret() is { } cmd)
        {
            Item(Loc.T("ide.quickfix.help", cmd.name), "", null, () => OnHelpAtCaret(this, new RoutedEventArgs()));
            Item(Loc.T("ide.cmd.parameterInfo"), "", null, ShowParameterInfo);
        }
        // short forms (aliases such as gps/gsv/select, abbreviated parameters such as -desc)
        var atCmd = ed.CommandAtCaret();
        bool shortFormHere = diags.Any(d => d.RuleId is "PSD2009" or "PSD2010")
            || (atCmd is { } c2 && PSDebugger.Core.Metadata.CommandDatabase.Default.IsAlias(c2.name));
        if (shortFormHere)
        {
            Item(Loc.T("ide.cmd.expandShortForms"), "\uE70F", "Sev.Success", () => ApplyShortForms(expand: true));
            if (atCmd is { } c3 && PSDebugger.Core.Metadata.CommandDatabase.Default.ResolveAlias(c3.name) is { } full)
                Item(Loc.T("ide.quickfix.aliasTable", c3.name, full), "\uE8EC", null, () => ShowAliasTable(c3.name));
            if (Settings.SchoolMode)
                Item(Loc.T("ide.quickfix.allowShortForms"), "\uE7BE", null, () => SetSchoolMode(false));
        }
        Item(Loc.T("ide.cmd.surround"), "", null, () => ed.ShowSurroundWith());
        if (diags.Count == 0 && sym == null) SetStatus(Loc.T("ide.status.noQuickFix"));
        menu.IsOpen = true;
        return menu;
    }

    // ================================================================== short forms (aliases, abbreviated parameters)

    /// <summary>Writes out all aliases and abbreviated parameters of the current script (expand), or turns
    /// common full command names into their usual alias. Changes the editor text only (one undo step), never the file.</summary>
    private int ApplyShortForms(bool expand)
    {
        var doc = Current;
        if (doc == null) return 0;
        var ed = doc.Editor;
        var text = ed.Document.Text;
        var edits = expand ? ShortForms.ExpandEdits(text) : ShortForms.ShortenEdits(text);
        if (edits.Count == 0)
        {
            SetStatus(Loc.T(expand ? "ide.status.noShortForms" : "ide.status.nothingToShorten"));
            return 0;
        }
        int caret = ed.CaretOffset, delta = 0;
        ed.Document.BeginUpdate();
        try
        {
            int lastStart = int.MaxValue;
            foreach (var e in edits.OrderByDescending(e => e.Offset))
            {
                if (e.Offset + e.Length > lastStart) continue;
                ed.Document.Replace(e.Offset, e.Length, e.NewText);
                if (e.Offset + e.Length <= caret) delta += e.NewText.Length - e.Length;
                lastStart = e.Offset;
            }
        }
        finally { ed.Document.EndUpdate(); }
        ed.CaretOffset = Math.Clamp(caret + delta, 0, ed.Document.TextLength);
        int names = edits.Count(e => e.Kind is "alias" or "command"), parameters = edits.Count(e => e.Kind == "parameter");
        SetStatus(expand ? Loc.T("ide.status.shortFormsExpanded", names, parameters) : Loc.T("ide.status.commandsShortened", names));
        _ = AnalyzeAsync(doc, quiet: true);
        return edits.Count;
    }

    private AliasWindow? _aliasWindow;

    private void ShowAliasTable(string? query)
    {
        if (_aliasWindow == null || !_aliasWindow.IsLoaded)
        {
            _aliasWindow = new AliasWindow(InsertAtCaret, cmd => ShowReference(cmd), query) { Owner = this };
            _aliasWindow.Show();
        }
        else if (query != null) _aliasWindow.SetSearch(query);
        _aliasWindow.Activate();
    }

    /// <summary>Inserts text at the caret (replacing the selection) of the current editor.</summary>
    private void InsertAtCaret(string text)
    {
        var doc = Current ?? NewDocument();
        var ed = doc.Editor;
        ed.Document.Replace(ed.SelectionStart, ed.SelectionLength, text);
        ed.TextArea.Focus();
    }

    private void ShowDiagnosticInList(Diagnostic d)
    {
        RightTabs.SelectedItem = AnalysisTab;
        var item = DiagnosticList.Items.OfType<DiagnosticItem>().FirstOrDefault(i => ReferenceEquals(i.Diagnostic, d));
        if (item != null) { DiagnosticList.SelectedItem = item; DiagnosticList.ScrollIntoView(item); }
    }

    // ================================================================== find in files / TODO

    private sealed record FindTarget(DocumentTab? Doc, string? Path, int Line, int Column, int Length);

    private string? _lastFindQuery;
    private bool _lastFindRegex, _lastFindCase, _lastFindWord;

    private void OnFindInFiles(object sender, RoutedEventArgs e) => FindInFiles(null);

    private async void FindInFiles(string? folder)
    {
        folder ??= Settings.ProjectFolder ?? (Current?.Path is { } p ? Path.GetDirectoryName(p) : null);
        if (folder == null || !Directory.Exists(folder))
        {
            if (MessageBox.Show(this, Loc.T("ide.find.noFolder"), Loc.T("ide.cmd.findInFiles"), MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
            OnOpenFolder(this, new RoutedEventArgs());
            folder = Settings.ProjectFolder;
            if (folder == null) return;
        }
        var initial = Current?.Editor.SelectedText is { Length: > 0 and < 200 } sel && !sel.Contains('\n') ? sel : _lastFindQuery ?? Current?.Editor.WordAtCaret() ?? "";
        var opts = FindInFilesDialog.Ask(this, folder, initial, _lastFindRegex, _lastFindCase, _lastFindWord);
        if (opts == null) return;
        _lastFindQuery = opts.Query; _lastFindRegex = opts.Regex; _lastFindCase = opts.MatchCase; _lastFindWord = opts.WholeWord;
        FindTree.Items.Clear();
        FindSummary.Text = Loc.T("ide.find.searching", opts.Query, opts.Folder);
        BottomTabs.SelectedItem = FindTab;
        List<FileMatch> hits;
        try { hits = await Task.Run(() => ProjectSearch.FindInFiles(opts.Folder, opts.Query, opts.Regex, opts.MatchCase, opts.WholeWord)); }
        catch (ArgumentException ex) { FindSummary.Text = Loc.T("ide.find.badRegex", ex.Message); return; }
        foreach (var group in hits.GroupBy(h => h.Path))
        {
            var rel = Path.GetRelativePath(opts.Folder, group.Key);
            var fileNode = new TreeViewItem { Header = rel + "  (" + group.Count() + ")", IsExpanded = true, ToolTip = group.Key };
            foreach (var h in group)
                fileNode.Items.Add(new TreeViewItem { Header = $"{h.Line,5}: {h.LineText.Trim()}", Tag = new FindTarget(null, h.Path, h.Line, h.Column, h.Length) });
            FindTree.Items.Add(fileNode);
        }
        var files = hits.Select(h => h.Path).Distinct().Count();
        FindSummary.Text = Loc.T("ide.find.summary", opts.Query, hits.Count, files, opts.Folder) + (hits.Count >= 5000 ? " " + Loc.T("ide.find.limit") : "");
        FindTabHeader.Text = Loc.T("ide.tab.find") + " (" + hits.Count + ")";
    }

    private void OnFindActivate(object sender, MouseButtonEventArgs e)
    {
        if (sender is TreeView tv && ActivateFindTarget(tv)) e.Handled = true;
    }

    private void OnFindKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TreeView tv && ActivateFindTarget(tv)) e.Handled = true;
    }

    private bool ActivateFindTarget(TreeView tv)
    {
        if (tv.SelectedItem is not TreeViewItem { Tag: FindTarget t }) return false;
        if (t.Doc != null && _docs.Contains(t.Doc))
        {
            RecordPosition();
            DocTabs.SelectedItem = t.Doc;
            t.Doc.Editor.GoTo(t.Line, t.Column, t.Length);
        }
        else if (t.Path != null && File.Exists(t.Path)) JumpToFile(t.Path, t.Line, t.Column, t.Length);
        return true;
    }

    private void OnTodoRefresh(object sender, RoutedEventArgs e) => RefreshTodos();

    private async void RefreshTodos()
    {
        TodoTree.Items.Clear();
        List<TodoItem> todos;
        string? root = null;
        if (TodoScopeProject.IsChecked == true)
        {
            root = Settings.ProjectFolder;
            if (root == null) { TodoSummary.Text = Loc.T("ide.todo.noProject"); return; }
            TodoSummary.Text = Loc.T("tools.common.loading");
            todos = await Task.Run(() => ProjectSearch.TodosInFolder(root));
        }
        else
        {
            var doc = Current;
            if (doc == null) { TodoSummary.Text = ""; return; }
            todos = ProjectSearch.Todos(doc.Text, doc.Path ?? doc.FileName);
        }
        foreach (var group in todos.GroupBy(t => t.Path))
        {
            var node = new TreeViewItem { Header = (root != null ? Path.GetRelativePath(root, group.Key) : Path.GetFileName(group.Key)) + "  (" + group.Count() + ")", IsExpanded = true };
            foreach (var t in group)
            {
                var doc = root == null ? Current : null;
                node.Items.Add(new TreeViewItem
                {
                    Header = $"{t.Line,5}: {t.Kind}  {t.Text}",
                    Tag = new FindTarget(doc, doc == null ? t.Path : null, t.Line, t.Column, t.Kind.Length),
                });
            }
            TodoTree.Items.Add(node);
        }
        TodoSummary.Text = Loc.T("ide.todo.summary", todos.Count);
        TodoTabHeader.Text = todos.Count > 0 ? "TODO (" + todos.Count + ")" : "TODO";
    }

    // ================================================================== search everywhere / go to file / symbol / action / recent

    private void ShowQuickOpen(QuickOpenMode mode)
    {
        var entries = new List<QuickOpenEntry>();
        var current = Current;
        // open documents and recent files
        foreach (var d in _docs)
            entries.Add(new QuickOpenEntry(QuickOpenMode.Files, d.FileName, d.Path ?? Loc.T("gui.doc.notSaved"), "", () => DocTabs.SelectedItem = d, Recent: true));
        foreach (var f in Settings.RecentFiles.Where(File.Exists).Where(f => !_docs.Any(d => d.Path != null && string.Equals(d.Path, f, StringComparison.OrdinalIgnoreCase))))
            entries.Add(new QuickOpenEntry(QuickOpenMode.Files, Path.GetFileName(f), f, "", () => { RecordPosition(); OpenFile(f); }, Recent: true));
        if (mode is QuickOpenMode.All or QuickOpenMode.Files)
            foreach (var f in ProjectFiles())
                if (!entries.Any(x => string.Equals(x.Detail, f, StringComparison.OrdinalIgnoreCase)))
                    entries.Add(new QuickOpenEntry(QuickOpenMode.Files, Path.GetFileName(f), Settings.ProjectFolder != null ? Path.GetRelativePath(Settings.ProjectFolder, f) : f, "", () => { RecordPosition(); OpenFile(f); }));
        // symbols of the open documents
        if (mode is QuickOpenMode.All or QuickOpenMode.Symbols)
            foreach (var d in _docs)
            {
                IReadOnlyList<OutlineItem> outline;
                try { outline = d.Editor.GetNavigator().Outline(); } catch { continue; }
                void Walk(IEnumerable<OutlineItem> items)
                {
                    foreach (var i in items)
                    {
                        if (i.Kind is not OutlineKind.Script and not OutlineKind.Parameter)
                        {
                            var target = i;
                            entries.Add(new QuickOpenEntry(QuickOpenMode.Symbols, i.Name + i.Detail, d.FileName + " : " + i.Line, i.Kind == OutlineKind.Region ? "" : "", () => JumpTo(d, target.NameOffset)));
                        }
                        Walk(i.Children);
                    }
                }
                Walk(outline);
            }
        if (mode is QuickOpenMode.All or QuickOpenMode.Actions)
            foreach (var a in _actions)
            {
                var sc = ShortcutsOf(a).FirstOrDefault();
                entries.Add(new QuickOpenEntry(QuickOpenMode.Actions, a.Title, sc.Key == Key.None ? "" : sc.ToString(), "", a.Run));
            }
        var initial = Current?.Editor.SelectedText is { Length: > 0 and < 100 } s && !s.Contains('\n') ? s : "";
        var chosen = QuickOpenWindow.Show(this, mode, entries, initial);
        chosen?.Run();
    }

    // ================================================================== shortcuts help (generated from the keymap)

    private string ShortcutHelpText()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Loc.T("ide.help.keymap", Loc.T(IntelliJKeys ? "ide.keymap.intellij" : "ide.keymap.standard")));
        foreach (var group in _actions.Where(a => ShortcutsOf(a).Length > 0).GroupBy(a => a.Category))
        {
            sb.AppendLine();
            sb.AppendLine("— " + Loc.T("ide.category." + group.Key) + " —");
            foreach (var a in group)
                sb.AppendLine(string.Join(" / ", ShortcutsOf(a).Select(s => s.ToString())) + "   " + a.Title);
        }
        sb.AppendLine();
        sb.AppendLine(Loc.Pick("Umschalt, Umschalt", "Shift, Shift") + "   " + Loc.T("ide.cmd.searchEverywhere"));
        sb.AppendLine(Loc.Pick("Strg+Klick", "Ctrl+click") + "   " + Loc.T("ide.cmd.goToDeclaration"));
        sb.AppendLine(Loc.Pick("Tab nach Kürzel (z. B. fe, if, func)", "Tab after an abbreviation (e.g. fe, if, func)") + "   " + Loc.T("ide.cmd.templates"));
        return sb.ToString();
    }
}
