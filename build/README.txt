PowerShell Debugger & Lern-Toolkit / Learning Toolkit
=====================================================

DEUTSCH
-------
1. ZIP-Datei vollständig entpacken (nicht direkt aus dem ZIP starten).
   Tipp: Vor dem Entpacken Rechtsklick auf die ZIP-Datei > Eigenschaften > "Zulassen",
   falls Windows die Datei als "aus dem Internet" markiert hat.
2. PowerShellDebugger.exe starten (grafische Oberfläche)
   oder PowerShellDebugger-CLI.exe (Konsole, mit Menü).
3. Es ist keine Installation und keine Internetverbindung nötig. Es werden keine Daten hochgeladen.
   (Es gibt das Programm auch als einzelne Datei: PowerShellDebugger-<Version>-win-x64.exe –
   sie enthält alles und entpackt sich beim ersten Start nach %TEMP%\.net\.)

Geöffnete, eingefügte oder hineingezogene Skripte werden NIE automatisch ausgeführt.
Standard ist "Nur Analyse". Ausführen erst nach ausdrücklicher Bestätigung.
Der Übungsmodus ist KEINE Sandbox.

Portabler Modus: Einen leeren Ordner "UserData" neben PowerShellDebugger.exe anlegen –
dann werden Einstellungen dort statt in %LOCALAPPDATA%\PowerShellDebugger gespeichert.

Handbuch: Documentation\Benutzerhandbuch-de.md
Grenzen:  Documentation\LIMITATIONS.md

ENGLISH
-------
1. Extract the whole ZIP file (do not run from inside the ZIP).
   If Windows marked the ZIP as downloaded, right-click it > Properties > "Unblock" first.
2. Start PowerShellDebugger.exe (GUI) or PowerShellDebugger-CLI.exe (console, with menu).
3. No installation and no internet connection required. Nothing is uploaded.
   (The program is also available as one file: PowerShellDebugger-<version>-win-x64.exe -
   it contains everything and unpacks itself to %TEMP%\.net\ on the first start.)

Opened, pasted or dropped scripts are NEVER executed automatically.
The default mode is "Analysis only". Running requires explicit confirmation.
Practice mode is NOT a sandbox.

Portable mode: create an empty folder "UserData" next to PowerShellDebugger.exe to keep the
settings there instead of %LOCALAPPDATA%\PowerShellDebugger.

Guide:       Documentation\UserGuide-en.md
Limitations: Documentation\LIMITATIONS.md
