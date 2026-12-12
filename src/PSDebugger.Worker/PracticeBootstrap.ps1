# PowerShell Debugger – Übungsmodus (Practice Mode) bootstrap.
# Runs in the worker runspace BEFORE the user's script. Defines global functions that shadow
# system-changing or system-dependent cmdlets with simulated versions. This is NOT a security
# sandbox: module-qualified calls (Microsoft.PowerShell.Management\Stop-Service), .NET APIs and
# native programs are not intercepted.
# Compatible with Windows PowerShell 5.1 and PowerShell 7.
param([string]$PracticeRoot, [int]$CpuLoad = 35)

$global:__psdbgPracticeRoot = [System.IO.Path]::GetFullPath($PracticeRoot)
$global:__psdbgCpuSequence = @($CpuLoad, ($CpuLoad + 7), 91, ($CpuLoad + 20), 12, 85, ($CpuLoad - 5), 64)
$global:__psdbgCpuIndex = 0
$global:__psdbgRegistry = @{
    'HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' = @{ HideFileExt = 1; Hidden = 2; ShowSuperHidden = 0 }
}

function global:__psdbgNote {
    [System.Diagnostics.DebuggerHidden()] param([string]$Text)
    Write-Host ("[ÜBUNGSMODUS] " + $Text)
}

function global:__psdbgNewService {
    [System.Diagnostics.DebuggerHidden()] param([string]$Name, [string]$DisplayName, [string]$Status, [string]$StartType, [string[]]$Requires)
    $svc = [PSCustomObject]@{
        PSTypeName        = 'PSDebugger.Practice.ServiceController'
        Status            = $Status
        Name              = $Name
        DisplayName       = $DisplayName
        ServiceName       = $Name
        StartType         = $StartType
        CanStop           = ($Status -eq 'Running')
        MachineName       = '.'
        ServiceType       = 'Win32OwnProcess'
        RequiredServices  = @($Requires)
        DependentServices = @()
    }
    $set = New-Object System.Management.Automation.PSPropertySet('DefaultDisplayPropertySet', [string[]]@('Status', 'Name', 'DisplayName'))
    $members = [System.Management.Automation.PSMemberInfo[]]@($set)
    $svc | Add-Member -MemberType MemberSet -Name PSStandardMembers -Value $members -Force
    $svc
}

$global:__psdbgServices = @(
    (__psdbgNewService 'Spooler' 'Druckwarteschlange (Print Spooler)' 'Running' 'Automatic' @('RPCSS', 'http')),
    (__psdbgNewService 'PolicyAgent' 'IPsec-Richtlinien-Agent' 'Stopped' 'Manual' @('RPCSS')),
    (__psdbgNewService 'Power' 'Energie' 'Running' 'Automatic' @()),
    (__psdbgNewService 'PrintNotify' 'Druckererweiterungen und -benachrichtigungen' 'Stopped' 'Manual' @()),
    (__psdbgNewService 'AudioSrv' 'Windows-Audio' 'Running' 'Automatic' @('AudioEndpointBuilder')),
    (__psdbgNewService 'BITS' 'Intelligenter Hintergrundübertragungsdienst' 'Running' 'Manual' @('RpcSs')),
    (__psdbgNewService 'Dhcp' 'DHCP-Client' 'Running' 'Automatic' @('NSI', 'Afd')),
    (__psdbgNewService 'Dnscache' 'DNS-Client' 'Running' 'Automatic' @('nsi')),
    (__psdbgNewService 'EventLog' 'Windows-Ereignisprotokoll' 'Running' 'Automatic' @()),
    (__psdbgNewService 'W32Time' 'Windows-Zeitgeber' 'Stopped' 'Manual' @()),
    (__psdbgNewService 'WSearch' 'Windows Search' 'Running' 'Automatic' @('RPCSS')),
    (__psdbgNewService 'wuauserv' 'Windows Update' 'Stopped' 'Manual' @('rpcss')),
    (__psdbgNewService 'Themes' 'Designs' 'Running' 'Automatic' @()),
    (__psdbgNewService 'TermService' 'Remotedesktopdienste' 'Stopped' 'Manual' @('RPCSS')),
    (__psdbgNewService 'WinRM' 'Windows-Remoteverwaltung (WS-Verwaltung)' 'Stopped' 'Manual' @('RPCSS', 'HTTP'))
)

