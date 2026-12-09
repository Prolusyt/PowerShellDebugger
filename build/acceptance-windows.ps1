<#
.SYNOPSIS
    Automated acceptance checks for the packaged PowerShell Debugger on Windows.

.DESCRIPTION
    Runs the CLI of a built package (dist\PowerShellDebugger by default) against
    Windows PowerShell 5.1 and - if installed - PowerShell 7, and writes a Markdown report.

    What it checks (CLI and worker only - the WPF GUI needs a person to look at it, see
    docs\TEST-REPORT.md for the manual GUI checklist):
      * both engines are found; the worker starts in powershell.exe 5.1
      * every example script can be analysed; the *_Fehler* files produce findings
      * a script runs in practice mode, output and exit code arrive
      * Read-Host input via the console
      * a debug session stops at a breakpoint and shows variables
      * umlauts in output and in paths with spaces (UTF-8 with BOM, 5.1)
      * parse errors prevent running
      * the Print Spooler example is only analysed - the service state is compared before/after
      * the HideFileExt example is only analysed - the registry value is compared before/after

    Safety: every script that is executed runs in a new disposable folder under $env:TEMP,
    which is deleted at the end. Nothing in the system is changed; the execution policy is
    not changed (the worker loads scripts with the policy that is in effect).

.PARAMETER PackageDir
    Folder with PowerShellDebugger-CLI.exe.

.PARAMETER Report
    Markdown output file.

.PARAMETER CliPath
    Test this CLI executable instead of <PackageDir>\PowerShellDebugger-CLI.exe, e.g. the
    single-file build dist\PowerShellDebugger-CLI-<version>-win-x64.exe.
#>
[CmdletBinding()]
param(
    [string]$PackageDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist\PowerShellDebugger'),
    [string]$Report = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist\acceptance-report.md'),
    [string]$CliPath
)

$ErrorActionPreference = 'Stop'
$cli = if ($CliPath) { $CliPath } else { Join-Path $PackageDir 'PowerShellDebugger-CLI.exe' }
if (-not (Test-Path -LiteralPath $cli)) { throw "CLI not found: $cli (run build\package.ps1 first)" }

