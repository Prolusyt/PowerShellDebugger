# Test report

This report says exactly what was executed and where. Development happened in a Linux container;
Windows results come from the GitHub Actions `windows-latest` runner (Windows Server, not
Windows 11, no interactive desktop). **The WPF GUI has never been started** – everything that
needs a person looking at the window (GUI, drag and drop, clipboard) is marked **unverified**.

## Environments

| Where | What ran | Status |
|---|---|---|
| Linux container (development) | .NET SDK 8.0.428, PowerShell 7.4.6 on Linux | executed – results below |
| GitHub Actions `ubuntu-latest` | build of all projects (GUI compile-only) + all tests with PowerShell 7 | configured in `.github/workflows/build.yml`; result: see the Actions tab |
| GitHub Actions `windows-latest` (run 48129721855) | all tests with **Windows PowerShell 5.1** and with PowerShell 7, packaging, `build/acceptance-windows.ps1` against the packaged `PowerShellDebugger-CLI.exe` | **executed**: 83/83 tests passed with 5.1 (0 skipped), 83/83 with PowerShell 7; package built; acceptance 14/16 – both failures were the same bug (see below) |
| GitHub Actions `windows-latest` (run 48134267281, after the fix) | same | **executed**: 124/124 tests with Windows PowerShell 5.1 (0 skipped), 124/124 with PowerShell 7, package built, **acceptance 16/16** |
| A real Windows 11 PC with the GUI | manual checklist below | **not executed** |

## Windows run in detail (GitHub Actions)

Results of the first run (48129721855); the second run passed every check. Acceptance script against the packaged, self-contained `PowerShellDebugger-CLI.exe`:

| Id | Check | 5.1 | 7 |
|---|---|---|---|
| A01 | Windows PowerShell 5.1 and PowerShell 7 found | PASS | |
| A02 | all 48 example scripts analysed | PASS | |
| A03 | every `*_Fehler*` example has a finding | PASS | |
| R-1 | run in practice mode, umlauts (`äöüß €`) in a path with spaces, exit code 7 | PASS | PASS |
| R-2 | `Read-Host` input through standard input | FAIL → PASS after fix | FAIL → PASS after fix |
| R-3 | debugger: line breakpoint, evaluation, continue, remove breakpoint | PASS | PASS |
| R-4 | script with syntax errors is not started | PASS | PASS |
| R-5 | runtime error reported and explained, script continues | PASS | PASS |
| S01 | Print Spooler examples analysed/explained, real service state unchanged | PASS | |
| S02 | HideFileExt examples analysed, real registry value unchanged | PASS | |
| S03 | execution policy unchanged | PASS | |

**R-2 failure:** Windows PowerShell 5.1 writes a UTF-8 byte-order mark in front of piped input,
so the answer arrived as `\uFEFFJürgen` (the same mark also turned the first debugger command
`v` into an unknown command in R-3, which still passed). Fixed in the CLI (`BomSkippingReader`,
verified on Linux with a BOM-prefixed input file). Run 48134267281 passed R-2 with both engines.

The artifact upload failed in that run because the GitHub account's artifact storage quota was
exhausted; uploads are now non-fatal and the acceptance report is written to the job summary.

## Automated results (Linux, PowerShell 7.4.6)

`dotnet test tests/PSDebugger.Tests` – **124 of 124 passed** (final run, including the estimator
tests and the parse-error position tests added after the Windows CI run, which had 83). Test groups:

| Group | Tests | What they check |
|---|---|---|
| `AnalyzerTests` | snippets, fix tests, placeholder corpus | specific rules fire / do not fire, fixes produce valid code, every rule text (de/en) has its placeholders filled for a corpus covering 62 rules |
| `ExampleRegressionTests` | 49 | every school example: correct versions have no unexpected findings, broken versions produce the expected rule ids |
| `ToolsTests` | 12 | diff, export (seven parts), minimal fixes, formatter keeps tokens, output compare, path helper, pipeline builder/inspector, regex/wildcard tester, run preparation never touches the original, runtime error explainer fallback |
| `WorkerIntegrationTests` | 9 | real script runs in a worker process: streams, errors, exit code, breakpoints (line/conditional/command), call stack, variables, stepping, pause, stop of an endless loop, terminating error position, practice mode (simulated services, file commands blocked outside the practice folder), pipeline observation, worker crash recovery |
| `OutputEstimatorTests` | 38 | estimated output (exact / probable / unknown), dependency notes for commands whose output depends on the system, never executes anything |

