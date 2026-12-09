# Ereignisprotokoll.ps1
# Quelle: PowerShell "Survival Guide" - Windows-Ereignisprotokoll (Eventlog)
#
# Write-EventLog braucht eine registrierte Quelle; New-EventLog legt sie EINMALIG als
# Administrator an. Das ändert die Systemkonfiguration - deshalb passiert das nur mit
# -Wirklich. Ohne -Wirklich zeigt das Skript nur an, was es tun würde, und liest.
# New-EventLog/Write-EventLog/Get-EventLog gibt es nur in Windows PowerShell 5.1.

param(
    [string]$Quelle = "MyScript",
    [switch]$Wirklich
)

if (-not $Wirklich) {
    Write-Host "Simulation - mit -Wirklich (als Administrator) würde ausgeführt:" -ForegroundColor Yellow
    Write-Host "  New-EventLog -LogName Application -Source $Quelle"
    Write-Host "  Write-EventLog -LogName Application -Source $Quelle -EventId 1 -EntryType Information -Message 'Script started'"
}
else {
    if (-not [System.Diagnostics.EventLog]::SourceExists($Quelle)) {
        New-EventLog -LogName Application -Source $Quelle
    }
    Write-EventLog -LogName Application -Source $Quelle -EventId 1 -EntryType Information -Message "Script started"
    Get-EventLog -LogName Application -Source $Quelle -Newest 10
}
