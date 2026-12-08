using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PSDebugger.Core.Localization;

public enum AppLanguage { German, English }

/// <summary>A localized text as stored in the data files: {"de": "...", "en": "..."}.</summary>
[JsonConverter(typeof(LocTextConverter))]
public sealed class LocText
{
    public string De { get; init; } = "";
    public string En { get; init; } = "";

    public LocText() { }
    public LocText(string de, string en) { De = de; En = en; }

    public string Get(AppLanguage lang) =>
        lang == AppLanguage.English ? (string.IsNullOrEmpty(En) ? De : En) : (string.IsNullOrEmpty(De) ? En : De);

    public override string ToString() => Get(Loc.Language);

    public static LocText Empty { get; } = new();
}

public sealed class LocTextConverter : JsonConverter<LocText>
{
    public override LocText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var s = reader.GetString() ?? "";
            return new LocText(s, s);
        }
        if (reader.TokenType == JsonTokenType.Null) return LocText.Empty;
        using var doc = JsonDocument.ParseValue(ref reader);
        string de = doc.RootElement.TryGetProperty("de", out var d) ? d.GetString() ?? "" : "";
        string en = doc.RootElement.TryGetProperty("en", out var e) ? e.GetString() ?? "" : "";
        return new LocText(de, en);
    }

    public override void Write(Utf8JsonWriter writer, LocText value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("de", value.De);
        writer.WriteString("en", value.En);
        writer.WriteEndObject();
    }
}

/// <summary>
/// Interface strings (data/Localization/de.json and en.json) and the current language.
/// German is the default.
/// </summary>
public static class Loc
{
    private static Dictionary<string, string> _de = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _en = new(StringComparer.Ordinal);
    private static bool _loaded;
    private static readonly object Sync = new();

    public static AppLanguage Language { get; set; } = AppLanguage.German;

    public static event EventHandler? LanguageChanged;

    public static void SetLanguage(AppLanguage language)
    {
        Language = language;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    public static CultureInfo Culture => Language == AppLanguage.English ? CultureInfo.GetCultureInfo("en-US") : CultureInfo.GetCultureInfo("de-DE");

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (Sync)
        {
            if (_loaded) return;
            _de = LoadFile("de.json");
            _en = LoadFile("en.json");
            // *.loc.json: {"key": {"de": "...", "en": "..."}} – one file per area (gui.loc.json, tools.loc.json, …)
            if (Directory.Exists(DataPaths.LocalizationDirectory))
                foreach (var file in Directory.GetFiles(DataPaths.LocalizationDirectory, "*.loc.json").OrderBy(f => f, StringComparer.Ordinal))
                    LoadPairs(file);
            _loaded = true;
        }
    }

    private static void LoadPairs(string path)
    {
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, LocText>>(File.ReadAllText(path));
            if (dict == null) return;
            foreach (var kv in dict)
            {
                if (!string.IsNullOrEmpty(kv.Value.De)) _de[kv.Key] = kv.Value.De;
                if (!string.IsNullOrEmpty(kv.Value.En)) _en[kv.Key] = kv.Value.En;
            }
        }
        catch { /* a broken language file must never stop the program; keys are shown instead */ }
    }

    /// <summary>true if a text exists for the key (in any language).</summary>
    public static bool Has(string key) { EnsureLoaded(); return _de.ContainsKey(key) || _en.ContainsKey(key); }

    /// <summary>All keys (for completeness tests).</summary>
    public static IReadOnlyCollection<string> Keys(AppLanguage lang) { EnsureLoaded(); return (lang == AppLanguage.English ? _en : _de).Keys; }

    private static Dictionary<string, string> LoadFile(string name)
    {
        var path = Path.Combine(DataPaths.LocalizationDirectory, name);
        if (!File.Exists(path)) return new(StringComparer.Ordinal);
        try
        {
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            return dict != null ? new Dictionary<string, string>(dict, StringComparer.Ordinal) : new(StringComparer.Ordinal);
        }
        catch
        {
            return new(StringComparer.Ordinal);
        }
    }

    /// <summary>Returns the interface text for <paramref name="key"/>; placeholders {0}, {1} … are formatted.</summary>
    public static string T(string key, params object?[] args)
    {
        EnsureLoaded();
        var primary = Language == AppLanguage.English ? _en : _de;
        var fallback = Language == AppLanguage.English ? _de : _en;
        if (!primary.TryGetValue(key, out var text) && !fallback.TryGetValue(key, out text)) text = key;
        if (args.Length == 0) return text;
        try { return string.Format(Culture, text, args); } catch (FormatException) { return text; }
    }

    /// <summary>Picks the German or English variant directly (for short texts defined in code).</summary>
    public static string Pick(string de, string en) => Language == AppLanguage.English ? en : de;

    /// <summary>Replaces {name} placeholders with argument values.</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string>? args)
    {
        if (args == null || args.Count == 0 || string.IsNullOrEmpty(template)) return template;
        var sb = new System.Text.StringBuilder(template);
        foreach (var kv in args) sb.Replace("{" + kv.Key + "}", kv.Value);
        return sb.ToString();
    }
}
