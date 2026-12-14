using System.Text.Json;
using System.Xml.Linq;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.IO;
using PSDebugger.Core.Model;

namespace PSDebugger.Tests;

/// <summary>Folder scan, CI report formats (SARIF, JUnit, HTML, JSON) and the parser for pasted error messages.</summary>
public class CiAndErrorTextTests
{
    // ------------------------------------------------------------------ error text parser

    private const string Ps51English = """
        Get-Item : Cannot find path 'C:\nope.txt' because it does not exist.
        At C:\Users\x\script.ps1:3 char:1
        + Get-Item C:\nope.txt
        + ~~~~~~~~~~~~~~~~~~~~
            + CategoryInfo          : ObjectNotFound: (C:\nope.txt:String) [Get-Item], ItemNotFoundException
            + FullyQualifiedErrorId : PathNotFound,Microsoft.PowerShell.Commands.GetItemCommand
        """;

    private const string Ps51German = """
        PS C:\Users\x> .\script.ps1
        Sie können keine Methode für einen Ausdruck mit dem Wert NULL aufrufen.
        In C:\Users\x\script.ps1:5 Zeichen:1
        + $text.ToUpper()
        + ~~~~~~~~~~~~~~~
            + CategoryInfo          : InvalidOperation: (:) [], RuntimeException
            + FullyQualifiedErrorId : InvokeMethodOnNull
        """;

    private const string Ps7Concise = "\u001b[31;1mInvalidOperation: \u001b[0m/home/x/s.ps1:4\u001b[0m\n" +
                                      "Line |\n" +
                                      "   4 |  $x.ToUpper()\n" +
                                      "     |  ~~~~~~~~~~~~\n" +
                                      "     | You cannot call a method on a null-valued expression.\n";

    [Fact]
    public void Parses_Windows_PowerShell_51_error_in_English()
    {
        var e = ErrorTextParser.Parse(Ps51English)!;
        Assert.Equal("Cannot find path 'C:\\nope.txt' because it does not exist.", e.Message);
        Assert.Equal("Get-Item", e.CommandName);
        Assert.Equal(3, e.Line);
        Assert.Equal(1, e.Column);
        Assert.Equal(@"C:\Users\x\script.ps1", e.ScriptName);
        Assert.Equal(@"Get-Item C:\nope.txt", e.LineText);
        Assert.Equal("ObjectNotFound", e.Category);
        Assert.Equal(@"C:\nope.txt", e.TargetName);
        Assert.Equal("System.Management.Automation.ItemNotFoundException", e.ExceptionType);
        Assert.Equal("PathNotFound,Microsoft.PowerShell.Commands.GetItemCommand", e.FullyQualifiedErrorId);
    }

    [Fact]
    public void Parses_German_51_error_and_skips_the_prompt_line()
    {
        var e = ErrorTextParser.Parse(Ps51German)!;
        Assert.StartsWith("Sie können keine Methode", e.Message);
        Assert.Equal(5, e.Line);
        Assert.Equal("$text.ToUpper()", e.LineText);
        Assert.Equal("InvokeMethodOnNull", e.FullyQualifiedErrorId);
        Assert.Equal("System.Management.Automation.RuntimeException", e.ExceptionType);
        Assert.Equal("InvokeMethodOnNull", ErrorTextParser.Explain(Ps51German)!.Error.FullyQualifiedErrorId);
        Assert.NotNull(ErrorTextParser.Explain(Ps51German)!.Entry);
    }

    [Fact]
    public void Parses_PowerShell_7_concise_view_with_color_codes()
    {
        var e = ErrorTextParser.Parse(Ps7Concise)!;
        Assert.Equal("You cannot call a method on a null-valued expression.", e.Message);
        Assert.Equal(4, e.Line);
        Assert.Equal("$x.ToUpper()", e.LineText);
        Assert.Equal("/home/x/s.ps1", e.ScriptName);
        Assert.Equal("InvalidOperation", e.Category);
        Assert.DoesNotContain('\u001b', e.Message);
        Assert.NotNull(ErrorTextParser.Explain(Ps7Concise)!.Entry);   // matched by message
    }

