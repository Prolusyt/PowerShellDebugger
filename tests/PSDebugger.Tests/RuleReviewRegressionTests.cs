using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Tests;

/// <summary>
/// Regression tests for the review of the logic and task rules (PSD2011–PSD7012): correct scripts that were
/// reported (often with an automatic fix that changed what the script does), crashes of the task rules,
/// and texts that were wrong for one PowerShell version or language. Every false positive has a positive
/// counterpart, so the rule still finds the real mistake.
/// </summary>
[Collection("Localization")]
public class RuleReviewRegressionTests
{
    private static AnalysisResult Analyze(string code, string? path = null) => Analyzer.Default.Analyze(code, path);
    private static List<Diagnostic> Find(string code, string ruleId, string? path = null) => Analyze(code, path).Diagnostics.Where(d => d.RuleId == ruleId).ToList();

    private static void NoInternalNotes(AnalysisResult r) =>
        Assert.True(!r.Notes.Any(n => n.StartsWith("Internal:", StringComparison.Ordinal)), string.Join("\n", r.Notes));

    private static T InEnglish<T>(Func<T> f)
    {
        var old = Loc.Language;
        Loc.Language = AppLanguage.English;
        try { return f(); }
        finally { Loc.Language = old; }
    }

    // ================================================================= PSD6010: wildcards and paths are not regular expressions

    [Fact]
    public void PSD6010_wildcard_paths_and_file_patterns_are_not_reported()
    {
        var code = "# Alle Dateien außer denen in System32 und Downloads\n"
                 + "Get-ChildItem C:\\ -Recurse -File -ErrorAction SilentlyContinue |\n"
                 + "    Where-Object { $_.FullName -notlike \"*\\System32\\*\" -and $_.FullName -notlike \"*\\Downloads\\*\" }\n"
                 + "$daten = Get-ChildItem C:\\ -Recurse | Where-Object { $_.FullName -like \"C:\\Daten\\*\" }\n"
                 + "Get-ChildItem | Where-Object { $_.Name -like \"*.*\" }\n"
                 + "Get-ChildItem | Where-Object Name -like \"Backup.*\"\n";
        Assert.Empty(Find(code, "PSD6010"));
    }

    [Fact]
    public void PSD6010_only_an_unambiguous_valid_regex_gets_a_safe_fix()
    {
        // unambiguous (anchored, \d, quantifier): safe
        Assert.True(Assert.Single(Find("Get-ChildItem | Where-Object { $_.Name -like '^\\d{8}_\\d{6}\\.jpg$' }\n", "PSD6010")).HasSafeFix);
        // a regex, but not certainly meant as one: only a suggestion
        var alt = Assert.Single(Find("Get-ChildItem | Where-Object { $_.Name -like '(jpg|png)' }\n", "PSD6010"));
        Assert.True(alt.HasFix);
        Assert.True(alt.FixIsSuggestion);
        // invalid regex: -match would fail at run time, so no automatic fix at all
        var bad = Assert.Single(Find("Get-ChildItem | Where-Object { $_.Name -like '^[0-9]+(' }\n", "PSD6010"));
        Assert.False(bad.HasFix);
    }

    // ================================================================= crashes of the task rules

    [Fact]
    public void Task_rules_do_not_crash_on_a_param_block_with_a_default_expression()
    {
        var code = "param([string]$Ordner = (Get-Location).Path)\n# Freien Speicherplatz auf C: anzeigen\n$frei = (Get-PSDrive -Name C).Used\nWrite-Host \"Freier Speicher: $([Math]::Round($frei / 1GB, 2)) GB\"\n";
        var r = Analyze(code);
        NoInternalNotes(r);
        Assert.Contains(r.Diagnostics, d => d.RuleId == "PSD5016");   // the task rules still run
    }

