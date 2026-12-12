# PowerShell Debugger 1.1.4

Offline debugger, analyzer and learning toolkit for PowerShell scripts on Windows 10/11 (x64).
Primary target: **Windows PowerShell 5.1**; PowerShell 7 is used when installed. German interface by
default, English available. No installation, no administrator rights, no internet connection, nothing is uploaded.

## Downloads

| File | Contents |
|---|---|
| `PowerShellDebugger-1.1.4-win-x64.zip` | **Recommended.** `PowerShellDebugger.exe` (GUI) and `PowerShellDebugger-CLI.exe` (console), each a single file, plus `Ausfuehrung-einrichten.cmd` (setup for running scripts without administrator rights), `README.txt` and `SHA256SUMS.txt` |
| `PowerShellDebugger-1.1.4-win-x64-portable.zip` | The same programs as a folder (no unpacking to `%TEMP%`), with the example scripts, documentation and the setup script as separate files |
| `SHA256SUMS.txt` | SHA-256 checksums of both ZIPs and of every file in them |

Extract the ZIP, then start `PowerShellDebugger.exe`. The programs are not signed, so Windows SmartScreen
may warn on the first start: "More info" › "Run anyway". This is needed only once per program file: after the
first allowed start the program removes the "downloaded" mark from its own .exe (nothing else), so later
starts do not ask again.
On a freshly installed PC, scripts may not run yet (execution policy `Restricted`): double-click
**`Ausfuehrung-einrichten.cmd`** once – it allows scripts for your user only (RemoteSigned), asks before every
change, needs no administrator rights and can be undone with `Ausfuehrung-einrichten.cmd -Rueckgaengig`.

Check a download: `Get-FileHash .\PowerShellDebugger-1.1.4-win-x64.zip` and compare with `SHA256SUMS.txt`.

## New since 1.1.3

**Fixed (important): `Out-GridView -PassThru` now really passes on only what you select.** Inside the program the
table could not hand a selection back, so with `-PassThru` *all* rows went to the next command – followed by
`| Remove-Item`, every listed file would have been deleted. Now the table comes with **OK** and **Cancel**: select
rows (Ctrl/Shift for several), OK passes exactly these on, Cancel passes nothing. This applies in real and practice
mode, also for `-OutputMode Single/Multiple`. The console version shows a numbered list and asks for the numbers
(`1,3` or `2-4`).

**Suggestions for variables and calculations**

* A bare `$` already opens the list when the script has variables of its own – they come first, with their type
  (`$radius   Double`) and the line where they got their value; then the built-in ones.
* The type is worked out from calculations: `$umfang = 2*$pi*$radius` is a Double, `3 + 4` an Int32,
  `((4 + 100) * 8 + 62000) / 20000` a Double, `[Math]::Round(…)` a Double. So `$umfang.` offers the right members.
* After `[` the usual types are offered with a short explanation (`[Math]`, `[int]`, `[string]`, `[datetime]`,
  `[IO.Path]`, `[Random]`, `[Parameter]` …); an index such as `$liste[0]` does not count.
* After `[Math]::` the functions and constants (`Round`, `Floor`, `Ceiling`, `Sqrt`, `Pow`, `Abs`, `Max`, `Min`, `PI`,
  `E` …) with an explanation, an example and the possible calls (`[Math]::Round(double value, int digits) → double`).
  The `.5` rounding trap and "PowerShell has no `^`" are explained; PowerShell-7-only members (`Clamp` …) are marked.
  The same works for `[string]::`, `[datetime]::`, `[IO.Path]::`, `[Environment]::`, `[Convert]::` …
* `[Random]::new()`, then `$zufall.Next` / `NextDouble` – with the note that `Next(1, 11)` does not include 11.
* Enum values are offered for parameters such as `Write-Host -ForegroundColor ` (Red, Green, Yellow …).

**New checks for typical exercise mistakes**

* **PSD6009** – `Get-Random -Minimum 1 -Maximum 10` (or `$zufall.Next(1, 10)`) while a text in the script says
  "zwischen 1 und 10": the upper limit is not included, so 10 never comes. Fix with one click: `-Maximum 11`. Also
  with `$unten` / `$oben` (`-Maximum ($oben + 1)`).
* **PSD5010** – `… | Select-Object FullName, Length | … | Remove-Item`: after a property list Remove-Item, Copy-Item,
  Move-Item & co. find no path ("Cannot find path '@{FullName=…}'"). Fix: `ForEach-Object { Remove-Item -LiteralPath
  $_.FullName }`.
* **PSD3007** – a computed value that is overwritten before anything reads it (`$umfang = 2*$pi*$radius`, then
  `$umfang = [Math]::Round($radius)`). Start values such as `$summe = 0` are not reported.

**10 new "How do I …?" recipes** (Ctrl+Shift+H): random file or item, random numbers with `[Random]` / `Get-Random
-Count` / `%`, hex ↔ binary ↔ decimal with `[Convert]`, checking input with a regular expression, weekday in
German, leap year, optional parameters with default values and swapping limits, coloured text bars, CPU load and
number of processes, choosing entries with `Out-GridView -PassThru`.

Everything else is as in 1.1.3: see the v1.1.3 release (or `docs/RELEASE-NOTES-1.1.3.md`) and, for the full list
since 1.0.0, `docs/RELEASE-NOTES-1.1.0.md`.
