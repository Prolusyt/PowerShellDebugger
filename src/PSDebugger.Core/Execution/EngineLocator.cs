using System.Runtime.InteropServices;

namespace PSDebugger.Core.Execution;

public enum EngineKind
{
    /// <summary>Windows PowerShell 5.1 (powershell.exe, .NET Framework).</summary>
    WindowsPowerShell,
    /// <summary>PowerShell 7 (pwsh.exe, .NET).</summary>
    PowerShell7
}

/// <summary>An installed PowerShell that can host the worker.</summary>
public sealed class EngineInfo
{
    public EngineKind Kind { get; init; }
    public string Path { get; init; } = "";
    /// <summary>Version reported by the worker after it started (filled in by DebugSession), or null.</summary>
    public string? Version { get; set; }

    public string DisplayName => Kind == EngineKind.WindowsPowerShell
        ? "Windows PowerShell 5.1" + (Version != null ? $" ({Version})" : "")
        : "PowerShell 7" + (Version != null ? $" ({Version})" : "");

    public string ShortName => Kind == EngineKind.WindowsPowerShell ? "5.1" : "7";

    public override string ToString() => $"{DisplayName} – {Path}";
}

/// <summary>
/// Finds the PowerShell engines on this computer. Windows PowerShell 5.1 is part of Windows 10/11;
/// PowerShell 7 is optional. Nothing is installed or downloaded.
/// </summary>
public static class EngineLocator
{
    public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>All engines found, Windows PowerShell first (it is the primary target).</summary>
    public static List<EngineInfo> FindAll()
    {
        var list = new List<EngineInfo>();
        var wps = FindWindowsPowerShell();
        if (wps != null) list.Add(wps);
        var pwsh = FindPwsh();
        if (pwsh != null) list.Add(pwsh);
        return list;
    }

    /// <summary>The preferred engine: the requested kind if available, otherwise any.</summary>
    public static EngineInfo? Find(EngineKind? preferred = null)
    {
        var all = FindAll();
        if (preferred != null)
        {
            var p = all.FirstOrDefault(e => e.Kind == preferred);
            if (p != null) return p;
        }
        return all.FirstOrDefault();
    }

    public static EngineInfo? FindWindowsPowerShell()
    {
        if (!IsWindows) return null;
        var sysRoot = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        // A 32-bit process would be redirected to SysWOW64; Sysnative reaches the 64-bit one.
        var candidates = new List<string>();
        if (!Environment.Is64BitProcess && Environment.Is64BitOperatingSystem)
            candidates.Add(System.IO.Path.Combine(sysRoot, "Sysnative", "WindowsPowerShell", "v1.0", "powershell.exe"));
        candidates.Add(System.IO.Path.Combine(sysRoot, "System32", "WindowsPowerShell", "v1.0", "powershell.exe"));
        foreach (var c in candidates)
            if (File.Exists(c)) return new EngineInfo { Kind = EngineKind.WindowsPowerShell, Path = c };
        return null;
    }

    public static EngineInfo? FindPwsh()
    {
        string exe = IsWindows ? "pwsh.exe" : "pwsh";
        var candidates = new List<string>();
        var custom = Environment.GetEnvironmentVariable("PSDEBUGGER_PWSH");
        if (!string.IsNullOrEmpty(custom)) candidates.Add(custom);

        if (IsWindows)
        {
            foreach (var pf in new[] { Environment.GetEnvironmentVariable("ProgramFiles"), Environment.GetEnvironmentVariable("ProgramW6432") })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                var root = System.IO.Path.Combine(pf, "PowerShell");
                if (Directory.Exists(root))
                {
                    // 7, 7-preview, ... newest first
                    foreach (var d in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                        candidates.Add(System.IO.Path.Combine(d, exe));
                }
            }
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(local))
            {
                candidates.Add(System.IO.Path.Combine(local, "Microsoft", "WindowsApps", exe)); // Microsoft Store (app execution alias)
                candidates.Add(System.IO.Path.Combine(local, "Microsoft", "powershell", exe));
            }
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile)) candidates.Add(System.IO.Path.Combine(profile, ".dotnet", "tools", exe));
        }
        else
        {
            candidates.Add("/usr/local/bin/pwsh");
            candidates.Add("/usr/bin/pwsh");
            candidates.Add("/opt/microsoft/powershell/7/pwsh");
            candidates.Add("/snap/bin/pwsh");
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { candidates.Add(System.IO.Path.Combine(dir.Trim('"'), exe)); } catch (ArgumentException) { }
        }

        foreach (var c in candidates)
        {
            try
            {
                if (File.Exists(c)) return new EngineInfo { Kind = EngineKind.PowerShell7, Path = System.IO.Path.GetFullPath(c) };
            }
            catch { /* invalid path in PATH */ }
        }
        return null;
    }
}
