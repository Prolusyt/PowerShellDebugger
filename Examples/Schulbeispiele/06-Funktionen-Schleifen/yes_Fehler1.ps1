# ÜBUNG: Dieses Skript enthält absichtlich Fehler. Finde sie mit dem Debugger.
# yes_Fehler1.ps1
# Nachbau des Linux-Befehls "yes": gibt einen Text mehrmals aus.
#
# Eine Funktion ist ein Stück Code mit einem Namen, das man mehrmals aufrufen kann.
# Mit param(...) bekommt die Funktion Parameter - genau wie ein Skript.

function yes {
    param([string]$Text = "y", [int]$Anzahl = 10)

    for ($i = 0; $i -lt $Anzahl; $i++) {
        Write-Output $Text
    }

    return
    Write-Host "($Anzahl Zeilen ausgegeben)" -ForegroundColor DarkGray
}

# Die Funktion aufrufen - das geht erst NACH der Definition oben!
Write-Host "Aufruf ohne Parameter:" -ForegroundColor Cyan
yes

Write-Host "Aufruf mit Parametern:" -ForegroundColor Cyan
yes -Text "Hallo" -Anzahl 3
