using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Processes, event log, CIM classes and the Explorer registry settings:
/// PSD2016 process name with ".exe" / Stop-Process with a name at the -Id position,
/// PSD2017 Write-EventLog/New-EventLog values (log name "Anwendung", event ID, entry type),
/// PSD2012 CIM/WMI class that does not exist (Win32_CPU → Win32_Processor),
/// PSD4012 Explorer\Advanced registry values (value name, key, value, type, restarting Explorer).
/// All checks are static: nothing is read from or written to the registry.
/// </summary>
internal static class SystemRules
{
    public static void Run(AnalysisContext ctx)
    {
        ProcessNames(ctx);
        EventLog(ctx);
        CimClasses(ctx);
        ExplorerRegistry(ctx);
    }

    // ------------------------------------------------------------------ PSD2016

    private static void ProcessNames(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var name = CanonicalName(ctx, cmd);
            if (!Is(name, "Get-Process", "Stop-Process", "Wait-Process", "Debug-Process")) continue;
            var a = CommandArgs.Bind(cmd, ctx.Resolve(name));
            var nameArg = a.Named("Name") ?? (Is(name, "Stop-Process") ? null : a.Positional(0));
            foreach (var value in Values(nameArg))
            {
                if (value.Value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && value.Value.Length > 4)
                {
                    var off = Flow.ValueOffset(value);
                    ctx.Report("PSD2016", value.Extent, A(("command", name!), ("value", value.Value), ("corrected", value.Value[..^4]), ("variant", "exe")),
                        off != null ? new[] { new TextEdit(off.Value + value.Value.Length - 4, 4, "") } : null);
                }
            }
            // Stop-Process notepad: the first positional value is -Id (a number). Only Stop-Process: its default
            // parameter set is Id; Wait-Process, Get-Process and Debug-Process bind a positional value to -Name.
            if (Is(name, "Stop-Process") && !a.Has("Name") && !a.Has("Id") && !a.Has("InputObject") && a.Positional(0) is StringConstantExpressionAst pos
                && !long.TryParse(pos.Value, out _))
            {
                var corrected = pos.Value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? pos.Value[..^4] : pos.Value;
                var q = pos.StringConstantType == StringConstantType.BareWord ? "" : pos.StringConstantType == StringConstantType.SingleQuoted ? "'" : "\"";
                ctx.Report("PSD2016", pos.Extent, A(("command", name!), ("value", pos.Value), ("corrected", corrected), ("variant", "positionalId")),
                    new[] { AnalysisContext.Replace(pos.Extent, "-Name " + q + corrected + q) },
                    severity: Severity.Error, category: DiagnosticCategory.RuntimeError);
            }
        }
    }

    private static IEnumerable<StringConstantExpressionAst> Values(ExpressionAst? e) => e switch
    {
        StringConstantExpressionAst s => new[] { s },
        ArrayLiteralAst al => al.Elements.OfType<StringConstantExpressionAst>(),
        _ => Enumerable.Empty<StringConstantExpressionAst>()
    };

    // ------------------------------------------------------------------ PSD2017

    private static readonly Dictionary<string, string> LogNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Anwendung"] = "Application", ["Anwendungen"] = "Application", ["App"] = "Application", ["Apps"] = "Application", ["Applications"] = "Application",
        ["Anwendungsprotokoll"] = "Application", ["Sicherheit"] = "Security", ["System32"] = "System",
    };

    private static readonly Dictionary<string, string> EntryTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Info"] = "Information", ["Informationen"] = "Information", ["Hinweis"] = "Information", ["Warn"] = "Warning", ["Warnung"] = "Warning",
        ["Fehler"] = "Error", ["Err"] = "Error", ["Critical"] = "Error", ["Kritisch"] = "Error",
    };

    private static void EventLog(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var name = CanonicalName(ctx, cmd);
            if (!Is(name, "Write-EventLog", "New-EventLog", "Get-EventLog", "Limit-EventLog", "Clear-EventLog")) continue;
            var a = CommandArgs.Bind(cmd, ctx.Resolve(name));
            var log = a.Named("LogName") ?? (Is(name, "Get-EventLog", "Write-EventLog") ? a.Positional(0) : null);
            if (log is StringConstantExpressionAst ls && LogNames.TryGetValue(ls.Value, out var real) && Flow.ValueOffset(ls) is { } lo)
                ctx.Report("PSD2017", ls.Extent, A(("command", name!), ("value", ls.Value), ("corrected", real), ("variant", "logName")),
                    new[] { new TextEdit(lo, ls.Value.Length, real) }, severity: Severity.Error, category: DiagnosticCategory.RuntimeError);
            if (!Is(name, "Write-EventLog")) continue;
            if (a.Named("EventId") is { } idArg && Flow.Int(idArg) is { } id && (id < 0 || id > 65535))
                ctx.Report("PSD2017", idArg.Extent, A(("command", name!), ("value", id.ToString()), ("variant", "eventId")),
                    severity: Severity.Error, category: DiagnosticCategory.RuntimeError);
            if (a.Named("EntryType") is StringConstantExpressionAst et && !Regex.IsMatch(et.Value, "^(Error|Warning|Information|SuccessAudit|FailureAudit)$", RegexOptions.IgnoreCase))
            {
                EntryTypes.TryGetValue(et.Value, out var corrected);
                var off = Flow.ValueOffset(et);
                ctx.Report("PSD2017", et.Extent, A(("command", name!), ("value", et.Value), ("corrected", corrected ?? "Information"), ("variant", "entryType")),
                    corrected != null && off != null ? new[] { new TextEdit(off.Value, et.Value.Length, corrected) } : null,
                    severity: Severity.Error, category: DiagnosticCategory.RuntimeError, suggestion: corrected == null);
            }
        }
    }

    // ------------------------------------------------------------------ PSD2012

    /// <summary>Common Win32 classes used in class (CPU, disks, memory, services, processes, operating system).</summary>
    private static readonly string[] KnownClasses =
    {
        "Win32_Processor", "Win32_LogicalDisk", "Win32_DiskDrive", "Win32_Volume", "Win32_PhysicalMemory", "Win32_OperatingSystem", "Win32_ComputerSystem",
        "Win32_Service", "Win32_Process", "Win32_BIOS", "Win32_NetworkAdapter", "Win32_NetworkAdapterConfiguration", "Win32_UserAccount", "Win32_Group",
        "Win32_Share", "Win32_Printer", "Win32_VideoController", "Win32_BaseBoard", "Win32_StartupCommand", "Win32_QuickFixEngineering", "Win32_Product",
        "Win32_Battery", "Win32_TimeZone", "Win32_Environment", "Win32_SystemDriver", "Win32_PerfFormattedData_PerfOS_Processor",
        "Win32_PerfFormattedData_PerfOS_Memory", "Win32_LocalTime", "Win32_PageFileUsage", "Win32_DiskPartition", "Win32_Account", "Win32_LoggedOnUser",
        "Win32_NTLogEvent", "Win32_ScheduledJob", "Win32_SoundDevice", "Win32_Keyboard", "Win32_PointingDevice", "Win32_DesktopMonitor", "Win32_CDROMDrive",
        "Win32_USBController", "Win32_USBHub", "Win32_PnPEntity", "Win32_Fan", "Win32_TemperatureProbe", "Win32_ComputerSystemProduct", "Win32_MappedLogicalDisk",
        "Win32_NetworkLoginProfile", "Win32_Directory", "Win32_Thread", "Win32_SystemEnclosure", "Win32_CacheMemory", "Win32_PhysicalMemoryArray",
    };

    private static readonly Dictionary<string, string> ClassSynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Win32_CPU"] = "Win32_Processor", ["Win32_Processors"] = "Win32_Processor", ["Win32_Prozessor"] = "Win32_Processor", ["Win32_CPUs"] = "Win32_Processor",
        ["Win32_Disk"] = "Win32_LogicalDisk", ["Win32_Disks"] = "Win32_LogicalDisk", ["Win32_HardDisk"] = "Win32_LogicalDisk", ["Win32_LogicalDisks"] = "Win32_LogicalDisk",
        ["Win32_Drive"] = "Win32_LogicalDisk", ["Win32_Festplatte"] = "Win32_LogicalDisk",
        ["Win32_Memory"] = "Win32_PhysicalMemory", ["Win32_RAM"] = "Win32_PhysicalMemory", ["Win32_Speicher"] = "Win32_PhysicalMemory",
        ["Win32_OS"] = "Win32_OperatingSystem", ["Win32_System"] = "Win32_ComputerSystem", ["Win32_Computer"] = "Win32_ComputerSystem",
        ["Win32_Services"] = "Win32_Service", ["Win32_Processes"] = "Win32_Process", ["Win32_Dienst"] = "Win32_Service", ["Win32_Prozess"] = "Win32_Process",
        ["Win32_Network"] = "Win32_NetworkAdapter", ["Win32_GPU"] = "Win32_VideoController", ["Win32_Graphics"] = "Win32_VideoController", ["Win32_Mainboard"] = "Win32_BaseBoard",
    };

    private static void CimClasses(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var name = CanonicalName(ctx, cmd);
            if (!Is(name, "Get-CimInstance", "Get-WmiObject")) continue;
            var a = CommandArgs.Bind(cmd, ctx.Resolve(name));
            if (a.Has("Namespace") || a.Has("Query")) continue;
            if ((a.Named("ClassName") ?? a.Named("Class") ?? a.Positional(0)) is not StringConstantExpressionAst cls) continue;
            var c = cls.Value;
            if (!c.StartsWith("Win32_", StringComparison.OrdinalIgnoreCase) || KnownClasses.Any(k => k.Equals(c, StringComparison.OrdinalIgnoreCase))) continue;
            if (c.StartsWith("Win32_Perf", StringComparison.OrdinalIgnoreCase)) continue;
            string? corrected = ClassSynonyms.TryGetValue(c, out var syn) ? syn
                : TextUtil.Closest(c, KnownClasses, 2);
            if (corrected == null) continue;
            var off = Flow.ValueOffset(cls);
            ctx.Report("PSD2012", cls.Extent, A(("command", name!), ("value", c), ("corrected", corrected)),
                off != null ? new[] { new TextEdit(off.Value, c.Length, corrected) } : null,
                severity: Severity.Error, category: DiagnosticCategory.RuntimeError);
        }
    }

    // ------------------------------------------------------------------ PSD4012 Explorer\Advanced

    private const string AdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    /// <summary>Known DWORD values below Explorer\Advanced with what 0/1/2 mean.</summary>
    private static readonly Dictionary<string, string> AdvancedValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HideFileExt"] = "0 = Dateiendungen anzeigen, 1 = ausblenden",
        ["Hidden"] = "1 = versteckte Dateien anzeigen, 2 = ausblenden",
        ["ShowSuperHidden"] = "1 = geschützte Systemdateien anzeigen, 0 = ausblenden",
        ["LaunchTo"] = "1 = Explorer öffnet \"Dieser PC\", 2 = Schnellzugriff",
        ["TaskbarAl"] = "0 = Taskleiste links, 1 = zentriert (Windows 11)",
        ["ShowTaskViewButton"] = "0 = Taskansicht-Schaltfläche aus, 1 = an",
        ["TaskbarSmallIcons"] = "1 = kleine Symbole, 0 = normale",
        ["SeparateProcess"] = "1 = Ordnerfenster in eigenem Prozess",
        ["NavPaneExpandToCurrentFolder"] = "1 = Navigationsbereich folgt dem Ordner",
        ["ShowCompColor"] = "1 = komprimierte Dateien farbig",
        ["HideDrivesWithNoMedia"] = "1 = leere Laufwerke ausblenden",
    };

    /// <summary>
    /// Other real value names below Explorer\Advanced (Windows 10/11). They are never treated as a misspelling of one
    /// of the names above (TaskbarDa = widgets, TaskbarMn = chat, TaskbarSd = show desktop, TaskbarSi = taskbar size).
    /// </summary>
    private static readonly HashSet<string> OtherAdvancedValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "TaskbarDa", "TaskbarMn", "TaskbarSd", "TaskbarSi", "TaskbarGlomLevel", "TaskbarAnimations", "TaskbarBadges", "TaskbarFlashing",
        "TaskbarSizeMove", "TaskbarEndTask", "TaskbarAutoHideInTabletMode", "TaskbarStateLastRun", "TaskbarMultiMon", "MMTaskbarEnabled",
        "MMTaskbarMode", "MMTaskbarGlomLevel", "ShowCortanaButton", "ShowCopilotButton", "ShowSecondsInSystemClock", "StoreAppsOnTaskbar",
        "AutoCheckSelect", "DontPrettyPath", "Filter", "HideIcons", "HideMergeConflicts", "IconsOnly", "ListviewAlphaSelect", "ListviewShadow",
        "MapNetDrvBtn", "NavPaneShowAllFolders", "NavPaneShowAllCloudStates", "ReindexedProfile", "ServerAdminUI", "ShowEncryptCompressedColor",
        "ShowInfoTip", "ShowStatusBar", "ShowTypeOverlay", "ShowPreviewHandlers", "ShowSyncProviderNotifications", "SharingWizardOn",
        "PersistBrowsers", "FolderContentsInfoTip", "DisablePreviewDesktop", "DisallowShaking", "WebView", "UseCompactMode", "AlwaysShowMenus",
        "StartMenuInit", "StartMigratedBrowserPin", "Start_TrackDocs", "Start_TrackProgs", "Start_ShowClassicMode", "Start_Layout",
        "Start_IrisRecommendations", "Start_AccountNotifications", "Start_SearchFiles", "Start_PowerButtonAction", "Start_JumpListItems",
        "Start_NotifyNewApps", "Start_ShowRun", "Start_ShowControlPanel", "Start_ShowMyDocs", "Start_ShowRecentDocs", "EnableSnapAssistFlyout",
        "EnableSnapBar", "EnableTaskGroups", "SnapAssist", "SnapFill", "JointResize", "MultiTaskingAltTabFilter", "ExtendedUIHoverTime",
        "DesktopLivePreviewHoverTime", "ThumbnailLivePreviewHoverTime", "ShellMigrationLevel", "OTPTBImprSuccess", "EnableBalloonTips",
        "LastActiveClick", "SuperHidden",
    };

    private static readonly Dictionary<string, string> ValueNameSynonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HideFileExtension"] = "HideFileExt", ["HideFileExtensions"] = "HideFileExt", ["HideFileExts"] = "HideFileExt", ["HideExt"] = "HideFileExt",
        ["HideExtensions"] = "HideFileExt", ["FileExt"] = "HideFileExt", ["HideFileExtention"] = "HideFileExt", ["ShowFileExt"] = "HideFileExt",
        ["ShowHidden"] = "Hidden", ["HiddenFiles"] = "Hidden", ["ShowHiddenFiles"] = "Hidden", ["ShowSuperHiddenFiles"] = "ShowSuperHidden",
    };

    private static void ExplorerRegistry(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var name = CanonicalName(ctx, cmd);
            if (!Is(name, "Set-ItemProperty", "New-ItemProperty", "Get-ItemProperty", "Get-ItemPropertyValue", "Remove-ItemProperty")) continue;
            var a = CommandArgs.Bind(cmd, ctx.Resolve(name));
            var pathArg = a.Named("Path") ?? a.Named("LiteralPath") ?? a.Positional(0);
            var path = Flow.ExpandStatic(ctx, pathArg);
            var valueNameArg = a.Named("Name") ?? a.Positional(1);
            var valueName = StaticString(ctx, valueNameArg);
            if (path == null) continue;
            var normalized = Regex.Replace(path, @"^(Registry::)?(HKCU:|HKEY_CURRENT_USER|HKCU)\\?", "", RegexOptions.IgnoreCase).TrimEnd('\\');
            bool isAdvanced = normalized.Equals(AdvancedKey, StringComparison.OrdinalIgnoreCase);
            bool isExplorer = normalized.Equals(@"Software\Microsoft\Windows\CurrentVersion\Explorer", StringComparison.OrdinalIgnoreCase);
            bool hkcu = Regex.IsMatch(path, @"^(Registry::)?(HKCU|HKEY_CURRENT_USER)", RegexOptions.IgnoreCase);
            if (!hkcu && Regex.IsMatch(path, @"^(Registry::)?(HKLM:|HKEY_LOCAL_MACHINE)", RegexOptions.IgnoreCase)
                && Regex.IsMatch(path, @"Explorer\\Advanced\\?$", RegexOptions.IgnoreCase) && valueName != null && AdvancedValues.ContainsKey(valueName))
            {
                ctx.Report("PSD4012", pathArg!.Extent, A(("path", path), ("name", valueName), ("variant", "machineKey")));
                continue;
            }
            if (!hkcu || !(isAdvanced || isExplorer)) continue;

            // the value name is misspelled (HideFileExtension instead of HideFileExt)
            string? knownName = valueName != null && AdvancedValues.ContainsKey(valueName) ? valueName : null;
            // a real value name (TaskbarDa, TaskbarMn, …) is never a misspelling of another one
            if (valueName != null && knownName == null && !OtherAdvancedValues.Contains(valueName))
            {
                bool synonym = ValueNameSynonyms.TryGetValue(valueName, out var syn);
                var corrected = synonym ? syn : TextUtil.Closest(valueName, AdvancedValues.Keys, 2);
                if (corrected != null && valueNameArg is StringConstantExpressionAst vs && Flow.ValueOffset(vs) is { } vo)
                {
                    // a guessed spelling (edit distance) or a name with the opposite meaning (ShowFileExt) is only a suggestion
                    ctx.Report("PSD4012", vs.Extent, A(("name", valueName), ("corrected", corrected), ("meaning", AdvancedValues[corrected]), ("variant", "valueName")),
                        new[] { new TextEdit(vo, vs.Value.Length, corrected) }, suggestion: !synonym || Is(valueName, "ShowFileExt", "ShowHidden", "ShowHiddenFiles"));
                    knownName = corrected;
                }
            }
            // HideFileExt below ...\Explorer instead of ...\Explorer\Advanced
            if (isExplorer && knownName != null && pathArg is StringConstantExpressionAst ps && Flow.ValueOffset(ps) is { } po)
            {
                var trimmed = ps.Value.TrimEnd('\\');
                ctx.Report("PSD4012", ps.Extent, A(("path", ps.Value), ("corrected", trimmed + "\\Advanced"), ("name", knownName), ("variant", "keyPath")),
                    new[] { new TextEdit(po, ps.Value.Length, trimmed + "\\Advanced") });
            }
            if (knownName == null || !Is(name, "Set-ItemProperty", "New-ItemProperty")) continue;

            // -Value "nein"/"ja"/$true: the value is a number (DWORD)
            var valueArg = a.Named("Value") ?? a.Positional(2);
            if (valueArg is StringConstantExpressionAst sv && !long.TryParse(sv.Value, out _) || valueArg is VariableExpressionAst { VariablePath.UserPath: var bv } && Is(bv, "true", "false"))
            {
                var text = valueArg is StringConstantExpressionAst s2 ? s2.Value : valueArg!.Extent.Text;
                ctx.Report("PSD4012", valueArg!.Extent, A(("name", knownName), ("value", text), ("meaning", AdvancedValues[knownName]), ("variant", "value")),
                    severity: Severity.Error, category: DiagnosticCategory.RuntimeError);
            }
            else if (Flow.Int(valueArg) is { } num && !Allowed(knownName, num))
                ctx.Report("PSD4012", valueArg!.Extent, A(("name", knownName), ("value", num.ToString()), ("meaning", AdvancedValues[knownName]), ("variant", "valueRange")));

            // -PropertyType String / -Type String: Explorer reads a DWORD
            var typeArg = a.Named("PropertyType") ?? a.Named("Type");
            if (typeArg is StringConstantExpressionAst ts && !Is(ts.Value, "DWord") && Flow.ValueOffset(ts) is { } to)
                ctx.Report("PSD4012", ts.Extent, A(("name", knownName), ("type", ts.Value), ("variant", "valueType")),
                    new[] { new TextEdit(to, ts.Value.Length, "DWord") });
        }

        // Explorer restart: Stop-Process explorer, then Start-Process explorer
        var stops = Commands(ctx).Where(c => Is(CanonicalName(ctx, c), "Stop-Process") && c.CommandElements.Skip(1).OfType<StringConstantExpressionAst>()
            .Any(s => Is(s.Value, "explorer", "explorer.exe"))
            && !c.CommandElements.OfType<CommandParameterAst>().Any(p => Is(p.ParameterName, "WhatIf"))).ToList();   // -WhatIf: only a simulation
        foreach (var stop in stops)
        {
            var start = Commands(ctx).FirstOrDefault(c => Is(CanonicalName(ctx, c), "Start-Process") && c.Extent.StartOffset > stop.Extent.EndOffset
                && c.CommandElements.Skip(1).OfType<StringConstantExpressionAst>().Any(s => Is(s.Value, "explorer", "explorer.exe")));
            ctx.Report("PSD4012", stop.Extent, A(("command", stop.Extent.Text), ("variant", start != null ? "explorerStart" : "explorerRestart")),
                severity: Severity.Information, category: DiagnosticCategory.Security);
        }
    }

    private static bool Allowed(string name, long value) => name.ToLowerInvariant() switch
    {
        "hidden" => value is 1 or 2,
        "launchto" => value is 1 or 2 or 3,
        _ => value is 0 or 1,
    };
}
