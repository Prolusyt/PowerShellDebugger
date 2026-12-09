# Netzwerk.ps1
# Quelle: Übungsblatt 04, Aufgabe 4 a-c
# Nur lesend. Die Net*-Cmdlets gibt es unter Windows (Modul NetTCPIP / DnsClient).

# --- a) IPv4-Adressen des Rechners ---
Get-NetIPAddress -AddressFamily IPv4 | Select-Object -Property InterfaceAlias, IPAddress, PrefixLength | Format-Table -AutoSize

# --- b) Nur die Adressen (ohne Tabelle) ---
(Get-NetIPAddress -AddressFamily IPv4).IPAddress
# gleichwertig:  Get-NetIPAddress -AddressFamily IPv4 | Select-Object -ExpandProperty IPAddress

# --- c) Konfigurierte DNS-Server ---
Get-DnsClientServerAddress -AddressFamily IPv4 | Select-Object -Property InterfaceAlias, ServerAddresses | Format-Table -AutoSize
