using System.Diagnostics;
using System.Text.RegularExpressions;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.IO;

/// <summary>One analyzed file of a folder scan.</summary>
public sealed class ScannedFile
{
    /// <summary>Full path on disk.</summary>
    public string FullPath { get; init; } = "";
    /// <summary>Path relative to the scan root, with forward slashes (for reports).</summary>
    public string RelativePath { get; init; } = "";
    public string Text { get; init; } = "";
    public AnalysisResult Result { get; init; } = new();
    /// <summary>Set when the file could not be read (the file is then reported, not analyzed).</summary>
    public string? ReadError { get; init; }

    public int Count(Severity s) => Result.Diagnostics.Count(d => d.Severity == s);
}

/// <summary>Result of <see cref="ScriptScanner.Scan"/>.</summary>
public sealed class ScanResult
{
    public string Root { get; init; } = "";
    public List<ScannedFile> Files { get; } = new();
    public TimeSpan Duration { get; set; }
    /// <summary>Number of matching files that were skipped because of <see cref="ScanOptions.MaxFiles"/>.</summary>
    public int SkippedByLimit { get; set; }

    public IEnumerable<Diagnostic> AllDiagnostics => Files.SelectMany(f => f.Result.Diagnostics);
    public int Count(Severity s) => Files.Sum(f => f.Count(s));
    public int FilesWithFindings(Severity atLeast) => Files.Count(f => f.ReadError != null || f.Result.Diagnostics.Any(d => d.Severity <= atLeast));

    /// <summary>True when any finding is at least as severe as <paramref name="threshold"/>, a file could not be read
    /// or scripts were left out because of <see cref="ScanOptions.MaxFiles"/>. A null threshold never fails.</summary>
    public bool Fails(Severity? threshold) =>
        threshold != null && (SkippedByLimit > 0 || Files.Any(f => f.ReadError != null) || AllDiagnostics.Any(d => d.Severity <= threshold.Value));
}

/// <summary>Options for a folder scan.</summary>
public sealed class ScanOptions
{
    public AnalysisOptions Analysis { get; set; } = new();
    /// <summary>File patterns (wildcards) to include; default *.ps1, *.psm1.</summary>
    public List<string> Include { get; } = new() { "*.ps1", "*.psm1" };
    /// <summary>Wildcard patterns matched against the relative path (forward slashes) or a folder name to skip.</summary>
    public List<string> Exclude { get; } = new();
    public bool Recurse { get; set; } = true;
    /// <summary>Drop Hint findings (School Mode style hints).</summary>
    public bool IncludeHints { get; set; } = true;
    /// <summary>Only these rule ids (empty = all).</summary>
    public List<string> OnlyRules { get; } = new();
    /// <summary>Safety limit for very large trees.</summary>
    public int MaxFiles { get; set; } = 5000;
}

