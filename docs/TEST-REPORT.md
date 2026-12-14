# Test report

This report says exactly what was executed and where. Development happened in a Linux container;
Windows results come from the GitHub Actions `windows-latest` runner (Windows Server, not
Windows 11). The WPF GUI was first started by the user on Windows, where it crashed (see *GUI
start-up crashes*); after the fix an automated self-test opens every window and dialog on the
runner. Whatever needs a person looking at the window (layout, drag and drop, clipboard, the
debugger driven from the GUI) is still marked **unverified**.

## Environments

| Where | What ran | Status |
|---|---|---|
| Linux container (development) | .NET SDK 8.0.428, PowerShell 7.4.6 on Linux | executed – results below |
| GitHub Actions `ubuntu-latest` | build of all projects (GUI compile-only) + all tests with PowerShell 7 | configured in `.github/workflows/build.yml`; result: see the Actions tab |
| GitHub Actions `windows-latest` (run 48129721855) | all tests with **Windows PowerShell 5.1** and with PowerShell 7, packaging, `build/acceptance-windows.ps1` against the packaged `PowerShellDebugger-CLI.exe` | **executed**: 83/83 tests passed with 5.1 (0 skipped), 83/83 with PowerShell 7; package built; acceptance 14/16 – both failures were the same bug (see below) |
| GitHub Actions `windows-latest` (run 48134267281, after the fix) | same | **executed**: 124/124 tests with Windows PowerShell 5.1 (0 skipped), 124/124 with PowerShell 7, package built, **acceptance 16/16** |
| GitHub Actions `windows-latest` (run 48263125592) | same + single-file builds, acceptance with the single-file CLI, `PowerShellDebugger.exe --selftest` for the folder and the single-file build | **executed**: 124/124 (5.1), 124/124 (7), acceptance 16/16 (folder CLI) and 16/16 (single-file CLI), **GUI self-test passed for both builds** |
| The user's Windows PC, GUI 1.0.0 as first published | started `PowerShellDebugger.exe` | **crashed** with two XAML errors – fixed, see below |
| A real Windows 11 PC with the GUI after the fix | manual checklist below | **not executed** |

## GUI start-up crashes (found by the user)

The first published GUI showed "Unerwarteter Fehler" on Windows:

1. `Error at position (line 35, column 8): Cannot specify both inline RuleSet and RuleSet reference` –
   the syntax-highlighting file `PowerShell.xshd` gave the double-quoted string span both an inline
   rule set and a `ruleSet="Expandable"` reference. AvalonEdit refuses that when it loads the file.
2. `Set property 'System.Windows.Setter.Property' threw an exception.` – the tool-window style set
   `WindowStartupLocation`, which is a plain CLR property, not a dependency property, so a style
   cannot set it. Now set in code.

Neither error can appear in a build: WPF and AvalonEdit only check these when the window is created.
Two checks were added so that this kind of error is caught before a release:

* `build/check-xaml.ps1` (Linux CI): loads the compiled XAML (BAML) and checks every setter,
  trigger and template binding against the WPF reference assemblies.
* `PowerShellDebugger.exe --selftest` (`build/gui-selftest.ps1`, Windows CI): starts the real GUI,
  opens an example with errors, analyses it, opens all 8 tool windows, find/replace, the
  text prompt, the parameter dialog and the run confirmation (practice and real) in light/German,
  dark/English and light/German again; every window is rendered and closed. Any exception fails
  the step. It executes no script and saves no settings.

Self-test result on the runner (run 48263125592): `RESULT: PASSED` for the folder build and the
single-file build; all 15 windows were opened 3 times each (69 windows per build), 2 findings in
the example. The single-file build unpacked itself to
`C:\Users\runneradmin\AppData\Local\Temp\.net\PowerShellDebugger-1.0.0-win-x64\…` and found
its data there.

What the self-test does **not** prove: that the layout looks right, that clicks and keyboard
shortcuts work, or that running and debugging from the GUI works (the CLI acceptance checks cover
the same engine, but not the GUI wiring). That is what the manual checklist is for.

## Suggestion list blocked typing (found by the user, fixed in 1.1.1 and 1.1.2)

In 1.1.0 the user reported that every letter brought up the suggestion list and that nothing more could be
typed until Esc (screenshots: `-InputObject … -OutBuffer` after a normal word, `-ErrorAction` after `-e`).

1. **1.1.1** – while typing, the list matched entries that merely *contained* the letter, and offered
   parameters in a value position. Now only entries that start with the typed word, parameters in a value
   position only on request, and the list closes when nothing matches. The user confirmed this was not
   enough: the list still took the keyboard focus.
2. **1.1.2** – the cause: AvalonEdit's completion list is a window of its own, which took the keyboard focus
   on the user's PC. It was replaced by `Editor/SuggestionPopup.cs`, a popup inside the editor that cannot
   take the focus (nothing in it is focusable). Tab inserts, ↑/↓ choose, Esc closes, Enter is a new line.

