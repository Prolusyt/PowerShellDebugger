# Prozesse-Abfragen.ps1
# Quelle: Übungsblatt 04 (Windows PowerShell I), Aufgabe 1 a-g
# Das Skript liest nur Informationen - es beendet und verändert keine Prozesse.

# --- a) Hilfe holen ---
# Update-Help lädt die vollständige Hilfe aus dem Internet und braucht Administratorrechte.
# Es wird hier NICHT ausgeführt - in einer Admin-Konsole selbst eingeben:
#     Update-Help -UICulture en-US
Get-Help -Name Get-Process | Select-Object -Property Name, Synopsis

# --- b) Alle Prozesse anzeigen ---
# In der Konsole seitenweise:  Get-Process | Out-Host -Paging   (oder: help ... / more)
# Im Debugger gibt es kein Blättern, deshalb hier nur die ersten 15:
Get-Process | Select-Object -First 15 | Format-Table -AutoSize

# --- c) Arbeitsspeicher (Working Set) dieser PowerShell ---
# $PID ist die Prozess-ID der PowerShell, die gerade das Skript ausführt.
$ich = Get-Process -Id $PID
Write-Host "Diese PowerShell belegt $([math]::Round($ich.WorkingSet64 / 1MB, 1)) MB (WorkingSet64)."

# --- d) Prozesse absteigend nach Speicherbedarf ---
Get-Process | Sort-Object -Property WorkingSet64 -Descending | Select-Object -First 10 -Property Name, Id, WorkingSet64 | Format-Table -AutoSize

# --- e) Wie viele Methoden und Eigenschaften hat ein Prozess? ---
# Get-Member zeigt alle Mitglieder; Group-Object zählt sie nach Art (Property, Method, ...).
$winlogon = Get-Process -Name winlogon -ErrorAction SilentlyContinue | Select-Object -First 1
if ($null -eq $winlogon) {
    Write-Host "winlogon läuft hier nicht (z. B. unter Linux) - nehme die eigene PowerShell." -ForegroundColor Yellow
    $winlogon = $ich
}
$winlogon | Get-Member | Group-Object -Property MemberType | Select-Object -Property Name, Count | Format-Table -AutoSize

# --- f) Pfad der Programmdatei ---
# Bei Systemprozessen ist Path nur mit Administratorrechten lesbar, sonst leer.
Write-Host "Pfad: $($winlogon.Path)"

# --- g) Alle Prozesse mit Name und Pfad (2 Spalten) ---
Get-Process | Select-Object -Property Name, Path | Select-Object -First 15 | Format-Table -AutoSize
