using PSDebugger.Core;
using PSDebugger.Core.Execution;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

/// <summary>Line coverage, interactive console, Pester and PSScriptAnalyzer through the real worker.</summary>
public class WorkerFeatureTests
{
    private readonly ITestOutputHelper _out;
    public WorkerFeatureTests(ITestOutputHelper output) => _out = output;

    private DebugSession NewSession()
    {
        var s = new DebugSession(TestEngine.Get()!);
        s.OutputReceived += c => _out.WriteLine($"[{c.Stream}] {c.Text.TrimEnd()}");
        s.ErrorReceived += e => _out.WriteLine($"[error] {e.FullyQualifiedErrorId}: {e.Message} @ {e.Line}");
        return s;
    }

    [Fact]
    public void Executable_lines_are_statement_starts()
    {
        var lines = CoverageMap.ExecutableLines("""
            $a = 1
            if ($a -eq 1) {
                'eins'
            }
            else {
                'anders'
            }
            function F { 'f' }
            """);
        Assert.Equal(new[] { 1, 2, 3, 6, 8 }, lines);
    }

    [Fact]
    public void Pester_blocks_are_found()
    {
        var blocks = CoverageMap.PesterBlocks("""
            Describe 'Rechnen' {
                Context 'Plus' {
                    It 'addiert' { 1 + 1 | Should -Be 2 }
                }
                It "zweiter" { $true | Should -BeTrue }
            }
            """);
        Assert.Equal(new[] { "Describe", "Context", "It", "It" }, blocks.Select(b => b.Kind));
        Assert.Equal("addiert", blocks[2].Name);
        Assert.Equal(3, blocks[2].Line);
        Assert.Equal(2, blocks[2].Depth);
        Assert.True(CoverageMap.IsPesterFile(null, "It 'x' { }"));
        Assert.True(CoverageMap.IsPesterFile("a.Tests.ps1", ""));
        Assert.False(CoverageMap.IsPesterFile("a.ps1", "'kein Test'"));
    }

    [PowerShellFact]
    public async Task Coverage_counts_how_often_each_line_ran()
    {
        using var dir = new TempDir();
        var code = """
            $summe = 0
            foreach ($i in 1..3) {
                $summe += $i
            }
            if ($summe -gt 100) {
                'nie'
            }
            "Summe: $summe"
            """;
        var path = dir.Write("Cov.ps1", code);
        await using var s = NewSession();
        var done = await s.RunAsync(new RunOptions { ScriptPath = path, Coverage = true, CoverageLines = CoverageMap.ExecutableLines(code) });
        Assert.Equal(RunStatus.Success, done.Status);
        var cov = s.LastCoverage;
        Assert.NotNull(cov);
        Assert.Equal(1, cov!.Lines[1]);
        Assert.Equal(3, cov.Lines[3]);   // loop body ran three times
        Assert.Equal(0, cov.Lines[6]);   // never
        Assert.Equal(1, cov.Lines[8]);
        Assert.Contains("Summe: 6", string.Concat(s.Output.Select(o => o.Text)));
    }

    [PowerShellFact]
    public async Task Coverage_does_not_disturb_debugging()
    {
        using var dir = new TempDir();
        var code = "$x = 1\n$x = 2\n$x = 3\n";
        var path = dir.Write("CovDbg.ps1", code);
        await using var s = NewSession();
        var stopped = new TaskCompletionSource<StoppedInfo>();
        s.Stopped += st => stopped.TrySetResult(st);
        await s.StartAsync(new RunOptions { ScriptPath = path, Debug = true, Coverage = true, CoverageLines = CoverageMap.ExecutableLines(code), Breakpoints = { BreakpointSpec.AtLine(2) } });
        var st = await stopped.Task.WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(2, st.Line);
        await s.ContinueAsync();
        var done = await s.WaitForCompletionAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.All(new[] { 1, 2, 3 }, l => Assert.Equal(1, s.LastCoverage!.Lines[l]));
    }

    [PowerShellFact]
    public async Task Console_keeps_variables_between_commands_and_reset_forgets_them()
    {
        using var dir = new TempDir();
        await using var s = NewSession();
        var r1 = await s.RunAsync(new RunOptions { Mode = RunMode.Console, Code = "$zahl = 41; function Plus1($n) { $n + 1 }", WorkingDirectory = dir.Path });
        Assert.Equal(RunStatus.Success, r1.Status);
        var r2 = await s.RunAsync(new RunOptions { Mode = RunMode.Console, Code = "Plus1 $zahl" });
        Assert.Equal(RunStatus.Success, r2.Status);
        Assert.Contains("42", string.Concat(s.Output.Select(o => o.Text)));
        await s.ResetConsoleAsync();
        await s.RunAsync(new RunOptions { Mode = RunMode.Console, Code = "\"[$zahl]\"" });
        Assert.Contains("[]", string.Concat(s.Output.Select(o => o.Text)));
    }

