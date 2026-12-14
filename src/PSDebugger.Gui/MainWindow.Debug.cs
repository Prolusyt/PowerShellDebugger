using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PSDebugger.Core;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Core.Pipeline;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Editor;
using PSDebugger.Gui.Services;
using PSDebugger.Gui.Tools;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>Run modes offered in the toolbar. Static is the default: nothing is executed.</summary>
public enum UiRunMode { Static, Practice, Real }

public partial class MainWindow
{
    private const int MaxOutputLines = 20_000;
    private const int MaxErrorItems = 500;
    private int _errorCount;

    private DebugSession? _session;
    private DocumentTab? _runDoc;
    private PreparedRun? _prepared;
    private PracticeEnvironment? _practice;
    private bool _runIsDebug, _runIsPractice, _runIsObservation;
    private RunOptions? _lastOptions;
    private DateTime _runStarted;
    private InputRequest? _pendingInput;
    private int? _timeLimitSeconds = 300;
    private readonly RangeObservableCollection<OutputLine> _output = new();
    /// <summary>Lines waiting to be shown: added in batches (a script writing thousands of lines must not freeze the window).</summary>
    private readonly List<OutputLine> _pendingOutput = new();
    private DispatcherTimer? _outputTimer;
    private int _outputLineCount;   // shown lines without status lines
    private readonly ObservableCollection<RuntimeErrorItem> _errors = new();
    private readonly ObservableCollection<WatchItem> _watches = new();
    private readonly ObservableCollection<VariableNode> _variables = new();
    private readonly List<BreakpointSpec> _extraBreakpoints = new();   // command and variable breakpoints
    /// <summary>Temporary stop of "run / restart to cursor": removed again at the next stop, so a loop does not stop there every time.</summary>
    private bool _oneShotPending;
    /// <summary>Per stream: the pieces of the line that has not ended yet (Write-Host -NoNewline, chunk boundaries).</summary>
    private readonly Dictionary<string, OutputLineBuilder> _partial = new();
    private ICollectionView? _outputView;
    private List<EngineInfo> _engines = new();
    private bool _firstStopShown;

    private bool IsRunActive => _session != null && _session.State is SessionState.Running or SessionState.Paused or SessionState.WaitingForInput or SessionState.StartingWorker or SessionState.Stopping;
    private bool IsPaused => _session?.State == SessionState.Paused;
    private bool HasRunOutput { get { FlushPendingOutput(); return _outputLineCount > 0; } }
    private EngineInfo? SelectedEngine => EngineCombo.SelectedItem is ComboBoxItem { Tag: EngineInfo e } ? e : null;
    private UiRunMode SelectedMode => ModeCombo.SelectedIndex switch { 1 => UiRunMode.Practice, 2 => UiRunMode.Real, _ => UiRunMode.Static };

    // ================================================================== setup

    private void InitDebugUi()
    {
        _outputView = CollectionViewSource.GetDefaultView(_output);
        _outputView.Filter = o => o is OutputLine l && IsStreamVisible(l.Stream);
        OutputList.ItemsSource = _outputView;
        ErrorList.ItemsSource = _errors;
        WatchGrid.ItemsSource = _watches;
        VariablesTree.ItemsSource = _variables;
        _engines = EngineLocator.FindAll();
        UpdateDebugButtons();
    }

    private void FillDebugCombos()
    {
        int mode = ModeCombo.SelectedIndex;
        ModeCombo.ItemsSource = new[] { Loc.T("gui.mode.static"), Loc.T("gui.mode.practice"), Loc.T("gui.mode.real") };
        ModeCombo.SelectedIndex = mode >= 0 ? mode : 0;

        var previous = SelectedEngine?.Kind ?? Settings.PreferredEngine;
        EngineCombo.Items.Clear();
        foreach (var e in _engines) EngineCombo.Items.Add(new ComboBoxItem { Content = e.DisplayName, Tag = e, ToolTip = e.Path });
        if (_engines.Count == 0) EngineCombo.Items.Add(new ComboBoxItem { Content = Loc.T("gui.status.noEngine"), IsEnabled = false });
        EngineCombo.SelectedItem = EngineCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is EngineInfo ei && ei.Kind == previous)
                                   ?? EngineCombo.Items.OfType<ComboBoxItem>().FirstOrDefault();

