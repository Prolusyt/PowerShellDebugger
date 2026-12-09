# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 05, Aufgabe 7

Get-Service -Name *po* |
    Out-GridView -Titel "Service-Starter" -PassThru |
    Restart-Service -WhatIf
