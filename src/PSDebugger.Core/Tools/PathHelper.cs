using System.Text.RegularExpressions;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Tools;

public sealed class PathAnalysis
{
    public string Input { get; init; } = "";
    /// <summary>FileSystem, Registry, Environment, Certificate, Variable, UNC, Url…</summary>
    public string Kind { get; set; } = "FileSystem";
    public bool IsAbsolute { get; set; }
    public string? Drive { get; set; }
    public string? Parent { get; set; }
    public string? Leaf { get; set; }
    public string? Extension { get; set; }
    public bool HasWildcards { get; set; }
    /// <summary>null = not checked (non-file-system or invalid).</summary>
    public bool? Exists { get; set; }
    public bool? IsDirectory { get; set; }
    public string? FullPath { get; set; }
    public List<string> Problems { get; } = new();
    /// <summary>PowerShell snippets for this path (Join-Path, Test-Path…).</summary>
    public List<string> Snippets { get; } = new();
}

/// <summary>
/// Explains a path the way PowerShell sees it and points out typical mistakes. Only reads the
/// file system (existence check); never creates or changes anything.
/// </summary>
public static class PathHelper
{
    private static readonly Regex RegistryNoColon = new(@"^(HKLM|HKCU|HKCR|HKU|HKCC)\\", RegexOptions.IgnoreCase);
    private static readonly Regex RegistryLong = new(@"^(HKEY_LOCAL_MACHINE|HKEY_CURRENT_USER|HKEY_CLASSES_ROOT|HKEY_USERS)\\", RegexOptions.IgnoreCase);
    private static readonly Regex CmdEnv = new(@"%(\w+)%");

