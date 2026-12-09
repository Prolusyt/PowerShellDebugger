using PSDebugger.Core.Analysis;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using Xunit;

namespace PSDebugger.Tests;

/// <summary>Short forms: aliases (gps, gsv, select, ?, %) and abbreviated parameters (-desc, -f).</summary>
public class ShortFormTests
{
    [Fact]
    public void Aliases_and_abbreviated_parameters_are_written_out()
    {
        const string code = "gps | sort cpu -desc | select -f 3 name, cpu\ngsv p* | ? status -eq running | % { $_.Name }\nls -rec -inc *.txt | measure -prop length -sum\n";
        var expanded = ShortForms.Expand(code);
        Assert.Equal(
            "Get-Process | Sort-Object cpu -Descending | Select-Object -First 3 name, cpu\n" +
            "Get-Service p* | Where-Object status -eq running | ForEach-Object { $_.Name }\n" +
            "Get-ChildItem -Recurse -Include *.txt | Measure-Object -Property length -sum\n", expanded);
        // the result is still valid PowerShell
        System.Management.Automation.Language.Parser.ParseInput(expanded, out _, out var errors);
        Assert.Empty(errors);
    }

    [Fact]
    public void Expand_leaves_full_names_functions_strings_and_comments_alone()
    {
        const string code = "function gps { 'eigene Funktion' }\ngps\nGet-Service -Name spooler\n'gsv | select'\n# gps | select\n& 'gci'\n";
        Assert.Empty(ShortForms.ExpandEdits(code));
    }

    [Fact]
    public void Expand_respects_aliases_defined_in_the_script()
    {
        const string code = "Set-Alias -Name ls -Value Get-Date\nls\ngsv\n";
        var edits = ShortForms.ExpandEdits(code);
        Assert.Single(edits);
        Assert.Equal("Get-Service", edits[0].NewText);
    }

    [Fact]
    public void Parameter_aliases_and_common_parameter_short_forms_are_written_out()
    {
        var expanded = ShortForms.Expand("Get-ChildItem -s -ea SilentlyContinue\nStop-Service spooler -wi\n");
        Assert.Contains("-ErrorAction SilentlyContinue", expanded);
        Assert.Contains("-WhatIf", expanded);
    }

    [Fact]
    public void Shorten_uses_the_usual_aliases_and_round_trips()
    {
        const string code = "Get-Process | Sort-Object CPU -Descending | Select-Object -First 3\nGet-Service | Where-Object Status -eq Running | ForEach-Object { $_.Name }\n";
        var shortened = ShortForms.Shorten(code);
        Assert.Equal("gps | sort CPU -Descending | select -First 3\ngsv | where Status -eq Running | % { $_.Name }\n", shortened);
        Assert.Equal(code, ShortForms.Expand(shortened));
    }

    [Fact]
    public void Shorten_never_touches_script_functions()
    {
        const string code = "function Get-Process { 'meins' }\nGet-Process\nGet-Service\n";
        var edits = ShortForms.ShortenEdits(code);
        Assert.Single(edits);
        Assert.Equal("gsv", edits[0].NewText);
    }

    [Fact]
    public void Alias_list_finds_aliases_by_alias_and_command()
    {
        var gsv = ShortForms.List("gsv");
        Assert.Equal("gsv", gsv[0].Alias);
        Assert.Equal("Get-Service", gsv[0].Command);
        var select = ShortForms.List("Select-Object");
        Assert.Contains(select, e => e.Alias == "select");
        Assert.True(ShortForms.List().Count > 100);
    }

    [Fact]
    public void Analyzer_understands_short_forms_without_errors()
    {
        const string code = "gps | select -f 5\ngsv | where status -eq running | select name, status\nls | ? { $_.length -gt 1kb } | % { $_.name }\ngci -rec -inc *.txt | measure -prop length -sum\n";
        var r = Analyzer.Default.Analyze(code, null, new AnalysisOptions { SchoolMode = true });
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
        // School Mode only adds hints, and without School Mode there are none for short forms
        var off = Analyzer.Default.Analyze(code, null, new AnalysisOptions { SchoolMode = false });
        Assert.DoesNotContain(off.Diagnostics, d => d.RuleId is "PSD2009" or "PSD2010");
    }

    [Fact]
    public void Analyzer_still_finds_typos_after_aliases()
    {
        var r = Analyzer.Default.Analyze("gps | select nmae\ngsv | ? Statsu -eq Running\n", null, new AnalysisOptions());
        Assert.Equal(2, r.Diagnostics.Count(d => d.RuleId == "PSD5005"));
    }

    /// <summary>Every alias of Windows PowerShell 5.1 and PowerShell 7 from the offline metadata.</summary>
    public static IEnumerable<object[]> AllAliases() =>
        CommandDatabase.Default.Aliases51.Keys.Concat(CommandDatabase.Default.Aliases7.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a, StringComparer.OrdinalIgnoreCase).Select(a => new object[] { a });

    [Theory]
    [MemberData(nameof(AllAliases))]
    public void Every_alias_is_understood_and_can_be_written_out(string alias)
    {
        // foreach at the start of a statement is the loop keyword; as an alias it is used in a pipeline
        var code = alias.Equals("foreach", StringComparison.OrdinalIgnoreCase) ? "1 | foreach { $_ }\n" : alias + "\n";
        var r = Analyzer.Default.Analyze(code, null, new AnalysisOptions());
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
        Assert.DoesNotContain(r.Diagnostics, d => d.RuleId == "PSD2001"); // never "unknown command"
        var target = CommandDatabase.Default.ResolveAlias(alias) ?? CommandDatabase.Default.ResolveAlias(alias, CommandDatabase.V7)!;
        var expanded = ShortForms.Expand(code);
        if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { Assert.Equal(code, expanded); return; }
        Assert.NotEqual(code, expanded);
        System.Management.Automation.Language.Parser.ParseInput(expanded, out _, out var errors);
        Assert.Empty(errors);
        var after = Analyzer.Default.Analyze(expanded, null, new AnalysisOptions());
        Assert.DoesNotContain(after.Diagnostics, d => d.RuleId is "PSD2001" or "PSD2009");
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity is Severity.Error or Severity.Warning);
    }

    [Fact]
    public void Alias_that_only_exists_in_51_names_the_full_command()
    {
        var r = Analyzer.Default.Analyze("curl https://example.com\n", null, new AnalysisOptions());
        var d = Assert.Single(r.Diagnostics, x => x.RuleId == "PSD9002");
        Assert.Contains("curl", d.Title);
        Assert.Contains("Invoke-WebRequest", d.Title);
        Assert.True(d.HasFix);
        Assert.DoesNotContain("{", d.Title + d.Why + d.HowToFix);
    }
}
