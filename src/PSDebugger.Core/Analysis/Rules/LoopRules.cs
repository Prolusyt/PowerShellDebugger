using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Statements in the wrong place relative to a loop:
/// PSD7008 random number created inside/outside the loop (guessing game vs. quiz),
/// PSD7009 "$lastline" log monitoring (start index, update position, accumulating),
/// PSD7010 New-EventLog inside a loop / without check, PSD7011 value measured once before a monitoring loop,
/// PSD7012 monitoring loop without Start-Sleep.
/// </summary>
internal static class LoopRules
{
    private static readonly string[] Measuring = { "Get-CimInstance", "Get-WmiObject", "Get-Counter", "Get-Process", "Get-Service", "Get-Content", "Get-PSDrive", "Get-Volume" };

    /// <summary>Names of a counter of attempts: one question, several tries.</summary>
    private static readonly Regex AttemptWords = new(@"versuch|attempt|tries|\btry|chance|leben\b|lives", RegexOptions.IgnoreCase);

    public static void Run(AnalysisContext ctx)
    {
        foreach (var loop in ctx.Script.FindAll<LoopStatementAst>())
        {
            RandomInLoop(ctx, loop);
            RandomBeforeLoop(ctx, loop);
            LastLine(ctx, loop);
            MeasuredOnce(ctx, loop);
            NoSleep(ctx, loop);
        }
        EventLogSources(ctx);
    }

    // ------------------------------------------------------------------ helpers

    private static bool IsRandom(AnalysisContext ctx, StatementAst st, out string? name)
    {
        name = null;
        if (st is not AssignmentStatementAst { Operator: TokenKind.Equals } a || TypeInference.AssignedName(a.Left) is not { } n) return false;
        name = n;
        return a.Right.Find(x => x is CommandAst c && Is(CanonicalName(ctx, c), "Get-Random")
                || x is InvokeMemberExpressionAst { Member: StringConstantExpressionAst { Value: var m } } && m.Equals("Next", StringComparison.OrdinalIgnoreCase), true) != null;
    }

    private static bool IsReadHost(AnalysisContext ctx, Ast a) => a.Find(x => x is CommandAst c && Is(CanonicalName(ctx, c), "Read-Host"), true) != null;

    /// <summary>Statements of the loop body and of its if/else branches (not of nested loops).</summary>
    private static IEnumerable<StatementAst> BodyStatements(LoopStatementAst loop) =>
        loop.Body.FindAll(x => x is StatementAst s && s.Parent is StatementBlockAst && Flow.EnclosingLoop(s) == loop, true).Cast<StatementAst>();

    private static string Var(ExpressionAst e) => e switch
    {
        VariableExpressionAst v => v.VariablePath.UserPath,
        ConvertExpressionAst c => Var(c.Child),
        ParenExpressionAst { Pipeline: PipelineAst { PipelineElements: [CommandExpressionAst ce] } } => Var(ce.Expression),
        _ => ""
    };

    /// <summary>The if statement whose condition contains the node.</summary>
    private static IfStatementAst? IfOf(Ast node)
    {
        for (var a = node.Parent; a != null; a = a.Parent)
        {
            if (a is IfStatementAst ifs) return ifs.Clauses.Any(c => Flow.IsInside(node, c.Item1)) ? ifs : null;
            if (a is StatementBlockAst) return null;
        }
        return null;
    }

    /// <summary>The comparison of a loop condition: while ($i -lt 5) → $i -lt 5.</summary>
    private static BinaryExpressionAst? ConditionOf(LoopStatementAst loop) =>
        loop.Condition is PipelineAst { PipelineElements: [CommandExpressionAst { Expression: BinaryExpressionAst b }] } ? b : null;

