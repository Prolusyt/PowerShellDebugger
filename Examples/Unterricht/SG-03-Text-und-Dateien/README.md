# Get-Content, Where-Object, Select-String, -replace

**Quelle:** PowerShell Survival Guide – Grundlagen: Dateien und Text

Textdateien zeilenweise lesen, filtern, mit regulären Ausdrücken suchen und Dateien per -replace umbenennen (Umbenennen nur mit -WhatIf).

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Text-und-Dateien.ps1` | Musterlösung | Testdateien unter %TEMP%; Umbenennen nur simuliert. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
