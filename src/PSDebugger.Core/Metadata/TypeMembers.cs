using System.Text.Json;

namespace PSDebugger.Core.Metadata;

/// <summary>Member list of a .NET / CIM type as PowerShell shows it (data/Metadata/type-members.json).</summary>
public sealed class TypeMemberInfo
{
    public string Name { get; set; } = "";
    /// <summary>True if the list is complete (unknown property names can be reported).</summary>
    public bool Complete { get; set; }
    public List<string> Properties { get; set; } = new();
    public List<string> Methods { get; set; } = new();

    public bool HasProperty(string name) => Properties.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
    public bool HasMethod(string name) => Methods.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
    public string? ExactProperty(string name) => Properties.FirstOrDefault(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));

    public string ShortName
    {
        get
        {
            var n = Name;
            int hash = n.LastIndexOf('/');
            if (n.Contains('#') && hash >= 0) return n[(hash + 1)..];
            int dot = n.LastIndexOf('.');
            return dot >= 0 ? n[(dot + 1)..] : n;
        }
    }
}

public sealed class TypeMemberDatabase
{
    private static TypeMemberDatabase? _default;
    private static readonly object Sync = new();
    private readonly Dictionary<string, TypeMemberInfo> _types = new(StringComparer.OrdinalIgnoreCase);

    public static TypeMemberDatabase Default
    {
        get
        {
            if (_default != null) return _default;
            lock (Sync) return _default ??= Load(Path.Combine(DataPaths.MetadataDirectory, "type-members.json"));
        }
    }

    public static TypeMemberDatabase Load(string path)
    {
        var db = new TypeMemberDatabase();
        if (!File.Exists(path)) return db;
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        foreach (var el in doc.RootElement.GetProperty("types").EnumerateArray())
        {
            var t = el.Deserialize<TypeMemberInfo>(Knowledge.KnowledgeBase.JsonOptions);
            if (t != null && t.Name.Length > 0) db._types[t.Name] = t;
        }
        return db;
    }

    public IEnumerable<TypeMemberInfo> All => _types.Values;

    /// <summary>Finds a type by full name; CIM class names are matched by their class part (Win32_Processor).</summary>
    public TypeMemberInfo? Get(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (_types.TryGetValue(name, out var t)) return t;
        if (name.Contains('#'))
        {
            var cls = name[(name.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];
            return _types.Values.FirstOrDefault(x => x.Name.Contains('#') && x.ShortName.Equals(cls, StringComparison.OrdinalIgnoreCase));
        }
        return _types.Values.FirstOrDefault(x => x.ShortName.Equals(name, StringComparison.OrdinalIgnoreCase) && !x.Name.Contains('#'));
    }

    public TypeMemberInfo? GetCimClass(string className) =>
        _types.Values.FirstOrDefault(x => x.Name.Contains('#') && x.ShortName.Equals(className, StringComparison.OrdinalIgnoreCase));
}
