namespace PSDebugger.Core.Execution;

/// <summary>A piece of an output line: Write-Host -ForegroundColor/-BackgroundColor, or null for the normal colour.</summary>
public sealed record OutputSegment(string Text, ConsoleColor? Foreground = null, ConsoleColor? Background = null);

/// <summary>
/// Turns the output chunks of ONE stream into lines of coloured pieces. Chunks can end in the middle of a line
/// (batching, Write-Host -NoNewline): the pieces are kept until the line break arrives.
/// <c>Write-Host "X" -ForegroundColor Yellow -NoNewline; Write-Host "-" -ForegroundColor Magenta</c> → one line "X-" in two colours.
/// </summary>
public sealed class OutputLineBuilder
{
    private readonly List<OutputSegment> _pieces = new();

    /// <summary>Adds a chunk and returns the lines it completed (none when it has no line break).</summary>
    public List<IReadOnlyList<OutputSegment>> Append(string text, ConsoleColor? foreground = null, ConsoleColor? background = null)
    {
        var done = new List<IReadOnlyList<OutputSegment>>();
        var parts = text.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length > 0)
            {
                // same colour as the piece before: one piece (a long line in one colour stays one piece)
                if (_pieces.Count > 0 && _pieces[^1].Foreground == foreground && _pieces[^1].Background == background)
                    _pieces[^1] = _pieces[^1] with { Text = _pieces[^1].Text + parts[i] };
                else
                    _pieces.Add(new OutputSegment(parts[i], foreground, background));
            }
            if (i < parts.Length - 1) done.Add(TakeLine());
        }
        return done;
    }

    /// <summary>The unfinished last line (output ended without a line break), or null.</summary>
    public IReadOnlyList<OutputSegment>? Flush() => _pieces.Count > 0 ? TakeLine() : null;

    private IReadOnlyList<OutputSegment> TakeLine()
    {
        var line = _pieces.ToArray();
        _pieces.Clear();
        return line;
    }

    public static string TextOf(IReadOnlyList<OutputSegment> line) => string.Concat(line.Select(s => s.Text));

    /// <summary>True when no piece has its own colour: the line is shown in the colour of its stream.</summary>
    public static bool IsPlain(IReadOnlyList<OutputSegment> line) => line.All(s => s.Foreground == null && s.Background == null);
}
