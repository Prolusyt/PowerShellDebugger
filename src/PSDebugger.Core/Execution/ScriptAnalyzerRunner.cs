using System.Text.Json;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Execution;

/// <summary>
/// Runs the bundled PSScriptAnalyzer (Microsoft, MIT licence) on a file through the worker. It only parses the
/// script – nothing in it runs. Its messages are English; they are shown next to the program's own findings.
/// </summary>
public static class ScriptAnalyzerRunner
{
    public static bool IsAvailable => File.Exists(DataPaths.ScriptAnalyzerModule);

    public static async Task<List<Diagnostic>> RunAsync(DebugSession session, string path, CancellationToken ct = default)
    {
        if (!IsAvailable) throw new FileNotFoundException("PSScriptAnalyzer fehlt / is missing", DataPaths.ScriptAnalyzerModule);
        var result = await session.ToolAsync("pssa", new Dictionary<string, object?> { ["path"] = path, ["modulePath"] = DataPaths.ScriptAnalyzerModule },
            TimeSpan.FromSeconds(120), ct).ConfigureAwait(false);
        string text = File.Exists(path) ? File.ReadAllText(path) : "";
        return Convert(result, text);
    }

    /// <summary>Kind of mistake for a PSScriptAnalyzer rule: most of its rules are best-practice and style checks,
    /// only a few point at real logic mistakes.</summary>
    public static DiagnosticKind KindOf(string rule, string severity, DiagnosticCategory category)
    {
        if (severity == "ParseError") return DiagnosticKind.Parser;
        if (category == DiagnosticCategory.Security) return DiagnosticKind.Security;
        if (rule.Contains("Compatible", StringComparison.OrdinalIgnoreCase)) return DiagnosticKind.Compatibility;
        if (rule.Contains("PossibleIncorrect", StringComparison.OrdinalIgnoreCase) || rule.Contains("DeclaredVarsMoreThanAssignments", StringComparison.OrdinalIgnoreCase)
            || rule.Contains("MisleadingBacktick", StringComparison.OrdinalIgnoreCase))
            return DiagnosticKind.Logic;
        return DiagnosticKind.Style;
    }

    internal static List<Diagnostic> Convert(JsonElement result, string text)
    {
        var list = new List<Diagnostic>();
        if (result.ValueKind != JsonValueKind.Array) return list;
        var lineStarts = LineStarts(text);
        foreach (var e in result.EnumerateArray())
        {
            string S(string n) => e.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : "";
            int I(string n) => int.TryParse(S(n), out var x) ? x : 0;
            var rule = S("RuleName");
            var sev = S("Severity");
            var d = new Diagnostic
            {
                RuleId = rule,
                Source = "PSScriptAnalyzer",
                Severity = sev switch { "Error" or "ParseError" => Severity.Error, "Warning" => Severity.Warning, _ => Severity.Information },
                Category = rule.Contains("Security", StringComparison.OrdinalIgnoreCase) || rule.Contains("Password", StringComparison.OrdinalIgnoreCase)
                           || rule.Contains("Invoke-Expression", StringComparison.OrdinalIgnoreCase) || rule == "PSAvoidUsingInvokeExpression"
                    ? DiagnosticCategory.Security
                    : sev switch { "Error" or "ParseError" => DiagnosticCategory.LikelyLogicError, "Warning" => DiagnosticCategory.PotentialProblem, _ => DiagnosticCategory.Style },
                Line = I("Line"), Column = I("Column"), EndLine = Math.Max(I("EndLine"), I("Line")), EndColumn = I("EndColumn"),
                Title = S("Message"),
                Fragment = S("Text"),
                Why = S("Message"),
                HowToFix = "",
            };
            d.Kind = KindOf(rule, sev, d.Category);
            d.StartOffset = Offset(lineStarts, text, d.Line, d.Column);
            d.EndOffset = Math.Max(d.StartOffset, Offset(lineStarts, text, d.EndLine, d.EndColumn));
            if (d.Line > 0 && d.Line <= lineStarts.Count) d.OriginalCode = LineText(text, lineStarts, d.Line);
            var fix = S("Fix");
            if (I("FixLine") > 0 && e.TryGetProperty("Fix", out var fv) && fv.ValueKind != JsonValueKind.Null)
            {
                int a = Offset(lineStarts, text, I("FixLine"), I("FixColumn"));
                int b = Offset(lineStarts, text, I("FixEndLine"), I("FixEndColumn"));
                if (b >= a)
                {
                    d.Fix.Add(new TextEdit(a, b - a, fix));
                    d.CorrectedCode = Analysis.Analyzer.ApplyEdits(d.OriginalCode.Length > 0 ? text : "", d.Fix) is { Length: > 0 } fixedText && d.Line <= lineStarts.Count
                        ? LineText(fixedText, LineStarts(fixedText), d.Line) : fix;
                }
            }
            list.Add(d);
        }
        return list.OrderBy(d => d.Line).ThenBy(d => d.Column).ToList();
    }

    private static List<int> LineStarts(string text)
    {
        var l = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') l.Add(i + 1);
        return l;
    }

    private static int Offset(List<int> starts, string text, int line, int column)
    {
        if (line < 1) return 0;
        if (line > starts.Count) return text.Length;
        return Math.Min(text.Length, starts[line - 1] + Math.Max(0, column - 1));
    }

    private static string LineText(string text, List<int> starts, int line)
    {
        int a = starts[line - 1];
        int b = line < starts.Count ? starts[line] : text.Length;
        return text[a..b].TrimEnd('\r', '\n');
    }
}
