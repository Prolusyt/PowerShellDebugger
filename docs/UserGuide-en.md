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

The program is not code-signed; SmartScreen may warn on first start ("More info" › "Run anyway").
You only do this **once**: at the first allowed start the program removes the "downloaded from the
internet" mark from its **own** .exe, so later starts do not ask again. No other file and no Windows
setting is changed. To switch this off, set `RememberStartApproval` to `false` in settings.json.

**No internet needed:** the program never needs an internet connection – not even on the first start.
Everything is in the download: .NET, the editor, command data, explanations, examples and the complete Microsoft
documentation. You need the internet only to download the ZIP (and Windows may check SmartScreen online on the
first start – without network it shows the same warning and "Run anyway" still works). After that you can turn
Wi-Fi off. Only two things then naturally do not work: "Open online …" in the documentation (asks first) and
scripts of your own that fetch something from the internet (e.g. `Invoke-WebRequest`).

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

Opening, dropping or pasting a script **never** runs it. The first run of a script shows a confirmation
dialog with the PowerShell version, practice/real choice, working directory, time limit, every security
finding and the statement that *a warning scanner cannot guarantee that a script is safe*.
After that the same script starts **without asking again**, with the same choice ("Started without asking
again" in the output). The dialog comes back when you **hold Ctrl** while clicking Run (toolbar or menu), when
you select another mode at the top (e.g. practice → real), or when the analysis finds a **new security
finding** that was not there when you confirmed. This is remembered only while the program is open.
Scripts with syntax errors are not started.

## 4. Analysis

Runs while you type (can be switched off) or with **F7**. Red = error, yellow = warning,
blue = hint. The top of the **Analysis** tab says in one sentence what was found and how much can be
fixed automatically, with a **Fix all …** button (errors and warnings, one undo step). The list is grouped
into **Must be fixed**, **Should be checked** and **Notes and tips**; each entry shows the line, the
problem and (→) the short solution; ✔ means "can be fixed automatically". Click a finding to jump to it. The **solution** comes first: what to do, before/after
(red/green) and an **Apply correction** button (one undo step); if there is no automatic fix, it says so.
Below it the **explanation**: where, what the code is trying to do, why it is wrong and why the
correction works. The console program also prints the solution first. "Possible problem" findings are labelled as such. Typical
mistakes of exercises are recognised on purpose: `Get-Random -Minimum 1 -Maximum 10` while a text says "1 to 10"
(the upper limit is not included – fix: `-Maximum 11`, also for `$low`/`$high` and `$rnd.Next(…)`);
`… | Select-Object FullName, Length | … | Remove-Item` (the path is lost – fix:
`ForEach-Object { Remove-Item -LiteralPath $_.FullName }`); a computed value overwritten before anything reads it
(`$area = 2*$pi*$r` followed by `$area = [Math]::Round($r)`).

Since 1.2 the analysis also finds **logic and task errors** – scripts that run without an error but do not do what
the task asks. It reads the comments and texts of the script for this ("Anzahl der laufenden Prozesse", "genau 1 MiB"
…): `(Get-Service).Count` for "count the processes", `-Directory` while files are counted, `.Used` for free space,
`-like '^\d{8}'` (needs `-match`), `-ExpandProperty FullName, Length`, `Select-Object -First 10 | Sort-Object`,
`Out-GridView` without `-PassThru`, `Substring(4, 6)` on a time stamp, `Get-Date -Format "yyyy-mm-dd"`,
`[Convert]::ToInt32($hex, 2)`, the secret number drawn again in every round, `$lastline = $lastline + $lines.Count`,
the CPU load measured only once, `New-EventLog` inside a loop, a script that only defines a function, a wrong
`HideFileExt` value and more. Every finding names its **kind** (parser, syntax, runtime, type, object/pipeline, logic,
task deviation, security, compatibility, style). A correction that depends on the task or has several possible
answers is a **suggestion (please check)**: it can be applied one by one, but **Fix all** never applies it. A finding
on a line that changes the system gets a **⚠ Safety** note (test with `-WhatIf` or in practice mode first).
**School Mode** (on by default) adds style and learning hints. **Target PowerShell** (5.1 / 7 / both) controls
compatibility findings.

## 5. Corrections

The **Corrections** tab lists every finding with an automatic fix, with a before/after diff.
Apply one, or tick several and apply them together – always **one** undo step (Ctrl+Z).
"Copy corrected line" copies only that line. "Save as corrected copy" writes a new file
(`Name_corrected.ps1`); the original file is never overwritten. Every correction is checked first: one that
would add parse errors is not offered. Suggestions are only applied when you choose them; in the console,
`fix -y` applies safe corrections only, suggestions of a rule only with `--rules PSDxxxx`. **Format** (Ctrl+Alt+L) only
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
  **Command reference** (Shift+F1) offline; **Examples** (two collections, 30 examples, 110
  scripts): school examples with deliberately broken variants, and lesson examples for exercise
  sheets 04/05 and the PowerShell Survival Guide. Search (optionally in the code) and filter by
  collection, source, topic, kind, level and safety (read-only, -WhatIf simulation, writes to a test
  folder, changes the system, network, endless loop, or "safe only"); `examples <search>` in the CLI.
* Tools: wildcard/regex tester, safe expression evaluator, pipeline builder, object inspector,
  path helper, script compare, exports (analysis text/HTML, explanation, run log text/HTML).

## 8a. IDE features (IntelliJ-style)

The editor works like an IDE. *View › Keymap* switches between **Standard** (Visual Studio /
VS Code) and **IntelliJ / JetBrains**; *Help › Keyboard shortcuts* always lists the active keymap.

| Feature | Standard | IntelliJ |
|---|---|---|
| Search everywhere (files, symbols, actions) | Shift, Shift | Shift, Shift |
| Go to file / symbol / find action | Ctrl+P / Ctrl+Shift+O / Ctrl+Shift+P | Ctrl+Shift+N / Ctrl+Alt+Shift+N / Ctrl+Shift+A |
| Recent files | Ctrl+E | Ctrl+E |
| Go to declaration (also Ctrl+click) | F12 | Ctrl+B |
| Find usages | Shift+F12 | Alt+F7 |
| Rename (scope-aware) | F2 | Shift+F6 |
| Quick fixes and intentions | Ctrl+. | Alt+Enter |
| Next / previous finding | F4 / Shift+F4 | F2 / Shift+F2 |
| Back / forward | Alt+← / Alt+→ | Ctrl+Alt+← / Ctrl+Alt+→ |
| Extend / shrink selection | Shift+Alt+→ / ← | Ctrl+W / Ctrl+Shift+W |
| Delete line / duplicate / move line | Ctrl+Shift+K / Ctrl+D / Alt+Shift+↑↓ | Ctrl+Y / Ctrl+D / Alt+Shift+↑↓ |
| Live templates / surround with | Ctrl+J / Ctrl+Alt+T | Ctrl+J / Ctrl+Alt+T |
| Parameter info / help at caret | Ctrl+Shift+Space / F1 | Ctrl+P / F1 |
| Quick documentation with examples | Ctrl+Q | Ctrl+Q |
| Find in files | Ctrl+Shift+F | Ctrl+Shift+F |
| Project / Structure / Find / TODO | Alt+1 / Alt+7 / Alt+3 / Alt+6 | same |
| Fold / unfold (all: add Shift) | Ctrl+Num − / Ctrl+Num + | same |

With the IntelliJ keymap, run and debug follow JetBrains too (Shift+F9 debug, Shift+F10 run,
F8/F7/Shift+F8 step, F9 resume, Ctrl+F8 breakpoint, Alt+F9 run to cursor, Ctrl+F2 stop).

* **Project** panel: *File › Open folder …* shows a folder as a tree. Double-click opens a file –
  **it never runs it**. New file / new folder never overwrite existing files; there is deliberately
  no delete or rename of files.
* **Structure** panel: functions, parameters, classes, methods and `#region`s; click to jump.
* **Editor**: code folding, highlighted usages, auto-closed brackets and quotes, breadcrumbs, and an
  error stripe next to the scroll bar.
* **Live templates**: type an abbreviation and press Tab (`func`, `fe`, `if`, `try`, `param`, `fo`,
  `pso`, `switch`, `region`, … 28 in total).
* **Rename** changes only the editor text, as one undo step; automatic variables and module commands
  are refused, and an existing name in the same scope asks first.
* **Find in files** and **TODO** (bottom panel) only read files.

## 8b. Short forms (aliases) such as gps, gsv, select

PowerShell has short names (aliases) for many commands: `gps` = `Get-Process`, `gsv` = `Get-Service`,
`select` = `Select-Object`, `?` / `where` = `Where-Object`, `%` = `ForEach-Object`, `sort`, `ft`, `fl`,
`ls`/`dir`/`gci`. Parameters may be abbreviated as long as the abbreviation is unique
(`-desc` = `-Descending`, `-f` = `-First`, `-rec` = `-Recurse`). The program understands all of them:

* **Analysis**: short forms are **not errors**. Typos are still found, e.g. `gps | select nmae` →
  "Process has no property nmae – did you mean Name". **School Mode** adds a tip with the full name; to use
  short forms without tips, turn School Mode off (Alt+Enter on an alias › "Stop reporting short forms").
* **Completion** (Ctrl+Space): `gsv` offers "gsv → Get-Service" (inserts the short form) and
  "gsv ⇒ write out: Get-Service". Parameter aliases are offered too (`-ea` → `-ErrorAction`).
* **Hovering** over an alias shows what it stands for; **F1** opens the help for the full command.
* **Code › Write out short forms** expands all aliases and abbreviated parameters in the script
  (`gps | sort cpu -desc` → `Get-Process | Sort-Object cpu -Descending`); **Code › Turn commands into short
  forms** does the opposite for common commands. Both change only the editor text, as one undo step, not the
  file. Functions and aliases defined in the script itself are left alone.
* **Code › Alias table** lists every alias of Windows PowerShell 5.1 and PowerShell 7 with a description,
  searchable by alias, command or text; Enter inserts the short form, Shift+Enter the full name.
* Console: `aliases gsv`, `expand script.ps1` (saves `script_expanded.ps1`), `shorten script.ps1`
  (saves `script_short.ps1`). The original is never overwritten.

Some aliases exist only in one version (e.g. `gwmi` only in 5.1) or not on Linux/macOS (`ls`, `ps`, `sort`);
the alias table shows the version.

## 8c. The complete Microsoft documentation (offline)

The official PowerShell documentation from learn.microsoft.com/powershell is **built in completely** and works
without internet: 2129 pages – every command and about_ topic for Windows PowerShell 5.1, PowerShell 7.4 and
7.6, and all learning and scripting articles ("PowerShell 101", "Deep dives", remoting, security, DSC …).

* Open it with **Tools › Microsoft documentation (offline)** or **Ctrl+F1**. With the caret on a command (also a
  short form such as `gsv`) its page opens directly. The Help tab has a "Microsoft docs" button too.
* Left: table of contents (Learn & articles, commands by module, about_ topics). Top: choose the version and
  search (Enter opens the first result; "Full text" also searches the page text).
* Links between pages work offline; back/forward with Alt+Left/Alt+Right.
* Code samples have "Copy" and "Insert into editor". Inserted code is **not** run.
* Links to the internet (e.g. .NET classes) and "Open online …" open the browser only after asking. Images are
  not part of the offline copy.
* Console: `msdocs Get-Service`, `msdocs gsv 7.6`, `msdocs about_Functions`, `msdocs remoting --fulltext`.

Source: github.com/MicrosoftDocs/PowerShell-Docs, © Microsoft, licence CC BY 4.0 (date and commit are shown at
the bottom of the window). Refresh (developers only): `pwsh build/msdocs-pack.ps1`.

## 8d. Suggestions while typing and quick documentation (like IntelliJ)

While you type, the editor suggests what fits at that position. Nothing is **ever** run – the suggestions
come from the offline data and from analysing the code.

* **After `| `** (pipe and space): matching commands, with the usual pipeline commands (`Where-Object`,
  `Select-Object`, `Sort-Object` …) first. Otherwise commands appear from two letters on.
* **After a command:** e.g. `Get-Service | select ` shows the **properties** of the objects coming through the
  pipe (Status, Name, DisplayName …). The same works for `Sort-Object`, `Where-Object`, `Group-Object`,
  `Format-Table` etc. After a comma (`select Name, `) the remaining properties follow, without the ones already listed.
* **After `-`:** the parameters of exactly that command that still fit: used ones are left out, and so are those
  that cannot be combined with them (no `-LiteralPath` after `-Path`). Hidden while typing: parameters of other
  drive types (`-CodeSigningCert` …) and rarely used ones like `-OutBuffer` – they appear from the second typed
  letter of their name or with Ctrl+Space. Choosing a parameter that
  needs a value shows its possible values right away (`-ErrorAction ` → Stop, Continue …; `-Encoding ` → UTF8 …).
* **After `$`:** first your script's variables (already at a bare `$` once the script has variables of its own),
  then the built-in ones such as `$PID`, `$HOME`, `$PSScriptRoot`, `$PSVersionTable`, `$ErrorActionPreference` or
  `$env:USERNAME`, each with a short explanation (`$IsWindows` etc. are marked "PowerShell 7 only"). Your own
  variables show their type (`$radius   Double`) and the info line says in which line they got their value. The
  type is also worked out from calculations: `$umfang = 2*$pi*$radius` is a floating-point number, `3 + 4` a whole
  number, `[Math]::Round(…)` a floating-point number again.
* **After `[`:** the usual types (`[Math]`, `[int]`, `[string]`, `[datetime]`, `[IO.Path]`, `[Parameter]` …) with a
  short explanation, from the first letter on. An index such as `$list[0]` does not count.
* **After `[Math]::`:** the functions and constants of `[Math]` (`Round`, `Floor`, `Ceiling`, `Sqrt`, `Pow`, `Abs`,
  `Max`, `Min`, `PI`, `E` …). The info line explains them with an example and shows the possible calls
  (`[Math]::Round(double value, int digits)  → double`); for `Round` it also mentions the `.5` trap (2.5 → 2).
  Members that only exist in PowerShell 7 (e.g. `Clamp`) are marked. The same works for other types:
  `[string]::`, `[datetime]::`, `[IO.Path]::`, `[Environment]::`, `[Convert]::` …
* **After `[Random]::`** `new` is offered too (e.g. `$rnd = [Random]::new()`), then after `$rnd.` the methods `Next`
  and `NextDouble` – with the note that `Next(1, 11)` does not include 11. Values such as those of
  `Write-Host -ForegroundColor ` (Red, Green, Yellow …) are offered as well.
* **After `$_.`, `$PSItem.` or `$variable.`:** properties (○) and methods (◆) of the object, when its type is
  known.
* While typing, the list only shows entries that **start** with what you typed and closes by itself as soon as
  nothing matches – a normal word is never interrupted. Parameters in a value position appear only after `-` or
  with **Ctrl+Space** (which also shows entries that merely contain what you typed).
* The list never takes the focus from the editor: just keep typing. **Tab** inserts the marked entry, **↑/↓**
  choose, **Esc** closes. **Enter** is always a normal new line.
* The top entry **"📖 Examples & docs: command"** opens the quick documentation and inserts nothing.
* In the list: **F1** opens the Microsoft docs of the selected command, **Ctrl+Q** the quick documentation.
* **Quick documentation (Ctrl+Q)** on a command in the code – or just hover over it: short description, syntax
  and the first examples from the Microsoft docs with "Insert" and "Copy". Buttons "📖 Open Microsoft docs" and
  "All examples". Esc closes. "Insert" puts the example on a new line, **nothing is run**.
* Turn off: **View › Suggestions while typing**. Ctrl+Space still shows suggestions by hand.

Limits: properties are only suggested when the type can be known without running anything (e.g. from the
command at the start of the pipeline). For your own functions or unknown objects only parameters are shown.

## 8e. Fast scrolling with the middle mouse button

As in web browsers: **press the mouse wheel once** (middle click) in the editor, the Microsoft docs, lists or the
output. A small circle with arrows appears. Now move the mouse up or down – the further from the circle, the
faster it scrolls. Stop with any click, Esc, any key or by turning the wheel. You can also **hold the middle
button and drag**; releasing it stops. Only the view moves – text, caret and selection stay, nothing is run.
Turn off: **View › Middle-click auto-scroll**.

## 8f. Debugger extras, tests and learning features

**Values in the code** – when the debugger stops, the current values appear in grey after the lines, e.g.
`$sum = 6   $i = 3`. Off: **Debug › Show values in the code**.

**History (step back)** – every stop while stepping is recorded in the **History** tab (line, statement,
variables). ◀ / ▶ go back to earlier steps and show which variables changed (● changed, + new). This is a
**recording**: the code does not run backwards.

**Line coverage** – turn on **Debug › Record line coverage** and run: green = the line ran ("× count"), red = it
never ran. Large loops run slower while coverage is recorded.

**Interactive console** – **Tools › Console (interactive)**: type commands one by one, Enter runs, ↑/↓ recall
earlier commands. Variables are kept until "Restart". Practice mode is on by default. Code with syntax errors is
not run; security warnings are asked about first. Practice mode is **not a sandbox**.

**Pester tests** – files with `Describe`/`It` get a ▶ in the margin: run this test, debug it or run all. Results
in the **Tests** tab (✔/✖, duration, message; double-click jumps to the line). Pester 6.3 is bundled.

**PSScriptAnalyzer** – **Analyze › Check with PSScriptAnalyzer** adds the findings of Microsoft's official
analyzer (1.25, bundled) to the normal list, many with a one-click fix. A copy in the temp folder is checked;
nothing is run.

**Exercises with a check** – in **Tools › Examples**, select a broken file and click **Open as exercise**. A
**copy** opens (the example file is never changed) with the **Exercise** tab: **Check solution** (how many of the
built-in mistakes are fixed, any new errors), **Hint** (each click reveals more: line, what is wrong, how to fix,
the correct code), **Model solution**, **Start over**. The check uses static analysis only: it recognises the
known mistakes, not whether the script does exactly what the task asks for.

**Quiz** – **Tools › Quiz: commands & short forms**: flash cards with four answers; keys 1–4 answer. Cards you
know come up less often (Leitner system with 5 boxes).

**Own templates** – **Tools › Manage code templates**: your own abbreviations expanded with Tab (`$END$` =
caret, `$SELECTION$` = selected text). Selected code is offered as a new template; built-in ones can be copied.
Saved in `templates.json` in the user folder.

**PDF export** – **File › Export › Analysis as PDF / Run log as PDF**, generated by the program itself.

## 8g. Local history, logpoints, tables, learning path and more

**Local history** – every save keeps a copy of the file in the user data folder (`LocalHistory`, this PC only;
at most 100 versions or 30 days per file, the newest 10 always stay). Before the first save of an existing file the
**original** is kept too. **File › Local history …** lists all versions with +/− lines and the difference to the
editor. **Load this version into the editor** only changes the editor (Ctrl+Z undoes it) – the file is overwritten
only when you save.

**Logpoints** – right-click a breakpoint › **Convert to logpoint** (or **Add logpoint**): instead of stopping, the
script writes a message to the output, e.g. `◆ [Zeile 2] Runde 3`. Variables such as `$i` or `$($x.Name)` are
expanded, a condition is possible. Shown as ◆ in the margin.

**Restart to cursor** (Ctrl+Shift+F10) – PowerShell **cannot set the next statement** (there is no such feature).
Instead the script restarts and stops at the caret line. Everything before it runs again – including commands that
change something.

**Out-GridView as a table** – `… | Out-GridView` opens a table window inside the program (click a column to sort,
filter box). With `-PassThru` (or `-OutputMode Single/Multiple`) the table comes with **OK** and **Cancel**: select
rows (Ctrl/Shift for several) and confirm with OK – only these rows go to the next command. If `| Remove-Item`
follows, exactly what you selected is deleted; **Cancel** passes nothing on. This applies in real and practice mode.
The console version shows a numbered list and asks for the numbers (`1,3` or `2-4`). At most 10 000 rows and 30
columns are shown.

**Learning path** – **Tools › Learning path …**: 12 lessons from "First steps" to "Monitoring". Each lesson has
topics to read (they open the reference), often an example, and exercises with a check. **Continue learning** jumps
to the first unfinished lesson. Progress stays on this PC.

**My most frequent mistakes** – **Tools › My most frequent mistakes …**: on save and on **Analyze** it counts which
errors and warnings occur in **your** scripts (each at most once per script and day; exercises and bundled examples
do not count). Every mistake has **Explanation** and **Practice** (a matching exercise). The data
(`mistake-stats.json`) stays on the PC; it can be switched off in the window, **Reset** deletes it.

**Cheat sheet** – **Help › Save cheat sheet as PDF …**: the most important commands and rules on a few printable
pages, in the selected language.

**Presentation mode** – **View › Presentation mode**: everything 30 % bigger, and pressed shortcuts are shown in
large letters (e.g. "F9   Toggle breakpoint") – for projectors and screen recordings.

**Parameter profiles** – in the parameter window of a saved script: **Save as profile …** stores the values under a
name (e.g. "Test"), the **Profile** list fills them in again. Stored unencrypted in `param-profiles.json`; secret
values (SecureString, PSCredential, names like password/token) are **not** stored.

**New PowerShell module** – **File › New PowerShell module …** creates a module in a **new** folder: manifest
(`.psd1`), module (`.psm1`, loads `Public\` and `Private\`), an example function, a Pester test and a README.
Existing folders are never overwritten. Afterwards the folder is open as a project; **Debug › Run tests** checks it.

## 8h. Help for tests and hand-ins (offline)

**Submission check** – **Analysis › Submission check …** (Ctrl+Shift+F7) checks the current script before you hand
it in and shows a list with ✔ (fine), ⚠ (check) and ✖ (must be fixed): syntax; runs on Windows PowerShell 5.1
(no `??` or `? :`); no errors or warnings from the analysis; no short forms (button **Write out**); a comment header
with name, date and task and no open `<…>` placeholders (button **Insert header**); every parameter has a type; no
fixed paths such as `C:\Users\Name\…`; umlauts only with UTF-8 **with BOM** (button **Save as UTF-8 with BOM**);
saved; run after the last change without errors (button **Run …**, the normal start with its confirmation).
Buttons change the editor in one step (Ctrl+Z) or save when they say so. The check covers formal points only: it
cannot judge whether the task is solved, and no checker can guarantee that a script is safe.

**Automatic backup** – every 30 seconds unsaved texts are backed up in the program's data folder (`AutoSave`, this
PC only; **never** into the script file). A normal exit deletes the backups. After a crash the next start asks:
**Yes** opens the texts as unsaved tabs (for an existing file Ctrl+Z shows the saved version; the file changes only
when you save), **No** deletes the backups, **Cancel** asks again next time. Switch it off in **File › Back up
automatically (every 30 s)**.

**Test-data folder** – **Tools › Test-data folder …** creates a disposable folder in the program's temp folder with
sample files (12 KB to 12 MB, different dates and extensions, CSV with comma and semicolon, JSON, XML, logs, names
with spaces and umlauts, a hidden and a read-only file, duplicates, `.tmp` files, an empty folder). Buttons:
**Insert $Ordner = '…'**, **Open in Explorer**, **Copy path**, **Refill**, **New folder**, **Delete**. Only folders
created here are ever deleted or refilled. In practice mode scripts may change things only in their own practice
folder, so run normally (with confirmation) to change the test data; reading works in both modes.

**How do I …?** – **Tools › How do I …?** (Ctrl+Shift+H): describe a task in your own words, e.g. "files bigger than
1MB", "read CSV", "leap year", "hex to binary", "random file", "weekday", or in German. It searches offline in 124
recipes, all reference examples and the cheat sheet;
umlauts, plurals and similar words are recognized. **Insert into script** puts the code at the cursor (one step,
Ctrl+Z) – nothing is run. When a test-data folder exists, the example paths point to it.

## 9. Console program (CLI)

Without arguments a menu starts. Examples:

```
PowerShellDebugger-CLI analyze script.ps1 --en
PowerShellDebugger-CLI explain script.ps1 --level beginner
PowerShellDebugger-CLI fix script.ps1 --out script_corrected.ps1
PowerShellDebugger-CLI debug script.ps1 --break 12 --practice
PowerShellDebugger-CLI run script.ps1 --engine 5.1 -- -Name Value -Switch
PowerShellDebugger-CLI help Get-ChildItem
PowerShellDebugger-CLI aliases gsv
PowerShellDebugger-CLI msdocs Get-Service 7.6
PowerShellDebugger-CLI expand script.ps1 --out script_long.ps1
PowerShellDebugger-CLI engines --json
PowerShellDebugger-CLI scan .\scripts --sarif results.sarif --en   # whole folder, report for build servers
PowerShellDebugger-CLI watch .\scripts --en                        # check again on every save
PowerShellDebugger-CLI error error.txt --script script.ps1 --en    # explain a copied red error message
PowerShellDebugger-CLI rules PSD2002 --en                          # look up a rule
```

**New in 1.2:** `scan` checks every script in a folder and can write reports for build servers (SARIF for
GitHub code scanning, JUnit XML, HTML); `watch` re-checks on every save; `error` explains a copied error
message (Windows PowerShell 5.1 German/English and PowerShell 7) – in the GUI under
**Tools › Explain an error message …**; `rules` lists all rules. Details: [CI-INTEGRATION.md](CI-INTEGRATION.md).

In the GUI, **Analyze › Analyze a whole folder …** checks every script in a folder: the findings appear in the Find
tab, grouped by file; a double-click opens the file at the line. **Analyze › Save folder report (HTML) …** saves
the result as one self-contained HTML page. When a script is open in the editor, **Explain an error message** also
shows the static-analysis findings on the reported line for messages from exactly that script (same file name).

Exit codes: 0 ok, 1 findings / syntax errors, 2 usage error, 3 run failed. With redirected
input, real execution needs `--yes` or `--practice`.

## 10. Troubleshooting

| Message | Meaning |
|---|---|
| "PowerShell could not be started" | AppLocker, WDAC or constrained language mode may block PowerShell or `Worker\PSDebugger.Worker.dll`. The program changes no security settings; analysis keeps working. |
| Execution blocked / execution policy | The policy forbids the script (new Windows 11 PCs default to `Restricted`). The program never bypasses it by itself. Set it up yourself: double-click **`Ausfuehrung-einrichten.cmd`** next to the program (see 10a). If a school/company group policy sets it, ask your administrator. |
| Umlauts shown incorrectly | The file is UTF-8 without BOM; the yellow banner offers "Save with BOM". |
| Debugger does not stop | Is the line executable (not empty / comment)? Is the breakpoint enabled (filled circle)? |

## 10a. Set up running and debugging without administrator rights

On a freshly installed Windows PC, script files may not run by default (policy `Restricted`). Analysis and
explanations still work; only running and debugging are blocked. Every ZIP therefore contains
**`Ausfuehrung-einrichten.cmd`** next to the program. Double-click it:

1. It shows the current execution policy (Windows PowerShell 5.1 and, if installed, PowerShell 7) and asks
   whether to set it to `RemoteSigned` **for your user only** (`Set-ExecutionPolicy -Scope CurrentUser`).
   This needs **no administrator rights** and changes nothing for other users.
2. It asks whether to remove the "downloaded from the internet" mark from **this program's files** only
   (otherwise e.g. the example scripts would be blocked).
3. It checks with a small test script in `%TEMP%` that scripts run now, and deletes it.

Every change is shown first and only made after **Y/J**. It never requests administrator rights, never changes
the machine-wide setting and never sets `Unrestricted` or `Bypass` permanently. If a group policy sets the
policy or PowerShell runs in constrained language mode (AppLocker/WDAC), it says so and changes nothing.
Check only: `Ausfuehrung-einrichten.cmd -Pruefen`; undo: `Ausfuehrung-einrichten.cmd -Rueckgaengig`.

## 11. Building from source

Requires the .NET 8 SDK:

```
dotnet test tests/PSDebugger.Tests          # tests
.\build\package.ps1                         # portable ZIP in .\dist
.\build\acceptance-windows.ps1              # automated acceptance checks (Windows)
```

More: [LIMITATIONS.md](LIMITATIONS.md). Nothing is ever uploaded; crash logs stay local.
