using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Editor;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>
/// Values in the code while paused, step history, line coverage, Pester tests and PSScriptAnalyzer.
/// The step history is a recording: browsing back only shows earlier states, the script does not run backwards.
/// </summary>
public partial class MainWindow
{
    // ================================================================== step history

    public sealed class HistoryStep
    {
        public int Number { get; init; }
        public int Line { get; init; }
        public string File { get; init; } = "";
        public string Statement { get; init; } = "";
        public List<VariableInfo> Variables { get; init; } = new();
        public string Text => $"#{Number,-3} {Loc.T("ext.history.line", Line),-10} {Statement}";
    }

    public sealed record HistoryVarRow(string Mark, string Name, string Value, string Type);

    private readonly ObservableCollection<HistoryStep> _history = new();
    private List<VariableInfo>? _lastLocalVars;
    private int _runTextVersion;
    private bool _historyUpdating;
    private const int MaxHistorySteps = 1000;

    // self-test
    public int HistoryCount => _history.Count;
    public int TestResultCount => _testRows.Count;

    private void InitExtras()
    {
        HistoryList.ItemsSource = _history;
        TestsGrid.ItemsSource = _testRows;
        HistoryHint.Text = Loc.T("ext.history.empty");
        UpdateHistoryButtons();
        InitConsole();
    }

    private void SyncExtrasMenu()
    {
        InlineValuesItem.IsChecked = Settings.InlineDebugValues;
        CoverageItem.IsChecked = Settings.RecordCoverage;
        foreach (var d in _docs) d.Editor.ShowInlineValues = Settings.InlineDebugValues;
    }

    private void WireEditorExtras(ScriptEditor editor)
    {
        editor.ShowInlineValues = Settings.InlineDebugValues;
        editor.TestRunRequested += (line, debug) =>
        {
            var doc = _docs.FirstOrDefault(d => ReferenceEquals(d.Editor, editor));
            if (doc == null) return;
            DocTabs.SelectedItem = doc;
            _ = StartRunAsync(debug, pesterLine: line);
        };
    }

    private void ResetExtrasForRun(DocumentTab doc, bool pester)
    {
        _history.Clear();
        _lastLocalVars = null;
        HistoryHint.Text = Loc.T("ext.history.empty");
        HistoryVars.ItemsSource = null;
        UpdateHistoryButtons();
        doc.Editor.ClearCoverage();
        if (pester)
        {
            _testRows.Clear();
            TestsHint.Text = Loc.T("ext.tests.running");
            TestsTabHeader.Text = Loc.T("ext.tab.tests");
        }
    }

    /// <summary>After each stop: values at line ends and one entry in the step history.</summary>
    private async Task RecordStepAsync(StoppedInfo info, ScriptEditor? editor)
    {
        if (_session == null || !IsPaused) return;
        var vars = _lastLocalVars;
        if (vars == null || ScopeCombo.SelectedIndex != 0)
        {
            try { vars = await _session.GetVariablesAsync("local", 0, false); }
            catch { vars = new List<VariableInfo>(); }
        }
        if (editor != null && Settings.InlineDebugValues) editor.SetInlineValues(ToValueMap(vars), info.Line);

        var statement = (info.Text ?? "").Replace("\r", "").Split('\n')[0].Trim();
        if (statement.Length > 80) statement = statement[..79] + "…";
        var step = new HistoryStep { Number = _history.Count + 1, Line = info.Line, File = info.File, Statement = statement, Variables = vars };
        if (_history.Count >= MaxHistorySteps) _history.RemoveAt(0);
        _historyUpdating = true;
        _history.Add(step);
        HistoryList.SelectedItem = step;
        HistoryList.ScrollIntoView(step);
        _historyUpdating = false;
        ShowHistoryStep(step, isCurrent: true);
    }

