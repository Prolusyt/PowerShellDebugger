using System.Management.Automation.Language;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD1001–PSD1010: parser errors and typical syntax mistakes of Bash/C users.</summary>
internal static class SyntaxRules
{
    private static readonly string[] BashElif = { "elif", "elsif", "elsf", "elseiff", "else-if" };
    private static readonly string[] BashKeywords = { "fi", "then", "done", "esac" };

    public static void Run(AnalysisContext ctx)
    {
        var s = ctx.Script;
        var tokens = s.Tokens;
        var smartLines = new HashSet<int>();

        Token? PrevSignificant(int i)
        {
            for (int j = i - 1; j >= 0; j--)
                if (tokens[j].Kind is not (TokenKind.NewLine or TokenKind.Comment or TokenKind.LineContinuation)) return tokens[j];
            return null;
        }
        Token? NextSignificant(int i, bool skipNewLines = true)
        {
            for (int j = i + 1; j < tokens.Length; j++)
                if (!(tokens[j].Kind is TokenKind.Comment or TokenKind.LineContinuation || (skipNewLines && tokens[j].Kind == TokenKind.NewLine))) return tokens[j];
            return null;
        }

        for (int i = 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            var prev = PrevSignificant(i);
            bool statementStart = prev == null || prev.Kind is TokenKind.NewLine or TokenKind.Semi or TokenKind.LCurly or TokenKind.RCurly
                || tokens[i - 1].Kind == TokenKind.NewLine;

            // PSD1006: elif / elsif / else if
            if (t.Kind is TokenKind.Identifier or TokenKind.Generic && Is(t.Text, BashElif) && statementStart)
            {
                smartLines.Add(t.Extent.StartLineNumber);
                ctx.Report("PSD1006", t.Extent, A(("word", t.Text), ("variant", prev?.Kind == TokenKind.RCurly ? "" : "noIf")),
                    new[] { AnalysisContext.Replace(t.Extent, "elseif") });
                continue;
            }
            if (t.Kind == TokenKind.Else && NextSignificant(i) is { Kind: TokenKind.If } nextIf)
            {
                smartLines.Add(t.Extent.StartLineNumber);
                smartLines.Add(nextIf.Extent.StartLineNumber);
                ctx.Report("PSD1006", t.Extent.StartOffset, nextIf.Extent.EndOffset, A(("word", "else if"), ("variant", "elseIf")),
                    new[] { new TextEdit(t.Extent.StartOffset, nextIf.Extent.EndOffset - t.Extent.StartOffset, "elseif") });
                continue;
            }

            // PSD1007: Bash keywords used as commands
            if (t.Kind is TokenKind.Identifier or TokenKind.Generic && Is(t.Text, BashKeywords) && statementStart
                && !ctx.Functions.ContainsKey(t.Text))
            {
                smartLines.Add(t.Extent.StartLineNumber);
                string replacement = t.Text.ToLowerInvariant() switch { "then" => "{", _ => "}" };
                ctx.Report("PSD1007", t.Extent, A(("word", t.Text), ("replacement", replacement)));
                continue;
            }

            // PSD1008: == and != (C / Bash comparison)
            if (t.Kind == TokenKind.Equals && i + 1 < tokens.Length && tokens[i + 1].Kind == TokenKind.Equals
                && tokens[i + 1].Extent.StartOffset == t.Extent.EndOffset)
            {
                smartLines.Add(t.Extent.StartLineNumber);
                ctx.Report("PSD1008", t.Extent.StartOffset, tokens[i + 1].Extent.EndOffset, A(("op", "=="), ("ps", "-eq")),
                    new[] { new TextEdit(t.Extent.StartOffset, tokens[i + 1].Extent.EndOffset - t.Extent.StartOffset, "-eq") });
                i++;
                continue;
            }
            if (t.Kind == TokenKind.Exclaim && i + 1 < tokens.Length && tokens[i + 1].Kind == TokenKind.Equals
                && tokens[i + 1].Extent.StartOffset == t.Extent.EndOffset)
            {
                smartLines.Add(t.Extent.StartLineNumber);
                ctx.Report("PSD1008", t.Extent.StartOffset, tokens[i + 1].Extent.EndOffset, A(("op", "!="), ("ps", "-ne")),
                    new[] { new TextEdit(t.Extent.StartOffset, tokens[i + 1].Extent.EndOffset - t.Extent.StartOffset, "-ne") });
                i++;
                continue;
            }
            // >= / <= : redirection operators followed by '=' (Bash/C comparison)
            // (the tokenizer reads ">=" as Redirection ">" followed by a Generic token "=" or "=3")
            if ((t.Text == ">" || t.Text == "<") && i + 1 < tokens.Length
                && (tokens[i + 1].Kind == TokenKind.Equals || tokens[i + 1].Text.StartsWith("=", StringComparison.Ordinal))
                && tokens[i + 1].Extent.StartOffset == t.Extent.EndOffset)
            {
                smartLines.Add(t.Extent.StartLineNumber);
                var ps = t.Text == ">" ? "-ge" : "-le";
                int after = t.Extent.StartOffset + 2;
                bool glued = after < s.Text.Length && !char.IsWhiteSpace(s.Text[after]);
                ctx.Report("PSD6003", t.Extent.StartOffset, after, A(("op", t.Text + "="), ("ps", ps), ("file", ""), ("variant", "orEqual")),
                    new[] { new TextEdit(t.Extent.StartOffset, 2, glued ? ps + " " : ps) });
                i++;
                continue;
            }
            if (t.Text == "<" && t.Kind != TokenKind.Comment && InCondition(s.Ast, t.Extent.StartOffset))
            {
                smartLines.Add(t.Extent.StartLineNumber);
                ctx.Report("PSD6003", t.Extent, A(("op", "<"), ("ps", "-lt"), ("file", ""), ("variant", "lessThan")), new[] { AnalysisContext.Replace(t.Extent, "-lt") });
                continue;
            }

            // && / || inside an if/while condition: Bash/C "and"/"or"
            if (t.Kind is TokenKind.AndAnd or TokenKind.OrOr && InCondition(s.Ast, t.Extent.StartOffset))
            {
                smartLines.Add(t.Extent.StartLineNumber);
                var ps = t.Kind == TokenKind.AndAnd ? "-and" : "-or";
                ctx.Report("PSD1008", t.Extent, A(("op", t.Text), ("ps", ps), ("variant", "logical")), new[] { AnalysisContext.Replace(t.Extent, ps) });
                continue;
            }

            // PSD1009: -not Command  (needs parentheses)
            if (t.Kind is TokenKind.Not or TokenKind.Exclaim && i + 1 < tokens.Length
                && tokens[i + 1].Kind is TokenKind.Generic or TokenKind.Identifier && TextUtil.IsVerbNoun(tokens[i + 1].Text))
            {
                var cmdTok = tokens[i + 1];
                smartLines.Add(t.Extent.StartLineNumber);
                int depth = 0, close = -1;
                for (int j = i + 2; j < tokens.Length; j++)
                {
                    var k = tokens[j].Kind;
                    if (k is TokenKind.LParen or TokenKind.DollarParen or TokenKind.AtParen or TokenKind.LCurly or TokenKind.AtCurly or TokenKind.LBracket) depth++;
                    else if (k is TokenKind.RCurly or TokenKind.RBracket) depth--;
                    else if (k == TokenKind.RParen)
                    {
                        if (depth == 0) { close = tokens[j].Extent.StartOffset; break; }
                        depth--;
                    }
                    else if (k is TokenKind.NewLine or TokenKind.Semi or TokenKind.EndOfInput) break;
                }
                var edits = new List<TextEdit>();
                if (close > 0)
                {
                    edits.Add(new TextEdit(cmdTok.Extent.StartOffset, 0, "("));
                    edits.Add(new TextEdit(close, 0, ")"));
                }
                ctx.Report("PSD1009", t.Extent.StartOffset, cmdTok.Extent.EndOffset, A(("op", t.Text), ("command", cmdTok.Text)), edits);
                continue;
            }
        }

        // PSD1010: param(...) that is not the first statement
        foreach (var cmd in Commands(ctx))
        {
            if (!Is(cmd.GetCommandName(), "param")) continue;
            smartLines.Add(cmd.Extent.StartLineNumber);
            var edits = new List<TextEdit>();
            var scope = TypeInference.ScopeOf(cmd) as ScriptBlockAst;
            if (scope != null && scope.ParamBlock == null && cmd.Parent is PipelineAst pl && pl.PipelineElements.Count == 1)
            {
                var first = scope.EndBlock?.Statements.FirstOrDefault() ?? scope.ProcessBlock?.Statements.FirstOrDefault();
                if (first != null && first != pl)
                {
                    var line = s.GetLine(first.Extent.StartLineNumber);
                    edits.Add(new TextEdit(first.Extent.StartOffset, 0, cmd.Extent.Text + Environment.NewLine + Indent(line)));
                    edits.Add(RemoveLine(ctx, pl));
                }
            }
            ctx.Report("PSD1010", cmd.Extent, A(("code", TextUtil.Shorten(cmd.Extent.Text, 60))), edits);
        }

        // Parser errors
        var reportedLines = new HashSet<int>();
        foreach (var err in s.Errors)
        {
            int line = err.Extent.StartLineNumber;
            string id = err.ErrorId;
            if (id == "MissingEndCurlyBrace")
            {
                ReportMissingBrace(ctx, err);
                continue;
            }
            if (smartLines.Contains(line)) continue;
            if (!reportedLines.Add(line)) continue; // follow-up errors on the same line
            string rule = id switch
            {
                _ when id.StartsWith("MissingEndParenthesis", StringComparison.Ordinal) => "PSD1003",
                "MissingEndSquareBracket" or "EndSquareBracketExpectedAtEndOfAttribute" or "MissingEndSquareBracketInArrayIndex" => "PSD1004",
                "TerminatorExpectedAtEndOfString" or "WhitespaceBeforeHereStringFooter" => "PSD1005",
                "RedirectionNotSupported" => "PSD6003",
                _ => "PSD1001"
            };
            var args = A(("message", err.Message), ("errorId", id), ("token", TextUtil.Shorten(err.Extent.Text, 40)));
            if (rule == "PSD1001") args["variant"] = id;
            if (rule == "PSD6003") args["variant"] = "lessThan";
            int end = err.Extent.EndOffset > err.Extent.StartOffset ? err.Extent.EndOffset : Math.Min(s.Text.Length, err.Extent.StartOffset + 1);
            ctx.Report(rule, err.Extent.StartOffset, end, args, category: DiagnosticCategory.SyntaxError, severity: Severity.Error);
        }
    }

