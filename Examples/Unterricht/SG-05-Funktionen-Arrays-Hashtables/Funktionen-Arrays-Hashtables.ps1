# Funktionen-Arrays-Hashtables.ps1
# Quelle: PowerShell "Survival Guide" - Function, vordefinierte Variablen, Arrays, Hash-Tabellen
# Nur lesend.

# Funktion mit Parametern in Klammern
function myAdd ($a, $b) { $a + $b }
myAdd 4 5            # Aufruf OHNE Klammern und Kommas!

# Typisierte Parameter mit Standardwerten (param steht am Anfang)
function f {
    param ([string]$logfile = "mylog.txt", [int]$level = 0)
    "Parameter 1 (Logfile) ist " + $logfile + ", Parameter 2 (level) ist " + $level
}
f
f otherlog.txt 2         # über die Reihenfolge
f -lev 3 -log a.txt      # über (abgekürzte) Parameternamen

# $args: alle übergebenen Werte, wenn es kein param() gibt
function zeigeArgs {
    $nr = 0
    foreach ($wert in $args) {
        Write-Host "Parameter $nr ist $wert"
        $nr++
    }
}
zeigeArgs rot grün blau

# Vordefinierte Variablen
"Home: $HOME   PID: $PID   Version: $($PSVersionTable.PSVersion)"
Get-ChildItem -Path C:\nichtda -ErrorAction SilentlyContinue
"Letzter Befehl erfolgreich? $?"

# Arrays
$myArr = @(6, 66, 666)
$myArr[2]
$auchArr = 6, 66, 666
$auchArr.Count

# Hash-Tabellen
$myhash = @{ "red" = "rot"; "yellow" = "gelb"; "green" = "grün" }
$myhash["red"]
$myhash.Remove("red")
$myhash
