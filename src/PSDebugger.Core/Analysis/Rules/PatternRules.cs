using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Wildcards (-like) and regular expressions (-match):
/// PSD6010 regular expression used with -like, PSD6011 regex details (anchored pattern tested against the full path,
/// invalid escape such as \_, missing ^ before Substring(0, …), pattern does not fit the example in the task).
/// </summary>
internal static class PatternRules
{
    /// <summary>
    /// Syntax that only exists in regular expressions and is never written in a -like wildcard pattern:
    /// ^ at the start, (?…), [^…], a quantifier + or {n} after \d/\w/\s, a class, a group or a dot, (a|b) alternatives.
    /// </summary>
    private static readonly Regex StrongRegexSyntax = new(@"^\^|\(\?|\[\^|(\\[dDwWsS]|[\]\).])(\+|\{\d+(,\d*)?\})|\([^()|]*\|[^()]*\)", RegexOptions.Compiled);

    /// <summary>Hints that only count together: an escape like \d or \. and $ at the end ("\.jpg$").</summary>
    private static readonly Regex WeakEscape = new(@"\\[dDwWsSbB.]", RegexOptions.Compiled);

    /// <summary>* or ? used as a wildcard (not as a quantifier after a regex atom such as .* or \d?).</summary>
    private static readonly Regex WildcardUse = new(@"(?<![.\])}+*?]|\\[dDwWsS])[*?]", RegexOptions.Compiled);

    /// <summary>A file system path: C:\…, \\server\…, *\folder\*, a trailing backslash.</summary>
    private static bool LooksLikePath(string p) =>
        p.Contains(":\\", StringComparison.Ordinal) || p.StartsWith("\\\\", StringComparison.Ordinal)
        || p.Contains("*\\", StringComparison.Ordinal) || p.Contains("\\*", StringComparison.Ordinal) || p.EndsWith('\\');

    /// <summary>
    /// Is the -like pattern really a regular expression? Paths ("C:\Daten\*", "*\System32\*") and ordinary
    /// wildcards ("*.*", "Backup.*") are not: there \D, \S or .* are folder names and wildcards.
    /// </summary>
    public static bool LooksLikeRegex(string pattern)
    {
        if (StrongRegexSyntax.IsMatch(pattern)) return true;
        if (LooksLikePath(pattern) || WildcardUse.IsMatch(pattern)) return false;
        int weak = (WeakEscape.IsMatch(pattern) ? 1 : 0) + (pattern.EndsWith('$') && !pattern.EndsWith("`$", StringComparison.Ordinal) ? 1 : 0);
        return weak >= 2;
    }

    /// <summary>
    /// The pattern is unambiguously meant as a regular expression, so -like → -match can be applied without asking:
    /// a valid .NET regex, anchored with ^ or $, with regex classes or quantifiers, and neither a path nor a wildcard pattern.
    /// </summary>
    private static bool IsUnambiguousRegex(string p) =>
        IsValid(p) && (p.StartsWith('^') || p.EndsWith('$'))
        && Regex.IsMatch(p, @"\\[dws]|\[[^\]]+\]|\{\d+(,\d*)?\}|\.[*+]")
        && !LooksLikePath(p) && !WildcardUse.IsMatch(p);

    /// <summary>The pattern with unnecessary backslashes before "_" removed, when that makes an invalid regex valid.</summary>
    public static string? FixEscapes(string pattern)
    {
        if (IsValid(pattern) || !pattern.Contains("\\_", StringComparison.Ordinal)) return null;
        var fixedPattern = pattern.Replace("\\_", "_", StringComparison.Ordinal);
        return IsValid(fixedPattern) ? fixedPattern : null;
    }

    public static bool IsValid(string pattern)
    {
        try { _ = new Regex(pattern); return true; }
        catch (ArgumentException) { return false; }
    }

    private static bool IsLike(TokenKind k) => k is TokenKind.Ilike or TokenKind.Clike or TokenKind.Inotlike or TokenKind.Cnotlike;
    private static bool IsMatch(TokenKind k) => k is TokenKind.Imatch or TokenKind.Cmatch or TokenKind.Inotmatch or TokenKind.Cnotmatch;

    private static string MatchFor(string likeOperator) => likeOperator.ToLowerInvariant() switch
    {
        "-like" => "-match", "-ilike" => "-imatch", "-clike" => "-cmatch",
        "-notlike" => "-notmatch", "-inotlike" => "-inotmatch", "-cnotlike" => "-cnotmatch",
        _ => "-match"
    };

