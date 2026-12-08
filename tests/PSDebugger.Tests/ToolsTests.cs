using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.Formatting;
using PSDebugger.Core.Pipeline;
using PSDebugger.Core.Tools;

namespace PSDebugger.Tests;

public class ToolsTests
{
    [Fact]
    public void Diff_finds_changed_lines()
    {
        var r = TextDiff.Compare("a\nb\nc\n", "a\nB\nc\nd\n");
        Assert.Equal(2, r.Added);
        Assert.Equal(1, r.Removed);
        Assert.Contains(r.Lines, l => l.Kind == DiffKind.Added && l.Text == "d" && l.RightLine == 4);
        Assert.True(TextDiff.Compare("a\nb", "A\nb", new DiffOptions { IgnoreCase = true }).Identical);
        Assert.True(TextDiff.Compare("a  b\n", "a b", new DiffOptions { IgnoreWhitespace = true }).Identical);
        Assert.Contains("+ d", r.ToUnified());
    }

    [Fact]
    public void Output_compare_gives_hints()
    {
        var order = OutputComparer.Compare("1\n2\n3", "3\n2\n1");
        Assert.False(order.Matches);
        Assert.NotEmpty(order.Hints);
        Assert.True(OutputComparer.Compare("Hallo  Welt\n\n", "Hallo Welt").Matches);
        Assert.NotEmpty(OutputComparer.Compare("x", "").Hints);
    }

    [Fact]
    public void Wildcard_tester_matches_like_PowerShell()
    {
        var r = PatternTester.TestWildcard("*.log", new[] { "app.log", "app.LOG", "app.txt", "log" });
        Assert.Equal(new[] { true, true, false, false }, r.Lines.Select(l => l.IsMatch).ToArray());
        Assert.True(PatternTester.TestWildcard("Bericht", new[] { "Bericht.txt" }).Warnings.Count > 0); // no wildcard
        var cs = PatternTester.TestWildcard("A*", new[] { "abc" }, caseSensitive: true);
        Assert.False(cs.Lines[0].IsMatch);
        Assert.True(PatternTester.TestWildcard("Datei[0-9].txt", new[] { "Datei7.txt" }).Lines[0].IsMatch);
    }

    [Fact]
    public void Regex_tester_reports_groups_and_invalid_patterns()
    {
        var r = PatternTester.TestRegex(@"^(?<jahr>\d{4})-(\d\d)", new[] { "2024-10-01 INFO", "x" });
        Assert.True(r.Lines[0].IsMatch);
        Assert.Contains(r.Lines[0].Groups, g => g.Name == "$Matches['jahr']" && g.Value == "2024");
        Assert.Contains(r.Lines[0].Groups, g => g.Name == "$Matches[1]" && g.Value == "10");
        Assert.False(r.Lines[1].IsMatch);
        Assert.NotEmpty(r.Explanation);
        var bad = PatternTester.TestRegex("*.log", new[] { "a.log" });
        Assert.False(bad.Valid);
        Assert.NotEmpty(bad.Warnings);
    }

    [Fact]
    public void Path_helper_explains_common_mistakes()
    {
        var reg = PathHelper.Analyze(@"HKCU\Software\Microsoft");
        Assert.Equal("Registry", reg.Kind);
        Assert.Contains(reg.Problems, p => p.Contains("HKCU:"));
        var rel = PathHelper.Analyze("daten.txt");
        Assert.False(rel.IsAbsolute);
        Assert.Contains(rel.Snippets, s => s.Contains("$PSScriptRoot"));
        var env = PathHelper.Analyze(@"%USERPROFILE%\Desktop");
        Assert.Contains(env.Problems, p => p.Contains("$env:USERPROFILE"));
        Assert.Contains(PathHelper.Analyze(@"C:\Fotos\[2024]\a.jpg").Problems, p => p.Contains("-LiteralPath"));
        Assert.Contains(PathHelper.Analyze("C:Temp").Problems, p => p.Contains(@"C:\Temp"));
    }

    [Fact]
    public void Pipeline_inspector_infers_stage_types()
    {
        var p = Assert.Single(PipelineInspector.Inspect("Get-ChildItem -Path C:\\ -File | Where-Object { $_.Length -gt 1MB } | Select-Object -Property Name, Length | Format-Table"));
        Assert.Equal(4, p.Stages.Count);
        Assert.Equal("FileInfo", p.Stages[0].OutputType);
        Assert.Equal("FileInfo", p.Stages[1].InputType);
        Assert.Contains("Length", p.Stages[1].Properties);
        Assert.Equal(new[] { "Name", "Length" }, p.Stages[2].Properties);
        var bad = Assert.Single(PipelineInspector.Inspect("Get-Process | Format-Table | Where-Object { $_.CPU -gt 1 }"));
        Assert.NotEmpty(bad.Stages[1].Warnings);
    }

