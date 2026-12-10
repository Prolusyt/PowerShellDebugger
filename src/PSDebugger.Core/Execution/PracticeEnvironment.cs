using System.Text;

namespace PSDebugger.Core.Execution;

/// <summary>
/// A disposable practice folder for the Übungsmodus (practice mode). It holds sample files
/// (photos, documents, logs, one large file) so that file scripts have something to work on.
/// In practice mode the worker only lets file cmdlets change things inside this folder and
/// simulates services, processes, the registry and system commands.
///
/// IMPORTANT: practice mode is a teaching aid, NOT a security sandbox. .NET calls, native
/// programs and module-qualified cmdlet names are not intercepted.
/// </summary>
public sealed class PracticeEnvironment : IDisposable
{
    public string Root { get; }

    private PracticeEnvironment(string root) => Root = root;

    /// <summary>Creates a fresh practice folder under the temp directory.</summary>
    public static PracticeEnvironment Create(string? parent = null)
    {
        parent ??= Path.Combine(DataPaths.TempDirectory, "Uebungsordner");
        Directory.CreateDirectory(parent);
        var root = Path.Combine(parent, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(root);
        var env = new PracticeEnvironment(root);
        env.Populate();
        return env;
    }

    /// <summary>Recreates the sample files (after a script moved or deleted them).</summary>
    public void Reset()
    {
        foreach (var d in Directory.GetDirectories(Root)) TryDelete(d);
        foreach (var f in Directory.GetFiles(Root)) { try { File.Delete(f); } catch { } }
        Populate();
    }

    private void Populate() => PopulateInto(Root);

    /// <summary>Writes the sample files into <paramref name="root"/> (also used by the test-data folder).</summary>
    internal static void PopulateInto(string root, bool readme = true)
    {
        var Root = root;
        var utf8 = new UTF8Encoding(true);

        // Photos (Move-Dcim): small dummy files with different dates
        var dcim = Path.Combine(Root, "DCIM");
        var photos = new (string Name, DateTime Date)[]
        {
            ("IMG_0001.jpg", new DateTime(2023, 7, 14, 10, 12, 0)),
            ("IMG_0002.jpg", new DateTime(2023, 7, 14, 16, 40, 0)),
            ("IMG_0003.jpg", new DateTime(2023, 11, 3, 9, 5, 0)),
            ("IMG_0004.jpg", new DateTime(2024, 3, 5, 13, 30, 0)),
            ("Urlaub_Strand.jpg", new DateTime(2024, 8, 21, 18, 2, 0)),
            ("VID_0005.mp4", new DateTime(2024, 3, 5, 14, 0, 0)),
            ("Notizen.txt", new DateTime(2024, 3, 5, 15, 0, 0)),
        };
        foreach (var (name, date) in photos) WriteFile(Path.Combine(dcim, name), "Übungsdatei (kein echtes Bild/Video)\n", date, utf8);
        Directory.CreateDirectory(Path.Combine(Root, "Ziel"));

        // Pictures with different sizes (Find-LargeFiles, Dateisuche)
        var pictures = Path.Combine(Root, "Bilder");
        WriteSized(Path.Combine(pictures, "Panorama.jpg"), 3 * 1024 * 1024, new DateTime(2024, 5, 1));
        WriteSized(Path.Combine(pictures, "Klassenfoto.jpg"), 1300 * 1024, new DateTime(2024, 9, 12));
        WriteSized(Path.Combine(pictures, "Icon.png"), 12 * 1024, new DateTime(2022, 1, 20));
        WriteSized(Path.Combine(pictures, "Ferien", "Strand.jpg"), 2 * 1024 * 1024 + 5000, new DateTime(2023, 7, 30));
        WriteSized(Path.Combine(pictures, "Ferien", "Berge.jpg"), 800 * 1024, new DateTime(2023, 8, 2));
        WriteSized(Path.Combine(Root, "Videos", "Schulfest.mp4"), 12 * 1024 * 1024, new DateTime(2024, 6, 28));

        // Documents and logs
        var docs = Path.Combine(Root, "Dokumente");
        WriteFile(Path.Combine(docs, "Einkaufsliste.txt"), "Milch\nBrot\nÄpfel\n", new DateTime(2024, 10, 1), utf8);
        WriteFile(Path.Combine(docs, "Noten.csv"), "Name;Fach;Note\nAnna;Mathe;2\nBen;Deutsch;1\nCem;Englisch;3\n", new DateTime(2024, 10, 2), utf8);
        WriteFile(Path.Combine(docs, "Bericht.docx"), "(Übungsdatei)", new DateTime(2024, 2, 14), utf8);
        WriteFile(Path.Combine(docs, "Archiv", "Bericht_alt.txt"), "alter Bericht\n", new DateTime(2021, 3, 3), utf8);
        var logs = Path.Combine(Root, "Logs");
        var sb = new StringBuilder();
        for (int i = 0; i < 40; i++)
            sb.Append($"2024-10-{1 + i % 28:00} 08:{i % 60:00}:00 {(i % 7 == 0 ? "ERROR" : i % 3 == 0 ? "WARN" : "INFO")} Eintrag {i + 1}\n");
        WriteFile(Path.Combine(logs, "app.log"), sb.ToString(), new DateTime(2024, 10, 28), utf8);
        WriteFile(Path.Combine(logs, "alt.log"), "2020-01-01 00:00:00 INFO Start\n", new DateTime(2020, 1, 1), utf8);

        if (readme) WriteFile(Path.Combine(Root, "LIESMICH.txt"),
            "Dies ist ein Übungsordner des PowerShell Debuggers.\n" +
            "Im Übungsmodus dürfen Skripte Dateien nur hier verändern. Dienste, Prozesse, Registry und\n" +
            "Systembefehle werden simuliert. Der Übungsmodus ist KEINE Sicherheits-Sandbox.\n\n" +
            "This is a PowerShell Debugger practice folder. Practice mode is NOT a security sandbox.\n",
            DateTime.Now, utf8);
    }

    internal static void WriteFile(string path, string content, DateTime date, Encoding enc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, enc);
        File.SetLastWriteTime(path, date);
        File.SetCreationTime(path, date);
    }

    internal static void WriteSized(string path, long size, DateTime date)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        {
            var header = Encoding.ASCII.GetBytes("PSDEBUGGER-UEBUNGSDATEI ");
            fs.Write(header, 0, header.Length);
            fs.SetLength(size);
        }
        File.SetLastWriteTime(path, date);
    }

    /// <summary>True when <paramref name="path"/> lies inside the practice folder.</summary>
    public bool Contains(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var root = Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar);
        var cmp = EngineLocator.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return full.Equals(root, cmp) || full.StartsWith(root + Path.DirectorySeparatorChar, cmp);
    }

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    public void Dispose() => TryDelete(Root);

    /// <summary>Removes practice folders older than <paramref name="age"/> (left over from earlier sessions).</summary>
    public static void CleanupOld(TimeSpan age)
    {
        var parent = Path.Combine(DataPaths.TempDirectory, "Uebungsordner");
        if (!Directory.Exists(parent)) return;
        foreach (var d in Directory.GetDirectories(parent))
        {
            try { if (DateTime.Now - Directory.GetCreationTime(d) > age) Directory.Delete(d, true); } catch { }
        }
    }
}
