<#
    CPU-Last ins Ereignisprotokoll schreiben (Musterlösung)
    Misst alle 5 Sekunden die CPU-Last und schreibt bei mehr als $Grenze Prozent einen Eintrag.
    Achtung: New-EventLog braucht Administratorrechte und ändert das System.
#>
param([int]$Grenze = 80)

$quelle = "CPUMonitor"
if (-not [System.Diagnostics.EventLog]::SourceExists($quelle)) {
    New-EventLog -LogName Application -Source $quelle
}

while ($true) {
    $last = (Get-CimInstance -ClassName Win32_Processor | Measure-Object -Property LoadPercentage -Average).Average
    if ($last -gt $Grenze) {
        Write-EventLog -LogName Application -Source $quelle -EventId 1000 -EntryType Warning -Message "CPU-Last: $last %"
    }
    Start-Sleep -Seconds 5
}
