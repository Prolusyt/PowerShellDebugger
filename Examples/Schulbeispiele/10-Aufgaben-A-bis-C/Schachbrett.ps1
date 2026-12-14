# C – Schachbrett.ps1
# Aufgabe: Ein quadratisches Schachbrett mit zwei unterschiedlichen Zeichen und zwei Farben ausgeben.
#
# Parameter     Bedeutung                     Standardwert
#   len         Anzahl Zeilen und Spalten     4
#   c1          Erstes Zeichen                X
#   c2          Zweites Zeichen               -
#   b1          Farbe des ersten Zeichens     Yellow
#   b2          Farbe des zweiten Zeichens    Magenta
#
# Testen:
#   .\Schachbrett.ps1
#   .\Schachbrett.ps1 -len 10 -c1 "@" -c2 "+" -b1 "Cyan" -b2 "Red"

param(
    [int]$len = 4,
    [string]$c1 = "X",
    [string]$c2 = "-",
    [ConsoleColor]$b1 = "Yellow",
    [ConsoleColor]$b2 = "Magenta"
)

for ($zeile = 0; $zeile -lt $len; $zeile++) {

    for ($spalte = 0; $spalte -lt $len; $spalte++) {

        if (($zeile + $spalte) % 2 -eq 0) {
            Write-Host $c1 -ForegroundColor $b1 -NoNewline
        }
        else {
            Write-Host $c2 -ForegroundColor $b2 -NoNewline
        }

    }

    Write-Host
}
