<#
.SYNOPSIS
    Builds the portable distribution of PowerShell Debugger (win-x64, self-contained) and zips it.

.DESCRIPTION
    Layout of the result (dist\PowerShellDebugger\):
        PowerShellDebugger.exe        WPF application
        PowerShellDebugger-CLI.exe    console application
        Worker\PSDebugger.Worker.dll  loaded into powershell.exe / pwsh.exe for running and debugging
        KnowledgeBase\  Data\  Examples\  Documentation\
        README.txt  THIRD-PARTY-NOTICES.md  LICENSE (if present)

    Both programs are self-contained (no .NET installation needed on the target PC) and share one
    runtime folder. Works with Windows PowerShell 5.1 and PowerShell 7, on Windows and (for the
    build only - the GUI cannot run there) on Linux/macOS.

    The script only touches the repository's own "dist" and "artifacts" folders.

.PARAMETER Configuration
    Release (default) or Debug.

.PARAMETER SkipTests
    Do not run the unit tests before packaging.

.PARAMETER NoZip
    Only create the folder, not the ZIP file.

.PARAMETER SingleFile
    Additionally build dist\PowerShellDebugger-<version>-win-x64.exe and
    dist\PowerShellDebugger-CLI-<version>-win-x64.exe: each is one self-contained file with the
    runtime, the worker and all data inside. On first start it unpacks itself to
    %TEMP%\.net\<name>\<hash>\ (takes a few seconds once; later starts reuse the folder).
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$SkipTests,
    [switch]$NoZip,
    [switch]$SingleFile,
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$out = Join-Path $dist 'PowerShellDebugger'
$rid = 'win-x64'

function Invoke-Step([string]$Title, [scriptblock]$Action) {
    Write-Host ''
    Write-Host "==> $Title" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) { throw "$Title failed (exit code $LASTEXITCODE)" }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET 8 SDK (dotnet) is required to build. https://dotnet.microsoft.com/download'
}

if (-not $Version) {
    [xml]$proj = Get-Content (Join-Path $root 'src/PSDebugger.Gui/PSDebugger.Gui.csproj')
    $Version = @($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
    if (-not $Version) { $Version = '1.0.0' }
}

# SHA256SUMS.txt with the checksum of every file below a folder (relative paths, like sha256sum)
function Write-Sha256Sums([string]$folder) {
    $sums = Join-Path $folder 'SHA256SUMS.txt'
    if (Test-Path -LiteralPath $sums) { Remove-Item -LiteralPath $sums -Force }
    $base = (Resolve-Path -LiteralPath $folder).Path.TrimEnd('\', '/')
    $lines = Get-ChildItem -LiteralPath $folder -File -Recurse | Sort-Object FullName | ForEach-Object {
        "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)  $($_.FullName.Substring($base.Length + 1).Replace('\', '/'))"
    }
    Set-Content -LiteralPath $sums -Value $lines -Encoding ASCII
}

# --- clean only our own output folder ---------------------------------------------------------
if (Test-Path $out) { Remove-Item -LiteralPath $out -Recurse -Force }
New-Item -ItemType Directory -Path $out -Force | Out-Null

if (-not $SkipTests) {
    Invoke-Step 'Unit tests' {
        dotnet test (Join-Path $root 'tests/PSDebugger.Tests/PSDebugger.Tests.csproj') -c $Configuration --nologo
    }
}

$common = @('-c', $Configuration, '-r', $rid, '--self-contained', 'true', '--nologo',
            '-p:PublishReadyToRun=false', '-p:DebugType=none', "-p:Version=$Version")

Invoke-Step 'Publish GUI (PowerShellDebugger.exe)' {
    dotnet publish (Join-Path $root 'src/PSDebugger.Gui/PSDebugger.Gui.csproj') @common -o $out
}
Invoke-Step 'Publish CLI (PowerShellDebugger-CLI.exe)' {
    dotnet publish (Join-Path $root 'src/PSDebugger.Cli/PSDebugger.Cli.csproj') @common -o $out
}
Invoke-Step 'Build worker (netstandard2.0)' {
    $workerOut = Join-Path $out 'Worker'
    dotnet build (Join-Path $root 'src/PSDebugger.Worker/PSDebugger.Worker.csproj') -c $Configuration --nologo -p:DebugType=none -o $workerOut
}

# The worker folder must only contain the worker itself: powershell.exe brings its own
# System.Management.Automation, and stray copies would be loaded instead.
Get-ChildItem -LiteralPath (Join-Path $out 'Worker') -File |
    Where-Object { $_.Name -notin @('PSDebugger.Worker.dll') } |
    Remove-Item -Force
# The worker is also copied next to the executables by the project reference; keep one copy only.
Remove-Item -LiteralPath (Join-Path $out 'PSDebugger.Worker.dll') -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $out 'PSDebugger.Worker.pdb') -ErrorAction SilentlyContinue

Write-Host ''
Write-Host '==> Data, examples, documentation' -ForegroundColor Cyan
Copy-Item -LiteralPath (Join-Path $root 'data/KnowledgeBase') -Destination (Join-Path $out 'KnowledgeBase') -Recurse
# bundled modules (PSScriptAnalyzer MIT, Pester Apache-2.0): loaded from this folder only, never installed
Copy-Item -LiteralPath (Join-Path $root 'data/Modules') -Destination (Join-Path $out 'Modules') -Recurse
New-Item -ItemType Directory -Path (Join-Path $out 'Data') -Force | Out-Null
foreach ($d in 'Rules', 'Localization', 'Metadata', 'MicrosoftDocs', 'Learning') {
    Copy-Item -LiteralPath (Join-Path $root "data/$d") -Destination (Join-Path $out "Data/$d") -Recurse
}
Copy-Item -LiteralPath (Join-Path $root 'Examples') -Destination (Join-Path $out 'Examples') -Recurse
Copy-Item -LiteralPath (Join-Path $root 'docs') -Destination (Join-Path $out 'Documentation') -Recurse
foreach ($f in 'THIRD-PARTY-NOTICES.md', 'LICENSE', 'README.md') {
    $p = Join-Path $root $f
    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination $out }
}
# setup for running/debugging without administrator rights (started only by the user)
foreach ($f in 'Ausfuehrung-einrichten.cmd', 'Ausfuehrung-einrichten.ps1') {
    Copy-Item -LiteralPath (Join-Path $root "setup/$f") -Destination $out
}
$readmeTxt = Join-Path $root 'build/README.txt'
if (Test-Path -LiteralPath $readmeTxt) { Copy-Item -LiteralPath $readmeTxt -Destination $out }

