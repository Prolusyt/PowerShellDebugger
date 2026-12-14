using System.Management.Automation.Language;
using System.Text;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Texts, indexes and date formats:
/// PSD6013 Substring(start, length) used wrongly, PSD6012 constant index outside a fixed array,
/// PSD6014 date/time format strings (mm = minutes, MM = month, YYYY, DD, hh without AM/PM).
/// </summary>
internal static class StringRules
{
    public static void Run(AnalysisContext ctx)
    {
        Substrings(ctx);
        ArrayIndexes(ctx);
        DateFormats(ctx);
    }

    // ------------------------------------------------------------------ PSD6013 Substring

    /// <summary>Positions in a name like 20251231_235959.jpg (yyyyMMdd_HHmmss).</summary>
    private static readonly (Regex Word, int Start, int Length, string De, string En)[] TimestampParts =
    {
        (new Regex(@"jahr|year|\byyyy\b", RegexOptions.IgnoreCase), 0, 4, "Jahr", "year"),
        (new Regex(@"monat|month", RegexOptions.IgnoreCase), 4, 2, "Monat", "month"),
        (new Regex(@"^(tag|day)$|\btag\b|\bday\b", RegexOptions.IgnoreCase), 6, 2, "Tag", "day"),
        (new Regex(@"stunde|hour", RegexOptions.IgnoreCase), 9, 2, "Stunde", "hour"),
        (new Regex(@"minute", RegexOptions.IgnoreCase), 11, 2, "Minute", "minute"),
        (new Regex(@"sekunde|second", RegexOptions.IgnoreCase), 13, 2, "Sekunde", "second"),
    };

    private static void Substrings(AnalysisContext ctx)
    {
        bool timestamp = UsesCompactTimestamp(ctx);
        foreach (var inv in ctx.Script.FindAll<InvokeMemberExpressionAst>())
        {
            if (inv.Static || inv.Member is not StringConstantExpressionAst { Value: var mn } || !mn.Equals("Substring", StringComparison.OrdinalIgnoreCase)) continue;
            if (inv.Arguments is not { Count: 1 or 2 } args) continue;
            long? start = Flow.Int(args[0]);
            long? len = args.Count == 2 ? Flow.Int(args[1]) : null;
            if (start == null) continue;

            // a fixed text: the call always fails when the range does not fit
            var text = StaticTarget(ctx, inv.Expression);
            if (text != null && (start < 0 || start > text.Length || len != null && (len < 0 || start + len > text.Length)))
            {
                ctx.Report("PSD6013", inv.Extent, A(("call", inv.Extent.Text), ("text", TextUtil.Shorten(text, 40)), ("textLength", text.Length.ToString()),
                    ("start", start.ToString()!), ("length", len?.ToString() ?? ""), ("variant", "outOfRange")));
                continue;
            }
            if (len == null) continue;

            // $monat = $name.Substring(4, 6) in a script about names like 20251231_235959.jpg
            if (timestamp && args.Count == 2 && IsFileName(ctx, inv.Expression))
            {
                var assigned = TaskContext.AssignedVariable(inv);
                var words = assigned != null ? TaskContext.SplitName(assigned) : ctx.Task.CommentsAbove(inv.Extent.StartLineNumber, 1);
                var part = TimestampParts.Where(p => p.Word.IsMatch(words)).ToList();
                // Substring(0, 6) = "202512" (yyyyMM), Substring(0, 8) = yyyyMMdd: a prefix for a month or day folder,
                // not a single part; a variable named "Monatsordner"/"monthFolder" holds such a folder name
                bool prefix = start == 0 && len is 6 or 8;
                bool folderName = Regex.IsMatch(words, @"ordner|folder|verzeichnis|director|\bdir\b|pfad|path", RegexOptions.IgnoreCase);
                if (part.Count == 1 && !prefix && !folderName && (part[0].Start != start || part[0].Length != len))
                {
                    var (_, s, l, de, en) = part[0];
                    bool endIndex = start == s && len == s + l;   // Substring(4, 6): 6 is the END position, not the length
                    ctx.Report("PSD6013", inv.Extent, A(("call", inv.Extent.Text), ("start", start.ToString()!), ("length", len.ToString()!),
                            ("part", de), ("partEn", en), ("correctStart", s.ToString()), ("correctLength", l.ToString()),
                            ("example", "20251231_235959"), ("value", "20251231_235959".Substring(s, l)),
                            ("wrongValue", start is >= 0 and <= 15 && len is >= 0 and <= 15 && start + len <= 15 ? "20251231_235959".Substring((int)start, (int)len) : "-"),
                            ("variant", endIndex ? "endIndex" : "timestampPart")),
                        new[] { AnalysisContext.Replace(args[0].Extent, s.ToString()), AnalysisContext.Replace(args[1].Extent, l.ToString()) },
                        suggestion: true);
                    continue;
                }
            }

            // $eingabe.Substring(0, 3) on user input without a length check
            if (start + len >= 1 && FromUserInput(ctx, inv.Expression) && !Guarded(inv))
                ctx.Report("PSD6013", inv.Extent, A(("call", inv.Extent.Text), ("start", start.ToString()!), ("length", len.ToString()!),
                    ("needed", (start + len).ToString()!), ("target", inv.Expression.Extent.Text), ("variant", "noGuard")),
                    severity: Severity.Information, category: DiagnosticCategory.PotentialProblem);
        }
    }

