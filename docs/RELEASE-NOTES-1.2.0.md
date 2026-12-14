# PowerShell Debugger 1.2.0

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows 10/11 (x64).
Primary target: **Windows PowerShell 5.1**; PowerShell 7 is used when installed. German interface by
default, English available. No installation, no administrator rights, no internet connection, nothing is uploaded.

## Downloads

| File | Contents |
|---|---|
| `PowerShellDebugger-1.2.0-win-x64.zip` | **Recommended.** `PowerShellDebugger.exe` (GUI) and `PowerShellDebugger-CLI.exe` (console), each a single file, plus `Ausfuehrung-einrichten.cmd` (setup for running scripts without administrator rights), `README.txt` and `SHA256SUMS.txt` |
| `PowerShellDebugger-1.2.0-win-x64-portable.zip` | The same programs as a folder (no unpacking to `%TEMP%`), with the example scripts, documentation and the setup script as separate files |
| `SHA256SUMS.txt` | SHA-256 checksums of both ZIPs and of every file in them |

Extract the ZIP, then start `PowerShellDebugger.exe`. The programs are not signed, so Windows SmartScreen
may warn on the first start: "More info" › "Run anyway". This is needed only once per program file: after the
first allowed start the program removes the "downloaded" mark from its own .exe (nothing else), so later
starts do not ask again.
On a freshly installed PC, scripts may not run yet (execution policy `Restricted`): double-click
**`Ausfuehrung-einrichten.cmd`** once – it allows scripts for your user only (RemoteSigned), asks before every
change, needs no administrator rights and can be undone with `Ausfuehrung-einrichten.cmd -Rueckgaengig`.

Check a download: `Get-FileHash .\PowerShellDebugger-1.2.0-win-x64.zip` and compare with `SHA256SUMS.txt`.

## New since 1.1.4: logic and task errors

Until now the analyzer mainly found what PowerShell itself would complain about: syntax errors, unknown commands,
parameters and properties, and a few classic traps. 1.2.0 adds **38 rules for scripts that run without an error but
do not do what the exercise asks** – the mistakes learners actually make in the exercise sheets. All of them work
statically: **the script is never run** to find them.

**Every finding now says what kind of error it is**: parser error, syntax error, runtime error, type error,
object/pipeline error, logic error, task deviation, security warning, 5.1/7 compatibility or style. The detail view,
the console version and all exports (text, HTML, JSON, PDF) show it.

**Safe corrections and suggestions.** When a correction is unambiguous (`-like '^\d{8}'` → `-match`, `Get-Random
-Minimum 20 -Maximum 5` → swapped), it is a normal correction. When it depends on the task, or there are several
possible corrections (`-ExpandProperty FullName, Length` – one property or both?), it is shown as a
**suggestion (please check)**: you see the corrected code, but **Fix all** and the non-interactive console `fix`
never apply it on their own. Every correction is checked before it is offered: one that would add parse errors is
dropped.

**Safety note.** A finding on a line that changes the system (Remove-Item, Stop-Process, registry, event log …)
gets an extra line **⚠ Safety** telling you to test with `-WhatIf` or in practice mode first. Restarting Explorer
after a registry change is reported as a security note – unless the line already has `-WhatIf`.

### The new checks

