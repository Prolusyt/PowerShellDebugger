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
$wpfRef = Get-ChildItem (Join-Path $nuget 'microsoft.windowsdesktop.app.ref') -Directory -ErrorAction SilentlyContinue |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1 | ForEach-Object { Join-Path $_.FullName 'ref/net8.0' }
# "8.0.428 [C:\Program Files\dotnet\sdk]" -> the dotnet root (works through symlinks)
$sdkLine = @(dotnet --list-sdks) | Select-Object -Last 1
$dotnetRoot = Split-Path -Parent ($sdkLine -replace '^.*\[(.*)\]\s*$', '$1')
if (-not $wpfRef) {
    # Windows: the targeting pack is installed with the SDK
    $wpfRef = Get-ChildItem (Join-Path $dotnetRoot 'packs/Microsoft.WindowsDesktop.App.Ref') -Directory |
        Sort-Object { [version]$_.Name } | Select-Object -Last 1 | ForEach-Object { Join-Path $_.FullName 'ref/net8.0' }
}
$coreRef = Get-ChildItem (Join-Path $dotnetRoot 'packs/Microsoft.NETCore.App.Ref') -Directory |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1 | ForEach-Object { Join-Path $_.FullName 'ref/net8.0' }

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
