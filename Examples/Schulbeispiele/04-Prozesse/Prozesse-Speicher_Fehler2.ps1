# ÜBUNG: Dieses Skript enthält absichtlich Fehler. Finde sie mit dem Debugger.
# Prozesse-Speicher_Fehler2.ps1
# Zeigt, welche Prozesse am meisten Arbeitsspeicher (RAM) belegen.
# Das Skript liest nur Informationen - es beendet oder verändert keine Prozesse.
#
# Wichtige Eigenschaft: WorkingSet64 = belegter Arbeitsspeicher in Bytes.
# Welche Eigenschaften es sonst noch gibt, zeigt Prozesse-GetMember.ps1.

# --- 1. Wie viele Prozesse laufen gerade? ---
$alleProzesse = Get-Process
$messung = $alleProzesse | Measure-Object
Write-Host "Es laufen gerade $($messung.Count) Prozesse." -ForegroundColor Cyan

# --- 2. Die 10 Prozesse mit dem meisten Speicher ---
# Sort-Object -Descending: absteigend sortieren (größter Wert zuerst)
# Select-Object -First 10: nur die ersten 10 behalten, und nur diese drei Spalten
$top10 = $alleProzesse | Format-Table -Property Name, Path, WorkingSet64 | Sort-Object -Property WorkingSet64 -Descending | Select-Object -First 10

Write-Host ""
Write-Host "Top 10 nach Arbeitsspeicher (in Bytes):" -ForegroundColor Cyan
# Hinweis: Path ist bei manchen Systemprozessen leer (dafür bräuchte man Adminrechte).
$top10 | Format-Table -AutoSize

# --- 3. Umrechnen in MB mit einer for-Schleife ---
# 1MB = 1048576 Bytes. [math]::Round(Wert, 1) rundet auf eine Nachkommastelle.
Write-Host "Top 10 in MB (for-Schleife):" -ForegroundColor Cyan
for ($i = 0; $i -lt $top10.Count; $i++) {
    $prozess = $top10[$i]
    $speicherInMB = [math]::Round($prozess.WorkingSet64 / 1MB, 1)
    $platz = $i + 1
    Write-Host "$platz. $($prozess.Name) - $speicherInMB MB"
}

# --- 4. Dasselbe mit einer berechneten Eigenschaft (calculated property) ---
# @{ Name = "Spaltenname"; Expression = { ... } } erzeugt eine neue Spalte.
# $_ ist dabei der Prozess, der gerade bearbeitet wird.
Write-Host ""
Write-Host "Top 10 in MB (berechnete Eigenschaft):" -ForegroundColor Cyan
$top10MB = $alleProzesse | Sort-Object -Property WorkingSet64 -Descending | Select-Object -First 10 -Property Name, @{ Name = "SpeicherMB"; Expression = { [math]::Round($_.WorkingSet64 / 1MB, 1) } }
$top10MB | Format-Table -AutoSize

# --- 5. Prozesse mit mehr als 100 MB ---
$grosseProzesse = $alleProzesse | Where-Object { $_.WorkingSet64 -gt 100MB } | Select-Object -Property Name, WorkingSet64
$messungGross = $grosseProzesse | Measure-Object
Write-Host "Prozesse mit mehr als 100 MB: $($messungGross.Count)" -ForegroundColor Cyan

# --- 6. Informationen über die eigene PowerShell ---
# $PID ist eine automatische Variable: die Prozess-ID dieser PowerShell.
$ichSelbst = Get-Process -Id $PID
$eigenerSpeicherMB = [math]::Round($ichSelbst.WorkingSet64 / 1MB, 1)
Write-Host ""
Write-Host "Diese PowerShell:" -ForegroundColor Cyan
Write-Host "  Name       = $($ichSelbst.Name)"
Write-Host "  Prozess-ID = $($ichSelbst.Id)"
Write-Host "  Gestartet  = $($ichSelbst.StartTime)"
Write-Host "  Speicher   = $eigenerSpeicherMB MB"
Write-Host "  Pfad       = $($ichSelbst.Path)"