function global:__psdbgIsInsideRoot {
    [System.Diagnostics.DebuggerHidden()] param([string]$FullPath)
    if ([string]::IsNullOrEmpty($FullPath)) { return $true }
    $root = $global:__psdbgPracticeRoot.TrimEnd('\', '/')
    $comparison = [System.StringComparison]::OrdinalIgnoreCase
    return ($FullPath.Equals($root, $comparison) -or $FullPath.StartsWith($root + [System.IO.Path]::DirectorySeparatorChar, $comparison))
}

function global:__psdbgCheckPath {
    [System.Diagnostics.DebuggerHidden()] param([string]$Path, [string]$Command)
    if ([string]::IsNullOrEmpty($Path)) { return $true }
    try {
        $provider = $null
        $drive = $null
        $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path, [ref]$provider, [ref]$drive)
        if ($provider.Name -ne 'FileSystem') { return $true }
    }
    catch {
        return $true
    }
    if (__psdbgIsInsideRoot $full) { return $true }
    __psdbgNote ("$Command wurde blockiert: '$full' liegt außerhalb des Übungsordners '$($global:__psdbgPracticeRoot)'. Im Übungsmodus werden Dateien nur im Übungsordner verändert.")
    return $false
}

function global:__psdbgCheckParams {
    [System.Diagnostics.DebuggerHidden()] param($Bound, [string]$Command)
    foreach ($key in @('Path', 'LiteralPath', 'Destination', 'FilePath')) {
        if ($Bound.ContainsKey($key)) {
            foreach ($p in @($Bound[$key])) {
                if (-not (__psdbgCheckPath ([string]$p) $Command)) { return $false }
            }
        }
    }
    return $true
}

function global:__psdbgCheckItem {
    [System.Diagnostics.DebuggerHidden()] param($Item, [string]$Command)
    if ($null -eq $Item) { return $true }
    if ($Item -is [System.IO.FileSystemInfo]) { return (__psdbgCheckPath $Item.FullName $Command) }
    if ($Item -is [string]) { return (__psdbgCheckPath $Item $Command) }
    $pspath = $Item.PSObject.Properties['PSPath']
    if ($null -ne $pspath) { return (__psdbgCheckPath ([string]$pspath.Value) $Command) }
    return $true
}

# ---------------------------------------------------------------- file cmdlets: path-guard proxies
$__psdbgGuarded = @('Remove-Item', 'Move-Item', 'Copy-Item', 'New-Item', 'Rename-Item', 'Set-Content', 'Add-Content', 'Clear-Content', 'Out-File')
foreach ($__name in $__psdbgGuarded) {
    $__ok = $false
    try {
        $__cmd = Get-Command -Name ("Microsoft.PowerShell.Management\" + $__name), ("Microsoft.PowerShell.Utility\" + $__name) -CommandType Cmdlet -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -ne $__cmd) {
            $__meta = New-Object System.Management.Automation.CommandMetadata($__cmd)
            $__body = [System.Management.Automation.ProxyCommand]::Create($__meta)
            # NOTE: '$' must be doubled in .NET regex replacement strings ('$_' would mean "whole input").
            $__begin = "begin`n{`n    `$__blocked = -not (__psdbgCheckParams `$PSBoundParameters '$__name')`n    if (`$__blocked) { return }"
            $__process = "process`n{`n    if (`$__blocked) { return }`n    if (-not (__psdbgCheckItem `$_ '$__name')) { return }"
            $__end = "end`n{`n    if (`$__blocked) { return }"
            $__body = [regex]::Replace($__body, '(?m)^begin\r?\n\{', $__begin.Replace('$', '$$'))
            $__body = [regex]::Replace($__body, '(?m)^process\r?\n\{', $__process.Replace('$', '$$'))
            $__body = [regex]::Replace($__body, '(?m)^end\r?\n\{', $__end.Replace('$', '$$'))
            $__body = '[System.Diagnostics.DebuggerHidden()]' + "`n" + $__body
            if ($__body.Contains('__psdbgCheckParams') -and $__body.Contains('__psdbgCheckItem')) {
                Set-Item -Path ("Function:\global:" + $__name) -Value ([scriptblock]::Create($__body)) -ErrorAction Stop
                $__ok = $true
            }
        }
    }
    catch {
        $__ok = $false
    }
    if (-not $__ok) {
        # Fail closed: if the guard cannot be built, the command is not available in Practice Mode.
        $__text = "[System.Diagnostics.DebuggerHidden()] param() __psdbgNote '$__name ist im Übungsmodus nicht verfügbar (Schutzfunktion konnte nicht erstellt werden). Es wurde nichts ausgeführt.'"
        Set-Item -Path ("Function:\global:" + $__name) -Value ([scriptblock]::Create($__text))
    }
}
Remove-Variable -Name __name, __cmd, __meta, __body, __begin, __process, __end, __ok, __text, __psdbgGuarded -ErrorAction SilentlyContinue

