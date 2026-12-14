using System.Text.Json;
using System.Text.RegularExpressions;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Execution;

/// <summary>One entry of data/Rules/runtime-errors.json.</summary>
public sealed class RuntimeErrorEntry
{
    public string Id { get; set; } = "";
    public List<string> ErrorIds { get; set; } = new();
    /// <summary>
    /// FullyQualifiedErrorId regexes that select this entry only when one of <see cref="MessagePatterns"/>
    /// matches the message as well (for generic ids such as FormatException or ArgumentException).
    /// </summary>
    public List<string> ErrorIdsWithMessage { get; set; } = new();
    public List<string> ExceptionTypes { get; set; } = new();
    public List<string> MessagePatterns { get; set; } = new();
    public LocText Title { get; set; } = LocText.Empty;
    public LocText Why { get; set; } = LocText.Empty;
    public LocText HowToFix { get; set; } = LocText.Empty;
    public LocText Example { get; set; } = LocText.Empty;
    public string? KbTopic { get; set; }
    /// <summary>Never offer an automatic fix (execution policy, access denied…).</summary>
    public bool NeverAutoFix { get; set; }
    /// <summary>Selects this entry for errors raised by the script's own <c>throw</c> statement.</summary>
    public bool MatchesThrow { get; set; }

    internal List<Regex> ErrorIdRegex { get; } = new();
    internal List<Regex> ErrorIdWithMessageRegex { get; } = new();
    internal List<Regex> MessageRegex { get; } = new();
}

/// <summary>A runtime error with a beginner-friendly explanation.</summary>
public sealed class RuntimeErrorExplanation
{
    public RuntimeErrorInfo Error { get; init; } = new();
    public RuntimeErrorEntry? Entry { get; init; }
    public string Title { get; init; } = "";
    public string Why { get; init; } = "";
    public string HowToFix { get; init; } = "";
    public string Example { get; init; } = "";
    public string? KbTopic { get; init; }
    public bool NeverAutoFix { get; init; }
    /// <summary>Static diagnostics on the same line (the analyzer may already know the cause).</summary>
    public List<Diagnostic> RelatedDiagnostics { get; init; } = new();

