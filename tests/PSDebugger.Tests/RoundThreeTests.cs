using System.Diagnostics;
using System.Management.Automation.Language;
using System.Text;
using PSDebugger.Core;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.IO;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Learning;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Core.Projects;
using Xunit;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

public class LocalHistoryTests
{
    [Fact]
    public void Record_list_dedupe_and_labels()
    {
        using var tmp = new TempDir();
        var root = Path.Combine(tmp.Path, "lh");
        var file = Path.Combine(tmp.Path, "skript.ps1");
        var t0 = new DateTime(2026, 3, 1, 10, 0, 0);

        Assert.NotNull(LocalHistory.Record(file, "eins", LocalHistory.LabelOriginal, root, t0));
        Assert.Null(LocalHistory.Record(file, "eins", LocalHistory.LabelSaved, root, t0.AddMinutes(1)));   // same text: nothing new
        Assert.NotNull(LocalHistory.Record(file, "zwei", LocalHistory.LabelSaved, root, t0.AddMinutes(2)));
        Assert.NotNull(LocalHistory.Record(file, "drei", LocalHistory.LabelBeforeRestore, root, t0.AddMinutes(2))); // same millisecond → "-2" suffix

        var list = LocalHistory.List(file, root);
        Assert.Equal(3, list.Count);
        Assert.Equal(new[] { "drei", "zwei", "eins" }, list.Select(e => e.ReadText()));
        Assert.Equal(new[] { LocalHistory.LabelBeforeRestore, LocalHistory.LabelSaved, LocalHistory.LabelOriginal }, list.Select(e => e.Label));
        // the user's own file is never created or touched by the history
        Assert.False(File.Exists(file));
        // other files have their own history
        Assert.Empty(LocalHistory.List(Path.Combine(tmp.Path, "anderes.ps1"), root));

        LocalHistory.Clear(file, root);
        Assert.Empty(LocalHistory.List(file, root));
    }

    [Fact]
    public void Prune_keeps_the_newest_and_drops_old_and_excess_versions()
    {
        using var tmp = new TempDir();
        var root = Path.Combine(tmp.Path, "lh");
        var file = Path.Combine(tmp.Path, "a.ps1");
        var start = new DateTime(2026, 1, 1);
        // 15 versions, 60 days old
        for (int i = 0; i < 15; i++) LocalHistory.Record(file, "alt " + i, LocalHistory.LabelSaved, root, start.AddMinutes(i));
        var now = start.AddDays(60);
        LocalHistory.Prune(file, root, now);
        Assert.Equal(LocalHistory.KeepAtLeast, LocalHistory.List(file, root).Count); // old ones go, but the newest 10 stay

        for (int i = 0; i < LocalHistory.MaxEntriesPerFile + 5; i++) LocalHistory.Record(file, "neu " + i, LocalHistory.LabelSaved, root, now.AddSeconds(i));
        var list = LocalHistory.List(file, root);
        Assert.Equal(LocalHistory.MaxEntriesPerFile, list.Count);
        Assert.Equal("neu " + (LocalHistory.MaxEntriesPerFile + 4), list[0].ReadText());
    }

    [Fact]
    public void Very_large_files_are_not_kept()
    {
        using var tmp = new TempDir();
        var root = Path.Combine(tmp.Path, "lh");
        Assert.Null(LocalHistory.Record(Path.Combine(tmp.Path, "big.ps1"), new string('x', (int)LocalHistory.MaxFileBytes), LocalHistory.LabelSaved, root));
    }
}

public class LearningPathTests
{
    [Fact]
    public void Bundled_path_is_valid()
    {
        var path = LearningPath.Load();
        Assert.True(path.Lessons.Count >= 10);
        var problems = path.Validate(KnowledgeBase.Default, ExampleCatalog.Load());
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Status_and_next_lesson_follow_the_progress()
    {
        var path = LearningPath.Load();
        var first = path.Lessons[0];
        var read = new List<string>();
        var solved = new List<string>();
        Assert.Same(first, path.NextLesson(read, solved));
        Assert.Equal(0, path.Status(first, read, solved).Percent);

        read.AddRange(first.Topics);
        solved.AddRange(first.Exercises);
        var st = path.Status(first, read, solved);
        Assert.True(st.Done);
        Assert.Equal(100, st.Percent);
        Assert.Same(path.Lessons[1], path.NextLesson(read, solved));

        foreach (var l in path.Lessons) { read.AddRange(l.Topics); solved.AddRange(l.Exercises); }
        Assert.Null(path.NextLesson(read, solved));
    }

    [Fact]
    public void Exercise_keys_use_the_same_format_as_the_solved_list()
    {
        var cat = ExampleCatalog.Load();
        var key = LearningPath.Load().Lessons.SelectMany(l => l.Exercises).First();
        var f = LearningPath.FindExercise(cat, key);
        Assert.NotNull(f);
        Assert.Equal(key, f!.Example.Id + "/" + f.File);
    }
}

public class MistakeStatisticsTests
{
    private static Diagnostic D(string rule, Severity s = Severity.Error) => new() { RuleId = rule, Severity = s };

