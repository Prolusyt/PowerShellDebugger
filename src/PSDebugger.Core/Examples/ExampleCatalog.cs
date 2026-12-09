using System.Text;
using System.Text.Json;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Examples;

/// <summary>One example script (model solution, exercise with mistakes or usage script).</summary>
public sealed class ExampleFileEntry
{
    public ExampleEntry Example { get; init; } = null!;
    public string File { get; init; } = "";
    public string FullPath { get; init; } = "";
    /// <summary>correct | broken | usage</summary>
    public string Kind { get; init; } = "";
    public LocText Title { get; init; } = LocText.Empty;
    public LocText Description { get; init; } = LocText.Empty;
    public string SuggestedMode { get; init; } = "";
    public IReadOnlyList<KeyValuePair<string, string>> Parameters { get; init; } = Array.Empty<KeyValuePair<string, string>>();
    /// <summary>readonly | whatif | writes | system | network | endless | interactive</summary>
    public IReadOnlyList<string> Safety { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> ExpectedDiagnostics { get; init; } = Array.Empty<string>();
    public bool Exists { get; init; }
    /// <summary>Script text (read once when the catalog is loaded; empty if the file is missing).</summary>
    public string Code { get; init; } = "";

    /// <summary>Only reads, or only simulates (-WhatIf), or writes only into the practice folder under %TEMP%.</summary>
    public bool IsSafe => !Safety.Contains("system") && !Safety.Contains("network");
}

/// <summary>An example (a folder with several scripts and a README).</summary>
public sealed class ExampleEntry
{
    public ExampleCollection Collection { get; init; } = null!;
    public string Id { get; init; } = "";
    public string Folder { get; init; } = "";
    public string Directory { get; init; } = "";
    public string Source { get; init; } = "";
    public LocText Exercise { get; init; } = LocText.Empty;
    public int Level { get; init; }
    public LocText Title { get; init; } = LocText.Empty;
    public LocText Description { get; init; } = LocText.Empty;
    public IReadOnlyList<string> Topics { get; init; } = Array.Empty<string>();
    public List<ExampleFileEntry> Files { get; } = new();
    public string? ReadmePath { get; init; }
    public LocText SourceTitle => Collection.Sources.TryGetValue(Source, out var t) ? t : new LocText(Source, Source);
}

/// <summary>A collection = a folder below Examples with an index.json (e.g. Schulbeispiele, Unterricht).</summary>
public sealed class ExampleCollection
{
    public string Id { get; init; } = "";
    public string Directory { get; init; } = "";
    public LocText Title { get; init; } = LocText.Empty;
    public int Order { get; init; }
    public Dictionary<string, LocText> Sources { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ExampleEntry> Examples { get; } = new();
}

/// <summary>Filter for the examples window and the CLI. null / empty = no restriction.</summary>
public sealed record ExampleFilter
{
    public string? Collection { get; init; }
    public string? Source { get; init; }
    public string? Topic { get; init; }
    public string? Kind { get; init; }
    public int? Level { get; init; }
    /// <summary>A safety tag, or "safe" for everything that neither changes the system nor uses the network.</summary>
    public string? Safety { get; init; }
    public string Query { get; init; } = "";
    public bool SearchCode { get; init; } = true;

    public bool IsEmpty => Collection == null && Source == null && Topic == null && Kind == null && Level == null && Safety == null && string.IsNullOrWhiteSpace(Query);
}

/// <summary>
/// All example collections below the Examples folder. Loading only reads files; nothing is run.
/// </summary>
public sealed class ExampleCatalog
{
    public List<ExampleCollection> Collections { get; } = new();
    public List<string> Errors { get; } = new();

    public IEnumerable<ExampleEntry> Examples => Collections.SelectMany(c => c.Examples);
    public IEnumerable<ExampleFileEntry> Files => Examples.SelectMany(e => e.Files);

