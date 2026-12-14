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

## New since 1.1.4

**36 new checks for logic mistakes and mistakes against the task** (110 rules instead of 74). The analyzer now
compares the script with the task text in its comments and finds mistakes that run without an error message but
give the wrong result. Every finding names its **kind of mistake** (parser, syntax, runtime, type, object/pipeline,
logic, deviation from the task, security, compatibility, style); corrections that depend on the task are marked
**"suggestion only"** and are never applied by "Fix all"; risky commands get a **safety note**. Examples:

* Command, parameter or property that does not fit the task (`PSD2011`, `PSD4009`, `PSD5016`), subfolders meant
  but `-Recurse` missing (`PSD4010`), a script that only defines a function and never calls it (`PSD2013`),
  `$args` used despite `param(...)` (`PSD2014`), commands called like methods `f(1, 2)` (`PSD2015`).
* Pipelines: `-ExpandProperty` with several properties (`PSD5011`), `Select-Object -First` before `Sort-Object`
  (`PSD5013`), `Out-GridView` without `-PassThru` in the middle of a pipeline (`PSD5014`), `"$obj.Name"` in a
  string (`PSD5017`), `Get-ChildItem -Name` followed by property access (`PSD4008`).
* Values and conversions: wrong number base in `[Convert]` (`PSD6015`), date format tokens such as `mm` for months
  (`PSD6014`), index or `Substring` out of range (`PSD6012`, `PSD6013`), `Get-Random` with minimum ≥ maximum
  (`PSD6019`), always-true comparisons with typed variables (`PSD6017`), contradictory conditions (`PSD6018`),
  `-like` with a regular expression (`PSD6010`), swapping two variables without a helper (`PSD3008`).
* Loops and monitoring scripts: random number drawn again in every round (`PSD7008`), a value measured only once
  before the loop (`PSD7011`), `New-EventLog` inside the loop (`PSD7010`), log-file monitoring mistakes (`PSD7009`),
  monitoring loop without a pause (`PSD7012`).
* System: CIM class names (`PSD2012`), process names with `.exe` (`PSD2016`), invalid parameter values (`PSD2017`),
  registry value names and paths (`PSD4012`), exact file sizes and encodings (`PSD6020`).

`PowerShellDebugger-CLI rules` lists every rule; `rules PSD6014` shows one in full.

**Whole folders, build servers and editors**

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

**Explain a copied error message**

* **Tools › Explain an error message** (and CLI `error`): paste the red text from another console, an e-mail or a
  forum. Windows PowerShell 5.1 (German and English, with `In …:3 Zeichen:1`, `CategoryInfo`,
  `FullyQualifiedErrorId`), PowerShell 7 (ConciseView, also with colour codes) and single message lines are
  understood; several errors in one text are explained one by one. With the script open (or `--script`), the
  static analysis of the reported line is shown as well.
* **55 more runtime errors explained** (101 instead of 46), in German and English with cause, fix and example:
  your own `throw` / `Write-Error`, call-depth overflow, `-f` format errors, `[Convert]` with a base, numbers too
  large, dates, XML/JSON parsing, unknown types and `Add-Type` errors, duplicate hashtable keys, fixed-size arrays
  and "collection was modified", read-only properties, `Set-StrictMode` traps, `Read-Host`/`ReadKey` without a
  console, `ValidateSet` / `ValidateRange` / `ValidatePattern` / `ValidateScript` / `ValidateNotNullOrEmpty`,
  scripts in the current folder without `.\`, modules not found, Windows-PowerShell-only commands, file and folder
  errors (target exists, folder missing, copy onto itself, invalid or too long paths, wildcards), CSV headers,
  web requests (no connection, HTTP errors, invalid URI), `Test-Connection`, remoting, CIM classes and queries,
  event logs. More specific explanations now win over generic ones.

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

**Smaller changes**

* `Test-NetConnection` and `Test-WSMan` are known offline (no false "unknown command" warning).
* Non-interactive `fix` only applies safe corrections; suggestions must be applied by hand.

Everything else is as in 1.1.4: see the v1.1.4 release (or `docs/RELEASE-NOTES-1.1.4.md`) and, for the full list
since 1.0.0, `docs/RELEASE-NOTES-1.1.0.md`.
