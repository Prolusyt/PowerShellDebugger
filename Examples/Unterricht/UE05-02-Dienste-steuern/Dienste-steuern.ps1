# Dienste-steuern.ps1
# Quelle: Übungsblatt 05, Aufgabe 5-7
#
# SICHERHEIT: Stop-Service und Restart-Service stehen hier nur mit -WhatIf.
# Die Druckwarteschlange (Spooler) wird von diesem Programm nie automatisch
# gestartet, gestoppt oder neu gestartet.
# Get-MyService.ps1 selbst steht in Schulbeispiele\01-Get-MyService.

param(
    [string]$Familienname = "Mustermann"
)

# --- (5) Alias für ein Skript ---
# Set-Alias -Name "gms$Familienname" -Value "C:\Pfad\zu\Get-MyService.ps1"
# Hier ein Alias auf Get-Service, damit das Beispiel ohne weitere Datei läuft:
Set-Alias -Name "gms$Familienname" -Value Get-Service
Get-Alias -Name "gms$Familienname"

# --- (6) Alle Dienste mit "pool" im Namen stoppen (nur Simulation) ---
Get-Service -Name *pool* | Stop-Service -WhatIf

# --- (7) Auswahl im Fenster, danach Neustart (nur Simulation) ---
# Out-GridView gibt es in Windows PowerShell 5.1.
Get-Service -Name *po* |
    Out-GridView -Title "Service-Starter von $Familienname" -PassThru |
    Restart-Service -WhatIf
