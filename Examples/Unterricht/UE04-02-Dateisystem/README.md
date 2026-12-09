# Dateisystem: versteckte Dateien, größte Dateien, Suche

**Quelle:** Übungsblatt 04 – Windows PowerShell I – Aufgabe 2 a–d

Get-ChildItem -Force, Mitglieder von Datei- und Ordnerobjekten, die 10 größten Dateien und eine rekursive Suche nach großen .jpg-Dateien.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Dateisystem.ps1` | Musterlösung | Nur lesend. |
| `Dateisystem_Fehler1.ps1` | Übung (Fehler finden) | 1.2 sind 1,2 Byte, nicht 1,2 MiB. |
| `Dateisystem_Fehler2.ps1` | Übung (Fehler finden) | Sort-Object kennt -Decending nicht. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
