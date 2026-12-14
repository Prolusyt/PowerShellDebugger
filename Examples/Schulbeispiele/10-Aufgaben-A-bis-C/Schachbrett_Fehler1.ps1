# C – Schachbrett.ps1 (FEHLERHAFT)
# Aufgabe: Ein quadratisches Schachbrett mit zwei unterschiedlichen Zeichen und zwei Farben ausgeben.
# Standardwerte: len 4, c1 X, c2 -, b1 Yellow, b2 Magenta
#
# Diese Version enthält absichtlich zwei typische Fehler: Einer verhindert den Start ohne Parameter,
# der andere zeichnet kein Schachbrettmuster. Finde sie mit der Analyse.

param(
    [int]$len = 4,
    [string]$c1 = "X",
    [string]$c2 = "-",
    [ConsoleColor]$b1 = "Gelb",
    [ConsoleColor]$b2 = "Magenta"
)

for ($zeile = 0; $zeile -lt $len; $zeile++) {

    for ($spalte = 0; $spalte -lt $len; $spalte++) {

        if ($zeile + $spalte % 2 -eq 0) {
            Write-Host $c1 -ForegroundColor $b1 -NoNewline
        }
        else {
            Write-Host $c2 -ForegroundColor $b2 -NoNewline
        }

    }

    Write-Host
}