    [Fact]
    public void Several_errors_in_one_paste_are_explained_one_by_one()
    {
        var both = ErrorTextParser.ParseAll(Ps51English + "\n" + Ps51German);
        Assert.Equal(2, both.Count);
        Assert.Equal("Get-Item", both[0].CommandName);
        Assert.Equal("InvokeMethodOnNull", both[1].FullyQualifiedErrorId);

        var ps7 = ErrorTextParser.ParseAll("Get-Item: /x/s.ps1:2\nLine |\n   2 |  Get-Item nope\n     |  ~~~~~~~~~~~~~\n     | Cannot find path 'nope' because it does not exist.\n" + Ps7Concise);
        Assert.Equal(2, ps7.Count);
        Assert.Equal("Get-Item", ps7[0].CommandName);
        Assert.Equal(2, ps7[0].Line);
        Assert.Equal(4, ps7[1].Line);
    }

    [Fact]
    public void A_bare_message_is_enough()
    {
        var e = ErrorTextParser.Parse("  Cannot index into a null array.  ")!;
        Assert.Equal("Cannot index into a null array.", e.Message);
        Assert.Equal(0, e.Line);
        Assert.NotNull(ErrorTextParser.Explain("Cannot index into a null array.")!.Entry);
        Assert.Null(ErrorTextParser.Parse("   \n  "));
        Assert.Empty(ErrorTextParser.ExplainAll(null));
    }

    [Fact]
    public void A_path_at_the_start_is_not_taken_for_a_command_name()
    {
        var e = ErrorTextParser.Parse(@"C: \temp is not valid")!;
        Assert.Equal("", e.CommandName);
        Assert.Equal(@"C: \temp is not valid", e.Message);
    }

