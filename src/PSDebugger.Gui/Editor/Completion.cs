using System.Text.RegularExpressions;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Gui.Editor;

public sealed class CompletionItem : ICompletionData
{
    public CompletionItem(string text, string? description, double priority = 0, string? insert = null, string? display = null)
    {
        Text = text; Description = description; Priority = priority; _insert = insert ?? text; _display = display;
    }
    private readonly string _insert;
    private readonly string? _display;
    public ImageSource? Image => null;
    public string Text { get; }
    /// <summary>What the list shows, e.g. "gps  →  Get-Process" for an alias.</summary>
    public object Content => _display ?? Text;
    /// <summary>The text inserted when the item is chosen.</summary>
    public string InsertText => _insert;
    public object? Description { get; }
    public double Priority { get; }
    /// <summary>The command whose documentation F1 / Ctrl+Q show while this item is selected.</summary>
    public string? DocCommand { get; init; }
    /// <summary>Runs after the text was inserted (e.g. show the values of a parameter next).</summary>
    public Action<TextArea>? AfterInsert { get; init; }
    /// <summary>Instead of inserting text (the "examples & documentation" entry).</summary>
    public Action? Instead { get; init; }
    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        if (Instead != null) { Instead(); return; }
        textArea.Document.Replace(completionSegment, _insert);
        AfterInsert?.Invoke(textArea);
    }
}

/// <summary>A live template in the completion list: choosing it inserts the expanded template.</summary>
public sealed class TemplateCompletionItem : ICompletionData
{
    private readonly ScriptEditor _editor;
    public TemplateCompletionItem(ScriptEditor editor, PSDebugger.Core.Editing.LiveTemplate template, double priority = -1)
    {
        _editor = editor; Template = template; Priority = priority;
    }
    public PSDebugger.Core.Editing.LiveTemplate Template { get; }
    public ImageSource? Image => null;
    public string Text => Template.Abbreviation;
    public object Content => Template.Abbreviation + "  —  " + Template.Description;
    public object? Description => Template.Body.Replace("$END$", "").Replace("$SELECTION$", "");
    public double Priority { get; }
    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        => _editor.InsertTemplate(Template, completionSegment.Offset, completionSegment.Length);
}

/// <summary>Command, parameter and variable completion from the local offline metadata (nothing is executed).</summary>
public static class CompletionProvider
{
    private static readonly Regex CommandBefore = new(@"(?:^|[|;({]\s*|^\s*)([A-Za-z]+-[A-Za-z0-9]+|[A-Za-z%?]{1,12})\b[^|;{}]*$", RegexOptions.Compiled);
    private static readonly Regex VariableDef = new(@"\$(?:script:|global:)?([A-Za-z_][\w]*)", RegexOptions.Compiled);

    public enum Kind { None, Command, Parameter, Variable }

    /// <summary>Decides what to complete at <paramref name="caret"/>; returns the start offset of the word being typed.</summary>
    public static (Kind kind, int start, string? command) Context(TextDocument doc, int caret)
    {
        var line = doc.GetLineByOffset(caret);
        var before = doc.GetText(line.Offset, caret - line.Offset);
        if (InsideStringOrComment(before)) return (Kind.None, caret, null);
        int ws = before.Length;
        while (ws > 0 && (char.IsLetterOrDigit(before[ws - 1]) || before[ws - 1] is '-' or '_' or '$' or ':')) ws--;
        var word = before[ws..];
        if (word.StartsWith('$')) return (Kind.Variable, line.Offset + ws, null);
        if (word.StartsWith('-') && (ws == 0 || char.IsWhiteSpace(before[ws - 1])))
        {
            var m = CommandBefore.Match(before[..ws]);
            if (m.Success) return (Kind.Parameter, line.Offset + ws, m.Groups[1].Value);
            return (Kind.None, caret, null);
        }
        var head = before[..ws].TrimEnd();
        bool commandPosition = head.Length == 0 || head.EndsWith('|') || head.EndsWith('(') || head.EndsWith('{') || head.EndsWith(';') || head.EndsWith('=');
        if (commandPosition && word.Length > 0 && char.IsLetter(word[0])) return (Kind.Command, line.Offset + ws, null);
        return (Kind.None, caret, null);
    }

