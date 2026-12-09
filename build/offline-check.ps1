#requires -Version 7
<#
.SYNOPSIS
    Static offline check: no network code in the program files.
.DESCRIPTION
    Reads the metadata of every PowerShell Debugger assembly and of the bundled third-party libraries
    (AvalonEdit, Markdig) in a published folder - without loading or running them - and fails when any of
    them references a networking API:
      * types from System.Net.* (HttpClient, WebClient, WebRequest, Socket, Dns, Ping, NetworkInterface ...)
      * native libraries for networking (winhttp, wininet, ws2_32, urlmon, dnsapi, iphlpapi)
    The .NET runtime and WPF themselves contain networking code (they are general-purpose libraries); they are
    not checked. Opening a web page from the documentation window ("Open online", only after asking) starts the
    default browser with a URL; that is not network code in the program and is listed for information.
.PARAMETER Folder
    The published program folder (e.g. dist/PowerShellDebugger).
#>
param([Parameter(Mandatory)][string]$Folder)

$ErrorActionPreference = 'Stop'
$Folder = (Resolve-Path $Folder).Path
$checked = @(Get-ChildItem $Folder -File -Recurse | Where-Object {
    $_.Extension -in '.dll', '.exe' -and $_.Name -match '^(PowerShellDebugger|PSDebugger|ICSharpCode\.AvalonEdit|Markdig)'
})
if ($checked.Count -eq 0) { throw "No program assemblies found in $Folder" }

# string helpers that live in the System.Net namespace but do no networking
$allowed = @('System.Net.WebUtility')   # HtmlEncode/UrlEncode: text only
$badNative = 'winhttp', 'wininet', 'ws2_32', 'urlmon', 'dnsapi', 'iphlpapi', 'websocket'
$problems = [System.Collections.Generic.List[string]]::new()
$assemblies = 0
foreach ($file in $checked) {
    $stream = [System.IO.File]::OpenRead($file.FullName)
    try {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        if (-not $pe.HasMetadata) { continue }   # native apphost (the .exe of a folder build)
        $md = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $assemblies++
        foreach ($h in $md.TypeReferences) {
            $t = $md.GetTypeReference($h)
            $ns = $md.GetString($t.Namespace)
            $full = "$ns.$($md.GetString($t.Name))"
            if (($ns -eq 'System.Net' -or $ns.StartsWith('System.Net.')) -and $full -notin $allowed) {
                $problems.Add("$($file.Name): uses $full")
            }
        }
        foreach ($h in $md.AssemblyReferences) {
            $name = $md.GetString($md.GetAssemblyReference($h).Name)
            if ($name -match '^System\.Net\.(Http|Sockets|Requests|WebClient|WebSockets|NetworkInformation|Ping|Mail|Security|NameResolution|Quic)') {
                $problems.Add("$($file.Name): references assembly $name")
            }
        }
        foreach ($h in $md.ModuleReferences) {
            $name = $md.GetString($md.GetModuleReference($h).Name).ToLowerInvariant() -replace '\.dll$', ''
            if ($name -in $badNative) { $problems.Add("$($file.Name): calls native $name") }
        }
    }
    finally { $stream.Dispose() }
}

Write-Host "Offline check: $assemblies assembl$(if ($assemblies -eq 1) { 'y' } else { 'ies' }) in $Folder"
foreach ($f in $checked) { Write-Host "  $($f.Name)" }
if ($problems.Count -gt 0) {
    $problems | Sort-Object -Unique | ForEach-Object { Write-Host "  NETWORK: $_" -ForegroundColor Red }
    throw "Offline check failed: network code found."
}
Write-Host 'Offline check: PASSED - no network code (no System.Net types, no networking DLLs) in the program or its libraries.' -ForegroundColor Green
