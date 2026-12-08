# 06 – Funktionen und Schleifen

## Aufgabe

* `yes.ps1`: Schreibe eine Funktion `yes` mit `param([string]$Text = "y", [int]$Anzahl = 10)`,
  die den Text mit einer normalen for-Schleife mehrmals ausgibt (wie der Linux-Befehl `yes`),
  und rufe sie auf.
* `Endlosschleife.ps1`: Eine **absichtliche** Endlosschleife `while ($true) { …; Start-Sleep -Seconds 1 }`.
* `Schleifen.ps1`: Beispiele für `for`, `while`, `do-while`, `do-until` und `if / elseif / else`
  mit einfachen Zählern, zum Schluss eine Eingabe mit `Read-Host`.

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `yes.ps1` | Musterlösung | Funktion mit Parametern |
| `Endlosschleife.ps1` | Musterlösung | absichtliche Endlosschleife (muss gestoppt werden!) |
| `Schleifen.ps1` | Musterlösung | alle Schleifenarten und if/elseif/else |
| `yes_Fehler1.ps1` | Übung | absichtlich fehlerhafte Version von `yes.ps1` |
| `Schleifen_Fehler1.ps1` … `_Fehler4.ps1` | Übung | absichtlich fehlerhafte Versionen von `Schleifen.ps1` |

## So führst du es aus

```powershell
Set-Location -Path "C:\Pfad\zu\Schulbeispiele\06-Funktionen-Schleifen"
.\yes.ps1
.\Schleifen.ps1          # fragt am Ende nach einer Zahl
.\Endlosschleife.ps1     # stoppen mit Strg+C!
```

Die Funktion `yes` kannst du nach `. .\yes.ps1` (Punkt, Leerzeichen, Pfad = „dot-sourcing“) auch
direkt in der Konsole aufrufen: `yes -Text "ok" -Anzahl 5`.

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\yes.ps1`

## Was du hier lernst

* Eine Funktion wird mit `function Name { param(...) … }` definiert und muss **vor** dem Aufruf stehen.
* `for (Start; Bedingung; Schritt)` – der Schritt muss die **richtige** Variable in die **richtige**
  Richtung verändern.
* Bei `while` muss sich die Bedingung irgendwann ändern, sonst läuft die Schleife endlos.
* `do-while` läuft, **solange** die Bedingung wahr ist; `do-until` läuft, **bis** sie wahr ist.
* PowerShell kennt `elseif` (ein Wort). Vergleiche heißen `-eq`, `-gt`, `-lt` – `=` ist eine
  Zuweisung und `>` eine Umleitung in eine Datei.
* `Read-Host` liefert immer **Text**; zum Rechnen und Vergleichen wandelst du ihn mit `[int]` um.
* `return` beendet eine Funktion sofort – Code danach wird nie ausgeführt.

## Sicherheit

* **`Endlosschleife.ps1` hört nie von selbst auf.** Beenden mit **Strg+C** (Konsole/ISE), dem
  roten Stopp-Knopf der ISE oder dem **Stopp-Knopf im Debugger**.
* Einige Übungsdateien enthalten Fehler, durch die Schleifen endlos laufen. Starte sie im Debugger
  und halte den Stopp-Knopf bereit – oder untersuche sie zuerst nur mit der Analyse.
* Ein Fehler in den Übungsdateien kann beim Ausführen eine kleine, leere Datei im aktuellen Ordner
  anlegen. Die darfst du danach einfach löschen.
* Sonst verändern die Skripte nichts am System.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

**Achtung:** Manche Übungsdateien laufen endlos – untersuche sie zuerst mit der Analyse und halte beim Ausführen den Stopp-Knopf bereit.

---

## English summary

**Task:** `yes.ps1` defines a function `yes` with `param([string]$Text = "y", [int]$Anzahl = 10)` that
prints the text repeatedly with a for loop. `Endlosschleife.ps1` is an intentional endless
`while ($true)` loop (stop it with Ctrl+C or the debugger's Stop button). `Schleifen.ps1` shows for,
while, do-while, do-until, if/elseif/else and `Read-Host` with `[int]` conversion.

**Run:** `.\yes.ps1`, `.\Schleifen.ps1`, `.\Endlosschleife.ps1`

**Safety:** no system changes; some broken exercise files loop endlessly – keep the Stop button ready.