    private static bool InCondition(Ast root, int offset)
    {
        foreach (var ifs in root.FindAll(a => a is IfStatementAst, true).Cast<IfStatementAst>())
            foreach (var c in ifs.Clauses)
                if (c.Item1.Extent.StartOffset <= offset && offset <= c.Item1.Extent.EndOffset) return true;
        foreach (var w in root.FindAll(a => a is LoopStatementAst, true).Cast<LoopStatementAst>())
            if (w.Condition != null && w.Condition.Extent.StartOffset <= offset && offset <= w.Condition.Extent.EndOffset) return true;
        return false;
    }

    /// <summary>Missing '}' : find the opening brace and suggest where the closing brace probably belongs (by indentation).</summary>
    private static void ReportMissingBrace(AnalysisContext ctx, ParseError err)
    {
        var s = ctx.Script;
        int openLine = err.Extent.StartLineNumber;
        var openText = s.GetLine(openLine);
        // the block's indentation is the indentation of the line with the opening brace
        var indent = Indent(openText);
        int insertLine = -1;
        for (int l = openLine + 1; l <= s.Lines.Length; l++)
        {
            var text = s.GetLine(l);
            var trimmed = text.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            var ind = Indent(text);
            if (ind.Length <= indent.Length && !trimmed.StartsWith('}'))
            {
                insertLine = l;
                break;
            }
            if (ind.Length <= indent.Length && trimmed.StartsWith('}')) break; // a brace at this level exists: the missing one is further inside
        }
        var edits = new List<TextEdit>();
        string where;
        if (insertLine > 0)
        {
            // insert after the last non-empty line before insertLine
            int l = insertLine - 1;
            while (l > openLine && s.GetLine(l).Trim().Length == 0) l--;
            int offset = l < s.Lines.Length ? s.LineStartOffset(l + 1) : s.Text.Length;
            var nl = s.Text.Contains("\r\n") ? "\r\n" : "\n";
            edits.Add(new TextEdit(offset, 0, indent + "}" + nl));
            where = (l + 1).ToString();
        }
        else
        {
            var nl = s.Text.Contains("\r\n") ? "\r\n" : "\n";
            edits.Add(new TextEdit(s.Text.Length, 0, (s.Text.EndsWith('\n') ? "" : nl) + indent + "}" + nl));
            where = (s.Lines.Length + 1).ToString();
        }
        int start = err.Extent.StartOffset;
        int end = Math.Max(start + 1, Math.Min(s.Text.Length, err.Extent.EndOffset));
        ctx.Report("PSD1002", start, Math.Min(end, s.LineStartOffset(openLine) + openText.Length),
            A(("openLine", openLine.ToString()), ("insertLine", where), ("opening", TextUtil.Shorten(openText.Trim(), 60))), edits,
            category: DiagnosticCategory.SyntaxError, severity: Severity.Error);
    }
}
