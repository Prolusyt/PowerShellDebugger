using System.Text;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Export;
using PSDebugger.Core.Knowledge;
using Xunit;

namespace PSDebugger.Tests;

public class ExerciseCheckerTests
{
    private static readonly ExampleCatalog Catalog = ExampleCatalog.Load();

    private static List<ExampleFileEntry> Exercises => Catalog.Files.Where(ExerciseChecker.IsExercise).ToList();

    [Fact]
    public void Every_exercise_is_not_solved_as_given()
    {
        Assert.True(Exercises.Count >= 30, "expected the bundled broken examples");
        foreach (var ex in Exercises)
        {
            var r = ExerciseChecker.Check(ex, ex.Code);
            Assert.False(r.Solved, ex.File + " counts as solved without any change");
            Assert.True(r.Remaining.Count > 0 || r.ParseErrors > 0, ex.File);
            Assert.NotNull(ExerciseChecker.Hint(r, 1));
        }
    }

    [Fact]
    public void Model_solution_solves_the_exercise()
    {
        int checkedCount = 0;
        foreach (var ex in Exercises)
        {
            Assert.NotNull(ExerciseChecker.ModelSolution(ex));
            // Only twins (X_Fehler1.ps1 → X.ps1) are the same script; other correct files are a different task.
            var model = ExerciseChecker.Twin(ex);
            if (model == null) continue;
            var r = ExerciseChecker.Check(ex, model.Code);
            Assert.True(r.Solved, $"{ex.File}: model solution {model.File} still has {string.Join(", ", r.Remaining.Concat(r.NewErrors).Select(d => d.RuleId))} / parse errors {r.ParseErrors}");
            Assert.Equal(r.Expected, r.Fixed);
            checkedCount++;
        }
        Assert.True(checkedCount >= 20, "only " + checkedCount + " exercises have a twin solution");
    }

    [Fact]
    public void Hints_get_more_detailed()
    {
        var ex = Exercises.First(e => e.File == "Get-MyService_Fehler1.ps1");
        var r = ExerciseChecker.Check(ex, ex.Code);
        var hints = Enumerable.Range(1, ExerciseChecker.MaxHintLevel).Select(l => ExerciseChecker.Hint(r, l)!).ToList();
        Assert.Contains("" + r.Remaining[0].Line, hints[0]);
        for (int i = 1; i < hints.Count; i++) Assert.True(hints[i].Length >= hints[i - 1].Length);
        Assert.Contains(r.Remaining[0].Title, hints[1]);
    }

    [Fact]
    public void A_new_syntax_error_is_not_solved()
    {
        var ex = Exercises.First(e => e.File == "Get-MyService_Fehler1.ps1");
        var model = ExerciseChecker.ModelSolution(ex)!;
        var r = ExerciseChecker.Check(ex, model.Code + "\nif ($x {");
        Assert.False(r.Solved);
        Assert.True(r.ParseErrors > 0);
    }
}

public class QuizTests
{
    [Fact]
    public void Questions_have_four_distinct_options_and_the_right_answer()
    {
        var gen = new QuizGenerator(random: new Random(7));
        Assert.True(gen.CommandCount > 100);
        foreach (var kind in Enum.GetValues<QuizKind>())
            for (int i = 0; i < 50; i++)
            {
                var q = gen.Build(kind)!;
                Assert.Equal(4, q.Options.Count);
                Assert.Equal(4, q.Options.Distinct(StringComparer.OrdinalIgnoreCase).Count());
                Assert.InRange(q.CorrectIndex, 0, 3);
                Assert.False(string.IsNullOrWhiteSpace(q.Prompt));
            }
    }

