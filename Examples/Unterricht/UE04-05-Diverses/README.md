# Rechnen, String-Multiplikation, 1-MiB-Datei

**Quelle:** Übungsblatt 04 – Windows PowerShell I – Aufgabe 5 a–c

Kreisumfang mit eigenem Pi (Ergebnis: 42), "hip, hip, hurra" mit String-Multiplikation und eine Datei mit genau 1 MiB Inhalt.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Kreisumfang-42.ps1` | Musterlösung | Variablen, Rechnen, [math]::Round. |
| `Hip-Hurra.ps1` | Musterlösung | String-Multiplikation. |
| `Datei-1MiB.ps1` | Musterlösung | Schreibt 1mb.txt in den Übungsordner unter %TEMP%. |
| `Diverses_Fehler1.ps1` | Übung (Fehler finden) | Eine Variable wird anders geschrieben als angelegt. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