New GUI self-test step `ide: typing a normal word does not open or keep the suggestion list` (CI run
48862630974, folder and single-file build, both `ok`): types `Write-Output hallo welt eins` character by
character and checks that no list opens and every character arrives; `Get-Ser` + `x` closes the list;
with the list open for `Get-Chil` the keyboard focus stays in the editor (`focus stayed in the editor: True`),
typing on works, Enter inserts nothing, Tab turns `Get-ChildIt` into `Get-ChildItem`. Keys are simulated
inside WPF, not with a physical keyboard. **The user then tested 1.1.2 by hand on Windows: it works.**
480/480 tests with Windows PowerShell 5.1 and with PowerShell 7 in the same run.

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
| 32 | Portable execution | ✔ Windows (CLI) · ◐ GUI | packaged self-contained CLI ran on Windows (acceptance), as folder build and as single file; `PowerShellDebugger.exe` (folder and single file) starts and opens every window (self-test); GUI interaction **unverified** |
| 33 | Safe testing of file operations | ✔ Linux | all tests use disposable temp folders; practice-mode test proves file commands outside the practice folder are blocked |
| 34 | Safe analysis of service/registry commands | ✔ Linux · ✔ Windows | practice mode simulates services; acceptance S01/S02 on Windows: real Spooler state and HideFileExt value unchanged |
| 35 | GUI responsiveness | ✗ unverified | analysis runs on a background thread (debounced), worker in a separate process, tool windows load off the UI thread – **not measured** |

## IDE features (added after 1.0.0 pre-release feedback)

* Core engine (`CodeNavigator`, `LiveTemplates`, `ProjectSearch`): 20 unit tests (outline, folds,
  scope-aware occurrences and rename, refusal of automatic variables and module commands,
  expand selection, breadcrumbs, templates, find in files, TODOs) – run on Linux, all passing.
* GUI: the self-test (`--selftest`) additionally opens a project folder (the Examples folder,
  listing only), fills the structure view, and on an unsaved in-memory document runs go to
  declaration, back/forward, find usages, rename + one undo, expand selection, line operations
  + undo, the Alt+Enter menu, the TODO view, parameter info and template popups, every quick-open
  mode, the find-in-files dialog and a search, and the keymap switch. Nothing is saved or run.
  Whether these steps pass on Windows is reported by the CI run – see the job summary.
* Not tested automatically: real keyboard input (the shortcut dispatch is exercised only through the
  action registry), mouse interaction (Ctrl+click, drag in the tree), and the look of the new panels.

## Lesson examples (exercise sheets 04/05, Survival Guide)

* 20 new examples with 44 scripts in `Examples/Unterricht`. All 92 example scripts of both
  collections are regression tests: every exercise with mistakes must report its expected rule,
  model solutions must not report unexpected errors or warnings (Linux, all passing).
* `ExampleCatalogTests`: loading both collections, filters (source, kind, level, topic, safety),
  search in titles and code, and a check that service/process/execution-policy commands in the
  lesson examples always carry `-WhatIf`.
* Not run: the lesson scripts themselves on Windows (they are only analysed; the Windows acceptance
  job analyses every example file).
* Found while writing them: `if ($a == 1)` also produced a confusing "unknown command =" warning
  next to the correct PSD1008 – fixed; the analyser does not report `myAdd(4, 5)` (calling a
  function with parentheses and commas) – known gap.

## Short forms (aliases such as gps, gsv, select)

* `ShortFormTests` (9 tests, Linux, all passing): aliases and abbreviated parameters are written out
  (`gps | sort cpu -desc | select -f 3` → `Get-Process | Sort-Object cpu -Descending | Select-Object -First 3`)
  and the result parses without errors; full names, strings, comments, `& 'name'`, functions and aliases
  defined in the script are left alone; parameter aliases (`-ea`, `-wi`) are written out; shortening uses the
  usual aliases and expanding it again restores the original exactly; the alias list finds `gsv` and
  `Select-Object`; the analyser reports no error or warning for typical short-form pipelines and still
  finds property typos behind aliases (`gps | select nmae`).
* Manual CLI runs (Linux): `aliases gsv`, `aliases Select`, `expand` on an 18-line short-form script
  (36 aliases + 8 parameters written out, saved as `_ausgeschrieben.ps1`), `shorten -` from standard input,
  and `expand … --out <original>` refused.
* GUI self-test step "ide: short forms": expand + one undo, shorten, alias items in the completion list,
  Alt+Enter on an alias offers "write out short forms", alias table search. Result: see the Windows CI run.
* Every alias (158 from the offline metadata of 5.1 and 7) is a separate test case
  (`Every_alias_is_understood_and_can_be_written_out`): no error, no warning, never "unknown command";
  writing it out gives valid code that resolves to a known command (except `ise`, an alias of the program
  `powershell_ise.exe`, which is left as it is). `foreach` is tested in a pipeline (`1 | foreach { $_ }`),
  because at the start of a statement it is the loop keyword.
  Found and fixed by this test: `md` was reported as "unknown command – did you mean cd?" and `man` / `ise`
  as "unknown command?" (the functions `mkdir` and `help` were missing from the metadata); `curl`, `wget`, `sc`,
  `lp`, `npssc` said the *command* only exists in 5.1 – now: "the alias … does not exist in PowerShell 7 –
  write Invoke-WebRequest" with a fix.
* Not tested: typing in the real completion popup, the look of the alias table.

## Setup script (Ausfuehrung-einrichten)

* `build/setup-test.ps1` runs in the Windows CI job on the disposable runner (Windows PowerShell 5.1):
  it simulates a fresh PC (CurrentUser policy `Restricted`, program files and a foreign file marked as
  downloaded), checks that the CLI reports a blocked run (exit 3), that `-Pruefen` changes nothing, that the
  setup sets CurrentUser to RemoteSigned without touching LocalMachine, unblocks only the program's files
  (the foreign file stays marked), that `run` and `debug` with a breakpoint then work, and that
  `-Rueckgaengig` resets CurrentUser to Undefined. Result: see the CI run.
