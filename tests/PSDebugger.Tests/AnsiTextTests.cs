using PSDebugger.Worker;

namespace PSDebugger.Tests;

/// <summary>
/// ANSI escape sequences in host output (PowerShell 7 formatting, $PSStyle, native programs): the worker removes them
/// and turns SGR colours into console colours. Before, the output panel and the CLI showed "ESC[32;1mUnixMode ESC[0m".
/// </summary>
public class AnsiTextTests
{
    private const string E = "\u001b";

    private static string Describe(IEnumerable<AnsiText.Piece> pieces) =>
        string.Join("|", pieces.Select(p => p.Text + ":" + (p.Foreground ?? "-") + "/" + (p.Background ?? "-")));

    private static string Split(string text, AnsiStyle? style = null) => Describe(AnsiText.Split(text, style ?? new AnsiStyle()));

    [Fact]
    public void Strip_removes_the_sequences_of_PowerShell_7_formatting()
    {
        // Get-ChildItem in PowerShell 7.4/7.6, as the worker's host received it
        Assert.Equal("UnixMode   Name", AnsiText.Strip(E + "[32;1mUnixMode  " + E + "[0m" + E + "[32;1m Name" + E + "[0m"));
        Assert.Equal("drwxr-xr-x  4096 Unterordner", AnsiText.Strip("drwxr-xr-x  4096 " + E + "[44;1mUnterordner" + E + "[0m"));
        Assert.Equal("rot im Text", AnsiText.Strip(E + "[31mrot" + E + "[0m im Text"));
        // $PSStyle.FormatHyperlink (OSC 8, ended by ST) and a window title (OSC 0, ended by BEL)
        Assert.Equal("link: Text", AnsiText.Strip("link: " + E + "]8;;https://example.org/" + E + "\\Text" + E + "]8;;" + E + "\\"));
        Assert.Equal("Titel weg", AnsiText.Strip(E + "]0;Fenstertitel\u0007Titel weg"));
        // cursor and erase sequences, private modes, character set selection, save/restore cursor, keypad mode
        Assert.Equal("abc", AnsiText.Strip(E + "[2K" + E + "[1Ga" + E + "[?25lb" + E + "[?25h" + E + "(B" + E + "7" + E + "8" + E + "=c"));
        // empty SGR (= reset), sub-parameters and private SGR-like sequences
        Assert.Equal("xyz", AnsiText.Strip(E + "[mx" + E + "[38:2::255:0:0my" + E + "[>4;2mz"));
    }

    [Fact]
    public void Strip_leaves_no_escape_character_behind_even_for_broken_sequences()
    {
        foreach (var text in new[]
        {
            "Ende" + E, "Ende" + E + "[", "Ende" + E + "[31", E + E + "[31mx", E + "\nzeile", "a" + E + "ä",
            E + "]8;;ohne Ende", E + "[31\nx", E + "[" + E + "[0mx",
        })
        {
            // the char overload compares ordinally (the string one ignores control characters under ICU and always finds them)
            Assert.DoesNotContain('\u001b', AnsiText.Strip(text));
            Assert.DoesNotContain('\u001b', string.Concat(AnsiText.Split(text, new AnsiStyle()).Select(p => p.Text)));
        }
        Assert.Equal("\nzeile", AnsiText.Strip(E + "\nzeile"));       // only the ESC goes, the line break stays
        Assert.Equal("aä", AnsiText.Strip("a" + E + "ä"));
        Assert.Equal("\nx", AnsiText.Strip(E + "[31\nx"));
    }

    [Fact]
    public void Text_without_escape_sequences_is_unchanged()
    {
        const string text = "Name  Länge\n----  -----\n";
        Assert.Same(text, AnsiText.Strip(text));
        Assert.Equal(text + ":-/-", Split(text));
        Assert.Empty(AnsiText.Split("", new AnsiStyle()));
    }

