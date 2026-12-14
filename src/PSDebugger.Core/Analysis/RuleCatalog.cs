using System.Text.Json;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Analysis;

/// <summary>Texts and classification of a rule (data/Rules/rules.json).</summary>
public sealed class RuleDefinition
{
    public string Id { get; set; } = "";
    public DiagnosticCategory Category { get; set; }
    public Severity Severity { get; set; }
    /// <summary>Kind of mistake; null = derived from the rule id and category (<see cref="RuleCatalog.DefaultKind"/>).</summary>
    public DiagnosticKind? Kind { get; set; }
    public LocText Title { get; set; } = LocText.Empty;
    public LocText Why { get; set; } = LocText.Empty;
    public LocText HowToFix { get; set; } = LocText.Empty;
    public LocText FixExplanation { get; set; } = LocText.Empty;
    /// <summary>What the affected code is attempting to do (template with {placeholders}).</summary>
    public LocText Intent { get; set; } = LocText.Empty;
    public string? KbTopic { get; set; }
    /// <summary>Text variants selected by the finding argument "variant"; empty texts fall back to the rule's texts.</summary>
    public Dictionary<string, RuleVariant> Variants { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class RuleVariant
{
    public Severity? Severity { get; set; }
    public DiagnosticCategory? Category { get; set; }
    public DiagnosticKind? Kind { get; set; }
    public LocText Title { get; set; } = LocText.Empty;
    public LocText Why { get; set; } = LocText.Empty;
    public LocText HowToFix { get; set; } = LocText.Empty;
    public LocText FixExplanation { get; set; } = LocText.Empty;
    public LocText Intent { get; set; } = LocText.Empty;
}

/// <summary>Loads rule definitions (versioned JSON). Rule logic lives in code, texts in data.</summary>
public sealed class RuleCatalog
{
    private static RuleCatalog? _default;
    private static readonly object Sync = new();
    public Dictionary<string, RuleDefinition> Rules { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RuntimeErrorDefinition> RuntimeErrors { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RuntimeErrorDefinition> RuntimeErrorList { get; } = new();

    public static RuleCatalog Default
    {
        get
        {
            if (_default != null) return _default;
            lock (Sync) return _default ??= Load(DataPaths.RulesDirectory);
        }
    }

    public static RuleCatalog Load(string dir)
    {
        var cat = new RuleCatalog();
        var opts = new JsonSerializerOptions(Knowledge.KnowledgeBase.JsonOptions);
        opts.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        var rulesFile = Path.Combine(dir, "rules.json");
        if (File.Exists(rulesFile))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(rulesFile), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var p in doc.RootElement.GetProperty("rules").EnumerateObject())
            {
                var def = p.Value.Deserialize<RuleDefinition>(opts) ?? new RuleDefinition();
                def.Id = p.Name;
                cat.Rules[p.Name] = def;
            }
        }
        var rtFile = Path.Combine(dir, "runtime-errors.json");
        if (File.Exists(rtFile))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(rtFile), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var el in doc.RootElement.GetProperty("errors").EnumerateArray())
            {
                var def = el.Deserialize<RuntimeErrorDefinition>(opts);
                if (def == null) continue;
                cat.RuntimeErrorList.Add(def);
                cat.RuntimeErrors[def.Id] = def;
            }
        }
        return cat;
    }

    /// <summary>Kind of mistake for rules that do not name one in rules.json.</summary>
    public static DiagnosticKind DefaultKind(string ruleId, DiagnosticCategory category)
    {
        switch (category)
        {
            case DiagnosticCategory.Security: return DiagnosticKind.Security;
            case DiagnosticCategory.Compatibility: return DiagnosticKind.Compatibility;
            case DiagnosticCategory.Style: return DiagnosticKind.Style;
        }
        if (ruleId is "PSD1001" or "PSD1002" or "PSD1003" or "PSD1004" or "PSD1005") return DiagnosticKind.Parser;
        if (ruleId.StartsWith("PSD1", StringComparison.Ordinal)) return DiagnosticKind.Syntax;
        if (ruleId.StartsWith("PSD5", StringComparison.Ordinal)) return DiagnosticKind.ObjectPipeline;
        if (ruleId.StartsWith("PSD6", StringComparison.Ordinal) && category == DiagnosticCategory.RuntimeError) return DiagnosticKind.Type;
        if (category == DiagnosticCategory.RuntimeError) return DiagnosticKind.Runtime;
        if (ruleId.StartsWith("PSD8", StringComparison.Ordinal)) return DiagnosticKind.Security;
        if (ruleId.StartsWith("PSD9", StringComparison.Ordinal)) return DiagnosticKind.Compatibility;
        return DiagnosticKind.Logic;
    }

    public RuleDefinition Get(string id) =>
        Rules.TryGetValue(id, out var r) ? r : new RuleDefinition { Id = id, Category = DiagnosticCategory.PotentialProblem, Severity = Severity.Warning, Title = new LocText(id, id) };
}

/// <summary>Beginner explanation for a runtime error, matched by FullyQualifiedErrorId / exception type / message.</summary>
public sealed class RuntimeErrorDefinition
{
    public string Id { get; set; } = "";
    /// <summary>Regular expressions; any match on FullyQualifiedErrorId selects this definition.</summary>
    public List<string> ErrorIds { get; set; } = new();
    public List<string> ExceptionTypes { get; set; } = new();
    public List<string> MessagePatterns { get; set; } = new();
    public LocText Title { get; set; } = LocText.Empty;
    public LocText Why { get; set; } = LocText.Empty;
    public LocText HowToFix { get; set; } = LocText.Empty;
    public LocText Example { get; set; } = LocText.Empty;
    public string? KbTopic { get; set; }
    public bool NeverAutoFix { get; set; }
}
