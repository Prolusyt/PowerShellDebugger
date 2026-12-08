using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD8001–PSD8010: commands with side effects on the system. These are notes, not errors.</summary>
internal static class SecurityRules
{
    private static readonly string[] FileChanging = { "Remove-Item", "Move-Item", "Rename-Item", "Clear-Content", "Set-Content", "Out-File", "Clear-Item", "Clear-RecycleBin", "Format-Volume", "Remove-ItemProperty", "Copy-Item", "Add-Content", "Export-Csv" };
    private static readonly string[] ServiceChanging = { "Stop-Service", "Start-Service", "Restart-Service", "Set-Service", "Suspend-Service", "Resume-Service", "New-Service", "Remove-Service" };
    private static readonly string[] RegistryChanging = { "Set-ItemProperty", "New-ItemProperty", "Remove-ItemProperty", "Rename-ItemProperty", "Clear-ItemProperty", "New-Item", "Remove-Item", "Set-Item" };
    private static readonly string[] TaskChanging = { "Register-ScheduledTask", "Unregister-ScheduledTask", "Set-ScheduledTask", "Enable-ScheduledTask", "Disable-ScheduledTask", "Start-ScheduledTask", "Stop-ScheduledTask" };
    private static readonly string[] SystemChanging =
    {
        "Restart-Computer", "Stop-Computer", "Set-Date", "Rename-Computer", "Add-Computer", "Remove-Computer", "Set-NetIPAddress", "New-NetIPAddress",
        "Remove-NetIPAddress", "Set-DnsClientServerAddress", "Disable-NetAdapter", "Enable-NetAdapter", "Set-NetFirewallProfile", "New-NetFirewallRule",
        "Remove-NetFirewallRule", "Set-NetFirewallRule", "Set-MpPreference", "Add-MpPreference", "Remove-MpPreference", "New-LocalUser", "Remove-LocalUser",
        "Set-LocalUser", "Add-LocalGroupMember", "Remove-LocalGroupMember", "Disable-LocalUser", "Enable-LocalUser", "Set-TimeZone", "Clear-EventLog",
        "Remove-EventLog", "Set-Acl", "Initialize-Disk", "Clear-Disk", "New-Partition", "Remove-Partition", "Set-Disk", "Set-NetConnectionProfile",
        "Install-Module", "Uninstall-Module", "Set-PSRepository", "Install-PackageProvider", "Enable-PSRemoting", "Disable-PSRemoting", "Set-Item",
    };
    private static readonly string[] NativeDangerous = { "taskkill", "sc", "sc.exe", "reg", "reg.exe", "schtasks", "schtasks.exe", "shutdown", "format", "diskpart", "bcdedit", "netsh", "icacls", "takeown", "cipher", "del", "rd", "rmdir", "net" };

