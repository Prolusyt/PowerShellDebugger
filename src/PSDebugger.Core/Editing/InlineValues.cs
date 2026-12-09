using System.Management.Automation.Language;

namespace PSDebugger.Core.Editing;

/// <summary>
/// Values shown at the end of code lines while the debugger is paused (like IntelliJ): for every line of the
/// current function (or script) up to the paused line, the variables used on it with their current value.
/// Static: uses the parser and the values the debugger already reported, evaluates nothing.
/// </summary>
public static class InlineValues
{
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    { "_", "PSItem", "true", "false", "null", "args", "input", "this", "PSCmdlet", "PSBoundParameters", "MyInvocation", "Matches", "LASTEXITCODE", "?", "^", "$" };

    public const int MaxValueLength = 40;
    public const int MaxLineLength = 140;

    /// <summary>Line number → text such as <c>$i = 3   $name = "Anna"</c>.</summary>
    public static Dictionary<int, string> Compute(string text, int stopLine, IReadOnlyDictionary<string, string> values)
    {
        var result = new Dictionary<int, string>();
        if (stopLine < 1 || values.Count == 0) return result;
        var ast = Parser.ParseInput(text ?? "", out _, out _);

        // innermost function around the paused line; otherwise the whole script
        Ast scope = ast;
        foreach (FunctionDefinitionAst f in ast.FindAll(a => a is FunctionDefinitionAst, true))
            if (f.Extent.StartLineNumber <= stopLine && f.Extent.EndLineNumber >= stopLine && f.Extent.StartOffset >= scope.Extent.StartOffset && !ReferenceEquals(scope, f))
                if (scope == ast || f.Extent.StartOffset > scope.Extent.StartOffset) scope = f;

        int first = Math.Max(scope.Extent.StartLineNumber, stopLine - 200);
        var perLine = new SortedDictionary<int, List<string>>();
        foreach (VariableExpressionAst v in scope.FindAll(a => a is VariableExpressionAst, true))
        {
            int line = v.Extent.StartLineNumber;
            if (line < first || line > stopLine) continue;
            // variables of nested functions belong to their own scope
            if (scope == ast && InsideFunction(v)) continue;
            if (scope != ast && NearestFunction(v) != scope) continue;
            var name = v.VariablePath.UserPath;
            int colon = name.IndexOf(':');
            if (colon >= 0) name = name[(colon + 1)..];
            if (name.Length == 0 || Skip.Contains(name) || v.Splatted) continue;
            if (!values.TryGetValue(name, out var value)) continue;
            if (!perLine.TryGetValue(line, out var names)) perLine[line] = names = new List<string>();
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
        }
        foreach (var (line, names) in perLine)
        {
            var parts = names.Select(n => "$" + n + " = " + Short(values[n]));
            var s = string.Join("   ", parts);
            result[line] = s.Length > MaxLineLength ? s[..(MaxLineLength - 1)] + "…" : s;
        }
        return result;
    }

    private static string Short(string value)
    {
        value = (value ?? "").Replace("\r", " ").Replace("\n", " ");
        return value.Length > MaxValueLength ? value[..(MaxValueLength - 1)] + "…" : value;
    }

    private static bool InsideFunction(Ast a) => NearestFunction(a) != null;

    private static FunctionDefinitionAst? NearestFunction(Ast a)
    {
        for (var p = a.Parent; p != null; p = p.Parent) if (p is FunctionDefinitionAst f) return f;
        return null;
    }
}
