# Web-Profil-Protokoll.ps1
# Quelle: PowerShell "Survival Guide" - Invoke-WebRequest, Startdateien (Profile), Start-Transcript
#
# ACHTUNG: Invoke-WebRequest greift auf das Internet zu (nur wenn -Herunterladen angegeben ist).
# Alle Dateien landen unter %TEMP%\PSDebugger-Uebung.

param(
    [string]$Url = "https://example.org",
    [switch]$Herunterladen
)

$ordner = Join-Path -Path $env:TEMP -ChildPath "PSDebugger-Uebung"
New-Item -ItemType Directory -Path $ordner -Force | Out-Null

# Protokoll der Sitzung mitschreiben
$protokoll = Join-Path -Path $ordner -ChildPath "transcript-$(Get-Date -Format 'yyyy-MM-dd').txt"
Start-Transcript -Path $protokoll -Append | Out-Null

# Profile: welche Startdateien gäbe es, und welche existieren?
foreach ($art in "CurrentUserCurrentHost", "CurrentUserAllHosts", "AllUsersCurrentHost", "AllUsersAllHosts") {
    $pfad = $PROFILE.$art
    "{0,-24} {1}  (vorhanden: {2})" -f $art, $pfad, (Test-Path -LiteralPath $pfad)
}

if ($Herunterladen) {
    $ziel = Join-Path -Path $ordner -ChildPath "seite.html"
    Invoke-WebRequest -Uri $Url -OutFile $ziel -UseBasicParsing
    Write-Host "Gespeichert: $ziel ($((Get-Item -Path $ziel).Length) Byte)"
}
else {
    Write-Host "Kein Download (mit -Herunterladen würde $Url geladen)."
}

Stop-Transcript | Out-Null
Write-Host "Protokoll: $protokoll"