    /// <summary>
    /// The file names START with a timestamp like 20251231_235959 (yyyyMMdd_HHmmss): an anchored pattern ^\d{8}_\d{6},
    /// an example name in the task or that format string. "IMG_20251231_…" has other positions and does not count.
    /// </summary>
    private static bool UsesCompactTimestamp(AnalysisContext ctx) =>
        Regex.IsMatch(ctx.Task.AllText, @"(?<![\w\\/.-])\d{8}_\d{6}(?!\d)|yyyyMMdd_HHmmss")
        || ctx.Script.FindAll<StringConstantExpressionAst>().Any(s => Regex.IsMatch(s.Value, @"^\^?\\d\{8\}_|^\^?\\d\{4\}\\d\{2\}\\d\{2\}_"));

    /// <summary>$_.Name, $datei.BaseName, or a variable that holds such a name.</summary>
    private static bool IsFileName(AnalysisContext ctx, ExpressionAst e)
    {
        if (e is MemberExpressionAst { Member: StringConstantExpressionAst m }) return Is(m.Value, "Name", "BaseName");
        if (e is VariableExpressionAst v)
        {
            if (Flow.LastAssignment(ctx, v)?.Right is CommandExpressionAst { Expression: MemberExpressionAst { Member: StringConstantExpressionAst am } })
                return Is(am.Value, "Name", "BaseName");
            return Regex.IsMatch(v.VariablePath.UserPath, "^(datei)?name$|^filename$|^basename$", RegexOptions.IgnoreCase);
        }
        return false;
    }

    /// <summary>The text when the expression is a fixed string or a variable assigned exactly once to one (same scope).</summary>
    private static string? StaticTarget(AnalysisContext ctx, ExpressionAst e)
    {
        if (e is StringConstantExpressionAst s) return s.Value;
        if (e is not VariableExpressionAst v || Flow.Assignments(ctx.Script.Ast, v.VariablePath.UserPath).Count != 1
            || Flow.HasOtherWriters(ctx.Script.Ast, v.VariablePath.UserPath)) return null;
        var asg = Flow.LastAssignment(ctx, v);
        return asg?.Right is CommandExpressionAst { Expression: StringConstantExpressionAst sc } ? sc.Value : null;
    }

    private static bool FromUserInput(AnalysisContext ctx, ExpressionAst e)
    {
        if (e is not VariableExpressionAst v) return false;
        var asg = Flow.LastAssignment(ctx, v);
        return asg?.Right is PipelineAst { PipelineElements: [CommandAst c] } && Is(CanonicalName(ctx, c), "Read-Host");
    }

    /// <summary>Inside an if/while whose condition looks at the length (or a pattern) of the text, or inside try.</summary>
    private static bool Guarded(Ast node)
    {
        if (Flow.InsideTry(node)) return true;
        for (var a = node.Parent; a != null; a = a.Parent)
        {
            Ast? cond = a switch
            {
                IfStatementAst ifs => ifs.Clauses.FirstOrDefault(c => Flow.IsInside(node, c.Item2))?.Item1,
                LoopStatementAst l => l.Condition,
                _ => null
            };
            if (cond != null && Regex.IsMatch(cond.Extent.Text, @"Length|Count|-match|-like|IsNullOrEmpty|IsNullOrWhiteSpace", RegexOptions.IgnoreCase)) return true;
            if (a is FunctionDefinitionAst) break;
        }
        // an earlier "if (...Length -lt n) { ...; exit/return }" guard
        var scope = TypeInference.ScopeOf(node);
        return scope.Find(x => x is IfStatementAst g && g.Extent.EndOffset < node.Extent.StartOffset
            && Regex.IsMatch(g.Clauses[0].Item1.Extent.Text, @"Length|-match|IsNullOr", RegexOptions.IgnoreCase)
            && g.Clauses[0].Item2.Find(s => s is ExitStatementAst or ReturnStatementAst or ThrowStatementAst or BreakStatementAst or ContinueStatementAst, true) != null, true) != null;
    }

