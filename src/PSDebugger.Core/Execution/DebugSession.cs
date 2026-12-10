using System.Text.Json;

namespace PSDebugger.Core.Execution;

public enum SessionState
{
    /// <summary>No worker yet, or the previous one ended.</summary>
    Idle,
    StartingWorker,
    /// <summary>Worker ready, no script running.</summary>
    Ready,
    Running,
    /// <summary>Stopped at a breakpoint or after a step.</summary>
    Paused,
    WaitingForInput,
    Stopping,
}

/// <summary>
/// One run/debug session: owns a worker process (started on demand and reused between runs),
/// tracks state, collects output and errors, and offers debugger commands. Used by both the CLI
/// and the GUI. Events are raised on a background thread.
/// </summary>
public sealed class DebugSession : IAsyncDisposable
{
    private readonly object _lock = new();
    private WorkerClient? _worker;
    private TaskCompletionSource<CompletedInfo>? _runDone;
    private SessionState _state = SessionState.Idle;

    public EngineInfo Engine { get; private set; }
    public string? WorkerDllPath { get; set; }

    public DebugSession(EngineInfo engine) => Engine = engine;

    public SessionState State
    {
        get { lock (_lock) return _state; }
        private set
        {
            bool changed;
            lock (_lock) { changed = _state != value; _state = value; }
            if (changed) StateChanged?.Invoke(value);
        }
    }

    public ReadyInfo? WorkerInfo => _worker?.Ready;
    public RunOptions? LastRun { get; private set; }
    public StoppedInfo? CurrentStop { get; private set; }
    public InputRequest? PendingInput { get; private set; }
    public CompletedInfo? LastCompleted { get; private set; }
    public StartedInfo? LastStarted { get; private set; }
    public PipelineObservation? LastObservation { get; private set; }
    public CoverageInfo? LastCoverage { get; private set; }
    public TestRunInfo? LastTests { get; private set; }
    public bool OutputWasTruncated { get; private set; }

    /// <summary>Output of the current/last run in order (all streams).</summary>
    public List<OutputChunk> Output { get; } = new();
    public List<RuntimeErrorInfo> Errors { get; } = new();

    /// <summary>Maps the path the worker runs (e.g. a temp copy) back to the file the user edits.</summary>
    public Func<string, string>? PathMapper { get; set; }

    public event Action<SessionState>? StateChanged;
    public event Action<OutputChunk>? OutputReceived;
    public event Action<RuntimeErrorInfo>? ErrorReceived;
    public event Action<StartedInfo>? Started;
    public event Action<StoppedInfo>? Stopped;
    public event Action? Resumed;
    public event Action<InputRequest>? InputRequested;
    public event Action<int>? InputCompleted;
    public event Action<ProgressInfo>? Progress;
    public event Action<PipelineObservation>? PipelineObserved;
    public event Action<CoverageInfo>? CoverageReported;
    public event Action<TestRunInfo>? TestsReported;
    /// <summary>Out-GridView was called; the objects arrive as a table.</summary>
    public event Action<GridInfo>? GridReceived;
    public GridInfo? LastGrid { get; private set; }
    public event Action<CompletedInfo>? Completed;
    /// <summary>The worker process ended unexpectedly; message for the user.</summary>
    public event Action<string>? WorkerCrashed;

    /// <summary>Changing the engine ends the current worker; the next run starts the new one.</summary>
    public async Task SetEngineAsync(EngineInfo engine)
    {
        if (engine.Path == Engine.Path) return;
        await ShutdownWorkerAsync().ConfigureAwait(false);
        Engine = engine;
    }

    /// <summary>Starts the worker if necessary (normally done by <see cref="StartAsync"/>).</summary>
    public async Task<ReadyInfo> EnsureWorkerAsync(CancellationToken ct = default)
    {
        if (_worker is { IsAlive: true }) return _worker.Ready;
        State = SessionState.StartingWorker;
        try
        {
            var w = await WorkerClient.StartAsync(Engine, WorkerDllPath, null, ct).ConfigureAwait(false);
            w.EventReceived += OnEvent;
            w.ProcessOutput += text => AddOutput(new OutputChunk { Stream = OutputStreams.Process, Text = text });
            w.ProcessExited += info => OnWorkerExited(w, info);
            _worker = w;
            State = SessionState.Ready;
            return w.Ready;
        }
        catch
        {
            State = SessionState.Idle;
            throw;
        }
    }

