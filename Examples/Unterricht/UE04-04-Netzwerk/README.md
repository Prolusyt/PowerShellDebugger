# Netzwerk: IP-Adressen und DNS-Server

**Quelle:** Übungsblatt 04 – Windows PowerShell I – Aufgabe 4 a–c

Get-NetIPAddress mit -AddressFamily IPv4, nur die Adressen ausgeben und Get-DnsClientServerAddress.

## Dateien

| Datei | Art | Inhalt |
|---|---|---|
| `Netzwerk.ps1` | Musterlösung | Nur lesend. |
| `Netzwerk_Fehler1.ps1` | Übung (Fehler finden) | -AddressFamily kennt IPv4 und IPv6, nicht IP4. |

Beim Öffnen wird nichts ausgeführt. Befehle, die das System verändern würden, stehen nur mit `-WhatIf`
oder arbeiten in einem Übungsordner unter `%TEMP%\PSDebugger-Uebung`.
