# ÜBUNG: Dieses Beispiel stammt (fast) wörtlich aus dem Survival Guide - und hat dort Fehler.
# Quelle: PowerShell "Survival Guide", Abschnitt FOREACH-Schleife
# Ziel: Dateien größer als 100 KiB im Stammverzeichnis finden.
# Finde mit der Analyse heraus, warum PowerShell es nicht lesen kann.

foreach ($i in Get-Childitem C:\)
{ if ($i.length -gt 100kb) { $i.name + " " + $i.length }
