# Datum.ps1
# Quelle: Übungsblatt 04, Aufgabe 6 a-c
# Nur lesend.

# --- a) Aktueller Zeitstempel ---
$jetzt = Get-Date
Write-Host "Jetzt: $jetzt"

# --- b) Vor einer Stunde - zwei Wege ---
$letzteStunde = $jetzt.AddHours(-1)
$auchLetzteStunde = $jetzt - (New-TimeSpan -Minutes 60)
Write-Host "Vor einer Stunde: $letzteStunde  (gleich: $($letzteStunde -eq $auchLetzteStunde))"

# --- c) Welche Dateien wurden in der letzten Stunde geschrieben? ---
# Hier im TEMP-Ordner; in der Übung im aktuellen Ordner (gci -File).
Get-ChildItem -Path $env:TEMP -File -ErrorAction SilentlyContinue |
    Where-Object { $_.LastWriteTime -gt $letzteStunde } |
    Select-Object -Property Name, LastWriteTime
# Hinweis: "erstellt" wäre CreationTime, "geändert" ist LastWriteTime.
