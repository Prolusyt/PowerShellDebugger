# Vorbereitung-Testordner.ps1
# Legt einen WEGWERF-Testordner mit ein paar Dummy-"Fotos" an, damit du
# Move-Dcim.ps1 gefahrlos ausprobieren kannst.
#
# Ordner: $env:TEMP\MoveDcimTest  (z. B. C:\Users\Max\AppData\Local\Temp\MoveDcimTest)
#   Quelle  -> enthält die Testdateien
#   Ziel    -> hierhin sortiert Move-Dcim.ps1 die Dateien
#
# Die "Fotos" sind nur kleine Textdateien mit der Endung .jpg - keine echten Bilder.
# Das Änderungsdatum (LastWriteTime) wird absichtlich auf verschiedene Tage gesetzt.
# Andere Ordner werden NICHT verändert. Den Ordner MoveDcimTest kannst du
# später einfach im Explorer löschen.

$testOrdner = Join-Path -Path $env:TEMP -ChildPath "MoveDcimTest"
$quellOrdner = Join-Path -Path $testOrdner -ChildPath "Quelle"
$zielOrdner = Join-Path -Path $testOrdner -ChildPath "Ziel"

# Ordner anlegen, falls sie noch nicht existieren
if (-not (Test-Path -Path $quellOrdner -PathType Container)) {
    New-Item -Path $quellOrdner -ItemType Directory | Out-Null
}
if (-not (Test-Path -Path $zielOrdner -PathType Container)) {
    New-Item -Path $zielOrdner -ItemType Directory | Out-Null
}

# Dateinamen und das gewünschte Änderungsdatum (gleicher Index gehört zusammen)
$dateinamen = @("Urlaub_Strand.jpg", "Urlaub_Berge.jpg", "Geburtstag.jpg", "Schulausflug.jpg", "Notizen.txt")
$datumsWerte = @(
    (Get-Date -Year 2023 -Month 7 -Day 14),
    (Get-Date -Year 2023 -Month 7 -Day 14),
    (Get-Date -Year 2023 -Month 11 -Day 3),
    (Get-Date -Year 2024 -Month 3 -Day 5),
    (Get-Date -Year 2024 -Month 3 -Day 5)
)

for ($i = 0; $i -lt $dateinamen.Count; $i++) {
    $dateiPfad = Join-Path -Path $quellOrdner -ChildPath $dateinamen[$i]

    # Kleine Datei anlegen (oder überschreiben, falls sie schon da ist)
    Set-Content -Path $dateiPfad -Value "Testdatei für Move-Dcim.ps1 (kein echtes Bild)"

    # Änderungsdatum setzen: Get-Item holt das Datei-Objekt, dann wird die Eigenschaft geändert.
    (Get-Item -Path $dateiPfad).LastWriteTime = $datumsWerte[$i]

    $datumText = $datumsWerte[$i].ToString("dd.MM.yyyy")
    Write-Host "Angelegt: $dateiPfad  (Datum $datumText)"
}

Write-Host ""
Write-Host "Testordner ist bereit." -ForegroundColor Green
Write-Host "Probiere jetzt zuerst mit -WhatIf:"
Write-Host ".\Move-Dcim.ps1 -SourcePath `"$quellOrdner`" -DestinationPath `"$zielOrdner`" -WhatIf"
Write-Host "Die Datei Notizen.txt sollte NICHT verschoben werden (falsche Endung)."
