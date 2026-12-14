<#
    Ratespiel (FEHLERHAFT)
    Der Computer denkt sich eine Zahl von 1 bis 100 aus.
    Der Spieler rät so lange, bis er die Zahl gefunden hat.
#>
$versuche = 0

do {
    # Fehler: Die Zahl wird in JEDEM Durchlauf neu ausgewürfelt
    $geheim = Get-Random -Minimum 1 -Maximum 100   # Fehler: 100 kommt nie vor
    $tipp = [int](Read-Host "Dein Tipp (1-100)")
    $versuche++
    if ($tipp -lt $geheim) { Write-Host "Zu klein!" }
    elseif ($tipp -gt $geheim) { Write-Host "Zu groß!" }
} while ($tipp -ne $geheim)

Write-Host "Richtig! Du hast $versuche Versuche gebraucht."
