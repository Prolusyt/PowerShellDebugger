# PowerShell Debugger & Learning Toolkit

An offline debugger, analyzer and learning tool for PowerShell scripts on Windows 11. It never needs an internet connection: everything (.NET, data, the complete Microsoft documentation) is in the download; this is checked on every build (no network code) and on Windows CI (all checks run with the programs firewalled off).
Primary target: **Windows PowerShell 5.1**. PowerShell 7 is supported when installed.
German user interface by default, English available.

* `PowerShellDebugger.exe` – WPF application with a code editor (AvalonEdit)
* `PowerShellDebugger-CLI.exe` – console application with a menu and scriptable commands
* both share the same engine (`PSDebugger.Core`); scripts run in a separate
  `powershell.exe` / `pwsh.exe` process with a small worker (`Worker\PSDebugger.Worker.dll`)

> **Status of verification.** The analyzer, the CLI and the worker/debugger are covered by
> automated tests. They passed on Linux (PowerShell 7.4) and on the GitHub Actions Windows runner
> with **Windows PowerShell 5.1** and PowerShell 7, where the packaged CLI also passed the
> acceptance checks. The **WPF GUI has been compiled but never started or looked at**.
> See [docs/TEST-REPORT.md](docs/TEST-REPORT.md) for exactly what was verified where.

## What it does

| Area | Features |
|---|---|
| Analysis (never runs code) | syntax errors from the PowerShell parser, 112 rules with German/English explanations in 7 parts (where, what was intended, why it is wrong, how to fix, corrected code, why it works), each with its kind of error (parser, syntax, runtime, type, object/pipeline, logic, task deviation, security, compatibility, style); logic and task errors of learners (wrong command or property for the task, `-like` with a regex, `Substring` lengths, date formats, number bases, random limits, loop mistakes, function instead of script, registry values …), 5.1-vs-7 compatibility, security warnings, School Mode style hints, unknown commands/parameters/properties from offline metadata. Corrections that depend on the task are only suggestions and are never applied by "Fix all" |
| Corrections | diff preview, apply one or several fixes as one undo step, copy the corrected line, save as a separate `_korrigiert.ps1` copy. The original is never replaced silently. Formatter (Ctrl+Alt+L) only applies its result if the token stream is unchanged |
| Debugger | start, pause, continue, step into/over/out, stop, restart; line, conditional, command and variable breakpoints; call stack with arguments; variables (Name / Value / Type / Scope, expandable); watches evaluated with a side-effect filter; `Read-Host`, `$Host.UI.PromptForChoice`, script parameters dialog; run time limit |
| Output | separate views for output, errors (with explanations), warnings, verbose, debug, information, run status and duration; estimated output (without running) and expected-vs-actual comparison |
| Learning | explain mode in three levels, pipeline visualizer (static AST view vs. observed objects from a real run), command reference, one-click examples with exercises |
| IDE (IntelliJ-style) | switchable keymap (Standard or IntelliJ), search everywhere (Shift, Shift), go to file/symbol/action, go to declaration (Ctrl+click), find usages, scope-aware rename, Alt+Enter quick fixes, project tree, structure view, find in files, TODO view, folding, highlighted usages, breadcrumbs, error stripe, 28 live templates |
| Microsoft documentation | the complete learn.microsoft.com/powershell documentation offline (2129 pages, 5.1 / 7.4 / 7.6 + articles) with table of contents, search, links; Ctrl+F1 on a command; CLI `msdocs` |
| Suggestions while typing | IntelliJ-style: after `\| ` commands, after `select ` the properties of the piped objects, after `-` parameters and their values, after `$_.` properties and methods; Ctrl+Q / hover: quick documentation with Microsoft examples, "Open Microsoft docs" |
| Middle-click auto-scroll | press the mouse wheel and move the mouse: scrolls the editor, docs, lists and output, faster the further you move (as in browsers) |
| Debugger extras | values shown in the code while paused, step history (go back through earlier stops – a recording, not reverse execution), line coverage (green/red with hit counts), interactive console tab that keeps variables |
| Tests and PSScriptAnalyzer | Pester 6.3 and PSScriptAnalyzer 1.25 bundled offline: ▶ run/debug single tests from the margin, Tests tab; PSScriptAnalyzer findings merged into the list with fixes |
| Exercises and quiz | open broken examples as exercises (a copy) with "Check solution", step-by-step hints and model solution; flash-card quiz on commands and aliases (Leitner boxes); own code templates |
| History and debugging | local history (a version on every save, compare, restore into the editor), logpoints (◆, write instead of stop), restart to cursor (PowerShell has no "set next statement"), `Out-GridView` as a sortable/filterable table inside the program |
| Learning path and statistics | 12 lessons with topics and checked exercises, statistics of your most frequent mistakes (local only) with matching exercises, printable cheat sheet (PDF) |
| Presentation, profiles, modules | presentation mode (30 % bigger, key overlay), named parameter profiles per script (secrets are not stored), "New PowerShell module" (manifest, Public/Private, Pester test) |
| Short forms | aliases such as `gps`, `gsv`, `select`, `?`, `%` and abbreviated parameters (`-desc`) are understood; alias completion and hover, write out / shorten short forms, alias table, CLI `aliases` / `expand` / `shorten` |
| Folders, build servers, error messages | `scan` checks a whole folder (nothing runs) with compiler-style output and reports for CI: **SARIF 2.1.0** (GitHub code scanning, VS Code), **JUnit XML**, self-contained **HTML**, JSON, `--fail-on` exit codes; `watch` re-checks on every save; **explain a copied red error message** (Windows PowerShell 5.1 German/English, PowerShell 7 – CLI `error` and Tools › Explain an error message); `rules` lists every rule (also as Markdown). See [docs/CI-INTEGRATION.md](docs/CI-INTEGRATION.md) |
| Tools | wildcard/regex tester, safe expression evaluator, pipeline builder, object inspector, path helper, working-directory selector, script compare, exports (text/HTML/PDF), run log export (text/HTML/PDF) |

