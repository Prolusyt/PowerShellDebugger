@echo off
rem PowerShell Debugger - Ausfuehren und Debuggen einrichten (ohne Administratorrechte)
rem Set up running and debugging (no administrator rights)
rem
rem Startet Ausfuehrung-einrichten.ps1. "-ExecutionPolicy Bypass" gilt NUR fuer diesen einen
rem PowerShell-Prozess, damit das Einrichtungsskript auf einem PC mit "Restricted" ueberhaupt
rem starten kann. Es aendert nichts dauerhaft; jede Aenderung fragt das Skript vorher nach (J/N).
rem "-ExecutionPolicy Bypass" only applies to this one PowerShell process so that the setup script
rem can start on a PC with "Restricted". Every change is confirmed first (Y/N).
rem
rem Optionen / options:  -Pruefen (nur pruefen / check only)   -Rueckgaengig (rueckgaengig / undo)
chcp 65001 >nul
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Ausfuehrung-einrichten.ps1" %*
set RC=%ERRORLEVEL%
echo.
pause
exit /b %RC%
