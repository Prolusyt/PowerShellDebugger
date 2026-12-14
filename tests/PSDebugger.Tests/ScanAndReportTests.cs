using System.Text.Json;
using System.Xml.Linq;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Export;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Tests;

/// <summary>Folder scan options, the file limit and report details found in the 1.2.0 review.</summary>
[Collection("Localization")]
public class ScanAndReportTests
{
    [Theory]
    [InlineData("**/Test*", "Tests", true)]          // the folder itself; the scan then skips everything in it
    [InlineData("**/Test*", "src/Tests", true)]
    [InlineData("**/Test*", "src/Test1.ps1", true)]
    [InlineData("**/Test*", "Test1.ps1", true)]
    [InlineData("**/Test*", "Contest.ps1", false)]
    [InlineData("**/Test*", "src/Latest.ps1", false)]
    [InlineData("**/deep/**", "a/deep/x.ps1", true)]
    [InlineData("**/deep/**", "deep/x.ps1", true)]
    [InlineData("**/deep/**", "mydeep/x.ps1", false)]
    [InlineData("old/**", "old", true)]
    [InlineData("old/**", "old/a/b.ps1", true)]
    [InlineData("old/**", "older/b.ps1", false)]
    [InlineData("*.ps1", "a.ps1", true)]
    [InlineData("*.ps1", "a/b.ps1", false)]
    [InlineData(@".\Tests\", "Tests", true)]
    [InlineData("./Tests/", "Tests", true)]
    [InlineData("Tests/", "Tests", true)]
    public void Wildcards_respect_folder_boundaries(string pattern, string path, bool expected) =>
        Assert.Equal(expected, ScriptScanner.WildcardToRegex(pattern).IsMatch(path));

    [Fact]
    public void Exclude_patterns_written_as_on_Windows_work()
    {
        var dir = MakeTree();
        try
        {
            var scan = ScriptScanner.Scan(new[] { dir }, new ScanOptions { Exclude = { @".\Tests\" } });
            Assert.DoesNotContain(scan.Files, f => f.RelativePath.StartsWith("Tests/", StringComparison.Ordinal));
            Assert.Contains(scan.Files, f => f.RelativePath == "Contest.ps1");

            var scan2 = ScriptScanner.Scan(new[] { dir }, new ScanOptions { Exclude = { "**/Test*" } });
            Assert.DoesNotContain(scan2.Files, f => f.RelativePath.StartsWith("Tests/", StringComparison.Ordinal));
            Assert.Contains(scan2.Files, f => f.RelativePath == "Contest.ps1");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Watch_filter_accepts_the_same_files_as_a_scan()
    {
        var dir = MakeTree();
        try
        {
            var o = new ScanOptions { Exclude = { "Tests" } };
            Assert.True(ScriptScanner.Accepts(Path.Combine(dir, "Contest.ps1"), dir, o));
            Assert.True(ScriptScanner.Accepts(Path.Combine(dir, "lib", "m.psm1"), dir, o));
            Assert.False(ScriptScanner.Accepts(Path.Combine(dir, "Tests", "t.ps1"), dir, o));         // --exclude
            Assert.False(ScriptScanner.Accepts(Path.Combine(dir, "bin", "b.ps1"), dir, o));           // tool folder
            Assert.False(ScriptScanner.Accepts(Path.Combine(dir, "node_modules", "n.ps1"), dir, o));
            Assert.False(ScriptScanner.Accepts(Path.Combine(dir, "notes.txt"), dir, o));              // not included
            Assert.False(ScriptScanner.Accepts(Path.Combine(dir, "lib", "m.psm1"), dir, new ScanOptions { Recurse = false }));
            var onlyPs1 = new ScanOptions();
            onlyPs1.Include.Clear();
            onlyPs1.Include.Add("*.ps1");
            Assert.False(ScriptScanner.Accepts(Path.Combine(dir, "lib", "m.psm1"), dir, onlyPs1));  // --include
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void File_limit_is_reported_and_fails_the_scan()
    {
        var dir = MakeTree();
        try
        {
            var scan = ScriptScanner.Scan(new[] { dir }, new ScanOptions { MaxFiles = 2 });
            Assert.Equal(2, scan.Files.Count);
            Assert.True(scan.SkippedByLimit > 0);
            Assert.True(scan.Fails(Severity.Error));      // even without findings in the checked files
            Assert.False(scan.Fails(null));               // --fail-on none

            using var sarif = JsonDocument.Parse(CiReports.ToSarif(scan, "1.2.0"));
            var notes = sarif.RootElement.GetProperty("runs")[0].GetProperty("invocations")[0].GetProperty("toolExecutionNotifications");
            Assert.Contains(notes.EnumerateArray(), n => n.GetProperty("message").GetProperty("text").GetString()!.Contains("--max-files"));
            using var json = JsonDocument.Parse(CiReports.ToJson(scan, Severity.Error));
            Assert.Equal(scan.SkippedByLimit, json.RootElement.GetProperty("totals").GetProperty("skippedByLimit").GetInt32());

            var all = ScriptScanner.Scan(new[] { dir }, new ScanOptions());
            Assert.Equal(0, all.SkippedByLimit);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("/home/kim/r#1 %41 ä", "file:///home/kim/r%231%20%2541%20%C3%A4/")]
    [InlineData(@"C:\Users\Kim\Skripte", "file:///C:/Users/Kim/Skripte/")]
    [InlineData(@"C:\Users\Kim\Skripte\", "file:///C:/Users/Kim/Skripte/")]
    [InlineData(@"\\server\share\a b", "file://server/share/a%20b/")]
    public void Sarif_root_uri_keeps_every_character(string root, string expected) =>
        Assert.Equal(expected, CiReports.RootUri(root));

    [Fact]
    public void JUnit_survives_control_characters_in_file_names()
    {
        var scan = new ScanResult { Root = "/x" };
        var bad = new ScannedFile { FullPath = "/x/a\u0001b.ps1", RelativePath = "sub\u0002/a\u0001b.ps1", Text = "", Result = new AnalysisResult() };
        scan.Files.Add(bad);
        var xml = XDocument.Parse(CiReports.ToJUnit(scan, Severity.Error));
        var tc = xml.Descendants("testcase").Single();
        Assert.Equal("sub/ab.ps1", tc.Attribute("name")!.Value);
        Assert.Equal("sub", tc.Attribute("classname")!.Value);
    }

    [Fact]
    public void Compiler_lines_can_use_the_full_path()
    {
        var dir = MakeTree();
        try
        {
            var scan = ScriptScanner.Scan(new[] { dir }, new ScanOptions());
            var f = scan.Files.First(x => x.RelativePath == "Contest.ps1");
            var d = f.Result.Diagnostics.First(x => x.RuleId == "PSD2002");
            Assert.StartsWith("Contest.ps1(", CiReports.CompilerLine(f, d));
            Assert.StartsWith(f.FullPath + "(", CiReports.CompilerLine(f, d, fullPath: true));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void File_read_errors_are_real_sentences()
    {
        var keys = new[] { "file.emptyPath", "file.isDirectory", "file.notFound", "file.accessDenied", "file.readError", "file.binary", "file.writeDenied", "file.writeError" };
        foreach (var lang in new[] { AppLanguage.German, AppLanguage.English })
        {
            var before = Loc.Language;
            Loc.Language = lang;
            try
            {
                foreach (var k in keys) Assert.NotEqual(k, Loc.T(k, "x", "y"));
            }
            finally { Loc.Language = before; }
        }
    }

    private static string MakeTree()
    {
        var dir = Path.Combine(Path.GetTempPath(), "psd-scan-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Tests"));
        Directory.CreateDirectory(Path.Combine(dir, "lib"));
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        Directory.CreateDirectory(Path.Combine(dir, "node_modules"));
        File.WriteAllText(Path.Combine(dir, "Contest.ps1"), "Get-Service -Nmae Spooler\n");
        File.WriteAllText(Path.Combine(dir, "ok.ps1"), "Get-Date\n");
        File.WriteAllText(Path.Combine(dir, "Tests", "t.ps1"), "Get-Date\n");
        File.WriteAllText(Path.Combine(dir, "lib", "m.psm1"), "function Get-X { 1 }\n");
        File.WriteAllText(Path.Combine(dir, "bin", "b.ps1"), "Get-Date\n");
        File.WriteAllText(Path.Combine(dir, "node_modules", "n.ps1"), "Get-Date\n");
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "x\n");
        return dir;
    }
}
