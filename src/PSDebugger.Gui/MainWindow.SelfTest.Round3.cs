using System.IO;
using PSDebugger.Core.Model;
using System.Windows.Data;
using System.Windows;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.IO;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Learning;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>
/// Self-test steps for the third round of features. Files are only written into disposable folders
/// under %TEMP% (deleted afterwards), statistics and profiles use temporary files, the user's settings
/// are not saved (SaveSettingsQuietly does nothing during the self-test). Runs happen in practice mode
/// and only compute numbers.
/// </summary>
public partial class MainWindow
{
    private async Task RunRoundThreeSelfTest(Func<string, Func<Task>, Task> step, Func<Action, Task> sync)
    {
        void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        var tmp = Path.Combine(Path.GetTempPath(), "psdbg-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        MistakeStatsFileForTest = Path.Combine(tmp, "mistake-stats.json");
        ParameterWindow.ProfilesFileForTest = Path.Combine(tmp, "param-profiles.json");
        var historyFile = Path.Combine(tmp, "Verlauf.ps1");
        try
        {
            await step("round 3: local history (file in a disposable folder)", () => sync(() =>
            {
                var before = Settings.LocalHistory;
                Settings.LocalHistory = true;
                try
                {
                    File.WriteAllText(historyFile, "'eins'\r\n", new UTF8Encoding(true));
                    OpenFile(historyFile);
                    var doc = Current!;
                    Check(doc.Path == historyFile, "file not opened");
                    doc.ReplaceText("'zwei'\r\n");
                    Check(SaveDocument(doc, null), "first save failed");
                    doc.ReplaceText("'drei'\r\n");
                    Check(SaveDocument(doc, null), "second save failed");
                    var list = LocalHistory.List(historyFile);
                    Check(list.Count == 3, "expected 3 versions (original + 2 saves), got " + list.Count);
                    Check(list[2].Label == LocalHistory.LabelOriginal && list[2].ReadText().Contains("eins"), "the original was not kept");
                    var w = OpenLocalHistory()!;
                    Check(w.Count == 3, "history window lists " + w.Count);
                    w.Select(2);
                    Check(w.RestoreSelected(), "restore failed");
                    Check(doc.Text.Contains("eins") && doc.IsDirty, "editor does not show the restored version");
                    Check(File.ReadAllText(historyFile).Contains("drei"), "restoring changed the file on disk");
                    doc.Editor.Undo();
                    Check(doc.Text.Contains("drei"), "restore is not one undo step");
                    _docs.Remove(doc);
                    SelfTestLog.Add("      3 versions, restored into the editor only, undo works");
                }
                finally
                {
                    Settings.LocalHistory = before;
                    LocalHistory.Clear(historyFile);
                }
            }));

            await step("round 3: mistake statistics (temporary file)", async () =>
            {
                var exercise = ExampleCatalog.Load().Files.First(f => f.File == "Get-MyService_Fehler1.ps1");
                var before = Settings.MistakeStatistics;
                Settings.MistakeStatistics = true;
                try
                {
                    DocumentTab? d = null;
                    await sync(() => d = NewDocument(exercise.Code)); // a normal document with the same mistakes
                    await RecordMistakesForTestAsync();
                    var stats = MistakeStatistics.Load(MistakeStatsFileForTest);
                    Check(stats.Total > 0, "nothing counted");
                    Check(exercise.ExpectedDiagnostics.Any(r => stats.Counts.ContainsKey(r)), "the known mistake was not counted: " + string.Join(",", stats.Counts.Keys));
                    await RecordMistakesForTestAsync();
                    Check(MistakeStatistics.Load(MistakeStatsFileForTest).Total == stats.Total, "counted twice on the same day");
                    await sync(() =>
                    {
                        var w = OpenMistakeStats();
                        Check(w.RowCount > 0, "statistics window is empty");
                        w.Close();
                        _docs.Remove(d!);
                    });
                    SelfTestLog.Add($"      {stats.Total} count(s): {string.Join(", ", stats.Top(3).Select(kv => kv.Key + "×" + kv.Value))}");
                }
                finally { Settings.MistakeStatistics = before; }
            });

            await step("round 3: learning path (bundled data valid)", () => sync(() =>
            {
                var problems = LearningPath.Default.Validate(KnowledgeBase.Default, ExampleCatalog.Load());
                Check(problems.Count == 0, "learning path: " + string.Join("; ", problems));
                var readBefore = Settings.ReadTopics.ToList();
                try
                {
                    var w = OpenLearningPath();
                    Check(w.LessonCount >= 10 && w.SelectedLesson != null, "no lessons");
                    var topic = w.SelectedLesson!.Topics[0];
                    w.MarkRead(topic, true);
                    Check(Settings.ReadTopics.Contains(topic), "topic not marked as read");
                    w.MarkRead(topic, false);
                    Check(!Settings.ReadTopics.Contains(topic), "topic not unmarked");
                    w.Close();
                    SelfTestLog.Add($"      {w.LessonCount} lessons, next: {w.SelectedLesson!.Id}");
                }
                finally { Settings.ReadTopics.Clear(); Settings.ReadTopics.AddRange(readBefore); }
            }));

            await step("round 3: cheat sheet PDF (in memory)", () => sync(() =>
            {
                foreach (var lang in new[] { AppLanguage.German, AppLanguage.English })
                {
                    var pdf = CheatSheet.Build(lang);
                    var bytes = pdf.ToBytes();
                    Check(Encoding.ASCII.GetString(bytes, 0, 8) == "%PDF-1.4" && pdf.PageCount >= 2, "cheat sheet PDF " + lang);
                }
            }));

            await step("round 3: presentation mode and key overlay", () => sync(() =>
            {
                var before = Settings.PresentationMode;
                try
                {
                    SetPresentationMode(true);
                    Check(Math.Abs(PresentationScaleNow - PresentationScale) < 0.001, "not scaled: " + PresentationScaleNow);
                    ShowKeyOverlay(new Shortcut(Key.F9, ModifierKeys.None));
                    Check(LastKeyOverlay != null && LastKeyOverlay.StartsWith("F9", StringComparison.Ordinal) && LastKeyOverlay.Length > 4, "overlay: " + LastKeyOverlay);
                    SelfTestLog.Add("      overlay: " + LastKeyOverlay);
                    SetPresentationMode(false);
                    Check(Math.Abs(PresentationScaleNow - 1) < 0.001, "scale not reset");
                }
                finally { SetPresentationMode(before); }
            }));

            await step("round 3: parameter profiles (temporary file)", () => sync(() =>
            {
                var script = Path.Combine(tmp, "Profile.ps1");
                var w = ParameterWindow.CreateForTest(new List<ScriptParameterInfo>
                {
                    new() { Name = "Pfad", TypeName = "String", Mandatory = true },
                    new() { Name = "Rekursiv", IsSwitch = true },
                    new() { Name = "Passwort", TypeName = "SecureString" },
                }, script);
                w.Show();
                w.SetValueForTest("Pfad", "C:\\Temp");
                w.SetValueForTest("Rekursiv", "true");
                w.SetValueForTest("Passwort", "geheim");
                Check(w.SaveProfile("Test"), "profile not saved");
                w.SetValueForTest("Pfad", "D:\\");
                w.SetValueForTest("Rekursiv", "false");
                Check(w.ApplyProfile("Test"), "profile not applied");
                Check(w.ValueForTest("Pfad") == "C:\\Temp" && w.ValueForTest("Rekursiv") == "true", "values not restored");
                Check(w.ValueForTest("Passwort") == "", "the secret value was stored in the profile");
                Check(!File.ReadAllText(ParameterWindow.ProfilesFileForTest!).Contains("geheim"), "secret written to the profile file");
                Check(w.ProfileNames.SequenceEqual(new[] { "Test" }), "profile list: " + string.Join(",", w.ProfileNames));
                w.Close();
            }));

            await step("round 3: new module (disposable folder)", () => sync(() =>
            {
                var projectBefore = Settings.ProjectFolder;
                try
                {
                    var dir = CreateModule(tmp, "SelbsttestModul", "Selbsttest", "Modul aus dem Selbsttest");
                    Check(dir != null && File.Exists(Path.Combine(dir, "SelbsttestModul.psd1")), "module not created");
                    Check(Current?.Path?.EndsWith("Get-Greeting.ps1", StringComparison.OrdinalIgnoreCase) == true, "example function not opened");
                    Check(CreateModule(tmp, "SelbsttestModul", null, null) == null, "an existing folder was not refused");
                    _docs.Remove(Current!);
                }
                finally
                {
                    if (projectBefore != null && Directory.Exists(projectBefore)) LoadProject(projectBefore, save: false);
                    else OnCloseFolder(this, new System.Windows.RoutedEventArgs());
                }
            }));

            await step("analysis panel: summary, groups, fix all", async () =>
            {
                DocumentTab? doc = null;
                await sync(() => doc = NewDocument(string.Join("\n", new[]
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
                }) + "\n"));
                await AnalyzeAsync(doc!, quiet: false);
                await sync(() =>
                {
                    var groups = CollectionViewSource.GetDefaultView(_diagItems).Groups;
                    Check(groups != null && groups.Count >= 2, "findings are not grouped");
                    Check(FixAllButton.Visibility == Visibility.Visible, "no 'fix all' button");
                    Check(!string.IsNullOrEmpty(AnalysisSummary.Text), "no summary");
                    Check(_diagItems.All(i => i.ShortFix.Length > 0), "an entry has no short solution");
                    DiagnosticList.SelectedIndex = 0;
                    SelfTestLog.Add("      " + AnalysisSummary.Text + " · " + AnalysisSummaryDetail.Text);
                    foreach (CollectionViewGroup g in groups!) SelfTestLog.Add($"      [{g.Name}] {g.ItemCount}");
                    SelfTestLog.Add("      first: " + _diagItems[0].LineText + " " + _diagItems[0].Title + " → " + _diagItems[0].ShortFix);
                    SelfTestScreenshot(RightTabs, "analysis-panel");
                    SelfTestScreenshot((FrameworkElement)Content, "main-window");
                });
                await sync(() => OnFixAllFindings(this, new RoutedEventArgs()));
                await Task.Delay(300);
                var after = await AnalyzeAsync(doc!, quiet: true);
                Check(after != null && !after.Diagnostics.Any(d => d.Severity is Severity.Error or Severity.Warning),
                    "after 'fix all': " + string.Join("; ", after?.Diagnostics.Where(d => d.Severity is Severity.Error or Severity.Warning).Select(d => d.Line + " " + d.RuleId) ?? Array.Empty<string>()));
                await sync(() =>
                {
                    Check(FixAllButton.Visibility == Visibility.Collapsed, "'fix all' still visible");
                    SelfTestLog.Add("      after fix all: " + AnalysisSummary.Text);
                    doc!.Editor.Undo();
                    Check(doc.Text.Contains("-Recurce"), "'fix all' is not one undo step");
                    _docs.Remove(doc);
                });
            });

            await RunExamSelfTest(step, sync);
            await RunRoundThreeRunSelfTest(step, sync);
        }
        finally
        {
            MistakeStatsFileForTest = null;
            ParameterWindow.ProfilesFileForTest = null;
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }

    /// <summary>Logpoints, restart to cursor and Out-GridView through real runs (practice mode, numbers only).</summary>
    private async Task RunRoundThreeRunSelfTest(Func<string, Func<Task>, Task> step, Func<Action, Task> sync)
    {
        void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        if ((SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine)) == null)
        {
            await step("round 3 runs: skipped (no PowerShell engine found)", () => Task.CompletedTask);
            return;
        }
        async Task<bool> Until(Func<bool> condition, int seconds = 60)
        {
            for (int i = 0; i < seconds * 10 && !condition(); i++) await Task.Delay(100);
            return condition();
        }
        string Output() => _session == null ? "" : string.Concat(_session.Output.ToList().Select(o => o.Text));

        int asked = 0;
        RunChoiceForTest = input => { asked++; return new RunDialogResult { Mode = UiRunMode.Practice, WorkingDirectory = null, TimeLimitSeconds = 120 }; };
        try
        {
            DocumentTab? doc = null;
            await step("round 3 runs: logpoint writes and does not stop", async () =>
            {
                await sync(() =>
                {
                    doc = NewDocument("foreach ($i in 1..3) {\n    $null = $i\n}\n'fertig'\n");
                    var bp = doc.Editor.Breakpoints.Toggle(2);
                    doc.Editor.Breakpoints.SetLogMessage(bp, "Runde $i");
                });
                await StartRunAsync(debug: true);
                Check(await Until(() => !IsRunActive || IsPaused), "run did not finish");
                Check(!IsPaused, "the logpoint stopped the script");
                Check(await Until(() => Output().Contains("fertig"), 10), "output: " + Output());
                var o = Output();
                Check(o.Contains("Runde 1") && o.Contains("Runde 3"), "logpoint messages missing: " + o);
                SelfTestLog.Add("      " + string.Join(" | ", o.Split('\n').Where(l => l.Contains("Runde")).Select(l => l.Trim())));
            });

            await step("round 3 runs: the run confirmation is asked only the first time", async () =>
            {
                Check(asked == 1, $"confirmation asked {asked} time(s) for the first run");
                await StartRunAsync(debug: false);
                Check(await Until(() => !IsRunActive), "second run did not finish");
                Check(asked == 1 && !LastRunWasConfirmed, $"asked again for the same script ({asked})");
                await sync(() => doc!.RunConfirmation.Forget());
                await StartRunAsync(debug: false);
                Check(await Until(() => !IsRunActive), "third run did not finish");
                Check(asked == 2 && LastRunWasConfirmed, $"not asked after Forget ({asked})");
                SelfTestLog.Add($"      asked {asked} time(s) for 3 runs (1 reused)");
            });

            await step("round 3 runs: restart to cursor stops at the caret line", async () =>
            {
                await sync(() => doc!.Editor.Breakpoints.Clear());
                await RestartAsync(2);
                Check(await Until(() => IsPaused), "restart did not stop: " + Output());
                Check(_history.Count > 0 && _history[^1].Line == 2, "stopped on line " + (_history.Count > 0 ? _history[^1].Line : 0));
                await _session!.ContinueAsync();
                Check(await Until(() => !IsRunActive), "run did not finish after continue");
                await sync(() => _docs.Remove(doc!));
            });

            await step("big output: 30000 lines do not freeze the window", async () =>
            {
                await sync(() => doc = NewDocument("foreach ($n in 1..30000) { Write-Host \"Zeile $n\" }\n'fertig'\n"));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long worstTick = 0;
                bool done = false;
                var probe = Task.Run(async () =>
                {
                    // measure how long the UI thread needs to answer while the output arrives
                    while (!done && sw.Elapsed < TimeSpan.FromSeconds(150))
                    {
                        var t = System.Diagnostics.Stopwatch.StartNew();
                        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Input);
                        worstTick = Math.Max(worstTick, t.ElapsedMilliseconds);
                        await Task.Delay(50);
                    }
                });
                await StartRunAsync(debug: false);
                bool finished = await Until(() => !IsRunActive, 120);
                done = true;
                await probe;
                Check(finished, "run did not finish");
                int shown = 0, count = 0;
                await sync(() => { FlushPendingOutput(); shown = _output.Count; count = _outputLineCount; });
                Check(count > MaxOutputLines - 10 && count <= MaxOutputLines, $"shown lines {count} (expected about {MaxOutputLines})");
                Check(shown <= MaxOutputLines, "list longer than the limit: " + shown);
                Check(worstTick < 3000, $"window blocked for {worstTick} ms");
                SelfTestLog.Add($"      {sw.ElapsedMilliseconds} ms · {count} lines shown · longest UI block {worstTick} ms");
                await sync(() => _docs.Remove(doc!));
            });
        }
        finally { RunChoiceForTest = null; }

