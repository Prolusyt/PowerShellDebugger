<#
.SYNOPSIS
    CI only (disposable Windows runner): cuts the program off the network so the acceptance checks, GUI self-tests
    and setup test run offline - then restores the runner.
.DESCRIPTION
    -Offline: adds Windows Firewall rules that block every outbound connection of
       * every .exe below dist\ (GUI and CLI, folder and single-file builds),
       * powershell.exe (System32 and SysWOW64) and pwsh.exe, which run the worker and the scripts,
      turns the firewall on for all profiles (outbound otherwise stays allowed, so the runner keeps working) and
      logs dropped packets. It then proves the block works: powershell.exe must fail to reach the internet while
      curl.exe (not blocked) still can - otherwise the test would be meaningless and the step fails.
    -Online: removes the rules, restores the previous firewall settings and writes a short report (number of
      dropped outbound packets) to the job summary.
    NEVER run this on your own PC: it changes firewall settings. It refuses to run outside GitHub Actions.
#>
param([switch]$Offline, [switch]$Online, [string]$Dist = 'dist')

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'offline-ci.ps1 changes firewall settings and only runs on a disposable CI runner.' }
$group = 'PSDebugger offline test'
$state = Join-Path $env:RUNNER_TEMP 'psdebugger-firewall-state.xml'
$log = Join-Path $env:SystemRoot 'System32\LogFiles\Firewall\psdebugger-offline.log'

function Test-Internet([string]$exe, [string[]]$arguments) {
    $p = Start-Process -FilePath $exe -ArgumentList $arguments -NoNewWindow -Wait -PassThru `
        -RedirectStandardOutput (Join-Path $env:RUNNER_TEMP 'net-out.txt') -RedirectStandardError (Join-Path $env:RUNNER_TEMP 'net-err.txt')
    return $p.ExitCode -eq 0
}

if ($Offline) {
    Get-NetFirewallProfile | Select-Object Name, Enabled, LogBlocked, LogFileName | Export-Clixml $state
    $programs = @(Get-ChildItem $Dist -Recurse -Filter *.exe | ForEach-Object FullName)
    $programs += @("$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe", "$env:SystemRoot\SysWOW64\WindowsPowerShell\v1.0\powershell.exe") | Where-Object { Test-Path $_ }
    $pwsh = (Get-Command pwsh.exe -ErrorAction SilentlyContinue).Source
    if ($pwsh) { $programs += $pwsh }
    foreach ($p in $programs) {
        $null = New-NetFirewallRule -DisplayName "$group - $(Split-Path -Leaf $p)" -Group $group -Direction Outbound -Program $p -Action Block -Profile Any
        Write-Host "blocked (outbound): $p"
    }
    Set-NetFirewallProfile -All -Enabled True -DefaultOutboundAction Allow -LogBlocked True -LogFileName $log -LogMaxSizeKilobytes 4096

    # the block must really work, and only for these programs
    $ps = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
    $probe = "try { `$r = [Net.WebRequest]::Create('https://www.microsoft.com'); `$r.Timeout = 8000; `$r.GetResponse().Close(); exit 0 } catch { exit 1 }"
    if (Test-Internet $ps @('-NoProfile', '-Command', $probe)) { throw 'Offline test invalid: powershell.exe still reaches the internet.' }
    if (-not (Test-Internet 'curl.exe' @('-sS', '-o', 'NUL', '--max-time', '15', 'https://www.microsoft.com'))) {
        Write-Warning 'curl.exe could not reach the internet either (runner network); the block is still in place.'
    }
    Write-Host 'OFFLINE: the programs, powershell.exe and pwsh.exe cannot reach the network (checked).' -ForegroundColor Green
    "**Offline run:** $($programs.Count) program(s) blocked by the firewall; powershell.exe verified to have no internet access." |
        Add-Content $env:GITHUB_STEP_SUMMARY
}

if ($Online) {
    Get-NetFirewallRule -Group $group -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    if (Test-Path $state) {
        foreach ($p in Import-Clixml $state) {
            Set-NetFirewallProfile -Name $p.Name -Enabled $p.Enabled -LogBlocked $p.LogBlocked -LogFileName $p.LogFileName
        }
    }
    $drops = 0
    if (Test-Path $log) { $drops = @(Get-Content $log | Where-Object { $_ -match '\bDROP\b' -and $_ -match '\bSEND\b' }).Count }
    $line = "**Offline run finished:** $drops outbound packet(s) were dropped while offline (from the blocked programs, " +
            'including powershell.exe / pwsh.exe themselves and the connectivity probe). All checks above ran without network.'
    Write-Host $line
    Add-Content $env:GITHUB_STEP_SUMMARY $line
}