    [Fact]
    public void Task_rules_do_not_crash_on_huge_numbers()
    {
        NoInternalNotes(Analyze("# Tipp: (Get-Date).AddDays(-99999999999999999999)\n# Dateien der letzten Stunde, die geändert wurden\nGet-ChildItem | Where-Object { $_.LastWriteTime -gt (Get-Date).AddHours(-1) }\n"));
        NoInternalNotes(Analyze("# genau 99999999999999999999999999 GB\n$arr = 1,2,3; $arr[999999999999999999]\n"
            + "Get-ChildItem | Where-Object { $_.LastWriteTime -gt (Get-Date).AddDays(99999999999999) }\n"
            + "$x = 9223372036854775807 * 2; $y = -9223372036854775807 - 10; $z = (-9223372036854775807 - 1) / -1\n"
            + "\"x\" * 1GB | Out-File a.txt\n# Datei mit 99999999999999999999 Byte\n\"x\" * 99999999999999 | Set-Content b.txt -NoNewline\n"));
    }

    // ================================================================= fixes that changed the meaning

    [Fact]
    public void PSD5013_sort_select_sort_is_correct()
    {
        Assert.Empty(Find("# Die 10 neuesten Dateien anzeigen, nach Name sortiert\nGet-ChildItem -Path C:\\Daten -File | Sort-Object LastWriteTime -Descending | Select-Object -First 10 | Sort-Object Name\n", "PSD5013"));
        // the real mistake is still found and fixed safely
        Assert.True(Assert.Single(Find("# Die 10 größten Dateien anzeigen\nGet-ChildItem -Path C:\\Daten -File | Select-Object -First 10 | Sort-Object Length -Descending\n", "PSD5013")).HasSafeFix);
    }

    [Fact]
    public void PSD4009_length_of_a_folder_list_is_its_count()
    {
        Assert.Empty(Find("$ordner = Get-ChildItem -Path C:\\Daten -Directory\nWrite-Host \"Anzahl Ordner: $($ordner.Length)\"\n", "PSD4009"));
        // files wanted, folders listed: still found, but only as a suggestion (it changes what is listed)
        var d = Assert.Single(Find("# Alle Dateien im Ordner zählen\n$dateien = Get-ChildItem -Path C:\\Temp -Directory\nWrite-Host \"Anzahl Dateien: $($dateien.Count)\"\nforeach ($d in $dateien) { Write-Host $d.Length }\n", "PSD4009"));
        Assert.True(d.FixIsSuggestion);
    }

    [Fact]
    public void PSD4012_real_Explorer_values_are_not_typos()
    {
        var code = "# Windows 11: Widgets und Chat in der Taskleiste ausblenden\n$key = \"HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\"\n"
                 + "Set-ItemProperty -Path $key -Name TaskbarDa -Value 0\nSet-ItemProperty -Path $key -Name TaskbarMn -Value 0\n";
        Assert.Empty(Find(code, "PSD4012"));
        Assert.True(Assert.Single(Find("Set-ItemProperty -Path \"HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced\" -Name HideFileExtensions -Value 0\n", "PSD4012")).HasSafeFix);
    }

    [Fact]
    public void PSD2015_a_list_for_an_array_parameter_is_correct()
    {
        Assert.Empty(Find("Get-Process(\"notepad\",\"calc\")\nStop-Process(1234, 5678)\n", "PSD2015"));
        // a function with two parameters called like a method: still found
        Assert.Single(Find("function Addiere($a, $b) { $a + $b }\nAddiere(1, 2)\n", "PSD2015"));
    }

