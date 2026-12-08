using System.Text;

namespace PSDebugger.Core.IO;

/// <summary>Encodings a PowerShell script file can have.</summary>
public enum ScriptEncoding { Utf8Bom, Utf8, Utf16LE, Utf16BE, Ansi }

/// <summary>A loaded script text plus the information needed to save it back unchanged.</summary>
public sealed record ScriptDocument(string Text, ScriptEncoding Encoding, string NewLine, string? Path)
{
    public string EncodingDisplayName => Encoding switch
    {
        ScriptEncoding.Utf8Bom => "UTF-8 (BOM)",
        ScriptEncoding.Utf8 => "UTF-8",
        ScriptEncoding.Utf16LE => "UTF-16 LE",
        ScriptEncoding.Utf16BE => "UTF-16 BE",
        _ => "ANSI (" + ScriptFile.AnsiEncoding.WebName + ")"
    };
}

public sealed class ScriptFileException : Exception
{
    public ScriptFileException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Reads and writes scripts with correct encoding handling. Windows PowerShell 5.1 reads files
/// without BOM as ANSI (Windows-1252 on German systems), so files without BOM that are not
/// valid UTF-8 are treated as ANSI; valid UTF-8 without BOM is kept as UTF-8.
/// </summary>
public static class ScriptFile
{
    static ScriptFile()
    {
        System.Text.Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Encoding AnsiEncoding
    {
        get
        {
            try
            {
                int cp = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
                if (cp <= 0 || cp == 65001) cp = 1252;
                return Encoding.GetEncoding(cp);
            }
            catch { return Encoding.Latin1; }
        }
    }

    public static ScriptDocument Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ScriptFileException(Localization.Loc.T("file.emptyPath"));
        path = NormalizeInputPath(path);
        if (!File.Exists(path))
        {
            if (Directory.Exists(path)) throw new ScriptFileException(Localization.Loc.T("file.isDirectory", path));
            throw new ScriptFileException(Localization.Loc.T("file.notFound", path));
        }
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (UnauthorizedAccessException ex) { throw new ScriptFileException(Localization.Loc.T("file.accessDenied", path), ex); }
        catch (IOException ex) { throw new ScriptFileException(Localization.Loc.T("file.readError", path, ex.Message), ex); }
        var doc = Decode(bytes);
        return doc with { Path = Path.GetFullPath(path) };
    }

    public static ScriptDocument Decode(byte[] bytes)
    {
        ScriptEncoding enc;
        string text;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            enc = ScriptEncoding.Utf8Bom;
            text = new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            enc = ScriptEncoding.Utf16LE;
            text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            enc = ScriptEncoding.Utf16BE;
            text = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (LooksLikeUtf16LeWithoutBom(bytes))
        {
            enc = ScriptEncoding.Utf16LE;
            text = Encoding.Unicode.GetString(bytes);
        }
        else
        {
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes);
                enc = ScriptEncoding.Utf8;
            }
            catch (DecoderFallbackException)
            {
                text = AnsiEncoding.GetString(bytes);
                enc = ScriptEncoding.Ansi;
            }
        }
        if (text.IndexOf('\0') >= 0) throw new ScriptFileException(Localization.Loc.T("file.binary"));
        string nl = text.Contains("\r\n") ? "\r\n" : text.Contains('\n') ? "\n" : "\r\n";
        return new ScriptDocument(text, enc, nl, null);
    }

    private static bool LooksLikeUtf16LeWithoutBom(byte[] b)
    {
        if (b.Length < 8 || b.Length % 2 != 0) return false;
        int zeros = 0, n = Math.Min(b.Length, 400);
        for (int i = 1; i < n; i += 2) if (b[i] == 0) zeros++;
        return zeros > n / 2 * 0.8;
    }

    public static byte[] Encode(string text, ScriptEncoding encoding)
    {
        return encoding switch
        {
            ScriptEncoding.Utf8Bom => Concat(new byte[] { 0xEF, 0xBB, 0xBF }, new UTF8Encoding(false).GetBytes(text)),
            ScriptEncoding.Utf8 => new UTF8Encoding(false).GetBytes(text),
            ScriptEncoding.Utf16LE => Concat(new byte[] { 0xFF, 0xFE }, Encoding.Unicode.GetBytes(text)),
            ScriptEncoding.Utf16BE => Concat(new byte[] { 0xFE, 0xFF }, Encoding.BigEndianUnicode.GetBytes(text)),
            _ => AnsiEncoding.GetBytes(text)
        };
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var r = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, r, 0, a.Length);
        Buffer.BlockCopy(b, 0, r, a.Length, b.Length);
        return r;
    }

    /// <summary>True if the text contains characters the ANSI code page cannot represent.</summary>
    public static bool NeedsUnicode(string text)
    {
        var ansi = AnsiEncoding;
        return ansi.GetString(ansi.GetBytes(text)) != text;
    }

    /// <summary>
    /// Saves atomically (temp file + replace) so that a crash never leaves a half-written script.
    /// ANSI files that now contain non-ANSI characters are upgraded to UTF-8 with BOM.
    /// </summary>
    public static ScriptEncoding Save(string path, string text, ScriptEncoding encoding)
    {
        if (encoding == ScriptEncoding.Ansi && NeedsUnicode(text)) encoding = ScriptEncoding.Utf8Bom;
        var full = Path.GetFullPath(NormalizeInputPath(path));
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            File.WriteAllBytes(tmp, Encode(text, encoding));
            if (File.Exists(full)) File.Replace(tmp, full, null, true);
            else File.Move(tmp, full);
        }
        catch (UnauthorizedAccessException ex)
        {
            TryDelete(tmp);
            throw new ScriptFileException(Localization.Loc.T("file.writeDenied", full), ex);
        }
        catch (IOException ex)
        {
            TryDelete(tmp);
            // File.Replace is not supported on every file system (e.g. some network/USB shares)
            try { File.WriteAllBytes(full, Encode(text, encoding)); }
            catch (Exception ex2) { throw new ScriptFileException(Localization.Loc.T("file.writeError", full, ex2.Message), ex); }
        }
        return encoding;
    }

    private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

    /// <summary>
    /// Cleans a path typed or dropped into a console: surrounding quotes (also typographic ones),
    /// whitespace, a leading '&amp; ' (PowerShell console drag and drop) and file:// URIs.
    /// </summary>
    public static string NormalizeInputPath(string input)
    {
        var s = (input ?? "").Trim();
        if (s.StartsWith("& ")) s = s[2..].Trim();
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'') || (s[0] == '“' && s[^1] == '”') || (s[0] == '„' && s[^1] == '“')))
            s = s[1..^1];
        s = s.Trim();
        if (s.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
        {
            try { s = new Uri(s).LocalPath; } catch { }
        }
        return s;
    }
}
