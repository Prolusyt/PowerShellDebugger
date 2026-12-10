using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

/// <summary>Findings that used to have no automatic fix (or a lossy one) and the two mistakes that were not detected.</summary>
[Collection("Localization")]
public class MoreFixesTests
{
    private readonly ITestOutputHelper _out;
    public MoreFixesTests(ITestOutputHelper output) => _out = output;

    private string FixAll(string code, string ruleId)
    {
        var r = Analyzer.Default.Analyze(code);
        foreach (var d in r.Diagnostics) _out.WriteLine($"{d.Line}:{d.Column} {d.RuleId} {d.Title}");
        var ds = r.Diagnostics.Where(d => d.RuleId == ruleId).ToList();
        Assert.NotEmpty(ds);
        Assert.All(ds, d => Assert.True(d.HasFix, d.RuleId + " has no fix"));
        var fixedText = Analyzer.ApplyFixes(code, ds);
        _out.WriteLine(fixedText);
        Assert.DoesNotContain(Analyzer.Default.Analyze(fixedText).Diagnostics, d => d.RuleId == ruleId);
        return fixedText;
    }

    [Fact]
    public void Dollar_underscore_in_foreach_becomes_the_loop_variable()
    {
        var code = "$dateien = Get-ChildItem -File\nforeach ($datei in $dateien) {\n    Write-Host \"$($_.Length) Bytes\"\n    $_.Name\n}\n";
        var f = FixAll(code, "PSD5006");
        Assert.Contains("\"$($datei.Length) Bytes\"", f);
        Assert.Contains("    $datei.Name", f);
    }

    [Fact]
    public void Dollar_underscore_outside_any_loop_keeps_no_fix()
    {
        var r = Analyzer.Default.Analyze("Write-Host $_.Name\n");
        var d = Assert.Single(r.Diagnostics, x => x.RuleId == "PSD5006");
        Assert.False(d.HasFix);
    }

    [Fact]
    public void Format_table_is_moved_to_the_end_when_only_processing_follows()
    {
        var f = FixAll("$d = Get-ChildItem\n$d | Format-Table Name, FullName | Sort-Object Length\n", "PSD5001");
        Assert.Contains("$d | Sort-Object Length | Format-Table Name, FullName", f);
    }

    [Fact]
    public void Format_table_is_removed_when_the_data_is_exported()
    {
        var f = FixAll("$d = Get-ChildItem\n$d | Format-Table Name | Export-Csv a.csv\n", "PSD5001");
        Assert.Contains("$d | Export-Csv a.csv", f);
    }

    [Fact]
    public void Function_called_before_its_definition_is_moved_up()
    {
        var code = "Write-Host 'Start'\nSag-Hallo -Name 'Anna'\nSag-Hallo -Name 'Ben'\n\nfunction Sag-Hallo {\n    param($Name)\n    Write-Host \"Hallo $Name\"\n}\n\nWrite-Host 'Ende'\n";
        var f = FixAll(code, "PSD2008");
        Assert.Equal(1, f.Split("function Sag-Hallo").Length - 1);        // moved once although two calls were reported
        Assert.True(f.IndexOf("function Sag-Hallo", StringComparison.Ordinal) < f.IndexOf("Sag-Hallo -Name 'Anna'", StringComparison.Ordinal));
        Assert.EndsWith("Write-Host 'Ende'\n", f);
    }

    [Theory]
    [InlineData("if (Test-Path $ordner = $false) { 'fehlt' }", "if (-not (Test-Path $ordner)) { 'fehlt' }")]
    [InlineData("if (Test-Path $ordner = $true) { 'da' }", "if ((Test-Path $ordner)) { 'da' }")]
    [InlineData("while (Get-Random -Maximum 5 = 3) { }", "while ((Get-Random -Maximum 5) -eq 3) { }")]
    public void Equals_sign_after_a_command_in_a_condition_is_found_and_fixed(string code, string expected)
    {
        var r = Analyzer.Default.Analyze(code);
        var d = Assert.Single(r.Diagnostics, x => x.RuleId == "PSD3005");
        Assert.Equal(PSDebugger.Core.Model.Severity.Error, d.Severity);
        Assert.Equal(expected, Analyzer.ApplyFixes(code, new[] { d }));
    }

    [Fact]
    public void Property_after_a_variable_in_a_string_is_found_and_fixed()
    {
        var code = "$datei = Get-Item C:\\Windows\\win.ini\nWrite-Host \"Datei: $datei.FullName ($($datei.Length) Bytes)\"\n";
        var f = FixAll(code, "PSD5009");
        Assert.Contains("\"Datei: $($datei.FullName) ($($datei.Length) Bytes)\"", f);
    }

