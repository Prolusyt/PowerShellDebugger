<#
    hex2bin.ps1 (FEHLERHAFT)
    Ein Skript, das eine Hexadezimalzahl in eine Binärzahl umrechnet.
    Aufruf: .\Hex2Bin_Fehler1.ps1 FF
#>
# Fehler: Es wird nur eine Funktion definiert, aber nie aufgerufen
function hex2bin {
    param([string]$Hex)
    # Fehler: Basis 2 statt 16 für eine Hexadezimalzahl
    $zahl = [Convert]::ToInt32($Hex, 2)
    [Convert]::ToString($zahl, 2)
}
