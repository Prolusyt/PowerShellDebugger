# Hilfe-Alias-Member.ps1
# Quelle: PowerShell "Survival Guide" - Wichtige und hilfreiche Cmdlets
# Nur lesend.

# Hilfe (in der Konsole: help Get-Process -Examples / -Detailed / -Full)
Get-Help -Name Get-Process | Select-Object -Property Name, Synopsis
Get-Help -Name about_* | Select-Object -First 5 -Property Name

# Befehle suchen
Get-Command -Verb Get -Noun *Process* | Select-Object -Property Name, CommandType

# Aliase: gal gps  bzw.  gal -Definition Get-Process
Get-Alias -Name gps
Get-Alias -Definition Get-Process

# Eigenschaften und Methoden eines Objekts erkunden
$today = Get-Date
$today | Get-Member -MemberType Property | Select-Object -First 8 -Property Name
"Die Uhrzeit war " + $today.Hour + ":" + $today.Minute
"Die Uhrzeit ist " + (Get-Date).Hour + ":" + (Get-Date).Minute

# CPU-Zeit eines Prozesses (hier: dieser PowerShell)
(Get-Process -Id $PID).CPU

# Laufwerke und Provider
Get-PSDrive | Select-Object -Property Name, Provider
