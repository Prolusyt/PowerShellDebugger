using System.Management.Automation.Language;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Parsing;

namespace PSDebugger.Core.Editing;

public enum SuggestKind
{
    None,
    /// <summary>A command name (start of a statement, after | ; ( { =).</summary>
    Command,
    /// <summary>A parameter name (-…).</summary>
    Parameter,
    /// <summary>The value of a parameter: -ErrorAction ▮, -Property ▮.</summary>
    ParameterValue,
    /// <summary>After a command and a space: parameters and positional values (select ▮).</summary>
    Argument,
    /// <summary>A property or method after a dot: $_.▮, $file.▮</summary>
    Member,
    Variable,
    /// <summary>A .NET type name after "[": [Ma▮ → Math.</summary>
    TypeName,
    /// <summary>A static method or property after "::": [Math]::Ro▮ → Round.</summary>
    StaticMember,
}

/// <summary>A variable of the script: its last assignment before the caret and the type that gives.</summary>
public sealed record VariableInfo(string Name, string? Type, int Line, string Assignment)
{
    public string? ShortType => Type == null ? null : Type.Contains('.') ? Type[(Type.LastIndexOf('.') + 1)..] : Type;
}

public sealed record SuggestValue(string Text, string Kind, string? Detail = null);

public sealed record SuggestContext(
    SuggestKind Kind,
    int ReplaceStart,
    string Typed,
    string? Command = null,
    string? Parameter = null,
    IReadOnlyList<string>? UsedParameters = null,
    IReadOnlyList<SuggestValue>? Values = null,
    string? InputType = null)
{
    public static readonly SuggestContext Nothing = new(SuggestKind.None, 0, "");
    public IReadOnlyList<string> Used => UsedParameters ?? Array.Empty<string>();
    public IReadOnlyList<SuggestValue> ValueList => Values ?? Array.Empty<SuggestValue>();
}

