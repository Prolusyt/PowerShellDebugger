# Provider, Laufwerke und automatische Variablen

**Quelle:** Übungsblatt 04 – Windows PowerShell I – Aufgabe 3 a–c

Get-PSDrive und Get-PSProvider, freier Platz auf C:, das Laufwerk Variable: und die Bedeutung von $HOME, $?, $PID, $PWD, $_ und $PSVersionTable.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Provider-und-Variablen.ps1` | Musterlösung | Nur lesend; Push-/Pop-Location. |
| `Provider_Fehler1.ps1` | Übung (Fehler finden) | Get-PSDrive kennt -PSProvidr nicht. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
