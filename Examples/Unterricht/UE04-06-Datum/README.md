# Datum und Uhrzeit, neue Dateien verschieben

**Quelle:** Übungsblatt 04 – Windows PowerShell I – Aufgabe 6 a–d

Get-Date, AddHours und New-TimeSpan, Dateien der letzten Stunde finden und in einen Ordner NeueDateien verschieben (nur im Übungsordner unter %TEMP%).

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Datum.ps1` | Musterlösung | Nur lesend. |
| `Neue-Dateien-verschieben.ps1` | Musterlösung | Legt einen Testordner unter %TEMP% an und verschiebt dort. |
| `Datum_Fehler1.ps1` | Übung (Fehler finden) | DateTime hat AddHours, nicht AddHour. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
