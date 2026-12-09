# Eingabe-und-Datei.ps1
# Quelle: PowerShell "Survival Guide" - Eingabe von der Konsole, Out-File, -WhatIf/-Confirm
# Fragt nach einem Namen und schreibt ihn in eine Datei unter %TEMP%\PSDebugger-Uebung.

$name = Read-Host "Bitte Namen angeben"
Write-Host "Hallo" $name

$ordner = Join-Path -Path $env:TEMP -ChildPath "PSDebugger-Uebung"
New-Item -ItemType Directory -Path $ordner -Force | Out-Null
$datei = Join-Path -Path $ordner -ChildPath "myfile.txt"
"Hallo $name" | Out-File -FilePath $datei -Encoding UTF8
Get-Content -Path $datei

# -WhatIf: zeigt nur, was Remove-Item tun WÜRDE - die Datei bleibt erhalten.
Remove-Item -Path $datei -WhatIf
