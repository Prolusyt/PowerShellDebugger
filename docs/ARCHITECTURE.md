# Architecture

```
┌────────────────────────┐   ┌───────────────────────────┐
│ PowerShellDebugger.exe │   │ PowerShellDebugger-CLI.exe│
│ WPF + AvalonEdit       │   │ menu, commands, --json    │
└───────────┬────────────┘   └─────────────┬─────────────┘
            │        PSDebugger.Core (net8.0)            │
            ├──────────────────────────────────────────┤
            │ Parsing   PowerShell parser (SMA 7.4) → AST, tokens, encodings
            │ Analysis  Analyzer + rule classes, type inference, metadata lookups
            │ Explain   3-level explanations, Formatter, OutputEstimator
            │ Knowledge offline command reference / topics (de, en)
            │ Pipeline  static pipeline inspector, pipeline builder
            │ Tools     wildcard/regex tester, path helper, diff, compare
            │ Execution EngineLocator, RunPreparation, PracticeEnvironment,
            │           DebugSession ⇄ WorkerClient (named pipe, JSON lines)
            │ Export    text / HTML reports and run logs
            └───────────────┬──────────────────────────
                            │ named pipe (per session, random name, current user only)
             ┌──────────────┴──────────────┐
             │ powershell.exe 5.1 / pwsh 7 │  -NoProfile -NonInteractive [-STA]
             │ PSDebugger.Worker.dll       │  netstandard2.0, loaded with Assembly.Load
             │  runspace + custom PSHost   │
             │  debugger (Debugger.DebuggerStop), breakpoints
             │  output batching, value inspector, safe-expression filter
             └─────────────────────────────┘
```

## Why a separate process

* The script runs in the **real** Windows PowerShell 5.1 (or PowerShell 7) – the same engine,
  modules, providers and formatting the learner uses in a console. Analysing with SMA 7.4 in
  the application and running in 5.1 is deliberate: the parser is the same language; 5.1-only
  differences are reported as compatibility findings.
* A crashing or hanging script cannot take the editor down. *Stop* first asks the worker to stop
  the pipeline and, after a grace period, ends the process tree.
* No PowerShell runtime is loaded into the GUI process, so the GUI never executes script code.

## Worker protocol

* JSON objects, one per line, over a named pipe created by the application
  (`PipeOptions.CurrentUserOnly`).
* Requests carry an `id`; the worker answers with the same `id`. Events (`output`, `error`,
  `stopped`, `resumed`, `input`, `progress`, `pipeline`, `completed`) have no id.
* Commands: `run`, `input`, `stop`, `pause`, `resume` (continue / stepInto / stepOver / stepOut),
  `variables`, `expand`, `evaluate`, `callstack`, `setBreakpoints`, and the tool requests
  `parse`, `metadata`, `help`, `evalSafe`, `pssa`, `resolveCommands`.
* Paths and the pipe name are passed in environment variables (no quoting issues with spaces,
  quotes or Unicode) and removed from the worker's environment right after start.
* `POWERSHELL_TELEMETRY_OPTOUT=1` and `POWERSHELL_UPDATECHECK=Off` are set for the worker.

## Running a script (GUI and CLI follow the same steps)

1. Fresh analysis. **Parse errors → no run.**
2. Confirmation dialog: practice or real, working directory, time limit, security findings and the
   scanner limitation. Nothing runs without it.
3. Script parameters (`param()` block) are asked for in a dialog; values are remembered per tab.
4. `RunPreparation`: unsaved editor text is written to a temporary copy (UTF-8 with BOM so that
   5.1 reads umlauts correctly); `PathMapper` maps locations in the copy back to the editor tab.
5. `PracticeEnvironment` (practice mode): a new folder under `%TEMP%\PowerShellDebugger\Uebungsordner\<date-time>-<id>`
   with sample files; old folders are removed after two days.
6. `DebugSession.StartAsync` starts or reuses the worker, sets breakpoints, runs the script in a new
   runspace. With *Debug* and no breakpoints the debugger stops at the first statement.
7. Output arrives in batches per stream; errors are explained by `RuntimeErrorExplainer`
   (data/Rules/runtime-errors.json).

## Data files

| Folder (repo → package) | Content |
|---|---|
| `data/Rules` → `Data/Rules` | rule texts (de/en, variants), runtime error explanations |
| `data/Localization` → `Data/Localization` | UI texts (`*.loc.json`, `{"key":{"de":..,"en":..}}`) |
| `data/Metadata` → `Data/Metadata` | command/parameter metadata 5.1 + 7.4, aliases, type members |
| `data/KnowledgeBase` → `KnowledgeBase` | command reference and learning topics |
| `Examples` | school examples, broken variants, README per exercise |

`DataPaths` finds these folders both in the repository layout and in the package layout;
`PSDEBUGGER_HOME` overrides the location. A folder `UserData` (or a file `portable.txt`) next to
the program switches settings and logs to portable mode.

## GUI structure

* `MainWindow.xaml(.cs)` – documents, files, menus, shortcuts, tool windows
* `MainWindow.Analysis.cs` – background analysis (debounced), diagnostics list, 7-part detail
  view, corrections (diff, apply, save copy), formatter, explain mode, pipeline view, help
* `MainWindow.Debug.cs` – run/debug commands, run dialog, output/error/variables/watch/call stack
  views, input bar, breakpoints, run status, run log export
* `Editor/` – `ScriptEditor` (AvalonEdit subclass), highlighting (`PowerShell.xshd` with theme
  colours), breakpoint margin, squiggles, execution marker, bracket matching, completion,
  indentation
* `Tools/` – reference, examples, pattern tester, evaluator, pipeline builder, object inspector,
  path helper, compare; `Dialogs/` – run confirmation, parameters, find/replace, text prompt
* `Themes/` – `Light.xaml`, `Dark.xaml` (brush and colour keys), `Controls.xaml` (styles)
* `Localization/LocSource` – `{l:T key}` markup with live language switching