    public static ExampleCatalog Load(string? examplesDirectory = null)
    {
        var root = examplesDirectory ?? DataPaths.ExamplesDirectory;
        var catalog = new ExampleCatalog();
        if (!System.IO.Directory.Exists(root)) { catalog.Errors.Add(root); return catalog; }
        foreach (var dir in System.IO.Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var index = Path.Combine(dir, "index.json");
            if (!System.IO.File.Exists(index)) continue;
            try { catalog.Collections.Add(LoadCollection(dir, index)); }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or KeyNotFoundException or InvalidOperationException)
            {
                catalog.Errors.Add(index + ": " + ex.Message);
            }
        }
        catalog.Collections.Sort((a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
        return catalog;
    }

    private static ExampleCollection LoadCollection(string dir, string index)
    {
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(index), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var r = doc.RootElement;
        var id = Path.GetFileName(dir);
        var collection = new ExampleCollection
        {
            Id = id,
            Directory = dir,
            Title = Text(r, "collection") ?? new LocText(id, id),
            Order = r.TryGetProperty("order", out var o) && o.ValueKind == JsonValueKind.Number ? o.GetInt32() : 100,
        };
        if (r.TryGetProperty("sources", out var src) && src.ValueKind == JsonValueKind.Object)
            foreach (var p in src.EnumerateObject())
                collection.Sources[p.Name] = Text(p.Value) ?? new LocText(p.Name, p.Name);

        foreach (var ex in r.GetProperty("examples").EnumerateArray())
        {
            var folder = Str(ex, "folder") ?? "";
            var exDir = Path.Combine(dir, folder);
            var readme = Path.Combine(exDir, "README.md");
            var entry = new ExampleEntry
            {
                Collection = collection,
                Id = Str(ex, "id") ?? folder,
                Folder = folder,
                Directory = exDir,
                Source = Str(ex, "source") ?? "",
                Exercise = Text(ex, "exercise") ?? LocText.Empty,
                Level = ex.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : 0,
                Title = Text(ex, "title") ?? new LocText(folder, folder),
                Description = Text(ex, "description") ?? LocText.Empty,
                Topics = Strings(ex, "topics"),
                ReadmePath = System.IO.File.Exists(readme) ? readme : null,
            };
            if (ex.TryGetProperty("files", out var fs) && fs.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in fs.EnumerateArray())
                {
                    var name = Str(f, "file");
                    if (string.IsNullOrEmpty(name)) continue;
                    var full = Path.Combine(exDir, name);
                    bool exists = System.IO.File.Exists(full);
                    string code = "";
                    if (exists)
                    {
                        try { code = System.IO.File.ReadAllText(full, Encoding.UTF8); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    }
                    var parameters = new List<KeyValuePair<string, string>>();
                    if (f.TryGetProperty("parameters", out var ps) && ps.ValueKind == JsonValueKind.Object)
                        foreach (var p in ps.EnumerateObject())
                            parameters.Add(new(p.Name, p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.GetRawText()));
                    entry.Files.Add(new ExampleFileEntry
                    {
                        Example = entry,
                        File = name,
                        FullPath = full,
                        Kind = Str(f, "kind") ?? "",
                        Title = Text(f, "title") ?? new LocText(name, name),
                        Description = Text(f, "description") ?? LocText.Empty,
                        SuggestedMode = Str(f, "suggestedMode") ?? "",
                        Parameters = parameters,
                        Safety = Strings(f, "safety"),
                        ExpectedDiagnostics = Strings(f, "expectedDiagnostics"),
                        Exists = exists,
                        Code = code,
                    });
                }
            }
            collection.Examples.Add(entry);
        }
        return collection;
    }

    // ------------------------------------------------------------------ filtering

    /// <summary>Files that pass the filter. topicTitle maps a topic id to its title (both languages are searched).</summary>
    public static bool Matches(ExampleFileEntry file, ExampleFilter filter, Func<string, string>? topicTitle = null)
    {
        var ex = file.Example;
        if (!string.IsNullOrEmpty(filter.Collection) && !string.Equals(ex.Collection.Id, filter.Collection, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(filter.Source) && !string.Equals(ex.Source, filter.Source, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(filter.Topic) && !ex.Topics.Contains(filter.Topic, StringComparer.OrdinalIgnoreCase)) return false;
        if (filter.Level is { } level && ex.Level != level) return false;
        if (!string.IsNullOrEmpty(filter.Kind) && !string.Equals(file.Kind, filter.Kind, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(filter.Safety))
        {
            if (filter.Safety == "safe") { if (!file.IsSafe) return false; }
            else if (!file.Safety.Contains(filter.Safety, StringComparer.OrdinalIgnoreCase)) return false;
        }
        var tokens = Tokens(filter.Query);
        if (tokens.Count == 0) return true;
        var hay = Haystack(file, topicTitle);
        foreach (var t in tokens)
        {
            if (hay.Contains(t, StringComparison.OrdinalIgnoreCase)) continue;
            if (filter.SearchCode && file.Code.Contains(t, StringComparison.OrdinalIgnoreCase)) continue;
            return false;
        }
        return true;
    }

    public IEnumerable<ExampleFileEntry> Filter(ExampleFilter filter, Func<string, string>? topicTitle = null) =>
        Files.Where(f => Matches(f, filter, topicTitle));

    private static List<string> Tokens(string query) =>
        query.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();

    private static string Haystack(ExampleFileEntry f, Func<string, string>? topicTitle)
    {
        var ex = f.Example;
        var sb = new StringBuilder();
        void Add(LocText t) { sb.Append(t.De).Append(' ').Append(t.En).Append(' '); }
        Add(ex.Title); Add(ex.Description); Add(ex.Exercise); Add(ex.SourceTitle); Add(ex.Collection.Title);
        sb.Append(ex.Source).Append(' ').Append(ex.Folder).Append(' ');
        foreach (var t in ex.Topics) sb.Append(t).Append(' ').Append(topicTitle?.Invoke(t) ?? "").Append(' ');
        Add(f.Title); Add(f.Description);
        sb.Append(f.File).Append(' ');
        return sb.ToString();
    }

    // ------------------------------------------------------------------ json helpers

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static IReadOnlyList<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : Array.Empty<string>();

    private static LocText? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? Text(v) : null;

    private static LocText? Text(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => new LocText(v.GetString() ?? "", v.GetString() ?? ""),
        JsonValueKind.Object => new LocText(v.TryGetProperty("de", out var d) ? d.GetString() ?? "" : "", v.TryGetProperty("en", out var n) ? n.GetString() ?? "" : ""),
        _ => null,
    };
}
