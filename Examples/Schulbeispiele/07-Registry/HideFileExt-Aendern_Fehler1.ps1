# ÜBUNG: Dieses Skript enthält absichtlich Fehler. Finde sie mit dem Debugger.
# HideFileExt-Aendern_Fehler1.ps1
# ÄNDERT eine Explorer-Einstellung in der Registry: Dateiendungen sichtbar machen.
# Dazu wird der Wert HideFileExt auf 0 gesetzt.
#
# Sicherheit:
#   - Das Skript fragt vorher nach. Nur bei der Antwort "j" wird etwas geändert.
#   - Betroffen ist nur DEIN Benutzerkonto (HKCU = HKEY_CURRENT_USER).
#     Dafür sind keine Administratorrechte nötig.
#   - Rückgängig machen: dieselbe Zeile mit -Value 1 ausführen
#     oder im Explorer: Ansicht > Anzeigen > Dateinamenerweiterungen.

$schluessel = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"

# Zuerst den aktuellen Wert anzeigen (nur lesen)
$eintrag = Get-ItemProperty -Path $schluessel -Name HideFileExt -ErrorAction SilentlyContinue
if ($null -eq $eintrag) {
    Write-Host "Aktueller Wert von HideFileExt: (nicht vorhanden)"
}
else {
    Write-Host "Aktueller Wert von HideFileExt: $($eintrag.HideFileExt)"
}

# Sicherheitsabfrage
$antwort = Read-Host -Prompt "Willst du die Einstellung wirklich ändern? (j/n)"

if ($antwort -eq "j") {
    # Set-ItemProperty schreibt den neuen Wert in die Registry.
    Set-ItemProperty -Path $schluessel -Nmae HideFileExt -Value 0
    Write-Host "Erledigt: HideFileExt ist jetzt 0 (Dateiendungen sichtbar)." -ForegroundColor Green
    Write-Host "Der Explorer zeigt die Änderung oft erst nach einem Neustart des Explorers an:"
    Write-Host "  - Explorer-Fenster schließen und neu öffnen bzw. mit F5 aktualisieren, oder"
    Write-Host "  - Task-Manager > 'Windows-Explorer' > Rechtsklick > 'Neu starten', oder"
    Write-Host "  - dich abmelden und wieder anmelden."
}
else {
    Write-Host "Abgebrochen. Es wurde nichts geändert."
}
