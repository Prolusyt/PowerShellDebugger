using PSDebugger.Core;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;

namespace PSDebugger.Tests;

/// <summary>
/// The "expected output" predictor reads the code only (nothing is executed). The expected texts
/// below were checked against real PowerShell (pwsh 7, and the German culture for decimal numbers).
/// </summary>
[Collection("Localization")]
public class OutputEstimatorTests
{
    private static OutputEstimate Est(string script, AppLanguage lang = AppLanguage.German,
        IReadOnlyDictionary<string, string>? parameters = null, OutputEstimatorOptions? options = null)
    {
        var old = Loc.Language;
        Loc.Language = lang;
        try { return OutputEstimator.Estimate(script, parameters, options); }
        finally { Loc.Language = old; }
    }

    private static string[] Texts(OutputEstimate r) => r.Lines.Select(l => l.Text).ToArray();

    private static void AssertExact(string script, params string[] expected)
    {
        var r = Est(script);
        Assert.True(r.Certainty == EstimateCertainty.Exact, "Certainty " + r.Certainty + ": " + string.Join(" | ", r.Dependencies.Select(d => d.Reason)));
        Assert.Equal(expected, Texts(r));
    }

    [Fact]
    public void Write_Host_with_parameter_default()
    {
        var r = Est("param([string]$Name = \"Welt\")\nWrite-Host \"Hallo $Name\"");
        Assert.Equal(EstimateCertainty.Exact, r.Certainty);
        Assert.Equal(new[] { "Hallo Welt" }, Texts(r));
        Assert.Equal("host", r.Lines[0].Stream);
        Assert.Equal(2, r.Lines[0].SourceLine);
        Assert.Contains(r.Notes, n => n.Contains("-Name") && n.Contains("\"Welt\""));
    }

    [Fact]
    public void Parameter_value_is_taken_from_parameterValues()
    {
        var script = "param([string]$Name, [int]$Anzahl = 1)\nfor ($i = 0; $i -lt $Anzahl; $i++) { \"Hallo $Name\" }";
        var r = Est(script, parameters: new Dictionary<string, string> { ["Name"] = "Anna", ["-Anzahl"] = "2" });
        Assert.Equal(EstimateCertainty.Exact, r.Certainty);
        Assert.Equal(new[] { "Hallo Anna", "Hallo Anna" }, Texts(r));
    }

    [Fact]
    public void Missing_parameter_value_is_a_dependency()
    {
        var r = Est("param($Pfad)\nWrite-Host \"Start\"\nWrite-Host \"Pfad: $Pfad\"");
        Assert.Equal(EstimateCertainty.Partial, r.Certainty);
        Assert.Equal(new[] { "Start" }, Texts(r));
        var d = Assert.Single(r.Dependencies);
        Assert.Equal("parameter", d.Kind);
        Assert.Equal(3, d.Line);
        Assert.Contains("-Pfad", d.Reason);
    }

    [Fact]
    public void Mandatory_parameter_without_value_stops_at_the_start()
    {
        var r = Est("param([Parameter(Mandatory)][string]$Name)\nWrite-Host 'x'");
        Assert.Equal(EstimateCertainty.Unknown, r.Certainty);
        Assert.Equal("mandatory-parameter", Assert.Single(r.Dependencies).Kind);
    }

    [Fact]
    public void For_loop_and_range_output()
    {
        AssertExact("for ($i = 1; $i -le 3; $i++) { \"i = $i\" }", "i = 1", "i = 2", "i = 3");
        AssertExact("foreach ($z in 1..3) { Write-Host \"z=$z\" }", "z=1", "z=2", "z=3");
    }

    [Fact]
    public void Off_by_one_with_le_runs_one_more_time()
    {
        AssertExact("for ($i = 0; $i -le 3; $i++) { $i }", "0", "1", "2", "3");
        AssertExact("for ($i = 0; $i -lt 3; $i++) { $i }", "0", "1", "2");
    }

    [Fact]
    public void If_elseif_else()
    {
        AssertExact("$zahl = 7\nif ($zahl -eq 5) { 'fuenf' } elseif ($zahl -gt 5) { 'groesser' } else { 'kleiner' }", "groesser");
        AssertExact("$zahl = 3\nif ($zahl -eq 5) { 'fuenf' } elseif ($zahl -gt 5) { 'groesser' } else { 'kleiner' }", "kleiner");
    }