Additional manual CLI runs on Linux (this session): analysis of a file in
`Ordner mit Ümläut €/tëst skript.ps1`, analysis from standard input, a debug session with a line
breakpoint, variable list, expression evaluation and continue (`Summe: 6`), a `while ($true)` loop
stopped by `--time-limit 3` after 3.0 s, and the CLI running against the **package layout**
(`dist/PowerShellDebugger`, data found via `KnowledgeBase/`, `Data/`, `Worker/`).

The portable package was built by `build/package.ps1` on Linux (cross-publish `win-x64`,
self-contained, 66 MB ZIP). The `.exe` files in it were **not started**.

## The 35 required test areas

Legend: **✔ verified** = automated test or manual run executed and passed (environment named) ·
**◐ partly** = the shared engine is verified, the Windows/GUI part is not · **✗ unverified** =
implemented, not executed · **CI** = covered by the Windows CI job / acceptance script (results
not yet observed by the author).

| # | Area | Status | Evidence |
|---|---|---|---|
| 1 | Valid PowerShell syntax | ✔ Linux | `ExampleRegressionTests` (correct examples), analyzer snippets |
| 2 | Invalid syntax | ✔ Linux | PSD1001… snippets, `*_Fehler*` examples |
| 3 | Missing braces | ✔ Linux | `Missing_brace_and_unclosed_string_are_located` (PSD1002 with line/column), `Find-LargeFiles_Fehler5` |
| 4 | Unclosed strings | ✔ Linux | `Missing_brace_and_unclosed_string_are_located` (PSD1005 with line/column) |
| 5 | `elif` instead of `elseif` | ✔ Linux | PSD1006 in `Get-MyService_Fehler3`, `Schleifen_Fehler3`, manual CLI run |
| 6 | Invalid parameter names | ✔ Linux | PSD2002 (`-Pth` → `-Path`), several examples |
| 7 | Inconsistent variable names | ✔ Linux | PSD3002 (`$DestionationPath`, `$nmae`) |
| 8 | Incorrect file paths | ✔ Linux | path helper tests, runtime error explanation for item-not-found; CI: acceptance R*-5 |
| 9 | Spaces and Unicode in files/paths | ✔ Linux · ✔ Windows 5.1/7 | manual CLI run with `Ordner mit Ümläut €`; acceptance R-1 on Windows (UTF-8 BOM, umlauts, path with spaces) |
| 10 | Windows PowerShell 5.1 compatibility | ✔ Windows | 83/83 tests with `PSDEBUGGER_TEST_ENGINE=powershell` on windows-latest; acceptance R-1/3/4/5 with 5.1; 5.1-vs-7 compatibility rules ✔ Linux |
| 11 | PowerShell 7 compatibility | ✔ Linux · ✔ Windows | integration tests on pwsh 7.4.6 (Linux) and pwsh 7 (Windows) |
| 12 | Clipboard input | ◐ | paste-as-new-script is implemented in the GUI – **✗ unverified**; CLI stdin / paste mode ✔ Linux |
| 13 | Drag and drop | ✗ unverified | GUI only (opens files, never runs them) |
| 14 | Multiline console input | ✔ Linux | CLI analysis of a multi-line pipeline from standard input; CLI paste mode |
| 15 | Correct line/column diagnostics | ✔ Linux | snippet tests assert positions; CLI output shows `^^^` under the exact fragment |
| 16 | Real script execution | ✔ Linux · ✔ Windows | `Runs_script_and_captures_streams_errors_and_exit_code`; acceptance R-1 |
| 17 | Runtime exception handling | ✔ Linux | `Terminating_error_reports_position_and_failed_status`, error explainer tests |
| 18 | Breakpoint execution | ✔ Linux · ✔ Windows | `Debugger_stops_at_breakpoint…`, `Conditional_and_command_breakpoints`; acceptance R-3 |
| 19 | Step into / over / out | ✔ Linux | `Debugger_stops_at_breakpoint_shows_stack_variables_and_steps` |
| 20 | Variable inspection | ✔ Linux | same test + manual CLI session; GUI variables tree **✗ unverified** |
| 21 | Function calls and arguments | ✔ Linux | call stack with arguments in the stepping test |
| 22 | Loops and conditional blocks | ✔ Linux | loop examples, conditional breakpoint inside a loop |
| 23 | Pipeline explanations | ✔ Linux | `Pipeline_inspector_infers_stage_types`, explain mode in CLI |
| 24 | Pipeline object handling | ✔ Linux | `Pipeline_observation_counts_objects_per_stage` |
| 25 | Interactive `Read-Host` | ✔ Linux · ✔ Windows (CLI) | worker input test passed on Windows 5.1/7; CLI piped input passed in run 48134267281 (after the BOM fix); GUI input bar **✗ unverified** |
| 26 | Script cancellation | ✔ Linux | `Pause_stops_a_running_script`, stop in `Stop_ends_an_endless_loop` |
| 27 | Infinite-loop cancellation | ✔ Linux | `Stop_ends_an_endless_loop`; manual `--time-limit 3` run (stopped after 3.0 s) |
| 28 | Output stream handling | ✔ Linux | streams test (output, error, warning, verbose, debug, information, host) |
| 29 | Formatting without changing behaviour | ✔ Linux | `Formatter_fixes_indentation_and_keeps_tokens` (token stream compared) |
| 30 | Original file preservation | ✔ Linux | `Run_preparation_never_touches_the_original`, fixes saved as a new file (CLI `fix --out`) |
| 31 | Offline operation | ✔ Linux (by design + inspection) | no network code in the application; worker sets `POWERSHELL_TELEMETRY_OPTOUT`; tests ran without network access to any service |
| 32 | Portable execution | ◐ | packaged self-contained `PowerShellDebugger-CLI.exe` ran on Windows (acceptance); `PowerShellDebugger.exe` (GUI) **✗ never started** |
| 33 | Safe testing of file operations | ✔ Linux | all tests use disposable temp folders; practice-mode test proves file commands outside the practice folder are blocked |
| 34 | Safe analysis of service/registry commands | ✔ Linux · ✔ Windows | practice mode simulates services; acceptance S01/S02 on Windows: real Spooler state and HideFileExt value unchanged |
| 35 | GUI responsiveness | ✗ unverified | analysis runs on a background thread (debounced), worker in a separate process, tool windows load off the UI thread – **not measured** |