/// <summary>
/// Analyzes every PowerShell script below a folder (or a list of files) – nothing is executed.
/// Used by the CLI's <c>scan</c> command and the CI report formats (SARIF, JUnit, HTML).
/// </summary>
public static class ScriptScanner
{
    /// <summary>Folders that never contain the user's own scripts.</summary>
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".vscode", ".idea", "node_modules", "bin", "obj", "packages",
    };

    /// <param name="paths">Folders and/or files. Folders are searched with <see cref="ScanOptions.Include"/>.</param>
    public static ScanResult Scan(IEnumerable<string> paths, ScanOptions? options = null)
    {
        options ??= new ScanOptions();
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Path.GetFullPath).ToList();
        if (list.Count == 0) list.Add(Directory.GetCurrentDirectory());
        var root = list.Count == 1 && Directory.Exists(list[0]) ? list[0] : CommonRoot(list);
        var result = new ScanResult { Root = root };
        var sw = Stopwatch.StartNew();
        var excludes = options.Exclude.Select(WildcardToRegex).ToList();

        var files = new List<string>();
        foreach (var p in list)
        {
            if (File.Exists(p)) { files.Add(p); continue; }
            if (!Directory.Exists(p)) throw new DirectoryNotFoundException(p);
            files.AddRange(Enumerate(p, options, root, excludes));
        }
        files = files.Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                     .ToList();
        if (files.Count > options.MaxFiles)
        {
            result.SkippedByLimit = files.Count - options.MaxFiles;
            files = files.Take(options.MaxFiles).ToList();
        }

        foreach (var f in files)
        {
            var rel = Relative(root, f);
            try
            {
                var doc = ScriptFile.Load(f);
                var r = Analyzer.Default.Analyze(doc.Text, f, options.Analysis);
                if (!options.IncludeHints) r.Diagnostics.RemoveAll(d => d.Severity == Severity.Hint);
                if (options.OnlyRules.Count > 0) r.Diagnostics.RemoveAll(d => !options.OnlyRules.Contains(d.RuleId, StringComparer.OrdinalIgnoreCase));
                result.Files.Add(new ScannedFile { FullPath = f, RelativePath = rel, Text = doc.Text, Result = r });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ScriptFileException)
            {
                result.Files.Add(new ScannedFile { FullPath = f, RelativePath = rel, ReadError = ex.Message, Result = new AnalysisResult { FilePath = f } });
            }
        }
        result.Duration = sw.Elapsed;
        return result;
    }

    private static IEnumerable<string> Enumerate(string dir, ScanOptions o, string root, List<Regex> excludes)
    {
        var stack = new Stack<string>();
        stack.Push(dir);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            IEnumerable<string> here;
            try
            {
                here = o.Include.SelectMany(pattern => Directory.EnumerateFiles(d, pattern, SearchOption.TopDirectoryOnly)).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in here)
            {
                // "*.ps1" also matches "*.ps1xml" on Windows (8.3 rule) – keep the real extension only
                var ext = Path.GetExtension(f);
                if (!o.Include.Any(p => p.StartsWith("*.", StringComparison.Ordinal) && string.Equals(p.Substring(1), ext, StringComparison.OrdinalIgnoreCase)) &&
                    o.Include.All(p => p.StartsWith("*.", StringComparison.Ordinal)))
                    continue;
                if (IsExcluded(Relative(root, f), excludes)) continue;
                yield return f;
            }
            if (!o.Recurse) continue;
            IEnumerable<string> subs;
            try { subs = Directory.EnumerateDirectories(d).ToList(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var s in subs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(s);
                if (SkippedFolders.Contains(name)) continue;
                try { if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0) continue; } catch { continue; }
                if (IsExcluded(Relative(root, s), excludes) || excludes.Any(r => r.IsMatch(name))) continue;
                stack.Push(s);
            }
        }
    }

    private static bool IsExcluded(string rel, List<Regex> excludes) =>
        excludes.Any(r => r.IsMatch(rel) || r.IsMatch(Path.GetFileName(rel)));

    /// <summary>
    /// True when a folder scan with these options would check <paramref name="file"/> (below <paramref name="root"/>):
    /// an included file name, not in a skipped or excluded folder, not excluded itself. Used by <c>watch</c>, which
    /// sees single changed files instead of enumerating the folder.
    /// </summary>
    public static bool Accepts(string file, string root, ScanOptions options)
    {
        var rel = Relative(root, Path.GetFullPath(file));
        if (rel.StartsWith("../", StringComparison.Ordinal) || rel == "..") return false;
        var parts = rel.Split('/');
        if (!options.Recurse && parts.Length > 1) return false;
        var excludes = options.Exclude.Select(WildcardToRegex).ToList();
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (SkippedFolders.Contains(parts[i])) return false;
            if (IsExcluded(string.Join("/", parts.Take(i + 1)), excludes)) return false;
        }
        var name = parts[^1];
        if (!options.Include.Any(p => WildcardToRegex(p).IsMatch(name))) return false;
        return !IsExcluded(rel, excludes);
    }

    /// <summary>
    /// Wildcard pattern to an anchored, case-insensitive regex: <c>*</c> and <c>?</c> stay within one folder,
    /// <c>**/</c> means "in any folder" (also none), a trailing <c>/**</c> "and everything below". Backslashes,
    /// a leading <c>./</c> and a trailing slash are accepted (<c>.\Tests\</c> = <c>Tests</c>).
    /// </summary>
    public static Regex WildcardToRegex(string pattern)
    {
        var p = pattern.Replace('\\', '/').Trim();
        while (p.StartsWith("./", StringComparison.Ordinal)) p = p[2..];
        p = p.TrimEnd('/');
        var sb = new System.Text.StringBuilder("^");
        for (int i = 0; i < p.Length; i++)
        {
            char c = p[i];
            if (c == '*' && i + 1 < p.Length && p[i + 1] == '*')
            {
                i++;
                if (i + 1 < p.Length && p[i + 1] == '/') { sb.Append("(?:.*/)?"); i++; }   // **/ = any folders, or none
                else sb.Append(".*");                                                       // ** at the end, or a**b
            }
            else if (c == '/' && i + 3 == p.Length && p[i + 1] == '*' && p[i + 2] == '*') { sb.Append("(?:/.*)?"); i += 2; }   // a/** = a and below
            else if (c == '*') sb.Append("[^/]*");
            else if (c == '?') sb.Append("[^/]");
            else sb.Append(Regex.Escape(c.ToString()));
        }
        sb.Append('$');
        return new Regex(sb.ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    internal static string Relative(string root, string path)
    {
        var rel = Path.GetRelativePath(root, path);
        return rel.Replace('\\', '/');
    }

    private static string CommonRoot(List<string> paths)
    {
        var dirs = paths.Select(p => Directory.Exists(p) ? p : Path.GetDirectoryName(p) ?? p).ToList();
        var first = dirs[0];
        while (!string.IsNullOrEmpty(first) && !dirs.All(d => d.Equals(first, StringComparison.OrdinalIgnoreCase) ||
                                                             d.StartsWith(first.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            first = Path.GetDirectoryName(first) ?? "";
        return string.IsNullOrEmpty(first) ? Directory.GetCurrentDirectory() : first;
    }
}
