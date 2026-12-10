using System.Text;

namespace PSDebugger.Core.Execution;

/// <summary>Short overview of a test-data folder.</summary>
public sealed record TestDataSummary(int Files, int Folders, long Bytes, IReadOnlyList<string> Lines);

/// <summary>
/// "Testdaten-Ordner per Klick": a disposable folder with sample files (different sizes, dates,
/// extensions, CSV/JSON data, names with spaces and umlauts, a hidden and a read-only file, an
/// empty folder, duplicates) to try file tasks without touching real files.
/// The folders are created under the program's temp folder and only folders created here are ever
/// deleted (they must lie directly inside <see cref="ParentDirectory"/> and start with "Testdaten-").
/// </summary>
public static class TestDataFolder
{
    public const string Prefix = "Testdaten-";

    public static string ParentDirectory => Path.Combine(DataPaths.TempDirectory, "Testdaten");

    /// <summary>Creates a new folder with sample files and returns its path.</summary>
    public static string Create(string? parent = null)
    {
        parent ??= ParentDirectory;
        Directory.CreateDirectory(parent);
        var root = Path.Combine(parent, Prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        if (Directory.Exists(root)) root += "-" + Guid.NewGuid().ToString("N")[..4];
        Directory.CreateDirectory(root);
        Populate(root);
        return root;
    }

    /// <summary>True when <paramref name="folder"/> is a test-data folder created by this class.</summary>
    public static bool IsTestDataFolder(string folder, string? parent = null)
    {
        parent ??= ParentDirectory;
        try
        {
            var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var expectedParent = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var actualParent = Path.GetDirectoryName(full) ?? "";
            var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return actualParent.Equals(expectedParent, cmp) && Path.GetFileName(full).StartsWith(Prefix, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    /// <summary>Deletes a test-data folder. Refuses (returns false) for any other folder.</summary>
    public static bool Delete(string folder, string? parent = null)
    {
        if (!IsTestDataFolder(folder, parent) || !Directory.Exists(folder)) return false;
        ClearAttributes(folder);
        Directory.Delete(folder, true);
        return true;
    }

    /// <summary>Puts the original sample files back (after a script moved, renamed or deleted them).</summary>
    public static bool Recreate(string folder, string? parent = null)
    {
        if (!IsTestDataFolder(folder, parent)) return false;
        if (Directory.Exists(folder))
        {
            ClearAttributes(folder);
            foreach (var d in Directory.GetDirectories(folder)) Directory.Delete(d, true);
            foreach (var f in Directory.GetFiles(folder)) File.Delete(f);
        }
        Directory.CreateDirectory(folder);
        Populate(folder);
        return true;
    }

    private static void ClearAttributes(string folder)
    {
        foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
        }
        foreach (var d in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(d, FileAttributes.Directory); } catch { }
        }
    }

    private static void Populate(string root)
    {
        var utf8 = new UTF8Encoding(true);
        PracticeEnvironment.PopulateInto(root, readme: false);

        // names with spaces and umlauts
        PracticeEnvironment.WriteFile(Path.Combine(root, "Dokumente", "Mein Lebenslauf.txt"), "Lebenslauf (Übungsdatei)\n", new DateTime(2024, 4, 18), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(root, "Dokumente", "Übersicht März.txt"), "Übersicht für März\n", new DateTime(2024, 3, 31), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(root, "Dokumente", "Größen & Maße.txt"), "Sonderzeichen im Dateinamen\n", new DateTime(2024, 1, 9), utf8);

        // data files
        var data = Path.Combine(root, "Daten");
        PracticeEnvironment.WriteFile(Path.Combine(data, "Benutzer.csv"),
            "Vorname,Nachname,Klasse,Geburtstag,Aktiv\n" +
            "Anna,Berger,3AHIT,2008-02-14,True\n" +
            "Ben,Huber,3AHIT,2007-11-30,True\n" +
            "Cem,Yilmaz,3BHIT,2008-06-01,False\n" +
            "Dora,Lehner,3BHIT,2008-09-23,True\n" +
            "Emil,Öztürk,4AHIT,2007-01-05,True\n" +
            "Frida,Gruber,4AHIT,2006-12-12,False\n", new DateTime(2024, 9, 2), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(data, "Produkte.json"),
            "[\n" +
            "  { \"Name\": \"Maus\", \"Preis\": 19.90, \"Lager\": 12 },\n" +
            "  { \"Name\": \"Tastatur\", \"Preis\": 49.00, \"Lager\": 0 },\n" +
            "  { \"Name\": \"Monitor\", \"Preis\": 189.50, \"Lager\": 4 },\n" +
            "  { \"Name\": \"USB-Stick\", \"Preis\": 8.99, \"Lager\": 40 }\n" +
            "]\n", new DateTime(2024, 9, 3), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(data, "Konfiguration.xml"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Konfiguration>\n  <Server Name=\"SRV01\" Port=\"8080\" />\n  <Server Name=\"SRV02\" Port=\"8081\" />\n  <Sprache>de-AT</Sprache>\n</Konfiguration>\n",
            new DateTime(2024, 9, 4), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(data, "Computer.txt"), "PC01\nPC02\nPC03\nLAPTOP-07\n", new DateTime(2024, 9, 5), utf8);

        // numbered files with different sizes and dates (sort, filter, rename)
        var numbered = Path.Combine(root, "Nummeriert");
        for (int i = 1; i <= 20; i++)
        {
            var ext = (i % 4) switch { 0 => ".log", 1 => ".txt", 2 => ".csv", _ => ".tmp" };
            var date = new DateTime(2024, 1, 1).AddDays(i * 17).AddHours(i);
            PracticeEnvironment.WriteSized(Path.Combine(numbered, $"Datei_{i:000}{ext}"), 1024L * i * i, date);
        }

        // temporary files to clean up
        var temp = Path.Combine(root, "Temp");
        PracticeEnvironment.WriteFile(Path.Combine(temp, "alt1.tmp"), "temp\n", new DateTime(2022, 5, 5), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(temp, "alt2.tmp"), "temp\n", new DateTime(2023, 2, 2), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(temp, "neu.tmp"), "temp\n", DateTime.Now.AddDays(-1), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(temp, "bleibt.txt"), "keine Temp-Datei\n", new DateTime(2022, 5, 5), utf8);

        // duplicates (same content, different names)
        var dup = Path.Combine(root, "Duplikate");
        PracticeEnvironment.WriteFile(Path.Combine(dup, "Rezept.txt"), "Palatschinken: Mehl, Milch, Eier\n", new DateTime(2023, 12, 24), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(dup, "Rezept - Kopie.txt"), "Palatschinken: Mehl, Milch, Eier\n", new DateTime(2024, 1, 2), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(dup, "Rezept (2).txt"), "Palatschinken: Mehl, Milch, Eier\n", new DateTime(2024, 2, 3), utf8);
        PracticeEnvironment.WriteFile(Path.Combine(dup, "Anderes Rezept.txt"), "Kaiserschmarrn: Mehl, Milch, Eier, Zucker\n", new DateTime(2024, 2, 3), utf8);

        // a harmless script
        PracticeEnvironment.WriteFile(Path.Combine(root, "Skripte", "Hallo.ps1"), "Write-Output 'Hallo aus dem Testdaten-Ordner'\n", new DateTime(2024, 5, 5), utf8);

        // special attributes
        var special = Path.Combine(root, "Spezial");
        var hidden = Path.Combine(special, "versteckt.txt");
        PracticeEnvironment.WriteFile(hidden, "Diese Datei ist versteckt (Get-ChildItem -Force zeigt sie).\n", new DateTime(2024, 6, 6), utf8);
        try { File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden); } catch { }
        var readOnly = Path.Combine(special, "schreibgeschuetzt.txt");
        PracticeEnvironment.WriteFile(readOnly, "Diese Datei ist schreibgeschützt (-Force zum Löschen nötig).\n", new DateTime(2024, 6, 7), utf8);
        try { File.SetAttributes(readOnly, File.GetAttributes(readOnly) | FileAttributes.ReadOnly); } catch { }
        Directory.CreateDirectory(Path.Combine(root, "Leer"));

        PracticeEnvironment.WriteFile(Path.Combine(root, "LIESMICH.txt"),
            "Testdaten-Ordner des PowerShell Debuggers (Wegwerf-Ordner zum Üben).\n" +
            "Alle Dateien sind Platzhalter. Der Ordner kann jederzeit neu befüllt oder gelöscht werden.\n\n" +
            "Bilder, Videos   Dateien mit 12 KB bis 12 MB (Größe filtern, sortieren)\n" +
            "DCIM, Ziel       Fotos mit verschiedenen Datumswerten (nach Jahr/Monat sortieren)\n" +
            "Dokumente        Text, CSV (Semikolon), Namen mit Leerzeichen und Umlauten\n" +
            "Daten            Benutzer.csv (Komma), Produkte.json, Konfiguration.xml, Computer.txt\n" +
            "Logs             app.log mit ERROR/WARN/INFO\n" +
            "Nummeriert       20 Dateien .txt/.csv/.log/.tmp mit verschiedenen Größen und Daten\n" +
            "Temp             .tmp-Dateien zum Aufräumen\n" +
            "Duplikate        gleiche Inhalte unter verschiedenen Namen (Get-FileHash)\n" +
            "Spezial          versteckte und schreibgeschützte Datei\n" +
            "Leer             leerer Ordner\n\n" +
            "Test-data folder of the PowerShell Debugger (disposable). All files are placeholders.\n",
            DateTime.Now, utf8);
    }

    /// <summary>Counts files, folders and bytes and lists the top-level folders.</summary>
    public static TestDataSummary Describe(string folder)
    {
        var lines = new List<string>();
        int files = 0, folders = 0;
        long bytes = 0;
        if (!Directory.Exists(folder)) return new TestDataSummary(0, 0, 0, lines);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true };
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*", options)) { files++; bytes += f.Length; }
        folders = new DirectoryInfo(folder).EnumerateDirectories("*", options).Count();
        foreach (var d in new DirectoryInfo(folder).GetDirectories().OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            var sub = d.EnumerateFiles("*", options).ToList();
            lines.Add($"{d.Name}\\  ({sub.Count}, {FormatSize(sub.Sum(f => f.Length))})");
        }
        foreach (var f in new DirectoryInfo(folder).GetFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            lines.Add($"{f.Name}  ({FormatSize(f.Length)})");
        return new TestDataSummary(files, folders, bytes, lines);
    }

    public static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024 ? (bytes / 1024d / 1024d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB"
        : bytes >= 1024 ? (bytes / 1024d).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " KB"
        : bytes + " B";
}