## Manual GUI checklist (for a person on Windows 11)

Not executed yet. Each line: do → expect.

1. Start `PowerShellDebugger.exe` → German UI, empty-state hint, light theme (or Windows theme).
2. Toolbar DE/EN → all texts switch without restart. View → Dark → editor and panels dark.
3. Drag `Examples\Schulbeispiele\03-Move-Dcim\Move-Dcim_Fehler1.ps1` onto the window → opens in a tab, **nothing runs**, squiggle on line 44, finding in the list.
4. Click the finding → seven-part explanation; Corrections tab → diff; apply → one Ctrl+Z restores.
5. "Save as corrected copy" → new `_korrigiert.ps1`; original file unchanged (compare timestamps).
6. Ctrl+Shift+V with code in the clipboard → new tab, analysed, not run.
7. F9 on a line inside a loop, F5 → run dialog (practice preselected, security box, scanner limitation) → Debug → stops, yellow line, Variables tab filled; F10/F11/Shift+F11 step.
8. Right-click the breakpoint → condition `$i -eq 2` → stops only then.
9. Script with `Read-Host` → input bar appears; Enter sends; Escape cancels.
10. `while ($true) {}` → Shift+F5 stops within a few seconds; UI stays responsive while it runs.
11. Script with `param([string]$Name, [switch]$Force)` → parameter dialog; values reach the script.
12. Pipeline tab on `Get-ChildItem | Where-Object Length -gt 1kb | Sort-Object Length` → stages with types; Observe → observed counts.
13. Tools menu → each tool window opens and closes with Escape.
14. Ctrl+Alt+L on badly indented code → formatted, Ctrl+Z restores.
15. Close with a running script → question; after closing no `powershell.exe` worker remains (Task Manager).

## Known gaps

* No automated UI tests (WPF UI automation was out of reach without a Windows machine).
* The Windows runner is Windows Server without a desktop session; behaviour on Windows 11 with
  real user settings (AppLocker/WDAC policies, SmartScreen, OneDrive-redirected folders) is untested.