    /// <summary>
    /// Starts a run (explicit user action). Returns when the worker accepted it; await
    /// <see cref="WaitForCompletionAsync"/> for the end of the script.
    /// </summary>
    public async Task StartAsync(RunOptions options, CancellationToken ct = default)
    {
        if (State is SessionState.Running or SessionState.Paused or SessionState.WaitingForInput or SessionState.Stopping)
            throw new InvalidOperationException("Es läuft bereits ein Skript. / A script is already running.");
        if (options.Mode is RunMode.Run or RunMode.Pester && string.IsNullOrEmpty(options.ScriptPath))
            throw new ArgumentException("ScriptPath fehlt / missing", nameof(options));
        await EnsureWorkerAsync(ct).ConfigureAwait(false);

        lock (_lock)
        {
            Output.Clear();
            Errors.Clear();
            CurrentStop = null;
            PendingInput = null;
            LastCompleted = null;
            LastObservation = null;
            LastCoverage = null;
            LastTests = null;
            OutputWasTruncated = false;
            LastRun = options;
            _runDone = new TaskCompletionSource<CompletedInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        State = SessionState.Running;
        if (options.TimeLimit is { } limit && limit > TimeSpan.Zero) StartTimeLimit(limit, _runDone);
        try
        {
            await _worker!.RequestAsync("run", options.ToMessage(), ct: ct).ConfigureAwait(false);
        }
        catch
        {
            State = _worker is { IsAlive: true } ? SessionState.Ready : SessionState.Idle;
            throw;
        }
    }

    /// <summary>True when the last run was stopped because its time limit was reached.</summary>
    public bool TimeLimitReached { get; private set; }

    private void StartTimeLimit(TimeSpan limit, TaskCompletionSource<CompletedInfo> run)
    {
        TimeLimitReached = false;
        _ = Task.Run(async () =>
        {
            var used = TimeSpan.Zero;
            var tick = TimeSpan.FromMilliseconds(100);
            while (!run.Task.IsCompleted)
            {
                await Task.Delay(tick).ConfigureAwait(false);
                if (State == SessionState.Running) used += tick; // paused / waiting for input does not count
                if (used >= limit && !run.Task.IsCompleted && ReferenceEquals(run, _runDone))
                {
                    TimeLimitReached = true;
                    AddOutput(new OutputChunk { Stream = OutputStreams.HostError, Text = Localization.Loc.Pick(
                        $"Zeitlimit von {limit.TotalSeconds:0} s erreicht – das Skript wird gestoppt.\n",
                        $"Time limit of {limit.TotalSeconds:0} s reached – stopping the script.\n") });
                    await StopAsync().ConfigureAwait(false);
                    return;
                }
            }
        });
    }

    /// <summary>Runs and waits for the end. Input requests must be answered by an event handler.</summary>
    public async Task<CompletedInfo> RunAsync(RunOptions options, CancellationToken ct = default)
    {
        await StartAsync(options, ct).ConfigureAwait(false);
        return await WaitForCompletionAsync(ct).ConfigureAwait(false);
    }

    public Task<CompletedInfo> WaitForCompletionAsync(CancellationToken ct = default)
    {
        var t = _runDone?.Task ?? Task.FromResult(LastCompleted ?? new CompletedInfo { Status = RunStatus.Success });
        return t.WaitAsync(ct);
    }

    /// <summary>Stops the same script and starts it again with the same options.</summary>
    public async Task RestartAsync(CancellationToken ct = default)
    {
        var opts = LastRun ?? throw new InvalidOperationException("Noch kein Lauf. / Nothing to restart.");
        await StopAsync().ConfigureAwait(false);
        await StartAsync(opts, ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ debugger commands

    public Task ContinueAsync() => ResumeAsync("continue");
    public Task StepIntoAsync() => ResumeAsync("stepInto");
    public Task StepOverAsync() => ResumeAsync("stepOver");
    public Task StepOutAsync() => ResumeAsync("stepOut");

    private async Task ResumeAsync(string action)
    {
        if (State != SessionState.Paused) return;
        await Worker.RequestAsync("resume", new Dictionary<string, object?> { ["action"] = action }).ConfigureAwait(false);
    }

    /// <summary>Pauses at the next statement (the debugger must be attached: RunOptions.Debug).</summary>
    public async Task PauseAsync()
    {
        if (State != SessionState.Running) return;
        await Worker.RequestAsync("pause").ConfigureAwait(false);
    }

    /// <summary>
    /// Stops the running script. If the script does not react (e.g. it hangs in a native
    /// program or a .NET call), the worker process is ended after <paramref name="grace"/>.
    /// </summary>
    public async Task<CompletedInfo?> StopAsync(TimeSpan? grace = null)
    {
        var done = _runDone;
        if (State is not (SessionState.Running or SessionState.Paused or SessionState.WaitingForInput or SessionState.Stopping) || done == null)
            return LastCompleted;
        State = SessionState.Stopping;
        try { await Worker.RequestAsync("stop", null, TimeSpan.FromSeconds(5)).ConfigureAwait(false); } catch { }
        try
        {
            return await done.Task.WaitAsync(grace ?? TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The script ignores the stop request: end the worker process (and its child processes).
            // detach it at once: the next run starts a fresh worker instead of writing into the closed pipe
            var killed = _worker;
            _worker = null;
            killed?.Kill();
            var info = new CompletedInfo { Status = RunStatus.Stopped, Message = "Der Worker-Prozess wurde beendet, weil das Skript nicht auf Stopp reagiert hat. / The worker process was terminated because the script did not respond to stop." };
            FinishRun(info);
            return info;
        }
    }

    public async Task<List<VariableInfo>> GetVariablesAsync(string scope = "local", int frame = 0, bool includeAutomatic = false)
    {
        var r = await Worker.RequestAsync("variables", new Dictionary<string, object?>
        {
            ["scope"] = scope, ["frame"] = frame, ["includeAutomatic"] = includeAutomatic
        }).ConfigureAwait(false);
        return Protocol.As<List<VariableInfo>>(r) ?? new();
    }

    public async Task<List<VariableInfo>> ExpandAsync(int handle, bool includeMethods = false)
    {
        var r = await Worker.RequestAsync("expand", new Dictionary<string, object?> { ["handle"] = handle, ["includeMethods"] = includeMethods }).ConfigureAwait(false);
        return Protocol.As<List<VariableInfo>>(r) ?? new();
    }

    /// <summary>
    /// Evaluates a watch expression while paused. Expressions that could change something
    /// (assignments, cmdlets with side effects, method calls…) are refused unless
    /// <paramref name="allowUnsafe"/> is set by an explicit user choice.
    /// </summary>
    public async Task<VariableInfo> EvaluateAsync(string expression, bool allowUnsafe = false)
    {
        var r = await Worker.RequestAsync("evaluate", new Dictionary<string, object?> { ["expression"] = expression, ["allowUnsafe"] = allowUnsafe }, TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        var v = Protocol.As<VariableInfo>(r) ?? new VariableInfo();
        if (string.IsNullOrEmpty(v.Name)) v.Name = expression;
        return v;
    }

    public async Task<List<StackFrameInfo>> GetCallStackAsync()
    {
        var r = await Worker.RequestAsync("callstack").ConfigureAwait(false);
        return Protocol.As<List<StackFrameInfo>>(r) ?? new();
    }

    /// <summary>Replaces all breakpoints; works before a run, while paused and while running.</summary>
    public async Task SetBreakpointsAsync(IEnumerable<BreakpointSpec> breakpoints)
    {
        var list = breakpoints.ToList();
        if (LastRun != null) LastRun.Breakpoints = list;
        if (_worker is not { IsAlive: true } || State is SessionState.Ready or SessionState.Idle) return;
        await _worker.RequestAsync("setBreakpoints", new Dictionary<string, object?> { ["breakpoints"] = list.Select(b => b.ToMessage()).ToList() }).ConfigureAwait(false);
    }

    /// <summary>Answers Read-Host / a mandatory parameter / a choice.</summary>
    public async Task ProvideInputAsync(string text)
    {
        await Worker.RequestAsync("input", new Dictionary<string, object?> { ["text"] = text }).ConfigureAwait(false);
    }

    public async Task CancelInputAsync()
    {
        await Worker.RequestAsync("input", new Dictionary<string, object?> { ["cancel"] = true }).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ tools (separate runspace in the worker)

    /// <summary>Calls a worker tool (parse, metadata, help, evalSafe, pssa, resolveCommands).</summary>
    public async Task<JsonElement> ToolAsync(string tool, IDictionary<string, object?>? args = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        await EnsureWorkerAsync(ct).ConfigureAwait(false);
        return await Worker.RequestAsync(tool, args, timeout ?? TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ events

    private WorkerClient Worker => _worker is { IsAlive: true } w ? w : throw new WorkerUnavailableException("Der Worker läuft nicht. / The worker is not running.");

    private void AddOutput(OutputChunk chunk)
    {
        lock (_lock) Output.Add(chunk);
        OutputReceived?.Invoke(chunk);
    }

    private string Map(string path) => string.IsNullOrEmpty(path) || PathMapper == null ? path : PathMapper(path);

    private void OnEvent(WorkerEvent ev)
    {
        switch (ev.Name)
        {
            case "started":
                LastStarted = ev.As<StartedInfo>();
                if (LastStarted != null) { LastStarted.ScriptPath = Map(LastStarted.ScriptPath ?? ""); Started?.Invoke(LastStarted); }
                break;
            case "output":
                var chunk = ev.As<OutputChunk>();
                if (chunk != null) AddOutput(chunk);
                break;
            case "outputTruncated":
                OutputWasTruncated = true;
                break;
            case "error":
                var err = ev.As<RuntimeErrorInfo>();
                if (err != null)
                {
                    FillPosition(err);
                    err.ScriptName = Map(err.ScriptName);
                    lock (_lock) Errors.Add(err);
                    ErrorReceived?.Invoke(err);
                }
                break;
            case "stopped":
                var stop = ev.As<StoppedInfo>();
                if (stop != null)
                {
                    stop.File = Map(stop.File);
                    foreach (var f in stop.CallStack) f.File = Map(f.File);
                    CurrentStop = stop;
                    State = SessionState.Paused;
                    Stopped?.Invoke(stop);
                }
                break;
            case "running":
                CurrentStop = null;
                if (State == SessionState.Paused) State = SessionState.Running;
                Resumed?.Invoke();
                break;
            case "inputRequest":
                var req = ev.As<InputRequest>();
                if (req != null)
                {
                    PendingInput = req;
                    if (State != SessionState.Stopping) State = SessionState.WaitingForInput;
                    InputRequested?.Invoke(req);
                }
                break;
            case "inputDone":
                int seq = ev.Payload.TryGetProperty("seq", out var s) && s.TryGetInt32(out var n) ? n : 0;
                PendingInput = null;
                if (State == SessionState.WaitingForInput) State = SessionState.Running;
                InputCompleted?.Invoke(seq);
                break;
            case "progress":
                var p = ev.As<ProgressInfo>();
                if (p != null) Progress?.Invoke(p);
                break;
            case "pipelineObservation":
                LastObservation = ev.As<PipelineObservation>();
                if (LastObservation != null) PipelineObserved?.Invoke(LastObservation);
                break;
            case "coverage":
                var cov = ev.As<CoverageInfo>();
                if (cov != null) { cov.File = Map(cov.File); LastCoverage = cov; CoverageReported?.Invoke(cov); }
                break;
            case "grid":
                var grid = ev.As<GridInfo>();
                if (grid != null) { LastGrid = grid; GridReceived?.Invoke(grid); }
                break;
            case "testResults":
                var tests = ev.As<TestRunInfo>();
                if (tests != null)
                {
                    foreach (var t in tests.Tests) t.File = Map(t.File);
                    LastTests = tests;
                    TestsReported?.Invoke(tests);
                }
                break;
            case "completed":
                FinishRun(ev.As<CompletedInfo>() ?? new CompletedInfo { Status = RunStatus.Failed });
                break;
            case "internalError":
                string msg = ev.Payload.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                AddOutput(new OutputChunk { Stream = OutputStreams.HostError, Text = "[Interner Fehler im Worker] " + msg + "\n" });
                break;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex StackLine =
        new(@"^\s*(?:at|bei)\s+.*?,\s*(?<file>.+?):\s*(?:line|Zeile)\s+(?<line>\d+)", System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>
    /// Some errors (e.g. Write-Error) carry no InvocationInfo position. The script stack trace
    /// ("at &lt;ScriptBlock&gt;, C:\x.ps1: line 5" / "bei …: Zeile 5") still names the line.
    /// </summary>
    internal static void FillPosition(RuntimeErrorInfo err)
    {
        if (err.Line > 0 || string.IsNullOrEmpty(err.ScriptStackTrace)) return;
        var m = StackLine.Match(err.ScriptStackTrace);
        if (!m.Success) return;
        err.Line = int.Parse(m.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture);
        if (string.IsNullOrEmpty(err.ScriptName) && !m.Groups["file"].Value.StartsWith('<')) err.ScriptName = m.Groups["file"].Value;
    }

    private void FinishRun(CompletedInfo info)
    {
        TaskCompletionSource<CompletedInfo>? done;
        lock (_lock) { done = _runDone; LastCompleted = info; CurrentStop = null; PendingInput = null; }
        State = _worker is { IsAlive: true } ? SessionState.Ready : SessionState.Idle;
        Completed?.Invoke(info);
        done?.TrySetResult(info);
    }

    private void OnWorkerExited(WorkerClient w, WorkerExitInfo info)
    {
        if (!ReferenceEquals(w, _worker)) return;
        bool wasRunning = State is SessionState.Running or SessionState.Paused or SessionState.WaitingForInput or SessionState.Stopping;
        _worker = null;
        if (!info.Expected)
        {
            var msg = "Der PowerShell-Prozess, der das Skript ausgeführt hat, wurde unerwartet beendet" +
                      (info.ExitCode != null ? $" (Exitcode {info.ExitCode})" : "") + ". " +
                      "Mögliche Ursachen: Das Skript hat 'exit' im Prozess erzwungen, einen Stack Overflow (sehr tiefe Rekursion) ausgelöst " +
                      "oder der Prozess wurde von außen beendet." +
                      (info.ProcessOutputTail.Length > 0 ? Environment.NewLine + info.ProcessOutputTail : "");
            WorkerCrashed?.Invoke(msg);
            if (wasRunning) FinishRun(new CompletedInfo { Status = RunStatus.Crashed, Message = msg });
        }
        else if (wasRunning)
        {
            FinishRun(new CompletedInfo { Status = RunStatus.Stopped, Message = "Der Worker wurde beendet. / The worker was shut down." });
        }
        if (State != SessionState.Idle) State = SessionState.Idle;
    }

    /// <summary>Console mode: forgets all variables and functions of the interactive console (new runspace on the next command).</summary>
    public async Task ResetConsoleAsync()
    {
        if (_worker is not { IsAlive: true } w) return;
        if (State is SessionState.Running or SessionState.Paused or SessionState.WaitingForInput) return;
        await w.RequestAsync("consoleReset", new Dictionary<string, object?>()).ConfigureAwait(false);
    }

    public async Task ShutdownWorkerAsync()
    {
        var w = _worker;
        if (w == null) return;
        if (State is SessionState.Running or SessionState.Paused or SessionState.WaitingForInput) await StopAsync().ConfigureAwait(false);
        await w.DisposeAsync().ConfigureAwait(false);
        _worker = null;
        State = SessionState.Idle;
    }

    public async ValueTask DisposeAsync() => await ShutdownWorkerAsync().ConfigureAwait(false);
}