* Not tested: a real fresh Windows 11 PC, a PC with a group-policy-set policy or AppLocker/WDAC, the
  interactive J/N prompts (CI uses `-Ja`).

## SmartScreen only once / Microsoft documentation offline

* SmartScreen: `build/gui-selftest.ps1` (CI) marks the GUI .exe as downloaded before the self-test and
  checks afterwards that the program removed the mark from its own file; `build/setup-test.ps1` does the
  same for the CLI and checks that the other program file was **not** touched. Not tested: the real
  SmartScreen dialog on a Windows 11 desktop (the runner has none).
* Microsoft documentation: 11 unit tests (pack contents and licence, command / about_ lookup incl. the
  5.1 fallback, links: relative, learn.microsoft.com, site-relative, `#anchor`, external; every table of
  contents entry opens a page; ranked and full-text search; Markdown → console text). Link check over
  all 2129 pages: about 97 % of the links open offline or as an internet link; the rest are links that
  are already broken in the Microsoft source. GUI self-test step: open `gsv` → Get-Service 5.1 with code
  blocks and links, follow a learn link to about_Functions 7.4 (version switches), open an article, search.
  CLI checked by hand on Linux: `msdoku`, `msdoku gsv`, `msdoku remoting 7.6`, `msdoku about_if`.

## Suggestions while typing / quick documentation

* 12 unit tests (`SmartCompletionTests`): commands after `| `; `Get-Service | select ` → Status/DisplayName
  as properties; `Sort-Object -Property Le` → Length; values for -ErrorAction, -ExecutionPolicy, -Scope,
  -Encoding; used parameters are left out; `$_.` in a `Get-Process` pipeline → CPU and Kill (method);
  `$files[0].Na` → Name; nothing inside strings and comments; examples parsed from the Microsoft page.
* GUI self-test step (in-memory document): `Get-Service | select ` → property list contains Status; `-` →
  parameters incl. -Property; quick documentation for `gsv` opens and closes; inserting an example adds a
  line and nothing runs; text restored.
* Not tested: the timing and feel of the popups while typing by hand, mouse hover.

## Middle-click auto-scroll

* 6 unit tests (`AutoScrollMathTests`): dead zone, direction, faster further away, upper limit, per axis.
* GUI self-test step: 400-line in-memory document, scroll viewer of the editor found, no scrolling inside the
  dead zone, scrolls down and back up, stops, text unchanged.
* Not tested: real mouse input (middle click, cursor shapes, hold-and-drag) – the self-test drives the scrolling
  step directly; this is item 23 of the manual checklist.

## Offline operation

* Static (every build, `build/offline-check.ps1`, called by `package.ps1`): the metadata of all 6 program
  assemblies and libraries (GUI, CLI, Core, Worker, AvalonEdit, Markdig) is read without running them; the build
  fails on any `System.Net.*` type (except `WebUtility`, text encoding), networking assembly or networking DLL
  (winhttp, wininet, ws2_32 …). Result: PASSED.
* Windows CI (`build/offline-ci.ps1`, disposable runner only): firewall rules block all outbound traffic of every
  program .exe in dist, powershell.exe (64/32-bit) and pwsh.exe; a probe proves powershell.exe has no internet.
  Then the acceptance checks (folder and single-file CLI, 16/16 each), both GUI self-tests and the setup test run.
  Result in CI run 48393345406: all passed; the firewall log showed 1 dropped outbound packet – the probe itself.
* Not tested: a real Windows 11 PC with Wi-Fi switched off (the runner is cut off by firewall rules instead),
  the SmartScreen dialog without network.

## Debugger extras, Pester, PSScriptAnalyzer and learning features

* Worker tests (`WorkerFeatureTests`, 7, real PowerShell processes on Linux pwsh 7.4 and in the Windows CI with
  5.1 and 7): executable lines, Pester blocks, line coverage counts (loop line × 3, never-run line 0), coverage
  together with breakpoint debugging, the console keeps variables between commands and forgets them after a
  reset, a Pester run with passed/failed results and a line filter (error line reported), PSScriptAnalyzer finds
  `PSAvoidUsingCmdletAliases` with a fix to `Get-ChildItem`.
* `InlineValuesTests` (2): values only on lines up to the paused line and only in the current function.
* `ExerciseCheckerTests` (4): **every** bundled exercise counts as unsolved as given and gets a hint; for every
  exercise with a model solution of the same script (`X_Fehler1.ps1` → `X.ps1`) the model solution counts as
  solved; hints get more detailed per level; a new syntax error is not accepted.
* `QuizTests` (3): four distinct options with the right answer for every card type; alias answers checked against
  the knowledge base; Leitner boxes move, learned cards are asked less, progress file round trip.
* `UserTemplateTests` (2), `PdfWriterTests` (3): templates file round trip and validation; the PDF has a correct
  cross-reference table (every offset checked), several pages, umlauts/€/– in WinAnsi, wrapped lines inside the
  margins; also opened with pypdf (strict mode) and `pdftotext` on Linux during development.
* GUI self-test steps (in-memory documents, nothing saved over user files): inline values, coverage and history
  marks; ▶ test marks for a Pester document; PSScriptAnalyzer merges findings; the console runs `$x = 41; $x + 1`
  (→ 42), keeps `$x` (`$x * 2` → 82) and refuses code with a syntax error; an exercise opens as an unsaved copy,
  is not solved as given, gives a hint and accepts the model solution; flash cards with a temporary progress file;
  the templates window offers the selection; the analysis PDF is produced in memory.
