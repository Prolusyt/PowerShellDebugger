# Dienste mit Platzhaltern und Where-Object filtern

**Quelle:** Übungsblatt 05 – Windows PowerShell II – Aufgabe 1–3

Was ist ein Dienst? Dienste nach Namensmustern filtern – einmal direkt bei Get-Service (-Name, -Exclude, [h-m]*), einmal mit Where-Object (-like, -match).

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Dienste-filtern.ps1` | Musterlösung | Nur lesend. |
| `Dienste_Fehler1.ps1` | Übung (Fehler finden) | "p*" ist bei -match ein regulärer Ausdruck und passt auf alles. |
| `Dienste_Fehler2.ps1` | Übung (Fehler finden) | -contains sucht in Listen, nicht in Zeichenketten. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
