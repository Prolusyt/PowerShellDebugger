using System.Text;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;

namespace PSDebugger.Cli;

/// <summary>
/// Console output with the agreed colors: red = errors, yellow = warnings, green = success,
/// cyan = explanations/information, gray = details. Colors are off when output is redirected,
/// with --no-color or when NO_COLOR is set.
/// </summary>
internal static class Ui
{
    public static bool Color { get; set; } = !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("NO_COLOR") == null;
    private static readonly object Sync = new();

    public static void Init()
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            if (!Console.IsInputRedirected) Console.InputEncoding = new UTF8Encoding(false);
        }
        catch { /* some hosts do not allow it */ }
    }

    public static void Write(string text, ConsoleColor? color = null, ConsoleColor? background = null)
    {
        lock (Sync)
        {
            if (Color && (color != null || background != null))
            {
                var old = Console.ForegroundColor;
                var oldBg = Console.BackgroundColor;
                if (color != null) Console.ForegroundColor = color.Value;
                if (background != null) Console.BackgroundColor = background.Value;
                // a background ends with the text, not with the rest of the line: write the line break uncoloured
                var body = background != null ? text.TrimEnd('\r', '\n') : text;
                Console.Write(body);
                Console.ForegroundColor = old;
                Console.BackgroundColor = oldBg;
                if (body.Length < text.Length) Console.Write(text[body.Length..]);
            }
            else Console.Write(text);
        }
    }

    public static void Line(string text = "", ConsoleColor? color = null) => Write(text + Environment.NewLine, color);
    public static void Error(string text) => Line(text, ConsoleColor.Red);
    public static void Warn(string text) => Line(text, ConsoleColor.Yellow);
    public static void Ok(string text) => Line(text, ConsoleColor.Green);
    public static void Info(string text) => Line(text, ConsoleColor.Cyan);
    public static void Detail(string text) => Line(text, ConsoleColor.Gray);
    public static void Title(string text)
    {
        Line();
        Line(text, ConsoleColor.White);
        Line(new string('─', Math.Min(Math.Max(text.Length, 20), 78)), ConsoleColor.DarkGray);
    }

    /// <summary>Reads one line; null at end of input (Ctrl+Z / Ctrl+D or redirected input ended).</summary>
    public static string? Prompt(string prompt, ConsoleColor color = ConsoleColor.White)
    {
        Write(prompt, color);
        var line = Console.ReadLine();
        // with redirected input nothing is echoed: keep the transcript readable
        if (Console.IsInputRedirected && prompt.Length > 0) Console.WriteLine(line ?? "");
        return line;
    }

    public static bool Confirm(string question, bool defaultYes = false)
    {
        var yes = Loc.Pick("j", "y");
        var hint = defaultYes ? $" [{yes.ToUpperInvariant()}/n] " : $" [{yes}/N] ";
        var a = Prompt(question + hint, ConsoleColor.Yellow);
        if (string.IsNullOrWhiteSpace(a)) return defaultYes;
        a = a.Trim().ToLowerInvariant();
        return a is "j" or "ja" or "y" or "yes";
    }

    public static string ReadSecret(string prompt)
    {
        Write(prompt + ": ", ConsoleColor.White);
        if (Console.IsInputRedirected) return Console.ReadLine() ?? "";
        var sb = new StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) { Console.WriteLine(); break; }
            if (k.Key == ConsoleKey.Backspace) { if (sb.Length > 0) { sb.Length--; Console.Write("\b \b"); } continue; }
            if (k.KeyChar != '\0') { sb.Append(k.KeyChar); Console.Write('*'); }
        }
        return sb.ToString();
    }

    public const string EndMarker = "###ENDE###";
    public const string EndMarkerEn = "###END###";

    /// <summary>
    /// Safe paste mode: lines are collected as plain text and NEVER executed. Input ends with a
    /// line containing only ###ENDE### (or ###END###), or with Ctrl+Z+Enter (Windows) / Ctrl+D.
    /// </summary>
    public static string? ReadPastedCode()
    {
        Info(Loc.Pick(
            $"Füge jetzt deinen PowerShell-Code ein (Rechtsklick oder Strg+V). Der Code wird NICHT ausgeführt.\nBeende die Eingabe mit einer eigenen Zeile:  {EndMarker}   (oder Strg+Z und Enter)",
            $"Paste your PowerShell code now (right-click or Ctrl+V). The code is NOT executed.\nFinish with a line containing only:  {EndMarkerEn}   (or Ctrl+Z and Enter)"));
        var sb = new StringBuilder();
        int lines = 0;
        while (true)
        {
            var l = Console.ReadLine();
            if (l == null) break;
            var t = l.Trim();
            if (t.Equals(EndMarker, StringComparison.OrdinalIgnoreCase) || t.Equals(EndMarkerEn, StringComparison.OrdinalIgnoreCase)) break;
            sb.Append(l).Append('\n');
            lines++;
            if (lines > 200_000) { Warn(Loc.Pick("Sehr lange Eingabe – abgeschnitten.", "Very long input – truncated.")); break; }
        }
        if (lines == 0) return null;
        Ok(Loc.Pick($"{lines} Zeilen übernommen.", $"{lines} lines received."));
        return sb.ToString();
    }

    /// <summary>Asks for a path; accepts drag and drop (quotes, "& '...'", spaces, Unicode).</summary>
    public static string? ReadPath(string prompt)
    {
        var raw = Prompt(prompt);
        if (raw == null) return null;
        var p = ScriptFile.NormalizeInputPath(raw);
        return p.Length == 0 ? null : p;
    }

    public static void Rule() => Line(new string('─', 78), ConsoleColor.DarkGray);
}
