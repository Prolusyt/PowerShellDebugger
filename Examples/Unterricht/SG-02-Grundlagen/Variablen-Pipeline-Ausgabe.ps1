# Variablen-Pipeline-Ausgabe.ps1
# Quelle: PowerShell "Survival Guide" - Befehlsliste, Pipeline, Kommentare, Variablen, Ausgabe
# Nur lesend.

# Befehlsliste: mehrere Befehle mit ; getrennt
$a = 5; $b = 6
$c = $a + $b
$c

<# Blockkommentar:
   gilt über mehrere Zeilen #>
$myString = "Hallo"
$yourString = " Welt"
$myString + $yourString
$myString *= 5          # entspricht $myString = $myString * 5
$myString

# Pipeline: Top 10 nach CPU-Sekunden
Get-Process | Sort-Object -Property CPU -Descending | Select-Object -Property Name, CPU -First 10

# Ausgabe auf die Konsole
"Hallo Welt"
$gruss = "Gruezi"
$gruss
Write-Host "Hallo Welt" $gruss -ForegroundColor Blue

# Allgemeine Parameter: -ErrorAction unterdrückt einen erwarteten Fehler
Get-Item -Path "C:\Temp\nichtvorhanden.txt" -ErrorAction SilentlyContinue
Write-Host "Weiter geht's - der Fehler wurde unterdrückt. `$ErrorActionPreference = $ErrorActionPreference"
