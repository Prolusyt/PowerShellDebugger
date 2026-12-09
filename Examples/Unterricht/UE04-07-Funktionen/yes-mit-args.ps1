# yes-mit-args.ps1
# Quelle: Übungsblatt 04, Aufgabe 7 c (Variante mit $args statt param())
# Gibt das erste Argument (oder "y") endlos aus. Abbrechen mit Strg+C bzw. im Debugger mit Stopp.
#
# Aufruf:   .\yes-mit-args.ps1            ->  y y y ...
#           .\yes-mit-args.ps1 hallo      ->  hallo hallo ...
# Eine param()-Variante steht in Schulbeispiele\06-Funktionen-Schleifen\yes.ps1.

$wort = "y"
if ($args.Count -gt 0) {
    $wort = $args[0]
}
while ($true) {
    $wort
}
