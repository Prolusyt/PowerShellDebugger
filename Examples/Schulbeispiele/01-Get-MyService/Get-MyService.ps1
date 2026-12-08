# Get-MyService.ps1
# Musterlösung: Dienste suchen, deren Name einen bestimmten Text enthält.
#
# Aufruf:
#   .\Get-MyService.ps1                  -> alle Dienste
#   .\Get-MyService.ps1 -substring pool  -> nur Dienste mit "pool" im Namen (z. B. Spooler)
#
# Das Skript gibt die Dienst-OBJEKTE zurück (keinen Text).
# Deshalb kann man das Ergebnis mit | an ein anderes Cmdlet weitergeben,
# zum Beispiel an Out-GridView oder Restart-Service.

param([string]$substring)

if ($substring -eq "") {
    # Kein Suchtext angegeben: alle Dienste holen
    $dienste = Get-Service
}
else {
    # Platzhalter * vor und nach dem Suchtext:
    # "*pool*" passt auf jeden Namen, der irgendwo "pool" enthält.
    $dienste = Get-Service -Name "*$substring*"
}

# Alternative mit Where-Object (siehe Get-MyService_WhereObject.ps1):
#   $dienste = Get-Service | Where-Object { $_.Name -like "*$substring*" }

# Ergebnis ausgeben
# Die Objekte selbst ausgeben - NICHT mit Write-Host, sonst wäre es nur Text!
$dienste
