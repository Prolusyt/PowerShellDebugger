using System.Management.Automation.Language;
using System.Text;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Formatting;

public sealed class FormatOptions
{
    public int IndentSize { get; set; } = 4;
    public bool UseTabs { get; set; }
    /// <summary>"if(" -> "if (", "){" -> ") {", "}else" -> "} else".</summary>
    public bool SpaceAroundKeywords { get; set; } = true;
    /// <summary>"$a=1" -> "$a = 1".</summary>
    public bool SpaceAroundAssignment { get; set; } = true;
    /// <summary>"1,2" -> "1, 2".</summary>
    public bool SpaceAfterComma { get; set; } = true;
    public int MaxBlankLines { get; set; } = 2;
    public bool TrimTrailingWhitespace { get; set; } = true;
}

public sealed class FormatResult
{
    public string Text { get; init; } = "";
    public bool Changed { get; init; }
    /// <summary>The formatted text has exactly the same tokens as the original (behaviour unchanged).</summary>
    public bool Verified { get; init; }
    public string? Error { get; init; }
    public List<string> Notes { get; } = new();
}

/// <summary>
/// Behaviour-preserving formatter: changes only indentation, blank lines, trailing whitespace and
/// the whitespace between separate tokens. After formatting, the token stream of the result is
/// compared with the original; if anything differs, the original text is returned unchanged.
/// </summary>
public static class Formatter
{
    public static FormatResult Format(string text, FormatOptions? options = null)
    {
        options ??= new FormatOptions();
        if (string.IsNullOrEmpty(text)) return new FormatResult { Text = text, Verified = true };
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";

        Parser.ParseInput(text, out var originalTokens, out var originalErrors);
        string step = Spacing(text, originalTokens, options);
        step = Indentation(step, options, nl);

        Parser.ParseInput(step, out var newTokens, out var newErrors);
        var result = new FormatResult();
        if (!SameTokens(originalTokens, newTokens) || originalErrors.Length != newErrors.Length)
        {
            return new FormatResult
            {
                Text = text,
                Changed = false,
                Verified = false,
                Error = Loc.Pick("Die Formatierung wurde abgebrochen, weil sie den Code verändert hätte. Der Code bleibt unverändert.",
                    "Formatting was cancelled because it would have changed the code. The code is left unchanged.")
            };
        }
        var r = new FormatResult { Text = step, Changed = step != text, Verified = true };
        if (originalErrors.Length > 0)
            r.Notes.Add(Loc.Pick("Hinweis: Das Skript enthält Syntaxfehler. Die Einrückung kann deshalb an manchen Stellen ungenau sein.",
                "Note: the script contains syntax errors, so the indentation may be inaccurate in places."));
        return r;
    }

    // ------------------------------------------------------------------ spacing between tokens

    private static readonly HashSet<TokenKind> ConditionKeywords = new()
    { TokenKind.If, TokenKind.ElseIf, TokenKind.While, TokenKind.For, TokenKind.Foreach, TokenKind.Switch, TokenKind.Until, TokenKind.Catch };

    private static readonly HashSet<TokenKind> BlockKeywords = new()
    { TokenKind.Else, TokenKind.Try, TokenKind.Finally, TokenKind.Do, TokenKind.Begin, TokenKind.Process, TokenKind.End };

    private static readonly HashSet<TokenKind> AfterCloseBrace = new()
    { TokenKind.Else, TokenKind.ElseIf, TokenKind.Catch, TokenKind.Finally, TokenKind.Until, TokenKind.While };

    private static string Spacing(string text, Token[] tokens, FormatOptions o)
    {
        var inserts = new List<int>();
        for (int i = 0; i + 1 < tokens.Length; i++)
        {
            var a = tokens[i];
            var b = tokens[i + 1];
            if (a.Extent.EndOffset != b.Extent.StartOffset) continue; // already separated
            if (b.Kind is TokenKind.NewLine or TokenKind.EndOfInput) continue;
            bool add = false;
            if (o.SpaceAroundKeywords)
            {
                if (ConditionKeywords.Contains(a.Kind) && b.Kind == TokenKind.LParen) add = true;
                else if (BlockKeywords.Contains(a.Kind) && b.Kind == TokenKind.LCurly) add = true;
                else if (a.Kind == TokenKind.RParen && b.Kind == TokenKind.LCurly && OpensBlock(tokens, i)) add = true;
                else if (a.Kind == TokenKind.RCurly && AfterCloseBrace.Contains(b.Kind)) add = true;
                else if (b.Kind == TokenKind.LCurly && i > 0 && tokens[i - 1].Kind is TokenKind.Function or TokenKind.Filter or TokenKind.Workflow) add = true;
            }
            if (o.SpaceAroundAssignment && IsAssignment(a, b, tokens, i)) add = true;
            if (o.SpaceAfterComma && a.Kind == TokenKind.Comma && !InTypeLiteral(tokens, i)) add = true;
            if (add) inserts.Add(a.Extent.EndOffset);
        }
        if (inserts.Count == 0) return text;
        var sb = new StringBuilder(text);
        foreach (var off in inserts.Distinct().OrderByDescending(x => x)) sb.Insert(off, ' ');
        return sb.ToString();
    }

