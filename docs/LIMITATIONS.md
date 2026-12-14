# Limitations / Grenzen

This page lists what the program does **not** do or cannot guarantee. The same points are shown
in the program (Help → Limitations) and in the run confirmation dialog.

## Analysis

* The analysis is **static**. It cannot prove that a script is correct or that it is safe.
  Values that only exist at run time (file contents, user input, the state of services,
  the registry or the network) are unknown to it.
* **A warning scanner cannot guarantee script safety.** A script without security findings
  can still delete files, change settings or download something. Obfuscated code
  (`Invoke-Expression` with built strings, encoded commands) is flagged but not decoded.
* "Possible problem" findings are hints, not facts. The detail view says so.
* Unknown commands are only recognised against the offline metadata of the built-in modules
  of Windows PowerShell 5.1 and PowerShell 7.4 plus a curated list of common Windows modules.
  Commands from other modules may be reported as unknown; functions defined in the script are known.
* Type inference (for property-name checks) covers common beginner pipelines
  (`Get-ChildItem`, `Get-Process`, `Get-Service`, `Get-Item`, CIM classes, …), not every type.
* The **estimated output** is an estimate. It is marked as such and lists what it depends on.
* **Logic and task errors** (1.2) are recognised by heuristics: the checks read the comments and texts of the
  script ("Anzahl der laufenden Prozesse", "genau 1 MiB", "zwischen 1 und 100" …). A task that is described
  differently, in another way or not at all is not recognised, and a script can do something other than its
  comments say on purpose. That is why every correction that depends on the task is only a **suggestion**: it is
  shown, but never applied by "Fix all", "Save as corrected copy" (unless ticked) or the non-interactive console
  `fix -y` (unless its rule is named with `--rules PSDxxxx`).
* Corrections are checked statically (parsed again and analysed again; one that would add parse errors is
  dropped). They are not run, so a correction cannot prove that the script now does what the task asks.
* The file size check (PSD6020) calculates with the default encodings of **Windows PowerShell 5.1**
  (`Out-File`/`>` UTF-16 with BOM, `Set-Content` ANSI). PowerShell 7 writes UTF-8 without BOM, so sizes differ there.
* Registry checks (PSD4012) know the common values under `Explorer\Advanced` (`HideFileExt`, `Hidden`,
  `ShowSuperHidden` …); other keys and values are not checked. CIM class names (PSD2012) are checked against a
  list of common `Win32_*` classes.
* A wrong-but-possible value (e.g. a CPU threshold of 8 instead of 80) cannot be recognised without the task.

## Running and debugging

* **Practice mode is not a sandbox.** It runs the script for real, in a disposable practice folder
  with sample files, and shadows common commands with guarded or simulated versions:
  `Remove-Item`, `Move-Item`, `Copy-Item`, `New-Item`, `Rename-Item`, `Set-Content`,
  `Add-Content`, `Clear-Content` and `Out-File` refuse paths outside the practice folder;
  `Get/Start/Stop/Restart/Set-Service`, `Stop-Process`, `Start-Process`, `Get-CimInstance`,
  the HideFileExt registry value, event-log commands and system commands such as
  `Restart-Computer` or `Set-ExecutionPolicy` are simulated. **Not intercepted:** module-qualified
  calls (`Microsoft.PowerShell.Management\Remove-Item`), .NET APIs (`[System.IO.File]::Delete()`),
  external programs (`cmd /c del`, `reg.exe`), COM objects and any command not in these lists.
* `-WhatIf` only has an effect on commands that support it. Adding it does not make an
  arbitrary script safe, and the program only suggests it for commands that support it.
* The **execution policy** is respected and never changed. If a policy, **AppLocker**, **WDAC**
  or **constrained language mode** blocks PowerShell or the worker, the program explains this
  and keeps working for analysis; it does not try to work around it.
* Watches and hover values are only evaluated when the expression contains no commands with
  possible side effects. Property getters of .NET objects can still run code.
* Breakpoints in dot-sourced or imported files work when those files are opened from disk;
  "Just my code" skips into modules.
* Native console programs that read directly from the console (not from standard input) cannot
  receive input through the input bar.
* Interactive host features beyond `Read-Host`, `Get-Credential`, `PromptForChoice` and
  `Write-Progress` (for example `$Host.UI.RawUI` cursor positioning) are not emulated.
* The time limit stops the worker process; `finally` blocks in the script may not run.
* The **step history** is a recording of earlier stops. It does not undo anything and the script does not
  run backwards; side effects (files, services …) stay as they are.
* **Line coverage** uses a breakpoint per line; loops with many iterations run noticeably slower.
* The bundled **Pester** and **PSScriptAnalyzer** modules are loaded from the program folder. If an execution
  policy or application control blocks their script files, the program reports this and does not work around it.
* The **interactive console** in practice mode uses the same guarded commands as practice runs; it is **not a
  sandbox** either.
* **Exercise check** uses static analysis only: it recognises the known mistakes of an exercise, not whether the
  script fulfils the task. A warning scanner cannot guarantee that a script is safe.
* The **PDF export** uses the built-in PDF fonts (Helvetica, Courier) with Windows-1252 characters; characters
  outside that set (e.g. emoji, Cyrillic) appear as "?".
* **Set next statement does not exist in PowerShell.** "Restart to cursor" runs the script again from the start
  and stops at the caret line; everything before that line runs again, including side effects.
* **Logpoints** expand the message with `$ExecutionContext.InvokeCommand.ExpandString`, so `$(...)` in the message
  runs that code (like a watch expression written by the user).
* **Out-GridView** is replaced by a table inside the program while a script or the console runs. `-PassThru` and
  `-OutputMode` pass **all** objects on in real mode (no row selection in the table; practice mode asks for row numbers); at most 10 000 rows, 30 columns and 500 characters per cell.
* **Local history** keeps at most 100 versions / 30 days per file (the newest 10 always), skips files over about 1 MB
  of text, and exists only on this PC – it is not a backup.
* **Mistake statistics** count findings of the static analysis, not runtime errors, and only when saving or
  analyzing explicitly.
* **Parameter profiles** are stored unencrypted; parameters that look secret are left out, but other values are
  stored as typed.

## Platforms

* Windows 11 with Windows PowerShell 5.1 is the primary target; PowerShell 7 is optional.
* The GUI only runs on Windows. The CLI and the worker also run on Linux/macOS with
  PowerShell 7 (that is how the automated tests run in CI).
* **Unverified by the author:** the WPF GUI has been compiled but not executed in this version.
  Behaviour on Windows PowerShell 5.1 is covered by the Windows CI job and the acceptance script,
  not by manual testing. See [TEST-REPORT.md](TEST-REPORT.md).

## Offline operation

* The program contains no network code: packaging fails if any program assembly or bundled library
  (AvalonEdit, Markdig) references a networking API (`build/offline-check.ps1`, metadata only, nothing runs).
  `System.Net.WebUtility` (HTML text encoding) is the only allowed type from that namespace.
* Not under the program's control: Windows SmartScreen may look up the file online on the first start;
  Windows PowerShell 5.1 can offer `Update-Help` when `Get-Help` is used by an administrator **while online**
  (it never downloads anything by itself, and offline it does not ask); scripts you run can of course use the
  network themselves; "Open online …" in the documentation starts the browser after asking.

## Privacy

* Nothing is uploaded: no code, no telemetry, no crash reports. Crash logs are written locally to
  the `Logs` folder in the user data directory.
