using PSDebugger.Core.Analysis;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Tests;

/// <summary>
/// Mistakes typical for school exercises (guess the number, delete big pictures, circle calculation):
/// PSD3007 overwritten value, PSD5010 path lost after Select-Object, PSD6009 random upper limit.
/// </summary>
public class ExerciseSheetRuleTests
{
    private static List<string> Ids(string code) => Analyzer.Default.Analyze(code).Diagnostics.Select(d => d.RuleId).ToList();

    private static string Fix(string code, string ruleId)
    {
        var ds = Analyzer.Default.Analyze(code).Diagnostics.Where(d => d.RuleId == ruleId).ToList();
        Assert.NotEmpty(ds);
        Assert.All(ds, d => Assert.True(d.HasFix));
        var fixedText = Analyzer.ApplyFixes(code, ds);
        Assert.DoesNotContain(ruleId, Ids(fixedText));
        return fixedText;
    }

    // ---------------------------------------------------------------- PSD3007

    [Fact]
    public void A_calculation_that_is_overwritten_before_use_is_reported()
    {
        var code = "$radius = 6.66\n$umfang = 2 * [Math]::PI * $radius\n$umfang = [Math]::Round($radius)\nWrite-Host $umfang\n";
        var d = Assert.Single(Analyzer.Default.Analyze(code).Diagnostics, x => x.RuleId == "PSD3007");
        Assert.Equal(3, d.Line);
        Assert.Contains("2", d.Title);   // the line of the lost value
    }

    [Theory]
    [InlineData("$summe = 0\n$summe = 5\n$summe")]                                       // a start value
    [InlineData("$x = $null\n$x = Get-Date\n$x")]
    [InlineData("$umfang = 2 * 3.14 * $r\n$umfang = [Math]::Round($umfang, 2)\n$umfang")] // the old value is used
    [InlineData("$a = Get-Date\nWrite-Host $a\n$a = Get-Date\n$a")]                       // read in between
    [InlineData("$a = Get-Date\nif ($x) { $a = 1 }\n$a")]                                 // only maybe overwritten
    [InlineData("function Zeige { $a }\n$a = Get-Date\nZeige\n$a = 2\n$a")]               // a function may read it
    [InlineData("$a = Get-Date\n$a += 1\n$a")]                                            // += reads it
    [InlineData("$script:a = Get-Date\n$script:a = 2\n$script:a")]                        // scope-qualified: left alone
    public void Start_values_and_used_values_are_not_reported(string code)
    {
        Assert.DoesNotContain("PSD3007", Ids(code));
    }

    // ---------------------------------------------------------------- PSD5010

    [Fact]
    public void Remove_Item_after_a_property_list_is_reported_and_fixed()
    {
        var code = "Get-ChildItem -Path C:\\Windows\\Web -Recurse -Filter *.jpg | Sort-Object -Property Length -Descending | Select-Object -First 10 -Property FullName, Length | Out-GridView -PassThru | Remove-Item -WhatIf\n";
        var f = Fix(code, "PSD5010");
        Assert.Contains("| ForEach-Object { Remove-Item -LiteralPath $_.FullName -WhatIf }", f);
    }

    [Fact]
    public void Without_FullName_there_is_no_automatic_fix()
    {
        var d = Assert.Single(Analyzer.Default.Analyze("Get-ChildItem | Select-Object Name, Length | Copy-Item -Destination C:\\Ziel\n").Diagnostics, x => x.RuleId == "PSD5010");
        Assert.False(d.HasFix);
    }

    [Theory]
    [InlineData("Get-ChildItem | Select-Object -First 10 | Remove-Item")]                       // real file objects
    [InlineData("Get-ChildItem | Select-Object -ExpandProperty FullName | Remove-Item")]        // strings
    [InlineData("Get-ChildItem | Select-Object FullName, PSPath | Remove-Item")]               // PSPath is kept
    [InlineData("Get-ChildItem | Select-Object FullName | ForEach-Object { Remove-Item -LiteralPath $_.FullName }")]
    [InlineData("Get-ChildItem | Select-Object FullName | Remove-Item -Path C:\\x")]            // explicit path
    [InlineData("Get-Process | Select-Object Name, CPU | Sort-Object CPU")]
    public void Pipelines_that_keep_the_path_are_not_reported(string code)
    {
        Assert.DoesNotContain("PSD5010", Ids(code));
    }

