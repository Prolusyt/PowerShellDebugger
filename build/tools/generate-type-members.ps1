<#
Build-time generator: writes data/Metadata/type-members.json with the complete member lists
(properties incl. PowerShell alias/script/note properties, and methods) of object types that
beginners meet in pipelines. Used by the analyzer to detect misspelled property names.
Run with PowerShell 7:  pwsh -NoProfile -File build/tools/generate-type-members.ps1
Types that do not exist on the build machine (CIM classes on Linux) are taken from the
curated list at the end of this script.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = Join-Path $root 'data/Metadata/type-members.json'
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('psdbg-types-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $tmp | Out-Null
$file = Join-Path $tmp 'a.txt'
Set-Content -Path $file -Value 'x'

function Describe($typeName, $obj) {
    $members = $obj | Get-Member -Force
    $props = @($members | Where-Object { $_.MemberType -like '*Property' -and $_.Name -notlike 'PS*' -or $_.Name -in 'PSPath', 'PSParentPath', 'PSChildName', 'PSDrive', 'PSProvider', 'PSIsContainer' } | ForEach-Object { $_.Name } | Sort-Object -Unique)
    $methods = @($members | Where-Object { $_.MemberType -like '*Method' -and $_.Name -notmatch '^(get|set|add|remove)_' } | ForEach-Object { $_.Name } | Sort-Object -Unique)
    [ordered]@{ name = $typeName; complete = $true; properties = $props; methods = $methods }
}

$types = [System.Collections.ArrayList]::new()
# PowerShell 7 on Linux/macOS adds UnixMode/User/Group/Size to file system objects; Windows has none of them
$unixOnly = @('UnixMode', 'User', 'Group', 'Size', 'UnixFileMode', 'UnixStat')
$fi = Describe 'System.IO.FileInfo' (Get-Item $file)
$fi.properties = @($fi.properties | Where-Object { $_ -notin $unixOnly })
[void]$types.Add($fi)
$di = Describe 'System.IO.DirectoryInfo' (Get-Item $tmp)
$di.properties = @($di.properties | Where-Object { $_ -notin $unixOnly })
[void]$types.Add($di)
[void]$types.Add((Describe 'System.Diagnostics.Process' (Get-Process -Id $PID)))
[void]$types.Add((Describe 'System.DateTime' (Get-Date)))
[void]$types.Add((Describe 'System.TimeSpan' (New-TimeSpan -Seconds 1)))
[void]$types.Add((Describe 'System.String' 'abc'))
[void]$types.Add((Describe 'System.Int32' 1))
[void]$types.Add((Describe 'System.Collections.Hashtable' @{ a = 1 }))
[void]$types.Add((Describe 'System.Management.Automation.PSDriveInfo' (Get-PSDrive -PSProvider FileSystem | Select-Object -First 1)))
[void]$types.Add((Describe 'Microsoft.PowerShell.Commands.GroupInfo' (1, 2 | Group-Object)))
[void]$types.Add((Describe 'Microsoft.PowerShell.Commands.GenericMeasureInfo' (1, 2 | Measure-Object)))
[void]$types.Add((Describe 'Microsoft.PowerShell.Commands.MatchInfo' ('abc' | Select-String 'b')))
[void]$types.Add((Describe 'System.Management.Automation.ErrorRecord' ($(try { throw 'x' } catch { $_ }))))
[void]$types.Add((Describe 'System.Management.Automation.AliasInfo' (Get-Alias -Name gci)))
[void]$types.Add((Describe 'System.Management.Automation.CmdletInfo' (Get-Command Get-ChildItem)))
$arr = [ordered]@{ name = 'System.Object[]'; complete = $true; properties = @('Count', 'Length', 'LongLength', 'Rank', 'IsFixedSize', 'IsReadOnly', 'IsSynchronized', 'SyncRoot'); methods = @('Clone', 'CopyTo', 'Equals', 'ForEach', 'Get', 'GetEnumerator', 'GetHashCode', 'GetLength', 'GetLongLength', 'GetLowerBound', 'GetType', 'GetUpperBound', 'GetValue', 'Initialize', 'Set', 'SetValue', 'ToString', 'Where') }
[void]$types.Add($arr)

# ServiceController exists as a type on every platform; Get-Member only reads metadata.
try {
    Add-Type -AssemblyName System.ServiceProcess.ServiceController -ErrorAction Stop
    $svc = New-Object System.ServiceProcess.ServiceController -ArgumentList 'Spooler'
    $d = Describe 'System.ServiceProcess.ServiceController' $svc
    # PowerShell adds these on Windows (types.ps1xml / Get-Service): make sure they are present
    $d.properties = @($d.properties + @('Name', 'RequiredServices', 'StartType', 'BinaryPathName', 'DelayedAutoStart', 'Description', 'StartupType', 'UserName') | Sort-Object -Unique)
    [void]$types.Add($d)
}
catch {
    # Not constructible on Linux/macOS: use the curated Windows member list
    Write-Warning "ServiceController: $_ (using curated list)"
    [void]$types.Add([ordered]@{ name = 'System.ServiceProcess.ServiceController'; complete = $true
        properties = @('BinaryPathName', 'CanPauseAndContinue', 'CanShutdown', 'CanStop', 'Container', 'DelayedAutoStart', 'DependentServices', 'Description', 'DisplayName', 'MachineName', 'Name', 'RequiredServices', 'ServiceHandle', 'ServiceName', 'ServicesDependedOn', 'ServiceType', 'Site', 'StartType', 'StartupType', 'Status', 'UserName')
        methods = @('Close', 'Continue', 'CreateObjRef', 'Dispose', 'Equals', 'ExecuteCommand', 'GetHashCode', 'GetLifetimeService', 'GetType', 'InitializeLifetimeService', 'Pause', 'Refresh', 'Start', 'Stop', 'ToString', 'WaitForStatus') })
}

# Curated (Windows-only CIM classes; not complete lists -> only typo suggestions)
[void]$types.Add([ordered]@{ name = 'Microsoft.Management.Infrastructure.CimInstance#root/cimv2/Win32_Processor'; complete = $true
    properties = @('AddressWidth', 'Architecture', 'AssetTag', 'Availability', 'Caption', 'Characteristics', 'ConfigManagerErrorCode', 'ConfigManagerUserConfig', 'CpuStatus', 'CreationClassName', 'CurrentClockSpeed', 'CurrentVoltage', 'DataWidth', 'Description', 'DeviceID', 'ErrorCleared', 'ErrorDescription', 'ExtClock', 'Family', 'InstallDate', 'L2CacheSize', 'L2CacheSpeed', 'L3CacheSize', 'L3CacheSpeed', 'LastErrorCode', 'Level', 'LoadPercentage', 'Manufacturer', 'MaxClockSpeed', 'Name', 'NumberOfCores', 'NumberOfEnabledCore', 'NumberOfLogicalProcessors', 'OtherFamilyDescription', 'PartNumber', 'PNPDeviceID', 'PowerManagementCapabilities', 'PowerManagementSupported', 'ProcessorId', 'ProcessorType', 'Revision', 'Role', 'SecondLevelAddressTranslationExtensions', 'SerialNumber', 'SocketDesignation', 'Status', 'StatusInfo', 'Stepping', 'SystemCreationClassName', 'SystemName', 'ThreadCount', 'UniqueId', 'UpgradeMethod', 'Version', 'VirtualizationFirmwareEnabled', 'VMMonitorModeExtensions', 'VoltageCaps', 'PSComputerName', 'CimClass', 'CimInstanceProperties', 'CimSystemProperties')
    methods = @('Dispose', 'Equals', 'GetCimSessionComputerName', 'GetCimSessionInstanceId', 'GetHashCode', 'GetType', 'ToString') })
[void]$types.Add([ordered]@{ name = 'Microsoft.Management.Infrastructure.CimInstance#ROOT/StandardCimv2/MSFT_NetIPAddress'; complete = $false
    properties = @('IPAddress', 'IPv4Address', 'IPv6Address', 'InterfaceAlias', 'InterfaceIndex', 'AddressFamily', 'Type', 'PrefixLength', 'PrefixOrigin', 'SuffixOrigin', 'AddressState', 'ValidLifetime', 'PreferredLifetime', 'SkipAsSource', 'PolicyStore', 'Store', 'ifIndex', 'Caption', 'Description', 'ElementName', 'InstanceID', 'Name', 'PSComputerName', 'CimClass', 'CimInstanceProperties', 'CimSystemProperties')
    methods = @('Dispose', 'Equals', 'GetHashCode', 'GetType', 'ToString') })
[void]$types.Add([ordered]@{ name = 'Microsoft.Management.Infrastructure.CimInstance#ROOT/StandardCimv2/MSFT_DNSClientServerAddress'; complete = $false
    properties = @('InterfaceAlias', 'InterfaceIndex', 'AddressFamily', 'ServerAddresses', 'Address', 'Caption', 'Description', 'ElementName', 'Name', 'PSComputerName')
    methods = @('Dispose', 'Equals', 'GetHashCode', 'GetType', 'ToString') })
[void]$types.Add([ordered]@{ name = 'Microsoft.Management.Infrastructure.CimInstance#root/cimv2/Win32_LogicalDisk'; complete = $false
    properties = @('DeviceID', 'DriveType', 'FileSystem', 'FreeSpace', 'Size', 'VolumeName', 'VolumeSerialNumber', 'Caption', 'Description', 'Name', 'ProviderName', 'MediaType', 'PSComputerName')
    methods = @('Dispose', 'Equals', 'GetHashCode', 'GetType', 'ToString') })

$data = [ordered]@{ schemaVersion = 1; generatedWith = $PSVersionTable.PSVersion.ToString(); types = $types }
$data | ConvertTo-Json -Depth 5 | Set-Content -Path $out -Encoding utf8NoBOM
Remove-Item -Path $tmp -Recurse -Force
"Wrote $out ($($types.Count) types)"
