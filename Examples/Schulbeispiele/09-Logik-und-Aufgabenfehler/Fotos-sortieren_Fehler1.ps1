<#
    Fotos nach Datum sortieren (FEHLERHAFT)
    Dateinamen wie 20251231_235959.jpg enthalten Datum und Uhrzeit.
    Jedes Foto wird in einen Ordner Jahr\Monat verschoben (hier nur als Probe mit -WhatIf).
#>
param([string]$Quelle = "$HOME\Pictures\DCIM")

# Fehler: -like kennt keine regulären Ausdrücke
$fotos = Get-ChildItem -Path $Quelle -File | Where-Object { $_.Name -like '^\d{8}_\d{6}\.jpg$' }

foreach ($foto in $fotos) {
    $jahr  = $foto.Name.Substring(0, 4)
    $monat = $foto.Name.Substring(4, 6)   # Fehler: 6 Zeichen statt 2
    $ziel  = Join-Path -Path $Quelle -ChildPath "$jahr\$monat"
    Write-Host "$($foto.Name) -> $ziel"
    Move-Item -Path $foto.FullName -Destination $ziel -WhatIf
}