    [Fact]
    public void Real_pwsh_error_output_is_understood_when_PowerShell_is_available()
    {
        var engine = EngineLocator.FindAll().FirstOrDefault(x => x.Kind == EngineKind.PowerShell7);
        if (engine == null) return;   // the worker integration tests cover machines without PowerShell 7
        var dir = Directory.CreateTempSubdirectory("psd-errtext").FullName;
        try
        {
            var script = Path.Combine(dir, "s.ps1");
            File.WriteAllText(script, "$x = $null\n$x.ToUpper()\n");
            var psi = new System.Diagnostics.ProcessStartInfo(engine.Path, $"-NoProfile -NonInteractive -File \"{script}\"")
            {
                RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(60_000);
            var e = ErrorTextParser.Parse(err)!;
            Assert.Equal(2, e.Line);
            Assert.Contains("null", e.Message, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(ErrorTextParser.Explain(err)!.Entry);
        }
        finally { Directory.Delete(dir, true); }
    }

    // ------------------------------------------------------------------ scanner and reports

    private static string MakeTree()
    {
        var dir = Directory.CreateTempSubdirectory("psd-scan").FullName;
        File.WriteAllText(Path.Combine(dir, "good.ps1"), "Get-Process | Sort-Object -Property CPU -Descending | Select-Object -First 5\n");
        Directory.CreateDirectory(Path.Combine(dir, "sub dir"));
        File.WriteAllText(Path.Combine(dir, "sub dir", "bad.ps1"), "$x = 5\nif ($x -gt 3) {\n    Write-Output 'big'\n");          // missing }
        File.WriteAllText(Path.Combine(dir, "sub dir", "param.ps1"), "Get-Service -Nmae 'Spooler'\n");
        Directory.CreateDirectory(Path.Combine(dir, "node_modules"));
        File.WriteAllText(Path.Combine(dir, "node_modules", "skip.ps1"), "if (\n");
        Directory.CreateDirectory(Path.Combine(dir, "old"));
        File.WriteAllText(Path.Combine(dir, "old", "excluded.ps1"), "if (\n");
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "if (\n");
        return dir;
    }

    [Fact]
    public void Scanner_finds_scripts_skips_tool_folders_and_honours_excludes()
    {
        var dir = MakeTree();
        try
        {
            var opts = new ScanOptions();
            opts.Exclude.Add("old");
            var scan = ScriptScanner.Scan(new[] { dir }, opts);
            var names = scan.Files.Select(f => f.RelativePath).ToList();
            Assert.Equal(new[] { "good.ps1", "sub dir/bad.ps1", "sub dir/param.ps1" }, names);
            Assert.True(scan.Count(Severity.Error) >= 2);
            Assert.Contains(scan.AllDiagnostics, d => d.RuleId == "PSD1002");
            Assert.Contains(scan.AllDiagnostics, d => d.RuleId == "PSD2002");
            Assert.True(scan.Fails(Severity.Error));
            Assert.False(scan.Fails(null));

            var good = ScriptScanner.Scan(new[] { Path.Combine(dir, "good.ps1") }, new ScanOptions { IncludeHints = false });
            Assert.Single(good.Files);
            Assert.False(good.Fails(Severity.Error));

            var only = new ScanOptions();
            only.OnlyRules.Add("PSD2002");
            Assert.All(ScriptScanner.Scan(new[] { dir }, only).AllDiagnostics, d => Assert.Equal("PSD2002", d.RuleId));
            Assert.Throws<DirectoryNotFoundException>(() => ScriptScanner.Scan(new[] { Path.Combine(dir, "missing") }));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Sarif_report_is_valid_2_1_0_with_rules_locations_and_fixes()
    {
        var dir = MakeTree();
        try
        {
            var scan = ScriptScanner.Scan(new[] { dir }, new ScanOptions { Exclude = { "old" } });
            using var doc = JsonDocument.Parse(CiReports.ToSarif(scan, "1.2.0"));
            var root = doc.RootElement;
            Assert.Equal("2.1.0", root.GetProperty("version").GetString());
            var run = root.GetProperty("runs")[0];
            var driver = run.GetProperty("tool").GetProperty("driver");
            Assert.Equal("PowerShellDebugger", driver.GetProperty("name").GetString());
            var rules = driver.GetProperty("rules").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
            Assert.Contains("PSD2002", rules);
            Assert.Equal(rules.Count, rules.Distinct().Count());
            Assert.All(driver.GetProperty("rules").EnumerateArray(), r => Assert.DoesNotContain("{", r.GetProperty("shortDescription").GetProperty("text").GetString()));
            var results = run.GetProperty("results").EnumerateArray().ToList();
            Assert.Equal(scan.AllDiagnostics.Count(), results.Count);
            foreach (var r in results)
            {
                var idx = r.GetProperty("ruleIndex").GetInt32();
                Assert.Equal(rules[idx], r.GetProperty("ruleId").GetString());
                Assert.Contains(r.GetProperty("level").GetString(), new[] { "error", "warning", "note" });
                var loc = r.GetProperty("locations")[0].GetProperty("physicalLocation");
                Assert.DoesNotContain("\\", loc.GetProperty("artifactLocation").GetProperty("uri").GetString());
                Assert.True(loc.GetProperty("region").GetProperty("startLine").GetInt32() >= 1);
            }
            var param = results.First(r => r.GetProperty("ruleId").GetString() == "PSD2002");
            Assert.Equal("sub%20dir/param.ps1", param.GetProperty("locations")[0].GetProperty("physicalLocation").GetProperty("artifactLocation").GetProperty("uri").GetString());
            var repl = param.GetProperty("fixes")[0].GetProperty("artifactChanges")[0].GetProperty("replacements")[0];
            Assert.Equal("Name", repl.GetProperty("insertedContent").GetProperty("text").GetString());   // the edit replaces the name after the dash
            Assert.StartsWith("file:", run.GetProperty("originalUriBaseIds").GetProperty("%SRCROOT%").GetProperty("uri").GetString());
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void JUnit_report_fails_only_files_at_the_threshold()
    {
        var dir = MakeTree();
        try
        {
            var scan = ScriptScanner.Scan(new[] { dir }, new ScanOptions { Exclude = { "old" } });
            var x = XDocument.Parse(CiReports.ToJUnit(scan, Severity.Error));
            var cases = x.Descendants("testcase").ToList();
            Assert.Equal(3, cases.Count);
            Assert.Equal(2, cases.Count(c => c.Element("failure") != null));
            Assert.Null(cases.Single(c => (string?)c.Attribute("name") == "good.ps1").Element("failure"));
            Assert.Equal("2", (string?)x.Root!.Attribute("failures"));

            var none = XDocument.Parse(CiReports.ToJUnit(scan, null));
            Assert.Empty(none.Descendants("failure"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Html_and_json_reports_are_self_contained_and_escaped()
    {
        var dir = MakeTree();
        try
        {
            File.WriteAllText(Path.Combine(dir, "xss.ps1"), "Write-Output \"<script>alert(1)</script>\"\nGet-Service -Nmae x\n");
            var scan = ScriptScanner.Scan(new[] { dir }, new ScanOptions { Exclude = { "old" } });
            var html = CiReports.ToHtml(scan, "1.2.0");
            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.DoesNotContain("<script", html);
            Assert.DoesNotContain("src=\"http", html);
            Assert.DoesNotContain("href=\"http", html);
            Assert.Contains("PSD2002", html);

            using var json = JsonDocument.Parse(CiReports.ToJson(scan, Severity.Warning));
            Assert.Equal(4, json.RootElement.GetProperty("totals").GetProperty("files").GetInt32());
            Assert.True(json.RootElement.GetProperty("failed").GetBoolean());
            Assert.Contains("PSD2002", CiReports.CompilerLine(scan.Files.First(f => f.RelativePath == "xss.ps1"),
                                                              scan.Files.First(f => f.RelativePath == "xss.ps1").Result.Diagnostics.First(d => d.RuleId == "PSD2002")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Rule_templates_become_generic_text()
    {
        Assert.Equal("… has no parameter …", CiReports.Generic("{command} has no parameter {param}"));
        Assert.Equal("", CiReports.Generic(null));
    }

    [Fact]
    public void Script_findings_are_attached_only_to_errors_from_that_script()
    {
        const string script = "$name = 'Spooler'\nGet-Service -Nmae $name\n";
        const string fromScript = """
            Get-Service : A parameter cannot be found that matches parameter name 'Nmae'.
            At C:\Users\Kim\Desktop\dienste.ps1:2 char:13
            + Get-Service -Nmae $name
            +             ~~~~~
                + CategoryInfo          : InvalidArgument: (:) [Get-Service], ParameterBindingException
                + FullyQualifiedErrorId : NamedParameterNotFound,Microsoft.PowerShell.Commands.GetServiceCommand
            """;
        // same file name in another folder (copied from another PC): the line is checked
        var same = ErrorTextParser.ExplainAll(fromScript, scriptText: script, scriptPath: "/home/kim/dienste.ps1");
        Assert.Contains(same[0].RelatedDiagnostics, d => d.RuleId == "PSD2002");
        // another script open: nothing from it is attached
        var other = ErrorTextParser.ExplainAll(fromScript, scriptText: script, scriptPath: "/home/kim/anderes.ps1");
        Assert.Empty(other[0].RelatedDiagnostics);
        // an unsaved script (no path) and an error without a script name never match
        Assert.Empty(ErrorTextParser.ExplainAll(fromScript, scriptText: script, scriptPath: null)[0].RelatedDiagnostics);
        Assert.False(ErrorTextParser.IsSameScript("", "/x/dienste.ps1"));
        Assert.True(ErrorTextParser.IsSameScript(@"C:\A\Dienste.PS1", "/b/dienste.ps1"));
    }

    [Theory]
    [InlineData("PSAvoidUsingCmdletAliases", "Warning", DiagnosticCategory.PotentialProblem, DiagnosticKind.Style)]
    [InlineData("PSUseApprovedVerbs", "Warning", DiagnosticCategory.PotentialProblem, DiagnosticKind.Style)]
    [InlineData("PSPossibleIncorrectComparisonWithNull", "Warning", DiagnosticCategory.PotentialProblem, DiagnosticKind.Logic)]
    [InlineData("PSUseCompatibleSyntax", "Warning", DiagnosticCategory.PotentialProblem, DiagnosticKind.Compatibility)]
    [InlineData("PSAvoidUsingPlainTextForPassword", "Warning", DiagnosticCategory.Security, DiagnosticKind.Security)]
    [InlineData("InvalidSyntax", "ParseError", DiagnosticCategory.LikelyLogicError, DiagnosticKind.Parser)]
    public void ScriptAnalyzer_findings_get_a_fitting_kind(string rule, string severity, DiagnosticCategory category, DiagnosticKind expected) =>
        Assert.Equal(expected, ScriptAnalyzerRunner.KindOf(rule, severity, category));
}