| Area | Rules | Examples |
|---|---|---|
| Wrong command / switch for the task | PSD2011, PSD4009, PSD4010 | `(Get-Service).Count` under "count the running processes", `-Directory` while the script counts *files*, missing `-Recurse` for "including subfolders" |
| Wrong property for the task | PSD5016 | `.Used` for free space, `Move-Item -Path $_.Name` (needs `.FullName`), printing `$threshold` instead of the measured `$cpuLoad` |
| Select-Object / pipeline | PSD5011, PSD5012, PSD5013, PSD5014, PSD4008 | `-ExpandProperty FullName, Length`, `Select-Object -First 10 \| Sort-Object` (wrong order), `Out-GridView` without `-PassThru` before `Stop-Process`, `Get-ChildItem -Name` followed by `.FullName` |
| Strings and `$_` | PSD5017, PSD6013, PSD6012 | `Substring(4, 6)` on `20251231_235959.jpg` (length, not end index), `Substring` beyond the end of a fixed text, an index beyond a fixed array |
| Wildcards vs. regular expressions | PSD6010, PSD6011 | `-like '^\d{8}_\d{6}'`, an anchored file-name pattern tested against `.FullName`, invalid escapes |
| Date and time | PSD6014, PSD6022, PSD6018 | `Get-Date -Format "yyyy-mm-dd HH:MM"` (minutes and months swapped), `-lt (Get-Date).AddHours(-1)` for "files of the last hour", contradicting statements in the task comment |
| Random numbers and swapping | PSD6019, PSD3008 (and PSD6009 from 1.1.4) | `Get-Random -Minimum 20 -Maximum 5`, `$a = $b; $b = $a` |
| Conditions and arithmetic | PSD3009, PSD3010 | `$mode -eq 1 -or 2` (always true – the 2 is not compared with anything), `$zeile + $spalte % 2 -eq 0` (`%` is calculated before `+`) |
| Loops | PSD7008, PSD7009, PSD7011, PSD7012 | the secret number drawn again in every round of the guessing game, `$lastline = $lastline + $lines.Count` in the log watcher, CPU load measured only once before the monitoring loop, a monitoring loop without `Start-Sleep` |
| Conversions and number bases | PSD6015, PSD6016, PSD6017, PSD6002 | `[Convert]::ToInt32($hex, 2)`, `[Convert]::ToInt32('12', 3)`, conversion of user input without `try`, `-eq [double]::NaN`, `$x -isnot [int]` for an `[int]` parameter, `[ConsoleColor]$b1 = "Gelb"` (only the English names exist; suggests `"Yellow"`) |
| Functions vs. scripts | PSD2013, PSD2014, PSD2015 | `hex2bin.ps1` that only defines `function hex2bin` and never calls it, `$args[0]` next to a `param()` block, `Addiere(1, 2)` |
| Files, extensions and size | PSD4011, PSD6020 | `-Filter "*.$Extension"` with `$Extension = ".jpg"`, `.Extension -eq "jpg"`, "exactly 1 MiB" written with `Out-File` (UTF-16 + line break in Windows PowerShell 5.1) |
| Processes, CIM, event log, registry | PSD2016, PSD2012, PSD2017, PSD4012, PSD7010 | `Stop-Process -Name notepad.exe`, `Win32_Prozessor`, `-LogName Anwendung`, `HideFileExt` with the value `"nein"`, a misspelled value name or the wrong key, `New-EventLog` inside the monitoring loop |

