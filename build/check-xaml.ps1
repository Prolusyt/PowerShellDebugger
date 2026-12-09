<#
.SYNOPSIS
    Checks the GUI's XAML for errors that only show up at run time (invalid style setters etc.).
    Works on Windows, Linux and macOS (no WPF needed - uses reference assemblies via reflection).
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$gui = Join-Path $root 'src/PSDebugger.Gui'

dotnet build $gui -c Release --nologo -v q
if ($LASTEXITCODE) { throw 'GUI build failed' }

$nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget/packages' }
# "8.0.428 [C:\Program Files\dotnet\sdk]" -> the dotnet root (works through symlinks)
$sdkLine = @(dotnet --list-sdks) | Where-Object { $_ -match '^8\.' } | Select-Object -Last 1
if (-not $sdkLine) { $sdkLine = @(dotnet --list-sdks) | Select-Object -Last 1 }
$dotnetRoot = Split-Path -Parent ($sdkLine -replace '^.*\[(.*)\]\s*$', '$1')

# newest 8.0.x reference folder of a targeting pack: the NuGet cache (Linux) or the SDK's packs (Windows);
# a machine can have newer SDKs too, whose packs have no ref/net8.0
function Find-Ref8([string]$PackName) {
    $roots = @((Join-Path $nuget $PackName.ToLowerInvariant()), (Join-Path $dotnetRoot "packs/$PackName"))
    $found = foreach ($r in $roots) {
        Get-ChildItem -LiteralPath $r -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^8\.0\.\d+$' -and (Test-Path (Join-Path $_.FullName 'ref/net8.0')) }
    }
    $best = $found | Sort-Object { [version]$_.Name } | Select-Object -Last 1
    if (-not $best) { throw "No 8.0 reference assemblies of $PackName found (searched: $($roots -join ', '))" }
    Join-Path $best.FullName 'ref/net8.0'
}
$wpfRef = Find-Ref8 'Microsoft.WindowsDesktop.App.Ref'
$coreRef = Find-Ref8 'Microsoft.NETCore.App.Ref'
Write-Host "WPF reference: $wpfRef"
Write-Host "Core reference: $coreRef"

$asm = Join-Path ([System.IO.Path]::GetTempPath()) ('psdbg-xamlcheck-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $asm | Out-Null
try {
    Copy-Item (Join-Path $gui 'bin/Release/net8.0-windows/PowerShellDebugger.dll') $asm
    Copy-Item (Join-Path $gui 'bin/Release/net8.0-windows/ICSharpCode.AvalonEdit.dll') $asm
    dotnet run --project (Join-Path $PSScriptRoot 'tools/XamlCheck') -c Release -- $gui $wpfRef $coreRef $asm
    $code = $LASTEXITCODE
}
finally { Remove-Item -LiteralPath $asm -Recurse -Force -ErrorAction SilentlyContinue }
exit $code
