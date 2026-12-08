using System.Management.Automation.Language;
using System.Text.RegularExpressions;

namespace PSDebugger.Core.Analysis.Rules;

internal static class RuleHelpers
{
    public static Dictionary<string, string> A(params (string Key, string Value)[] items)
    {
        var d = new Dictionary<string, string>();
        foreach (var (k, v) in items) d[k] = v ?? "";
        return d;
    }

    public static IEnumerable<CommandAst> Commands(AnalysisContext ctx) => ctx.Script.FindAll<CommandAst>();

    public static bool Is(string? a, params string[] names) => a != null && names.Any(n => n.Equals(a, StringComparison.OrdinalIgnoreCase));

    /// <summary>Canonical command name of a command invocation (alias resolved), or null for dynamic invocations.</summary>
    public static string? CanonicalName(AnalysisContext ctx, CommandAst cmd)
    {
        var n = cmd.GetCommandName();
        return n == null ? null : ctx.CanonicalName(n);
    }

    /// <summary>Static string value of an expression: constants, and variables assigned exactly one string constant.</summary>
    public static string? StaticString(AnalysisContext ctx, ExpressionAst? e, int depth = 0)
    {
        switch (e)
        {
            case StringConstantExpressionAst s: return s.Value;
            case ExpandableStringExpressionAst x when x.NestedExpressions.Count == 0: return x.Value;
            case VariableExpressionAst v when depth < 3:
            {
                var name = v.VariablePath.UserPath;
                var assigns = ctx.Script.FindAll<AssignmentStatementAst>()
                    .Where(a => TypeInference.AssignedName(a.Left)?.Equals(name, StringComparison.OrdinalIgnoreCase) == true).ToList();
                if (assigns.Count == 1 && assigns[0].Right is CommandExpressionAst ce) return StaticString(ctx, ce.Expression, depth + 1);
                if (assigns.Count == 0)
                {
                    var p = TypeInference.FindParameter(TypeInference.ScopeOf(v), name);
                    if (p?.DefaultValue != null) return StaticString(ctx, p.DefaultValue, depth + 1);
                }
                return null;
            }
            default: return null;
        }
    }

    /// <summary>Statement list that directly contains the node (for "next statement" checks).</summary>
    public static bool IsInsideLoop(Ast node, Ast stop)
    {
        for (var a = node.Parent; a != null && a != stop; a = a.Parent)
            if (a is LoopStatementAst or SwitchStatementAst) return true;
        return false;
    }

    public static bool UsesDollarUnderscore(Ast a) =>
        a.Find(x => x is VariableExpressionAst v && (v.VariablePath.UserPath == "_" || v.VariablePath.UserPath.Equals("PSItem", StringComparison.OrdinalIgnoreCase)), true) != null;

    public static IEnumerable<VariableExpressionAst> Variables(Ast a) =>
        a.FindAll(x => x is VariableExpressionAst, true).Cast<VariableExpressionAst>();

    /// <summary>Names of variables assigned (=, +=, ++, --) inside the node.</summary>
    public static HashSet<string> AssignedVariables(Ast a)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asg in a.FindAll(x => x is AssignmentStatementAst, true).Cast<AssignmentStatementAst>())
        {
            if (TypeInference.AssignedName(asg.Left) is { } n) set.Add(n);
            if (asg.Left is ArrayLiteralAst al)
                foreach (var el in al.Elements) if (TypeInference.AssignedName(el) is { } m) set.Add(m);
        }
        foreach (var u in a.FindAll(x => x is UnaryExpressionAst, true).Cast<UnaryExpressionAst>())
            if (u.TokenKind is TokenKind.PlusPlus or TokenKind.MinusMinus or TokenKind.PostfixPlusPlus or TokenKind.PostfixMinusMinus
                && u.Child is VariableExpressionAst v)
                set.Add(v.VariablePath.UserPath);
        foreach (var conv in a.FindAll(x => x is ConvertExpressionAst c && c.Type.TypeName.Name.Equals("ref", StringComparison.OrdinalIgnoreCase), true).Cast<ConvertExpressionAst>())
            if (conv.Child is VariableExpressionAst rv) set.Add(rv.VariablePath.UserPath);
        foreach (var cmd in a.FindAll(x => x is CommandAst, true).Cast<CommandAst>())
            foreach (var name in VariablesDefinedByCommand(cmd)) set.Add(name);
        return set;
    }

    /// <summary>Variables created by -OutVariable/-ErrorVariable/..., Set-Variable/New-Variable, and $Matches after -match.</summary>
    public static IEnumerable<string> VariablesDefinedByCommand(CommandAst cmd)
    {
        var els = cmd.CommandElements;
        var cmdName = cmd.GetCommandName();
        for (int i = 1; i < els.Count; i++)
        {
            if (els[i] is not CommandParameterAst cp) continue;
            var pn = cp.ParameterName;
            bool varParam = Regex.IsMatch(pn, "^(OutVariable|ov|ErrorVariable|ev|WarningVariable|wv|InformationVariable|iv|PipelineVariable|pv)$", RegexOptions.IgnoreCase)
                || (Is(cmdName, "Set-Variable", "New-Variable", "sv", "set") && Regex.IsMatch(pn, "^N(a(me?)?)?$", RegexOptions.IgnoreCase));
            if (!varParam) continue;
            var arg = cp.Argument ?? (i + 1 < els.Count ? els[i + 1] as ExpressionAst : null);
            if (arg is StringConstantExpressionAst s) yield return s.Value.TrimStart('+');
        }
        if (Is(cmdName, "Set-Variable", "New-Variable", "sv", "set") && els.Count > 1 && els[1] is StringConstantExpressionAst first)
            yield return first.Value;
    }

    public static string Indent(string line) => new(line.TakeWhile(char.IsWhiteSpace).ToArray());

    /// <summary>Removes a whole statement line (including its line break) as a fix edit.</summary>
    public static Model.TextEdit RemoveLine(AnalysisContext ctx, Ast statement)
    {
        var s = ctx.Script;
        int line = statement.Extent.StartLineNumber;
        int start = s.LineStartOffset(line);
        int endLine = statement.Extent.EndLineNumber;
        int end = endLine < s.Lines.Length ? s.LineStartOffset(endLine + 1) : s.Text.Length;
        var text = s.Text[start..end];
        // only remove the full line(s) when nothing else is on them
        if (text.Trim() == statement.Extent.Text.Trim()) return new Model.TextEdit(start, end - start, "");
        return new Model.TextEdit(statement.Extent.StartOffset, statement.Extent.EndOffset - statement.Extent.StartOffset, "");
    }

    public static bool IsComparison(TokenKind k) => k is TokenKind.Ieq or TokenKind.Ine or TokenKind.Igt or TokenKind.Ige or TokenKind.Ilt or TokenKind.Ile
        or TokenKind.Ceq or TokenKind.Cne or TokenKind.Cgt or TokenKind.Cge or TokenKind.Clt or TokenKind.Cle;

    public static bool IsRelational(TokenKind k) => k is TokenKind.Igt or TokenKind.Ige or TokenKind.Ilt or TokenKind.Ile
        or TokenKind.Cgt or TokenKind.Cge or TokenKind.Clt or TokenKind.Cle;

    public static string OperatorText(TokenKind k) => TokenTraits.Text(k);
}
