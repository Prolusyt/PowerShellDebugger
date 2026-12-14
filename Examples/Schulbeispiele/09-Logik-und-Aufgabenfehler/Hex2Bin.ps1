<#
    hex2bin.ps1 (Musterlösung)
    Ein Skript (keine Funktion!), das eine Hexadezimalzahl in eine Binärzahl umrechnet.
    Aufruf: .\Hex2Bin.ps1 -Hex FF
#>
param([string]$Hex = "FF")

try {
    $zahl = [Convert]::ToInt32($Hex, 16)
}
catch {
    Write-Host "Ungültige Hexadezimalzahl: $Hex"
    return
}

[Convert]::ToString($zahl, 2)