    [Fact]
    public void Function_with_return_and_parameters()
    {
        AssertExact("function Add($x, $y) { return $x + $y }\nAdd 2 3\n$r = Add -x 10 -y 5\n\"r=$r\"", "5", "r=15");
        AssertExact("function Gruss { param([string]$Name = 'Gast', [switch]$Laut) if ($Laut) { \"HALLO $Name\" } else { \"Hallo $Name\" } }\nGruss\nGruss Ben -Laut",
            "Hallo Gast", "HALLO Ben");
        AssertExact("function Fak([int]$n) { if ($n -le 1) { return 1 }; return $n * (Fak ($n - 1)) }\nFak 5", "120");
    }

    [Fact]
    public void Write_Host_inside_captured_function_still_appears()
    {
        var r = Est("function Liste { 1; 2; Write-Host 'in Liste'; 3 }\n$l = Liste\n\"Anzahl: $($l.Count)\"");
        Assert.Equal(new[] { "in Liste", "Anzahl: 3" }, Texts(r));
        Assert.Equal(new[] { "host", "output" }, r.Lines.Select(l => l.Stream).ToArray());
    }

    [Fact]
    public void String_methods_and_operators()
    {
        AssertExact("$s = '  PowerShell  '\n$s.Trim().ToUpper()\n'PowerShell'.Substring(0,5)\n'PowerShell'.Replace('Shell','Punkt')\n'PowerShell'.Contains('shell')\n'7'.PadLeft(3,'0')\n'a,b'.Split(',')",
            "POWERSHELL", "Power", "PowerPunkt", "False", "007", "a", "b");
        AssertExact("'a-b-c' -replace '-', '+'\n1..5 -join ','\n'Hallo Welt' -split ' '\n'{0} ist {1}' -f 'Anna', 12",
            "a+b+c", "1,2,3,4,5", "Hallo", "Welt", "Anna ist 12");
    }

    [Fact]
    public void Division_gives_decimal_when_not_exact()
    {
        AssertExact("\"$(7/2)\"\n6/2\n\"$(10/3)\"", "3.5", "3", "3.33333333333333");
        // direct output of a decimal number uses the regional settings
        var en = Est("7/2", AppLanguage.English);
        Assert.Equal(new[] { "3.5" }, Texts(en));
        var de = Est("7/2", AppLanguage.German);
        Assert.Equal(new[] { "3,5" }, Texts(de));
        Assert.NotEmpty(de.Notes);
    }

    [Fact]
    public void Plus_depends_on_the_left_operand()
    {
        AssertExact("\"5\" + 3\n5 + \"3\"\n\"Wert: \" + 3.5\n\"a\" * 3\n[int]'12' + 1", "53", "8", "Wert: 3.5", "aaa", "13");
    }

    [Fact]
    public void Like_match_and_matches()
    {
        AssertExact("'Hallo' -like 'h*'\n'Hallo' -clike 'h*'\n'abc123' -match '\\d+'\n$Matches[0]\n'Max Mustermann' -match '(?<vor>\\w+) (?<nach>\\w+)'\n$Matches.nach",
            "True", "False", "True", "123", "True", "Mustermann");
    }

    [Fact]
    public void Comparisons_follow_PowerShell_rules()
    {
        AssertExact("'1.0' -eq 1\n1 -eq '01'\n'10' -lt '9'\n10 -lt '9'\n1,5,10 -gt 3\n(1,2,3) -contains 2\n2 -in 1,2,3",
            "False", "True", "True", "False", "5", "10", "True", "True");
    }

    [Fact]
    public void Switch_statement()
    {
        AssertExact("switch (3) { 1 { 'eins' } 3 { 'drei' } default { 'anders' } }", "drei");
        AssertExact("switch -Wildcard ('apfel') { 'a*' { 'beginnt mit a' } '*l' { 'endet mit l' } }", "beginnt mit a", "endet mit l");
        AssertExact("switch (1,2,3) { 2 { 'zwei'; break } default { \"nicht zwei: $_\" } }", "nicht zwei: 1", "zwei");
    }

    [Fact]
    public void While_with_break_and_continue()
    {
        AssertExact("$n = 0\nwhile ($true) { $n++; if ($n -eq 2) { continue }; if ($n -gt 4) { break }; \"n=$n\" }", "n=1", "n=3", "n=4");
        AssertExact("$w = 1\ndo { \"do $w\"; $w++ } until ($w -gt 2)", "do 1", "do 2");
    }

