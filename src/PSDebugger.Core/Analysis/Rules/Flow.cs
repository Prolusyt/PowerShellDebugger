using System.Globalization;
using System.Management.Automation.Language;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Small data-flow helpers for the task and logic rules: which command produced the objects in a
/// variable or in $_, constant numbers, enclosing loops, and edits that move a whole statement.
/// </summary>
internal static class Flow
{
    /// <summary>Stages that pass the objects through unchanged (for "who produced these objects?").</summary>
    private static readonly string[] PassThrough = { "Where-Object", "Sort-Object", "Tee-Object", "Out-GridView" };

    /// <summary>
    /// The command at the start of the pipeline that produced the objects in <paramref name="e"/>:
    /// follows $_ to its pipeline, variables to their last assignment and foreach loop variables to their collection.
    /// </summary>
    public static CommandAst? Producer(AnalysisContext ctx, ExpressionAst? e, int depth = 0)
    {
        if (e == null || depth > 6) return null;
        switch (e)
        {
            case VariableExpressionAst v when v.VariablePath.UserPath is "_" or "PSItem":
            {
                for (var a = v.Parent; a != null; a = a.Parent)
                {
                    if (a is ScriptBlockExpressionAst sbe)
                    {
                        var cmd = TypeInference.EnclosingCommand(sbe);
                        if (cmd?.Parent is PipelineAst p && p.PipelineElements.IndexOf(cmd) is var idx and > 0)
                            return FirstCommand(ctx, p, idx, depth);
                        return null;
                    }
                    if (a is FunctionDefinitionAst) return null;
                }
                return null;
            }
            case VariableExpressionAst v:
            {
                var name = v.VariablePath.UserPath;
                for (var a = v.Parent; a != null; a = a.Parent)
                    if (a is ForEachStatementAst fe && fe.Variable.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase)
                        && fe.Body.Extent.StartOffset <= v.Extent.StartOffset && v.Extent.EndOffset <= fe.Body.Extent.EndOffset)
                        return fe.Condition is PipelineAst cp ? FirstCommand(ctx, cp, cp.PipelineElements.Count, depth) : null;
                var asg = LastAssignment(ctx, v);
                return asg?.Right is PipelineAst rp ? FirstCommand(ctx, rp, rp.PipelineElements.Count, depth) : null;
            }
            case IndexExpressionAst ix: return Producer(ctx, ix.Target, depth + 1);
            case ParenExpressionAst { Pipeline: PipelineAst pp }: return FirstCommand(ctx, pp, pp.PipelineElements.Count, depth);
            case ArrayExpressionAst { SubExpression.Statements: [PipelineAst ap] }: return FirstCommand(ctx, ap, ap.PipelineElements.Count, depth);
            case SubExpressionAst { SubExpression.Statements: [PipelineAst sp] }: return FirstCommand(ctx, sp, sp.PipelineElements.Count, depth);
            default: return null;
        }
    }

    /// <summary>The producing command of the first <paramref name="stages"/> stages (skipping filters and sorting).</summary>
    private static CommandAst? FirstCommand(AnalysisContext ctx, PipelineAst p, int stages, int depth)
    {
        for (int i = Math.Min(stages, p.PipelineElements.Count) - 1; i >= 0; i--)
        {
            var el = p.PipelineElements[i];
            if (el is CommandExpressionAst ce) return i == 0 ? Producer(ctx, ce.Expression, depth + 1) : null;
            if (el is not CommandAst c) return null;
            var n = CanonicalName(ctx, c);
            if (Is(n, PassThrough) || Is(n, "Select-Object") && !SelectsProperties(c)) continue;
            return c;
        }
        return null;
    }

    /// <summary>Select-Object with a property list or -ExpandProperty (creates new objects), not only -First/-Last/-Skip/-Unique.</summary>
    public static bool SelectsProperties(CommandAst sel)
    {
        var els = sel.CommandElements;
        for (int j = 1; j < els.Count; j++)
        {
            if (els[j] is CommandParameterAst cp)
            {
                if (cp.ParameterName.StartsWith("Prop", StringComparison.OrdinalIgnoreCase) || cp.ParameterName.StartsWith("Exp", StringComparison.OrdinalIgnoreCase)
                    || cp.ParameterName.StartsWith("Excl", StringComparison.OrdinalIgnoreCase)) return true;
                if (cp.Argument == null && !Is(cp.ParameterName, "Unique", "Wait", "CaseInsensitive")) j++;   // skip the value of -First 10
                continue;
            }
            return true;   // positional argument = -Property
        }
        return false;
    }

    /// <summary>The last plain assignment (=) to the variable before its use, in the same scope.</summary>
    public static AssignmentStatementAst? LastAssignment(AnalysisContext ctx, VariableExpressionAst v)
    {
        var scope = TypeInference.ScopeOf(v);
        var name = v.VariablePath.UserPath;
        AssignmentStatementAst? last = null;
        foreach (var asg in scope.FindAll(x => x is AssignmentStatementAst, true).Cast<AssignmentStatementAst>())
        {
            if (TypeInference.ScopeOf(asg) != scope || asg.Extent.StartOffset > v.Extent.StartOffset) continue;
            if (asg.Extent.StartOffset <= v.Extent.StartOffset && v.Extent.EndOffset <= asg.Extent.EndOffset) continue;
            if (TypeInference.AssignedName(asg.Left)?.Equals(name, StringComparison.OrdinalIgnoreCase) != true) continue;
            if (last == null || asg.Extent.StartOffset > last.Extent.StartOffset) last = asg;
        }
        return last?.Operator == TokenKind.Equals ? last : null;
    }

    /// <summary>All assignments (any operator) to a variable name in the whole script.</summary>
    public static List<AssignmentStatementAst> Assignments(Ast root, string name) =>
        root.FindAll(x => x is AssignmentStatementAst a && TypeInference.AssignedName(a.Left)?.Equals(name, StringComparison.OrdinalIgnoreCase) == true, true)
            .Cast<AssignmentStatementAst>().ToList();

    /// <summary>True when the variable also gets values in other ways than "=": as a foreach loop variable, a parameter,
    /// through Set-Variable/New-Variable or a common parameter such as -OutVariable. Rules that treat "assigned once"
    /// as "has this one fixed value" must check this too.</summary>
    public static bool HasOtherWriters(Ast root, string name)
    {
        bool Is(string? n) => n != null && n.Equals(name, StringComparison.OrdinalIgnoreCase);
        return root.Find(x => x switch
        {
            ForEachStatementAst f => Is(f.Variable.VariablePath.UserPath),
            ParameterAst p => Is(p.Name.VariablePath.UserPath),
            CommandParameterAst cp when cp.ParameterName.Equals("OutVariable", StringComparison.OrdinalIgnoreCase)
                || cp.ParameterName.Equals("ov", StringComparison.OrdinalIgnoreCase)
                || cp.ParameterName.Equals("PipelineVariable", StringComparison.OrdinalIgnoreCase)
                || cp.ParameterName.Equals("pv", StringComparison.OrdinalIgnoreCase)
                || cp.ParameterName.Equals("ErrorVariable", StringComparison.OrdinalIgnoreCase)
                || cp.ParameterName.Equals("ev", StringComparison.OrdinalIgnoreCase) =>
                Is((cp.Argument as StringConstantExpressionAst)?.Value) || cp.Parent is CommandAst c && NextArgument(c, cp) is StringConstantExpressionAst { Value: var v } && Is(v.TrimStart('+')),
            CommandAst c when c.GetCommandName() is { } cn && (cn.Equals("Set-Variable", StringComparison.OrdinalIgnoreCase) || cn.Equals("New-Variable", StringComparison.OrdinalIgnoreCase)
                || cn.Equals("sv", StringComparison.OrdinalIgnoreCase)) =>
                c.CommandElements.Skip(1).OfType<StringConstantExpressionAst>().Any(s => Is(s.Value)),
            _ => false,
        }, true) != null;
    }

    private static CommandElementAst? NextArgument(CommandAst c, CommandParameterAst p)
    {
        int i = c.CommandElements.IndexOf(p);
        return i >= 0 && i + 1 < c.CommandElements.Count ? c.CommandElements[i + 1] : null;
    }

    /// <summary>Constant whole number: 10, -1, 1MB, (2 * 8), [int]5 – null if not constant (or too large for a long).</summary>
    public static long? Int(ExpressionAst? e)
    {
        try { return IntCore(e); }
        catch (OverflowException) { return null; }
    }

    private static long? IntCore(ExpressionAst? e) => e switch
    {
        ConstantExpressionAst { Value: int i } => i,
        ConstantExpressionAst { Value: long l } => l,
        ConstantExpressionAst { Value: double d } when d == Math.Floor(d) && Math.Abs(d) < 1e15 => (long)d,
        UnaryExpressionAst { TokenKind: TokenKind.Minus } u when IntCore(u.Child) is { } x => checked(-x),
        UnaryExpressionAst { TokenKind: TokenKind.Plus } u => IntCore(u.Child),
        ParenExpressionAst { Pipeline: PipelineAst { PipelineElements: [CommandExpressionAst ce] } } => IntCore(ce.Expression),
        ConvertExpressionAst c => IntCore(c.Child),
        BinaryExpressionAst b when IntCore(b.Left) is { } x && IntCore(b.Right) is { } y => b.Operator switch
        {
            TokenKind.Plus => checked(x + y), TokenKind.Minus => checked(x - y), TokenKind.Multiply => checked(x * y),
            TokenKind.Divide when y != 0 && y != -1 && x % y == 0 => x / y,
            TokenKind.Divide when y == -1 => checked(-x),
            _ => null
        },
        StringConstantExpressionAst s when long.TryParse(s.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) => p,
        _ => null
    };

    public static bool IsInside(Ast node, Ast container) =>
        container.Extent.StartOffset <= node.Extent.StartOffset && node.Extent.EndOffset <= container.Extent.EndOffset && node != container;

    /// <summary>Innermost loop (for, foreach, while, do) that contains the node, not crossing functions or script blocks.</summary>
    public static LoopStatementAst? EnclosingLoop(Ast node, bool crossScriptBlocks = false)
    {
        for (var a = node.Parent; a != null; a = a.Parent)
        {
            if (a is LoopStatementAst l) return l;
            if (a is FunctionDefinitionAst) return null;
            if (!crossScriptBlocks && a is ScriptBlockExpressionAst) return null;
        }
        return null;
    }

    /// <summary>Is the node inside the try block (not the catch) of a try statement?</summary>
    public static bool InsideTry(Ast node)
    {
        for (var a = node.Parent; a != null; a = a.Parent)
        {
            if (a is TryStatementAst t && t.CatchClauses.Count > 0 && IsInside(node, t.Body)) return true;
            if (a is FunctionDefinitionAst) return false;
        }
        return false;
    }

    public static string NewLine(AnalysisContext ctx) => ctx.Script.Text.Contains("\r\n") ? "\r\n" : "\n";

    public static string IndentOf(AnalysisContext ctx, Ast a) => Indent(ctx.Script.GetLine(a.Extent.StartLineNumber));

    /// <summary>Edits that move a statement (on its own line) to just before <paramref name="target"/>, keeping the target's indentation.</summary>
    public static List<TextEdit>? MoveBefore(AnalysisContext ctx, StatementAst st, Ast target)
    {
        if (!OnOwnLines(ctx, st)) return null;
        int at = ctx.Script.LineStartOffset(target.Extent.StartLineNumber);
        return new List<TextEdit>
        {
            RemoveLine(ctx, st),
            new(at, 0, IndentOf(ctx, target) + st.Extent.Text + NewLine(ctx)),
        };
    }

    /// <summary>Edits that move a statement to the start of a loop body (after the opening brace).</summary>
    public static List<TextEdit>? MoveIntoBody(AnalysisContext ctx, IEnumerable<StatementAst> statements, LoopStatementAst loop)
    {
        var list = statements.ToList();
        if (list.Count == 0 || list.Any(s => !OnOwnLines(ctx, s))) return null;
        var body = loop.Body;
        var first = body.Statements.FirstOrDefault();
        var indent = first != null ? IndentOf(ctx, first) : IndentOf(ctx, loop) + "    ";
        var edits = list.Select(s => RemoveLine(ctx, s)).ToList();
        var text = string.Concat(list.Select(s => NewLine(ctx) + indent + s.Extent.Text));
        edits.Add(new TextEdit(body.Extent.StartOffset + 1, 0, text));
        return edits;
    }

    /// <summary>The statement is the only code on its line(s).</summary>
    public static bool OnOwnLines(AnalysisContext ctx, Ast st)
    {
        var s = ctx.Script;
        int start = s.LineStartOffset(st.Extent.StartLineNumber);
        int end = st.Extent.EndLineNumber < s.Lines.Length ? s.LineStartOffset(st.Extent.EndLineNumber + 1) : s.Text.Length;
        var text = s.Text[start..end];
        int hash = text.IndexOf('#', st.Extent.EndOffset - start);
        if (hash >= 0) text = text[..hash];
        return text.Trim() == st.Extent.Text.Trim();
    }

    /// <summary>Replace the text inside a quoted string constant (offset of the value inside the quotes), null when escapes make it unsafe.</summary>
    public static int? ValueOffset(StringConstantExpressionAst s)
    {
        var t = s.Extent.Text;
        if (s.StringConstantType == StringConstantType.BareWord) return t == s.Value ? s.Extent.StartOffset : null;
        if (s.StringConstantType is StringConstantType.SingleQuoted or StringConstantType.DoubleQuoted && t.Length >= 2 && t[1..^1] == s.Value)
            return s.Extent.StartOffset + 1;
        return null;
    }

    /// <summary>Static text of a string or an expandable string whose variables have a static value (parameter default / single assignment).</summary>
    public static string? ExpandStatic(AnalysisContext ctx, ExpressionAst? e)
    {
        if (e is ExpandableStringExpressionAst x)
        {
            var text = x.Value;
            foreach (var n in x.NestedExpressions.OrderByDescending(n => n.Extent.StartOffset))
            {
                if (n is not VariableExpressionAst v) return null;
                var val = StaticString(ctx, v);
                if (val == null) return null;
                var raw = n.Extent.Text;
                int idx = text.LastIndexOf(raw, StringComparison.Ordinal);
                if (idx < 0) return null;
                text = text[..idx] + val + text[(idx + raw.Length)..];
            }
            return text;
        }
        return StaticString(ctx, e);
    }
}
