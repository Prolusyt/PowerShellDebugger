# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 5 a

$pi = ((4 + 100) * 8 + 62000) / 20000
$radius = 6.66
$umfang = 2 * $pi * $raduis
Write-Host "Gerundet auf ganze Meter: $([math]::Round($umfang))"
