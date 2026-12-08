using System.Management.Automation.Language;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD5001–PSD5008: pipelines, $_ and object properties.</summary>
internal static class PipelineRules
{
    private static readonly string[] FormatCommands = { "Format-Table", "Format-List", "Format-Wide", "Format-Custom" };
    private static readonly string[] FormatConsumers = { "Out-Host", "Out-String", "Out-File", "Out-Printer", "Out-Default", "Out-Null" };

    /// <summary>Common wrong property names and what is meant.</summary>
    private static readonly Dictionary<string, string[]> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Size"] = new[] { "Length", "Size" }, ["FileSize"] = new[] { "Length" }, ["Groesse"] = new[] { "Length" }, ["Größe"] = new[] { "Length" },
        ["Bytes"] = new[] { "Length" }, ["Path"] = new[] { "FullName", "Path" }, ["Date"] = new[] { "LastWriteTime", "Date" },
        ["Modified"] = new[] { "LastWriteTime" }, ["Created"] = new[] { "CreationTime" }, ["Ext"] = new[] { "Extension" },
        ["Filename"] = new[] { "Name" }, ["Memory"] = new[] { "WorkingSet64" }, ["RAM"] = new[] { "WorkingSet64" },
        ["Speicher"] = new[] { "WorkingSet64" }, ["PID"] = new[] { "Id" }, ["ProcessId"] = new[] { "Id" }, ["State"] = new[] { "Status" },
        ["Startup"] = new[] { "StartType" }, ["StartupType"] = new[] { "StartType" }, ["Load"] = new[] { "LoadPercentage" },
        ["CPU"] = new[] { "CPU", "LoadPercentage" }, ["Folder"] = new[] { "DirectoryName", "Directory" },
    };

    public static void Run(AnalysisContext ctx)
    {
        var types = ctx.Types;
        foreach (var p in ctx.Script.FindAll<PipelineAst>())
        {
            var els = p.PipelineElements;
            for (int i = 0; i < els.Count; i++)
            {
                if (els[i] is not CommandAst cmd) continue;
                var name = CanonicalName(ctx, cmd);
                if (name == null) continue;

                // PSD5001: Format-* in the middle of a pipeline
                if (Is(name, FormatCommands) && i < els.Count - 1 && els[i + 1] is CommandAst next && !Is(CanonicalName(ctx, next), FormatConsumers))
                {
                    ctx.Report("PSD5001", cmd.Extent, A(("format", name), ("next", CanonicalName(ctx, next) ?? next.Extent.Text)), CleanPipeEdit(ctx, p, i));
                }

                // PSD5007: Write-Host in a pipeline / assigned
                if (Is(name, "Write-Host"))
                {
                    bool assigned = p.Parent is AssignmentStatementAst;
                    if (i > 0)
                    {
                        // ... | Write-Host  -> drop the Write-Host stage (the objects themselves are the output)
                        int start = els[i - 1].Extent.EndOffset;
                        ctx.Report("PSD5007", cmd.Extent, A(("variant", assigned ? "assigned" : i < els.Count - 1 ? "middle" : "end")),
                            new[] { new TextEdit(start, cmd.Extent.EndOffset - start, "") });
                    }
                    else if (assigned)
                    {
                        ctx.Report("PSD5007", cmd.Extent, A(("variant", "assignedDirect")));
                    }
                }

                // PSD5002 / PSD5003: Where-Object / ForEach-Object script blocks
                if (Is(name, "Where-Object", "ForEach-Object"))
                {
                    var sbe = cmd.CommandElements.Skip(1).OfType<ScriptBlockExpressionAst>().FirstOrDefault()
                        ?? cmd.CommandElements.OfType<CommandParameterAst>().Select(cp => cp.Argument).OfType<ScriptBlockExpressionAst>().FirstOrDefault();
                    if (sbe != null)
                    {
                        if (Is(name, "Where-Object"))
                        {
                            foreach (var asg in sbe.ScriptBlock.FindAll(a => a is AssignmentStatementAst, false).Cast<AssignmentStatementAst>())
                            {
                                if (asg.Operator != TokenKind.Equals) continue;
                                var op = asg.ErrorPosition;
                                ctx.Report("PSD5002", asg.Extent, A(("left", asg.Left.Extent.Text), ("code", TextUtil.Shorten(asg.Extent.Text, 60))),
                                    new[] { new TextEdit(op.StartOffset, op.EndOffset - op.StartOffset, "-eq") });
                            }
                        }
                        if (!UsesDollarUnderscore(sbe) && i > 0 && cmd.CommandElements.OfType<CommandParameterAst>().All(cp => !Is(cp.ParameterName, "Begin", "End")))
                            ctx.Report("PSD5003", sbe.Extent, A(("command", name), ("variant", Is(name, "Where-Object") ? "" : "foreach")),
                                severity: Is(name, "Where-Object") ? null : Severity.Hint);
                    }
                }

                // -Property arguments checked against the input type
                if (i > 0 && Is(name, "Sort-Object", "Select-Object", "Measure-Object", "Group-Object", "Format-Table", "Format-List", "Where-Object"))
                    CheckPropertyArguments(ctx, p, i, cmd, name);
            }
        }

        // PSD5004 / PSD5005: member access on objects of a known type
        foreach (var mem in ctx.Script.FindAll<MemberExpressionAst>())
        {
            if (mem.Static || mem.Member is not StringConstantExpressionAst member) continue;
            if (mem.Parent is AssignmentStatementAst asg && asg.Left == mem) continue;
            var owner = types.OfExpression(mem.Expression);
            if (owner == null) continue;
            if (mem is InvokeMemberExpressionAst)
            {
                if (owner.HasMethod(member.Value) == false)
                    ReportUnknownMember(ctx, owner, member, isMethod: true);
                continue;
            }
            if (owner.HasProperty(member.Value) == false)
                ReportUnknownMember(ctx, owner, member, isMethod: false);
        }

        // PSD5006: $_ outside of a pipeline script block
        foreach (var v in ctx.Script.FindAll<VariableExpressionAst>())
        {
            if (v.VariablePath.UserPath != "_" && !v.VariablePath.UserPath.Equals("PSItem", StringComparison.OrdinalIgnoreCase)) continue;
            if (HasDollarUnderscoreContext(v)) continue;
            ctx.Report("PSD5006", v.Extent, A(("name", v.Extent.Text)));
        }

        // PSD5008: Select-Object -Property X used like a plain value
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            if (!IsComparison(bin.Operator) && bin.Operator is not (TokenKind.Plus or TokenKind.Minus or TokenKind.Multiply or TokenKind.Divide)) continue;
            foreach (var side in new[] { bin.Left, bin.Right })
                CheckSelectedValue(ctx, side, bin);
        }
    }

    private static List<TextEdit> CleanPipeEdit(AnalysisContext ctx, PipelineAst p, int index)
    {
        // remove " | Format-Table ..." (the stage and the pipe before it); for the first stage remove "Format-Table ... | "
        var els = p.PipelineElements;
        if (index == 0) return new List<TextEdit>();
        int start = els[index - 1].Extent.EndOffset;
        int end = els[index].Extent.EndOffset;
        return new List<TextEdit> { new(start, end - start, "") };
    }

    private static bool HasDollarUnderscoreContext(Ast v)
    {
        for (var a = v.Parent; a != null; a = a.Parent)
        {
            if (a is ScriptBlockExpressionAst or CatchClauseAst or SwitchStatementAst or TrapStatementAst) return true;
            if (a is NamedBlockAst nb && nb.BlockKind == TokenKind.Process) return true;
            if (a is FunctionDefinitionAst f) return f.IsFilter;
            if (a is ScriptBlockAst sb && sb.Parent is null) return false;
        }
        return false;
    }

    private static void CheckPropertyArguments(AnalysisContext ctx, PipelineAst p, int i, CommandAst cmd, string name)
    {
        var input = ctx.Types.OfPipeline(p, i);
        if (input == null) return;
        var meta = ctx.Resolve(name);
        var args = CommandArgs.Bind(cmd, meta);
        ExpressionAst? prop = args.Named("Property");
        if (prop == null && Is(name, "Where-Object"))
        {
            // simplified syntax: Where-Object Name -eq "x"  -> first positional is the property
            if (args.PositionalCount > 0 && args.Positional(0) is StringConstantExpressionAst { StringConstantType: StringConstantType.BareWord } wp
                && cmd.CommandElements.OfType<CommandParameterAst>().Any()) prop = wp;
        }
        else if (prop == null && !Is(name, "Where-Object") && args.PositionalCount > 0 && !(args.Positional(0) is ScriptBlockExpressionAst))
        {
            prop = args.Positional(0);
        }
        if (prop == null) return;
        IEnumerable<ExpressionAst> items = prop is ArrayLiteralAst al ? al.Elements : new[] { prop };
        foreach (var item in items)
        {
            if (item is not StringConstantExpressionAst sc) continue;
            if (input.HasProperty(sc.Value) == false) ReportUnknownMember(ctx, input, sc, isMethod: false, viaParameter: name);
        }
        var expand = args.Named("ExpandProperty");
        if (expand is StringConstantExpressionAst ex && input.HasProperty(ex.Value) == false)
            ReportUnknownMember(ctx, input, ex, isMethod: false, viaParameter: name);
    }

    private static void ReportUnknownMember(AnalysisContext ctx, InferredType owner, StringConstantExpressionAst member, bool isMethod, string? viaParameter = null)
    {
        var name = member.Value;
        // PSD5004: removed by Select-Object
        if (!isMethod && owner.Selected != null && owner.SelectedFrom?.HasProperty(name) == true)
        {
            ctx.Report("PSD5004", member.Extent, A(("property", name), ("selected", string.Join(", ", owner.Selected)),
                ("type", owner.SelectedFrom.DisplayName), ("source", TextUtil.Shorten(owner.Source, 80))));
            return;
        }
        var candidates = isMethod ? owner.Members?.Methods ?? new List<string>() : owner.PropertyNames.ToList();
        string? suggestion = TextUtil.Closest(name, candidates);
        if (suggestion == null && !isMethod && Synonyms.TryGetValue(name, out var syn))
            suggestion = syn.FirstOrDefault(s => candidates.Contains(s, StringComparer.OrdinalIgnoreCase));
        var exact = suggestion != null ? candidates.First(c => c.Equals(suggestion, StringComparison.OrdinalIgnoreCase)) : null;
        int textStart = member.Extent.StartOffset + (member.StringConstantType is StringConstantType.SingleQuoted or StringConstantType.DoubleQuoted ? 1 : 0);
        var some = string.Join(", ", candidates.Where(c => !c.StartsWith("PS", StringComparison.Ordinal)).Take(12));
        ctx.Report("PSD5005", member.Extent, A(("member", name), ("type", owner.DisplayName), ("suggestion", exact ?? ""), ("source", owner.Source),
                ("members", some), ("variant", (isMethod ? "method" : "property") + (exact == null ? "NoSuggestion" : ""))),
            exact != null ? new[] { new TextEdit(textStart, name.Length, exact) } : null);
    }

    private static void CheckSelectedValue(AnalysisContext ctx, ExpressionAst side, Ast usage)
    {
        var t = ctx.Types.OfExpression(side);
        if (t?.Selected == null || t.Selected.Count != 1 || side is MemberExpressionAst) return;
        var prop = t.Selected[0];
        // find the Select-Object stage to offer "-ExpandProperty"
        var edits = new List<TextEdit>();
        CommandAst? select = null;
        if (side is VariableExpressionAst v)
        {
            var asg = ctx.Script.FindAll<AssignmentStatementAst>()
                .Where(a => TypeInference.AssignedName(a.Left)?.Equals(v.VariablePath.UserPath, StringComparison.OrdinalIgnoreCase) == true && a.Extent.EndOffset <= v.Extent.StartOffset)
                .OrderByDescending(a => a.Extent.StartOffset).FirstOrDefault();
            select = (asg?.Right as PipelineAst)?.PipelineElements.LastOrDefault() as CommandAst;
        }
        else if (side is ParenExpressionAst { Pipeline: PipelineAst pp })
        {
            select = pp.PipelineElements.LastOrDefault() as CommandAst;
        }
        if (select != null)
        {
            var propParam = select.CommandElements.OfType<CommandParameterAst>().FirstOrDefault(cp => "Property".StartsWith(cp.ParameterName, StringComparison.OrdinalIgnoreCase) && cp.ParameterName.Length > 0);
            if (propParam != null) edits.Add(new TextEdit(propParam.Extent.StartOffset + 1, propParam.ParameterName.Length, "ExpandProperty"));
            else
            {
                var arg = select.CommandElements.Skip(1).OfType<StringConstantExpressionAst>().FirstOrDefault(s => s.Value.Equals(prop, StringComparison.OrdinalIgnoreCase));
                if (arg != null) edits.Add(AnalysisContext.Insert(arg.Extent.StartOffset, "-ExpandProperty "));
            }
        }
        ctx.Report("PSD5008", side.Extent, A(("name", side.Extent.Text), ("property", prop), ("usage", TextUtil.Shorten(usage.Extent.Text, 60))), edits);
    }
}