    public static void Run(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var raw = cmd.GetCommandName();
            if (raw == null || ctx.Functions.ContainsKey(raw)) continue;
            var name = ctx.CanonicalName(raw);
            var meta = ctx.Resolve(raw);
            var args = CommandArgs.Bind(cmd, meta);
            bool whatIf = args.Has("WhatIf");
            var head = cmd.CommandElements[0].Extent;
            var path = PathOf(ctx, args);
            bool registry = path != null && Regex.IsMatch(path, @"^(HK\w+:|Registry::|HKEY_)", RegexOptions.IgnoreCase);
            var a = A(("command", name), ("target", TextUtil.Shorten(path ?? Target(args), 70)), ("variant", whatIf ? "whatIf" : ""));

            if (Is(name, RegistryChanging) && (registry || (path == null && Is(name, "Set-ItemProperty", "New-ItemProperty", "Remove-ItemProperty", "Rename-ItemProperty", "Clear-ItemProperty"))))
            {
                ctx.Report("PSD8004", head, a);
                continue;
            }
            if (Is(name, FileChanging))
            {
                bool recursiveDelete = Is(name, "Remove-Item") && args.Has("Recurse");
                bool overwrite = Is(name, "Set-Content", "Out-File", "Export-Csv") && !args.Has("Append") || Is(name, "Copy-Item", "Move-Item") && args.Has("Force");
                if (Is(name, "Copy-Item", "Add-Content", "Export-Csv") && !overwrite) continue;
                if (recursiveDelete) a["variant"] = whatIf ? "whatIf" : "recurse";
                ctx.Report("PSD8001", head, a, severity: recursiveDelete && !whatIf ? Severity.Warning : null);
                continue;
            }
            if (Is(name, ServiceChanging)) { ctx.Report("PSD8002", head, a); continue; }
            if (Is(name, "Stop-Process") || Is(raw, "taskkill", "taskkill.exe")) { ctx.Report("PSD8003", head, a); continue; }
            if (Is(name, "Set-ExecutionPolicy"))
            {
                var pol = StaticString(ctx, args.Named("ExecutionPolicy") ?? args.Positional(0)) ?? "";
                a["policy"] = pol;
                ctx.Report("PSD8005", head, a, severity: Is(pol, "Bypass", "Unrestricted") ? Severity.Warning : null);
                continue;
            }
            if (Is(raw, "powershell", "powershell.exe", "pwsh", "pwsh.exe") && cmd.CommandElements.Any(e => Regex.IsMatch(e.Extent.Text, @"^-(ExecutionPolicy|ep|exec)$", RegexOptions.IgnoreCase)))
            {
                a["variant"] = "processBypass";
                ctx.Report("PSD8005", head, a);
                continue;
            }
            if (Is(name, TaskChanging) || Is(raw, "schtasks", "schtasks.exe")) { ctx.Report("PSD8006", head, a); continue; }
            if (Is(name, SystemChanging))
            {
                bool defender = name.Contains("MpPreference", StringComparison.OrdinalIgnoreCase) && cmd.Extent.Text.Contains("-Disable", StringComparison.OrdinalIgnoreCase);
                if (defender) a["variant"] = "defender";
                ctx.Report("PSD8007", head, a, severity: defender || Is(name, "Restart-Computer", "Stop-Computer") && !whatIf ? Severity.Warning : null);
                continue;
            }
            if (Is(raw, NativeDangerous))
            {
                a["variant"] = "native";
                ctx.Report("PSD8007", head, a);
                continue;
            }
            if (Is(name, "Invoke-Expression"))
            {
                // download and execute: iex (iwr ...) / iex (New-Object Net.WebClient).DownloadString(...)
                bool download = Regex.IsMatch(cmd.Extent.Text, @"(Invoke-WebRequest|Invoke-RestMethod|\biwr\b|\birm\b|DownloadString|WebClient|curl|wget)", RegexOptions.IgnoreCase);
                if (download) { ctx.Report("PSD8008", head, a); continue; }
                ctx.Report("PSD8009", head, a);
                continue;
            }
            if (Is(name, "Write-EventLog", "New-EventLog", "Limit-EventLog"))
            {
                a["variant"] = Is(name, "New-EventLog") ? "newLog" : "";
                if (args.Named("Source") is { } src) a["source"] = src.Extent.Text.Trim('"', '\'');
                ctx.Report("PSD8010", head, a);
                continue;
            }
        }

        // download | iex
        foreach (var p in ctx.Script.FindAll<PipelineAst>())
        {
            if (p.PipelineElements.Count < 2) continue;
            var last = p.PipelineElements[^1] as CommandAst;
            if (last == null || !Is(ctx.CanonicalName(last.GetCommandName() ?? ""), "Invoke-Expression")) continue;
            if (p.PipelineElements.Take(p.PipelineElements.Count - 1).OfType<CommandAst>().Any(c => Is(ctx.CanonicalName(c.GetCommandName() ?? ""), "Invoke-WebRequest", "Invoke-RestMethod")))
                ctx.Report("PSD8008", p.Extent, A(("command", "Invoke-Expression"), ("target", TextUtil.Shorten(p.Extent.Text, 70)), ("variant", "")));
        }
    }

    private static string? PathOf(AnalysisContext ctx, CommandArgs args)
    {
        var e = args.Named("Path") ?? args.Named("LiteralPath") ?? args.Named("FilePath") ?? args.Positional(0);
        return StaticString(ctx, e) ?? e?.Extent.Text;
    }

    private static string Target(CommandArgs args)
    {
        var e = args.Named("Name") ?? args.Named("InputObject") ?? args.Named("Id") ?? args.Positional(0);
        return e?.Extent.Text ?? "";
    }
}
