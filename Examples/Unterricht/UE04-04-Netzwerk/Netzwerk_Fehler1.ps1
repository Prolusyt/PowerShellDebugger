# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 4 a
# Ziel: nur die IPv4-Adressen ausgeben.

Get-NetIPAddress -AddressFamily IP4 | Select-Object -ExpandProperty IPAddress
