using System.Text;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Execution;

/// <summary>The file the worker actually runs, and how to map its paths back to the editor.</summary>
public sealed class PreparedRun : IDisposable
{
    /// <summary>Path passed to the worker.</summary>
    public string ScriptPath { get; init; } = "";
    /// <summary>The file the user edits (null for an unsaved document).</summary>
    public string? DocumentPath { get; init; }
    /// <summary>Suggested working directory.</summary>
    public string WorkingDirectory { get; init; } = "";
    /// <summary>True when <see cref="ScriptPath"/> is a copy (temp or practice folder).</summary>
    public bool IsCopy { get; init; }
    /// <summary>Hints for the user (shown in the output view before the run).</summary>
    public List<string> Notices { get; } = new();

    private readonly string? _tempFolder;
    internal PreparedRun(string? tempFolder) => _tempFolder = tempFolder;

    /// <summary>Maps a path reported by the worker back to the document path.</summary>
    public string MapBack(string path)
    {
        if (!IsCopy || DocumentPath == null || string.IsNullOrEmpty(path)) return path;
        var cmp = EngineLocator.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(Path.GetFullPath(path), Path.GetFullPath(ScriptPath), cmp) ? DocumentPath : path;
    }

    public void Dispose()
    {
        if (_tempFolder != null) { try { Directory.Delete(_tempFolder, true); } catch { } }
    }
}

/// <summary>
/// Decides which file is run. A saved, unchanged script runs in place (so $PSScriptRoot and
/// relative paths behave as in real life). Unsaved text runs from a temporary copy. In practice
/// mode the script is copied into the practice folder. The original file is never modified.
/// </summary>
public static class RunPreparation
{
    public static PreparedRun Prepare(string text, string? documentPath, bool isDirty, EngineKind engine, PracticeEnvironment? practice = null, string? workingDirectory = null)
    {
        string name = documentPath != null ? Path.GetFileName(documentPath) : "Unbenannt.ps1";
        if (!name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) name += ".ps1";

        if (practice != null)
        {
            var target = Path.Combine(practice.Root, name);
            File.WriteAllText(target, text, new UTF8Encoding(true)); // BOM: Windows PowerShell 5.1 reads umlauts correctly
            var pr = new PreparedRun(null)
            {
                ScriptPath = target, DocumentPath = documentPath, IsCopy = true,
                WorkingDirectory = practice.Root,
            };
            pr.Notices.Add(Loc.Pick(
                $"Übungsmodus: Das Skript läuft als Kopie im Übungsordner {practice.Root}. $PSScriptRoot zeigt auf diesen Ordner. Der Übungsmodus ist keine Sicherheits-Sandbox.",
                $"Practice mode: the script runs as a copy in the practice folder {practice.Root}. $PSScriptRoot points to that folder. Practice mode is not a security sandbox."));
            return pr;
        }

        if (documentPath != null && !isDirty && File.Exists(documentPath))
        {
            var pr = new PreparedRun(null)
            {
                ScriptPath = Path.GetFullPath(documentPath), DocumentPath = documentPath, IsCopy = false,
                WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(Path.GetFullPath(documentPath))!,
            };
            if (engine == EngineKind.WindowsPowerShell)
            {
                try
                {
                    var doc = ScriptFile.Load(documentPath);
                    if (doc.Encoding == ScriptEncoding.Utf8 && ScriptFile.NeedsUnicode(doc.Text))
                        pr.Notices.Add(Loc.Pick(
                            "Achtung: Die Datei ist UTF-8 ohne BOM gespeichert und enthält Umlaute oder andere Sonderzeichen. Windows PowerShell 5.1 liest solche Dateien als ANSI – aus „ä“ wird z. B. „Ã¤“. Speichere die Datei als „UTF-8 mit BOM“ (Datei → Kodierung).",
                            "Warning: the file is saved as UTF-8 without BOM and contains non-ASCII characters. Windows PowerShell 5.1 reads such files as ANSI (\"ä\" becomes \"Ã¤\"). Save it as \"UTF-8 with BOM\" (File → Encoding)."));
                }
                catch { /* reading problems are reported by the run itself */ }
            }
            return pr;
        }

        // unsaved or modified: temporary copy, never next to the user's file
        var folder = Path.Combine(DataPaths.TempDirectory, "Laeufe", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, name);
        File.WriteAllText(copy, text, new UTF8Encoding(true));
        var tmp = new PreparedRun(folder)
        {
            ScriptPath = copy, DocumentPath = documentPath, IsCopy = true,
            WorkingDirectory = workingDirectory
                ?? (documentPath != null && Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(documentPath))) ? Path.GetDirectoryName(Path.GetFullPath(documentPath))! : folder),
        };
        tmp.Notices.Add(documentPath == null
            ? Loc.Pick("Das Skript ist noch nicht gespeichert und läuft als temporäre Kopie. $PSScriptRoot zeigt auf einen temporären Ordner.",
                       "The script is not saved yet and runs as a temporary copy. $PSScriptRoot points to a temporary folder.")
            : Loc.Pick("Ungespeicherte Änderungen: Das Skript läuft als temporäre Kopie (deine Datei bleibt unverändert). $PSScriptRoot zeigt deshalb auf einen temporären Ordner – speichere vor dem Start, wenn das Skript Dateien neben sich verwendet.",
                       "Unsaved changes: the script runs as a temporary copy (your file is unchanged). $PSScriptRoot therefore points to a temporary folder – save first if the script uses files next to it."));
        return tmp;
    }
}