    [Fact]
    public void Alias_question_is_correct()
    {
        var kb = KnowledgeBase.Default;
        var gen = new QuizGenerator(kb, new Random(1));
        for (int i = 0; i < 30; i++)
        {
            var q = gen.Build(QuizKind.AliasToCommand)!;
            var alias = q.Id.Split(':')[1];
            Assert.Equal(kb.GetCommand(alias)!.Name, q.Correct, StringComparer.OrdinalIgnoreCase);
            var c = gen.Build(QuizKind.CommandToAlias)!;
            Assert.Contains(c.Correct, kb.GetCommand(c.Id.Split(':')[1])!.Aliases, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Leitner_boxes_move_and_learned_cards_are_asked_less()
    {
        var p = new QuizProgress();
        p.Record("a", true); p.Record("a", true);
        Assert.Equal(2, p.BoxOf("a"));
        p.Record("a", false);
        Assert.Equal(0, p.BoxOf("a"));
        Assert.Equal(3, p.Answered);
        Assert.Equal(2, p.Correct);

        var gen = new QuizGenerator(random: new Random(3));
        var all = gen.CardIds.Where(id => id.StartsWith("SummaryToCommand:")).ToList();
        foreach (var id in all.Skip(1)) for (int i = 0; i < 4; i++) p.Record(id, true); // all but the first are learned
        int hits = 0;
        for (int i = 0; i < 300; i++) if (gen.Build(QuizKind.SummaryToCommand, p)!.Id == all[0]) hits++;
        Assert.True(hits >= 3, "the unlearned card came only " + hits + " times"); // ~16x the weight of a learned card

        var file = Path.Combine(Path.GetTempPath(), "psdbg-quiz-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            p.Save(file);
            var loaded = QuizProgress.Load(file);
            Assert.Equal(p.Answered, loaded.Answered);
            Assert.Equal(p.BoxOf(all[1]), loaded.BoxOf(all[1]));
        }
        finally { File.Delete(file); }
    }
}

public class UserTemplateTests
{
    [Fact]
    public void Save_and_load_round_trip_and_reject_bad_abbreviations()
    {
        var file = Path.Combine(Path.GetTempPath(), "psdbg-tpl-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            LiveTemplates.SaveUser(new[]
            {
                new LiveTemplate("hallo", "Gruß", "Gruß", "Write-Host 'Hallo $END$'\r\n", IsUser: true),
                new LiveTemplate("bad name", "x", "x", "x"),
                new LiveTemplate("leer", "x", "x", ""),
            }, file);
            var loaded = LiveTemplates.LoadUser(file);
            var t = Assert.Single(loaded);
            Assert.Equal("hallo", t.Abbreviation);
            Assert.True(t.IsUser);
            Assert.DoesNotContain("\r", t.Body);
            Assert.True(LiveTemplates.IsValidAbbreviation("my-tpl_2"));
            Assert.False(LiveTemplates.IsValidAbbreviation("a b"));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Broken_file_gives_no_templates()
    {
        var file = Path.Combine(Path.GetTempPath(), "psdbg-tpl-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, "{ kaputt");
            Assert.Empty(LiveTemplates.LoadUser(file));
        }
        finally { File.Delete(file); }
    }
}

public class PdfWriterTests
{
    [Fact]
    public void Writes_a_valid_pdf_with_correct_xref_offsets()
    {
        var pdf = new PdfWriter { Title = "Test (1)" };
        pdf.Heading("Überschrift äöü ß");
        for (int i = 0; i < 200; i++) pdf.Paragraph($"Zeile {i}: Größe – „Anführungszeichen“ € und ein sehr langer Text, der umgebrochen werden muss, weil er nicht in eine Zeile passt.");
        pdf.Code("Get-ChildItem -Path C:\\Temp | Where-Object { $_.Length -gt 1MB } | Sort-Object Length -Descending | Select-Object -First 10 Name, Length");
        var bytes = pdf.ToBytes();
        var text = Encoding.Latin1.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.EndsWith("%%EOF\n", text);
        Assert.True(pdf.PageCount > 3);
        Assert.Contains($"/Count {pdf.PageCount}", text);

        // every xref entry points at "n 0 obj"
        var startxref = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0]);
        Assert.StartsWith("xref", text[startxref..]);
        var lines = text[startxref..].Split('\n');
        var count = int.Parse(lines[1].Split(' ')[1]);
        for (int obj = 1; obj < count; obj++)
        {
            var offset = int.Parse(lines[2 + obj][..10]);
            Assert.StartsWith(obj + " 0 obj", text[offset..]);
        }
        // umlauts as WinAnsi octal escapes: Ü = \334, ß = \337, € = \200, – = \226
        Assert.Contains("\\334berschrift", text);
        Assert.Contains("\\337", text);
        Assert.Contains("\\200", text);
        Assert.Contains("\\226", text);
        Assert.Contains("Test \\(1\\)", text);
    }

    [Fact]
    public void Wrap_keeps_lines_inside_the_width()
    {
        var s = string.Join(" ", Enumerable.Repeat("Wort", 80)) + " " + new string('x', 300);
        foreach (var line in PdfWriter.Wrap(s, PdfWriter.Font.Regular, 10, 300))
            Assert.True(PdfWriter.Measure(line, PdfWriter.Font.Regular, 10) <= 300.01, line);
        Assert.Equal(new[] { "" }, PdfWriter.Wrap("", PdfWriter.Font.Mono, 9, 100));
    }

    [Fact]
    public void Analysis_report_pdf_contains_the_findings()
    {
        var r = PSDebugger.Core.Analysis.Analyzer.Default.Analyze("gci | % { $_.Name }\nif ($a = 5) { 'x' }\n", "test.ps1");
        Assert.NotEmpty(r.Diagnostics);
        var text = Encoding.Latin1.GetString(Exporter.AnalysisToPdf(r, "gci\n"));
        Assert.StartsWith("%PDF", text);
        Assert.Contains(r.Diagnostics[0].RuleId, text);
    }
}