    [PowerShellFact]
    public async Task Pester_reports_passed_and_failed_tests_and_filters_by_line()
    {
        using var dir = new TempDir();
        var path = dir.Write("Rechnen.Tests.ps1", """
            Describe 'Rechnen' {
                It 'addiert' {
                    1 + 1 | Should -Be 2
                }
                It 'irrt sich' {
                    2 + 2 | Should -Be 5
                }
            }
            """);
        await using var s = NewSession();
        var done = await s.RunAsync(new RunOptions { Mode = RunMode.Pester, ScriptPath = path, PesterModulePath = DataPaths.PesterModule });
        var tests = s.LastTests;
        Assert.NotNull(tests);
        Assert.True(tests!.Error == null, tests.Error);
        Assert.Equal(2, tests.Tests.Count);
        var ok = tests.Tests.Single(t => t.Name == "addiert");
        var bad = tests.Tests.Single(t => t.Name == "irrt sich");
        Assert.True(ok.Passed);
        Assert.Equal(2, ok.Line);
        Assert.True(bad.Failed);
        Assert.Contains("5", bad.Error);
        Assert.Equal(6, bad.ErrorLine);
        _out.WriteLine($"status {done.Status}; {bad.Error}");

        await s.RunAsync(new RunOptions { Mode = RunMode.Pester, ScriptPath = path, PesterModulePath = DataPaths.PesterModule, TestLine = 2 });
        var only = s.LastTests!.Tests.Where(t => t.Result is "Passed" or "Failed").ToList();
        Assert.Single(only);
        Assert.Equal("addiert", only[0].Name);
    }

    [PowerShellFact]
    public async Task ScriptAnalyzer_reports_findings()
    {
        using var dir = new TempDir();
        var path = dir.Write("Pssa.ps1", "function Get-Daten { $unbenutzt = 1; gci }\n");
        await using var s = NewSession();
        var list = await ScriptAnalyzerRunner.RunAsync(s, path);
        foreach (var d in list) _out.WriteLine(d.ToString());
        Assert.Contains(list, d => d.RuleId == "PSAvoidUsingCmdletAliases" && d.Line == 1);
        Assert.Contains(list, d => d.RuleId == "PSUseDeclaredVarsMoreThanAssignments");
        Assert.All(list, d => Assert.Equal("PSScriptAnalyzer", d.Source));
        var alias = list.First(d => d.RuleId == "PSAvoidUsingCmdletAliases");
        Assert.True(alias.HasFix);
        Assert.Contains("Get-ChildItem", Core.Analysis.Analyzer.ApplyEdits(File.ReadAllText(path), alias.Fix));
    }

