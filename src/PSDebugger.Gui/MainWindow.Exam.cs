using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.IO;
using PSDebugger.Core.Learning;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>
/// Helpers for writing a test offline: submission check ("Abgabe-Check"), automatic backups with
/// recovery after a crash, a test-data folder per click and the "how do I …?" search.
/// </summary>
public partial class MainWindow
{
    private AutoSaveStore? _autoSave;
    private DispatcherTimer? _autoSaveTimer;
    private SubmissionCheckWindow? _submissionWindow;

    /// <summary>The self-test keeps its backups away from the user's.</summary>
    internal static string SelfTestAutoSaveRoot => Path.Combine(Path.GetTempPath(), "PowerShellDebugger-selftest-autosave");

    internal AutoSaveStore? AutoSave => _autoSave;

    private void InitExam()
    {
        AutoSaveItem.IsChecked = Settings.AutoSave;
        try { _autoSave = AutoSaveStore.Start(SelfTestActive ? SelfTestAutoSaveRoot : null); }
        catch { _autoSave = null; /* read-only medium: no backups */ }
        _autoSaveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _autoSaveTimer.Tick += (_, _) => AutoSaveNow();
        _autoSaveTimer.Start();
    }

    // ================================================================== autosave

    private void OnAutoSaveToggle(object sender, RoutedEventArgs e)
    {
        Settings.AutoSave = AutoSaveItem.IsChecked;
        SaveSettingsQuietly();
        AutoSaveNow(); // switched off: removes the backups of this session
        SetStatus(Loc.T(Settings.AutoSave ? "exam.autosave.on" : "exam.autosave.off"));
    }

    /// <summary>
    /// Backs up the text of every tab with unsaved changes into the user data folder (never into the
    /// script file itself). Backups of saved or closed tabs are removed. Returns the number written.
    /// </summary>
    public int AutoSaveNow()
    {
        if (_autoSave == null) return 0;
        int written = 0;
        var keep = new HashSet<string>(StringComparer.Ordinal);
        if (Settings.AutoSave)
        {
            foreach (var d in _docs)
            {
                if (!d.IsDirty) continue;
                var text = d.Text;
                if (text.Length > 4_000_000) continue;
                keep.Add(d.AutoSaveId);
                try { if (_autoSave.Save(d.AutoSaveId, text, d.FileName, d.Path)) written++; } catch { /* disk full: try again next time */ }
            }
        }
        foreach (var id in _autoSave.SavedIds) if (!keep.Contains(id)) _autoSave.Remove(id);
        return written;
    }

    /// <summary>Normal end of the program: the backups of this session are removed.</summary>
    private void ShutdownAutoSave()
    {
        _autoSaveTimer?.Stop();
        _autoSave?.Dispose();
        _autoSave = null;
    }

    /// <summary>
    /// After a crash: offers the unsaved texts of the session that did not end normally. They open as
    /// unsaved tabs; the original files are only changed when the user saves.
    /// </summary>
    public void OfferRecovery()
    {
        IReadOnlyList<RecoveredSession> sessions;
        try { sessions = AutoSaveStore.FindAbandoned(_autoSave?.Root, _autoSave?.SessionDirectory); }
        catch { return; }
        if (sessions.Count == 0) return;
        var docs = sessions.SelectMany(s => s.Documents).ToList();
        var list = string.Join(Environment.NewLine, docs.Take(12).Select(d =>
            "• " + d.Title + (d.OriginalPath != null ? "  (" + d.OriginalPath + ")" : "") + "  –  " + d.SavedAt.ToString("g", Loc.Culture)));
        if (docs.Count > 12) list += Environment.NewLine + "…";
        var r = MessageBox.Show(this, Loc.T("exam.recover.message", docs.Count, list), Loc.T("exam.recover.title"),
            MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Yes);
        if (r == MessageBoxResult.Yes) RestoreSessions(sessions);
        else if (r == MessageBoxResult.No) foreach (var s in sessions) AutoSaveStore.Discard(s, _autoSave?.Root);
        else SetStatus(Loc.T("exam.recover.later"));
    }