    public string ToText()
    {
        var de = Loc.Language == AppLanguage.German;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine((Error.Terminating ? (de ? "Abbrechender Fehler" : "Terminating error") : (de ? "Fehler" : "Error")) +
                      (Error.Line > 0 ? (de ? $" in Zeile {Error.Line}" : $" in line {Error.Line}") : "") + ": " + Title);
        sb.AppendLine((de ? "Meldung: " : "Message: ") + Error.Message);
        if (!string.IsNullOrWhiteSpace(Error.LineText)) sb.AppendLine((de ? "Code: " : "Code: ") + Error.LineText.Trim());
        if (!string.IsNullOrWhiteSpace(Why)) sb.AppendLine((de ? "Warum: " : "Why: ") + Why);
        if (!string.IsNullOrWhiteSpace(HowToFix)) sb.AppendLine((de ? "So behebst du es: " : "How to fix: ") + HowToFix);
        if (!string.IsNullOrWhiteSpace(Example)) sb.AppendLine((de ? "Beispiel: " : "Example: ") + Example);
        foreach (var d in RelatedDiagnostics) sb.AppendLine((de ? "Hinweis der statischen Analyse: " : "Static analysis: ") + $"{d.RuleId} {d.Title}");
        sb.AppendLine("FullyQualifiedErrorId: " + Error.FullyQualifiedErrorId);
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// Matches runtime errors (ErrorRecords reported by the worker) against data/Rules/runtime-errors.json
/// and explains them for beginners: the script's own <c>throw</c> first, then FullyQualifiedErrorId
/// (optionally combined with the message), then exception type, then message text (English and German
/// PowerShell wording). Within each step the first entry in file order wins.
/// </summary>
public sealed class RuntimeErrorExplainer
{
    public List<RuntimeErrorEntry> Entries { get; } = new();

    private static RuntimeErrorExplainer? _default;
    public static RuntimeErrorExplainer Default => _default ??= Load(Path.Combine(DataPaths.RulesDirectory, "runtime-errors.json"));

    public static RuntimeErrorExplainer Load(string path)
    {
        var ex = new RuntimeErrorExplainer();
        if (!File.Exists(path)) return ex;
        using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (!doc.RootElement.TryGetProperty("errors", out var arr)) return ex;
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        foreach (var e in arr.EnumerateArray())
        {
            var entry = e.Deserialize<RuntimeErrorEntry>(opts);
            if (entry == null) continue;
            foreach (var p in entry.ErrorIds) TryAdd(entry.ErrorIdRegex, p);
            foreach (var p in entry.ErrorIdsWithMessage) TryAdd(entry.ErrorIdWithMessageRegex, p);
            foreach (var p in entry.MessagePatterns) TryAdd(entry.MessageRegex, p);
            ex.Entries.Add(entry);
        }
        return ex;
    }

    private static void TryAdd(List<Regex> list, string pattern)
    {
        try { list.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200))); }
        catch (ArgumentException) { /* invalid pattern in the data file: ignored */ }
    }

    public RuntimeErrorEntry? Match(RuntimeErrorInfo err)
    {
        bool Any(List<Regex> list, string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var r in list)
            {
                try { if (r.IsMatch(text)) return true; } catch (RegexMatchTimeoutException) { }
            }
            return false;
        }
        if (IsScriptThrow(err) && Entries.FirstOrDefault(e => e.MatchesThrow) is { } thrown) return thrown;
        return Entries.FirstOrDefault(e => Any(e.ErrorIdRegex, err.FullyQualifiedErrorId)
                                           || (Any(e.ErrorIdWithMessageRegex, err.FullyQualifiedErrorId) && Any(e.MessageRegex, err.Message)))
            ?? Entries.FirstOrDefault(e => e.ExceptionTypes.Any(t => string.Equals(t, err.ExceptionType, StringComparison.OrdinalIgnoreCase)) && (e.MessageRegex.Count == 0 || Any(e.MessageRegex, err.Message)))
            ?? Entries.FirstOrDefault(e => Any(e.MessageRegex, err.Message))
            ?? Entries.FirstOrDefault(e => e.ExceptionTypes.Any(t => string.Equals(t, err.ExceptionType, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// <c>throw "text"</c> (or <c>throw $exception</c>) in a script produces an ErrorRecord whose
    /// FullyQualifiedErrorId is the message itself and whose category is OperationStopped;
    /// a bare <c>throw</c> yields "ScriptHalted" for both.
    /// </summary>
    internal static bool IsScriptThrow(RuntimeErrorInfo err)
    {
        var id = err.FullyQualifiedErrorId?.Trim() ?? "";
        if (id.Length == 0 || !string.Equals(id, err.Message?.Trim(), StringComparison.Ordinal)) return false;
        return string.IsNullOrEmpty(err.Category) || string.Equals(err.Category, "OperationStopped", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="scriptText">Script text, to attach static diagnostics of the failing line (optional).</param>
    public RuntimeErrorExplanation Explain(RuntimeErrorInfo err, string? scriptText = null, string? scriptPath = null) =>
        Explain(err, scriptText != null && err.Line > 0 ? AnalyzeQuietly(scriptText, scriptPath) : null);

    /// <summary>Static diagnostics of a script for <see cref="Explain(RuntimeErrorInfo, IReadOnlyList{Diagnostic}?)"/>;
    /// empty when the analyzer fails (an explanation must never fail because of it).</summary>
    public static IReadOnlyList<Diagnostic> AnalyzeQuietly(string scriptText, string? scriptPath, AnalysisOptions? options = null)
    {
        try { return Analyzer.Default.Analyze(scriptText, scriptPath, options).Diagnostics; }
        catch { return Array.Empty<Diagnostic>(); }
    }

    /// <param name="scriptDiagnostics">Static diagnostics of the script the error came from (optional): the errors and
    /// warnings on the failing line are attached.</param>
    public RuntimeErrorExplanation Explain(RuntimeErrorInfo err, IReadOnlyList<Diagnostic>? scriptDiagnostics)
    {
        var lang = Loc.Language;
        var entry = Match(err);
        var related = scriptDiagnostics == null || err.Line <= 0
            ? new List<Diagnostic>()
            : scriptDiagnostics
                .Where(d => d.Line <= err.Line && d.EndLine >= err.Line && d.Severity is Severity.Error or Severity.Warning)
                .ToList();
        if (entry == null)
        {
            // a pasted error text may have neither a category nor a line number
            bool hasCategory = !string.IsNullOrWhiteSpace(err.Category);
            return new RuntimeErrorExplanation
            {
                Error = err,
                Title = Loc.Pick("PowerShell hat einen Fehler gemeldet", "PowerShell reported an error"),
                Why = Loc.Pick(
                    "Für diesen Fehler gibt es (noch) keine eigene Erklärung. Lies die Meldung genau: Sie nennt meist den Befehl, den Parameter oder den Wert, der nicht gepasst hat." +
                    (hasCategory ? " Die Kategorie lautet: " + err.Category + "." : ""),
                    "There is no specific explanation for this error yet. Read the message carefully: it usually names the command, parameter or value that did not fit." +
                    (hasCategory ? " Category: " + err.Category + "." : "")),
                HowToFix = err.Line > 0
                    ? Loc.Pick(
                        "Setze einen Haltepunkt auf die Zeile " + err.Line + " und prüfe im Variablenfenster, welche Werte die Variablen dort haben.",
                        "Set a breakpoint on line " + err.Line + " and check the variable values there.")
                    : Loc.Pick(
                        "Setze einen Haltepunkt auf die Zeile, in der der Fehler auftritt, und prüfe im Variablenfenster, welche Werte die Variablen dort haben.",
                        "Set a breakpoint on the line where the error occurs and check the variable values there."),
                RelatedDiagnostics = related,
            };
        }
        return new RuntimeErrorExplanation
        {
            Error = err,
            Entry = entry,
            Title = entry.Title.Get(lang),
            Why = entry.Why.Get(lang),
            HowToFix = entry.HowToFix.Get(lang),
            Example = entry.Example.Get(lang),
            KbTopic = entry.KbTopic,
            NeverAutoFix = entry.NeverAutoFix,
            RelatedDiagnostics = related,
        };
    }
}
