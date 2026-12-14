using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Tests;

/// <summary>
/// Rules for the mistakes of the test cases A–C (Examples/Schulbeispiele/10-Aufgaben-A-bis-C):
/// PSD3009 "-or 2" compares nothing, PSD3010 "% before +", PSD6002 (enum) "[ConsoleColor]'Gelb'".
/// Every positive case has a correct counterpart that must stay silent.
/// </summary>
[Collection("Localization")]
public class ExerciseRuleTests
{
    private static List<Diagnostic> Find(string code, string ruleId) =>
        Analyzer.Default.Analyze(code).Diagnostics.Where(d => d.RuleId == ruleId).ToList();

    private static string Apply(string code, Diagnostic d) => Analyzer.ApplyFixes(code, new[] { d });

    private static T InEnglish<T>(Func<T> f)
    {
        var old = Loc.Language;
        Loc.Language = AppLanguage.English;
        try { return f(); }
        finally { Loc.Language = old; }
    }

    // ================================================================= PSD3009

    [Fact]
    public void PSD3009_or_with_a_number_is_always_true_and_the_fix_repeats_the_comparison()
    {
        const string code = "param([int]$mode = 0)\nif ($mode -eq 1 -or 2) { 'ändern' }\n";
        var d = Assert.Single(Find(code, "PSD3009"));
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.True(d.FixIsSuggestion);
        Assert.Contains("immer wahr", d.Why);
        Assert.Equal("param([int]$mode = 0)\nif ($mode -eq 1 -or $mode -eq 2) { 'ändern' }\n", Apply(code, d));
        Assert.Contains("always true", InEnglish(() => Assert.Single(Find(code, "PSD3009")).Why));
    }

    [Fact]
    public void PSD3009_chains_strings_and_and_are_reported_with_the_right_variant()
    {
        // "-or 2 -or 3": both constants are reported, each repeats the first comparison
        var chain = Find("if ($x -eq 1 -or 2 -or 3) { }\n", "PSD3009");
        Assert.Equal(2, chain.Count);
        Assert.Contains(chain, d => d.Fix[0].NewText == "$x -eq 3");
        // a text: $antwort -eq 'j' -or 'J'
        var text = Assert.Single(Find("$antwort = Read-Host 'Weiter?'\nif ($antwort -eq 'j' -or 'J') { 'weiter' }\n", "PSD3009"));
        Assert.Equal("$antwort -eq 'J'", text.Fix[0].NewText);
        // -and 0 is always false
        Assert.Contains("immer falsch", Assert.Single(Find("if ($x -gt 1 -and 0) { }\n", "PSD3009")).Why);
    }

    [Theory]
    [InlineData("if ($mode -eq 1 -or $mode -eq 2) { }\n")]
    [InlineData("if ($mode -in 1, 2) { }\n")]
    [InlineData("if ($ok -or $true) { }\n")]
    [InlineData("$ergebnis = $a -or $b\n")]
    [InlineData("if (($x -eq 1) -or \"$y\") { }\n")]
    public void PSD3009_complete_comparisons_and_variables_are_not_reported(string code) =>
        Assert.Empty(Find(code, "PSD3009"));

    // ================================================================= PSD3010

    [Fact]
    public void PSD3010_modulo_before_plus_in_a_chessboard_check()
    {
        const string code = "for ($z = 0; $z -lt 4; $z++) { for ($s = 0; $s -lt 4; $s++) { if ($z + $s % 2 -eq 0) { 'X' } } }\n";
        var d = Assert.Single(Find(code, "PSD3010"));
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains("($z + $s) % 2 -eq 0", Apply(code, d));
        Assert.Contains("$z + ($s % 2)", d.Why);
        Assert.Contains("calculated before +", InEnglish(() => Assert.Single(Find(code, "PSD3010")).Title));
    }

    [Theory]
    [InlineData("if (($z + $s) % 2 -eq 0) { }\n")]
    [InlineData("if ($z + ($s % 2) -eq 0) { }\n")]
    [InlineData("$index = $start + $i % $breite\n")]
    [InlineData("if ($z + $s % 3 -eq 5) { }\n")]
    [InlineData("if ($z * $s % 2 -eq 0) { }\n")]
    public void PSD3010_brackets_and_other_calculations_are_not_reported(string code) =>
        Assert.Empty(Find(code, "PSD3010"));

    // ================================================================= PSD6002 enum

    [Fact]
    public void PSD6002_a_german_colour_name_as_default_is_an_error_with_the_english_name_as_suggestion()
    {
        const string code = "param(\n    [ConsoleColor]$b1 = \"Gelb\",\n    [ConsoleColor]$b2 = \"Magenta\"\n)\nWrite-Host 'X' -ForegroundColor $b1\n";
        var d = Assert.Single(Find(code, "PSD6002"));
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("Yellow", d.Why);
        Assert.Contains("[ConsoleColor]$b1 = \"Yellow\"", Apply(code, d));
        Assert.Contains("not a value of [ConsoleColor]", InEnglish(() => Assert.Single(Find(code, "PSD6002")).Title));
    }

    [Fact]
    public void PSD6002_enum_conversions_of_texts()
    {
        Assert.Equal("'Red'", Assert.Single(Find("$farbe = [ConsoleColor]'Rot'\n", "PSD6002")).Fix[0].NewText);
        Assert.Equal("\"Monday\"", Assert.Single(Find("$tag = [System.DayOfWeek]\"Montag\"\n", "PSD6002")).Fix[0].NewText);
        // an unknown word without a known translation: still an error, but no fix
        Assert.Empty(Assert.Single(Find("[ConsoleColor]'Regenbogen'\n", "PSD6002")).Fix);
    }

    [Theory]
    [InlineData("param([ConsoleColor]$b1 = \"Yellow\")\n")]
    [InlineData("param([ConsoleColor]$b1 = \"yellow\")\n")]
    [InlineData("param([ConsoleColor]$b1 = \"14\")\n")]
    [InlineData("$c = [ConsoleColor]'DarkGray'\n")]
    [InlineData("$t = [DayOfWeek]'friday'\n")]
    [InlineData("param([string]$farbe = \"Gelb\")\n")]
    public void PSD6002_valid_enum_names_numbers_and_other_types_are_not_reported(string code) =>
        Assert.Empty(Find(code, "PSD6002"));
}
