<#
.SYNOPSIS
    Starts PowerShellDebugger.exe --selftest and checks the result.

.DESCRIPTION
    The GUI opens its main window, every tool window and every dialog, analyses an example with
    errors and switches theme and language; each window is rendered and closed again. Nothing is
    executed and the user's settings are not saved. An exception anywhere = failure.
    This checks that the windows can be built and rendered without errors - not that they look
    right or that every button works; that still needs a person (docs\TEST-REPORT.md).

.PARAMETER Exe
    PowerShellDebugger.exe to test (folder build or single-file build).

.PARAMETER Report
    Text report written by the GUI.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Exe,
    [string]$Report = (Join-Path ([IO.Path]::GetTempPath()) 'PowerShellDebugger-selftest.txt'),
    [int]$TimeoutSeconds = 300
)

$ErrorActionPreference = 'Stop'
$Exe = (Resolve-Path -LiteralPath $Exe).Path
if (Test-Path -LiteralPath $Report) { Remove-Item -LiteralPath $Report -Force }

$p = Start-Process -FilePath $Exe -ArgumentList @('--selftest', "`"$Report`"") -PassThru
if (-not $p.WaitForExit($TimeoutSeconds * 1000)) {
    $p.Kill()
    throw "GUI self-test did not finish within $TimeoutSeconds s (a dialog may be waiting for input)."
}
if (Test-Path -LiteralPath $Report) { Get-Content -LiteralPath $Report -Encoding UTF8 | Write-Host }
else { Write-Host "No report written: $Report" }
if ($p.ExitCode -ne 0) { throw "GUI self-test failed (exit code $($p.ExitCode))." }
if (-not (Test-Path -LiteralPath $Report) -or -not (Select-String -LiteralPath $Report -Pattern 'RESULT: PASSED' -Quiet)) {
    throw 'GUI self-test: no PASSED result in the report.'
}
Write-Host "GUI self-test passed: $Exe" -ForegroundColor Green
