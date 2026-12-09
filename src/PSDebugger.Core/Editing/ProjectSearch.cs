using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.IO;

namespace PSDebugger.Core.Editing;

public sealed record FileMatch(string Path, int Line, int Column, int Length, string LineText);

public sealed record TodoItem(string Path, int Line, int Column, string Kind, string Text);

/// <summary>
/// Read-only searches in a project folder: file list (go to file), text search (find in files)
/// and TODO/FIXME comments. Nothing is changed and nothing is executed.
/// </summary>
public static class ProjectSearch
{
    public static readonly string[] ScriptExtensions = { ".ps1", ".psm1", ".psd1" };
    public static readonly string[] TextExtensions =
        { ".ps1", ".psm1", ".psd1", ".ps1xml", ".txt", ".md", ".json", ".xml", ".csv", ".config", ".ini", ".log", ".yml", ".yaml", ".cmd", ".bat" };
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
        { ".git", ".svn", ".vs", ".vscode", ".idea", "node_modules", "bin", "obj", "$RECYCLE.BIN", "System Volume Information" };

    public const long MaxFileSize = 2 * 1024 * 1024;

    /// <summary>Files below the root (skipping VCS/build folders, hidden/system folders and unreadable ones).</summary>
    public static IEnumerable<string> Files(string root, IReadOnlyCollection<string>? extensions = null, int max = 20000, CancellationToken ct = default)
    {
        if (!Directory.Exists(root)) yield break;
        var pending = new Stack<string>();
        pending.Push(root);
        int count = 0;
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            string[] files, dirs;
            try { files = Directory.GetFiles(dir); dirs = Directory.GetDirectories(dir); }
            catch { continue; } // access denied, vanished, too long
            foreach (var f in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (extensions != null && !extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)) continue;
                yield return f;
                if (++count >= max) yield break;
            }
            foreach (var d in dirs.OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(d);
                if (SkippedDirectories.Contains(name)) continue;
                try
                {
                    var attr = File.GetAttributes(d);
                    if ((attr & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) continue; // no junction loops
                }
                catch { continue; }
                pending.Push(d);
            }
        }
    }

    private static string? ReadText(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileSize) return null;
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > 0 && Array.IndexOf(bytes, (byte)0, 0, Math.Min(bytes.Length, 4096)) >= 0
                && !(bytes.Length > 1 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF))))
                return null; // binary
            return ScriptFile.Decode(bytes).Text;
        }
        catch { return null; }
    }

    /// <summary>Text search in all text files of the folder.</summary>
    public static List<FileMatch> FindInFiles(string root, string query, bool regex, bool matchCase, bool wholeWord,
        int maxResults = 5000, CancellationToken ct = default)
    {
        var result = new List<FileMatch>();
        if (string.IsNullOrEmpty(query)) return result;
        var pattern = regex ? query : Regex.Escape(query);
        if (wholeWord) pattern = @"(?<![\w-])(?:" + pattern + @")(?![\w-])";
        var rx = new Regex(pattern, (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        foreach (var file in Files(root, TextExtensions, ct: ct))
        {
            var text = ReadText(file);
            if (text == null) continue;
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                MatchCollection matches;
                try { matches = rx.Matches(lines[i]); }
                catch (RegexMatchTimeoutException) { break; }
                foreach (Match m in matches)
                {
                    if (m.Length == 0) continue;
                    result.Add(new FileMatch(file, i + 1, m.Index + 1, m.Length, lines[i].TrimEnd('\r')));
                    if (result.Count >= maxResults) return result;
                }
            }
        }
        return result;
    }

    private static readonly Regex TodoRx = new(@"\b(TODO|FIXME|HACK|XXX)\b:?\s*(.*)", RegexOptions.IgnoreCase);

    /// <summary>TODO / FIXME / HACK / XXX in comments of one script (from the real tokenizer).</summary>
    public static List<TodoItem> Todos(string text, string path)
    {
        var list = new List<TodoItem>();
        Parser.ParseInput(text ?? "", out var tokens, out _);
        foreach (var t in tokens.Where(t => t.Kind == TokenKind.Comment))
        {
            var lines = t.Text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var m = TodoRx.Match(lines[i]);
                if (!m.Success) continue;
                int col = (i == 0 ? t.Extent.StartColumnNumber : 1) + m.Index;
                var rest = m.Groups[2].Value.Trim().TrimEnd('#', '>').Trim();
                list.Add(new TodoItem(path, t.Extent.StartLineNumber + i, col, m.Groups[1].Value.ToUpperInvariant(), rest));
            }
        }
        return list;
    }

    /// <summary>TODOs in all scripts of the folder.</summary>
    public static List<TodoItem> TodosInFolder(string root, int maxFiles = 1000, CancellationToken ct = default)
    {
        var list = new List<TodoItem>();
        foreach (var file in Files(root, ScriptExtensions, maxFiles, ct))
        {
            var text = ReadText(file);
            if (text != null) list.AddRange(Todos(text, file));
        }
        return list;
    }
}
