# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 6 b

$jetzt = Get-Date
$letzteStunde = $jetzt.AddHour(-1)
Write-Host "Vor einer Stunde: $letzteStunde"
