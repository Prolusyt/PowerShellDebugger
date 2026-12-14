using System.Text.Json;
using System.Text.Json.Serialization;

namespace PSDebugger.Core.Execution;

/// <summary>
/// Message shapes of the JSON-lines protocol between the application and PSDebugger.Worker
/// (see src/PSDebugger.Worker/WorkerSession.cs). Requests: {cmd, id, ...}; responses:
/// {id, ok, result?, error?}; events: {event, ...payload}.
/// </summary>
public static class Protocol
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static T? As<T>(JsonElement e) => e.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? default : e.Deserialize<T>(Json);
}

public enum RunMode
{
    Run,
    Observe,
    /// <summary>Interactive console: <see cref="RunOptions.Code"/> runs in a runspace that is kept between commands.</summary>
    Console,
    /// <summary>Pester tests of <see cref="RunOptions.ScriptPath"/> with the bundled Pester module.</summary>
    Pester,
}

/// <summary>What the user asked to run. Nothing runs without an explicit user action.</summary>
public sealed class RunOptions
{
    public RunMode Mode { get; set; } = RunMode.Run;
    /// <summary>Attach the debugger (breakpoints, stepping).</summary>
    public bool Debug { get; set; }
    /// <summary>Practice mode: system-changing cmdlets are simulated (not a security sandbox).</summary>
    public bool Practice { get; set; }
    public bool JustMyCode { get; set; } = true;
    public string? ScriptPath { get; set; }
    public string? WorkingDirectory { get; set; }
    /// <summary>
    /// Explicit, per-run opt-in: execution policy "Bypass" for the worker process only. Never set
    /// automatically; never persisted; does not change any system setting.
    /// </summary>
    public bool ProcessExecutionPolicyBypass { get; set; }
    public bool Verbose { get; set; }
    public bool DebugStream { get; set; }
    public bool InformationStream { get; set; }
    public string? PracticeRoot { get; set; }
    public int PracticeCpuLoad { get; set; } = 35;
    public List<BreakpointSpec> Breakpoints { get; set; } = new();
    public List<ScriptArgument> Arguments { get; set; } = new();
    public bool StopOnEntry { get; set; }
    /// <summary>Code for <see cref="RunMode.Observe"/> (pipeline visualizer).</summary>
    public string? Code { get; set; }
    /// <summary>
    /// Optional time limit for the script (time spent paused or waiting for input is not counted).
    /// When reached, the run is stopped. Not sent to the worker; enforced by <see cref="DebugSession"/>.
    /// </summary>
    public TimeSpan? TimeLimit { get; set; }
    /// <summary>Record which lines ran (line coverage). Uses breakpoints that never stop; slows down long loops.</summary>
    public bool Coverage { get; set; }
    /// <summary>Lines to record for <see cref="Coverage"/> (see <see cref="CoverageMap.ExecutableLines"/>).</summary>
    public List<int>? CoverageLines { get; set; }
    /// <summary>Pester: only the test / block that starts on this line (0 = all tests of the file).</summary>
    public int TestLine { get; set; }
    /// <summary>Pester: folder of the bundled Pester module (Pester.psd1).</summary>
    public string? PesterModulePath { get; set; }

    internal Dictionary<string, object?> ToMessage() => new()
    {
        ["mode"] = Mode switch { RunMode.Observe => "observe", RunMode.Console => "console", RunMode.Pester => "pester", _ => "run" },
        ["coverage"] = Coverage,
        ["coverageLines"] = CoverageLines,
        ["testLine"] = TestLine,
        ["pesterModulePath"] = PesterModulePath,
        ["debug"] = Debug,
        ["practice"] = Practice,
        ["justMyCode"] = JustMyCode,
        ["scriptPath"] = ScriptPath,
        ["workingDirectory"] = WorkingDirectory,
        ["processExecutionPolicyBypass"] = ProcessExecutionPolicyBypass,
        ["verbose"] = Verbose,
        ["debugStream"] = DebugStream,
        ["informationStream"] = InformationStream,
        ["practiceRoot"] = PracticeRoot,
        ["practiceCpuLoad"] = PracticeCpuLoad,
        ["breakpoints"] = Breakpoints.Select(b => b.ToMessage()).ToList(),
        ["arguments"] = Arguments.Select(a => a.ToMessage()).ToList(),
        ["stopOnEntry"] = StopOnEntry,
        ["code"] = Code,
    };
}

