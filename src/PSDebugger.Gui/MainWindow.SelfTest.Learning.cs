using System.IO;
using System.Text;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Execution;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>
/// Self-test steps for debugger extras and learning features. Nothing is saved over a user file:
/// exercises open as unsaved copies, the quiz uses a temporary progress file, PDFs stay in memory.
/// Only the console step runs code ("$x = 41; $x + 1"), and only when a PowerShell engine is found.
/// </summary>
public partial class MainWindow
{
    private async Task RunLearningSelfTest(Func<string, Func<Task>, Task> step, Func<Action, Task> sync, DocumentTab doc)
    {
        void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        await step("extras: inline values, coverage and history marks (display only)", () => sync(() =>
        {
            var ed = doc.Editor;
            ed.SetInlineValues(new Dictionary<string, string> { ["anzahl"] = "3", ["Pfad"] = "'C:\\Temp'" }, 6);
            Check(ed.InlineValueLines.Count > 0 && ed.InlineValueLines.Values.Any(v => v.Contains("$anzahl = 3")), "no inline values shown: " + string.Join(" | ", ed.InlineValueLines.Values));
            ed.ClearInlineValues();
            Check(ed.InlineValueLines.Count == 0, "inline values were not cleared");
            ed.ShowCoverage(new Dictionary<int, int> { [3] = 1, [4] = 5, [6] = 0 });
            Check(ed.CoverageLines.Count == 3, "coverage marks missing");
            ed.ClearCoverage();
            ed.SetHistoryLine(4);
            Check(ed.HistoryLine == 4, "history line not shown");
            ed.SetHistoryLine(0);
        }));

        await step("extras: Pester test marks in the editor (nothing is run)", () => sync(() =>
        {
            var t = NewDocument("Describe 'Rechnen' {\n    It 'addiert' {\n        1 + 1 | Should -Be 2\n    }\n    It 'subtrahiert' {\n        3 - 1 | Should -Be 2\n    }\n}\n");
            t.Editor.RefreshTestMarks();
            Check(t.Editor.TestBlocks.Count(b => b.Kind == "It") == 2, $"{t.Editor.TestBlocks.Count} test block(s) found");
            _docs.Remove(t);
        }));

        await step("extras: PSScriptAnalyzer (bundled, offline)", async () =>
        {
            // the bundled modules must be there in every build (folder and single-file)
            Check(ScriptAnalyzerRunner.IsAvailable, "bundled PSScriptAnalyzer missing: " + PSDebugger.Core.DataPaths.ScriptAnalyzerModule);
            Check(Directory.Exists(PSDebugger.Core.DataPaths.PesterModule), "bundled Pester missing: " + PSDebugger.Core.DataPaths.PesterModule);
            if ((SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine)) == null)
            {
                SelfTestLog.Add("      skipped: no PowerShell engine found");
                return;
            }
            NewDocument("gci C:\\Windows | % { $_.Name }\n");
            var added = await RunScriptAnalyzerAsync(Current!, quiet: true);
            Check(added > 0, "PSScriptAnalyzer added no findings (result " + added + ")");
            SelfTestLog.Add($"      {added} finding(s) from PSScriptAnalyzer merged");
            await sync(() => _docs.Remove(Current!));
        });

        async Task<bool> WaitForConsole(string text)
        {
            // output arrives through the dispatcher; give it a moment after the run has finished
            for (int i = 0; i < 30 && !ConsoleText.Contains(text); i++) await Task.Delay(100);
            return ConsoleText.Contains(text);
        }

