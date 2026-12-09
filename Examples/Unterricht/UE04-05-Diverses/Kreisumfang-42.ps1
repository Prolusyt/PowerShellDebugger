# Kreisumfang-42.ps1
# Quelle: Übungsblatt 04, Aufgabe 5 a
# Rechnen mit Variablen und Runden.

# Näherungswert für Pi aus der Angabe: ((4 + 100) * 8 + 62000) / 20000 = 3,1416
$pi = ((4 + 100) * 8 + 62000) / 20000
Write-Host "Näherung für Pi: $pi   (genau: $([math]::PI))"

# Radius 666 cm = 6,66 m
$radius = 6.66
$umfang = 2 * $pi * $radius
Write-Host "Umfang: $umfang m"
Write-Host "Gerundet auf ganze Meter: $([math]::Round($umfang))"
# 42 - die Antwort auf die Frage nach dem Leben, dem Universum und dem ganzen Rest.