    [PowerShellFact]
    public async Task Logpoint_writes_a_message_and_does_not_stop()
    {
        using var dir = new TempDir();
        var path = dir.Write("log.ps1", "$summe = 0\nforeach ($i in 1..3) {\n    $summe += $i\n}\n\"Ende $summe\"\n");
        await using var s = NewSession();
        int stops = 0;
        s.Stopped += info => { stops++; _ = s.ContinueAsync(); };
        var done = await s.RunAsync(new RunOptions
        {
            ScriptPath = path, WorkingDirectory = dir.Path, Debug = true,
            Breakpoints = new() { new BreakpointSpec { Line = 3, LogMessage = "i=$i summe=$($summe * 10) 'q'" },
                                  new BreakpointSpec { Line = 3, LogMessage = "nur zwei", Condition = "$i -eq 2" } },
        });
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.Equal(0, stops);
        var text = string.Concat(s.Output.Select(o => o.Text));
        Assert.Contains("◆ [Zeile 3] i=1 summe=0 'q'", text);
        Assert.Contains("i=3 summe=30", text);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "nur zwei"));
        Assert.Contains("Ende 6", text);
    }

    [PowerShellFact]
    public async Task Out_GridView_sends_a_table_and_PassThru_passes_objects_on()
    {
        using var dir = new TempDir();
        await using var s = NewSession();
        // -PassThru asks for a selection (the table with OK / Cancel); rows 1 and 3 are chosen
        InputRequest? asked = null;
        s.InputRequested += r => { asked = r; _ = s.ProvideInputAsync("0,2"); };
        var done = await s.RunAsync(new RunOptions
        {
            Mode = RunMode.Console, WorkingDirectory = dir.Path,
            Code = "$x = 1..3 | ForEach-Object { [pscustomobject]@{ Name = \"N$_\"; Wert = $_ * 2 } } | Out-GridView -Title 'Meine Tabelle' -PassThru; \"Anzahl $($x.Count): $($x.Name -join ',')\"; 'a','b' | Out-GridView",
        });
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.Contains("Anzahl 2: N1,N3", string.Concat(s.Output.Select(o => o.Text)));
        Assert.NotNull(asked);
        Assert.True(asked!.IsGridSelect);
        Assert.Equal("Multiple", asked.Mode);
        Assert.Equal(new[] { "Name", "Wert" }, asked.Grid!.Columns);
        Assert.Equal(3, asked.Grid.Rows.Count);
        var g = s.LastGrid;
        Assert.NotNull(g);
        Assert.Equal(new[] { "Value" }, g!.Columns);
        Assert.Equal(new[] { "a", "b" }, g.Rows.Select(r => r[0]));
        // first table: check through a second run that keeps only the first call
        var done2 = await s.RunAsync(new RunOptions { Mode = RunMode.Console, Code = "Get-Item . | Out-GridView -Title 'Ordner'; 1..3 | ForEach-Object { [pscustomobject]@{ Name = \"N$_\"; Wert = $_ * 2 } } | Out-GridView -Title 'Meine Tabelle'" });
        g = s.LastGrid!;
        Assert.Equal("Meine Tabelle", g.Title);
        Assert.Equal(new[] { "Name", "Wert" }, g.Columns);
        Assert.Equal(3, g.Rows.Count);
        Assert.Equal(new[] { "N2", "4" }, g.Rows[1]);
        Assert.Equal(3, g.Total);
    }

    [PowerShellFact]
    public async Task Out_GridView_PassThru_cancel_passes_nothing_on()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "a.jpg"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "b.jpg"), "xx");
        await using var s = NewSession();
        s.InputRequested += r => { _ = s.CancelInputAsync(); };
        var done = await s.RunAsync(new RunOptions
        {
            Mode = RunMode.Console, WorkingDirectory = dir.Path,
            Code = "Get-ChildItem -Filter *.jpg | Out-GridView -PassThru | Remove-Item; \"Rest $((Get-ChildItem -Filter *.jpg).Count)\"",
        });
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.Contains("Rest 2", string.Concat(s.Output.Select(o => o.Text)));   // Cancel: nothing deleted
        Assert.True(File.Exists(Path.Combine(dir.Path, "a.jpg")) && File.Exists(Path.Combine(dir.Path, "b.jpg")));
    }

    [PowerShellFact]
    public async Task Out_GridView_PassThru_in_practice_mode_passes_only_the_chosen_rows()
    {
        using var dir = new TempDir();
        var practiceRoot = Path.Combine(dir.Path, "Uebung");
        Directory.CreateDirectory(practiceRoot);
        await using var s = NewSession();
        s.InputRequested += r => { _ = s.ProvideInputAsync(r.IsGridSelect ? "1" : ""); };
        var done = await s.RunAsync(new RunOptions
        {
            Mode = RunMode.Console, WorkingDirectory = practiceRoot, Practice = true, PracticeRoot = practiceRoot,
            Code = "$w = 1..4 | ForEach-Object { [pscustomobject]@{ Zahl = $_ } } | Out-GridView -Title 'Uebung' -OutputMode Single; \"Gewählt $($w.Zahl)\"",
        });
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.Contains("Gewählt 2", string.Concat(s.Output.Select(o => o.Text)));
    }

    [PowerShellFact]
    public async Task Out_GridView_in_practice_mode_shows_the_table_too()
    {
        using var dir = new TempDir();
        var practiceRoot = Path.Combine(dir.Path, "Uebung");
        Directory.CreateDirectory(practiceRoot);
        await using var s = NewSession();
        var done = await s.RunAsync(new RunOptions
        {
            Mode = RunMode.Console, WorkingDirectory = practiceRoot, Practice = true, PracticeRoot = practiceRoot,
            Code = "1..4 | ForEach-Object { [pscustomobject]@{ Zahl = $_ } } | Out-GridView -Title 'Uebung'",
        });
        Assert.Equal(RunStatus.Success, done.Status);
        var g = s.LastGrid;
        Assert.NotNull(g);
        Assert.Equal("Uebung", g!.Title);
        Assert.Equal(4, g.Rows.Count);
    }
}
