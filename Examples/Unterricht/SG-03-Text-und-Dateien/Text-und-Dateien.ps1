# Text-und-Dateien.ps1
# Quelle: PowerShell "Survival Guide" - Get-ChildItem, Get-Content, Where-Object, ForEach-Object,
#         Select-String, -replace
# Arbeitet nur in einem eigenen Übungsordner unter %TEMP%.

$ordner = Join-Path -Path $env:TEMP -ChildPath "PSDebugger-Uebung\Text"
New-Item -ItemType Directory -Path $ordner -Force | Out-Null
Set-Content -Path (Join-Path -Path $ordner -ChildPath "Notiz.TXT") -Value "Elvis lebt", "Batman schlaeft"
Set-Content -Path (Join-Path -Path $ordner -ChildPath "Foto.JPEG") -Value "kein echtes Bild"

# Get-Content liefert ein Array von Zeilen
$all = Get-Content -Path (Join-Path -Path $ordner -ChildPath "Notiz.TXT")
foreach ($line in $all) { $line.ToUpper() }

# Rekursive Suche, Fehler (z. B. fehlende Rechte) unterdrücken
Get-ChildItem -Path $ordner -Recurse -Include *.txt -ErrorAction SilentlyContinue | Select-Object -Property Name

# Where-Object: Prozesse mit mehr als 200 MiB virtuellem Speicher
Get-Process | Where-Object { $_.VirtualMemorySize64 -gt 200MB } | Select-Object -First 5 -Property Name, VirtualMemorySize64

# Select-String: Textdateien nach "Batman lebt" oder "Elvis lebt" durchsuchen (regulärer Ausdruck)
Select-String -Pattern "(Batman|Elvis) lebt" -Path (Join-Path -Path $ordner -ChildPath "*.txt")

# -replace mit regulärem Ausdruck: .JPEG -> .jpg (hier nur -WhatIf)
Get-ChildItem -Path $ordner -File | Rename-Item -NewName { $_.Name -replace '\.JPEG$', '.jpg' } -WhatIf

# ForEach-Object: alle Dateinamen in Kleinbuchstaben (hier nur -WhatIf)
Get-ChildItem -Path $ordner -File | ForEach-Object { Rename-Item -LiteralPath $_.FullName -NewName $_.Name.ToLower() -WhatIf }
