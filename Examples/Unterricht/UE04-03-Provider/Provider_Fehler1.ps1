# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 3 a
# Ziel: alle Laufwerke des Registry-Providers anzeigen.

Get-PSDrive -PSProvidr Registry | Select-Object -Property Name, Root
