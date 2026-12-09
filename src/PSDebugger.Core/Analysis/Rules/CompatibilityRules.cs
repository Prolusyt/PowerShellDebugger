using System.Management.Automation.Language;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD9001–PSD9004: differences between Windows PowerShell 5.1 and PowerShell 7.</summary>
internal static class CompatibilityRules
{
    private static readonly string[] EncodingWriters = { "Out-File", "Set-Content", "Add-Content", "Export-Csv" };

    public static void Run(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var raw = cmd.GetCommandName();
            if (raw == null || ctx.Functions.ContainsKey(raw)) continue;
            var in51 = ctx.Db.Get(raw, CommandDatabase.V51);
            var in7 = ctx.Db.Get(raw, CommandDatabase.V7);
            var head = cmd.CommandElements[0].Extent;

            if (in51 == null && in7 != null && ctx.Targets51 && ctx.Db.LoadedSources.Count > 0)
            {
                ctx.Report("PSD9001", head, A(("command", in7.Name), ("item", in7.Name), ("variant", "")),
                    severity: ctx.Targets7 ? Severity.Warning : Severity.Error);
                continue;
            }
            if (in7 == null && in51 != null && ctx.Targets7
                && ctx.Db.ResolveAlias(raw, CommandDatabase.V51) is { } aliasTarget && ctx.Db.Get(aliasTarget, CommandDatabase.V7) is { } full7)
            {
                // only the alias is missing in PowerShell 7 (curl, wget, sc): the full name works in both versions
                ctx.Report("PSD9002", head, A(("command", full7.Name), ("alias", raw), ("variant", "alias")),
                    new[] { AnalysisContext.Replace(head, full7.Name) },
                    severity: ctx.Targets51 ? Severity.Information : Severity.Warning);
                continue;
            }
            if (in7 == null && in51 != null && ctx.Targets7)
            {
                ctx.Report("PSD9002", head, A(("command", in51.Name)),
                    severity: ctx.Targets51 ? Severity.Information : Severity.Error);
                continue;
            }

            var meta = in51 ?? in7;
            if (meta == null) continue;
            var args = CommandArgs.Bind(cmd, ctx.Resolve(raw));

            // ForEach-Object -Parallel
            if (ctx.Targets51 && meta.Name == "ForEach-Object" && args.Has("Parallel") && in51?.Parameters?.Any(p => p.Name == "Parallel") != true)
                ctx.Report("PSD9001", head, A(("command", meta.Name), ("item", "-Parallel"), ("variant", "parameter")));

            // PSD9003: default encoding differs
            if (Is(meta.Name, EncodingWriters) && !args.Has("Encoding") && !args.HasSplat && ctx.Targets51 && ctx.Targets7)
                ctx.Report("PSD9003", head, A(("command", meta.Name)), new[] { AnalysisContext.Insert(cmd.Extent.EndOffset, " -Encoding UTF8") });
        }

        // '>' redirection writes UTF-16 in 5.1 and UTF-8 in 7
        if (ctx.Targets51 && ctx.Targets7)
            foreach (var red in ctx.Script.FindAll<FileRedirectionAst>())
                if (red.FromStream == RedirectionStream.Output && !red.Location.Extent.Text.StartsWith('=') && !InCondition(red))
                    ctx.Report("PSD9003", red.Extent, A(("command", red.Append ? ">>" : ">"), ("variant", "redirect")));

        // PSD9004: PowerShell-7-only syntax
        if (ctx.Targets51)
        {
            foreach (var t in ctx.Script.Tokens)
            {
                string? what = t.Kind switch
                {
                    TokenKind.AndAnd => "&&", TokenKind.OrOr => "||", TokenKind.QuestionQuestion => "??", TokenKind.QuestionQuestionEquals => "??=",
                    TokenKind.QuestionDot => "?.", TokenKind.QuestionLBracket => "?[", _ => null
                };
                if (what == null) continue;
                if (what is "&&" or "||" && ctx.Findings.Any(f => f.RuleId == "PSD1008" && f.StartOffset == t.Extent.StartOffset)) continue;
                ctx.Report("PSD9004", t.Extent, A(("syntax", what), ("variant", what.TrimEnd('=') switch { "&&" or "||" => "chain", "??" => "coalesce", _ => "nullConditional" })),
                    severity: ctx.Targets7 ? Severity.Warning : Severity.Error);
            }
            foreach (var tern in ctx.Script.FindAll<TernaryExpressionAst>())
            {
                var ifElse = "if (" + tern.Condition.Extent.Text + ") { " + tern.IfTrue.Extent.Text + " } else { " + tern.IfFalse.Extent.Text + " }";
                bool canRewrite = tern.Parent is CommandExpressionAst { Parent: PipelineAst { Parent: AssignmentStatementAst } };
                var edits = canRewrite ? new[] { AnalysisContext.Replace(tern.Extent, ifElse) } : null;
                ctx.Report("PSD9004", tern.Extent, A(("syntax", "? :"), ("variant", "ternary"), ("ifElse", ifElse)), edits,
                    severity: ctx.Targets7 ? Severity.Warning : Severity.Error);
            }
        }
    }

    private static bool InCondition(Ast a)
    {
        for (var p = a.Parent; p != null; p = p.Parent)
        {
            if (p is IfStatementAst ifs) return ifs.Clauses.Any(c => c.Item1.Extent.StartOffset <= a.Extent.StartOffset && a.Extent.EndOffset <= c.Item1.Extent.EndOffset);
            if (p is LoopStatementAst l) return l.Condition != null && l.Condition.Extent.StartOffset <= a.Extent.StartOffset && a.Extent.EndOffset <= l.Condition.Extent.EndOffset;
        }
        return false;
    }
}
