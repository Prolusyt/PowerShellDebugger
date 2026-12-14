using System.Text.Json.Serialization;

namespace PSDebugger.Core.Model;

/// <summary>What kind of finding this is. The analyzer never labels a possible problem as a definite error.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticCategory
{
    /// <summary>Definite syntax error reported by the PowerShell parser (or an unambiguous syntax mistake).</summary>
    SyntaxError,
    /// <summary>Confirmed runtime error (observed during execution) or a conversion that is certain to fail.</summary>
    RuntimeError,
    /// <summary>Very likely a logic error.</summary>
    LikelyLogicError,
    /// <summary>Possible problem – depends on context.</summary>
    PotentialProblem,
    /// <summary>Style / readability suggestion (School Mode).</summary>
    Style,
    /// <summary>Security warning or side effect on the system.</summary>
    Security,
    /// <summary>Difference between Windows PowerShell 5.1 and PowerShell 7.</summary>
    Compatibility
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Severity { Error, Warning, Information, Hint }

/// <summary>
/// What kind of mistake a finding describes (independent of how certain it is, see <see cref="DiagnosticCategory"/>).
/// Lets learners tell a parser error from a type error, an object/pipeline mix-up, a logic error and a
/// deviation from the task.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DiagnosticKind
{
    /// <summary>The PowerShell parser cannot read the code (missing brace, unclosed string, ...).</summary>
    Parser,
    /// <summary>A recognisable spelling or syntax mistake (elsif, == , bash keywords, ...).</summary>
    Syntax,
    /// <summary>The code can be read but fails when it runs (unknown command/parameter, invalid argument, ...).</summary>
    Runtime,
    /// <summary>Wrong data type: text instead of a number, failing conversion, typed parameter, ...</summary>
    Type,
    /// <summary>Wrong objects or properties in a pipeline (Select-Object, $_, -ExpandProperty, Out-GridView, ...).</summary>
    ObjectPipeline,
    /// <summary>Runs without an error message but computes the wrong result (loops, conditions, order, ...).</summary>
    Logic,
    /// <summary>The code does something else than the task (comments, texts, names) asks for.</summary>
    TaskDeviation,
    /// <summary>Changes the system (files, processes, services, registry).</summary>
    Security,
    /// <summary>Difference between Windows PowerShell 5.1 and PowerShell 7.</summary>
    Compatibility,
    /// <summary>Readability / beginner style.</summary>
    Style
}

/// <summary>A minimal text replacement (offsets refer to the analyzed text).</summary>
public sealed record TextEdit(int StartOffset, int Length, string NewText);

public sealed class Diagnostic
{
    public string RuleId { get; set; } = "";
    public DiagnosticCategory Category { get; set; }
    public Severity Severity { get; set; }
    /// <summary>What kind of mistake this is (parser, type, pipeline, logic, task deviation, ...).</summary>
    public DiagnosticKind Kind { get; set; } = DiagnosticKind.Logic;
    public string Source { get; set; } = "PSDebugger";

    public int Line { get; set; }
    public int Column { get; set; }
    public int EndLine { get; set; }
    public int EndColumn { get; set; }
    public int StartOffset { get; set; }
    public int EndOffset { get; set; }

    /// <summary>Short one-line message.</summary>
    public string Title { get; set; } = "";
    /// <summary>The original problematic code (the affected line(s)).</summary>
    public string OriginalCode { get; set; } = "";
    /// <summary>The highlighted fragment within the line.</summary>
    public string Fragment { get; set; } = "";
    /// <summary>What the code is attempting to do.</summary>
    public string Intent { get; set; } = "";
    /// <summary>Why it is incorrect or suspicious.</summary>
    public string Why { get; set; } = "";
    /// <summary>How to correct it.</summary>
    public string HowToFix { get; set; } = "";
    /// <summary>The corrected code (affected lines with the fix applied), if a fix is available.</summary>
    public string CorrectedCode { get; set; } = "";
    /// <summary>Why the correction works.</summary>
    public string FixExplanation { get; set; } = "";
    /// <summary>Minimal targeted edits; empty when no automatic correction is possible.</summary>
    public List<TextEdit> Fix { get; set; } = new();
    /// <summary>Related knowledge-base topic id.</summary>
    public string? KbTopic { get; set; }
    /// <summary>
    /// The correction depends on reading the task (comments, texts, names) or one of several possible
    /// corrections was chosen: it is offered, but never applied by "fix all".
    /// </summary>
    public bool FixIsSuggestion { get; set; }
    /// <summary>Safety note when the affected code deletes files, stops processes, changes services or the registry.</summary>
    public string SafetyNote { get; set; } = "";

    [JsonIgnore] public bool HasFix => Fix.Count > 0;
    /// <summary>A fix that "fix all" may apply without asking about each finding.</summary>
    [JsonIgnore] public bool HasSafeFix => Fix.Count > 0 && !FixIsSuggestion;

    public override string ToString() => $"{Line}:{Column} [{RuleId}] {Title}";
}

public sealed class AnalysisResult
{
    public string? FilePath { get; set; }
    public List<Diagnostic> Diagnostics { get; set; } = new();
    public int ParseErrorCount { get; set; }
    public TimeSpan Duration { get; set; }
    public string TargetVersion { get; set; } = "5.1";
    public List<string> Notes { get; set; } = new();

    public int Count(DiagnosticCategory c) => Diagnostics.Count(d => d.Category == c);
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}
