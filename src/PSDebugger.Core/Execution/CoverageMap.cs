using System.Management.Automation.Language;

namespace PSDebugger.Core.Execution;

/// <summary>
/// Which lines of a script can be recorded for line coverage, and where its Pester tests are.
/// Static analysis only (parser), nothing runs.
/// </summary>
public static class CoverageMap
{
    /// <summary>Lines on which a statement starts (the lines a line breakpoint can hit), sorted.</summary>
    public static List<int> ExecutableLines(string text)
    {
        var ast = Parser.ParseInput(text ?? "", out _, out _);
        var lines = new SortedSet<int>();
        foreach (var node in ast.FindAll(a => a is StatementAst, true))
        {
            // a block statement's own line is where it starts; its body statements are recorded separately
            if (node is FunctionDefinitionAst or TypeDefinitionAst or UsingStatementAst) continue;
            if (node is PipelineAst { Parent: ParenExpressionAst or SubExpressionAst }) continue;
            // statements inside a class body are not breakpoint-able in Windows PowerShell 5.1
            if (InsideType(node)) continue;
            lines.Add(node.Extent.StartLineNumber);
        }
        return lines.ToList();
    }

    private static bool InsideType(Ast a)
    {
        for (var p = a.Parent; p != null; p = p.Parent) if (p is TypeDefinitionAst) return true;
        return false;
    }

    /// <summary>A Pester block or test (Describe / Context / It) in a test file.</summary>
    public sealed record PesterBlock(string Kind, string Name, int Line, int EndLine, int Depth);

    /// <summary>Describe / Context / It blocks of a Pester test file (for the ▶ marks in the editor).</summary>
    public static List<PesterBlock> PesterBlocks(string text)
    {
        var ast = Parser.ParseInput(text ?? "", out _, out _);
        var result = new List<PesterBlock>();
        foreach (CommandAst c in ast.FindAll(a => a is CommandAst, true))
        {
            var name = c.GetCommandName();
            if (name == null) continue;
            string? kind = name.ToLowerInvariant() switch { "describe" => "Describe", "context" => "Context", "it" => "It", _ => null };
            if (kind == null || !c.CommandElements.OfType<ScriptBlockExpressionAst>().Any()) continue;
            string title = c.CommandElements.Skip(1).OfType<StringConstantExpressionAst>().FirstOrDefault()?.Value
                           ?? c.CommandElements.Skip(1).OfType<ExpandableStringExpressionAst>().FirstOrDefault()?.Value
                           ?? "";
            int depth = 0;
            for (var p = c.Parent; p != null; p = p.Parent)
                if (p is CommandAst pc && pc.GetCommandName() is { } n && (n.Equals("Describe", StringComparison.OrdinalIgnoreCase) || n.Equals("Context", StringComparison.OrdinalIgnoreCase)))
                    depth++;
            result.Add(new PesterBlock(kind, title, c.Extent.StartLineNumber, c.Extent.EndLineNumber, depth));
        }
        return result.OrderBy(b => b.Line).ToList();
    }

    /// <summary>True for files that contain Pester tests (name *.Tests.ps1 or Describe/It blocks).</summary>
    public static bool IsPesterFile(string? path, string text)
    {
        if (path != null && path.EndsWith(".Tests.ps1", StringComparison.OrdinalIgnoreCase)) return true;
        return PesterBlocks(text).Any(b => b.Kind == "It");
    }
}
