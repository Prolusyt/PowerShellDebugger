# PowerShell Debugger 1.1.0

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows 10/11 (x64).
Primary target: **Windows PowerShell 5.1**; PowerShell 7 is used when installed. German interface by
default, English available. No installation, no administrator rights, no internet connection, nothing is uploaded.

## Downloads

| File | Contents |
|---|---|
| `PowerShellDebugger-1.1.0-win-x64.zip` | **Recommended.** `PowerShellDebugger.exe` (GUI) and `PowerShellDebugger-CLI.exe` (console), each a single file, plus `Ausfuehrung-einrichten.cmd` (setup for running scripts without administrator rights), `README.txt` and `SHA256SUMS.txt` |
| `PowerShellDebugger-1.1.0-win-x64-portable.zip` | The same programs as a folder (no unpacking to `%TEMP%`), with the example scripts, documentation and the setup script as separate files |
| `SHA256SUMS.txt` | SHA-256 checksums of both ZIPs and of every file in them |

Extract the ZIP, then start `PowerShellDebugger.exe`. The programs are not signed, so Windows SmartScreen
may warn on the first start: "More info" › "Run anyway". This is needed only once per program file: after the
first allowed start the program removes the "downloaded" mark from its own .exe (nothing else), so later
starts do not ask again.
On a freshly installed PC, scripts may not run yet (execution policy `Restricted`): double-click
**`Ausfuehrung-einrichten.cmd`** once – it allows scripts for your user only (RemoteSigned), asks before every
change, needs no administrator rights and can be undone with `Ausfuehrung-einrichten.cmd -Rueckgaengig`.

Check a download: `Get-FileHash .\PowerShellDebugger-1.1.0-win-x64.zip` and compare with `SHA256SUMS.txt`.

## New since 1.0.0

**Help for tests and hand-ins (offline)** – **Submission check** (Ctrl+Shift+F7): syntax for 5.1, analysis,
short forms, comment header with name/date/task, typed parameters, no `C:\Users\…` paths, UTF-8 with BOM for umlauts,
saved and tested – as a green/yellow/red list with fix buttons. **Automatic backup** of unsaved texts every 30
seconds (program data folder only) with recovery after a crash. **Test-data folder** per click with sample files
(sizes, dates, extensions, CSV/JSON/XML, special names and attributes), refill and delete. **How do I …?**: type a
task in your own words and insert matching code from about 60 recipes, the reference examples and the cheat sheet.

**Solution first** – a finding now starts with the solution (what to do, before/after, **Apply correction**),
then the explanation; the console program prints it the same way. More findings can be corrected automatically:
`$_` inside `foreach (…)` becomes the loop variable, `Format-Table` in the middle of a pipeline is moved to the end
(removed only before Export/Out commands), and a function called before its definition is moved up. Two
mistakes are now detected: `if (Test-Path $x = $false)` ("=" becomes an argument of the command – fix:
`-not (Test-Path $x)`) and `"$datei.FullName"` (only the variable is inserted – fix: `"$($datei.FullName)"`).

**Clearer analysis list** – a one-sentence summary with a **Fix all** button, the findings grouped into "must be
fixed", "should be checked" and "notes and tips", and every entry shows its line and the short solution.

**Fewer false alarms** – `Add-Member -MemberType MemberSet/PropertySet` is no longer reported as invalid,
`Get-Item $pfad` with a registry path in a variable is no longer treated as a file, and `$global:` variables (which
can be set outside the script) are no longer reported as "never assigned". The reference example for
`New-EventLog` no longer uses `-WhatIf` (the cmdlet does not support it); a test now checks every reference example.

**Large output no longer freezes the window** – a script that writes tens of thousands of lines (e.g. every file
in Documents) used to make the window stop responding. Output is now shown in batches (the last 20,000 lines),
and the error list keeps the first 500 errors while still counting all of them.

**IDE features (IntelliJ-style)** – switchable keymap (Standard or IntelliJ), search everywhere (Shift, Shift),
go to file / symbol / action, go to declaration (Ctrl+click), find usages, scope-aware rename, Alt+Enter quick
fixes, project tree, structure view, find in files, TODO view, folding, breadcrumbs, error stripe, 28 live templates.

**Lesson examples** – collection "Unterricht" from exercise sheets UE04 and UE05 and the PowerShell Survival
Guide (20 examples, 44 scripts; 28 examples and 92 scripts in total), filterable by collection, source, topic,
kind, level and safety, search also in the code, code preview; CLI `examples <search>`.

