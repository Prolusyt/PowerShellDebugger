using System.Text.Json;
using System.Text.Json.Serialization;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Knowledge;

public sealed class KbExample
{
    public string Code { get; set; } = "";
    public LocText Explanation { get; set; } = LocText.Empty;
}

public sealed class KbParameter
{
    public string Name { get; set; } = "";
    public LocText Description { get; set; } = LocText.Empty;
}

public sealed class KbMistake
{
    public string Wrong { get; set; } = "";
    public string Right { get; set; } = "";
    public LocText Explanation { get; set; } = LocText.Empty;
}

public sealed class KbExercise
{
    public LocText Task { get; set; } = LocText.Empty;
    public List<KbExample> Solutions { get; set; } = new();
}

public sealed class KbTopic
{
    public string Id { get; set; } = "";
    public LocText Title { get; set; } = LocText.Empty;
    public List<string> Keywords { get; set; } = new();
    public LocText Definition { get; set; } = LocText.Empty;
    public string Syntax { get; set; } = "";
    public KbExample? Example { get; set; }
    public List<KbExample> MoreExamples { get; set; } = new();
    public List<KbParameter> Parameters { get; set; } = new();
    public List<KbMistake> CommonMistakes { get; set; } = new();
    public LocText ExpectedBehavior { get; set; } = LocText.Empty;
    public LocText? SchoolNote { get; set; }
    public List<KbExercise> Exercises { get; set; } = new();
    public List<string> Related { get; set; } = new();

    [JsonIgnore] public KbSection? Section { get; set; }
}

public sealed class KbSection
{
    public int SchemaVersion { get; set; }
    public string Id { get; set; } = "";
    public int Order { get; set; }
    public LocText Title { get; set; } = LocText.Empty;
    public List<KbTopic> Topics { get; set; } = new();
}

public sealed class CommandHelp
{
    public string Name { get; set; } = "";
    public List<string> Aliases { get; set; } = new();
    public string Module { get; set; } = "";
    public LocText Summary { get; set; } = LocText.Empty;
    public LocText Output { get; set; } = LocText.Empty;
    public List<string> OutputTypes { get; set; } = new();
    public Dictionary<string, LocText> Parameters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string SideEffects { get; set; } = "none";
    public string RequiresAdmin { get; set; } = "no";
    public bool SupportsWhatIf { get; set; }
    public string Availability { get; set; } = "both";
    public bool WindowsOnly { get; set; }
    public string? KbTopic { get; set; }
}

public sealed class TypeMember
{
    public string Name { get; set; } = "";
    public string? Type { get; set; }
    public string? Signature { get; set; }
    public LocText Description { get; set; } = LocText.Empty;
}

public sealed class TypeHelp
{
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public LocText Description { get; set; } = LocText.Empty;
    public List<TypeMember> Properties { get; set; } = new();
    public List<TypeMember> Methods { get; set; } = new();
}

public sealed record KbSearchHit(KbTopic Topic, int Score);

/// <summary>Offline knowledge base: reference topics, command explanations and type descriptions.</summary>
public sealed class KnowledgeBase
{
    private static KnowledgeBase? _default;
    private static readonly object Sync = new();

