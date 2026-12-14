using System.Collections.Concurrent;
using System.Text;
using PSDebugger.Core.Execution;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

/// <summary>Runs only when a PowerShell engine is installed (pwsh on Linux/macOS, powershell.exe/pwsh on Windows).</summary>
public sealed class PowerShellFactAttribute : FactAttribute
{
    public PowerShellFactAttribute()
    {
        if (TestEngine.Get() == null) Skip = "Keine PowerShell gefunden / no PowerShell engine installed";
    }
}

internal static class TestEngine
{
    /// <summary>PSDEBUGGER_TEST_ENGINE=pwsh|powershell selects the engine; default: the primary one.</summary>
    public static EngineInfo? Get()
    {
        var sel = Environment.GetEnvironmentVariable("PSDEBUGGER_TEST_ENGINE");
        if (string.Equals(sel, "pwsh", StringComparison.OrdinalIgnoreCase)) return EngineLocator.FindPwsh();
        if (string.Equals(sel, "powershell", StringComparison.OrdinalIgnoreCase)) return EngineLocator.FindWindowsPowerShell();
        return EngineLocator.Find();
    }
}

/// <summary>A disposable folder for one test; deleted afterwards. Tests never touch anything else.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "psdbg-test-" + Guid.NewGuid().ToString("N")[..10]);
    public TempDir() => Directory.CreateDirectory(Path);

    public string Write(string name, string content)
    {
        var p = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content, new UTF8Encoding(true)); // BOM: Windows PowerShell 5.1 reads umlauts correctly
        return p;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { }
    }
}

public class WorkerIntegrationTests
{
    private readonly ITestOutputHelper _out;
    public WorkerIntegrationTests(ITestOutputHelper output) => _out = output;

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private DebugSession NewSession()
    {
        var s = new DebugSession(TestEngine.Get()!);
        s.OutputReceived += c => _out.WriteLine($"[{c.Stream}] {c.Text.TrimEnd()}");
        s.ErrorReceived += e => _out.WriteLine($"[error] {e.FullyQualifiedErrorId}: {e.Message} @ {e.Line}");
        return s;
    }

    private static string AllOutput(DebugSession s) => string.Concat(s.Output.Select(o => o.Text));

    [PowerShellFact]
    public async Task Write_Host_colours_reach_the_output()
    {
        using var dir = new TempDir();
        var script = dir.Write("Farben.ps1", """
            for ($spalte = 0; $spalte -lt 4; $spalte++) {
                if ($spalte % 2 -eq 0) { Write-Host "X" -ForegroundColor Yellow -NoNewline }
                else { Write-Host "-" -ForegroundColor Magenta -NoNewline }
            }
            Write-Host
            Write-Host "Achtung" -ForegroundColor White -BackgroundColor DarkRed
            Write-Host "normal"
            Write-Host "nur Hintergrund" -BackgroundColor DarkBlue
            """);
        await using var s = NewSession();
        await s.RunAsync(new RunOptions { ScriptPath = script, WorkingDirectory = dir.Path }).WaitAsync(Wait);

        var host = s.Output.Where(o => o.Stream == OutputStreams.Host).ToList();
        Assert.Equal("X-X-\nAchtung\nnormal\nnur Hintergrund\n", string.Concat(host.Select(o => o.Text)).Replace("\r\n", "\n"));
        Assert.Equal(2, host.Count(o => o.Text == "X" && o.Foreground == ConsoleColor.Yellow && o.Background == null));
        Assert.Equal(2, host.Count(o => o.Text == "-" && o.Foreground == ConsoleColor.Magenta && o.Background == null));
        Assert.Contains(host, o => o.Text == "Achtung" && o.Foreground == ConsoleColor.White && o.Background == ConsoleColor.DarkRed);
        Assert.Contains(host, o => o.Text == "nur Hintergrund" && o.Foreground == null && o.Background == ConsoleColor.DarkBlue);
        // without -ForegroundColor: no colour, the program uses its normal text colour
        Assert.Contains(host, o => o.Text.Contains("normal") && o.Foreground == null && o.Background == null);
        // the line breaks carry no colour
        Assert.All(host.Where(o => o.Foreground != null || o.Background != null), o => Assert.DoesNotContain("\n", o.Text));
    }

