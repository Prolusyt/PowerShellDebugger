using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;
using T = PSDebugger.Core.Analysis.TaskContext;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Which objects really flow through the pipeline:
/// PSD5011 -ExpandProperty with several properties, PSD5012 objects after Select-Object do not fit the next cmdlet,
/// PSD5013 limiting before sorting / wrong sort direction, PSD5014 Out-GridView without -PassThru,
/// PSD4008 Get-ChildItem -Name (text instead of file objects), PSD5017 "$lines[$i]" / "$(_.Name)" in strings.
/// </summary>
internal static class ObjectRules
{
    /// <summary>Parameters that take pipeline input by property name (verified with PowerShell 5.1 and 7.4).</summary>
    private static readonly Dictionary<string, string[]> ByPropertyName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Stop-Process"] = new[] { "Id", "Name", "ProcessName" },
        ["Wait-Process"] = new[] { "Id", "Name", "ProcessName" },
        ["Stop-Service"] = new[] { "Name", "ServiceName" },
        ["Start-Service"] = new[] { "Name", "ServiceName" },
        ["Restart-Service"] = new[] { "Name", "ServiceName" },
        ["Suspend-Service"] = new[] { "Name", "ServiceName" },
        ["Resume-Service"] = new[] { "Name", "ServiceName" },
        ["Set-Service"] = new[] { "Name", "ServiceName" },
    };

    private static readonly string[] OrderedProperties =
    {
        "Length", "LastWriteTime", "CreationTime", "LastAccessTime", "CPU", "WorkingSet64", "WorkingSet", "WS", "PM", "VM", "Handles", "Id", "Count",
        "Size", "FreeSpace", "Free", "Used", "StartTime", "PrivateMemorySize64", "LoadPercentage", "TimeCreated", "Sum", "Average",
    };

    public static void Run(AnalysisContext ctx)
    {
        foreach (var p in ctx.Script.FindAll<PipelineAst>())
        {
            var els = p.PipelineElements;
            for (int i = 0; i < els.Count; i++)
            {
                if (els[i] is not CommandAst cmd) continue;
                var name = CanonicalName(ctx, cmd);
                if (name == null) continue;
                if (Is(name, "Select-Object")) { ExpandSeveral(ctx, cmd); SelectedObjects(ctx, p, i, cmd); LimitBeforeSort(ctx, p, i, cmd); }
                if (Is(name, "Sort-Object")) SortDirection(ctx, p, i, cmd);
                if (Is(name, "Out-GridView")) GridWithoutPassThru(ctx, p, i, cmd);
                if (Is(name, "Get-ChildItem")) NameSwitch(ctx, cmd);
            }
        }
        Interpolation(ctx);
    }

    // ---------------------------------------------------------------- PSD5011

    private static void ExpandSeveral(AnalysisContext ctx, CommandAst sel)
    {
        var els = sel.CommandElements;
        for (int j = 1; j < els.Count; j++)
        {
            if (els[j] is not CommandParameterAst cp || !cp.ParameterName.StartsWith("Exp", StringComparison.OrdinalIgnoreCase)) continue;
            var arg = cp.Argument ?? (j + 1 < els.Count ? els[j + 1] as ExpressionAst : null);
            if (arg is not ArrayLiteralAst { Elements.Count: > 1 } al) return;
            ctx.Report("PSD5011", cp.Extent.StartOffset, arg.Extent.EndOffset, A(("properties", arg.Extent.Text), ("first", al.Elements[0].Extent.Text)),
                new[] { AnalysisContext.Replace(cp.Extent, "-Property") }, suggestion: true);
            return;
        }
    }

    // ---------------------------------------------------------------- PSD5012

    private static void SelectedObjects(AnalysisContext ctx, PipelineAst p, int i, CommandAst sel)
    {
        var props = PropertyList(sel);
        if (props == null) return;
        var els = p.PipelineElements;
        for (int k = i + 1; k < els.Count; k++)
        {
            if (els[k] is not CommandAst next) return;
            var name = CanonicalName(ctx, next);
            if (Is(name, "Where-Object", "Sort-Object", "Out-GridView") || Is(name, "Select-Object") && !Flow.SelectsProperties(next)) continue;
            if (name == null || !ByPropertyName.TryGetValue(name, out var bindable)) return;
            // given explicitly: nothing is bound from the pipeline
            if (next.CommandElements.Skip(1).Any(e => e is not CommandParameterAst) || next.CommandElements.OfType<CommandParameterAst>().Any(c => Is(c.ParameterName, "Name", "Id", "InputObject", "DisplayName"))) return;
            var hit = props.Where(x => bindable.Contains(x, StringComparer.OrdinalIgnoreCase)).ToList();
            bool onlyProperties = sel.CommandElements.Skip(1).All(e => e is not CommandParameterAst cp || cp.ParameterName.StartsWith("Prop", StringComparison.OrdinalIgnoreCase));
            var removeStage = onlyProperties && i > 0 ? new[] { new TextEdit(els[i - 1].Extent.EndOffset, sel.Extent.EndOffset - els[i - 1].Extent.EndOffset, "") } : null;
            var a = A(("command", name), ("properties", string.Join(", ", props)), ("bindable", string.Join(", ", bindable)), ("select", TextUtil.Shorten(sel.Extent.Text, 60)));
            if (hit.Count == 0)
            {
                a["variant"] = "unbound";
                ctx.Report("PSD5012", next.Extent, a, removeStage);
            }
            else if (Is(name, "Stop-Process", "Wait-Process") && !hit.Any(h => Is(h, "Id")))
            {
                a["variant"] = "nameOnly";
                ctx.Report("PSD5012", next.Extent, a, removeStage, suggestion: true);
            }
            return;
        }
    }

    /// <summary>Static property names of Select-Object A, B / -Property A, B (null with -ExpandProperty, wildcards or calculated properties).</summary>
    private static List<string>? PropertyList(CommandAst sel)
    {
        if (!Flow.SelectsProperties(sel)) return null;
        if (sel.CommandElements.OfType<CommandParameterAst>().Any(cp => cp.ParameterName.StartsWith("Exp", StringComparison.OrdinalIgnoreCase) || cp.ParameterName.StartsWith("Excl", StringComparison.OrdinalIgnoreCase))) return null;
        var args = CommandArgs.Bind(sel, null);
        var prop = sel.CommandElements.OfType<CommandParameterAst>().FirstOrDefault(cp => cp.ParameterName.StartsWith("Prop", StringComparison.OrdinalIgnoreCase)) is { } pp
            ? pp.Argument ?? (sel.CommandElements.IndexOf(pp) + 1 < sel.CommandElements.Count ? sel.CommandElements[sel.CommandElements.IndexOf(pp) + 1] as ExpressionAst : null)
            : sel.CommandElements.Skip(1).Where((e, idx) => e is ExpressionAst && !(sel.CommandElements[idx] is CommandParameterAst { Argument: null })).OfType<ExpressionAst>().FirstOrDefault();
        if (prop == null) return null;
        var names = TypeInference.PropertyNames(prop);
        if (names == null || names.Any(n => n.Contains('*'))) return null;
        return names;
    }

    // ---------------------------------------------------------------- PSD5013

    private static bool HasLimit(CommandAst sel, out string limit) =>
        (limit = sel.CommandElements.OfType<CommandParameterAst>().FirstOrDefault(cp => Is(cp.ParameterName, "First", "Last", "Fir", "Fi", "La", "Las"))?.ParameterName ?? "") != "";

    /// <summary>The (first) property a Sort-Object stage sorts by, null when it is not a plain name.</summary>
    private static string? SortProperty(CommandAst sort) =>
        sort.CommandElements.Skip(1).OfType<StringConstantExpressionAst>().FirstOrDefault()?.Value
        ?? (sort.CommandElements.OfType<CommandParameterAst>().FirstOrDefault(cp => cp.ParameterName.StartsWith("Prop", StringComparison.OrdinalIgnoreCase))?.Argument as StringConstantExpressionAst)?.Value;

    private static void LimitBeforeSort(AnalysisContext ctx, PipelineAst p, int i, CommandAst sel)
    {
        var els = p.PipelineElements;
        if (i + 1 >= els.Count || els[i + 1] is not CommandAst sort || !Is(CanonicalName(ctx, sort), "Sort-Object")) return;
        if (!HasLimit(sel, out var limit)) return;
        var around = ctx.Task.Around(p) + "\n" + ctx.Task.CommentsAbove(p.Extent.StartLineNumber);
        bool clear = T.Has(around, T.Largest) || T.Has(around, T.Smallest);
        var sortProp = SortProperty(sort);
        bool orderedSort = sortProp != null && Is(sortProp, OrderedProperties);
        // Sort-Object LastWriteTime -Descending | Select-Object -First 10 | Sort-Object Name: the subset is chosen from a
        // list that is already sorted and only shown in another order – that is correct. Only an earlier sort by a plain
        // name (Sort-Object Name | Select -First 10 | Sort-Object Length) can still pick the wrong ten.
        var earlier = els.Take(i).OfType<CommandAst>().LastOrDefault(c => Is(CanonicalName(ctx, c), "Sort-Object"));
        if (earlier != null)
        {
            var earlierProp = SortProperty(earlier);
            if (earlierProp == null || Is(earlierProp, OrderedProperties) || !orderedSort || !clear) return;
        }
        // swap the two stages: sort first, then take the first/last N
        var edits = new[]
        {
            AnalysisContext.Replace(sel.Extent, sort.Extent.Text),
            AnalysisContext.Replace(sort.Extent, sel.Extent.Text),
        };
        // applied without asking only when the task clearly wants the largest/smallest and the sort is by such a value
        ctx.Report("PSD5013", sel.Extent.StartOffset, sort.Extent.EndOffset, A(("select", sel.Extent.Text), ("sort", sort.Extent.Text), ("limit", "-" + limit), ("variant", "order")),
            edits, suggestion: !clear || !orderedSort || earlier != null);
    }

    private static void SortDirection(AnalysisContext ctx, PipelineAst p, int i, CommandAst sort)
    {
        var els = p.PipelineElements;
        if (i + 1 >= els.Count || els[i + 1] is not CommandAst sel || !Is(CanonicalName(ctx, sel), "Select-Object") || !HasLimit(sel, out var limit)) return;
        var prop = SortProperty(sort);
        if (prop == null || !Is(prop, OrderedProperties)) return;
        // "-De…" also counts when misspelled (-Decending): that typo is PSD2002, the intent is clear
        var desc = sort.CommandElements.OfType<CommandParameterAst>().FirstOrDefault(cp => cp.ParameterName.StartsWith("De", StringComparison.OrdinalIgnoreCase) || Is(cp.ParameterName, "D"));
        bool first = limit.StartsWith("F", StringComparison.OrdinalIgnoreCase);
        bool picksLargest = first == (desc != null);
        var around = ctx.Task.Around(p) + "\n" + ctx.Task.CommentsAbove(p.Extent.StartLineNumber);
        bool largest = T.Has(around, T.Largest), smallest = T.Has(around, T.Smallest);
        if (largest == smallest || largest == picksLargest) return;
        TextEdit edit;
        if (desc != null)
        {
            int start = desc.Extent.StartOffset > 0 && char.IsWhiteSpace(ctx.Script.Text[desc.Extent.StartOffset - 1]) ? desc.Extent.StartOffset - 1 : desc.Extent.StartOffset;
            edit = new TextEdit(start, desc.Extent.EndOffset - start, "");
        }
        else edit = AnalysisContext.Insert(sort.Extent.EndOffset, " -Descending");
        ctx.Report("PSD5013", sort.Extent.StartOffset, sel.Extent.EndOffset, A(("select", sel.Extent.Text), ("sort", sort.Extent.Text), ("limit", "-" + limit),
                ("wanted", largest ? Localization.Loc.Pick("die größten", "the largest") : Localization.Loc.Pick("die kleinsten", "the smallest")),
                ("variant", "direction")),
            new[] { edit }, suggestion: true);
    }

    // ---------------------------------------------------------------- PSD5014

    private static void GridWithoutPassThru(AnalysisContext ctx, PipelineAst p, int i, CommandAst grid)
    {
        if (grid.CommandElements.OfType<CommandParameterAst>().Any(cp => cp.ParameterName.StartsWith("Pa", StringComparison.OrdinalIgnoreCase) || cp.ParameterName.StartsWith("Ou", StringComparison.OrdinalIgnoreCase))) return;
        bool followed = i < p.PipelineElements.Count - 1;
        bool assigned = p.Parent is AssignmentStatementAst && i == p.PipelineElements.Count - 1;
        if (!followed && !assigned) return;
        var next = followed ? p.PipelineElements[i + 1].Extent.Text : "";
        ctx.Report("PSD5014", grid.Extent, A(("next", TextUtil.Shorten(next, 50)), ("variant", followed ? "pipeline" : "assigned")),
            new[] { AnalysisContext.Insert(grid.CommandElements[0].Extent.EndOffset, " -PassThru") });
    }

    // ---------------------------------------------------------------- PSD4008

    private static readonly string[] FileMembers = { "FullName", "Length", "LastWriteTime", "CreationTime", "Extension", "BaseName", "DirectoryName", "Directory", "Attributes", "LastAccessTime", "MoveTo", "CopyTo", "Delete" };

    private static void NameSwitch(AnalysisContext ctx, CommandAst gci)
    {
        var els = gci.CommandElements;
        int idx = -1;
        for (int j = 1; j < els.Count; j++)
            if (els[j] is CommandParameterAst { Argument: null } cp && Is(cp.ParameterName, "Name", "Na", "Nam")) { idx = j; break; }
        if (idx < 0) return;
        var sw = (CommandParameterAst)els[idx];
        // Get-ChildItem -Name *.txt alone is correct (the names of the *.txt files): only names used like
        // file objects later are a mistake: .FullName is empty, .Length is the number of characters
        var use = ctx.Script.FindAll<MemberExpressionAst>().FirstOrDefault(m => m.Member is StringConstantExpressionAst sc && Is(sc.Value, FileMembers)
            && Flow.Producer(ctx, m.Expression) == gci);
        if (use == null) return;
        int start = char.IsWhiteSpace(ctx.Script.Text[sw.Extent.StartOffset - 1]) ? sw.Extent.StartOffset - 1 : sw.Extent.StartOffset;
        var member = ((StringConstantExpressionAst)use.Member).Value;
        ctx.Report("PSD4008", use.Extent, A(("member", member), ("use", use.Extent.Text), ("line", gci.Extent.StartLineNumber.ToString()),
                ("variant", Is(member, "Length") ? "length" : "strings")),
            new[] { new TextEdit(start, sw.Extent.EndOffset - start, "") }, suggestion: true);
    }

    // ---------------------------------------------------------------- PSD5017

    private static readonly Regex IndexAfter = new(@"^\[(\$?[A-Za-z_]\w*|\d+|\$[A-Za-z_]\w*\s*[-+]\s*\d+|-\d+)\]");

    private static void Interpolation(AnalysisContext ctx)
    {
        foreach (var str in ctx.Script.FindAll<ExpandableStringExpressionAst>())
        {
            if (str.StringConstantType == StringConstantType.BareWord) continue;
            foreach (var n in str.NestedExpressions)
            {
                if (n is VariableExpressionAst v && !v.Extent.Text.StartsWith("${", StringComparison.Ordinal) && v.VariablePath.UserPath is not ("_" or "PSItem"))
                {
                    int max = Math.Min(40, str.Extent.EndOffset - v.Extent.EndOffset);
                    var after = ctx.Script.Text.Substring(v.Extent.EndOffset, Math.Max(0, max));
                    var m = IndexAfter.Match(after);
                    if (!m.Success) continue;
                    // "$name[0]" on a known plain variable of an array/string, not "[INFO]" text
                    if (m.Groups[1].Value.All(char.IsLetter)) continue;
                    var expr = ctx.Script.Text.Substring(v.Extent.StartOffset, v.Extent.Text.Length + m.Length);
                    ctx.Report("PSD5017", v.Extent.StartOffset, v.Extent.EndOffset + m.Length, A(("expr", expr), ("var", v.Extent.Text), ("variant", "index")),
                        new[] { new TextEdit(v.Extent.StartOffset, expr.Length, "$(" + expr + ")") });
                }
                else if (n is SubExpressionAst sub && sub.SubExpression.Statements is [PipelineAst { PipelineElements: [CommandAst c, ..] }]
                         && c.GetCommandName() is { } cn && cn.StartsWith("_.", StringComparison.Ordinal))
                {
                    ctx.Report("PSD5017", sub.Extent, A(("expr", sub.Extent.Text), ("var", cn), ("variant", "missingDollar")),
                        new[] { AnalysisContext.Insert(c.Extent.StartOffset, "$") });
                }
            }
        }
    }
}