    // ---------------------------------------------------------------- PSD6009

    [Fact]
    public void Get_Random_without_the_upper_limit_of_the_text_is_reported_and_fixed()
    {
        var code = "Write-Host 'Ich denk mir eine Zahl zwischen 1 und 10...'\n$geheim = Get-Random -Minimum 1 -Maximum 10\n";
        Assert.Contains("-Maximum 11", Fix(code, "PSD6009"));
    }

    [Fact]
    public void Parameters_named_in_the_text_are_checked_too()
    {
        var code = "function ratemal($unten = 1, $oben = 10) {\n  \"Ich denk mir eine Zahl zwischen $unten und $oben\"\n  $geheim = Get-Random -Minimum $unten -Maximum $oben\n}\n";
        Assert.Contains("-Maximum ($oben + 1)", Fix(code, "PSD6009"));
    }

    [Fact]
    public void Random_Next_is_checked_too()
    {
        var code = "$zufall = [Random]::new()\n$wurf = $zufall.Next(1, 6)\n\"Würfel: 1 bis 6\"\n";
        Assert.Contains("$zufall.Next(1, 7)", Fix(code, "PSD6009"));
    }

    [Theory]
    [InlineData("Write-Host 'Würfel 1 bis 6'\nGet-Random -Minimum 1 -Maximum 7")]   // correct
    [InlineData("Get-Random -Minimum 1 -Maximum 10")]                               // no text says otherwise
    [InlineData("'Version 1.10'\nGet-Random -Maximum 10")]
    [InlineData("'Seite 3 von 10'\nGet-Random -Minimum 1 -Maximum 10")]
    [InlineData("'1 bis 10'\nGet-Random -Minimum 2 -Maximum 10")]                    // other lower limit
    [InlineData("'1 bis 10'\n1..10 | Get-Random")]
    public void Correct_or_unrelated_ranges_are_not_reported(string code)
    {
        Assert.DoesNotContain("PSD6009", Ids(code));
    }

    // ---------------------------------------------------------------- helpers for the exercises

    [Theory]
    [InlineData("1,3", 5, new[] { 0, 2 })]
    [InlineData("2-4", 5, new[] { 1, 2, 3 })]
    [InlineData(" 1 3 3 ", 5, new[] { 0, 2 })]
    [InlineData("", 5, new int[0])]
    public void Grid_selection_numbers(string text, int count, int[] expected)
    {
        Assert.Equal(expected, GridSelection.ParseOneBased(text, count));
        Assert.Equal(string.Join(",", expected), GridSelection.Format(expected));
    }

    [Theory]
    [InlineData("0", 5)]
    [InlineData("6", 5)]
    [InlineData("a", 5)]
    [InlineData("4-2", 5)]
    public void Invalid_grid_selections_are_rejected(string text, int count)
    {
        Assert.Null(GridSelection.ParseOneBased(text, count));
    }

    [Fact]
    public void ForegroundColor_offers_the_console_colors()
    {
        var text = "Write-Host 'x' -ForegroundColor ";
        var ctx = SmartCompletion.Analyze(text, text.Length);
        Assert.Equal(SuggestKind.ParameterValue, ctx.Kind);
        Assert.Contains(ctx.ValueList, v => v.Text == "Red");
        Assert.Contains(ctx.ValueList, v => v.Text == "Green");
        Assert.Contains("DarkYellow", DotNetTypes.EnumValues("System.ConsoleColor"));
        Assert.Empty(DotNetTypes.EnumValues("System.String"));
    }

    [Fact]
    public void Random_is_known_with_new_and_its_methods()
    {
        var ctx = SmartCompletion.Analyze("$z = [Random]::", 15);
        Assert.Equal(SuggestKind.StaticMember, ctx.Kind);
        Assert.Contains(ctx.ValueList, v => v.Text == "new");
        var text = "$zufall = [Random]::new()\n$zufall.";
        var members = SmartCompletion.Analyze(text, text.Length);
        Assert.Contains(members.ValueList, v => v.Text == "Next");
        Assert.Contains(members.ValueList, v => v.Text == "NextDouble");
        Assert.Contains("Next(1, 11)", DotNetTypes.MemberHelp("Random", "Next"));   // the upper limit is explained
        Assert.Contains(SmartCompletion.Analyze("$x = [Ra", 8).ValueList, v => v.Text == "Random");
    }
}
