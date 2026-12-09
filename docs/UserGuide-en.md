# PowerShell Debugger – User guide

A tool for **understanding, checking and debugging** PowerShell scripts. It works completely
offline and uploads nothing. The primary target is **Windows PowerShell 5.1**; PowerShell 7 is
used when it is installed. The interface is German by default – switch with the **DE/EN** button.

> **Verification status of this version:** the graphical interface was compiled but not started
> on a Windows PC by the author of this version. Analysis, the console program and the debugger
> are covered by automated tests (see [TEST-REPORT.md](TEST-REPORT.md)).

## 1. Getting started

1. Single-file version: just start `PowerShellDebugger-<version>-win-x64.exe` (it unpacks itself
   to `%TEMP%\.net\` on the first start, which takes a few seconds).
   ZIP version: extract the whole ZIP file (do not start the program from inside the ZIP).
2. Start `PowerShellDebugger.exe` – or `PowerShellDebugger-CLI.exe` for the console.
3. No installation needed. Settings are stored in `%LOCALAPPDATA%\PowerShellDebugger`, or in
   portable mode in a folder `UserData` next to the program.

The program is not code-signed; SmartScreen may warn on first start.

## 2. Layout

* **Left:** editor with tabs, line numbers, breakpoint margin, error squiggles.
* **Right:** Analysis · Explanation · Corrections · Pipeline · Help.
* **Bottom:** Output · Errors · Variables · Call stack · Watch · Breakpoints ·
  Expected vs. actual · Run status.
* **Toolbar:** mode, PowerShell version, debug buttons, School Mode, language.
* **View menu:** light / dark / follow Windows theme, word wrap, line numbers, zoom.

### Opening, dropping and pasting scripts

* **Open**: File → Open (Ctrl+O) or File → Recent files. Paths with spaces and Unicode work; the
  encoding (UTF-8 with/without BOM, UTF-16, ANSI) is detected and shown in the status bar.
* **Drag and drop**: drop one or more `.ps1` files from Explorer onto the editor – each opens in
  its own tab. Folders are not opened.
* **Paste**: **Ctrl+Shift+V** pastes clipboard code as a new script (or Ctrl+V into an open one).
  Pasted code is analysed immediately but never run.
* **Other files** (e.g. `.txt`) open for reading and analysis only; a yellow banner says so.

### Choosing the PowerShell version

The **PowerShell** list in the toolbar selects *Windows PowerShell 5.1* or *PowerShell 7*
(when installed) – that version runs the script. The **analysis** checks against the target
version independently (Analyze → Target PowerShell). Help → Installed PowerShell versions shows
what was found. In the console: `--engine 5.1` or `--engine 7`.

## 3. Modes – when does anything run?

| Mode | What happens |
|---|---|
| **Analysis only** (default) | **Nothing** runs. Analysis, explanations, corrections, the pipeline view and the estimated output work without execution. |
| **Practice** | The script really runs, but in a separate practice folder with sample files. Relative paths point there. File commands such as `Remove-Item`, `Move-Item`, `Copy-Item`, `New-Item`, `Set-Content` only act inside the practice folder; services, stopping processes, the HideFileExt registry value and system commands (`Restart-Computer` …) are only **simulated**. **Not a sandbox**: .NET calls, external programs and module-qualified commands are not intercepted. |
| **Real** | The script runs in the chosen working directory with your permissions, as in a PowerShell console. |

Opening, dropping or pasting a script **never** runs it. Every run shows a confirmation dialog
with the PowerShell version, practice/real choice, working directory, time limit, every security
finding and the statement that *a warning scanner cannot guarantee that a script is safe*.
Scripts with syntax errors are not started.

## 4. Analysis

Runs while you type (can be switched off) or with **F7**. Red = error, yellow = warning,
blue = hint. Click a finding to jump to it and read the **seven-part explanation**: where,
original code, what it is trying to do, why it is wrong, how to fix it, corrected code, why the
correction works. "Possible problem" findings are labelled as such. **School Mode** (on by
default) adds style and learning hints. **Target PowerShell** (5.1 / 7 / both) controls
compatibility findings.

## 5. Corrections

The **Corrections** tab lists every finding with an automatic fix, with a before/after diff.
Apply one, or tick several and apply them together – always **one** undo step (Ctrl+Z).
"Copy corrected line" copies only that line. "Save as corrected copy" writes a new file
(`Name_corrected.ps1`); the original file is never overwritten. **Format** (Ctrl+Alt+L) only
applies its result if only whitespace and indentation change.

## 6. Debugging

| Action | Key |
|---|---|
| Start debugging / continue | F5 |
| Run without debugging | Ctrl+F5 |
| Step into / over / out | F11 / F10 / Shift+F11 |
| Pause | Ctrl+Pause |
| Stop / restart | Shift+F5 / Ctrl+Shift+F5 |
| Toggle breakpoint | F9 or click the left margin |
| Run to cursor | Ctrl+F10 |

* Without breakpoints the debugger stops at the **first line**.
* Breakpoints: line, **conditional** (right-click → condition, e.g. `$i -eq 5`), **command**
  (e.g. `Remove-Item`), **variable** (stops when the variable is written). They can be changed
  while the script runs.
* **Variables**: Name | Value | Type | Scope (local/script/global), expandable objects,
  changed values are listed, automatic variables optional. Hover a variable in the editor to see its value.
* **Call stack** with arguments; double-click jumps to the location.
* **Watch** expressions are re-evaluated at every stop – only if they contain no commands with side effects.
* **Input**: `Read-Host`, `Get-Credential` and choice prompts appear in an input bar.
* **Parameters**: scripts with a `param()` block get a dialog (mandatory fields marked, switches
  as check boxes); values are remembered per tab.
* The script runs in its own `powershell.exe` process; **Stop** and the time limit end it.

## 7. Output

Separate, filterable streams (output, errors, warnings, verbose, debug, information);
**Errors** with an explanation for each runtime error; **Run status** with result, duration,
exit code and environment; **Expected vs. actual**: an *estimated* output without running, and a
comparison of your expected output with the real one.

## 8. Learning and tools

* **Explain** (F8) in three levels; **Pipeline** view (static types per stage; *Observe* runs
  only that pipeline after confirmation and shows the real objects); **Help** (F1) and
  **Command reference** (Shift+F1) offline; **Examples** with deliberately broken variants.
* Tools: wildcard/regex tester, safe expression evaluator, pipeline builder, object inspector,
  path helper, script compare, exports (analysis text/HTML, explanation, run log text/HTML).

## 9. Console program (CLI)

Without arguments a menu starts. Examples:

```
PowerShellDebugger-CLI analyze script.ps1 --en
PowerShellDebugger-CLI explain script.ps1 --level beginner
PowerShellDebugger-CLI fix script.ps1 --out script_corrected.ps1
PowerShellDebugger-CLI debug script.ps1 --break 12 --practice
PowerShellDebugger-CLI run script.ps1 --engine 5.1 -- -Name Value -Switch
PowerShellDebugger-CLI help Get-ChildItem
PowerShellDebugger-CLI engines --json
```

Exit codes: 0 ok, 1 findings / syntax errors, 2 usage error, 3 run failed. With redirected
input, real execution needs `--yes` or `--practice`.

## 10. Troubleshooting

| Message | Meaning |
|---|---|
| "PowerShell could not be started" | AppLocker, WDAC or constrained language mode may block PowerShell or `Worker\PSDebugger.Worker.dll`. The program changes no security settings; analysis keeps working. |
| Execution blocked / execution policy | The policy forbids the script. The program does not bypass it. Ask your teacher or administrator. |
| Umlauts shown incorrectly | The file is UTF-8 without BOM; the yellow banner offers "Save with BOM". |
| Debugger does not stop | Is the line executable (not empty / comment)? Is the breakpoint enabled (filled circle)? |

## 11. Building from source

Requires the .NET 8 SDK:

```
dotnet test tests/PSDebugger.Tests          # tests
.\build\package.ps1                         # portable ZIP in .\dist
.\build\acceptance-windows.ps1              # automated acceptance checks (Windows)
```

More: [LIMITATIONS.md](LIMITATIONS.md). Nothing is ever uploaded; crash logs stay local.
