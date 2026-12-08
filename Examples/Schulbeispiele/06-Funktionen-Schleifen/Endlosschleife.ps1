# Endlosschleife.ps1
# ACHTUNG: Diese Schleife hört ABSICHTLICH nie von selbst auf!
#
# while ($true) ist immer wahr - die Schleife läuft also endlos weiter.
# So etwas braucht man z. B. für Überwachungs-Skripte, die ständig laufen sollen.
#
# Beenden:
#   - In der PowerShell-Konsole / ISE: Strg+C drücken
#     (in der ISE geht auch der rote Stopp-Knopf oder Strg+Untbr)
#   - Im Debugger: auf den Stopp-Knopf klicken
#
# Start-Sleep -Seconds 1 wartet eine Sekunde pro Durchlauf,
# damit die Schleife den Computer nicht voll auslastet.

$zaehler = 0

while ($true) {
    $zaehler = $zaehler + 1
    Write-Host "Durchlauf $zaehler - beenden mit Strg+C oder dem Stopp-Knopf"
    Start-Sleep -Seconds 1
}
