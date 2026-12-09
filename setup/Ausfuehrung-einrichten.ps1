<#
.SYNOPSIS
    Richtet den PC so ein, dass der PowerShell Debugger Skripte ausführen und debuggen kann –
    OHNE Administratorrechte. / Sets up this PC so that PowerShell Debugger can run and debug
    scripts – WITHOUT administrator rights.

.DESCRIPTION
    Wird nur gestartet, wenn DU es startest (Doppelklick auf Ausfuehrung-einrichten.cmd).
    Jede Änderung wird vorher angezeigt und erst nach deiner Bestätigung (J) gemacht.

    1. Prüft die Ausführungsrichtlinie (Execution Policy). Auf Windows-11-PCs steht sie ab Werk auf
       "Restricted": dann dürfen keine Skriptdateien laufen. Auf Wunsch wird sie NUR FÜR DEINEN
       BENUTZER (Scope CurrentUser) auf "RemoteSigned" gesetzt:
         - eigene Skripte auf diesem PC dürfen laufen,
         - aus dem Internet geladene Skripte nur, wenn sie signiert sind oder freigegeben wurden.
       Das braucht keine Administratorrechte und ändert nichts für andere Benutzer.
       Für PowerShell 7 (pwsh), falls installiert, genauso.
    2. Entfernt die Markierung "aus dem Internet" (Zone.Identifier) NUR von den Dateien dieses
       Programms (Programmordner, Examples, Worker …) – nicht von anderen Dateien.
    3. Testet mit einem kleinen Testskript in %TEMP%, ob Skripte jetzt laufen, und löscht es wieder.

    Was dieses Skript NIE macht: Administratorrechte anfordern, die Richtlinie für den ganzen PC
    (LocalMachine) ändern, "Unrestricted" oder "Bypass" dauerhaft setzen, Defender oder andere
    Sicherheitseinstellungen ändern, etwas herunterladen oder hochladen.
    Setzt eine Gruppenrichtlinie (Schule/Firma) die Richtlinie, kann und will es nichts ändern.

    Rückgängig machen: Ausfuehrung-einrichten.cmd -Rueckgaengig

.PARAMETER Pruefen
    Nur prüfen und anzeigen, nichts ändern. / Check only, change nothing.
.PARAMETER Rueckgaengig
    Die Richtlinie für deinen Benutzer wieder auf "nicht festgelegt" (Undefined) setzen.
    / Reset the current-user policy to Undefined.
.PARAMETER Ja
    Nicht nachfragen (für Fortgeschrittene). / Do not ask (advanced).
#>
[CmdletBinding()]
param(
    [Alias('Check')][switch]$Pruefen,
    [Alias('Undo')][switch]$Rueckgaengig,
    [Alias('Yes')][switch]$Ja
)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'

$de = (Get-UICulture).Name -like 'de*'
function T([string]$deText, [string]$enText) { if ($de) { $deText } else { $enText } }
function Say([string]$text, [ConsoleColor]$color = [ConsoleColor]::Gray) { Write-Host $text -ForegroundColor $color }
function Ok([string]$text) { Say ("  [OK]  " + $text) Green }
function Warn([string]$text) { Say ("  [!]   " + $text) Yellow }
function Info([string]$text) { Say ("        " + $text) Gray }
function Ask([string]$question) {
    if ($Ja) { return $true }
    $answer = Read-Host ("  " + $question + (T ' [J/N]' ' [Y/N]'))
    return $answer -match '^\s*(j|ja|y|yes)\s*$'
}

# The .cmd starts this script with "-ExecutionPolicy Bypass" (otherwise it could not run at all on a
# PC with "Restricted"). That only applies to this one process and is passed on to child processes
# through this environment variable – remove it, so the checks below see the REAL setting.
Remove-Item -Path Env:PSExecutionPolicyPreference -ErrorAction SilentlyContinue

$allowed = @('RemoteSigned', 'Unrestricted', 'Bypass')
$programDir = $PSScriptRoot
$changed = $false
$problems = 0

Say ''
Say (T 'PowerShell Debugger – Ausführen und Debuggen einrichten (ohne Administratorrechte)' 'PowerShell Debugger – set up running and debugging (no administrator rights)') Cyan
Say ('=' * 78) Cyan
if ($Pruefen) { Say (T 'Nur prüfen: es wird nichts geändert.' 'Check only: nothing is changed.') Cyan }

