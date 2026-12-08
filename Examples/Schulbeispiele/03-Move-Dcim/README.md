# 03 – Move-Dcim: Fotos nach Datum sortieren

## Aufgabe

Schreibe ein Skript `Move-Dcim.ps1` mit
`param([string]$SourcePath, [string]$DestinationPath, [string]$Extension = ".jpg")`.

* Suche im Quellordner alle Dateien mit der Endung `$Extension`.
* Verschiebe jede Datei nach `DestinationPath\<Jahr>\<Monat>\<Tag>` – das Datum kommt aus
  `LastWriteTime` (z. B. `$datum.ToString("yyyy")`, `ToString("MM")`, `ToString("dd")`).
* Fehlende Ordner legst du mit `Test-Path` und `New-Item -ItemType Directory` an.
* Pfade baust du mit `Join-Path` zusammen. **Achtung:** In Windows PowerShell 5.1 kann
  `Join-Path` nur **einen** Unterpfad (`-ChildPath`) auf einmal – für mehrere Ebenen rufst du
  `Join-Path` mehrmals (bzw. verschachtelt) auf.
* Verwende eine normale for-Schleife mit Index und `Move-Item`.

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `Vorbereitung-Testordner.ps1` | Verwendung | legt einen Wegwerf-Testordner mit Dummy-Fotos an |
| `Move-Dcim.ps1` | Musterlösung | sortiert die Dateien, unterstützt `-WhatIf` |
| `Move-Dcim_Fehler1.ps1` … `_Fehler5.ps1` | Übung | absichtlich fehlerhafte Versionen |

## So führst du es aus – sicher in drei Schritten

1. **Testordner anlegen** (verändert nur `%TEMP%\MoveDcimTest`):

   ```powershell
   Set-Location -Path "C:\Pfad\zu\Schulbeispiele\03-Move-Dcim"
   .\Vorbereitung-Testordner.ps1
   ```

2. **Zuerst nur testen mit `-WhatIf`** – es wird nichts verschoben, PowerShell zeigt nur an,
   was passieren würde:

   ```powershell
   .\Move-Dcim.ps1 -SourcePath "$env:TEMP\MoveDcimTest\Quelle" -DestinationPath "$env:TEMP\MoveDcimTest\Ziel" -WhatIf
   ```

3. **Wirklich ausführen** (ohne `-WhatIf`) und das Ergebnis im Explorer ansehen:

   ```powershell
   .\Move-Dcim.ps1 -SourcePath "$env:TEMP\MoveDcimTest\Quelle" -DestinationPath "$env:TEMP\MoveDcimTest\Ziel"
   ```

Im Debugger trägst du `SourcePath` und `DestinationPath` im Parameter-Dialog ein. Falls der Dialog
`$env:TEMP` nicht selbst auflöst, setze den vollständigen Pfad ein, den
`Vorbereitung-Testordner.ps1` am Ende anzeigt.

Willst du noch einmal von vorne beginnen, lösche den Ordner `MoveDcimTest` im Explorer
(`%TEMP%` in die Adresszeile eingeben) und starte `Vorbereitung-Testordner.ps1` erneut.

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\Move-Dcim.ps1 -SourcePath ... -DestinationPath ... -WhatIf`

## Was du hier lernst

* `LastWriteTime` ist ein Datum (`DateTime`) mit `.Year`, `.Month`, `.Day` und `.ToString("…")`.
* `Join-Path` setzt den Backslash `\` richtig – zusammengeklebte Texte (`$a + $b`) vergessen ihn leicht.
* `Test-Path` + `New-Item -ItemType Directory` legt Ordner nur an, wenn sie fehlen.
* `Move-Item -Path … -Destination …` verschiebt eine Datei.
* `[CmdletBinding(SupportsShouldProcess = $true)]` macht `-WhatIf` für dein eigenes Skript möglich.

## Sicherheit

* **`Move-Dcim.ps1` verschiebt Dateien wirklich**, wenn du `-WhatIf` weglässt.
  Teste es **immer zuerst** mit `-WhatIf` und im Testordner oder in einer **Kopie** deines
  Fotoordners – nie direkt mit deinen echten Fotos.
* Ohne Parameter macht das Skript nichts außer einer Meldung.
* `Vorbereitung-Testordner.ps1` legt nur Dateien in `%TEMP%\MoveDcimTest` an und löscht nichts.
* Gibt es im Zielordner schon eine Datei mit gleichem Namen, meldet `Move-Item` einen Fehler und
  überschreibt nichts.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

**Sonderfall `_Fehler2.ps1`:** Diese Datei enthält eine Stelle, die wie ein Tippfehler aussieht, das Skript
aber **nicht** kaputt macht. New-Item akzeptiert beim Dateisystem auch den *Anfang* eines Typnamens – das
Skript läuft also trotzdem und legt Ordner an. Die Analyse meldet die Stelle deshalb nur als **Hinweis**
(Information), nicht als Fehler. Die Übung: Finde die Stelle und überlege, warum man den Namen trotzdem
vollständig ausschreiben sollte.

Teste auch die Übungsdateien nur mit dem Testordner aus `Vorbereitung-Testordner.ps1` und zuerst mit `-WhatIf`.

---

## English summary

**Task:** `Move-Dcim.ps1 -SourcePath <src> -DestinationPath <dst> [-Extension .jpg]` moves every
matching file into `<dst>\<yyyy>\<MM>\<dd>` based on its `LastWriteTime`, creating folders with
`Test-Path` + `New-Item -ItemType Directory` and building paths with one-child-at-a-time `Join-Path`
calls (Windows PowerShell 5.1 compatible) inside a normal indexed `for` loop.

**Run safely:** first `.\Vorbereitung-Testordner.ps1` (creates a disposable folder under
`$env:TEMP\MoveDcimTest`), then `.\Move-Dcim.ps1 ... -WhatIf`, and only then without `-WhatIf`.

**Exercises:** `_Fehler1/3/4/5.ps1` contain real bugs. `_Fehler2.ps1` is a special case: it contains a spot
that looks like a typo but still works (New-Item accepts the beginning of a type name in the file system),
so the analyzer reports it as Information, not as an error.

**Safety:** the script really moves files without `-WhatIf` – always test on a copy.