public enum BreakpointKind { Line, Command, Variable }

public sealed class BreakpointSpec
{
    public BreakpointKind Kind { get; set; } = BreakpointKind.Line;
    public int Line { get; set; }
    public int Column { get; set; }
    public string? File { get; set; }
    /// <summary>PowerShell condition; the debugger stops only when it is true.</summary>
    public string? Condition { get; set; }
    public string? Command { get; set; }
    public string? Variable { get; set; }
    /// <summary>Read, Write or ReadWrite (variable breakpoints).</summary>
    public string Mode { get; set; } = "Write";
    public bool Enabled { get; set; } = true;
    /// <summary>Logpoint: write this message (variables are expanded) instead of stopping.</summary>
    public string? LogMessage { get; set; }

    public static BreakpointSpec AtLine(int line, string? condition = null) => new() { Kind = BreakpointKind.Line, Line = line, Condition = condition };
    public static BreakpointSpec OnCommand(string command, string? condition = null) => new() { Kind = BreakpointKind.Command, Command = command, Condition = condition };
    public static BreakpointSpec OnVariable(string variable, string mode = "Write") => new() { Kind = BreakpointKind.Variable, Variable = variable, Mode = mode };

    internal Dictionary<string, object?> ToMessage() => new()
    {
        ["kind"] = Kind.ToString().ToLowerInvariant(),
        ["line"] = Line,
        ["column"] = Column,
        ["file"] = File,
        ["condition"] = string.IsNullOrWhiteSpace(Condition) ? null : Condition,
        ["command"] = Command,
        ["variable"] = Variable,
        ["mode"] = Mode,
        ["enabled"] = Enabled,
        ["logMessage"] = string.IsNullOrEmpty(LogMessage) ? null : LogMessage,
    };

    public override string ToString() => Kind switch
    {
        BreakpointKind.Line => $"Zeile {Line}" + (string.IsNullOrWhiteSpace(Condition) ? "" : $" wenn {Condition}"),
        BreakpointKind.Command => $"Befehl {Command}" + (string.IsNullOrWhiteSpace(Condition) ? "" : $" wenn {Condition}"),
        _ => $"Variable ${Variable?.TrimStart('$')} ({Mode})",
    };
}

public sealed class ScriptArgument
{
    /// <summary>Parameter name without "-"; empty for a positional argument.</summary>
    public string Name { get; set; } = "";
    public string? Value { get; set; }
    /// <summary>"string" or "switch".</summary>
    public string Kind { get; set; } = "string";

    internal Dictionary<string, object?> ToMessage() => Kind == "switch"
        ? new() { ["name"] = Name, ["kind"] = "switch", ["value"] = !string.Equals(Value, "false", StringComparison.OrdinalIgnoreCase) }
        : new() { ["name"] = Name, ["kind"] = "string", ["value"] = Value ?? "" };
}

// ------------------------------------------------------------------ events

public sealed class ReadyInfo
{
    public string? PsVersion { get; set; }
    public string? Edition { get; set; }
    public string? ClrVersion { get; set; }
    public string? Os { get; set; }
    public bool Is64Bit { get; set; }
    public int ProcessId { get; set; }
    public string? Culture { get; set; }
    public string? WorkerVersion { get; set; }
    public string? ExecutionPolicy { get; set; }
    public bool IsAdmin { get; set; }
    public string? PsHome { get; set; }
    public string? HelloError { get; set; }
}

