# CIM-und-Formatierung.ps1
# Quelle: PowerShell "Survival Guide" - Anhang: CIM, Formatierung von Zeichenketten
# Nur lesend.

# CIM (Nachfolger von WMI)
Get-CimClass | Where-Object { $_.CimClassName -like "*disk*" } | Select-Object -First 5 -Property CimClassName
Get-CimInstance -ClassName Win32_LogicalDisk | Select-Object -Property DeviceID, Size, FreeSpace
(Get-CimInstance -ClassName Win32_Processor).LoadPercentage

# Formatierung mit dem -f Operator: {Index[,Breite][:Format]}
$var = "Hello"; $num = 42
"{0}" -f $var
"{0,16}" -f $var                 # rechtsbündig auf 16 Zeichen
"{0:D8}" -f $num                 # 00000042
"{0:P}" -f 0.42                  # Prozent
"Name ist {0,10} und Zahl ist {1:D4}" -f $var, $num
"{0:N2}" -f $num                 # 2 Nachkommastellen
$z = 123.3456789
$z.ToString("N2")
