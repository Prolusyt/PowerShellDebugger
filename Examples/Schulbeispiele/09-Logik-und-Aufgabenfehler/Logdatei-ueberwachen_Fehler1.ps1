<#
    Logdatei überwachen (FEHLERHAFT)
    Gibt alle 5 Sekunden nur die NEUEN Zeilen mit "ERROR" aus.
#>
param([string]$Pfad = "$env:TEMP\test.log")

$lastline = 0
while ($true) {
    $lines = @(Get-Content -Path $Pfad)
    for ($i = $lastline; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match 'ERROR') { Write-Host "Neuer Fehler: $($lines[$i])" }
    }
    # Fehler: Die Zeilenzahl wird aufaddiert statt gemerkt
    $lastline = $lastline + $lines.Count
    Start-Sleep -Seconds 5
}
