# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 2 d
# Ziel: alle .jpg-Dateien unter C:\Windows, die größer als 1,2 MiB sind.

Get-ChildItem -Path C:\Windows -Recurse -Filter *.jpg -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Length -gt 1.2 } |
    Select-Object -Property FullName, Length
