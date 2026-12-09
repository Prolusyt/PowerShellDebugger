using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PSDebugger.Core.Knowledge;

/// <summary>One page of the Microsoft PowerShell documentation.</summary>
public sealed class MsDoc
{
    public string Id { get; set; } = "";
    /// <summary>"5.1", "7.4", "7.6" for the reference; empty for the conceptual articles.</summary>
    public string Version { get; set; } = "";
    /// <summary>cmdlet, about, module or article.</summary>
    public string Kind { get; set; } = "";
    public string Module { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";

    public bool IsCommand => Kind == "cmdlet";
    public bool IsAbout => Kind == "about";
    public bool IsArticle => Kind == "article";
    public override string ToString() => Title;
}

public sealed class MsTocItem
{
    public string Title { get; set; } = "";
    public string? Id { get; set; }
    public string? Href { get; set; }
    public List<MsTocItem> Children { get; set; } = new();
}

public sealed record MsDocHit(MsDoc Doc, int Rank);

/// <summary>
/// Offline copy of the Microsoft PowerShell documentation (learn.microsoft.com/powershell; source
/// github.com/MicrosoftDocs/PowerShell-Docs, CC BY 4.0): cmdlet reference and about_ topics for
/// Windows PowerShell 5.1 and PowerShell 7, plus the conceptual "Learn"/scripting articles. Read from
/// one ZIP file (Data/MicrosoftDocs/powershell-docs.zip); nothing is downloaded.
/// </summary>
public sealed class MicrosoftDocs : IDisposable
{
    public const string PreferredVersion = "5.1";

    private static readonly object DefaultLock = new();
    private static MicrosoftDocs? _default;
    private static string? _defaultError;

    private readonly ZipArchive _zip;
    private readonly object _zipLock = new();
    private readonly Dictionary<string, MsDoc> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _moduleNames = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string>? _fullTextCache;

    public string Source { get; private set; } = "";
    public string Site { get; private set; } = "";
    public string Commit { get; private set; } = "";
    public string Date { get; private set; } = "";
    public string License { get; private set; } = "";
    public IReadOnlyList<string> Versions { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<MsDoc> Docs { get; private set; } = Array.Empty<MsDoc>();
    public IReadOnlyList<MsTocItem> Toc { get; private set; } = Array.Empty<MsTocItem>();

    /// <summary>The pack next to the program, or null when it is missing (see <see cref="DefaultError"/>).</summary>
    public static MicrosoftDocs? Default
    {
        get
        {
            lock (DefaultLock)
            {
                if (_default != null || _defaultError != null) return _default;
                try { _default = Open(DataPaths.MicrosoftDocsPack); }
                catch (Exception ex) { _defaultError = ex is FileNotFoundException ? "missing: " + DataPaths.MicrosoftDocsPack : ex.Message; }
                return _default;
            }
        }
    }

    public static string? DefaultError { get { _ = Default; return _defaultError; } }

    public static MicrosoftDocs Open(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("Microsoft documentation pack not found", path);
        return new MicrosoftDocs(ZipFile.OpenRead(path));
    }

    private MicrosoftDocs(ZipArchive zip)
    {
        _zip = zip;
        var entry = zip.GetEntry("index.json") ?? throw new InvalidDataException("index.json missing in the documentation pack");
        using var s = entry.Open();
        var index = JsonSerializer.Deserialize<IndexFile>(s, JsonOptions) ?? throw new InvalidDataException("index.json is empty");
        Source = index.Source; Site = index.Site; Commit = index.Commit; Date = index.Date; License = index.License;
        Versions = index.Versions;
        Docs = index.Docs;
        Toc = index.Toc;
        foreach (var d in index.Docs)
        {
            _byId[d.Id] = d;
            if (d.Module.Length > 0) _moduleNames[d.Module] = d.Module;
        }
    }

    public void Dispose() { lock (_zipLock) _zip.Dispose(); }

    public string ShortCommit => Commit.Length > 7 ? Commit[..7] : Commit;

    public MsDoc? Get(string id) => _byId.TryGetValue(id, out var d) ? d : null;

    public IEnumerable<string> Modules(string version) =>
        Docs.Where(d => d.Version == version && d.Module.Length > 0).Select(d => d.Module).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m, StringComparer.OrdinalIgnoreCase);

