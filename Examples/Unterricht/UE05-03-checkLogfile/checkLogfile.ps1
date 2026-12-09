# checkLogfile.ps1
# Quelle: Übungsblatt 05, Aufgabe 9 (Bonus) inkl. Superbonus: nur NEUE Treffer melden.
#
# Durchsucht eine Logdatei alle -checkrate Sekunden nach -searchstring.
# Ohne -email: Uhrzeit und Zeile in roter Schrift auf der Konsole.
# Mit -email: Versand per Send-MailMessage über -SmtpServer (Absenderdaten aus der Laborübung).
#   Achtung: Send-MailMessage gilt als veraltet und schickt Daten über das Netzwerk.
# -MaxDurchlaeufe 0 = ohne Ende (Stopp mit Strg+C); für Tests z. B. 5.
#
# Beispiel:  .\checkLogfile.ps1 -logfile "$env:TEMP\PSDebugger-Uebung\app.log" -MaxDurchlaeufe 5

param(
    [Parameter(Mandatory = $true)]
    [string]$logfile,
    [string]$searchstring = "ERROR",
    [string]$email,
    [int]$checkrate = 1,
    [string]$SmtpServer = "smtp.example.org",
    [string]$Absender = "checklogfile@example.org",
    [int]$MaxDurchlaeufe = 0
)

if (-not (Test-Path -LiteralPath $logfile)) {
    Write-Host "Logdatei nicht gefunden: $logfile" -ForegroundColor Red
    exit 1
}

$bereitsGemeldet = 0
$durchlauf = 0
while ($MaxDurchlaeufe -eq 0 -or $durchlauf -lt $MaxDurchlaeufe) {
    $durchlauf++
    $treffer = @(Select-String -LiteralPath $logfile -Pattern $searchstring -SimpleMatch)
    $neu = @($treffer | Select-Object -Skip $bereitsGemeldet)
    if ($neu.Count -gt 0) {
        $text = ($neu | ForEach-Object { "$(Get-Date -Format 'HH:mm:ss') $($_.Line)" }) -join [Environment]::NewLine
        if ([string]::IsNullOrEmpty($email)) {
            Write-Host $text -ForegroundColor Red
        }
        else {
            Send-MailMessage -To $email -From $Absender -Subject "## checkLogfile Treffer ##" -Body $text -SmtpServer $SmtpServer -Encoding UTF8
            Write-Host "$($neu.Count) Treffer per E-Mail an $email gemeldet."
        }
        $bereitsGemeldet = $treffer.Count
    }
    Start-Sleep -Seconds $checkrate
}
