# Schleifen.ps1
# Übersicht: for, while, do-while, do-until und if / elseif / else.
# Alle Beispiele verwenden einfache Zähler - am System wird nichts verändert.
# Am Ende fragt das Skript nach einer Zahl (Read-Host).

# --- 1. for-Schleife: zählt von 0 bis 9 ---
# Aufbau: for (Startwert; Bedingung; Schritt)
Write-Host "1) for-Schleife" -ForegroundColor Cyan
for ($i = 0; $i -lt 10; $i++) {
    Write-Host "  for: i = $i"
}

# --- 2. while-Schleife: prüft die Bedingung VOR jedem Durchlauf ---
Write-Host "2) while-Schleife" -ForegroundColor Cyan
$zaehler = 1
while ($zaehler -le 5) {
    Write-Host "  while: Durchlauf $zaehler"
    # Zähler erhöhen - ohne diese Zeile wäre es eine Endlosschleife!
    $zaehler = $zaehler + 1
}

# --- 3. do-while: läuft mindestens einmal, und zwar SOLANGE die Bedingung wahr ist ---
Write-Host "3) do-while-Schleife" -ForegroundColor Cyan
$nummer = 1
do {
    Write-Host "  do-while: Durchlauf $nummer"
    $nummer = $nummer + 1
} while ($nummer -le 3)

# --- 4. do-until: läuft mindestens einmal, und zwar BIS die Bedingung wahr ist ---
Write-Host "4) do-until-Schleife" -ForegroundColor Cyan
$wert = 1
do {
    Write-Host "  do-until: Durchlauf $wert"
    $wert = $wert + 1
} until ($wert -gt 3)

# --- 5. if / elseif / else ---
# Vergleiche in PowerShell: -eq (gleich), -ne (ungleich), -gt (größer), -lt (kleiner)
Write-Host "5) if / elseif / else" -ForegroundColor Cyan
$zahl = 7
if ($zahl -eq 5) {
    Write-Host "  $zahl ist genau 5."
}
elseif ($zahl -gt 5) {
    Write-Host "  $zahl ist größer als 5."
}
else {
    Write-Host "  $zahl ist kleiner als 5."
}

# --- 6. Eingabe mit Read-Host ---
# Read-Host liefert IMMER Text (String), auch wenn du eine Zahl eintippst.
# Mit [int] wird der Text in eine ganze Zahl umgewandelt, erst dann rechnet -gt richtig.
Write-Host "6) Eingabe" -ForegroundColor Cyan
$eingabe = Read-Host -Prompt "Gib eine ganze Zahl ein"
$eingabeZahl = [int]$eingabe
if ($eingabeZahl -gt 10) {
    Write-Host "  $eingabeZahl ist größer als 10."
}
elseif ($eingabeZahl -eq 10) {
    Write-Host "  $eingabeZahl ist genau 10."
}
else {
    Write-Host "  $eingabeZahl ist kleiner als 10."
}
