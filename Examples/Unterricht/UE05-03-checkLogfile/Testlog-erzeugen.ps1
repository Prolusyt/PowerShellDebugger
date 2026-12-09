# Testlog-erzeugen.ps1
# Hilfsskript zu Übungsblatt 05, Aufgabe 9 (checkLogfile)
# Legt unter %TEMP%\PSDebugger-Uebung\app.log eine Logdatei an und hängt optional
# nach und nach neue Zeilen an - so kann man checkLogfile.ps1 ausprobieren.

param(
    [int]$NeueZeilen = 0,
    [int]$PauseSekunden = 2
)

$ordner = Join-Path -Path $env:TEMP -ChildPath "PSDebugger-Uebung"
New-Item -ItemType Directory -Path $ordner -Force | Out-Null
$log = Join-Path -Path $ordner -ChildPath "app.log"

$start = @(
    "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') INFO  Dienst gestartet",
    "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') ERROR Datenbank nicht erreichbar",
    "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') INFO  Neuer Versuch"
)
Set-Content -Path $log -Value $start
Write-Host "Logdatei: $log"

for ($i = 1; $i -le $NeueZeilen; $i++) {
    Start-Sleep -Seconds $PauseSekunden
    $art = if ($i % 3 -eq 0) { "ERROR" } else { "INFO " }
    Add-Content -Path $log -Value "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $art Eintrag $i"
    Write-Host "Zeile $i angehängt ($art)"
}