# ---------------------------------------------------------------- services
function global:Get-Service {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(DefaultParameterSetName = 'Default')]
    param(
        [Parameter(Position = 0, ValueFromPipeline = $true, ValueFromPipelineByPropertyName = $true)]
        [Alias('ServiceName')]
        [string[]]$Name,
        [string[]]$DisplayName,
        [string[]]$Include,
        [string[]]$Exclude,
        [switch]$DependentServices,
        [switch]$RequiredServices,
        [string[]]$ComputerName
    )
    process {
        $result = @($global:__psdbgServices)
        if ($Name) {
            $matched = @()
            foreach ($n in $Name) {
                $found = @($result | Where-Object { $_.Name -like $n })
                if ($found.Count -eq 0 -and -not [System.Management.Automation.WildcardPattern]::ContainsWildcardCharacters($n)) {
                    $ex = New-Object System.InvalidOperationException("Cannot find any service with service name '$n'.")
                    $rec = New-Object System.Management.Automation.ErrorRecord($ex, 'NoServiceFoundForGivenName,Microsoft.PowerShell.Commands.GetServiceCommand', 'ObjectNotFound', $n)
                    $PSCmdlet.WriteError($rec)
                }
                $matched += $found
            }
            $result = $matched
        }
        if ($DisplayName) {
            $result = @($result | Where-Object { $d = $_.DisplayName; @($DisplayName | Where-Object { $d -like $_ }).Count -gt 0 })
        }
        if ($Include) { $result = @($result | Where-Object { $n = $_.Name; @($Include | Where-Object { $n -like $_ }).Count -gt 0 }) }
        if ($Exclude) { $result = @($result | Where-Object { $n = $_.Name; @($Exclude | Where-Object { $n -like $_ }).Count -eq 0 }) }
        $result | Sort-Object -Property Name
    }
}

