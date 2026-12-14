<#
    Ratespiel (Musterlösung)
    Der Computer denkt sich EINE Zahl von 1 bis 100 aus.
    Der Spieler rät so lange, bis er die Zahl gefunden hat.
#>
$geheim = Get-Random -Minimum 1 -Maximum 101   # -Maximum ist exklusiv: 101 liefert höchstens 100
$versuche = 0

do {
    $eingabe = Read-Host "Dein Tipp (1-100)"
    if ($eingabe -notmatch '^\d+$') {
        Write-Host "Bitte nur ganze Zahlen eingeben."
        continue
    }
    $tipp = [int]$eingabe
    $versuche++
    if ($tipp -lt $geheim) { Write-Host "Zu klein!" }
    elseif ($tipp -gt $geheim) { Write-Host "Zu groß!" }
} while ($tipp -ne $geheim)

Write-Host "Richtig! Du hast $versuche Versuche gebraucht."
