# 07 – Registry: Dateiendungen anzeigen (HideFileExt)

## Aufgabe

Der Explorer blendet bei bekannten Dateitypen die Endung aus („Bericht“ statt „Bericht.docx“).
Diese Einstellung steht in der Registry:

* Schlüssel: `HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced`
* Wert: `HideFileExt` – **1** = Dateiendungen ausgeblendet, **0** = Dateiendungen sichtbar

1. `HideFileExt-Lesen.ps1`: Lies den Wert mit `Get-ItemProperty` und erkläre ihn auf Deutsch.
2. `HideFileExt-Aendern.ps1`: Setze den Wert mit `Set-ItemProperty … -Value 0` – aber **nur** nach
   einer ausdrücklichen Bestätigung mit `Read-Host` („Willst du die Einstellung wirklich ändern? (j/n)“).

## Dateien

| Datei | Art | Inhalt |
|-------|-----|--------|
| `HideFileExt-Lesen.ps1` | Musterlösung | liest den Wert (nur lesen) |
| `HideFileExt-Aendern.ps1` | Musterlösung | ändert den Wert nach Sicherheitsabfrage |
| `HideFileExt-Lesen_Fehler1.ps1` | Übung | absichtlich fehlerhafte Version |
| `HideFileExt-Aendern_Fehler1.ps1` | Übung | absichtlich fehlerhafte Version |

## So führst du es aus

```powershell
Set-Location -Path "C:\Pfad\zu\Schulbeispiele\07-Registry"
.\HideFileExt-Lesen.ps1
.\HideFileExt-Aendern.ps1     # fragt nach: nur bei "j" wird etwas geändert
```

Nach der Änderung zeigt der Explorer die Endungen oft erst nach einem Neustart des Explorers an:
Fenster schließen und neu öffnen (bzw. F5), im Task-Manager „Windows-Explorer“ → „Neu starten“,
oder ab- und wieder anmelden.

> **Hinweis zur Ausführungsrichtlinie:** Wenn Windows das Ausführen von Skripten blockiert
> („Die Ausführung von Skripts ist auf diesem System deaktiviert“), kannst du ein Skript für
> einen einzelnen Aufruf so starten, ohne eine Einstellung zu ändern:
> `powershell.exe -ExecutionPolicy Bypass -File .\HideFileExt-Lesen.ps1`

## Was du hier lernst

* PowerShell kann die Registry wie ein Laufwerk benutzen: `HKCU:` = HKEY_CURRENT_USER,
  `HKLM:` = HKEY_LOCAL_MACHINE. Der **Doppelpunkt** gehört zum Laufwerksnamen (wie bei `C:`).
* `Get-ItemProperty -Path <Schlüssel> -Name <Wert>` liest einen Wert,
  `Set-ItemProperty -Path <Schlüssel> -Name <Wert> -Value <neu>` ändert ihn.
* Vor einer Änderung am System fragt ein gutes Skript nach (`Read-Host`).
* `-ErrorAction SilentlyContinue` unterdrückt Fehlermeldungen – praktisch, kann aber auch Fehler
  verstecken.

## Sicherheit

* `HideFileExt-Lesen.ps1` **liest nur**.
* `HideFileExt-Aendern.ps1` **ändert die Registry**, aber nur nach der Antwort `j`, und nur für
  **dein eigenes Benutzerkonto** (HKCU). Administratorrechte sind nicht nötig.
* Rückgängig machen: `Set-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -Name HideFileExt -Value 1`
  oder im Explorer: *Ansicht → Anzeigen → Dateinamenerweiterungen*.
* Ändere in der Registry nie andere Werte, wenn du nicht genau weißt, was sie bewirken.

## Übungsdateien (`*_FehlerN.ps1`)

Diese Dateien enthalten **absichtlich** einen oder zwei typische Anfängerfehler. Wo der Fehler steckt,
wird nicht verraten. So gehst du vor:

1. Öffne die Datei im Debugger und lies die Meldungen der Analyse.
2. Führe das Skript schrittweise aus und beobachte die Variablen.
3. Vergleiche dein Ergebnis mit der Musterlösung.

Die Übungsdateien ändern nichts, solange du bei der Sicherheitsabfrage nicht `j` eingibst.

---

## English summary

**Task:** read the Explorer setting `HideFileExt` (1 = extensions hidden, 0 = visible) from
`HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced` with `Get-ItemProperty`
(`HideFileExt-Lesen.ps1`), and change it to 0 with `Set-ItemProperty` only after an explicit
`Read-Host` confirmation (`HideFileExt-Aendern.ps1`). Explorer may need a restart to show the change.

**Run:** `.\HideFileExt-Lesen.ps1`, `.\HideFileExt-Aendern.ps1`

**Safety:** the change script modifies the current user's registry (no admin needed) only after
answering `j`; undo with `-Value 1`.
