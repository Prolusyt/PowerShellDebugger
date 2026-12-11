using System.Management.Automation.Language;
using System.Text.Json;

namespace PSDebugger.Core.Metadata;

public sealed class ParameterMeta
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";
    public List<string> Aliases { get; set; } = new();
    public bool Switch { get; set; }
    public List<int> Positions { get; set; } = new();
    public bool Mandatory { get; set; }
    public bool Pipeline { get; set; }
    public List<string> Values { get; set; } = new();
    public bool Dynamic { get; set; }
    public List<string> Sets { get; set; } = new();
    public string? Description { get; set; }
    /// <summary>Set when the documentation says the parameter only exists in one provider
    /// (e.g. "Certificate" for -CodeSigningCert of Get-ChildItem). Not stored in the data files.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ProviderOnly { get; set; }
}

public sealed class CommandMeta
{
    public string Name { get; set; } = "";
    public string Type { get; set; } = "Cmdlet";
    public string Module { get; set; } = "";
    public string? AliasOf { get; set; }
    public string? Synopsis { get; set; }
    public string? Description { get; set; }
    public List<string> Syntax { get; set; } = new();
    public List<ParameterMeta>? Parameters { get; set; }
    public bool SupportsShouldProcess { get; set; }
    public bool CmdletBinding { get; set; } = true;
    /// <summary>docs | local | curated | script</summary>
    public string Source { get; set; } = "docs";
    /// <summary>For script functions: the function accepts arbitrary arguments ($args or no CmdletBinding).</summary>
    public bool AcceptsAnyArguments { get; set; }

    public bool HasParameterInfo => Parameters != null;
}

public enum ParamMatchKind { Exact, Prefix, Ambiguous, NotFound }

public sealed record ParamMatch(ParamMatchKind Kind, ParameterMeta? Parameter, List<ParameterMeta> Candidates, bool IsCommon);

/// <summary>
/// Command metadata database: bundled metadata generated from the official PowerShell docs for
/// Windows PowerShell 5.1 and PowerShell 7.4, curated Windows-only cmdlets, the default alias
/// tables and (when available) metadata exported from the locally installed PowerShell engines.
/// </summary>
public sealed class CommandDatabase
{
    public const string V51 = "5.1";
    public const string V7 = "7";

    private readonly Dictionary<string, CommandMeta> _ps51 = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CommandMeta> _ps7 = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _aliases51 = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _aliases7 = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LoadedSources { get; } = new();
    public bool HasLocal51 { get; private set; }
    public bool HasLocal7 { get; private set; }

    private static CommandDatabase? _default;
    private static readonly object Sync = new();

    public static CommandDatabase Default
    {
        get
        {
            if (_default != null) return _default;
            lock (Sync) return _default ??= LoadDefault();
        }
    }

    public static void ResetDefault() { lock (Sync) _default = null; }

    public static string LocalCachePath(string version) => Path.Combine(DataPaths.UserDataDirectory, "Cache", version == V51 ? "metadata-local-ps51.json" : "metadata-local-ps7.json");

    public static CommandDatabase LoadDefault()
    {
        var db = new CommandDatabase();
        var dir = DataPaths.MetadataDirectory;
        db.LoadFile(Path.Combine(dir, "commands-ps51.json"), V51);
        db.LoadFile(Path.Combine(dir, "commands-ps74.json"), V7);
        db.LoadFile(Path.Combine(dir, "commands-windows-curated.json"), V51, onlyIfMissing: true);
        db.LoadFile(Path.Combine(dir, "commands-windows-curated.json"), V7, onlyIfMissing: true);
        db.LoadAliases(Path.Combine(dir, "aliases.json"));
        // Local exports override the bundled data (they reflect the real installed modules)
        if (db.LoadFile(LocalCachePath(V51), V51, overrideExisting: true)) db.HasLocal51 = true;
        if (db.LoadFile(LocalCachePath(V7), V7, overrideExisting: true)) db.HasLocal7 = true;
        return db;
    }