    [Fact]
    public void Pipeline_builder_produces_valid_code()
    {
        var b = new PipelineBuilder
        {
            Source = "Get-ChildItem -Path $HOME -File -Recurse",
            FilterProperty = "Length", FilterOperator = "-gt", FilterValue = "10MB",
            SortProperty = "Length", SortDescending = true, First = 5,
            SelectProperties = { "Name", "Length" },
        };
        var code = b.Build();
        Assert.Contains("Where-Object { $_.Length -gt 10MB }", code);
        Assert.Contains("Select-Object -Property Name, Length -First 5", code);
        Assert.Empty(PSDebugger.Core.Parsing.ParsedScript.Parse(code).Errors);
        Assert.DoesNotContain(b.Check(), d => d.Severity is PSDebugger.Core.Model.Severity.Error);
        Assert.Equal("'abc'", PipelineBuilder.QuoteValue("abc"));
        Assert.Equal("'it''s'", PipelineBuilder.QuoteValue("it's"));
    }

    [Fact]
    public void Formatter_fixes_indentation_and_keeps_tokens()
    {
        var src = "function Test {\nif ($a) {\n'x'   \n}\n}\n\n\n\n'y'\n";
        var r = Formatter.Format(src);
        Assert.True(r.Verified);
        Assert.Equal("function Test {\n    if ($a) {\n        'x'\n    }\n}\n\n\n'y'\n", r.Text);
        var broken = Formatter.Format("if ($a) {\n'x'\n");
        Assert.NotNull(broken.Text); // never throws on parse errors
        var here = "$t = @\"\n  keep   me  \n\"@\n";
        Assert.Equal(here, Formatter.Format(here).Text);
    }

    [Fact]
    public void Fixes_are_minimal_and_reanalyzable()
    {
        var src = "$zahl = 5\nif ($zahl == 5) { 'fünf' }\n";
        var r = Analyzer.Default.Analyze(src);
        var d = Assert.Single(r.Diagnostics, x => x.RuleId == "PSD1008");
        Assert.True(d.HasFix);
        var fixedText = Analyzer.ApplyFixes(src, new[] { d });
        Assert.Equal("$zahl = 5\nif ($zahl -eq 5) { 'fünf' }\n", fixedText);
        Assert.DoesNotContain(Analyzer.Default.Analyze(fixedText).Diagnostics, x => x.RuleId == "PSD1008");
    }

    [Fact]
    public void Export_contains_all_seven_parts()
    {
        var r = Analyzer.Default.Analyze("$zahl = 5\nif ($zahl == 5) { 'fünf' }\n", "test.ps1");
        var text = Exporter.AnalysisToText(r);
        foreach (var n in new[] { "1.", "2.", "4.", "5.", "6.", "7." }) Assert.Contains(n, text);
        var html = Exporter.AnalysisToHtml(r, "$zahl = 5");
        Assert.Contains("<!DOCTYPE html>", html);
        Assert.Contains("PSD1008", html);
        Assert.Contains("\"ruleId\": \"PSD1008\"", Exporter.AnalysisToJson(r));
    }

    [Fact]
    public void Run_preparation_never_touches_the_original()
    {
        using var dir = new TempDir();
        var file = dir.Write("Skript.ps1", "'original'");
        var before = File.ReadAllText(file);
        using (var saved = RunPreparation.Prepare("'original'", file, isDirty: false, EngineKind.PowerShell7))
        {
            Assert.False(saved.IsCopy);
            Assert.Equal(Path.GetFullPath(file), saved.ScriptPath);
        }
        using (var dirty = RunPreparation.Prepare("'geändert'", file, isDirty: true, EngineKind.PowerShell7))
        {
            Assert.True(dirty.IsCopy);
            Assert.NotEqual(Path.GetFullPath(file), dirty.ScriptPath);
            Assert.Equal(file, dirty.MapBack(dirty.ScriptPath));
            Assert.NotEmpty(dirty.Notices);
        }
        Assert.Equal(before, File.ReadAllText(file));
        using var practice = PracticeEnvironment.Create(Path.Combine(dir.Path, "p"));
        Assert.True(Directory.Exists(Path.Combine(practice.Root, "DCIM")));
        using var pr = RunPreparation.Prepare("'x'", file, false, EngineKind.PowerShell7, practice);
        Assert.True(practice.Contains(pr.ScriptPath));
        Assert.Equal(before, File.ReadAllText(file));
    }

    [Fact]
    public void Runtime_error_explainer_falls_back_gracefully()
    {
        var ex = new RuntimeErrorExplainer();
        var e = ex.Explain(new RuntimeErrorInfo { Message = "Boom", FullyQualifiedErrorId = "X", Line = 1 }, "$a = 1");
        Assert.False(string.IsNullOrWhiteSpace(e.Title));
        Assert.Contains("Boom", e.ToText());
    }
}