* Windows CI run 48406013208 (with all programs, powershell.exe and pwsh.exe blocked by the firewall): 413/413
  tests with Windows PowerShell 5.1 and with PowerShell 7, acceptance 16/16 (folder and single-file), all these
  self-test steps passed in **both** builds (PSScriptAnalyzer merged 2 findings, console returned 42 and 82, PDF
  4 KB). The previous run 48405565549 showed that the single-file build lacked the bundled modules (the step was
  skipped); fixed in the same release by bundling `Modules` into the .exe and making the step fail without them.
* Real runs **through the GUI** (Windows CI run 48408784292, folder and single-file build, practice mode; the
  self-test answers the run confirmation with "practice" instead of showing the dialog): a breakpoint on a loop
  line stops twice, values in the code show `$summe = 1   $i = 2`, the history goes back to step 1 (dashed line,
  `$i = 1`) and forward again (`$i` marked ● changed), the run finishes with `Summe: 6`; line coverage reports
  `1:1 2:1 3:3 5:1 6:0 8:1` (the never-run branch is 0); Pester started the way the ▶ menu does it: one test
  (1 failed, ✖ in the margin), then all (1 passed, 1 failed with "Expected 5, but got 4."); the console stops an
  endless loop and keeps working.
* Not tested automatically: real mouse clicks (on ▶, the history buttons) and the run dialog itself in these
  flows – the self-test calls the same code the clicks call.

## History, logpoints, tables, learning path, statistics, presentation, profiles, modules

* Unit tests (Linux pwsh 7.4 and Windows 5.1 / 7): `LocalHistoryTests` (3: versions newest first, same text is not
  stored twice, two saves in the same millisecond keep their order, the user's file is never touched, pruning keeps
  the newest 10 and drops versions older than 30 days or beyond 100, very large files are skipped),
  `LearningPathTests` (3: the bundled path is valid – every topic, example and exercise exists –, progress and
  "next lesson"), `MistakeStatisticsTests` (3: once per script and day, information findings do not count, file
  round trip, matching exercises), `CheatSheetTests` (3: every code snippet parses, PDF in German and English, every
  character can be shown in the PDF), `ParameterProfileTests` (2), `ModuleScaffoldTests` (3: all files parse, the
  manifest is a pure data hashtable, quotes are escaped, existing folders and bad names are refused, and the
  generated Pester tests **pass with the bundled Pester** – 2 passed, 0 failed), worker tests for logpoints and for
  Out-GridView in real and practice mode.
* Windows CI run 48420481156 (programs, powershell.exe and pwsh.exe blocked by the firewall): 433/433 tests with
  Windows PowerShell 5.1 and with PowerShell 7, acceptance 16/16 (folder and single-file), GUI self-test **PASSED in
  both builds** with these new steps:
  local history on a file in a disposable folder (3 versions, restore changes only the editor, one undo step);
  mistake statistics with a temporary file (`PSD2002×1`, not counted twice); learning path (12 lessons, data valid in
  the packaged build); cheat sheet PDF in German and English; presentation mode (scale 1.3, overlay
  "F9   Haltepunkt ein/aus"); parameter profiles with a temporary file (values restored, the SecureString value is not
  written); new module in a disposable folder (existing folder refused); a logpoint run printed
  `◆ [Zeile 2] Runde 1 | Runde 2 | Runde 3` without stopping; restart to cursor stopped at the caret line and the run
  then finished; `Out-GridView` in the console opened a table (5 rows × 2 columns, filter "4" → 2 rows).
* Found and fixed by these runs: an error message box blocked the self-test (now logged during the self-test);
  practice mode replaced Out-GridView with its text list, so no table appeared (now both: table + selection by
  number); **run / restart to cursor stopped at the cursor line in every loop iteration** – the cursor stop is now
  one-shot.
* Not tested automatically: real mouse clicks in these windows, printing the cheat sheet, the look on a projector.

## Manual GUI checklist (for a person on Windows 11)

Not executed yet (the automated self-test only covers "every window opens"). Each line: do → expect.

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
16. View › Keymap › IntelliJ → Help › Keyboard shortcuts lists Ctrl+B, Alt+F7, Shift+F6; double Shift opens Search everywhere.
17. File › Open folder → Examples → project tree; double-click a `.ps1` → opens, nothing runs. Alt+7 → structure lists the functions.
18. Ctrl+click a function call → jumps to its definition; Alt+← returns. Shift+F6 / F2 on a variable → rename, one Ctrl+Z restores.
19. Type `fe` + Tab → foreach template; Alt+Enter on a finding → menu with "Apply fix".
20. Type `gsv` → completion shows "gsv → Get-Service"; hover over `gps` → "gps → Get-Process"; Code › Write out short forms → full names, Ctrl+Z restores; Code › Alias table → search "Service".
21. Ctrl+F1 on `Get-ChildItem` → Microsoft documentation window shows its 5.1 page; switch version to 7.6 → same command in 7.6; click a link to an about_ topic → opens offline; Alt+← back; "Insert into editor" on an example → code in the editor, nothing runs; a link to learn.microsoft.com/dotnet asks before opening the browser.
22. Type `Get-Service | ` → command list with Where-Object/Select-Object first; type `select ` → Status, Name, DisplayName …; type `-` → parameters; choose `-ErrorAction` → values Stop, Continue …; in the list press F1 → Microsoft docs open; Ctrl+Q on `Get-Service` → quick documentation with examples; "Insert" → example in a new line, nothing runs; Esc closes; View › Suggestions while typing off → no automatic list.
23. Long script: middle click in the editor → circle with arrows; move the mouse down → scrolls, faster further away; left click → stops, caret did not move. Same in the Microsoft documentation window. Hold the middle button and drag → releasing stops. View › Middle-click auto-scroll off → middle click does nothing.
24. Turn Wi-Fi off (flight mode), then: start both programs, open an example, analyse, debug with a breakpoint, open the Microsoft documentation and the quick documentation → everything works; only "Open online …" cannot load the page.

