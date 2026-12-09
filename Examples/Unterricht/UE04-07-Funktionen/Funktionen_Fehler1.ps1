# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 7 a/b
# Ziel: eine Funktion, die ein Wort 5-mal ausgibt.

Sag-Fuenfmal -Wort "hallo"

function Sag-Fuenfmal {
    param([string]$Wort = "y")
    for ($i = 1; $i -le 5; $i++) {
        $Wort
    }
}