## Safety principles

* Opening, dropping or pasting a script **never executes it**. The default mode is *Analysis only*.
* The first run of a script needs an explicit confirmation (asked again on Ctrl+click, another mode or a new
  security finding) that lists the security findings and states that a
  **warning scanner cannot guarantee that a script is safe**.
* *Practice mode* runs the script in a separate folder with sample files: file cmdlets only act inside
  that folder, services, process stopping, the registry examples and system commands are simulated.
  It is still **not a sandbox** (.NET calls, external programs and module-qualified commands are not intercepted).
* The program never changes the execution policy, never uses `-ExecutionPolicy Bypass`, never
  touches Defender or other security settings, and uploads nothing (no telemetry).
* The Print Spooler example is for reading and analysis; the program never starts, stops or restarts it.

## Download

Download `PowerShellDebugger-<version>-win-x64.zip` from the
[Releases page](https://github.com/Prolusyt/PowerShellDebugger/releases), extract it and start
`PowerShellDebugger.exe`. Nothing to install, no administrator rights, no internet connection needed.
The programs are not signed, so Windows SmartScreen may warn on the first start
("Windows protected your PC"): click "More info" › "Run anyway". Check a download with
`Get-FileHash` against `SHA256SUMS.txt`.

## Build

```powershell
# needs the .NET 8 SDK
.\build\package.ps1            # tests, publish win-x64 self-contained, ZIP in .\dist
.\build\package.ps1 -SingleFile # additionally PowerShellDebugger-<ver>-win-x64.exe (+ CLI) – one file each
.\build\gui-selftest.ps1 -Exe .\dist\PowerShellDebugger\PowerShellDebugger.exe  # opens every window once
.\build\acceptance-windows.ps1 # automated acceptance checks against the package
```

The GUI project can be compiled (not run) on Linux/macOS thanks to `EnableWindowsTargeting`.

Publishing a release: GitHub › Actions › **release** › Run workflow. It builds and tests on Windows and
publishes `v<version>` (version from the project files, text from `docs/RELEASE-NOTES-<version>.md`).

## Documentation

* [Benutzerhandbuch (Deutsch)](docs/Benutzerhandbuch-de.md)
* [User guide (English)](docs/UserGuide-en.md)
* [Architecture](docs/ARCHITECTURE.md)
* [Limitations](docs/LIMITATIONS.md)
* [Folders, build servers (SARIF/JUnit/HTML) and error messages](docs/CI-INTEGRATION.md)
* [Test report](docs/TEST-REPORT.md)
* [Data schemas](docs/DATA-SCHEMAS.md)
* [Third-party notices](THIRD-PARTY-NOTICES.md)

## Repository layout

```
src/PSDebugger.Core     analyzer, rules, knowledge base, formatter, debug session client, exports
src/PSDebugger.Worker   netstandard2.0 worker loaded into powershell.exe / pwsh.exe
src/PSDebugger.Cli      PowerShellDebugger-CLI.exe
src/PSDebugger.Gui      PowerShellDebugger.exe (WPF, AvalonEdit)
tests/PSDebugger.Tests  xUnit tests (analyzer, tools, examples, worker integration)
data/                   rules, runtime error texts, knowledge base, metadata, UI texts
Examples/               school examples with deliberately broken variants
build/                  packaging, acceptance script, data generators
```

## License

[MIT](LICENSE) – free to use, copy, change and share, as long as the license text stays included.
Bundled third-party components keep their own licenses, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
