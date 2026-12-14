# B2 – Rename-Newfiles: Dateien auswählen und umbenennen
# Aufgabe:
#   - Aktuelles Arbeitsverzeichnis rekursiv durchsuchen.
#   - Nach Änderungsdatum sortieren.
#   - Die 15 zuletzt geänderten Dateien auswählen.
#   - Mit Out-GridView grafisch auswählen.
#   - Ausgewählte Dateien erhalten .bak als zusätzliche Dateiendung.
#   - Mit -WhatIf zunächst nur simulieren.
#
# Beispiel: test.txt -> test.txt.bak, bild.jpg -> bild.jpg.bak, suchmich.log -> suchmich.log.bak
# Wichtig: Wenn du -WhatIf entfernst, werden die Dateien tatsächlich umbenannt.

Get-ChildItem -File -Recurse |
Sort-Object -Property LastWriteTime -Descending |
Select-Object -First 15 |
Out-GridView -PassThru |
ForEach-Object {
    Rename-Item -LiteralPath $_.FullName -NewName ($_.Name + ".bak") -WhatIf
}