# --- sanity checks ----------------------------------------------------------------------------
$required = @(
    'PowerShellDebugger.exe', 'PowerShellDebugger-CLI.exe', 'Worker/PSDebugger.Worker.dll',
    'KnowledgeBase/commands.json', 'Data/Rules/rules.json', 'Data/Rules/runtime-errors.json',
    'Data/Localization/gui.loc.json', 'Data/MicrosoftDocs/powershell-docs.zip', 'Modules/Pester/Pester.psd1', 'Modules/PSScriptAnalyzer/PSScriptAnalyzer.psd1', 'Examples/Schulbeispiele/index.json', 'Examples/Unterricht/index.json',
    'Ausfuehrung-einrichten.cmd', 'Ausfuehrung-einrichten.ps1'
)
$missing = @($required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $out $_)) })
if ($missing.Count -gt 0) { throw ('Missing in the package: ' + ($missing -join ', ')) }

# JSON data must parse (a broken file would only show up at run time)
Get-ChildItem -LiteralPath $out -Recurse -Filter '*.json' |
    Where-Object { $_.FullName -notmatch '[\\/](runtimes|ref)[\\/]' -and $_.Name -notmatch '\.(deps|runtimeconfig)\.json$' } |
    ForEach-Object {
        $jsonFile = $_
        try { $null = Get-Content -LiteralPath $jsonFile.FullName -Raw -Encoding UTF8 | ConvertFrom-Json }
        catch { throw "Invalid JSON: $($jsonFile.FullName) - $($_.Exception.Message)" }
    }

# offline: no network code in the program or its libraries (static metadata check, nothing is run)
& (Join-Path $PSScriptRoot 'offline-check.ps1') -Folder $out

if (-not $NoZip) {
    $zip = Join-Path $dist "PowerShellDebugger-$Version-$rid-portable.zip"
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Write-Host ''
    Write-Host "==> ZIP: $zip" -ForegroundColor Cyan
    Write-Sha256Sums $out
    Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    Set-Content -LiteralPath "$zip.sha256" -Value "$hash  $(Split-Path -Leaf $zip)" -Encoding ASCII
    $sizeMb = [math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 1)
    Write-Host "    $sizeMb MB, SHA256 $hash"
}