    [PowerShellFact]
    public async Task Ansi_escape_sequences_do_not_reach_the_output()
    {
        // PowerShell 7 formats table headers, list labels and directory names with ANSI sequences even with
        // $PSStyle.OutputRendering = 'PlainText'; 1.2.0 showed them as "ESC[32;1mUnixMode ESC[0m" in the output.
        using var dir = new TempDir();
        dir.Write(Path.Combine("ansi", "datei.txt"), "x\n");
        Directory.CreateDirectory(Path.Combine(dir.Path, "ansi", "Unterordner"));
        var script = dir.Write("Ansi.ps1", """
            Get-ChildItem -Path $PSScriptRoot\ansi
            "$($PSStyle.Foreground.Red)rot$($PSStyle.Reset) im Text"
            Select-String -Path $PSScriptRoot\ansi\datei.txt -Pattern x
            $e = [char]27
            "${e}[31mrot${e}[0m auch in 5.1"
            Write-Host "gelb ${e}[91mhellrot${e}[0m gelb" -ForegroundColor Yellow
            Write-Host "Link: ${e}]8;;https://example.org/${e}\Beispiel${e}]8;;${e}\"
            Write-Warning "${e}[31mWarnung${e}[0m"
            Write-Error "${e}[31mFehler${e}[0m"
            """);
        await using var s = NewSession();
        await s.RunAsync(new RunOptions { ScriptPath = script, WorkingDirectory = dir.Path }).WaitAsync(Wait);

        Assert.All(s.Output, o => Assert.DoesNotContain('\u001b', o.Text));
        Assert.All(s.Errors, e => Assert.DoesNotContain('\u001b', e.Message + e.PositionMessage + e.TargetName));
        var text = AllOutput(s);
        Assert.Contains("Unterordner", text);
        Assert.Contains("datei.txt", text);
        Assert.Contains("LastWriteTime", text);
        Assert.Contains("rot im Text", text);
        Assert.Contains("rot auch in 5.1", text);
        Assert.Contains("Link: Beispiel", text);
        Assert.Contains(s.Output, o => o.Stream == OutputStreams.Warning && o.Text.Contains("Warnung"));
        Assert.Contains(s.Errors, e => e.Message.Contains("Fehler"));

        // the colours of the sequences become output colours (Windows PowerShell 5.1 too: these come from the script)
        var host = s.Output.Where(o => o.Stream == OutputStreams.Host).ToList();
        Assert.Contains(host, o => o.Text == "rot" && o.Foreground == ConsoleColor.DarkRed && o.Background == null);
        Assert.Contains(host, o => o.Text.StartsWith(" auch in 5.1") && o.Foreground == null && o.Background == null);
        // inside Write-Host -ForegroundColor text: the sequence's colour, then back to the Write-Host colour
        Assert.Contains(host, o => o.Text == "hellrot" && o.Foreground == ConsoleColor.Red);
        Assert.Equal(2, host.Count(o => o.Text.Contains("gelb") && o.Foreground == ConsoleColor.Yellow));
        if (TestEngine.Get()!.Kind == EngineKind.PowerShell7)
        {
            // PowerShell 7's formatting: bold green table headers, directories on a blue background, $PSStyle colours
            Assert.Contains(host, o => o.Text.Contains("LastWriteTime") && o.Foreground == ConsoleColor.Green);
            Assert.Contains(host, o => o.Text == "Unterordner" && o.Foreground == null && o.Background == ConsoleColor.DarkBlue);
            Assert.Equal(2, host.Count(o => o.Text == "rot" && o.Foreground == ConsoleColor.DarkRed));
        }
        Assert.All(host.Where(o => o.Foreground != null || o.Background != null), o => Assert.DoesNotContain("\n", o.Text));
    }