$results = New-Object System.Collections.Generic.List[object]
$work = Join-Path ([System.IO.Path]::GetTempPath()) ('psdbg-accept-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

function Add-Result([string]$Id, [string]$Name, [bool]$Passed, [string]$Detail) {
    $results.Add([pscustomobject]@{ Id = $Id; Name = $Name; Passed = $Passed; Detail = $Detail })
    $mark = if ($Passed) { 'PASS' } else { 'FAIL' }
    $color = if ($Passed) { 'Green' } else { 'Red' }
    Write-Host ("[{0}] {1} {2}" -f $mark, $Id, $Name) -ForegroundColor $color
    if ($Detail) { Write-Host ("       " + ($Detail -replace "`n", "`n       ")) -ForegroundColor DarkGray }
}

function Invoke-Cli {
    param([string[]]$Arguments, [string]$StdIn)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $cli
    $psi.Arguments = (($Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' ')
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardInput = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $psi.WorkingDirectory = $work
    $p = [System.Diagnostics.Process]::Start($psi)
    if ($StdIn) { $p.StandardInput.Write($StdIn) }
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit(180000)) { try { $p.Kill() } catch { } ; throw "CLI timed out: $($psi.Arguments)" }
    [pscustomobject]@{ ExitCode = $p.ExitCode; Out = $outTask.Result; Err = $errTask.Result }
}

function New-TestScript([string]$Name, [string]$Content) {
    $path = Join-Path $work $Name
    $dir = Split-Path -Parent $path
    if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    # UTF-8 with BOM: the encoding Windows PowerShell 5.1 needs for umlauts
    [System.IO.File]::WriteAllText($path, $Content, (New-Object System.Text.UTF8Encoding($true)))
    $path
}

$policy = Get-ExecutionPolicy -List | Out-String

try {
    # ------------------------------------------------------------------ engines
    $r = Invoke-Cli @('engines', '--json')
    $engines = @($r.Out | ConvertFrom-Json)
    $has51 = @($engines | Where-Object { $_.kind -eq 'WindowsPowerShell' }).Count -gt 0
    $has7 = @($engines | Where-Object { $_.kind -eq 'PowerShell7' }).Count -gt 0
    Add-Result 'A01' 'Windows PowerShell 5.1 found' $has51 (($engines | ForEach-Object { "$($_.kind): $($_.path)" }) -join "`n")
    $engineList = @('5.1')
    if ($has7) { $engineList += '7' }

    # ------------------------------------------------------------------ analysis of all examples
    $examples = Join-Path $PackageDir 'Examples'
    $files = @(Get-ChildItem -LiteralPath $examples -Recurse -Filter '*.ps1')
    $bad = @()
    $noFindings = @()
    foreach ($f in $files) {
        $a = Invoke-Cli @('analyze', $f.FullName, '--json')
        if ($a.ExitCode -notin 0, 1) { $bad += "$($f.Name): exit $($a.ExitCode) $($a.Err)"; continue }
        try { $j = $a.Out | ConvertFrom-Json } catch { $bad += "$($f.Name): invalid JSON"; continue }
        if ($f.Name -match '_Fehler' -and @($j.diagnostics).Count -eq 0) { $noFindings += $f.Name }
    }
    Add-Result 'A02' "All $($files.Count) example scripts analysed" ($bad.Count -eq 0) ($bad -join "`n")
    Add-Result 'A03' 'Every *_Fehler* example has at least one finding' ($noFindings.Count -eq 0) ($noFindings -join "`n")

    foreach ($eng in $engineList) {
        $tag = if ($eng -eq '5.1') { '51' } else { '7' }

        # -------------------------------------------------------------- run in practice mode
        $s = New-TestScript "run$tag\Hallo Welt.ps1" "`$name = 'Prüfung'`r`nWrite-Output ""Hallo `$name – äöüß €""`r`nGet-ChildItem | Measure-Object | Select-Object -ExpandProperty Count`r`nexit 7`r`n"
        $r = Invoke-Cli @('run', $s, '--engine', $eng, '--practice', '--yes', '--no-color')
        $ok = $r.Out -match 'Hallo Prüfung – äöüß €' -and $r.Out -match '(Exitcode|exit code) 7'
        Add-Result "R$tag-1" "[$eng] Run in practice mode, umlauts, path with spaces, exit code" $ok ($r.Out.Trim() + $r.Err)

        # -------------------------------------------------------------- Read-Host via console
        $s = New-TestScript "input$tag\eingabe.ps1" "`$n = Read-Host 'Wie heißt du'`r`nWrite-Output ""Hallo `$n""`r`n"
        $r = Invoke-Cli @('run', $s, '--engine', $eng, '--practice', '--yes', '--no-color') -StdIn "Jürgen`n"
        Add-Result "R$tag-2" "[$eng] Read-Host input" ($r.Out -match 'Hallo Jürgen') ($r.Out.Trim())

        # -------------------------------------------------------------- debugger: breakpoint, variables, step
        $s = New-TestScript "debug$tag\schleife.ps1" "`$summe = 0`r`nforeach (`$i in 1..3) {`r`n    `$summe += `$i`r`n}`r`nWrite-Output ""Summe: `$summe""`r`n"
        $r = Invoke-Cli @('debug', $s, '--engine', $eng, '--practice', '--yes', '--no-color', '--break', '3') -StdIn "v`np `$i * 10`nc`nbc 3`nc`n"
        $ok = $r.Out -match 'summe' -and $r.Out -match '\b10\b' -and $r.Out -match 'Summe: 6'
        Add-Result "R$tag-3" "[$eng] Debugger: line breakpoint, variables, evaluation, continue" $ok ($r.Out.Trim())

        # -------------------------------------------------------------- parse errors block execution
        $s = New-TestScript "parse$tag\kaputt.ps1" "if (`$a -eq 1 {`r`n  'x'`r`n"
        $r = Invoke-Cli @('run', $s, '--engine', $eng, '--practice', '--yes', '--no-color')
        Add-Result "R$tag-4" "[$eng] Script with syntax errors is not started" ($r.ExitCode -eq 1) ("exit $($r.ExitCode)")

        # -------------------------------------------------------------- runtime error explained
        $s = New-TestScript "err$tag\fehler.ps1" "Get-Item -Path '.\gibt-es-nicht.txt'`r`n'weiter'`r`n"
        $r = Invoke-Cli @('run', $s, '--engine', $eng, '--practice', '--yes', '--no-color')
        Add-Result "R$tag-5" "[$eng] Runtime error is reported and explained, script continues" ($r.Out -match 'weiter' -and ($r.Out + $r.Err) -match 'gibt-es-nicht') ($r.Out.Trim())
    }

    # ------------------------------------------------------------------ Print Spooler: analysis only
    $spoolBefore = (Get-Service -Name Spooler -ErrorAction SilentlyContinue).Status
    $spoolerExample = @(Get-ChildItem -LiteralPath $examples -Recurse -Filter '*.ps1' | Where-Object { (Get-Content -LiteralPath $_.FullName -Raw) -match 'Spooler' })
    foreach ($f in $spoolerExample) { $null = Invoke-Cli @('analyze', $f.FullName, '--json'); $null = Invoke-Cli @('explain', $f.FullName) }
    $spoolAfter = (Get-Service -Name Spooler -ErrorAction SilentlyContinue).Status
    Add-Result 'S01' 'Print Spooler examples analysed and explained; service state unchanged' ($spoolBefore -eq $spoolAfter) "Examples: $($spoolerExample.Count), before: $spoolBefore, after: $spoolAfter"

    # ------------------------------------------------------------------ HideFileExt: analysis only
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
    $before = (Get-ItemProperty -Path $key -Name HideFileExt -ErrorAction SilentlyContinue).HideFileExt
    $regExample = @(Get-ChildItem -LiteralPath $examples -Recurse -Filter '*.ps1' | Where-Object { (Get-Content -LiteralPath $_.FullName -Raw) -match 'HideFileExt' })
    foreach ($f in $regExample) { $null = Invoke-Cli @('analyze', $f.FullName, '--json') }
    $after = (Get-ItemProperty -Path $key -Name HideFileExt -ErrorAction SilentlyContinue).HideFileExt
    Add-Result 'S02' 'HideFileExt examples analysed; registry value unchanged' ($before -eq $after) "Examples: $($regExample.Count), before: $before, after: $after"

    # ------------------------------------------------------------------ execution policy untouched
    $policyAfter = Get-ExecutionPolicy -List | Out-String
    Add-Result 'S03' 'Execution policy not changed by the tests' ($policy -eq $policyAfter) ($policyAfter.Trim())
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

# ---------------------------------------------------------------------- report
$passed = @($results | Where-Object Passed).Count
$lines = @(
    '# Acceptance report (automated, Windows)',
    '',
    "* Date: $(Get-Date -Format 'yyyy-MM-dd HH:mm')",
    "* Windows: $([System.Environment]::OSVersion.VersionString)",
    "* Host PowerShell: $($PSVersionTable.PSVersion)",
    "* Package: $PackageDir",
    "* Result: $passed of $($results.Count) passed",
    '',
    'GUI behaviour is not covered by this script.',
    '',
    '| Id | Check | Result |',
    '|---|---|---|'
)
foreach ($x in $results) { $lines += "| $($x.Id) | $($x.Name) | $(if ($x.Passed) { 'PASS' } else { 'FAIL' }) |" }
$lines += ''
$lines += '## Details of failed checks'
foreach ($x in $results | Where-Object { -not $_.Passed }) { $lines += ''; $lines += "### $($x.Id) $($x.Name)"; $lines += '```'; $lines += $x.Detail; $lines += '```' }
$dir = Split-Path -Parent $Report
if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
Set-Content -LiteralPath $Report -Value $lines -Encoding UTF8
Write-Host ''
Write-Host "Report: $Report  ($passed / $($results.Count) passed)"
if ($passed -ne $results.Count) { exit 1 }
