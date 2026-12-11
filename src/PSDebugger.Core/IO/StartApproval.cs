using System.Runtime.InteropServices;

namespace PSDebugger.Core.IO;

/// <summary>
/// Windows shows the SmartScreen screen ("Windows protected your PC" → "Run anyway") for program
/// files that carry the "downloaded from the internet" mark (the Zone.Identifier stream). Once the
/// user has allowed this program to start, the mark is removed from the RUNNING program file only
/// (PowerShellDebugger.exe or PowerShellDebugger-CLI.exe), so the screen does not come back at
/// every start.
/// <para>
/// Nothing else is changed: no system setting, no SmartScreen setting, no other file. Scripts,
/// examples and the other program file keep their mark (the setup script asks before unblocking
/// those). Can be switched off with the setting <c>RememberStartApproval</c>.
/// </para>
/// </summary>
public static class StartApproval
{
    /// <summary>
    /// Removes the mark from the running program file. Returns the file whose mark was removed, or
    /// null when there was nothing to do. Never throws.
    /// </summary>
    public static string? RememberForRunningProgram(string? runningExe = null)
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return null;
            runningExe ??= Environment.ProcessPath;
            if (string.IsNullOrEmpty(runningExe)) return null;
            // only when this really is one of our program files (not dotnet.exe, not a test host);
            // also the versioned download names such as PowerShellDebugger-1.1.3-win-x64.exe
            var name = Path.GetFileName(runningExe);
            if (!name.StartsWith("PowerShellDebugger", StringComparison.OrdinalIgnoreCase)
                || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            var file = Path.GetFullPath(runningExe);
            // DeleteFile on the alternate data stream removes only the mark, never the file itself
            return DeleteFileW(file + ":Zone.Identifier") ? file : null;
        }
        catch { return null; /* best effort – never stop the program because of this */ }
    }

    public static bool HasMark(string file)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try { return File.Exists(file + ":Zone.Identifier"); } catch { return false; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DeleteFileW(string lpFileName);
}
