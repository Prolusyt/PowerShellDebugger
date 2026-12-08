# CPU-Monitor.ps1
# Misst mehrmals die CPU-Auslastung und warnt, wenn ein Schwellwert überschritten wird.
#
# Aufruf:
#   .\CPU-Monitor.ps1
#   .\CPU-Monitor.ps1 -Schwellwert 50 -Durchlaeufe 5 -IntervallSekunden 1
#   .\CPU-Monitor.ps1 -Schwellwert 50 -EventLogSchreiben
#
# Parameter:
#   -Schwellwert         Ab dieser Auslastung (in Prozent) gibt es eine Warnung
#   -Durchlaeufe         Wie oft gemessen wird
#   -IntervallSekunden   Wartezeit zwischen zwei Messungen
#   -EventLogSchreiben   (Schalter) Warnungen zusätzlich ins Ereignisprotokoll schreiben

param([int]$Schwellwert = 80, [int]$Durchlaeufe = 10, [int]$IntervallSekunden = 2, [switch]$EventLogSchreiben)

Write-Host "CPU-Überwachung: $Durchlaeufe Messungen, Schwellwert $Schwellwert %" -ForegroundColor Cyan

for ($i = 0; $i -lt $Durchlaeufe; $i++) {
    # Win32_Processor liefert ein Objekt pro Prozessor (CPU-Sockel).
    # LoadPercentage ist die aktuelle Auslastung in Prozent.
    # Measure-Object -Average bildet den Durchschnitt über alle Prozessoren.
    # Das Ergebnis steht in der Eigenschaft .Average.
    $prozessoren = Get-CimInstance -ClassName Win32_Processor
    $messung = $prozessoren | Measure-Object -Property LoadPercentage -Average
    $auslastung = [math]::Round($messung.Average, 0)

    $uhrzeit = Get-Date -Format "HH:mm:ss"
    $nummer = $i + 1
    Write-Host "[$uhrzeit] Messung $nummer von $Durchlaeufe - CPU-Auslastung $auslastung %"

    if ($auslastung -gt $Schwellwert) {
        Write-Warning "CPU-Auslastung $auslastung % liegt über dem Schwellwert von $Schwellwert %!"

        if ($EventLogSchreiben) {
            # Write-EventLog gibt es NUR in Windows PowerShell 5.1 (nicht in PowerShell 7).
            # Die Quelle "CPU-Monitor" muss vorher EINMALIG von einem Administrator
            # angelegt werden (PowerShell als Administrator):
            #     New-EventLog -LogName Application -Source "CPU-Monitor"
            # Ohne diese Quelle bricht Write-EventLog mit einer Fehlermeldung ab.
            # Ansehen kannst du die Einträge in der Ereignisanzeige unter "Anwendung".
            Write-EventLog -LogName Application -Source "CPU-Monitor" -EventId 1001 -EntryType Warning -Message "CPU-Auslastung $auslastung % liegt über dem Schwellwert von $Schwellwert %."
        }
    }
    else {
        Write-Host "  OK - unter dem Schwellwert."
    }

    # Kurz warten bis zur nächsten Messung
    Start-Sleep -Seconds $IntervallSekunden
}

Write-Host "Überwachung beendet." -ForegroundColor Cyan
