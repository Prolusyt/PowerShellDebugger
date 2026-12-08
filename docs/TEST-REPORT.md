# Test report

This report says exactly what was executed and where. **Nothing here was run on Windows by the
author of this version**: the development environment was a Linux container. Windows-only
behaviour (the WPF GUI, Windows PowerShell 5.1, drag and drop, clipboard, the packaged `.exe`
files) is marked **unverified** unless a run on Windows is listed.

## Environments

| Where | What ran | Status |
|---|---|---|
| Linux container (development) | .NET SDK 8.0.428, PowerShell 7.4.6 on Linux | executed – results below |
| GitHub Actions `ubuntu-latest` | build of all projects (GUI compile-only) + all tests with PowerShell 7 | configured in `.github/workflows/build.yml`; result: see the Actions tab |
| GitHub Actions `windows-latest` | all tests with **Windows PowerShell 5.1** and with PowerShell 7, packaging, `build/acceptance-windows.ps1` | configured; **not yet observed by the author** – see the Actions tab and the `test-results-windows` artifact |
| A real Windows 11 PC with the GUI | manual checklist below | **not executed** |

## Automated results (Linux, PowerShell 7.4.6)

`dotnet test tests/PSDebugger.Tests` – **all tests passed** (see the summary at the end for the
count of the final run). Test groups:

| Group | Tests | What they check |
|---|---|---|
| `AnalyzerTests` | snippets, fix tests, placeholder corpus | specific rules fire / do not fire, fixes produce valid code, every rule text (de/en) has its placeholders filled for a corpus covering 62 rules |
| `ExampleRegressionTests` | 49 | every school example: correct versions have no unexpected findings, broken versions produce the expected rule ids |
| `ToolsTests` | 12 | diff, export (seven parts), minimal fixes, formatter keeps tokens, output compare, path helper, pipeline builder/inspector, regex/wildcard tester, run preparation never touches the original, runtime error explainer fallback |
| `WorkerIntegrationTests` | 9 | real script runs in a worker process: streams, errors, exit code, breakpoints (line/conditional/command), call stack, variables, stepping, pause, stop of an endless loop, terminating error position, practice mode (simulated services, file commands blocked outside the practice folder), pipeline observation, worker crash recovery |
| `OutputEstimatorTests` | see final count | estimated output and its certainty labels |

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
| 9 | Spaces and Unicode in files/paths | ✔ Linux (CLI) · CI (5.1) | manual CLI run with `Ordner mit Ümläut €`; acceptance R51-1 (UTF-8 BOM, umlauts, 5.1) |
| 10 | Windows PowerShell 5.1 compatibility | ◐ | 5.1-vs-7 compatibility rules ✔ Linux; **running under 5.1: CI only** (`PSDEBUGGER_TEST_ENGINE=powershell`, acceptance) |
| 11 | PowerShell 7 compatibility | ✔ Linux | all worker integration tests ran on pwsh 7.4.6 |
| 12 | Clipboard input | ◐ | paste-as-new-script is implemented in the GUI – **✗ unverified**; CLI stdin / paste mode ✔ Linux |
| 13 | Drag and drop | ✗ unverified | GUI only (opens files, never runs them) |
| 14 | Multiline console input | ✔ Linux | CLI analysis of a multi-line pipeline from standard input; CLI paste mode |
| 15 | Correct line/column diagnostics | ✔ Linux | snippet tests assert positions; CLI output shows `^^^` under the exact fragment |
| 16 | Real script execution | ✔ Linux · CI | `Runs_script_and_captures_streams_errors_and_exit_code`; acceptance R*-1 |
| 17 | Runtime exception handling | ✔ Linux | `Terminating_error_reports_position_and_failed_status`, error explainer tests |
| 18 | Breakpoint execution | ✔ Linux · CI | `Debugger_stops_at_breakpoint…`, `Conditional_and_command_breakpoints`; acceptance R*-3 |
| 19 | Step into / over / out | ✔ Linux | `Debugger_stops_at_breakpoint_shows_stack_variables_and_steps` |
| 20 | Variable inspection | ✔ Linux | same test + manual CLI session; GUI variables tree **✗ unverified** |
| 21 | Function calls and arguments | ✔ Linux | call stack with arguments in the stepping test |
| 22 | Loops and conditional blocks | ✔ Linux | loop examples, conditional breakpoint inside a loop |
| 23 | Pipeline explanations | ✔ Linux | `Pipeline_inspector_infers_stage_types`, explain mode in CLI |
| 24 | Pipeline object handling | ✔ Linux | `Pipeline_observation_counts_objects_per_stage` |
| 25 | Interactive `Read-Host` | ✔ Linux (CLI) · CI | worker input requests in integration tests; acceptance R*-2; GUI input bar **✗ unverified** |
| 26 | Script cancellation | ✔ Linux | `Pause_stops_a_running_script`, stop in `Stop_ends_an_endless_loop` |
| 27 | Infinite-loop cancellation | ✔ Linux | `Stop_ends_an_endless_loop`; manual `--time-limit 3` run (stopped after 3.0 s) |
| 28 | Output stream handling | ✔ Linux | streams test (output, error, warning, verbose, debug, information, host) |
| 29 | Formatting without changing behaviour | ✔ Linux | `Formatter_fixes_indentation_and_keeps_tokens` (token stream compared) |
| 30 | Original file preservation | ✔ Linux | `Run_preparation_never_touches_the_original`, fixes saved as a new file (CLI `fix --out`) |
| 31 | Offline operation | ✔ Linux (by design + inspection) | no network code in the application; worker sets `POWERSHELL_TELEMETRY_OPTOUT`; tests ran without network access to any service |
| 32 | Portable execution | ◐ | package layout ✔ Linux (CLI against `dist/`); `.exe` start **✗ unverified** / CI packaging |
| 33 | Safe testing of file operations | ✔ Linux | all tests use disposable temp folders; practice-mode test proves file commands outside the practice folder are blocked |
| 34 | Safe analysis of service/registry commands | ✔ Linux · CI | Spooler and HideFileExt examples are analysed only; practice mode simulates services; acceptance S01/S02 compare the real service state and registry value before/after |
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
* Windows PowerShell 5.1 results depend on the CI run; if it fails, the failure details are in the
  `test-results-windows` artifact (`acceptance-report.md`, TRX files).