    [Fact]
    public void PSD7008_new_number_per_round_is_correct_when_the_loop_is_not_a_guessing_loop()
    {
        var code = "# Würfelraten: 5 Runden, pro Runde ein Tipp. Nach dem Tipp: zu klein / zu groß / richtig\nfor ($runde = 1; $runde -le 5; $runde++) {\n"
                 + "    $wurf = Get-Random -Minimum 1 -Maximum 7\n    $tipp = [int](Read-Host \"Runde $runde - dein Tipp\")\n"
                 + "    if ($tipp -lt $wurf) { \"zu klein, es war $wurf\" }\n    elseif ($tipp -gt $wurf) { \"zu groß, es war $wurf\" }\n    else { \"richtig!\" }\n}\n";
        Assert.Empty(Find(code, "PSD7008"));
        // guessing until found: still reported, as a suggestion
        var guess = "# Ratespiel: errate die Zahl zwischen 1 und 100\ndo {\n    $geheim = Get-Random -Minimum 1 -Maximum 101\n    $tipp = [int](Read-Host \"Dein Tipp\")\n"
                  + "    if ($tipp -lt $geheim) { \"zu klein\" } elseif ($tipp -gt $geheim) { \"zu groß\" }\n} until ($tipp -eq $geheim)\n";
        var d = Assert.Single(Find(guess, "PSD7008"));
        Assert.True(d.FixIsSuggestion);
    }

    // ================================================================= errors on correct code

    [Fact]
    public void PSD2016_only_Stop_Process_binds_the_first_value_to_Id()
    {
        Assert.Empty(Find("Start-Process notepad\nWait-Process notepad\nGet-Process notepad\nDebug-Process notepad -WhatIf\n", "PSD2016"));
        Assert.Equal(Severity.Error, Assert.Single(Find("Stop-Process notepad\n", "PSD2016")).Severity);
    }

    [Theory]
    [InlineData("param([int]$Maske = \"0xFF\", [int]$Groesse = \"1kb\")\n\"$Maske $Groesse\"\n")]
    [InlineData("param([int]$Start = \"\")\n\"Start: $Start\"\n")]
    [InlineData("param([int]$Anzahl = \" 12 \")\n$Anzahl\n")]
    public void PSD6002_defaults_that_PowerShell_converts_are_correct(string code) =>
        Assert.DoesNotContain(Analyze(code).Diagnostics, d => d.RuleId == "PSD6002" && d.Severity == Severity.Error);

    [Fact]
    public void PSD6002_a_default_that_cannot_be_converted_is_still_an_error()
    {
        var d = Assert.Single(Find("param([int]$Start = \"abc\")\n\"Start: $Start\"\n", "PSD6002"));
        Assert.Equal(Severity.Error, d.Severity);
    }

    // ================================================================= warnings on correct code

    [Fact]
    public void PSD4008_Name_switch_alone_is_correct()
    {
        Assert.Empty(Find("# Namen aller Textdateien im aktuellen Ordner ausgeben\nGet-ChildItem -Name *.txt\n", "PSD4008"));
        Assert.Single(Find("# Namen aller Textdateien ausgeben\n$namen = Get-ChildItem -Name *.txt\nforeach ($n in $namen) { Write-Host $n.FullName }\n", "PSD4008"));
    }

    [Fact]
    public void PSD2011_the_word_task_does_not_mean_processes()
    {
        Assert.Empty(Find("# Task 3: check whether the print spooler is running\nGet-Service -Name Spooler\n", "PSD2011"));
        Assert.Single(Find("# Anzahl der laufenden Prozesse ermitteln\n$anzahl = (Get-Service).Count\n", "PSD2011"));
    }

    [Fact]
    public void PSD4010_negated_subfolders_do_not_ask_for_Recurse()
    {
        Assert.Empty(Find("# Alle Dateien im Ordner auflisten (ohne Unterordner)\nGet-ChildItem -Path C:\\Daten -File\n", "PSD4010"));
        Assert.Empty(Find("# List all files in the folder, not recursive\nGet-ChildItem -Path C:\\Data -File\n", "PSD4010"));
        Assert.Single(Find("# Alle Dateien im Ordner und in allen Unterordnern auflisten\nGet-ChildItem -Path C:\\Daten -File\n", "PSD4010"));
    }

