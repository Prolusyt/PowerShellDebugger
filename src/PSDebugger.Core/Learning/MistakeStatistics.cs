using System.Globalization;
using System.Text.Json;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Learning;

/// <summary>
/// Which mistakes the analysis finds most often in the user's own scripts – kept only on this PC
/// (mistake-stats.json in the user data folder), never sent anywhere. A rule counts at most once per
/// script and day, so typing or analyzing again does not inflate the numbers.
/// </summary>
public sealed class MistakeStatistics
{
    public Dictionary<string, int> Counts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> LastSeen { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The day the <see cref="SeenToday"/> list belongs to (yyyy-MM-dd).</summary>
    public string Day { get; set; } = "";
    /// <summary>"script|rule" pairs already counted on <see cref="Day"/>.</summary>
    public List<string> SeenToday { get; set; } = new();
    public string? Since { get; set; }

    public int Total => Counts.Values.Sum();

    public static string DefaultFile => Path.Combine(DataPaths.UserDataDirectory, "mistake-stats.json");

    /// <summary>
    /// Counts the errors and warnings of one analysis. <paramref name="scriptKey"/> identifies the script
    /// (path, or a name for unsaved documents). Returns how many new counts were added.
    /// </summary>
    public int Record(string scriptKey, IEnumerable<Diagnostic> diagnostics, DateTime? now = null)
    {
        var t = now ?? DateTime.Now;
        var day = t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (Day != day) { Day = day; SeenToday.Clear(); }
        Since ??= day;
        var seen = new HashSet<string>(SeenToday, StringComparer.OrdinalIgnoreCase);
        var key = (scriptKey ?? "").ToLowerInvariant();
        int added = 0;
        foreach (var rule in diagnostics.Where(d => d.Severity is Severity.Error or Severity.Warning && !string.IsNullOrEmpty(d.RuleId))
                                        .Select(d => d.RuleId).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!seen.Add(key + "|" + rule)) continue;
            SeenToday.Add(key + "|" + rule);
            Counts[rule] = Counts.TryGetValue(rule, out var c) ? c + 1 : 1;
            LastSeen[rule] = day;
            added++;
        }
        return added;
    }

    /// <summary>The most frequent rules, most frequent first.</summary>
    public List<KeyValuePair<string, int>> Top(int max = 10) =>
        Counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Take(max).ToList();

    /// <summary>Bundled exercises that train exactly this mistake.</summary>
    public static List<ExampleFileEntry> ExercisesFor(string ruleId, ExampleCatalog catalog) =>
        catalog.Files.Where(f => ExerciseChecker.IsExercise(f) && f.ExpectedDiagnostics.Contains(ruleId, StringComparer.OrdinalIgnoreCase)).ToList();

    public void Reset() { Counts.Clear(); LastSeen.Clear(); SeenToday.Clear(); Day = ""; Since = null; }

    public static MistakeStatistics Load(string? file = null)
    {
        try
        {
            file ??= DefaultFile;
            if (File.Exists(file))
            {
                var s = JsonSerializer.Deserialize<MistakeStatistics>(File.ReadAllText(file)) ?? new MistakeStatistics();
                // keep case-insensitive lookups after loading
                s.Counts = new Dictionary<string, int>(s.Counts, StringComparer.OrdinalIgnoreCase);
                s.LastSeen = new Dictionary<string, string>(s.LastSeen, StringComparer.OrdinalIgnoreCase);
                return s;
            }
        }
        catch { /* a broken file only resets the statistics */ }
        return new MistakeStatistics();
    }

    public void Save(string? file = null)
    {
        file ??= DefaultFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