25. Debug a loop with a breakpoint → grey values after the lines (`$i = 2`); F10 a few times → History tab lists the steps; ◀ shows an earlier step with ● for changed variables; the code was not run again.
26. Debug › Record line coverage on, run a script with an `if` whose branch never runs → green lines with "× n", the branch red; Hide coverage removes the colours.
27. Extras › Console: `$x = 41` Enter, `$x + 1` Enter → 42; ↑ recalls; Restart → `$x` is empty; `Remove-Item C:\Windows\x` → warning question first.
28. Open a file with `Describe`/`It` → ▶ in the margin; click → "Run this test" → Tests tab shows ✔/✖, the margin too; double-click a failed test → jumps to the line.
29. Analyze › Check with PSScriptAnalyzer on `gci | % { $_ }` → findings with source PSScriptAnalyzer, fix applies.
30. Extras › Beispiele → a `_Fehler` file → Als Übung öffnen → new unsaved tab + Exercise tab; Lösung prüfen → "0 von 1"; Tipp four times; fix it → "Geschafft"; the example file on disk is unchanged.
31. Extras › Quiz → answer with 1–4; Extras › Code-Vorlagen → new template `hallo`, save, type `hallo` + Tab in the editor → expands; File › Export › Analysis as PDF → opens in a PDF viewer with umlauts.
32. Save a script twice, File › Local history → versions listed; load the oldest → editor changes, file on disk not; Ctrl+Z.
33. Right-click a breakpoint in a loop → Convert to logpoint `Runde $i` → run: messages in the output, no stop.
34. Caret inside a loop, Debug › Restart to cursor → stops there once; F5 → runs to the end.
35. Run `Get-Service | Out-GridView` → table window, sort by Status, filter "Run".
36. Extras › Lernpfad → Weiter lernen; Öffnen on a topic → reference opens and the topic is ticked; open an exercise.
37. Save an own script with mistakes → Extras › Meine häufigsten Fehler lists them; Üben opens an exercise.
38. Hilfe › Spickzettel als PDF → print preview; View › Präsentationsmodus → bigger, F5 shows "F5 …" overlay.
39. Script with `param($Pfad)` saved → parameter dialog: Als Profil speichern "Test", reopen → choose Test → value filled.
40. Datei › Neues PowerShell-Modul → folder opens as project; Debuggen › Tests ausführen → 2 passed.

## Known gaps

* The only automated GUI test is the self-test (windows open and render without errors); no
  clicks, keyboard input or GUI-driven runs are automated.
* The Windows runner is Windows Server without a desktop session; behaviour on Windows 11 with
  real user settings (AppLocker/WDAC policies, SmartScreen, OneDrive-redirected folders) is untested.

## Solution first, more fixes, large output (CI run 48531471083)

* 446/446 automated tests with Windows PowerShell 5.1 and PowerShell 7 (13 new: `$_` in foreach, Format-Table
  moved/removed, function moved up, `Test-Path $x = $false`, `"$var.Prop"`, no false positives for `"$name.txt"`,
  demo script: all 8 findings fixable and the fixed script has no errors or warnings).
* GUI self-test, both builds: a practice run writing 30,000 lines finished in about 7.5 s, the list showed the last
  19,998 output lines, the window never blocked for more than 74 ms (before: one full list count and scroll per line).
* The fixed demo script was run with PowerShell 7 on Linux against a disposable test folder.
* **Not tested:** the new solution panel by hand in the GUI (only built and opened by the self-test).

## Test helpers: submission check, autosave, test-data folder, how-do-I search (CI run 48628141758)

* 480/480 automated tests with Windows PowerShell 5.1 and PowerShell 7. New: submission check (good script passes
  all 10 points; header, short forms, untyped parameters, `C:\Users\…` paths, PS 7-only syntax, umlauts without BOM,
  unsaved and untested scripts are reported; inserted header parses), autosave (backups of a crashed session are
  found, a running or cleanly closed session is not, discard refuses foreign folders), test-data folder (created,
  refilled, deleted only inside its parent, also with a read-only file), how-do-I search (60 recipes analysed for
  5.1 and 7 without errors or warnings, 14 typical German/English questions find the right recipe among the first
  three), and a worker that had to be killed on stop is replaced on the next run.
* GUI self-test, both builds: submission check on a file in a disposable folder (short forms written out, header
  inserted as one undo step, file saved with BOM), how-do-I search inserts a snippet as one undo step, test-data
  folder created/refilled/deleted in a disposable folder, autosave writes and removes backups and restores a
  simulated crashed session as an unsaved tab. Screenshots of the three new windows were checked.
* **Not tested:** a real crash of the GUI followed by a restart (only simulated), and the new windows by hand.

## 1.1.4: variables, [Math]::, Out-GridView -PassThru selection, exercise checks (CI run 49005819894)

