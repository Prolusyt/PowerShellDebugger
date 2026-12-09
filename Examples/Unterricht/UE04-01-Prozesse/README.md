# Prozesse abfragen, sortieren, beenden

**Quelle:** Übungsblatt 04 – Windows PowerShell I – Aufgabe 1 a–h

Hilfe holen, Prozesse anzeigen, nach Speicher sortieren, Get-Member, Pfad der Programmdatei und ein grafischer Prozesskiller mit Out-GridView -PassThru (nur -WhatIf).

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Prozesse-Abfragen.ps1` | Musterlösung | Get-Help, Get-Process, Sort-Object, Get-Member, Path. |
| `Prozesskiller.ps1` | Verwendung | Out-GridView -PassThru | Stop-Process -WhatIf – ausgewählte Prozesse werden nur simuliert beendet. |
| `Prozesse_Fehler1.ps1` | Übung (Fehler finden) | Nach Format-Table gibt es keine Prozess-Objekte mehr. |
| `Prozesse_Fehler2.ps1` | Übung (Fehler finden) | > ist eine Umleitung in eine Datei, kein Vergleich. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