    public static PathAnalysis Analyze(string input, string? baseDirectory = null)
    {
        bool de = Loc.Language == AppLanguage.German;
        var raw = input.Trim();
        var a = new PathAnalysis { Input = input };

        if ((raw.StartsWith('"') && raw.EndsWith('"') && raw.Length > 1) || (raw.StartsWith('\'') && raw.EndsWith('\'') && raw.Length > 1))
        {
            raw = raw[1..^1];
            a.Problems.Add(de ? "Die Anführungszeichen gehören nicht zum Pfad. Im Skript schreibst du sie um den Pfad herum: -Path \"C:\\Ordner mit Leerzeichen\"."
                              : "The quotes are not part of the path. In a script they go around it: -Path \"C:\\folder with spaces\".");
        }
        if (input != input.Trim()) a.Problems.Add(de ? "Der Pfad hat Leerzeichen am Anfang oder Ende." : "The path has leading or trailing spaces.");

        foreach (Match m in CmdEnv.Matches(raw))
            a.Problems.Add(de ? $"%{m.Groups[1].Value}% ist cmd.exe-Schreibweise. In PowerShell: $env:{m.Groups[1].Value}"
                              : $"%{m.Groups[1].Value}% is cmd.exe syntax. In PowerShell: $env:{m.Groups[1].Value}");
        if (raw.StartsWith("~")) a.Problems.Add(de ? "~ steht in PowerShell für den Benutzerordner ($HOME) – das funktioniert, aber nicht bei .NET-Methoden. Sicherer: Join-Path -Path $HOME -ChildPath ..."
                                                   : "~ means your home folder ($HOME) – it works in cmdlets but not in .NET methods. Safer: Join-Path -Path $HOME -ChildPath ...");

        if (RegistryNoColon.IsMatch(raw))
        {
            a.Kind = "Registry";
            var fixedPath = Regex.Replace(raw, @"^(HK\w+)\\", "$1:\\");
            a.Problems.Add(de ? $"Für PowerShell fehlt der Doppelpunkt nach dem Laufwerk: {fixedPath}" : $"PowerShell needs a colon after the drive: {fixedPath}");
            raw = fixedPath;
        }
        else if (RegistryLong.IsMatch(raw))
        {
            a.Kind = "Registry";
            a.Problems.Add(de ? "So schreibt regedit den Pfad. PowerShell braucht Registry::" + raw + " oder die Kurzform mit Laufwerk (HKCU:\\…, HKLM:\\…)."
                              : "That is regedit notation. PowerShell needs Registry::" + raw + " or the drive form (HKCU:\\…, HKLM:\\…).");
        }
        if (Regex.IsMatch(raw, @"^(HKLM|HKCU|HKCR|HKU|HKCC):", RegexOptions.IgnoreCase) || raw.StartsWith("Registry::", StringComparison.OrdinalIgnoreCase))
        {
            a.Kind = "Registry";
            a.IsAbsolute = true;
            a.Drive = raw.Split(':')[0];
            a.Leaf = raw.TrimEnd('\\').Split('\\').Last();
            a.Snippets.Add($"Test-Path -Path '{raw}'");
            a.Snippets.Add($"Get-ItemProperty -Path '{raw}'");
            a.Snippets.Add($"Get-ItemPropertyValue -Path '{raw}' -Name <Wertname>");
            return a;
        }
        foreach (var (prefix, kind) in new[] { ("Env:", "Environment"), ("Cert:", "Certificate"), ("Variable:", "Variable"), ("Function:", "Function"), ("Alias:", "Alias") })
        {
            if (raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                a.Kind = kind; a.IsAbsolute = true; a.Drive = prefix.TrimEnd(':');
                a.Snippets.Add($"Get-ChildItem -Path '{raw}'");
                return a;
            }
        }
        if (Regex.IsMatch(raw, @"^[a-z][a-z0-9+.-]*://", RegexOptions.IgnoreCase))
        {
            a.Kind = "Url";
            a.Problems.Add(de ? "Das ist eine Internetadresse, kein Dateipfad. Dafür gibt es Invoke-WebRequest (dieses Programm lädt nichts herunter)."
                              : "That is a web address, not a file path (this program never downloads anything).");
            return a;
        }

        if (raw.StartsWith(@"\\")) { a.Kind = "UNC"; a.IsAbsolute = true; }
        else if (Regex.IsMatch(raw, @"^[A-Za-z]:[\\/]")) { a.IsAbsolute = true; a.Drive = raw[..1].ToUpperInvariant(); }
        else if (Regex.IsMatch(raw, @"^[A-Za-z]:[^\\/]"))
        {
            a.Drive = raw[..1].ToUpperInvariant();
            a.Problems.Add(de ? $"„{raw[..2]}“ ohne Backslash ist relativ zum aktuellen Ordner auf Laufwerk {a.Drive}: – gemeint ist fast immer {raw[..2]}\\{raw[2..]}"
                              : $"\"{raw[..2]}\" without a backslash is relative to the current folder of drive {a.Drive}: – you almost always mean {raw[..2]}\\{raw[2..]}");
        }
        else if (raw.StartsWith('/') && !OperatingSystem.IsWindows()) a.IsAbsolute = true;
        else if (raw.StartsWith('\\') || raw.StartsWith('/'))
            a.Problems.Add(de ? "Ein Pfad, der mit \\ beginnt, bezieht sich auf die Wurzel des AKTUELLEN Laufwerks. Gib besser das Laufwerk an (C:\\…)."
                              : "A path starting with \\ refers to the root of the CURRENT drive. Better include the drive (C:\\…).");

        if (!a.IsAbsolute)
            a.Problems.Add(de ? "Relativer Pfad: Er hängt davon ab, in welchem Ordner das Skript gestartet wird (Get-Location), nicht davon, wo das Skript liegt. Für Dateien neben dem Skript: Join-Path -Path $PSScriptRoot -ChildPath '" + raw + "'"
                              : "Relative path: it depends on the folder the script is started from (Get-Location), not where the script is. For files next to the script: Join-Path -Path $PSScriptRoot -ChildPath '" + raw + "'");

        a.HasWildcards = raw.IndexOfAny(new[] { '*', '?' }) >= 0 || (raw.Contains('[') && raw.Contains(']'));
        if (raw.Contains('[') && raw.Contains(']'))
            a.Problems.Add(de ? "Eckige Klammern [ ] sind bei -Path Platzhalter! Für Dateinamen mit [ ] verwende -LiteralPath."
                              : "Square brackets [ ] are wildcards for -Path! For file names containing [ ] use -LiteralPath.");
        if (raw.IndexOfAny(new[] { '<', '>', '|', '"' }) >= 0)
            a.Problems.Add(de ? "Die Zeichen < > | \" sind in Windows-Dateinamen nicht erlaubt." : "The characters < > | \" are not allowed in Windows file names.");
        if (Regex.IsMatch(raw, @"[^\\/]\\\\") ) a.Problems.Add(de ? "Doppelter Backslash im Pfad – entsteht oft, wenn Pfade mit + zusammengesetzt werden. Join-Path vermeidet das." : "Double backslash – often caused by joining paths with +. Join-Path avoids that.");

        try
        {
            var norm = raw.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
            var trimmed = norm.TrimEnd(Path.DirectorySeparatorChar);
            a.Leaf = Path.GetFileName(trimmed);
            a.Extension = Path.GetExtension(trimmed) is { Length: > 0 } e ? e : null;
            a.Parent = Path.GetDirectoryName(trimmed);
            if (!a.HasWildcards && a.Kind is "FileSystem" or "UNC" && (a.IsAbsolute || baseDirectory != null))
            {
                var full = a.IsAbsolute ? Path.GetFullPath(norm) : Path.GetFullPath(Path.Combine(baseDirectory!, norm));
                a.FullPath = full;
                a.IsDirectory = Directory.Exists(full);
                a.Exists = a.IsDirectory == true || File.Exists(full);
                if (a.Exists == false && OperatingSystem.IsWindows() && Regex.IsMatch(raw, @"^[A-Za-z]:\\Users\\[^\\]+\\(Desktop|Documents|Pictures|Downloads)", RegexOptions.IgnoreCase))
                    a.Problems.Add(de ? "Benutzerordner können umgeleitet sein (z. B. OneDrive, deutsche Namen wie „Bilder“). Sicherer: [Environment]::GetFolderPath('MyPictures') bzw. 'Desktop', 'MyDocuments'."
                                      : "User folders may be redirected (e.g. OneDrive). Safer: [Environment]::GetFolderPath('MyPictures'), 'Desktop', 'MyDocuments'.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            a.Problems.Add((de ? "Ungültiger Pfad: " : "Invalid path: ") + ex.Message);
        }

        var q = raw.Contains('\'') ? "\"" + raw + "\"" : "'" + raw + "'";
        a.Snippets.Add($"Test-Path -Path {q}" + (a.Extension == null ? " -PathType Container" : " -PathType Leaf"));
        if (a.Parent != null && a.Leaf != null)
            a.Snippets.Add($"Join-Path -Path '{a.Parent.Replace(Path.DirectorySeparatorChar, '\\')}' -ChildPath '{a.Leaf}'");
        if (!a.IsAbsolute) a.Snippets.Add($"Join-Path -Path $PSScriptRoot -ChildPath '{raw}'");
        a.Snippets.Add(a.HasWildcards ? $"Get-ChildItem -Path {q}" : $"Get-Item -LiteralPath {q}");
        if (a.Leaf != null) a.Snippets.Add($"Split-Path -Path {q} -Leaf    # {a.Leaf}");
        return a;
    }
}