    public static void Run(AnalysisContext ctx)
    {
        var samples = Samples(ctx);
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            if (!IsLike(bin.Operator) && !IsMatch(bin.Operator)) continue;
            if (bin.Right is not StringConstantExpressionAst pat) continue;
            var op = bin.ErrorPosition;
            CheckPattern(ctx, bin.Left, pat, op.Text, op.StartOffset, op.EndOffset, bin, samples);
        }
        // Where-Object Name -like '^\d{8}' (simplified syntax)
        foreach (var cmd in Commands(ctx))
        {
            if (!Is(CanonicalName(ctx, cmd), "Where-Object")) continue;
            var els = cmd.CommandElements;
            for (int j = 1; j < els.Count - 1; j++)
            {
                if (els[j] is not CommandParameterAst cp || els[j + 1] is not StringConstantExpressionAst pat) continue;
                if (!Regex.IsMatch(cp.ParameterName, "^[ic]?(not)?(like|match)$", RegexOptions.IgnoreCase)) continue;
                var prop = j > 1 ? els[j - 1] as StringConstantExpressionAst : null;
                CheckPattern(ctx, prop, pat, cp.Extent.Text, cp.Extent.StartOffset, cp.Extent.EndOffset, cmd, samples);
            }
        }
        // invalid escapes also in -replace / -split / Select-String -Pattern
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
            if (bin.Operator is TokenKind.Ireplace or TokenKind.Creplace or TokenKind.Isplit or TokenKind.Csplit)
            {
                var pat = bin.Right as StringConstantExpressionAst ?? (bin.Right as ArrayLiteralAst)?.Elements.FirstOrDefault() as StringConstantExpressionAst;
                if (pat != null) InvalidEscape(ctx, pat);
            }
        foreach (var cmd in Commands(ctx))
            if (Is(CanonicalName(ctx, cmd), "Select-String") && CommandArgs.Bind(cmd, ctx.Resolve("Select-String")) is var a
                && !a.Has("SimpleMatch") && (a.Named("Pattern") ?? a.Positional(0)) is StringConstantExpressionAst sp)
                InvalidEscape(ctx, sp);
    }

    private static void CheckPattern(AnalysisContext ctx, Ast? left, StringConstantExpressionAst pat, string opText, int opStart, int opEnd, Ast where, List<string> samples)
    {
        var p = pat.Value;
        bool like = opText.Contains("like", StringComparison.OrdinalIgnoreCase);
        var leftMember = left switch
        {
            MemberExpressionAst { Member: StringConstantExpressionAst m } => m,
            StringConstantExpressionAst s => s,
            _ => null
        };

        // PSD6010: a regular expression with -like never matches
        if (like && LooksLikeRegex(p))
        {
            // -match only when the pattern is a valid .NET regex (otherwise -match fails at run time);
            // applied without asking only when it is unambiguously a regex
            ctx.Report("PSD6010", where.Extent, A(("op", opText), ("pattern", p), ("match", MatchFor(opText))),
                IsValid(p) ? new[] { new TextEdit(opStart, opEnd - opStart, MatchFor(opText)) } : null,
                suggestion: !IsUnambiguousRegex(p));
            like = false;   // the remaining checks read the pattern as the regex it is
        }

        // PSD6011 fullName: an anchored pattern tested against C:\…\name never matches
        if (leftMember != null && Is(leftMember.Value, "FullName"))
        {
            bool pathChars = p.Contains(':') || p.Contains('/') || (like ? p.Contains('\\') : p.Contains("\\\\", StringComparison.Ordinal));
            bool anchored = like ? p.Length > 0 && !p.StartsWith('*') : p.StartsWith('^');
            if (anchored && !pathChars)
            {
                var off = Flow.ValueOffset(leftMember);
                ctx.Report("PSD6011", where.Extent, A(("pattern", p), ("member", leftMember.Value), ("variant", "fullName")),
                    off != null ? new[] { new TextEdit(off.Value, leftMember.Value.Length, "Name") } : null);
            }
        }
        if (like) return;

        InvalidEscape(ctx, pat);

        // PSD6011 noAnchor: -match '\d{8}' … later .Substring(0, 8) reads the START of the name
        if (!p.StartsWith('^') && p.Contains("\\d", StringComparison.Ordinal) && left != null && IsValid(p))
        {
            var leftText = left.Extent.Text;
            var scope = (Ast?)FollowingScope(where) ?? where;
            var sub = scope.FindAll(a => a is InvokeMemberExpressionAst { Member: StringConstantExpressionAst { Value: var mv } } inv
                && mv.Equals("Substring", StringComparison.OrdinalIgnoreCase) && inv.Arguments is { Count: > 0 } args && Flow.Int(args[0]) == 0
                && inv.Extent.StartOffset >= where.Extent.EndOffset
                && inv.Expression.Extent.Text.Equals(leftText, StringComparison.OrdinalIgnoreCase), true).FirstOrDefault();
            var off = Flow.ValueOffset(pat);
            if (sub != null && off != null)
                ctx.Report("PSD6011", pat.Extent, A(("pattern", p), ("substring", sub.Extent.Text), ("variant", "noAnchor")),
                    new[] { AnalysisContext.Insert(off.Value, "^") }, suggestion: true);
        }

        // PSD6011 sample: the pattern does not fit any example file name named in the task
        if (samples.Count > 0 && p.Contains("\\d", StringComparison.Ordinal) && IsValid(p)
            && (leftMember != null && Is(leftMember.Value, "Name", "BaseName") || left is VariableExpressionAst lv && lv.VariablePath.UserPath.Contains("name", StringComparison.OrdinalIgnoreCase)))
        {
            var target = leftMember != null && Is(leftMember.Value, "BaseName") ? samples.Select(s => Path.GetFileNameWithoutExtension(s)).ToList() : samples;
            if (!target.Any(s => Regex.IsMatch(s, p, RegexOptions.IgnoreCase)))
                ctx.Report("PSD6011", pat.Extent, A(("pattern", p), ("sample", target[0]), ("variant", "sample")));
        }
    }

    /// <summary>Where code that relies on a successful test lives: the if branch, or the rest of the pipeline.</summary>
    private static Ast? FollowingScope(Ast test)
    {
        for (var a = test.Parent; a != null; a = a.Parent)
        {
            if (a is IfStatementAst ifs) return ifs;
            if (a is PipelineAst p && p.PipelineElements.Count > 1) return p;
            // leave the script block of Where-Object { … } and continue with its pipeline
            if (a is NamedBlockAst { Parent: ScriptBlockAst { Parent: ScriptBlockExpressionAst } }) continue;
            if (a is StatementBlockAst or NamedBlockAst) return null;
        }
        return null;
    }

    private static void InvalidEscape(AnalysisContext ctx, StringConstantExpressionAst pat)
    {
        var fixedPattern = FixEscapes(pat.Value);
        if (fixedPattern == null) return;
        var off = Flow.ValueOffset(pat);
        var edits = new List<TextEdit>();
        if (off != null)
            for (int i = pat.Value.IndexOf("\\_", StringComparison.Ordinal); i >= 0; i = pat.Value.IndexOf("\\_", i + 2, StringComparison.Ordinal))
                edits.Add(new TextEdit(off.Value + i, 1, ""));
        if (ctx.Findings.Any(f => f.RuleId == "PSD6011" && f.StartOffset == pat.Extent.StartOffset && f.Args.TryGetValue("variant", out var v) && v == "invalidEscape")) return;
        ctx.Report("PSD6011", pat.Extent, A(("pattern", pat.Value), ("corrected", fixedPattern), ("variant", "invalidEscape")), edits);
    }

    /// <summary>File names the task gives as valid examples ("z. B. 20251231_235959.jpg").</summary>
    private static List<string> Samples(AnalysisContext ctx)
    {
        var list = new List<string>();
        foreach (var t in ctx.Script.Tokens.Where(t => t.Kind == TokenKind.Comment))
            foreach (var line in t.Text.Split('\n'))
            {
                if (!Regex.IsMatch(line, @"beispiel|z\.\s?b\.|\bzb\b|e\.g\.|example|format|aussehen|hei(ß|ss)en|benannt|named", RegexOptions.IgnoreCase)) continue;
                foreach (Match m in Regex.Matches(line, @"(?<![\w\\/.-])[\w-]*\d[\w-]*\.(jpe?g|png|gif|heic|txt|log|csv|mp4|mov|pdf|docx?)\b", RegexOptions.IgnoreCase))
                    list.Add(m.Value);
            }
        return list;
    }
}
