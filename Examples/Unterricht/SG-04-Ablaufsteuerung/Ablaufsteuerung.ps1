# Ablaufsteuerung.ps1
# Quelle: PowerShell "Survival Guide" - if, Vergleichs- und logische Operatoren, switch,
#         for, while, do, foreach
# Nur lesend (die for-Schleife gibt die Dateinamen nur aus, statt Dateien zu kopieren).

# if
if ((Get-Date).Month -eq 12 -and (Get-Date).Day -eq 24) { "Frohe Weihnachten" } else { "Heute ist nicht der 24.12." }

# Vergleichsoperatoren
$a = 1
if ($a -eq 1) { "Eins" } else { "<> Eins" }
if ($a -ge 0) { ">= Null" } else { "< Null" }
$datei = "bericht.txt"
if ($datei -like "*.txt") { "Text" }
if ("Sonntag" -match "Sonn") { "Sonntag" }
$farben = @("Rot", "Grün", "Blau")
$farben -contains "Grün"
"ABC" -ceq "abc"     # False: -ceq unterscheidet Groß-/Kleinschreibung

# Logische Operatoren
$x = 15; $y = 30
($x -gt $y) -and (($x -lt 20) -or ($y -lt 20))
-not ($x -gt $y)

# switch - mehrere passende Zweige würden alle ausgeführt; break beendet nach dem ersten
$farbe = "g"
switch ($farbe) {
    "r" { "Farbe ist rot." }
    "g" { "Farbe ist grün."; break }
    "b" { "Farbe ist blau." }
    default { "Diese Farbe kenne ich nicht." }
}

# for: im Handout werden 52 Wochenberichte kopiert - hier nur die Namen
for ($woche = 1; $woche -le 52; $woche += 13) {
    "Berichte\KW$woche.txt"
}

# while und do/until
$i = 10
while ($i -gt 0) { "Countdown: " + $i--; }
"Blast-off"
$j = 0
do { $j++ } until ($j -ge 3)
"j = $j"

# foreach (Befehl)
foreach ($n in 1, 2, 3) { "Schleifendurchlauf Nummer $n" }
foreach ($eintrag in Get-ChildItem -Path $env:TEMP -File -ErrorAction SilentlyContinue | Select-Object -First 20) {
    if ($eintrag.Length -gt 100KB) { $eintrag.Name + " " + $eintrag.Length }
}
