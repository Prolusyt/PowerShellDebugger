using System.Management.Automation.Language;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD7001–PSD7007: loops and control flow.</summary>
internal static class ControlFlowRules
{
    public static void Run(AnalysisContext ctx)
    {
        var root = ctx.Script.Ast;

        foreach (var loop in root.FindAll(a => a is LoopStatementAst, true).Cast<LoopStatementAst>())
        {
            if (loop is ForEachStatementAst) continue;
            var cond = loop.Condition;
            bool exits = HasExit(loop.Body, loop);

            // PSD7001: endless loop
            bool alwaysTrue = cond == null || IsTrueConstant(cond);
            if (alwaysTrue && !exits)
            {
                var head = loop.Extent.Text.Split('\n')[0].TrimEnd('\r', '{', ' ');
                ctx.Report("PSD7001", loop.Extent.StartOffset, loop.Extent.StartOffset + head.Length, A(("loop", TextUtil.Shorten(head, 60))));
                continue;
            }

            // PSD7002: condition variables never change inside the loop
            if (cond != null && loop is WhileStatementAst or DoWhileStatementAst or DoUntilStatementAst && !exits)
            {
                var condVars = Variables(cond).Select(v => v.VariablePath.UserPath)
                    .Where(n => !VariableRules.Automatic.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                bool dynamicCondition = cond.Find(a => a is CommandAst or InvokeMemberExpressionAst or MemberExpressionAst, true) != null;
                if (condVars.Count > 0 && !dynamicCondition)
                {
                    var assigned = AssignedVariables(loop.Body);
                    // a function called in the loop may change script variables
                    bool callsFunction = loop.Body.FindAll(a => a is CommandAst c && c.GetCommandName() is { } n && ctx.Functions.ContainsKey(n), true).Any();
                    if (!condVars.Any(assigned.Contains) && !callsFunction)
                    {
                        var v = condVars[0];
                        var edits = new List<TextEdit>();
                        // typical counter loop "while ($i -le 5)": offer "$i = $i + 1" as the last statement of the body
                        if (cond is PipelineAst { PipelineElements.Count: 1 } pl && pl.PipelineElements[0] is CommandExpressionAst { Expression: BinaryExpressionAst bin }
                            && bin.Left is VariableExpressionAst lv && IsRelational(bin.Operator))
                        {
                            var last = loop.Body.Statements.LastOrDefault();
                            if (last != null)
                            {
                                bool up = bin.Operator is TokenKind.Ilt or TokenKind.Ile or TokenKind.Clt or TokenKind.Cle;
                                if (loop is DoUntilStatementAst) up = !up;
                                var indent = Indent(ctx.Script.GetLine(last.Extent.StartLineNumber));
                                var name = lv.Extent.Text;
                                var nl = ctx.Script.Text.Contains("\r\n") ? "\r\n" : "\n";
                                edits.Add(AnalysisContext.Insert(last.Extent.EndOffset, nl + indent + name + " = " + name + (up ? " + 1" : " - 1")));
                            }
                        }
                        ctx.Report("PSD7002", cond.Extent, A(("names", string.Join(", ", condVars.Select(n => "$" + n))), ("name", "$" + v)), edits);
                    }
                }
            }

            if (loop is ForStatementAst f) CheckFor(ctx, f);
        }

        // PSD7004: unreachable code after return / exit / throw / break / continue
        foreach (var block in root.FindAll(a => a is StatementBlockAst or NamedBlockAst, true))
        {
            var statements = block is StatementBlockAst sb ? sb.Statements : ((NamedBlockAst)block).Statements;
            for (int i = 0; i < statements.Count - 1; i++)
            {
                var st = statements[i];
                if (st is not (ReturnStatementAst or ExitStatementAst or ThrowStatementAst or BreakStatementAst or ContinueStatementAst)) continue;
                var next = statements[i + 1];
                if (next is FunctionDefinitionAst) continue;
                var keyword = st.Extent.Text.Split(' ', '\t', '\r', '\n')[0];
                ctx.Report("PSD7004", next.Extent.StartOffset, statements[^1].Extent.EndOffset,
                    A(("keyword", keyword), ("line", st.Extent.StartLineNumber.ToString()), ("statement", TextUtil.Shorten(st.Extent.Text, 40))),
                    st is ReturnStatementAst { Pipeline: null } or ExitStatementAst { Pipeline: null } ? new[] { RemoveLine(ctx, st) } : null);
                break;
            }
        }

        // PSD7007: exit inside a function
        foreach (var ex in root.FindAll(a => a is ExitStatementAst, true).Cast<ExitStatementAst>())
        {
            var fn = ex.Parent;
            while (fn != null && fn is not FunctionDefinitionAst) fn = fn.Parent;
            if (fn is FunctionDefinitionAst fd)
                ctx.Report("PSD7007", ex.Extent, A(("function", fd.Name)), new[] { AnalysisContext.Replace(ex.Extent, ex.Pipeline == null ? "return" : "return " + ex.Pipeline.Extent.Text) });
        }
    }

    private static bool IsTrueConstant(PipelineBaseAst cond)
    {
        var e = (cond as PipelineAst)?.GetPureExpression();
        return e is VariableExpressionAst v && v.VariablePath.UserPath.Equals("true", StringComparison.OrdinalIgnoreCase)
            || e is ConstantExpressionAst { Value: int i } && i != 0;
    }

    /// <summary>Does the loop body contain break/return/exit/throw that leaves this loop?</summary>
    private static bool HasExit(Ast body, LoopStatementAst loop)
    {
        foreach (var a in body.FindAll(x => x is BreakStatementAst or ReturnStatementAst or ExitStatementAst or ThrowStatementAst, true))
        {
            if (a is BreakStatementAst br)
            {
                if (br.Label != null) return true;
                // a break inside a nested loop or switch only leaves that one
                bool nested = false;
                for (var p = a.Parent; p != null && p != loop; p = p.Parent)
                    if (p is LoopStatementAst or SwitchStatementAst) { nested = true; break; }
                if (!nested) return true;
                continue;
            }
            // return inside a nested script block (ForEach-Object { return }) does not leave the loop
            bool inScriptBlock = false;
            for (var p = a.Parent; p != null && p != loop; p = p.Parent)
                if (p is ScriptBlockExpressionAst) { inScriptBlock = true; break; }
            if (!inScriptBlock) return true;
        }
        // calls that end the script
        return body.FindAll(x => x is CommandAst c && Is(c.GetCommandName(), "Exit-PSHostProcess", "Stop-Process") && c.Extent.Text.Contains("$PID", StringComparison.OrdinalIgnoreCase), true).Any();
    }

    private static void CheckFor(AnalysisContext ctx, ForStatementAst f)
    {
        if (f.Condition is not PipelineAst { PipelineElements.Count: 1 } cp || cp.PipelineElements[0] is not CommandExpressionAst { Expression: BinaryExpressionAst cond }) return;
        if (cond.Left is not VariableExpressionAst condVar) return;
        var name = condVar.VariablePath.UserPath;

        // PSD7003: the iterator changes another variable or goes in the wrong direction
        if (f.Iterator is PipelineAst { PipelineElements.Count: 1 } ip && ip.PipelineElements[0] is CommandExpressionAst ice)
        {
            string? iterVar = null; int direction = 0;
            if (ice.Expression is UnaryExpressionAst u && u.Child is VariableExpressionAst uv)
            {
                iterVar = uv.VariablePath.UserPath;
                direction = u.TokenKind is TokenKind.PlusPlus or TokenKind.PostfixPlusPlus ? 1 : u.TokenKind is TokenKind.MinusMinus or TokenKind.PostfixMinusMinus ? -1 : 0;
            }
            else if (f.Iterator is AssignmentStatementAst ia && TypeInference.AssignedName(ia.Left) is { } an)
            {
                iterVar = an;
                direction = ia.Operator == TokenKind.PlusEquals ? 1 : ia.Operator == TokenKind.MinusEquals ? -1 : 0;
            }
            if (f.Iterator is AssignmentStatementAst ia2 && TypeInference.AssignedName(ia2.Left) is { } an2)
            {
                iterVar = an2;
                direction = ia2.Operator == TokenKind.PlusEquals ? 1 : ia2.Operator == TokenKind.MinusEquals ? -1 : 0;
                if (ia2.Operator == TokenKind.Equals && ia2.Right is CommandExpressionAst { Expression: BinaryExpressionAst rb } && rb.Left is VariableExpressionAst rbv
                    && rbv.VariablePath.UserPath.Equals(an2, StringComparison.OrdinalIgnoreCase))
                    direction = rb.Operator == TokenKind.Plus ? 1 : rb.Operator == TokenKind.Minus ? -1 : 0;
            }
            if (iterVar != null)
            {
                var iterExtent = f.Iterator!.Extent;
                if (!iterVar.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    var text = iterExtent.Text;
                    int idx = text.IndexOf("$" + iterVar, StringComparison.OrdinalIgnoreCase);
                    var edits = idx >= 0 ? new[] { new TextEdit(iterExtent.StartOffset + idx + 1, iterVar.Length, name) } : null;
                    ctx.Report("PSD7003", iterExtent, A(("cond", "$" + name), ("iter", "$" + iterVar), ("code", text), ("variant", "otherVariable")), edits);
                }
                else
                {
                    bool upward = cond.Operator is TokenKind.Ilt or TokenKind.Ile or TokenKind.Clt or TokenKind.Cle;
                    bool downward = cond.Operator is TokenKind.Igt or TokenKind.Ige or TokenKind.Cgt or TokenKind.Cge;
                    if ((upward && direction < 0) || (downward && direction > 0))
                    {
                        string fix = f.Iterator is PipelineAst && ice.Expression is UnaryExpressionAst ? "$" + name + (upward ? "++" : "--") : "";
                        ctx.Report("PSD7003", iterExtent, A(("cond", cond.Extent.Text), ("iter", iterExtent.Text), ("code", iterExtent.Text),
                                ("direction", upward ? "++" : "--"), ("variant", "direction")),
                            fix.Length > 0 ? new[] { AnalysisContext.Replace(iterExtent, fix) } : null);
                    }
                }
            }
        }

        // PSD7005: -le $array.Count while indexing $array[$i]
        if (cond.Right is MemberExpressionAst { Member: StringConstantExpressionAst cm } countExpr && Is(cm.Value, "Count", "Length"))
        {
            var arrayText = countExpr.Expression.Extent.Text;
            bool indexes = f.Body.Find(a => a is IndexExpressionAst ie && ie.Target.Extent.Text.Equals(arrayText, StringComparison.OrdinalIgnoreCase)
                && ie.Index is VariableExpressionAst iv && iv.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase), true) != null;
            if (indexes && cond.Operator is TokenKind.Ile or TokenKind.Cle)
            {
                var opExt = cond.ErrorPosition;
                ctx.Report("PSD7005", cond.Extent, A(("name", "$" + name), ("array", arrayText), ("count", countExpr.Extent.Text)),
                    new[] { new TextEdit(opExt.StartOffset, opExt.EndOffset - opExt.StartOffset, "-lt") });
            }
            // PSD7006: starts at 1
            if (indexes && f.Initializer is AssignmentStatementAst init && init.Right is CommandExpressionAst { Expression: ConstantExpressionAst { Value: 1 } } one)
            {
                ctx.Report("PSD7006", init.Extent, A(("name", "$" + name), ("array", arrayText)),
                    new[] { AnalysisContext.Replace(one.Extent, "0") });
            }
        }
    }
}