    [Theory]
    [InlineData("$name = 'bericht'\n\"$name.txt\"\n")]                // a file name, not a property
    [InlineData("$x = 5\n\"Wert: $x.\"\n")]                          // sentence end
    [InlineData("\"Version $($PSVersionTable.PSVersion)\"\n")]       // already a subexpression
    public void File_names_and_sentence_ends_are_not_reported(string code)
    {
        Assert.DoesNotContain(Analyzer.Default.Analyze(code).Diagnostics, d => d.RuleId == "PSD5009");
    }

    [Fact]
    public void The_demo_script_has_a_fix_for_every_finding()
    {
        var old = Loc.Language;
        try
        {
            Loc.Language = AppLanguage.German;
            var code = string.Join("\n", new[]
            {
                "param([string]$Ordner = \"$HOME\\Documents\")",
                "if (Test-Path $ordner = $false) { exit }",
                "$dateien = gci -Path $Ordner -Recurce -File",
                "$summe = 0",
                "foreach ($datei in $dateien) {",
                "    Write-Host \"Datei: $datei.FullName  ($($_.Length) Bytes)\"",
                "    $summe += $datei.Lenght",
                "    if ($datei.Length > 1MB) { 'gross' }",
                "}",
                "for ($i = 0; $i -le $dateien.Count; $i++) { $dateien[$i].Name }",
                "$dateien | Format-Table Name, FullName | Sort-Object Length",
            }) + "\n";
            var r = Analyzer.Default.Analyze(code, options: new AnalysisOptions { SchoolMode = false });
            var problems = r.Diagnostics.Where(d => d.Severity is PSDebugger.Core.Model.Severity.Error or PSDebugger.Core.Model.Severity.Warning).ToList();
            foreach (var d in problems) _out.WriteLine($"{d.Line} {d.RuleId} fix={d.HasFix} {d.Title}");
            Assert.Equal(8, problems.Count);
            Assert.All(problems, d => Assert.True(d.HasFix, d.RuleId));
            var fixedText = Analyzer.ApplyFixes(code, problems);
            _out.WriteLine(fixedText);
            Assert.DoesNotContain(Analyzer.Default.Analyze(fixedText, options: new AnalysisOptions { SchoolMode = false }).Diagnostics,
                d => d.Severity is PSDebugger.Core.Model.Severity.Error or PSDebugger.Core.Model.Severity.Warning);
        }
        finally { Loc.Language = old; }
    }

    [Theory]
    [InlineData("$o = [pscustomobject]@{ A = 1 }\n$o | Add-Member -MemberType MemberSet -Name PSStandardMembers -Value $m -Force\n")]
    [InlineData("$o = [pscustomobject]@{ A = 1 }\n$o | Add-Member -MemberType PropertySet -Name Kurz -Value @('A')\n")]
    public void Add_member_accepts_member_set_and_property_set(string code)
    {
        Assert.DoesNotContain(Analyzer.Default.Analyze(code).Diagnostics, d => d.RuleId == "PSD2004");
    }

    [Fact]
    public void Get_item_on_a_registry_path_in_a_variable_is_not_a_file()
    {
        var code = "$path = 'HKCU:\\Software\\Microsoft'\n$key = Get-Item -Path $path\nif ($key.Property -contains 'X') { 'ja' }\n";
        Assert.DoesNotContain(Analyzer.Default.Analyze(code).Diagnostics, d => d.RuleId == "PSD5005");
    }

    [Fact]
    public void Global_variables_set_outside_the_script_are_not_reported()
    {
        var code = "if ($null -ne $global:MeinWert) { $global:MeinWert.Show() }\n";
        Assert.DoesNotContain(Analyzer.Default.Analyze(code).Diagnostics, d => d.RuleId is "PSD3001" or "PSD3002");
    }

    [Fact]
    public void Knowledge_base_examples_use_WhatIf_only_where_it_exists()
    {
        // the analyzer reports an unknown parameter (PSD2002) for -WhatIf on commands without it
        var kb = PSDebugger.Core.Knowledge.KnowledgeBase.Default;
        var bad = new List<string>();
        foreach (var t in kb.Topics.Values)
        {
            var codes = new List<string>();
            if (t.Example?.Code is { Length: > 0 } c) codes.Add(c);
            codes.AddRange(t.MoreExamples.Select(e => e.Code).Where(x => !string.IsNullOrEmpty(x)));
            codes.AddRange(t.CommonMistakes.Select(m => m.Right).Where(x => !string.IsNullOrEmpty(x)));
            foreach (var code in codes.Where(x => x.Contains("-WhatIf", StringComparison.OrdinalIgnoreCase)))
                foreach (var d in Analyzer.Default.Analyze(code).Diagnostics.Where(d => d.RuleId == "PSD2002" && d.Fragment.Contains("WhatIf", StringComparison.OrdinalIgnoreCase)))
                    bad.Add(t.Id + ": " + code);
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }
}
