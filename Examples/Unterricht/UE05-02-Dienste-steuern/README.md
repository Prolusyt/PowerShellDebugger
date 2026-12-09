# Alias, Dienste stoppen und neu starten (Simulation)

**Quelle:** Übungsblatt 05 – Windows PowerShell II – Aufgabe 5–7

Set-Alias, Stop-Service für *pool* und ein Service-Starter mit Out-GridView -PassThru | Restart-Service – alles nur mit -WhatIf. Die Druckwarteschlange wird nie automatisch angefasst.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Dienste-steuern.ps1` | Verwendung | Stop-Service und Restart-Service nur simuliert. |
| `Dienste-steuern_Fehler1.ps1` | Übung (Fehler finden) | Out-GridView kennt -Title, nicht -Titel. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
