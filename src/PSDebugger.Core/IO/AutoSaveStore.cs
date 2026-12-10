using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PSDebugger.Core.IO;

/// <summary>A document found in the folder of a session that did not end normally.</summary>
public sealed record RecoveredDocument(string Id, string Title, string? OriginalPath, DateTime SavedAt, string Text, string TextFile);

/// <summary>An earlier program session that crashed or was killed, with its unsaved documents.</summary>
public sealed record RecoveredSession(string Directory, DateTime StartedAt, IReadOnlyList<RecoveredDocument> Documents);

/// <summary>
/// Automatic backup of unsaved editor texts (every 30 seconds in the GUI) so that nothing is lost
/// when the program crashes or the computer turns off. Backups go only to this program's user data
/// folder, never to the user's files: a restored text opens as an unsaved tab and is written to the
/// original file only when the user saves it. A session folder is removed when the program ends
/// normally; a folder whose lock file is no longer held belongs to a session that did not.
/// Nothing leaves the computer.
/// </summary>
public sealed class AutoSaveStore : IDisposable
{
    public const string LockFileName = "session.lock";
    private const string MetaSuffix = ".json", TextSuffix = ".txt";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private FileStream? _lock;
    private readonly Dictionary<string, string> _hashes = new(StringComparer.Ordinal);

    public static string DefaultRoot => Path.Combine(DataPaths.UserDataDirectory, "AutoSave");

    public string Root { get; }
    public string SessionDirectory { get; }

    private AutoSaveStore(string root, string dir, FileStream lockStream)
    {
        Root = root;
        SessionDirectory = dir;
        _lock = lockStream;
    }

    /// <summary>Starts a new session folder and holds its lock file open until <see cref="Dispose"/>.</summary>
    public static AutoSaveStore Start(string? root = null)
    {
        root ??= DefaultRoot;
        Directory.CreateDirectory(root);
        var dir = Path.Combine(root, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        var lockStream = new FileStream(Path.Combine(dir, LockFileName), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var stamp = Encoding.UTF8.GetBytes(DateTime.Now.ToString("o"));
        lockStream.Write(stamp, 0, stamp.Length);
        lockStream.Flush();
        return new AutoSaveStore(root, dir, lockStream);
    }

    /// <summary>
    /// Stores the text of one document. Nothing is written when it did not change since the last call.
    /// Returns true when a file was written.
    /// </summary>
    public bool Save(string id, string text, string title, string? originalPath)
    {
        if (_lock == null) return false;
        id = SafeId(id);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((text ?? "") + "\u0000" + title + "\u0000" + originalPath)));
        if (_hashes.TryGetValue(id, out var old) && old == hash) return false;
        WriteAtomic(Path.Combine(SessionDirectory, id + TextSuffix), text ?? "");
        var meta = new Meta { Title = title, OriginalPath = originalPath, SavedAt = DateTime.Now };
        WriteAtomic(Path.Combine(SessionDirectory, id + MetaSuffix), JsonSerializer.Serialize(meta, JsonOptions));
        _hashes[id] = hash;
        return true;
    }

    /// <summary>Removes the backup of a document (it was saved or closed).</summary>
    public void Remove(string id)
    {
        id = SafeId(id);
        _hashes.Remove(id);
        TryDeleteFile(Path.Combine(SessionDirectory, id + TextSuffix));
        TryDeleteFile(Path.Combine(SessionDirectory, id + MetaSuffix));
    }

    /// <summary>Ids of the documents that currently have a backup.</summary>
    public IReadOnlyCollection<string> SavedIds => _hashes.Keys.ToList();

    /// <summary>Normal end of the program: the session folder and all backups are removed.</summary>
    public void Dispose()
    {
        if (_lock == null) return;
        _lock.Dispose();
        _lock = null;
        try { Directory.Delete(SessionDirectory, true); } catch { }
    }

    /// <summary>Releases the lock but keeps the backups, as a crash would (used by tests and the self-test).</summary>
    public void Abandon()
    {
        _lock?.Dispose();
        _lock = null;
    }

    /// <summary>
    /// Sessions that did not end normally and still contain backups. The session folders of running
    /// programs (their lock file is held) are skipped. Empty folders of crashed sessions are removed.
    /// </summary>
    public static IReadOnlyList<RecoveredSession> FindAbandoned(string? root = null, string? exceptDirectory = null)
    {
        root ??= DefaultRoot;
        var list = new List<RecoveredSession>();
        if (!Directory.Exists(root)) return list;
        foreach (var dir in Directory.GetDirectories(root, "session-*"))
        {
            if (exceptDirectory != null && PathsEqual(dir, exceptDirectory)) continue;
            if (IsLocked(dir)) continue;
            var docs = new List<RecoveredDocument>();
            foreach (var metaFile in Directory.GetFiles(dir, "*" + MetaSuffix))
            {
                try
                {
                    var id = Path.GetFileNameWithoutExtension(metaFile);
                    var textFile = Path.Combine(dir, id + TextSuffix);
                    if (!File.Exists(textFile)) continue;
                    var meta = JsonSerializer.Deserialize<Meta>(File.ReadAllText(metaFile, Encoding.UTF8), JsonOptions) ?? new Meta();
                    docs.Add(new RecoveredDocument(id, meta.Title ?? id, meta.OriginalPath, meta.SavedAt, File.ReadAllText(textFile, Encoding.UTF8), textFile));
                }
                catch { /* damaged backup: skip it */ }
            }
            if (docs.Count == 0)
            {
                try { Directory.Delete(dir, true); } catch { }
                continue;
            }
            list.Add(new RecoveredSession(dir, Directory.GetCreationTime(dir), docs.OrderBy(d => d.SavedAt).ToList()));
        }
        return list.OrderBy(s => s.StartedAt).ToList();
    }

    /// <summary>Deletes the folder of a crashed session (after it was restored or discarded).</summary>
    public static void Discard(RecoveredSession session, string? root = null)
    {
        root ??= DefaultRoot;
        var full = Path.GetFullPath(session.Directory);
        // only folders of this store, never anything else
        if (!PathsEqual(Path.GetDirectoryName(full) ?? "", Path.GetFullPath(root)) || !Path.GetFileName(full).StartsWith("session-", StringComparison.Ordinal)) return;
        if (IsLocked(full)) return;
        try { Directory.Delete(full, true); } catch { }
    }

    private static bool IsLocked(string dir)
    {
        var lockFile = Path.Combine(dir, LockFileName);
        if (!File.Exists(lockFile)) return false;
        try
        {
            using var fs = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    private static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static string SafeId(string id)
    {
        var s = new string((id ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').ToArray());
        return s.Length == 0 ? "doc" : s;
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private sealed class Meta
    {
        public string? Title { get; set; }
        public string? OriginalPath { get; set; }
        public DateTime SavedAt { get; set; }
    }
}
