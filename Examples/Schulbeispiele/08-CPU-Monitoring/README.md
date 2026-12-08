# 08 – CPU-Überwachung

## Aufgabe

Schreibe ein Skript `CPU-Monitor.ps1` mit
`param([int]$Schwellwert = 80, [int]$Durchlaeufe = 10, [int]$IntervallSekunden = 2)`
und dem Schalter `-EventLogSchreiben`.

* Miss die CPU-Auslastung mit `Get-CimInstance -ClassName Win32_Processor` und bilde mit
  `Measure-Object -Property LoadPercentage -Average` den Durchschnitt über alle Prozessoren.
* Miss mehrmals in einer for-Schleife und warte dazwischen mit `Start-Sleep`.
* Liegt die Auslastung über dem Schwellwert: `Write-Warning` ausgeben – und nur wenn
  `-EventLogSchreiben` angegeben ist, zusätzlich mit `Write-EventLog` ins Ereignisprotokoll schreiben.
* `CPU-Monitor-Endlos.ps1` macht dasselbe ohne Ende mit `while ($true)`.

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `CPU-Monitor.ps1` | Musterlösung | feste Anzahl Messungen, Warnung, optional Ereignisprotokoll |
| `CPU-Monitor-Endlos.ps1` | Musterlösung | absichtliche Endlosschleife (muss gestoppt werden!) |
| `CPU-Monitor_Fehler1.ps1` … `_Fehler3.ps1` | Übung | absichtlich fehlerhafte Versionen |

## So führst du es aus

```powershell
Set-Location -Path "C:\Pfad\zu\Schulbeispiele\08-CPU-Monitoring"
.\CPU-Monitor.ps1
.\CPU-Monitor.ps1 -Schwellwert 20 -Durchlaeufe 5 -IntervallSekunden 1
.\CPU-Monitor-Endlos.ps1 -Schwellwert 50     # stoppen mit Strg+C!
```

Mit einem niedrigen Schwellwert (z. B. `-Schwellwert 5`) siehst du die Warnung sicher.

### Optional: Ereignisprotokoll

`Write-EventLog` gibt es **nur in Windows PowerShell 5.1** (nicht in PowerShell 7). Die Quelle
„CPU-Monitor“ muss **einmalig** von einem Administrator angelegt werden
(PowerShell **als Administrator** starten):

```powershell
New-EventLog -LogName Application -Source "CPU-Monitor"
```

Danach: `.\CPU-Monitor.ps1 -Schwellwert 5 -EventLogSchreiben`. Die Einträge findest du in der
Ereignisanzeige unter *Windows-Protokolle → Anwendung*. Ohne registrierte Quelle bricht
`Write-EventLog` mit einer Fehlermeldung ab.

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\CPU-Monitor.ps1 -Schwellwert 50`

## Was du hier lernst

* `Get-CimInstance` fragt Systeminformationen ab (hier die Klasse `Win32_Processor`).
* `Measure-Object -Average` liefert ein Objekt – den Wert holst du mit `.Average`.
* `Select-Object -Property X` liefert ein Objekt **mit** der Eigenschaft X, nicht den Wert selbst
  (dafür gibt es `-ExpandProperty`).
* `Write-Warning` gibt eine gelbe Warnung aus.
* Ein `[switch]`-Parameter ist ein Schalter: angegeben = `$true`, weggelassen = `$false`.
* Endlosschleife mit `while ($true)` – und wie man sie stoppt.

## Sicherheit

* `CPU-Monitor.ps1` liest nur Messwerte. Ins Ereignisprotokoll schreibt es **nur** mit dem Schalter
  `-EventLogSchreiben`.
* `New-EventLog` (einmalig, als Administrator) verändert das System – nur mit Erlaubnis deiner
  Lehrkraft ausführen.
* **`CPU-Monitor-Endlos.ps1` hört nie von selbst auf.** Beenden mit **Strg+C** oder dem
  **Stopp-Knopf** im Debugger.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

---

## English summary

**Task:** `CPU-Monitor.ps1 -Schwellwert 80 -Durchlaeufe 10 -IntervallSekunden 2 [-EventLogSchreiben]`
measures CPU load with `Get-CimInstance Win32_Processor` + `Measure-Object -Property LoadPercentage
-Average` in a for loop, warns with `Write-Warning` above the threshold and – only with the switch –
writes to the Application event log (`Write-EventLog` exists only in Windows PowerShell 5.1 and needs
a source registered once by an admin with `New-EventLog`). `CPU-Monitor-Endlos.ps1` runs forever with
`while ($true)`.

**Run:** `.\CPU-Monitor.ps1 -Schwellwert 20 -Durchlaeufe 5`

**Safety:** read-only unless `-EventLogSchreiben` is used; stop the endless version with Ctrl+C.