# --------------------------------------------------------------------------------------------
# 0. Environment
# --------------------------------------------------------------------------------------------
$isAdmin = $false
try {
    $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
} catch { }
if ($isAdmin) {
    Info (T 'Hinweis: Dieses Fenster läuft als Administrator. Das ist NICHT nötig – die Einstellung gilt trotzdem nur für deinen Benutzer.' `
            'Note: this window runs as administrator. That is NOT needed – the setting still only applies to your user.')
}

$languageMode = $ExecutionContext.SessionState.LanguageMode
if ([string]$languageMode -ne 'FullLanguage') {
    Warn (T "PowerShell läuft im eingeschränkten Sprachmodus ($languageMode)." "PowerShell runs in restricted language mode ($languageMode).")
    Info (T 'Das wird von AppLocker oder WDAC (Schul-/Firmenrichtlinie) erzwungen. Das kann und will dieses Skript nicht ändern.' `
            'This is enforced by AppLocker or WDAC (school/company policy). This script cannot and will not change that.')
    Info (T 'Der Debugger funktioniert trotzdem zum Analysieren und Erklären; Ausführen ist dann nicht möglich.' `
            'The debugger still works for analysis and explanations; running is not possible then.')
    exit 2
}

# --------------------------------------------------------------------------------------------
# 1. Execution policy – Windows PowerShell 5.1 and PowerShell 7
# --------------------------------------------------------------------------------------------
# Child processes: native stderr must not become a terminating error (Windows PowerShell 5.1), and
# commands go in as -EncodedCommand, because 5.1 passes embedded quotes to programs incorrectly.
function Invoke-Native([string]$exe, [string[]]$argList) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $exe @argList 2>&1 | ForEach-Object { [string]$_ } }
    finally { $ErrorActionPreference = $old }
}
function Invoke-PS([string]$exe, [string]$script) {
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
    Invoke-Native $exe @('-NoLogo', '-NoProfile', '-NonInteractive', '-EncodedCommand', $encoded)
}

function Get-PolicyInfo([string]$exe) {
    # A new process: -EncodedCommand is not subject to the execution policy, and there is no Process scope from this one
    $out = Invoke-PS $exe 'Get-ExecutionPolicy -List | ForEach-Object { "$($_.Scope)=$($_.ExecutionPolicy)" }; "Effective=$(Get-ExecutionPolicy)"'
    $map = @{}
    foreach ($line in @($out)) { if ([string]$line -match '^(\w+)=(\w+)$') { $map[$Matches[1]] = $Matches[2] } }
    return $map
}

function Set-UserPolicy([string]$exe, [string]$name, [string]$policy) {
    # In a separate process, so no Process-scope setting can override (and confuse) the result
    $cmd = "try { Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy $policy -Force -ErrorAction Stop } catch { if (`$_.FullyQualifiedErrorId -notlike 'ExecutionPolicyOverride*') { Write-Output ('ERROR: ' + `$_.Exception.Message); exit 1 } }"
    $result = Invoke-PS $exe $cmd
    if ($LASTEXITCODE -ne 0) { Warn ("$name : " + ($result -join ' ')); return $false }
    return $true
}

$engines = @(@{ Name = 'Windows PowerShell 5.1'; Exe = (Join-Path $PSHOME 'powershell.exe') })
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    $engines = @(@{ Name = 'Windows PowerShell 5.1'; Exe = (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') })
}
$pwsh = Get-Command -Name pwsh.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($pwsh) { $engines += @{ Name = 'PowerShell 7'; Exe = $pwsh.Source } }

foreach ($engine in $engines) {
    Say ''
    Say ("1. " + (T 'Ausführungsrichtlinie' 'Execution policy') + " – $($engine.Name)") White
    if (-not (Test-Path -LiteralPath $engine.Exe)) { Warn (T "nicht gefunden: $($engine.Exe)" "not found: $($engine.Exe)"); $problems++; continue }
    $p = Get-PolicyInfo $engine.Exe
    if (-not $p.ContainsKey('Effective')) { Warn (T 'Konnte die Richtlinie nicht lesen.' 'Could not read the policy.'); $problems++; continue }
    Info ((T 'Wirksam' 'Effective') + ": $($p['Effective'])   (MachinePolicy=$($p['MachinePolicy']), UserPolicy=$($p['UserPolicy']), CurrentUser=$($p['CurrentUser']), LocalMachine=$($p['LocalMachine']))")

    $gpo = @('MachinePolicy', 'UserPolicy' | Where-Object { $p.ContainsKey($_) -and $p[$_] -ne 'Undefined' })
    if ($Rueckgaengig) {
        if ($p['CurrentUser'] -eq 'Undefined') { Ok (T 'Für deinen Benutzer ist nichts festgelegt – nichts zu tun.' 'Nothing is set for your user – nothing to do.'); continue }
        if ($Pruefen) { Info (T "Würde CurrentUser von $($p['CurrentUser']) auf Undefined zurücksetzen." "Would reset CurrentUser from $($p['CurrentUser']) to Undefined."); continue }
        if (Ask (T "Richtlinie für deinen Benutzer ($($p['CurrentUser'])) zurücksetzen?" "Reset the policy for your user ($($p['CurrentUser']))?")) {
            if (Set-UserPolicy $engine.Exe $engine.Name 'Undefined') { Ok (T 'Zurückgesetzt.' 'Reset.'); $changed = $true } else { $problems++ }
        }
        continue
    }
    if ($gpo.Count -gt 0) {
        $where = $gpo -join ', '
        if ($allowed -contains $p['Effective']) { Ok (T "Durch Gruppenrichtlinie ($where) erlaubt: $($p['Effective'])." "Allowed by group policy ($where): $($p['Effective'])."); continue }
        Warn (T "Die Richtlinie wird von einer Gruppenrichtlinie ($where) vorgegeben: $($p['Effective'])." "The policy is set by group policy ($where): $($p['Effective']).")
        Info (T 'Das kann nur die IT (Administration) ändern. Dieses Skript ändert daran nichts.' 'Only IT (administrators) can change that. This script does not touch it.')
        $problems++
        continue
    }
    if ($allowed -contains $p['Effective']) { Ok (T "Skripte dürfen laufen ($($p['Effective'])) – nichts zu tun." "Scripts may run ($($p['Effective'])) – nothing to do."); continue }

    Warn (T "Mit '$($p['Effective'])' dürfen keine (unsignierten) Skriptdateien laufen – Ausführen und Debuggen werden blockiert." `
            "With '$($p['Effective'])' no (unsigned) script files may run – running and debugging are blocked.")
    Info (T 'Vorschlag: RemoteSigned NUR für deinen Benutzer (keine Administratorrechte nötig):' 'Suggestion: RemoteSigned for YOUR USER ONLY (no administrator rights needed):')
    Info (T '  - eigene Skripte auf diesem PC dürfen laufen' '  - your own scripts on this PC may run')
    Info (T '  - aus dem Internet geladene Skripte nur, wenn signiert oder freigegeben (Rechtsklick > Eigenschaften > Zulassen)' '  - downloaded scripts only if signed or unblocked (right-click > Properties > Unblock)')
    Info (T '  - andere Benutzer und der restliche PC bleiben unverändert' '  - other users and the rest of the PC stay unchanged')
    if ($Pruefen) { Info (T 'Würde setzen: Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy RemoteSigned' 'Would run: Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy RemoteSigned'); $problems++; continue }
    if (Ask (T 'Für deinen Benutzer auf RemoteSigned setzen?' 'Set to RemoteSigned for your user?')) {
        if (Set-UserPolicy $engine.Exe $engine.Name 'RemoteSigned') {
            $after = Get-PolicyInfo $engine.Exe
            if ($allowed -contains $after['Effective']) { Ok (T "Gesetzt. Wirksam jetzt: $($after['Effective'])." "Done. Effective now: $($after['Effective'])."); $changed = $true }
            else { Warn (T "Gesetzt, aber wirksam ist weiterhin $($after['Effective'])." "Set, but the effective policy is still $($after['Effective'])."); $problems++ }
        } else { $problems++ }
    } else {
        Info (T 'Nicht geändert. Ausführen und Debuggen bleiben blockiert; Analysieren und Erklären funktionieren trotzdem.' 'Not changed. Running and debugging stay blocked; analysis and explanations still work.')
        $problems++
    }
}

# --------------------------------------------------------------------------------------------
# 2. "Downloaded from the internet" mark on the program's own files
# --------------------------------------------------------------------------------------------
Say ''
Say ("2. " + (T 'Markierung "aus dem Internet" an den Programmdateien' '"Downloaded from the internet" mark on the program files')) White
$files = New-Object System.Collections.Generic.List[System.IO.FileInfo]
if ($programDir -and (Test-Path -LiteralPath $programDir)) {
    # top level: only this program's own files (the folder could also be "Downloads")
    $isPortable = Test-Path -LiteralPath (Join-Path $programDir 'Worker')
    foreach ($f in Get-ChildItem -LiteralPath $programDir -File -Force) {
        if ($f.Name -like 'PowerShellDebugger*' -or $f.Name -like 'Ausfuehrung-einrichten*' -or ($isPortable -and $f.Extension -in '.dll', '.json', '.md', '.txt', '.exe')) { $files.Add($f) }
    }
    foreach ($sub in 'Examples', 'Worker', 'Data', 'KnowledgeBase', 'Documentation', 'de', 'runtimes') {
        $dir = Join-Path $programDir $sub
        if (Test-Path -LiteralPath $dir) { foreach ($f in Get-ChildItem -LiteralPath $dir -File -Recurse -Force) { $files.Add($f) } }
    }
}
$marked = @($files | Where-Object { Get-Item -LiteralPath $_.FullName -Stream 'Zone.Identifier' -ErrorAction SilentlyContinue })
if ($marked.Count -eq 0) {
    Ok (T 'Keine Programmdatei ist als "aus dem Internet" markiert.' 'No program file is marked as downloaded.')
} elseif ($Rueckgaengig) {
    Info (T "$($marked.Count) Datei(en) sind markiert – beim Rückgängigmachen wird daran nichts geändert." "$($marked.Count) file(s) are marked – undo does not change them.")
} else {
    Warn (T "$($marked.Count) Programmdatei(en) sind als ""aus dem Internet"" markiert (z. B. $($marked[0].Name))." "$($marked.Count) program file(s) are marked as downloaded (e.g. $($marked[0].Name)).")
    Info (T 'Mit RemoteSigned würden die Beispielskripte deshalb blockiert. Freigegeben werden NUR Dateien dieses Programms in:' 'With RemoteSigned the example scripts would be blocked. ONLY files of this program are unblocked, in:')
    Info "  $programDir"
    if ($Pruefen) { Info (T 'Würde freigeben: Unblock-File für diese Dateien.' 'Would unblock these files.') }
    elseif (Ask (T 'Diese Programmdateien freigeben?' 'Unblock these program files?')) {
        $marked | ForEach-Object { Unblock-File -LiteralPath $_.FullName }
        Ok (T "$($marked.Count) Datei(en) freigegeben." "$($marked.Count) file(s) unblocked.")
        $changed = $true
    } else { Info (T 'Nicht geändert.' 'Not changed.') }
}

# --------------------------------------------------------------------------------------------
# 3. Test: does a script file run now?
# --------------------------------------------------------------------------------------------
Say ''
Say ("3. " + (T 'Test mit einem kleinen Testskript' 'Test with a small test script')) White
$testFile = Join-Path ([IO.Path]::GetTempPath()) ("PSDebugger-Einrichtung-Test-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.ps1')
try {
    [IO.File]::WriteAllText($testFile, "'PSDEBUGGER-TEST-OK'`r`n", (New-Object System.Text.UTF8Encoding $true))
    foreach ($engine in $engines) {
        if (-not (Test-Path -LiteralPath $engine.Exe)) { continue }
        $out = Invoke-Native $engine.Exe @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', $testFile)
        if (($out -join "`n") -match 'PSDEBUGGER-TEST-OK') { Ok (T "$($engine.Name): Skripte laufen." "$($engine.Name): scripts run.") }
        else { Warn (T "$($engine.Name): Skript wurde blockiert." "$($engine.Name): the script was blocked."); Info (($out | Select-Object -First 2) -join ' '); $problems++ }
    }
} finally {
    Remove-Item -LiteralPath $testFile -Force -ErrorAction SilentlyContinue
}

# --------------------------------------------------------------------------------------------
Say ''
Say ('=' * 78) Cyan
if ($problems -eq 0) {
    Say (T 'Fertig: Ausführen und Debuggen funktionieren ohne Administratorrechte.' 'Done: running and debugging work without administrator rights.') Green
    Say (T 'Hinweis: Skripte, die Dienste steuern oder HKLM ändern, brauchen trotzdem Administratorrechte – das liegt am Skript, nicht am Debugger.' `
           'Note: scripts that control services or change HKLM still need administrator rights – that is the script, not the debugger.') Gray
} else {
    Say (T 'Nicht alles ist eingerichtet (siehe oben). Analysieren und Erklären funktionieren trotzdem.' 'Not everything is set up (see above). Analysis and explanations still work.') Yellow
}
if ($changed) { Say (T 'Rückgängig machen: Ausfuehrung-einrichten.cmd -Rueckgaengig' 'Undo: Ausfuehrung-einrichten.cmd -Undo') Gray }
exit ([int]($problems -gt 0))
