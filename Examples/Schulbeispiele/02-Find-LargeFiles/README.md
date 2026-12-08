# 02 – Find-LargeFiles: große Dateien finden

## Aufgabe

Schreibe ein Skript `Find-LargeFiles.ps1` mit
`param([string]$Path = ".", [int]$MinSize = 10, [string]$Extension = "")`.

* Prüfe mit `Test-Path -Path $Path -PathType Container`, ob es den Ordner gibt. Wenn nicht:
  verständliche Meldung ausgeben.
* Hole alle Dateien rekursiv:
  `$dateien = Get-ChildItem -Path $Path -Recurse -File -ErrorAction SilentlyContinue`
* Gehe mit einer **normalen for-Schleife mit Index** durch alle Dateien:
  `for ($i = 0; $i -lt $dateien.Count; $i++)` und `$datei = $dateien[$i]`.
* Gib jede Datei aus, die größer als `$MinSize` **MB** ist (`$datei.Length -gt ($MinSize * 1MB)`)
  und – falls angegeben – die passende Endung hat (`jpg` und `.jpg` sollen beide funktionieren).
* Zeige Dateiname und Größe in MB (gerundet) und am Ende die Anzahl der Treffer.

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `Find-LargeFiles.ps1` | Musterlösung | Test-Path, Get-ChildItem, for-Schleife, Vergleich in MB, Zähler |
| `Find-LargeFiles_Fehler1.ps1` … `_Fehler5.ps1` | Übung | absichtlich fehlerhafte Versionen |

## So führst du es aus

```powershell
Set-Location -Path "C:\Pfad\zu\Schulbeispiele\02-Find-LargeFiles"
.\Find-LargeFiles.ps1
.\Find-LargeFiles.ps1 -Path C:\Windows\Web -MinSize 1
.\Find-LargeFiles.ps1 -Path C:\Windows\Web -MinSize 1 -Extension jpg
.\Find-LargeFiles.ps1 -Path C:\GibtEsNicht          # zeigt die Fehlermeldung
```

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\Find-LargeFiles.ps1 -Path C:\Windows\Web -MinSize 1`

## Was du hier lernst

* Parameter mit **Standardwerten** (`$Path = "."` bedeutet: aktueller Ordner).
* `Get-ChildItem -Recurse -File` liefert Datei-**Objekte** mit Eigenschaften wie `.Length`,
  `.Extension` und `.FullName`.
* Eine for-Schleife mit Index: Der erste Index ist `0`, der letzte ist `Count - 1`.
* `.Length` ist in **Bytes** – PowerShell kennt die Einheiten `1KB`, `1MB`, `1GB`.
* `[math]::Round(Wert, 2)` rundet auf zwei Nachkommastellen.
* `-eq` vergleicht Text ohne Rücksicht auf Groß-/Kleinschreibung (`.JPG` = `.jpg`).

## Sicherheit

* Das Skript **liest nur** – es löscht oder verändert keine Dateien.
* Große Ordner (z. B. `C:\`) zu durchsuchen kann lange dauern. Ordner ohne Zugriffsrecht
  werden durch `-ErrorAction SilentlyContinue` still übersprungen.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

**Achtung:** Manche Übungsdateien laufen sehr lange oder endlos – halte den Stopp-Knopf bereit.

---

## English summary

**Task:** `Find-LargeFiles.ps1 -Path <folder> -MinSize <MB> -Extension <ext>` checks the folder with
`Test-Path -PathType Container`, enumerates files recursively, walks through them with a normal
indexed `for` loop, prints every file larger than `MinSize` MB (optionally filtered by extension,
with or without a leading dot) with its size in MB, and finally prints the number of hits.

**Run:** `.\Find-LargeFiles.ps1 -Path C:\Windows\Web -MinSize 1 -Extension jpg`

**Safety:** read-only. Some broken exercise files can loop for a very long time – stop them with
Ctrl+C or the debugger's Stop button.
