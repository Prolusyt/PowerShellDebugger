# Ereignisprotokoll schreiben und lesen

**Quelle:** PowerShell Survival Guide – Erweiterungen: Windows-Ereignisprotokoll

New-EventLog, Write-EventLog und Get-EventLog. Ohne -Wirklich zeigt das Skript nur an, was es tun würde; mit -Wirklich wird (als Administrator) eine Quelle registriert.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Ereignisprotokoll.ps1` | Verwendung | Mit -Wirklich wird die Systemkonfiguration geändert. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
