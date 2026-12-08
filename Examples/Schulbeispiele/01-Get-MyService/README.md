# 01 – Get-MyService: Dienste suchen

## Aufgabe

Schreibe ein Skript `Get-MyService.ps1` mit einem **optionalen** Parameter `substring`
(`param([string]$substring)`).

* Das Skript findet alle Dienste, deren **Name** den Suchtext enthält.
* Ohne Suchtext liefert es **alle** Dienste.
* Es gibt die **Dienst-Objekte** zurück (keinen Text!), damit man das Ergebnis mit `|`
  an ein anderes Cmdlet weitergeben kann (z. B. `Out-GridView` oder `Restart-Service`).

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `Get-MyService.ps1` | Musterlösung | Filtert direkt mit `Get-Service -Name "*$substring*"` |
| `Get-MyService_WhereObject.ps1` | Musterlösung | Alternative mit `Where-Object { $_.Name -like "*$substring*" }` |
| `Verwendung.ps1` | Verwendung | Alias `gms`, `gms pool`, `gms po`, Auswahl mit `Out-GridView -PassThru` |
| `Get-MyService_Fehler1.ps1` … `_Fehler4.ps1` | Übung | absichtlich fehlerhafte Versionen |
| `Verwendung_Fehler1.ps1` | Übung | absichtlich fehlerhafte Version von `Verwendung.ps1` |

## So führst du es aus

In der PowerShell (oder im Konsolenbereich der PowerShell ISE) zuerst in den Ordner wechseln:

```powershell
Set-Location -Path "C:\Pfad\zu\Schulbeispiele\01-Get-MyService"
.\Get-MyService.ps1                      # alle Dienste
.\Get-MyService.ps1 -substring pool      # z. B. "Spooler" (Druckwarteschlange)
.\Get-MyService.ps1 -substring pool | Out-GridView
.\Verwendung.ps1
```

Im Debugger gibst du den Wert für `substring` im Parameter-Dialog ein (Vorschlag: `pool`).

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\Get-MyService.ps1 -substring pool`

## Was du hier lernst

* Ein Skript mit `param(...)` bekommt Parameter – wie ein Cmdlet.
* Platzhalter `*` bei `-Name`: `"*pool*"` passt auf alle Namen, die irgendwo „pool“ enthalten.
* Der Unterschied zwischen **Objekten** und **Text**: Nur Objekte kann man sinnvoll weiter-pipen.
  `Write-Host` schreibt nur Text auf den Bildschirm – damit kann kein anderes Cmdlet weiterarbeiten.
* `Set-Alias` gibt einem Befehl (auch einem Skript) einen kurzen Namen.
* `Out-GridView -PassThru` zeigt ein Auswahlfenster und gibt nur die ausgewählten Objekte weiter.
* `Format-Table` ist nur für die **Anzeige** gedacht und gehört ans **Ende** einer Pipeline.

## Sicherheit

* `Get-MyService.ps1` liest nur – es verändert nichts.
* `Verwendung.ps1` ruft `Restart-Service` **nur mit `-WhatIf`** auf: PowerShell zeigt dann nur an,
  was passieren würde, es wird **kein** Dienst neu gestartet.
* Wenn du `-WhatIf` entfernst, wird der ausgewählte Dienst wirklich neu gestartet. Dafür brauchst du
  Administratorrechte, und der Dienst ist kurz nicht verfügbar. Mach das nur, wenn deine Lehrkraft
  es erlaubt.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

---

## English summary

**Task:** `Get-MyService.ps1` takes an optional `[string]$substring` parameter, returns all services
whose name contains the substring (all services if none is given) and outputs the service **objects**
so they can be piped into other cmdlets. `Get-MyService_WhereObject.ps1` shows the `Where-Object`
alternative. `Verwendung.ps1` creates the alias `gms` and demonstrates `gms pool`, `gms po` and
`gms pool | Out-GridView -PassThru ... | Restart-Service -WhatIf`.

**Run:** `.\Get-MyService.ps1 -substring pool`

**Safety:** read-only; the service restart is only simulated with `-WhatIf` (removing it needs admin
rights and really restarts the service). The `*_FehlerN.ps1` files contain deliberate mistakes for
debugging practice.
