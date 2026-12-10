using System.Text.Json;
using System.Text.Json.Serialization;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Settings;

public enum ThemeKind { Light, Dark, System }

/// <summary>
/// User settings, stored as JSON in the user data folder (portable: next to the program).
/// Nothing is ever sent anywhere.
/// </summary>
public sealed class AppSettings
{
    public AppLanguage Language { get; set; } = AppLanguage.German;
    public ThemeKind Theme { get; set; } = ThemeKind.Light;
    public double EditorFontSize { get; set; } = 14;
    public string EditorFontFamily { get; set; } = "Consolas";
    public bool ShowLineNumbers { get; set; } = true;
    public bool WordWrap { get; set; }
    public bool HighlightCurrentLine { get; set; } = true;
    public int IndentSize { get; set; } = 4;

    /// <summary>School Mode (default on): beginner hints for aliases, positional parameters, …</summary>
    public bool SchoolMode { get; set; } = true;
    public TargetVersions TargetVersions { get; set; } = TargetVersions.Both;
    public bool AnalyzeWhileTyping { get; set; } = true;
    public int AnalyzeDelayMs { get; set; } = 600;
    public List<string> DisabledRules { get; set; } = new();

    /// <summary>Preferred engine (Windows PowerShell 5.1 by default).</summary>
    public EngineKind PreferredEngine { get; set; } = EngineKind.WindowsPowerShell;
    public bool JustMyCode { get; set; } = true;
    public bool ShowVerboseStream { get; set; }
    public bool ShowDebugStream { get; set; }
    public bool ShowInformationStream { get; set; } = true;
    /// <summary>Ask before running a script for real (default on).</summary>
    public bool ConfirmRealExecution { get; set; } = true;
    /// <summary>After the first allowed start, remove the "downloaded" mark from the running program
    /// file so Windows SmartScreen does not ask again at every start (default on).</summary>
    public bool RememberStartApproval { get; set; } = true;
    public string? LastWorkingDirectory { get; set; }
    public List<string> RecentFiles { get; set; } = new();
    public string? ExplainLevel { get; set; } = "Beginner";

    // IDE
    /// <summary>"Standard" (Visual Studio / ISE / VS Code keys) or "IntelliJ" (IntelliJ IDEA keys).</summary>
    public string Keymap { get; set; } = "Standard";
    public string? ProjectFolder { get; set; }
    public bool ShowLeftPanel { get; set; } = true;
    public double LeftPanelWidth { get; set; } = 250;
    public bool ShowBreadcrumbs { get; set; } = true;
    public bool AutoClosePairs { get; set; } = true;
    /// <summary>Show suggestions automatically while typing (commands after "| ", parameters, values, properties).</summary>
    public bool AutoSuggest { get; set; } = true;
    /// <summary>Middle mouse button starts auto-scroll (as in web browsers).</summary>
    public bool MiddleClickAutoScroll { get; set; } = true;
    /// <summary>While paused, show variable values at the end of the code lines.</summary>
    public bool InlineDebugValues { get; set; } = true;
    /// <summary>Record line coverage during runs (green = ran, red = never ran). Slows down long loops.</summary>
    public bool RecordCoverage { get; set; }
    /// <summary>Ids of exercises solved with "Check solution".</summary>
    public List<string> SolvedExercises { get; set; } = new();
    /// <summary>Knowledge base topics marked as read in the learning path.</summary>
    public List<string> ReadTopics { get; set; } = new();
    /// <summary>Keep a copy of every saved version in the user data folder (local history).</summary>
    public bool LocalHistory { get; set; } = true;
    /// <summary>Back up unsaved editor texts every 30 seconds (only into the user data folder) and offer them after a crash.</summary>
    public bool AutoSave { get; set; } = true;
    /// <summary>Last folder created with "Testdaten-Ordner".</summary>
    public string? LastTestDataFolder { get; set; }
    /// <summary>Count findings per rule for "your most frequent mistakes" (only on this computer).</summary>
    public bool MistakeStatistics { get; set; } = true;
    public bool PresentationMode { get; set; }
    public bool HighlightOccurrences { get; set; } = true;
    public List<string> RecentFolders { get; set; } = new();

    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 900;
    public bool WindowMaximized { get; set; }

    [JsonIgnore] public string? FilePath { get; private set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(DataPaths.UserDataDirectory, "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        AppSettings s;
        try
        {
            s = File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new AppSettings() : new AppSettings();
        }
        catch
        {
            // corrupt settings must never prevent the program from starting
            s = new AppSettings();
            try { File.Copy(path, path + ".defekt", true); } catch { }
        }
        s.FilePath = path;
        s.EditorFontSize = Math.Clamp(s.EditorFontSize, 8, 40);
        s.IndentSize = Math.Clamp(s.IndentSize, 1, 8);
        s.AnalyzeDelayMs = Math.Clamp(s.AnalyzeDelayMs, 150, 5000);
        return s;
    }

    public void Save(string? path = null)
    {
        path ??= FilePath ?? DefaultPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, path, true);
            FilePath = path;
        }
        catch { /* read-only medium: settings are simply not persisted */ }
    }

    public void AddRecent(string file)
    {
        RecentFiles.RemoveAll(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, file);
        if (RecentFiles.Count > 12) RecentFiles.RemoveRange(12, RecentFiles.Count - 12);
    }

    public AnalysisOptions ToAnalysisOptions() => new()
    {
        SchoolMode = SchoolMode,
        Targets = TargetVersions,
        DisabledRules = new HashSet<string>(DisabledRules, StringComparer.OrdinalIgnoreCase),
    };
}
