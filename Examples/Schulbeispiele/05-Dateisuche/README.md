# 05 – Dateisuche mit Filtern

## Aufgabe

Durchsuche einen Ordner (Standard: dein Bilder-Ordner `$HOME\Pictures`) und finde

1. alle **JPG-Dateien größer als 1,2 MB** (`$_.Length -gt 1.2MB`),
2. die **zehn größten Dateien**
   (`Sort-Object -Property Length -Descending | Select-Object -First 10 -Property FullName, Length`),
3. alle Dateien, die **in der letzten Stunde** geändert wurden
   (`(Get-Date).AddHours(-1)` und `LastWriteTime -gt …`).

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `Dateisuche.ps1` | Musterlösung | die drei Suchen mit Erklärungen zu `.Length`, `.LastWriteTime`, `.FullName` |
| `Dateisuche_Fehler1.ps1` … `_Fehler4.ps1` | Übung | absichtlich fehlerhafte Versionen |

## So führst du es aus

```powershell
Set-Location -Path "C:\Pfad\zu\Schulbeispiele\05-Dateisuche"
.\Dateisuche.ps1                        # durchsucht $HOME\Pictures
.\Dateisuche.ps1 -Path C:\Windows\Web    # Windows-Hintergrundbilder (große JPGs)
```

Tipp: Speichere ein Bild neu oder lege eine Datei an und starte das Skript noch einmal –
dann erscheint sie bei Aufgabe 3. Liegt dein Bilder-Ordner in OneDrive, gib den Pfad mit `-Path` an.

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\Dateisuche.ps1 -Path C:\Windows\Web`

## Was du hier lernst

* Wichtige Datei-Eigenschaften: `.Length` (Bytes), `.LastWriteTime` (Datum), `.FullName`
  (ganzer Pfad), `.Name`, `.Extension`.
* `Where-Object { … }` filtert, `$_` ist das aktuelle Objekt; Vergleiche mit `-eq`, `-gt`, `-and`.
* `=` ist eine **Zuweisung**, `-eq` ist ein **Vergleich**.
* `-like` arbeitet mit Platzhaltern (`*.jpg`), `-match` mit regulären Ausdrücken,
  `-contains` prüft, ob ein Element in einer **Liste** vorkommt (nicht, ob ein Text etwas enthält).
* Mit `Get-Date` und `.AddHours(-1)` rechnest du mit Zeitpunkten.

## Sicherheit

* Das Skript **liest nur**. Es werden keine Dateien verändert, verschoben oder gelöscht.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

---

## English summary

**Task:** in a folder (default `$HOME\Pictures`) find JPG files larger than 1.2 MB, the ten largest
files and the files modified within the last hour. Comments explain `.Length`, `.LastWriteTime`
and `.FullName`.

**Run:** `.\Dateisuche.ps1 -Path C:\Windows\Web`

**Safety:** read-only.
