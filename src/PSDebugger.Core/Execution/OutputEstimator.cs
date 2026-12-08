using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Execution;

// ---------------------------------------------------------------------------------------------
// "Expected output": a static, conservative abstract interpreter over the PowerShell AST.
//
// NOTHING is executed here: no runspace, no PowerShell instance, no ScriptBlock.Invoke. The
// script is parsed with the real PowerShell parser and a small, deterministic subset of the
// language is evaluated by this class (constants, variables, operators, loops, functions,
// Write-Host/Write-Output, simple pipelines over known values …). As soon as the result would
// depend on the computer (files, services, processes, time, random numbers, user input,
// network, registry, environment, PowerShell version, console width …) the prediction stops
// at that point and the reason is reported. Lines predicted before that point are certain;
// nothing after it is guessed.
//
// Culture: string expansion ("$x") and [string] casts use the invariant culture, exactly like
// PowerShell. Places where PowerShell uses the *current* culture (output of decimal numbers,
// Write-Host of numbers, -f, .ToString()) are formatted with Loc.Culture (de-DE for the German
// interface, en-US for English) and a note explains that the decimal separator depends on the
// regional settings of the computer.
// ---------------------------------------------------------------------------------------------

public enum EstimateCertainty { Exact, Partial, Unknown }

/// <summary>One predicted line of console output.</summary>
public sealed class EstimatedLine
{
    public string Text { get; init; } = "";
    /// <summary>"output" | "host" | "warning" | "error" | "verbose"</summary>
    public string Stream { get; init; } = "output";
    public int SourceLine { get; init; }
    public override string ToString() => Text;
}

/// <summary>Why (part of) the output cannot be predicted without running the script.</summary>
public sealed class OutputDependency
{
    public int Line { get; init; }
    /// <summary>The piece of code that causes the dependency (shortened source text).</summary>
    public string Code { get; init; } = "";
    /// <summary>Localized, beginner-friendly explanation.</summary>
    public string Reason { get; init; } = "";
    /// <summary>Category id: files, registry, services, processes, time, random, user-input, network,
    /// system-info, environment, ps-version, ps7-only, formatting, objectoutput, window, unknown-command,
    /// unknown-member, script-file, script-location, parameter, mandatory-parameter, runtime-error, unsupported,
    /// hashtable-order, syntax.</summary>
    public string Kind { get; init; } = "";
}

public sealed class OutputEstimate
{
    public EstimateCertainty Certainty { get; init; }
    public List<EstimatedLine> Lines { get; } = new();
    /// <summary>Why the rest cannot be predicted.</summary>
    public List<OutputDependency> Dependencies { get; } = new();
    /// <summary>Additional remarks (limits, culture, messages that are not shown by default …).</summary>
    public List<string> Notes { get; } = new();

    /// <summary>Localized summary including the disclaimer that this is a prediction, not observed output.</summary>
    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Loc.T("estimator.header"));
        sb.AppendLine(Loc.T(Certainty switch
        {
            EstimateCertainty.Exact => "estimator.certainty.exact",
            EstimateCertainty.Partial => "estimator.certainty.partial",
            _ => "estimator.certainty.unknown",
        }));
        sb.AppendLine();
        sb.AppendLine(Loc.T("estimator.section.output"));
        if (Lines.Count == 0)
            sb.AppendLine(Loc.T(Certainty == EstimateCertainty.Exact ? "estimator.section.nooutput" : "estimator.section.nothingcertain"));
        foreach (var l in Lines) sb.AppendLine(l.Text);
        if (Dependencies.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(Loc.T("estimator.section.dependencies"));
            foreach (var d in Dependencies)
                sb.AppendLine("- " + (string.IsNullOrEmpty(d.Code)
                    ? Loc.T("estimator.depline.nocode", d.Line, d.Reason)
                    : Loc.T("estimator.depline", d.Line, d.Code, d.Reason)));
        }
        if (Notes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(Loc.T("estimator.section.notes"));
            foreach (var n in Notes) sb.AppendLine("- " + n);
        }
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }
}

public sealed class OutputEstimatorOptions
{
    public int MaxLines { get; set; } = 500;
    public int MaxLoopIterations { get; set; } = 10_000;
    public int MaxSteps { get; set; } = 200_000;
}

public static class OutputEstimator
{
    /// <summary>
    /// Predicts the console output of <paramref name="scriptText"/> by reading the code (never runs it).
    /// <paramref name="parameterValues"/> supplies values for the script's param() block (as typed in the
    /// parameter window). Never throws.
    /// </summary>
    public static OutputEstimate Estimate(string scriptText, IReadOnlyDictionary<string, string>? parameterValues = null, OutputEstimatorOptions? options = null)
    {
        try
        {
            return new EstimatorEngine(options ?? new OutputEstimatorOptions(), parameterValues).Run(scriptText ?? "");
        }
        catch (Exception ex)
        {
            var r = new OutputEstimate { Certainty = EstimateCertainty.Unknown };
            try { r.Notes.Add(Loc.T("estimator.note.internal", ex.GetType().Name + ": " + ex.Message)); }
            catch { r.Notes.Add("Internal error: " + ex.Message); }
            return r;
        }
    }
}

// =============================================================================================
// Internal machinery
// =============================================================================================

/// <summary>The prediction cannot continue (dependency on external state, limit reached, unsupported construct).</summary>
internal sealed class PredictionStop : Exception
{
    public OutputDependency? Dependency { get; }
    public List<string> StopNotes { get; } = new();
    public PredictionStop(OutputDependency? dep, IEnumerable<string>? notes = null) : base("prediction stopped")
    {
        Dependency = dep;
        if (notes != null) StopNotes.AddRange(notes);
    }
}

internal sealed class ScriptExitSignal : Exception { public ScriptExitSignal() : base("exit") { } }

internal sealed class ScriptThrowSignal : Exception
{
    public object? Value { get; }
    public int Line { get; }
    public string Text { get; }
    public ScriptThrowSignal(object? value, string text, int line) : base("throw") { Value = value; Text = text; Line = line; }
}

internal sealed class StopUpstreamSignal : Exception
{
    public object Token { get; }
    public int StageIndex { get; }
    public StopUpstreamSignal(object token, int index) : base("stop upstream") { Token = token; StageIndex = index; }
}

internal enum FlowKind { Normal, Break, Continue, Return }

internal readonly record struct Flow(FlowKind Kind, string? Label = null)
{
    public static readonly Flow Normal = new(FlowKind.Normal);
}

internal sealed class VarSlot
{
    public object? Value;
    public TypeRef? Constraint;
}

internal sealed class Scope
{
    public Scope? Parent { get; }
    public Dictionary<string, VarSlot> Vars { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, Callable> Functions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Scope(Scope? parent) { Parent = parent; }
}

/// <summary>A function or script block that can be called.</summary>
internal sealed class Callable
{
    public string Name { get; init; } = "";
    public ScriptBlockAst Body { get; init; } = null!;
    public IReadOnlyList<ParameterAst> Parameters { get; init; } = Array.Empty<ParameterAst>();
    public bool IsFilter { get; init; }
    public bool HasProcess => IsFilter || Body.ProcessBlock != null;
}

internal sealed class SbValue
{
    public ScriptBlockAst Ast { get; }
    public SbValue(ScriptBlockAst ast) { Ast = ast; }
}

/// <summary>Value that is known to come from outside (e.g. a script parameter without value).</summary>
internal sealed class UnknownValue
{
    public string Kind { get; init; } = "";
    public string ReasonKey { get; init; } = "";
    public object?[] Args { get; init; } = Array.Empty<object?>();
}

/// <summary>A parameter default value that is evaluated when first read.</summary>
internal sealed class LazyDefault
{
    public ExpressionAst Expression { get; init; } = null!;
    public TypeRef? Type { get; init; }
}

/// <summary>Simple property bag: [pscustomobject], Measure-Object results, error records.</summary>
internal sealed class EstObject
{
    public string TypeName { get; init; } = "PSCustomObject";
    public List<KeyValuePair<string, object?>> Props { get; } = new();
    public string? StringValue { get; init; }

    public bool TryGet(string name, out object? value)
    {
        foreach (var kv in Props)
            if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) { value = kv.Value; return true; }
        value = null;
        return false;
    }

    public bool TrySet(string name, object? value)
    {
        for (int i = 0; i < Props.Count; i++)
            if (string.Equals(Props[i].Key, name, StringComparison.OrdinalIgnoreCase)) { Props[i] = new(Props[i].Key, value); return true; }
        return false;
    }
}

/// <summary>A type literal like [int], [math] or the result of .GetType().</summary>
internal sealed class TypeRef
{
    public string Name { get; init; } = "";
    public Type? Clr { get; init; }
    /// <summary>"" for normal types; otherwise a special kind (math, ordered, pscustomobject, void, time, …).</summary>
    public string Kind { get; init; } = "";
    public bool IsInstanceOfGetType { get; init; }
}

internal sealed class Stage
{
    public Action? Begin;
    public Action<object?>? Process;
    public Action? End;
    public bool GotInput;
}

internal sealed class EstimatorEngine
{
    private readonly OutputEstimatorOptions _o;
    private readonly IReadOnlyDictionary<string, string>? _paramValues;
    private readonly List<EstimatedLine> _lines = new();
    private readonly List<OutputDependency> _deps = new();
    private readonly List<string> _notes = new();
    private readonly Scope _scriptScope = new(null);
    private Scope _scope;
    private readonly HashSet<string> _declaredFunctions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _envWrites = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _notedVars = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _suppressed = new(StringComparer.Ordinal);
    private readonly List<(Ast Loop, bool Endless)> _loops = new();
    private int _steps;
    private int _callDepth;
    private int _line;
    private string? _pendingHost;
    private int _pendingHostLine;
    private bool _strict;
    private bool _cultureNoted;
    private object? _currentError;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public EstimatorEngine(OutputEstimatorOptions options, IReadOnlyDictionary<string, string>? parameterValues)
    {
        _o = options;
        _paramValues = parameterValues;
        _scope = _scriptScope;
    }

    // =========================================================================================
    // Entry point
    // =========================================================================================

    public OutputEstimate Run(string text)
    {
        var ast = Parser.ParseInput(text, out _, out var errors);
        if (errors.Length > 0)
        {
            var e = errors[0];
            _deps.Add(new OutputDependency
            {
                Line = e.Extent.StartLineNumber,
                Code = Snip(e.Extent.Text),
                Kind = "syntax",
                Reason = Loc.T("estimator.dep.syntax", e.Message),
            });
            return Build(EstimateCertainty.Unknown);
        }

        foreach (var fd in ast.FindAll(a => a is FunctionDefinitionAst, true).Cast<FunctionDefinitionAst>())
            _declaredFunctions.Add(fd.Name);

        bool stopped = false;
        try
        {
            try
            {
                BindScriptParameters(ast);
                var flow = RunCallableBlocks(new Callable { Name = "<script>", Body = ast }, null, false, EmitOutputValue);
                _ = flow; // break/continue/return at script level simply end the script
            }
            catch (ScriptExitSignal) { }
            catch (ScriptThrowSignal t)
            {
                _line = t.Line;
                EmitLine("error", t.Text);
                AddNote(Loc.T("estimator.note.throw", t.Line));
            }
            catch (StopUpstreamSignal) { }
            catch (InsufficientExecutionStackException)
            {
                throw new PredictionStop(null, new[] { Loc.T("estimator.note.toocomplex") });
            }
            FlushPendingHost();
        }
        catch (PredictionStop s)
        {
            stopped = true;
            if (s.Dependency != null) _deps.Add(s.Dependency);
            foreach (var n in s.StopNotes) AddNote(n);
            try { FlushPendingHost(); } catch (PredictionStop) { }
        }

        var certainty = !stopped ? EstimateCertainty.Exact : _lines.Count > 0 ? EstimateCertainty.Partial : EstimateCertainty.Unknown;
        return Build(certainty);
    }

    private OutputEstimate Build(EstimateCertainty c)
    {
        var r = new OutputEstimate { Certainty = c };
        r.Lines.AddRange(_lines);
        r.Dependencies.AddRange(_deps);
        r.Notes.AddRange(_notes);
        return r;
    }

    // =========================================================================================
    // Output, notes, stops
    // =========================================================================================

    private void AddNote(string note)
    {
        if (!_notes.Contains(note)) _notes.Add(note);
    }

    private static string Snip(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var t = text.Replace("\r", "");
        int nl = t.IndexOf('\n');
        if (nl >= 0) t = t.Substring(0, nl).TrimEnd() + " …";
        t = t.Trim();
        return t.Length > 80 ? t.Substring(0, 77) + "…" : t;
    }

    private PredictionStop Dep(Ast at, string kind, params object?[] args) => DepAt(at.Extent.StartLineNumber, Snip(at.Extent.Text), kind, args);

    private PredictionStop DepAt(int line, string code, string kind, params object?[] args)
    {
        return new PredictionStop(new OutputDependency
        {
            Line = line,
            Code = code,
            Kind = kind,
            Reason = Loc.T("estimator.dep." + kind, args),
        }, LoopNotes());
    }

    private PredictionStop Unsupported(Ast at) => Dep(at, "unsupported", Snip(at.Extent.Text));

    private PredictionStop RuntimeError(Ast at, string errKey, params object?[] args)
        => Dep(at, "runtime-error", Loc.T("estimator.err." + errKey, args));

    private PredictionStop LimitStop(string note)
    {
        var notes = new List<string> { note };
        notes.AddRange(LoopNotes());
        return new PredictionStop(null, notes);
    }

    private IEnumerable<string> LoopNotes()
    {
        foreach (var (loop, endless) in _loops)
            if (endless) return new[] { Loc.T("estimator.note.endless", loop.Extent.StartLineNumber) };
        return Array.Empty<string>();
    }

    private void Step()
    {
        if (++_steps > _o.MaxSteps) throw LimitStop(Loc.T("estimator.note.maxsteps", _o.MaxSteps));
    }

    private bool IsSuppressed(string stream) => _suppressed.TryGetValue(stream, out var n) && n > 0;