    [Fact]
    public void Colours_become_console_colours_like_in_the_Windows_console()
    {
        // ESC[31m is the console's DarkRed, ESC[91m its Red; bold makes the 8 basic colours bright (table headers: ESC[32;1m)
        Assert.Equal("rot:DarkRed/-| im Text:-/-", Split(E + "[31mrot" + E + "[0m im Text"));
        Assert.Equal("hell:Red/-", Split(E + "[91mhell"));
        Assert.Equal("UnixMode:Green/-| Name:-/-", Split(E + "[32;1mUnixMode" + E + "[0m Name"));
        Assert.Equal("fett:Green/-|normal:DarkGreen/-", Split(E + "[1;32mfett" + E + "[22mnormal"));
        // the directory of Get-ChildItem: blue background, no text colour of its own
        Assert.Equal("4096 :-/-|Unterordner:-/DarkBlue", Split("4096 " + E + "[44;1mUnterordner" + E + "[0m"));
        Assert.Equal("x:Black/Yellow", Split(E + "[30;103mx"));
        // 39/49 reset only the text colour or only the background
        Assert.Equal("a:Cyan/DarkMagenta|b:-/DarkMagenta|c:-/-", Split(E + "[96;45ma" + E + "[39mb" + E + "[49mc"));
        // reverse video ($PSStyle.Reverse; Select-String marks matches with it)
        Assert.Equal("x:Black/Gray|y:-/-", Split(E + "[7mx" + E + "[27my"));
        Assert.Equal("x:DarkBlue/Yellow", Split(E + "[93;44;7mx"));
        // italic, underline, strike-through: no colour, nothing to split
        Assert.Equal("schräg und unterstrichen:-/-", Split(E + "[3mschräg " + E + "[4mund" + E + "[24m unterstrichen" + E + "[23m"));
    }

    [Fact]
    public void Colours_from_256_and_true_colour_sequences_use_the_nearest_console_colour()
    {
        Assert.Equal("a:Red/-", Split(E + "[38;5;196ma"));                      // $PSStyle.Foreground.FromRgb / 256 colours
        Assert.Equal("a:DarkYellow/-", Split(E + "[38;5;3ma"));
        Assert.Equal("a:Yellow/-", Split(E + "[38;2;250;240;10ma"));
        Assert.Equal("a:-/Blue", Split(E + "[48;5;21ma"));
        Assert.Equal("a:White/-", Split(E + "[38;5;255ma"));
        Assert.Equal("a:DarkGreen/-", Split(E + "[38:2::0:128:0ma"));             // sub-parameters with a colour space
        Assert.Equal("a:DarkGreen/-", Split(E + "[38:2:0:128:0ma"));
        // the parameters after the colour are read as their own codes again
        Assert.Equal("a:Red/DarkBlue", Split(E + "[38;2;255;0;0;44ma"));
        // a true colour is a colour of its own: bold does not make it brighter
        Assert.Equal("a:DarkRed/-", Split(E + "[1;38;2;128;0;0ma"));
    }

    [Fact]
    public void A_colour_lasts_until_it_is_reset_like_in_a_terminal()
    {
        var style = new AnsiStyle();
        Assert.Equal("A:DarkYellow/-", Split(E + "[33mA", style));
        Assert.False(style.IsNormal);
        // the next write starts in the colour the last one left switched on
        Assert.Equal("B:DarkYellow/-|C:-/-", Split("B" + E + "[0mC", style));
        Assert.True(style.IsNormal);
        Split(E + "[41m", style);
        style.Reset();
        Assert.Equal("D:-/-", Split("D", style));
    }

    [Fact]
    public void WriteHost_colours_are_the_start_and_the_reset_colours_of_their_text()
    {
        // Write-Host "gelb ESC[31mrot ESC[0m gelb" -ForegroundColor Yellow
        var style = new AnsiStyle("Yellow", null);
        Assert.Equal("gelb :Yellow/-|rot:DarkRed/-| gelb:Yellow/-", Split("gelb " + E + "[31mrot" + E + "[0m gelb", style));
        Assert.Equal("a:White/DarkRed|b:White/DarkGreen|c:White/DarkRed", Split("a" + E + "[42mb" + E + "[49mc", new AnsiStyle("White", "DarkRed")));
        Assert.Equal("x:-/DarkBlue", Split("x", new AnsiStyle(null, "DarkBlue")));
    }
}