    /// <summary>")" followed by "{" belongs to if/while/foreach/function(...) — not e.g. a method call followed by a script block argument.</summary>
    private static bool OpensBlock(Token[] tokens, int closeIndex)
    {
        int depth = 0;
        for (int j = closeIndex; j >= 0; j--)
        {
            var k = tokens[j].Kind;
            if (k == TokenKind.RParen) depth++;
            else if (k is TokenKind.LParen or TokenKind.DollarParen or TokenKind.AtParen)
            {
                depth--;
                if (depth == 0)
                {
                    if (k != TokenKind.LParen || j == 0) return false;
                    var before = tokens[j - 1];
                    return ConditionKeywords.Contains(before.Kind) || before.Kind == TokenKind.Identifier && j >= 2 && tokens[j - 2].Kind is TokenKind.Function or TokenKind.Filter;
                }
            }
        }
        return false;
    }

    private static bool IsAssignment(Token a, Token b, Token[] tokens, int i)
    {
        // a space before or after an assignment operator that is its own token
        if ((a.TokenFlags & TokenFlags.AssignmentOperator) != 0 && a.Kind != TokenKind.Equals) return b.Kind != TokenKind.NewLine;
        if ((b.TokenFlags & TokenFlags.AssignmentOperator) != 0 && b.Kind != TokenKind.Equals) return true;
        if (a.Kind == TokenKind.Equals) return i > 0 && tokens[i - 1].Kind != TokenKind.Equals && b.Kind is not (TokenKind.Equals or TokenKind.NewLine);
        if (b.Kind == TokenKind.Equals) return a.Kind is not (TokenKind.Equals or TokenKind.Exclaim) && a.Text is not (">" or "<") && i + 2 < tokens.Length && tokens[i + 2].Kind != TokenKind.Equals;
        return false;
    }