    [Fact]
    public void Endless_loop_stops_with_a_note()
    {
        var r = Est("$i = 0\nwhile ($true) {\n  $i++\n  Write-Host \"Durchlauf $i\"\n}", options: new OutputEstimatorOptions { MaxLines = 20 });
        Assert.Equal(EstimateCertainty.Partial, r.Certainty);
        Assert.Equal(20, r.Lines.Count);
        Assert.Equal("Durchlauf 20", r.Lines[^1].Text);
        Assert.Contains(r.Notes, n => n.Contains("Zeile 2") && n.Contains("endlos"));

        var silent = Est("$i = 0\nwhile ($true) { $i++ }");
        Assert.Equal(EstimateCertainty.Unknown, silent.Certainty);
        Assert.Contains(silent.Notes, n => n.Contains("endlos"));
    }

    [Fact]
    public void Max_iterations_and_steps_are_respected()
    {
        var r = Est("for ($i = 0; $i -lt 1000; $i++) { }\n'fertig'", options: new OutputEstimatorOptions { MaxLoopIterations = 100 });
        Assert.Equal(EstimateCertainty.Unknown, r.Certainty);
        Assert.Contains(r.Notes, n => n.Contains("100"));
        var s = Est("'start'\n$x = 0\nforeach ($i in 1..1000) { $x += $i }\n$x", options: new OutputEstimatorOptions { MaxSteps = 50 });
        Assert.Equal(EstimateCertainty.Partial, s.Certainty);
        Assert.Equal(new[] { "start" }, Texts(s));
    }

    [Fact]
    public void Services_are_a_dependency()
    {
        var r = Est("Get-Service | Where-Object { $_.Status -eq 'Running' }");
        Assert.Equal(EstimateCertainty.Unknown, r.Certainty);
        Assert.Empty(r.Lines);
        var d = Assert.Single(r.Dependencies);
        Assert.Equal("services", d.Kind);
        Assert.Contains("Dienste", d.Reason);
        Assert.Equal("Get-Service", d.Code);
        var en = Est("Get-Service", AppLanguage.English);
        Assert.Contains("services", en.Dependencies[0].Reason);
    }

    [Fact]
    public void Output_before_an_unknown_point_is_kept()
    {
        var r = Est("Write-Host 'Start'\n'zwei'\nGet-Process | Sort-Object CPU\nWrite-Host 'Ende'");
        Assert.Equal(EstimateCertainty.Partial, r.Certainty);
        Assert.Equal(new[] { "Start", "zwei" }, Texts(r));
        Assert.Equal("processes", r.Dependencies[0].Kind);
        Assert.Equal(3, r.Dependencies[0].Line);
    }

    [Fact]
    public void Current_time_and_random_are_dependencies()
    {
        Assert.Equal("time", Est("Write-Host \"Heute: $(Get-Date)\"").Dependencies[0].Kind);
        Assert.Equal("time", Est("$jetzt = [DateTime]::Now\n$jetzt").Dependencies[0].Kind);
        Assert.Equal("random", Est("Get-Random -Maximum 10").Dependencies[0].Kind);
        Assert.Equal("environment", Est("\"User: $env:USERNAME\"").Dependencies[0].Kind);
        Assert.Equal("ps-version", Est("$PSVersionTable.PSVersion").Dependencies[0].Kind);
        Assert.Equal("files", Est("Get-ChildItem C:\\Temp").Dependencies[0].Kind);
        Assert.Equal("registry", Est("$k = 'HKCU:\\Software\\Test'\nGet-ItemProperty -Path $k").Dependencies[0].Kind);
        Assert.Equal("network", Est("Invoke-WebRequest https://example.org").Dependencies[0].Kind);
        Assert.Equal("system-info", Est("Get-CimInstance Win32_Processor").Dependencies[0].Kind);
        Assert.Equal("unknown-command", Est("Mach-Etwas -Schnell").Dependencies[0].Kind);
    }

    [Fact]
    public void Read_Host_shows_the_prompt_and_stops()
    {
        var r = Est("Write-Host 'Eingabe'\n$e = Read-Host -Prompt 'Gib eine Zahl ein'\n\"Du hast $e eingegeben\"");
        Assert.Equal(EstimateCertainty.Partial, r.Certainty);
        Assert.Equal(new[] { "Eingabe", "Gib eine Zahl ein: " }, Texts(r));
        var d = Assert.Single(r.Dependencies);
        Assert.Equal("user-input", d.Kind);
        Assert.Equal(2, d.Line);
    }

    [Fact]
    public void Write_Warning_prefix_depends_on_language()
    {
        Assert.Equal("WARNUNG: Achtung", Est("Write-Warning 'Achtung'").Lines[0].Text);
        var en = Est("Write-Warning 'Achtung'", AppLanguage.English);
        Assert.Equal("WARNING: Achtung", en.Lines[0].Text);
        Assert.Equal("warning", en.Lines[0].Stream);
    }

