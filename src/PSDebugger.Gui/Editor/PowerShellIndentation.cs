using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Indentation;

namespace PSDebugger.Gui.Editor;

/// <summary>Keeps the indentation of the previous line and indents after an opening bracket.</summary>
public sealed class PowerShellIndentation : IIndentationStrategy
{
    public int IndentSize { get; set; } = 4;
    private string Unit => new(' ', IndentSize);

    public void IndentLine(TextDocument document, DocumentLine line)
    {
        var prev = line.PreviousLine;
        if (prev == null) return;
        var prevText = document.GetText(prev);
        var indent = Leading(prevText);
        var trimmed = StripComment(prevText).TrimEnd();
        if (trimmed.EndsWith('{') || trimmed.EndsWith('(') || trimmed.EndsWith("@(") || trimmed.EndsWith('[')) indent += Unit;

        var current = document.GetText(line);
        var currentLead = Leading(current);
        var rest = current[currentLead.Length..];
        if (rest.StartsWith('}') || rest.StartsWith(')')) indent = indent.Length >= IndentSize ? indent[..^IndentSize] : "";
        document.Replace(line.Offset, currentLead.Length, indent);
    }

    public void IndentLines(TextDocument document, int beginLine, int endLine) { }

    /// <summary>Called when '}' or ')' is typed at the start of a line: align with the opening line.</summary>
    public void Dedent(TextDocument document, DocumentLine line)
    {
        var text = document.GetText(line);
        var lead = Leading(text);
        if (lead.Length == 0 || text.Trim().Length != 1) return;
        var newLead = lead.Length >= IndentSize ? lead[..^IndentSize] : "";
        document.Replace(line.Offset, lead.Length, newLead);
    }

    private static string Leading(string s) { int i = 0; while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++; return s[..i]; }

    private static string StripComment(string s)
    {
        char q = '\0';
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (q != '\0') { if (c == q) q = '\0'; continue; }
            if (c is '\'' or '"') q = c;
            else if (c == '#') return s[..i];
        }
        return s;
    }
}
