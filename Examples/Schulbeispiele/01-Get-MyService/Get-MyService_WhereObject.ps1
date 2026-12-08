# Get-MyService_WhereObject.ps1
# Zweite richtige Lösung: gleiche Aufgabe, aber mit Where-Object gefiltert.
# Get-Service holt zuerst ALLE Dienste, Where-Object behält nur die passenden.
#
# Aufruf:
#   .\Get-MyService_WhereObject.ps1 -substring pool

param([string]$substring)

$alleDienste = Get-Service

if ($substring -eq "") {
    $dienste = $alleDienste
}
else {
    # $_ ist der Dienst, der gerade geprüft wird.
    # -like vergleicht mit Platzhaltern (*), Groß-/Kleinschreibung ist egal.
    $dienste = $alleDienste | Where-Object { $_.Name -like "*$substring*" }
}

# Die Dienst-Objekte ausgeben (damit man sie weiter-pipen kann)
$dienste