    [PowerShellFact]
    public async Task Runs_script_and_captures_streams_errors_and_exit_code()
    {
        using var dir = new TempDir();
        var script = dir.Write("Streams.ps1", """
            param([string]$Name = "Welt", [switch]$Laut)
            Write-Host "Hallo $Name – äöü"
            "Ausgabe $($Laut.IsPresent)"
            Write-Warning "Achtung"
            Write-Error "Ein Fehler"
            Write-Verbose "verb" -Verbose
            Write-Information "info" -InformationAction Continue
            exit 3
            """);
        await using var s = NewSession();
        var done = await s.RunAsync(new RunOptions
        {
            ScriptPath = script, WorkingDirectory = dir.Path,
            Arguments = { new ScriptArgument { Name = "Name", Value = "Schule" }, new ScriptArgument { Name = "Laut", Kind = "switch", Value = "true" } }
        }).WaitAsync(Wait);

        var text = AllOutput(s);
        Assert.Contains("Hallo Schule – äöü", text);
        Assert.Contains("Ausgabe True", text);
        Assert.Contains(s.Output, o => o.Stream == OutputStreams.Warning && o.Text.Contains("Achtung"));
        Assert.Single(s.Output, o => o.Stream == OutputStreams.Verbose && o.Text.Contains("verb"));
        Assert.Single(s.Output, o => o.Stream == OutputStreams.Warning);
        Assert.Contains("info", text);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, "info"));
        Assert.Single(s.Output, o => o.Stream == OutputStreams.Information && o.Text.Contains("info"));
        var err = Assert.Single(s.Errors);
        Assert.Contains("Ein Fehler", err.Message);
        Assert.Equal(5, err.Line);
        Assert.Equal(3, done.ExitCodeValue);
        Assert.True(done.HadErrors);
        Assert.Equal(RunStatus.Success, done.Status);
    }

    [PowerShellFact]
    public async Task Debugger_stops_at_breakpoint_shows_stack_variables_and_steps()
    {
        using var dir = new TempDir();
        var script = dir.Write("Debug.ps1", """
            function Add-Zahlen([int]$a, [int]$b) {
                $summe = $a + $b
                return $summe
            }
            $zahlen = @(1, 2, 3)
            $ergebnis = Add-Zahlen -a 2 -b 3
            $eingabe = Read-Host "Gib etwas ein"
            "Eingabe war: $eingabe, Ergebnis $ergebnis"
            """);
        await using var s = NewSession();
        var stops = new BlockingCollection<StoppedInfo>();
        var inputs = new BlockingCollection<InputRequest>();
        s.Stopped += st => stops.Add(st);
        s.InputRequested += r => inputs.Add(r);

        await s.StartAsync(new RunOptions
        {
            ScriptPath = script, WorkingDirectory = dir.Path, Debug = true,
            Breakpoints = { BreakpointSpec.AtLine(2) }
        });

        Assert.True(stops.TryTake(out var stop, Wait), "breakpoint not hit");
        Assert.Equal("breakpoint", stop!.Reason);
        Assert.Equal(2, stop.Line);
        Assert.Equal("Add-Zahlen", stop.CallStack[0].FunctionName);
        Assert.Contains(stop.CallStack[0].Arguments, a => a.Name == "-a" && a.Value == "2");
        Assert.Equal(SessionState.Paused, s.State);

        var locals = await s.GetVariablesAsync("local");
        var a = Assert.Single(locals, v => v.Name == "$a");
        Assert.Equal("2", a.Value);
        Assert.Contains("Int32", a.Type);

        var scriptVars = await s.GetVariablesAsync("script");
        Assert.Contains(scriptVars, v => v.Name == "$zahlen" && v.Expandable);
        var zahlen = scriptVars.First(v => v.Name == "$zahlen");
        var elements = await s.ExpandAsync(zahlen.Handle);
        Assert.Equal(new[] { "1", "2", "3" }, elements.Select(e => e.Value).ToArray());

        var watch = await s.EvaluateAsync("$a * 10");
        Assert.Equal("20", watch.Value);
        var unsafeWatch = await s.EvaluateAsync("Remove-Item -Path x");
        Assert.True(unsafeWatch.Blocked);

        await s.StepOverAsync();
        Assert.True(stops.TryTake(out stop, Wait), "step did not stop");
        Assert.Equal("step", stop!.Reason);
        Assert.Equal(3, stop.Line);
        var after = await s.GetVariablesAsync("local");
        Assert.Contains(after, v => v.Name == "$summe" && v.Value == "5");

        await s.StepOutAsync();
        Assert.True(stops.TryTake(out stop, Wait), "step out did not stop");
        Assert.True(stop!.Line >= 6, "step out should return to the caller");

        await s.ContinueAsync();
        Assert.True(inputs.TryTake(out var input, Wait), "Read-Host did not ask for input");
        Assert.Equal("Gib etwas ein", input!.Prompt);
        await s.ProvideInputAsync("Test");

        var done = await s.WaitForCompletionAsync().WaitAsync(Wait);
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.Contains("Eingabe war: Test, Ergebnis 5", AllOutput(s));
    }

    [PowerShellFact]
    public async Task Conditional_and_command_breakpoints()
    {
        using var dir = new TempDir();
        var script = dir.Write("Loop.ps1", """
            for ($i = 1; $i -le 5; $i++) {
                $quadrat = $i * $i
                Write-Output $quadrat
            }
            Get-Date | Out-Null
            """);
        await using var s = NewSession();
        var stops = new BlockingCollection<StoppedInfo>();
        s.Stopped += st => stops.Add(st);
        await s.StartAsync(new RunOptions
        {
            ScriptPath = script, WorkingDirectory = dir.Path, Debug = true,
            Breakpoints = { BreakpointSpec.AtLine(2, "$i -eq 4"), BreakpointSpec.OnCommand("Get-Date") }
        });
        Assert.True(stops.TryTake(out var stop, Wait));
        Assert.Equal(2, stop!.Line);
        var i = (await s.GetVariablesAsync("script")).Single(v => v.Name == "$i");
        Assert.Equal("4", i.Value);
        await s.ContinueAsync();
        Assert.True(stops.TryTake(out stop, Wait));
        Assert.Equal(5, stop!.Line);
        Assert.Equal("command", Assert.Single(stop.Breakpoints).Kind);
        await s.ContinueAsync();
        var done = await s.WaitForCompletionAsync().WaitAsync(Wait);
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.False(stops.TryTake(out _), "conditional breakpoint must stop only once");
    }

    [PowerShellFact]
    public async Task Stop_ends_an_endless_loop()
    {
        using var dir = new TempDir();
        var script = dir.Write("Endlos.ps1", """
            $n = 0
            while ($true) { $n++; if ($n % 100000 -eq 0) { Write-Host "Runde $n" } }
            """);
        await using var s = NewSession();
        await s.StartAsync(new RunOptions { ScriptPath = script, WorkingDirectory = dir.Path });
        await Task.Delay(1500);
        Assert.Equal(SessionState.Running, s.State);
        var done = await s.StopAsync(TimeSpan.FromSeconds(10)).WaitAsync(Wait);
        Assert.NotNull(done);
        Assert.Equal(RunStatus.Stopped, done!.Status);

        // the worker is reusable after a stop
        var script2 = dir.Write("Ok.ps1", "'zweiter Lauf'");
        var done2 = await s.RunAsync(new RunOptions { ScriptPath = script2, WorkingDirectory = dir.Path }).WaitAsync(Wait);
        Assert.Equal(RunStatus.Success, done2.Status);
        Assert.Contains("zweiter Lauf", AllOutput(s));
    }

    [PowerShellFact]
    public async Task A_new_run_works_right_after_the_worker_had_to_be_killed()
    {
        using var dir = new TempDir();
        // the endless loop in "finally" ignores the stop request: the worker process is killed
        var script = dir.Write("Stur.ps1", """
            try { while ($true) { Start-Sleep -Milliseconds 50 } }
            finally { while ($true) { } }
            """);
        await using var s = NewSession();
        await s.StartAsync(new RunOptions { ScriptPath = script, WorkingDirectory = dir.Path });
        await Task.Delay(1000);
        var done = await s.StopAsync(TimeSpan.FromSeconds(2)).WaitAsync(Wait);
        Assert.Equal(RunStatus.Stopped, done!.Status);

        // immediately afterwards (before the exit of the killed process is noticed) a new run starts a new worker
        var script2 = dir.Write("Ok.ps1", "'nach dem Beenden'");
        var done2 = await s.RunAsync(new RunOptions { ScriptPath = script2, WorkingDirectory = dir.Path }).WaitAsync(Wait);
        Assert.Equal(RunStatus.Success, done2.Status);
        Assert.Contains("nach dem Beenden", AllOutput(s));
    }

    [PowerShellFact]
    public async Task Pause_stops_a_running_script()
    {
        using var dir = new TempDir();
        var script = dir.Write("Lang.ps1", """
            $n = 0
            while ($n -lt 100000000) { $n++ }
            """);
        await using var s = NewSession();
        var stops = new BlockingCollection<StoppedInfo>();
        s.Stopped += st => stops.Add(st);
        await s.StartAsync(new RunOptions { ScriptPath = script, WorkingDirectory = dir.Path, Debug = true });
        await Task.Delay(800);
        await s.PauseAsync();
        Assert.True(stops.TryTake(out var stop, Wait), "pause did not stop");
        Assert.Equal(2, stop!.Line);
        await s.StopAsync();
        Assert.Equal(RunStatus.Stopped, (await s.WaitForCompletionAsync().WaitAsync(Wait)).Status);
    }

    [PowerShellFact]
    public async Task Practice_mode_simulates_services_and_blocks_files_outside_the_practice_folder()
    {
        using var dir = new TempDir();
        var practiceRoot = Path.Combine(dir.Path, "Uebung");
        var outside = Path.Combine(dir.Path, "Draussen");
        Directory.CreateDirectory(practiceRoot);
        Directory.CreateDirectory(outside);
        var outsideFile = Path.Combine(outside, "bleibt.txt");
        File.WriteAllText(outsideFile, "x");
        var script = dir.Write("Uebung.ps1", $$"""
            Stop-Service -Name Spooler
            (Get-Service -Name Spooler).Status
            Remove-Item -Path '{{outsideFile.Replace("'", "''")}}'
            Set-Content -Path (Join-Path -Path '{{practiceRoot.Replace("'", "''")}}' -ChildPath 'neu.txt') -Value 'hallo'
            """);
        await using var s = NewSession();
        var done = await s.RunAsync(new RunOptions { ScriptPath = script, WorkingDirectory = practiceRoot, Practice = true, PracticeRoot = practiceRoot }).WaitAsync(Wait);
        var text = AllOutput(s);
        Assert.Equal(RunStatus.Success, done.Status);
        Assert.Contains("Stopped", text);
        Assert.Contains("ÜBUNGSMODUS", text);
        Assert.True(File.Exists(outsideFile), "practice mode must not delete files outside the practice folder");
        Assert.True(File.Exists(Path.Combine(practiceRoot, "neu.txt")));
    }

    [PowerShellFact]
    public async Task Pipeline_observation_counts_objects_per_stage()
    {
        await using var s = NewSession();
        var done = await s.RunAsync(new RunOptions
        {
            Mode = RunMode.Observe,
            Code = "1..10 | Where-Object { $_ % 2 -eq 0 } | ForEach-Object { $_ * 10 } | Select-Object -First 3"
        }).WaitAsync(Wait);
        Assert.Equal(RunStatus.Success, done.Status);
        var obs = s.LastObservation;
        Assert.NotNull(obs);
        // Select-Object -First 3 stops the upstream commands as soon as it has 3 objects:
        // 1..10 only produces 1..6 (the third even number is 6). The observer shows this real behaviour.
        Assert.Equal(new[] { 6, 3, 3, 3 }, obs!.Stages.Select(st => st.Count).Take(4).ToArray());
        Assert.Contains("Int32", obs.Stages[0].Types.Keys.First());
    }

    [PowerShellFact]
    public async Task Terminating_error_reports_position_and_failed_status()
    {
        using var dir = new TempDir();
        var script = dir.Write("Fehler.ps1", """
            $x = 1
            Get-Item -Path (Join-Path -Path $PSScriptRoot -ChildPath 'gibtsnicht.txt') -ErrorAction Stop
            "nicht erreicht"
            """);
        await using var s = NewSession();
        var done = await s.RunAsync(new RunOptions { ScriptPath = script, WorkingDirectory = dir.Path }).WaitAsync(Wait);
        Assert.Equal(RunStatus.Failed, done.Status);
        var err = Assert.Single(s.Errors);
        Assert.True(err.Terminating);
        Assert.Equal(2, err.Line);
        Assert.StartsWith("PathNotFound", err.FullyQualifiedErrorId);
        Assert.DoesNotContain("nicht erreicht", AllOutput(s));
    }

    [PowerShellFact]
    public async Task Worker_crash_is_detected_and_next_run_starts_a_new_worker()
    {
        using var dir = new TempDir();
        var crash = dir.Write("Crash.ps1", "[System.Environment]::Exit(7)");
        await using var s = NewSession();
        string? crashMessage = null;
        s.WorkerCrashed += m => crashMessage = m;
        var done = await s.RunAsync(new RunOptions { ScriptPath = crash, WorkingDirectory = dir.Path }).WaitAsync(Wait);
        Assert.Equal(RunStatus.Crashed, done.Status);
        Assert.NotNull(crashMessage);
        Assert.Equal(SessionState.Idle, s.State);

        var ok = dir.Write("Ok.ps1", "'wieder da'");
        var done2 = await s.RunAsync(new RunOptions { ScriptPath = ok, WorkingDirectory = dir.Path }).WaitAsync(Wait);
        Assert.Equal(RunStatus.Success, done2.Status);
        Assert.Contains("wieder da", AllOutput(s));
    }
}