    [Fact]
    public void Verbose_is_hidden_and_error_is_noted()
    {
        var r = Est("Write-Verbose 'geheim'\nWrite-Error 'Kaputt'\n'weiter'");
        Assert.Equal(EstimateCertainty.Exact, r.Certainty);
        Assert.Equal(new[] { "Kaputt", "weiter" }, Texts(r));
        Assert.Equal("error", r.Lines[0].Stream);
        Assert.Contains(r.Notes, n => n.Contains("Write-Verbose"));
        Assert.Contains(r.Notes, n => n.Contains("Write-Error"));
        var shown = Est("$VerbosePreference = 'Continue'\nWrite-Verbose 'sichtbar'");
        Assert.Equal("AUSFÜHRLICH: sichtbar", shown.Lines[0].Text);
        Assert.Equal("verbose", shown.Lines[0].Stream);
    }

    [Fact]
    public void Arrays_are_output_one_element_per_line()
    {
        AssertExact("1,2,3", "1", "2", "3");
        AssertExact("$arr = 'rot','gruen','blau'\n$arr\n\"Farben: $arr\"\n$arr.Count\n$arr[-1]", "rot", "gruen", "blau", "Farben: rot gruen blau", "3", "blau");
        AssertExact("@(1,(2,3))\n$true\n$null\n''", "1", "2", "3", "True", "");
    }

    [Fact]
    public void Format_Table_and_objects_are_not_invented()
    {
        var r = Est("'vorher'\n1..3 | Format-Table");
        Assert.Equal(EstimateCertainty.Partial, r.Certainty);
        Assert.Equal(new[] { "vorher" }, Texts(r));
        Assert.Equal("formatting", r.Dependencies[0].Kind);
        var obj = Est("[pscustomobject]@{ Name = 'Anna'; Alter = 12 }");
        Assert.Equal("objectoutput", obj.Dependencies[0].Kind);
        // properties of such objects can still be used
        Assert.Equal(new[] { "Anna ist 12" }, Texts(Est("$p = [pscustomobject]@{ Name = 'Anna'; Alter = 12 }\n\"$($p.Name) ist $($p.Alter)\"")));
    }

    [Fact]
    public void Simple_pipelines_over_known_values()
    {
        AssertExact("1..5 | Where-Object { $_ % 2 -eq 0 }", "2", "4");
        AssertExact("5,3,1,4 | Sort-Object -Descending", "5", "4", "3", "1");
        AssertExact("1..10 | Select-Object -First 3", "1", "2", "3");
        AssertExact("(1..4 | Measure-Object -Sum).Sum\n(1..10 | Measure-Object).Count", "10", "10");
        AssertExact("1..3 | ForEach-Object { Write-Host \"h$_\"; $_ } | Select-Object -First 2", "h1", "1", "h2", "2");
    }

    [Fact]
    public void Try_catch_and_throw()
    {
        AssertExact("try { throw 'Kaputt' } catch { \"Gefangen: $_\" } finally { 'Finally' }", "Gefangen: Kaputt", "Finally");
        var r = Est("'vorher'\nthrow 'Abbruch'\n'nie'");
        Assert.Equal(EstimateCertainty.Exact, r.Certainty);
        Assert.Equal(new[] { "vorher", "Abbruch" }, Texts(r));
        Assert.Equal("error", r.Lines[1].Stream);
    }

    [Fact]
    public void Hashtables_ordered_and_unordered()
    {
        AssertExact("$t = [ordered]@{ b = 2; a = 1 }\nforeach ($k in $t.Keys) { \"$k=$($t[$k])\" }", "b=2", "a=1");
        AssertExact("$h = @{ Name = 'Anna'; Ort = 'Wien' }\n$h.Name\n$h['Ort']\n$h.Count", "Anna", "Wien", "2");
        var r = Est("$h = @{ a = 1; b = 2; c = 3 }\nforeach ($k in $h.Keys) { $k }");
        Assert.Equal("hashtable-order", r.Dependencies[0].Kind);
    }

    [Fact]
    public void Function_called_before_definition_is_an_error()
    {
        var r = Est("Hallo\nfunction Hallo { 'hi' }");
        Assert.Equal("runtime-error", r.Dependencies[0].Kind);
        Assert.Contains("Hallo", r.Dependencies[0].Reason);
    }

    [Fact]
    public void Undefined_variable_is_null_with_a_note()
    {
        var r = Est("$zahl = 5\n\"Wert: $zahll\"");
        Assert.Equal(EstimateCertainty.Exact, r.Certainty);
        Assert.Equal(new[] { "Wert: " }, Texts(r));
        Assert.Contains(r.Notes, n => n.Contains("$zahll"));
    }