    [Fact]
    public void PSD6015_binary_to_hex_uses_base_2_for_the_input()
    {
        var code = "# Aufgabe: Binärzahl in Hexadezimal umwandeln\n$bin = Read-Host \"Binärzahl eingeben (wird in Hex umgewandelt)\"\nif ($bin -notmatch '^[01]+$') { exit }\n"
                 + "$zahl = [Convert]::ToInt32($bin, 2)\n$hex = [Convert]::ToString($zahl, 16)\nWrite-Host \"Hex: $hex\"\n";
        Assert.Empty(Find(code, "PSD6015"));
        Assert.Single(Find("function hex2bin {\n    param([string]$Hex)\n    $zahl = [Convert]::ToInt32($Hex, 2)\n    [Convert]::ToString($zahl, 2)\n}\nhex2bin FF\n", "PSD6015"));
    }

    [Fact]
    public void PSD6016_ordinary_words_ending_in_h_are_no_hex_suffix()
    {
        var code = "# Convert each hex number the user enters into decimal\n$hexInput = Read-Host \"Hex number\"\ntry {\n    $value = [Convert]::ToInt32($hexInput, 16)\n    Write-Host \"Decimal: $value\"\n} catch { Write-Host \"Invalid\" }\n";
        Assert.Empty(Find(code, "PSD6016"));
        Assert.Single(Find(code.Replace("Convert each hex number", "Convert hex numbers like 1Fh"), "PSD6016"));
    }

    [Fact]
    public void PSD6013_six_characters_from_the_start_are_a_month_prefix()
    {
        var code = "# Fotos wie 20251231_235959.jpg in Monatsordner (yyyyMM) sortieren\n$Quelle = \"C:\\Fotos\"\nforeach ($foto in Get-ChildItem -Path $Quelle -Filter *.jpg) {\n"
                 + "    $monatsOrdner = $foto.Name.Substring(0, 6)\n    Move-Item -Path $foto.FullName -Destination (Join-Path $Quelle $monatsOrdner)\n}\n";
        Assert.Empty(Find(code, "PSD6013"));
    }

    [Fact]
    public void PSD7008_quiz_with_several_tries_for_one_question_is_correct()
    {
        var code = "# Kopfrechnen: eine Aufgabe, drei Versuche\n$a = Get-Random -Minimum 1 -Maximum 10\n$b = Get-Random -Minimum 1 -Maximum 10\n"
                 + "for ($versuch = 1; $versuch -le 3; $versuch++) {\n    $antwort = Read-Host \"Was ist $a + $b ?\"\n    if ([int]$antwort -eq $a + $b) { Write-Host \"Richtig!\"; break }\n    Write-Host \"Leider falsch.\"\n}\n";
        Assert.Empty(Find(code, "PSD7008"));
        // five questions that are all the same: still found
        var quiz = "# Kopfrechnen: 5 Aufgaben stellen\n$a = Get-Random -Minimum 1 -Maximum 10\n$b = Get-Random -Minimum 1 -Maximum 10\nfor ($i = 1; $i -le 5; $i++) {\n"
                 + "    $antwort = Read-Host \"Was ist $a + $b ?\"\n    if ([int]$antwort -eq $a + $b) { Write-Host \"Richtig!\" } else { Write-Host \"Falsch\" }\n}\n";
        Assert.Single(Find(quiz, "PSD7008"));
    }

    [Fact]
    public void PSD7011_Refresh_in_the_loop_measures_again()
    {
        var code = "# Speicherverbrauch von Notepad überwachen\n$proc = Get-Process -Name notepad\nwhile ($true) {\n    $proc.Refresh()\n"
                 + "    if ($proc.WorkingSet64 -gt 200MB) { Write-Host \"Notepad braucht viel Speicher\" }\n    Start-Sleep -Seconds 2\n}\n";
        Assert.Empty(Find(code, "PSD7011"));
        Assert.Single(Find(code.Replace("    $proc.Refresh()\n", ""), "PSD7011"));
    }

