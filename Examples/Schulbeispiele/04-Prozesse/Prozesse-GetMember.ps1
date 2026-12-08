# Prozesse-GetMember.ps1
# Get-Member zeigt, welche Eigenschaften (Property) und Methoden (Method)
# ein Objekt hat. So findest du z. B. heraus, dass es "WorkingSet64" gibt.
# Das Skript liest nur Informationen und verändert nichts.

# --- 1. Alles anzeigen, was ein Prozess-Objekt hat ---
# Ganz oben steht der TypeName: System.Diagnostics.Process
Get-Process | Get-Member

# --- 2. Nur die Eigenschaften (Daten) ---
Get-Process -Id $PID | Get-Member -MemberType Property

# --- 3. Nur die Methoden (Aktionen, die ein Objekt ausführen kann) ---
Get-Process -Id $PID | Get-Member -MemberType Method

# --- 4. Gezielt suchen: alle Mitglieder mit "WorkingSet" im Namen ---
Get-Process -Id $PID | Get-Member -Name "*WorkingSet*"

# --- 5. Den Typ eines Objekts direkt abfragen ---
$ichSelbst = Get-Process -Id $PID
$typ = $ichSelbst.GetType()
Write-Host "Der Typ eines Prozess-Objekts heißt $($typ.FullName)" -ForegroundColor Cyan

# --- 6. Eine Methode aufrufen ---
# Refresh() liest die aktuellen Werte des Prozesses neu ein (ändert nichts).
# Hinweis: Die Methode Kill() würde einen Prozess sofort beenden - hier NICHT verwenden!
$ichSelbst.Refresh()
Write-Host "WorkingSet64 nach Refresh() = $($ichSelbst.WorkingSet64) Bytes"
