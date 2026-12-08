# ÜBUNG: Dieses Skript enthält absichtlich Fehler. Finde sie mit dem Debugger.
# HideFileExt-Lesen_Fehler1.ps1
# Liest (NUR LESEN!) eine Explorer-Einstellung aus der Registry:
# "Erweiterungen bei bekannten Dateitypen ausblenden".
#
# Registry-Schlüssel: HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced
# Wert:               HideFileExt
#   1 = Dateiendungen werden ausgeblendet (du siehst "Foto" statt "Foto.jpg")
#   0 = Dateiendungen sind sichtbar
#
# HKCU: ist ein PowerShell-Laufwerk für HKEY_CURRENT_USER (deine eigenen Einstellungen).

$schluessel = "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"

# Get-ItemProperty liest Werte aus einem Registry-Schlüssel.
# -ErrorAction SilentlyContinue: Falls der Wert fehlt, gibt es keine rote Fehlermeldung.
$eintrag = Get-ItemProperty -Path $schluessel -Name HideFileExt -ErrorAction SilentlyContinue

if ($null -eq $eintrag) {
    Write-Host "Der Wert HideFileExt wurde nicht gefunden."
    Write-Host "Dann gilt die Windows-Standardeinstellung: Dateiendungen sind ausgeblendet."
}
else {
    $wert = $eintrag.HideFileExt
    Write-Host "HideFileExt = $wert" -ForegroundColor Cyan
    if ($wert -eq 1) {
        Write-Host "Bedeutung: Dateiendungen sind AUSGEBLENDET (z. B. 'Bericht' statt 'Bericht.docx')."
    }
    elseif ($wert -eq 0) {
        Write-Host "Bedeutung: Dateiendungen sind SICHTBAR (z. B. 'Bericht.docx')."
    }
    else {
        Write-Host "Unbekannter Wert - erwartet wird 0 oder 1."
    }
}
