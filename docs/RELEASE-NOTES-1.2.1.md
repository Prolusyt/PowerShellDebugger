# PowerShell Debugger 1.2.1

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows 10/11 (x64).
Primary target: **Windows PowerShell 5.1**; PowerShell 7 is used when installed. German interface by
default, English available. No installation, no administrator rights, no internet connection, nothing is uploaded.

## Downloads

| File | Contents |
|---|---|
| `PowerShellDebugger-1.2.1-win-x64.zip` | **Recommended.** `PowerShellDebugger.exe` (GUI) and `PowerShellDebugger-CLI.exe` (console), each a single file, plus `Ausfuehrung-einrichten.cmd` (setup for running scripts without administrator rights), `README.txt` and `SHA256SUMS.txt` |
| `PowerShellDebugger-1.2.1-win-x64-portable.zip` | The same programs as a folder (no unpacking to `%TEMP%`), with the example scripts, documentation and the setup script as separate files |
| `SHA256SUMS.txt` | SHA-256 checksums of both ZIPs and of every file in them |

Extract the ZIP, then start `PowerShellDebugger.exe`. The programs are not signed, so Windows SmartScreen
may warn on the first start: "More info" › "Run anyway". This is needed only once per program file: after the
first allowed start the program removes the "downloaded" mark from its own .exe (nothing else), so later
starts do not ask again.
On a freshly installed PC, scripts may not run yet (execution policy `Restricted`): double-click
**`Ausfuehrung-einrichten.cmd`** once – it allows scripts for your user only (RemoteSigned), asks before every
change, needs no administrator rights and can be undone with `Ausfuehrung-einrichten.cmd -Rueckgaengig`.

Check a download: `Get-FileHash .\PowerShellDebugger-1.2.1-win-x64.zip` and compare with `SHA256SUMS.txt`.

## New since 1.2.0

**Fixed: `Write-Host -ForegroundColor` and `-BackgroundColor` now show their colours.** Until now the program
received the colours from PowerShell but threw them away, so every `Write-Host` line had the normal text colour –
for example the chessboard of `Schachbrett.ps1` (Schulbeispiele › 10) was all one colour. This works with Windows
PowerShell 5.1 and PowerShell 7 (checked with 7.4 and 7.6; PowerShell 7.6 hands the colours over differently).

* **Output panel:** every piece keeps its colour, also several colours in one line (`Write-Host … -NoNewline`).
  In the light theme the colours are slightly darker (yellow on white would be unreadable), in the dark theme
  slightly lighter. With `-BackgroundColor` text and background use the real console colours.
* **Console (Tools › Console)** and the **console version** (`PowerShellDebugger-CLI run`) show the colours too.
* `Write-Host` without colours, and the copied text of the output, are unchanged.

**Fixed: no more escape codes like `^[[32;1m` in the output with PowerShell 7.** With PowerShell 7, table
headers, list labels (`Select-String`), folder names of `Get-ChildItem` and texts built with `$PSStyle` reached the
output panel and `PowerShellDebugger-CLI run` as raw ANSI escape sequences, for example
`^[[44;1mUnterordner^[[0m`. The program now removes them and shows their colours instead: green table headers,
folders on a blue background, `$PSStyle.Foreground.Red` in red. Links (`$PSStyle.FormatHyperlink`) keep their
text. Warnings, verbose, debug and error messages are only cleaned (they keep the colour of their view). This
also applies to escape sequences a script writes itself, with Windows PowerShell 5.1 as well.

**Smaller fix:** a compiler warning in the new rule PSD3009 (a check that could never be true) was removed; the
rule finds the same.

## Tests

* 1031/1031 automated tests on Linux with PowerShell 7.4 and with PowerShell 7.6, including the 22 worker tests
  that run real scripts (11 new for the colours: line assembly, protocol, and a real `Write-Host` run with
  `-NoNewline`, foreground and background; 8 new for the escape codes: 7 for reading them, and a real run of
  `Get-ChildItem`, `$PSStyle`, `Select-String`, links, warnings and errors that must reach the output without them).
* The colours in the GUI itself were checked by compiling (XAML check: 0 problems) and by the Windows GUI
  self-test in CI; they were not looked at by hand.
