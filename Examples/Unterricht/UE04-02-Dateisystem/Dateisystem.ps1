# Dateisystem.ps1
# Quelle: Übungsblatt 04, Aufgabe 2 a-d
# Das Skript liest nur - es verändert keine Dateien.

# --- a) Stammverzeichnis von C: inklusive versteckter und Systemdateien ---
# -Force zeigt auch versteckte und geschützte Einträge.
Get-ChildItem -Path C:\ -Force -ErrorAction SilentlyContinue | Select-Object -Property Mode, Name, Length

# --- b) Mitglieder von Datei- und Ordner-Objekten ---
$datei = Get-Item -Path C:\Windows\notepad.exe -ErrorAction SilentlyContinue
$ordner = Get-Item -Path C:\Windows -ErrorAction SilentlyContinue
if ($null -ne $datei) {
    Write-Host "Datei (FileInfo):" -ForegroundColor Cyan
    $datei | Get-Member | Group-Object -Property MemberType | Select-Object -Property Name, Count | Format-Table -AutoSize
}
if ($null -ne $ordner) {
    Write-Host "Ordner (DirectoryInfo):" -ForegroundColor Cyan
    $ordner | Get-Member | Group-Object -Property MemberType | Select-Object -Property Name, Count | Format-Table -AutoSize
}

# --- c) Die 10 größten Dateien in C:\Windows\System32 ---
Get-ChildItem -Path C:\Windows\System32 -File -ErrorAction SilentlyContinue |
    Sort-Object -Property Length -Descending |
    Select-Object -First 10 -Property Name, @{ Name = "MB"; Expression = { [math]::Round($_.Length / 1MB, 1) } } |
    Format-Table -AutoSize

# --- d) Alle .jpg-Dateien unter C:\Windows größer als 1,2 MiB (rekursiv) ---
# 1.2MB ist in PowerShell 1,2 * 1024 * 1024 Bytes (also eigentlich MiB).
Get-ChildItem -Path C:\Windows -Recurse -Filter *.jpg -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Length -gt 1.2MB } |
    Select-Object -Property FullName, Length