    private static bool InTypeLiteral(Token[] tokens, int commaIndex)
    {
        int depth = 0;
        for (int j = commaIndex - 1; j >= 0; j--)
        {
            var k = tokens[j].Kind;
            if (k == TokenKind.RBracket) depth++;
            else if (k == TokenKind.LBracket)
            {
                if (depth == 0) return true;
                depth--;
            }
            else if (k is TokenKind.NewLine or TokenKind.LParen or TokenKind.LCurly or TokenKind.AtParen or TokenKind.AtCurly) return false;
            if ((tokens[j].TokenFlags & TokenFlags.TypeName) != 0 && depth == 0) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ indentation

    private sealed class Opener
    {
        public TokenKind Kind;
        public int Contribution;
        public int Line;
    }

    private static string Indentation(string text, FormatOptions o, string nl)
    {
        Parser.ParseInput(text, out var tokens, out _);
        var lines = SplitLines(text);
        var lineStarts = new int[lines.Count];
        int pos = 0;
        for (int i = 0; i < lines.Count; i++) { lineStarts[i] = pos; pos += lines[i].Text.Length + lines[i].Ending.Length; }

        // lines that start inside a multi-line token (here-string, block comment, multi-line string) are left alone
        var frozenStart = new bool[lines.Count];
        var frozenEnd = new bool[lines.Count];
        foreach (var t in tokens)
        {
            if (t.Extent.StartLineNumber == t.Extent.EndLineNumber || t.Kind is TokenKind.NewLine or TokenKind.LineContinuation) continue;
            for (int l = t.Extent.StartLineNumber + 1; l <= t.Extent.EndLineNumber && l <= lines.Count; l++) frozenStart[l - 1] = true;
            for (int l = t.Extent.StartLineNumber; l < t.Extent.EndLineNumber && l <= lines.Count; l++) frozenEnd[l - 1] = true;
        }

        // per line: first significant token, leading closers, and the level at line start
        var stack = new List<Opener>();
        var levelAtLine = new int[lines.Count];
        var leadingClosers = new int[lines.Count];
        var continuation = new bool[lines.Count];
        int ti = 0;
        Token? lastSignificantOfPrevLine = null;
        for (int l = 0; l < lines.Count; l++)
        {
            int lineNo = l + 1;
            levelAtLine[l] = stack.Sum(s => s.Contribution);
            bool first = true;
            Token? lastSignificant = null;
            while (ti < tokens.Length && tokens[ti].Extent.StartLineNumber == lineNo)
            {
                var t = tokens[ti];
                if (t.Kind is TokenKind.NewLine or TokenKind.EndOfInput) { ti++; continue; }
                if (first)
                {
                    // count closers at the beginning of the line: "}", "})", ")"
                    int k = ti, closers = 0, contrib = 0;
                    var copy = stack.ToList();
                    while (k < tokens.Length && tokens[k].Extent.StartLineNumber == lineNo && IsCloser(tokens[k].Kind) && copy.Count > 0)
                    {
                        contrib += copy[^1].Contribution;
                        copy.RemoveAt(copy.Count - 1);
                        closers++;
                        k++;
                    }
                    leadingClosers[l] = contrib;
                    continuation[l] = t.Kind == TokenKind.Pipe || IsContinuation(lastSignificantOfPrevLine);
                    // a comma inside (...) or @(...) is a list that the bracket already indents
                    if (continuation[l] && lastSignificantOfPrevLine?.Kind == TokenKind.Comma && stack.Count > 0
                        && stack[^1].Kind is TokenKind.LParen or TokenKind.AtParen or TokenKind.DollarParen)
                        continuation[l] = false;
                    first = false;
                }
                if (IsOpener(t.Kind))
                {
                    // only the first bracket still open on a line indents the following lines
                    stack.Add(new Opener { Kind = t.Kind, Line = lineNo, Contribution = stack.Any(s => s.Line == lineNo) ? 0 : 1 });
                }
                else if (IsCloser(t.Kind) && stack.Count > 0)
                {
                    stack.RemoveAt(stack.Count - 1);
                }
                if (t.Kind is not (TokenKind.Comment)) lastSignificant = t;
                ti++;
            }
            // a statement continued with "|" or "`" keeps its continuation
            if (lastSignificant != null) lastSignificantOfPrevLine = lastSignificant;
            else if (lines[l].Text.Trim().Length == 0) { /* blank line: keep previous */ }
        }

        var unit = o.UseTabs ? "\t" : new string(' ', o.IndentSize);
        var sb = new StringBuilder();
        int blank = 0;
        for (int l = 0; l < lines.Count; l++)
        {
            var (lineText, ending) = lines[l];
            if (frozenStart[l])
            {
                sb.Append(lineText).Append(ending);
                blank = 0;
                continue;
            }
            var trimmedStart = lineText.TrimStart(' ', '\t');
            bool isBlank = trimmedStart.Trim().Length == 0;
            if (isBlank)
            {
                if (frozenEnd[l]) { sb.Append(lineText).Append(ending); continue; }
                blank++;
                if (blank > o.MaxBlankLines) continue;
                sb.Append(ending);
                continue;
            }
            blank = 0;
            int level = Math.Max(0, levelAtLine[l] - leadingClosers[l]) + (continuation[l] ? 1 : 0);
            var content = trimmedStart;
            if (o.TrimTrailingWhitespace && !frozenEnd[l]) content = content.TrimEnd(' ', '\t');
            for (int i = 0; i < level; i++) sb.Append(unit);
            sb.Append(content).Append(ending);
        }
        return sb.ToString();
    }

    private static bool IsOpener(TokenKind k) => k is TokenKind.LCurly or TokenKind.AtCurly or TokenKind.LParen or TokenKind.DollarParen or TokenKind.AtParen;
    private static bool IsCloser(TokenKind k) => k is TokenKind.RCurly or TokenKind.RParen;

    private static bool IsContinuation(Token? t) =>
        t != null && (t.Kind is TokenKind.Pipe or TokenKind.LineContinuation or TokenKind.AndAnd or TokenKind.OrOr
            or TokenKind.And or TokenKind.Or or TokenKind.Plus or TokenKind.Equals or TokenKind.Comma);

    private static List<(string Text, string Ending)> SplitLines(string text)
    {
        var list = new List<(string, string)>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                bool cr = i > start && text[i - 1] == '\r';
                list.Add((text[start..(cr ? i - 1 : i)], cr ? "\r\n" : "\n"));
                start = i + 1;
            }
        }
        if (start <= text.Length) list.Add((text[start..], ""));
        return list;
    }

    // ------------------------------------------------------------------ verification

    public static bool SameTokens(Token[] a, Token[] b)
    {
        var x = Normalize(a);
        var y = Normalize(b);
        if (x.Count != y.Count) return false;
        for (int i = 0; i < x.Count; i++)
            if (x[i].Kind != y[i].Kind || !string.Equals(x[i].Text, y[i].Text, StringComparison.Ordinal)) return false;
        return true;
    }

    private static List<(TokenKind Kind, string Text)> Normalize(Token[] tokens)
    {
        var list = new List<(TokenKind, string)>();
        foreach (var t in tokens)
        {
            if (t.Kind == TokenKind.NewLine)
            {
                if (list.Count > 0 && list[^1].Item1 == TokenKind.NewLine) continue;
                list.Add((TokenKind.NewLine, "\n"));
                continue;
            }
            var text = t.Kind == TokenKind.Comment && !t.Text.StartsWith("<#", StringComparison.Ordinal) ? t.Text.TrimEnd() : t.Text;
            text = text.Replace("\r\n", "\n");
            list.Add((t.Kind, text));
        }
        return list;
    }
}
