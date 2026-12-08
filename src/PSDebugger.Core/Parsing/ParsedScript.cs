using System.Management.Automation.Language;

namespace PSDebugger.Core.Parsing;

/// <summary>Result of parsing a script with the real PowerShell parser.</summary>
public sealed class ParsedScript
{
    public string Text { get; }
    public string? FilePath { get; }
    public ScriptBlockAst Ast { get; }
    public Token[] Tokens { get; }
    public ParseError[] Errors { get; }
    public string[] Lines { get; }
    private readonly int[] _lineStarts;

    private ParsedScript(string text, string? path, ScriptBlockAst ast, Token[] tokens, ParseError[] errors)
    {
        Text = text;
        FilePath = path;
        Ast = ast;
        Tokens = tokens;
        Errors = errors;
        Lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') starts.Add(i + 1);
            else if (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n')) starts.Add(i + 1);
        }
        _lineStarts = starts.ToArray();
    }

    public static ParsedScript Parse(string text, string? filePath = null)
    {
        text ??= "";
        // ParseInput with a file name gives extents with the file name but does not read the file.
        var ast = filePath != null
            ? Parser.ParseInput(text, filePath, out var tokens, out var errors)
            : Parser.ParseInput(text, out tokens, out errors);
        return new ParsedScript(text, filePath, ast, tokens, errors);
    }

    public string GetLine(int lineNumber) => lineNumber >= 1 && lineNumber <= Lines.Length ? Lines[lineNumber - 1] : "";

    public int LineStartOffset(int lineNumber) =>
        lineNumber >= 1 && lineNumber <= _lineStarts.Length ? _lineStarts[lineNumber - 1] : Text.Length;

    public (int line, int column) PositionOf(int offset)
    {
        int idx = Array.BinarySearch(_lineStarts, offset);
        if (idx < 0) idx = ~idx - 1;
        idx = Math.Max(0, idx);
        return (idx + 1, offset - _lineStarts[idx] + 1);
    }

    /// <summary>All tokens flattened (nested tokens inside expandable strings included).</summary>
    public IEnumerable<Token> AllTokens()
    {
        foreach (var t in Tokens)
        {
            yield return t;
            if (t is StringExpandableToken se && se.NestedTokens != null)
                foreach (var n in se.NestedTokens) yield return n;
        }
    }

    public IEnumerable<T> FindAll<T>() where T : Ast => Ast.FindAll(a => a is T, true).Cast<T>();

    /// <summary>Innermost statement containing the offset (for "what does this code try to do").</summary>
    public StatementAst? StatementAt(int offset)
    {
        StatementAst? best = null;
        foreach (var st in Ast.FindAll(a => a is StatementAst, true).Cast<StatementAst>())
        {
            if (st.Extent.StartOffset <= offset && offset <= st.Extent.EndOffset)
            {
                if (best == null || (st.Extent.EndOffset - st.Extent.StartOffset) <= (best.Extent.EndOffset - best.Extent.StartOffset))
                {
                    // skip statement blocks of compound statements in favour of simple statements
                    best = st;
                }
            }
        }
        return best;
    }
}
