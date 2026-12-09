# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 05, Aufgabe 9

param(
    [string]$logfile = "$env:TEMP\PSDebugger-Uebung\app.log",
    [string]$searchstring = "ERROR"
)

Select-String -LiteralPath $logfile -Patern $searchstring | ForEach-Object {
    Write-Host "$(Get-Date -Format 'HH:mm:ss') $($_.Line)" -ForegroundColor Red
}