Task-related checks read the comments and texts of the script ("Anzahl der laufenden Prozesse", "freier
Speicher", "genau 1 MiB", "zwischen 1 und 100" …). Without such a hint they stay silent or only make a suggestion.

`PowerShellDebugger-CLI rules` lists every rule; `rules PSD6014` shows one in full.

### Examples

New in **Schulbeispiele › 09 Logik- und Aufgabenfehler**: five model solutions with a broken variant each – guessing
game, sorting photos by date, hex2bin as a script, watching a log file, CPU load to the event log.

New in **Schulbeispiele › 10 Testfälle A–C**: four exercises with a model solution and a broken variant each –
**A** `Set-HiddenFiles.ps1` (show/hide hidden files via the registry value `Hidden`, restarts Explorer),
**B1** `suchmich.log` of exactly 2 MiB (`"#" * (2MB)` with `Out-File -Encoding ASCII -NoNewline`),
**B2** `Rename-Newfiles` (the 15 newest files in `Out-GridView -PassThru`, renamed to `.bak` with `-WhatIf`) and
**C** `Schachbrett.ps1` (coloured chessboard with typed parameters and nested `for` loops). The broken variants
contain `= instead of -eq` and `-or 2`, `Out-File` without `-Encoding`/`-NoNewline` (4,194,310 instead of 2,097,152
bytes), `Out-GridView` without `-PassThru`, and `"Gelb"` as `[ConsoleColor]` plus `$zeile + $spalte % 2`.

### Fixed

* `Get-Service -Nmae Spooler`: besides the correct suggestion `-Name` (PSD2002), the hint "value without parameter
  name" (PSD2010) offered `Get-Service -Nmae -Name Spooler`. A value after a misspelled parameter now belongs to that
  parameter; after a misspelled switch (`-Recurce C:\Temp`) it is still a positional value.

## Also new in 1.2.0: folders, build servers, error messages, recipes

### Whole folders, build servers and editors

* **`scan [folder]`** checks every `.ps1`/`.psm1` below a folder – nothing is executed. Output in compiler format
  (`file(line,col): error PSD2002: …`, clickable in VS Code and Windows Terminal) plus the most frequent findings.
* Reports for build servers: **SARIF 2.1.0** (`--sarif`, for GitHub code scanning, the VS Code SARIF viewer and
  Azure DevOps – with rule descriptions, stable fingerprints and fixes), **JUnit XML** (`--junit`), a
  self-contained **HTML report** (`--html`, light/dark, no scripts or external files) and `--json`.
  `--fail-on error|warning|info|none` sets the exit code; `--exclude`, `--include`, `--no-recurse`, `--rules`.
* **`watch [folder|file]`** checks a script again every time it is saved – keep the console next to Notepad++ or
  VS Code.
* In the program: **Analyze › Analyze a whole folder** (findings per file, double-click opens the line) and
  **Analyze › Save folder report (HTML)**.
* See [docs/CI-INTEGRATION.md](CI-INTEGRATION.md), including a GitHub Actions example.

### Explain a copied error message

* **Tools › Explain an error message** (and CLI `error`): paste the red text from another console, an e-mail or a
  forum. Windows PowerShell 5.1 (German and English, with `In …:3 Zeichen:1`, `CategoryInfo`,
  `FullyQualifiedErrorId`), PowerShell 7 (ConciseView, also with colour codes) and single message lines are
  understood; several errors in one text are explained one by one. With the script open (or `--script`), the
  static analysis of the reported line is shown as well – for messages that name that script.
* **55 more runtime errors explained** (101 instead of 46), in German and English with cause, fix and example:
  your own `throw` / `Write-Error`, call-depth overflow, `-f` format errors, `[Convert]` with a base, numbers too
  large, dates, XML/JSON parsing, unknown types and `Add-Type` errors, duplicate hashtable keys, fixed-size arrays
  and "collection was modified", read-only properties, `Set-StrictMode` traps, `Read-Host`/`ReadKey` without a
  console, `ValidateSet` / `ValidateRange` / `ValidatePattern` / `ValidateScript` / `ValidateNotNullOrEmpty`,
  scripts in the current folder without `.\`, modules not found, Windows-PowerShell-only commands, file and folder
  errors (target exists, folder missing, copy onto itself, invalid or too long paths, wildcards), CSV headers,
  web requests (no connection, HTTP errors, invalid URI), `Test-Connection`, remoting, CIM classes and queries,
  event logs. More specific explanations now win over generic ones.

### "How do I …?" recipes

**54 new "How do I …?" recipes** (124 instead of 70, Ctrl+Shift+H): CSV with `;` and UTF-8 for Excel, JSON and XML,
`-f` formatting, encodings 5.1 vs 7, output streams, progress bars, measuring time, parameter validation,
comment-based help, `try/catch/finally`, `-ErrorAction`, pipeline functions, splatting, script modules,
`-WhatIf`/`ShouldProcess`, log rotation, comparing lists and folders, deleting old files safely, file hashes,
following a log, scheduled tasks, uptime, installed software, local users and groups, filtered event-log queries,
services by start type, `PATH`, clipboard, inventory, IP configuration, ping and port tests, DNS, downloads and
REST APIs, remoting basics, regex capture groups, date arithmetic and ISO weeks, random passwords, ordered
hashtables, calculated properties, grouping and statistics, sorting in mixed directions, unique values,
`Substring`, `ArrayList`, background jobs and parallel work. Every snippet is checked by the parser and the
analyzer in the tests; nothing in them changes the system.

### Smaller changes

* `Test-NetConnection` and `Test-WSMan` are known offline (no false "unknown command" warning).
* Suggestions are never applied without asking: "Fix all", "Save as corrected copy" (unless you tick them) and
  the non-interactive `fix -y` (unless the rule is named with `--rules PSDxxxx`) apply safe corrections only.
* Findings of PSScriptAnalyzer get their own kind (style, compatibility, security …) instead of "logic error".
* Error messages about unreadable files are real sentences again (they showed keys such as `file.notFound`).
* `--en` / `--de` also apply to error messages about options written before them.

### What else changed for existing rules

The settings and the interface stay as they were. Existing rules changed in a few places:

* PSD6002 got one more variant (a typed parameter with a default value that does not fit its type).
* PSD2010 no longer treats the value after a misspelled parameter as a positional value (see "Fixed" above).
* When a new, more specific rule reports the same line, the older generic finding is not shown twice: PSD2011
  replaces PSD2002, PSD2016 and PSD4008 replace PSD2010.
* Every correction is checked before it is offered: one that would add parse errors is dropped, for old rules too.

Everything else is as in 1.1.4: see the v1.1.4 release (or `docs/RELEASE-NOTES-1.1.4.md`) and, for the full list
since 1.0.0, `docs/RELEASE-NOTES-1.1.0.md`.
