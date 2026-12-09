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
}
