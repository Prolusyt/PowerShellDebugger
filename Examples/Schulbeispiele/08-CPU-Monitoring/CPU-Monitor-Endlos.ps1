# CPU-Monitor-Endlos.ps1
# Wie CPU-Monitor.ps1, aber ohne Ende: misst immer weiter, bis du es stoppst.
#
# ACHTUNG: while ($true) ist ABSICHTLICH eine Endlosschleife!
# Beenden mit Strg+C (Konsole / ISE), dem roten Stopp-Knopf der ISE
# oder dem Stopp-Knopf im Debugger.
#
# Aufruf:
#   .\CPU-Monitor-Endlos.ps1 -Schwellwert 50 -IntervallSekunden 2

param([int]$Schwellwert = 80, [int]$IntervallSekunden = 2)

Write-Host "CPU-Überwachung läuft. Beenden mit Strg+C oder dem Stopp-Knopf." -ForegroundColor Cyan

while ($true) {
    $prozessoren = Get-CimInstance -ClassName Win32_Processor
    $messung = $prozessoren | Measure-Object -Property LoadPercentage -Average
    $auslastung = [math]::Round($messung.Average, 0)
    $uhrzeit = Get-Date -Format "HH:mm:ss"

    if ($auslastung -gt $Schwellwert) {
        Write-Warning "[$uhrzeit] CPU-Auslastung $auslastung % liegt über $Schwellwert %!"
    }
    else {
        Write-Host "[$uhrzeit] CPU-Auslastung $auslastung %"
    }

    Start-Sleep -Seconds $IntervallSekunden
}