        await step("round 3 runs: Out-GridView in the console opens a table", async () =>
        {
            await sync(ShowConsole);
            LastGridWindow = null;
            Check(await SubmitConsoleAsync("1..5 | ForEach-Object { [pscustomobject]@{ Zahl = $_; Doppelt = $_ * 2 } } | Out-GridView -Title 'Selbsttest'", askOnWarnings: false), "console did not run Out-GridView");
            Check(await Until(() => LastGridWindow != null, 20), "no table window");
            await sync(() =>
            {
                var g = LastGridWindow!;
                Check(g.RowCount == 5 && g.ColumnCount == 2, $"table {g.RowCount}×{g.ColumnCount}");
                g.SetFilter("4");
                Check(g.RowCount == 2, "filter '4' shows " + g.RowCount + " row(s)");
                SelfTestLog.Add("      5 rows × 2 columns, filter '4' → 2 rows");
            });
        });
        await step("round 3 runs: Out-GridView -PassThru passes only the chosen rows on", async () =>
        {
            // the dialog itself: select rows 1 and 3, OK gives their indexes, Cancel gives nothing
            await sync(() =>
            {
                var info = new GridInfo { Title = "Auswahl", Columns = { "Zahl" }, Rows = { new() { "1" }, new() { "2" }, new() { "3" } }, Total = 3 };
                var w = new GridWindow(info, "Multiple");
                w.SelectRows(0, 2);
                w.Finish(true);
                Check(w.SelectedRows != null && w.SelectedRows.SequenceEqual(new[] { 0, 2 }), "dialog selection: " + (w.SelectedRows == null ? "null" : string.Join(",", w.SelectedRows)));
                var c = new GridWindow(info, "Multiple");
                c.SelectRows(1);
                c.Finish(false);
                Check(c.SelectedRows == null, "Cancel still returned rows");
            });
            // a real run: the script only gets rows 2 and 4
            GridInfo? seen = null;
            GridSelectionForTest = g => { seen = g; return new List<int> { 1, 3 }; };
            try
            {
                await sync(ShowConsole);
                Check(await SubmitConsoleAsync("1..5 | ForEach-Object { [pscustomobject]@{ Zahl = $_ } } | Out-GridView -PassThru -Title 'Auswahl' | ForEach-Object { 'gewaehlt ' + $_.Zahl }", askOnWarnings: false),
                    "console did not run Out-GridView -PassThru");
                Check(await Until(() => ConsoleText.Contains("gewaehlt 4"), 20), "chosen rows did not arrive");
                await sync(() =>
                {
                    var text = ConsoleText;
                    Check(text.Contains("gewaehlt 2") && !text.Contains("gewaehlt 1") && !text.Contains("gewaehlt 3") && !text.Contains("gewaehlt 5"), "wrong rows passed on");
                    Check(seen != null && seen.Rows.Count == 5, "selection table: " + (seen?.Rows.Count.ToString() ?? "none"));
                });
                SelfTestLog.Add("      5 rows offered, rows 2 and 4 chosen → only these passed on; Cancel passes nothing");
            }
            finally { GridSelectionForTest = null; }
        });
    }
}