public sealed class StartedInfo
{
    public string? ScriptPath { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? Mode { get; set; }
    public bool Practice { get; set; }
    public bool Debug { get; set; }
}

/// <summary>Output streams as the worker reports them.</summary>
public static class OutputStreams
{
    public const string Host = "host";          // Write-Host and Out-Default (normal output)
    public const string HostError = "hosterror";
    public const string Input = "input";        // echo of what the user typed
    public const string Warning = "warning";
    public const string Verbose = "verbose";
    public const string Debug = "debug";
    public const string Information = "information";
    public const string Process = "process";    // text written directly to the worker process' stdout/stderr (native programs)
}

public sealed class OutputChunk
{
    public string Stream { get; set; } = OutputStreams.Host;
    public string Text { get; set; } = "";
    /// <summary>Write-Host -ForegroundColor as a console colour name ("Yellow"); null = normal text colour.</summary>
    public string? Fg { get; set; }
    /// <summary>Write-Host -BackgroundColor as a console colour name; null = no background.</summary>
    public string? Bg { get; set; }

    [JsonIgnore] public ConsoleColor? Foreground => ParseColor(Fg);
    [JsonIgnore] public ConsoleColor? Background => ParseColor(Bg);

    public static ConsoleColor? ParseColor(string? name) =>
        !string.IsNullOrEmpty(name) && Enum.TryParse<ConsoleColor>(name, true, out var c) && Enum.IsDefined(typeof(ConsoleColor), c) ? c : null;
}

public sealed class RuntimeErrorInfo
{
    public bool Terminating { get; set; }
    public string Message { get; set; } = "";
    public string FullyQualifiedErrorId { get; set; } = "";
    public string Category { get; set; } = "";
    public string CategoryReason { get; set; } = "";
    public string ExceptionType { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string ScriptName { get; set; } = "";
    public int Line { get; set; }
    public int Column { get; set; }
    public string LineText { get; set; } = "";
    public string CommandName { get; set; } = "";
    public string PositionMessage { get; set; } = "";
    public string ScriptStackTrace { get; set; } = "";
}

public sealed class HitBreakpoint
{
    public int Id { get; set; }
    public int HitCount { get; set; }
    public string Kind { get; set; } = "";
    public int Line { get; set; }
    public string? File { get; set; }
    public string? Command { get; set; }
    public string? Variable { get; set; }
    public string? Mode { get; set; }
}

public sealed class FrameArgument
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public string Type { get; set; } = "";
}

public sealed class StackFrameInfo
{
    public int Index { get; set; }
    public string FunctionName { get; set; } = "";
    public string File { get; set; } = "";
    public int Line { get; set; }
    public string? Location { get; set; }
    public List<FrameArgument> Arguments { get; set; } = new();

    public override string ToString() => $"{FunctionName}  ({System.IO.Path.GetFileName(File)}:{Line})";
}

public sealed class StoppedInfo
{
    /// <summary>"breakpoint" or "step".</summary>
    public string Reason { get; set; } = "";
    public List<HitBreakpoint> Breakpoints { get; set; } = new();
    public string File { get; set; } = "";
    public int Line { get; set; }
    public int Column { get; set; }
    public int EndLine { get; set; }
    public int EndColumn { get; set; }
    /// <summary>Text of the statement about to run.</summary>
    public string Text { get; set; } = "";
    public List<StackFrameInfo> CallStack { get; set; } = new();
}

public sealed class InputChoice
{
    public string Label { get; set; } = "";
    public string Help { get; set; } = "";
}

public sealed class InputRequest
{
    public string Prompt { get; set; } = "";
    /// <summary>prompt (Read-Host / mandatory parameter), choice, readline, secure, gridSelect.</summary>
    public string Kind { get; set; } = "readline";
    public int Seq { get; set; }
    public string? Caption { get; set; }
    public string? Field { get; set; }
    public string? Type { get; set; }
    public string? Help { get; set; }
    public List<InputChoice>? Choices { get; set; }
    public int? Default { get; set; }
    /// <summary>Kind "gridSelect" (Out-GridView -PassThru): the table to choose from.</summary>
    public GridInfo? Grid { get; set; }
    /// <summary>Kind "gridSelect": Single or Multiple.</summary>
    public string? Mode { get; set; }
    public bool IsSecure => Kind == "secure";
    public bool IsGridSelect => Kind == "gridSelect" && Grid != null;
}

public sealed class ProgressInfo
{
    public string? Activity { get; set; }
    public string? Status { get; set; }
    public int Percent { get; set; }
    public bool Completed { get; set; }
}

public sealed class PipelinePreviewRow
{
    public string Type { get; set; } = "";
    public string Display { get; set; } = "";
    public Dictionary<string, string>? Properties { get; set; }
}

public sealed class PipelineStageObservation
{
    public int Index { get; set; }
    public string Text { get; set; } = "";
    public int Count { get; set; }
    public Dictionary<string, int> Types { get; set; } = new();
    public List<string> Columns { get; set; } = new();
    public List<PipelinePreviewRow> Preview { get; set; } = new();
    public int PreviewLimit { get; set; }
}

public sealed class PipelineObservation
{
    public List<PipelineStageObservation> Stages { get; set; } = new();
}

public enum RunStatus { Success, Failed, Stopped, Blocked, Crashed }

public sealed class CompletedInfo
{
    public RunStatus Status { get; set; }
    public string? Message { get; set; }
    public bool HadErrors { get; set; }
    public JsonElement ExitCode { get; set; }
    public long DurationMs { get; set; }