    [Fact]
    public void Counts_once_per_script_and_day()
    {
        var s = new MistakeStatistics();
        var day = new DateTime(2026, 5, 4, 9, 0, 0);
        Assert.Equal(2, s.Record("C:\\a.ps1", new[] { D("PSD1"), D("PSD1"), D("PSD2", Severity.Warning), D("PSD3", Severity.Information) }, day));
        Assert.Equal(0, s.Record("c:\\A.ps1", new[] { D("PSD1") }, day.AddHours(3)));   // same script, same day
        Assert.Equal(1, s.Record("C:\\b.ps1", new[] { D("PSD1") }, day));               // other script
        Assert.Equal(1, s.Record("C:\\a.ps1", new[] { D("PSD1") }, day.AddDays(1)));    // next day
        Assert.Equal(3, s.Counts["PSD1"]);
        Assert.Equal(1, s.Counts["psd2"]);
        Assert.False(s.Counts.ContainsKey("PSD3"));                                    // info is not a mistake
        Assert.Equal("PSD1", s.Top(1)[0].Key);
    }

    [Fact]
    public void Save_load_and_reset()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "stats.json");
        var s = new MistakeStatistics();
        s.Record("x", new[] { D("PSD7") });
        s.Save(file);
        var back = MistakeStatistics.Load(file);
        Assert.Equal(1, back.Counts["psd7"]);
        back.Reset();
        Assert.Equal(0, back.Total);
        Assert.Equal(0, MistakeStatistics.Load(Path.Combine(tmp.Path, "missing.json")).Total);
    }

    [Fact]
    public void Exercises_are_found_for_a_rule()
    {
        var cat = ExampleCatalog.Load();
        var rule = cat.Files.Where(ExerciseChecker.IsExercise).SelectMany(f => f.ExpectedDiagnostics).First();
        var list = MistakeStatistics.ExercisesFor(rule, cat);
        Assert.NotEmpty(list);
        Assert.All(list, f => Assert.Contains(rule, f.ExpectedDiagnostics));
    }
}

public class CheatSheetTests
{
    [Fact]
    public void Snippets_parse_without_errors()
    {
        foreach (var code in CheatSheet.Snippets)
        {
            Parser.ParseInput(code, out _, out var errors);
            Assert.True(errors.Length == 0, code + " → " + string.Join("; ", errors.Select(e => e.Message)));
        }
    }

    [Theory]
    [InlineData(AppLanguage.German, "Spickzettel")]
    [InlineData(AppLanguage.English, "cheat sheet")]
    public void Pdf_is_written(AppLanguage lang, string title)
    {
        var pdf = CheatSheet.Build(lang);
        var bytes = pdf.ToBytes();
        var text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-", text);
        Assert.Contains("%%EOF", text);
        Assert.Contains(title, text);
        Assert.InRange(pdf.PageCount, 2, 8);
        foreach (var t in CheatSheet.Texts(lang))
            foreach (var c in t)
                Assert.True(c == '?' || PdfWriter.ToWinAnsi(c) != (byte)'?', $"'{c}' cannot be shown in the PDF: {t}");
    }
}

public class ParameterProfileTests
{
    [Fact]
    public void Set_get_delete_and_persist()
    {
        using var tmp = new TempDir();
        var file = Path.Combine(tmp.Path, "p.json");
        var script = Path.Combine(tmp.Path, "Skript.ps1");
        var p = new ParameterProfiles();
        p.Set(script, " Test ", new Dictionary<string, string> { ["Pfad"] = "C:\\Temp", ["Rekursiv"] = "true" });
        p.Set(script, "Klasse", new Dictionary<string, string> { ["Pfad"] = "D:\\" });
        Assert.Equal(new[] { "Klasse", "Test" }, p.Names(script));
        Assert.Equal("C:\\Temp", p.Get(script.ToUpperInvariant(), "test")!["pfad"]);
        p.Save(file);

        var back = ParameterProfiles.Load(file);
        Assert.Equal("true", back.Get(script, "Test")!["REKURSIV"]);
        Assert.True(back.Delete(script, "Test"));
        Assert.False(back.Delete(script, "Test"));
        Assert.Equal(new[] { "Klasse" }, back.Names(script));
        Assert.Empty(back.Names(Path.Combine(tmp.Path, "other.ps1")));
    }

