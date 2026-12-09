# Registry-Laufwerk.ps1
# Quelle: Übungsblatt 04, Aufgabe 8
# Liest den Wert HideFileExt (Dateiendungen ausblenden) - ändert NICHTS.
# Das Ändern zeigt Schulbeispiele\07-Registry\HideFileExt-Aendern.ps1.

# --- a) Das Laufwerk für HKEY_CURRENT_USER heißt HKCU: ---
Get-PSDrive -PSProvider Registry | Select-Object -Property Name, Root

$schluessel = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"
if (Test-Path -Path $schluessel) {
    $wert = (Get-ItemProperty -Path $schluessel -Name HideFileExt -ErrorAction SilentlyContinue).HideFileExt
    if ($wert -eq 1) {
        Write-Host "Dateiendungen werden AUSGEBLENDET (HideFileExt = 1)." -ForegroundColor Yellow
        Write-Host "Gefahr: 'Rechnung.pdf.exe' sieht dann aus wie 'Rechnung.pdf'."
    }
    elseif ($wert -eq 0) {
        Write-Host "Dateiendungen werden angezeigt (HideFileExt = 0)." -ForegroundColor Green
    }
    else {
        Write-Host "HideFileExt ist nicht gesetzt (Windows-Standard: ausgeblendet)."
    }
}
else {
    Write-Host "Der Schlüssel existiert hier nicht (kein Windows?)."
}

# Explorer neu starten, damit eine Änderung wirkt - hier nur als Simulation:
Stop-Process -Name explorer -WhatIf