**Short forms (aliases)** – all 158 aliases of Windows PowerShell 5.1 and PowerShell 7 (`gps`, `gsv`, `select`,
`?`, `%` …) and abbreviated parameters (`-desc`) are understood, each one tested. Alias completion and hover,
Code › Write out short forms / Turn commands into short forms, alias table; CLI `aliases`, `expand`, `shorten`.
Fixed: `md`, `man`, `ise` were reported as unknown; `curl`/`wget`/`sc` now say that only the alias is missing in 7.

**Complete Microsoft documentation, offline** – the whole of learn.microsoft.com/powershell (2129 pages: every
command and about_ topic for 5.1, 7.4 and 7.6 plus all learning/scripting articles) in its own window with table
of contents, search, full-text search, working links, back/forward, copy / insert code. Ctrl+F1 opens the page
of the command at the caret; CLI `msdocs <command|topic|search>`. Source MicrosoftDocs/PowerShell-Docs, CC BY 4.0.

**Suggestions while typing (IntelliJ-style)** – after `| ` the matching commands, after `Get-Service | select `
the properties of the piped objects (Status, Name …), after `-` the unused parameters and then their values
(`-ErrorAction` → Stop …), after `$_.` properties and methods. Ctrl+Q or hovering a command shows a quick
documentation with syntax and Microsoft examples ("Insert" / "Copy", nothing runs) and "Open Microsoft docs";
F1 in the list opens the docs. View › Suggestions while typing turns it off.

**Middle-click auto-scroll** – press the mouse wheel in the editor, documentation, lists or output and move
the mouse: the further away, the faster it scrolls (as in browsers). Any click or Esc stops. View › Middle-click
auto-scroll turns it off.

**Debugger extras** – values shown in the code while paused, a step history to go back through earlier stops
(a recording, not reverse execution), line coverage (green = ran, red = never, hit counts), an interactive
console tab that keeps variables (practice mode by default).

**Tests and analysis** – Pester 6.3 and PSScriptAnalyzer 1.25 are bundled (offline): ▶ marks at `Describe`/`It`,
Tests tab with results; PSScriptAnalyzer findings merged into the normal list with fixes.

**Learning** – broken examples can be opened as exercises (as a copy) with "Check solution", step-by-step hints
and the model solution; a flash-card quiz on commands and aliases (Leitner boxes); own code templates; PDF export
of the analysis report and the run log.

**Third round** – local history (versions on every save, compare, restore into the editor), logpoints,
restart to cursor (PowerShell has no "set next statement"), Out-GridView as an in-app table with sort and filter,
a learning path with 12 lessons, statistics of your most frequent mistakes (local only) with matching exercises,
a printable cheat sheet (PDF), presentation mode with key overlay, named parameter profiles per script, and
"New PowerShell module" (manifest, Public/Private, Pester test).

**Completely offline, verified** – the program never needs the internet, not even on the first start. Every
build now fails if the program or its libraries contain network code, and on Windows all acceptance checks, both
GUI self-tests and the setup test run with the programs, powershell.exe and pwsh.exe blocked by the firewall.

**Setup without administrator rights** – `Ausfuehrung-einrichten.cmd` (see above).

**SmartScreen asks only once** – after the first allowed start ("Run anyway") the program removes the
"downloaded from the internet" mark from its own .exe, so later starts do not ask again.

## Verification

- 480 automated tests on Linux (PowerShell 7) and Windows (Windows PowerShell 5.1 and PowerShell 7).
- Windows acceptance checks of the console program (folder and single-file build).
- GUI self-test on Windows: both builds start, every window opens, the IDE and short-form features run on an
  in-memory document.
- Offline: static check (no network code in the 6 program assemblies and libraries); on Windows, acceptance
  checks (16/16, folder and single-file CLI), both GUI self-tests and the setup test ran with the programs,
  powershell.exe and pwsh.exe blocked by the firewall (block verified with a probe; the only dropped packet was the probe).
- Setup script end-to-end on a disposable Windows runner: simulated fresh PC (`Restricted`, files marked as
  downloaded) → run blocked → setup → run and debug work → undo.

**Not tested:** working through the GUI by hand, a real freshly installed Windows 11 PC, PCs with group policy,
AppLocker or WDAC. See `Documentation\TEST-REPORT.md` and `Documentation\LIMITATIONS.md`.