if ($SingleFile) {
    # Built from the staged folder above, so the .exe contains exactly the same data and worker.
    $sfOut = Join-Path $root 'artifacts/singlefile'
    if (Test-Path -LiteralPath $sfOut) { Remove-Item -LiteralPath $sfOut -Recurse -Force }
    $sf = $common + @('-p:PublishSingleFile=true', '-p:IncludeAllContentForSelfExtract=true',
                      '-p:EnableCompressionInSingleFile=true', '-p:BundleData=true', "-p:BundleRoot=$out")
    $targets = @(
        @{ Name = 'PowerShellDebugger';     Project = 'src/PSDebugger.Gui/PSDebugger.Gui.csproj' },
        @{ Name = 'PowerShellDebugger-CLI'; Project = 'src/PSDebugger.Cli/PSDebugger.Cli.csproj' }
    )
    foreach ($t in $targets) {
        $o = Join-Path $sfOut $t.Name
        Invoke-Step "Single-file $($t.Name).exe" { dotnet publish (Join-Path $root $t.Project) @sf -o $o }
        $leftovers = @(Get-ChildItem -LiteralPath $o -File | Where-Object { $_.Name -ne "$($t.Name).exe" })
        if ($leftovers.Count -gt 0) { throw "Single-file publish left extra files: $($leftovers.Name -join ', ')" }
        $exe = Join-Path $dist "$($t.Name)-$Version-$rid.exe"
        Copy-Item -LiteralPath (Join-Path $o "$($t.Name).exe") -Destination $exe -Force
        $hash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
        Set-Content -LiteralPath "$exe.sha256" -Value "$hash  $(Split-Path -Leaf $exe)" -Encoding ASCII
        $sizeMb = [math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 1)
        Write-Host "    $exe  ($sizeMb MB, SHA256 $hash)"
    }
    if (-not $NoZip) {
        # Release ZIP: both single-file programs (without version in the name), the setup script,
        # README, release notes and SHA256SUMS.txt of everything inside
        $bundle = Join-Path $root 'artifacts/release-bundle'
        if (Test-Path -LiteralPath $bundle) { Remove-Item -LiteralPath $bundle -Recurse -Force }
        New-Item -ItemType Directory -Path $bundle -Force | Out-Null
        foreach ($t in $targets) { Copy-Item -LiteralPath (Join-Path $dist "$($t.Name)-$Version-$rid.exe") -Destination (Join-Path $bundle "$($t.Name).exe") }
        foreach ($f in 'Ausfuehrung-einrichten.cmd', 'Ausfuehrung-einrichten.ps1', 'README.txt', 'THIRD-PARTY-NOTICES.md', 'LICENSE') {
            if (Test-Path -LiteralPath (Join-Path $out $f)) { Copy-Item -LiteralPath (Join-Path $out $f) -Destination $bundle }
        }
        $notes = Join-Path $root "docs/RELEASE-NOTES-$Version.md"
        if (Test-Path -LiteralPath $notes) { Copy-Item -LiteralPath $notes -Destination $bundle }
        Write-Sha256Sums $bundle
        $relZip = Join-Path $dist "PowerShellDebugger-$Version-$rid.zip"
        if (Test-Path -LiteralPath $relZip) { Remove-Item -LiteralPath $relZip -Force }
        Compress-Archive -Path (Join-Path $bundle '*') -DestinationPath $relZip -CompressionLevel Optimal
        Write-Host "    $relZip  ($([math]::Round((Get-Item -LiteralPath $relZip).Length / 1MB, 1)) MB)"
    }
}

if (-not $NoZip) {
    # one checksum file for every download
    $downloads = @(Get-ChildItem -LiteralPath $dist -File | Where-Object { $_.Extension -in '.zip', '.exe' } | Sort-Object Name)
    $lines = foreach ($d in $downloads) {
        $h = (Get-FileHash -LiteralPath $d.FullName -Algorithm SHA256).Hash
        Set-Content -LiteralPath "$($d.FullName).sha256" -Value "$h  $($d.Name)" -Encoding ASCII
        "$h  $($d.Name)"
    }
    Set-Content -LiteralPath (Join-Path $dist 'SHA256SUMS.txt') -Value $lines -Encoding ASCII
    Write-Host ''
    Write-Host '==> SHA256SUMS.txt' -ForegroundColor Cyan
    $lines | ForEach-Object { Write-Host "    $_" }
}

Write-Host ''
Write-Host "Done: $out" -ForegroundColor Green