    public List<KbSection> Sections { get; } = new();
    public Dictionary<string, KbTopic> Topics { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, CommandHelp> Commands { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, CommandHelp> CommandsByAlias { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, TypeHelp> Types { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LoadErrors { get; } = new();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static KnowledgeBase Default
    {
        get
        {
            if (_default != null) return _default;
            lock (Sync) return _default ??= Load(DataPaths.KnowledgeBaseDirectory);
        }
    }

    public static KnowledgeBase Load(string directory)
    {
        var kb = new KnowledgeBase();
        var sectionsDir = Path.Combine(directory, "sections");
        if (Directory.Exists(sectionsDir))
        {
            foreach (var file in Directory.GetFiles(sectionsDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                try
                {
                    var s = JsonSerializer.Deserialize<KbSection>(File.ReadAllText(file), JsonOptions);
                    if (s == null) continue;
                    kb.Sections.Add(s);
                    foreach (var t in s.Topics)
                    {
                        t.Section = s;
                        kb.Topics[t.Id] = t;
                    }
                }
                catch (Exception ex) { kb.LoadErrors.Add(Path.GetFileName(file) + ": " + ex.Message); }
            }
            kb.Sections.Sort((a, b) => a.Order.CompareTo(b.Order));
        }
        var cmdFile = Path.Combine(directory, "commands.json");
        if (File.Exists(cmdFile))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(cmdFile));
                foreach (var el in doc.RootElement.GetProperty("commands").EnumerateArray())
                {
                    var c = el.Deserialize<CommandHelp>(JsonOptions);
                    if (c == null) continue;
                    c.Parameters = new Dictionary<string, LocText>(c.Parameters, StringComparer.OrdinalIgnoreCase);
                    kb.Commands[c.Name] = c;
                    foreach (var a in c.Aliases) kb.CommandsByAlias.TryAdd(a, c);
                }
            }
            catch (Exception ex) { kb.LoadErrors.Add("commands.json: " + ex.Message); }
        }
        var typeFile = Path.Combine(directory, "types.json");
        if (File.Exists(typeFile))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(typeFile));
                foreach (var el in doc.RootElement.GetProperty("types").EnumerateArray())
                {
                    var t = el.Deserialize<TypeHelp>(JsonOptions);
                    if (t == null) continue;
                    kb.Types[t.Name] = t;
                    if (!string.IsNullOrEmpty(t.ShortName)) kb.Types.TryAdd(t.ShortName, t);
                }
            }
            catch (Exception ex) { kb.LoadErrors.Add("types.json: " + ex.Message); }
        }
        return kb;
    }

    public CommandHelp? GetCommand(string? nameOrAlias)
    {
        if (string.IsNullOrEmpty(nameOrAlias)) return null;
        if (Commands.TryGetValue(nameOrAlias, out var c)) return c;
        return CommandsByAlias.TryGetValue(nameOrAlias, out c) ? c : null;
    }

    public TypeHelp? GetType(string? typeName) =>
        typeName != null && Types.TryGetValue(typeName, out var t) ? t : null;

    public KbTopic? GetTopic(string? id) => id != null && Topics.TryGetValue(id, out var t) ? t : null;

    /// <summary>Full-text search over titles, keywords, definitions, syntax and examples (both languages).</summary>
    public List<KbSearchHit> Search(string query, int max = 50)
    {
        var hits = new List<KbSearchHit>();
        var terms = (query ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0) return Topics.Values.Select(t => new KbSearchHit(t, 0)).Take(max).ToList();
        foreach (var t in Topics.Values)
        {
            int score = 0;
            bool all = true;
            foreach (var raw in terms)
            {
                var term = raw.Trim();
                int s = 0;
                if (t.Title.De.Equals(term, StringComparison.OrdinalIgnoreCase) || t.Title.En.Equals(term, StringComparison.OrdinalIgnoreCase)) s += 100;
                if (t.Keywords.Any(k => k.Equals(term, StringComparison.OrdinalIgnoreCase))) s += 60;
                if (Contains(t.Title.De, term) || Contains(t.Title.En, term)) s += 40;
                if (t.Keywords.Any(k => Contains(k, term))) s += 25;
                if (Contains(t.Syntax, term)) s += 10;
                if (Contains(t.Definition.De, term) || Contains(t.Definition.En, term)) s += 8;
                if (t.Example != null && Contains(t.Example.Code, term)) s += 5;
                if (t.MoreExamples.Any(e => Contains(e.Code, term))) s += 3;
                if (t.CommonMistakes.Any(m => Contains(m.Wrong, term) || Contains(m.Explanation.De, term))) s += 2;
                if (s == 0) all = false;
                score += s;
            }
            if (all && score > 0) hits.Add(new KbSearchHit(t, score));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Topic.Section?.Order ?? 99).Take(max).ToList();
    }

    private static bool Contains(string? text, string term) => text != null && text.Contains(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>Plain-text rendering of a topic (used by the CLI and exports).</summary>
    public string RenderTopic(KbTopic t, AppLanguage lang)
    {
        var sb = new System.Text.StringBuilder();
        bool de = lang == AppLanguage.German;
        sb.AppendLine(t.Title.Get(lang));
        sb.AppendLine(new string('=', Math.Max(4, t.Title.Get(lang).Length)));
        sb.AppendLine();
        sb.AppendLine((de ? "Definition: " : "Definition: ") + t.Definition.Get(lang));
        if (!string.IsNullOrWhiteSpace(t.Syntax))
        {
            sb.AppendLine();
            sb.AppendLine(de ? "Syntax:" : "Syntax:");
            foreach (var l in t.Syntax.Split('\n')) sb.AppendLine("    " + l);
        }
        if (t.Example != null)
        {
            sb.AppendLine();
            sb.AppendLine(de ? "Beispiel:" : "Example:");
            foreach (var l in t.Example.Code.Split('\n')) sb.AppendLine("    " + l);
            sb.AppendLine("  → " + t.Example.Explanation.Get(lang));
        }
        foreach (var e in t.MoreExamples)
        {
            sb.AppendLine();
            foreach (var l in e.Code.Split('\n')) sb.AppendLine("    " + l);
            sb.AppendLine("  → " + e.Explanation.Get(lang));
        }
        if (t.Parameters.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(de ? "Parameter:" : "Parameters:");
            foreach (var p in t.Parameters) sb.AppendLine($"  {p.Name,-22} {p.Description.Get(lang)}");
        }
        if (t.CommonMistakes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(de ? "Häufige Fehler:" : "Common mistakes:");
            foreach (var m in t.CommonMistakes)
            {
                if (!string.IsNullOrWhiteSpace(m.Wrong)) sb.AppendLine((de ? "  Falsch:  " : "  Wrong:   ") + m.Wrong);
                if (!string.IsNullOrWhiteSpace(m.Right)) sb.AppendLine((de ? "  Richtig: " : "  Right:   ") + m.Right);
                sb.AppendLine("  " + m.Explanation.Get(lang));
                sb.AppendLine();
            }
        }
        if (!string.IsNullOrWhiteSpace(t.ExpectedBehavior.Get(lang)))
        {
            sb.AppendLine(de ? "Erwartetes Verhalten:" : "Expected behavior:");
            sb.AppendLine("  " + t.ExpectedBehavior.Get(lang));
        }
        if (t.SchoolNote != null && !string.IsNullOrWhiteSpace(t.SchoolNote.Get(lang)))
        {
            sb.AppendLine();
            sb.AppendLine((de ? "Schulmodus-Hinweis: " : "School Mode note: ") + t.SchoolNote.Get(lang));
        }
        foreach (var ex in t.Exercises)
        {
            sb.AppendLine();
            sb.AppendLine((de ? "Übung: " : "Exercise: ") + ex.Task.Get(lang));
            foreach (var s in ex.Solutions)
            {
                sb.AppendLine("    " + s.Code);
                sb.AppendLine("  → " + s.Explanation.Get(lang));
            }
        }
        if (t.Related.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine((de ? "Siehe auch: " : "See also: ") + string.Join(", ", t.Related.Select(r => GetTopic(r)?.Title.Get(lang) ?? r)));
        }
        return sb.ToString();
    }
}
