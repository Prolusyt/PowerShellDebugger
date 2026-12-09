# ÜBUNG: Dieses Skript enthält absichtlich einen Fehler. Finde ihn mit der Analyse.
# Quelle: Übungsblatt 04, Aufgabe 1 (Prozesse filtern)
# Ziel: alle Prozesse, die mehr als 100 MB Arbeitsspeicher belegen.

foreach ($p in Get-Process) {
    if ($p.WorkingSet64 > 100MB) { $p.Name }
}
