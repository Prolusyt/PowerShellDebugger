namespace PSDebugger.Core;

/// <summary>
/// Locates the application's data folders. In the portable distribution they sit next to the
/// executables (KnowledgeBase/, Data/, Examples/, Documentation/, Worker/). In a source checkout
/// they are found by walking up to the repository's data/ folder. PSDEBUGGER_HOME overrides.
/// </summary>
public static class DataPaths
{
    private static string? _home;

    public static string Home
    {
        get
        {
            if (_home != null) return _home;
            var env = Environment.GetEnvironmentVariable("PSDEBUGGER_HOME");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(env)) return _home = env;
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            for (var d = dir; d != null; d = d.Parent)
            {
                if (Directory.Exists(Path.Combine(d.FullName, "KnowledgeBase")) && Directory.Exists(Path.Combine(d.FullName, "Data")))
                    return _home = d.FullName; // distribution layout
                if (Directory.Exists(Path.Combine(d.FullName, "data", "KnowledgeBase")) && Directory.Exists(Path.Combine(d.FullName, "src")))
                    return _home = d.FullName; // repository layout
            }
            return _home = AppContext.BaseDirectory;
        }
        set => _home = value;
    }

    private static bool IsRepoLayout => Directory.Exists(Path.Combine(Home, "data", "KnowledgeBase"));

    public static string KnowledgeBaseDirectory => IsRepoLayout ? Path.Combine(Home, "data", "KnowledgeBase") : Path.Combine(Home, "KnowledgeBase");
    private static string DataRoot => IsRepoLayout ? Path.Combine(Home, "data") : Path.Combine(Home, "Data");
    public static string RulesDirectory => Path.Combine(DataRoot, "Rules");
    public static string LocalizationDirectory => Path.Combine(DataRoot, "Localization");
    public static string MetadataDirectory => Path.Combine(DataRoot, "Metadata");
    public static string LearningDirectory => Path.Combine(DataRoot, "Learning");
    public static string ExamplesDirectory => Path.Combine(Home, "Examples");
    public static string DocumentationDirectory => IsRepoLayout ? Path.Combine(Home, "docs") : Path.Combine(Home, "Documentation");
    /// <summary>Bundled PowerShell modules (PSScriptAnalyzer, Pester): loaded only from here, never installed.</summary>
    public static string ModulesDirectory => IsRepoLayout ? Path.Combine(Home, "data", "Modules") : Path.Combine(Home, "Modules");
    public static string PesterModule => Path.Combine(ModulesDirectory, "Pester");
    public static string ScriptAnalyzerModule => Path.Combine(ModulesDirectory, "PSScriptAnalyzer", "PSScriptAnalyzer.psd1");
    /// <summary>Offline copy of the Microsoft PowerShell documentation (build/msdocs-pack.ps1).</summary>
    public static string MicrosoftDocsPack => Path.Combine(DataRoot, "MicrosoftDocs", "powershell-docs.zip");

    /// <summary>Folder with PSDebugger.Worker.dll.</summary>
    public static string WorkerAssemblyPath
    {
        get
        {
            var candidates = new[]
            {
                Path.Combine(Home, "Worker", "PSDebugger.Worker.dll"),
                Path.Combine(AppContext.BaseDirectory, "Worker", "PSDebugger.Worker.dll"),
                Path.Combine(AppContext.BaseDirectory, "PSDebugger.Worker.dll"),
                Path.Combine(Home, "src", "PSDebugger.Worker", "bin", "Release", "netstandard2.0", "PSDebugger.Worker.dll"),
                Path.Combine(Home, "src", "PSDebugger.Worker", "bin", "Debug", "netstandard2.0", "PSDebugger.Worker.dll"),
            };
            foreach (var c in candidates.Take(3)) if (File.Exists(c)) return c;
            // source checkout: the most recently built configuration
            var built = candidates.Skip(3).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
            return built ?? candidates[0];
        }
    }

    /// <summary>
    /// Folder of the .exe the user started. For the single-file build this differs from
    /// <see cref="AppContext.BaseDirectory"/>, which is then the extraction folder in %TEMP%.
    /// </summary>
    public static string ProgramDirectory
    {
        get
        {
            var exe = Environment.ProcessPath;
            var dir = string.IsNullOrEmpty(exe) ? null : Path.GetDirectoryName(exe);
            // "dotnet PowerShellDebugger.dll" / test hosts: the process is dotnet, not the program
            if (dir == null || Path.GetFileNameWithoutExtension(exe!).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
                || Path.GetFileNameWithoutExtension(exe!).StartsWith("testhost", StringComparison.OrdinalIgnoreCase))
                return AppContext.BaseDirectory;
            return dir;
        }
    }

    /// <summary>
    /// Writable folder for settings, caches and temporary run files. Portable mode (a folder named
    /// "UserData" or a file "portable.txt" next to the program) keeps everything on the USB drive.
    /// </summary>
    public static string UserDataDirectory
    {
        get
        {
            foreach (var root in new[] { ProgramDirectory, Home }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string portable = Path.Combine(root, "UserData");
                if (Directory.Exists(portable) || File.Exists(Path.Combine(root, "portable.txt")))
                {
                    try { Directory.CreateDirectory(portable); return portable; } catch { /* read-only medium */ }
                }
            }
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(local)) local = Path.GetTempPath();
            var dir = Path.Combine(local, "PowerShellDebugger");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string TempDirectory
    {
        get
        {
            var dir = Path.Combine(Path.GetTempPath(), "PowerShellDebugger");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
