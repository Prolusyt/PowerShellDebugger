using PSDebugger.Core.Analysis;
using PSDebugger.Core.Model;

namespace PSDebugger.Tests;

/// <summary>
/// Logic and task errors of PowerShell learners (version 1.2): scripts that parse and often even run,
/// but do not do what the task asks. Every required case is checked three ways: the mistake is found,
/// its correction (safe fix or suggestion) removes the finding without adding parse errors or new
/// errors, and the corrected code stays compatible with Windows PowerShell 5.1.
/// </summary>
public class LogicAndTaskRuleTests
{
    private static AnalysisResult Analyze(string code) => Analyzer.Default.Analyze(code);
    private static List<string> Ids(string code) => Analyze(code).Diagnostics.Select(d => d.RuleId).ToList();
    private static List<Diagnostic> Find(string code, string ruleId) => Analyze(code).Diagnostics.Where(d => d.RuleId == ruleId).ToList();

    /// <summary>
    /// Applies all corrections of one rule (also suggestions – a learner can accept them in the GUI) and
    /// re-checks the result: the finding is gone, no parse errors, no new errors and nothing that would
    /// break Windows PowerShell 5.1.
    /// </summary>
    private static string Fix(string code, string ruleId)
    {
        var before = Analyze(code);
        var ds = before.Diagnostics.Where(d => d.RuleId == ruleId).ToList();
        Assert.NotEmpty(ds);
        Assert.All(ds, d => Assert.True(d.HasFix, ruleId + " has no correction"));
        var fixedText = Analyzer.ApplyFixes(code, ds);
        Assert.NotEqual(code, fixedText);

        var after = Analyzer.Default.Analyze(fixedText, null, new AnalysisOptions { Targets = TargetVersions.PS51 });
        Assert.Equal(0, after.ParseErrorCount);
        Assert.DoesNotContain(after.Diagnostics, d => d.RuleId == ruleId);
        var errorsBefore = before.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.RuleId).ToHashSet();
        var newErrors = after.Diagnostics.Where(d => d.Severity == Severity.Error && !errorsBefore.Contains(d.RuleId)).Select(d => d.RuleId + " " + d.Title).ToList();
        Assert.True(newErrors.Count == 0, "the correction adds errors: " + string.Join("; ", newErrors));
        Assert.DoesNotContain(after.Diagnostics, d => d.Category == DiagnosticCategory.Compatibility && d.Severity is Severity.Error or Severity.Warning);
        return fixedText.Replace("\r\n", "\n");
    }

    // ================================================================= 1. Get-Service instead of Get-Process

    [Fact]
    public void T01_Get_Service_for_a_process_task_is_reported_as_a_suggestion()
    {
        var code = "# Anzahl der laufenden Prozesse ermitteln\n$anzahl = (Get-Service).Count\nWrite-Host \"Es laufen $anzahl Prozesse.\"\n";
        var d = Assert.Single(Find(code, "PSD2011"));
        Assert.Equal(DiagnosticKind.TaskDeviation, d.Kind);
        Assert.True(d.FixIsSuggestion);          // the task text decides – never applied blindly
        Assert.False(d.HasSafeFix);
        Assert.Contains("(Get-Process).Count", Fix(code, "PSD2011"));
    }

    // ================================================================= 2. Used instead of Free

    [Fact]
    public void T02_Used_for_free_space_is_reported_and_fixed()
    {
        var code = "# Freien Speicherplatz auf C: anzeigen\n$frei = (Get-PSDrive -Name C).Used\nWrite-Host \"Freier Speicher: $([Math]::Round($frei / 1GB, 2)) GB\"\n";
        Assert.Single(Find(code, "PSD5016"));
        Assert.Contains("(Get-PSDrive -Name C).Free", Fix(code, "PSD5016"));
    }

    // ================================================================= 3. -Directory instead of -File

    [Fact]
    public void T03_Directory_switch_for_files_is_reported_and_fixed()
    {
        var code = "# Alle Dateien im Ordner zählen\n$dateien = Get-ChildItem -Path C:\\Temp -Directory\nWrite-Host \"Anzahl Dateien: $($dateien.Count)\"\nforeach ($d in $dateien) { Write-Host $d.Length }\n";
        Assert.Single(Find(code, "PSD4009"));
        Assert.Contains("Get-ChildItem -Path C:\\Temp -File", Fix(code, "PSD4009"));
    }

    // ================================================================= 4. -like instead of -match

    [Fact]
    public void T04_Like_with_a_regular_expression_is_fixed_to_match()
    {
        var code = "Get-ChildItem -Path C:\\Bilder -File | Where-Object { $_.Name -like '^\\d{8}_\\d{6}' }\n";
        var d = Assert.Single(Find(code, "PSD6010"));
        Assert.True(d.HasSafeFix);
        Assert.Contains("$_.Name -match '^\\d{8}_\\d{6}'", Fix(code, "PSD6010"));
        // the older wildcard rules do not report the same spot a second time
        Assert.DoesNotContain("PSD6005", Ids(code));
        Assert.DoesNotContain("PSD6006", Ids(code));
    }

    // ================================================================= 5. FullName instead of Name and vice versa

    [Fact]
    public void T05a_Name_as_a_path_for_Move_Item_is_fixed_to_FullName()
    {
        var code = "Get-ChildItem -Path C:\\Bilder -File | ForEach-Object { Move-Item -Path $_.Name -Destination C:\\Ziel }\n";
        Assert.Contains("Move-Item -Path $_.FullName", Fix(code, "PSD5016"));
    }

    [Fact]
    public void T05b_Anchored_file_name_pattern_on_FullName_is_fixed_to_Name()
    {
        var code = "Get-ChildItem -Path C:\\Bilder -File | Where-Object { $_.FullName -match '^\\d{8}_\\d{6}\\.jpg$' }\n";
        Assert.Single(Find(code, "PSD6011"));
        Assert.Contains("$_.Name -match", Fix(code, "PSD6011"));
    }

    // ================================================================= 6. -ExpandProperty with several properties

    [Fact]
    public void T06_ExpandProperty_with_two_properties_is_reported()
    {
        var code = "Get-ChildItem -Path C:\\Temp -File | Select-Object -ExpandProperty FullName, Length\n";
        var d = Assert.Single(Find(code, "PSD5011"));
        Assert.Equal(Severity.Error, d.Severity);
        Assert.True(d.FixIsSuggestion);          // -Property FullName, Length or only -ExpandProperty FullName: the learner decides
        Assert.Contains("Select-Object -Property FullName, Length", Fix(code, "PSD5011"));
    }

    // ================================================================= 7. $_ outside of a pipeline

    [Fact]
    public void T07_Dollar_underscore_outside_a_pipeline_is_reported_without_a_blind_fix()
    {
        var code = "$dateien = Get-ChildItem -Path C:\\Temp -File\nWrite-Host \"Datei: $($_.FullName)\"\n";
        var d = Assert.Single(Find(code, "PSD5006"));
        Assert.False(d.HasSafeFix);              // several corrections are possible ($datei, a loop, ...) – none is chosen blindly
    }

    // ================================================================= 8. wrong Substring indices

    [Fact]
    public void T08_Substring_lengths_of_a_timestamp_are_corrected()
    {
        var code = "$name = \"20251231_235959.jpg\"\n$jahr = $name.Substring(0, 4)\n$monat = $name.Substring(4, 6)\n$tag = $name.Substring(6, 8)\n";
        Assert.Equal(2, Find(code, "PSD6013").Count);
        var f = Fix(code, "PSD6013");
        Assert.Contains("$jahr = $name.Substring(0, 4)", f);
        Assert.Contains("$monat = $name.Substring(4, 2)", f);
        Assert.Contains("$tag = $name.Substring(6, 2)", f);
    }

    [Fact]
    public void T08b_Substring_beyond_the_end_of_a_fixed_text_is_an_error()
    {
        var d = Assert.Single(Find("$t = \"Hallo\"\n$t.Substring(2, 10)\n", "PSD6013"));
        Assert.Equal(Severity.Error, d.Severity);
    }

    // ================================================================= 9. wrong random number limits

    [Fact]
    public void T09_Random_upper_limit_and_swapped_limits_are_fixed()
    {
        var code = "# Zufallszahl von 1 bis 10\n$zahl = Get-Random -Minimum 1 -Maximum 10\n$x = Get-Random -Minimum 20 -Maximum 5\n";
        Assert.Contains("PSD6009", Ids(code));
        var swapped = Assert.Single(Find(code, "PSD6019"));
        Assert.Equal(Severity.Error, swapped.Severity);
        Assert.Contains("Get-Random -Minimum 5 -Maximum 20", Fix(code, "PSD6019"));
        Assert.Contains("Get-Random -Minimum 1 -Maximum 11", Fix(code, "PSD6009"));
    }

    [Fact]
    public void T09b_Swap_without_a_helper_variable_is_fixed()
    {
        var code = "$a = 1\n$b = 2\n$a = $b\n$b = $a\n\"$a $b\"\n";
        Assert.Contains("$a, $b = $b, $a", Fix(code, "PSD3008"));
    }

    // ================================================================= 10. variable update at the wrong position in a loop

    [Fact]
    public void T10_Secret_number_drawn_inside_the_guessing_loop_is_moved_before_it()
    {
        var code = "# Ratespiel: Zahl zwischen 1 und 100 erraten\ndo {\n    $geheim = Get-Random -Minimum 1 -Maximum 101\n    $tipp = [int](Read-Host \"Dein Tipp\")\n    if ($tipp -lt $geheim) { \"Zu klein\" } elseif ($tipp -gt $geheim) { \"Zu groß\" }\n} while ($tipp -ne $geheim)\n";
        var d = Assert.Single(Find(code, "PSD7008"));
        Assert.Equal(DiagnosticKind.Logic, d.Kind);
        var f = Fix(code, "PSD7008");
        Assert.True(f.IndexOf("$geheim = Get-Random", StringComparison.Ordinal) < f.IndexOf("do {", StringComparison.Ordinal));
    }

    // ================================================================= 11. wrong start index for the log file

    [Fact]
    public void T11_Accumulated_last_line_is_fixed_to_the_line_count()
    {
        var code = "$lastline = 0\nwhile ($true) {\n    $lines = Get-Content -Path C:\\Logs\\app.log\n    for ($i = $lastline; $i -lt $lines.Length; $i++) {\n        if ($lines[$i] -match 'ERROR') { Write-Host \"Fehler: $($lines[$i])\" }\n    }\n    $lastline = $lastline + $lines.Length\n    Start-Sleep -Seconds 5\n}\n";
        Assert.Single(Find(code, "PSD7009"));
        Assert.Contains("    $lastline = $lines.Length\n", Fix(code, "PSD7009"));
    }

    [Fact]
    public void T11b_Last_line_that_is_never_updated_is_reported()
    {
        var code = "$lastline = 0\nwhile ($true) {\n    $lines = Get-Content -Path C:\\Logs\\app.log\n    for ($i = $lastline; $i -lt $lines.Count; $i++) { $lines[$i] }\n    Start-Sleep -Seconds 5\n}\n";
        Assert.Contains("PSD7009", Ids(code));
    }

    // ================================================================= 12. wrong registry values

    [Fact]
    public void T12_Text_value_for_HideFileExt_is_an_error_and_explorer_exe_is_fixed()
    {
        var code = "Set-ItemProperty -Path 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced' -Name HideFileExt -Value \"nein\"\nStop-Process -Name explorer.exe\n";
        var value = Find(code, "PSD4012").Single(d => d.Line == 1);
        Assert.Equal(Severity.Error, value.Severity);
        Assert.False(value.HasFix);              // 0 or 1? The learner has to decide.
        Assert.Contains("Stop-Process -Name explorer\n", Fix(code, "PSD2016"));
    }

    [Fact]
    public void T12b_Explorer_restart_is_a_security_note_and_never_runs()
    {
        var code = "Set-ItemProperty -Path 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced' -Name HideFileExt -Value 0\nStop-Process -Name explorer\n";
        var restart = Find(code, "PSD4012").Single(d => d.Line == 2);
        Assert.Equal(DiagnosticKind.Security, restart.Kind);
        Assert.False(restart.HasSafeFix);
        // with -WhatIf it is only a test – no warning about the restart
        Assert.DoesNotContain(Find(code.Replace("explorer\n", "explorer -WhatIf\n"), "PSD4012"), d => d.Line == 2);
    }

    [Fact]
    public void T12c_Misspelled_value_name_and_wrong_key_are_reported()
    {
        Assert.Contains("PSD4012", Ids("Set-ItemProperty -Path 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced' -Name HideFileExtension -Value 1 -WhatIf\n"));
        Assert.Contains("PSD4012", Ids("Set-ItemProperty -Path 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer' -Name HideFileExt -Value 1 -WhatIf\n"));
    }

    // ================================================================= 13. missing -PassThru

    [Fact]
    public void T13_Out_GridView_without_PassThru_before_Stop_Process_is_fixed()
    {
        var code = "Get-Process | Out-GridView -Title \"Prozess wählen\" | Stop-Process -WhatIf\n";
        Assert.Single(Find(code, "PSD5014"));
        Assert.Contains("Out-GridView -PassThru -Title", Fix(code, "PSD5014"));
    }

    // ================================================================= 14. wrong pipeline order

    [Fact]
    public void T14_Select_First_before_Sort_is_swapped()
    {
        var code = "# Die zehn größten Dateien\nGet-ChildItem -Path C:\\Temp -File | Select-Object -First 10 | Sort-Object Length -Descending\n";
        Assert.Single(Find(code, "PSD5013"));
        Assert.Contains("| Sort-Object Length -Descending | Select-Object -First 10", Fix(code, "PSD5013"));
    }

    // ================================================================= 15. missing error handling for conversions

    [Fact]
    public void T15_Conversion_of_a_parameter_without_try_is_wrapped()
    {
        var code = "param([string]$hex = \"FF\")\n$zahl = [Convert]::ToInt32($hex, 16)\n[Convert]::ToString($zahl, 2)\n";
        var d = Assert.Single(Find(code, "PSD6016"));
        Assert.Equal(Severity.Information, d.Severity);
        Assert.True(d.FixIsSuggestion);
        var f = Fix(code, "PSD6016");
        Assert.Contains("try {", f);
        Assert.Contains("catch {", f);
    }

    [Fact]
    public void T15b_Comparison_with_NaN_is_fixed_to_IsNaN()
    {
        var code = "$x = [double]::NaN\nif ($x -eq [double]::NaN) { 'keine Zahl' }\n";
        Assert.Contains("[double]::IsNaN($x)", Fix(code, "PSD6016"));
    }

    // ================================================================= 16. wrong number base

    [Fact]
    public void T16_Base_2_for_a_hex_parameter_is_fixed_to_16()
    {
        var code = "param([string]$hex = \"FF\")\ntry { $zahl = [Convert]::ToInt32($hex, 2) } catch { return \"NaN\" }\n[Convert]::ToString($zahl, 16)\n";
        Assert.Single(Find(code, "PSD6015"));
        Assert.Contains("[Convert]::ToInt32($hex, 16)", Fix(code, "PSD6015"));
    }

    [Fact]
    public void T16b_Unsupported_base_is_an_error()
    {
        var d = Assert.Single(Find("[Convert]::ToInt32('12', 3)\n", "PSD6015"));
        Assert.Equal(Severity.Error, d.Severity);
    }

    // ================================================================= 17. wrong time formats

    [Fact]
    public void T17_Minutes_and_months_mixed_up_in_a_format_are_fixed()
    {
        var code = "$stempel = Get-Date -Format \"yyyy-mm-dd_HH-MM-ss\"\n";
        Assert.Contains("Get-Date -Format \"yyyy-MM-dd_HH-mm-ss\"", Fix(code, "PSD6014"));
    }

    [Fact]
    public void T17b_Format_strings_of_ToString_are_checked_too()
    {
        Assert.Contains("PSD6014", Ids("(Get-Date).ToString(\"dd.mm.yyyy\")\n"));
        Assert.DoesNotContain("PSD6014", Ids("(Get-Date).ToString(\"dd.MM.yyyy HH:mm\")\n"));
    }

    // ================================================================= 18. wrong file size and encoding

    [Fact]
    public void T18_File_of_exactly_one_MiB_gets_encoding_and_no_newline()
    {
        var code = "# Datei mit genau 1 MiB erzeugen\n\"A\" * 1MB | Out-File -FilePath C:\\Temp\\test.txt\n";
        var d = Assert.Single(Find(code, "PSD6020"));
        Assert.True(d.FixIsSuggestion);
        Assert.Contains("Out-File -FilePath C:\\Temp\\test.txt -Encoding ascii -NoNewline", Fix(code, "PSD6020"));
    }

    // ================================================================= 19. repeated registration of an event log source

    [Fact]
    public void T19_New_EventLog_inside_a_loop_is_moved_before_it_with_a_check()
    {
        var code = "while ($true) {\n    $cpuLoad = (Get-CimInstance -ClassName Win32_Processor).LoadPercentage\n    if ($cpuLoad -gt 80) {\n        New-EventLog -LogName Application -Source \"CPUMonitor\"\n        Write-EventLog -LogName Application -Source \"CPUMonitor\" -EventId 1000 -EntryType Warning -Message \"CPU: $cpuLoad\"\n    }\n    Start-Sleep -Seconds 5\n}\n";
        Assert.Single(Find(code, "PSD7010"));
        var f = Fix(code, "PSD7010");
        Assert.StartsWith("if (-not [System.Diagnostics.EventLog]::SourceExists(\"CPUMonitor\")) {\n    New-EventLog", f);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(f, "New-EventLog"));
    }

    [Fact]
    public void T19b_CPU_load_measured_only_once_before_the_loop_is_reported()
    {
        var code = "$last = (Get-CimInstance -ClassName Win32_Processor).LoadPercentage\nwhile ($true) {\n    if ($last -gt 80) { Write-Host \"CPU: $last\" }\n    Start-Sleep -Seconds 5\n}\n";
        Assert.Single(Find(code, "PSD7011"));
        var f = Fix(code, "PSD7011");
        Assert.True(f.IndexOf("Get-CimInstance", StringComparison.Ordinal) > f.IndexOf("while", StringComparison.Ordinal));
    }

    // ================================================================= 20. function instead of a standalone script

    [Fact]
    public void T20_Script_that_only_defines_a_function_gets_a_call()
    {
        var code = "# Skript hex2bin.ps1 mit Parameter $hex\nfunction hex2bin {\n    param([string]$hex)\n    [Convert]::ToString([Convert]::ToInt32($hex, 16), 2)\n}\n";
        var d = Assert.Single(Find(code, "PSD2013"));
        Assert.True(d.FixIsSuggestion);
        Assert.EndsWith("hex2bin @args\n", Fix(code, "PSD2013"));
    }

    [Fact]
    public void T20b_Args_next_to_a_param_block_is_replaced_by_the_parameter()
    {
        var code = "param([string]$Hex)\n[Convert]::ToInt32($args[0], 16)\n";
        Assert.Contains("[Convert]::ToInt32($Hex, 16)", Fix(code, "PSD2014"));
    }

    [Fact]
    public void T20c_Method_style_call_of_a_function_is_fixed()
    {
        var code = "function Addiere($a, $b) { $a + $b }\nAddiere(1, 2)\n";
        Assert.Contains("Addiere 1 2", Fix(code, "PSD2015"));
    }

    // ================================================================= more cases from the exercise sheets

    [Fact]
    public void Name_switch_returns_strings_without_FullName()
    {
        var code = "$dateien = Get-ChildItem -Path C:\\Temp -Name\nforeach ($d in $dateien) { Write-Host $d.FullName $d.Length }\n";
        Assert.Equal("$dateien = Get-ChildItem -Path C:\\Temp\n", Fix(code, "PSD4008").Split('\n')[0] + "\n");
    }

    [Fact]
    public void Threshold_printed_instead_of_the_measured_value_is_reported()
    {
        var code = "param([int]$threshold = 80)\n$cpuLoad = (Get-CimInstance Win32_Processor).LoadPercentage\nif ($cpuLoad -gt $threshold) { Write-Host \"CPU-Auslastung: $threshold%\" }\n";
        Assert.Contains("\"CPU-Auslastung: $cpuLoad%\"", Fix(code, "PSD5016"));
    }

    [Fact]
    public void Type_test_of_a_typed_parameter_is_reported()
    {
        Assert.Contains("PSD6017", Ids("param([int]$threshold = 80)\nif ($threshold -isnot [int]) { Write-Host \"Bitte eine Zahl eingeben\"; exit }\n"));
    }

    [Fact]
    public void Extension_with_a_dot_in_a_wildcard_is_fixed()
    {
        var code = "param([string]$Extension = \".jpg\")\nGet-ChildItem -Path C:\\Bilder -Filter \"*.$Extension\"\n";
        Assert.Contains("-Filter \"*$Extension\"", Fix(code, "PSD4011"));
    }

    [Fact]
    public void Process_name_with_exe_and_wrong_event_log_name_are_fixed()
    {
        Assert.Contains("Get-Process -Name notepad\n", Fix("Get-Process -Name notepad.exe\n", "PSD2016"));
        Assert.Contains("-LogName Application", Fix("Get-EventLog -LogName Anwendung -Newest 5\n", "PSD2017"));
    }

    [Fact]
    public void Unknown_Win32_class_is_fixed_to_the_known_one()
    {
        Assert.Contains("Win32_Processor", Fix("Get-CimInstance -ClassName Win32_Prozessor\n", "PSD2012"));
    }

    // ================================================================= correct scripts: no false alarms

    public static IEnumerable<object[]> CorrectScripts() => new[]
    {
        "# Anzahl der laufenden Prozesse ermitteln\n$anzahl = (Get-Process).Count\nWrite-Host \"Es laufen $anzahl Prozesse.\"\n",
        "# Alle Dienste anzeigen, die laufen\nGet-Service | Where-Object Status -eq 'Running'\n",
        "# Freien Speicherplatz auf C: anzeigen\n$frei = (Get-PSDrive -Name C).Free\n\"Frei: $([Math]::Round($frei / 1GB, 2)) GB\"\n",
        "# Alle Ordner zählen\n(Get-ChildItem -Path C:\\Temp -Directory).Count\n",
        "Get-ChildItem -Path C:\\Bilder -File | Where-Object { $_.Name -like '*.jpg' }\n",
        "Get-ChildItem -Path C:\\Bilder -File | Where-Object { $_.Name -match '^\\d{8}_\\d{6}\\.jpg$' }\n",
        "Get-ChildItem -Path C:\\Bilder -File | Where-Object { $_.FullName -match 'Urlaub' }\n",
        "Get-ChildItem -Path C:\\Bilder -File | ForEach-Object { Move-Item -Path $_.FullName -Destination C:\\Ziel -WhatIf }\n",
        "Get-ChildItem -Path C:\\Temp -File | Select-Object -ExpandProperty FullName\n",
        "Get-ChildItem -Path C:\\Temp -File | ForEach-Object { \"Datei: $($_.FullName)\" }\n",
        "$name = \"20251231_235959.jpg\"\n$jahr = $name.Substring(0, 4)\n$monat = $name.Substring(4, 2)\n$tag = $name.Substring(6, 2)\n",
        "# Zufallszahl von 1 bis 10\n$zahl = Get-Random -Minimum 1 -Maximum 11\n",
        "$a = 1\n$b = 2\n$a, $b = $b, $a\n\"$a $b\"\n",
        "$h = $a\n$a = $b\n$b = $h\n",
        "# Ratespiel\n$geheim = Get-Random -Minimum 1 -Maximum 101\ndo {\n    $tipp = [int](Read-Host \"Dein Tipp\")\n} while ($tipp -ne $geheim)\n",
        "# Würfeln: 5 Würfe\nfor ($i = 1; $i -le 5; $i++) {\n    $wurf = Get-Random -Minimum 1 -Maximum 7\n    \"Wurf ${i}: $wurf\"\n}\n",
        "$lastline = 0\nwhile ($true) {\n    $lines = @(Get-Content -Path C:\\Logs\\app.log)\n    for ($i = $lastline; $i -lt $lines.Count; $i++) { $lines[$i] }\n    $lastline = $lines.Count\n    Start-Sleep -Seconds 5\n}\n",
        "Set-ItemProperty -Path 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced' -Name HideFileExt -Value 0 -Type DWord -WhatIf\nStop-Process -Name explorer -WhatIf\n",
        "Get-ItemPropertyValue -Path 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced' -Name HideFileExt\n",
        "Get-Process | Out-GridView -PassThru -Title \"Prozess wählen\" | Stop-Process -WhatIf\n",
        "Get-Process | Out-GridView -Title \"Nur anzeigen\"\n",
        "Get-ChildItem -Path C:\\Temp -File | Sort-Object Length -Descending | Select-Object -First 10\n",
        "param([string]$hex = \"FF\")\ntry { $zahl = [Convert]::ToInt32($hex, 16) } catch { return }\n[Convert]::ToString($zahl, 2)\n",
        "[Convert]::ToString(255, 2)\n[Convert]::ToInt32('ff', 16)\n",
        "$stempel = Get-Date -Format \"yyyy-MM-dd_HH-mm-ss\"\n(Get-Date).ToString('dd.MM.yyyy')\n",
        "# Datei mit genau 1 MiB erzeugen\n\"A\" * 1MB | Out-File -FilePath C:\\Temp\\test.txt -Encoding ascii -NoNewline\n",
        "\"Hallo\" | Out-File -FilePath C:\\Temp\\gruss.txt\n",
        "$quelle = 'CPUMonitor'\nif (-not [System.Diagnostics.EventLog]::SourceExists($quelle)) { New-EventLog -LogName Application -Source $quelle }\nwhile ($true) {\n    $last = (Get-CimInstance -ClassName Win32_Processor).LoadPercentage\n    if ($last -gt 80) { Write-EventLog -LogName Application -Source $quelle -EventId 1000 -EntryType Warning -Message \"CPU: $last\" }\n    Start-Sleep -Seconds 5\n}\n",
        "function hex2bin {\n    param([string]$hex)\n    [Convert]::ToString([Convert]::ToInt32($hex, 16), 2)\n}\nhex2bin FF\n",
        "# Bibliothek, wird mit . .\\Tools.ps1 eingebunden\nfunction Get-Doppelt($x) { 2 * $x }\n",
        "function yes { while ($true) { if ($args.Count) { $args } else { 'y' } } }\nyes\n",
        "param([string]$Extension = \".jpg\")\nGet-ChildItem -Path C:\\Bilder -Filter \"*$Extension\"\n",
        "Get-ChildItem -Path C:\\Bilder -File | Where-Object Extension -eq '.jpg'\n",
        "param([int]$threshold = 80)\n$cpuLoad = (Get-CimInstance Win32_Processor).LoadPercentage\nif ($cpuLoad -gt $threshold) { Write-Host \"CPU-Auslastung: $cpuLoad% (Grenze: $threshold%)\" }\n",
        "Get-Process -Name notepad -ErrorAction SilentlyContinue\nGet-EventLog -LogName Application -Newest 5 -EntryType Error\n",
        "Get-CimInstance -ClassName Win32_LogicalDisk | Select-Object DeviceID, FreeSpace\n",
    }.Select(s => new object[] { s });

    private static readonly string[] NewRules =
    {
        "PSD2011", "PSD2012", "PSD2013", "PSD2014", "PSD2015", "PSD2016", "PSD2017", "PSD3008", "PSD3009", "PSD3010",
        "PSD4008", "PSD4009", "PSD4010", "PSD4011", "PSD4012", "PSD5011", "PSD5012", "PSD5013", "PSD5014", "PSD5016", "PSD5017",
        "PSD6010", "PSD6011", "PSD6012", "PSD6013", "PSD6014", "PSD6015", "PSD6016", "PSD6017", "PSD6018", "PSD6019", "PSD6020", "PSD6022",
        "PSD7008", "PSD7009", "PSD7010", "PSD7011", "PSD7012",
    };

    [Theory]
    [MemberData(nameof(CorrectScripts))]
    public void Correct_scripts_do_not_trigger_the_new_rules(string code)
    {
        var result = Analyze(code);
        Assert.Equal(0, result.ParseErrorCount);
        // notes (Information) such as "an invalid input stops the script" are allowed – errors and warnings are not
        var hits = result.Diagnostics.Where(d => NewRules.Contains(d.RuleId) && d.Severity is Severity.Error or Severity.Warning)
            .Select(d => $"{d.Line}: {d.RuleId} {d.Severity} {d.Title}").ToList();
        Assert.True(hits.Count == 0, string.Join("; ", hits));
    }

    // ================================================================= several mistakes in one script

    [Fact]
    public void A_photo_script_with_four_mistakes_reports_all_of_them()
    {
        var code = string.Join("\n",
            "# Die 10 neuesten Fotos (Dateien) nach Datum umbenennen",
            "param([string]$Extension = \".jpg\")",
            "$fotos = Get-ChildItem -Path C:\\Bilder -Directory -Filter \"*.$Extension\" |",
            "    Where-Object { $_.Name -like '^\\d{8}_\\d{6}' } |",
            "    Select-Object -First 10 | Sort-Object LastWriteTime -Descending",
            "foreach ($foto in $fotos) {",
            "    $jahr = $foto.Name.Substring(0, 4)",
            "    $monat = $foto.Name.Substring(4, 6)",
            "    Rename-Item -Path $foto.FullName -NewName \"$jahr-$monat-$($foto.Name)\" -WhatIf",
            "}", "");
        var ids = Ids(code);
        foreach (var id in new[] { "PSD4009", "PSD4011", "PSD6010", "PSD5013", "PSD6013" })
            Assert.Contains(id, ids);

        // applying every correction (safe ones and suggestions) gives a clean, parseable script
        var all = Analyze(code).Diagnostics.Where(d => d.HasFix && NewRules.Contains(d.RuleId)).ToList();
        var fixedText = Analyzer.ApplyFixes(code, all);
        var after = Analyze(fixedText);
        Assert.Equal(0, after.ParseErrorCount);
        Assert.DoesNotContain(after.Diagnostics, d => NewRules.Contains(d.RuleId) && d.Severity is Severity.Error or Severity.Warning);
        Assert.Contains("-File", fixedText);
        Assert.Contains("-match", fixedText);
        Assert.Contains("Substring(4, 2)", fixedText);
    }

    [Fact]
    public void A_monitoring_script_with_four_mistakes_reports_all_of_them()
    {
        var code = string.Join("\n",
            "# Überwacht die CPU-Last und schreibt bei mehr als 80 Prozent ins Ereignisprotokoll",
            "$last = (Get-CimInstance -ClassName Win32_Prozessor).LoadPercentage",
            "while ($true) {",
            "    if ($last -gt 80) {",
            "        New-EventLog -LogName Anwendung -Source 'CPUMonitor'",
            "        Write-EventLog -LogName Anwendung -Source 'CPUMonitor' -EventId 1000 -EntryType Warnung -Message \"CPU: $last\"",
            "    }",
            "    Start-Sleep -Seconds 5",
            "}", "");
        var ids = Ids(code);
        foreach (var id in new[] { "PSD2012", "PSD2017", "PSD7010", "PSD7011" })
            Assert.Contains(id, ids);
    }

    [Fact]
    public void Fix_all_applies_only_safe_corrections_and_leaves_suggestions_open()
    {
        var code = "# Anzahl der laufenden Prozesse ermitteln\n$anzahl = (Get-Service).Count\nGet-ChildItem -Path C:\\Temp -File | Where-Object { $_.Name -like '^\\d{8}' } | Select-Object -ExpandProperty FullName, Length\n";
        var result = Analyze(code);
        var safe = result.Diagnostics.Where(d => d.HasSafeFix).ToList();
        Assert.Contains(safe, d => d.RuleId == "PSD6010");
        Assert.DoesNotContain(safe, d => d.RuleId == "PSD2011");     // the task text decides
        Assert.DoesNotContain(safe, d => d.RuleId == "PSD5011");     // one property or both? Two possible corrections
        var fixedText = Analyzer.ApplyFixes(code, safe);
        Assert.Contains("Get-Service", fixedText);
        Assert.Contains("-match", fixedText);
        Assert.Contains("-ExpandProperty FullName, Length", fixedText);
    }

    // ================================================================= safety

    [Fact]
    public void Findings_on_a_line_that_changes_the_system_carry_a_safety_note()
    {
        var code = "Stop-Process -Name explorer.exe\n";
        var d = Assert.Single(Find(code, "PSD2016"));
        Assert.False(string.IsNullOrWhiteSpace(d.SafetyNote));
        Assert.True(string.IsNullOrEmpty(Assert.Single(Find("Get-Process -Name notepad.exe\n", "PSD2016")).SafetyNote));
    }

    [Fact]
    public void Analysing_a_destructive_script_never_runs_it()
    {
        var dir = Path.Combine(Path.GetTempPath(), "psd-logic-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "bleibt.txt");
        File.WriteAllText(file, "x");
        try
        {
            var code = $"Remove-Item -Path '{file}' -Force\nSet-ItemProperty -Path 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced' -Name HideFileExt -Value 1\nStop-Process -Name explorer\n";
            var result = Analyze(code);
            Assert.Contains(result.Diagnostics, d => d.Kind == DiagnosticKind.Security);
            Assert.True(File.Exists(file));
        }
        finally { Directory.Delete(dir, true); }
    }

    // ================================================================= a correction must not break working code

    [Fact]
    public void Value_after_a_misspelled_parameter_is_not_treated_as_positional()
    {
        // -Nmae Spooler: Spooler belongs to the misspelled -Name – no second "-Name" may be offered
        var ds = Analyze("Get-Service -Nmae Spooler\n").Diagnostics;
        Assert.Contains(ds, d => d.RuleId == "PSD2002");
        Assert.DoesNotContain(ds, d => d.RuleId == "PSD2010" && d.Fix.Any(e => e.NewText.Contains("-Name")));
        Assert.Equal("Get-Service -Name Spooler\n", Analyzer.ApplyFixes("Get-Service -Nmae Spooler\n", ds.Where(d => d.HasFix)));
        // after a misspelled switch the value stays positional (-Recurse takes no value)
        Assert.Contains(Analyze("Get-ChildItem -Recurce C:\\Temp\n").Diagnostics, d => d.RuleId == "PSD2010");
    }

    // ================================================================= every new rule is described in both languages

    [Fact]
    public void Every_new_rule_has_german_and_english_texts_and_a_kind()
    {
        foreach (var id in NewRules)
        {
            Assert.True(RuleCatalog.Default.Rules.TryGetValue(id, out var rule), id + " missing in rules.json");
            Assert.False(string.IsNullOrWhiteSpace(rule!.Title.De), id);
            Assert.False(string.IsNullOrWhiteSpace(rule.Title.En), id);
            Assert.False(string.IsNullOrWhiteSpace(rule.Why.De), id);
            Assert.False(string.IsNullOrWhiteSpace(rule.HowToFix.De), id);
        }
    }
}
