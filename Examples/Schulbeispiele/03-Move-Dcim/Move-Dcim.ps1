# Move-Dcim.ps1
# Musterlösung: Fotos nach Datum in Ordner sortieren.
#
# Jede passende Datei aus -SourcePath wird verschoben nach
#     <DestinationPath>\<Jahr>\<Monat>\<Tag>\<Dateiname>
# Das Datum kommt von LastWriteTime (Datum der letzten Änderung).
# Beispiel: Foto vom 14.07.2023  ->  Ziel\2023\07\14\Foto.jpg
#
# Aufruf - zuerst IMMER mit -WhatIf testen (dann wird nichts verschoben):
#   .\Move-Dcim.ps1 -SourcePath "$env:TEMP\MoveDcimTest\Quelle" -DestinationPath "$env:TEMP\MoveDcimTest\Ziel" -WhatIf
#
# ACHTUNG: Ohne -WhatIf werden die Dateien WIRKLICH verschoben.
# Teste das Skript mit einer KOPIE deines Ordners oder mit dem Testordner
# aus Vorbereitung-Testordner.ps1.

# [CmdletBinding(SupportsShouldProcess = $true)] sorgt dafür, dass das Skript -WhatIf versteht.
# -WhatIf wird dann automatisch an New-Item und Move-Item weitergegeben.
[CmdletBinding(SupportsShouldProcess = $true)]
param([string]$SourcePath, [string]$DestinationPath, [string]$Extension = ".jpg")

if ($SourcePath -eq "" -or $DestinationPath -eq "") {
    Write-Host "Bitte gib -SourcePath und -DestinationPath an." -ForegroundColor Red
}
elseif (-not (Test-Path -Path $SourcePath -PathType Container)) {
    Write-Host "Fehler: Der Quellordner '$SourcePath' wurde nicht gefunden." -ForegroundColor Red
}
else {
    # Alle Dateien im Quellordner holen und nur die mit der passenden Endung behalten.
    $dateien = Get-ChildItem -Path $SourcePath -File | Where-Object { $_.Extension -eq $Extension }
    Write-Host "Gefundene Dateien mit Endung $Extension - $($dateien.Count)"

    for ($i = 0; $i -lt $dateien.Count; $i++) {
        $datei = $dateien[$i]

        # Datum der letzten Änderung in Jahr, Monat und Tag zerlegen.
        # ToString("MM") liefert immer zwei Stellen, z. B. "07" statt "7".
        $datum = $datei.LastWriteTime
        $jahr = $datum.ToString("yyyy")
        $monat = $datum.ToString("MM")
        $tag = $datum.ToString("dd")

        # Zielordner Schritt für Schritt zusammenbauen.
        # Join-Path setzt den Backslash (\) zwischen den Teilen automatisch.
        # In Windows PowerShell 5.1 kann Join-Path nur EINEN -ChildPath auf einmal.
        # Verschachtelt in einer Zeile ginge es auch so:
        #   $zielOrdner = Join-Path -Path (Join-Path -Path (Join-Path -Path $DestinationPath -ChildPath $jahr) -ChildPath $monat) -ChildPath $tag
        $jahrOrdner = Join-Path -Path $DestinationPath -ChildPath $jahr
        $monatOrdner = Join-Path -Path $jahrOrdner -ChildPath $monat
        $zielOrdner = Join-Path -Path $monatOrdner -ChildPath $tag

        # Zielordner anlegen, falls es ihn noch nicht gibt.
        # New-Item legt dabei auch fehlende Zwischenordner (Jahr, Monat) an.
        if (-not (Test-Path -Path $zielOrdner -PathType Container)) {
            Write-Host "Lege Ordner an: $zielOrdner"
            New-Item -Path $zielOrdner -ItemType Directory | Out-Null
        }

        # Datei in den Zielordner verschieben
        $ziel = Join-Path -Path $zielOrdner -ChildPath $datei.Name
        Write-Host "Verschiebe $($datei.Name) -> $ziel"
        Move-Item -Path $datei.FullName -Destination $ziel
    }

    Write-Host "Fertig." -ForegroundColor Green
}
