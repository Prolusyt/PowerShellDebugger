# PowerShell Debugger 1.1.2

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows 10/11 (x64).
Primary target: **Windows PowerShell 5.1**; PowerShell 7 is used when installed. German interface by
default, English available. No installation, no administrator rights, no internet connection, nothing is uploaded.

## Downloads

| File | Contents |
|---|---|
| `PowerShellDebugger-1.1.2-win-x64.zip` | **Recommended.** `PowerShellDebugger.exe` (GUI) and `PowerShellDebugger-CLI.exe` (console), each a single file, plus `Ausfuehrung-einrichten.cmd` (setup for running scripts without administrator rights), `README.txt` and `SHA256SUMS.txt` |
| `PowerShellDebugger-1.1.2-win-x64-portable.zip` | The same programs as a folder (no unpacking to `%TEMP%`), with the example scripts, documentation and the setup script as separate files |
| `SHA256SUMS.txt` | SHA-256 checksums of both ZIPs and of every file in them |

Extract the ZIP, then start `PowerShellDebugger.exe`. The programs are not signed, so Windows SmartScreen
may warn on the first start: "More info" › "Run anyway". This is needed only once per program file: after the
first allowed start the program removes the "downloaded" mark from its own .exe (nothing else), so later
starts do not ask again.
On a freshly installed PC, scripts may not run yet (execution policy `Restricted`): double-click
**`Ausfuehrung-einrichten.cmd`** once – it allows scripts for your user only (RemoteSigned), asks before every
change, needs no administrator rights and can be undone with `Ausfuehrung-einrichten.cmd -Rueckgaengig`.

Check a download: `Get-FileHash .\PowerShellDebugger-1.1.2-win-x64.zip` and compare with `SHA256SUMS.txt`.

## Fixed since 1.1.1

**The suggestion list no longer blocks typing** – the list was a small window of its own; on some PCs it took
the keyboard focus as soon as it appeared, so nothing more could be typed until Esc. It is now a plain list
inside the editor that can never take the focus: you simply keep typing and the list follows along.

* **Tab** inserts the marked entry, **↑/↓** choose, **Esc** closes it.
* **Enter** is always a normal new line (it no longer inserts a suggestion); in the console tab Enter runs the line.
* While typing the list only shows entries that start with what you typed and disappears as soon as nothing
  matches; Ctrl+Space shows everything. View › Suggestions while typing turns it off completely.

Everything else is as in 1.1.0: see the v1.1.0 release (or `docs/RELEASE-NOTES-1.1.0.md` in the repository) for the full list of what is new since 1.0.0.