    private static Dictionary<string, string> ToValueMap(IEnumerable<VariableInfo> vars)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in vars) if (!string.IsNullOrEmpty(v.Name)) map[v.Name.TrimStart('$')] = v.Value;
        return map;
    }

    private void OnHistorySelected(object sender, SelectionChangedEventArgs e)
    {
        if (_historyUpdating || HistoryList.SelectedItem is not HistoryStep step) return;
        bool current = IsPaused && ReferenceEquals(step, _history.LastOrDefault());
        ShowHistoryStep(step, current);
    }

    private void ShowHistoryStep(HistoryStep step, bool isCurrent)
    {
        int index = _history.IndexOf(step);
        var previous = index > 0 ? _history[index - 1].Variables.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase) : null;
        HistoryVars.ItemsSource = step.Variables.Select(v =>
        {
            string mark = previous == null ? "" : !previous.TryGetValue(v.Name, out var old) ? "+" : old != v.Value ? "●" : "";
            return new HistoryVarRow(mark, "$" + v.Name.TrimStart('$'), v.Value, v.Type);
        }).ToList();
        HistoryHint.Text = isCurrent
            ? Loc.T("ext.history.current", step.Number, _history.Count)
            : Loc.T("ext.history.past", step.Number, _history.Count);
        var editor = EditorForFileNoOpen(step.File);
        if (editor != null)
        {
            if (isCurrent) editor.SetHistoryLine(0);
            else editor.SetHistoryLine(step.Line);
            if (Settings.InlineDebugValues) editor.SetInlineValues(ToValueMap(step.Variables), step.Line);
        }
        UpdateHistoryButtons();
    }

    /// <summary>The editor showing <paramref name="file"/> if it is open (never opens files).</summary>
    private ScriptEditor? EditorForFileNoOpen(string file)
    {
        if (_runDoc != null && _docs.Contains(_runDoc) && (string.IsNullOrEmpty(file) || _prepared != null && SamePath(file, _prepared.ScriptPath) || _runDoc.Path != null && SamePath(file, _runDoc.Path)))
            return _runDoc.Editor;
        return _docs.FirstOrDefault(d => d.Path != null && !string.IsNullOrEmpty(file) && SamePath(d.Path, file))?.Editor;
    }

    private void OnHistoryBack(object sender, RoutedEventArgs e) => MoveHistory(-1);
    private void OnHistoryForward(object sender, RoutedEventArgs e) => MoveHistory(+1);

    /// <summary>Selects the previous / next recorded step (self-test and buttons).</summary>
    public bool MoveHistory(int delta)
    {
        int i = HistoryList.SelectedIndex < 0 ? _history.Count - 1 : HistoryList.SelectedIndex;
        int j = Math.Clamp(i + delta, 0, _history.Count - 1);
        if (_history.Count == 0 || i == j) return false;
        BottomTabs.SelectedItem = HistoryTab;
        HistoryList.SelectedIndex = j;
        HistoryList.ScrollIntoView(HistoryList.SelectedItem);
        return true;
    }

    private void UpdateHistoryButtons()
    {
        int i = HistoryList.SelectedIndex;
        HistoryBackButton.IsEnabled = _history.Count > 1 && i != 0;
        HistoryForwardButton.IsEnabled = _history.Count > 1 && i >= 0 && i < _history.Count - 1;
    }

    private void OnInlineValues(object sender, RoutedEventArgs e)
    {
        Settings.InlineDebugValues = InlineValuesItem.IsChecked;
        foreach (var d in _docs)
        {
            d.Editor.ShowInlineValues = Settings.InlineDebugValues;
            if (!Settings.InlineDebugValues) d.Editor.ClearInlineValues();
        }
        SaveSettingsQuietly();
    }

    // ================================================================== line coverage

    private void OnCoverageToggle(object sender, RoutedEventArgs e)
    {
        Settings.RecordCoverage = CoverageItem.IsChecked;
        SaveSettingsQuietly();
        SetStatus(Loc.T(Settings.RecordCoverage ? "ext.coverage.on" : "ext.coverage.off"));
    }

    private void OnCoverageClear(object sender, RoutedEventArgs e)
    {
        foreach (var d in _docs) d.Editor.ClearCoverage();
    }

    private void OnCoverageReported(CoverageInfo cov)
    {
        if (_runDoc == null || !_docs.Contains(_runDoc)) return;
        if (_runDoc.TextVersion != _runTextVersion) { AppendStatus(Loc.T("ext.coverage.stale")); return; }
        _runDoc.Editor.ShowCoverage(cov.Lines);
        AppendStatus(Loc.T("ext.coverage.summary", cov.Covered, cov.Lines.Count, cov.Percent.ToString("0")));
        var never = cov.Lines.Where(kv => kv.Value == 0).Select(kv => kv.Key).OrderBy(l => l).ToList();
        if (never.Count > 0) AppendStatus(Loc.T("ext.coverage.never", string.Join(", ", never.Take(15)) + (never.Count > 15 ? " …" : "")));
        SetStatus(Loc.T("ext.coverage.summary", cov.Covered, cov.Lines.Count, cov.Percent.ToString("0")));
    }

    // ================================================================== Pester tests

    public sealed class TestRow
    {
        public TestResultInfo Info { get; init; } = new();
        public string Icon => Info.Passed ? "✔" : Info.Failed ? "✖" : "○";
        public string Path => Info.Path.Replace(" > ", " › ");
        public int Line => Info.Line;
        public string Duration => Info.DurationMs + " ms";
        public string Message => Info.Failed ? FirstLine(Info.Error) : Info.Passed ? "" : Info.Result;
        private static string FirstLine(string? s) => (s ?? "").Replace("\r", "").Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
    }

    private readonly ObservableCollection<TestRow> _testRows = new();
    private TestRunInfo? _lastTests;

    private void OnRunTests(object sender, RoutedEventArgs e) => RunTestsOfCurrent(0, debug: false);
    private void OnDebugTests(object sender, RoutedEventArgs e) => RunTestsOfCurrent(0, debug: true);

    private void RunTestsOfCurrent(int line, bool debug)
    {
        var doc = Current;
        if (doc == null) return;
        if (!CoverageMap.IsPesterFile(doc.Path, doc.Text)) { ShowError(Loc.T("ext.tests.noTests")); return; }
        if (!Directory.Exists(DataPaths.PesterModule)) { ShowError(Loc.T("ext.tests.noPester", DataPaths.PesterModule)); return; }
        _ = StartRunAsync(debug, pesterLine: line);
    }

    private void OnRunFailedTests(object sender, RoutedEventArgs e)
    {
        var failed = _lastTests?.Tests.Where(t => t.Failed).ToList();
        if (failed == null || failed.Count == 0) { SetStatus(Loc.T("ext.tests.noneFailed")); return; }
        // Pester filters by one line here; with several failures the whole file runs again
        RunTestsOfCurrent(failed.Count == 1 ? failed[0].Line : 0, debug: false);
    }

    private void OnTestsReported(TestRunInfo tests)
    {
        _lastTests = tests;
        _testRows.Clear();
        foreach (var t in tests.Tests.OrderBy(t => t.Line)) _testRows.Add(new TestRow { Info = t });
        int ran = tests.Tests.Count(t => t.Passed || t.Failed);
        TestsHint.Text = tests.Error != null
            ? Loc.T("ext.tests.error", tests.Error)
            : Loc.T("ext.tests.summary", tests.Passed, tests.Failed, tests.Tests.Count - ran);
        TestsTabHeader.Text = Loc.T("ext.tab.tests") + (tests.Failed > 0 ? $" (✖ {tests.Failed})" : tests.Passed > 0 ? " ✔" : "");
        BottomTabs.SelectedItem = TestsTab;
        AppendStatus(TestsHint.Text);

        // ✔ / ✖ next to the It blocks and the blocks around them
        if (_runDoc != null && _docs.Contains(_runDoc) && _runDoc.TextVersion == _runTextVersion)
        {
            var results = new Dictionary<int, bool>();
            foreach (var t in tests.Tests.Where(t => t.Passed || t.Failed)) results[t.Line] = t.Passed;
            foreach (var b in _runDoc.Editor.TestBlocks.Where(b => b.Kind != "It"))
            {
                var inside = tests.Tests.Where(t => (t.Passed || t.Failed) && t.Line > b.Line && t.Line <= b.EndLine).ToList();
                if (inside.Count > 0) results[b.Line] = inside.All(t => t.Passed);
            }
            _runDoc.Editor.SetTestResults(results);
        }
    }

    private void OnTestDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (TestsGrid.SelectedItem is not TestRow row) return;
        var editor = EditorForFileNoOpen(row.Info.File) ?? _runDoc?.Editor;
        if (editor == null) return;
        int line = row.Info.Failed && row.Info.ErrorLine > 0 ? row.Info.ErrorLine : row.Info.Line;
        if (line < 1 || line > editor.Document.LineCount) return;
        editor.ScrollTo(line, 1);
        editor.TextArea.Caret.Line = line;
        editor.TextArea.Focus();
    }

    // ================================================================== PSScriptAnalyzer

    private async void OnScriptAnalyzer(object sender, RoutedEventArgs e)
    {
        if (Current is { } doc) await RunScriptAnalyzerAsync(doc, quiet: false);
    }

    /// <summary>Runs the bundled PSScriptAnalyzer on the document text (a temporary copy) and adds its findings.</summary>
    public async Task<int> RunScriptAnalyzerAsync(DocumentTab doc, bool quiet)
    {
        if (!ScriptAnalyzerRunner.IsAvailable) { if (!quiet) ShowError(Loc.T("ext.pssa.missing")); return -1; }
        var engine = SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine);
        if (engine == null) { if (!quiet) ShowError(Loc.T("gui.run.noEngine")); return -1; }
        var analysis = await EnsureFreshAnalysisAsync(doc);
        if (analysis == null) return -1;
        int version = doc.TextVersion;
        SetStatus(Loc.T("ext.pssa.running"));
        var tempDir = Path.Combine(DataPaths.TempDirectory, "pssa-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(tempDir);
            var file = Path.Combine(tempDir, (doc.Path != null ? Path.GetFileNameWithoutExtension(doc.Path) : "Skript") + ".ps1");
            await File.WriteAllTextAsync(file, doc.Text, new System.Text.UTF8Encoding(true));
            _pssaSession ??= CreateToolSession(engine);
            var found = await ScriptAnalyzerRunner.RunAsync(_pssaSession, file);
            if (!_docs.Contains(doc) || doc.TextVersion != version || doc.Analysis == null) { SetStatus(Loc.T("ext.pssa.stale")); return -1; }
            doc.Analysis.Diagnostics.RemoveAll(d => d.Source == "PSScriptAnalyzer");
            doc.Analysis.Diagnostics.AddRange(found);
            doc.Analysis.Diagnostics.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
            doc.Editor.SetDiagnostics(doc.Analysis.Diagnostics);
            if (ReferenceEquals(doc, Current)) ShowAnalysis(doc, doc.Analysis);
            if (!quiet) RightTabs.SelectedItem = AnalysisTab;
            SetStatus(Loc.T("ext.pssa.done", found.Count));
            return found.Count;
        }
        catch (Exception ex)
        {
            if (!quiet) ShowError(Loc.T("ext.pssa.failed", ex.Message));
            SetStatus(Loc.T("ext.pssa.failed", ex.Message));
            return -1;
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { /* best effort */ }
        }
    }

    private DebugSession? _pssaSession;

    /// <summary>A worker only for tools (PSScriptAnalyzer): it never runs the user's script.</summary>
    private DebugSession CreateToolSession(EngineInfo engine) => new(engine);

    private void ShutdownExtras()
    {
        try { _pssaSession?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2)); } catch { }
        _pssaSession = null;
        ShutdownConsole();
    }
}
