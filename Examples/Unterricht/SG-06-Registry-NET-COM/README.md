# Registry lesen, .NET-Methoden, COM-Objekte

**Quelle:** PowerShell Survival Guide – Erweiterungen: Registry, .NET, COM

Registry als Laufwerk, String-Methoden – mit der Stolperfalle .Replace() gegen -replace aus dem Handout –, Ereignisprotokoll lesen und Shell.Application per COM.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Registry-NET-COM.ps1` | Musterlösung | Liest nur; das COM-Beispiel öffnet einen Ordner-Dialog. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
