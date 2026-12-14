# PowerShell Debugger 1.2.0

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows 10/11 (x64).
Primary target: **Windows PowerShell 5.1**; PowerShell 7 is used when installed. German interface by
default, English available. No installation, no administrator rights, no internet connection, nothing is uploaded.

## Downloads

| File | Contents |
|---|---|
| `PowerShellDebugger-1.2.0-win-x64.zip` | **Recommended.** `PowerShellDebugger.exe` (GUI) and `PowerShellDebugger-CLI.exe` (console), each a single file, plus `Ausfuehrung-einrichten.cmd`, `README.txt` and `SHA256SUMS.txt` |
| `PowerShellDebugger-1.2.0-win-x64-portable.zip` | The same programs as a folder, with the example scripts, documentation and the setup script as separate files |
| `SHA256SUMS.txt` | SHA-256 checksums of both ZIPs and of every file in them |

## New since 1.1.4: logic and task errors

Until now the analyzer mainly found what PowerShell itself would complain about: syntax errors, unknown commands,
parameters and properties, and a few classic traps. 1.2.0 adds **36 rules for scripts that run without an error but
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
| Loops | PSD7008, PSD7009, PSD7011, PSD7012 | the secret number drawn again in every round of the guessing game, `$lastline = $lastline + $lines.Count` in the log watcher, CPU load measured only once before the monitoring loop, a monitoring loop without `Start-Sleep` |
| Conversions and number bases | PSD6015, PSD6016, PSD6017, PSD6002 | `[Convert]::ToInt32($hex, 2)`, `[Convert]::ToInt32('12', 3)`, conversion of user input without `try`, `-eq [double]::NaN`, `$x -isnot [int]` for an `[int]` parameter |
| Functions vs. scripts | PSD2013, PSD2014, PSD2015 | `hex2bin.ps1` that only defines `function hex2bin` and never calls it, `$args[0]` next to a `param()` block, `Addiere(1, 2)` |
| Files, extensions and size | PSD4011, PSD6020 | `-Filter "*.$Extension"` with `$Extension = ".jpg"`, `.Extension -eq "jpg"`, "exactly 1 MiB" written with `Out-File` (UTF-16 + line break in Windows PowerShell 5.1) |
| Processes, CIM, event log, registry | PSD2016, PSD2012, PSD2017, PSD4012, PSD7010 | `Stop-Process -Name notepad.exe`, `Win32_Prozessor`, `-LogName Anwendung`, `HideFileExt` with the value `"nein"`, a misspelled value name or the wrong key, `New-EventLog` inside the monitoring loop |

Task-related checks read the comments and texts of the script ("Anzahl der laufenden Prozesse", "freier
Speicher", "genau 1 MiB", "zwischen 1 und 100" …). Without such a hint they stay silent or only make a suggestion.

### Examples

New in **Schulbeispiele › 09 Logik- und Aufgabenfehler**: five model solutions with a broken variant each – guessing
game, sorting photos by date, hex2bin as a script, watching a log file, CPU load to the event log.

### Fixed

* `Get-Service -Nmae Spooler`: besides the correct suggestion `-Name` (PSD2002), the hint "value without parameter
  name" (PSD2010) offered `Get-Service -Nmae -Name Spooler`. A value after a misspelled parameter now belongs to that
  parameter; after a misspelled switch (`-Recurce C:\Temp`) it is still a positional value.

### Unchanged

All existing rules, corrections, settings and the interface stay as they were. Only PSD6002 got one more variant
(a typed parameter with a default value that does not fit its type).