    [Fact]
    public void PSD6018_two_parts_with_two_time_windows_are_correct()
    {
        var code = "# Teil 1: Fehler der letzten 24 Stunden anzeigen\n$seit = (Get-Date).AddHours(-24)\nGet-EventLog -LogName System -EntryType Error -After $seit\n"
                 + "# Teil 2: Warnungen der letzten 7 Tage zählen\n$woche = (Get-Date).AddDays(-7)\n(Get-EventLog -LogName System -EntryType Warning -After $woche).Count\n";
        Assert.Empty(Find(code, "PSD6018"));
        Assert.Single(Find("# Fehler der letzten 24 Stunden anzeigen\n$seit = (Get-Date).AddDays(-7)\nGet-EventLog -LogName System -EntryType Error -After $seit\n", "PSD6018"));
    }

    [Fact]
    public void PSD6022_not_modified_means_older()
    {
        Assert.Empty(Find("# Dateien löschen, die in den letzten 30 Tagen nicht geändert wurden\nGet-ChildItem C:\\Temp -File | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-30) } | Remove-Item -WhatIf\n", "PSD6022"));
        Assert.Single(Find("# Dateien anzeigen, die in den letzten 30 Tagen geändert wurden\nGet-ChildItem C:\\Temp -File | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-30) }\n", "PSD6022"));
    }

    [Theory]
    [InlineData("param([int]$Limit = 80)\n$cpu = (Get-CimInstance Win32_Processor).LoadPercentage\nif ($cpu -gt $Limit) { Write-Warning \"CPU-Last über $Limit Prozent!\" }\n")]
    [InlineData("param([int]$Max = 80)\n$cpu = (Get-CimInstance Win32_Processor).LoadPercentage\nif ($cpu -gt $Max) { Write-Warning \"CPU load exceeds $Max %\" }\n")]
    public void PSD5016_printing_the_threshold_in_a_threshold_message_is_correct(string code) =>
        Assert.Empty(Find(code, "PSD5016"));

    [Fact]
    public void PSD2014_args_of_a_script_block_belong_to_the_script_block()
    {
        var code = "function Test-Remote {\n    param([string]$Computer)\n    Invoke-Command -ComputerName $Computer -ScriptBlock { \"Pfad: $($args[0])\" } -ArgumentList \"C:\\\"\n}\nTest-Remote PC1\n";
        Assert.Empty(Find(code, "PSD2014"));
    }

    [Fact]
    public void PSD6020_thousands_separator_is_part_of_the_number()
    {
        Assert.Empty(Find("# Erzeuge eine Datei, die genau 1.000 Bytes groß ist\n\"x\" * 1000 | Set-Content -Path test.txt -NoNewline\n", "PSD6020"));
        Assert.Equal("Die Datei wird 999 Byte groß, nicht 1.000",
            Assert.Single(Find("# Erzeuge eine Datei, die genau 1.000 Bytes groß ist\n\"x\" * 999 | Set-Content -Path test.txt -NoNewline\n", "PSD6020")).Title);
    }

    [Fact]
    public void PSD2013_modules_are_not_scripts_and_the_title_names_the_real_file()
    {
        var code = "function Get-Greeting {\n    param([string]$Name)\n    \"Hallo $Name\"\n}\n";
        Assert.Empty(Find(code, "PSD2013", Path.Combine(Path.GetTempPath(), "Greeting.psm1")));
        var d = Assert.Single(Find(code, "PSD2013", Path.Combine(Path.GetTempPath(), "Begruessung.ps1")));
        Assert.StartsWith("Begruessung.ps1 ", d.Title);
    }

    [Fact]
    public void PSD6017_isType_only_for_types_that_are_never_null()
    {
        var array = "function Summe {\n    param([int[]]$Zahlen)\n    if ($Zahlen -isnot [int[]]) { return \"Keine Zahlen übergeben\" }\n    ($Zahlen | Measure-Object -Sum).Sum\n}\nSumme\n";
        Assert.Empty(Find(array, "PSD6017"));
        var d = Assert.Single(Find("function Doppelt {\n    param([int]$Zahl)\n    if ($Zahl -isnot [int]) { return \"Keine Zahl\" }\n    $Zahl * 2\n}\nDoppelt\n", "PSD6017"));
        Assert.Contains("0", d.Why);
    }