    /// <summary>Opens the backed-up texts as unsaved tabs and removes the old backup folders.</summary>
    public int RestoreSessions(IReadOnlyList<RecoveredSession> sessions)
    {
        int n = 0;
        foreach (var s in sessions)
        {
            foreach (var d in s.Documents) { RestoreDocument(d); n++; }
            AutoSaveStore.Discard(s, _autoSave?.Root);
        }
        AutoSaveNow(); // they are backed up again in this session right away
        SetStatus(Loc.T("exam.recover.done", n));
        return n;
    }

    private DocumentTab RestoreDocument(RecoveredDocument d)
    {
        var path = d.OriginalPath;
        bool alreadyOpen = path != null && _docs.Any(x => x.Path != null && string.Equals(SafeFullPath(x.Path), SafeFullPath(path), StringComparison.OrdinalIgnoreCase));
        if (path != null && !alreadyOpen && File.Exists(path))
        {
            try
            {
                // the file as it is on disk, then the backup as one undo step: Ctrl+Z shows the saved version
                var loaded = ScriptFile.Load(path);
                var doc = NewDocument(loaded.Text, loaded.Path ?? path, loaded.Encoding);
                doc.ReplaceText(d.Text);
                return doc;
            }
            catch { /* unreadable: open the backup as a new tab */ }
        }
        var fresh = NewDocument(d.Text);
        fresh.MarkModified();
        return fresh;
    }

    private static string SafeFullPath(string p)
    {
        try { return Path.GetFullPath(p); } catch { return p; }
    }

    // ================================================================== submission check

    private void OnSubmissionCheck(object sender, RoutedEventArgs e) => OpenSubmissionCheck();

    public SubmissionCheckWindow? OpenSubmissionCheck()
    {
        var doc = Current;
        if (doc == null) { SetStatus(Loc.T("exam.sc.noDocument")); return null; }
        _submissionWindow?.Close();
        var w = new SubmissionCheckWindow(
            () => _docs.Contains(doc) ? new SubmissionInput
            {
                Text = doc.Text,
                FilePath = doc.Path,
                IsDirty = doc.IsDirty,
                Encoding = doc.Encoding,
                RanSinceLastChange = doc.LastRunVersion == doc.TextVersion,
                LastRunHadErrors = doc.LastRunHadErrors,
                SchoolMode = Settings.SchoolMode,
            } : null,
            () => doc.FileName,
            item => RunSubmissionAction(doc, item),
            line => GoToLineIn(doc, line)) { Owner = this };
        w.Closed += (_, _) => { if (ReferenceEquals(_submissionWindow, w)) _submissionWindow = null; };
        _submissionWindow = w;
        w.Show();
        return w;
    }

    private void GoToLineIn(DocumentTab doc, int line)
    {
        if (!_docs.Contains(doc)) return;
        line = Math.Clamp(line, 1, doc.Editor.Document.LineCount);
        JumpTo(doc, doc.Editor.Document.GetLineByNumber(line).Offset);
        Activate();
        doc.Editor.TextArea.Focus();
    }

    private void RunSubmissionAction(DocumentTab doc, SubmissionItem item)
    {
        if (!_docs.Contains(doc)) return;
        DocTabs.SelectedItem = doc;
        switch (item.Action)
        {
            case SubmissionActions.ExpandShortForms:
                ApplyShortForms(expand: true);
                break;
            case SubmissionActions.InsertHeader:
                InsertSubmissionHeader(doc);
                break;
            case SubmissionActions.SaveWithBom:
                doc.Encoding = ScriptEncoding.Utf8Bom;
                SaveDocument(doc, null);
                UpdateStatusBar();
                break;
            case SubmissionActions.Save:
                SaveDocument(doc, null);
                break;
            case SubmissionActions.Run:
                // the user clicked "run": the usual start (with its confirmation for real runs)
                OnRunNoDebug(this, new RoutedEventArgs());
                break;
            default:
                RightTabs.SelectedItem = AnalysisTab;
                _ = AnalyzeAsync(doc, quiet: false);
                if (item.Line > 0) GoToLineIn(doc, item.Line);
                break;
        }
    }

