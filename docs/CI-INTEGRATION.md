# Ganze Ordner prüfen, Build-Server und Fehlermeldungen / Checking folders, build servers and error messages

*Deutsch unten · English below*

## Deutsch

### Einen ganzen Ordner prüfen

```powershell
PowerShellDebugger-CLI.exe scan .\Skripte
```

Prüft jede `.ps1`- und `.psm1`-Datei im Ordner und in allen Unterordnern – **ohne etwas auszuführen**.
Ordner wie `.git`, `bin`, `obj` und `node_modules` werden übersprungen. Jede Fundstelle steht in einer Zeile
im Compiler-Format mit vollständigem Pfad (wie bei MSBuild), die VS Code und Windows Terminal anklickbar machen:

```
C:\Users\Kim\Skripte\Unterordner\Dienste.ps1(12,24): error PSD2002: Get-Service hat keinen Parameter -Nmae – gemeint ist wohl -Name
```

Danach folgen die häufigsten Befunde und eine Zusammenfassung.

| Option | Wirkung |
|---|---|
| `--exclude alt,**/Test*` | Dateien/Ordner auslassen: `*` und `?` innerhalb eines Ordners, `**/` in jedem Ordner, `alt/**` = der Ordner und alles darunter; `.\Tests\` geht auch |
| `--include *.ps1` | nur diese Dateimuster (Standard `*.ps1,*.psm1`) |
| `--no-recurse` | keine Unterordner |
| `--max-files 5000` | höchstens so viele Skripte (Standard 5000); gibt es mehr, schlägt der Lauf fehl, statt sie still auszulassen |
| `--rules PSD2002,PSD3002` | nur diese Regeln |
| `--no-hints` | Stil-Hinweise weglassen |
| `--fail-on error\|warning\|info\|hint\|none` | ab welcher Schwere der Exitcode 1 ist (Standard `error`) |
| `--sarif bericht.sarif` | SARIF 2.1.0 (GitHub Code Scanning, VS Code „SARIF Viewer“, Azure DevOps) |
| `--junit bericht.xml` | JUnit-XML (Jenkins, GitLab, Azure Pipelines) – eine Testzeile pro Datei |
| `--html bericht.html` | eigenständige HTML-Seite (keine Skripte, keine externen Dateien), hell/dunkel |
| `--json` | alles als JSON auf der Konsole |

Exitcodes: `0` = keine Befunde ab der `--fail-on`-Schwere, `1` = Befunde ab dieser Schwere, nicht lesbare Dateien
im Ordner oder Skripte über der `--max-files`-Grenze (alles mit `--fail-on none` nie), `2` = Aufrufproblem (Ordner
nicht gefunden, Bericht nicht speicherbar, falsche Option).

### Beim Speichern automatisch prüfen

```powershell
PowerShellDebugger-CLI.exe watch .\Skripte        # oder eine einzelne Datei
```

Lass das Konsolenfenster neben Notepad++ oder VS Code offen: Jedes Speichern prüft das Skript sofort neu
und zeigt die Befunde mit Erklärung und Korrektur. Beenden mit Strg+C. Beobachtet werden dieselben Dateien, die
`scan` prüfen würde (`--include`, `--exclude`, ohne `bin`, `obj`, `node_modules` …).

### Kopierte Fehlermeldungen erklären

Eine rote Fehlermeldung aus einer anderen Konsole (oder aus einer E-Mail, einem Forum, einem Screenshot-Text)
kann direkt erklärt werden:

```powershell
PowerShellDebugger-CLI.exe error                       # Meldung einfügen, mit einer Zeile  ###ENDE###  abschließen
PowerShellDebugger-CLI.exe error fehler.txt            # aus einer Textdatei
.\skript.ps1 2>&1 | PowerShellDebugger-CLI.exe error - # direkt aus der Pipeline
PowerShellDebugger-CLI.exe error fehler.txt --script .\skript.ps1   # zusätzlich die statische Analyse der Zeile
```

Verstanden werden Windows PowerShell 5.1 (deutsch und englisch, mit `In …:3 Zeichen:1`, `CategoryInfo`,
`FullyQualifiedErrorId`), PowerShell 7 („ConciseView“ mit `Line |`, auch mit Farbcodes) und eine einzelne
Meldungszeile. Stehen mehrere Fehler im Text, wird jeder einzeln erklärt. Mit `--script` wird die statische
Analyse nur zu Meldungen gezeigt, die dieses Skript nennen (gleicher Dateiname; der Ordner darf anders sein).

### Regeln nachschlagen

```powershell
PowerShellDebugger-CLI.exe rules              # alle Regeln nach Kategorie
PowerShellDebugger-CLI.exe rules PSD2002      # eine Regel ausführlich
PowerShellDebugger-CLI.exe rules Pipeline     # Suche
PowerShellDebugger-CLI.exe rules --markdown --de > REGELN.md
```

## English

### Checking a whole folder

```powershell
PowerShellDebugger-CLI.exe scan .\scripts --en
```

Checks every `.ps1` and `.psm1` file in the folder and its subfolders – **nothing is executed**. `.git`, `bin`,
`obj` and `node_modules` are skipped. Each finding is printed as one compiler-style line
with the full path, as MSBuild prints it (`C:\scripts\file.ps1(line,col): error PSD2002: …`), which VS Code and
Windows Terminal make clickable, followed by the most frequent findings and a summary. Options are listed in the
table above (`--sarif`, `--junit`, `--html`, `--json`, `--fail-on`, `--exclude`, `--include`, `--no-recurse`,
`--max-files`, `--rules`, `--no-hints`). In `--exclude`, `*` and `?` stay within one folder, `**/` means "in any
folder", `old/**` means the folder and everything below; `.\Tests\` works too.

Exit codes: `0` = no findings at or above the `--fail-on` severity, `1` = findings at that severity, unreadable
files in the folder or scripts beyond the `--max-files` limit (never with `--fail-on none`), `2` = usage problem
(folder not found, report cannot be written, wrong option).

### GitHub Actions example

```yaml
name: powershell-check
on: [push, pull_request]
jobs:
  analyze:
    runs-on: windows-latest
    permissions:
      contents: read
      security-events: write      # to upload SARIF to code scanning
    steps:
      - uses: actions/checkout@v4
      - name: Download PowerShell Debugger
        shell: pwsh
        run: |
          gh release download --repo Prolusyt/PowerShellDebugger --pattern "PowerShellDebugger-*-win-x64.zip" --dir tool
          Expand-Archive tool/*.zip -DestinationPath tool
        env:
          GH_TOKEN: ${{ github.token }}
      - name: Analyze scripts
        shell: pwsh
        run: |
          $cli = Get-ChildItem tool -Recurse -Filter PowerShellDebugger-CLI.exe | Select-Object -First 1
          & $cli.FullName scan . --en --exclude tool --sarif results.sarif --junit results.xml --html report.html --fail-on error
      - uses: github/codeql-action/upload-sarif@v3
        if: always()
        with:
          sarif_file: results.sarif
```

### Checking on every save

`PowerShellDebugger-CLI.exe watch .\scripts --en` (or a single file) checks a script again every time it is
saved – keep the console next to Notepad++ or VS Code. Stop with Ctrl+C. It watches the same files `scan` would
check (`--include`, `--exclude`, no `bin`, `obj`, `node_modules` …). In VS Code, the `scan` output also works with
the built-in `$msCompile` problem matcher in a task.

### Explaining copied error messages

```powershell
PowerShellDebugger-CLI.exe error --en                    # paste, finish with a line containing only ###END###
PowerShellDebugger-CLI.exe error error.txt --en
.\script.ps1 2>&1 | PowerShellDebugger-CLI.exe error - --en
PowerShellDebugger-CLI.exe error error.txt --script .\script.ps1 --en   # also runs static analysis on that line
```

Windows PowerShell 5.1 (English and German), PowerShell 7 ConciseView (also with colour codes) and a single
message line are understood; several errors in one text are explained one by one. With `--script`, the static
analysis is shown only for messages that name that script (same file name; the folder may differ).

### Browsing rules

`rules` lists all rules by category, `rules PSD2002` shows one rule in full, `rules <term>` searches and
`rules --markdown` writes a Markdown reference.
