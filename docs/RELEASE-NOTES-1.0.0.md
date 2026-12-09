# PowerShell Debugger 1.0.0 (pre-release)

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows.
Primary target: **Windows PowerShell 5.1**. PowerShell 7 is used when installed.
German interface by default, English available.

> **Pre-release:** the first upload of the graphical program crashed on start-up (two XAML errors,
> fixed). It now starts on Windows and opens every window in an automated self-test, but nobody
> has worked through it by hand yet. The console program and the debugger engine are tested on
> Windows (see *Verification*). Please report anything that looks wrong in the GUI.

## Download and start

**Simplest: one file.** Download `PowerShellDebugger-1.0.0-win-x64.exe` (68 MB) and double-click
it. Everything is inside: runtime, debugger engine, rules, knowledge base, examples and
documentation. The first start takes a few seconds longer, because the program unpacks itself to
`%TEMP%\.net\PowerShellDebugger\`; later starts reuse that folder. The console version is also
available as one file: `PowerShellDebugger-CLI-1.0.0-win-x64.exe` (38 MB).

**Or the portable folder (ZIP)**, if you want the examples and documentation as normal files
or prefer that nothing is unpacked to `%TEMP%`:

1. Download `PowerShellDebugger-1.0.0-win-x64-portable.zip` (66 MB).
2. If Windows marked the download: right-click the ZIP → **Properties** → **Unblock**.
3. Extract the **whole** ZIP (do not start the program from inside the ZIP) – onto the hard disk or a USB drive.
4. Double-click **`PowerShellDebugger.exe`** (GUI) or **`PowerShellDebugger-CLI.exe`** (console with menu).

No installation, no .NET runtime and no internet connection needed. The program is not
code-signed, so SmartScreen may warn on the first start.
Portable mode: create an empty folder `UserData` next to the program (the folder or the single
`.exe`) to keep settings there.

Checksums (SHA256): in the `.sha256` file next to each download.

## What's included

**Analysis – never runs your code**
- Syntax errors from the real PowerShell parser, with exact line and column
- 70 rules with German/English explanations in seven parts: where, original code, what it is
  trying to do, why it is wrong, how to fix it, corrected code, why the correction works
- Typical beginner mistakes: `elif`, `==`, `>` instead of `-gt`, misspelled variables,
  parameters and properties, missing braces, unclosed strings, endless loops
- Windows PowerShell 5.1 vs. PowerShell 7 compatibility, security warnings, School Mode hints

**Corrections – never silently**
- Before/after diff, apply one or several fixes as one undo step, copy the corrected line
- Save as a separate `_korrigiert.ps1` copy – the original is never overwritten
- Formatter (Ctrl+Alt+L) that only applies its result if just whitespace changes

**Debugger** (runs the script in a separate `powershell.exe` / `pwsh.exe`)
- Start, pause, continue, step into / over / out, stop, restart, run to cursor
- Line, conditional, command and variable breakpoints
- Variables (Name | Value | Type | Scope, expandable), call stack with arguments, watches
- `Read-Host`, choices, credentials and script parameters handled in the UI; time limit

**Output and learning**
- Separate output, error (with explanations), warning, verbose, debug and information views,
  run status with duration and exit code
- Estimated output without running, and expected-vs-actual comparison
- Explain mode in three levels, pipeline visualizer (static types vs. observed objects),
  offline command reference, school examples with deliberately broken variants
- Lesson examples for exercise sheets 04 and 05 and the PowerShell Survival Guide (20 examples,
  44 scripts), searchable (also in the code) and filterable by collection, source, topic, kind,
  level and safety

**IDE features (IntelliJ-style)**
- Switchable keymap: Standard (Visual Studio / VS Code) or IntelliJ / JetBrains
- Search everywhere (Shift, Shift), go to file / symbol, find action, recent files
- Go to declaration (also Ctrl+click), find usages, scope-aware rename as one undo step
- Alt+Enter / Ctrl+. quick fixes and intentions, parameter info, quick documentation
- Project tree (open folder; opening a file never runs it), structure view, find in files, TODO view
- Code folding, highlighted usages, auto-closed brackets, breadcrumbs, error stripe
- 28 live templates (Tab after `func`, `fe`, `if`, `try` …), surround with, extend/shrink selection,
  duplicate / delete / move lines, back / forward navigation

**Short forms (aliases)**
- Aliases such as `gps`, `gsv`, `select`, `?`, `%` and abbreviated parameters such as `-desc`, `-f` are
  understood everywhere (analysis, explanations, typo checks); School Mode only adds tips
- Completion offers aliases ("gsv → Get-Service") and parameter aliases; hovering shows what an alias means
- Code › Write out short forms / Turn commands into short forms (one undo step, editor only), alias table
  with all aliases of 5.1 and 7; CLI `aliases`, `expand`, `shorten` (always a new file)

**Setup without administrator rights**
- `Ausfuehrung-einrichten.cmd` in every ZIP: sets the execution policy to RemoteSigned for the current user
  only (after asking), unblocks only the program's own files, tests that scripts run; `-Pruefen` checks only,
  `-Rueckgaengig` undoes it. Never asks for administrator rights, never changes machine-wide settings.

**Tools**
- Wildcard/regex tester, safe expression evaluator, pipeline builder, object inspector,
  path helper, script compare, exports (text/HTML), run log export

**Console version** – `analyze`, `explain`, `fix`, `debug`, `run`, `help`, `reference`,
`pipeline`, `regex`, `wildcard`, `path`, `compare`, `examples`, `aliases`, `expand`, `shorten`, `engines`;
`--json` output.

## Safety

- Opening, dragging in or pasting a script **never runs it**. Default mode: *Analysis only*.
- Every run needs an explicit confirmation that lists the security findings and states that
  **a warning scanner cannot guarantee that a script is safe**.
- *Practice mode* uses a separate folder with sample files, limits file commands to that folder
  and simulates services and system commands – but it is **not a sandbox** (.NET calls and
  external programs are not intercepted).
- The execution policy, Defender and other security settings are never changed;
  `-ExecutionPolicy Bypass` is never used.
- Nothing is uploaded – no code, no telemetry, no crash reports.

## Verification

| Where | Result |
|---|---|
| GitHub Actions Windows runner, Windows PowerShell 5.1 | 124 / 124 automated tests passed |
| GitHub Actions Windows runner, PowerShell 7 | 124 / 124 passed |
| Packaged `PowerShellDebugger-CLI.exe` on Windows (acceptance script), folder build and single file | 16 / 16 checks passed each – running, umlauts in paths, `Read-Host`, breakpoints, syntax-error refusal, runtime error explanations; Print Spooler state, HideFileExt value and execution policy unchanged |
| Linux, PowerShell 7.4 | 124 / 124 passed |
| `PowerShellDebugger.exe --selftest` on Windows, folder build and single file | passed – all tool windows and dialogs open in German/English, light/dark |
| GUI used by a person on Windows 11 | **not yet tested** – checklist in `Documentation/TEST-REPORT.md` |

The Windows runner is Windows Server without a desktop, not Windows 11.

## Known limitations

- Static analysis cannot prove that a script is correct or safe.
- Estimated output is an estimate and says what it depends on.
- AppLocker, WDAC or constrained language mode can block running scripts; the program explains
  this but does not work around it. Analysis keeps working.
- Full list: `Documentation/LIMITATIONS.md`.

## Documentation in the ZIP

`Documentation/Benutzerhandbuch-de.md` · `Documentation/UserGuide-en.md` ·
`Documentation/LIMITATIONS.md` · `Documentation/TEST-REPORT.md` · `THIRD-PARTY-NOTICES.md`
