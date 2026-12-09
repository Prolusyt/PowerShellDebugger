using System.Text.Json;
using PSDebugger.Core;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.IO;
using PSDebugger.Core.Model;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

/// <summary>
/// All example collections (Examples/*/index.json) are regression tests: every broken variant must
/// produce its expected diagnostics, and correct scripts must not produce errors or warnings
/// other than the expected ones (notes, hints and style suggestions are allowed).
/// </summary>
public class ExampleRegressionTests
{
    private readonly ITestOutputHelper _out;
    public ExampleRegressionTests(ITestOutputHelper output) => _out = output;

    public static IEnumerable<object[]> Files()
    {
        foreach (var index in Directory.GetFiles(DataPaths.ExamplesDirectory, "index.json", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            var collection = Path.GetFileName(Path.GetDirectoryName(index)!);
            using var doc = JsonDocument.Parse(File.ReadAllText(index));
            foreach (var ex in doc.RootElement.GetProperty("examples").EnumerateArray())
            {
                var folder = ex.GetProperty("folder").GetString()!;
                foreach (var f in ex.GetProperty("files").EnumerateArray())
                {
                    var expected = f.TryGetProperty("expectedDiagnostics", out var e) ? string.Join(",", e.EnumerateArray().Select(x => x.GetString())) : "";
                    yield return new object[] { collection + "/" + folder + "/" + f.GetProperty("file").GetString(), f.GetProperty("kind").GetString()!, expected };
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Example_produces_expected_diagnostics(string file, string kind, string expectedCsv)
    {
        var path = Path.Combine(DataPaths.ExamplesDirectory, file);
        var doc = ScriptFile.Load(path);
        var result = Analyzer.Default.Analyze(doc.Text, path);
        foreach (var d in result.Diagnostics) _out.WriteLine($"{d.Line}:{d.Column} {d.RuleId} {d.Severity} {d.Category} {d.Title} | {d.Fragment}");
        foreach (var n in result.Notes) _out.WriteLine("NOTE " + n);
        Assert.Empty(result.Notes);

        var expected = expectedCsv.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        foreach (var id in expected)
            Assert.True(result.Diagnostics.Any(d => d.RuleId == id), $"{file}: expected {id} was not reported");

        var unexpected = result.Diagnostics
            .Where(d => d.Severity is Severity.Error or Severity.Warning && !expected.Contains(d.RuleId))
            .Select(d => $"{d.Line}:{d.Column} {d.RuleId} {d.Title}").ToList();
        Assert.True(unexpected.Count == 0, $"{file} ({kind}): unexpected errors/warnings: " + string.Join("; ", unexpected));
    }

    /// <summary>Every index entry points to an existing file, and every script in a collection folder is listed.</summary>
    [Fact]
    public void Every_example_file_is_indexed_and_exists()
    {
        var listed = Files().Select(f => Path.GetFullPath(Path.Combine(DataPaths.ExamplesDirectory, (string)f[0]))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var f in listed) Assert.True(File.Exists(f), "missing: " + f);
        foreach (var dir in Directory.GetFiles(DataPaths.ExamplesDirectory, "index.json", SearchOption.AllDirectories).Select(Path.GetDirectoryName))
            foreach (var ps1 in Directory.GetFiles(dir!, "*.ps1", SearchOption.AllDirectories))
                Assert.True(listed.Contains(Path.GetFullPath(ps1)), "not in index.json: " + ps1);
    }
}
