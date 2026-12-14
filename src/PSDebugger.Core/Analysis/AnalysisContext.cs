using System.Management.Automation.Language;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using PSDebugger.Core.Parsing;

namespace PSDebugger.Core.Analysis;

[Flags]
public enum TargetVersions { PS51 = 1, PS7 = 2, Both = PS51 | PS7 }

public sealed class AnalysisOptions
{
    /// <summary>School Mode: beginner-oriented style hints (aliases, positional parameters).</summary>
    public bool SchoolMode { get; set; } = true;
    /// <summary>Which PowerShell versions the script must run on. 5.1 is the primary (coursework) target.</summary>
    public TargetVersions Targets { get; set; } = TargetVersions.Both;
    /// <summary>Check whether literal paths exist on this computer.</summary>
    public bool CheckFileSystem { get; set; } = true;
    /// <summary>Command names known to exist on this computer (resolved by the local PowerShell engine).</summary>
    public HashSet<string> KnownLocalCommands { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Rule IDs that are switched off.</summary>
    public HashSet<string> DisabledRules { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>A finding produced by a rule before texts are attached.</summary>
public sealed class Finding
{
    public string RuleId { get; init; } = "";
    public int StartOffset { get; init; }
    public int EndOffset { get; init; }
    public Dictionary<string, string> Args { get; init; } = new();
    public List<TextEdit> Edits { get; init; } = new();
    public Severity? SeverityOverride { get; init; }
    public DiagnosticCategory? CategoryOverride { get; init; }
    /// <summary>The edits are a suggestion (they depend on the task text or are one of several options).</summary>
    public bool Suggestion { get; init; }
}

public sealed class AnalysisContext
{
    public ParsedScript Script { get; }
    public CommandDatabase Db { get; }
    public KnowledgeBase Kb { get; }
    public AnalysisOptions Options { get; }
    public Dictionary<string, CommandMeta> Functions { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, FunctionDefinitionAst> FunctionAsts { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<Finding> Findings { get; } = new();
    public TypeInference Types { get; }
    private TaskContext? _task;
    /// <summary>What the script is meant to do, read from its comments, texts and names.</summary>
    public TaskContext Task => _task ??= new TaskContext(Script);

    public AnalysisContext(ParsedScript script, CommandDatabase db, KnowledgeBase kb, AnalysisOptions options)
    {
        Script = script;
        Db = db;
        Kb = kb;
        Options = options;
        foreach (var f in script.FindAll<FunctionDefinitionAst>())
        {
            Functions[f.Name] = CommandDatabase.FromFunction(f);
            FunctionAsts.TryAdd(f.Name, f);
        }
        Types = new TypeInference(this);
    }

    public bool Targets51 => Options.Targets.HasFlag(TargetVersions.PS51);
    public bool Targets7 => Options.Targets.HasFlag(TargetVersions.PS7);
    public string PrimaryVersion => Targets51 ? CommandDatabase.V51 : CommandDatabase.V7;

    public void Report(string ruleId, IScriptExtent extent, Dictionary<string, string>? args = null, IEnumerable<TextEdit>? edits = null,
        Severity? severity = null, DiagnosticCategory? category = null, bool suggestion = false)
        => Report(ruleId, extent.StartOffset, extent.EndOffset, args, edits, severity, category, suggestion);

    public void Report(string ruleId, int start, int end, Dictionary<string, string>? args = null, IEnumerable<TextEdit>? edits = null,
        Severity? severity = null, DiagnosticCategory? category = null, bool suggestion = false)
    {
        if (Options.DisabledRules.Contains(ruleId)) return;
        Findings.Add(new Finding
        {
            RuleId = ruleId,
            StartOffset = start,
            EndOffset = Math.Max(start, end),
            Args = args ?? new Dictionary<string, string>(),
            Edits = edits?.ToList() ?? new List<TextEdit>(),
            SeverityOverride = severity,
            CategoryOverride = category,
            Suggestion = suggestion
        });
    }

    /// <summary>Resolves a command name to metadata: script functions first, then the database.</summary>
    public CommandMeta? Resolve(string? name, string? version = null)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (Functions.TryGetValue(name, out var f)) return f;
        return Db.Get(name, version ?? PrimaryVersion) ?? Db.Get(name, version == CommandDatabase.V51 ? CommandDatabase.V7 : CommandDatabase.V51);
    }

    /// <summary>Canonical command name (alias resolved), or the name itself.</summary>
    public string CanonicalName(string name)
    {
        if (Functions.ContainsKey(name)) return name;
        var meta = Db.Get(name, CommandDatabase.V51) ?? Db.Get(name, CommandDatabase.V7);
        return meta?.Name ?? Db.ResolveAlias(name) ?? name;
    }

    public static TextEdit Replace(IScriptExtent extent, string newText) => new(extent.StartOffset, extent.EndOffset - extent.StartOffset, newText);
    public static TextEdit Insert(int offset, string text) => new(offset, 0, text);
}