    public static IEnumerable<CompletionItem> Commands(CommandDatabase db)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in db.All(CommandDatabase.V51).Concat(db.All(CommandDatabase.V7)))
        {
            if (!seen.Add(c.Name) || c.Name.Contains('\\')) continue;
            // verb-noun commands first: they are what School Mode recommends
            yield return new CompletionItem(c.Name, c.Synopsis ?? c.Module, c.Name.Contains('-') ? 1 : 0);
        }
        // aliases (short forms) such as gps, gsv, select, ls: typing "gsv" offers the alias itself and the full name
        foreach (var e in PSDebugger.Core.Editing.ShortForms.List(null, db))
        {
            if (!seen.Add("alias:" + e.Alias) || e.Command.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            var desc = PSDebugger.Core.Localization.Loc.Pick($"Alias (Kurzform) für {e.Command}", $"Alias (short form) of {e.Command}")
                + (string.IsNullOrEmpty(e.Synopsis) ? "" : "\n" + e.Synopsis);
            yield return new CompletionItem(e.Alias, desc, 0.5, display: e.Alias + "  →  " + e.Command);
            yield return new CompletionItem(e.Alias, desc, 0.4, insert: e.Command,
                display: e.Alias + "  ⇒  " + PSDebugger.Core.Localization.Loc.Pick("ausschreiben: ", "write out: ") + e.Command);
        }
    }

    public static IEnumerable<CompletionItem> Parameters(CommandDatabase db, string command)
    {
        var meta = db.Get(command) ?? db.Get(command, CommandDatabase.V7);
        if (meta == null) yield break;
        if (meta.AliasOf != null) meta = db.Get(meta.AliasOf) ?? db.Get(meta.AliasOf, CommandDatabase.V7) ?? meta;
        foreach (var p in meta.Parameters ?? new List<ParameterMeta>())
        {
            var type = p.Switch ? "Switch" : ShortType(p.Type);
            var desc = $"[{type}]{(p.Mandatory ? " *" : "")} {p.Description}".Trim();
            yield return new CompletionItem("-" + p.Name, desc, p.Mandatory ? 2 : 1);
            // parameter aliases (-s for -Recurse, -ea for -ErrorAction …) complete to the full name
            foreach (var a in p.Aliases.Where(a => !a.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
                yield return new CompletionItem("-" + a, "Alias → -" + p.Name + "\n" + desc, 0, insert: "-" + p.Name, display: "-" + a + "  →  -" + p.Name);
        }
        foreach (var p in CommandDatabase.CommonParameters)
            yield return new CompletionItem("-" + p.Name, p.Description, 0);
    }

    /// <summary>The script's own variables first, then the built-in ones ($PID, $HOME, $env:USERNAME …) with a short explanation.</summary>
    public static IEnumerable<CompletionItem> Variables(string text)
    {
        var builtIn = PSDebugger.Core.Editing.BuiltInVariables.All.ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase);
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in VariableDef.Matches(text.Length > 300_000 ? text[..300_000] : text))
            if (!builtIn.ContainsKey(m.Groups[1].Value)) own.Add(m.Groups[1].Value);
        foreach (var n in own.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            yield return new CompletionItem("$" + n, null, 2);
        foreach (var v in PSDebugger.Core.Editing.BuiltInVariables.All)
            yield return new CompletionItem("$" + v.Name, v.Description, 1);
    }

    public static string ShortTypeName(string t) => ShortType(t);

    private static string ShortType(string t)
    {
        if (string.IsNullOrEmpty(t)) return "Object";
        var core = t.TrimEnd(']', '[');
        int dot = core.LastIndexOf('.');
        return (dot >= 0 ? core[(dot + 1)..] : core) + (t.EndsWith("[]") ? "[]" : "");
    }

    private static bool InsideStringOrComment(string before)
    {
        char q = '\0';
        for (int i = 0; i < before.Length; i++)
        {
            char c = before[i];
            if (q != '\0') { if (c == '`' && q == '"') { i++; continue; } if (c == q) q = '\0'; continue; }
            if (c is '\'' or '"') q = c;
            else if (c == '#') return true;
        }
        return q != '\0';
    }
}
