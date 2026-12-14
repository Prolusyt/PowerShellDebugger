# A – Set-HiddenFiles.ps1
# Aufgabe: Versteckte Dateien im Windows Explorer anzeigen oder ausblenden.
#   0 oder kein Parameter: aktuellen Wert anzeigen.
#   1: versteckte Dateien anzeigen.
#   2: versteckte Dateien ausblenden.
#
# Testen:
#   .\Set-HiddenFiles.ps1
#   .\Set-HiddenFiles.ps1 0
#   .\Set-HiddenFiles.ps1 1
#   .\Set-HiddenFiles.ps1 2
#
# Achtung: Das Skript startet den Windows Explorer neu. Offene Explorer-Fenster können dadurch geschlossen werden.
# Betroffen ist nur dein Benutzerkonto (HKCU), Administratorrechte sind nicht nötig.

param(
    [int]$mode = 0
)

$regPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"

if ($mode -eq 0) {
    $hidden = (Get-ItemProperty -Path $regPath -Name Hidden).Hidden

    Write-Host "Aktueller Wert: $hidden"
}
elseif ($mode -eq 1 -or $mode -eq 2) {

    Set-ItemProperty -Path $regPath -Name Hidden -Value $mode

    Get-Process -Name explorer | Stop-Process -Force

    Start-Sleep -Seconds 1

    Start-Process explorer.exe

    Write-Host "Neuer Wert: $mode"
}
else {
    Write-Host "Bitte 0, 1 oder 2 verwenden."
}