    private void EmitLine(string stream, string text)
    {
        if (IsSuppressed(stream)) return;
        var parts = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < parts.Length; i++)
        {
            var t = parts[i];
            int line = _line;
            if (i == 0 && _pendingHost != null)
            {
                t = _pendingHost + t;
                line = _pendingHostLine;
                _pendingHost = null;
            }
            AddLine(stream, t, line);
        }
    }

    private void AddLine(string stream, string text, int line)
    {
        if (_lines.Count >= _o.MaxLines) throw LimitStop(Loc.T("estimator.note.maxlines", _o.MaxLines));
        _lines.Add(new EstimatedLine { Text = text, Stream = stream, SourceLine = line });
    }

    private void EmitHostNoNewline(string text)
    {
        if (IsSuppressed("host")) return;
        if (_pendingHost == null) _pendingHostLine = _line;
        var parts = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < parts.Length - 1; i++) EmitLine("host", parts[i]);
        _pendingHost = (_pendingHost ?? "") + parts[^1];
    }

    private void FlushPendingHost()
    {
        if (_pendingHost == null) return;
        var p = _pendingHost;
        _pendingHost = null;
        AddLine("host", p, _pendingHostLine);
    }

    /// <summary>What PowerShell's Out-Default shows for an object that reaches the end of the pipeline.</summary>
    private void EmitOutputValue(object? v)
    {
        switch (v)
        {
            case null: return;
            case string s: EmitLine("output", s); return;
            case bool or char: EmitLine("output", ToStr(v)); return;
            case UnorderedKeys uk: throw HashOrder(uk.At);
        }
        if (IsNumber(v)) { EmitLine("output", FormatCulture(v)); return; }
        if (v is IList list && v is not IDictionary)
        {
            foreach (var e in list) EmitOutputValue(e);
            return;
        }
        throw DepAt(_line, "", "objectoutput", TypeDisplayName(v));
    }

    // =========================================================================================
    // Script parameters
    // =========================================================================================

    private void BindScriptParameters(ScriptBlockAst ast)
    {
        SetLocal("args", Array.Empty<object?>());
        var bound = new Hashtable(StringComparer.OrdinalIgnoreCase);
        SetLocal("PSBoundParameters", bound);
        if (ast.ParamBlock == null) return;
        foreach (var p in ast.ParamBlock.Parameters)
        {
            var name = p.Name.VariablePath.UserPath;
            var type = ParamType(p);
            bool isSwitch = type?.Kind == "switch";
            string? raw = null;
            bool supplied = false;
            if (_paramValues != null)
                foreach (var kv in _paramValues)
                    if (string.Equals(kv.Key.TrimStart('-'), name, StringComparison.OrdinalIgnoreCase)) { raw = kv.Value; supplied = true; break; }

            if (supplied && !(raw == null || (raw.Length == 0 && !isSwitch)))
            {
                object? value;
                if (isSwitch)
                {
                    var t = raw!.Trim().TrimStart('$');
                    value = t.Length == 0 || t.Equals("true", StringComparison.OrdinalIgnoreCase) || t == "1";
                }
                else if (type != null && type.Kind == "")
                {
                    _line = p.Extent.StartLineNumber;
                    value = ConvertTo(raw, type, p);
                }
                else value = CommandLineLiteral(raw!);
                Validate(p, value, p);
                SetLocal(name, value, type?.Kind == "" ? type : null);
                bound[name] = value;
                AddNote(Loc.T("estimator.note.paramvalue", name, raw));
            }
            else if (p.DefaultValue != null)
            {
                SetLocal(name, new LazyDefault { Expression = p.DefaultValue, Type = type?.Kind == "" ? type : null }, type?.Kind == "" ? type : null);
                AddNote(Loc.T("estimator.note.paramdefault", name, Snip(p.DefaultValue.Extent.Text)));
            }
            else if (isSwitch)
            {
                SetLocal(name, false);
            }
            else if (IsMandatory(p))
            {
                throw Dep(p, "mandatory-parameter", name);
            }
            else
            {
                SetLocal(name, new UnknownValue { Kind = "parameter", ReasonKey = "estimator.dep.parameter", Args = new object?[] { name } });
            }
        }
    }

    private static bool IsMandatory(ParameterAst p)
    {
        foreach (var attr in p.Attributes.OfType<AttributeAst>())
        {
            if (!attr.TypeName.Name.Equals("Parameter", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var na in attr.NamedArguments)
            {
                if (!na.ArgumentName.Equals("Mandatory", StringComparison.OrdinalIgnoreCase)) continue;
                if (na.ExpressionOmitted) return true;
                if (na.Argument is VariableExpressionAst v && v.VariablePath.UserPath.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
                if (na.Argument is ConstantExpressionAst { Value: int i } && i != 0) return true;
            }
        }
        return false;
    }

    /// <summary>Checks the common validation attributes; anything else that could reject the value is not predicted.</summary>
    private void Validate(ParameterAst p, object? value, Ast at)
    {
        var name = p.Name.VariablePath.UserPath;
        foreach (var attr in p.Attributes.OfType<AttributeAst>())
        {
            var an = attr.TypeName.Name;
            if (an.Equals("Parameter", StringComparison.OrdinalIgnoreCase) || an.Equals("Alias", StringComparison.OrdinalIgnoreCase)
                || an.Equals("AllowNull", StringComparison.OrdinalIgnoreCase) || an.Equals("AllowEmptyString", StringComparison.OrdinalIgnoreCase)
                || an.Equals("AllowEmptyCollection", StringComparison.OrdinalIgnoreCase)) continue;
            if (an.Equals("ValidateSet", StringComparison.OrdinalIgnoreCase))
            {
                var allowed = attr.PositionalArguments.Select(a => ToStr(Eval(a))).ToList();
                foreach (var v in Enumerate(value, at))
                    if (!allowed.Any(x => x.Equals(ToStr(v), StringComparison.OrdinalIgnoreCase)))
                        throw RuntimeError(at, "validation", name, ToStr(v));
                continue;
            }
            if (an.Equals("ValidateRange", StringComparison.OrdinalIgnoreCase) && attr.PositionalArguments.Count == 2)
            {
                var lo = Eval(attr.PositionalArguments[0]);
                var hi = Eval(attr.PositionalArguments[1]);
                foreach (var v in Enumerate(value, at))
                    if (PsCompare(v, lo, true, at) < 0 || PsCompare(v, hi, true, at) > 0)
                        throw RuntimeError(at, "validation", name, ToStr(v));
                continue;
            }
            if (an.Equals("ValidateNotNullOrEmpty", StringComparison.OrdinalIgnoreCase) || an.Equals("ValidateNotNull", StringComparison.OrdinalIgnoreCase))
            {
                bool empty = an.Length > "ValidateNotNull".Length && (value is string { Length: 0 } || value is not string and IList { Count: 0 });
                if (value == null || empty) throw RuntimeError(at, "validation", name, ToStr(value));
                continue;
            }
            throw Unsupported(attr);
        }
    }

    private static bool IsValueFromPipeline(ParameterAst p)
    {
        foreach (var attr in p.Attributes.OfType<AttributeAst>())
        {
            if (!attr.TypeName.Name.Equals("Parameter", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var na in attr.NamedArguments)
                if (na.ArgumentName.Equals("ValueFromPipeline", StringComparison.OrdinalIgnoreCase))
                    return na.ExpressionOmitted || na.Argument is VariableExpressionAst v && v.VariablePath.UserPath.Equals("true", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private TypeRef? ParamType(ParameterAst p)
    {
        var tc = p.Attributes.OfType<TypeConstraintAst>().FirstOrDefault();
        if (tc == null) return null;
        var t = ResolveType(tc.TypeName);
        if (t == null) throw Unsupported(tc);
        return t;
    }

    /// <summary>How PowerShell reads an argument typed on the command line: numbers become numbers, everything else text.</summary>
    private static object? CommandLineLiteral(string raw)
    {
        var t = raw.Trim();
        if (t.Equals("$true", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.Equals("$false", StringComparison.OrdinalIgnoreCase)) return false;
        if (t.Equals("$null", StringComparison.OrdinalIgnoreCase)) return null;
        if (Regex.IsMatch(t, @"^[+-]?\d+$"))
        {
            if (int.TryParse(t, NumberStyles.Integer, Inv, out var i)) return i;
            if (long.TryParse(t, NumberStyles.Integer, Inv, out var l)) return l;
        }
        if (Regex.IsMatch(t, @"^[+-]?(\d+\.\d*|\.\d+)([eE][+-]?\d+)?$") && double.TryParse(t, NumberStyles.Float, Inv, out var d)) return d;
        if (t.Length >= 2 && (t[0] == '"' && t[^1] == '"' || t[0] == '\'' && t[^1] == '\'')) return t.Substring(1, t.Length - 2);
        return raw;
    }

    // =========================================================================================
    // Variables
    // =========================================================================================

    private void SetLocal(string name, object? value, TypeRef? constraint = null)
    {
        _scope.Vars[name] = new VarSlot { Value = value, Constraint = constraint };
    }

    private static readonly HashSet<string> NoNoteVars = new(StringComparer.OrdinalIgnoreCase)
    {
        "_", "PSItem", "Matches", "input", "args", "OFS", "LASTEXITCODE",
    };

    private static readonly Dictionary<string, string> AutomaticDeps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PSScriptRoot"] = "script-location", ["PSCommandPath"] = "script-location", ["MyInvocation"] = "script-location",
        ["PWD"] = "files", ["HOME"] = "environment", ["PROFILE"] = "environment", ["PSHOME"] = "environment",
        ["Host"] = "system-info", ["PID"] = "processes", ["PSVersionTable"] = "ps-version", ["PSEdition"] = "ps-version",
        ["PSCulture"] = "environment", ["PSUICulture"] = "environment", ["ShellId"] = "ps-version",
        ["IsWindows"] = "ps7-only", ["IsLinux"] = "ps7-only", ["IsMacOS"] = "ps7-only", ["IsCoreCLR"] = "ps7-only",
        ["Error"] = "unsupported", ["?"] = "unsupported", ["ExecutionContext"] = "unsupported", ["foreach"] = "unsupported",
        ["switch"] = "unsupported", ["this"] = "unsupported", ["StackTrace"] = "unsupported", ["Event"] = "unsupported",
        ["EventArgs"] = "unsupported", ["Sender"] = "unsupported", ["NestedPromptLevel"] = "unsupported",
        ["ConsoleFileName"] = "unsupported", ["PSSenderInfo"] = "unsupported", ["PSDebugContext"] = "unsupported",
        ["EnabledExperimentalFeatures"] = "ps7-only", ["PSStyle"] = "ps7-only",
    };

    private static readonly Dictionary<string, object?> PreferenceDefaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ErrorActionPreference"] = "Continue", ["WarningPreference"] = "Continue", ["VerbosePreference"] = "SilentlyContinue",
        ["DebugPreference"] = "SilentlyContinue", ["InformationPreference"] = "SilentlyContinue", ["ProgressPreference"] = "Continue",
        ["ConfirmPreference"] = "High", ["WhatIfPreference"] = false, ["OFS"] = null, ["MaximumHistoryCount"] = 4096,
    };

    private static (string name, string? scope, string? drive) SplitVarPath(VariablePath path)
    {
        var user = path.UserPath;
        if (path.IsDriveQualified)
        {
            int c = user.IndexOf(':');
            return (user[(c + 1)..], null, path.DriveName);
        }
        foreach (var prefix in new[] { "script:", "global:", "local:", "private:", "using:" })
            if (user.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return (user[prefix.Length..], prefix.TrimEnd(':').ToLowerInvariant(), null);
        return (user, null, null);
    }

    private VarSlot? FindSlot(string name, string? scope)
    {
        if (scope is "script" or "global") return _scriptScope.Vars.TryGetValue(name, out var s0) ? s0 : null;
        if (scope is "local" or "private") return _scope.Vars.TryGetValue(name, out var s1) ? s1 : null;
        for (var s = _scope; s != null; s = s.Parent)
            if (s.Vars.TryGetValue(name, out var slot)) return slot;
        return null;
    }

    private object? GetVariable(VariableExpressionAst v)
    {
        var (name, scope, drive) = SplitVarPath(v.VariablePath);
        if (scope == "using") throw Unsupported(v);
        if (drive != null)
        {
            if (drive.Equals("env", StringComparison.OrdinalIgnoreCase))
            {
                if (_envWrites.TryGetValue(name, out var ev)) return ev;
                throw Dep(v, "environment", "$env:" + name);
            }
            if (drive.Equals("variable", StringComparison.OrdinalIgnoreCase)) return ReadVar(name, null, v);
            if (drive.StartsWith("HK", StringComparison.OrdinalIgnoreCase)) throw Dep(v, "registry", v.Extent.Text);
            throw Dep(v, "files", v.Extent.Text);
        }
        return ReadVar(name, scope, v);
    }

    private object? ReadVar(string name, string? scope, Ast at)
    {
        switch (name.ToLowerInvariant())
        {
            case "true": return true;
            case "false": return false;
            case "null": return null;
            case "psitem": name = "_"; break;
        }
        if (AutomaticDeps.TryGetValue(name, out var kind) && FindSlot(name, scope) == null)
            throw Dep(at, kind, "$" + name);

        var slot = FindSlot(name, scope);
        if (slot == null)
        {
            if (PreferenceDefaults.TryGetValue(name, out var def)) return def;
            if (_strict && !NoNoteVars.Contains(name)) throw RuntimeError(at, "strict", name);
            if (!NoNoteVars.Contains(name) && _notedVars.Add(name))
                AddNote(Loc.T("estimator.note.undefinedvar", at.Extent.StartLineNumber, name));
            return null;
        }
        return Resolve(slot, at);
    }

    private object? Resolve(VarSlot slot, Ast at)
    {
        switch (slot.Value)
        {
            case UnknownValue u:
                throw new PredictionStop(new OutputDependency
                {
                    Line = at.Extent.StartLineNumber,
                    Code = Snip(at.Extent.Text),
                    Kind = u.Kind,
                    Reason = Loc.T(u.ReasonKey, u.Args),
                }, LoopNotes());
            case LazyDefault lazy:
            {
                var saved = _scope;
                _scope = _scriptScope;
                object? val;
                try { val = Eval(lazy.Expression); }
                finally { _scope = saved; }
                if (lazy.Type != null) val = ConvertTo(val, lazy.Type, lazy.Expression);
                slot.Value = val;
                return val;
            }
            default:
                return slot.Value;
        }
    }

    private void SetVariable(VariableExpressionAst v, object? value, TypeRef? newConstraint = null)
    {
        var (name, scope, drive) = SplitVarPath(v.VariablePath);
        if (drive != null)
        {
            if (drive.Equals("env", StringComparison.OrdinalIgnoreCase)) { _envWrites[name] = value == null ? null : ToStr(value); return; }
            if (!drive.Equals("variable", StringComparison.OrdinalIgnoreCase)) throw Unsupported(v);
        }
        if (scope == "using") throw Unsupported(v);
        if (name.Equals("null", StringComparison.OrdinalIgnoreCase)) return;
        if (name.Equals("true", StringComparison.OrdinalIgnoreCase) || name.Equals("false", StringComparison.OrdinalIgnoreCase)) throw Unsupported(v);
        if (name.Equals("PSItem", StringComparison.OrdinalIgnoreCase)) name = "_";
        var target = scope is "script" or "global" ? _scriptScope : _scope;
        if (!target.Vars.TryGetValue(name, out var slot))
        {
            slot = new VarSlot();
            target.Vars[name] = slot;
        }
        if (newConstraint != null) slot.Constraint = newConstraint;
        if (slot.Constraint != null) value = ConvertTo(value, slot.Constraint, v);
        slot.Value = value;
        if (name.Equals("ErrorActionPreference", StringComparison.OrdinalIgnoreCase) && ToStr(value).Equals("Stop", StringComparison.OrdinalIgnoreCase))
            throw Unsupported(v);
    }

    // =========================================================================================
    // Statements
    // =========================================================================================

    private Flow ExecBlock(IEnumerable<StatementAst> statements, Action<object?> sink)
    {
        foreach (var s in statements)
        {
            var f = ExecStatement(s, sink);
            if (f.Kind != FlowKind.Normal) return f;
        }
        return Flow.Normal;
    }

    private Flow ExecStatementBlock(StatementBlockAst block, Action<object?> sink)
    {
        if (block.Traps != null && block.Traps.Count > 0) throw Unsupported(block.Traps[0]);
        return ExecBlock(block.Statements, sink);
    }

    private Flow ExecStatement(StatementAst s, Action<object?> sink)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        Step();
        _line = s.Extent.StartLineNumber;
        switch (s)
        {
            case PipelineAst p:
                ExecPipeline(p, sink);
                return Flow.Normal;
            case CommandBaseAst cb:
                ExecElements(new[] { cb }, sink);
                return Flow.Normal;
            case AssignmentStatementAst a:
                ExecAssignment(a, null);
                return Flow.Normal;
            case IfStatementAst ifs:
                foreach (var clause in ifs.Clauses)
                {
                    _line = clause.Item1.Extent.StartLineNumber;
                    if (IsTrue(EvalPipelineValue(clause.Item1))) return ExecStatementBlock(clause.Item2, sink);
                }
                return ifs.ElseClause != null ? ExecStatementBlock(ifs.ElseClause, sink) : Flow.Normal;
            case ForStatementAst f: return ExecFor(f, sink);
            case ForEachStatementAst fe: return ExecForEach(fe, sink);
            case WhileStatementAst w: return ExecWhile(w, sink);
            case DoWhileStatementAst dw: return ExecDo(dw, dw.Condition, dw.Body, true, sink);
            case DoUntilStatementAst du: return ExecDo(du, du.Condition, du.Body, false, sink);
            case SwitchStatementAst sw: return ExecSwitch(sw, sink);
            case BreakStatementAst b: return new Flow(FlowKind.Break, LabelOf(b.Label));
            case ContinueStatementAst c: return new Flow(FlowKind.Continue, LabelOf(c.Label));
            case ReturnStatementAst r:
                if (r.Pipeline != null) ExecPipelineBase(r.Pipeline, sink);
                return new Flow(FlowKind.Return);
            case ExitStatementAst ex:
                if (ex.Pipeline != null) EvalPipelineValue(ex.Pipeline);
                AddNote(Loc.T("estimator.note.exit", ex.Extent.StartLineNumber));
                throw new ScriptExitSignal();
            case ThrowStatementAst th: ExecThrow(th); return Flow.Normal;
            case TryStatementAst tr: return ExecTry(tr, sink);
            case FunctionDefinitionAst fd:
                if (fd.IsWorkflow) throw Unsupported(fd);
                _scope.Functions[fd.Name] = new Callable
                {
                    Name = fd.Name,
                    Body = fd.Body,
                    Parameters = (IReadOnlyList<ParameterAst>?)fd.Parameters ?? Array.Empty<ParameterAst>(),
                    IsFilter = fd.IsFilter,
                };
                return Flow.Normal;
            case PipelineChainAst pc: throw Dep(pc, "ps7-only", "&& / ||");
            case ErrorStatementAst es: throw Dep(es, "syntax", Snip(es.Extent.Text));
            default:
                throw Unsupported(s);
        }
    }

    private static string? LabelOf(ExpressionAst? label) => label switch
    {
        null => null,
        StringConstantExpressionAst sc => sc.Value,
        _ => label.Extent.Text,
    };

    private static bool LabelMatches(Flow f, string? loopLabel) =>
        f.Label == null || (loopLabel != null && string.Equals(f.Label, loopLabel, StringComparison.OrdinalIgnoreCase));

    /// <summary>Handles break/continue of a loop body. Returns null to keep looping, true to continue normally, or a flow to propagate.</summary>
    private static (bool exitLoop, Flow? propagate) LoopFlow(Flow f, string? label)
    {
        switch (f.Kind)
        {
            case FlowKind.Normal: return (false, null);
            case FlowKind.Break when LabelMatches(f, label): return (true, null);
            case FlowKind.Continue when LabelMatches(f, label): return (false, null);
            default: return (true, f);
        }
    }

    private bool LooksEndless(Ast loop, Ast? condition, Ast body)
    {
        bool constantTrue = condition == null || condition is PipelineAst { PipelineElements.Count: 1 } p &&
            p.PipelineElements[0] is CommandExpressionAst { Expression: var e } &&
            (e is VariableExpressionAst ve && ve.VariablePath.UserPath.Equals("true", StringComparison.OrdinalIgnoreCase)
             || e is ConstantExpressionAst { Value: int i } && i != 0);
        if (!constantTrue) return false;
        bool hasExit = body.Find(a => a is BreakStatementAst or ReturnStatementAst or ExitStatementAst or ThrowStatementAst, true) != null;
        return !hasExit;
    }

    private void LoopIteration(ref int count, Ast loop)
    {
        Step();
        if (++count > _o.MaxLoopIterations)
        {
            bool endless = _loops.Count > 0 && _loops[^1].Loop == loop && _loops[^1].Endless;
            if (endless) throw LimitStop(Loc.T("estimator.note.endless", loop.Extent.StartLineNumber));
            throw LimitStop(Loc.T("estimator.note.maxiterations", loop.Extent.StartLineNumber, _o.MaxLoopIterations));
        }
    }

    private Flow ExecFor(ForStatementAst f, Action<object?> sink)
    {
        if (f.Initializer != null) ExecPipelineBase(f.Initializer, sink);
        _loops.Add((f, LooksEndless(f, f.Condition, f.Body)));
        try
        {
            int count = 0;
            while (true)
            {
                _line = f.Extent.StartLineNumber;
                if (f.Condition != null && !IsTrue(EvalPipelineValue(f.Condition))) break;
                LoopIteration(ref count, f);
                var (exit, prop) = LoopFlow(ExecStatementBlock(f.Body, sink), f.Label);
                if (prop != null) return prop.Value;
                if (exit) break;
                if (f.Iterator != null) { _line = f.Iterator.Extent.StartLineNumber; ExecPipelineBase(f.Iterator, sink); }
            }
        }
        finally { _loops.RemoveAt(_loops.Count - 1); }
        return Flow.Normal;
    }

    private Flow ExecWhile(WhileStatementAst w, Action<object?> sink)
    {
        _loops.Add((w, LooksEndless(w, w.Condition, w.Body)));
        try
        {
            int count = 0;
            while (true)
            {
                _line = w.Condition.Extent.StartLineNumber;
                if (!IsTrue(EvalPipelineValue(w.Condition))) break;
                LoopIteration(ref count, w);
                var (exit, prop) = LoopFlow(ExecStatementBlock(w.Body, sink), w.Label);
                if (prop != null) return prop.Value;
                if (exit) break;
            }
        }
        finally { _loops.RemoveAt(_loops.Count - 1); }
        return Flow.Normal;
    }

    private Flow ExecDo(LoopStatementAst loop, PipelineBaseAst condition, StatementBlockAst body, bool whileMode, Action<object?> sink)
    {
        bool endless = whileMode ? LooksEndless(loop, condition, body) : IsConstantFalse(condition) && body.Find(a => a is BreakStatementAst or ReturnStatementAst or ExitStatementAst or ThrowStatementAst, true) == null;
        _loops.Add((loop, endless));
        try
        {
            int count = 0;
            while (true)
            {
                LoopIteration(ref count, loop);
                var (exit, prop) = LoopFlow(ExecStatementBlock(body, sink), loop.Label);
                if (prop != null) return prop.Value;
                if (exit) break;
                _line = condition.Extent.StartLineNumber;
                bool c = IsTrue(EvalPipelineValue(condition));
                if (whileMode ? !c : c) break;
            }
        }
        finally { _loops.RemoveAt(_loops.Count - 1); }
        return Flow.Normal;
    }

    private static bool IsConstantFalse(PipelineBaseAst c) =>
        c is PipelineAst { PipelineElements.Count: 1 } p && p.PipelineElements[0] is CommandExpressionAst { Expression: var e } &&
        (e is VariableExpressionAst ve && ve.VariablePath.UserPath.Equals("false", StringComparison.OrdinalIgnoreCase)
         || e is ConstantExpressionAst { Value: int i } && i == 0);

    private Flow ExecForEach(ForEachStatementAst fe, Action<object?> sink)
    {
        if ((fe.Flags & ForEachFlags.Parallel) != 0) throw Unsupported(fe);
        var coll = EvalPipelineValue(fe.Condition);
        var items = Enumerate(coll, fe.Condition);
        _loops.Add((fe, false));
        try
        {
            int count = 0;
            foreach (var item in items)
            {
                LoopIteration(ref count, fe);
                _line = fe.Extent.StartLineNumber;
                SetVariable(fe.Variable, item);
                var (exit, prop) = LoopFlow(ExecStatementBlock(fe.Body, sink), fe.Label);
                if (prop != null) return prop.Value;
                if (exit) break;
            }
        }
        finally { _loops.RemoveAt(_loops.Count - 1); }
        return Flow.Normal;
    }

    private Flow ExecSwitch(SwitchStatementAst sw, Action<object?> sink)
    {
        if ((sw.Flags & SwitchFlags.File) != 0) throw Dep(sw, "files", "switch -File");
        if ((sw.Flags & SwitchFlags.Parallel) != 0) throw Unsupported(sw);
        bool cs = (sw.Flags & SwitchFlags.CaseSensitive) != 0;
        bool regex = (sw.Flags & SwitchFlags.Regex) != 0;
        bool wildcard = (sw.Flags & SwitchFlags.Wildcard) != 0;
        if ((sw.Flags & SwitchFlags.Exact) != 0) { regex = false; wildcard = false; }
        var value = EvalPipelineValue(sw.Condition);
        IEnumerable<object?> items = value is IList and not IDictionary ? Enumerate(value, sw.Condition) : new[] { value };
        object? savedItem = FindSlot("_", null)?.Value;
        _loops.Add((sw, false));
        try
        {
            int count = 0;
            foreach (var item in items)
            {
                LoopIteration(ref count, sw);
                SetLocal("_", item);
                bool any = false;
                bool nextItem = false;
                foreach (var clause in sw.Clauses)
                {
                    _line = clause.Item1.Extent.StartLineNumber;
                    bool match;
                    if (clause.Item1 is ScriptBlockExpressionAst sbe)
                    {
                        match = IsTrue(Unwrap(CaptureInline(sbe.ScriptBlock)));
                    }
                    else
                    {
                        var cv = Eval(clause.Item1);
                        if (regex) match = RegexMatch(ToStr(item), ToStr(cv), cs, clause.Item1, setMatches: true);
                        else if (wildcard) match = WildcardPattern.Get(ToStr(cv), cs ? WildcardOptions.None : WildcardOptions.IgnoreCase).IsMatch(ToStr(item));
                        else match = item is string || cv is string ? string.Equals(ToStr(item), ToStr(cv), cs ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) : PsEquals(item, cv, !cs, clause.Item1);
                    }
                    if (!match) continue;
                    any = true;
                    var f = ExecStatementBlock(clause.Item2, sink);
                    if (f.Kind == FlowKind.Normal) continue;
                    if (f.Kind == FlowKind.Break && LabelMatches(f, sw.Label)) return Flow.Normal;
                    if (f.Kind == FlowKind.Continue && LabelMatches(f, sw.Label)) { nextItem = true; break; }
                    return f;
                }
                if (nextItem) continue;
                if (!any && sw.Default != null)
                {
                    var f = ExecStatementBlock(sw.Default, sink);
                    if (f.Kind == FlowKind.Break && LabelMatches(f, sw.Label)) return Flow.Normal;
                    if (f.Kind == FlowKind.Continue && LabelMatches(f, sw.Label)) continue;
                    if (f.Kind != FlowKind.Normal) return f;
                }
            }
        }
        finally
        {
            _loops.RemoveAt(_loops.Count - 1);
            SetLocal("_", savedItem);
        }
        return Flow.Normal;
    }

    private void ExecThrow(ThrowStatementAst th)
    {
        object? value;
        if (th.Pipeline == null)
        {
            if (_currentError != null) value = _currentError;
            else value = "ScriptHalted";
        }
        else value = EvalPipelineValue(th.Pipeline);
        string text = value is EstObject { TypeName: "ErrorRecord" } er ? er.StringValue ?? "" : ToStr(value);
        throw new ScriptThrowSignal(value, text, th.Extent.StartLineNumber);
    }

    private Flow ExecTry(TryStatementAst tr, Action<object?> sink)
    {
        Flow result;
        try
        {
            result = ExecStatementBlock(tr.Body, sink);
        }
        catch (ScriptThrowSignal t)
        {
            CatchClauseAst? handler = null;
            foreach (var c in tr.CatchClauses)
            {
                if (c.IsCatchAll) { handler = c; break; }
                foreach (var ct in c.CatchTypes)
                {
                    var n = ct.TypeName.FullName.ToLowerInvariant();
                    if (n is "exception" or "system.exception" or "management.automation.runtimeexception" or "system.management.automation.runtimeexception")
                    { handler = c; break; }
                    throw Unsupported(ct);
                }
                if (handler != null) break;
            }
            if (handler == null)
            {
                if (tr.Finally != null) ExecFinally(tr.Finally, sink);
                throw;
            }
            var err = MakeErrorRecord(t.Text);
            var savedItem = FindSlot("_", null)?.Value;
            var savedErr = _currentError;
            SetLocal("_", err);
            _currentError = err;
            try
            {
                result = ExecStatementBlock(handler.Body, sink);
            }
            catch (ScriptThrowSignal)
            {
                if (tr.Finally != null) ExecFinally(tr.Finally, sink);
                throw;
            }
            finally
            {
                _currentError = savedErr;
            }
            SetLocal("_", savedItem);
        }
        if (tr.Finally != null)
        {
            var f = ExecFinally(tr.Finally, sink);
            if (f.Kind != FlowKind.Normal) return f;
        }
        return result;
    }

    private Flow ExecFinally(StatementBlockAst fin, Action<object?> sink) => ExecStatementBlock(fin, sink);

    private static EstObject MakeErrorRecord(string message)
    {
        var ex = new EstObject { TypeName = "RuntimeException", StringValue = message };
        ex.Props.Add(new("Message", message));
        var er = new EstObject { TypeName = "ErrorRecord", StringValue = message };
        er.Props.Add(new("Exception", ex));
        return er;
    }

    // =========================================================================================
    // Assignment
    // =========================================================================================

    private object? ExecAssignment(AssignmentStatementAst a, Action<object?>? emit)
    {
        _line = a.Extent.StartLineNumber;
        object? rhs = EvalStatementValue(a.Right);
        switch (a.Operator)
        {
            case TokenKind.Equals: break;
            case TokenKind.PlusEquals: rhs = Binary(TokenKind.Plus, Eval(a.Left), rhs, a); break;
            case TokenKind.MinusEquals: rhs = Binary(TokenKind.Minus, Eval(a.Left), rhs, a); break;
            case TokenKind.MultiplyEquals: rhs = Binary(TokenKind.Multiply, Eval(a.Left), rhs, a); break;
            case TokenKind.DivideEquals: rhs = Binary(TokenKind.Divide, Eval(a.Left), rhs, a); break;
            case TokenKind.RemainderEquals: rhs = Binary(TokenKind.Rem, Eval(a.Left), rhs, a); break;
            case TokenKind.QuestionQuestionEquals: throw Dep(a, "ps7-only", "??=");
            default: throw Unsupported(a);
        }
        Assign(a.Left, rhs, a);
        emit?.Invoke(rhs);
        return rhs;
    }

    private void Assign(ExpressionAst left, object? value, Ast at)
    {
        switch (left)
        {
            case VariableExpressionAst v:
                SetVariable(v, value);
                return;
            case ConvertExpressionAst c when c.Child is VariableExpressionAst cv:
            {
                var t = ResolveType(c.Type.TypeName) ?? throw Unsupported(c);
                if (t.Kind != "") throw Unsupported(c);
                SetVariable(cv, value, t);
                return;
            }
            case IndexExpressionAst ix:
            {
                if (ix.NullConditional) throw Dep(ix, "ps7-only", "?[]");
                var target = Eval(ix.Target);
                var index = Eval(ix.Index);
                SetIndex(target, index, value, ix);
                return;
            }
            case MemberExpressionAst m when !m.Static:
            {
                var target = Eval(m.Expression);
                var name = MemberName(m);
                SetMember(target, name, value, m);
                return;
            }
            case ArrayLiteralAst al:
            {
                var items = value is IList and not IDictionary ? ((IList)value).Cast<object?>().ToList() : new List<object?> { value };
                for (int i = 0; i < al.Elements.Count; i++)
                {
                    object? v;
                    if (i < al.Elements.Count - 1) v = i < items.Count ? items[i] : null;
                    else
                    {
                        var rest = items.Skip(i).ToArray();
                        v = rest.Length == 0 ? null : rest.Length == 1 ? rest[0] : rest;
                    }
                    Assign(al.Elements[i], v, at);
                }
                return;
            }
            default:
                throw Unsupported(left);
        }
    }

    private void SetIndex(object? target, object? index, object? value, Ast at)
    {
        switch (target)
        {
            case null: throw RuntimeError(at, "nullindex");
            case IDictionary d:
                if (index == null) throw RuntimeError(at, "nullkey");
                if (d is OrderedDictionary od && IsInteger(index))
                {
                    int i = ToInt(index, at);
                    if (i < 0 || i >= od.Count) throw RuntimeError(at, "index");
                    od[i] = value;
                    return;
                }
                d[index] = value;
                return;
            case Array arr when arr is object?[] oa:
            {
                int i = ToInt(index, at);
                if (i < 0) i += oa.Length;
                if (i < 0 || i >= oa.Length) throw RuntimeError(at, "index");
                oa[i] = value;
                return;
            }
            default:
                throw Unsupported(at);
        }
    }

    private void SetMember(object? target, string name, object? value, Ast at)
    {
        switch (target)
        {
            case null: throw RuntimeError(at, "nullmember", name);
            case IDictionary d: d[name] = value; return;
            case EstObject o when o.TypeName == "PSCustomObject":
                if (!o.TrySet(name, value)) throw RuntimeError(at, "nomember", name);
                return;
            default: throw Unsupported(at);
        }
    }

    // =========================================================================================
    // Pipelines
    // =========================================================================================

    private void ExecPipelineBase(PipelineBaseAst pb, Action<object?> sink)
    {
        switch (pb)
        {
            case PipelineAst p: ExecPipeline(p, sink); break;
            case AssignmentStatementAst a: ExecAssignment(a, null); break;
            case PipelineChainAst pc: throw Dep(pc, "ps7-only", "&& / ||");
            default: throw Unsupported(pb);
        }
    }

    private List<object?> Capture(StatementAst s)
    {
        var list = new List<object?>();
        if (s is PipelineBaseAst pb)
        {
            if (pb is AssignmentStatementAst a) ExecAssignment(a, list.Add);
            else ExecPipelineBase(pb, list.Add);
        }
        else
        {
            var f = ExecStatement(s, list.Add);
            if (f.Kind != FlowKind.Normal) throw Unsupported(s);
        }
        return list;
    }

    private List<object?> CaptureBlock(StatementBlockAst block)
    {
        var list = new List<object?>();
        var f = ExecStatementBlock(block, list.Add);
        if (f.Kind != FlowKind.Normal) throw Unsupported(block);
        return list;
    }

    /// <summary>Value of a statement used as a value (right side of =, hashtable values).</summary>
    private object? EvalStatementValue(StatementAst s) => s switch
    {
        PipelineBaseAst pb => EvalPipelineValue(pb),
        CommandExpressionAst { Redirections.Count: 0 } ce => Eval(ce.Expression),
        _ => Unwrap(Capture(s)),
    };

    private static object? Unwrap(List<object?> list) => list.Count switch
    {
        0 => null,
        1 => list[0],
        _ => list.ToArray(),
    };

    /// <summary>Value of a pipeline used as a value (condition, right side of =, (…)).</summary>
    private object? EvalPipelineValue(PipelineBaseAst pb)
    {
        if (pb is PipelineAst { PipelineElements.Count: 1 } p && p.PipelineElements[0] is CommandExpressionAst ce && ce.Redirections.Count == 0)
            return Eval(ce.Expression);
        if (pb is AssignmentStatementAst a) return ExecAssignment(a, null);
        return Unwrap(Capture(pb));
    }

    private void EmitEnumerated(object? v, Action<object?> sink)
    {
        if (v is UnorderedKeys uk) throw HashOrder(uk.At);
        if (v is IList list && v is not IDictionary)
        {
            foreach (var e in list) sink(e);
        }
        else sink(v);
    }

    private void ExecPipeline(PipelineAst p, Action<object?> sink)
    {
        if (p.Background) throw Unsupported(p);
        ExecElements(p.PipelineElements, sink);
    }

    private void ExecElements(IReadOnlyList<CommandBaseAst> els, Action<object?> sink)
    {
        var pushed = new List<string>();
        try
        {
            for (int i = 0; i < els.Count; i++)
            {
                foreach (var r in els[i].Redirections)
                {
                    if (r is FileRedirectionAst fr && fr.Location is VariableExpressionAst { VariablePath.UserPath: var up } && up.Equals("null", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var st in StreamsOf(fr.FromStream))
                        {
                            if (st == "output")
                            {
                                if (i != els.Count - 1) throw Unsupported(r);
                                sink = _ => { };
                                continue;
                            }
                            _suppressed[st] = (_suppressed.TryGetValue(st, out var n) ? n : 0) + 1;
                            pushed.Add(st);
                        }
                    }
                    else if (r is FileRedirectionAst fr2) throw Dep(fr2, "files", Snip(fr2.Extent.Text));
                    else throw Unsupported(r);
                }
            }
            RunPipeline(els, sink);
        }
        finally
        {
            foreach (var st in pushed) _suppressed[st]--;
        }
    }

    private static IEnumerable<string> StreamsOf(RedirectionStream s) => s switch
    {
        RedirectionStream.Output => new[] { "output" },
        RedirectionStream.Error => new[] { "error" },
        RedirectionStream.Warning => new[] { "warning" },
        RedirectionStream.Verbose => new[] { "verbose" },
        RedirectionStream.Debug => new[] { "debug" },
        RedirectionStream.Information => new[] { "host" },
        _ => new[] { "output", "error", "warning", "verbose", "debug", "host" },
    };

    private void RunPipeline(IReadOnlyList<CommandBaseAst> els, Action<object?> sink)
    {
        int n = els.Count;
        if (n == 1 && els[0] is CommandExpressionAst only)
        {
            _line = only.Extent.StartLineNumber;
            var expr = only.Expression;
            if (expr is UnaryExpressionAst { TokenKind: TokenKind.PlusPlus or TokenKind.MinusMinus or TokenKind.PostfixPlusPlus or TokenKind.PostfixMinusMinus } u)
            {
                Eval(u);
                return;
            }
            var v = Eval(expr);
            if (expr is ConvertExpressionAst cv && ResolveType(cv.Type.TypeName)?.Kind == "void") return;
            EmitEnumerated(v, sink);
            return;
        }

        var token = new object();
        var stages = new Stage?[n];
        var nexts = new Action<object?>[n];
        // created from left to right so that the first problem in the pipeline is the one reported
        for (int i = 0; i < n; i++)
        {
            int ni = i + 1;
            Action<object?> next = i == n - 1 ? sink : item => nexts[ni](item);
            if (els[i] is CommandAst cmd)
            {
                var stage = CreateStage(cmd, i > 0, next, token, i);
                stages[i] = stage;
                int idx = i;
                nexts[i] = item =>
                {
                    stage.GotInput = true;
                    _line = els[idx].Extent.StartLineNumber;
                    stage.Process?.Invoke(item);
                };
            }
            else if (i == 0 && els[i] is CommandExpressionAst)
            {
                nexts[i] = next;
            }
            else throw Unsupported(els[i]);
        }

        for (int i = 0; i < n; i++)
        {
            if (stages[i]?.Begin != null) { _line = els[i].Extent.StartLineNumber; stages[i]!.Begin!(); }
        }

        int firstEnd = 0;
        try
        {
            if (els[0] is CommandExpressionAst ce0)
            {
                _line = ce0.Extent.StartLineNumber;
                var v = Eval(ce0.Expression);
                EmitEnumerated(v, nexts[1]);
                firstEnd = 1;
            }
        }
        catch (StopUpstreamSignal su) when (su.Token == token)
        {
            firstEnd = su.StageIndex + 1;
        }

        for (int i = firstEnd; i < n; i++)
        {
            try
            {
                _line = els[i].Extent.StartLineNumber;
                stages[i]?.End?.Invoke();
            }
            catch (StopUpstreamSignal su) when (su.Token == token)
            {
                i = su.StageIndex; // continue with the stage after the one that stopped
            }
        }
    }

    // =========================================================================================
    // Commands
    // =========================================================================================

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["%"] = "ForEach-Object", ["foreach"] = "ForEach-Object", ["?"] = "Where-Object", ["where"] = "Where-Object",
        ["sort"] = "Sort-Object", ["select"] = "Select-Object", ["measure"] = "Measure-Object", ["echo"] = "Write-Output",
        ["write"] = "Write-Output", ["cls"] = "Clear-Host", ["clear"] = "Clear-Host", ["sleep"] = "Start-Sleep",
        ["oh"] = "Out-Host", ["ft"] = "Format-Table", ["fl"] = "Format-List", ["fw"] = "Format-Wide", ["fc"] = "Format-Custom",
        ["gm"] = "Get-Member", ["ogv"] = "Out-GridView", ["group"] = "Group-Object", ["tee"] = "Tee-Object",
        ["iex"] = "Invoke-Expression", ["gci"] = "Get-ChildItem", ["dir"] = "Get-ChildItem", ["ls"] = "Get-ChildItem",
        ["gi"] = "Get-Item", ["gc"] = "Get-Content", ["cat"] = "Get-Content", ["type"] = "Get-Content",
        ["gsv"] = "Get-Service", ["gps"] = "Get-Process", ["ps"] = "Get-Process", ["kill"] = "Stop-Process",
        ["spps"] = "Stop-Process", ["saps"] = "Start-Process", ["start"] = "Start-Process", ["iwr"] = "Invoke-WebRequest",
        ["irm"] = "Invoke-RestMethod", ["curl"] = "Invoke-WebRequest", ["wget"] = "Invoke-WebRequest", ["gcim"] = "Get-CimInstance",
        ["gwmi"] = "Get-WmiObject", ["gp"] = "Get-ItemProperty", ["sp"] = "Set-ItemProperty", ["cd"] = "Set-Location",
        ["sl"] = "Set-Location", ["chdir"] = "Set-Location", ["pwd"] = "Get-Location", ["gl"] = "Get-Location",
        ["ni"] = "New-Item", ["md"] = "New-Item", ["mkdir"] = "New-Item", ["rm"] = "Remove-Item", ["del"] = "Remove-Item",
        ["erase"] = "Remove-Item", ["rd"] = "Remove-Item", ["rmdir"] = "Remove-Item", ["ri"] = "Remove-Item",
        ["cp"] = "Copy-Item", ["copy"] = "Copy-Item", ["cpi"] = "Copy-Item", ["mv"] = "Move-Item", ["move"] = "Move-Item",
        ["mi"] = "Move-Item", ["ren"] = "Rename-Item", ["rni"] = "Rename-Item", ["sc"] = "Set-Content", ["ac"] = "Add-Content",
        ["rvpa"] = "Resolve-Path", ["ipcsv"] = "Import-Csv", ["epcsv"] = "Export-Csv", ["sal"] = "Set-Alias", ["nal"] = "New-Alias",
        ["sv"] = "Set-Variable", ["set"] = "Set-Variable", ["gv"] = "Get-Variable", ["nv"] = "New-Variable", ["rv"] = "Remove-Variable",
        ["clv"] = "Clear-Variable", ["icm"] = "Invoke-Command", ["gal"] = "Get-Alias", ["gcm"] = "Get-Command", ["help"] = "Get-Help",
        ["man"] = "Get-Help", ["ipmo"] = "Import-Module", ["gmo"] = "Get-Module", ["h"] = "Get-History", ["history"] = "Get-History",
        ["r"] = "Invoke-History", ["gdr"] = "Get-PSDrive", ["sajb"] = "Start-Job", ["gjb"] = "Get-Job", ["rcjb"] = "Receive-Job",
        ["diff"] = "Compare-Object", ["compare"] = "Compare-Object", ["measure-command"] = "Measure-Command",
    };

    private static readonly Dictionary<string, string> ExternalKinds = BuildExternalKinds();

    private static Dictionary<string, string> BuildExternalKinds()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string kind, params string[] names) { foreach (var n in names) d[n] = kind; }
        Add("files", "Get-ChildItem", "Get-Item", "Test-Path", "Get-Content", "Set-Content", "Add-Content", "Clear-Content", "Out-File",
            "New-Item", "Remove-Item", "Copy-Item", "Move-Item", "Rename-Item", "Resolve-Path", "Get-Location", "Set-Location",
            "Push-Location", "Pop-Location", "Import-Csv", "Export-Csv", "Get-FileHash", "Get-Acl", "Set-Acl", "Join-Path",
            "Split-Path", "Convert-Path", "Get-PSDrive", "New-PSDrive", "Get-Volume", "Get-Disk", "Import-Clixml", "Export-Clixml",
            "Expand-Archive", "Compress-Archive", "Tee-Object", "Get-ItemProperty", "Set-ItemProperty", "New-ItemProperty",
            "Remove-ItemProperty", "Get-ItemPropertyValue", "Invoke-Item", "Get-PSProvider", "Unblock-File", "Start-Transcript",
            "Stop-Transcript", "Import-PowerShellDataFile", "Select-String");
        Add("services", "Get-Service", "Start-Service", "Stop-Service", "Restart-Service", "Set-Service", "New-Service",
            "Suspend-Service", "Resume-Service", "Remove-Service");
        Add("processes", "Get-Process", "Stop-Process", "Start-Process", "Wait-Process", "Debug-Process", "Get-Counter");
        Add("time", "Get-Date", "Set-Date", "Get-TimeZone", "Measure-Command", "Get-Uptime", "New-TimeSpan");
        Add("random", "Get-Random", "New-Guid");
        Add("user-input", "Read-Host", "Get-Credential", "Show-Command", "pause", "Out-GridView");
        Add("network", "Invoke-WebRequest", "Invoke-RestMethod", "Test-Connection", "Test-NetConnection", "Resolve-DnsName",
            "Get-NetIPAddress", "Get-NetAdapter", "Get-NetIPConfiguration", "Send-MailMessage", "New-PSSession", "Invoke-Command",
            "Enter-PSSession", "Start-BitsTransfer", "ping", "ipconfig", "nslookup", "tracert", "netstat");
        Add("system-info", "Get-CimInstance", "Get-WmiObject", "Get-ComputerInfo", "Get-HotFix", "Get-EventLog", "Get-WinEvent",
            "Get-LocalUser", "Get-LocalGroup", "Get-LocalGroupMember", "Get-ADUser", "Get-ADComputer", "Get-ADGroup", "Get-Printer",
            "Get-ScheduledTask", "Get-NetFirewallRule", "Get-Module", "Get-Command", "Get-Help", "Get-Host", "Get-Culture",
            "Get-UICulture", "Get-ExecutionPolicy", "Set-ExecutionPolicy", "Import-Module", "Get-Alias", "Get-History",
            "Get-PSSnapin", "Get-Job", "Receive-Job", "Get-WindowsFeature", "Get-AppxPackage", "Get-Package",
            "Get-InstalledModule", "Install-Module", "whoami", "hostname", "systeminfo", "Restart-Computer", "Stop-Computer",
            "Get-PhysicalDisk", "Get-SmbShare", "Get-WindowsUpdateLog");
        Add("formatting", "Format-Table", "Format-List", "Format-Wide", "Format-Custom", "Get-Member", "Group-Object",
            "Out-String", "ConvertTo-Html", "ConvertTo-Json", "ConvertTo-Csv", "ConvertTo-Xml", "Compare-Object", "Out-Printer");
        return d;
    }

    private static readonly HashSet<string> UnsupportedBuiltins = new(StringComparer.OrdinalIgnoreCase)
    {
        "Set-Alias", "New-Alias", "Set-Variable", "New-Variable", "Remove-Variable", "Clear-Variable", "Get-Variable",
        "Add-Member", "Start-Job", "Wait-Job", "Remove-Job", "Stop-Job", "ConvertFrom-Json", "ConvertFrom-Csv",
        "ConvertFrom-StringData", "Get-Unique", "Join-String", "Update-TypeData", "Set-PSDebug", "Trace-Command",
        "Register-ObjectEvent", "Register-EngineEvent", "Wait-Event", "Export-ModuleMember", "Set-PSBreakpoint",
        "Select-Xml", "Invoke-History", "Format-Hex", "New-Module", "Get-TypeData",
    };

    private bool UsesRegistryPath(CommandAst cmd)
    {
        static bool IsReg(string t) => Regex.IsMatch(t, @"^\s*(HKLM|HKCU|HKCR|HKU|HKCC):", RegexOptions.IgnoreCase) || t.TrimStart().StartsWith("Registry::", StringComparison.OrdinalIgnoreCase);
        foreach (var e in cmd.CommandElements.Skip(1))
        {
            if (e is CommandParameterAst cp)
            {
                if (cp.Argument == null) continue;
            }
            if (IsReg(e.Extent.Text.Trim('"', '\''))) return true;
            try
            {
                var arg = e is CommandParameterAst cpa ? cpa.Argument : e;
                if (arg == null) continue;
                var v = EvalArgument(arg);
                foreach (var x in Enumerate(v, e))
                    if (x is string s && IsReg(s)) return true;
            }
            catch (PredictionStop) { }
        }
        return false;
    }

    private static readonly HashSet<string> CommonSwitches = new(StringComparer.OrdinalIgnoreCase) { "Verbose", "Debug", "WhatIf", "Confirm" };
    private static readonly HashSet<string> CommonValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "ErrorAction", "WarningAction", "InformationAction", "ProgressAction", "ErrorVariable", "WarningVariable",
        "InformationVariable", "OutVariable", "OutBuffer", "PipelineVariable",
    };

    private sealed class Bound
    {
        public Dictionary<string, object?> Named { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<object?> Positional { get; } = new();
        public bool Has(string n) => Named.ContainsKey(n);
        public object? Get(string n) => Named.TryGetValue(n, out var v) ? v : null;
        public bool Switch(string n) => Named.TryGetValue(n, out var v) && v is bool b && b;
    }

    /// <summary>Binds the arguments of a built-in command (named parameters, switches, positional values).</summary>
    private Bound BindBuiltin(CommandAst cmd, string name, string[] valueParams, string[] switchParams)
    {
        var b = new Bound();
        var els = cmd.CommandElements;
        for (int i = 1; i < els.Count; i++)
        {
            if (els[i] is CommandParameterAst cp)
            {
                var pn = ResolveParamName(cp.ParameterName, valueParams.Concat(CommonValues), switchParams.Concat(CommonSwitches), out bool isSwitch);
                if (pn == null) throw RuntimeError(cp, "noparam", name, cp.ParameterName);
                if (pn is "OutVariable" or "ErrorVariable" or "WarningVariable" or "InformationVariable" or "PipelineVariable") throw Unsupported(cp);
                if (isSwitch)
                {
                    b.Named[pn] = cp.Argument == null || IsTrue(Eval(cp.Argument));
                }
                else
                {
                    if (cp.Argument != null) b.Named[pn] = Eval(cp.Argument);
                    else if (i + 1 < els.Count && els[i + 1] is not CommandParameterAst) b.Named[pn] = EvalArgument(els[++i]);
                    else throw RuntimeError(cp, "missingarg", cp.ParameterName);
                }
            }
            else b.Positional.Add(EvalArgument(els[i]));
        }
        if (b.Get("ErrorAction") is { } ea && ToStr(ea).Equals("Stop", StringComparison.OrdinalIgnoreCase) && name is "Write-Error")
            throw Unsupported(cmd);
        return b;
    }

    private static string? ResolveParamName(string given, IEnumerable<string> values, IEnumerable<string> switches, out bool isSwitch)
    {
        var all = values.Select(v => (v, false)).Concat(switches.Select(s => (s, true))).ToList();
        foreach (var (n, sw) in all)
            if (n.Equals(given, StringComparison.OrdinalIgnoreCase)) { isSwitch = sw; return n; }
        var matches = all.Where(x => x.Item1.StartsWith(given, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 1) { isSwitch = matches[0].Item2; return matches[0].Item1; }
        // well-known aliases
        if (given.Equals("ea", StringComparison.OrdinalIgnoreCase)) { isSwitch = false; return "ErrorAction"; }
        if (given.Equals("wa", StringComparison.OrdinalIgnoreCase)) { isSwitch = false; return "WarningAction"; }
        if (given.Equals("fg", StringComparison.OrdinalIgnoreCase) && values.Contains("ForegroundColor")) { isSwitch = false; return "ForegroundColor"; }
        if (given.Equals("bg", StringComparison.OrdinalIgnoreCase) && values.Contains("BackgroundColor")) { isSwitch = false; return "BackgroundColor"; }
        if (given.Equals("vb", StringComparison.OrdinalIgnoreCase)) { isSwitch = true; return "Verbose"; }
        isSwitch = false;
        return null;
    }

    /// <summary>Evaluates a command argument (command mode: barewords are strings).</summary>
    private object? EvalArgument(CommandElementAst e) => e switch
    {
        StringConstantExpressionAst sc => sc.Value,
        ExpressionAst ex => Eval(ex),
        _ => throw Unsupported(e),
    };

    private static object? PositionalValue(List<object?> pos) => pos.Count switch
    {
        0 => null,
        1 => pos[0],
        _ => pos.ToArray(),
    };

    private Stage CreateStage(CommandAst cmd, bool hasInput, Action<object?> next, object token, int index)
    {
        _line = cmd.Extent.StartLineNumber;
        if (cmd.InvocationOperator is TokenKind.Ampersand or TokenKind.Dot)
        {
            var target = Eval((ExpressionAst)cmd.CommandElements[0]);
            if (target is SbValue sb)
            {
                var c = new Callable { Name = "<scriptblock>", Body = sb.Ast, Parameters = Array.Empty<ParameterAst>() };
                return CallableStage(c, cmd, hasInput, next, newScope: cmd.InvocationOperator == TokenKind.Ampersand);
            }
            if (target is string s) return CommandByName(s, cmd, hasInput, next, token, index);
            throw Unsupported(cmd);
        }
        var name = cmd.GetCommandName();
        if (name == null) throw Unsupported(cmd);
        return CommandByName(name, cmd, hasInput, next, token, index);
    }

    private Stage CommandByName(string name, CommandAst cmd, bool hasInput, Action<object?> next, object token, int index)
    {
        if (name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) || name.Contains('\\') || name.Contains('/'))
            throw Dep(cmd, "script-file", name);

        // user-defined functions first
        for (var s = _scope; s != null; s = s.Parent)
            if (s.Functions.TryGetValue(name, out var fn))
                return CallableStage(fn, cmd, hasInput, next, newScope: true);
        if (_declaredFunctions.Contains(name))
            throw RuntimeError(cmd, "notdefined", name);

        var canon = Aliases.TryGetValue(name, out var al) ? al : name;
        if (canon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) canon = canon[..^4];

        switch (canon.ToLowerInvariant())
        {
            case "write-host": return WriteHostStage(cmd, hasInput);
            case "write-output": return WriteOutputStage(cmd, next);
            case "write-warning": return MessageStage(cmd, "Write-Warning", "warning");
            case "write-error": return MessageStage(cmd, "Write-Error", "error");
            case "write-verbose": return MessageStage(cmd, "Write-Verbose", "verbose");
            case "write-debug": return MessageStage(cmd, "Write-Debug", "debug");
            case "write-information": return MessageStage(cmd, "Write-Information", "information");
            case "write-progress":
            {
                BindBuiltin(cmd, "Write-Progress", new[] { "Activity", "Status", "Id", "PercentComplete", "SecondsRemaining", "CurrentOperation", "ParentId", "SourceId" }, new[] { "Completed" });
                AddNote(Loc.T("estimator.note.progress", cmd.Extent.StartLineNumber));
                return new Stage();
            }
            case "start-sleep":
            {
                var b = BindBuiltin(cmd, "Start-Sleep", new[] { "Seconds", "Milliseconds", "Duration" }, Array.Empty<string>());
                AddNote(Loc.T("estimator.note.sleep", cmd.Extent.StartLineNumber));
                return new Stage { Process = _ => { } };
            }
            case "clear-host":
                AddNote(Loc.T("estimator.note.clearhost", cmd.Extent.StartLineNumber));
                return new Stage();
            case "out-null":
                BindBuiltin(cmd, "Out-Null", new[] { "InputObject" }, Array.Empty<string>());
                return new Stage { Process = _ => { } };
            case "out-host":
            case "out-default":
            {
                var b = BindBuiltin(cmd, canon, new[] { "InputObject" }, new[] { "Paging", "Transcript" });
                return new Stage
                {
                    Process = item => EmitOutputValue(item),
                    End = () => { if (b.Has("InputObject")) EmitOutputValue(b.Get("InputObject")); },
                };
            }
            case "set-strictmode":
            {
                var b = BindBuiltin(cmd, "Set-StrictMode", new[] { "Version" }, new[] { "Off" });
                return new Stage { End = () => _strict = !b.Switch("Off") };
            }
            case "read-host":
            {
                var b = BindBuiltin(cmd, "Read-Host", new[] { "Prompt" }, new[] { "AsSecureString", "MaskInput" });
                var prompt = b.Has("Prompt") ? b.Get("Prompt") : PositionalValue(b.Positional);
                return new Stage
                {
                    End = () =>
                    {
                        if (prompt != null) EmitHostNoNewline(ToStr(prompt) + ": ");
                        throw Dep(cmd, "user-input", "Read-Host");
                    },
                };
            }
            case "foreach-object": return ForEachObjectStage(cmd, hasInput, next);
            case "where-object": return WhereObjectStage(cmd, hasInput, next);
            case "sort-object": return SortObjectStage(cmd, next);
            case "select-object": return SelectObjectStage(cmd, next, token, index);
            case "measure-object": return MeasureObjectStage(cmd, next);
            case "out-gridview":
            {
                bool passThru = cmd.CommandElements.OfType<CommandParameterAst>().Any(cp => "PassThru".StartsWith(cp.ParameterName, StringComparison.OrdinalIgnoreCase) && cp.ParameterName.Length >= 2);
                if (passThru) throw Dep(cmd, "user-input", "Out-GridView -PassThru");
                return new Stage { Process = _ => throw Dep(cmd, "window", "Out-GridView") };
            }
            case "invoke-expression":
            case "add-type":
            case "new-object":
            {
                var text = cmd.Extent.Text;
                if (Regex.IsMatch(text, @"\bRandom\b", RegexOptions.IgnoreCase)) throw Dep(cmd, "random", canon);
                if (Regex.IsMatch(text, @"\bNet\.", RegexOptions.IgnoreCase)) throw Dep(cmd, "network", canon);
                if (Regex.IsMatch(text, @"-ComObject", RegexOptions.IgnoreCase)) throw Dep(cmd, "system-info", canon);
                throw Unsupported(cmd);
            }
        }

        if (UnsupportedBuiltins.Contains(canon)) throw Dep(cmd, "unsupported", canon);

        if (ExternalKinds.TryGetValue(canon, out var kind))
        {
            // a registry path makes a file command a registry access
            if (kind == "files" && UsesRegistryPath(cmd)) throw Dep(cmd, "registry", canon);
            if (kind == "formatting")
                return new Stage
                {
                    Process = _ => throw Dep(cmd, "formatting", canon),
                    End = () => { if (!hasInput && cmd.CommandElements.Count > 1) throw Dep(cmd, "formatting", canon); },
                };
            throw Dep(cmd, kind, canon);
        }
        throw Dep(cmd, "unknown-command", canon);
    }

    private Stage WriteHostStage(CommandAst cmd, bool hasInput)
    {
        var b = BindBuiltin(cmd, "Write-Host", new[] { "Object", "Separator", "ForegroundColor", "BackgroundColor" }, new[] { "NoNewline" });
        bool noNewline = b.Switch("NoNewline");
        string sep = b.Has("Separator") ? ToStr(b.Get("Separator")) : " ";
        bool hasObject = b.Has("Object") || b.Positional.Count > 0;
        object? obj = b.Has("Object") ? b.Get("Object") : PositionalValue(b.Positional);
        void Print(object? o)
        {
            var text = HostString(o, sep, cmd);
            if (noNewline) EmitHostNoNewline(text);
            else EmitLine("host", text);
        }
        var stage = new Stage();
        stage.Process = item => Print(hasObject ? obj : item);
        stage.End = () => { if (!stage.GotInput) Print(hasObject ? obj : null); };
        return stage;
    }

    private string HostString(object? o, string sep, Ast at)
    {
        switch (o)
        {
            case null: return "";
            case string s: return s;
            case UnorderedKeys uk: throw HashOrder(uk.At);
            case IDictionary or EstObject: throw Dep(at, "objectoutput", TypeDisplayName(o));
            case IList list:
            {
                var parts = new List<string>();
                foreach (var e in list) if (e != null) parts.Add(HostString(e, sep, at));
                return string.Join(sep, parts);
            }
            default:
                return FormatCulture(o);
        }
    }

    private Stage WriteOutputStage(CommandAst cmd, Action<object?> next)
    {
        var b = BindBuiltin(cmd, "Write-Output", new[] { "InputObject" }, new[] { "NoEnumerate" });
        bool noEnum = b.Switch("NoEnumerate");
        var stage = new Stage { Process = next };
        stage.End = () =>
        {
            if (stage.GotInput) return;
            if (b.Has("InputObject"))
            {
                var v = b.Get("InputObject");
                if (noEnum) next(v); else EmitEnumerated(v, next);
            }
            else if (b.Positional.Count == 1)
            {
                if (noEnum) next(b.Positional[0]); else EmitEnumerated(b.Positional[0], next);
            }
            else foreach (var p in b.Positional) next(p);
        };
        return stage;
    }

    private Stage MessageStage(CommandAst cmd, string name, string stream)
    {
        var valueParams = name == "Write-Error"
            ? new[] { "Message", "Category", "ErrorId", "TargetObject", "Exception", "ErrorRecord", "RecommendedAction", "CategoryActivity", "CategoryReason", "CategoryTargetName", "CategoryTargetType" }
            : name == "Write-Information" ? new[] { "MessageData", "Tags" } : new[] { "Message" };
        var b = BindBuiltin(cmd, name, valueParams, Array.Empty<string>());
        var msgParam = valueParams[0];
        if (b.Has("Exception") || b.Has("ErrorRecord")) throw Unsupported(cmd);
        object? message = b.Has(msgParam) ? b.Get(msgParam) : PositionalValue(b.Positional);
        bool hasMessage = b.Has(msgParam) || b.Positional.Count > 0;

        void Write(object? m)
        {
            var text = ToStr(m);
            switch (stream)
            {
                case "warning":
                {
                    var action = b.Get("WarningAction") ?? ReadPreference("WarningPreference");
                    if (IsSilent(action)) return;
                    if (ToStr(action).Equals("Stop", StringComparison.OrdinalIgnoreCase) || ToStr(action).Equals("Inquire", StringComparison.OrdinalIgnoreCase)) throw Unsupported(cmd);
                    EmitLine("warning", Loc.T("estimator.prefix.warning") + text);
                    return;
                }
                case "error":
                {
                    var action = b.Get("ErrorAction") ?? ReadPreference("ErrorActionPreference");
                    if (IsSilent(action)) return;
                    if (!ToStr(action).Equals("Continue", StringComparison.OrdinalIgnoreCase)) throw Unsupported(cmd);
                    EmitLine("error", text);
                    AddNote(Loc.T("estimator.note.writeerror", cmd.Extent.StartLineNumber));
                    return;
                }
                case "verbose":
                case "debug":
                {
                    bool on = b.Switch(stream == "verbose" ? "Verbose" : "Debug")
                              || ToStr(ReadPreference(stream == "verbose" ? "VerbosePreference" : "DebugPreference")).Equals("Continue", StringComparison.OrdinalIgnoreCase);
                    if (on)
                    {
                        EmitLine("verbose", Loc.T(stream == "verbose" ? "estimator.prefix.verbose" : "estimator.prefix.debug") + text);
                        return;
                    }
                    AddNote(Loc.T(stream == "verbose" ? "estimator.note.verbose" : "estimator.note.debug", cmd.Extent.StartLineNumber));
                    return;
                }
                default: // information
                {
                    var action = b.Get("InformationAction") ?? ReadPreference("InformationPreference");
                    if (ToStr(action).Equals("Continue", StringComparison.OrdinalIgnoreCase)) { EmitLine("host", text); return; }
                    AddNote(Loc.T("estimator.note.information", cmd.Extent.StartLineNumber));
                    return;
                }
            }
        }

        var stage = new Stage();
        stage.Process = item => Write(hasMessage ? message : item);
        stage.End = () => { if (!stage.GotInput) Write(message); };
        return stage;
    }

    private static bool IsSilent(object? action)
    {
        var s = action?.ToString() ?? "";
        return s.Equals("SilentlyContinue", StringComparison.OrdinalIgnoreCase) || s.Equals("Ignore", StringComparison.OrdinalIgnoreCase);
    }

    private object? ReadPreference(string name)
    {
        var slot = FindSlot(name, null);
        if (slot != null) return slot.Value is LazyDefault or UnknownValue ? null : slot.Value;
        return PreferenceDefaults.TryGetValue(name, out var v) ? v : null;
    }

    private Stage ForEachObjectStage(CommandAst cmd, bool hasInput, Action<object?> next)
    {
        var b = BindBuiltin(cmd, "ForEach-Object", new[] { "Process", "Begin", "End", "MemberName", "ArgumentList", "RemainingScripts", "InputObject", "Parallel", "ThrottleLimit" }, new[] { "AsJob" });
        if (b.Has("Parallel")) throw Dep(cmd, "ps7-only", "ForEach-Object -Parallel");
        if (b.Has("InputObject") || b.Has("ArgumentList") || b.Has("RemainingScripts")) throw Unsupported(cmd);
        SbValue? begin = b.Get("Begin") as SbValue, process = b.Get("Process") as SbValue, end = b.Get("End") as SbValue;
        string? member = b.Has("MemberName") ? ToStr(b.Get("MemberName")) : null;
        var sbs = b.Positional.OfType<SbValue>().ToList();
        if (b.Positional.Count != sbs.Count)
        {
            if (b.Positional.Count == 1 && b.Positional[0] is string m && member == null) member = m;
            else throw Unsupported(cmd);
        }
        if (sbs.Count == 1 && process == null) process = sbs[0];
        else if (sbs.Count == 2) { begin ??= sbs[0]; process = sbs[1]; }
        else if (sbs.Count == 3) { begin ??= sbs[0]; process = sbs[1]; end ??= sbs[2]; }
        else if (sbs.Count > 3) throw Unsupported(cmd);
        if (process == null && member == null && begin == null && end == null) throw RuntimeError(cmd, "missingarg", "Process");

        void RunInline(SbValue sb, object? item, bool setItem)
        {
            object? saved = FindSlot("_", null)?.Value;
            if (setItem) SetLocal("_", item);
            try
            {
                var f = ExecInline(sb.Ast, next);
                if (f.Kind is FlowKind.Break or FlowKind.Continue) throw Dep(cmd, "unsupported", Loc.T("estimator.err.breakinpipeline"));
            }
            finally { if (setItem) SetLocal("_", saved); }
        }

        var stage = new Stage();
        stage.Begin = () => { if (begin != null) RunInline(begin, null, false); };
        stage.Process = item =>
        {
            Step();
            if (process != null) RunInline(process, item, true);
            else if (member != null) EmitEnumerated(GetMember(item, member, cmd), next);
        };
        stage.End = () =>
        {
            if (!hasInput && !stage.GotInput) stage.Process!(null);
            if (end != null) RunInline(end, null, false);
        };
        return stage;
    }

    private Stage WhereObjectStage(CommandAst cmd, bool hasInput, Action<object?> next)
    {
        var b = BindBuiltin(cmd, "Where-Object", new[] { "FilterScript", "InputObject" }, Array.Empty<string>());
        var filter = b.Get("FilterScript") as SbValue ?? (b.Positional.Count == 1 ? b.Positional[0] as SbValue : null);
        if (filter == null || b.Positional.Count > 1 || b.Has("InputObject")) throw Unsupported(cmd);
        var stage = new Stage();
        stage.Process = item =>
        {
            Step();
            object? saved = FindSlot("_", null)?.Value;
            SetLocal("_", item);
            List<object?> result;
            try
            {
                result = new List<object?>();
                var f = ExecInline(filter.Ast, result.Add);
                if (f.Kind is FlowKind.Break or FlowKind.Continue) throw Dep(cmd, "unsupported", Loc.T("estimator.err.breakinpipeline"));
            }
            finally { SetLocal("_", saved); }
            if (IsTrue(Unwrap(result))) next(item);
        };
        stage.End = () => { if (!hasInput && !stage.GotInput) stage.Process!(null); };
        return stage;
    }

    private Stage SortObjectStage(CommandAst cmd, Action<object?> next)
    {
        var b = BindBuiltin(cmd, "Sort-Object", new[] { "Property", "Culture", "InputObject", "Top", "Bottom" }, new[] { "Descending", "Unique", "CaseSensitive", "Stable" });
        if (b.Has("Property") || b.Positional.Count > 0 || b.Has("Culture") || b.Has("InputObject")) throw Unsupported(cmd);
        if (b.Has("Top") || b.Has("Bottom")) throw Dep(cmd, "ps7-only", "Sort-Object -Top/-Bottom");
        bool desc = b.Switch("Descending"), unique = b.Switch("Unique"), cs = b.Switch("CaseSensitive");
        var buffer = new List<object?>();
        return new Stage
        {
            Process = item =>
            {
                if (item == null || item is IDictionary or EstObject or IList) throw Unsupported(cmd);
                buffer.Add(item);
            },
            End = () =>
            {
                List<object?> sorted;
                try
                {
                    var cmp = Comparer<object?>.Create((x, y) => LanguagePrimitives.Compare(x, y, !cs, Inv));
                    sorted = desc ? buffer.OrderByDescending(x => x, cmp).ToList() : buffer.OrderBy(x => x, cmp).ToList();
                }
                catch (Exception ex) when (ex is not PredictionStop)
                {
                    throw Unsupported(cmd);
                }
                if (unique)
                {
                    var u = new List<object?>();
                    foreach (var x in sorted)
                        if (u.Count == 0 || !LanguagePrimitives.Equals(u[^1], x, !cs, Inv)) u.Add(x);
                    sorted = u;
                }
                foreach (var x in sorted) next(x);
            },
        };
    }

    private Stage SelectObjectStage(CommandAst cmd, Action<object?> next, object token, int index)
    {
        var b = BindBuiltin(cmd, "Select-Object", new[] { "Property", "ExpandProperty", "ExcludeProperty", "First", "Last", "Skip", "SkipLast", "Index", "InputObject", "SkipIndex" }, new[] { "Unique", "Wait", "CaseInsensitive" });
        if (b.Has("Property") || b.Has("ExpandProperty") || b.Has("ExcludeProperty") || b.Positional.Count > 0 || b.Has("InputObject") || b.Has("SkipIndex") || b.Switch("CaseInsensitive"))
            throw Unsupported(cmd);
        int? first = b.Has("First") ? ToInt(b.Get("First"), cmd) : null;
        int? last = b.Has("Last") ? ToInt(b.Get("Last"), cmd) : null;
        int skip = b.Has("Skip") ? ToInt(b.Get("Skip"), cmd) : 0;
        int? skipLast = b.Has("SkipLast") ? ToInt(b.Get("SkipLast"), cmd) : null;
        bool unique = b.Switch("Unique");
        List<int>? idx = null;
        if (b.Has("Index"))
        {
            idx = new List<int>();
            foreach (var x in Enumerate(b.Get("Index"), cmd)) idx.Add(ToInt(x, cmd));
        }
        bool streaming = last == null && skipLast == null && !unique && idx == null;
        if (streaming)
        {
            int seen = 0, emitted = 0;
            return new Stage
            {
                Process = item =>
                {
                    if (first == 0) throw new StopUpstreamSignal(token, index);
                    if (seen++ < skip) return;
                    next(item);
                    emitted++;
                    if (first != null && emitted >= first) throw new StopUpstreamSignal(token, index);
                },
            };
        }
        var buffer = new List<object?>();
        return new Stage
        {
            Process = item => buffer.Add(item),
            End = () =>
            {
                IEnumerable<object?> r = buffer;
                if (idx != null) r = idx.Where(i => i >= 0 && i < buffer.Count).Distinct().OrderBy(i => i).Select(i => buffer[i]).ToList();
                if (unique)
                {
                    var u = new List<object?>();
                    foreach (var x in r) if (!u.Any(y => Equals(y, x))) u.Add(x);
                    r = u;
                }
                var list = r.ToList();
                if (skipLast != null) list = list.Take(Math.Max(0, list.Count - skipLast.Value)).ToList();
                if (skip > 0) list = list.Skip(skip).ToList();
                if (first != null && last != null)
                {
                    var head = list.Take(first.Value).ToList();
                    var tail = list.Skip(Math.Max(first.Value, list.Count - last.Value)).ToList();
                    list = head.Concat(tail).ToList();
                }
                else if (first != null) list = list.Take(first.Value).ToList();
                else if (last != null) list = list.Skip(Math.Max(0, list.Count - last.Value)).ToList();
                foreach (var x in list) next(x);
            },
        };
    }

    private Stage MeasureObjectStage(CommandAst cmd, Action<object?> next)
    {
        var b = BindBuiltin(cmd, "Measure-Object", new[] { "Property", "InputObject" }, new[] { "Sum", "Average", "Maximum", "Minimum", "Line", "Word", "Character", "IgnoreWhiteSpace", "AllStats", "StandardDeviation" });
        if (b.Has("Property") || b.Positional.Count > 0 || b.Has("InputObject") || b.Switch("Line") || b.Switch("Word") || b.Switch("Character") || b.Switch("AllStats") || b.Switch("StandardDeviation"))
            throw Unsupported(cmd);
        var items = new List<object?>();
        return new Stage
        {
            Process = item => { if (item != null) items.Add(item); },
            End = () =>
            {
                bool sum = b.Switch("Sum"), avg = b.Switch("Average"), max = b.Switch("Maximum"), min = b.Switch("Minimum");
                var nums = new List<double>();
                if (sum || avg || max || min)
                {
                    foreach (var x in items)
                    {
                        if (!TryToDouble(x, out var d)) throw RuntimeError(cmd, "measure", ToStr(x));
                        nums.Add(d);
                    }
                }
                var o = new EstObject { TypeName = "GenericMeasureInfo" };
                o.Props.Add(new("Count", items.Count));
                o.Props.Add(new("Average", avg && nums.Count > 0 ? nums.Average() : null));
                o.Props.Add(new("Sum", sum ? nums.Sum() : null));
                o.Props.Add(new("Maximum", max && nums.Count > 0 ? nums.Max() : null));
                o.Props.Add(new("Minimum", min && nums.Count > 0 ? nums.Min() : null));
                o.Props.Add(new("Property", null));
                next(o);
            },
        };
    }

    // ------------------------------------------------------------------ user functions

    private Stage CallableStage(Callable fn, CommandAst cmd, bool hasInput, Action<object?> next, bool newScope)
    {
        var (positional, named) = EvalCallArguments(cmd);
        Scope? scope = null;
        Scope? saved = null;
        var input = new List<object?>();
        ParameterAst? pipelineParam = null;

        void Enter()
        {
            if (++_callDepth > 100) throw Dep(cmd, "unsupported", Loc.T("estimator.err.recursion"));
            saved = _scope;
            if (newScope)
            {
                scope = new Scope(_scope);
                _scope = scope;
                pipelineParam = BindCallable(fn, cmd, positional, named, hasInput);
            }
            else
            {
                if (fn.Body.ParamBlock != null || positional.Count > 0 || named.Count > 0) throw Unsupported(cmd);
                scope = _scope;
            }
        }
        void Leave()
        {
            _callDepth--;
            if (saved != null) _scope = saved;
        }
        Flow Block(NamedBlockAst? block, Action<object?> sink)
        {
            if (block == null) return Flow.Normal;
            if (block.Traps != null && block.Traps.Count > 0) throw Unsupported(block.Traps[0]);
            var f = ExecBlock(block.Statements, sink);
            if (f.Kind is FlowKind.Break or FlowKind.Continue) throw Dep(cmd, "unsupported", Loc.T("estimator.err.breakinfunction"));
            return f;
        }

        var stage = new Stage();
        if (!hasInput)
        {
            stage.End = () =>
            {
                Enter();
                try { RunCallableBlocksInScope(fn, Block, next); }
                finally { Leave(); }
            };
            return stage;
        }

        if (!fn.HasProcess)
        {
            // no process block: the function runs once at the end and sees the input as $input
            stage.Process = item => input.Add(item);
            stage.End = () =>
            {
                Enter();
                try
                {
                    SetLocal("input", input.ToArray());
                    RunCallableBlocksInScope(fn, Block, next);
                }
                finally { Leave(); }
            };
            return stage;
        }

        stage.Begin = () =>
        {
            Enter();
            try { Block(fn.Body.BeginBlock, next); }
            finally { _scope = saved!; }
        };
        stage.Process = item =>
        {
            Step();
            var outer = _scope;
            _scope = scope!;
            try
            {
                SetLocal("_", item);
                if (pipelineParam != null)
                {
                    var t = ParamType(pipelineParam);
                    SetLocal(pipelineParam.Name.VariablePath.UserPath, t != null && t.Kind == "" ? ConvertTo(item, t, pipelineParam) : item, t?.Kind == "" ? t : null);
                }
                Block(fn.IsFilter ? FilterBlock(fn.Body) : fn.Body.ProcessBlock, next);
            }
            finally { _scope = outer; }
        };
        stage.End = () =>
        {
            var outer = _scope;
            _scope = scope!;
            try
            {
                if (!fn.IsFilter) Block(fn.Body.EndBlock, next);
            }
            finally
            {
                _scope = outer;
                _callDepth--;
            }
        };
        return stage;
    }

    private void RunCallableBlocksInScope(Callable fn, Func<NamedBlockAst?, Action<object?>, Flow> block, Action<object?> next)
    {
        var body = fn.Body;
        if (body.DynamicParamBlock != null) throw Unsupported(body.DynamicParamBlock);
        if (fn.IsFilter)
        {
            SetLocal("_", null);
            block(FilterBlock(body), next);
            return;
        }
        block(body.BeginBlock, next);
        if (body.ProcessBlock != null)
        {
            SetLocal("_", null);
            block(body.ProcessBlock, next);
        }
        block(body.EndBlock, next);
    }

    private static NamedBlockAst? FilterBlock(ScriptBlockAst body) => body.ProcessBlock ?? body.EndBlock;

    /// <summary>Runs the script itself (begin/process/end blocks) in the current (script) scope.</summary>
    private Flow RunCallableBlocks(Callable fn, Scope? scope, bool newScope, Action<object?> sink)
    {
        var body = fn.Body;
        if (body.DynamicParamBlock != null) throw Unsupported(body.DynamicParamBlock);
        foreach (var blk in new[] { body.BeginBlock, body.ProcessBlock, body.EndBlock })
        {
            if (blk == null) continue;
            if (blk.Traps != null && blk.Traps.Count > 0) throw Unsupported(blk.Traps[0]);
            var f = ExecBlock(blk.Statements, sink);
            if (f.Kind != FlowKind.Normal) return f;
        }
        return Flow.Normal;
    }

    /// <summary>Executes a script block (ForEach-Object, Where-Object, switch condition) in the current scope.</summary>
    private Flow ExecInline(ScriptBlockAst sb, Action<object?> sink)
    {
        if (sb.ParamBlock != null && sb.ParamBlock.Parameters.Count > 0) throw Unsupported(sb.ParamBlock);
        foreach (var blk in new[] { sb.BeginBlock, sb.ProcessBlock, sb.EndBlock })
        {
            if (blk == null) continue;
            if (blk.Traps != null && blk.Traps.Count > 0) throw Unsupported(blk.Traps[0]);
            var f = ExecBlock(blk.Statements, sink);
            if (f.Kind == FlowKind.Return) return Flow.Normal; // return leaves only the script block
            if (f.Kind != FlowKind.Normal) return f;
        }
        return Flow.Normal;
    }

    private List<object?> CaptureInline(ScriptBlockAst sb)
    {
        var list = new List<object?>();
        var f = ExecInline(sb, list.Add);
        if (f.Kind != FlowKind.Normal) throw Unsupported(sb);
        return list;
    }

    private (List<(object? value, Ast at)> positional, List<(string name, object? value, bool hasValue, Ast at)> named) EvalCallArguments(CommandAst cmd)
    {
        var positional = new List<(object?, Ast)>();
        var named = new List<(string, object?, bool, Ast)>();
        var els = cmd.CommandElements;
        for (int i = 1; i < els.Count; i++)
        {
            var e = els[i];
            if (e is CommandParameterAst cp)
            {
                if (cp.Argument != null) named.Add((cp.ParameterName, Eval(cp.Argument), true, cp));
                else if (i + 1 < els.Count && els[i + 1] is not CommandParameterAst)
                {
                    // whether the next element is the value depends on the parameter being a switch; decided during binding
                    named.Add((cp.ParameterName, null, false, cp));
                }
                else named.Add((cp.ParameterName, null, false, cp));
            }
            else if (e is VariableExpressionAst { Splatted: true }) throw Unsupported(e);
            else positional.Add((EvalArgument(e), e));
        }
        return (positional, named);
    }

    /// <summary>Binds arguments to the parameters of a user function (in the new, current scope).</summary>
    private ParameterAst? BindCallable(Callable fn, CommandAst cmd, List<(object? value, Ast at)> positionalIn,
        List<(string name, object? value, bool hasValue, Ast at)> namedIn, bool hasInput)
    {
        var parameters = fn.Body.ParamBlock?.Parameters ?? (IReadOnlyList<ParameterAst>)fn.Parameters;
        var bound = new Hashtable(StringComparer.OrdinalIgnoreCase);
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var types = parameters.ToDictionary(p => p.Name.VariablePath.UserPath, p => ParamType(p), StringComparer.OrdinalIgnoreCase);
        var names = parameters.Select(p => p.Name.VariablePath.UserPath).ToList();

        // Re-walk the command elements so that "-Name value" pairs bind correctly (switch parameters take no value).
        var positional = new List<object?>();
        var els = cmd.CommandElements;
        int posIndex = 0;
        var posValues = positionalIn.Select(p => p.value).ToList();
        int namedIndex = 0;
        for (int i = 1; i < els.Count; i++)
        {
            if (els[i] is CommandParameterAst cp)
            {
                var entry = namedIn[namedIndex++];
                var match = names.FirstOrDefault(n => n.Equals(cp.ParameterName, StringComparison.OrdinalIgnoreCase))
                            ?? (names.Count(n => n.StartsWith(cp.ParameterName, StringComparison.OrdinalIgnoreCase)) == 1
                                ? names.First(n => n.StartsWith(cp.ParameterName, StringComparison.OrdinalIgnoreCase)) : null);
                if (match == null)
                {
                    if (CommonSwitches.Contains(cp.ParameterName) && fn.Body.ParamBlock?.Attributes.Any(a => a.TypeName.Name.Equals("CmdletBinding", StringComparison.OrdinalIgnoreCase)) == true)
                        continue;
                    throw RuntimeError(cp, "noparam", fn.Name, cp.ParameterName);
                }
                bool isSwitch = types[match]?.Kind == "switch";
                if (isSwitch)
                {
                    values[match] = entry.hasValue ? IsTrue(entry.value) : true;
                }
                else if (entry.hasValue) values[match] = entry.value;
                else if (i + 1 < els.Count && els[i + 1] is not CommandParameterAst)
                {
                    i++;
                    values[match] = posValues[posIndex++];
                }
                else throw RuntimeError(cp, "missingarg", cp.ParameterName);
            }
            else positional.Add(posValues[posIndex++]);
        }

        // positional binding: non-switch parameters without a value, in declaration order (or Position=)
        var ordered = parameters
            .Select((p, i) => (p, pos: PositionOf(p) ?? 1000 + i))
            .Where(x => types[x.p.Name.VariablePath.UserPath]?.Kind != "switch")
            .OrderBy(x => x.pos)
            .Select(x => x.p.Name.VariablePath.UserPath)
            .ToList();
        var extra = new List<object?>();
        int pi = 0;
        foreach (var v in positional)
        {
            while (pi < ordered.Count && values.ContainsKey(ordered[pi])) pi++;
            if (pi < ordered.Count) values[ordered[pi++]] = v;
            else extra.Add(v);
        }
        if (extra.Count > 0 && fn.Body.ParamBlock?.Attributes.Any(a => a.TypeName.Name.Equals("CmdletBinding", StringComparison.OrdinalIgnoreCase)) == true)
            throw RuntimeError(cmd, "toomanyargs", fn.Name);

        SetLocal("args", extra.ToArray());
        SetLocal("PSBoundParameters", bound);
        ParameterAst? pipelineParam = null;
        foreach (var p in parameters)
        {
            var name = p.Name.VariablePath.UserPath;
            var t = types[name];
            var constraint = t != null && t.Kind == "" ? t : null;
            if (values.TryGetValue(name, out var val))
            {
                if (constraint != null) val = ConvertTo(val, constraint, p);
                Validate(p, val, cmd);
                SetLocal(name, val, constraint);
                bound[name] = val;
            }
            else if (p.DefaultValue != null)
            {
                var val2 = Eval(p.DefaultValue);
                if (constraint != null) val2 = ConvertTo(val2, constraint, p);
                SetLocal(name, val2, constraint);
            }
            else if (t?.Kind == "switch") SetLocal(name, false);
            else if (IsMandatory(p) && !(IsValueFromPipeline(p) && hasInput))
                throw Dep(cmd, "mandatory-parameter", name);
            else SetLocal(name, null, constraint);
            if (IsValueFromPipeline(p) && !values.ContainsKey(name)) pipelineParam = p;
        }
        return pipelineParam;
    }

    private static int? PositionOf(ParameterAst p)
    {
        foreach (var attr in p.Attributes.OfType<AttributeAst>())
            if (attr.TypeName.Name.Equals("Parameter", StringComparison.OrdinalIgnoreCase))
                foreach (var na in attr.NamedArguments)
                    if (na.ArgumentName.Equals("Position", StringComparison.OrdinalIgnoreCase) && na.Argument is ConstantExpressionAst { Value: int i })
                        return i;
        return null;
    }

    // =========================================================================================
    // Expressions
    // =========================================================================================

    private object? Eval(ExpressionAst e)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (e)
        {
            case StringConstantExpressionAst sc: return sc.Value;
            case ConstantExpressionAst c: return c.Value;
            case ExpandableStringExpressionAst es: return Expand(es);
            case VariableExpressionAst v:
                if (v.Splatted) throw Unsupported(v);
                return GetVariable(v);
            case ArrayLiteralAst al:
            {
                var arr = new object?[al.Elements.Count];
                for (int i = 0; i < arr.Length; i++) arr[i] = Eval(al.Elements[i]);
                return arr;
            }
            case ArrayExpressionAst ae:
            {
                var list = CaptureBlock(ae.SubExpression);
                return list.ToArray();
            }
            case SubExpressionAst se: return Unwrap(CaptureBlock(se.SubExpression));
            case ParenExpressionAst pe:
                if (pe.Pipeline is AssignmentStatementAst pa) return ExecAssignment(pa, null);
                return EvalPipelineValue(pe.Pipeline);
            case BinaryExpressionAst be: return EvalBinary(be);
            case UnaryExpressionAst ue: return EvalUnary(ue);
            case ConvertExpressionAst cv: return EvalConvert(cv);
            case TypeExpressionAst te: return ResolveType(te.TypeName) ?? throw Unsupported(te);
            case InvokeMemberExpressionAst im: return EvalInvoke(im);
            case MemberExpressionAst me: return EvalMember(me);
            case IndexExpressionAst ix:
                if (ix.NullConditional) throw Dep(ix, "ps7-only", "?[]");
                return Index(Eval(ix.Target), Eval(ix.Index), ix);
            case HashtableAst h: return EvalHashtable(h, ordered: false);
            case ScriptBlockExpressionAst sbe: return new SbValue(sbe.ScriptBlock);
            case TernaryExpressionAst t: throw Dep(t, "ps7-only", "? :");
            case AttributedExpressionAst at: throw Unsupported(at);
            case UsingExpressionAst u: throw Unsupported(u);
            case ErrorExpressionAst err: throw Dep(err, "syntax", Snip(err.Extent.Text));
            default: throw Unsupported(e);
        }
    }

    private object EvalHashtable(HashtableAst h, bool ordered)
    {
        IDictionary d = ordered ? new OrderedDictionary(StringComparer.OrdinalIgnoreCase) : new Hashtable(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in h.KeyValuePairs)
        {
            var key = kv.Item1 is StringConstantExpressionAst sc ? sc.Value : Eval(kv.Item1);
            if (key == null) throw RuntimeError(kv.Item1, "nullkey");
            if (key is not (string or int or long or bool or char or double)) throw Unsupported(kv.Item1);
            var value = EvalStatementValue(kv.Item2);
            if (d.Contains(key)) throw RuntimeError(kv.Item1, "dupkey", ToStr(key));
            d[key] = value;
        }
        return d;
    }

    private string Expand(ExpandableStringExpressionAst es)
    {
        var text = es.Extent.Text;
        int baseOff = es.Extent.StartOffset;
        int start, end;
        bool quoted = false;
        switch (es.StringConstantType)
        {
            case StringConstantType.DoubleQuoted:
                start = 1; end = text.Length - 1; quoted = true;
                break;
            case StringConstantType.DoubleQuotedHereString:
            {
                int nl = text.IndexOf('\n');
                start = nl + 1;
                int last = text.LastIndexOf('\n');
                if (last < start) end = start;
                else end = last - 1 >= start && text[last - 1] == '\r' ? last - 1 : last;
                break;
            }
            case StringConstantType.BareWord:
                start = 0; end = text.Length;
                break;
            default:
                throw Unsupported(es);
        }
        var sb = new StringBuilder();
        int pos = start;
        foreach (var nested in es.NestedExpressions.OrderBy(n => n.Extent.StartOffset))
        {
            int ns = nested.Extent.StartOffset - baseOff, ne = nested.Extent.EndOffset - baseOff;
            if (ns < pos || ne > text.Length) throw Unsupported(es);
            AppendLiteral(sb, text, pos, ns, quoted);
            var v = Eval(nested);
            sb.Append(ToStr(v));
            pos = ne;
        }
        AppendLiteral(sb, text, pos, Math.Max(pos, end), quoted);
        return sb.ToString();
    }

    private static void AppendLiteral(StringBuilder sb, string text, int from, int to, bool quoted)
    {
        for (int i = from; i < to; i++)
        {
            char c = text[i];
            if (c == '`' && i + 1 < to)
            {
                char n = text[++i];
                switch (n)
                {
                    case '0': sb.Append('\0'); break;
                    case 'a': sb.Append('\a'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'e': sb.Append('\x1b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'v': sb.Append('\v'); break;
                    case 'u' when i + 1 < to && text[i + 1] == '{':
                    {
                        int close = text.IndexOf('}', i + 2);
                        if (close > 0 && int.TryParse(text.AsSpan(i + 2, close - i - 2), NumberStyles.HexNumber, Inv, out var cp))
                        {
                            sb.Append(char.ConvertFromUtf32(cp));
                            i = close;
                        }
                        else sb.Append('u');
                        break;
                    }
                    default: sb.Append(n); break;
                }
                continue;
            }
            if (quoted && IsDoubleQuote(c) && i + 1 < to && IsDoubleQuote(text[i + 1]))
            {
                sb.Append(c);
                i++;
                continue;
            }
            sb.Append(c);
        }
    }

    private static bool IsDoubleQuote(char c) => c is '"' or '“' or '”' or '„';

    // ------------------------------------------------------------------ conversions

    private object? EvalConvert(ConvertExpressionAst cv)
    {
        var t = ResolveType(cv.Type.TypeName) ?? throw Unsupported(cv);
        switch (t.Kind)
        {
            case "ordered":
                if (cv.Child is HashtableAst oh) return EvalHashtable(oh, ordered: true);
                throw Unsupported(cv);
            case "pscustomobject":
            {
                if (cv.Child is not HashtableAst ph) throw Unsupported(cv);
                var o = new EstObject { TypeName = "PSCustomObject" };
                foreach (var kv in ph.KeyValuePairs)
                {
                    var key = kv.Item1 is StringConstantExpressionAst sc ? sc.Value : ToStr(Eval(kv.Item1));
                    var value = EvalStatementValue(kv.Item2);
                    o.Props.Add(new(key, value));
                }
                return o;
            }
            case "void":
                Eval(cv.Child);
                return null;
        }
        var v = Eval(cv.Child);
        return ConvertTo(v, t, cv);
    }

    private static readonly Dictionary<string, Type> PrimitiveTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["int"] = typeof(int), ["int32"] = typeof(int), ["long"] = typeof(long), ["int64"] = typeof(long),
        ["double"] = typeof(double), ["decimal"] = typeof(decimal), ["single"] = typeof(float), ["float"] = typeof(float),
        ["string"] = typeof(string), ["char"] = typeof(char), ["bool"] = typeof(bool), ["boolean"] = typeof(bool),
        ["byte"] = typeof(byte), ["int16"] = typeof(short), ["short"] = typeof(short), ["uint32"] = typeof(uint),
        ["uint64"] = typeof(ulong), ["sbyte"] = typeof(sbyte), ["uint16"] = typeof(ushort),
        ["object"] = typeof(object), ["array"] = typeof(object[]), ["hashtable"] = typeof(Hashtable),
        ["collections.hashtable"] = typeof(Hashtable),
    };

    private static readonly Dictionary<string, string> SpecialTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ordered"] = "ordered", ["pscustomobject"] = "pscustomobject", ["management.automation.pscustomobject"] = "pscustomobject",
        ["void"] = "void", ["math"] = "math", ["switch"] = "switch", ["management.automation.switchparameter"] = "switch",
        ["datetime"] = "time", ["timespan"] = "time", ["diagnostics.stopwatch"] = "time", ["timezoneinfo"] = "time",
        ["environment"] = "environment", ["console"] = "console", ["random"] = "random", ["guid"] = "random",
        ["convert"] = "convert", ["regex"] = "regex", ["text.regularexpressions.regex"] = "regex",
        ["io.file"] = "files", ["io.path"] = "files", ["io.directory"] = "files", ["io.fileinfo"] = "files",
        ["io.directoryinfo"] = "files", ["io.driveinfo"] = "files", ["io.streamreader"] = "files", ["io.streamwriter"] = "files",
        ["net.dns"] = "network", ["net.webclient"] = "network", ["net.http.httpclient"] = "network", ["net.webrequest"] = "network",
        ["net.networkinformation.ping"] = "network", ["diagnostics.process"] = "processes",
        ["microsoft.win32.registry"] = "registry", ["microsoft.win32.registrykey"] = "registry",
        ["serviceprocess.servicecontroller"] = "services", ["security.principal.windowsidentity"] = "system-info",
        ["security.principal.windowsprincipal"] = "system-info", ["globalization.cultureinfo"] = "environment",
        ["cultureinfo"] = "environment", ["wmi"] = "system-info", ["wmiclass"] = "system-info", ["wmisearcher"] = "system-info",
        ["adsi"] = "system-info", ["adsisearcher"] = "system-info", ["scriptblock"] = "scriptblock",
        ["management.automation.scriptblock"] = "scriptblock", ["psobject"] = "psobject", ["ref"] = "ref", ["type"] = "type",
    };

    private static readonly Dictionary<string, string> SpecialKindToDep = new()
    {
        ["time"] = "time", ["environment"] = "environment", ["random"] = "random", ["files"] = "files", ["network"] = "network",
        ["processes"] = "processes", ["registry"] = "registry", ["services"] = "services", ["system-info"] = "system-info",
    };

    private static TypeRef? ResolveType(ITypeName tn)
    {
        if (tn is ArrayTypeName at)
        {
            var el = ResolveType(at.ElementType);
            if (el == null || el.Kind != "" || el.Clr == null) return null;
            return new TypeRef { Name = tn.Name, Clr = el.Clr.MakeArrayType() };
        }
        if (tn is GenericTypeName) return null;
        var name = tn.FullName;
        if (name.StartsWith("System.", StringComparison.OrdinalIgnoreCase)) name = name[7..];
        if (PrimitiveTypes.TryGetValue(name, out var t)) return new TypeRef { Name = tn.Name, Clr = t };
        if (SpecialTypes.TryGetValue(name, out var k)) return new TypeRef { Name = tn.Name, Kind = k };
        return null;
    }

    private object? ConvertTo(object? v, TypeRef t, Ast at)
    {
        if (SpecialKindToDep.TryGetValue(t.Kind, out var dep)) throw Dep(at, dep, "[" + t.Name + "]");
        switch (t.Kind)
        {
            case "switch": return IsTrue(v);
            case "": break;
            case "psobject": return v;
            default: throw Unsupported(at);
        }
        var clr = t.Clr!;
        if (v is UnorderedKeys uk) throw HashOrder(uk.At);
        if (clr == typeof(object)) return v;
        if (clr == typeof(object[]))
        {
            if (v == null) return null; // [array]$null stays $null
            return v is IList and not IDictionary ? ((IList)v).Cast<object?>().ToArray() : new[] { v };
        }
        if (clr == typeof(string))
        {
            if (v == null) return null;
            if (v is string s0) return s0;
            if (v is IDictionary or EstObject && v is not EstObject { TypeName: "ErrorRecord" }) throw Unsupported(at);
            return ToStr(v);
        }
        if (clr == typeof(Hashtable))
        {
            if (v is Hashtable) return v;
            throw Unsupported(at);
        }
        if (clr.IsArray)
        {
            var el = clr.GetElementType()!;
            var src = v == null ? new List<object?>() : v is IList and not IDictionary ? ((IList)v).Cast<object?>().ToList() : new List<object?> { v };
            var res = new object?[src.Count];
            for (int i = 0; i < res.Length; i++) res[i] = ConvertTo(src[i], new TypeRef { Name = el.Name, Clr = el }, at);
            return res;
        }
        if (v is IDictionary or EstObject or SbValue or TypeRef) throw RuntimeError(at, "convert", TypeDisplayName(v), t.Name);
        if (v is IList list && v is not string)
        {
            if (list.Count == 1) v = list[0];
            else if (clr == typeof(bool)) return list.Count > 0;
            else throw RuntimeError(at, "convert", ToStr(v), t.Name);
        }
        if (clr == typeof(bool)) return IsTrue(v);
        try
        {
            if (v is double d && (clr == typeof(int) || clr == typeof(long)) && (double.IsNaN(d) || double.IsInfinity(d)))
                throw RuntimeError(at, "convert", ToStr(v), t.Name);
            if (v is string str && clr != typeof(char) && IsNumericType(clr))
            {
                if (str.Trim().Length == 0) return LanguagePrimitives.ConvertTo(0, clr, Inv);
                if (!TryParseNumber(str, out var num)) throw RuntimeError(at, "convert", str, t.Name);
                return LanguagePrimitives.ConvertTo(num, clr, Inv);
            }
            return LanguagePrimitives.ConvertTo(v, clr, Inv);
        }
        catch (PredictionStop) { throw; }
        catch (Exception)
        {
            throw RuntimeError(at, "convert", ToStr(v), t.Name);
        }
    }

    private static bool IsNumericType(Type t) =>
        t == typeof(int) || t == typeof(long) || t == typeof(double) || t == typeof(decimal) || t == typeof(float) ||
        t == typeof(byte) || t == typeof(short) || t == typeof(uint) || t == typeof(ulong) || t == typeof(sbyte) || t == typeof(ushort);

    // ------------------------------------------------------------------ string conversion & formatting

    /// <summary>PowerShell's conversion to string as used in "$x" and [string] (invariant culture).</summary>
    private string ToStr(object? v)
    {
        switch (v)
        {
            case null: return "";
            case string s: return s;
            case char c: return c.ToString();
            case bool b: return b ? "True" : "False";
            case double d: return FormatDouble(d, Inv);
            case float f: return FormatDouble(f, Inv);
            case decimal m: return m.ToString(Inv);
            case IFormattable when IsNumber(v): return ((IFormattable)v).ToString(null, Inv);
            case SbValue sb:
            {
                var t = sb.Ast.Extent.Text;
                return t.Length >= 2 && t[0] == '{' && t[^1] == '}' ? t[1..^1] : t;
            }
            case TypeRef tr: return tr.Clr != null ? (tr.IsInstanceOfGetType ? tr.Clr.FullName ?? tr.Name : tr.Clr.FullName ?? tr.Name) : tr.Name;
            case EstObject { TypeName: "ErrorRecord" or "RuntimeException" } er: return er.StringValue ?? "";
            case EstObject: throw DepAt(_line, "", "unsupported", "\"$(…)\"");
            case OrderedDictionary: return "System.Collections.Specialized.OrderedDictionary";
            case Hashtable: return "System.Collections.Hashtable";
            case UnorderedKeys uk: throw HashOrder(uk.At);
            case IList list:
            {
                var ofs = FindSlot("OFS", null)?.Value;
                var sep = ofs == null ? " " : ToStr(ofs);
                var parts = new List<string>();
                foreach (var e in list) parts.Add(ToStr(e));
                return string.Join(sep, parts);
            }
            default: throw DepAt(_line, "", "unsupported", v.GetType().Name);
        }
    }

    private static string FormatDouble(double d, IFormatProvider culture)
    {
        if (double.IsNaN(d)) return "NaN";
        if (double.IsInfinity(d)) return d > 0 ? "Infinity" : "-Infinity";
        return d.ToString("G15", culture);
    }

    /// <summary>Formatting with the current culture (Out-Default, Write-Host, -f, ToString()).</summary>
    private string FormatCulture(object v)
    {
        var culture = Loc.Culture;
        switch (v)
        {
            case double d:
                if (double.IsInfinity(d)) throw DepAt(_line, "", "ps-version", d.ToString(Inv));
                if (d % 1 != 0) NoteCulture();
                return FormatDouble(d, culture);
            case float f:
                if (f % 1 != 0) NoteCulture();
                return f.ToString(culture);
            case decimal m:
                if (m % 1 != 0) NoteCulture();
                return m.ToString(culture);
            default:
                return ToStr(v);
        }
    }

    private void NoteCulture()
    {
        if (_cultureNoted) return;
        _cultureNoted = true;
        AddNote(Loc.T("estimator.note.culture"));
    }

    private static string TypeDisplayName(object? v) => v switch
    {
        null => "$null",
        Hashtable => "Hashtable",
        OrderedDictionary => "OrderedDictionary",
        EstObject o => o.TypeName,
        SbValue => "ScriptBlock",
        TypeRef => "Type",
        _ => v.GetType().Name,
    };

    // ------------------------------------------------------------------ numbers

    private static bool IsNumber(object? v) => v is int or long or double or decimal or float or byte or short or uint or ulong or sbyte or ushort;
    private static bool IsInteger(object? v) => v is int or long or byte or short or uint or ulong or sbyte or ushort;

    private static bool TryParseNumber(string s, out object num)
    {
        var t = s.Trim();
        num = 0;
        if (t.Length == 0) { num = 0; return true; }
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(t[2..], NumberStyles.HexNumber, Inv, out var hi)) { num = hi; return true; }
            if (long.TryParse(t[2..], NumberStyles.HexNumber, Inv, out var hl)) { num = hl; return true; }
            return false;
        }
        if (int.TryParse(t, NumberStyles.AllowLeadingSign, Inv, out var i)) { num = i; return true; }
        if (long.TryParse(t, NumberStyles.AllowLeadingSign, Inv, out var l)) { num = l; return true; }
        if (Regex.IsMatch(t, @"^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$") && double.TryParse(t, NumberStyles.Float, Inv, out var d)) { num = d; return true; }
        return false;
    }

    private enum NumKind { Int, Long, Double, Decimal }

    private bool TryNumeric(object? v, out object n, out NumKind kind)
    {
        kind = NumKind.Int;
        n = 0;
        switch (v)
        {
            case null: n = 0; return true;
            case int i: n = i; return true;
            case byte or short or sbyte or ushort: n = Convert.ToInt32(v, Inv); return true;
            case bool b: n = b ? 1 : 0; return true;
            case long l: n = l; kind = NumKind.Long; return true;
            case uint ui: n = (long)ui; kind = NumKind.Long; return true;
            case ulong ul: n = (decimal)ul; kind = NumKind.Decimal; return true;
            case double d: n = d; kind = NumKind.Double; return true;
            case float f: n = (double)f; kind = NumKind.Double; return true;
            case decimal m: n = m; kind = NumKind.Decimal; return true;
            case string s:
                if (!TryParseNumber(s, out var p)) return false;
                return TryNumeric(p, out n, out kind);
            default: return false;
        }
    }

    private static bool TryToDouble(object? v, out double d)
    {
        d = 0;
        switch (v)
        {
            case int or long or double or decimal or float or byte or short or uint or ulong or sbyte or ushort:
                d = Convert.ToDouble(v, Inv); return true;
            case string s when TryParseNumber(s, out var n): d = Convert.ToDouble(n, Inv); return true;
            default: return false;
        }
    }

    private int ToInt(object? v, Ast at)
    {
        if (v is int i) return i;
        if (!TryNumeric(v, out var n, out var k)) throw RuntimeError(at, "convert", ToStr(v), "int");
        try
        {
            return k switch
            {
                NumKind.Int => (int)n,
                NumKind.Long => checked((int)(long)n),
                NumKind.Double => checked((int)Math.Round((double)n, MidpointRounding.ToEven)),
                _ => checked((int)Math.Round((decimal)n, MidpointRounding.ToEven)),
            };
        }
        catch (OverflowException) { throw RuntimeError(at, "convert", ToStr(v), "int"); }
    }

    private object Arith(TokenKind op, object? l, object? r, Ast at)
    {
        if (!TryNumeric(l, out var a, out var ka) || !TryNumeric(r, out var b, out var kb))
            throw RuntimeError(at, "op", OpText(op), ToStr(l), ToStr(r));
        var kind = (NumKind)Math.Max((int)ka, (int)kb);
        if (ka == NumKind.Double || kb == NumKind.Double) kind = NumKind.Double;
        switch (kind)
        {
            case NumKind.Double:
            {
                double x = Convert.ToDouble(a, Inv), y = Convert.ToDouble(b, Inv);
                switch (op)
                {
                    case TokenKind.Plus: return x + y;
                    case TokenKind.Minus: return x - y;
                    case TokenKind.Multiply: return x * y;
                    case TokenKind.Divide: if (y == 0) throw RuntimeError(at, "divzero"); return x / y;
                    case TokenKind.Rem: if (y == 0) throw RuntimeError(at, "divzero"); return x % y;
                }
                break;
            }
            case NumKind.Decimal:
            {
                decimal x = Convert.ToDecimal(a, Inv), y = Convert.ToDecimal(b, Inv);
                try
                {
                    switch (op)
                    {
                        case TokenKind.Plus: return x + y;
                        case TokenKind.Minus: return x - y;
                        case TokenKind.Multiply: return x * y;
                        case TokenKind.Divide: if (y == 0) throw RuntimeError(at, "divzero"); return x / y;
                        case TokenKind.Rem: if (y == 0) throw RuntimeError(at, "divzero"); return x % y;
                    }
                }
                catch (OverflowException) { throw RuntimeError(at, "overflow"); }
                break;
            }
            default:
            {
                long x = Convert.ToInt64(a, Inv), y = Convert.ToInt64(b, Inv);
                bool bothInt = kind == NumKind.Int;
                long res;
                try
                {
                    switch (op)
                    {
                        case TokenKind.Plus: res = checked(x + y); break;
                        case TokenKind.Minus: res = checked(x - y); break;
                        case TokenKind.Multiply: res = checked(x * y); break;
                        case TokenKind.Divide:
                            if (y == 0) throw RuntimeError(at, "divzero");
                            if (x % y != 0) return (double)x / y;
                            res = checked(x / y);
                            break;
                        case TokenKind.Rem:
                            if (y == 0) throw RuntimeError(at, "divzero");
                            res = x % y;
                            break;
                        default: throw Unsupported(at);
                    }
                }
                catch (OverflowException)
                {
                    double dx = x, dy = y;
                    return op switch { TokenKind.Plus => dx + dy, TokenKind.Minus => dx - dy, TokenKind.Multiply => dx * dy, _ => dx / dy };
                }
                if (bothInt) return res is >= int.MinValue and <= int.MaxValue ? (int)res : (double)res;
                return res;
            }
        }
        throw Unsupported(at);
    }

    private static string OpText(TokenKind op) => op switch
    {
        TokenKind.Plus => "+", TokenKind.Minus => "-", TokenKind.Multiply => "*", TokenKind.Divide => "/", TokenKind.Rem => "%",
        _ => TokenTraits.Text(op),
    };

    // ------------------------------------------------------------------ binary operators

    private object? EvalBinary(BinaryExpressionAst be)
    {
        var op = be.Operator;
        if (op == TokenKind.And) return IsTrue(Eval(be.Left)) && IsTrue(Eval(be.Right));
        if (op == TokenKind.Or) return IsTrue(Eval(be.Left)) || IsTrue(Eval(be.Right));
        if (op == TokenKind.QuestionQuestion) throw Dep(be, "ps7-only", "??");
        var l = Eval(be.Left);
        object? r;
        if (op is TokenKind.Is or TokenKind.IsNot or TokenKind.As && be.Right is TypeExpressionAst te)
            r = ResolveType(te.TypeName) ?? throw Unsupported(te);
        else r = Eval(be.Right);
        return Binary(op, l, r, be);
    }

    private object? Binary(TokenKind op, object? l, object? r, Ast at)
    {
        if (l is UnorderedKeys ul) throw HashOrder(ul.At);
        if (r is UnorderedKeys ur) throw HashOrder(ur.At);
        switch (op)
        {
            case TokenKind.Plus: return Add(l, r, at);
            case TokenKind.Minus:
            case TokenKind.Divide:
            case TokenKind.Rem:
                if (l is not string and IList || l is IDictionary || r is not string and IList || r is IDictionary)
                    throw RuntimeError(at, "op", OpText(op), TypeDisplayName(l), TypeDisplayName(r));
                return Arith(op, l, r, at);
            case TokenKind.Multiply: return Multiply(l, r, at);
            case TokenKind.Xor: return IsTrue(l) ^ IsTrue(r);
            case TokenKind.Band:
            case TokenKind.Bor:
            case TokenKind.Bxor:
            case TokenKind.Shl:
            case TokenKind.Shr:
            {
                if (!TryNumeric(l, out var a, out var ka) || !TryNumeric(r, out var b, out var kb) || ka is NumKind.Double or NumKind.Decimal || kb is NumKind.Double or NumKind.Decimal)
                    throw Unsupported(at);
                long x = Convert.ToInt64(a, Inv), y = Convert.ToInt64(b, Inv);
                long res = op switch
                {
                    TokenKind.Band => x & y, TokenKind.Bor => x | y, TokenKind.Bxor => x ^ y,
                    TokenKind.Shl => x << (int)y, _ => x >> (int)y,
                };
                return ka == NumKind.Int && kb == NumKind.Int && res is >= int.MinValue and <= int.MaxValue ? (int)res : res;
            }
            case TokenKind.Format: return FormatOperator(l, r, at);
            case TokenKind.Join:
            {
                var sep = ToStr(r);
                return string.Join(sep, Enumerate(l, at).Select(ToStr));
            }
            case TokenKind.Isplit:
            case TokenKind.Csplit:
                return Split(l, r, op == TokenKind.Csplit, at);
            case TokenKind.Ireplace:
            case TokenKind.Creplace:
                return Replace(l, r, op == TokenKind.Creplace, at);
            case TokenKind.DotDot: return Range(l, r, at);
            case TokenKind.Is:
            case TokenKind.IsNot:
            {
                if (r is not TypeRef t) throw Unsupported(at);
                bool isType = IsOfType(l, t, at);
                return op == TokenKind.Is ? isType : !isType;
            }
            case TokenKind.As:
            {
                if (r is not TypeRef t) throw Unsupported(at);
                try { return ConvertTo(l, t, at); }
                catch (PredictionStop ps) when (ps.Dependency?.Kind == "runtime-error") { return null; }
            }
        }
        if (IsComparison(op, out var baseOp, out bool cs)) return Compare(baseOp, l, r, cs, at);
        throw Unsupported(at);
    }

    private bool IsOfType(object? v, TypeRef t, Ast at)
    {
        if (v == null) return false;
        switch (t.Kind)
        {
            case "": break;
            case "pscustomobject": return v is EstObject { TypeName: "PSCustomObject" };
            case "scriptblock": return v is SbValue;
            case "switch": return false;
            case "psobject": throw Unsupported(at);
            default:
                if (SpecialKindToDep.ContainsKey(t.Kind)) return false;
                throw Unsupported(at);
        }
        if (t.Clr == typeof(object)) return true;
        if (t.Clr == typeof(object[])) return v is Array;
        if (v is EstObject or SbValue or TypeRef) return false;
        return t.Clr!.IsInstanceOfType(v);
    }

    private object? Add(object? l, object? r, Ast at)
    {
        switch (l)
        {
            case null:
                return r is not string and IList ? ((IList)r).Cast<object?>().ToArray() : r;
            case string s:
                return s + ToStr(r);
            case char:
                throw Unsupported(at);
            case IDictionary ld:
            {
                if (r is not IDictionary rd) throw RuntimeError(at, "op", "+", TypeDisplayName(l), TypeDisplayName(r));
                IDictionary res = ld is OrderedDictionary ? new OrderedDictionary(StringComparer.OrdinalIgnoreCase) : new Hashtable(StringComparer.OrdinalIgnoreCase);
                foreach (DictionaryEntry e in ld) res[e.Key] = e.Value;
                foreach (DictionaryEntry e in rd)
                {
                    if (res.Contains(e.Key)) throw RuntimeError(at, "dupkey", ToStr(e.Key));
                    res[e.Key] = e.Value;
                }
                return res;
            }
            case IList ll:
            {
                var list = ll.Cast<object?>().ToList();
                if (r is not string and IList rl) list.AddRange(rl.Cast<object?>());
                else list.Add(r);
                return list.ToArray();
            }
        }
        if (r is not string and IList || r is IDictionary)
            throw RuntimeError(at, "op", "+", TypeDisplayName(l), TypeDisplayName(r));
        return Arith(TokenKind.Plus, l, r, at);
    }

    private object? Multiply(object? l, object? r, Ast at)
    {
        switch (l)
        {
            case string s:
            {
                int n = ToInt(r, at);
                if (n < 0) throw RuntimeError(at, "op", "*", s, ToStr(r));
                if ((long)s.Length * n > 1_000_000) throw Unsupported(at);
                return string.Concat(Enumerable.Repeat(s, n));
            }
            case IList ll and not IDictionary:
            {
                int n = ToInt(r, at);
                if (n < 0) throw RuntimeError(at, "op", "*", TypeDisplayName(l), ToStr(r));
                if ((long)ll.Count * n > 1_000_000) throw Unsupported(at);
                var res = new List<object?>();
                for (int i = 0; i < n; i++) res.AddRange(ll.Cast<object?>());
                return res.ToArray();
            }
        }
        if (l is IDictionary || r is not string and IList || r is IDictionary)
            throw RuntimeError(at, "op", "*", TypeDisplayName(l), TypeDisplayName(r));
        return Arith(TokenKind.Multiply, l, r, at);
    }

    private object? Range(object? l, object? r, Ast at)
    {
        if (l is char || r is char || l is string { Length: 1 } ls && !char.IsDigit(ls[0]))
            throw Dep(at, "ps7-only", "'a'..'z'");
        int a = ToInt(l, at), b = ToInt(r, at);
        long count = Math.Abs((long)b - a) + 1;
        if (count > 1_000_000) throw Unsupported(at);
        var res = new object?[count];
        int step = a <= b ? 1 : -1;
        for (long i = 0; i < count; i++) res[i] = (int)(a + i * step);
        return res;
    }

    private string FormatOperator(object? l, object? r, Ast at)
    {
        var fmt = ToStr(l);
        var args = r is not string and IList and not IDictionary ? ((IList)r!).Cast<object?>().ToArray() : new[] { r };
        var conv = new object?[args.Length];
        bool culture = Regex.IsMatch(fmt, @"\{\d+(,-?\d+)?:");
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a)
            {
                case null: conv[i] = null; break;
                case string or char or bool: conv[i] = a is bool b ? (b ? "True" : "False") : a; break;
                case double d: if (d % 1 != 0) culture = true; conv[i] = d; break;
                case float f: if (f % 1 != 0) culture = true; conv[i] = f; break;
                case decimal m: if (m % 1 != 0) culture = true; conv[i] = m; break;
                case int or long or byte or short or uint or ulong or sbyte or ushort: conv[i] = a; break;
                case UnorderedKeys uk: throw HashOrder(uk.At);
                case IList: conv[i] = ToStr(a); break;
                default: throw Unsupported(at);
            }
        }
        string result;
        try
        {
            // doubles without a format specifier are shown with 15 significant digits, like elsewhere in PowerShell
            for (int i = 0; i < conv.Length; i++)
                if (conv[i] is double d && !Regex.IsMatch(fmt, @"\{" + i + @"(,-?\d+)?:")) conv[i] = FormatDouble(d, Loc.Culture);
            result = string.Format(Loc.Culture, fmt, conv);
        }
        catch (FormatException) { throw RuntimeError(at, "format"); }
        if (culture) NoteCulture();
        return result;
    }

    private object Split(object? l, object? r, bool cs, Ast at)
    {
        string pattern;
        int max = 0;
        if (r is not string and IList rl)
        {
            if (rl.Count == 0 || rl.Count > 2) throw Unsupported(at);
            pattern = ToStr(rl[0]);
            if (rl.Count == 2) max = ToInt(rl[1], at);
        }
        else if (r is SbValue) throw Unsupported(at);
        else pattern = ToStr(r);
        Regex rx;
        try { rx = new Regex(pattern, cs ? RegexOptions.None : RegexOptions.IgnoreCase); }
        catch (ArgumentException) { throw RuntimeError(at, "regex", pattern); }
        var res = new List<object?>();
        foreach (var item in Enumerate(l, at))
        {
            var s = ToStr(item);
            res.AddRange(max > 0 ? rx.Split(s, max) : rx.Split(s));
        }
        return res.ToArray();
    }

    private object? Replace(object? l, object? r, bool cs, Ast at)
    {
        string pattern, replacement = "";
        if (r is not string and IList rl)
        {
            if (rl.Count == 0 || rl.Count > 2) throw Unsupported(at);
            pattern = ToStr(rl[0]);
            if (rl.Count == 2)
            {
                if (rl[1] is SbValue) throw Dep(at, "ps7-only", "-replace { }");
                replacement = ToStr(rl[1]);
            }
        }
        else pattern = ToStr(r);
        Regex rx;
        try { rx = new Regex(pattern, cs ? RegexOptions.None : RegexOptions.IgnoreCase); }
        catch (ArgumentException) { throw RuntimeError(at, "regex", pattern); }
        if (l is not string and IList ll)
            return ll.Cast<object?>().Select(x => (object?)rx.Replace(ToStr(x), replacement)).ToArray();
        return rx.Replace(ToStr(l), replacement);
    }

    private static bool IsComparison(TokenKind op, out string baseOp, out bool cs)
    {
        var name = op.ToString();
        cs = false;
        baseOp = "";
        if (name.Length < 3 || !(name[0] == 'I' || name[0] == 'C')) return false;
        var rest = name[1..].ToLowerInvariant();
        if (rest is "eq" or "ne" or "gt" or "ge" or "lt" or "le" or "like" or "notlike" or "match" or "notmatch" or "contains" or "notcontains" or "in" or "notin")
        {
            cs = name[0] == 'C';
            baseOp = rest;
            return true;
        }
        return false;
    }

    private bool PsEquals(object? a, object? b, bool ignoreCase, Ast at)
    {
        if (a is UnorderedKeys || b is UnorderedKeys) throw HashOrder(at);
        try { return LanguagePrimitives.Equals(a, b, ignoreCase, Inv); }
        catch (Exception ex) when (ex is not PredictionStop) { throw RuntimeError(at, "compare", ToStr(a), ToStr(b)); }
    }

    private int PsCompare(object? a, object? b, bool ignoreCase, Ast at)
    {
        try { return LanguagePrimitives.Compare(a, b, ignoreCase, Inv); }
        catch (Exception ex) when (ex is not PredictionStop) { throw RuntimeError(at, "compare", ToStr(a), ToStr(b)); }
    }

    private object? Compare(string op, object? l, object? r, bool cs, Ast at)
    {
        bool ic = !cs;
        switch (op)
        {
            case "contains":
            case "notcontains":
            {
                bool found = Enumerate(l, at).Any(x => PsEquals(x, r, ic, at));
                return op == "contains" ? found : !found;
            }
            case "in":
            case "notin":
            {
                bool found = Enumerate(r, at).Any(x => PsEquals(x, l, ic, at));
                return op == "in" ? found : !found;
            }
        }
        if (l is not string and IList ll and not IDictionary)
        {
            var res = new List<object?>();
            foreach (var x in ll)
                if (ScalarCompare(op, x, r, ic, at, setMatches: false)) res.Add(x);
            return res.ToArray();
        }
        return ScalarCompare(op, l, r, ic, at, setMatches: true);
    }

    private bool ScalarCompare(string op, object? l, object? r, bool ic, Ast at, bool setMatches)
    {
        switch (op)
        {
            case "eq": return PsEquals(l, r, ic, at);
            case "ne": return !PsEquals(l, r, ic, at);
            case "gt": return PsCompare(l, r, ic, at) > 0;
            case "ge": return PsCompare(l, r, ic, at) >= 0;
            case "lt": return PsCompare(l, r, ic, at) < 0;
            case "le": return PsCompare(l, r, ic, at) <= 0;
            case "like":
            case "notlike":
            {
                bool m;
                try { m = WildcardPattern.Get(ToStr(r), ic ? WildcardOptions.IgnoreCase : WildcardOptions.None).IsMatch(ToStr(l)); }
                catch (Exception ex) when (ex is not PredictionStop) { throw RuntimeError(at, "wildcard", ToStr(r)); }
                return op == "like" ? m : !m;
            }
            case "match":
            case "notmatch":
            {
                bool m = RegexMatch(ToStr(l), ToStr(r), !ic, at, setMatches);
                return op == "match" ? m : !m;
            }
        }
        throw Unsupported(at);
    }

    private bool RegexMatch(string input, string pattern, bool cs, Ast at, bool setMatches)
    {
        Match m;
        try { m = Regex.Match(input, pattern, cs ? RegexOptions.None : RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)); }
        catch (ArgumentException) { throw RuntimeError(at, "regex", pattern); }
        catch (RegexMatchTimeoutException) { throw Unsupported(at); }
        if (m.Success && setMatches)
        {
            var h = new Hashtable(StringComparer.OrdinalIgnoreCase);
            var rx = new Regex(pattern, cs ? RegexOptions.None : RegexOptions.IgnoreCase);
            foreach (var gn in rx.GetGroupNumbers())
            {
                var g = m.Groups[gn];
                if (!g.Success) continue;
                var name = rx.GroupNameFromNumber(gn);
                if (int.TryParse(name, out var num)) h[num] = g.Value;
                else h[name] = g.Value;
            }
            SetMatchesVar(h);
        }
        return m.Success;
    }

    private void SetMatchesVar(Hashtable h)
    {
        var slot = FindSlot("Matches", null);
        if (slot != null) slot.Value = h;
        else SetLocal("Matches", h);
    }

    // ------------------------------------------------------------------ unary operators

    private object? EvalUnary(UnaryExpressionAst ue)
    {
        switch (ue.TokenKind)
        {
            case TokenKind.Not:
            case TokenKind.Exclaim:
                return !IsTrue(Eval(ue.Child));
            case TokenKind.Minus:
            {
                var v = Eval(ue.Child);
                return Arith(TokenKind.Minus, 0, v, ue);
            }
            case TokenKind.Plus:
            {
                var v = Eval(ue.Child);
                return Arith(TokenKind.Plus, 0, v, ue);
            }
            case TokenKind.Comma: return new[] { Eval(ue.Child) };
            case TokenKind.Join: return string.Concat(Enumerate(Eval(ue.Child), ue).Select(ToStr));
            case TokenKind.Isplit:
            case TokenKind.Csplit:
            {
                var res = new List<object?>();
                foreach (var x in Enumerate(Eval(ue.Child), ue))
                    res.AddRange(ToStr(x).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                return res.ToArray();
            }
            case TokenKind.Bnot:
            {
                var v = Eval(ue.Child);
                if (!TryNumeric(v, out var n, out var k) || k is NumKind.Double or NumKind.Decimal) throw Unsupported(ue);
                return k == NumKind.Int ? ~(int)n : ~(long)n;
            }
            case TokenKind.PlusPlus:
            case TokenKind.MinusMinus:
            case TokenKind.PostfixPlusPlus:
            case TokenKind.PostfixMinusMinus:
            {
                var old = Eval(ue.Child);
                bool plus = ue.TokenKind is TokenKind.PlusPlus or TokenKind.PostfixPlusPlus;
                var nv = Arith(plus ? TokenKind.Plus : TokenKind.Minus, old, 1, ue);
                Assign(ue.Child, nv, ue);
                bool postfix = ue.TokenKind is TokenKind.PostfixPlusPlus or TokenKind.PostfixMinusMinus;
                return postfix ? old : nv;
            }
        }
        throw Unsupported(ue);
    }

    // ------------------------------------------------------------------ enumeration

    /// <summary>Marker for the keys/values of a plain hashtable: their order is not defined.</summary>
    private sealed class UnorderedKeys
    {
        public Ast At { get; init; } = null!;
        public int Count { get; init; }
        public object?[] Items { get; init; } = Array.Empty<object?>();
    }

    private PredictionStop HashOrder(Ast at) => Dep(at, "hashtable-order", Snip(at.Extent.Text));

    private List<object?> Enumerate(object? v, Ast at)
    {
        switch (v)
        {
            case null: return new List<object?>();
            case UnorderedKeys uk: throw HashOrder(uk.At);
            case string: return new List<object?> { v };
            case IDictionary: return new List<object?> { v };
            case IList list: return list.Cast<object?>().ToList();
            default: return new List<object?> { v };
        }
    }

    private bool IsTrue(object? v)
    {
        switch (v)
        {
            case null: return false;
            case bool b: return b;
            case string s: return s.Length > 0;
            case UnorderedKeys uk: return uk.Count > 1 || (uk.Count == 1 && IsTrue(uk.Items[0]));
            case EstObject or SbValue or TypeRef or IDictionary: return true;
            case IList list:
                if (list.Count == 0) return false;
                if (list.Count == 1) return IsTrue(list[0]);
                return true;
        }
        if (IsNumber(v)) return Convert.ToDouble(v, Inv) != 0;
        if (v is char c) return c != '\0';
        return true;
    }

    // ------------------------------------------------------------------ members, methods, indexing

    private string MemberName(MemberExpressionAst m) => m.Member switch
    {
        StringConstantExpressionAst sc => sc.Value,
        ExpressionAst ex => ToStr(Eval(ex)),
        _ => throw Unsupported(m),
    };

    private object? EvalMember(MemberExpressionAst me)
    {
        if (me.NullConditional) throw Dep(me, "ps7-only", "?.");
        var name = MemberName(me);
        if (me.Static)
        {
            var t = Eval(me.Expression) as TypeRef ?? throw Unsupported(me);
            return StaticMember(t, name, me);
        }
        return GetMember(Eval(me.Expression), name, me);
    }

    private object? StaticMember(TypeRef t, string name, Ast at)
    {
        if (SpecialKindToDep.TryGetValue(t.Kind, out var dep)) throw Dep(at, dep, "[" + t.Name + "]::" + name);
        if (t.Kind == "math")
        {
            if (name.Equals("PI", StringComparison.OrdinalIgnoreCase)) return Math.PI;
            if (name.Equals("E", StringComparison.OrdinalIgnoreCase)) return Math.E;
            throw Unsupported(at);
        }
        if (t.Kind == "" && t.Clr != null && (t.Clr.IsPrimitive || t.Clr == typeof(decimal) || t.Clr == typeof(string)))
        {
            var f = t.Clr.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.IgnoreCase);
            if (f != null && (f.IsLiteral || f.IsInitOnly)) return f.GetValue(null);
        }
        throw Dep(at, "unknown-member", "[" + t.Name + "]::" + name);
    }

    private object? GetMember(object? target, string name, Ast at)
    {
        bool Is(string n) => name.Equals(n, StringComparison.OrdinalIgnoreCase);
        switch (target)
        {
            case null:
                if (_strict) throw RuntimeError(at, "nullmember", name);
                return Is("Count") || Is("Length") ? 0 : null;
            case UnorderedKeys uk:
                if (Is("Count")) return uk.Count;
                throw HashOrder(uk.At);
            case string s:
                if (Is("Length")) return s.Length;
                if (Is("Count")) return 1;
                break;
            case IDictionary d:
                if (d.Contains(name)) return d[name];
                if (Is("Count")) return d.Count;
                if (Is("Keys") || Is("Values"))
                {
                    var items = Is("Keys") ? d.Keys.Cast<object?>().ToArray() : d.Values.Cast<object?>().ToArray();
                    if (d is OrderedDictionary || d.Count <= 1) return items;
                    return new UnorderedKeys { At = at, Count = d.Count, Items = items };
                }
                return null; // PowerShell: unknown key => $null
            case EstObject o:
                if (o.TryGet(name, out var pv)) return pv;
                if (Is("Count") || Is("Length")) return 1;
                if (o.TypeName == "ErrorRecord" && Is("Message")) return null;
                break;
            case TypeRef tr when tr.IsInstanceOfGetType && tr.Clr != null:
                if (Is("Name")) return tr.Clr.Name;
                if (Is("FullName")) return tr.Clr.FullName;
                break;
            case IList list:
                if (Is("Count") || Is("Length")) return list.Count;
                if (Is("Rank")) return 1;
                // member enumeration
                var res = new List<object?>();
                foreach (var e in list)
                {
                    if (e == null) continue;
                    var v = GetMember(e, name, at);
                    if (v is not string and IList vl and not IDictionary) res.AddRange(vl.Cast<object?>());
                    else if (v != null) res.Add(v);
                }
                return res.Count == 0 ? null : res.Count == 1 ? res[0] : res.ToArray();
            default:
                if (IsNumber(target) || target is bool or char)
                {
                    if (Is("Count") || Is("Length")) return 1;
                }
                break;
        }
        throw Dep(at, "unknown-member", "." + name);
    }

    private object? Index(object? target, object? index, Ast at)
    {
        if (index is UnorderedKeys uk) throw HashOrder(uk.At);
        switch (target)
        {
            case null: throw RuntimeError(at, "nullindex");
            case UnorderedKeys tk: throw HashOrder(tk.At);
            case IDictionary d:
            {
                if (index is not string and IList il)
                    return il.Cast<object?>().Select(k => Index(d, k, at)).ToArray();
                if (index == null) throw RuntimeError(at, "nullkey");
                if (d is OrderedDictionary od && IsInteger(index))
                {
                    int i = ToInt(index, at);
                    return i >= 0 && i < od.Count ? od[i] : null;
                }
                return d.Contains(index) ? d[index] : null;
            }
            case string s:
            {
                if (index is not string and IList sil)
                {
                    var res = new List<object?>();
                    foreach (var x in sil) { var c = Index(s, x, at); if (c != null) res.Add(c); }
                    return res.ToArray();
                }
                int i = ToInt(index, at);
                if (i < 0) i += s.Length;
                return i >= 0 && i < s.Length ? s[i] : null;
            }
            case IList list:
            {
                if (index is not string and IList ail)
                {
                    var res = new List<object?>();
                    foreach (var x in ail)
                    {
                        int j = ToInt(x, at);
                        if (j < 0) j += list.Count;
                        if (j >= 0 && j < list.Count) res.Add(list[j]);
                    }
                    return res.ToArray();
                }
                int i = ToInt(index, at);
                if (i < 0) i += list.Count;
                return i >= 0 && i < list.Count ? list[i] : null;
            }
            case EstObject or SbValue or TypeRef:
                throw Unsupported(at);
            default:
            {
                // scalars: $x[0] is the value itself, other indexes give $null
                int i = ToInt(index, at);
                return i == 0 || i == -1 ? target : null;
            }
        }
    }

    private object? EvalInvoke(InvokeMemberExpressionAst im)
    {
        if (im.NullConditional) throw Dep(im, "ps7-only", "?.");
        var name = MemberName(im);
        var args = (im.Arguments ?? (IReadOnlyList<ExpressionAst>)Array.Empty<ExpressionAst>()).Select(a => Eval(a)).ToList();
        if (im.Static)
        {
            var t = Eval(im.Expression) as TypeRef ?? throw Unsupported(im);
            return InvokeStatic(t, name, args, im);
        }
        return InvokeInstance(Eval(im.Expression), name, args, im);
    }

    private object? InvokeStatic(TypeRef t, string name, List<object?> args, Ast at)
    {
        bool Is(string n) => name.Equals(n, StringComparison.OrdinalIgnoreCase);
        if (SpecialKindToDep.TryGetValue(t.Kind, out var dep)) throw Dep(at, dep, "[" + t.Name + "]::" + name);
        try
        {
            switch (t.Kind)
            {
                case "math": return MathCall(name, args, at);
                case "console":
                    if (Is("WriteLine"))
                    {
                        EmitLine("host", args.Count == 0 ? "" : args.Count == 1 ? (args[0] is string s ? s : FormatCulture(args[0] ?? "")) : throw Unsupported(at));
                        return null;
                    }
                    if (Is("Write"))
                    {
                        if (args.Count != 1) throw Unsupported(at);
                        EmitHostNoNewline(args[0] is string s2 ? s2 : FormatCulture(args[0] ?? ""));
                        return null;
                    }
                    if (Is("ReadLine") || Is("ReadKey") || Is("Read")) throw Dep(at, "user-input", "[Console]::" + name);
                    if (Is("Clear")) { AddNote(Loc.T("estimator.note.clearhost", at.Extent.StartLineNumber)); return null; }
                    throw Dep(at, "system-info", "[Console]::" + name);
                case "regex":
                    if (Is("Escape") && args.Count == 1) return Regex.Escape(ToStr(args[0]));
                    if (Is("IsMatch") && args.Count == 2) return Regex.IsMatch(ToStr(args[0]), ToStr(args[1]));
                    if (Is("Replace") && args.Count == 3 && args[2] is not SbValue) return Regex.Replace(ToStr(args[0]), ToStr(args[1]), ToStr(args[2]));
                    throw Unsupported(at);
                case "convert":
                    if (Is("ToInt32") && args.Count == 1) return ConvertTo(args[0], new TypeRef { Name = "int", Clr = typeof(int) }, at);
                    if (Is("ToInt32") && args.Count == 2) return Convert.ToInt32(ToStr(args[0]), ToInt(args[1], at));
                    if (Is("ToString") && args.Count == 2 && IsInteger(args[0])) return Convert.ToString(Convert.ToInt64(args[0], Inv), ToInt(args[1], at));
                    throw Unsupported(at);
                case "":
                    break;
                default:
                    throw Unsupported(at);
            }
            var clr = t.Clr;
            if (clr == typeof(string))
            {
                if (Is("IsNullOrEmpty") && args.Count == 1) return string.IsNullOrEmpty(args[0] == null ? null : ToStr(args[0]));
                if (Is("IsNullOrWhiteSpace") && args.Count == 1) return string.IsNullOrWhiteSpace(args[0] == null ? null : ToStr(args[0]));
                if (Is("Join") && args.Count >= 2)
                {
                    var items = args.Count == 2 ? Enumerate(args[1], at) : args.Skip(1).ToList();
                    return string.Join(ToStr(args[0]), items.Select(ToStr));
                }
                if (Is("Concat")) return string.Concat((args.Count == 1 ? Enumerate(args[0], at) : args).Select(ToStr));
                if (Is("Format") && args.Count >= 1)
                    return FormatOperator(args[0], args.Count == 2 ? args[1] : args.Skip(1).ToArray(), at);
                if (Is("Equals") && args.Count == 2) return string.Equals(ToStr(args[0]), ToStr(args[1]));
                if (Is("Compare") && args.Count == 2) return string.Compare(ToStr(args[0]), ToStr(args[1]), StringComparison.CurrentCulture);
                throw Unsupported(at);
            }
            if (clr == typeof(char) && args.Count == 1)
            {
                var c = args[0] is char ch ? ch : ToStr(args[0]) is { Length: 1 } one ? one[0] : throw Unsupported(at);
                if (Is("IsDigit")) return char.IsDigit(c);
                if (Is("IsLetter")) return char.IsLetter(c);
                if (Is("IsUpper")) return char.IsUpper(c);
                if (Is("IsLower")) return char.IsLower(c);
                if (Is("IsWhiteSpace")) return char.IsWhiteSpace(c);
                if (Is("IsLetterOrDigit")) return char.IsLetterOrDigit(c);
                if (Is("IsPunctuation")) return char.IsPunctuation(c);
                if (Is("ToUpper")) return char.ToUpper(c, Loc.Culture);
                if (Is("ToLower")) return char.ToLower(c, Loc.Culture);
                throw Unsupported(at);
            }
            if ((clr == typeof(int) || clr == typeof(long)) && Is("Parse") && args.Count == 1)
            {
                var s = ToStr(args[0]).Trim();
                if (clr == typeof(int) && int.TryParse(s, NumberStyles.Integer, Loc.Culture, out var pi)) return pi;
                if (clr == typeof(long) && long.TryParse(s, NumberStyles.Integer, Loc.Culture, out var pl)) return pl;
                throw RuntimeError(at, "method", "[" + t.Name + "]::Parse");
            }
            if (clr == typeof(object[]) && args.Count == 2 && (Is("IndexOf") || Is("LastIndexOf")))
            {
                var list = Enumerate(args[0], at);
                for (int i = 0; i < list.Count; i++)
                {
                    int k = Is("IndexOf") ? i : list.Count - 1 - i;
                    if (Equals(list[k], args[1])) return k;
                }
                return -1;
            }
            if (clr == typeof(object[]) && Is("Reverse")) throw Unsupported(at);
        }
        catch (PredictionStop) { throw; }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or IndexOutOfRangeException)
        {
            throw RuntimeError(at, "method", "[" + t.Name + "]::" + name);
        }
        throw Dep(at, "unknown-member", "[" + t.Name + "]::" + name);
    }

    private object? MathCall(string name, List<object?> args, Ast at)
    {
        bool Is(string n) => name.Equals(n, StringComparison.OrdinalIgnoreCase);
        double D(int i)
        {
            if (i >= args.Count || !TryToDouble(args[i], out var d)) throw RuntimeError(at, "method", "[math]::" + name);
            return d;
        }
        bool AllInt() => args.All(a => a is int or byte or short or sbyte or ushort);
        bool AnyDecimal() => args.Any(a => a is decimal);
        if (Is("Abs") && args.Count == 1)
        {
            if (args[0] is int i) return i == int.MinValue ? throw RuntimeError(at, "overflow") : Math.Abs(i);
            if (args[0] is long l) return Math.Abs(l);
            if (args[0] is decimal m) return Math.Abs(m);
            return Math.Abs(D(0));
        }
        if ((Is("Max") || Is("Min")) && args.Count == 2)
        {
            if (AllInt()) { int a = Convert.ToInt32(args[0], Inv), b = Convert.ToInt32(args[1], Inv); return Is("Max") ? Math.Max(a, b) : Math.Min(a, b); }
            return Is("Max") ? Math.Max(D(0), D(1)) : Math.Min(D(0), D(1));
        }
        if (Is("Round") && args.Count is >= 1 and <= 3)
        {
            var mode = MidpointRounding.ToEven;
            int digits = 0;
            if (args.Count >= 2)
            {
                if (args[^1] is string ms && Enum.TryParse<MidpointRounding>(ms, true, out var mr)) { mode = mr; }
                if (args.Count == 3 || args[1] is not string) digits = ToInt(args[1], at);
                if (args.Count == 3 && !(args[2] is string ms2 && Enum.TryParse<MidpointRounding>(ms2, true, out mode))) throw Unsupported(at);
            }
            if (digits < 0 || digits > 15) throw RuntimeError(at, "method", "[math]::Round");
            if (AnyDecimal()) return Math.Round(Convert.ToDecimal(args[0], Inv), digits, mode);
            return Math.Round(D(0), digits, mode);
        }
        if (args.Count == 1)
        {
            if (Is("Floor")) return AnyDecimal() ? Math.Floor((decimal)args[0]!) : Math.Floor(D(0));
            if (Is("Ceiling")) return AnyDecimal() ? Math.Ceiling((decimal)args[0]!) : Math.Ceiling(D(0));
            if (Is("Truncate")) return AnyDecimal() ? Math.Truncate((decimal)args[0]!) : Math.Truncate(D(0));
            if (Is("Sqrt")) return Math.Sqrt(D(0));
            if (Is("Sign")) return Math.Sign(D(0));
            if (Is("Log")) return Math.Log(D(0));
            if (Is("Log10")) return Math.Log10(D(0));
            if (Is("Exp")) return Math.Exp(D(0));
            if (Is("Sin")) return Math.Sin(D(0));
            if (Is("Cos")) return Math.Cos(D(0));
            if (Is("Tan")) return Math.Tan(D(0));
        }
        if (Is("Pow") && args.Count == 2) return Math.Pow(D(0), D(1));
        if (Is("Log") && args.Count == 2) return Math.Log(D(0), D(1));
        throw Dep(at, "unknown-member", "[math]::" + name);
    }

    private object? InvokeInstance(object? target, string name, List<object?> args, Ast at)
    {
        bool Is(string n) => name.Equals(n, StringComparison.OrdinalIgnoreCase);
        if (target == null) throw RuntimeError(at, "nullmethod", name);
        if (target is UnorderedKeys uk) throw HashOrder(uk.At);
        if (Is("GetType") && args.Count == 0)
        {
            if (target is EstObject or SbValue or TypeRef or UnorderedKeys) throw Unsupported(at);
            return new TypeRef { Name = target.GetType().Name, Clr = target.GetType(), IsInstanceOfGetType = true };
        }
        try
        {
            switch (target)
            {
                case string s: return StringMethod(s, name, args, at);
                case IDictionary d:
                    if (Is("ContainsKey") && args.Count == 1) return d.Contains(args[0] ?? throw RuntimeError(at, "nullkey"));
                    if (Is("Contains") && args.Count == 1) return d.Contains(args[0] ?? throw RuntimeError(at, "nullkey"));
                    if (Is("ContainsValue") && args.Count == 1) return d.Values.Cast<object?>().Any(v => Equals(v, args[0]));
                    if (Is("Add") && args.Count == 2)
                    {
                        if (args[0] == null) throw RuntimeError(at, "nullkey");
                        if (d.Contains(args[0]!)) throw RuntimeError(at, "dupkey", ToStr(args[0]));
                        d.Add(args[0]!, args[1]);
                        return null;
                    }
                    if (Is("Remove") && args.Count == 1) { if (args[0] != null) d.Remove(args[0]!); return null; }
                    if (Is("Clear") && args.Count == 0) { d.Clear(); return null; }
                    if (Is("GetEnumerator") && d is Hashtable && d.Count > 1) throw HashOrder(at);
                    break;
                case IList list:
                    if (Is("Contains") && args.Count == 1) return list.Cast<object?>().Any(x => Equals(x, args[0]));
                    if (Is("IndexOf") && args.Count == 1)
                    {
                        for (int i = 0; i < list.Count; i++) if (Equals(list[i], args[0])) return i;
                        return -1;
                    }
                    if (Is("ToString") && args.Count == 0) return "System.Object[]";
                    if (Is("Clone") && args.Count == 0) return list.Cast<object?>().ToArray();
                    if (Is("ForEach") || Is("Where")) throw Unsupported(at);
                    break;
                case bool b:
                    if (Is("ToString") && args.Count == 0) return b ? "True" : "False";
                    if (Is("Equals") && args.Count == 1) return args[0] is bool ob && ob == b;
                    break;
                case char c:
                    if (Is("ToString") && args.Count == 0) return c.ToString();
                    if (Is("Equals") && args.Count == 1) return args[0] is char oc && oc == c;
                    break;
                case EstObject { TypeName: "ErrorRecord" or "RuntimeException" } er:
                    if (Is("ToString") && args.Count == 0) return er.StringValue;
                    break;
                default:
                    if (IsNumber(target))
                    {
                        if (Is("ToString") && args.Count == 0) return FormatCulture(target);
                        if (Is("ToString") && args.Count == 1 && args[0] is string fmt)
                        {
                            if (target is double or float or decimal || Regex.IsMatch(fmt, "^[NnCcPpFfEe]")) NoteCulture();
                            return ((IFormattable)target).ToString(fmt, Loc.Culture);
                        }
                        if (Is("Equals") && args.Count == 1) return Equals(target, args[0]);
                        if (Is("CompareTo") && args.Count == 1) return PsCompare(target, args[0], false, at);
                    }
                    break;
            }
        }
        catch (PredictionStop) { throw; }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or IndexOutOfRangeException or InvalidCastException)
        {
            throw RuntimeError(at, "method", "." + name + "()");
        }
        throw Dep(at, "unknown-member", "." + name + "()");
    }

    private object? StringMethod(string s, string name, List<object?> args, Ast at)
    {
        bool Is(string n) => name.Equals(n, StringComparison.OrdinalIgnoreCase);
        string A(int i) => ToStr(args[i]);
        int N(int i) => ToInt(args[i], at);
        char[] Chars(int from)
        {
            var list = new List<char>();
            for (int i = from; i < args.Count; i++)
            {
                if (args[i] is char c) list.Add(c);
                else if (args[i] is not string and IList cl) foreach (var x in cl) list.AddRange(ToStr(x));
                else list.AddRange(ToStr(args[i]));
            }
            return list.ToArray();
        }
        switch (args.Count)
        {
            case 0:
                if (Is("ToUpper")) return s.ToUpper(Loc.Culture);
                if (Is("ToLower")) return s.ToLower(Loc.Culture);
                if (Is("ToUpperInvariant")) return s.ToUpperInvariant();
                if (Is("ToLowerInvariant")) return s.ToLowerInvariant();
                if (Is("Trim")) return s.Trim();
                if (Is("TrimStart")) return s.TrimStart();
                if (Is("TrimEnd")) return s.TrimEnd();
                if (Is("ToString") || Is("Clone")) return s;
                if (Is("ToCharArray")) return s.ToCharArray().Cast<object?>().ToArray();
                if (Is("Split")) return s.Split((char[]?)null).Cast<object?>().ToArray();
                if (Is("GetHashCode")) throw Dep(at, "ps-version", ".GetHashCode()");
                break;
            case 1:
                if (Is("Trim")) return s.Trim(Chars(0));
                if (Is("TrimStart")) return s.TrimStart(Chars(0));
                if (Is("TrimEnd")) return s.TrimEnd(Chars(0));
                if (Is("Substring")) return s.Substring(N(0));
                if (Is("Contains")) return s.Contains(A(0), StringComparison.Ordinal);
                if (Is("StartsWith")) return s.StartsWith(A(0), StringComparison.CurrentCulture);
                if (Is("EndsWith")) return s.EndsWith(A(0), StringComparison.CurrentCulture);
                if (Is("IndexOf")) return args[0] is char ic ? s.IndexOf(ic) : s.IndexOf(A(0), StringComparison.CurrentCulture);
                if (Is("LastIndexOf")) return args[0] is char lc ? s.LastIndexOf(lc) : s.LastIndexOf(A(0), StringComparison.CurrentCulture);
                if (Is("PadLeft")) return s.PadLeft(N(0));
                if (Is("PadRight")) return s.PadRight(N(0));
                if (Is("Remove")) return s.Remove(N(0));
                if (Is("Equals")) return args[0] is string o && string.Equals(s, o, StringComparison.Ordinal);
                if (Is("CompareTo")) return string.Compare(s, A(0), StringComparison.CurrentCulture);
                if (Is("Split"))
                {
                    if (args[0] is string sep && sep.Length > 1) throw Dep(at, "ps-version", ".Split(\"" + sep + "\")");
                    return s.Split(Chars(0)).Cast<object?>().ToArray();
                }
                if (Is("ToString")) return s;
                break;
            case 2:
                if (Is("Substring")) return s.Substring(N(0), N(1));
                if (Is("Replace"))
                {
                    if (args[0] is char c1 && args[1] is char c2) return s.Replace(c1, c2);
                    var old = A(0);
                    if (old.Length == 0) throw RuntimeError(at, "method", ".Replace()");
                    return s.Replace(old, A(1), StringComparison.Ordinal);
                }
                if (Is("PadLeft")) return s.PadLeft(N(0), args[1] is char p1 ? p1 : A(1) is { Length: 1 } ps1 ? ps1[0] : throw Unsupported(at));
                if (Is("PadRight")) return s.PadRight(N(0), args[1] is char p2 ? p2 : A(1) is { Length: 1 } ps2 ? ps2[0] : throw Unsupported(at));
                if (Is("Insert")) return s.Insert(N(0), A(1));
                if (Is("Remove")) return s.Remove(N(0), N(1));
                if (Is("IndexOf") && IsInteger(args[1])) return args[0] is char ic2 ? s.IndexOf(ic2, N(1)) : s.IndexOf(A(0), N(1), StringComparison.CurrentCulture);
                if (Is("Split") && IsInteger(args[1]))
                {
                    if (args[0] is string sep && sep.Length > 1) throw Dep(at, "ps-version", ".Split(\"" + sep + "\")");
                    return s.Split(Chars(0).Take(Chars(0).Length).ToArray(), N(1)).Cast<object?>().ToArray();
                }
                break;
        }
        throw Dep(at, "unknown-member", "." + name + "()");
    }
}
