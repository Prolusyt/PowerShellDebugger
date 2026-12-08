# ÜBUNG: Dieses Skript enthält absichtlich Fehler. Finde sie mit dem Debugger.
# Dateisuche_Fehler4.ps1
# Drei typische Dateisuchen mit Get-ChildItem, Where-Object, Sort-Object und Select-Object.
# Das Skript LIEST nur - es verändert, verschiebt oder löscht keine Dateien.
#
# Aufruf:
#   .\Dateisuche.ps1                    (durchsucht deinen Bilder-Ordner)
#   .\Dateisuche.ps1 -Path C:\Windows\Web
#
# Wichtige Eigenschaften einer Datei (FileInfo-Objekt):
#   .Length         Größe in Bytes (1.2MB = 1258291,2 Bytes)
#   .LastWriteTime  Datum und Uhrzeit der letzten Änderung
#   .FullName       vollständiger Pfad, z. B. C:\Users\Max\Pictures\Foto.jpg
#   .Name           nur der Dateiname, z. B. Foto.jpg
#   .Extension      nur die Endung mit Punkt, z. B. .jpg

param([string]$Path = "$HOME\Pictures")

if (-not (Test-Path -Path $Path -PathType Container)) {
    Write-Host "Fehler: Der Ordner '$Path' wurde nicht gefunden." -ForegroundColor Red
    Write-Host "Gib einen anderen Ordner an, z. B. -Path C:\Windows\Web"
}
else {
    # Alle Dateien einmal holen und in einer Variablen merken.
    $alleDateien = Get-ChildItem -Path $Path -Recurse -File -ErrorAction SilentlyContinue
    $messungAlle = $alleDateien | Measure-Object
    Write-Host "Durchsuchter Ordner: $Path"
    Write-Host "Dateien insgesamt: $($messungAlle.Count)"

    # --- Aufgabe 1: JPG-Dateien, die größer als 1,2 MB sind ---
    # -eq ignoriert Groß-/Kleinschreibung: ".JPG" passt auch. (.jpeg zählt hier nicht.)
    # 1.2MB rechnet PowerShell selbst in Bytes um.
    $grosseJpgs = $alleDateien | Where-Object { $_.Name -contains "jpg" -and $_.Length -gt 1.2MB }
    $messung1 = $grosseJpgs | Measure-Object
    Write-Host ""
    Write-Host "1) JPG-Dateien größer als 1,2 MB: $($messung1.Count)" -ForegroundColor Cyan
    $grosseJpgs | Select-Object -Property FullName, Length | Format-Table -AutoSize

    # --- Aufgabe 2: die zehn größten Dateien ---
    $groessteDateien = $alleDateien | Sort-Object -Property Length -Descending | Select-Object -First 10 -Property FullName, Length
    Write-Host "2) Die zehn größten Dateien:" -ForegroundColor Cyan
    $groessteDateien | Format-Table -AutoSize

    # --- Aufgabe 3: Dateien, die in der letzten Stunde geändert wurden ---
    # (Get-Date) ist "jetzt". .AddHours(-1) zieht eine Stunde ab.
    # LastWriteTime -gt $vorEinerStunde heißt: später geändert als vor einer Stunde.
    $vorEinerStunde = (Get-Date).AddHours(-1)
    $neueDateien = $alleDateien | Where-Object { $_.LastWriteTime -gt $vorEinerStunde }
    $messung3 = $neueDateien | Measure-Object
    Write-Host "3) In der letzten Stunde geändert: $($messung3.Count)" -ForegroundColor Cyan
    $neueDateien | Select-Object -Property FullName, LastWriteTime | Format-Table -AutoSize
}
