# PowerShell Debugger 1.1.3

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows 10/11 (x64).
Primary target: **Windows PowerShell 5.1**; PowerShell 7 is used when installed. German interface by
default, English available. No installation, no administrator rights, no internet connection, nothing is uploaded.

## Downloads

| File | Contents |
|---|---|
| `PowerShellDebugger-1.1.3-win-x64.zip` | **Recommended.** `PowerShellDebugger.exe` (GUI) and `PowerShellDebugger-CLI.exe` (console), each a single file, plus `Ausfuehrung-einrichten.cmd` (setup for running scripts without administrator rights), `README.txt` and `SHA256SUMS.txt` |
| `PowerShellDebugger-1.1.3-win-x64-portable.zip` | The same programs as a folder (no unpacking to `%TEMP%`), with the example scripts, documentation and the setup script as separate files |
| `SHA256SUMS.txt` | SHA-256 checksums of both ZIPs and of every file in them |

Extract the ZIP, then start `PowerShellDebugger.exe`. The programs are not signed, so Windows SmartScreen
may warn on the first start: "More info" › "Run anyway". This is needed only once per program file: after the
first allowed start the program removes the "downloaded" mark from its own .exe (nothing else), so later
starts do not ask again.
On a freshly installed PC, scripts may not run yet (execution policy `Restricted`): double-click
**`Ausfuehrung-einrichten.cmd`** once – it allows scripts for your user only (RemoteSigned), asks before every
change, needs no administrator rights and can be undone with `Ausfuehrung-einrichten.cmd -Rueckgaengig`.

Check a download: `Get-FileHash .\PowerShellDebugger-1.1.3-win-x64.zip` and compare with `SHA256SUMS.txt`.

## New since 1.1.2

**The suggestion list only offers what the command can still take** – after `-` you see the parameters of
exactly that command, and now also only the ones that fit at this point:

* parameters already written are left out, and so are the ones that cannot be combined with them
  (`Get-ChildItem -Path … -` no longer offers `-LiteralPath`; `Get-Process -Name … -` no longer offers `-Id`);
* parameters that only exist on another drive type are hidden while typing (`-CodeSigningCert`, `-DnsName` …
  of the certificate drive in `Get-ChildItem`, the WSMan parameters of `New-Item`);
* common parameters that are hardly ever written by hand (`-OutBuffer`, `-PipelineVariable`, `-OutVariable`,
  `-InformationAction` …) appear only once you type the first two letters of their name, and `-WhatIf` /
  `-Confirm` only for commands that support them;
* parameter aliases (`-s` → `-Recurse`) only while you type their letters.

**Ctrl+Space** still shows everything the command has.

**Built-in variables in the list** – after `$` and two characters you get your script's own variables first,
then the built-in ones with a short explanation: `$PID`, `$HOME`, `$PWD`, `$PSScriptRoot`, `$PSVersionTable`,
`$Error`, `$LASTEXITCODE`, the preference variables (`$ErrorActionPreference` …), `$IsWindows` & co. (marked
"PowerShell 7 only") and common environment variables (`$env:USERNAME`, `$env:COMPUTERNAME`, `$env:TEMP` …).

**The run confirmation is asked only the first time** – the first start of a script shows the confirmation
(practice or real, working directory, time limit, security findings). After that the same script starts with
the same choice without asking again. It asks again when you hold **Ctrl** while clicking Run, when you select
another mode (e.g. practice → real), or when the analysis finds a security finding that was not there when you
confirmed. The answer is remembered only while the program is open.

**Lists after a comma** – `gps | select Name, ▮` (also `Sort-Object Status, ▮`, `-Property A, ▮` …) now offers the
remaining properties; the ones already in the list are left out.

**Suggestion list and scrolling** – the list now follows when the editor scrolls (e.g. at the end of a long line)
instead of closing.

**Fixed:** about 750 switch parameters (`-Recurse`, `-Force`, `-File` …) were marked as "takes a value" in the
offline command data. Choosing one in the list added a space and waited for a value; the analysis now also
knows they are switches.

Version 1.1.2 made the list focus-free (Tab inserts, Enter is a new line). Everything else is as in 1.1.0: see the
v1.1.0 release (or `docs/RELEASE-NOTES-1.1.0.md` in the repository) for the full list of what is new since 1.0.0.
