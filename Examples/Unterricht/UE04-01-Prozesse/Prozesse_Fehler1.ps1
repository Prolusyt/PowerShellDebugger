# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 1 d
# Ziel: die 10 Prozesse mit dem größten Speicherbedarf als Tabelle.

Get-Process | Sort-Object -Property WorkingSet64 -Descending | Format-Table -Property Name, WorkingSet64 | Select-Object -First 10