    [Fact]
    public void Runtime_errors_are_not_guessed()
    {
        var r = Est("'a'\n$x = 1 / 0\n'b'");
        Assert.Equal(EstimateCertainty.Partial, r.Certainty);
        Assert.Equal("runtime-error", r.Dependencies[0].Kind);
        Assert.Equal("runtime-error", Est("[int]'abc'").Dependencies[0].Kind);
    }

    [Fact]
    public void Syntax_errors_give_unknown()
    {
        var r = Est("if ($x {");
        Assert.Equal(EstimateCertainty.Unknown, r.Certainty);
        Assert.Equal("syntax", r.Dependencies[0].Kind);
    }

    [Fact]
    public void ToText_contains_the_disclaimer()
    {
        var de = Est("'x'").ToText();
        Assert.Contains("NICHT ausgeführt", de);
        Assert.Contains("x", de);
        var old = Loc.Language;
        Loc.Language = AppLanguage.English;
        try
        {
            var en = OutputEstimator.Estimate("Get-Service").ToText();
            Assert.Contains("NOT run", en);
            Assert.Contains("Get-Service", en);
        }
        finally { Loc.Language = old; }
    }

    [Fact]
    public void Never_throws_on_odd_input()
    {
        foreach (var s in new[] { "", "   ", "\"", "$(", "@(@(@(@(1))))", "& { 'sb' }", "class A { }", "$a = $a + $a", "[System.Text.StringBuilder]::new()", "1..3 | % { break }" })
        {
            var r = OutputEstimator.Estimate(s);
            Assert.NotNull(r);
            Assert.DoesNotContain(r.Notes, n => n.StartsWith(InternalErrorPrefix()));
        }
        Assert.Equal(new[] { "sb" }, Texts(Est("& { 'sb' }")));
    }

    [Fact]
    public void Every_localization_key_exists_in_both_languages()
    {
        var code = File.ReadAllText(Path.Combine(DataPaths.Home, "src", "PSDebugger.Core", "Execution", "OutputEstimator.cs"));
        var keys = System.Text.RegularExpressions.Regex.Matches(code, "\"(estimator\\.[a-z0-9.\\-]+[a-z0-9])\"").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(keys);
        foreach (var k in keys)
        {
            Assert.True(Loc.Keys(AppLanguage.German).Contains(k), "missing de: " + k);
            Assert.True(Loc.Keys(AppLanguage.English).Contains(k), "missing en: " + k);
        }
        // dependency kinds are combined with "estimator.dep." at run time
        foreach (var kind in new[] { "files", "registry", "services", "processes", "time", "random", "user-input", "network", "system-info",
                     "environment", "ps-version", "ps7-only", "formatting", "objectoutput", "window", "unknown-command", "unknown-member",
                     "script-file", "script-location", "parameter", "mandatory-parameter", "runtime-error", "unsupported", "hashtable-order", "syntax" })
            Assert.True(Loc.Has("estimator.dep." + kind), kind);
    }

    private static string InternalErrorPrefix()
    {
        var t = Loc.T("estimator.note.internal", "§");
        return t.Substring(0, t.IndexOf('§'));
    }

    [Fact]
    public void School_examples_never_throw_or_fail_internally()
    {
        var dir = Path.Combine(DataPaths.ExamplesDirectory, "Schulbeispiele");
        var files = Directory.GetFiles(dir, "*.ps1", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        var prefix = InternalErrorPrefix();
        foreach (var f in files)
        {
            var r = OutputEstimator.Estimate(File.ReadAllText(f));
            Assert.DoesNotContain(r.Notes, n => n.StartsWith(prefix));
            Assert.False(string.IsNullOrWhiteSpace(r.ToText()));
            // whenever something is not predicted, a reason is given
            if (r.Certainty != EstimateCertainty.Exact) Assert.True(r.Dependencies.Count > 0 || r.Notes.Count > 0, f);
        }
    }

    [Fact]
    public void School_example_yes_is_predicted_exactly()
    {
        var path = Path.Combine(DataPaths.ExamplesDirectory, "Schulbeispiele", "06-Funktionen-Schleifen", "yes.ps1");
        var r = Est(File.ReadAllText(path));
        Assert.Equal(EstimateCertainty.Exact, r.Certainty);
        Assert.Equal(17, r.Lines.Count);
        Assert.Equal("(10 Zeilen ausgegeben)", r.Lines[11].Text);
        Assert.Equal("Hallo", r.Lines[13].Text);
    }
}