    // ------------------------------------------------------------------ PSD6012 array index

    private static void ArrayIndexes(AnalysisContext ctx)
    {
        foreach (var ix in ctx.Script.FindAll<IndexExpressionAst>())
        {
            if (ix.Target is not VariableExpressionAst v || Flow.Int(ix.Index) is not { } index) continue;
            if (ix.Parent is AssignmentStatementAst a && a.Left == ix) continue;   // $arr[5] = ... is reported at run time, keep it simple
            var name = v.VariablePath.UserPath;
            var asgs = Flow.Assignments(ctx.Script.Ast, name);
            if (asgs.Count != 1 || asgs[0].Operator != TokenKind.Equals || asgs[0].Extent.StartOffset > ix.Extent.StartOffset) continue;
            if (Flow.HasOtherWriters(ctx.Script.Ast, name)) continue;
            if (TypeInference.ScopeOf(asgs[0]) != TypeInference.ScopeOf(ix)) continue;
            int? count = asgs[0].Right is CommandExpressionAst ce ? ce.Expression switch
            {
                ArrayLiteralAst al => al.Elements.Count,
                ArrayExpressionAst { SubExpression.Statements: [PipelineAst { PipelineElements: [CommandExpressionAst { Expression: ArrayLiteralAst inner }] }] } => inner.Elements.Count,
                ArrayExpressionAst { SubExpression.Statements: var sts } when sts.All(s => s is PipelineAst { PipelineElements: [CommandExpressionAst { Expression: ConstantExpressionAst or StringConstantExpressionAst }] }) => sts.Count,
                _ => null
            } : null;
            if (count is not { } n || n == 0) continue;
            // the array is changed somewhere else (.Add, +=, [i] = …)
            if (ctx.Script.Ast.Find(x => x is InvokeMemberExpressionAst im && im.Expression is VariableExpressionAst iv
                    && iv.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase), true) != null) continue;
            if (index < n && index >= -n) continue;
            ctx.Report("PSD6012", ix.Extent, A(("expr", ix.Extent.Text), ("index", index.ToString()), ("count", n.ToString()), ("last", (n - 1).ToString()),
                ("name", "$" + name)));
        }
    }

    // ------------------------------------------------------------------ PSD6014 date formats

    private static void DateFormats(AnalysisContext ctx)
    {
        var seen = new HashSet<int>();
        foreach (var (str, source) in FormatStrings(ctx))
        {
            if (!seen.Add(str.Extent.StartOffset)) continue;
            CheckFormat(ctx, str, source);
        }
    }

    /// <summary>String constants used as date/time format: Get-Date -Format, .ToString("…"), ParseExact, "{0:…}" -f.</summary>
    private static IEnumerable<(StringConstantExpressionAst Str, string Source)> FormatStrings(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            if (!Is(CanonicalName(ctx, cmd), "Get-Date")) continue;
            var a = CommandArgs.Bind(cmd, ctx.Resolve("Get-Date"));
            if (Resolve(ctx, a.Named("Format")) is { } f) yield return (f, "Get-Date -Format");
        }
        foreach (var inv in ctx.Script.FindAll<InvokeMemberExpressionAst>())
        {
            if (inv.Member is not StringConstantExpressionAst { Value: var mn } || inv.Arguments == null) continue;
            if (mn.Equals("ToString", StringComparison.OrdinalIgnoreCase) && !inv.Static && inv.Arguments.Count is 1 or 2
                && Resolve(ctx, inv.Arguments[0]) is { } t) yield return (t, ".ToString()");
            if (inv.Static && mn.StartsWith("ParseExact", StringComparison.OrdinalIgnoreCase) && inv.Arguments.Count >= 2
                && Resolve(ctx, inv.Arguments[1]) is { } p) yield return (p, "ParseExact");
        }
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
            if (bin.Operator == TokenKind.Format && bin.Left is StringConstantExpressionAst fs && fs.Value.Contains(':')) yield return (fs, "-f");
    }

    private static StringConstantExpressionAst? Resolve(AnalysisContext ctx, ExpressionAst? e)
    {
        if (e is StringConstantExpressionAst s) return s;
        if (e is VariableExpressionAst v && Flow.Assignments(ctx.Script.Ast, v.VariablePath.UserPath) is [var only]
            && !Flow.HasOtherWriters(ctx.Script.Ast, v.VariablePath.UserPath)
            && only.Right is CommandExpressionAst { Expression: StringConstantExpressionAst sc }) return sc;
        return null;
    }

    private static readonly string DateLetters = "yMdHhmsft";

    private static void CheckFormat(AnalysisContext ctx, StringConstantExpressionAst str, string source)
    {
        var value = str.Value;
        // "{0:yyyy-MM-dd}" -f … : check the part after the colon of each format item
        var parts = new List<(int Offset, string Format)>();
        if (source == "-f")
        {
            foreach (Match m in Regex.Matches(value, @"\{\d+(?:,-?\d+)?:([^}]*)\}"))
                parts.Add((m.Groups[1].Index, m.Groups[1].Value));
        }
        else parts.Add((0, value));

        var corrected = new StringBuilder(value);
        var problems = new List<(string Variant, string Token, string Fix)>();
        foreach (var (offset, format) in parts)
        {
            if (format.Contains('\'') || format.Contains('"') || format.Contains('\\') || format.Contains('%')) continue;
            var tokens = Tokens(format);
            int kinds = tokens.Select(t => char.ToLowerInvariant(t.Text[0])).Where(c => "ymdhs".Contains(c)).Distinct().Count()
                + tokens.Count(t => t.Text[0] is 'Y' or 'D');
            if (kinds < 2) continue;   // "00", "N2", a single "MM" alone is not clearly a date format
            for (int i = 0; i < tokens.Count; i++)
            {
                var (pos, tok) = tokens[i];
                var prev = i > 0 ? tokens[i - 1].Text : "";
                var next = i + 1 < tokens.Count ? tokens[i + 1].Text : "";
                bool dateSide = IsDatePart(prev) || IsDatePart(next);
                bool timeSide = IsTimePart(prev) || IsTimePart(next);
                string? fix = null, variant = null;
                if (tok is "mm" or "m" && dateSide && !timeSide) { fix = tok.ToUpperInvariant(); variant = "minuteInDate"; }
                else if (tok is "MM" or "M" && timeSide && !dateSide) { fix = tok.ToLowerInvariant(); variant = "monthInTime"; }
                else if (tok.All(c => c == 'Y')) { fix = tok.ToLowerInvariant(); variant = "upperYear"; }
                else if (tok is "DD" or "D" && tokens.Count > 1) { fix = tok.ToLowerInvariant(); variant = "upperDay"; }
                else if (tok is "hh" or "h" && !tokens.Any(t => t.Text.StartsWith('t')) && !tokens.Any(t => t.Text.StartsWith('H'))) { fix = tok.ToUpperInvariant(); variant = "hh12"; }
                else if (tok is "SS" or "S" && timeSide) { fix = tok.ToLowerInvariant(); variant = "upperSecond"; }
                if (fix == null) continue;
                problems.Add((variant!, tok, fix));
                for (int k = 0; k < tok.Length; k++) corrected[offset + pos + k] = fix[k];
            }
        }
        if (problems.Count == 0) return;
        var main = problems.FirstOrDefault(p => p.Variant != "hh12");
        if (main.Variant == null) main = problems[0];
        bool onlyHint = problems.All(p => p.Variant == "hh12");
        var off = Flow.ValueOffset(str);
        var fixedValue = corrected.ToString();
        DateTime sample = new(2025, 12, 31, 23, 59, 58);
        string Show(string f)
        {
            try { return source == "-f" ? string.Format(System.Globalization.CultureInfo.InvariantCulture, f, sample) : sample.ToString(f, System.Globalization.CultureInfo.InvariantCulture); }
            catch (FormatException) { return "?"; }
        }
        ctx.Report("PSD6014", str.Extent, A(("format", value), ("corrected", fixedValue), ("token", main.Token), ("fixToken", main.Fix),
                ("source", source), ("example", Show(value)), ("exampleFixed", Show(fixedValue)), ("variant", main.Variant)),
            off != null ? new[] { new TextEdit(off.Value, value.Length, fixedValue) } : null,
            severity: onlyHint ? Severity.Information : null, category: onlyHint ? DiagnosticCategory.PotentialProblem : null,
            suggestion: onlyHint);
    }

    private static bool IsDatePart(string t) => t.Length > 0 && (t[0] is 'y' or 'Y' or 'd' or 'D') && !t.StartsWith("ddd", StringComparison.Ordinal);
    private static bool IsTimePart(string t) => t.Length > 0 && (t[0] is 'H' or 'h' or 's' or 'S' or 'f' or 't');

    /// <summary>Runs of the same format letter: "yyyyMMdd_HHmmss" → yyyy, MM, dd, HH, mm, ss (with their positions).</summary>
    private static List<(int Pos, string Text)> Tokens(string format)
    {
        var list = new List<(int, string)>();
        for (int i = 0; i < format.Length;)
        {
            char c = format[i];
            if (!DateLetters.Contains(c) && c is not ('Y' or 'D' or 'S')) { i++; continue; }
            int j = i;
            while (j < format.Length && format[j] == c) j++;
            list.Add((i, format[i..j]));
            i = j;
        }
        return list;
    }
}
