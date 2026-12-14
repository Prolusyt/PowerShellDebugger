# PowerShell Debugger – Benutzerhandbuch

Ein Werkzeug zum **Verstehen, Prüfen und Debuggen** von PowerShell-Skripten. Es arbeitet
vollständig offline und lädt nichts hoch. Hauptziel ist **Windows PowerShell 5.1**;
PowerShell 7 wird verwendet, wenn es installiert ist.

> **Hinweis zum Prüfstand dieser Version:** Die grafische Oberfläche wurde kompiliert, aber vom
> Autor dieser Version nicht auf einem Windows-PC gestartet. Analyse, Konsolenprogramm und
> Debugger sind automatisch getestet (siehe [TEST-REPORT.md](TEST-REPORT.md)). Wenn dir in der
> Oberfläche etwas auffällt, notiere bitte, was du getan hast und was passiert ist.

## 1. Start

1. Einzeldatei-Version: einfach `PowerShellDebugger-<Version>-win-x64.exe` starten (sie entpackt
   sich beim ersten Start nach `%TEMP%\.net\`, das dauert einige Sekunden).
   ZIP-Version: ZIP-Datei vollständig entpacken (nicht aus dem ZIP heraus starten).
2. `PowerShellDebugger.exe` starten – oder `PowerShellDebugger-CLI.exe` für die Konsole.
3. Es ist keine Installation nötig. Einstellungen liegen in `%LOCALAPPDATA%\PowerShellDebugger`
   oder – im portablen Modus – im Ordner `UserData` neben dem Programm.

Falls Windows SmartScreen beim ersten Start warnt: Das Programm ist nicht signiert.
„Weitere Informationen“ → „Trotzdem ausführen“ – nur, wenn du der Quelle vertraust.
Das musst du nur **einmal** tun: Beim ersten erlaubten Start entfernt das Programm die
„Aus dem Internet heruntergeladen“-Markierung von seiner **eigenen** .exe-Datei, danach startet es ohne
Nachfrage. Andere Dateien und Windows-Einstellungen werden dabei nicht verändert. Abschalten:
Einstellung `RememberStartApproval` auf `false` (settings.json).

**Ohne Internet:** Das Programm braucht nie eine Internetverbindung – auch nicht beim ersten Start. Alles ist
im Download enthalten: .NET, Editor, Befehlsdaten, Erklärungen, Beispiele und die komplette Microsoft-Doku.
Internet brauchst du nur, um die ZIP-Datei herunterzuladen (und Windows prüft beim ersten Start evtl. online mit
SmartScreen – ohne Netz kommt dieselbe Warnung, „Trotzdem ausführen“ geht trotzdem). Danach kannst du WLAN
abschalten. Nur zwei Dinge gehen dann logischerweise nicht: „Online öffnen …“ in der Doku (fragt vorher) und
Skripte von dir, die selbst etwas aus dem Internet holen (z. B. `Invoke-WebRequest`).

## 2. Die Oberfläche

```
┌ Menü ───────────────────────────────────────────────────────────────┐
├ Werkzeugleiste: Modus · PowerShell · Debuggen ▶ · Schritte · Schulmodus ┤
├──────────────────────────────┬──────────────────────────────────────┤
│ Editor (Tabs)                │ Analyse · Erklärung · Korrekturen ·  │
│  Haltepunkt-Rand, Zeilen-    │ Pipeline · Hilfe                     │
│  nummern, Fehlermarkierungen │                                      │
├──────────────────────────────┴──────────────────────────────────────┤
│ Ausgabe · Fehler · Variablen · Aufrufliste · Überwachung ·           │
│ Haltepunkte · Erwartet vs. tatsächlich · Laufstatus                  │
├─────────────────────────────────────────────────────────────────────┤
│ Statusleiste: Zustand · Meldung · Befunde · Zeile/Spalte · Kodierung │
└─────────────────────────────────────────────────────────────────────┘
```

* **Sprache**: Schaltfläche „DE/EN“ in der Werkzeugleiste (sofort, ohne Neustart).
* **Design**: Ansicht → Hell / Dunkel / Wie Windows.
* Die Trennlinien zwischen den Bereichen lassen sich mit der Maus verschieben.

### Skripte öffnen, hineinziehen, einfügen

* **Öffnen**: Datei → Öffnen (Strg+O) oder Datei → Zuletzt geöffnet. Pfade mit Leerzeichen und
  Umlauten werden unterstützt; die Kodierung (UTF-8 mit/ohne BOM, UTF-16, ANSI) wird erkannt und
  in der Statusleiste angezeigt.
* **Hineinziehen (Drag & Drop)**: eine oder mehrere `.ps1`-Dateien aus dem Explorer auf das
  Editorfenster ziehen – jede öffnet sich in einem eigenen Tab. Ordner werden nicht geöffnet.
* **Einfügen**: Code in der Zwischenablage mit **Strg+Umschalt+V** als neues Skript einfügen
  (oder Strg+V in ein offenes Skript). Eingefügter Code wird sofort analysiert, aber nicht ausgeführt.
* **Andere Dateien** (z. B. `.txt`) werden nur zum Lesen und Analysieren geöffnet; ein gelber
  Hinweis weist darauf hin.

### PowerShell-Version wählen

In der Werkzeugleiste wählt die Liste **PowerShell** zwischen *Windows PowerShell 5.1* und
*PowerShell 7* (falls installiert). Diese Version führt das Skript aus. Die **Analyse** prüft
unabhängig davon gegen die Ziel-Version (Analyse → Ziel-PowerShell). Hilfe → Installierte
PowerShell-Versionen zeigt, was gefunden wurde. In der Konsole: `--engine 5.1` oder `--engine 7`.

## 3. Modi – wann wird etwas ausgeführt?

| Modus | Was passiert |
|---|---|
| **Nur Analyse** (Standard) | Es wird **nichts** ausgeführt. Analyse, Erklärung, Korrekturen, Pipeline-Ansicht und geschätzte Ausgabe funktionieren ohne Ausführung. |
| **Übung** | Das Skript läuft wirklich, aber in einem eigenen Übungsordner mit Beispieldateien (z. B. `DCIM` mit Fotos). Relative Pfade zeigen dorthin. Dateibefehle wie `Remove-Item`, `Move-Item`, `Copy-Item`, `New-Item`, `Set-Content` wirken nur im Übungsordner; Dienste (`Stop-Service` …), das Beenden von Prozessen, der Registry-Wert HideFileExt und Systembefehle (`Restart-Computer` …) werden nur **simuliert**. **Keine Sandbox**: .NET-Aufrufe, externe Programme und modulqualifizierte Befehle werden nicht abgefangen. |
| **Echt** | Das Skript läuft im gewählten Arbeitsverzeichnis mit deinen Rechten – wie in einer PowerShell-Konsole. |

Ein Skript wird **nie** ausgeführt, nur weil du es öffnest, hineinziehst oder einfügst.
Beim ersten Start eines Skripts erscheint ein Bestätigungsfenster mit:

* der PowerShell-Version, die das Skript ausführt,
* der Wahl Übung / Echt, dem Arbeitsverzeichnis und einem Zeitlimit,
* allen **Sicherheitshinweisen** der Analyse und dem Satz:
  *Ein Warnungs-Scanner kann nicht garantieren, dass ein Skript sicher ist.*

Danach startet dasselbe Skript **ohne erneute Nachfrage** mit derselben Auswahl (im Ausgabebereich steht dann
„Ohne erneute Nachfrage gestartet“). Das Fenster kommt wieder, wenn du **Strg gedrückt hältst** und dabei auf
Ausführen klickst (Symbolleiste oder Menü), wenn du oben einen anderen Modus wählst (z. B. Übung → Echt) oder wenn
die Analyse einen **neuen Sicherheitshinweis** findet, der beim Bestätigen noch nicht da war. Gemerkt wird das nur,
solange das Programm offen ist; nach einem Neustart wird einmal neu gefragt.

Skripte mit Syntaxfehlern werden nicht gestartet.

## 4. Analyse

Die Analyse läuft beim Tippen automatisch (abschaltbar: Analyse → Beim Tippen analysieren) oder mit **F7**.

* Rote Wellenlinie = Fehler, gelb = Warnung, blau = Hinweis. Farbige Striche am linken Rand
  zeigen betroffene Zeilen.
* Oben im Tab **Analyse** steht in einem Satz, was gefunden wurde und wie viel sich automatisch
  korrigieren lässt, mit dem Knopf **Alle … korrigieren** (Fehler und Warnungen, ein Rückgängig-Schritt).
* Die Liste ist in Gruppen geteilt: **Muss behoben werden** (Fehler), **Sollte geprüft werden**
  (Warnungen), **Hinweise und Tipps**. Jeder Eintrag zeigt die Zeile, das Problem und darunter
  (→) gleich die Kurz-Lösung; ✔ heißt „automatisch korrigierbar“.
* Die Liste rechts lässt sich nach Art filtern (Syntaxfehler, Laufzeitfehler, Logikfehler,
  mögliche Probleme, Stil, Sicherheit, Kompatibilität).
* Ein Klick auf einen Befund springt zur Stelle. Ganz oben steht die **Lösung**: was zu tun ist,
  vorher/nachher (rot/grün) und der Knopf **Korrektur anwenden** (ein Rückgängig-Schritt, Strg+Z).
  Gibt es keine automatische Korrektur, steht das dort, und **Zur Stelle springen** bringt dich hin.
  Darunter folgt die **Erklärung**: Wo (Zeile, Spalte, Ausschnitt), was der Code tun soll, warum es
  falsch ist und warum die Korrektur funktioniert. Die Konsolenversion zeigt die Lösung ebenfalls zuerst.
* **Mögliche Probleme** sind als solche gekennzeichnet – sie hängen von Daten und Umgebung ab.
* Typische Fehler aus Übungsaufgaben werden eigens erkannt, zum Beispiel:
  * `Get-Random -Minimum 1 -Maximum 10`, während im Text „zwischen 1 und 10“ steht – die obere Grenze ist nicht
    enthalten, 10 kommt also nie (Korrektur: `-Maximum 11`; auch mit `$unten`/`$oben` und `$zufall.Next(…)`).
  * `… | Select-Object FullName, Length | … | Remove-Item` – nach einer Eigenschaftsliste findet `Remove-Item` keinen
    Pfad mehr (Korrektur: `ForEach-Object { Remove-Item -LiteralPath $_.FullName }`).
  * Ein berechneter Wert, der überschrieben wird, bevor ihn etwas liest (`$umfang = 2*$pi*$radius` und gleich danach
    `$umfang = [Math]::Round($radius)`).
* **Logik- und Aufgabenfehler** (ab 1.2): Skripte, die ohne Fehlermeldung laufen, aber nicht das tun, was die
  Aufgabe verlangt. Dafür liest die Analyse auch die Kommentare und Texte im Skript („Anzahl der laufenden
  Prozesse“, „freier Speicher“, „genau 1 MiB“ …). Beispiele:
  * `(Get-Service).Count` unter „Anzahl der laufenden Prozesse“, `-Directory`, obwohl Dateien gezählt werden,
    `.Used` statt `.Free` für freien Speicher, `Move-Item -Path $_.Name` statt `$_.FullName`.
  * `-like '^\d{8}_\d{6}'` (Platzhalter statt regulärer Ausdruck – richtig: `-match`), `-ExpandProperty FullName, Length`,
    `Select-Object -First 10 | Sort-Object …` (falsche Reihenfolge), `Out-GridView` ohne `-PassThru`.
  * `Substring(4, 6)` bei `20251231_235959.jpg` (das zweite Argument ist die Länge), `Get-Date -Format "yyyy-mm-dd"`
    (`mm` sind Minuten), `[Convert]::ToInt32($hex, 2)`, `Get-Random -Minimum 20 -Maximum 5`.
  * Die Geheimzahl des Ratespiels wird in jeder Runde neu gezogen, `$lastline = $lastline + $lines.Count` in der
    Logdatei-Überwachung, die CPU-Last wird nur einmal vor der Schleife gemessen, `New-EventLog` steht in der Schleife.
  * `hex2bin.ps1` definiert nur `function hex2bin` und ruft sie nie auf, `$args[0]` neben `param(…)`, `Addiere(1, 2)`.
  * Registry: `HideFileExt` mit dem Wert `"nein"`, ein falsch geschriebener Wertname oder der falsche Schlüssel;
    `Stop-Process -Name explorer.exe`.
* Jeder Befund nennt seine **Fehlerart**: Parserfehler, Syntaxfehler, Laufzeitfehler, Typfehler, Objekt-/Pipelinefehler,
  Logikfehler, Aufgabenabweichung, Sicherheitswarnung, Kompatibilität 5.1 / 7 oder Stil.
* **Korrekturvorschlag (bitte prüfen)**: Hängt eine Korrektur von der Aufgabe ab oder gibt es mehrere mögliche
  Korrekturen, wird sie nur als Vorschlag gezeigt. Du kannst sie einzeln übernehmen; **Alle … korrigieren** übernimmt
  sie nie von selbst.
* **⚠ Sicherheit**: Steht ein Befund in einer Zeile, die etwas am System ändert (Löschen, Prozesse beenden, Registry,
  Ereignisprotokoll …), steht unter der Lösung ein Sicherheitshinweis: erst mit `-WhatIf` oder im Übungsmodus testen.
  Die Analyse selbst führt nie etwas aus.
* **Schulmodus** (Standard: an) zeigt zusätzliche Stil- und Lernhinweise, z. B. ausgeschriebene
  Befehlsnamen statt Aliasse.
* **Ziel-PowerShell** (Analyse → Ziel-PowerShell): 5.1, 7 oder beide. Bei „5.1“ werden
  7-only-Sprachmittel wie `??`, `?.`, `&&` oder `ForEach-Object -Parallel` gemeldet.

## 5. Korrekturen

Im Tab **Korrekturen** stehen alle Befunde mit automatischer Korrektur.

* Die **Vorschau** zeigt einen Vorher/Nachher-Vergleich (Diff).
* **Diese Korrektur übernehmen** oder mehrere ankreuzen und **Ausgewählte übernehmen** –
  alle Änderungen sind **ein** Rückgängig-Schritt (Strg+Z).
* **Korrigierte Zeile kopieren** legt nur die Zeile in die Zwischenablage.
* **Als korrigierte Kopie speichern** schreibt eine neue Datei (`Name_korrigiert.ps1`).
  Die Originaldatei wird dabei nie überschrieben.
* Jede Korrektur wird vorher geprüft: Würde sie neue Parserfehler erzeugen, wird sie nicht angeboten.
  **Korrekturvorschläge** (siehe Kapitel 4) sind als solche markiert und werden nur übernommen, wenn du sie
  auswählst. In der Konsolenversion übernimmt `fix -y` nur sichere Korrekturen; Vorschläge einer Regel nur mit
  `--rules PSDxxxx`.

Der Code wird nie ohne deine Aktion verändert. **Formatieren** (Strg+Alt+L) übernimmt das
Ergebnis nur, wenn sich dadurch nachweislich nur Leerraum und Einrückung ändern.

## 6. Debuggen

| Aktion | Taste |
|---|---|
| Debuggen starten / Fortsetzen | F5 |
| Ohne Debugger ausführen | Strg+F5 |
| Einzelschritt (in Funktionen hinein) | F11 |
| Prozedurschritt (Funktion als Ganzes) | F10 |
| Rücksprung (aus der Funktion heraus) | Umschalt+F11 |
| Anhalten | Strg+Pause |
| Beenden | Umschalt+F5 |
| Neu starten | Strg+Umschalt+F5 |
| Haltepunkt ein/aus | F9 oder Klick auf den linken Rand |
| Bis zum Cursor ausführen | Strg+F10 |

* Ohne Haltepunkte hält der Debugger in der **ersten Zeile** an.
* Die aktuelle Anweisung ist gelb hinterlegt, ein Pfeil im Rand zeigt die Zeile.
* **Haltepunkt-Arten**: Zeile; **bedingt** (Rechtsklick auf den Haltepunkt → Bedingung, z. B.
  `$i -eq 5`); **Befehl** (Debuggen → Befehls-Haltepunkt, z. B. `Remove-Item`);
  **Variable** (hält an, wenn die Variable geschrieben wird). Haltepunkte können während des
  Laufs geändert werden.
* **Variablen**: Name | Wert | Typ | Bereich. Bereich Lokal / Skript / Global umschaltbar.
  Objekte, Listen und Hashtables lassen sich aufklappen. Seit dem letzten Halt geänderte
  Variablen werden genannt. Automatische Variablen (`$_`, `$PSItem`, `$args` …) sind ein-/ausblendbar.
* Mit der Maus über einer Variable im Editor siehst du ihren aktuellen Wert.
* **Aufrufliste**: Funktion, Ort und Argumente. Doppelklick springt zur Stelle.
* **Überwachung**: Ausdrücke wie `$liste.Count` werden bei jedem Halt neu berechnet –
  aber nur, wenn sie keine Befehle mit Nebenwirkungen enthalten.
* **Eingaben**: Fragt das Skript mit `Read-Host`, `Get-Credential` oder einer Auswahl
  (`PromptForChoice`) nach etwas, erscheint unten eine Eingabezeile.
* **Parameter**: Hat das Skript einen `param()`-Block, fragt ein Fenster die Werte ab
  (Pflichtparameter markiert, Schalter als Häkchen). Die Werte werden pro Tab gemerkt.
* **Arbeitsverzeichnis**: Debuggen → Arbeitsverzeichnis, oder im Startdialog.
* Das Skript läuft in einem eigenen `powershell.exe`-Prozess. Ein hängendes Skript beendest du
  mit **Beenden**; das Zeitlimit beendet es automatisch.

## 7. Ausgabe

* **Ausgabe**: alle Ströme, einzeln ein-/ausblendbar (Ausgabe, Fehler, Warnungen, Ausführlich,
  Debug, Information). Ausführlich/Debug/Information werden nur erfasst, wenn sie unter
  Debuggen → Zusätzliche Ausgabeströme eingeschaltet sind.
* **Fehler**: jeder Laufzeitfehler mit Zeile, Art (abbrechend / nicht abbrechend) und einer
  Erklärung, was er bedeutet und was zu tun ist. Doppelklick springt zur Zeile.
* **Laufstatus**: Ergebnis, Dauer, Exitcode, Anzahl der Fehler, PowerShell-Version, Modus,
  Arbeitsverzeichnis, Startzeit.
* **Erwartet vs. tatsächlich**: „Schätzen“ zeigt eine **geschätzte** Ausgabe ohne Ausführung
  (mit den Annahmen, von denen sie abhängt). Schreibe deine erwartete Ausgabe ins Feld und
  vergleiche sie nach dem Lauf mit der tatsächlichen.

## 8. Lernen

* **Erklären** (F8): das ganze Skript Schritt für Schritt in drei Stufen
  (Einsteiger / Fortgeschritten / Technisch). „Auswahl erklären“ im Kontextmenü.
* **Pipeline**: Zeigt für die Pipeline am Cursor jede Stufe mit Eingabe- und Ausgabetyp
  („Statisch“ = aus dem Code abgeleitet). **Beobachten** führt nur diese Pipeline aus
  (nach Bestätigung) und zeigt, welche Objekte wirklich durch jede Stufe geflossen sind.
* **Hilfe** (F1): Erklärung zum Befehl oder Begriff am Cursor, offline.
* **Befehlsreferenz** (Umschalt+F1): Befehle mit Beschreibung, Parametern, Beispielen;
  Beispiele lassen sich in den Editor einfügen.
* **Beispiele** (Extras › Beispiele): zwei Sammlungen mit zusammen 30 Beispielen und 110 Skripten –
  die *Schulbeispiele* mit absichtlich fehlerhaften Varianten (`*_Fehler1.ps1` …) und die Sammlung
  *Unterricht* mit Lösungen zu **Übungsblatt 04** (Windows PowerShell I), **Übungsblatt 05**
  (Windows PowerShell II) und den Beispielen aus dem **PowerShell Survival Guide** (dort inklusive
  der Tippfehler, die im Handout selbst stecken). Filtern lässt sich nach
  * Suchtext (Titel, Thema, Befehl – auf Wunsch auch im Code, z. B. `Get-NetIPAddress`),
  * Sammlung, Quelle (UE04, UE05, Survival Guide), Thema, Art (Musterlösung / Übung mit Fehlern /
    Verwendung), Stufe (1–3) und Sicherheit (*nur lesend*, *Simulation (-WhatIf)*, *schreibt in
    Testordner*, *ändert das System*, *Netzwerk*, *Endlosschleife* oder „nur sichere“).
  Die Vorschau zeigt den Code, ohne ihn zu öffnen. Beispiele, die etwas verändern würden, stehen nur
  mit `-WhatIf` da oder arbeiten in `%TEMP%\PSDebugger-Uebung`. In der Konsole:
  `PowerShellDebugger-CLI examples Get-Service` listet passende Beispiele.

## 9. Extras

| Werkzeug | Zweck |
|---|---|
| Wildcard-/Regex-Tester | `-like` und `-match` an eigenen Beispielen ausprobieren, mit Erklärung des Musters |
| Sicherer Ausdrucks-Rechner | Ausdrücke wie `5 / 2` oder `'abc'.ToUpper()` auswerten. Befehle mit Nebenwirkungen werden blockiert. Im angehaltenen Debugger wird im Kontext des Skripts gerechnet. |
| Pipeline-Baukasten | Pipelines aus Bausteinen zusammenstellen und den Code übernehmen |
| Objekt-Inspektor | Eigenschaften und Methoden typischer Objekte (Datei, Prozess, Dienst …) nachschlagen |
| Pfad-Helfer | absolute/relative Pfade, Platzhalter, `Join-Path`, `-LiteralPath` verstehen |
| Skripte vergleichen | zwei Fassungen nebeneinander, z. B. Editor gegen gespeicherte Datei |
| Export | Analyse (Text/HTML), Erklärung (Text), Ausführungsprotokoll (Text/HTML) |

## 9a. IDE-Funktionen (wie IntelliJ)

Der Editor arbeitet wie eine IDE. Die Tastenbelegung lässt sich unter **Ansicht › Tastenbelegung**
zwischen **Standard** (Visual Studio / VS Code) und **IntelliJ / JetBrains** umschalten;
**Hilfe › Tastenkürzel** zeigt immer die aktive Belegung.

| Funktion | Standard | IntelliJ |
|---|---|---|
| Überall suchen (Dateien, Symbole, Aktionen) | Umschalt, Umschalt | Umschalt, Umschalt |
| Gehe zu Datei / Symbol / Aktion suchen | Strg+P / Strg+Umschalt+O / Strg+Umschalt+P | Strg+Umschalt+N / Strg+Alt+Umschalt+N / Strg+Umschalt+A |
| Zuletzt verwendete Dateien | Strg+E | Strg+E |
| Gehe zur Deklaration (auch Strg+Klick) | F12 | Strg+B |
| Verwendungen suchen | Umschalt+F12 | Alt+F7 |
| Umbenennen (Variable/Funktion, gültigkeitsbereichsgenau) | F2 | Umschalt+F6 |
| Schnellkorrekturen und Aktionen | Strg+. | Alt+Eingabe |
| Nächster / vorheriger Befund | F4 / Umschalt+F4 | F2 / Umschalt+F2 |
| Zurück / Vorwärts | Alt+← / Alt+→ | Strg+Alt+← / Strg+Alt+→ |
| Auswahl erweitern / verkleinern | Umschalt+Alt+→ / ← | Strg+W / Strg+Umschalt+W |
| Zeile löschen | Strg+Umschalt+K | Strg+Y |
| Zeile/Auswahl duplizieren | Strg+D | Strg+D |
| Zeile verschieben | Alt+Umschalt+↑/↓ | Alt+Umschalt+↑/↓ |
| Code-Vorlagen / Umgeben mit | Strg+J / Strg+Alt+T | Strg+J / Strg+Alt+T |
| Parameter-Info / Hilfe am Cursor | Strg+Umschalt+Leertaste / F1 | Strg+P / F1 |
| Schnelldoku mit Beispielen | Strg+Q | Strg+Q |
| In Dateien suchen | Strg+Umschalt+F | Strg+Umschalt+F |
| Projekt / Struktur / Suchen / TODO | Alt+1 / Alt+7 / Alt+3 / Alt+6 | gleich |
| Einklappen / Ausklappen (alles: +Umschalt) | Strg+Num − / Strg+Num + | gleich |

In der IntelliJ-Belegung folgen auch Ausführen und Debuggen JetBrains: Umschalt+F9 debuggen,
Umschalt+F10 ausführen, F8/F7/Umschalt+F8 Schritt über/hinein/heraus, F9 fortsetzen,
Strg+F8 Haltepunkt, Alt+F9 bis Cursor, Strg+F2 stoppen, Alt+F8 Ausdrucks-Rechner.

* **Projekt** (links): *Datei › Ordner öffnen …* zeigt einen Ordner als Baum. Doppelklick öffnet eine
  Datei – **ausgeführt wird dabei nie etwas**. Kontextmenü: neue Datei, neuer Ordner (bestehende
  Dateien werden nie überschrieben), in diesem Ordner suchen, Pfad kopieren, im Explorer zeigen.
  Löschen und Umbenennen von Dateien gibt es absichtlich nicht.
* **Struktur**: Funktionen, Parameter, Klassen, Methoden und `#region`-Bereiche; Klick springt hin.
* **Editor**: Code-Faltung, Hervorheben aller Vorkommen unter dem Cursor, automatisches Schließen von
  Klammern und Anführungszeichen, Navigationsleiste (Breadcrumbs) unter dem Editor, Fehlerstreifen
  rechts neben der Bildlaufleiste (Klick springt zum Befund).
* **Code-Vorlagen**: Kürzel tippen und Tab drücken, z. B. `func`, `fe`, `if`, `try`, `param`, `fo`,
  `pso`, `switch`, `region` (28 Vorlagen). Strg+J zeigt alle.
* **Umbenennen** ändert nur den Editor-Inhalt (nicht die Datei) in einem einzigen Rückgängig-Schritt.
  Automatische Variablen wie `$_` und Befehle aus Modulen werden nicht umbenannt. Gibt es den neuen
  Namen im selben Gültigkeitsbereich schon, wird vorher nachgefragt.
* **Suchen in Dateien** und **TODO** (unten): Treffer bzw. `TODO`/`FIXME`-Kommentare; Doppelklick öffnet
  die Stelle. Dateien werden dabei nur gelesen.

## 9b. Kurzformen (Aliase) wie gps, gsv, select

PowerShell kennt Kurznamen (Aliase) für viele Befehle, z. B. `gps` = `Get-Process`,
`gsv` = `Get-Service`, `select` = `Select-Object`, `?` / `where` = `Where-Object`,
`%` = `ForEach-Object`, `sort`, `ft`, `fl`, `ls`/`dir`/`gci`. Auch Parameter dürfen abgekürzt werden,
solange die Abkürzung eindeutig ist (`-desc` = `-Descending`, `-f` = `-First`, `-rec` = `-Recurse`).
Das Programm versteht alle diese Kurzformen:

* **Analyse**: Kurzformen sind **keine Fehler**. Tippfehler werden trotzdem gefunden, z. B.
  `gps | select nmae` → „Process hat keine Eigenschaft nmae – gemeint ist wohl Name“. Im **Schulmodus**
  erscheint zusätzlich ein Tipp mit dem ausgeschriebenen Namen; wer Kurzformen benutzen will, schaltet den
  Schulmodus aus (Alt+Eingabe auf einem Alias › „Kurzformen nicht mehr melden“).
* **Vervollständigung** (Strg+Leertaste): `gsv` zeigt „gsv → Get-Service“ (fügt die Kurzform ein) und
  „gsv ⇒ ausschreiben: Get-Service“. Bei Parametern werden auch Parameter-Aliase angeboten
  (`-ea` → `-ErrorAction`).
* **Maus über einem Alias** zeigt, wofür er steht; **F1** öffnet die Hilfe zum vollen Befehl.
* **Code › Kurzformen ausschreiben** schreibt im ganzen Skript alle Aliase und abgekürzten Parameter aus
  (`gps | sort cpu -desc` → `Get-Process | Sort-Object cpu -Descending`), **Code › Befehle in Kurzformen
  umwandeln** macht das Gegenteil für übliche Befehle. Beides ändert nur den Editor-Inhalt in einem
  Rückgängig-Schritt (Strg+Z), nicht die Datei. Funktionen und Aliase, die im Skript selbst definiert sind,
  werden nicht angetastet.
* **Code › Alias-Tabelle** listet alle Aliase von Windows PowerShell 5.1 und PowerShell 7 mit Beschreibung,
  durchsuchbar nach Alias, Befehl oder Text; Enter fügt die Kurzform ein, Umschalt+Enter den vollen Namen.
* Konsole: `aliases gsv`, `expand Skript.ps1` (speichert `Skript_ausgeschrieben.ps1`), `shorten Skript.ps1`
  (speichert `Skript_kurz.ps1`). Das Original wird nie überschrieben.

Hinweis: Manche Aliase gibt es nur in einer Version (z. B. `gwmi` nur in 5.1) oder unter Linux/macOS nicht
(`ls`, `ps`, `sort`). Die Alias-Tabelle zeigt die Version an.

## 9c. Die komplette Microsoft-Dokumentation (offline)

Die offizielle PowerShell-Dokumentation von learn.microsoft.com/powershell ist **vollständig eingebaut** und
funktioniert ohne Internet: 2129 Seiten, also alle Befehle und about_-Themen für Windows PowerShell 5.1,
PowerShell 7.4 und 7.6 sowie alle Lern- und Scripting-Artikel („PowerShell 101“, „Deep dives“, Remoting,
Sicherheit, DSC …). Der Text ist im Original von Microsoft und daher auf **Englisch**.

* Öffnen: **Extras › Microsoft-Dokumentation (offline)** oder **Strg+F1**. Steht der Cursor auf einem Befehl
  (auch einer Kurzform wie `gsv`), geht die passende Seite direkt auf. Auch im Hilfe-Tab gibt es den Knopf
  „Microsoft-Doku“.
* Links: Inhaltsverzeichnis (Lernen & Artikel, Befehle nach Modul, about_-Themen). Oben: Version wählen und
  suchen (Enter öffnet den ersten Treffer; „Volltext“ sucht auch im Seitentext).
* Links zwischen den Seiten funktionieren offline; Zurück/Vor mit Alt+Links/Alt+Rechts.
* Bei Codebeispielen gibt es „Kopieren“ und „In Editor einfügen“. Eingefügter Code wird **nicht** ausgeführt.
* Links ins Internet (z. B. .NET-Klassen) und „Online öffnen …“ öffnen den Browser erst nach einer Rückfrage.
  Bilder sind in der Offline-Kopie nicht enthalten.
* Konsole: `msdoku Get-Service`, `msdoku gsv 7.6`, `msdoku about_Functions`, `msdoku remoting --volltext`.

Quelle: github.com/MicrosoftDocs/PowerShell-Docs, © Microsoft, Lizenz CC BY 4.0 (Stand und Commit stehen unten
im Fenster). Aktualisieren (nur für Entwickler): `pwsh build/msdocs-pack.ps1`.

## 9d. Vorschläge beim Tippen und Schnelldoku (wie in IntelliJ)

Beim Tippen schlägt der Editor automatisch vor, was an dieser Stelle passt. Es wird dabei **nie** etwas
ausgeführt – die Vorschläge kommen aus den Offline-Daten und aus der Analyse des Codes.

* **Nach `| `** (Pipe und Leerzeichen): passende Befehle, die üblichen Pipeline-Befehle (`Where-Object`,
  `Select-Object`, `Sort-Object` …) stehen oben. Sonst erscheinen Befehle ab zwei Buchstaben.
* **Nach einem Befehl:** z. B. `Get-Service | select ` zeigt die **Eigenschaften** der Objekte, die durch die
  Pipe kommen (Status, Name, DisplayName …). Das gilt auch für `Sort-Object`, `Where-Object`, `Group-Object`,
  `Format-Table` usw. Nach einem Komma (`select Name, `) kommen die übrigen Eigenschaften, ohne die schon genannten.
* **Nach `-`:** die Parameter genau dieses Befehls, die an dieser Stelle noch passen: schon benutzte fehlen, ebenso
  solche, die sich mit ihnen nicht kombinieren lassen (nach `-Path` kein `-LiteralPath`). Beim Tippen ausgeblendet:
  Parameter anderer Laufwerkstypen (`-CodeSigningCert` …) und selten gebrauchte wie `-OutBuffer` – die erscheinen
  ab zwei getippten Buchstaben ihres Namens oder mit Strg+Leertaste. Wählt man einen Parameter, der
  einen Wert braucht, kommen gleich die möglichen Werte (`-ErrorAction ` → Stop, Continue …;
  `-Encoding ` → UTF8 …).
* **Nach `$`:** zuerst die Variablen deines Skripts (schon beim bloßen `$`, sobald das Skript eigene Variablen
  hat), dann die eingebauten wie `$PID`, `$HOME`, `$PSScriptRoot`, `$PSVersionTable`, `$ErrorActionPreference`
  oder `$env:USERNAME`, jeweils mit kurzer Erklärung (`$IsWindows` & Co. sind als „nur PowerShell 7“ markiert).
  Bei deinen eigenen Variablen steht der Typ dabei (`$radius   Double`) und in der Info-Zeile, in welcher Zeile
  sie ihren Wert bekommen haben. Der Typ wird auch aus Rechnungen erkannt: `$umfang = 2*$pi*$radius` ist eine
  Kommazahl, `3 + 4` eine ganze Zahl, `[Math]::Round(…)` wieder eine Kommazahl.
* **Nach `[`:** die üblichen Typen (`[Math]`, `[int]`, `[string]`, `[datetime]`, `[IO.Path]`, `[Parameter]` …)
  mit kurzer Erklärung, ab dem ersten Buchstaben. Ein Index wie `$liste[0]` zählt nicht.
* **Nach `[Math]::`:** die Rechenfunktionen und Konstanten von `[Math]` (`Round`, `Floor`, `Ceiling`, `Sqrt`,
  `Pow`, `Abs`, `Max`, `Min`, `PI`, `E` …). Die Info-Zeile erklärt sie auf Deutsch mit Beispiel und zeigt die
  möglichen Aufrufe (`[Math]::Round(double value, int digits)  → double`). Bei `Round` steht auch die Falle mit
  `,5` dabei (2.5 → 2). Was es nur in PowerShell 7 gibt (z. B. `Clamp`), ist markiert. Das geht genauso für
  andere Typen: `[string]::`, `[datetime]::`, `[IO.Path]::`, `[Environment]::`, `[Convert]::` …
* **Nach `[Random]::`** kommt auch `new` (z. B. `$zufall = [Random]::new()`), danach bei `$zufall.` die Methoden
  `Next` und `NextDouble` – mit dem Hinweis, dass bei `Next(1, 11)` die 11 nicht enthalten ist. Werte wie bei
  `Write-Host -ForegroundColor ` (Red, Green, Yellow …) werden ebenfalls angeboten.
* **Nach `$_.`, `$PSItem.` oder `$variable.`:** Eigenschaften (○) und Methoden (◆) des Objekts, soweit der
  Typ bekannt ist.
* Beim Tippen zeigt die Liste nur Einträge, die mit dem Getippten **anfangen**, und schließt sich von selbst,
  sobald nichts mehr passt – ein normales Wort wird nie unterbrochen. Parameter an der Stelle eines Werts gibt
  es nur nach `-` oder mit **Strg+Leertaste** (die zeigt auch Einträge, die das Getippte nur enthalten).
* Die Liste nimmt dem Editor nie den Fokus: einfach weitertippen. **Tab** fügt den markierten Eintrag ein,
  **↑/↓** wählen, **Esc** schließt. **Enter** ist immer eine normale neue Zeile.
* Oben in der Liste steht **„📖 Beispiele & Doku: Befehl“** – das öffnet die Schnelldoku, fügt nichts ein.
* In der Liste: **F1** öffnet die Microsoft-Doku zum markierten Befehl, **Strg+Q** die Schnelldoku.
* **Schnelldoku (Strg+Q)** auf einem Befehl im Code – oder einfach die Maus darüber halten: Kurzbeschreibung,
  Syntax und die ersten Beispiele aus der Microsoft-Doku mit „Einfügen“ und „Kopieren“. Knöpfe „📖
  Microsoft-Doku öffnen“ und „Alle Beispiele“. Esc schließt. „Einfügen“ setzt das Beispiel in eine neue
  Zeile, **ausgeführt wird nichts**.
* Ausschalten: **Ansicht › Vorschläge automatisch beim Tippen**. Strg+Leertaste zeigt die Vorschläge dann
  weiterhin von Hand.

Grenzen: Eigenschaften werden nur vorgeschlagen, wenn der Typ ohne Ausführen erkennbar ist (z. B. aus dem
Befehl am Anfang der Pipeline). Bei eigenen Funktionen oder unbekannten Objekten kommen nur Parameter.

## 9e. Schnell scrollen mit der mittleren Maustaste

Wie im Browser: **Mausrad einmal drücken** (Mittelklick) im Editor, in der Microsoft-Doku, in Listen oder in der
Ausgabe. Es erscheint ein kleiner Kreis mit Pfeilen. Jetzt die Maus nach oben oder unten bewegen – je weiter vom
Kreis weg, desto schneller läuft der Text. Beenden: beliebiger Klick, Esc, eine Taste oder das Mausrad drehen.
Man kann die mittlere Taste auch **gedrückt halten und ziehen**; beim Loslassen hört es auf.
Es wird nur die Ansicht bewegt – Text, Cursor und Auswahl bleiben, ausgeführt wird nichts.
Ausschalten: **Ansicht › Mittelklick-Autoscroll**.

## 9f. Debugger-Extras, Tests und Lernfunktionen

**Werte im Code** – Hält der Debugger an, stehen die aktuellen Werte grau hinter den Zeilen, z. B.
`$summe = 6   $i = 3`. Aus: **Debuggen › Werte im Code anzeigen**.

**Verlauf (Schritt zurück)** – Jeder Halt beim schrittweisen Ausführen wird im Tab **Verlauf** gespeichert
(Zeile, Anweisung, Variablen). Mit ◀ / ▶ springt man zu früheren Schritten zurück und sieht, welche Variablen
sich geändert haben (● geändert, + neu). Das ist eine **Aufzeichnung**: Der Code läuft dabei nicht rückwärts.

**Zeilen-Abdeckung** – **Debuggen › Zeilen-Abdeckung aufzeichnen** einschalten und ausführen: grün = Zeile lief
(mit „× Anzahl“), rot = lief nie. Praktisch, um zu sehen, welcher `if`-Zweig nie dran war. Bei großen Schleifen
wird das Skript damit langsamer.

**Interaktive Konsole** – **Extras › Konsole (interaktiv)**: Befehle einzeln eingeben, Enter führt aus,
↑/↓ holt frühere Befehle. Variablen bleiben erhalten, bis man „Neu starten“ klickt. Standardmäßig im
**Übungsmodus** (Übungsordner, gefährliche Befehle simuliert). Code mit Syntaxfehlern wird nicht ausgeführt,
bei Sicherheitswarnungen wird vorher gefragt. Auch der Übungsmodus ist **keine Sandbox**.

**Pester-Tests** – In Dateien mit `Describe`/`It` erscheint links ein ▶. Klick darauf: diesen Test ausführen,
debuggen oder alle Tests ausführen. Ergebnisse im Tab **Tests** (✔/✖, Dauer, Fehlermeldung; Doppelklick springt
zur Zeile), am Rand werden die ▶ zu ✔ oder ✖. Pester 6.3 ist mitgeliefert, nichts wird heruntergeladen.

**PSScriptAnalyzer** – **Analyse › Mit PSScriptAnalyzer prüfen** prüft zusätzlich mit dem offiziellen
Microsoft-Prüfprogramm (1.25, mitgeliefert). Die Funde erscheinen mit Quelle „PSScriptAnalyzer“ in der normalen
Liste, viele mit Ein-Klick-Korrektur. Geprüft wird eine Kopie im Temp-Ordner, das Skript wird nicht ausgeführt.

**Übungen mit Kontrolle** – Unter **Extras › Beispiele** bei einer fehlerhaften Datei auf **Als Übung öffnen**
klicken. Es öffnet sich eine **Kopie** (die Beispieldatei bleibt unverändert) und rechts der Tab **Übung**:
* **Lösung prüfen** – sagt, wie viele der eingebauten Fehler schon behoben sind und ob neue dazugekommen sind.
* **Tipp** – jeder Klick verrät mehr: erst die Zeile, dann was falsch ist, dann wie man es behebt, zuletzt den
  richtigen Code.
* **Musterlösung** und **Neu anfangen**. Gelöste Übungen werden gemerkt.
Geprüft wird nur mit der statischen Analyse – sie erkennt die bekannten Fehler der Übung, aber nicht, ob das
Skript genau das tut, was die Aufgabe verlangt.

**Quiz** – **Extras › Quiz: Befehle & Kurzformen**: Lernkarten mit vier Antworten („Wofür steht `gci`?“,
„Welcher Alias gehört zu `Get-Process`?“, „Welcher Befehl passt zur Beschreibung?“). Tasten 1–4 antworten.
Richtig beantwortete Karten kommen seltener dran (Lernkartei mit 5 Fächern), falsche sofort wieder.

**Eigene Vorlagen** – **Extras › Code-Vorlagen verwalten**: eigene Kürzel anlegen, die mit Tab aufgeklappt
werden (`$END$` = Cursor, `$SELECTION$` = markierter Text). Ist vorher Code markiert, wird er als neue Vorlage
vorgeschlagen. Eingebaute Vorlagen lassen sich kopieren und anpassen. Gespeichert in `templates.json` im
Benutzerordner.

**PDF-Export** – **Datei › Exportieren › Analyse als PDF / Laufprotokoll als PDF**. Das PDF wird im Programm
selbst erzeugt (keine Zusatzsoftware, kein Internet).

## 9g. Verlauf, Logpoints, Tabellen, Lernpfad und mehr

**Lokaler Verlauf** – Bei jedem Speichern legt das Programm eine Kopie der Datei im Benutzerordner ab
(`LocalHistory`, nur auf diesem PC; höchstens 100 Versionen bzw. 30 Tage je Datei, die neuesten 10 bleiben immer).
Vor dem ersten Speichern einer vorhandenen Datei wird auch das **Original** gesichert. **Datei › Lokaler Verlauf …**
zeigt alle Versionen mit +/−-Zeilen und Unterschied zum Editor. **Diese Version in den Editor holen** ändert nur den
Editor (Strg+Z macht es rückgängig) – die Datei wird erst beim Speichern überschrieben.

**Logpoints** – Rechtsklick auf einen Haltepunkt › **In Logpoint umwandeln** (oder **Logpoint hinzufügen**):
Statt anzuhalten schreibt das Skript eine Nachricht in die Ausgabe, z. B. `◆ [Zeile 2] Runde 3`. Variablen wie `$i`
oder `$($x.Name)` werden eingesetzt, eine Bedingung ist möglich. Im Rand als ◆ zu sehen.

**Neu starten bis zum Cursor** (Strg+Umschalt+F10) – PowerShell kann die **nächste Anweisung nicht direkt
festlegen** (das gibt es dort nicht). Stattdessen startet das Skript neu und hält an der Cursorzeile an. Alles davor
läuft dabei noch einmal – auch Befehle, die etwas ändern.

**Out-GridView als Tabelle** – `… | Out-GridView` öffnet im Programm ein Tabellenfenster (sortieren per Klick auf
die Spalte, Filterfeld). Mit `-PassThru` (oder `-OutputMode Single/Multiple`) erscheint die Tabelle mit **OK** und
**Abbrechen**: Zeilen auswählen (Strg/Umschalt für mehrere) und mit OK bestätigen – nur diese Zeilen gehen an den
nächsten Befehl. Folgt `| Remove-Item`, wird also genau das gelöscht, was du ausgewählt hast; **Abbrechen** gibt nichts
weiter. Das gilt im echten und im Übungsmodus. Die Konsolenversion zeigt eine nummerierte Liste und fragt nach den
Nummern (`1,3` oder `2-4`). Höchstens 10 000 Zeilen und 30 Spalten werden angezeigt.

**Lernpfad** – **Extras › Lernpfad …**: 12 Lektionen von „Erste Schritte“ bis „Überwachung“. Jede Lektion hat
Themen zum Lesen (öffnen die Referenz), oft ein Beispiel und Übungen mit Kontrolle. **Weiter lernen** springt zur
ersten unfertigen Lektion. Der Fortschritt bleibt auf diesem PC.

**Meine häufigsten Fehler** – **Extras › Meine häufigsten Fehler …**: zählt beim Speichern und bei **Analysieren**,
welche Fehler und Warnungen in **deinen** Skripten vorkommen (jeder höchstens einmal pro Skript und Tag; Übungen und
mitgelieferte Beispiele zählen nicht). Zu jedem Fehler gibt es **Erklärung** und **Üben** (passende Übung). Die Daten
(`mistake-stats.json`) bleiben auf dem PC; abschaltbar im Fenster, **Zurücksetzen** löscht sie.

**Spickzettel** – **Hilfe › Spickzettel als PDF speichern …**: die wichtigsten Befehle und Regeln auf wenigen Seiten
zum Ausdrucken, in der eingestellten Sprache.

**Präsentationsmodus** – **Ansicht › Präsentationsmodus**: alles 30 % größer, und gedrückte Tastenkürzel werden
groß eingeblendet (z. B. „F9   Haltepunkt umschalten“) – für Beamer und Bildschirmaufnahmen.

**Parameter-Profile** – Im Parameter-Fenster eines gespeicherten Skripts: **Als Profil speichern …** merkt sich die
Werte unter einem Namen (z. B. „Test“), die Liste **Profil** füllt sie wieder ein. Gespeichert unverschlüsselt in
`param-profiles.json`; geheime Werte (SecureString, PSCredential, Namen wie Passwort/Token) werden **nicht**
gespeichert.

**Neues PowerShell-Modul** – **Datei › Neues PowerShell-Modul …** legt in einem **neuen** Ordner ein Modul an:
Manifest (`.psd1`), Modul (`.psm1`, lädt `Public\` und `Private\`), eine Beispielfunktion, einen Pester-Test und
eine README. Vorhandene Ordner werden nie überschrieben. Danach ist der Ordner als Projekt geöffnet; **Debuggen ›
Tests ausführen** prüft das Modul.

## 9h. Hilfen für Tests und Abgaben (offline)

**Abgabe-Check** – **Analyse › Abgabe-Check …** (Strg+Umschalt+F7) prüft das aktuelle Skript vor der Abgabe und
zeigt eine Liste mit ✔ (in Ordnung), ⚠ (prüfen) und ✖ (muss behoben werden):

| Punkt | Was geprüft wird | Knopf |
|---|---|---|
| Syntax | keine Syntaxfehler | In der Analyse zeigen |
| Windows PowerShell 5.1 | nichts, was nur PowerShell 7 kennt (z. B. `??`, `? :`) | In der Analyse zeigen |
| Analyse | keine Fehler und Warnungen | In der Analyse zeigen |
| Kurzformen | keine Aliase (`gci`, `?`) und keine abgekürzten Parameter | **Ausschreiben** |
| Kommentar-Kopf | Name, Datum und Aufgabe am Anfang, keine offenen Platzhalter `<…>` | **Kopf einfügen** |
| Parameter | jeder Parameter hat einen Typ (`[string]$Pfad`) | – |
| Feste Pfade | kein `C:\Users\Name\…` (besser `$env:USERPROFILE`, `[Environment]::GetFolderPath('Desktop')`) | – |
| Kodierung | Umlaute nur mit UTF-8 **mit BOM** (sonst zeigt 5.1 „GrÃ¶ÃŸe“) | **Als UTF-8 mit BOM speichern** |
| Gespeichert | Datei gespeichert, keine offenen Änderungen | **Speichern** |
| Ausprobiert | seit der letzten Änderung ausgeführt, ohne Fehler | **Ausführen …** (normaler Start mit Rückfrage) |

Jeder Knopf ändert nur den Editor in einem Schritt (Strg+Z) bzw. speichert, wenn er so heißt. **Erneut prüfen**
nach eigenen Änderungen. Wichtig: Der Check prüft nur Formales. Ob die Aufgabe gelöst ist, kann er nicht beurteilen,
und kein Prüfprogramm kann garantieren, dass ein Skript sicher ist.

**Automatisch sichern** – Alle 30 Sekunden werden ungespeicherte Texte im Datenordner des Programms gesichert
(`AutoSave`, nur auf diesem PC; **nie** in die Skriptdatei selbst). Beim normalen Beenden werden die Sicherungen
gelöscht. Stürzt das Programm ab oder geht der PC aus, fragt der nächste Start: **Ja** öffnet die Texte als
ungespeicherte Tabs (bei vorhandener Datei: Strg+Z zeigt den gespeicherten Stand; die Datei ändert sich erst beim
Speichern), **Nein** löscht die Sicherungen, **Abbrechen** fragt beim nächsten Start wieder. Abschaltbar unter
**Datei › Automatisch sichern (alle 30 s)**.

**Testdaten-Ordner** – **Extras › Testdaten-Ordner …** erstellt per Klick einen Wegwerf-Ordner im Temp-Ordner des
Programms mit Beispieldateien: Größen von 12 KB bis 12 MB, verschiedene Datumswerte und Endungen, `Benutzer.csv`
(Komma) und `Noten.csv` (Semikolon), `Produkte.json`, `Konfiguration.xml`, Logdateien, Namen mit Leerzeichen und
Umlauten, eine versteckte und eine schreibgeschützte Datei, Duplikate, `.tmp`-Dateien und ein leerer Ordner.
Knöpfe: **$Ordner = '…' einfügen**, **Im Explorer öffnen**, **Pfad kopieren**, **Neu befüllen** (nach Verschieben
oder Löschen alles wiederherstellen), **Neuer Ordner**, **Löschen**. Gelöscht oder neu befüllt werden nur Ordner,
die hier erstellt wurden. Hinweis: Im Übungsmodus dürfen Skripte nur im eigenen Übungsordner etwas ändern – zum
Verändern der Testdaten normal ausführen (mit Bestätigung); Lesen geht in beiden Modi.

**Wie mache ich …?** – **Extras › Wie mache ich …?** (Strg+Umschalt+H): Aufgabe in eigenen Worten eintippen,
z. B. „Dateien größer als 1 MB“, „CSV einlesen“, „Fotos nach Jahr sortieren“, „Zahl abfragen“ oder auf Englisch
„files bigger than 1MB“, „Schaltjahr“, „hex in binär“, „zufällige Datei“, „Wochentag“, „Balken mit Farbe“ oder
„Out-GridView auswählen“. Gesucht wird offline in 124 Rezepten, in allen Beispielen der Referenz und im
Spickzettel; Umlaute, Mehrzahl und ähnliche Wörter (Ordner/Verzeichnis/folder) werden erkannt. **Im Skript
einfügen** setzt den Code an der Cursor-Position ein (ein Schritt, Strg+Z) – ausgeführt wird nichts. Gibt es einen
Testdaten-Ordner, zeigen die Beispielpfade gleich auf ihn. Ist im Editor ein Wort markiert, wird danach gesucht.

## 10. Konsolenprogramm (CLI)

Ohne Argumente startet ein Menü. Beispiele:

```
PowerShellDebugger-CLI analyze Skript.ps1
PowerShellDebugger-CLI explain Skript.ps1 --level beginner
PowerShellDebugger-CLI fix Skript.ps1 --out Skript_korrigiert.ps1
PowerShellDebugger-CLI debug Skript.ps1 --break 12 --practice
PowerShellDebugger-CLI run Skript.ps1 --engine 5.1 -- -Name Wert -Schalter
PowerShellDebugger-CLI help Get-ChildItem
PowerShellDebugger-CLI aliases gsv
PowerShellDebugger-CLI msdoku Get-Service 7.6
PowerShellDebugger-CLI expand Skript.ps1 --out Skript_lang.ps1
PowerShellDebugger-CLI regex '^\d{4}$' 2024 24
PowerShellDebugger-CLI engines
PowerShellDebugger-CLI scan .\Skripte --html bericht.html     # ganzen Ordner prüfen, Bericht als HTML
PowerShellDebugger-CLI watch .\Skripte                        # bei jedem Speichern neu prüfen
PowerShellDebugger-CLI error fehler.txt --script Skript.ps1   # kopierte rote Fehlermeldung erklären
PowerShellDebugger-CLI rules PSD2002                          # eine Regel nachschlagen
```

**Neu in 1.2:** `scan` prüft alle Skripte eines Ordners und schreibt auf Wunsch Berichte für Build-Server
(SARIF für GitHub Code Scanning, JUnit-XML, HTML); `watch` prüft bei jedem Speichern neu; `error` erklärt eine
kopierte Fehlermeldung (Windows PowerShell 5.1 deutsch/englisch und PowerShell 7) – in der Oberfläche unter
**Extras › Fehlermeldung erklären …**; `rules` zeigt alle Regeln. Details: [CI-INTEGRATION.md](CI-INTEGRATION.md).

In der Oberfläche prüft **Analyse › Ganzen Ordner analysieren …** alle Skripte eines Ordners: Die Befunde stehen
im Reiter „Suchen“, nach Dateien geordnet; ein Doppelklick öffnet die Datei an der Zeile. **Analyse ›
Ordnerbericht speichern (HTML) …** speichert das Ergebnis als eigenständige HTML-Seite. Ist im Editor ein Skript
geöffnet, zeigt **Fehlermeldung erklären** zu einer Meldung aus genau diesem Skript (gleicher Dateiname) auch die
Befunde der statischen Analyse in der gemeldeten Zeile.

`--json` liefert maschinenlesbare Ausgabe; `--en` schaltet auf Englisch. Exitcodes:
0 = ok, 1 = Befunde / Syntaxfehler, 2 = Bedienfehler, 3 = Ausführung fehlgeschlagen.
Ohne Konsole (umgeleitete Eingabe) braucht eine echte Ausführung `--yes` oder `--practice`.

## 11. Probleme lösen

| Meldung | Bedeutung |
|---|---|
| „PowerShell konnte nicht gestartet werden“ | Mögliche Ursachen: AppLocker, WDAC (Anwendungssteuerung) oder der eingeschränkte Sprachmodus blockieren PowerShell oder die Datei `Worker\PSDebugger.Worker.dll`. Das Programm ändert keine Sicherheitseinstellungen. Analyse und Erklärungen funktionieren weiter. |
| „Die Ausführung wurde blockiert“ / Ausführungsrichtlinie | Die Execution Policy verbietet das Skript (auf neuen Windows-11-PCs steht sie ab Werk auf `Restricted`). Das Programm umgeht sie nie von selbst. Du kannst es selbst einrichten: **`Ausfuehrung-einrichten.cmd`** neben dem Programm doppelklicken (siehe 11a). Setzt eine Gruppenrichtlinie der Schule/Firma die Richtlinie, kläre es mit der Administration. |
| Umlaute falsch dargestellt | Die Datei ist UTF-8 ohne BOM. Der gelbe Hinweis bietet „Mit BOM speichern“ an. |
| Debugger hält nicht an | Ist die Zeile ausführbar (keine Leer- oder Kommentarzeile)? Ist der Haltepunkt aktiviert (gefüllter Kreis)? |

Weitere Grenzen: [LIMITATIONS.md](LIMITATIONS.md).

## 11a. Ausführen und Debuggen ohne Administratorrechte einrichten

Auf einem frisch installierten Windows-PC dürfen ab Werk keine Skriptdateien laufen (Richtlinie
`Restricted`). Analysieren und Erklären funktionieren trotzdem; nur Ausführen und Debuggen werden blockiert.
Neben dem Programm liegt deshalb **`Ausfuehrung-einrichten.cmd`** (in jeder ZIP). Doppelklick darauf:

1. Es zeigt die aktuelle Ausführungsrichtlinie (Windows PowerShell 5.1 und, falls installiert, PowerShell 7)
   und fragt, ob sie **nur für deinen Benutzer** auf `RemoteSigned` gesetzt werden soll
   (`Set-ExecutionPolicy -Scope CurrentUser`). Das braucht **keine Administratorrechte** und ändert nichts
   für andere Benutzer. `RemoteSigned` heißt: eigene Skripte dürfen laufen, aus dem Internet geladene nur,
   wenn sie signiert oder freigegeben sind.
2. Es fragt, ob die Markierung „aus dem Internet“ von den **Dateien dieses Programms** entfernt werden soll
   (sonst würden z. B. die Beispielskripte blockiert). Andere Dateien werden nicht angetastet.
3. Es prüft mit einem kleinen Testskript in `%TEMP%`, ob Skripte jetzt laufen, und löscht es wieder.

Jede Änderung wird vorher angezeigt und erst nach **J** gemacht. Das Skript fordert nie Administratorrechte an,
ändert nie die Einstellung für den ganzen PC und setzt nie dauerhaft `Unrestricted` oder `Bypass`. Wird die
Richtlinie per Gruppenrichtlinie vorgegeben oder läuft PowerShell im eingeschränkten Sprachmodus
(AppLocker/WDAC), meldet es das und ändert nichts.

* Nur prüfen: `Ausfuehrung-einrichten.cmd -Pruefen`
* Rückgängig machen: `Ausfuehrung-einrichten.cmd -Rueckgaengig`

Das `-ExecutionPolicy Bypass` in der `.cmd`-Datei gilt nur für den einen PowerShell-Prozess, der das
Einrichtungsskript startet – sonst könnte es auf einem PC mit `Restricted` gar nicht laufen.
Skripte, die Dienste steuern oder `HKLM:` ändern, brauchen weiterhin Administratorrechte – das liegt am Skript.

## 12. Aus dem Quellcode bauen

Voraussetzung: .NET 8 SDK. Im Repository:

```
dotnet test tests/PSDebugger.Tests          # Tests
.\build\package.ps1                         # portables ZIP in .\dist
.\build\acceptance-windows.ps1              # automatische Abnahmeprüfung (Windows)
```

## 13. Datenschutz

Es werden keine Daten gesendet – weder Code noch Telemetrie noch Fehlerberichte. Absturzprotokolle
liegen lokal im Ordner `Logs` der Benutzerdaten.
