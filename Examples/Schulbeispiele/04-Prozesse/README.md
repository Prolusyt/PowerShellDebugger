# 04 – Prozesse und Arbeitsspeicher

## Aufgabe

* Sortiere alle Prozesse nach dem belegten Arbeitsspeicher `WorkingSet64` (absteigend) und zeige
  die ersten zehn mit `Select-Object -First 10 -Property Name, Path, WorkingSet64`.
* Rechne den Speicher in **MB** um – einmal mit einer for-Schleife, einmal mit einer
  berechneten Eigenschaft (`@{ Name = "SpeicherMB"; Expression = { … } }`).
* Zähle die Prozesse mit `Measure-Object`.
* Finde mit `Get-Process | Get-Member` heraus, welche Eigenschaften und Methoden ein Prozess hat.
* Zeige Informationen über die eigene PowerShell mit `Get-Process -Id $PID`.

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `Prozesse-Speicher.ps1` | Musterlösung | Sortieren, Top 10, MB-Umrechnung, Measure-Object, `$PID` |
| `Prozesse-GetMember.ps1` | Musterlösung | Eigenschaften und Methoden mit Get-Member finden |
| `Prozesse-Speicher_Fehler1.ps1` … `_Fehler3.ps1` | Übung | absichtlich fehlerhafte Versionen |

## So führst du es aus

```powershell
Set-Location -Path "C:\Pfad\zu\Schulbeispiele\04-Prozesse"
.\Prozesse-Speicher.ps1
.\Prozesse-GetMember.ps1
```

Diese Skripte haben keine Parameter.

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\Prozesse-Speicher.ps1`

## Was du hier lernst

* `Get-Member` zeigt den **Typ** eines Objekts (`System.Diagnostics.Process`) und alle
  Eigenschaften (Property) und Methoden (Method).
* Eigenschaftsnamen müssen **genau** stimmen – ein Tippfehler führt oft zu keiner Fehlermeldung,
  sondern nur zu einem falschen Ergebnis.
* Reihenfolge in der Pipeline: erst filtern/sortieren, dann Spalten auswählen, und
  `Format-Table` immer ganz am Ende.
* `Select-Object -Property` entfernt alle anderen Eigenschaften – danach kann man sie nicht mehr
  verwenden.
* `$PID` ist eine automatische Variable mit der Prozess-ID der aktuellen PowerShell.

## Sicherheit

* Beide Skripte **lesen nur**. Es wird kein Prozess beendet oder verändert.
* Die Spalte `Path` ist bei manchen Systemprozessen leer – dafür bräuchte man Administratorrechte.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

---

## English summary

**Task:** sort processes by `WorkingSet64` (descending), show the top 10 with `Name, Path,
WorkingSet64`, convert to MB (for loop and calculated property), count processes with
`Measure-Object`, inspect members with `Get-Process | Get-Member` and show the current PowerShell
process via `Get-Process -Id $PID`.

**Run:** `.\Prozesse-Speicher.ps1` and `.\Prozesse-GetMember.ps1` (no parameters).

**Safety:** read-only, no process is stopped.