    public bool LoadFile(string path, string version, bool onlyIfMissing = false, bool overrideExisting = false)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            string source = root.TryGetProperty("source", out var s) ? s.GetString() ?? "docs" : "docs";
            var target = version == V51 ? _ps51 : _ps7;
            var aliases = version == V51 ? _aliases51 : _aliases7;
            foreach (var el in root.GetProperty("commands").EnumerateArray())
            {
                var c = el.Deserialize<CommandMeta>(Knowledge.KnowledgeBase.JsonOptions);
                if (c == null || string.IsNullOrEmpty(c.Name)) continue;
                c.Source = source;
                // the docs sometimes list placeholders such as "[]" as aliases
                if (c.Parameters != null)
                    foreach (var pm in c.Parameters)
                    {
                        pm.Aliases ??= new(); pm.Values ??= new(); pm.Positions ??= new(); pm.Sets ??= new();
                        pm.Aliases.RemoveAll(a => !System.Text.RegularExpressions.Regex.IsMatch(a, @"^[A-Za-z][\w-]*$"));
                        // the generated data marks many [SwitchParameter] parameters as "switch": false
                        if (!pm.Switch && pm.Type.EndsWith("SwitchParameter", StringComparison.OrdinalIgnoreCase)) pm.Switch = true;
                        pm.ProviderOnly = ProviderOf(pm.Description);
                    }
                c.Syntax ??= new();
                if (c.Type == "Alias")
                {
                    if (!string.IsNullOrEmpty(c.AliasOf)) aliases[c.Name] = c.AliasOf!;
                    continue;
                }
                if (target.TryGetValue(c.Name, out var existing))
                {
                    if (onlyIfMissing) continue;
                    // a local export without parameter details must not erase documented parameters
                    if (overrideExisting && c.Parameters == null) { existing.Source = source; continue; }
                }
                target[c.Name] = c;
            }
            LoadedSources.Add(Path.GetFileName(path) + " (" + version + ")");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex ProviderOnlyRegex = new(
        @"(?:only\s+(?:available|works|valid|applies|supported)|is\s+a\s+dynamic\s+parameter)\b[^.]*?\b(?:in|to|with|for|by)\s+(?:the\s+)?[>\s]*\[?(\w+)\]?\s*(?:\([^)]*\)\s*)?(?:provider|drives?)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>"Certificate", "FileSystem" … when the description says the parameter only works in that provider.</summary>
    public static string? ProviderOf(string? description)
    {
        if (string.IsNullOrEmpty(description)) return null;
        var m = ProviderOnlyRegex.Match(description);
        return m.Success ? m.Groups[1].Value : null;
    }

    private void LoadAliases(string path)
    {
        if (!File.Exists(path)) return;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var p in doc.RootElement.GetProperty("ps51").EnumerateObject()) _aliases51.TryAdd(p.Name, p.Value.GetString()!);
        foreach (var p in doc.RootElement.GetProperty("ps7").EnumerateObject()) _aliases7.TryAdd(p.Name, p.Value.GetString()!);
    }

    public string? ResolveAlias(string name, string version = V51)
    {
        var aliases = version == V51 ? _aliases51 : _aliases7;
        return aliases.TryGetValue(name, out var target) ? target : null;
    }

    public bool IsAlias(string name) => _aliases51.ContainsKey(name) || _aliases7.ContainsKey(name);

    public IReadOnlyDictionary<string, string> Aliases51 => _aliases51;
    public IReadOnlyDictionary<string, string> Aliases7 => _aliases7;

    public CommandMeta? Get(string name, string version = V51)
    {
        if (string.IsNullOrEmpty(name)) return null;
        // module-qualified name: Microsoft.PowerShell.Management\Get-ChildItem
        int bs = name.LastIndexOf('\\');
        if (bs > 0 && !name.Contains(':') && name.IndexOf('-') > bs) name = name[(bs + 1)..];
        var dict = version == V51 ? _ps51 : _ps7;
        if (dict.TryGetValue(name, out var c)) return c;
        var target = ResolveAlias(name, version);
        if (target != null && dict.TryGetValue(target, out c)) return c;
        return null;
    }

    public bool Exists51(string name) => Get(name, V51) != null;
    public bool Exists7(string name) => Get(name, V7) != null;

    public IEnumerable<CommandMeta> All(string version = V51) => (version == V51 ? _ps51 : _ps7).Values;

    public IEnumerable<string> AllCommandNames() => _ps51.Keys.Concat(_ps7.Keys).Distinct(StringComparer.OrdinalIgnoreCase);

    public static readonly ParameterMeta[] CommonParameters =
    {
        new() { Name = "Verbose", Switch = true, Aliases = { "vb" } },
        new() { Name = "Debug", Switch = true, Aliases = { "db" } },
        new() { Name = "ErrorAction", Type = "ActionPreference", Aliases = { "ea" }, Values = { "Break", "Continue", "Ignore", "Inquire", "SilentlyContinue", "Stop", "Suspend" } },
        new() { Name = "WarningAction", Type = "ActionPreference", Aliases = { "wa" }, Values = { "Break", "Continue", "Ignore", "Inquire", "SilentlyContinue", "Stop", "Suspend" } },
        new() { Name = "InformationAction", Type = "ActionPreference", Aliases = { "infa" }, Values = { "Break", "Continue", "Ignore", "Inquire", "SilentlyContinue", "Stop", "Suspend" } },
        new() { Name = "ProgressAction", Type = "ActionPreference", Aliases = { "proga" } },
        new() { Name = "ErrorVariable", Aliases = { "ev" } },
        new() { Name = "WarningVariable", Aliases = { "wv" } },
        new() { Name = "InformationVariable", Aliases = { "iv" } },
        new() { Name = "OutVariable", Aliases = { "ov" } },
        new() { Name = "OutBuffer", Type = "Int32", Aliases = { "ob" } },
        new() { Name = "PipelineVariable", Aliases = { "pv" } },
    };