* 568/568 automated tests with Windows PowerShell 5.1 and PowerShell 7. New: `[Math]::`/`[string]::`/`[IO.Path]::`
  members and type names after `[` (an index such as `$liste[0]` is not a type), types of the user's own variables
  from calculations (`((4 + 100) * 8 + 62000) / 20000` → Double, `[Math]::Round(…)` → Double, `3 + 4` → Int32),
  enum values for `-ForegroundColor`, `[Random]::new()` and `.Next`, rules PSD3007 / PSD5010 / PSD6009 with 8, 6 and
  6 cases that must not be reported, 10 new how-to recipes (analysed without warnings; the platform-independent ones
  were also run with PowerShell and gave the expected output).
* Worker, run for real with PowerShell: `Out-GridView -PassThru` asks for a selection and passes only rows 1 and 3
  on; Cancel in `Get-ChildItem *.jpg | Out-GridView -PassThru | Remove-Item` deleted nothing; practice mode with
  `-OutputMode Single` passes the one chosen row.
* GUI self-test, both builds: a bare `$` offers the script's own variables first (`$anzahl $pi $radius $umfang …`),
  `$pi` and `$ra` select `$pi` / `$radius`, `[Math]::` offers 46 entries and `Ro` selects `Round`, `[Ma` offers
  `Math`; the selection dialog returns the chosen rows and nothing after Cancel; in a console run only the chosen
  rows 2 and 4 of 5 reached the next command.
* Found by the first CI run (49004966532) and fixed: when a variable was written `$PI` in one place and assigned as
  `$pi` in another, the list showed the spelling found first; assigned variables now come first, spelled as assigned.
* **Not tested:** the selection dialog clicked by hand (only driven by the self-test) and the console version's
  numbered selection typed by a person.

## 1.2.0: logic and task errors (CI run 49257827589)

* 659/659 automated tests with Windows PowerShell 5.1 and PowerShell 7 (Linux: 659/659 with PowerShell 7.4). New:
  `LogicAndTaskRuleTests` (81 tests). The 20 required cases (Get-Service instead of Get-Process, Used instead of
  Free, -Directory instead of -File, -like instead of -match, FullName/Name, -ExpandProperty with several properties,
  `$_` outside a pipeline, Substring indices, random limits, updates at the wrong place in a loop, log file start
  index, registry values, missing -PassThru, pipeline order, conversions without error handling, number bases, time
  formats, file size and encoding, repeated event log registration, function instead of script) plus 18 further cases.
  Each: the finding, its kind, safe correction or suggestion; the correction is applied and analysed again – the
  finding is gone, 0 parse errors, no new errors, no 5.1 compatibility finding.
* 36 correct scripts must not raise an error or warning of the 36 new rules; two combined scripts with 4 and 5
  mistakes report all of them, and applying every correction leaves a clean, parseable script; "Fix all" applies
  safe corrections only (suggestions stay open); a finding on a line that changes the system carries a safety note;
  analysing `Remove-Item` / `Set-ItemProperty` / `Stop-Process explorer` runs nothing (the temp file still exists);
  every new rule has German and English texts; a value after a misspelled parameter (`-Nmae Spooler`) is no longer
  offered a second parameter name.
* Example regression: new collection entry `Schulbeispiele/09-Logik-und-Aufgabenfehler` (5 model solutions,
  5 broken variants with their expected rules). The 92 existing example scripts: no finding of the 36 new rules
  (no false alarms), all expected findings unchanged.
* 25 probe scripts (one or more per required case) analysed with the console version: all detected except
  `Get-Process | Select-Object Name, Id | Stop-Process -WhatIf`, which is correct (Id binds by property name).
  Their corrected versions checked with PSScriptAnalyzer `PSUseCompatibleSyntax` for 5.1: 0 findings (a control
  script with `?:` and `??` gives 2).
* Windows runner: 659/659 with Windows PowerShell 5.1 and 659/659 with PowerShell 7; package
  `PowerShellDebugger-1.2.0-win-x64` (portable folder + single-file .exe) built; offline acceptance checks run by
  Windows PowerShell 5.1 16/16 (folder build) and 16/16 (single-file CLI); setup script end-to-end passed.
* GUI: compiled on Linux, XAML check 0 problems; GUI self-test on Windows passed for the folder and the single-file
  build, including "Fix all" (no errors or warnings left after it).
* **Not tested:** the new GUI elements (kind in the detail head, ✎ badge, "Vorschlag" tag, safety box) clicked by
  hand; the task-context heuristics with real pupils' scripts beyond the exercise examples.

## 1.2.0: folders and CI reports, error messages, runtime errors, recipes (CI run 49256916357)

Built from two parallel sessions plus two helper agents and merged on one branch.

