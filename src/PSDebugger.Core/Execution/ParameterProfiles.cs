using System.Text.Json;

namespace PSDebugger.Core.Execution;

/// <summary>
/// Named sets of parameter values per script ("Test", "Klassenraum", …), so a script can be started
/// with different inputs without typing them again. Kept only on this PC (param-profiles.json in the
/// user data folder) and stored as plain text – the dialog does not save secret parameters.
/// </summary>
public sealed class ParameterProfiles
{
    public const int MaxNameLength = 60;

    /// <summary>script key (normalized full path) → profile name → parameter name → value.</summary>
    public Dictionary<string, Dictionary<string, Dictionary<string, string>>> Scripts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string DefaultFile => Path.Combine(DataPaths.UserDataDirectory, "param-profiles.json");

    public static string KeyOf(string scriptPath)
    {
        try { scriptPath = Path.GetFullPath(scriptPath); } catch { }
        return scriptPath.Replace('/', '\\').ToLowerInvariant();
    }

    public static bool IsValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= MaxNameLength && !name.Any(char.IsControl);

    /// <summary>Parameters whose values must not be written to a plain text file.</summary>
    public static bool IsSecret(string typeName, string parameterName)
    {
        var t = (typeName ?? "").ToLowerInvariant();
        var n = (parameterName ?? "").ToLowerInvariant();
        return t.Contains("securestring") || t.Contains("pscredential") || t.Contains("credential")
            || n.Contains("password") || n.Contains("passwort") || n.Contains("kennwort") || n.Contains("secret") || n.Contains("token");
    }

    public List<string> Names(string scriptPath) =>
        Scripts.TryGetValue(KeyOf(scriptPath), out var p) ? p.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase).ToList() : new List<string>();

    public IReadOnlyDictionary<string, string>? Get(string scriptPath, string name) =>
        Scripts.TryGetValue(KeyOf(scriptPath), out var p) && p.TryGetValue(name.Trim(), out var v) ? v : null;

    public void Set(string scriptPath, string name, IReadOnlyDictionary<string, string> values)
    {
        if (!IsValidName(name)) throw new ArgumentException("invalid profile name", nameof(name));
        var key = KeyOf(scriptPath);
        if (!Scripts.TryGetValue(key, out var p)) Scripts[key] = p = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        p[name.Trim()] = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
    }

    public bool Delete(string scriptPath, string name)
    {
        var key = KeyOf(scriptPath);
        if (!Scripts.TryGetValue(key, out var p) || !p.Remove(name.Trim())) return false;
        if (p.Count == 0) Scripts.Remove(key);
        return true;
    }

    public static ParameterProfiles Load(string? file = null)
    {
        try
        {
            file ??= DefaultFile;
            if (File.Exists(file))
            {
                var raw = JsonSerializer.Deserialize<ParameterProfiles>(File.ReadAllText(file)) ?? new ParameterProfiles();
                var fixedUp = new ParameterProfiles();
                foreach (var (script, profiles) in raw.Scripts)
                {
                    var p = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (name, values) in profiles) p[name] = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
                    fixedUp.Scripts[script] = p;
                }
                return fixedUp;
            }
        }
        catch { /* a broken file only loses the profiles */ }
        return new ParameterProfiles();
    }

    public void Save(string? file = null)
    {
        file ??= DefaultFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
