# A – Set-HiddenFiles.ps1 (FEHLERHAFT)
# Aufgabe: Versteckte Dateien im Windows Explorer anzeigen oder ausblenden.
#   0 oder kein Parameter: aktuellen Wert anzeigen.
#   1: versteckte Dateien anzeigen.
#   2: versteckte Dateien ausblenden.
#
# Diese Version enthält absichtlich zwei typische Anfängerfehler in den Bedingungen.
# Finde sie mit der Analyse – und überlege, was bei .\Set-HiddenFiles_Fehler1.ps1 5 passieren würde.
# Achtung: Das Skript startet den Windows Explorer neu.

param(
    [int]$mode = 0
)

$regPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"

if ($mode = 0) {
    $hidden = (Get-ItemProperty -Path $regPath -Name Hidden).Hidden

    Write-Host "Aktueller Wert: $hidden"
}
elseif ($mode -eq 1 -or 2) {

    Set-ItemProperty -Path $regPath -Name Hidden -Value $mode

    Get-Process -Name explorer | Stop-Process -Force

    Start-Sleep -Seconds 1

    Start-Process explorer.exe

    Write-Host "Neuer Wert: $mode"
}
else {
    Write-Host "Bitte 0, 1 oder 2 verwenden."
}