    // ================================================================= texts

    [Fact]
    public void PSD6020_encoding_text_names_the_BOM_and_the_version_difference()
    {
        var utf8 = Assert.Single(Find("# Die Datei soll genau 100 Bytes groß sein\n\"x\" * 100 | Out-File -FilePath test.txt -Encoding utf8 -NoNewline\n", "PSD6020"));
        Assert.Equal("Die Datei wird 103 Byte groß, nicht 100", utf8.Title);
        Assert.Contains("BOM", utf8.Why);
        Assert.Contains("PowerShell 7", utf8.Why);

        var plain = Assert.Single(Find("# Die Datei soll genau 100 Bytes groß sein\n\"x\" * 100 | Out-File -FilePath test.txt\n", "PSD6020"));
        Assert.Equal("Die Datei wird 206 Byte groß, nicht 100", plain.Title);
        Assert.Contains("UTF-16", plain.Why);
        Assert.Contains("5.1", plain.Why);

        var en = InEnglish(() => Assert.Single(Find("# The file must be exactly 100 bytes\n\"x\" * 100 | Out-File -FilePath test.txt -Encoding utf8 -NoNewline\n", "PSD6020")));
        Assert.Contains("UTF-8 with BOM", en.Why);
        Assert.DoesNotContain("Byte pro", en.Why);
    }

    [Fact]
    public void Inserted_fix_text_follows_the_UI_language()
    {
        var fn = "function hex2bin {\n    param([string]$hex)\n    [Convert]::ToString([Convert]::ToInt32($hex, 16), 2)\n}\n";
        Assert.Contains("# Funktion aufrufen", Assert.Single(Find(fn, "PSD2013")).Fix[0].NewText);
        Assert.Contains("# Call the function", InEnglish(() => Assert.Single(Find(fn, "PSD2013"))).Fix[0].NewText);

        var conv = "$hex = Read-Host \"Hexzahl\"\n$zahl = [Convert]::ToInt32($hex, 16)\n[Convert]::ToString($zahl, 2)\n";
        Assert.Contains("Ungültige Eingabe", Assert.Single(Find(conv, "PSD6016")).Fix[0].NewText);
        var en = InEnglish(() => Assert.Single(Find(conv, "PSD6016")));
        Assert.Contains("Invalid input", en.Fix[0].NewText);
        Assert.Equal("The script", InEnglish(() => Assert.Single(Find(fn, "PSD2013"))).Title.Split(" only")[0]);
    }

    // ================================================================= loop variables and counting loops

    [Fact]
    public void PSD6013_a_foreach_variable_is_not_the_earlier_fixed_text()
    {
        const string code = "$name = \"Max\"\nWrite-Host \"Hallo $name\"\n$namen = \"Alexander\", \"Bernhard\"\nforeach ($name in $namen) { $name.Substring(0, 5) }\n";
        Assert.Empty(Find(code, "PSD6013"));
        // positive control: the fixed text really is too short
        Assert.Single(Find("$name = \"Max\"\n$name.Substring(0, 5)\n", "PSD6013"));
    }

    [Fact]
    public void PSD7012_a_counter_walking_through_a_list_is_not_a_monitoring_loop()
    {
        const string counting = "# Dienste überwachen: Status aller Dienste aus der Liste ausgeben\n$namen = Get-Content dienste.txt\n$i = 0\nwhile ($i -lt $namen.Count) {\n    Get-Service -Name $namen[$i]\n    $i++\n}\n";
        Assert.Empty(Find(counting, "PSD7012"));
        // positive control: an endless monitoring loop without a pause
        const string monitoring = "# Dienst dauerhaft überwachen\nwhile ($true) {\n    $s = Get-Service -Name Spooler\n    if ($s.Status -ne 'Running') { Write-Warning 'gestoppt' }\n}\n";
        Assert.Single(Find(monitoring, "PSD7012"));
    }
}
