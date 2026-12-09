# Provider-und-Variablen.ps1
# Quelle: Übungsblatt 04, Aufgabe 3 a-c
# Das Skript liest nur. Push-Location/Pop-Location bringen dich am Ende zurück.

# --- a) Welche Laufwerke (Provider) gibt es? ---
Get-PSDrive | Select-Object -Property Name, Provider, Root | Format-Table -AutoSize
Get-PSProvider | Select-Object -Property Name, Drives | Format-Table -AutoSize

# --- b) Freier Platz auf C: in Byte ---
$c = Get-PSDrive -Name C -ErrorAction SilentlyContinue
if ($null -ne $c) {
    Write-Host "Frei auf C: $($c.Free) Byte ($([math]::Round($c.Free / 1GB, 1)) GB)"
}
# Alternativ über CIM:  Get-CimInstance -ClassName Win32_LogicalDisk -Filter "DeviceID='C:'" | Select-Object -Property FreeSpace

# --- c) Das Laufwerk, auf dem die Variablen "wohnen": Variable: ---
Push-Location -Path Variable:
Get-ChildItem -Path Variable: | Select-Object -First 10 -Property Name, Value
Pop-Location

# --- c ii) Automatische Variablen ---
Write-Host "`$HOME           = $HOME            (Benutzerordner)"
Write-Host "`$PID            = $PID             (Prozess-ID dieser PowerShell)"
Write-Host "`$PWD            = $PWD             (aktueller Ordner)"
Get-Date | Out-Null
Write-Host "`$?              = $?               (war der letzte Befehl erfolgreich?)"
Write-Host "`$PSVersionTable = $($PSVersionTable.PSVersion)  (Version der PowerShell)"
# $_ ist das aktuelle Objekt in der Pipeline - es gibt es nur in einem Pipeline-Block:
1..3 | ForEach-Object { Write-Host "`$_ ist gerade $_" }
# Umgebungsvariablen wie $env:windir liegen NICHT auf Variable:, sondern auf Env:
Write-Host "`$env:windir     = $env:windir"