/// <summary>
/// Works out what can be typed at the caret, like the completion in IntelliJ: commands after a pipe,
/// the parameters of a command that are not used yet, the allowed values of a parameter
/// (-ErrorAction Stop, -ExecutionPolicy RemoteSigned), the properties of the objects coming down the
/// pipeline (Get-Service | Select-Object ▮ → Name, Status, …) and the members after "$_." or "$var.".
/// Only the text is parsed; nothing is run.
/// </summary>
public static class SmartCompletion
{
    /// <summary>Commands whose -Property (or first positional argument) takes property names of the input objects.</summary>
    private static readonly Dictionary<string, string[]> PropertyParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Select-Object"] = new[] { "Property", "ExpandProperty", "ExcludeProperty" },
        ["Sort-Object"] = new[] { "Property" },
        ["Where-Object"] = new[] { "Property" },
        ["Group-Object"] = new[] { "Property" },
        ["Measure-Object"] = new[] { "Property" },
        ["Format-Table"] = new[] { "Property", "GroupBy" },
        ["Format-List"] = new[] { "Property", "GroupBy" },
        ["Format-Wide"] = new[] { "Property", "GroupBy" },
        ["ForEach-Object"] = new[] { "MemberName" },
        ["Export-Csv"] = Array.Empty<string>(),
        ["ConvertTo-Html"] = new[] { "Property" },
        ["Compare-Object"] = new[] { "Property" },
        ["Out-GridView"] = Array.Empty<string>(),
    };

    /// <summary>Commands that usually come after a pipe – shown first after "| ".</summary>
    public static readonly string[] PipelineCommands =
    {
        "Where-Object", "Select-Object", "Sort-Object", "ForEach-Object", "Group-Object", "Measure-Object",
        "Format-Table", "Format-List", "Export-Csv", "Out-File", "ConvertTo-Json", "ConvertTo-Csv", "Out-GridView",
        "Select-String", "Tee-Object", "Get-Member", "Out-String", "Stop-Process", "Stop-Service", "Remove-Item", "Copy-Item", "Move-Item",
    };

    /// <summary>"Name, Path, " at the end of the text before the caret (names, wildcards or quoted strings).</summary>
    private static readonly System.Text.RegularExpressions.Regex ListBefore = new(
        @"(?<=[\s=])(?:(?:[A-Za-z_*][\w.*-]*|'[^']*'|""[^""]*"")\s*,\s*)+$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>"[Math]::Ro" at the end of the text before the caret.</summary>
    private static readonly System.Text.RegularExpressions.Regex StaticBefore = new(
        @"\[([A-Za-z_][\w.]*)\]::(\w*)$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>True if the "[" at <paramref name="at"/> starts a type ([int], [Math]) rather than an index ($a[0]).</summary>
    private static bool IsTypeBracket(string before, int at)
    {
        if (at == 0) return true;
        char p = before[at - 1];
        return !(char.IsLetterOrDigit(p) || p is '_' or '$' or ')' or '}' or '\'' or '"');
    }

    public static SuggestContext Analyze(string text, int caret, CommandDatabase? db = null)
    {
        db ??= CommandDatabase.Default;
        if (caret < 0 || caret > text.Length) return SuggestContext.Nothing;
        int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var before = text[lineStart..caret];
        if (InsideStringOrComment(before)) return SuggestContext.Nothing;

        // [Math]::▮ : static methods and properties of the type
        var stat = StaticBefore.Match(before);
        if (stat.Success)
        {
            var typeName = stat.Groups[1].Value;
            var members = DotNetTypes.StaticMembers(typeName);
            if (members.Count == 0) return SuggestContext.Nothing;
            var vals = members.Select(m => new SuggestValue(m.Name, m.IsMethod ? "method" : "property", m.Description(typeName))).ToList();
            return new SuggestContext(SuggestKind.StaticMember, caret - stat.Groups[2].Length, stat.Groups[2].Value, typeName, Values: vals, InputType: typeName);
        }

        // [Ma▮ : a type name (not an index such as $a[0])
        int ts = before.Length;
        while (ts > 0 && (char.IsLetterOrDigit(before[ts - 1]) || before[ts - 1] is '.' or '_')) ts--;
        if (ts > 0 && before[ts - 1] == '[' && (ts == before.Length || char.IsLetter(before[ts])) && IsTypeBracket(before, ts - 1))
        {
            var typed = before[ts..];
            var vals = DotNetTypes.Common.Select(t => new SuggestValue(t.Name, "type", t.Description)).ToList();
            return new SuggestContext(SuggestKind.TypeName, lineStart + ts, typed, Values: vals);
        }

        // the word being typed
        int ws = before.Length;
        while (ws > 0 && (char.IsLetterOrDigit(before[ws - 1]) || before[ws - 1] is '-' or '_' or '$' or ':' or '?' or '%')) ws--;
        var word = before[ws..];
        int wordStart = lineStart + ws;

        // $x.▮ / $_.Na▮ : members
        if (ws > 0 && before[ws - 1] == '.' && !word.StartsWith('$') && !word.StartsWith('-'))
        {
            int dot = lineStart + ws - 1;
            if (dot > 0 && (char.IsLetterOrDigit(text[dot - 1]) || text[dot - 1] is '_' or ')' or ']'))
                return MemberContext(text, dot, wordStart, word);
            return SuggestContext.Nothing;
        }
        if (word.StartsWith('$')) return new SuggestContext(SuggestKind.Variable, wordStart, word);

        // a list after a parameter: "select Name, Path, ▮" → the same values as for the first entry,
        // without the ones already in the list
        var list = ListBefore.Match(before[..ws]);
        if (list.Success && !word.StartsWith('-'))
        {
            int listStart = lineStart + list.Index;
            var shortened = text[..listStart] + word + text[caret..];
            var inner = Analyze(shortened, listStart + word.Length, db);
            if (inner.Kind is SuggestKind.Argument or SuggestKind.ParameterValue)
            {
                var inList = new HashSet<string>(list.Value.Split(',').Select(x => x.Trim().Trim('\'', '"')).Where(x => x.Length > 0), StringComparer.OrdinalIgnoreCase);
                return inner with { ReplaceStart = wordStart, Values = inner.ValueList.Where(v => !inList.Contains(v.Text)).ToList() };
            }
            return inner with { ReplaceStart = wordStart };
        }

        var head = before[..ws].TrimEnd();
        bool commandPosition = head.Length == 0 || head.EndsWith('|') || head.EndsWith('(') || head.EndsWith('{') || head.EndsWith(';') || head.EndsWith('=')
                               || head.EndsWith("&&") || head.EndsWith('&');
        if (commandPosition && !word.StartsWith('-'))
        {
            if (word.Length == 0 && head.Length == 0) return SuggestContext.Nothing; // empty line: nothing to suggest by itself
            return new SuggestContext(SuggestKind.Command, wordStart, word);
        }
        if (word.Length > 0 && !word.StartsWith('-') && !char.IsLetter(word[0])) return SuggestContext.Nothing;
        if (word.StartsWith('-') && ws > 0 && !char.IsWhiteSpace(before[ws - 1])) return SuggestContext.Nothing;

        // inside a command: which one, what is already there?
        var parsed = ParsePrefix(text, wordStart);
        if (parsed == null) return SuggestContext.Nothing;
        var (script, ctx) = parsed.Value;
        int anchor = LastNonSpace(text, wordStart);
        var cmd = script.Ast.FindAll(a => a is CommandAst c && c.Extent.StartOffset <= anchor && c.Extent.EndOffset >= anchor, true)
            .Cast<CommandAst>().OrderByDescending(c => c.Extent.StartOffset).FirstOrDefault();
        if (cmd == null) return SuggestContext.Nothing;
        var name = cmd.GetCommandName();
        if (string.IsNullOrEmpty(name) || cmd.CommandElements[0].Extent.EndOffset > wordStart) return SuggestContext.Nothing;
        var meta = db.Get(name) ?? db.Get(name, CommandDatabase.V7);
        if (meta?.AliasOf != null) meta = db.Get(meta.AliasOf) ?? db.Get(meta.AliasOf, CommandDatabase.V7) ?? meta;
        var canonical = meta?.Name ?? name;

        var elements = cmd.CommandElements.Skip(1).Where(e => e.Extent.EndOffset <= wordStart).ToList();
        var used = elements.OfType<CommandParameterAst>().Select(p => ResolveParameterName(meta, p.ParameterName)).ToList();
        var input = InputType(ctx, cmd);

        if (word.StartsWith('-'))
            return new SuggestContext(SuggestKind.Parameter, wordStart, word, canonical, UsedParameters: used, InputType: input?.DisplayName);

        // -Parameter ▮  → its values
        if (elements.LastOrDefault() is CommandParameterAst last && last.Argument == null && meta != null)
        {
            var pm = ParameterMeta(meta, last.ParameterName);
            if (pm != null && !pm.Switch)
            {
                var values = ValuesFor(canonical, pm, input);
                return new SuggestContext(SuggestKind.ParameterValue, wordStart, word, canonical, pm.Name, used, values, input?.DisplayName);
            }
        }

        // command ▮ → parameters + values for the next positional parameter
        int positional = 0;
        for (int k = 0; k < elements.Count; k++)
        {
            if (elements[k] is CommandParameterAst cp)
            {
                if (cp.Argument == null && !IsSwitch(meta, cp.ParameterName) && k + 1 < elements.Count) k++; // its value
                continue;
            }
            positional++;
        }
        var next = meta?.Parameters?.Where(p => p.Positions.Contains(positional) && !used.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).OrderBy(p => p.Mandatory ? 0 : 1).FirstOrDefault();
        var argValues = next != null ? ValuesFor(canonical, next, input) : new List<SuggestValue>();
        return new SuggestContext(SuggestKind.Argument, wordStart, word, canonical, next?.Name, used, argValues, input?.DisplayName);
    }

    /// <summary>Allowed values of a parameter: property names, ValidateSet / enum values, $true/$false.</summary>
    public static List<SuggestValue> ValuesFor(string command, ParameterMeta p, InferredType? input)
    {
        var list = new List<SuggestValue>();
        if (PropertyParameters.TryGetValue(command, out var props) && props.Contains(p.Name, StringComparer.OrdinalIgnoreCase) && input != null)
            foreach (var name in input.PropertyNames.Distinct(StringComparer.OrdinalIgnoreCase))
                list.Add(new SuggestValue(name, "property", input.DisplayName));
        foreach (var v in p.Values)
            list.Add(new SuggestValue(v, "value", p.Type));
        // enum types without a documented value list (e.g. -ForegroundColor: Red, Green …)
        if (p.Values.Count == 0)
            foreach (var v in DotNetTypes.EnumValues(p.Type))
                list.Add(new SuggestValue(v, "value", p.Type));
        if (p.Type is "System.Boolean" or "Boolean" or "bool")
        {
            list.Add(new SuggestValue("$true", "value", "Boolean"));
            list.Add(new SuggestValue("$false", "value", "Boolean"));
        }
        return list;
    }

    // ------------------------------------------------------------------ members

    private static SuggestContext MemberContext(string text, int dot, int wordStart, string word)
    {
        var parsed = ParsePrefix(text, dot);
        if (parsed == null) return SuggestContext.Nothing;
        var (script, ctx) = parsed.Value;
        var target = script.Ast.FindAll(a => a is ExpressionAst e && e.Extent.EndOffset == dot, true)
            .Cast<ExpressionAst>().OrderBy(e => e.Extent.EndOffset - e.Extent.StartOffset).FirstOrDefault();
        if (target == null) return SuggestContext.Nothing;
        InferredType? type = null;
        try
        {
            type = target is VariableExpressionAst v && (v.VariablePath.UserPath is "_" or "PSItem")
                ? ctx.Types.DollarUnderscoreType(v)
                : target is VariableExpressionAst ve ? ctx.Types.OfVariable(ve) : ctx.Types.OfExpression(target);
        }
        catch { /* best effort */ }
        if (type == null) return new SuggestContext(SuggestKind.Member, wordStart, word, Values: Array.Empty<SuggestValue>());
        var values = new List<SuggestValue>();
        foreach (var p in type.PropertyNames.Distinct(StringComparer.OrdinalIgnoreCase)) values.Add(new SuggestValue(p, "property", type.DisplayName));
        if (type.Selected == null && type.Members != null)
            foreach (var m in type.Members.Methods.Distinct(StringComparer.OrdinalIgnoreCase)) values.Add(new SuggestValue(m, "method", type.DisplayName));
        return new SuggestContext(SuggestKind.Member, wordStart, word, Values: values, InputType: type.DisplayName);
    }

    // ------------------------------------------------------------------ own variables

    /// <summary>
    /// The variables the script assigns before <paramref name="end"/>, with the type of the last assignment
    /// ($radius = 6.66 → Double, $umfang = 2*$pi*$radius → Double) and where that was.
    /// </summary>
    public static Dictionary<string, VariableInfo> VariableInfos(string text, int end)
    {
        var result = new Dictionary<string, VariableInfo>(StringComparer.OrdinalIgnoreCase);
        end = Math.Clamp(end, 0, text.Length);
        var parsed = ParsePrefix(text, end);
        if (parsed == null) return result;
        var (script, ctx) = parsed.Value;
        foreach (var asg in script.Ast.FindAll(a => a is AssignmentStatementAst, true).Cast<AssignmentStatementAst>()
                     .Where(a => a.Extent.EndOffset <= end).OrderBy(a => a.Extent.StartOffset))
        {
            var left = asg.Left is ConvertExpressionAst ce ? ce.Child : asg.Left;
            if (left is not VariableExpressionAst v) continue;
            var name = v.VariablePath.UserPath;
            string? typeName = null;
            try
            {
                if (asg.Left is ConvertExpressionAst conv) typeName = ctx.Types.OfExpression(conv)?.Name;
                else if (asg.Operator == TokenKind.Equals) typeName = ctx.Types.OfStatement(asg.Right) is { Selected: null } t ? t.Name : null;
                else typeName = result.TryGetValue(name, out var prev) ? prev.Type : null; // $x += 1 keeps the type
            }
            catch { /* best effort */ }
            var line = asg.Extent.Text.Split('\n')[0].Trim();
            if (line.Length > 70) line = line[..67] + "…";
            result[name] = new VariableInfo(name, typeName, asg.Extent.StartLineNumber, line);
        }
        return result;
    }

    // ------------------------------------------------------------------ helpers

    private static InferredType? InputType(AnalysisContext ctx, CommandAst cmd)
    {
        try
        {
            if (cmd.Parent is PipelineAst p)
            {
                int idx = p.PipelineElements.IndexOf(cmd);
                if (idx > 0) return ctx.Types.OfPipeline(p, idx);
            }
        }
        catch { /* best effort */ }
        return null;
    }

    private static ParameterMeta? ParameterMeta(CommandMeta meta, string name)
    {
        var m = CommandDatabase.MatchParameter(meta, name);
        return m.Parameter;
    }

    private static bool IsSwitch(CommandMeta? meta, string name) => meta == null || (ParameterMeta(meta, name)?.Switch ?? true);

    private static string ResolveParameterName(CommandMeta? meta, string name) =>
        meta != null && ParameterMeta(meta, name) is { } p ? p.Name : name;

    private static int LastNonSpace(string text, int before)
    {
        int i = before - 1;
        while (i >= 0 && text[i] is ' ' or '\t') i--;
        return Math.Max(i, 0);
    }

    /// <summary>Parses the text up to <paramref name="end"/>, with unclosed ( { [ closed, so the structure is complete.</summary>
    private static (ParsedScript Script, AnalysisContext Ctx)? ParsePrefix(string text, int end)
    {
        try
        {
            var prefix = text[..end];
            var closers = Closers(prefix);
            var script = ParsedScript.Parse(prefix + closers);
            var ctx = new AnalysisContext(script, CommandDatabase.Default, KnowledgeBase.Default, new AnalysisOptions());
            return (script, ctx);
        }
        catch { return null; }
    }

    private static string Closers(string prefix)
    {
        var stack = new Stack<char>();
        char q = '\0';
        for (int i = 0; i < prefix.Length; i++)
        {
            char c = prefix[i];
            if (q != '\0') { if (c == '`' && q == '"') { i++; continue; } if (c == q) q = '\0'; continue; }
            if (c == '#') { while (i < prefix.Length && prefix[i] != '\n') i++; continue; }
            if (c is '\'' or '"') q = c;
            else if (c is '(' or '{' or '[') stack.Push(c);
            else if (c is ')' or '}' or ']' && stack.Count > 0) stack.Pop();
        }
        var sb = new System.Text.StringBuilder();
        if (q != '\0') sb.Append(q);
        while (stack.Count > 0) sb.Append(stack.Pop() switch { '(' => ')', '{' => "\n}", _ => ']' });
        return sb.ToString();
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

    // ------------------------------------------------------------------ examples for the quick documentation

    /// <summary>
    /// Examples for a command: the curated ones from the knowledge base (German/English, explained) are not
    /// per command, so this reads the "EXAMPLES" section of the Microsoft documentation page.
    /// </summary>
    public static List<CommandExample> Examples(string command, string? version = null, int max = 6)
    {
        var docs = MicrosoftDocs.Default;
        var page = docs?.FindCommand(command, version);
        if (docs == null || page == null) return new List<CommandExample>();
        return CommandExample.Parse(docs.ReadMarkdown(page)).Take(max).ToList();
    }
}

/// <summary>One "### Example n: …" of a Microsoft documentation page.</summary>
public sealed record CommandExample(string Title, string Intro, string Code)
{
    public static List<CommandExample> Parse(string markdown)
    {
        var result = new List<CommandExample>();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        int i = Array.FindIndex(lines, l => l.TrimEnd().Equals("## EXAMPLES", StringComparison.OrdinalIgnoreCase) || l.TrimEnd().Equals("## Examples", StringComparison.Ordinal));
        if (i < 0) return result;
        string? title = null;
        var intro = new System.Text.StringBuilder();
        string? code = null;
        void Flush()
        {
            if (title != null && code != null) result.Add(new CommandExample(title, intro.ToString().Trim(), code.TrimEnd()));
            title = null; code = null; intro.Clear();
        }
        for (i++; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("## ", StringComparison.Ordinal)) break;
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                Flush();
                title = line[4..].Trim();
                continue;
            }
            if (title == null) continue;
            var t = line.TrimStart();
            if (t.StartsWith("```", StringComparison.Ordinal))
            {
                var lang = t[3..].Trim().ToLowerInvariant();
                var block = new System.Text.StringBuilder();
                for (i++; i < lines.Length && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal); i++) block.AppendLine(lines[i]);
                if (code == null && lang is "powershell" or "ps" or "" or "ps1")
                    code = block.ToString();
                continue;
            }
            if (code == null && intro.Length < 400 && t.Length > 0) intro.Append(MarkdownText.Inline(t)).Append(' ');
        }
        Flush();
        return result;
    }
}