        int scope = ScopeCombo.SelectedIndex;
        ScopeCombo.ItemsSource = new[] { Loc.T("gui.vars.scopeLocal"), Loc.T("gui.vars.scopeScript"), Loc.T("gui.vars.scopeGlobal") };
        ScopeCombo.SelectedIndex = scope >= 0 ? scope : 0;
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        SetStatus(SelectedMode switch
        {
            UiRunMode.Practice => Loc.T("gui.mode.practiceInfo"),
            UiRunMode.Real => Loc.T("gui.mode.realInfo"),
            _ => Loc.T("gui.mode.staticInfo"),
        });
        UpdateDebugButtons();
    }

    private void OnEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedEngine is { } eng)
        {
            Settings.PreferredEngine = eng.Kind;
            SaveSettingsQuietly();
        }
        UpdateStatusBar();
    }

    // ================================================================== state display

    private void UpdateStateDisplay()
    {
        var state = _session?.State ?? SessionState.Idle;
        var (text, brush) = state switch
        {
            SessionState.StartingWorker => (Loc.T("gui.state.starting"), "Sev.Info"),
            SessionState.Running => (Loc.T(_runIsDebug ? "gui.state.debugging" : "gui.state.running"), "Sev.Success"),
            SessionState.Paused => (Loc.T("gui.state.paused"), "Sev.Warning"),
            SessionState.WaitingForInput => (Loc.T("gui.state.input"), "Sev.Info"),
            SessionState.Stopping => (Loc.T("gui.state.stopping"), "Sev.Error"),
            _ => (Loc.T(SelectedMode == UiRunMode.Static ? "gui.state.static" : "gui.state.ready"), "Fg.Disabled"),
        };
        StatusState.Text = text;
        StatusDot.Fill = ThemeManager.Brush(brush);
    }

    private void UpdateDebugButtons()
    {
        bool active = IsRunActive;
        bool paused = IsPaused;
        bool running = _session?.State == SessionState.Running;
        DebugButton.IsEnabled = !active || paused;
        RunButton.IsEnabled = !active;
        PauseButton.IsEnabled = running && _runIsDebug;
        ContinueButton.IsEnabled = paused;
        StepIntoButton.IsEnabled = paused;
        StepOverButton.IsEnabled = paused;
        StepOutButton.IsEnabled = paused;
        StopButton.IsEnabled = active;
        RestartButton.IsEnabled = active || _lastOptions != null;
        UpdateStateDisplay();
    }

    // ================================================================== start

    private void OnDebugStart(object sender, RoutedEventArgs e)
    {
        if (IsPaused) { OnContinue(sender, e); return; }
        _ = StartRunAsync(debug: true);
    }

    private void OnRunNoDebug(object sender, RoutedEventArgs e) => _ = StartRunAsync(debug: false);

    private void OnRunToCursor(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        int line = doc.Editor.TextArea.Caret.Line;
        if (IsPaused && ReferenceEquals(doc, _runDoc))
        {
            // temporary breakpoint at the caret, then continue
            _ = Task.Run(async () =>
            {
                var specs = doc.Editor.Breakpoints.ToSpecs().Concat(_extraBreakpoints).ToList();
                specs.Add(BreakpointSpec.AtLine(line));
                _oneShotPending = true;
                await _session!.SetBreakpointsAsync(specs);
                await _session.ContinueAsync();
            });
            return;
        }
        if (doc.Editor.Breakpoints.At(line) == null) doc.Editor.Breakpoints.Toggle(line);
        _ = StartRunAsync(debug: true);
    }

    /// <summary>
    /// Starts a run after the explicit confirmation dialog. Nothing ever starts because a file
    /// was opened, dropped or pasted.
    /// </summary>
    /// <summary>
    /// Self-test only: answers the run confirmation instead of the dialog (the self-test always picks
    /// practice mode). null = the real dialog, as for every user.
    /// </summary>
    internal Func<RunDialogInput, RunDialogResult?>? RunChoiceForTest { get; set; }

    /// <summary>false = the last run reused the answer of an earlier confirmation (self-test).</summary>
    internal bool LastRunWasConfirmed { get; private set; }

    private async Task StartRunAsync(bool debug, bool observation = false, string? observeCode = null, int? pesterLine = null)
    {
        bool pester = pesterLine != null;
        // Ctrl held while clicking Run (toolbar or menu) shows the confirmation again; a keyboard
        // shortcut that contains Ctrl itself (Ctrl+F5 …) does not count
        bool forceAsk = !_dispatchingShortcut && Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var doc = Current;
        if (doc == null) return;
        if (IsRunActive) { SetStatus(Loc.T("gui.run.alreadyRunning")); return; }

        var analysis = await EnsureFreshAnalysisAsync(doc);
        if (analysis == null) return;
        if (analysis.ParseErrorCount > 0 && !observation)
        {
            RightTabs.SelectedItem = AnalysisTab;
            ShowError(Loc.T("gui.run.parseErrors"));
            return;
        }

        var engine = SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine);
        if (engine == null) { ShowError(Loc.T("gui.run.noEngine")); return; }

        // 1) explicit choice: practice or real (static mode never runs anything on its own).
        // Asked the first time for each script; after that the same answer is used again until Ctrl is held,
        // another mode is selected or the scanner reports a security warning that was not confirmed yet.
        var warnings = analysis.Diagnostics.Where(d => d.Category == DiagnosticCategory.Security)
            .Select(d => d.RuleId + "|" + d.OriginalCode.Trim()).Distinct().ToList();
        var modeKey = SelectedMode + (observation ? "/observe" : "");
        var reused = doc.RunConfirmation.Reuse(modeKey, warnings, forceAsk);
        var choice = reused ?? (RunChoiceForTest ?? (i => RunDialog.Ask(this, i)))(new RunDialogInput
        {
            Analysis = analysis,
            Engine = engine,
            Debug = debug,
            Observation = observation,
            Mode = SelectedMode,
            WorkingDirectory = doc.WorkingDirectory ?? (doc.Path != null ? Path.GetDirectoryName(doc.Path) : null) ?? Settings.LastWorkingDirectory,
            TimeLimitSeconds = _timeLimitSeconds,
            AlwaysConfirmReal = Settings.ConfirmRealExecution,
            ScriptName = doc.FileName,
        });
        if (choice == null) { SetStatus(Loc.T("gui.run.cancelled")); return; }
        if (choice.Mode != SelectedMode && choice.Mode != UiRunMode.Static) ModeCombo.SelectedIndex = (int)choice.Mode;
        if (reused == null) doc.RunConfirmation.Remember(choice, choice.Mode + (observation ? "/observe" : ""), warnings);
        LastRunWasConfirmed = reused == null;
        bool practice = choice.Mode == UiRunMode.Practice;
        _timeLimitSeconds = choice.TimeLimitSeconds;

        // 2) parameters
        var arguments = new List<ScriptArgument>();
        if (!observation && !pester)
        {
            var declared = ScriptParameters.Read(doc.Text);
            if (declared.Count > 0)
            {
                var args = ParameterWindow.Ask(this, declared, doc.ParameterValues, doc.Path);
                if (args == null) { SetStatus(Loc.T("gui.run.cancelled")); return; }
                arguments = args;
                foreach (var a in args) doc.ParameterValues[a.Name] = a.Value ?? "";
            }
        }

        // 3) prepare files (unsaved text → temporary copy; practice → practice folder)
        CleanupRunFiles();
        try
        {
            _practice = practice ? PracticeEnvironment.Create() : null;
            var text = observation && observeCode != null ? observeCode : doc.Text;
            _prepared = RunPreparation.Prepare(text, observation ? null : doc.Path, observation || doc.IsDirty, engine.Kind, _practice, choice.WorkingDirectory);
        }
        catch (Exception ex)
        {
            ShowError(Loc.T("gui.run.prepareFailed", ex.Message));
            CleanupRunFiles();
            return;
        }
        if (choice.WorkingDirectory != null) { doc.WorkingDirectory = choice.WorkingDirectory; Settings.LastWorkingDirectory = choice.WorkingDirectory; }

        // 4) session (the worker process is reused between runs, a fresh runspace per run)
        if (_session != null && _session.Engine.Path != engine.Path)
        {
            var old = _session;
            _session = null;
            _ = old.DisposeAsync().AsTask();
        }
        if (_session == null) _session = CreateSession(engine);
        _session.PathMapper = _prepared.MapBack;

        var runText = observation && observeCode != null ? observeCode : doc.Text;
        bool coverage = Settings.RecordCoverage && !observation && !pester;
        var options = new RunOptions
        {
            Mode = observation ? RunMode.Observe : pester ? RunMode.Pester : RunMode.Run,
            Coverage = coverage,
            CoverageLines = coverage ? CoverageMap.ExecutableLines(runText) : null,
            TestLine = pesterLine ?? 0,
            PesterModulePath = pester ? DataPaths.PesterModule : null,
            ScriptPath = _prepared.ScriptPath,
            WorkingDirectory = _prepared.WorkingDirectory,
            Debug = debug,
            Practice = practice,
            PracticeRoot = _practice?.Root,
            JustMyCode = Settings.JustMyCode,
            Breakpoints = debug ? doc.Editor.Breakpoints.ToSpecs().Concat(_extraBreakpoints).ToList() : new List<BreakpointSpec>(),
            Arguments = arguments,
            StopOnEntry = debug && !pester && doc.Editor.Breakpoints.Items.Count == 0 && _extraBreakpoints.Count == 0,
            Verbose = Settings.ShowVerboseStream,
            DebugStream = Settings.ShowDebugStream,
            InformationStream = Settings.ShowInformationStream,
            TimeLimit = _timeLimitSeconds is > 0 ? TimeSpan.FromSeconds(_timeLimitSeconds.Value) : null,
            Code = observation ? observeCode : null,
        };

        _runDoc = doc;
        doc.LastRunVersion = doc.TextVersion;
        doc.LastRunHadErrors = false;
        _runIsDebug = debug;
        _runIsPractice = practice;
        _runIsObservation = observation;
        _lastOptions = options;
        _firstStopShown = false;
        _runTextVersion = doc.TextVersion;
        ClearRunViews();
        ResetExtrasForRun(doc, pester);
        if (coverage) AppendStatus(Loc.T("ext.coverage.recording"));
        AppendStatus(Loc.T(practice ? "gui.run.startPractice" : "gui.run.startReal", engine.DisplayName));
        AppendStatus(Loc.T("gui.run.workingDir", _prepared.WorkingDirectory));
        if (!LastRunWasConfirmed) AppendStatus(Loc.T("gui.run.noConfirmAgain"));
        if (_prepared.IsCopy) AppendStatus(Loc.T("gui.run.tempCopy"));
        foreach (var n in _prepared.Notices) AppendStatus("⚠ " + n);
        if (practice) AppendStatus(Loc.T("gui.run.practiceNotSandbox", _practice!.Root));
        if (debug && options.StopOnEntry) AppendStatus(Loc.T("gui.run.stopOnEntry"));
        BottomTabs.SelectedItem = OutputTab;
        _runStarted = DateTime.Now;
        await StartSessionAsync(options);
    }

    private async Task StartSessionAsync(RunOptions options)
    {
        UpdateDebugButtons();
        try
        {
            await _session!.StartAsync(options);
        }
        catch (Exception ex) when (ex is WorkerUnavailableException or FileNotFoundException or TimeoutException or WorkerRequestException or IOException or InvalidOperationException)
        {
            AppendStatus("✖ " + Loc.T("gui.run.startFailed", ex.Message));
            ShowError(Loc.T("gui.run.startFailed", ex.Message) + Environment.NewLine + Environment.NewLine + Loc.T("gui.run.startFailedHint"));
        }
        finally { UpdateDebugButtons(); }
    }

    private DebugSession CreateSession(EngineInfo engine)
    {
        var s = new DebugSession(engine);
        void Ui(Action a) => Dispatcher.BeginInvoke(a);
        s.StateChanged += _ => Ui(UpdateDebugButtons);
        s.OutputReceived += c => Ui(() => AppendOutput(c.Stream, c.Text, c.Foreground, c.Background));
        s.ErrorReceived += err => Ui(() => OnRuntimeError(err));
        s.Stopped += info => Ui(() => _ = OnStoppedAsync(info));
        s.GridReceived += g => Ui(() => ShowGrid(g));
        s.Resumed += () => Ui(OnResumed);
        s.InputRequested += r => Ui(() => ShowInput(r));
        s.InputCompleted += _ => Ui(HideInput);
        s.Progress += p => Ui(() => SetStatus(p.Completed ? "" : $"{p.Activity}: {p.Status} {(p.Percent >= 0 ? p.Percent + " %" : "")}"));
        s.PipelineObserved += obs => Ui(() => { RenderPipelines(_lastPipelines, obs); RightTabs.SelectedItem = PipelineTab; });
        s.Completed += c => Ui(() => OnRunCompleted(c));
        s.CoverageReported += cov => Ui(() => OnCoverageReported(cov));
        s.TestsReported += t => Ui(() => OnTestsReported(t));
        s.WorkerCrashed += msg => Ui(() => { AppendStatus("✖ " + msg); SetStatus(msg); });
        return s;
    }

    // ================================================================== debugger commands

    private void OnContinue(object sender, RoutedEventArgs e) { if (IsPaused) _ = Guard(_session!.ContinueAsync()); }
    private void OnStepInto(object sender, RoutedEventArgs e) { if (IsPaused) _ = Guard(_session!.StepIntoAsync()); }
    private void OnStepOver(object sender, RoutedEventArgs e) { if (IsPaused) _ = Guard(_session!.StepOverAsync()); }
    private void OnStepOut(object sender, RoutedEventArgs e) { if (IsPaused) _ = Guard(_session!.StepOutAsync()); }

    private void OnPause(object sender, RoutedEventArgs e)
    {
        if (_session?.State == SessionState.Running && _runIsDebug) _ = Guard(_session.PauseAsync());
    }

    private void OnStop(object sender, RoutedEventArgs e) => _ = StopRunAsync();

    private async Task StopRunAsync()
    {
        if (_session == null || !IsRunActive) return;
        AppendStatus(Loc.T("gui.run.stopping"));
        HideInput();
        try { await _session.StopAsync(TimeSpan.FromSeconds(3)); }
        catch (Exception ex) { AppendStatus(ex.Message); }
        UpdateDebugButtons();
    }

    private async void OnRestart(object sender, RoutedEventArgs e) => await RestartAsync(null);

    /// <summary>
    /// "Restart to cursor": PowerShell cannot move the current statement (there is no "set next
    /// statement"), so the run starts again from the top and stops at the caret line.
    /// </summary>
    private async void OnRestartToCursor(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        if (_session == null || _lastOptions == null || !ReferenceEquals(doc, _runDoc) || _runIsObservation)
        {
            OnRunToCursor(sender, e); // nothing to restart: start a debug run to the caret
            return;
        }
        await RestartAsync(doc.Editor.TextArea.Caret.Line);
    }

    internal async Task RestartAsync(int? toLine)
    {
        if (_session == null || _lastOptions == null) return;
        if (IsRunActive)
        {
            HideInput();
            try { await _session.StopAsync(TimeSpan.FromSeconds(3)); } catch { }
        }
        if (_runDoc != null && _docs.Contains(_runDoc) && !_runIsObservation)
        {
            // breakpoints may have changed in the meantime
            if (toLine is int stopAt)
            {
                _lastOptions.Debug = true;
                _lastOptions.StopOnEntry = false;
                _runIsDebug = true;
                _lastOptions.Breakpoints = _runDoc.Editor.Breakpoints.ToSpecs().Concat(_extraBreakpoints).Append(BreakpointSpec.AtLine(stopAt)).ToList();
                _oneShotPending = true;
            }
            else if (_lastOptions.Debug) _lastOptions.Breakpoints = _runDoc.Editor.Breakpoints.ToSpecs().Concat(_extraBreakpoints).ToList();
            if (_runDoc.IsDirty && _prepared?.IsCopy == true)
            {
                // the run uses a temporary copy: refresh it with the current editor text
                try { File.WriteAllText(_prepared.ScriptPath, _runDoc.Text, new UTF8Encoding(true)); } catch { }
            }
            else if (_runDoc.IsDirty)
            {
                AppendStatus(Loc.T("gui.run.restartSavedVersion"));
            }
        }
        ClearRunViews();
        if (_runDoc != null && _docs.Contains(_runDoc)) ResetExtrasForRun(_runDoc, pester: false);
        AppendStatus(Loc.T("gui.run.restarted"));
        if (toLine != null) AppendStatus(Loc.T("ext.restartTo.note", toLine));
        _runStarted = DateTime.Now;
        _firstStopShown = false;
        await StartSessionAsync(_lastOptions);
    }

    private async Task Guard(Task t)
    {
        try { await t; }
        catch (Exception ex) { SetStatus(ex.Message); }
        finally { UpdateDebugButtons(); }
    }

    // ================================================================== events from the worker

    private async Task OnStoppedAsync(StoppedInfo info)
    {
        if (_oneShotPending && _session != null && _runDoc != null)
        {
            // the temporary cursor stop has done its job: only the user's breakpoints stay
            _oneShotPending = false;
            try { await _session.SetBreakpointsAsync(_runDoc.Editor.Breakpoints.ToSpecs().Concat(_extraBreakpoints).ToList()); } catch { }
        }
        UpdateDebugButtons();
        var editor = EditorForFile(info.File);
        if (editor != null)
        {
            editor.SetExecution(info.Line, info.Column, info.EndLine, info.EndColumn);
            var hit = info.Breakpoints.FirstOrDefault();
            SetStatus(hit != null
                ? Loc.T("gui.run.stoppedAtBreakpoint", info.Line, hit.HitCount)
                : Loc.T("gui.run.stoppedAt", info.Line));
        }
        else SetStatus(Loc.T("gui.run.stoppedElsewhere", Path.GetFileName(info.File), info.Line));
        if (!_firstStopShown)
        {
            _firstStopShown = true;
            BottomTabs.SelectedItem = VariablesTab;
        }
        Activate();
        await RefreshDebugViewsAsync(info);
        await RecordStepAsync(info, editor);
    }

    /// <summary>Finds (or opens) the editor that shows <paramref name="file"/>.</summary>
    private ScriptEditor? EditorForFile(string file)
    {
        if (string.IsNullOrEmpty(file)) return _runDoc?.Editor;
        if (_runDoc != null && (_prepared != null && SamePath(file, _prepared.ScriptPath) || _runDoc.Path != null && SamePath(file, _runDoc.Path)))
        {
            if (_docs.Contains(_runDoc)) { DocTabs.SelectedItem = _runDoc; return _runDoc.Editor; }
            return null;
        }
        var doc = _docs.FirstOrDefault(d => d.Path != null && SamePath(d.Path, file));
        if (doc == null && File.Exists(file))
        {
            OpenFile(file);
            doc = _docs.FirstOrDefault(d => d.Path != null && SamePath(d.Path, file));
        }
        if (doc != null) DocTabs.SelectedItem = doc;
        return doc?.Editor;
    }

    private static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    private void OnResumed()
    {
        foreach (var d in _docs) d.Editor.ClearExecution();
        SetStatus(Loc.T("gui.state.running"));
        UpdateDebugButtons();
    }

    private void OnRunCompleted(CompletedInfo c)
    {
        FlushPartialOutput();
        FlushPendingOutput();
        foreach (var d in _docs) d.Editor.ClearExecution();
        HideInput();
        var label = Labels.Status(c.Status);
        var duration = TimeSpan.FromMilliseconds(c.DurationMs);
        AppendStatus(Loc.T("gui.run.finished", label, FormatDuration(duration)) + (c.ExitCodeValue is { } code ? " · exit " + code : ""));
        if (!string.IsNullOrEmpty(c.Message)) AppendStatus(c.Message);
        if (_session?.TimeLimitReached == true) AppendStatus(Loc.T("gui.run.timeLimitHit", _timeLimitSeconds ?? 0));
        if (_session?.OutputWasTruncated == true) AppendStatus(Loc.T("gui.run.truncated"));
        SetStatus(Loc.T("gui.run.finished", label, FormatDuration(duration)));
        BuildRunStatus(c);
        if (_runDoc != null) _runDoc.LastRunHadErrors = c.Status != RunStatus.Success || _errors.Count > 0;
        _variables.Clear();
        CallStackGrid.ItemsSource = null;
        VariablesHint.Text = Loc.T("gui.vars.notRunning");
        if (_errors.Count > 0 && c.Status != RunStatus.Success) BottomTabs.SelectedItem = ErrorsTab;
        else if (BottomTabs.SelectedItem == VariablesTab || BottomTabs.SelectedItem == CallStackTab) BottomTabs.SelectedItem = OutputTab;
        if (_runIsPractice && _practice != null) AppendStatus(Loc.T("gui.run.practiceKept", _practice.Root));
        UpdateDebugButtons();
    }

    private static string FormatDuration(TimeSpan t) =>
        t.TotalSeconds < 1 ? $"{t.TotalMilliseconds:0} ms" : t.TotalMinutes < 1 ? $"{t.TotalSeconds:0.0} s" : $"{(int)t.TotalMinutes} min {t.Seconds} s";

    private void BuildRunStatus(CompletedInfo c)
    {
        RunStatusPanel.Children.Clear();
        void Row(string key, string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            tb.Inlines.Add(new System.Windows.Documents.Run(Loc.T(key) + ": ") { FontWeight = FontWeights.SemiBold });
            tb.Inlines.Add(new System.Windows.Documents.Run(value));
            RunStatusPanel.Children.Add(tb);
        }
        var statusBrush = c.Status switch { RunStatus.Success => "Sev.Success", RunStatus.Stopped => "Sev.Warning", _ => "Sev.Error" };
        RunStatusPanel.Children.Add(new TextBlock { Text = Labels.Status(c.Status), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = ThemeManager.Brush(statusBrush), Margin = new Thickness(0, 0, 0, 6) });
        Row("gui.status.duration", FormatDuration(TimeSpan.FromMilliseconds(c.DurationMs)));
        Row("gui.status.exitCode", c.ExitCodeValue?.ToString() ?? Loc.T("gui.status.exitNone"));
        Row("gui.status.hadErrors", c.HadErrors ? Loc.T("gui.common.yes") : Loc.T("gui.common.no"));
        Row("gui.status.errorCount", _errors.Count.ToString());
        Row("gui.status.engine", _session?.Engine.DisplayName);
        Row("gui.status.mode", Loc.T(_runIsPractice ? "gui.mode.practice" : "gui.mode.real") + (_runIsDebug ? " · " + Loc.T("gui.tb.debug") : ""));
        Row("gui.status.script", _runDoc?.Path ?? _runDoc?.FileName);
        Row("gui.status.workingDir", _prepared?.WorkingDirectory);
        Row("gui.status.started", _runStarted.ToString("G", Loc.Culture));
        if (_session?.TimeLimitReached == true) Row("gui.status.timeLimit", Loc.T("gui.run.timeLimitHit", _timeLimitSeconds ?? 0));
        if (!string.IsNullOrEmpty(c.Message)) Row("gui.status.message", c.Message);
        if (c.Status == RunStatus.Blocked) RunStatusPanel.Children.Add(new TextBlock { Text = Loc.T("gui.status.blockedHint"), TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Brush("Sev.Warning"), Margin = new Thickness(0, 8, 0, 0) });
    }

    // ------------------------------------------------------------------ output

    private bool IsStreamVisible(string stream) => stream switch
    {
        OutputStreams.HostError => ShowErrors.IsChecked == true,
        OutputStreams.Warning => ShowWarnings.IsChecked == true,
        OutputStreams.Verbose => ShowVerbose.IsChecked == true,
        OutputStreams.Debug => ShowDebug.IsChecked == true,
        OutputStreams.Information => ShowInformation.IsChecked == true,
        "status" => true,
        _ => ShowOutput.IsChecked == true,
    };

    private void OnOutputFilter(object sender, RoutedEventArgs e) => _outputView?.Refresh();

    private void AppendOutput(string stream, string text, ConsoleColor? fg = null, ConsoleColor? bg = null)
    {
        // chunks may end in the middle of a line: the builder keeps the pieces until the newline arrives
        if (!_partial.TryGetValue(stream, out var builder)) _partial[stream] = builder = new OutputLineBuilder();
        foreach (var line in builder.Append(text, fg, bg)) AddLine(stream, line);
    }

    private void FlushPartialOutput()
    {
        foreach (var (stream, builder) in _partial)
            if (builder.Flush() is { } line) AddLine(stream, line);
    }

    private void AddLine(string stream, IReadOnlyList<OutputSegment> line)
    {
        if (OutputLineBuilder.IsPlain(line)) AddLine(stream, OutputLineBuilder.TextOf(line));
        else AddColoredLine(stream, line);
    }

    /// <summary>Write-Host with colours: only the host stream has them, so no prefix is needed.</summary>
    private void AddColoredLine(string stream, IReadOnlyList<OutputSegment> pieces) => QueueLine(new OutputLine(stream, pieces));

    private void AddLine(string stream, string text)
    {
        var prefix = stream switch
        {
            OutputStreams.Warning => Loc.T("gui.out.prefixWarning"),
            OutputStreams.Verbose => Loc.T("gui.out.prefixVerbose"),
            OutputStreams.Debug => Loc.T("gui.out.prefixDebug"),
            _ => "",
        };
        QueueLine(new OutputLine(stream, prefix + text));
    }

    private void QueueLine(OutputLine line)
    {
        _pendingOutput.Add(line);
        if (_outputTimer == null)
        {
            _outputTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
            _outputTimer.Tick += (_, _) => FlushPendingOutput();
        }
        if (!_outputTimer.IsEnabled) _outputTimer.Start();
    }

    /// <summary>Shows the waiting lines at once: one list update and one scroll instead of one per line.</summary>
    private void FlushPendingOutput()
    {
        _outputTimer?.Stop();
        if (_pendingOutput.Count == 0) return;
        var add = _pendingOutput.Count > MaxOutputLines ? _pendingOutput.GetRange(_pendingOutput.Count - MaxOutputLines, MaxOutputLines) : _pendingOutput.ToList();
        int dropped = _pendingOutput.Count - add.Count;
        _pendingOutput.Clear();
        int remove = Math.Max(0, _output.Count + add.Count - MaxOutputLines);
        for (int i = 0; i < remove; i++) if (_output[i].Stream != "status") _outputLineCount--;
        _outputLineCount += add.Count(o => o.Stream != "status");
        _output.ReplaceRange(remove, add);
        if (remove + dropped > 0 && !_outputTrimNoted)
        {
            _outputTrimNoted = true;
            SetStatus(Loc.T("gui.out.trimmed", MaxOutputLines));
        }
        OutputTabHeader.Text = Loc.T("gui.tab.output") + $" ({_outputLineCount})";
        if (OutputList.Items.Count > 0) OutputList.ScrollIntoView(OutputList.Items[^1]);
    }
    private bool _outputTrimNoted;

    private void AppendStatus(string text) => AddLine("status", "› " + text);

    private void OnOutputLineLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb) RenderOutputLine(tb);
    }

    // the list recycles its rows: a row that shows another line gets a new DataContext but no new Loaded
    private void OnOutputLineDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is TextBlock tb) RenderOutputLine(tb);
    }

    /// <summary>Fills the row: the stream colour, and for Write-Host -ForegroundColor/-BackgroundColor one piece per colour.</summary>
    private static void RenderOutputLine(TextBlock tb)
    {
        if (tb.DataContext is not OutputLine line) return;
        tb.SetResourceReference(TextBlock.ForegroundProperty, line.BrushKey);
        tb.Inlines.Clear();
        if (line.Segments == null) { tb.Text = line.Text; return; }
        foreach (var seg in line.Segments) tb.Inlines.Add(ConsoleColors.Run(seg.Text, seg.Foreground, seg.Background));
    }

    private string ActualOutputText() => string.Join("\n", FlushedOutput()
        .Where(o => o.Stream is OutputStreams.Host or OutputStreams.Information or OutputStreams.Process)
        .Select(o => o.Text));

    private void OnCopyOutput(object sender, RoutedEventArgs e)
    {
        FlushPendingOutput();
        var lines = OutputList.SelectedItems.Count > 1 ? OutputList.SelectedItems.Cast<OutputLine>() : _outputView!.Cast<OutputLine>();
        CopyToClipboard(string.Join(Environment.NewLine, lines.Select(l => l.Text)));
    }

    private IEnumerable<OutputLine> FlushedOutput() { FlushPendingOutput(); return _output; }

    private void OnClearOutput(object sender, RoutedEventArgs e)
    {
        _pendingOutput.Clear();
        _outputLineCount = 0;
        _output.Clear();
        OutputTabHeader.Text = Loc.T("gui.tab.output");
    }

    private void ClearRunViews()
    {
        _pendingOutput.Clear();
        _outputLineCount = 0;
        _outputTrimNoted = false;
        _output.Clear();
        _partial.Clear();
        _errors.Clear();
        _errorCount = 0;
        _variables.Clear();
        ErrorDetail.Text = "";
        ErrorsTabHeader.Text = Loc.T("gui.tab.errors");
        OutputTabHeader.Text = Loc.T("gui.tab.output");
        CallStackGrid.ItemsSource = null;
        RunStatusPanel.Children.Clear();
        foreach (var w in _watches) { w.Value = ""; w.Type = ""; }
    }

    // ------------------------------------------------------------------ runtime errors

    private void OnRuntimeError(RuntimeErrorInfo err)
    {
        // thousands of identical errors (e.g. "access denied" while listing a whole drive) must not freeze the window
        _errorCount++;
        if (_errors.Count < MaxErrorItems)
        {
            var explanation = RuntimeErrorExplainer.Default.Explain(err, _runDoc?.Text, _runDoc?.Path);
            _errors.Add(new RuntimeErrorItem(err, explanation));
        }
        ErrorsTabHeader.Text = Loc.T("gui.tab.errors") + $" ({_errorCount})";
        AddLine(OutputStreams.HostError, (err.Line > 0 ? Loc.T("gui.common.lineN", err.Line) + ": " : "") + err.Message);
    }

    private void OnRuntimeErrorSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ErrorList.SelectedItem is RuntimeErrorItem item) ErrorDetail.Text = item.Explanation.ToText();
    }

    private void OnRuntimeErrorDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ErrorList.SelectedItem is RuntimeErrorItem item && item.Error.Line > 0 && _runDoc != null && _docs.Contains(_runDoc))
        {
            DocTabs.SelectedItem = _runDoc;
            _runDoc.Editor.GoTo(item.Error.Line, Math.Max(1, item.Error.Column));
        }
    }

    // ------------------------------------------------------------------ input (Read-Host, parameters, choices)

    private void ShowInput(InputRequest r)
    {
        _pendingInput = r;
        if (r.IsGridSelect)
        {
            // Out-GridView -PassThru: the table with OK / Cancel; only the chosen rows go back to the script
            var rows = AskGridSelection(r);
            if (_pendingInput != r) return;   // the run was stopped meanwhile
            if (rows == null) OnInputCancel(this, new RoutedEventArgs());
            else SendInput(PSDebugger.Core.Execution.GridSelection.Format(rows));
            return;
        }
        InputChoices.Children.Clear();
        InputBox.Text = "";
        InputSecret.Password = "";
        var prompt = r.Prompt;
        if (r.Kind == "prompt" && !string.IsNullOrEmpty(r.Help)) prompt += $" ({r.Help})";
        if (r.Kind == "choice" && r.Choices != null)
        {
            InputPrompt.Text = string.IsNullOrEmpty(r.Caption) ? prompt : r.Caption + " – " + prompt;
            InputBox.Visibility = InputSecret.Visibility = InputSend.Visibility = Visibility.Collapsed;
            for (int i = 0; i < r.Choices.Count; i++)
            {
                int index = i;
                var b = new Button { Content = r.Choices[i].Label.Replace("&", ""), Margin = new Thickness(4, 0, 0, 0), ToolTip = string.IsNullOrEmpty(r.Choices[i].Help) ? null : r.Choices[i].Help };
                if (r.Default == i) b.Style = (Style)FindResource("AccentButton");
                b.Click += (_, _) => SendInput(index.ToString());
                InputChoices.Children.Add(b);
            }
        }
        else
        {
            InputPrompt.Text = prompt.Length > 0 ? prompt + ":" : Loc.T("gui.input.prompt");
            InputSend.Visibility = Visibility.Visible;
            InputBox.Visibility = r.IsSecure ? Visibility.Collapsed : Visibility.Visible;
            InputSecret.Visibility = r.IsSecure ? Visibility.Visible : Visibility.Collapsed;
        }
        InputBar.Visibility = Visibility.Visible;
        SetStatus(Loc.T("gui.input.waiting"));
        Activate();
        Dispatcher.BeginInvoke(() => { if (r.IsSecure) InputSecret.Focus(); else InputBox.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>For the self-test: answers an Out-GridView -PassThru selection instead of the dialog (row indexes, null = Cancel).</summary>
    internal Func<GridInfo, List<int>?>? GridSelectionForTest { get; set; }

    /// <summary>Shows the Out-GridView table as a dialog with OK / Cancel; returns the chosen row indexes or null.</summary>
    internal List<int>? AskGridSelection(InputRequest r)
    {
        if (GridSelectionForTest != null) return GridSelectionForTest(r.Grid!);
        SetStatus(Loc.T("ext.grid.selectTitle", r.Grid!.Title));
        var w = new GridWindow(r.Grid!, r.Mode == "Single" ? "Single" : "Multiple") { Owner = this };
        LastGridWindow = w;
        w.ShowDialog();
        return w.SelectedRows;
    }

    private void HideInput()
    {
        _pendingInput = null;
        InputBar.Visibility = Visibility.Collapsed;
    }

    private void SendInput(string text)
    {
        if (_session == null || _pendingInput == null) return;
        HideInput();
        _ = Guard(_session.ProvideInputAsync(text));
    }

    private void OnInputSend(object sender, RoutedEventArgs e) => SendInput(_pendingInput?.IsSecure == true ? InputSecret.Password : InputBox.Text);

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OnInputSend(sender, e); e.Handled = true; }
        else if (e.Key == Key.Escape) { OnInputCancel(sender, e); e.Handled = true; }
    }

    private void OnInputCancel(object sender, RoutedEventArgs e)
    {
        if (_session == null) return;
        HideInput();
        _ = Guard(_session.CancelInputAsync());
    }

    // ------------------------------------------------------------------ variables, call stack, watches

    private async Task RefreshDebugViewsAsync(StoppedInfo? info = null)
    {
        if (_session == null || !IsPaused) return;
        try
        {
            var frames = info?.CallStack.Count > 0 ? info.CallStack : await _session.GetCallStackAsync();
            CallStackGrid.ItemsSource = frames.Select(f => new CallStackItem(f, DisplayFileName(f.File))).ToList();
        }
        catch (Exception ex) { SetStatus(ex.Message); }
        await RefreshVariablesAsync();
        await RefreshWatchesAsync();
    }

    private string DisplayFileName(string file)
    {
        if (string.IsNullOrEmpty(file)) return "";
        if (_prepared != null && SamePath(file, _prepared.ScriptPath)) return _runDoc?.FileName ?? Path.GetFileName(file);
        return Path.GetFileName(file);
    }

    private void OnScopeChanged(object sender, RoutedEventArgs e) { if (IsLoaded) _ = RefreshVariablesAsync(); }

    private Dictionary<string, string> _lastValues = new(StringComparer.OrdinalIgnoreCase);

    private async Task RefreshVariablesAsync()
    {
        if (_session == null || !IsPaused) { VariablesHint.Text = Loc.T("gui.vars.notRunning"); return; }
        var scope = ScopeCombo.SelectedIndex switch { 1 => "script", 2 => "global", _ => "local" };
        try
        {
            var vars = await _session.GetVariablesAsync(scope, 0, ShowAutomatic.IsChecked == true);
            if (scope == "local") _lastLocalVars = vars;
            _variables.Clear();
            var now = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in vars)
            {
                var node = new VariableNode(v, ExpandVariableAsync);
                node.Changed = _lastValues.TryGetValue(v.Name, out var old) && old != v.Value;
                now[v.Name] = v.Value;
                _variables.Add(node);
            }
            var changed = _variables.Where(n => n.Changed).Select(n => "$" + n.Name).ToList();
            VariablesHint.Text = changed.Count > 0 ? Loc.T("gui.vars.changed", string.Join(", ", changed.Take(6))) : Loc.T("gui.vars.count", vars.Count);
            _lastValues = now;
        }
        catch (Exception ex) { VariablesHint.Text = ex.Message; }
    }

    private Task<List<VariableInfo>> ExpandVariableAsync(VariableNode node)
    {
        if (_session == null || !IsPaused) return Task.FromResult(new List<VariableInfo> { new() { Name = Loc.T("gui.vars.notRunning") } });
        return _session.ExpandAsync(node.Info.Handle, includeMethods: true);
    }

    private void OnVariableDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (VariablesTree.SelectedItem is VariableNode n) CopyToClipboard($"${n.Name} = {n.Value}  [{n.Type}]");
    }

    private void OnCallStackDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (CallStackGrid.SelectedItem is CallStackItem item && item.Frame.Line > 0)
        {
            var editor = EditorForFile(item.Frame.File);
            editor?.GoTo(item.Frame.Line);
        }
    }

    private void OnAddWatch(object sender, RoutedEventArgs e) => AddWatch(WatchInput.Text);

    private void OnWatchInputKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddWatch(WatchInput.Text); e.Handled = true; }
    }

    private void AddWatch(string expression)
    {
        expression = expression.Trim();
        if (expression.Length == 0) return;
        if (!expression.StartsWith('$') && !expression.StartsWith('(') && !expression.StartsWith('[') && expression.All(c => char.IsLetterOrDigit(c) || c == '_'))
            expression = "$" + expression;
        if (_watches.Any(w => w.Expression == expression)) return;
        _watches.Add(new WatchItem { Expression = expression });
        WatchInput.Text = "";
        BottomTabs.SelectedItem = WatchTab;
        _ = RefreshWatchesAsync();
    }

    private void AddWatchFromEditor(DocumentTab doc)
    {
        var text = doc.Editor.SelectionLength > 0 ? doc.Editor.SelectedText : doc.Editor.VariableAt(doc.Editor.CaretOffset) is { } v ? "$" + v : "";
        if (!string.IsNullOrWhiteSpace(text) && !text.Contains('\n')) AddWatch(text);
    }

    private void OnRemoveWatch(object sender, RoutedEventArgs e)
    {
        if (WatchGrid.SelectedItem is WatchItem w) _watches.Remove(w);
    }

    private async Task RefreshWatchesAsync()
    {
        if (_session == null || !IsPaused)
        {
            foreach (var w in _watches) { w.Value = Loc.T("gui.watch.onlyPaused"); w.Type = ""; }
            return;
        }
        foreach (var w in _watches.ToList())
        {
            try
            {
                // watches are evaluated with the "safe" filter: no commands with side effects
                var v = await _session.EvaluateAsync(w.Expression, allowUnsafe: false);
                w.Value = v.Blocked ? Loc.T("gui.watch.blocked", v.Reason ?? "") : v.Error ?? v.Value;
                w.Type = v.Type;
                w.IsError = v.Blocked || v.Error != null;
            }
            catch (Exception ex) { w.Value = ex.Message; w.IsError = true; }
        }
    }

    private void OnVariableHover(string name, Action<string> show)
    {
        if (_session == null || !IsPaused) return;
        _ = Task.Run(async () =>
        {
            try
            {
                var v = await _session.EvaluateAsync("$" + name, allowUnsafe: false);
                show(v.Blocked || v.Error != null ? $"${name}: {v.Error ?? v.Reason}" : $"${name} = {v.Value}\n[{v.Type}]");
            }
            catch { /* tooltip only */ }
        });
    }

    /// <summary>Delegate for the evaluator tool: the paused script, or an isolated safe evaluation.</summary>
    private async Task<EvaluationResult> EvaluateForToolAsync(string expression)
    {
        try
        {
            if (_session != null && IsPaused)
            {
                var v = await _session.EvaluateAsync(expression, allowUnsafe: false);
                return new EvaluationResult(!v.Blocked && v.Error == null, v.Value, v.Type, v.Error ?? v.Reason, v.Blocked);
            }
            if (IsRunActive) return new EvaluationResult(false, "", "", Loc.T("gui.eval.busy"), false);
            var engine = SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine);
            if (engine == null) return new EvaluationResult(false, "", "", Loc.T("gui.run.noEngine"), false);
            _session ??= CreateSession(engine);
            var r = await _session.ToolAsync("evalSafe", new Dictionary<string, object?> { ["expression"] = expression, ["timeoutMs"] = 3000 }, TimeSpan.FromSeconds(30));
            if (r.TryGetProperty("blocked", out var b) && b.ValueKind == JsonValueKind.True)
                return new EvaluationResult(false, "", "", r.TryGetProperty("reason", out var why) ? why.GetString() : "", true);
            if (r.TryGetProperty("error", out var err)) return new EvaluationResult(false, "", "", err.GetString(), false);
            var value = r.TryGetProperty("value", out var val) ? val.GetString() ?? "" : "";
            if (r.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 1)
                value = string.Join(Environment.NewLine, items.EnumerateArray().Select(i => i.GetString()));
            return new EvaluationResult(true, value, r.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "", null, false);
        }
        catch (Exception ex) { return new EvaluationResult(false, "", "", ex.Message, false); }
    }

    // ================================================================== breakpoints

    private void OnToggleBreakpoint(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        Current.Editor.Breakpoints.Toggle(Current.Editor.TextArea.Caret.Line);
    }

    private void OnClearBreakpoints(object sender, RoutedEventArgs e)
    {
        foreach (var d in _docs) d.Editor.Breakpoints.Clear();
        _extraBreakpoints.Clear();
        RefreshBreakpointList();
        PushBreakpoints();
    }

    private void OnCommandBreakpoint(object sender, RoutedEventArgs e)
    {
        var cmd = TextPromptDialog.Ask(this, Loc.T("gui.cmd.commandBreakpoint"), Loc.T("gui.bp.commandPrompt"), Current?.Editor.WordAtCaret() is { } w && w.Contains('-') ? w : "");
        if (string.IsNullOrWhiteSpace(cmd)) return;
        _extraBreakpoints.Add(BreakpointSpec.OnCommand(cmd.Trim()));
        RefreshBreakpointList();
        PushBreakpoints();
    }

    private void OnVariableBreakpoint(object sender, RoutedEventArgs e)
    {
        var v = TextPromptDialog.Ask(this, Loc.T("gui.cmd.variableBreakpoint"), Loc.T("gui.bp.variablePrompt"),
            Current?.Editor.VariableAt(Current.Editor.CaretOffset) is { } name ? "$" + name : "$");
        if (string.IsNullOrWhiteSpace(v) || v.Trim() == "$") return;
        _extraBreakpoints.Add(BreakpointSpec.OnVariable(v.Trim().TrimStart('$')));
        RefreshBreakpointList();
        PushBreakpoints();
    }

    private void ShowBreakpointMenu(DocumentTab doc, int line, FrameworkElement anchor)
    {
        var bp = doc.Editor.Breakpoints.At(line);
        var menu = new ContextMenu { PlacementTarget = anchor };
        void Add(string header, Action a, bool enabled = true)
        {
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => a();
            menu.Items.Add(item);
        }
        if (bp == null)
        {
            Add(Loc.T("gui.bp.add"), () => doc.Editor.Breakpoints.Toggle(line));
            Add(Loc.T("gui.bp.addConditional"), () => EditCondition(doc, doc.Editor.Breakpoints.Toggle(line)));
            Add(Loc.T("ext.log.add"), () =>
            {
                var created = doc.Editor.Breakpoints.Toggle(line);
                if (!EditLogMessage(doc, created)) doc.Editor.Breakpoints.Remove(created);
            });
        }
        else
        {
            Add(Loc.T("gui.bp.editCondition"), () => EditCondition(doc, bp));
            Add(Loc.T(bp.IsLogpoint ? "ext.log.edit" : "ext.log.convert"), () => EditLogMessage(doc, bp));
            if (bp.IsLogpoint) Add(Loc.T("ext.log.toBreakpoint"), () => doc.Editor.Breakpoints.SetLogMessage(bp, null));
            Add(bp.Enabled ? Loc.T("gui.bp.disable") : Loc.T("gui.bp.enable"), () => doc.Editor.Breakpoints.SetEnabled(bp, !bp.Enabled));
            Add(Loc.T("gui.bp.remove"), () => doc.Editor.Breakpoints.Remove(bp));
        }
        menu.IsOpen = true;
    }

    /// <summary>Asks for the logpoint message. Returns false when cancelled or empty.</summary>
    private bool EditLogMessage(DocumentTab doc, EditorBreakpoint bp)
    {
        var msg = TextPromptDialog.Ask(this, Loc.T("ext.log.title"), Loc.T("ext.log.prompt", bp.Line), bp.LogMessage ?? Loc.T("ext.log.default"));
        if (string.IsNullOrWhiteSpace(msg)) return false;
        doc.Editor.Breakpoints.SetLogMessage(bp, msg);
        return true;
    }

    private void EditCondition(DocumentTab doc, EditorBreakpoint bp)
    {
        var cond = TextPromptDialog.Ask(this, Loc.T("gui.bp.conditionTitle"), Loc.T("gui.bp.conditionPrompt", bp.Line), bp.Condition ?? "");
        if (cond == null) return;
        if (cond.Trim().Length > 0)
        {
            var parse = System.Management.Automation.Language.Parser.ParseInput(cond, out _, out var errors);
            if (errors.Length > 0) { ShowError(Loc.T("gui.bp.conditionInvalid", errors[0].Message)); return; }
        }
        doc.Editor.Breakpoints.SetCondition(bp, cond);
    }

    private void OnBreakpointsChanged(DocumentTab doc)
    {
        if (ReferenceEquals(doc, Current)) RefreshBreakpointList();
        if (ReferenceEquals(doc, _runDoc)) PushBreakpoints();
    }

    /// <summary>Sends changed breakpoints to a running debug session (takes effect immediately).</summary>
    private void PushBreakpoints()
    {
        if (_session == null || _runDoc == null || !IsRunActive || !_runIsDebug) return;
        var specs = _runDoc.Editor.Breakpoints.ToSpecs().Concat(_extraBreakpoints).ToList();
        _ = Guard(_session.SetBreakpointsAsync(specs));
    }

    private void RefreshBreakpointList()
    {
        var items = new List<BreakpointItem>();
        var doc = Current;
        if (doc != null)
        {
            foreach (var bp in doc.Editor.Breakpoints.Items.Where(b => b.Line > 0).OrderBy(b => b.Line).ToList())
            {
                var text = Loc.T("gui.bp.lineItem", bp.Line, doc.Editor.Document.GetText(doc.Editor.Document.GetLineByNumber(bp.Line)).Trim())
                           + (string.IsNullOrEmpty(bp.Condition) ? "" : "  " + Loc.T("gui.bp.ifCondition", bp.Condition))
                           + (bp.Enabled ? "" : "  " + Loc.T("gui.bp.disabledMark"));
                int line = bp.Line;
                items.Add(new BreakpointItem(text, () => doc.Editor.Breakpoints.Remove(bp), () => doc.Editor.GoTo(line)));
            }
        }
        foreach (var spec in _extraBreakpoints.ToList())
        {
            var text = spec.Kind == BreakpointKind.Command ? Loc.T("gui.bp.commandItem", spec.Command ?? "") : Loc.T("gui.bp.variableItem", spec.Variable ?? "");
            items.Add(new BreakpointItem(text, () => { _extraBreakpoints.Remove(spec); RefreshBreakpointList(); PushBreakpoints(); }, null));
        }
        BreakpointList.ItemsSource = items;
    }

    private void OnRemoveBreakpointItem(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is BreakpointItem item) { item.Remove(); RefreshBreakpointList(); }
    }

    private void OnBreakpointListDoubleClick(object sender, MouseButtonEventArgs e) => (BreakpointList.SelectedItem as BreakpointItem)?.GoTo?.Invoke();

    // ================================================================== run settings

    private void OnParameters(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        var declared = ScriptParameters.Read(doc.Text);
        if (declared.Count == 0) { MessageBox.Show(this, Loc.T("gui.params.none"), Loc.T("gui.cmd.parameters"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var args = ParameterWindow.Ask(this, declared, doc.ParameterValues, doc.Path);
        if (args == null) return;
        foreach (var a in args) doc.ParameterValues[a.Name] = a.Value ?? "";
        SetStatus(Loc.T("gui.params.saved"));
    }

    private void OnWorkingDirectory(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        var dlg = new OpenFolderDialog
        {
            Title = Loc.T("gui.cmd.workingDirectory"),
            InitialDirectory = doc?.WorkingDirectory ?? (doc?.Path != null ? Path.GetDirectoryName(doc.Path) : null) ?? Settings.LastWorkingDirectory ?? "",
        };
        if (dlg.ShowDialog(this) != true) return;
        if (doc != null) doc.WorkingDirectory = dlg.FolderName;
        Settings.LastWorkingDirectory = dlg.FolderName;
        SaveSettingsQuietly();
        SetStatus(Loc.T("gui.run.workingDir", dlg.FolderName));
    }

    private void OnTimeLimit(object sender, RoutedEventArgs e)
    {
        var input = TextPromptDialog.Ask(this, Loc.T("gui.cmd.timeLimit"), Loc.T("gui.run.timeLimitPrompt"), _timeLimitSeconds?.ToString() ?? "0");
        if (input == null) return;
        _timeLimitSeconds = int.TryParse(input, out var s) && s > 0 ? s : null;
        SetStatus(_timeLimitSeconds is { } t ? Loc.T("gui.run.timeLimitSet", t) : Loc.T("gui.run.timeLimitOff"));
    }

    private void OnJustMyCode(object sender, RoutedEventArgs e) { Settings.JustMyCode = JustMyCodeItem.IsChecked; SaveSettingsQuietly(); }
    private void OnConfirmRun(object sender, RoutedEventArgs e) { Settings.ConfirmRealExecution = ConfirmRunItem.IsChecked; SaveSettingsQuietly(); }

    private void OnStreamsChanged(object sender, RoutedEventArgs e)
    {
        Settings.ShowVerboseStream = VerboseItem.IsChecked;
        Settings.ShowDebugStream = DebugStreamItem.IsChecked;
        Settings.ShowInformationStream = InformationItem.IsChecked;
        SaveSettingsQuietly();
    }

    private void OnResetPractice(object sender, RoutedEventArgs e)
    {
        if (IsRunActive) { SetStatus(Loc.T("gui.run.alreadyRunning")); return; }
        try
        {
            if (_practice != null) { _practice.Reset(); SetStatus(Loc.T("gui.run.practiceReset", _practice.Root)); }
            else SetStatus(Loc.T("gui.run.practiceNew"));
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    /// <summary>Runs the pipeline at the caret in observation mode (each stage's real objects are recorded).</summary>
    private async void OnObservePipeline(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        if (_lastPipelines.Count == 0) OnPipelineAtCaret(sender, e);
        var pipeline = _lastPipelines.FirstOrDefault();
        if (pipeline == null) { SetStatus(Loc.T("gui.pipe.none")); return; }
        _lastPipelines = new List<PipelineInfo> { pipeline };
        await StartRunAsync(debug: false, observation: true, observeCode: pipeline.Text);
    }

    // ================================================================== exports of runs

    private void OnExportRunText(object sender, RoutedEventArgs e)
    {
        if (_session == null || !HasRunOutput && _errors.Count == 0) { SetStatus(Loc.T("gui.export.runFirst")); return; }
        var path = AskExportPath(BaseName + Loc.T("gui.export.runSuffix") + ".txt", "gui.dialog.filterTxt");
        if (path != null) SaveExport(path, Exporter.RunLogToText(_session, _errors.Select(x => x.Explanation)));
    }

    private void OnExportRunHtml(object sender, RoutedEventArgs e)
    {
        if (_session == null || !HasRunOutput && _errors.Count == 0) { SetStatus(Loc.T("gui.export.runFirst")); return; }
        var path = AskExportPath(BaseName + Loc.T("gui.export.runSuffix") + ".html", "gui.dialog.filterHtml");
        if (path != null) SaveExport(path, Exporter.RunLogToHtml(_session));
    }

    // ================================================================== shutdown

    private void CleanupRunFiles()
    {
        try { _prepared?.Dispose(); } catch { }
        _prepared = null;
        try { _practice?.Dispose(); } catch { }
        _practice = null;
    }

    private void ShutdownDebugger()
    {
        var s = _session;
        _session = null;
        if (s != null)
        {
            // stop the worker process (and everything it started) before the window goes away
            try { s.ShutdownWorkerAsync().Wait(TimeSpan.FromSeconds(4)); } catch { }
        }
        CleanupRunFiles();
    }
}