    [Fact]
    public void Names_and_secrets()
    {
        Assert.False(ParameterProfiles.IsValidName(""));
        Assert.False(ParameterProfiles.IsValidName("   "));
        Assert.False(ParameterProfiles.IsValidName(new string('x', 61)));
        Assert.True(ParameterProfiles.IsValidName("Klassenraum 3"));
        Assert.True(ParameterProfiles.IsSecret("SecureString", "Key"));
        Assert.True(ParameterProfiles.IsSecret("PSCredential", "Cred"));
        Assert.True(ParameterProfiles.IsSecret("string", "Passwort"));
        Assert.False(ParameterProfiles.IsSecret("string", "Pfad"));
        Assert.Throws<ArgumentException>(() => new ParameterProfiles().Set("a.ps1", "", new Dictionary<string, string>()));
    }
}

public class ModuleScaffoldTests
{
    private readonly ITestOutputHelper _out;
    public ModuleScaffoldTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Creates_all_files_and_they_parse()
    {
        using var tmp = new TempDir();
        var dir = ModuleScaffold.Create(tmp.Path, "MeinModul", "Anna O'Neil", "Test-Modul", Guid.Parse("11111111-2222-3333-4444-555555555555"));
        Assert.Equal(Path.Combine(tmp.Path, "MeinModul"), dir);
        foreach (var f in ModuleScaffold.FilesFor("MeinModul"))
        {
            var full = Path.Combine(dir, f);
            Assert.True(File.Exists(full), f);
            if (f.EndsWith(".md", StringComparison.Ordinal)) continue;
            Parser.ParseFile(full, out _, out var errors);
            Assert.True(errors.Length == 0, f + ": " + string.Join("; ", errors.Select(e => e.Message)));
        }
        var psd1 = File.ReadAllText(Path.Combine(dir, "MeinModul.psd1"));
        Assert.Contains("11111111-2222-3333-4444-555555555555", psd1);
        Assert.Contains("'Anna O''Neil'", psd1);   // quote escaped
        Assert.Contains("RootModule        = 'MeinModul.psm1'", psd1);
        // manifest is a pure data hashtable (what Import-PowerShellDataFile accepts)
        var ast = Parser.ParseFile(Path.Combine(dir, "MeinModul.psd1"), out _, out _);
        var hash = ast.Find(a => a is HashtableAst, false) as HashtableAst;
        Assert.NotNull(hash);
        Assert.IsType<System.Collections.Hashtable>(hash!.SafeGetValue());
    }

    [Fact]
    public void Refuses_existing_folders_and_bad_names()
    {
        using var tmp = new TempDir();
        Directory.CreateDirectory(Path.Combine(tmp.Path, "Da"));
        File.WriteAllText(Path.Combine(tmp.Path, "Da", "mine.txt"), "keep");
        Assert.Throws<IOException>(() => ModuleScaffold.Create(tmp.Path, "Da"));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(tmp.Path, "Da", "mine.txt")));
        foreach (var bad in new[] { "", "1abc", "a b", "..\\x", "a/b", "a..b", "a.", "x?" })
        {
            Assert.False(ModuleScaffold.IsValidName(bad), bad);
            Assert.Throws<ArgumentException>(() => ModuleScaffold.Create(tmp.Path, bad));
        }
        Assert.True(ModuleScaffold.IsValidName("Schul.Tools-2"));
        Assert.Throws<DirectoryNotFoundException>(() => ModuleScaffold.Create(Path.Combine(tmp.Path, "nope"), "X"));
    }

    [Fact]
    public void Generated_Pester_tests_pass_with_the_bundled_Pester()
    {
        var engine = TestEngine.Get();
        if (engine == null || !File.Exists(Path.Combine(DataPaths.PesterModule, "Pester.psd1"))) { _out.WriteLine("skipped: no engine or Pester"); return; }
        using var tmp = new TempDir();
        var dir = ModuleScaffold.Create(tmp.Path, "DemoMod");
        var script = $"$ErrorActionPreference='Stop'; Import-Module '{Path.Combine(DataPaths.PesterModule, "Pester.psd1")}'; " +
                     $"$r = Invoke-Pester -Path '{Path.Combine(dir, "Tests")}' -PassThru -Output None; " +
                     "\"passed=$($r.PassedCount) failed=$($r.FailedCount)\"; if ($r.FailedCount -gt 0 -or $r.PassedCount -ne 2) { exit 1 }";
        var psi = new ProcessStartInfo(engine.Path) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        Assert.True(p.WaitForExit(120_000));
        _out.WriteLine(stdout + stderr);
        Assert.True(p.ExitCode == 0, stdout + stderr);
        Assert.Contains("passed=2 failed=0", stdout);
    }
}