* 872/872 automated tests on Linux with PowerShell 7.4.6 after merging both sessions (worker integration
  tests included); on Windows (CI run 49256916357) all tests with Windows PowerShell 5.1 and PowerShell 7, the
  GUI self-test (including the new steps "analysis: whole folder" and "tool: explain error message"), packaging
  and the offline acceptance checks passed. New:
  * error-text parser: Windows PowerShell 5.1 in English and German (prompt line skipped), PowerShell 7 ConciseView
    with colour codes, several errors in one paste, a bare message, a path at the start is not taken for a command;
    real `pwsh` output of a failing script is parsed and explained;
  * folder scan: tool folders (`node_modules`) and `--exclude` skipped, rule filter, missing folder reported;
    SARIF 2.1.0 checked structurally (rule index, URIs with forward slashes and `%20`, fixes, `%SRCROOT%`), JUnit
    XML (failures only at the threshold, none with `--fail-on none`), HTML (no `<script>`, no external links,
    script text escaped), JSON totals;
  * runtime errors: about 125 cases with error id, exception type, category and message recorded with PowerShell
    7.4.6, each must select the expected entry (about 20 of them check that older entries still match); all 101
    entries have German and English texts, valid regexes and existing knowledge-base topics;
  * how-to recipes: 124 recipes unique, bilingual, parse without errors, analysed for 5.1 and 7 without errors or
    warnings, no destructive command outside comments, 68 German/English questions find the new recipe among the
    first three;
* By hand on Linux: `scan Examples` (92 files, before the ten examples of `09-Logik-und-Aufgabenfehler` were merged) with SARIF, JUnit and HTML (screenshot of the HTML report checked),
  `error` with 5.1 English/German text and real PowerShell 7 output (2 errors, both explained), `watch` re-analysed
  a file 3 s after it was changed, `rules`, `rules PSD2002`, `rules --markdown`.
* GUI: compiled, XAML check 0 problems; the two new windows/commands were added to the GUI self-test.
* **Not tested:** the two new GUI windows clicked by hand (only the automated self-test); Windows-only runtime
  errors (CIM, event log, remoting, too-long paths) and the German message patterns were not produced on a real
  Windows machine and come from knowledge of the Windows texts.

## 1.2.0: review before release (CI run 49268810187)

Both sessions' work was merged on one branch (the 659/659 and 872/872 above are the totals of each branch before
the merge) and then reviewed in four parts by separate reviewers who ran the code: the 36 new rules, the
console commands/error-text parser/reports, the runtime-error and recipe data, and the GUI and documentation.
Every finding was reproduced before it was fixed; each fix has a regression test.

* 983/983 automated tests on Linux with PowerShell 7.4.6; on Windows (CI run 49268810187) all tests with Windows
  PowerShell 5.1 and PowerShell 7, the GUI self-test, packaging and the offline acceptance checks passed.
* Rules (32 + 2 new tests): PSD6010 took ordinary wildcards and paths (`C:\Daten\*`, `*.*`) for regular
  expressions and its "safe" fix produced invalid ones; crashes in the task rules (a member expression in a
  `param()` default, a huge number in a comment) silently dropped a whole rule set; fixes that changed what a
  correct script does (PSD5013, PSD4009, PSD4012, PSD2015, PSD7008) are now suggestions or not reported; Error
  severity on correct code (`Wait-Process notepad`, `[int]$x = "0xFF"`, a foreach variable reusing a name);
  14 warning false positives; wrong texts (PSD6020 encodings, PSD6017). All 102 example scripts: the expected
  findings of `09-Logik-und-Aufgabenfehler` are still found, the correct examples get no new-rule finding.
* Error-text parser (7 new tests, real `pwsh` output): one-line PowerShell 7 errors with prompt lines were merged
  into one; a grid header without a file was not recognised; the message of a 5.1 parse error was lost; normal
  script output piped in with `2>&1` was mixed into the messages; huge line numbers and pathological input
  threw. The open script's findings are only attached to errors that name that script.
