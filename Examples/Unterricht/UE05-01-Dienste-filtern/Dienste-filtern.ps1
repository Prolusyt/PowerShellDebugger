# Dienste-filtern.ps1
# Quelle: Übungsblatt 05 (Windows PowerShell II), Aufgabe 1-3
# Nur lesend.
#
# (1) Ein Dienst ist ein Programm, das im Hintergrund ohne Benutzeroberfläche läuft
#     (oft schon vor der Anmeldung), z. B. die Druckwarteschlange "Spooler".
# (2) Unter Linux heißen Dienste "Daemons"; auf Englisch "services" -> Get-Service.
# Zu jeder Teilaufgabe gibt es zwei Wege: das Muster direkt bei Get-Service angeben,
# oder alle Dienste holen und mit Where-Object filtern.

# --- a) Name beginnt mit p oder s ---
Get-Service -Name p*, s* | Select-Object -Property Name, Status
Get-Service | Where-Object { $_.Name -like "p*" -or $_.Name -like "s*" } | Select-Object -Property Name, Status

# --- b) beginnt mit b ODER enthält oo ODER endet mit k ---
Get-Service -Name b*, *oo*, *k | Select-Object -Property Name, Status
Get-Service | Where-Object { $_.Name -match "^b|oo|k$" } | Select-Object -Property Name, Status

# --- c) beginnt mit h bis m (Bereich in eckigen Klammern) ---
Get-Service -Name [h-m]* | Select-Object -Property Name, Status
Get-Service | Where-Object { $_.Name -match "^[h-m]" } | Select-Object -Property Name, Status

# --- d) beginnt NICHT mit c bis w ---
Get-Service -Exclude [c-w]* | Select-Object -Property Name, Status
Get-Service | Where-Object { $_.Name -notmatch "^[c-w]" } | Select-Object -Property Name, Status
