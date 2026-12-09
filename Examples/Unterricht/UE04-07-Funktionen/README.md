# Funktionen, Skriptargumente, Ausführungsrichtlinie

**Quelle:** Übungsblatt 04 – Windows PowerShell I – Aufgabe 7 a–c

yes als Skript mit $args, die Ausführungsrichtlinie anzeigen (ändern nur mit -WhatIf) und eine Funktion, die zu früh aufgerufen wird.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `yes-mit-args.ps1` | Musterlösung | Endlosschleife – im Debugger mit Stopp beenden. |
| `Ausfuehrungsrichtlinie.ps1` | Verwendung | Get-ExecutionPolicy -List; Set-ExecutionPolicy nur mit -WhatIf. |
| `Funktionen_Fehler1.ps1` | Übung (Fehler finden) | Ein Skript wird von oben nach unten gelesen. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
