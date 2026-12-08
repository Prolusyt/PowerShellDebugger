using System.Text.RegularExpressions;
using PSDebugger.Core;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

/// <summary>Targeted analyzer checks: one snippet, the rules it must and must not produce.</summary>
[Collection("Localization")]
public class AnalyzerTests
{
    private readonly ITestOutputHelper _out;
    public AnalyzerTests(ITestOutputHelper output) => _out = output;

    private AnalysisResult Run(string code)
    {
        var r = Analyzer.Default.Analyze(code.Replace("\r\n", "\n"));
        foreach (var d in r.Diagnostics) _out.WriteLine($"{d.Line}:{d.Column} {d.RuleId} {d.Severity} {d.Title} | {d.Fragment}");
        foreach (var n in r.Notes) _out.WriteLine("NOTE " + n);
        Assert.Empty(r.Notes);
        return r;
    }

    [Theory]
    // >= / <= are tokenized as a redirection followed by a Generic "=" token
    [InlineData("$a = 5\nif ($a >= 3) { 'ja' }", "PSD6003", "PSD1001")]
    [InlineData("$a = 5\nif ($a >=3) { 'ja' }", "PSD6003", "PSD1001")]
    [InlineData("$a = 5\nwhile ($a <= 3) { $a++ }", "PSD6003", "PSD1001")]
    [InlineData("$a = 5\nif ($a > 3) { 'ja' }", "PSD6003", "")]
    // follow-up noise on a line the parser could not read
    [InlineData("$y = 1,2\nforeach $x in $y { $x }", "PSD1001", "PSD2001,PSD3001")]
    // Get-Item on a file path → FileInfo (not "DirectoryInfo has no method")
    [InlineData("$f = Get-Item -Path C:\\x.txt\n$f.Delet()", "PSD5005", "")]
    // $a?.Name: '?' is part of the variable name
    [InlineData("$a = Get-Date\n$a?.Year", "PSD3002", "PSD3001")]
    // only one finding for -Parallel, no "unknown command" next to a PS7-only command
    [InlineData("1..3 | ForEach-Object -Parallel { $_ }\nTest-Json -Json '{}'", "PSD9001", "PSD2001")]
    public void Snippet(string code, string mustCsv, string mustNotCsv)
    {
        var r = Run(code);
        foreach (var id in mustCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
            Assert.Contains(r.Diagnostics, d => d.RuleId == id);
        foreach (var id in mustNotCsv.Split(',', StringSplitOptions.RemoveEmptyEntries))
            Assert.DoesNotContain(r.Diagnostics, d => d.RuleId == id);
    }

    [Fact]
    public void Greater_equal_fix_produces_valid_comparison()
    {
        var r = Run("$a = 5\nif ($a >=3) { 'ja' }");
        var d = Assert.Single(r.Diagnostics, x => x.RuleId == "PSD6003");
        Assert.Equal("if ($a -ge 3) { 'ja' }", d.CorrectedCode);
    }

    [Fact]
    public void Get_item_file_member_typo_names_fileinfo()
    {
        var d = Assert.Single(Run("$f = Get-Item -Path C:\\x.txt\n$f.Delet()").Diagnostics, x => x.RuleId == "PSD5005");
        Assert.Contains("FileInfo", d.Title);
        Assert.DoesNotContain("DirectoryInfo", d.Title);
    }

    [Fact]
    public void Parallel_reported_once_per_command()
    {
        var r = Run("1..3 | ForEach-Object -Parallel { $_ }");
        Assert.Single(r.Diagnostics, x => x.RuleId == "PSD9001" && x.Line == 1);
    }

    /// <summary>Required test areas 3 and 4: missing braces and unclosed strings, with positions.</summary>
    [Theory]
    [InlineData("function f {\n  if ($a) {\n    \"x\"\n}\n", "PSD1002", 1, 12)]
    [InlineData("foreach ($i in 1..3) {\n  $i\n", "PSD1002", 1, 22)]
    [InlineData("$s = \"Hallo\nWrite-Output $s\n", "PSD1005", 1, 6)]
    public void Missing_brace_and_unclosed_string_are_located(string code, string rule, int line, int column)
    {
        var r = Analyzer.Default.Analyze(code);
        Assert.True(r.ParseErrorCount > 0);
        var d = Assert.Single(r.Diagnostics, x => x.RuleId == rule);
        Assert.Equal(line, d.Line);
        Assert.Equal(column, d.Column);
        Assert.Equal(Severity.Error, d.Severity);
    }

    [Fact]
    public void Null_conditional_fix_uses_braces()
    {
        var d = Assert.Single(Run("$a = Get-Date\n$a?.Year").Diagnostics, x => x.RuleId == "PSD3002");
        Assert.Equal("${a}?.Year", d.CorrectedCode);
    }

    /// <summary>A corpus that triggers most rules: every title/why/fix text must have all {placeholders} filled.</summary>
    public static readonly string[] Corpus =
    {
        "if ($x -eq 1) { 'a' }\nelse if ($x -eq 2) { 'b' }",
        "if ($a == 1) then\n  'x'\nfi",
        "if ($a != 1) { 'x' }",
        "if (-not Test-Path C:\\x) { 'x' }",
        "$a = 1\nif ($a > 3) { 'x' }",
        "$a = 1\nif ($a < 3) { 'x' }",
        "$a = 1\nif ($a >= 3) { 'x' }",
        "if (($a -eq 1) { 'x' }",
        "$arr = @(1,2\n$arr[0",
        "Write-Host \"nicht zu",
        "function f {\n  'x'\n",
        "'x'\nparam($Name)",
        "Get-Servic\nGet-ChildItem -Pfad C:\\\nGet-ChildItem -P C:\\",
        "Get-Service | Where-Object { $_.Status -eq 'Runing' }",
        "Get-ChildItem -Path C:\\ -Recurse -Attributes Director",
        "Skript.ps1",
        "Get-ChildItem -Path C:\\ -File -or -Directory",
        "Get-ChildItem -Recurse:$true -File: $true",
        "Machwas\nfunction Machwas { 'x' }",
        "gci C:\\ | % { $_ }\nGet-ChildItem C:\\",
        "$Datei = 'a'\nWrite-Host $Dattei\nWrite-Host $nichtda",
        "$Ordner = 1\n$Ordnr2 = 2\n$Ordner; $Ordnr2",
        "Write-Host -$Name",
        "$a = 1\nif ($a = 2) { 'x' }",
        "$input = 1\n$args = 2",
        "Get-Content datei.txt\n$p = Get-Location\nGet-ChildItem ($p + 'x')",
        "$o = 'C:\\Users'\nGet-ChildItem ($o + 'Dokumente')",
        "Get-ChildItem C:Windows\nGet-ChildItem HKLM\\Software\nGet-ChildItem X:\\gibtsnicht",
        "Join-Path C:\\ a b",
        "Get-ChildItem C:\\ -Recurse",
        "Get-Process | Format-Table | Where-Object { $_.CPU -gt 1 }",
        "Get-Process | Where-Object { $_.Name = 'x' }",
        "Get-Process | ForEach-Object { 'x' }",
        "Get-Process | Select-Object Name | Where-Object { $_.CPU -gt 1 }",
        "Get-Process | Where-Object { $_.Nmae -eq 'x' }",
        "$_.Name",
        "$x = Write-Host 'a' | Where-Object { $_ }",
        "$p = Get-Process\n$p.Name.Length",
        "$z = Read-Host 'Zahl'\nif ($z -gt 10) { 'x' }",
        "[int]'abc'",
        "$s = 'Hallo Welt'\nif ($s -contains 'Welt') { 'x' }",
        "$s = 'x'\nif ($s -match '*.txt') { 'x' }\nif ($s -like 'abc') { 'y' }",
        "$a = 1\nif ($a -eq $null) { 'x' }",
        "Get-ChildItem | Where-Object { $_.Length -gt 500 }",
        "while ($true) { 'x' }",
        "$i = 0\nwhile ($i -lt 10) { 'x' }",
        "for ($i = 0; $i -lt 10; $i--) { 'x' }",
        "function f { return 1\n 'nie' }",
        "$liste = 1,2,3\nfor ($i = 0; $i -le $liste.Count; $i++) { $liste[$i] }",
        "$liste = 1,2,3\nfor ($i = 1; $i -lt $liste.Count; $i++) { $liste[$i] }",
        "function f { exit 1 }\nf",
        "Remove-Item C:\\Temp\\x -Recurse\nRemove-Item C:\\Temp\\y -Recurse -WhatIf\nSet-Content a.txt 'x'",
        "Stop-Service Spooler\nStop-Process -Name notepad\ntaskkill /im x.exe",
        "Set-ItemProperty -Path HKCU:\\Software\\X -Name a -Value 1",
        "Set-ExecutionPolicy Bypass\npowershell.exe -ExecutionPolicy Bypass -File x.ps1",
        "Register-ScheduledTask -TaskName x\nschtasks /create",
        "Set-MpPreference -DisableRealtimeMonitoring $true\nRestart-Computer\nnetsh advfirewall reset",
        "iex (iwr http://example.invalid/x.ps1)\nInvoke-Expression $code\n$code = 'x'",
        "Write-EventLog -LogName Application -Source MeinSkript -EventId 1 -Message x\nNew-EventLog -LogName Application -Source MeinSkript",
        "1..3 | ForEach-Object -Parallel { $_ }\nTest-Json -Json '{}'\nGet-WmiObject Win32_OperatingSystem",
        "Out-File -FilePath a.txt -InputObject 'x'",
        "$a = $b ?? 1\n$c = $a ? 1 : 2\nGet-Item x && 'ok'",
        "$a = Get-Date\n$a?.Year",
        "foreach $x in $y { $x }",
    };

    [Theory]
    [InlineData(AppLanguage.German)]
    [InlineData(AppLanguage.English)]
    public void All_placeholders_filled(AppLanguage lang)
    {
        var old = Loc.Language;
        Loc.Language = lang;
        try
        {
            var seenRules = new HashSet<string>();
            var problems = new List<string>();
            foreach (var code in Corpus)
            {
                var r = Analyzer.Default.Analyze(code);
                Assert.True(r.Notes.Count == 0, code + ": " + string.Join("; ", r.Notes));
                foreach (var d in r.Diagnostics)
                {
                    seenRules.Add(d.RuleId);
                    foreach (var (part, text) in new[] { ("title", d.Title), ("why", d.Why), ("how", d.HowToFix), ("fix", d.FixExplanation), ("intent", d.Intent) })
                    {
                        if (Regex.IsMatch(text ?? "", @"(?<!\$)\{[a-zA-Z]+\}")) problems.Add($"{d.RuleId} {part}: {text}  <= {code.Replace("\n", " ⏎ ")}");
                        if (string.IsNullOrWhiteSpace(text) && part is "title" or "why" or "how") problems.Add($"{d.RuleId} {part} empty <= {code}");
                    }
                }
            }
            _out.WriteLine("rules covered: " + seenRules.Count + " – " + string.Join(" ", seenRules.OrderBy(x => x)));
            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }
        finally { Loc.Language = old; }
    }
}