    /// <summary>Inserts the comment header (one undo step) and selects its first placeholder.</summary>
    private void InsertSubmissionHeader(DocumentTab doc)
    {
        var text = doc.Text;
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : text.Contains('\n') ? "\n" : Environment.NewLine;
        doc.ReplaceText(SubmissionCheck.InsertHeader(text, DateTime.Now, nl));
        var m = Regex.Match(doc.Text, "<[^<>\\r\\n#]{2,40}>");
        if (m.Success) JumpTo(doc, m.Index, m.Length);
        SetStatus(Loc.T("exam.sc.headerInserted"));
    }

    // ================================================================== how do I …?

    private HowToWindow? _howToWindow;

    private void OnHowTo(object sender, RoutedEventArgs e) => OpenHowTo();

    public HowToWindow OpenHowTo(string? query = null)
    {
        if (_howToWindow != null && _howToWindow.IsLoaded)
        {
            if (query != null) _howToWindow.Search(query);
            _howToWindow.Activate();
            return _howToWindow;
        }
        var selection = Current?.Editor.SelectedText;
        query ??= !string.IsNullOrWhiteSpace(selection) && selection.Length < 60 && !selection.Contains('\n') ? selection : null;
        var w = new HowToWindow(HowToIndex.Default, InsertHowToSnippet, topic => ShowReference(topic), query) { Owner = this };
        w.Closed += (_, _) => _howToWindow = null;
        _howToWindow = w;
        w.Show();
        return w;
    }

    /// <summary>
    /// Inserts a snippet at the cursor as one undo step (on a new line). When a test-data folder exists,
    /// the example path in the snippet points to it. Nothing is run.
    /// </summary>
    private void InsertHowToSnippet(string code)
    {
        if (Settings.LastTestDataFolder is { } folder && Directory.Exists(folder))
            code = code.Replace("'C:\\Temp\\Testdaten", "'" + folder.Replace("'", "''"), StringComparison.Ordinal);
        InsertBlock(code);
    }

    /// <summary>Inserts a block of lines at the cursor: starts on a new line, uses the document's line ends.</summary>
    private void InsertBlock(string code)
    {
        var doc = Current ?? NewDocument();
        var ed = doc.Editor;
        var text = ed.Document.Text;
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : text.Contains('\n') ? "\n" : Environment.NewLine;
        code = code.Replace("\r\n", "\n").Replace("\n", nl);
        int start = ed.SelectionLength > 0 ? ed.SelectionStart : ed.CaretOffset;
        var line = ed.Document.GetLineByOffset(start);
        bool atLineStart = ed.Document.GetText(line.Offset, start - line.Offset).Trim().Length == 0;
        if (!atLineStart) code = nl + code;
        if (!code.EndsWith(nl, StringComparison.Ordinal)) code += nl;
        ed.Document.Replace(start, ed.SelectionLength > 0 ? ed.SelectionLength : 0, code);
        ed.CaretOffset = Math.Min(start + code.Length, ed.Document.TextLength);
        Activate();
        ed.TextArea.Focus();
    }

    // ================================================================== test-data folder

    private TestDataWindow? _testDataWindow;

    private void OnTestData(object sender, RoutedEventArgs e) => OpenTestData();

    /// <param name="parent">null = the program's temp folder (the self-test passes its own folder).</param>
    public TestDataWindow OpenTestData(string? parent = null)
    {
        if (_testDataWindow != null && _testDataWindow.IsLoaded && parent == null) { _testDataWindow.Activate(); return _testDataWindow; }
        var w = new TestDataWindow(parent == null ? Settings.LastTestDataFolder : null, InsertBlock,
            folder => { if (parent == null) { Settings.LastTestDataFolder = folder; SaveSettingsQuietly(); } },
            OpenInShell, parent) { Owner = this };
        w.Closed += (_, _) => { if (ReferenceEquals(_testDataWindow, w)) _testDataWindow = null; };
        _testDataWindow = w;
        w.Show();
        return w;
    }
}
