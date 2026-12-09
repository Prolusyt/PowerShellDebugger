using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PSDebugger.Core.IO;

/// <summary>One saved version of a file in the local history.</summary>
public sealed record LocalHistoryEntry(string FilePath, DateTime Time, string Label, string SnapshotPath)
{
    public string ReadText() => File.ReadAllText(SnapshotPath, Encoding.UTF8);
}

/// <summary>
/// Local history (as in IntelliJ): every save keeps a copy of the file in the user data folder,
/// so earlier versions can be compared and restored. Only this program's own folder is written;
/// the user's files are never changed by the history itself. Nothing leaves the computer.
/// </summary>
public static class LocalHistory
{
    public const int MaxEntriesPerFile = 100;
    public const int MaxAgeDays = 30;
    public const int KeepAtLeast = 10;
    public const long MaxFileBytes = 2 * 1024 * 1024;

    public static string DefaultRoot => Path.Combine(DataPaths.UserDataDirectory, "LocalHistory");

    /// <summary>Labels used by the program (the GUI shows them translated).</summary>
    public const string LabelSaved = "saved", LabelOriginal = "original", LabelBeforeRestore = "before-restore", LabelBeforeReload = "before-reload";

    private static string Normalize(string path)
    {
        try { path = Path.GetFullPath(path); } catch { }
        return path.Replace('/', '\\').ToLowerInvariant();
    }

    public static string FolderFor(string filePath, string? root = null)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(filePath))))[..16].ToLowerInvariant();
        return Path.Combine(root ?? DefaultRoot, hash);
    }

    /// <summary>
    /// Keeps <paramref name="text"/> as a new version of <paramref name="filePath"/>. Nothing is stored
    /// when it equals the newest version or is very large. Returns the new entry or null.
    /// </summary>
    public static LocalHistoryEntry? Record(string filePath, string text, string label = LabelSaved, string? root = null, DateTime? now = null)
    {
        if (string.IsNullOrEmpty(filePath) || text.Length * 2L > MaxFileBytes) return null;
        var latest = List(filePath, root).FirstOrDefault();
        if (latest != null)
        {
            try { if (latest.ReadText() == text) return null; } catch { }
        }
        var folder = FolderFor(filePath, root);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "path.txt"), filePath, Encoding.UTF8);
        var time = now ?? DateTime.Now;
        // keep the order even when two versions are written within the same millisecond
        if (latest != null && time <= latest.Time) time = latest.Time.AddMilliseconds(1);
        var safeLabel = new string(label.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
        var name = time.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "_" + safeLabel + ".ps1";
        var file = Path.Combine(folder, name);
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, Path.GetFileNameWithoutExtension(name) + "-" + i + ".ps1");
        File.WriteAllText(file, text, new UTF8Encoding(true));
        Prune(filePath, root, time);
        return Parse(filePath, file);
    }

    /// <summary>Versions of a file, newest first.</summary>
    public static List<LocalHistoryEntry> List(string filePath, string? root = null)
    {
        var folder = FolderFor(filePath, root);
        if (!Directory.Exists(folder)) return new List<LocalHistoryEntry>();
        return Directory.GetFiles(folder, "*.ps1")
            .Select(f => Parse(filePath, f)).Where(e => e != null).Select(e => e!)
            .OrderByDescending(e => e.Time).ThenByDescending(e => e.SnapshotPath, StringComparer.Ordinal).ToList();
    }

    private static LocalHistoryEntry? Parse(string filePath, string snapshot)
    {
        var name = Path.GetFileNameWithoutExtension(snapshot);
        if (name.Length < 19 || !DateTime.TryParseExact(name[..19], "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return null;
        var label = name.Length > 20 ? name[20..] : "";
        int dash = label.LastIndexOf('-');
        if (dash > 0 && int.TryParse(label[(dash + 1)..], out _)) label = label[..dash];
        return new LocalHistoryEntry(filePath, t, label, snapshot);
    }

    /// <summary>Drops versions older than <see cref="MaxAgeDays"/> and beyond <see cref="MaxEntriesPerFile"/>; the newest <see cref="KeepAtLeast"/> always stay.</summary>
    public static void Prune(string filePath, string? root = null, DateTime? now = null)
    {
        var all = List(filePath, root);
        var limit = (now ?? DateTime.Now).AddDays(-MaxAgeDays);
        for (int i = KeepAtLeast; i < all.Count; i++)
        {
            if (i >= MaxEntriesPerFile || all[i].Time < limit)
            {
                try { File.Delete(all[i].SnapshotPath); } catch { }
            }
        }
    }

    /// <summary>Deletes the whole local history of one file.</summary>
    public static void Clear(string filePath, string? root = null)
    {
        var folder = FolderFor(filePath, root);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }
}