        await step("extras: interactive console ($x = 41; $x + 1)", async () =>
        {
            if ((SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine)) == null)
            {
                SelfTestLog.Add("      skipped: no PowerShell engine found");
                return;
            }
            await sync(ShowConsole);
            Check(await SubmitConsoleAsync("$x = 41; $x + 1", askOnWarnings: false), "console did not run the command");
            Check(await WaitForConsole("42"), "console output has no 42: " + ConsoleText.Trim());
            Check(await SubmitConsoleAsync("$x * 2", askOnWarnings: false), "second console command did not run");
            Check(await WaitForConsole("82"), "the console forgot $x: " + ConsoleText.Trim());
            Check(!await SubmitConsoleAsync("if ($x {", askOnWarnings: false), "code with a syntax error was run");
            await ResetConsoleAsync();
        });

        await RunGuiRunSelfTest(step, sync);

        await step("learning: exercise with check and hints (copy, never saved)", () => sync(() =>
        {
            var solvedBefore = Settings.SolvedExercises.ToList();
            var ex = StartExerciseForTest("Get-MyService_Fehler1.ps1");
            Check(ex != null && ReferenceEquals(Current, ex) && ex.Path == null, "exercise did not open as an unsaved copy");
            Check(!CheckExercise(), "the unchanged exercise counts as solved");
            ExerciseHintForTest();
            Check(ExercisePanelText.Contains("1"), "no hint shown");
            var entry = ExampleCatalog.Load().Files.First(f => f.File == "Get-MyService_Fehler1.ps1");
            ex!.ReplaceText(ExerciseChecker.Twin(entry)!.Code);
            Check(CheckExercise(), "the model solution was not accepted: " + ExercisePanelText);
            Settings.SolvedExercises.Clear();
            Settings.SolvedExercises.AddRange(solvedBefore);
            _docs.Remove(ex);
        }));

        await step("learning: flash cards (temporary progress file)", () => sync(() =>
        {
            var file = Path.Combine(Path.GetTempPath(), "psdbg-selftest-quiz-" + Guid.NewGuid().ToString("N")[..8] + ".json");
            try
            {
                var w = new QuizWindow(_ => { }, file) { Owner = this };
                w.Show();
                Check(w.Current != null && w.Current.Options.Count == 4, "no question");
                Check(w.Answer(w.Current!.CorrectIndex), "the right answer was not accepted");
                w.NextQuestion();
                Check(!w.Answer((w.Current!.CorrectIndex + 1) % 4), "a wrong answer was accepted");
                Check(File.Exists(file), "progress was not saved");
                w.Close();
            }
            finally { try { File.Delete(file); } catch { } }
        }));

        await step("learning: own templates window (not saved)", () => sync(() =>
        {
            var w = new TemplatesWindow("Write-Host 'Hallo'$END$") { Owner = this };
            w.Show();
            Check(w.Rows.Any(r => r.Body.Contains("Write-Host 'Hallo'")), "selection was not offered as a template");
            w.Close(); // closed without saving: templates.json is not touched
        }));

        await step("learning: analysis report as PDF (in memory)", async () =>
        {
            var bytes = await AnalysisPdfForTestAsync();
            Check(bytes != null && Encoding.ASCII.GetString(bytes, 0, 8) == "%PDF-1.4", "no PDF produced");
            SelfTestLog.Add($"      {bytes!.Length / 1024} KB PDF");
        });
        await RunRoundThreeSelfTest(step, sync);
    }

    /// <summary>
    /// Real runs through the GUI, always in practice mode (the run confirmation is answered with
    /// "practice" by the self-test): debugging with breakpoints, values in the code, step history,
    /// line coverage, Pester from the ▶ margin, stopping an endless loop in the console.
    /// The scripts only compute numbers; they touch no files or services.
    /// </summary>
    private async Task RunGuiRunSelfTest(Func<string, Func<Task>, Task> step, Func<Action, Task> sync)
    {
        void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        if ((SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine)) == null)
        {
            await step("runs: skipped (no PowerShell engine found)", () => Task.CompletedTask);
            return;
        }
        async Task<bool> Until(Func<bool> condition, int seconds = 60)
        {
            for (int i = 0; i < seconds * 10 && !condition(); i++) await Task.Delay(100);
            return condition();
        }
        string Output() => _session == null ? "" : string.Concat(_session.Output.ToList().Select(o => o.Text));

        RunChoiceForTest = input => new RunDialogResult { Mode = UiRunMode.Practice, WorkingDirectory = null, TimeLimitSeconds = 120 };
        var coverageBefore = Settings.RecordCoverage;
        try
        {
            const string loop = "$summe = 0\nforeach ($i in 1..3) {\n    $summe += $i\n}\nif ($summe -gt 100) {\n    'nie'\n}\n\"Summe: $summe\"\n";
            DocumentTab? doc = null;
            await step("runs: debug with breakpoint, values in the code, step history", async () =>
            {
                await sync(() =>
                {
                    Settings.RecordCoverage = true;
                    doc = NewDocument(loop);
                    doc.Editor.Breakpoints.Toggle(3);
                });
                await StartRunAsync(debug: true);
                Check(await Until(() => IsPaused && _history.Count == 1), $"no first stop (state {_session?.State}, output: {Output()})");
                Check(doc!.Editor.TextArea.TextView != null && _history[0].Line == 3, "first stop not on line 3: " + _history[0].Line);
                Check(doc.Editor.InlineValueLines.TryGetValue(3, out var v1) && v1.Contains("$i = 1"), "no inline value $i = 1 on line 3: " + string.Join(" | ", doc.Editor.InlineValueLines.Select(kv => kv.Key + ": " + kv.Value)));
                await _session!.ContinueAsync();
                Check(await Until(() => IsPaused && _history.Count == 2), "no second stop");
                Check(doc.Editor.InlineValueLines.TryGetValue(3, out var v2) && v2.Contains("$i = 2"), "inline value after continue: " + v2);
                Check(MoveHistory(-1), "could not go back in the history");
                Check(doc.Editor.HistoryLine == 3, "history line not shown: " + doc.Editor.HistoryLine);
                var marks = (HistoryVars.ItemsSource as IEnumerable<HistoryVarRow>)?.ToList() ?? new();
                Check(marks.Any(r => r.Name == "$i" && r.Value.Contains('1')), "history step 1 does not show $i = 1");
                Check(MoveHistory(+1), "could not go forward in the history");
                var marks2 = (HistoryVars.ItemsSource as IEnumerable<HistoryVarRow>)?.ToList() ?? new();
                Check(marks2.Any(r => r.Name == "$i" && r.Mark == "●"), "changed variable not marked: " + string.Join(", ", marks2.Select(r => r.Mark + r.Name)));
                SelfTestLog.Add($"      stopped twice on line 3, history {_history.Count} step(s), values: {v2}");
                await sync(() => doc.Editor.Breakpoints.Clear());
                await _session.ContinueAsync();
                Check(await Until(() => !IsRunActive), "run did not finish");
                Check(await Until(() => Output().Contains("Summe: 6"), 5), "output: " + Output());
            });
            await step("runs: line coverage (green = ran, red = never)", async () =>
            {
                Check(await Until(() => doc!.Editor.CoverageLines.Count > 0, 10), "no coverage reported");
                var c = doc!.Editor.CoverageLines;
                Check(c.TryGetValue(3, out var n3) && n3 == 3, "line 3 should have run 3 times: " + n3);
                Check(c.TryGetValue(6, out var n6) && n6 == 0, "line 6 should never have run: " + n6);
                Check(c.TryGetValue(8, out var n8) && n8 == 1, "line 8 should have run once: " + n8);
                SelfTestLog.Add("      " + string.Join(" ", c.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}")));
                await sync(() => _docs.Remove(doc));
            });
        }
        finally { Settings.RecordCoverage = coverageBefore; }

        try
        {
            const string tests = "Describe 'Rechnen' {\n    It 'addiert' {\n        1 + 1 | Should -Be 2\n    }\n    It 'irrt sich' {\n        2 + 2 | Should -Be 5\n    }\n}\n";
            DocumentTab? t = null;
            await step("runs: Pester from the ▶ margin (one test, then all)", async () =>
            {
                await sync(() => { t = NewDocument(tests); t.Editor.RefreshTestMarks(); });
                t!.Editor.RequestTestRun(5, debug: false); // what the ▶ menu "run this test" does
                Check(await Until(() => !IsRunActive && _lastTests != null, 120), "Pester run did not finish: " + Output());
                Check(_lastTests!.Error == null, "Pester error: " + _lastTests.Error);
                Check(_lastTests.Failed == 1 && _lastTests.Passed == 0, $"single test: {_lastTests.Passed} passed, {_lastTests.Failed} failed");
                Check(t.Editor.TestMarkResults.TryGetValue(5, out var ok5) && !ok5, "margin does not show ✖ at line 5");
                _lastTests = null;
                t.Editor.RequestTestRun(0, debug: false); // "run all"
                Check(await Until(() => !IsRunActive && _lastTests != null, 120), "Pester run (all) did not finish");
                Check(_lastTests!.Passed == 1 && _lastTests.Failed == 1, $"all tests: {_lastTests.Passed} passed, {_lastTests.Failed} failed");
                Check(TestResultCount == 2, "tests tab rows: " + TestResultCount);
                Check(t.Editor.TestMarkResults.TryGetValue(2, out var ok2) && ok2, "margin does not show ✔ at line 2");
                var failed = _testRows.First(r => r.Info.Failed);
                Check(failed.Line == 5 && failed.Message.Length > 0, $"failed row: line {failed.Line}, '{failed.Message}'");
                SelfTestLog.Add($"      1 passed, 1 failed: {failed.Message}");
                await sync(() => _docs.Remove(t));
            });
        }
        finally { RunChoiceForTest = null; }

        await step("runs: console stops an endless loop", async () =>
        {
            await sync(ShowConsole);
            var run = SubmitConsoleAsync("while ($true) { Start-Sleep -Milliseconds 50 }", askOnWarnings: false);
            Check(await Until(() => ConsoleBusy, 10), "console did not start the loop");
            await Task.Delay(800);
            await _consoleSession!.StopAsync();
            Check(await Until(() => run.IsCompleted, 20), "the endless loop was not stopped");
            Check(await SubmitConsoleAsync("'weiter'", askOnWarnings: false) && await Until(() => ConsoleText.Contains("weiter"), 5), "console unusable after stop");
        });
    }
}