    public IEnumerable<MsDoc> InModule(string version, string module) =>
        Docs.Where(d => d.Version == version && d.Module.Equals(module, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The page of a command (Get-Service) or an about_ topic (about_Functions) for <paramref name="version"/>;
    /// falls back to the other versions (5.1 first) when the command only exists there.
    /// </summary>
    public MsDoc? FindCommand(string name, string? version = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        var order = new List<string>();
        if (!string.IsNullOrEmpty(version) && Versions.Contains(version)) order.Add(version);
        if (Versions.Contains(PreferredVersion) && !order.Contains(PreferredVersion)) order.Add(PreferredVersion);
        order.AddRange(Versions.Where(v => !order.Contains(v)).Reverse());
        foreach (var v in order)
        {
            var hit = Docs.FirstOrDefault(d => d.Version == v && (d.IsCommand || d.IsAbout) && d.Title.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        return null;
    }

    /// <summary>
    /// Search by title and description (ranked: exact, starts with, contains, description); with
    /// <paramref name="fullText"/> also in the page text. <paramref name="version"/> limits the
    /// reference pages; the conceptual articles are always included.
    /// </summary>
    public IReadOnlyList<MsDocHit> Search(string query, string? version = null, bool fullText = false, int max = 300)
    {
        query = (query ?? "").Trim();
        var hits = new List<MsDocHit>();
        if (query.Length == 0) return hits;
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var d in Docs)
        {
            if (!string.IsNullOrEmpty(version) && d.Version.Length > 0 && d.Version != version) continue;
            int rank;
            if (d.Title.Equals(query, StringComparison.OrdinalIgnoreCase)) rank = 0;
            else if (d.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase)
                     || (d.IsAbout && d.Title.StartsWith("about_" + query, StringComparison.OrdinalIgnoreCase))) rank = 1;
            else if (words.All(w => d.Title.Contains(w, StringComparison.OrdinalIgnoreCase))) rank = 2;
            else if (words.All(w => d.Description.Contains(w, StringComparison.OrdinalIgnoreCase)
                                    || d.Title.Contains(w, StringComparison.OrdinalIgnoreCase))) rank = 3;
            else if (fullText && words.All(w => FullText(d).Contains(w, StringComparison.OrdinalIgnoreCase))) rank = 4;
            else continue;
            hits.Add(new MsDocHit(d, rank));
        }
        return hits.OrderBy(h => h.Rank).ThenBy(h => KindOrder(h.Doc)).ThenBy(h => h.Doc.Title.Length).ThenBy(h => h.Doc.Title, StringComparer.OrdinalIgnoreCase)
            .Take(max).ToList();
    }

    private static int KindOrder(MsDoc d) => d.Kind switch { "cmdlet" => 0, "about" => 1, "article" => 2, _ => 3 };

    private string FullText(MsDoc d)
    {
        _fullTextCache ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        lock (_fullTextCache)
        {
            if (_fullTextCache.TryGetValue(d.Id, out var t)) return t;
            t = ReadMarkdown(d);
            _fullTextCache[d.Id] = t;
            return t;
        }
    }

    /// <summary>The Markdown of a page, without the YAML front matter.</summary>
    public string ReadMarkdown(MsDoc doc)
    {
        string text;
        lock (_zipLock)
        {
            var entry = _zip.GetEntry("docs/" + doc.Id + ".md");
            if (entry == null) return "";
            using var r = new StreamReader(entry.Open(), Encoding.UTF8);
            text = r.ReadToEnd();
        }
        return StripFrontMatter(text);
    }

    public string ReadLicense(string name = "LICENSE.md")
    {
        lock (_zipLock)
        {
            var entry = _zip.GetEntry(name);
            if (entry == null) return "";
            using var r = new StreamReader(entry.Open(), Encoding.UTF8);
            return r.ReadToEnd();
        }
    }

    public static string StripFrontMatter(string text)
    {
        text = text.TrimStart('﻿');
        var m = Regex.Match(text, @"\A---\r?\n[\s\S]*?\r?\n---\r?\n");
        return m.Success ? text[m.Length..] : text;
    }

    // ------------------------------------------------------------------ links

    private static readonly Regex LearnUrl = new(@"^(?:https?://learn\.microsoft\.com)?(?:/[a-z]{2}-[a-z]{2})?/powershell/(?<kind>module|scripting)/(?<path>[^?#]*)(?<query>\?[^#]*)?(?<anchor>#.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Resolves a link found on <paramref name="from"/> to a page of the pack. Returns null for
    /// external links (the caller shows or opens them). <paramref name="anchor"/> is the part after '#'.
    /// </summary>
    public MsDoc? ResolveLink(MsDoc? from, string href, out string? anchor)
    {
        anchor = null;
        if (string.IsNullOrWhiteSpace(href)) return null;
        href = href.Trim();
        int hash = href.IndexOf('#');
        if (hash >= 0) { anchor = href[(hash + 1)..]; if (anchor.Length == 0) anchor = null; }
        if (hash == 0) return from;

        var learn = LearnUrl.Match(href);
        if (learn.Success)
        {
            var path = learn.Groups["path"].Value.Trim('/');
            if (learn.Groups["kind"].Value.Equals("scripting", StringComparison.OrdinalIgnoreCase))
                return Get("docs-conceptual/" + path) ?? Get("docs-conceptual/" + path + "/overview");
            var version = ViewVersion(learn.Groups["query"].Value) ?? (from?.Version is { Length: > 0 } fv ? fv : PreferredVersion);
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !_moduleNames.TryGetValue(parts[0], out var module)) return null;
            var name = parts[^1];
            if (parts.Length == 1) return Get($"{version}/{module}/{module}") ?? FindModulePage(module);
            if (parts.Length >= 3 && parts[1].Equals("about", StringComparison.OrdinalIgnoreCase) || name.StartsWith("about_", StringComparison.OrdinalIgnoreCase))
                return Get($"{version}/{module}/About/{name}") ?? FindCommand(name, version);
            return Get($"{version}/{module}/{name}") ?? FindCommand(name, version);
        }
        if (href.StartsWith("xref:", StringComparison.OrdinalIgnoreCase))
        {
            // xref:Microsoft.PowerShell.Utility.Get-Member → the command page; xref:System.… stays external
            var name = Regex.Replace(href[5..], @"[?#].*$", "").Replace("%2A", "").TrimEnd('*');
            int dot = name.LastIndexOf('.');
            if (dot > 0 && _moduleNames.ContainsKey(name[..dot]))
                return FindCommand(name[(dot + 1)..], from?.Version is { Length: > 0 } xv ? xv : null);
            return null;
        }
        if (Regex.IsMatch(href, @"^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase)) return null; // http:, mailto:
        if (href.StartsWith('/')) return null;

        // relative link inside the pack
        var target = hash >= 0 ? href[..hash] : href;
        int q = target.IndexOf('?');
        if (q >= 0) target = target[..q];
        if (target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) target = target[..^3];
        var baseParts = (from?.Id ?? "").Split('/').ToList();
        if (baseParts.Count > 0) baseParts.RemoveAt(baseParts.Count - 1);
        foreach (var part in target.Split('/'))
        {
            if (part == "..") { if (baseParts.Count > 0) baseParts.RemoveAt(baseParts.Count - 1); }
            else if (part != "." && part.Length > 0) baseParts.Add(part);
        }
        var id = string.Join('/', baseParts);
        return Get(id) ?? Get(id + "/overview");
    }

    private MsDoc? FindModulePage(string module) =>
        Docs.FirstOrDefault(d => d.Kind == "module" && d.Module.Equals(module, StringComparison.OrdinalIgnoreCase) && d.Version == PreferredVersion)
        ?? Docs.FirstOrDefault(d => d.Kind == "module" && d.Module.Equals(module, StringComparison.OrdinalIgnoreCase));

    private string? ViewVersion(string query)
    {
        var m = Regex.Match(query ?? "", @"view=powershell-(\d+\.\d+)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var v = m.Groups[1].Value;
        if (Versions.Contains(v)) return v;
        // a version that is not in the pack: the nearest one of the same major version
        return Versions.Where(x => x.Split('.')[0] == v.Split('.')[0]).LastOrDefault();
    }

    /// <summary>
    /// The internet address of a link that is not part of the offline copy (site-relative
    /// learn.microsoft.com links such as /dotnet/api/…, xref:System.…), or null.
    /// </summary>
    public static string? ExternalUrl(string href)
    {
        href = (href ?? "").Trim();
        if (href.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return href;
        if (href.StartsWith('/') && !href.StartsWith("//")) return "https://learn.microsoft.com" + href;
        if (href.StartsWith("xref:", StringComparison.OrdinalIgnoreCase))
        {
            var name = Regex.Replace(href[5..], @"[?#].*$", "").Replace("%2A", "").TrimEnd('*');
            return name.Length > 0 ? "https://learn.microsoft.com/dotnet/api/" + name.ToLowerInvariant() : null;
        }
        return null;
    }

    /// <summary>The address of a page on learn.microsoft.com (for "open online" – only on request).</summary>
    public string OnlineUrl(MsDoc doc)
    {
        if (doc.IsArticle)
            return "https://learn.microsoft.com/powershell/scripting/" + doc.Id["docs-conceptual/".Length..];
        var view = "?view=powershell-" + doc.Version;
        var module = doc.Module.ToLowerInvariant();
        return doc.Kind switch
        {
            "module" => $"https://learn.microsoft.com/powershell/module/{module}/{view}",
            "about" => $"https://learn.microsoft.com/powershell/module/{module}/about/{doc.Title.ToLowerInvariant()}{view}",
            _ => $"https://learn.microsoft.com/powershell/module/{module}/{doc.Title.ToLowerInvariant()}{view}",
        };
    }

    /// <summary>The anchor id the documentation site gives a heading ("Example 1: Get all services" → example-1-get-all-services).</summary>
    public static string HeadingAnchor(string heading)
    {
        var sb = new StringBuilder();
        foreach (var c in heading.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
            else if (c == ' ') sb.Append('-');
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------------ JSON

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed class IndexFile
    {
        public int SchemaVersion { get; set; }
        public string Source { get; set; } = "";
        public string Site { get; set; } = "";
        public string Commit { get; set; } = "";
        public string Date { get; set; } = "";
        public string License { get; set; } = "";
        public List<string> Versions { get; set; } = new();
        public List<MsDoc> Docs { get; set; } = new();
        public List<MsTocItem> Toc { get; set; } = new();
    }
}
