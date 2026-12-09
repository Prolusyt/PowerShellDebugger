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
    }
}
