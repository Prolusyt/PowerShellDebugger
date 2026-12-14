<#
    CPU-Last ins Ereignisprotokoll schreiben (FEHLERHAFT)
    Misst alle 5 Sekunden die CPU-Last und schreibt bei mehr als $Grenze Prozent einen Eintrag.
    Achtung: New-EventLog braucht Administratorrechte und ändert das System.
#>
param([int]$Grenze = 80)

$quelle = "CPUMonitor"
# Fehler: Die CPU-Last wird nur EINMAL vor der Schleife gemessen
$last = (Get-CimInstance -ClassName Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average

while ($true) {
    if ($last -gt $Grenze) {
        # Fehler: Die Quelle wird bei jeder Überschreitung erneut registriert
        New-EventLog -LogName Application -Source $quelle
        Write-EventLog -LogName Application -Source $quelle -EventId 1000 -EntryType Warning -Message "CPU-Last: $last %"
    }
    Start-Sleep -Seconds 5
}
