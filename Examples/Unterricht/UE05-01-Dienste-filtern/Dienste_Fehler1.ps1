# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 05, Aufgabe 3 a
# Ziel: alle Dienste, deren Name mit p beginnt.

Get-Service | Where-Object { $_.Name -match "p*" } | Select-Object -Property Name, Status
