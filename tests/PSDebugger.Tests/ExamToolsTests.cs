using PSDebugger.Core;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.IO;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Learning;
using PSDebugger.Core.Model;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

/// <summary>Tools for writing a test offline: submission check, autosave, test-data folder, "how do I" search.</summary>
[Collection("Localization")]
public class ExamToolsTests
{
    private readonly ITestOutputHelper _out;
    public ExamToolsTests(ITestOutputHelper output) => _out = output;

    private static string NewTempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "psd-examtests-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d);
        return d;
    }

    // ---------------- submission check ----------------

    private const string GoodScript =
        "<#\n.SYNOPSIS\n    Aufgabe: Große Dateien auflisten\n.NOTES\n    Name: Anna Berger\n    Datum: 10.12.2026\n#>\n" +
        "param(\n    [Parameter(Mandatory = $true)]\n    [string]$Pfad,\n    [int]$MinMB = 1\n)\n" +
        "Get-ChildItem -Path $Pfad -File -Recurse |\n    Where-Object { $_.Length -gt ($MinMB * 1MB) } |\n    Select-Object -Property Name, Length\n";

    private IReadOnlyList<SubmissionItem> Check(string text, ScriptEncoding? enc = ScriptEncoding.Utf8Bom, string? path = "C:\\Abgabe\\test.ps1", bool dirty = false, bool? ran = true)
    {
        var items = SubmissionCheck.Run(new SubmissionInput { Text = text, FilePath = path, Encoding = enc, IsDirty = dirty, RanSinceLastChange = ran });
        foreach (var i in items) _out.WriteLine($"{i.Status,-8} {i.Id,-10} {i.Detail}");
        return items;
    }

    [Fact]
    public void Good_script_passes_every_check()
    {
        var items = Check(GoodScript);
        Assert.All(items, i => Assert.Equal(SubmissionStatus.Ok, i.Status));
        Assert.Equal(10, items.Count);
    }

    [Fact]
    public void Missing_header_short_forms_untyped_params_and_user_path_are_reported()
    {
        var code = "param($Pfad)\ngci C:\\Users\\anna\\Desktop | ? { $_.Length -gt 1MB }\n";
        var items = Check(code);
        Assert.Equal(SubmissionStatus.Failed, items.Single(i => i.Id == "header").Status);
        Assert.Equal(SubmissionActions.InsertHeader, items.Single(i => i.Id == "header").Action);
        var sf = items.Single(i => i.Id == "shortforms");
        Assert.Equal(SubmissionStatus.Warning, sf.Status);
        Assert.Equal(SubmissionActions.ExpandShortForms, sf.Action);
        Assert.Equal(SubmissionStatus.Warning, items.Single(i => i.Id == "params").Status);
        var paths = items.Single(i => i.Id == "paths");
        Assert.Equal(SubmissionStatus.Warning, paths.Status);
        Assert.Equal(2, paths.Line);
    }

    [Fact]
    public void Syntax_error_fails()
    {
        var items = Check("if ($x -gt 1 {\n  'a'\n}\n");
        Assert.Equal(SubmissionStatus.Failed, items.Single(i => i.Id == "syntax").Status);
    }

    [Fact]
    public void PowerShell7_only_syntax_fails_the_51_check()
    {
        var items = Check(GoodScript + "$x = $null ?? 'standard'\n$y = $true ? 1 : 2\n");
        Assert.Equal(SubmissionStatus.Failed, items.Single(i => i.Id == "ps51").Status);
    }

    [Fact]
    public void Umlauts_without_bom_fail_and_ascii_passes()
    {
        var umlaut = GoodScript + "Write-Output 'Größe'\n";
        Assert.Equal(SubmissionStatus.Failed, Check(umlaut, ScriptEncoding.Utf8).Single(i => i.Id == "encoding").Status);
        Assert.Equal(SubmissionActions.SaveWithBom, Check(umlaut, ScriptEncoding.Ansi).Single(i => i.Id == "encoding").Action);
        Assert.Equal(SubmissionStatus.Ok, Check(umlaut, ScriptEncoding.Utf8Bom).Single(i => i.Id == "encoding").Status);
        var ascii = GoodScript.Replace("Große", "Grosse");
        Assert.Equal(SubmissionStatus.Ok, Check(ascii, ScriptEncoding.Utf8).Single(i => i.Id == "encoding").Status);
    }

    [Fact]
    public void Unsaved_dirty_and_untested_are_reported()
    {
        Assert.Equal(SubmissionStatus.Failed, Check(GoodScript, path: null).Single(i => i.Id == "saved").Status);
        Assert.Equal(SubmissionStatus.Warning, Check(GoodScript, dirty: true).Single(i => i.Id == "saved").Status);
        Assert.Equal(SubmissionStatus.Warning, Check(GoodScript, ran: false).Single(i => i.Id == "tested").Status);
        Assert.DoesNotContain(Check(GoodScript, ran: null), i => i.Id == "tested");
    }

    [Fact]
    public void Inserted_header_makes_the_header_check_pass_after_filling_the_placeholders()
    {
        var code = "#Requires -Version 5.1\nWrite-Output 'Hallo'\n";
        var withHeader = SubmissionCheck.InsertHeader(code, new DateTime(2026, 12, 10), "\n");
        _out.WriteLine(withHeader);
        Assert.StartsWith("#Requires -Version 5.1\n<#", withHeader);
        Assert.EndsWith("#>\nWrite-Output 'Hallo'\n", withHeader);
        // the template has placeholders: still a warning
        var header = Check(withHeader).Single(i => i.Id == "header");
        Assert.Equal(SubmissionStatus.Warning, header.Status);
        var filled = System.Text.RegularExpressions.Regex.Replace(withHeader, "<[^<>\\n#]{2,40}>", "Anna");
        Assert.Equal(SubmissionStatus.Ok, Check(filled).Single(i => i.Id == "header").Status);
        System.Management.Automation.Language.Parser.ParseInput(filled, out _, out var errors);
        Assert.Empty(errors);
    }

    // ---------------- autosave ----------------

    [Fact]
    public void Autosave_keeps_texts_of_a_crashed_session_and_removes_a_clean_one()
    {
        var root = NewTempDir();
        try
        {
            using (var clean = AutoSaveStore.Start(root))
            {
                Assert.True(clean.Save("a", "Write-Output 1", "a.ps1", null));
                Assert.False(clean.Save("a", "Write-Output 1", "a.ps1", null)); // unchanged: nothing written
                // a running session is never offered for recovery
                Assert.Empty(AutoSaveStore.FindAbandoned(root));
            }
            Assert.Empty(Directory.GetDirectories(root));

            var crashed = AutoSaveStore.Start(root);
            crashed.Save("doc1", "Write-Output 'ungespeichert'", "Skript.ps1", "C:\\Abgabe\\Skript.ps1");
            crashed.Save("doc2", "weg", "Neu 2", null);
            crashed.Remove("doc2");
            crashed.Abandon();

            var running = AutoSaveStore.Start(root);
            var found = AutoSaveStore.FindAbandoned(root, running.SessionDirectory);
            var session = Assert.Single(found);
            var doc = Assert.Single(session.Documents);
            Assert.Equal("Write-Output 'ungespeichert'", doc.Text);
            Assert.Equal("Skript.ps1", doc.Title);
            Assert.Equal("C:\\Abgabe\\Skript.ps1", doc.OriginalPath);

            AutoSaveStore.Discard(session, root);
            Assert.Empty(AutoSaveStore.FindAbandoned(root, running.SessionDirectory));
            running.Dispose();
            Assert.Empty(Directory.GetDirectories(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Autosave_discard_refuses_folders_outside_its_root()
    {
        var root = NewTempDir();
        var other = NewTempDir();
        try
        {
            var fake = new RecoveredSession(other, DateTime.Now, Array.Empty<RecoveredDocument>());
            AutoSaveStore.Discard(fake, root);
            Assert.True(Directory.Exists(other));
        }
        finally { Directory.Delete(root, true); Directory.Delete(other, true); }
    }

    // ---------------- test-data folder ----------------

    [Fact]
    public void Test_data_folder_is_created_reset_and_deleted_only_inside_its_parent()
    {
        var parent = NewTempDir();
        try
        {
            var folder = TestDataFolder.Create(parent);
            Assert.True(TestDataFolder.IsTestDataFolder(folder, parent));
            Assert.True(File.Exists(Path.Combine(folder, "Daten", "Benutzer.csv")));
            Assert.True(File.Exists(Path.Combine(folder, "Dokumente", "Übersicht März.txt")));
            Assert.True(new FileInfo(Path.Combine(folder, "Videos", "Schulfest.mp4")).Length > 10 * 1024 * 1024);
            Assert.True(Directory.Exists(Path.Combine(folder, "Leer")));
            Assert.Equal(20, Directory.GetFiles(Path.Combine(folder, "Nummeriert")).Length);
            var summary = TestDataFolder.Describe(folder);
            _out.WriteLine($"{summary.Files} files, {summary.Folders} folders, {summary.Bytes} bytes");
            foreach (var l in summary.Lines) _out.WriteLine(l);
            Assert.True(summary.Files > 50);

            // a script "destroyed" some files: recreate puts them back
            File.Delete(Path.Combine(folder, "Daten", "Benutzer.csv"));
            File.WriteAllText(Path.Combine(folder, "fremd.txt"), "x");
            Assert.True(TestDataFolder.Recreate(folder, parent));
            Assert.True(File.Exists(Path.Combine(folder, "Daten", "Benutzer.csv")));
            Assert.False(File.Exists(Path.Combine(folder, "fremd.txt")));

            // never deletes something else
            var foreign = Path.Combine(parent, "Wichtig");
            Directory.CreateDirectory(foreign);
            Assert.False(TestDataFolder.Delete(foreign, parent));
            Assert.False(TestDataFolder.Delete(parent, parent));
            Assert.False(TestDataFolder.Recreate(foreign, parent));
            Assert.True(Directory.Exists(foreign));

            Assert.True(TestDataFolder.Delete(folder, parent)); // read-only file inside is no obstacle
            Assert.False(Directory.Exists(folder));
        }
        finally { Directory.Delete(parent, true); }
    }

    // ---------------- how-do-I search ----------------

    [Fact]
    public void Howto_recipes_load_and_have_unique_ids_and_valid_topics()
    {
        var index = HowToIndex.Load(includeReference: false);
        Assert.Empty(index.LoadErrors);
        Assert.True(index.Recipes.Count >= 50, index.Recipes.Count.ToString());
        Assert.Equal(index.Recipes.Count, index.Recipes.Select(r => r.Id).Distinct().Count());
        foreach (var r in index.Recipes)
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Title.De), r.Id);
            Assert.False(string.IsNullOrWhiteSpace(r.Title.En), r.Id);
            Assert.False(string.IsNullOrWhiteSpace(r.Explanation.En), r.Id);
            if (r.Topic != null) Assert.True(KnowledgeBase.Default.Topics.ContainsKey(r.Topic), r.Id + ": unknown topic " + r.Topic);
        }
    }

    [Fact]
    public void Howto_snippets_have_no_errors_or_warnings()
    {
        var problems = new List<string>();
        foreach (var r in HowToIndex.Load(includeReference: false).Recipes)
        {
            foreach (var target in new[] { TargetVersions.PS51, TargetVersions.Both })
            {
                var res = Analyzer.Default.Analyze(r.Code, options: new AnalysisOptions { SchoolMode = true, Targets = target, CheckFileSystem = false });
                foreach (var d in res.Diagnostics.Where(d => d.Severity <= Severity.Warning))
                    problems.Add($"{r.Id} [{target}] {d.Line}: {d.RuleId} {d.Title}");
                if (res.ParseErrorCount > 0) problems.Add($"{r.Id}: parse error");
            }
        }
        foreach (var p in problems.Distinct()) _out.WriteLine(p);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("Dateien größer als 1 MB", "files-larger-than")]
    [InlineData("files bigger than 1MB", "files-larger-than")]
    [InlineData("csv einlesen", "csv-import-filter")]
    [InlineData("alte Dateien löschen", "files-older-than")]
    [InlineData("tmp dateien löschen", "delete-tmp-files")]
    [InlineData("doppelte Dateien", "duplicate-files")]
    [InlineData("Zahl abfragen", "ask-number")]
    [InlineData("Fehler abfangen", "try-catch")]
    [InlineData("freier Speicherplatz", "disk-space")]
    [InlineData("Fotos nach Jahr sortieren", "move-files-by-year")]
    [InlineData("Desktop Pfad", "user-folders")]
    [InlineData("leere Ordner", "empty-folders")]
    [InlineData("json speichern", "json-write")]
    [InlineData("Ordner erstellen", "create-folder")]
    [InlineData("zufällige Datei auswählen", "random-pick")]
    [InlineData("hex in binär umrechnen", "number-systems")]
    [InlineData("Schaltjahr", "leap-year")]
    [InlineData("Wochentag", "weekday")]
    [InlineData("Out-GridView auswählen löschen", "gridview-select")]
    [InlineData("CPU Auslastung", "cpu-load")]
    [InlineData("Balken mit Farbe", "text-bar")]
    [InlineData("leap year", "leap-year")]
    [InlineData("hex to binary", "number-systems")]
    [InlineData("random file", "random-pick")]
    [InlineData("weekday", "weekday")]
    public void Howto_search_finds_the_matching_recipe_among_the_first_three(string query, string expectedId)
    {
        var hits = HowToIndex.Default.Search(query, 10);
        foreach (var h in hits.Take(5)) _out.WriteLine($"{h.Score,6:0.0} {h.Recipe.Id} {h.Recipe.Title.De}");
        Assert.Contains(hits.Take(3), h => h.Recipe.Id == expectedId);
    }

    [Fact]
    public void Howto_normalization_folds_umlauts_plurals_and_synonyms()
    {
        Assert.Equal(HowToIndex.Terms("Dateien"), HowToIndex.Terms("Datei"));
        Assert.Equal(HowToIndex.Terms("files"), HowToIndex.Terms("Datei"));
        Assert.Equal(HowToIndex.Terms("größer"), HowToIndex.Terms("groesser"));
        Assert.Equal(HowToIndex.Terms("Verzeichnis"), HowToIndex.Terms("Ordner"));
        Assert.Empty(HowToIndex.Terms("wie mache ich das"));
    }

    [Fact]
    public void Howto_search_also_covers_reference_examples()
    {
        var hits = HowToIndex.Default.Search("Dienst Starttyp", 10);
        Assert.Contains(hits, h => h.Recipe.Source == HowToSource.Reference);
    }
}
