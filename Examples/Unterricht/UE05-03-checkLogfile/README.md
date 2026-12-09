# checkLogfile: Logdatei überwachen

**Quelle:** Übungsblatt 05 – Windows PowerShell II – Aufgabe 9 (Bonus + Superbonus)

Eine Logdatei periodisch nach einem Suchbegriff durchsuchen und nur neue Treffer melden – rot auf der Konsole oder per E-Mail. Mit Hilfsskript, das eine Test-Logdatei erzeugt.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Testlog-erzeugen.ps1` | Verwendung | Schreibt app.log in den Übungsordner unter %TEMP%. |
| `checkLogfile.ps1` | Musterlösung | Meldet nur neue Treffer; E-Mail nur mit -email. |
| `checkLogfile_Fehler1.ps1` | Übung (Fehler finden) | Select-String kennt -Patern nicht. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