    private static bool Uses(Ast a, string name) =>
        a.Find(x => x is VariableExpressionAst v && v.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase), true) != null;

    // ------------------------------------------------------------------ PSD7008 guessing game: secret number inside the loop

    private static void RandomInLoop(AnalysisContext ctx, LoopStatementAst loop)
    {
        if (loop.Body.Statements.Count == 0) return;
        foreach (var st in loop.Body.Statements)
        {
            if (!IsRandom(ctx, st, out var secret) || secret == null) continue;
            // the player's guess is read in the same loop …
            var inputs = BodyStatements(loop).OfType<AssignmentStatementAst>()
                .Where(a => IsReadHost(ctx, a.Right) && TypeInference.AssignedName(a.Left) != null)
                .Select(a => TypeInference.AssignedName(a.Left)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (inputs.Count == 0) continue;
            // … and compared directly with the secret number (zu klein / zu groß / richtig)
            var compares = loop.FindAll(x => x is BinaryExpressionAst b && (IsComparison(b.Operator))
                && (Var(b.Left).Equals(secret, StringComparison.OrdinalIgnoreCase) && inputs.Contains(Var(b.Right))
                    || Var(b.Right).Equals(secret, StringComparison.OrdinalIgnoreCase) && inputs.Contains(Var(b.Left))), true).Cast<BinaryExpressionAst>().ToList();
            if (compares.Count == 0) continue;
            // a guessing loop repeats until the number is found: the loop condition compares with it, or the loop is
            // left with break when the guess is right. A game with a fixed number of rounds and a new number in every
            // round (dice: "5 rounds, one guess each") is correct with Get-Random inside the loop.
            bool untilFound = loop.Condition != null && Uses(loop.Condition, secret) || compares.Any(b => b.Operator is TokenKind.Ieq or TokenKind.Ceq
                && IfOf(b) is { } ifs && ifs.Clauses.Any(c => Flow.IsInside(b, c.Item1) && c.Item2.Find(x => x is BreakStatementAst, true) != null))
                // if ($tipp -lt $geheim) { … } elseif ($tipp -gt $geheim) { … } else { 'Richtig'; break }
                || compares.Any(b => IsRelational(b.Operator) && IfOf(b)?.ElseClause?.Find(x => x is BreakStatementAst, true) != null);
            if (!untilFound) continue;
            var edits = Flow.MoveBefore(ctx, st, loop);
            ctx.Report("PSD7008", st.Extent, A(("name", "$" + secret), ("statement", TextUtil.Shorten(st.Extent.Text, 60)), ("variant", "secretInLoop")),
                edits, suggestion: true);
        }
    }

    // ------------------------------------------------------------------ PSD7008 quiz: the same question in every round

    private static void RandomBeforeLoop(AnalysisContext ctx, LoopStatementAst loop)
    {
        // a counted loop (several questions), not "until correct"
        bool counted = loop is ForStatementAst { Iterator: not null } || ConditionOf(loop) is { } cb && IsRelational(cb.Operator)
            && (Flow.Int(cb.Right) is > 1 || cb.Right is VariableExpressionAst) && AssignedVariables(loop.Body).Contains(Var(cb.Left));
        if (!counted || !IsReadHost(ctx, loop.Body)) return;
        if (loop.Parent is not StatementBlockAst && loop.Parent is not NamedBlockAst) return;
        // one question with several attempts: the loop counts tries ($versuch) or ends with break when the answer is right
        var counter = loop is ForStatementAst { Initializer: AssignmentStatementAst fi } ? TypeInference.AssignedName(fi.Left) : ConditionOf(loop) is { } c0 ? Var(c0.Left) : null;
        if (counter != null && AttemptWords.IsMatch(counter)) return;
        if (loop.Body.Find(x => x is BreakStatementAst br && Flow.EnclosingLoop(br) == loop, true) != null) return;
        var block = loop.Parent switch { StatementBlockAst sb => sb.Statements, NamedBlockAst nb => nb.Statements, _ => null };
        if (block == null) return;
        int idx = block.IndexOf(loop);
        var assignedInLoop = AssignedVariables(loop.Body);
        var randoms = new List<StatementAst>();
        var names = new List<string>();
        for (int i = 0; i < idx; i++)
            if (IsRandom(ctx, block[i], out var n) && n != null && !assignedInLoop.Contains(n) && Uses(loop.Body, n)) { randoms.Add(block[i]); names.Add(n); }
        if (randoms.Count == 0) return;
        // the question shows the numbers: "Was ist $a + $b?" / "$a * $b ="
        var shows = loop.Body.FindAll(x => x is ExpandableStringExpressionAst s && names.Count(n => Uses(s, n)) >= Math.Min(2, names.Count)
            && Regex.IsMatch(s.Value, @"\$\{?\w+\}?\s*([+\-*/x×:]|mal|plus|minus|geteilt)\s*\$", RegexOptions.IgnoreCase), true).ToList();
        if (shows.Count == 0) return;
        // results computed from the numbers before the loop must move along
        var moving = new List<StatementAst>(randoms);
        for (int i = block.IndexOf(randoms[^1]) + 1; i < idx; i++)
            if (block[i] is AssignmentStatementAst a && names.Any(n => Uses(a.Right, n)) && TypeInference.AssignedName(a.Left) is { } rn
                && !assignedInLoop.Contains(rn)) moving.Add(block[i]);
        var edits = Flow.MoveIntoBody(ctx, moving, loop);
        ctx.Report("PSD7008", randoms[0].Extent, A(("name", string.Join(", ", names.Select(n => "$" + n))), ("statement", TextUtil.Shorten(randoms[0].Extent.Text, 60)),
            ("variant", "quizOutsideLoop")), edits, suggestion: true);
    }

    // ------------------------------------------------------------------ PSD7009 log monitoring with $lastline

    private static void LastLine(AnalysisContext ctx, LoopStatementAst outer)
    {
        // inside the monitoring loop: $lines = Get-Content … ; for ($i = $X; $i -lt $lines.Length; $i++) { … $lines[$i] … }
        foreach (var fs in outer.Body.FindAll(x => x is ForStatementAst f && Flow.EnclosingLoop(f) == outer, true).Cast<ForStatementAst>())
        {
            if (fs.Condition is not PipelineAst { PipelineElements: [CommandExpressionAst { Expression: BinaryExpressionAst cond }] } || !IsRelational(cond.Operator)) continue;
            if (cond.Right is not MemberExpressionAst { Expression: VariableExpressionAst lv, Member: StringConstantExpressionAst lm } || !Is(lm.Value, "Length", "Count")) continue;
            var lines = lv.VariablePath.UserPath;
            var loopVar = Var(cond.Left);
            if (fs.Initializer is not AssignmentStatementAst init || TypeInference.AssignedName(init.Left) != loopVar) continue;
            if (init.Right is not CommandExpressionAst initValue) continue;
            // $lines comes from Get-Content in the monitoring loop
            var linesAsg = outer.Body.FindAll(x => x is AssignmentStatementAst a && TypeInference.AssignedName(a.Left)?.Equals(lines, StringComparison.OrdinalIgnoreCase) == true, true)
                .Cast<AssignmentStatementAst>().FirstOrDefault(a => a.Right.Find(c => c is CommandAst cc && Is(CanonicalName(ctx, cc), "Get-Content"), true) != null);
            if (linesAsg == null) continue;
            string lengthText = "$" + lines + "." + lm.Value;
            var lengthRx = new Regex(@"\$" + Regex.Escape(lines) + @"\.(Length|Count)\b", RegexOptions.IgnoreCase);

            // the "last line" variable: the for loop starts at it, or it is set to $lines.Length
            string? lastVar = Var(initValue.Expression) is { Length: > 0 } sv && !sv.Equals(loopVar, StringComparison.OrdinalIgnoreCase) ? sv : null;
            var updates = outer.Body.FindAll(x => x is AssignmentStatementAst a && TypeInference.AssignedName(a.Left) is { } n
                && (lastVar == null || n.Equals(lastVar, StringComparison.OrdinalIgnoreCase))
                && lengthRx.IsMatch(a.Right.Extent.Text), true).Cast<AssignmentStatementAst>().ToList();
            lastVar ??= updates.Select(u => TypeInference.AssignedName(u.Left)).FirstOrDefault(n => n != null && !n.Equals(lines, StringComparison.OrdinalIgnoreCase));
            if (lastVar == null) continue;
            updates = updates.Where(u => TypeInference.AssignedName(u.Left)!.Equals(lastVar, StringComparison.OrdinalIgnoreCase)).ToList();
            var lastText = "$" + lastVar;

            // loopStart: for ($i = 0; …) although $lastline remembers where to continue
            if (Flow.Int(initValue.Expression) == 0 && updates.Count > 0 && !UsedElsewhere(outer, lastVar, updates))
                ctx.Report("PSD7009", initValue.Extent, A(("last", lastText), ("lines", "$" + lines), ("length", lengthText), ("variant", "loopStart")),
                    new[] { AnalysisContext.Replace(initValue.Extent, lastText) });

            if (!Var(initValue.Expression).Equals(lastVar, StringComparison.OrdinalIgnoreCase) && Flow.Int(initValue.Expression) != 0) continue;

            // accumulate: $lastline = $lastline + $lines.Length / $lastline += $lines.Length
            foreach (var u in updates)
            {
                bool acc = u.Operator == TokenKind.PlusEquals
                    || u.Right is CommandExpressionAst { Expression: BinaryExpressionAst { Operator: TokenKind.Plus } pb } && (Var(pb.Left).Equals(lastVar, StringComparison.OrdinalIgnoreCase) || Var(pb.Right).Equals(lastVar, StringComparison.OrdinalIgnoreCase));
                if (acc)
                    ctx.Report("PSD7009", u.Extent, A(("last", lastText), ("lines", "$" + lines), ("length", lengthText), ("code", u.Extent.Text), ("variant", "accumulate")),
                        new[] { AnalysisContext.Replace(u.Extent, lastText + " = " + lengthText) });
            }
            if (Flow.Int(initValue.Expression) == 0) continue;

            // updateBefore: $lastline = $lines.Length BEFORE the for loop → the loop never runs
            var plain = updates.Where(u => u.Operator == TokenKind.Equals && lengthRx.Match(u.Right.Extent.Text.Trim()) is { Success: true } m && m.Length == u.Right.Extent.Text.Trim().Length).ToList();
            foreach (var u in plain.Where(u => u.Extent.EndOffset < fs.Extent.StartOffset && u.Parent == fs.Parent && u.Extent.StartOffset > linesAsg.Extent.StartOffset))
                ctx.Report("PSD7009", u.Extent, A(("last", lastText), ("lines", "$" + lines), ("length", lengthText), ("variant", "updateBefore")),
                    MoveAfter(ctx, u, fs));
            // insideFor: inside the for loop (in an if: only updated when a line matched)
            foreach (var u in plain.Where(u => Flow.IsInside(u, fs.Body)))
                ctx.Report("PSD7009", u.Extent, A(("last", lastText), ("lines", "$" + lines), ("length", lengthText), ("variant", "insideFor")),
                    MoveAfter(ctx, u, fs), severity: Severity.Information, category: DiagnosticCategory.PotentialProblem, suggestion: true);
            // neverUpdated: the start variable is never set to the new length
            if (updates.Count == 0 && !AssignedVariables(outer.Body).Contains(lastVar))
            {
                var nl = Flow.NewLine(ctx);
                var edits = Flow.OnOwnLines(ctx, fs) ? new[] { AnalysisContext.Insert(fs.Extent.EndOffset, nl + Flow.IndentOf(ctx, fs) + lastText + " = " + lengthText) } : null;
                ctx.Report("PSD7009", fs.Extent.StartOffset, fs.Extent.StartOffset + 3, A(("last", lastText), ("lines", "$" + lines), ("length", lengthText), ("variant", "neverUpdated")),
                    edits, suggestion: true);
            }
            // startOne: $lastline = 1 before the monitoring loop skips the first line of the file
            foreach (var a in Flow.Assignments(ctx.Script.Ast, lastVar).Where(a => a.Extent.EndOffset < outer.Extent.StartOffset))
                if (a.Right is CommandExpressionAst ce && Flow.Int(ce.Expression) == 1)
                    ctx.Report("PSD7009", ce.Extent, A(("last", lastText), ("lines", "$" + lines), ("length", lengthText), ("variant", "startOne")),
                        new[] { AnalysisContext.Replace(ce.Extent, "0") });
        }
    }

    /// <summary>The variable is read somewhere apart from its own updates (e.g. Select-Object -Skip $lastline).</summary>
    private static bool UsedElsewhere(Ast scope, string name, List<AssignmentStatementAst> updates) =>
        scope.FindAll(x => x is VariableExpressionAst v && v.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase)
            && !updates.Any(u => Flow.IsInside(v, u) || u.Left == v), true).Any();

    /// <summary>Edits that move a statement (on its own line) to just after <paramref name="target"/>.</summary>
    private static List<TextEdit>? MoveAfter(AnalysisContext ctx, StatementAst st, Ast target)
    {
        if (!Flow.OnOwnLines(ctx, st)) return null;
        var nl = Flow.NewLine(ctx);
        return new List<TextEdit>
        {
            RemoveLine(ctx, st),
            new(target.Extent.EndOffset, 0, nl + Flow.IndentOf(ctx, target) + st.Extent.Text),
        };
    }

    // ------------------------------------------------------------------ PSD7011 measured once, PSD7012 no pause

    private static readonly string[] StrongMeasuring = { "Get-CimInstance", "Get-WmiObject", "Get-Counter", "Get-PSDrive", "Get-Volume" };
    private static readonly Regex MonitorWords = new(@"überwach|ueberwach|monitor|neue\s+(zeilen|einträge|eintraege)|beobacht|\bwatch|dauerhaft|ständig|staendig|permanent|laufend", RegexOptions.IgnoreCase);

    private static bool IsMonitoring(AnalysisContext ctx, LoopStatementAst loop) =>
        loop.Body.Find(x => x is CommandAst c && Is(CanonicalName(ctx, c), "Start-Sleep"), true) != null;

    private static bool IsEndless(LoopStatementAst loop) =>
        loop.Condition is PipelineAst { PipelineElements: [CommandExpressionAst { Expression: VariableExpressionAst v }] } && v.VariablePath.UserPath.Equals("true", StringComparison.OrdinalIgnoreCase)
        || loop.Condition is PipelineAst { PipelineElements: [CommandExpressionAst { Expression: ConstantExpressionAst { Value: int and not 0 } }] };

    private static CommandAst? MeasuringCommand(AnalysisContext ctx, Ast a) =>
        a.Find(x => x is CommandAst c && Is(CanonicalName(ctx, c), Measuring), true) as CommandAst;

    private static void MeasuredOnce(AnalysisContext ctx, LoopStatementAst loop)
    {
        if (!IsMonitoring(ctx, loop)) return;
        var block = loop.Parent switch { StatementBlockAst sb => sb.Statements, NamedBlockAst nb => nb.Statements, _ => null };
        if (block == null) return;
        int idx = block.IndexOf(loop);
        var assignedInLoop = AssignedVariables(loop.Body);
        if (loop is ForStatementAst f && f.Iterator != null) assignedInLoop.UnionWith(AssignedVariables(f.Iterator));
        // a measurement in the loop itself: the script does measure repeatedly
        if (MeasuringCommand(ctx, loop.Body) != null) return;
        for (int i = idx - 1; i >= 0; i--)
        {
            if (block[i] is not AssignmentStatementAst a || TypeInference.AssignedName(a.Left) is not { } name) continue;
            var cmd = MeasuringCommand(ctx, a.Right);
            if (cmd == null || assignedInLoop.Contains(name) || !Uses(loop.Body, name)) continue;
            if (!Is(CanonicalName(ctx, cmd), StrongMeasuring) && !MonitorWords.IsMatch(ctx.Task.AllText)) continue;
            if (loop.Condition != null && Uses(loop.Condition, name)) continue;
            // $proc.Refresh() in the loop reads the current values again
            if (loop.Body.Find(x => x is InvokeMemberExpressionAst { Member: StringConstantExpressionAst { Value: var rm } } im
                    && rm.Equals("Refresh", StringComparison.OrdinalIgnoreCase) && Uses(im.Expression, name), true) != null) continue;
            if (loop is ForEachStatementAst fe && Uses(fe.Condition, name)) continue;
            // a list that the loop walks through ($procs[$i], foreach ($p in $procs)) is not a single measured value
            if (loop.Body.Find(x => x is IndexExpressionAst ix && Uses(ix.Target, name) || x is ForEachStatementAst inner && Uses(inner.Condition, name), true) != null) continue;
            // the value only matters if the loop decides or prints with it
            bool read = loop.Body.Find(x => (x is BinaryExpressionAst b && IsComparison(b.Operator) || x is ExpandableStringExpressionAst) && Uses(x, name), true) != null;
            if (!read) continue;
            var edits = Flow.MoveIntoBody(ctx, new[] { (StatementAst)a }, loop);
            ctx.Report("PSD7011", a.Extent, A(("name", "$" + name), ("command", CanonicalName(ctx, cmd) ?? ""), ("statement", TextUtil.Shorten(a.Extent.Text, 60))),
                edits, suggestion: true);
            return;
        }
    }

    /// <summary>"while ($i -lt $list.Count) { …; $i++ }": a counter walks through a list or up to a fixed number – the loop
    /// ends by itself, even in a script about monitoring.</summary>
    private static bool CountsThroughList(LoopStatementAst loop)
    {
        var cond = loop.Condition is PipelineAst { PipelineElements: [CommandExpressionAst ce] } ? ce.Expression : null;
        if (cond is not BinaryExpressionAst { Operator: TokenKind.Ilt or TokenKind.Ile or TokenKind.Igt or TokenKind.Ige or TokenKind.Clt or TokenKind.Cle or TokenKind.Cgt or TokenKind.Cge } b) return false;
        static bool Bound(ExpressionAst e) =>
            e is ConstantExpressionAst || e is MemberExpressionAst { Member: StringConstantExpressionAst { Value: var m } } && (m.Equals("Count", StringComparison.OrdinalIgnoreCase) || m.Equals("Length", StringComparison.OrdinalIgnoreCase));
        bool Counter(ExpressionAst e) => e is VariableExpressionAst v && loop.Body.Find(x =>
            x is UnaryExpressionAst { TokenKind: TokenKind.PlusPlus or TokenKind.MinusMinus or TokenKind.PostfixPlusPlus or TokenKind.PostfixMinusMinus } u
                && u.Child is VariableExpressionAst uv && uv.VariablePath.UserPath.Equals(v.VariablePath.UserPath, StringComparison.OrdinalIgnoreCase)
            || x is AssignmentStatementAst { Operator: TokenKind.PlusEquals or TokenKind.MinusEquals, Left: VariableExpressionAst av }
                && av.VariablePath.UserPath.Equals(v.VariablePath.UserPath, StringComparison.OrdinalIgnoreCase), true) != null;
        return Counter(b.Left) && Bound(b.Right) || Counter(b.Right) && Bound(b.Left);
    }

    private static void NoSleep(AnalysisContext ctx, LoopStatementAst loop)
    {
        if (!IsEndless(loop) && loop is not (WhileStatementAst or DoWhileStatementAst or DoUntilStatementAst)) return;
        var measuring = MeasuringCommand(ctx, loop.Body);
        if (measuring == null || Is(CanonicalName(ctx, measuring), "Get-Counter")) return;   // Get-Counter waits for its sample
        if (loop.Body.Find(x => x is CommandAst c && Is(CanonicalName(ctx, c), "Start-Sleep", "Read-Host", "Wait-Event", "Wait-Process", "Pause", "Get-Counter")
                || x is InvokeMemberExpressionAst { Member: StringConstantExpressionAst { Value: var m } } && Regex.IsMatch(m, "^(Sleep|WaitOne|ReadKey|ReadLine)$", RegexOptions.IgnoreCase), true) != null) return;
        if (Flow.EnclosingLoop(loop) is { } outer && outer.Body.Find(x => x is CommandAst c && Is(CanonicalName(ctx, c), "Start-Sleep"), true) != null) return;
        // a while loop that is not endless and changes its condition is a normal loop
        if (!IsEndless(loop) && loop.Condition != null && Variables(loop.Condition).Any(v => AssignedVariables(loop.Body).Contains(v.VariablePath.UserPath))
            && (!MonitorWords.IsMatch(ctx.Task.AllText) || CountsThroughList(loop))) return;
        var body = loop.Body;
        var last = body.Statements.LastOrDefault();
        var edits = last != null && Flow.OnOwnLines(ctx, last)
            ? new[] { AnalysisContext.Insert(last.Extent.EndOffset, Flow.NewLine(ctx) + Flow.IndentOf(ctx, last) + "Start-Sleep -Seconds 1") } : null;
        var head = loop.Extent.Text.Split('\n')[0].TrimEnd('\r', ' ', '{');
        ctx.Report("PSD7012", loop.Extent.StartOffset, loop.Extent.StartOffset + head.Length,
            A(("loop", TextUtil.Shorten(head, 60)), ("command", CanonicalName(ctx, measuring) ?? "")), edits, suggestion: true);
    }

    // ------------------------------------------------------------------ PSD7010 New-EventLog

    private static void EventLogSources(AnalysisContext ctx)
    {
        var creates = Commands(ctx).Where(c => Is(CanonicalName(ctx, c), "New-EventLog")).ToList();
        foreach (var c in creates)
        {
            var a = CommandArgs.Bind(c, ctx.Resolve("New-EventLog"));
            var source = SourceOf(ctx, c);
            bool checkedBefore = Flow.InsideTry(c) || a.Has("ErrorAction")
                || Guards(c, x => Regex.IsMatch(x, @"SourceExists|Get-EventLog|Get-WinEvent|-not\s+\$\w*(quelle|source|vorhanden|exist)", RegexOptions.IgnoreCase));
            var st = TaskContext.OuterStatement(c);
            var loop = Flow.EnclosingLoop(c, crossScriptBlocks: true);
            var sourceText = a.Named("Source")?.Extent.Text ?? "\"" + source + "\"";
            if (loop != null && !checkedBefore)
            {
                var nl = Flow.NewLine(ctx);
                var ind = Flow.IndentOf(ctx, loop);
                List<TextEdit>? edits = null;
                if (st != null && Flow.OnOwnLines(ctx, st) && st.Parent is StatementBlockAst)
                    edits = new List<TextEdit>
                    {
                        RemoveLine(ctx, st),
                        new(ctx.Script.LineStartOffset(loop.Extent.StartLineNumber), 0,
                            ind + "if (-not [System.Diagnostics.EventLog]::SourceExists(" + sourceText + ")) {" + nl + ind + "    " + st.Extent.Text + nl + ind + "}" + nl)
                    };
                ctx.Report("PSD7010", c.Extent, A(("source", source), ("statement", TextUtil.Shorten(c.Extent.Text, 60)), ("variant", "inLoop")), edits, suggestion: true);
            }
            else if (!checkedBefore && st != null && Flow.OnOwnLines(ctx, st) && st.Parent is StatementBlockAst or NamedBlockAst)
            {
                var nl = Flow.NewLine(ctx);
                var ind = Flow.IndentOf(ctx, st);
                ctx.Report("PSD7010", c.Extent, A(("source", source), ("statement", TextUtil.Shorten(c.Extent.Text, 60)), ("variant", "noCheck")),
                    new[]
                    {
                        AnalysisContext.Replace(st.Extent, "if (-not [System.Diagnostics.EventLog]::SourceExists(" + sourceText + ")) {" + nl + ind + "    " + st.Extent.Text + nl + ind + "}")
                    },
                    severity: Severity.Information, category: DiagnosticCategory.PotentialProblem, suggestion: true);
            }
        }
        // the same source registered twice: the second call always fails
        foreach (var group in creates.GroupBy(c => SourceOf(ctx, c), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            foreach (var c in group.Skip(1).Where(c => !Flow.InsideTry(c)))
                ctx.Report("PSD7010", c.Extent, A(("source", group.Key), ("statement", TextUtil.Shorten(c.Extent.Text, 60)), ("variant", "twice")));
    }

    private static string SourceOf(AnalysisContext ctx, CommandAst c)
    {
        var a = CommandArgs.Bind(c, ctx.Resolve("New-EventLog"));
        return StaticString(ctx, a.Named("Source")) ?? a.Named("Source")?.Extent.Text ?? "";
    }

    /// <summary>Is the node inside an if (or after an if … return/exit) whose condition matches?</summary>
    private static bool Guards(Ast node, Func<string, bool> condition)
    {
        for (var a = node.Parent; a != null; a = a.Parent)
            if (a is IfStatementAst ifs && ifs.Clauses.Any(c => condition(c.Item1.Extent.Text))) return true;
        return false;
    }
}