    public static readonly ParameterMeta[] ShouldProcessParameters =
    {
        new() { Name = "WhatIf", Switch = true, Aliases = { "wi" } },
        new() { Name = "Confirm", Switch = true, Aliases = { "cf" } },
    };

    /// <summary>Matches a parameter name like PowerShell does (exact name/alias, then unique prefix).</summary>
    public static ParamMatch MatchParameter(CommandMeta cmd, string name)
    {
        var all = new List<(ParameterMeta p, bool common)>();
        foreach (var p in cmd.Parameters ?? new List<ParameterMeta>()) all.Add((p, false));
        if (cmd.CmdletBinding)
        {
            foreach (var p in CommonParameters) if (all.All(x => !x.p.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) all.Add((p, true));
            if (cmd.SupportsShouldProcess || cmd.Type == "Cmdlet" && (cmd.Parameters?.Any(x => x.Name == "WhatIf") ?? false))
                foreach (var p in ShouldProcessParameters) if (all.All(x => !x.p.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) all.Add((p, true));
        }
        foreach (var (p, common) in all)
        {
            if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || p.Aliases.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return new ParamMatch(ParamMatchKind.Exact, p, new List<ParameterMeta> { p }, common);
        }
        var prefix = all.Where(x => x.p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase) || x.p.Aliases.Any(a => a.StartsWith(name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (prefix.Count == 1) return new ParamMatch(ParamMatchKind.Prefix, prefix[0].p, new List<ParameterMeta> { prefix[0].p }, prefix[0].common);
        if (prefix.Count > 1) return new ParamMatch(ParamMatchKind.Ambiguous, null, prefix.Select(x => x.p).ToList(), false);
        return new ParamMatch(ParamMatchKind.NotFound, null, all.Select(x => x.p).ToList(), false);
    }

    /// <summary>Builds metadata for a function defined in the analyzed script.</summary>
    public static CommandMeta FromFunction(FunctionDefinitionAst f)
    {
        var meta = new CommandMeta { Name = f.Name, Type = "Function", Source = "script", Parameters = new List<ParameterMeta>() };
        var paramAsts = f.Body?.ParamBlock?.Parameters ?? (IEnumerable<ParameterAst>?)f.Parameters ?? Array.Empty<ParameterAst>();
        bool cmdletBinding = f.Body?.ParamBlock?.Attributes.Any(a => a.TypeName.Name.Equals("CmdletBinding", StringComparison.OrdinalIgnoreCase)) ?? false;
        int pos = 0;
        foreach (var p in paramAsts)
        {
            var pm = new ParameterMeta { Name = p.Name.VariablePath.UserPath };
            var typeAttr = p.Attributes.OfType<TypeConstraintAst>().FirstOrDefault();
            pm.Type = typeAttr?.TypeName.Name ?? "Object";
            pm.Switch = pm.Type.Equals("switch", StringComparison.OrdinalIgnoreCase) || pm.Type.Equals("SwitchParameter", StringComparison.OrdinalIgnoreCase);
            foreach (var attr in p.Attributes.OfType<AttributeAst>())
            {
                var n = attr.TypeName.Name;
                if (n.Equals("Parameter", StringComparison.OrdinalIgnoreCase)) cmdletBinding = true;
                if (n.Equals("Alias", StringComparison.OrdinalIgnoreCase))
                    pm.Aliases.AddRange(attr.PositionalArguments.OfType<StringConstantExpressionAst>().Select(s => s.Value));
                if (n.Equals("ValidateSet", StringComparison.OrdinalIgnoreCase))
                    pm.Values.AddRange(attr.PositionalArguments.OfType<StringConstantExpressionAst>().Select(s => s.Value));
                if (n.Equals("Parameter", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var na in attr.NamedArguments)
                    {
                        if (na.ArgumentName.Equals("Mandatory", StringComparison.OrdinalIgnoreCase)) pm.Mandatory = na.ExpressionOmitted || na.Argument.Extent.Text.Contains("true", StringComparison.OrdinalIgnoreCase);
                        if (na.ArgumentName.Equals("Position", StringComparison.OrdinalIgnoreCase) && na.Argument is ConstantExpressionAst ce && ce.Value is int i) pm.Positions.Add(i);
                    }
                }
            }
            if (!pm.Switch && pm.Positions.Count == 0) pm.Positions.Add(pos++);
            meta.Parameters.Add(pm);
        }
        meta.CmdletBinding = cmdletBinding;
        meta.SupportsShouldProcess = f.Body?.ParamBlock?.Attributes.Any(a => a.Extent.Text.Contains("SupportsShouldProcess", StringComparison.OrdinalIgnoreCase)) ?? false;
        // non-advanced functions accept extra arguments in $args
        meta.AcceptsAnyArguments = !cmdletBinding;
        return meta;
    }
}
