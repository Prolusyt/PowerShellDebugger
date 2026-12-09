# Neue-Dateien-verschieben.ps1
# Quelle: Übungsblatt 04, Aufgabe 6 d
# Verschiebt alle Dateien, die vor weniger als einer Stunde geändert wurden, in den Ordner NeueDateien.
# Gearbeitet wird NUR in einem eigenen Übungsordner unter %TEMP%, den das Skript selbst anlegt.

$uebung = Join-Path -Path $env:TEMP -ChildPath "PSDebugger-Uebung\Datum"
New-Item -ItemType Directory -Path $uebung -Force | Out-Null

# Testdateien anlegen: zwei neue, eine "alte" (Änderungszeit 3 Stunden zurück)
foreach ($name in "neu1.txt", "neu2.txt", "alt.txt") {
    Set-Content -Path (Join-Path -Path $uebung -ChildPath $name) -Value "Testdatei $name"
}
(Get-Item -Path (Join-Path -Path $uebung -ChildPath "alt.txt")).LastWriteTime = (Get-Date).AddHours(-3)

$ziel = Join-Path -Path $uebung -ChildPath "NeueDateien"
New-Item -ItemType Directory -Path $ziel -Force | Out-Null

$letzteStunde = (Get-Date).AddHours(-1)
Get-ChildItem -Path $uebung -File |
    Where-Object { $_.LastWriteTime -gt $letzteStunde } |
    ForEach-Object {
        Write-Host "Verschiebe $($_.Name)"
        Move-Item -LiteralPath $_.FullName -Destination $ziel -Force
    }

Write-Host "Im Ordner NeueDateien:" -ForegroundColor Cyan
Get-ChildItem -Path $ziel | Select-Object -Property Name, LastWriteTime
