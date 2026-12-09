# Registry-NET-COM.ps1
# Quelle: PowerShell "Survival Guide" - Registry, .NET-Klassen und -Methoden, COM-Objekte
# Liest nur. Das COM-Beispiel öffnet ein Fenster zur Ordnerauswahl (Abbrechen ist in Ordnung).

# Registry als Laufwerk (lesen)
Get-ChildItem -Path HKLM:\SOFTWARE -ErrorAction SilentlyContinue | Select-Object -First 5 -Property PSChildName
Get-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -ErrorAction SilentlyContinue |
    Select-Object -Property HideFileExt, Hidden

# .NET-Methoden von Strings
"Hallo Welt" | Get-Member -MemberType Method | Select-Object -First 5 -Property Name
"Hallo Welt".ToUpper()

# ACHTUNG, Stolperfalle aus dem Handout: .Replace() ist die .NET-Methode und ersetzt
# Text WÖRTLICH - "W\w*" wird dort nicht als regulärer Ausdruck verstanden:
"Hallo Welt".Replace("W\w*", "Kollege")      # -> Hallo Welt (nichts ersetzt)
# Mit dem PowerShell-Operator -replace ist das Muster ein regulärer Ausdruck:
"Hallo Welt" -replace "W\w*", "Kollege"      # -> Hallo Kollege

# Ereignisprotokoll lesen (die 5 neuesten Einträge des System-Protokolls)
Get-WinEvent -LogName System -MaxEvents 5 -ErrorAction SilentlyContinue |
    Select-Object -Property TimeCreated, Id, ProviderName

# COM-Objekt: Ordner auswählen über die Windows-Shell
$myShell = New-Object -ComObject "Shell.Application"
$myFolder = $myShell.BrowseForFolder(0, "Bitte Ordner auswählen", 0, 0)
if ($null -ne $myFolder) { Write-Host "Ausgewählt:" $myFolder.Self.Path } else { Write-Host "Kein Ordner gewählt." }