    public int? ExitCodeValue => ExitCode.ValueKind == JsonValueKind.Number && ExitCode.TryGetInt32(out var v) ? v : null;
}

/// <summary>Objects piped to Out-GridView, as text (shown as a table in the program).</summary>
public sealed class GridInfo
{
    public string Title { get; set; } = "";
    public List<string> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
    /// <summary>Number of objects piped in (more than <see cref="Rows"/> when the list was cut).</summary>
    public int Total { get; set; }
}

/// <summary>How often each recorded line ran (line coverage).</summary>
public sealed class CoverageInfo
{
    public string File { get; set; } = "";
    /// <summary>Line → number of times it ran (0 = never).</summary>
    public Dictionary<int, int> Lines { get; set; } = new();
    public int Covered => Lines.Count(kv => kv.Value > 0);
    public double Percent => Lines.Count == 0 ? 0 : 100.0 * Covered / Lines.Count;
}

/// <summary>Result of one Pester test.</summary>
public sealed class TestResultInfo
{
    /// <summary>Describe › Context › It.</summary>
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Passed, Failed, Skipped, Inconclusive, NotRun.</summary>
    public string Result { get; set; } = "";
    public int Line { get; set; }
    public string File { get; set; } = "";
    public long DurationMs { get; set; }
    public string? Error { get; set; }
    public int ErrorLine { get; set; }
    public bool Passed => string.Equals(Result, "Passed", StringComparison.OrdinalIgnoreCase);
    public bool Failed => string.Equals(Result, "Failed", StringComparison.OrdinalIgnoreCase);
}

public sealed class TestRunInfo
{
    public List<TestResultInfo> Tests { get; set; } = new();
    /// <summary>Set when Pester itself could not run (module missing, blocked by the execution policy, container error).</summary>
    public string? Error { get; set; }
    public int Passed => Tests.Count(t => t.Passed);
    public int Failed => Tests.Count(t => t.Failed);
}

/// <summary>A variable, property, element or watch result in the variables view.</summary>
public sealed class VariableInfo
{
    public string Name { get; set; } = "";
    public string Scope { get; set; } = "";
    public string Type { get; set; } = "";
    public string Value { get; set; } = "";
    /// <summary>Handle for <c>expand</c>; valid only while the script stays stopped at the same place.</summary>
    public int Handle { get; set; }
    public bool Expandable { get; set; }
    public string? Error { get; set; }
    /// <summary>Set for watch expressions the safety check refused to evaluate.</summary>
    public bool Blocked { get; set; }
    public string? Reason { get; set; }

    public override string ToString() => $"{Name} = {Value} [{Type}]";
}
