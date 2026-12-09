# Datei-1MiB.ps1
# Quelle: Übungsblatt 04, Aufgabe 5 c
# Legt eine Datei mit genau 1 MiB Text (+ 2 Byte Zeilenende) an.
# Die Datei landet in einem Übungsordner unter %TEMP% - nichts anderes wird verändert.

$ordner = Join-Path -Path $env:TEMP -ChildPath "PSDebugger-Uebung"
New-Item -ItemType Directory -Path $ordner -Force | Out-Null
$ziel = Join-Path -Path $ordner -ChildPath "1mb.txt"

# Tipp 1: klein anfangen. Das Muster hat 16 Zeichen; 1 MiB = 1048576 Byte = 16 * 65536.
$muster = "0123456789abcdef"
$inhalt = $muster * 65536
Write-Host "Länge des Textes: $($inhalt.Length) Zeichen"

# Tipp 2: ASCII schreibt 1 Byte pro Zeichen; Out-File hängt CR+LF (2 Byte) an.
$inhalt | Out-File -FilePath $ziel -Encoding ascii
$groesse = (Get-Item -Path $ziel).Length
Write-Host "Dateigröße: $groesse Byte (erwartet: 1048578)"
Write-Host "Datei: $ziel"
