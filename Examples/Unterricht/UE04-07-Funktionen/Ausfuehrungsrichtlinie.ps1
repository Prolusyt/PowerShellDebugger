# Ausfuehrungsrichtlinie.ps1
# Quelle: Übungsblatt 04, Aufgabe 7 c i (Execution Policy)
#
# Zeigt die Ausführungsrichtlinien an. Das Ändern steht nur mit -WhatIf da:
# es wird angezeigt, was passieren WÜRDE. Dieses Programm ändert die Richtlinie nie selbst.
# RemoteSigned für den aktuellen Benutzer erlaubt lokale, nicht signierte Skripte;
# heruntergeladene Skripte brauchen weiterhin eine Signatur (oder Unblock-File).

Get-ExecutionPolicy -List

Set-ExecutionPolicy -ExecutionPolicy RemoteSigned -Scope CurrentUser -WhatIf