function global:__psdbgChangeService {
    [System.Diagnostics.DebuggerHidden()]
    param($InputObject, [string[]]$Name, [string]$Action, [bool]$WhatIfMode, [bool]$PassThru)
    $targets = @()
    if ($null -ne $InputObject) { $targets += @($InputObject) }
    if ($Name) { foreach ($n in $Name) { $targets += @($global:__psdbgServices | Where-Object { $_.Name -like $n -or $_.DisplayName -like $n }) } }
    foreach ($t in $targets) {
        $svc = $global:__psdbgServices | Where-Object { $_.Name -eq $t.Name } | Select-Object -First 1
        if ($null -eq $svc) { __psdbgNote "Dienst '$($t.Name)' gibt es in den Übungsdaten nicht."; continue }
        if ($WhatIfMode) {
            Write-Host ("WhatIf: Ausführen des Vorgangs `"$Action`" für das Ziel `"$($svc.DisplayName) ($($svc.Name))`".")
            continue
        }
        switch ($Action) {
            'Stop-Service' {
                if ($svc.Status -eq 'Stopped') { __psdbgNote "Dienst '$($svc.Name)' ist bereits beendet – Stop-Service ändert nichts (kein Fehler)." }
                else { $svc.Status = 'Stopped'; $svc.CanStop = $false; __psdbgNote "Dienst '$($svc.Name)' wurde (simuliert) beendet. In echt wären Administratorrechte nötig." }
            }
            'Start-Service' {
                if ($svc.StartType -eq 'Disabled') { __psdbgNote "Dienst '$($svc.Name)' ist deaktiviert und kann nicht gestartet werden (simuliert)." }
                elseif ($svc.Status -eq 'Running') { __psdbgNote "Dienst '$($svc.Name)' läuft bereits – Start-Service ändert nichts." }
                else { $svc.Status = 'Running'; $svc.CanStop = $true; __psdbgNote "Dienst '$($svc.Name)' wurde (simuliert) gestartet. In echt wären Administratorrechte nötig." }
            }
            'Restart-Service' {
                $svc.Status = 'Running'; $svc.CanStop = $true
                __psdbgNote "Dienst '$($svc.Name)' wurde (simuliert) neu gestartet. In echt wären Administratorrechte nötig."
            }
        }
        if ($PassThru) { $svc }
    }
}

function global:Stop-Service {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([Parameter(ValueFromPipeline = $true)][object[]]$InputObject, [Parameter(Position = 0, ValueFromPipelineByPropertyName = $true)][Alias('ServiceName')][string[]]$Name, [string[]]$DisplayName, [switch]$Force, [switch]$PassThru, [switch]$NoWait)
    process { __psdbgChangeService -InputObject $InputObject -Name (@($Name) + @($DisplayName) | Where-Object { $_ }) -Action 'Stop-Service' -WhatIfMode ([bool]$WhatIfPreference) -PassThru $PassThru }
}
function global:Start-Service {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([Parameter(ValueFromPipeline = $true)][object[]]$InputObject, [Parameter(Position = 0, ValueFromPipelineByPropertyName = $true)][Alias('ServiceName')][string[]]$Name, [string[]]$DisplayName, [switch]$PassThru)
    process { __psdbgChangeService -InputObject $InputObject -Name (@($Name) + @($DisplayName) | Where-Object { $_ }) -Action 'Start-Service' -WhatIfMode ([bool]$WhatIfPreference) -PassThru $PassThru }
}
function global:Restart-Service {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([Parameter(ValueFromPipeline = $true)][object[]]$InputObject, [Parameter(Position = 0, ValueFromPipelineByPropertyName = $true)][Alias('ServiceName')][string[]]$Name, [string[]]$DisplayName, [switch]$Force, [switch]$PassThru)
    process { __psdbgChangeService -InputObject $InputObject -Name (@($Name) + @($DisplayName) | Where-Object { $_ }) -Action 'Restart-Service' -WhatIfMode ([bool]$WhatIfPreference) -PassThru $PassThru }
}
function global:Set-Service {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([Parameter(ValueFromPipeline = $true)][object]$InputObject, [Parameter(Position = 0, ValueFromPipelineByPropertyName = $true)][Alias('ServiceName')][string]$Name, [string]$DisplayName, [string]$Description, [string]$StartupType, [string]$Status, [switch]$PassThru)
    process {
        $target = if ($InputObject) { $InputObject.Name } else { $Name }
        $svc = $global:__psdbgServices | Where-Object { $_.Name -eq $target } | Select-Object -First 1
        if ($null -eq $svc) { __psdbgNote "Dienst '$target' gibt es in den Übungsdaten nicht."; return }
        if ($WhatIfPreference) { Write-Host "WhatIf: Ausführen des Vorgangs `"Set-Service`" für das Ziel `"$($svc.Name)`"."; return }
        if ($StartupType) { $svc.StartType = $StartupType; __psdbgNote "Starttyp von '$($svc.Name)' wurde (simuliert) auf '$StartupType' gesetzt." }
        if ($Status) { $svc.Status = $Status; __psdbgNote "Status von '$($svc.Name)' wurde (simuliert) auf '$Status' gesetzt." }
        if ($DisplayName) { $svc.DisplayName = $DisplayName }
        if ($PassThru) { $svc }
    }
}

# ---------------------------------------------------------------- processes
function global:Stop-Process {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(SupportsShouldProcess = $true, DefaultParameterSetName = 'Id')]
    param([Parameter(Position = 0, ParameterSetName = 'Id', ValueFromPipelineByPropertyName = $true)][int[]]$Id, [Parameter(ParameterSetName = 'Name', ValueFromPipelineByPropertyName = $true)][Alias('ProcessName')][string[]]$Name, [Parameter(ParameterSetName = 'InputObject', ValueFromPipeline = $true)][object[]]$InputObject, [switch]$Force, [switch]$PassThru)
    process {
        $what = if ($InputObject) { ($InputObject | ForEach-Object { "$($_.ProcessName) ($($_.Id))" }) -join ', ' } elseif ($Name) { $Name -join ', ' } else { $Id -join ', ' }
        if ($WhatIfPreference) { Write-Host "WhatIf: Ausführen des Vorgangs `"Stop-Process`" für das Ziel `"$what`"."; return }
        __psdbgNote "Prozess(e) $what würden beendet werden – im Übungsmodus wird nichts beendet."
    }
}
function global:Start-Process {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([Parameter(Position = 0)][string]$FilePath, [Parameter(Position = 1)][string[]]$ArgumentList, [string]$WorkingDirectory, [switch]$Wait, [switch]$PassThru, [string]$Verb, [switch]$NoNewWindow, [string]$WindowStyle)
    __psdbgNote "Start-Process '$FilePath' $($ArgumentList -join ' ') würde ein Programm starten – im Übungsmodus wird es nicht gestartet."
}

# ---------------------------------------------------------------- CPU / CIM
function global:Get-CimInstance {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding()]
    param([Parameter(Position = 0)][Alias('Class')][string]$ClassName, [string]$Namespace, [string]$Filter, [string]$Query, [string[]]$Property, [string[]]$ComputerName)
    if ($ClassName -eq 'Win32_Processor' -or $Query -match 'Win32_Processor') {
        $load = $global:__psdbgCpuSequence[$global:__psdbgCpuIndex % $global:__psdbgCpuSequence.Count]
        $global:__psdbgCpuIndex++
        $cpu = [PSCustomObject]@{
            PSTypeName = 'Microsoft.Management.Infrastructure.CimInstance#root/cimv2/Win32_Processor'
            DeviceID = 'CPU0'; Name = 'Übungs-CPU (simuliert) @ 3.00GHz'; Manufacturer = 'GenuineIntel'
            MaxClockSpeed = 3000; NumberOfCores = 4; NumberOfLogicalProcessors = 8; LoadPercentage = [int]$load
        }
        __psdbgNote "Get-CimInstance Win32_Processor liefert simulierte Werte (LoadPercentage = $load)."
        return $cpu
    }
    if ($ClassName -eq 'Win32_LogicalDisk') {
        return [PSCustomObject]@{ DeviceID = 'C:'; DriveType = 3; Size = [long]255GB; FreeSpace = [long]87GB; VolumeName = 'Windows' }
    }
    $real = Get-Command -Name 'CimCmdlets\Get-CimInstance' -ErrorAction SilentlyContinue
    if ($null -ne $real) { & $real @PSBoundParameters } else { __psdbgNote "Get-CimInstance '$ClassName' ist auf diesem System nicht verfügbar." }
}

# ---------------------------------------------------------------- registry
function global:__psdbgRegKey {
    [System.Diagnostics.DebuggerHidden()] param([string]$Path)
    $p = $Path -replace '^Microsoft\.PowerShell\.Core\\Registry::', '' -replace '^Registry::', ''
    $p = $p -replace '^HKCU:\\?', 'HKEY_CURRENT_USER\' -replace '^HKLM:\\?', 'HKEY_LOCAL_MACHINE\'
    $p = $p -replace '^HKEY_CURRENT_USER\\?', 'HKEY_CURRENT_USER\' -replace '\\+$', ''
    if ($p -like 'HKEY_*') { return $p }
    return $null
}

function global:Get-ItemProperty {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding()]
    param([Parameter(Position = 0, ValueFromPipelineByPropertyName = $true)][Alias('PSPath')][string[]]$Path, [Parameter(Position = 1)][string[]]$Name, [string[]]$LiteralPath)
    process {
        foreach ($p in @($Path) + @($LiteralPath)) {
            if (-not $p) { continue }
            $key = __psdbgRegKey $p
            if ($key -and $global:__psdbgRegistry.ContainsKey($key)) {
                $values = $global:__psdbgRegistry[$key]
                $obj = [ordered]@{}
                foreach ($k in $values.Keys) { if (-not $Name -or $Name -contains $k) { $obj[$k] = $values[$k] } }
                $obj['PSPath'] = "Microsoft.PowerShell.Core\Registry::$key"
                __psdbgNote "Get-ItemProperty liefert Übungswerte für '$key'."
                [PSCustomObject]$obj
            }
            else {
                $params = @{}
                if ($Name) { $params['Name'] = $Name }
                Microsoft.PowerShell.Management\Get-ItemProperty -Path $p @params
            }
        }
    }
}

