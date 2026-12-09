# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 2 c
# Ziel: die 10 größten Dateien in C:\Windows\System32.

Get-ChildItem -Path C:\Windows\System32 -File -ErrorAction SilentlyContinue |
    Sort-Object -Property Length -Decending |
    Select-Object -First 10 -Property Name, Length
