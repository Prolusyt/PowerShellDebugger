using System.IO;
using System.Windows;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.IO;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>
/// Self-test steps for the test helpers (submission check, how-do-I search, test-data folder,
/// autosave and recovery). Files are written only into a disposable folder under %TEMP%; backups
/// go to the self-test's own autosave folder. Nothing is run.
/// </summary>
public partial class MainWindow
{
    private async Task RunExamSelfTest(Func<string, Func<Task>, Task> step, Func<Action, Task> sync)
    {
        void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
        var tmp = Path.Combine(Path.GetTempPath(), "psdbg-selftest-exam-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            await step("exam: submission check with fixes (file in a disposable folder)", async () =>
            {
                var file = Path.Combine(tmp, "Abgabe.ps1");
                ScriptFile.Save(file, "param($Pfad)\r\ngci -Path $Pfad | ? { $_.Length -gt 1MB }\r\nWrite-Output 'Größe geprüft'\r\n", ScriptEncoding.Utf8);
                SubmissionCheckWindow? w = null;
                DocumentTab? doc = null;
                await sync(() =>
                {
                    OpenFile(file);
                    doc = Current;
                    Check(doc != null && doc.Path == file && doc.Encoding == ScriptEncoding.Utf8, "file not opened as UTF-8 without BOM");
                    w = OpenSubmissionCheck();
                    Check(w != null, "window not opened");
                    foreach (var i in w!.Items) SelfTestLog.Add($"      {i.Status,-7} {i.Id,-10} {i.Detail}");
                    Check(w.Find("header")?.Status == SubmissionStatus.Failed, "missing header not reported");
                    Check(w.Find("shortforms")?.Status == SubmissionStatus.Warning, "short forms not reported");
                    Check(w.Find("params")?.Status == SubmissionStatus.Warning, "untyped parameter not reported");
                    Check(w.Find("encoding")?.Status == SubmissionStatus.Failed, "umlauts without BOM not reported");
                    Check(w.Find("tested")?.Status == SubmissionStatus.Warning, "'not tested' not reported");
                });
                await Task.Delay(300);
                await sync(() => SelfTestScreenshot((FrameworkElement)w!.Content, "submission-check"));
                await sync(() =>
                {
                    w!.Execute(w.Find("shortforms")!);
                    Check(w.Find("shortforms")?.Status == SubmissionStatus.Ok, "short forms still there: " + doc!.Text);
                    Check(doc!.Text.Contains("Get-ChildItem -Path $Pfad | Where-Object", StringComparison.Ordinal), "not written out: " + doc.Text);
                    w.Execute(w.Find("header")!);
                    Check(doc.Text.StartsWith("<#", StringComparison.Ordinal) && doc.Text.Contains(".SYNOPSIS", StringComparison.Ordinal), "header not inserted");
                    Check(w.Find("header")?.Status == SubmissionStatus.Warning, "placeholders of the header not reported");
                    w.Execute(w.Find("encoding")!);
                    var bytes = File.ReadAllBytes(file);
                    Check(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "file not saved with BOM");
                    Check(w.Find("encoding")?.Status == SubmissionStatus.Ok && w.Find("saved")?.Status == SubmissionStatus.Ok, "encoding/saved still reported");
                    var (ok, total) = SubmissionCheck.Score(w.Items);
                    SelfTestLog.Add($"      after fixes: {ok}/{total} ok");
                    doc.Editor.Undo(); // the header was one undo step
                    Check(!doc.Text.StartsWith("<#", StringComparison.Ordinal), "header is not one undo step");
                    w.Close();
                    _docs.Remove(doc);
                });
            });

            await step("exam: how-do-I search inserts a snippet (one undo step)", async () =>
            {
                HowToWindow? w = null;
                DocumentTab? doc = null;
                await sync(() =>
                {
                    doc = NewDocument("");
                    w = OpenHowTo("Dateien größer als 1 MB");
                    Check(w.ResultCount > 0, "no results");
                    Check(w.SelectedRecipe?.Id == "files-larger-than", "best match: " + w.SelectedRecipe?.Id);
                    w.Search("csv einlesen");
                    SelfTestLog.Add($"      'csv einlesen': {w.ResultCount} results, first {w.SelectedRecipe?.Id}");
                    Check(w.SelectedRecipe?.Id == "csv-import-filter", "csv: " + w.SelectedRecipe?.Id);
                    w.Search("Dateien größer als 1 MB");
                });
                await Task.Delay(300);
                await sync(() => SelfTestScreenshot((FrameworkElement)w!.Content, "howto"));
                await sync(() =>
                {
                    DocTabs.SelectedItem = doc;
                    Check(w!.InsertSelected(), "insert failed");
                    Check(doc!.Text.Contains("$_.Length -gt 1MB", StringComparison.Ordinal), "snippet not inserted: " + doc.Text);
                    doc.Editor.Undo();
                    Check(doc.Text.Length == 0, "insert is not one undo step");
                    w.Close();
                    _docs.Remove(doc);
                });
            });

            await step("exam: test-data folder (create, refill, delete; disposable parent)", async () =>
            {
                var parent = Path.Combine(tmp, "Testdaten");
                TestDataWindow? w = null;
                await sync(() =>
                {
                    w = OpenTestData(parent);
                    Check(w.Folder != null && Directory.Exists(w.Folder), "folder not created");
                    var csv = Path.Combine(w.Folder!, "Daten", "Benutzer.csv");
                    Check(File.Exists(csv), "sample files missing");
                    File.Delete(csv);
                    Check(w.Refill() && File.Exists(csv), "refill did not restore the files");
                    Check(TestDataWindow.VariableLine("C:\\A'B").StartsWith("$Ordner = 'C:\\A''B'", StringComparison.Ordinal), "quote not escaped");
                });
                await Task.Delay(300);
                await sync(() => SelfTestScreenshot((FrameworkElement)w!.Content, "testdata"));
                await sync(() =>
                {
                    var folder = w!.Folder!;
                    Check(w.DeleteFolder() && !Directory.Exists(folder), "folder not deleted");
                    w.Close();
                });
            });

            await step("exam: autosave backs up unsaved text and restores it after a crash", async () =>
            {
                await sync(() =>
                {
                    Check(_autoSave != null, "autosave store not started");
                    var before = Settings.AutoSave;
                    Settings.AutoSave = true;
                    var doc = NewDocument("'gesichert'");
                    doc.Editor.Document.Insert(0, "# geaendert\n");
                    Check(doc.IsDirty, "document not dirty");
                    Check(AutoSaveNow() >= 1, "nothing backed up");
                    Check(File.Exists(Path.Combine(_autoSave!.SessionDirectory, doc.AutoSaveId + ".txt")), "backup file missing");
                    Check(AutoSaveNow() == 0, "unchanged text written again");
                    _docs.Remove(doc);
                    AutoSaveNow();
                    Check(!File.Exists(Path.Combine(_autoSave.SessionDirectory, doc.AutoSaveId + ".txt")), "backup of a closed tab kept");

                    // a session that crashed (its lock is released, its backups remain)
                    var crashed = AutoSaveStore.Start(_autoSave.Root);
                    crashed.Save("crash1", "Write-Output 'aus dem Absturz'", "Absturz.ps1", Path.Combine(tmp, "gibtsnicht.ps1"));
                    crashed.Abandon();
                    var found = AutoSaveStore.FindAbandoned(_autoSave.Root, _autoSave.SessionDirectory);
                    Check(found.Count == 1 && found[0].Documents.Count == 1, "crashed session not found: " + found.Count);
                    int count = _docs.Count;
                    Check(RestoreSessions(found) == 1 && _docs.Count == count + 1, "not restored");
                    var restored = _docs[^1];
                    Check(restored.Text == "Write-Output 'aus dem Absturz'" && restored.IsDirty, "restored text wrong or not marked unsaved");
                    Check(AutoSaveStore.FindAbandoned(_autoSave.Root, _autoSave.SessionDirectory).Count == 0, "old backup folder not removed");
                    _docs.Remove(restored);
                    AutoSaveNow();
                    Settings.AutoSave = before;
                });
            });
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
    }
}
