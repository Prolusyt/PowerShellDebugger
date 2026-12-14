# B1 – Datei mit exakt 2 MiB erstellen
# Aufgabe: Im Home-Verzeichnis eine Datei suchmich.log erstellen, die genau 2 MiB groß ist
# und ausschließlich # enthält.
#
# Kontrollieren:
#   Get-Item "$HOME\suchmich.log" | Select-Object Name, Length
# Erwartete Dateigröße: 2.097.152 Bytes

$inhalt = "#" * (2MB)

$inhalt | Out-File -FilePath "$HOME\suchmich.log" -Encoding ASCII -NoNewline
