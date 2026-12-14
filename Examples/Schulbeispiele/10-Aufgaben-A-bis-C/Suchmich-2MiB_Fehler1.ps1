# B1 – Datei mit exakt 2 MiB erstellen (FEHLERHAFT)
# Aufgabe: Im Home-Verzeichnis eine Datei suchmich.log erstellen, die genau 2 MiB groß ist
# und ausschließlich # enthält.
#
# Diese Version erzeugt eine Datei mit der falschen Größe. Finde heraus, warum.
# Kontrollieren:
#   Get-Item "$HOME\suchmich.log" | Select-Object Name, Length

$inhalt = "#" * (2MB)

$inhalt | Out-File -FilePath "$HOME\suchmich.log"
