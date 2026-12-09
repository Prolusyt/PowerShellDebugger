# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: PowerShell "Survival Guide", Function
# Ziel: eine Funktion mit Standardwerten über Parameternamen aufrufen.

function f {
    param ([string]$logfile = "mylog.txt", [int]$level = 0)
    "Parameter 1 (Logfile) ist " + $logfil + ", Parameter 2 (level) ist " + $level
}
f -level 3 -log a.txt
