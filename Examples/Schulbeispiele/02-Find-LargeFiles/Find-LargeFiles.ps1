# Find-LargeFiles.ps1
# Musterlösung: Große Dateien in einem Ordner (inklusive Unterordner) finden.
#
# Aufruf-Beispiele:
#   .\Find-LargeFiles.ps1
#   .\Find-LargeFiles.ps1 -Path C:\Windows\Web -MinSize 1
#   .\Find-LargeFiles.ps1 -Path C:\Windows\Web -MinSize 1 -Extension jpg
#
# Parameter:
#   -Path       Ordner, der durchsucht wird (Standard: aktueller Ordner ".")
#   -MinSize    Mindestgröße in MB (Standard: 10)
#   -Extension  Dateiendung, z. B. "jpg" oder ".jpg" (leer = alle Dateien)

param([string]$Path = ".", [int]$MinSize = 10, [string]$Extension = "")

# Prüfen, ob es den Ordner gibt.
# -PathType Container bedeutet: Es muss ein Ordner sein (keine Datei).
if (-not (Test-Path -Path $Path -PathType Container)) {
    Write-Host "Fehler: Der Ordner '$Path' wurde nicht gefunden oder ist kein Ordner." -ForegroundColor Red
    Write-Host "Bitte gib einen vorhandenen Ordner an, z. B. -Path C:\Windows\Web"
}
else {
    # Dateiendung vorbereiten: "jpg" und ".jpg" sollen beide funktionieren.
    $endung = $Extension
    if ($endung -ne "") {
        if (-not $endung.StartsWith(".")) {
            $endung = "." + $endung
        }
    }

    # Alle Dateien (-File) im Ordner und in allen Unterordnern (-Recurse) holen.
    # -ErrorAction SilentlyContinue: Ordner ohne Zugriffsrecht werden still übersprungen.
    $dateien = Get-ChildItem -Path $Path -Recurse -File -ErrorAction SilentlyContinue

    $anzahlTreffer = 0

    # Normale for-Schleife mit Index: $i läuft von 0 bis Count - 1.
    # -lt (kleiner als), weil der letzte gültige Index Count - 1 ist.
    for ($i = 0; $i -lt $dateien.Count; $i++) {
        $datei = $dateien[$i]

        # .Length ist die Größe der Datei in BYTES.
        # 1MB ist in PowerShell die Zahl 1048576 - darum $MinSize * 1MB.
        if ($datei.Length -gt ($MinSize * 1MB)) {
            # Passt auch die Dateiendung?
            # -eq ignoriert Groß-/Kleinschreibung: ".JPG" passt auch zu ".jpg".
            if ($endung -eq "") {
                $passendeEndung = $true
            }
            elseif ($datei.Extension -eq $endung) {
                $passendeEndung = $true
            }
            else {
                $passendeEndung = $false
            }

            if ($passendeEndung) {
                $groesseInMB = [math]::Round($datei.Length / 1MB, 2)
                Write-Host "$($datei.FullName)  -  $groesseInMB MB"
                $anzahlTreffer = $anzahlTreffer + 1
            }
        }
    }

    Write-Host ""
    Write-Host "Gefundene Dateien: $anzahlTreffer" -ForegroundColor Cyan
}
