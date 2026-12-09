<#
.SYNOPSIS
    End-to-end test of setup/Ausfuehrung-einrichten.ps1 on a DISPOSABLE Windows CI machine.

.DESCRIPTION
    Simulates a freshly installed PC: sets the CurrentUser execution policy to Restricted and marks
    files as "downloaded from the internet" (Zone.Identifier) in a temporary copy of the program
    folder. Then:
      1. the CLI must report a blocked run (exit code 3) – before setup,
      2. the setup script (with -Ja) must make running work, unblock ONLY the program's files
         (a foreign marked file next to it must stay marked),
      3. the CLI must run the same script (exit code 0) and debug it to a breakpoint,
      4. -Rueckgaengig must reset CurrentUser to Undefined.
    The CurrentUser policy is always reset at the end. Only meant for CI runners (it changes the
    CurrentUser execution policy temporarily) – it refuses to run elsewhere unless -Force is given.
#>
param(
    [string]$ProgramDir = (Join-Path $PSScriptRoot '..\dist\PowerShellDebugger'),
    [switch]$Force
)
$ErrorActionPreference = 'Continue'   # native stderr must not abort the test (Windows PowerShell 5.1)
if (-not $env:CI -and -not $env:GITHUB_ACTIONS -and -not $Force) { Write-Error 'Only for disposable CI machines (use -Force to override).'; exit 2 }

$ps51 = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$failures = New-Object System.Collections.Generic.List[string]
function Check([bool]$ok, [string]$what) { if ($ok) { Write-Host "ok    $what" -ForegroundColor Green } else { Write-Host "FAIL  $what" -ForegroundColor Red; $failures.Add($what) } }
function Policy([string]$scope) { [string](& $ps51 -NoProfile -NonInteractive -Command "Get-ExecutionPolicy -Scope $scope") }
function Mark([string]$path) { Set-Content -LiteralPath $path -Stream 'Zone.Identifier' -Value "[ZoneTransfer]`r`nZoneId=3" }
function IsMarked([string]$path) { $null -ne (Get-Item -LiteralPath $path -Stream 'Zone.Identifier' -ErrorAction SilentlyContinue) }

$work = Join-Path ([IO.Path]::GetTempPath()) ('psd-setup-test-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$before = Policy 'CurrentUser'
$machineBefore = Policy 'LocalMachine'
try {
    # --- a "freshly downloaded" program folder (copy) next to a foreign downloaded file
    $prog = Join-Path $work 'PowerShellDebugger'
    Copy-Item -LiteralPath (Resolve-Path $ProgramDir) -Destination $prog -Recurse
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\setup\Ausfuehrung-einrichten.ps1') -Destination $prog
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\setup\Ausfuehrung-einrichten.cmd') -Destination $prog
    $example = Get-ChildItem -LiteralPath (Join-Path $prog 'Examples') -Recurse -Filter '*.ps1' | Select-Object -First 1
    $foreign = Join-Path $work 'fremde-datei.ps1'
    Set-Content -LiteralPath $foreign -Value "'fremd'" -Encoding UTF8
    $script = Join-Path $prog 'Examples\Setup-Test.ps1'
    Set-Content -LiteralPath $script -Value "`$summe = 0`r`nforeach (`$i in 1..3) { `$summe += `$i }`r`n`"SUMME=`$summe`"" -Encoding UTF8
    foreach ($f in $example.FullName, $foreign, (Join-Path $prog 'PowerShellDebugger.exe')) { Mark $f }
    Check (IsMarked $example.FullName) 'example file is marked as downloaded (simulation)'

    # --- fresh PC: Restricted for the current user
    & $ps51 -NoProfile -NonInteractive -Command 'Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy Restricted -Force' 2>$null
    Check ((& $ps51 -NoProfile -NonInteractive -Command 'Get-ExecutionPolicy') -eq 'Restricted') 'effective policy is Restricted (simulated fresh PC)'

    $cli = Join-Path $prog 'PowerShellDebugger-CLI.exe'
    Mark $cli
    & $cli run $script --engine 5.1 --yes --no-color *> (Join-Path $work 'run-before.txt')
    $rcBefore = $LASTEXITCODE
    Check ($rcBefore -eq 3) "before setup: run is blocked (exit $rcBefore)"
    Check (-not (IsMarked $cli)) 'first start removed the "downloaded" mark from the running .exe (SmartScreen asks only once)'
    Check (IsMarked (Join-Path $prog 'PowerShellDebugger.exe')) 'the other program file was not touched by that start'

    # --- check mode changes nothing
    & $ps51 -NoProfile -ExecutionPolicy Bypass -File (Join-Path $prog 'Ausfuehrung-einrichten.ps1') -Pruefen *> (Join-Path $work 'check.txt')
    Check ((Policy 'CurrentUser') -eq 'Restricted' -and (IsMarked $example.FullName)) '-Pruefen changes nothing'

    # --- setup (as the .cmd does it), without questions
    & $ps51 -NoProfile -ExecutionPolicy Bypass -File (Join-Path $prog 'Ausfuehrung-einrichten.ps1') -Ja *> (Join-Path $work 'setup.txt')
    $rcSetup = $LASTEXITCODE
    Get-Content (Join-Path $work 'setup.txt') | ForEach-Object { "      $_" }
    Check ($rcSetup -eq 0) "setup exit code 0 (got $rcSetup)"
    Check ((Policy 'CurrentUser') -eq 'RemoteSigned') 'CurrentUser policy is RemoteSigned'
    Check ((Policy 'LocalMachine') -eq $machineBefore) "LocalMachine untouched ($machineBefore)"
    Check (-not (IsMarked $example.FullName)) 'program example file unblocked'
    Check (-not (IsMarked (Join-Path $prog 'PowerShellDebugger.exe'))) 'program .exe unblocked'
    Check (IsMarked $foreign) 'foreign file next to the program is still marked (not touched)'

    # --- now running and debugging work, without admin rights being involved
    $out = & $cli run $script --engine 5.1 --yes --no-color 2>&1 | Out-String
    $rcAfter = $LASTEXITCODE
    Check ($rcAfter -eq 0 -and $out -match 'SUMME=6') "after setup: run works (exit $rcAfter)"
    $out = "c`nc`nc`nc`nc`n" | & $cli debug $script --engine 5.1 -b 2 --yes --no-color 2>&1 | Out-String
    Check ($out -match 'SUMME=6') 'after setup: debug with a breakpoint runs to the end'
    $out = & $cli run $example.FullName --engine 5.1 --yes --practice --no-color 2>&1 | Out-String
    Check ($out -notmatch 'nicht digital signiert|not digitally signed|cannot be loaded') 'after setup: a formerly marked example is not blocked'

    # --- undo
    & $ps51 -NoProfile -ExecutionPolicy Bypass -File (Join-Path $prog 'Ausfuehrung-einrichten.ps1') -Rueckgaengig -Ja *> (Join-Path $work 'undo.txt')
    Check ((Policy 'CurrentUser') -eq 'Undefined') '-Rueckgaengig resets CurrentUser to Undefined'
}
finally {
    & $ps51 -NoProfile -NonInteractive -Command "Set-ExecutionPolicy -Scope CurrentUser -ExecutionPolicy $before -Force" 2>$null
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failures.Count -gt 0) { Write-Host "RESULT: FAILED ($($failures.Count))" -ForegroundColor Red; exit 1 }
Write-Host 'RESULT: PASSED' -ForegroundColor Green
