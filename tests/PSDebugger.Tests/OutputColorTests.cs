using PSDebugger.Core.Execution;

namespace PSDebugger.Tests;

/// <summary>
/// Write-Host -ForegroundColor/-BackgroundColor: the colours travel from the worker to the output panel.
/// Before, the worker dropped them and every Write-Host line had the normal text colour.
/// </summary>
public class OutputColorTests
{
    private static string Describe(IReadOnlyList<OutputSegment> line) =>
        string.Join("|", line.Select(s => s.Text + ":" + (s.Foreground?.ToString() ?? "-") + "/" + (s.Background?.ToString() ?? "-")));

    [Fact]
    public void A_chessboard_row_from_NoNewline_pieces_is_one_line_in_two_colours()
    {
        var b = new OutputLineBuilder();
        // Write-Host $c1 -ForegroundColor Yellow -NoNewline; Write-Host $c2 -ForegroundColor Magenta -NoNewline … Write-Host
        Assert.Empty(b.Append("X", ConsoleColor.Yellow));
        Assert.Empty(b.Append("-", ConsoleColor.Magenta));
        Assert.Empty(b.Append("X", ConsoleColor.Yellow));
        Assert.Empty(b.Append("-", ConsoleColor.Magenta));
        var line = Assert.Single(b.Append("\n"));
        Assert.Equal("X:Yellow/-|-:Magenta/-|X:Yellow/-|-:Magenta/-", Describe(line));
        Assert.Equal("X-X-", OutputLineBuilder.TextOf(line));
        Assert.False(OutputLineBuilder.IsPlain(line));
        Assert.Null(b.Flush());
    }

    [Fact]
    public void Pieces_of_the_same_colour_are_joined_and_plain_lines_stay_plain()
    {
        var b = new OutputLineBuilder();
        var lines = b.Append("Hallo ");
        lines.AddRange(b.Append("Welt\r\nzweite Zeile\n"));
        Assert.Equal(2, lines.Count);
        Assert.Equal("Hallo Welt:-/-", Describe(lines[0]));
        Assert.True(OutputLineBuilder.IsPlain(lines[0]));
        Assert.Equal("zweite Zeile", OutputLineBuilder.TextOf(lines[1]));
        // an empty Write-Host makes an empty line
        Assert.Equal("", OutputLineBuilder.TextOf(Assert.Single(b.Append("\n"))));
    }

    [Fact]
    public void A_background_colour_and_an_unfinished_last_line_are_kept()
    {
        var b = new OutputLineBuilder();
        Assert.Empty(b.Append("Achtung", ConsoleColor.White, ConsoleColor.DarkRed));
        Assert.Empty(b.Append(" normal"));
        Assert.Equal("Achtung:White/DarkRed| normal:-/-", Describe(b.Flush()!));
        Assert.Null(b.Flush());
    }

    [Theory]
    [InlineData("Yellow", ConsoleColor.Yellow)]
    [InlineData("darkmagenta", ConsoleColor.DarkMagenta)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("Gelb", null)]
    [InlineData("99", null)]
    public void Colour_names_from_the_worker_are_parsed_safely(string? name, ConsoleColor? expected) =>
        Assert.Equal(expected, OutputChunk.ParseColor(name));

    [Fact]
    public void The_protocol_carries_the_colours()
    {
        var json = System.Text.Json.JsonDocument.Parse("""{"stream":"host","text":"X","fg":"Yellow","bg":"DarkBlue"}""").RootElement;
        var chunk = Protocol.As<OutputChunk>(json)!;
        Assert.Equal(ConsoleColor.Yellow, chunk.Foreground);
        Assert.Equal(ConsoleColor.DarkBlue, chunk.Background);
        var plain = Protocol.As<OutputChunk>(System.Text.Json.JsonDocument.Parse("""{"stream":"host","text":"X"}""").RootElement)!;
        Assert.Null(plain.Foreground);
        Assert.Null(plain.Background);
    }
}
