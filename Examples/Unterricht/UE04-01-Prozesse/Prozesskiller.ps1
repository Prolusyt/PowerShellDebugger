# Prozesskiller.ps1
# Quelle: Übungsblatt 04, Aufgabe 1 h (Out-GridView -PassThru und Stop-Process)
#
# Out-GridView zeigt die Prozesse in einem Fenster. Mit Strg+Klick auswählen und OK drücken:
# die ausgewählten Objekte gehen weiter an Stop-Process.
# SICHERHEIT: Stop-Process hat hier -WhatIf - es wird nur angezeigt, was beendet WÜRDE.
# Erst wenn du -WhatIf bewusst entfernst, werden Prozesse wirklich beendet.
#
# Fragen aus der Übung:
#   i.   Out-GridView ist ein Fenster: man kann filtern und durch Klick auf eine Spalte sortieren.
#   iii. Alias ermitteln:  Get-Alias -Definition Out-GridView   ->  ogv
#   iv.  -PassThru gibt die ausgewählten Zeilen an die Pipeline weiter.
# Out-GridView gibt es in Windows PowerShell 5.1; in PowerShell 7 nur mit dem Modul
# Microsoft.PowerShell.GraphicalTools.

param(
    [string]$Name = "Max Mustermann"
)

Get-Alias -Definition Out-GridView

$titel = "Prozesskiller von $Name - $(Get-Date -Format 'dd.MM.yyyy')"
Get-Process |
    Select-Object -Property Name, Id, CPU, Path |
    Out-GridView -Title $titel -PassThru |
    Stop-Process -WhatIf