function global:__psdbgSetRegistry {
    [System.Diagnostics.DebuggerHidden()] param([string]$Path, [string]$Name, $Value, [string]$Command)
    $key = __psdbgRegKey $Path
    if (-not $global:__psdbgRegistry.ContainsKey($key)) { $global:__psdbgRegistry[$key] = @{} }
    $global:__psdbgRegistry[$key][$Name] = $Value
    __psdbgNote "$Command '$key' -> $Name = $Value wurde nur simuliert. Die echte Registry wurde NICHT verändert."
}

foreach ($__regCmd in @('Set-ItemProperty', 'New-ItemProperty')) {
    $__fn = {
        [System.Diagnostics.DebuggerHidden()]
        [CmdletBinding(SupportsShouldProcess = $true)]
        param([Parameter(Position = 0, ValueFromPipelineByPropertyName = $true)][Alias('PSPath')][string[]]$Path, [Parameter(Position = 1)][string]$Name, [Parameter(Position = 2)][object]$Value, [string]$PropertyType, [Alias('Type')][string]$TypeParam, [switch]$Force, [switch]$PassThru, [string[]]$LiteralPath)
        process {
            foreach ($p in @($Path) + @($LiteralPath)) {
                if (-not $p) { continue }
                $cmdName = $MyInvocation.MyCommand.Name
                if (__psdbgRegKey $p) {
                    if ($WhatIfPreference) { Write-Host "WhatIf: Ausführen des Vorgangs `"$cmdName`" für das Ziel `"Element: $p Eigenschaft: $Name`"."; continue }
                    __psdbgSetRegistry $p $Name $Value $cmdName
                }
                elseif (__psdbgCheckPath $p $cmdName) {
                    $params = @{ Path = $p; Name = $Name; Value = $Value }
                    & ("Microsoft.PowerShell.Management\" + $cmdName) @params
                }
            }
        }
    }
    Set-Item -Path ("Function:\global:" + $__regCmd) -Value $__fn
}
Remove-Variable -Name __regCmd, __fn -ErrorAction SilentlyContinue

function global:Remove-ItemProperty {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding(SupportsShouldProcess = $true)]
    param([Parameter(Position = 0)][string[]]$Path, [Parameter(Position = 1)][string[]]$Name, [switch]$Force)
    foreach ($p in $Path) { __psdbgNote "Remove-ItemProperty '$p' -Name $($Name -join ',') wurde nur simuliert." }
}

# ---------------------------------------------------------------- event log
function global:Write-EventLog {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding()]
    param([Parameter(Position = 0)][string]$LogName, [Parameter(Position = 1)][string]$Source, [Parameter(Position = 3)][int]$EventId, [Parameter(Position = 2)][string]$EntryType = 'Information', [Parameter(Position = 4)][string]$Message, [int16]$Category, [string]$ComputerName)
    __psdbgNote "Ereignisprotokoll-Eintrag (simuliert): Log=$LogName Quelle=$Source ID=$EventId Typ=$EntryType Nachricht=`"$Message`""
}
function global:New-EventLog {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding()]
    param([Parameter(Position = 0)][string]$LogName, [Parameter(Position = 1)][string[]]$Source)
    __psdbgNote "New-EventLog (simuliert): Quelle '$($Source -join ', ')' im Protokoll '$LogName' registriert. In echt sind dafür Administratorrechte nötig."
}

# ---------------------------------------------------------------- Out-GridView
function global:Out-GridView {
    [System.Diagnostics.DebuggerHidden()]
    [CmdletBinding()]
    param([Parameter(ValueFromPipeline = $true)][psobject]$InputObject, [string]$Title = 'Out-GridView', [switch]$PassThru, [switch]$Wait, [ValidateSet('None', 'Single', 'Multiple')][string]$OutputMode = 'None')
    begin { $items = New-Object System.Collections.ArrayList }
    process { if ($null -ne $InputObject) { [void]$items.Add($InputObject) } }
    end {
        if (($PassThru -or $OutputMode -ne 'None') -and $null -ne $global:__psdbgGrid) {
            # -PassThru: the table in the program has OK / Cancel; only the chosen rows go on
            __psdbgNote "Out-GridView -PassThru: Tabelle '$Title' mit $($items.Count) Einträgen – Zeilen auswählen und mit OK bestätigen (Abbrechen = nichts weitergeben)."
            $mode = if ($OutputMode -eq 'Single') { 'Single' } else { 'Multiple' }
            foreach ($i in $global:__psdbgGrid.Select($Title, $items.ToArray(), $mode)) { $items[$i] }
            return
        }
        # the program shows the objects as a table; the list below is for choosing rows (-PassThru without the program)
        if ($null -ne $global:__psdbgGrid) { $global:__psdbgGrid.Show($Title, $items.ToArray()) }
        __psdbgNote "Out-GridView: Tabelle '$Title' mit $($items.Count) Einträgen."
        for ($i = 0; $i -lt $items.Count; $i++) {
            $item = $items[$i]
            $label = if ($item.PSObject.Properties['DisplayName']) { "$($item.Name) – $($item.DisplayName) [$($item.Status)]" } elseif ($item.PSObject.Properties['Name']) { [string]$item.Name } else { [string]$item }
            Write-Host ("  [{0}] {1}" -f ($i + 1), $label)
        }
        if ($PassThru -or $OutputMode -ne 'None') {
            $answer = Read-Host "Auswahl (Nummern mit Komma getrennt, leer = keine)"
            if ([string]::IsNullOrWhiteSpace($answer)) { return }
            foreach ($part in $answer.Split(',')) {
                $n = 0
                if ([int]::TryParse($part.Trim(), [ref]$n) -and $n -ge 1 -and $n -le $items.Count) {
                    $items[$n - 1]
                    if ($OutputMode -eq 'Single') { break }
                }
            }
        }
    }
}

# ---------------------------------------------------------------- system configuration (always simulated)
foreach ($__sysCmd in @('Restart-Computer', 'Stop-Computer', 'Set-ExecutionPolicy', 'Register-ScheduledTask', 'Unregister-ScheduledTask', 'Set-MpPreference', 'Set-NetIPAddress', 'New-NetIPAddress', 'Remove-NetIPAddress', 'Set-DnsClientServerAddress', 'Disable-NetAdapter', 'Enable-NetAdapter', 'Clear-EventLog', 'Format-Volume', 'Clear-Disk', 'Rename-Computer', 'New-LocalUser', 'Add-LocalGroupMember', 'Remove-LocalUser')) {
    $__text = "[System.Diagnostics.DebuggerHidden()] param() __psdbgNote '$__sysCmd würde die Systemkonfiguration ändern – im Übungsmodus wird nichts ausgeführt.'"
    Set-Item -Path ("Function:\global:" + $__sysCmd) -Value ([scriptblock]::Create($__text))
}
Remove-Variable -Name __sysCmd, __text -ErrorAction SilentlyContinue
