# ÜBUNG: Dieses Skript enthält absichtlich Fehler. Finde sie mit dem Debugger.
# Verwendung_Fehler1.ps1
# Zeigt, wie man Get-MyService.ps1 bequem über einen Alias aufruft.
#
# Hinweis: Hier werden absichtlich ein Alias (gms) und die kurze Schreibweise
# ohne Parameternamen verwendet - genau das ist das Thema dieses Beispiels.

# 1. Alias anlegen: "gms" steht ab jetzt für unser Skript.
#    $PSScriptRoot ist der Ordner, in dem dieses Skript liegt.
#    Der Alias gilt nur, solange dieses Skript läuft. Gibst du die Zeile direkt
#    in der Konsole ein, gilt er bis zum Schließen der PowerShell.
Set-Alias -Name gms -Value "$PSScriptRoot\Get-MyService.ps1"

# 2. Dienste suchen, deren Name "pool" enthält (z. B. "Spooler" = Druckwarteschlange)
Write-Host "=== gms pool ===" -ForegroundColor Cyan
gms pool

# 3. Kürzerer Suchtext -> mehr Treffer
Write-Host "=== gms po ===" -ForegroundColor Cyan
gms po

# 4. Dienst in einem Fenster auswählen und (nur zum Schein) neu starten.
#    Out-GridView -PassThru: Du wählst im Fenster einen oder mehrere Dienste aus
#    und klickst auf "OK". Nur die ausgewählten Dienste gehen weiter in die Pipeline.
#
#    -WhatIf bedeutet: "Was würde passieren?" - der Dienst wird NICHT neu gestartet,
#    PowerShell zeigt nur an, was es tun würde.
#    Wenn du -WhatIf entfernst, wird der Dienst WIRKLICH neu gestartet.
#    Dafür brauchst du Administratorrechte (PowerShell ISE "Als Administrator ausführen"),
#    und der Dienst ist kurz nicht verfügbar (beim Spooler: Drucken geht kurz nicht).
Write-Host "=== Auswahlfenster (Restart-Service mit -WhatIf) ===" -ForegroundColor Cyan
gms pool | Format-Table -Property Name, Status | Out-GridView -PassThru -Title "Service-Starter" | Restart-Service -WhatIf
