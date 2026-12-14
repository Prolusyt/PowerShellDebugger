# B2 – Rename-Newfiles (FEHLERHAFT)
# Aufgabe: Die 15 zuletzt geänderten Dateien des Arbeitsverzeichnisses (rekursiv) mit Out-GridView
# grafisch auswählen; die ausgewählten Dateien erhalten .bak als zusätzliche Dateiendung.
# Mit -WhatIf zunächst nur simulieren.
#
# Diese Version zeigt das Auswahlfenster an – umbenannt wird danach aber nichts. Warum?

Get-ChildItem -File -Recurse |
Sort-Object -Property LastWriteTime -Descending |
Select-Object -First 15 |
Out-GridView |
ForEach-Object {
    Rename-Item -LiteralPath $_.FullName -NewName ($_.Name + ".bak") -WhatIf
}
