# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 05, Aufgabe 3 b
# Ziel: alle Dienste, deren Name "oo" enthält.

Get-Service | Where-Object { $_.Name -contains "oo" } | Select-Object -Property Name, Status