* Folder scan and reports (27 new tests): `**` in `--exclude` lost the folder boundary and `.\Tests\` did not
  work; `watch` ignored `--exclude`/`--include`; more scripts than the file limit passed silently (now a failure,
  `--max-files`); SARIF root URI and JUnit names with unusual characters; full paths in compiler lines.
* Data (36 new tests): the explanation of "target exists" claimed Copy-Item does not overwrite (it does,
  silently); access denied on a folder now first asks whether the path is a folder; HTTP errors and SSL/TLS
  failures are told apart; a recipe whose `-ErrorVariable` demo showed nothing; wildcard brackets; small wording.
* GUI (by code review, compiled; XAML check 0 problems; 7 new tests for the shared parts): "Save as corrected copy" applied suggestions;
  PSScriptAnalyzer findings were labelled "logic error"; the error-message window analysed on the UI thread and
  could blame the wrong open script; the folder scan had no limit on listed findings and no guard against a
  second run; the new commands were missing from Find Action.
* **Not tested:** the GUI windows clicked by hand; German Windows PowerShell 5.1 message texts of the new
  runtime-error patterns on a real German Windows.

## 1.2.0: test cases A–C (Schulbeispiele › 10)

The four exercises A (`Set-HiddenFiles.ps1`), B1 (`suchmich.log` of exactly 2 MiB), B2 (`Rename-Newfiles`) and
C (`Schachbrett.ps1`) were added word for word as model solutions, each with one broken variant.

* Model solutions: no error or warning. The findings are only notes and tips that are correct: registry change
  (PSD8004) and `Stop-Process` (PSD8003) in A, `explorer.exe` without `-FilePath` (PSD2010, tip), `Out-File`
  writes a file (PSD8001) in B1, `-WhatIf` is only a dry run (PSD8001, tip) in B2, nothing in C. B1 is checked
  against its own task comment ("genau 2 MiB"): ASCII + `-NoNewline` gives 2,097,152 bytes, so PSD6020 stays silent.
* Typical mistakes in these exercises that were **not** found before and now are:
  `$mode -eq 1 -or 2` (new PSD3009: the 2 is not compared, the condition is always true),
  `$zeile + $spalte % 2 -eq 0` (new PSD3010: `%` before `+`) and `[ConsoleColor]$b1 = "Gelb"` (PSD6002, new
  variant for enumerations, suggests `"Yellow"`). Already found: `if ($mode = 0)` (PSD3005), `Out-File` without
  `-Encoding`/`-NoNewline` (PSD6020: 4,194,310 instead of 2,097,152 bytes), `Out-GridView` without `-PassThru` (PSD5014).
* 21 new tests in `ExerciseRuleTests` (each rule with correct counterparts that must stay silent, German and
  English texts, the fixes); the example regression covers the 8 new files. All 110 example scripts: expected
  findings only. 1012 tests in total (992 passed, 20 Windows-only skipped on Linux).
* **Not run here:** the scripts themselves (they change the registry, restart Explorer, write to `$HOME` or open
  `Out-GridView`); this needs Windows.

## 1.2.1: colours of Write-Host

Found by the user with `Schachbrett.ps1`: `Write-Host -ForegroundColor`/`-BackgroundColor` showed no colours. Cause:
the worker's host received the colours (`Write(ConsoleColor, ConsoleColor, string)`) and dropped them.

* PowerShell 7.6 drops the colours before calling the host's `Write` when `$PSStyle.OutputRendering` is
  `PlainText` (which the worker sets so that no ANSI codes reach the output); 7.4 and 5.1 do not. The first CI run
  of the fix failed exactly there (Linux and Windows with PowerShell 7, the runners have 7.6; 5.1 passed).
  PowerShell hands the whole Write-Host record to `WriteInformation` just before, colours included: the worker now
  takes them from there. `OutputRendering = 'Host'` was tried and rejected – it lets ANSI codes into the output.
* Fixed along the whole way: worker host and output batching (a colour change starts a new chunk), protocol
  (`fg`/`bg`), line assembly (`OutputLineBuilder`, new in Core so it can be tested without Windows), output panel,
  console pane, console version.
* 1023/1023 tests on Linux with PowerShell 7 on the PATH, so for the first time here also the 20 worker tests that
  are skipped without PowerShell. New: 10 unit tests (pieces of one `-NoNewline` line, joined pieces, background,
  unfinished line, colour names, protocol) and 1 worker test with a real `Write-Host` run.
* Worker, feature and colour tests (33) also with PowerShell 7.6.11: all passed.
* By hand: `PowerShellDebugger-CLI run Schachbrett.ps1` in a pseudo-terminal prints `ESC[33mX` and `ESC[35m-`
  (yellow and magenta) in a chessboard pattern, with PowerShell 7.4.6 and 7.6.11. XAML check: 0 problems.
* Found on the way, also in 1.2.0: with PowerShell 7, `Get-ChildItem` folder names and texts built with `$PSStyle`
  reach the output with raw ANSI escape codes – fixed next, see below.
* **Not tested by hand:** the colours in the GUI windows (needs Windows); covered only by compiling and the GUI self-test.

## 1.2.1: ANSI escape codes in the output (PowerShell 7)

With PowerShell 7 the output panel and `PowerShellDebugger-CLI run` showed raw escape codes, e.g.
`^[[44;1mUnterordner^[[0m` and `^[[32;1mIgnoreCase : ^[[0m`. The script of the bug report (`Get-ChildItem`, a
`$PSStyle` string, `Select-String`) gave 44 ESC characters on 12 lines with 7.4.6 and with 7.6.11.

* Cause, found with a trace of the worker's host: PowerShell 7 formats table headers, list labels and file names with
  ANSI sequences, and `$PSStyle.OutputRendering = 'PlainText'` (set by the worker) does not stop that for a custom
  host – only PowerShell's own console host removes them. Every path reached `DebugHostUI` unchanged: `WriteLine`
  (formatted output, `Write-Host`, `Write-Information`), `Write(ConsoleColor, ConsoleColor, string)`,
  `WriteWarningLine`, and the error records (`Write-Error` message). Native programs were already clean (Core strips
  the worker's own stdout). `OutputRendering` stays `PlainText` (`Host` was tried before and leaks the same codes).
* Fix: new `AnsiText` in the worker. `DebugHostUI` removes CSI, OSC (hyperlinks, window titles) and other escape
  sequences from everything it writes; SGR colours become the existing `fg`/`bg` output colours, as the Windows
  console maps them (`ESC[31m` DarkRed, `ESC[91m` Red, bold makes the 8 basic colours bright: table headers Green;
  256 and true colours: nearest console colour). Like a terminal, a colour lasts until a reset; each run starts
  without colour. Inside `Write-Host -ForegroundColor` text a reset goes back to the Write-Host colour. Warning,
  verbose, debug and error lines, prompts and error records are only cleaned.
* Result: 0 ESC characters for the bug report script and for a wider script (warning, hyperlink, `Write-Error`),
  with 7.4.6 and 7.6.11. In a pseudo-terminal the CLI prints the headers green, the folder on blue and "rot" red with
  its own colours.
* Tests: 7 unit tests for `AnsiText` (compiled into the test project, so no PowerShell is needed) and the worker test
  `Ansi_escape_sequences_do_not_reach_the_output`, which fails with the 1.2.1 worker before this fix (escape
  characters in the host chunks) and passes after it. 1031/1031 tests with PowerShell 7.4.6 and with 7.6.11
  (`Write_Host_colours_reach_the_output` included).
* **Not tested here:** Windows PowerShell 5.1 and the GUI (needs Windows; the worker test also runs there in CI).
