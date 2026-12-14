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

    /// <summary>Real console output keeps its colour codes; "␛" stands for the escape character.</summary>
    private static string Esc(string text) => text.Replace('␛', '\u001b');

    [Fact]
    public void Console_prompts_separate_one_line_errors_and_are_never_part_of_a_message()
    {
        const string paste = """
            PS C:\Users\me> Get-ChildItem C:\nope
            Get-ChildItem: Cannot find path 'C:\nope' because it does not exist.
            PS C:\Users\me> $x.Foo()
            InvalidOperation: You cannot call a method on a null-valued expression.
            """;
        var all = ErrorTextParser.ParseAll(paste);
        Assert.Equal(2, all.Count);
        Assert.Equal(@"Cannot find path 'C:\nope' because it does not exist.", all[0].Message);
        Assert.Equal("Get-ChildItem", all[0].CommandName);
        Assert.Equal("You cannot call a method on a null-valued expression.", all[1].Message);
        Assert.Equal("InvalidOperation", all[1].Category);
        Assert.All(all, e => Assert.DoesNotContain("PS C:", e.Message));
        Assert.Equal(new[] { "PathNotFound", "InvokeMethodOnNull" }, ErrorTextParser.ExplainAll(paste).Select(x => x.Entry?.Id));

        // without the prompts every "Command: message" line is an error of its own
        var bare = ErrorTextParser.ParseAll(string.Join("\n", paste.Split('\n').Where(l => !l.StartsWith("PS "))));
        Assert.Equal(all.Select(e => e.Message), bare.Select(e => e.Message));
    }

    // pwsh -NoProfile -Command '$x=$null<NL>$x.Foo()<NL>Get-Item /nope<NL>1/0' 2>&1 (PowerShell 7.4)
    private const string Ps7CommandLine = """
        ␛[31;1mInvalidOperation: ␛[0m
        ␛[31;1m␛[36;1mLine |␛[0m
        ␛[31;1m␛[36;1m␛[36;1m   2 | ␛[0m ␛[36;1m$x.Foo()␛[0m
        ␛[31;1m␛[36;1m␛[36;1m␛[0m␛[36;1m␛[0m␛[36;1m     | ␛[31;1m ~~~~~~~~␛[0m
        ␛[31;1m␛[36;1m␛[36;1m␛[0m␛[36;1m␛[0m␛[36;1m␛[31;1m␛[31;1m␛[36;1m     | ␛[31;1mYou cannot call a method on a null-valued expression.␛[0m
        ␛[31;1mGet-Item: ␛[0m
        ␛[31;1m␛[36;1mLine |␛[0m
        ␛[31;1m␛[36;1m␛[36;1m   3 | ␛[0m ␛[36;1mGet-Item /nope␛[0m
        ␛[31;1m␛[36;1m␛[36;1m␛[0m␛[36;1m␛[0m␛[36;1m     | ␛[31;1m ~~~~~~~~~~~~~~␛[0m
        ␛[31;1m␛[36;1m␛[36;1m␛[0m␛[36;1m␛[0m␛[36;1m␛[31;1m␛[31;1m␛[36;1m     | ␛[31;1mCannot find path '/nope' because it does not exist.␛[0m
        ␛[31;1mRuntimeException: ␛[0m
        ␛[31;1m␛[36;1mLine |␛[0m
        ␛[31;1m␛[36;1m␛[36;1m   4 | ␛[0m ␛[36;1m1/0␛[0m
        ␛[31;1m␛[36;1m␛[36;1m␛[0m␛[36;1m␛[0m␛[36;1m     | ␛[31;1m ~~~␛[0m
        ␛[31;1m␛[36;1m␛[36;1m␛[0m␛[36;1m␛[0m␛[36;1m␛[31;1m␛[31;1m␛[36;1m     | ␛[31;1mAttempted to divide by zero.␛[0m
        """;

    [Fact]
    public void PowerShell_7_grid_without_a_script_file_gives_one_error_per_header()
    {
        var text = Esc(Ps7CommandLine);
        var all = ErrorTextParser.ParseAll(text);
        Assert.Equal(3, all.Count);
        Assert.Equal(new[] { 2, 3, 4 }, all.Select(e => e.Line));
        Assert.Equal("You cannot call a method on a null-valued expression.", all[0].Message);
        Assert.Equal("Cannot find path '/nope' because it does not exist.", all[1].Message);
        Assert.Equal("Attempted to divide by zero.", all[2].Message);
        Assert.Equal("Get-Item", all[1].CommandName);
        Assert.Equal("1/0", all[2].LineText);
        Assert.All(all, e => Assert.Equal("", e.ScriptName));   // a command line, not a script file
        Assert.Equal(new[] { "InvokeMethodOnNull", "PathNotFound", "DivideByZero" }, ErrorTextParser.ExplainAll(text).Select(x => x.Entry?.Id));
    }

    // $ErrorView = 'NormalView'; & .\x.ps1 with "if ($a {" in x.ps1 (PowerShell 7.4)
    private const string ParseErrorNormalView = """
        At C:\Scripts\x.ps1:1 char:8
        + if ($a {
        +        ~
        Unexpected token '{' in expression or statement.

        At C:\Scripts\x.ps1:1 char:8
        + if ($a {
        +        ~
        Missing closing ')' after expression in 'if' statement.
        + CategoryInfo          : ParserError: (:) [], ParseException
        + FullyQualifiedErrorId : UnexpectedToken
        """;

    // $ErrorView="NormalView"; Invoke-Expression "if (`$a {" (PowerShell 7.4)
    private const string ParseErrorInvokeExpression = """
        Invoke-Expression : At line:1 char:8
        + if ($a {
        +        ~
        Unexpected token '{' in expression or statement.

        At line:1 char:8
        + if ($a {
        +        ~
        Missing closing ')' after expression in 'if' statement.

        At line:1 char:8
        + if ($a {
        +        ~
        Missing closing '}' in statement block or type definition.
        At line:1 char:26
        + $ErrorView="NormalView"; Invoke-Expression "if (`$a {"
        +                          ~~~~~~~~~~~~~~~~~~~~~~~~~~~~~
        + CategoryInfo          : ParserError: (:) [Invoke-Expression], ParseException
        + FullyQualifiedErrorId : UnexpectedToken,Microsoft.PowerShell.Commands.InvokeExpressionCommand
        """;

    [Fact]
    public void Parse_error_message_below_the_marker_line_is_found()
    {
        var e = Assert.Single(ErrorTextParser.ParseAll(ParseErrorNormalView));
        Assert.Equal("Unexpected token '{' in expression or statement.", e.Message);
        Assert.Equal(1, e.Line);
        Assert.Equal(8, e.Column);
        Assert.Equal(@"C:\Scripts\x.ps1", e.ScriptName);
        Assert.Equal("if ($a {", e.LineText);
        Assert.Equal("UnexpectedToken", e.FullyQualifiedErrorId);
        Assert.Equal("ParserError", ErrorTextParser.Explain(ParseErrorNormalView)!.Entry?.Id);

        // inside Invoke-Expression the position follows the command name
        var iex = Assert.Single(ErrorTextParser.ParseAll(ParseErrorInvokeExpression));
        Assert.Equal("Unexpected token '{' in expression or statement.", iex.Message);
        Assert.Equal("Invoke-Expression", iex.CommandName);
        Assert.Equal(1, iex.Line);
        Assert.Equal(8, iex.Column);
        Assert.Equal("if ($a {", iex.LineText);
    }

    // a script that writes "Starte Skript", "weiter" and "fertig" around two errors, piped in with 2>&1 (PowerShell 7.4)
    private const string OutputAndErrorsNormalView = """
        Starte Skript
        Get-Item : Cannot find path '/nope' because it does not exist.
        At C:\Scripts\x.ps1:2 char:1
        + Get-Item /nope
        + ~~~~~~~~~~~~~~
        + CategoryInfo          : ObjectNotFound: (/nope:String) [Get-Item], ItemNotFoundException
        + FullyQualifiedErrorId : PathNotFound,Microsoft.PowerShell.Commands.GetItemCommand
        weiter
        You cannot call a method on a null-valued expression.
        At C:\Scripts\x.ps1:4 char:1
        + $x.Foo()
        + ~~~~~~~~
        + CategoryInfo          : InvalidOperation: (:) [], RuntimeException
        + FullyQualifiedErrorId : InvokeMethodOnNull
        fertig
        """;

    private const string OutputAndErrorsConcise = """
        Starte Skript
        Get-Item: C:\Scripts\x.ps1:2
        Line |
           2 |  Get-Item /nope
             |  ~~~~~~~~~~~~~~
             | Cannot find path '/nope' because it does not exist.
        weiter
        InvalidOperation: C:\Scripts\x.ps1:4
        Line |
           4 |  $x.Foo()
             |  ~~~~~~~~
             | You cannot call a method on a null-valued expression.
        fertig
        """;

    [Fact]
    public void Console_output_between_the_errors_is_not_taken_for_an_error()
    {
        foreach (var text in new[] { OutputAndErrorsNormalView, OutputAndErrorsConcise })
        {
            var all = ErrorTextParser.ParseAll(text);
            Assert.Equal(2, all.Count);
            Assert.Equal("Cannot find path '/nope' because it does not exist.", all[0].Message);
            Assert.Equal("You cannot call a method on a null-valued expression.", all[1].Message);
            Assert.Equal(new[] { 2, 4 }, all.Select(e => e.Line));
        }

        // pwsh -Command '"Hallo"; $x.Foo(); "Ende"' 2>&1: a one-line error between output lines
        var one = Assert.Single(ErrorTextParser.ParseAll("Hallo\nInvalidOperation: You cannot call a method on a null-valued expression.\nEnde\n"));
        Assert.Equal("You cannot call a method on a null-valued expression.", one.Message);

        // a paste of only a bare message is still one error
        var german = Assert.Single(ErrorTextParser.ExplainAll("Sie können keine Methode für einen Ausdruck mit dem Wert NULL aufrufen."));
        Assert.Equal("InvokeMethodOnNull", german.Entry?.Id);
    }

    [Fact]
    public void Absurd_numbers_and_endless_lines_do_not_throw()
    {
        var e = Assert.Single(ErrorTextParser.ParseAll("Oops\nAt line:99999999999 char:1\n"));
        Assert.Equal("Oops", e.Message);
        Assert.Equal(0, e.Line);
        Assert.Equal(0, Assert.Single(ErrorTextParser.ParseAll("Get-Item: C:\\Scripts\\x.ps1:99999999999\nLine |\n 99999999999 |  Get-Item x\n")).Line);

        // CategoryRx must neither backtrack for seconds nor let its timeout escape
        var endless = string.Concat(Enumerable.Repeat("CategoryInfo : a : (", 20000));
        Assert.Null(Record.Exception(() => ErrorTextParser.ExplainAll(endless)));
        Assert.Null(Record.Exception(() => ErrorTextParser.ExplainAll("Get-Item : x\n+ " + endless + "\n+ FullyQualifiedErrorId : X")));
    }

    [Fact]
    public void Unknown_errors_mention_category_and_line_only_when_known()
    {
        var none = new RuntimeErrorExplainer();   // no entries: every error is unknown
        var bare = none.Explain(new RuntimeErrorInfo { Message = "Kaputt" });
        Assert.DoesNotContain(": .", bare.Why);
        Assert.DoesNotContain("ategor", bare.Why);   // "Category" / "Kategorie"
        Assert.DoesNotContain("  ", bare.HowToFix);  // no "line  and"

        var full = none.Explain(new RuntimeErrorInfo { Message = "Kaputt", Category = "InvalidData", Line = 7 });
        Assert.Contains(": InvalidData.", full.Why);
        Assert.Contains(" 7 ", full.HowToFix);
    }

    [Fact]
    public void A_FullyQualifiedErrorId_line_alone_is_matched_by_its_id()
    {
        const string text = "    + FullyQualifiedErrorId : PathNotFound,Microsoft.PowerShell.Commands.GetItemCommand";
        var e = ErrorTextParser.Parse(text)!;
        Assert.Equal("PathNotFound,Microsoft.PowerShell.Commands.GetItemCommand", e.FullyQualifiedErrorId);
        Assert.Equal("", e.Message);
        Assert.Equal("PathNotFound", ErrorTextParser.Explain(text)!.Entry?.Id);
        // an id without a message is not taken for the script's own "throw" (whose id is the message)
        Assert.Equal("InvokeMethodOnNull", ErrorTextParser.Explain("+ FullyQualifiedErrorId : InvokeMethodOnNull")!.Entry?.Id);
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
