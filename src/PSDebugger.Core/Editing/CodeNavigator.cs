using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using PSDebugger.Core.Parsing;

namespace PSDebugger.Core.Editing;

public enum OutlineKind { Script, Function, Filter, Workflow, Class, Enum, Method, Property, Region, Parameter }

/// <summary>One entry of the structure view (functions, classes, regions, parameters).</summary>
public sealed class OutlineItem
{
    public OutlineKind Kind { get; init; }
    public string Name { get; init; } = "";
    /// <summary>Short extra text, e.g. the parameter list of a function.</summary>
    public string Detail { get; init; } = "";
    public int StartOffset { get; init; }
    public int EndOffset { get; init; }
    /// <summary>Where the caret goes when the item is chosen (the name).</summary>
    public int NameOffset { get; init; }
    public int Line { get; init; }
    public List<OutlineItem> Children { get; } = new();
    public override string ToString() => Detail.Length > 0 ? Name + Detail : Name;
}

/// <summary>A foldable range of the document (offsets in the original text).</summary>
public sealed record FoldRange(int StartOffset, int EndOffset, string Label, bool IsRegion = false);

public enum SymbolKind { None, Variable, Function, Command }

/// <summary>One occurrence of a symbol: the range covers only the name (without $ or scope prefix).</summary>
public sealed record SymbolRef(SymbolKind Kind, string Name, int StartOffset, int Length, bool IsDefinition, int Line, int Column)
{
    public int EndOffset => StartOffset + Length;
}

public sealed record Breadcrumb(string Label, int Offset);

public sealed class RenameResult
{
    public bool Ok { get; init; }
    /// <summary>Localization key with the reason when <see cref="Ok"/> is false, or a warning when true.</summary>
    public string? MessageKey { get; init; }
    public string? MessageArg { get; init; }
    public SymbolKind Kind { get; init; }
    public string OldName { get; init; } = "";
    public List<TextEdit> Edits { get; init; } = new();
}

/// <summary>
/// IDE services for one script text: structure, folding, symbols under the caret, occurrences,
/// go to definition, rename, extend selection and breadcrumbs. Purely static: nothing is run.
/// Variables are matched by name within the whole file (PowerShell's dynamic scoping makes an
/// exact per-scope resolution impossible without running the script).
/// </summary>
public sealed class CodeNavigator
{
    public ParsedScript Parsed { get; }
    private string Text => Parsed.Text;

    public CodeNavigator(string text) { Parsed = ParsedScript.Parse(text ?? ""); }
    public CodeNavigator(ParsedScript parsed) { Parsed = parsed; }

    /// <summary>Automatic variables: never renamed, never "defined" by the script.</summary>
    public static readonly HashSet<string> AutomaticVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "_", "PSItem", "args", "input", "this", "true", "false", "null", "Error", "Host", "MyInvocation",
        "PSBoundParameters", "PSCmdlet", "PSScriptRoot", "PSCommandPath", "PSVersionTable", "PSHOME", "HOME",
        "PID", "PWD", "ShellId", "StackTrace", "LASTEXITCODE", "Matches", "ExecutionContext", "Event",
        "EventArgs", "EventSubscriber", "Sender", "NestedPromptLevel", "OFS", "PSCulture", "PSUICulture",
        "PSDebugContext", "PSSenderInfo", "PSEdition", "IsWindows", "IsLinux", "IsMacOS", "IsCoreCLR",
        "ConsoleFileName", "foreach", "switch", "ErrorActionPreference", "WarningPreference",
        "VerbosePreference", "DebugPreference", "InformationPreference", "ConfirmPreference",
        "WhatIfPreference", "ProgressPreference", "PSDefaultParameterValues", "PSEmailServer",
        "PSModuleAutoLoadingPreference", "PSSessionConfigurationName", "PSNativeCommandArgumentPassing",
        "MaximumHistoryCount", "FormatEnumerationLimit", "OutputEncoding",
    };

    private static readonly string[] ScopePrefixes = { "global:", "script:", "local:", "private:", "using:", "variable:" };

    // ================================================================== structure

    public IReadOnlyList<OutlineItem> Outline()
    {
        var flat = new List<OutlineItem>();

        // script parameters
        if (Parsed.Ast.ParamBlock is { } pb && pb.Parameters.Count > 0)
        {
            var node = new OutlineItem
            {
                Kind = OutlineKind.Script, Name = "param", Detail = "(" + string.Join(", ", pb.Parameters.Select(p => p.Name.VariablePath.UserPath)) + ")",
                StartOffset = pb.Extent.StartOffset, EndOffset = pb.Extent.EndOffset, NameOffset = pb.Extent.StartOffset, Line = pb.Extent.StartLineNumber,
            };
            foreach (var p in pb.Parameters) node.Children.Add(ParamItem(p));
            flat.Add(node);
        }

        foreach (var f in Parsed.Ast.FindAll(a => a is FunctionDefinitionAst, true).Cast<FunctionDefinitionAst>())
        {
            var (nameOffset, _) = FunctionNameRange(f);
            var ps = FunctionParameters(f);
            flat.Add(new OutlineItem
            {
                Kind = f.IsFilter ? OutlineKind.Filter : f.IsWorkflow ? OutlineKind.Workflow : OutlineKind.Function,
                Name = f.Name,
                Detail = "(" + string.Join(", ", ps.Select(p => p.Name.VariablePath.UserPath)) + ")",
                StartOffset = f.Extent.StartOffset, EndOffset = f.Extent.EndOffset, NameOffset = nameOffset, Line = f.Extent.StartLineNumber,
            });
        }

        foreach (var t in Parsed.Ast.FindAll(a => a is TypeDefinitionAst, true).Cast<TypeDefinitionAst>())
        {
            int nameOffset = IndexOfWord(t.Extent, t.Name);
            var node = new OutlineItem
            {
                Kind = t.IsEnum ? OutlineKind.Enum : OutlineKind.Class, Name = t.Name,
                StartOffset = t.Extent.StartOffset, EndOffset = t.Extent.EndOffset, NameOffset = nameOffset, Line = t.Extent.StartLineNumber,
            };
            foreach (var m in t.Members)
            {
                bool method = m is FunctionMemberAst;
                node.Children.Add(new OutlineItem
                {
                    Kind = method ? OutlineKind.Method : OutlineKind.Property,
                    Name = m.Name,
                    Detail = m is FunctionMemberAst fm ? "(" + string.Join(", ", fm.Parameters.Select(p => p.Name.VariablePath.UserPath)) + ")" : "",
                    StartOffset = m.Extent.StartOffset, EndOffset = m.Extent.EndOffset, NameOffset = IndexOfWord(m.Extent, m.Name), Line = m.Extent.StartLineNumber,
                });
            }
            flat.Add(node);
        }
        // members are children of their class; nested functions inside methods are rare – drop them
        flat.RemoveAll(i => i.Kind is OutlineKind.Function or OutlineKind.Filter
                            && flat.Any(c => c.Kind is OutlineKind.Class && c.StartOffset <= i.StartOffset && i.EndOffset <= c.EndOffset));

        foreach (var r in Regions())
            flat.Add(new OutlineItem
            {
                Kind = OutlineKind.Region, Name = r.Label.Length > 0 ? r.Label : "#region",
                StartOffset = r.StartOffset, EndOffset = r.EndOffset, NameOffset = r.StartOffset, Line = Parsed.PositionOf(r.StartOffset).line,
            });

        // nest by containment (smallest enclosing item is the parent)
        var ordered = flat.OrderBy(i => i.StartOffset).ThenByDescending(i => i.EndOffset).ToList();
        var roots = new List<OutlineItem>();
        var stack = new Stack<OutlineItem>();
        foreach (var item in ordered)
        {
            while (stack.Count > 0 && !(stack.Peek().StartOffset <= item.StartOffset && item.EndOffset <= stack.Peek().EndOffset)) stack.Pop();
            if (stack.Count == 0) roots.Add(item); else stack.Peek().Children.Add(item);
            if (item.Kind is not OutlineKind.Parameter and not OutlineKind.Property) stack.Push(item);
        }
        foreach (var c in roots.Where(r => r.Kind == OutlineKind.Class || r.Kind == OutlineKind.Enum).Concat(Flatten(roots).Where(r => r.Kind is OutlineKind.Class or OutlineKind.Enum)))
            c.Children.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));
        return roots;
    }

    private static IEnumerable<OutlineItem> Flatten(IEnumerable<OutlineItem> items)
    {
        foreach (var i in items)
        {
            yield return i;
            foreach (var c in Flatten(i.Children)) yield return c;
        }
    }

    private OutlineItem ParamItem(ParameterAst p) => new()
    {
        Kind = OutlineKind.Parameter,
        Name = "$" + p.Name.VariablePath.UserPath,
        Detail = p.StaticType != typeof(object) ? " : " + p.StaticType.Name : "",
        StartOffset = p.Extent.StartOffset, EndOffset = p.Extent.EndOffset, NameOffset = p.Name.Extent.StartOffset, Line = p.Extent.StartLineNumber,
    };

    private static IReadOnlyList<ParameterAst> FunctionParameters(FunctionDefinitionAst f) =>
        (IReadOnlyList<ParameterAst>?)f.Parameters ?? f.Body.ParamBlock?.Parameters ?? (IReadOnlyList<ParameterAst>)Array.Empty<ParameterAst>();

    private int IndexOfWord(IScriptExtent extent, string word)
    {
        var text = extent.Text;
        var m = Regex.Match(text, @"(?<![\w-])" + Regex.Escape(word) + @"(?![\w-])", RegexOptions.IgnoreCase);
        return m.Success ? extent.StartOffset + m.Index : extent.StartOffset;
    }

    /// <summary>Offset and length of the function name (without a scope prefix such as global:).</summary>
    public (int offset, int length) FunctionNameRange(FunctionDefinitionAst f)
    {
        var text = f.Extent.Text;
        var m = Regex.Match(text, @"^\s*(?:function|filter|workflow)\s+(?:(?:global|script|local|private):)?", RegexOptions.IgnoreCase);
        var bare = BareFunctionName(f.Name);
        if (m.Success)
        {
            int idx = text.IndexOf(bare, m.Length, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) return (f.Extent.StartOffset + idx, bare.Length);
        }
        return (IndexOfWord(f.Extent, bare), bare.Length);
    }

    private static string BareFunctionName(string name)
    {
        foreach (var p in new[] { "global:", "script:", "local:", "private:" })
            if (name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return name[p.Length..];
        return name;
    }

    // ================================================================== folding

    public IReadOnlyList<FoldRange> Folds()
    {
        var result = new List<FoldRange>();
        var stack = new Stack<Token>();
        foreach (var t in Parsed.Tokens)
        {
            switch (t.Kind)
            {
                case TokenKind.LCurly:
                case TokenKind.AtCurly:
                case TokenKind.AtParen:
                case TokenKind.DollarParen:
                case TokenKind.LParen:
                    stack.Push(t);
                    break;
                case TokenKind.RCurly:
                case TokenKind.RParen:
                    if (stack.Count == 0) break;
                    var open = stack.Pop();
                    bool curly = t.Kind == TokenKind.RCurly;
                    if (curly != (open.Kind is TokenKind.LCurly or TokenKind.AtCurly)) break; // mismatched while typing
                    if (open.Extent.StartLineNumber < t.Extent.EndLineNumber)
                        result.Add(new FoldRange(open.Extent.StartOffset, t.Extent.EndOffset, open.Text + "…" + t.Text));
                    break;
                case TokenKind.Comment when t.Text.StartsWith("<#") && t.Extent.StartLineNumber < t.Extent.EndLineNumber:
                    var first = t.Text.Split('\n')[0].Trim();
                    var label = first.Length > 2 ? first : "<#";
                    var second = t.Text.Split('\n').Skip(1).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && l != "#>");
                    if (label == "<#" && second != null) label = "<# " + second;
                    result.Add(new FoldRange(t.Extent.StartOffset, t.Extent.EndOffset, Shorten(label, 60) + " …#>"));
                    break;
                case TokenKind.HereStringExpandable:
                case TokenKind.HereStringLiteral:
                    if (t.Extent.StartLineNumber < t.Extent.EndLineNumber)
                        result.Add(new FoldRange(t.Extent.StartOffset, t.Extent.EndOffset, t.Kind == TokenKind.HereStringLiteral ? "@'…'@" : "@\"…\"@"));
                    break;
            }
        }
        result.AddRange(Regions());
        return result.OrderBy(r => r.StartOffset).ThenByDescending(r => r.EndOffset).Distinct().ToList();
    }

    /// <summary>#region / #endregion pairs (case-insensitive, nested allowed).</summary>
    public IReadOnlyList<FoldRange> Regions()
    {
        var result = new List<FoldRange>();
        var stack = new Stack<(Token token, string label)>();
        foreach (var t in Parsed.Tokens.Where(t => t.Kind == TokenKind.Comment))
        {
            var text = t.Text.TrimEnd();
            if (Regex.IsMatch(text, @"^#region\b", RegexOptions.IgnoreCase)) stack.Push((t, text.Substring(7).Trim()));
            else if (Regex.IsMatch(text, @"^#endregion\b", RegexOptions.IgnoreCase) && stack.Count > 0)
            {
                var (start, label) = stack.Pop();
                result.Add(new FoldRange(start.Extent.StartOffset, t.Extent.EndOffset, label.Length > 0 ? label : "#region", IsRegion: true));
            }
        }
        return result;
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    // ================================================================== symbols

    private static string NormalizeVariable(string userPath)
    {
        foreach (var p in ScopePrefixes)
            if (userPath.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return userPath[p.Length..];
        return userPath;
    }

    /// <summary>Range of the bare variable name inside "$name", "$script:name", "${name}", "@name".</summary>
    private (int start, int length) VariableNameRange(VariableExpressionAst v)
    {
        var ext = v.Extent;
        var text = ext.Text;
        int i = 0;
        if (text.Length > 0 && (text[0] == '$' || text[0] == '@')) i = 1;
        bool braced = i < text.Length && text[i] == '{';
        if (braced) i++;
        int end = braced && text.EndsWith('}') ? text.Length - 1 : text.Length;
        var inner = text[i..end];
        foreach (var p in ScopePrefixes)
            if (inner.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { i += p.Length; break; }
        return (ext.StartOffset + i, Math.Max(0, end - i));
    }

    private IEnumerable<VariableExpressionAst> AllVariables() =>
        Parsed.Ast.FindAll(a => a is VariableExpressionAst, true).Cast<VariableExpressionAst>()
            .Where(v => v.Extent.Text.Length > 0); // nested expressions in strings have real extents

    private IEnumerable<FunctionDefinitionAst> AllFunctions() =>
        Parsed.Ast.FindAll(a => a is FunctionDefinitionAst, true).Cast<FunctionDefinitionAst>();

    private IEnumerable<CommandAst> AllCommands() =>
        Parsed.Ast.FindAll(a => a is CommandAst, true).Cast<CommandAst>();

    private static bool Contains(int start, int end, int offset) => start <= offset && offset <= end;

    /// <summary>The symbol at the offset (caret before, inside or right after the name).</summary>
    public SymbolRef? SymbolAt(int offset)
    {
        VariableExpressionAst? best = null;
        foreach (var v in AllVariables())
        {
            if (!Contains(v.Extent.StartOffset, v.Extent.EndOffset, offset)) continue;
            if (best == null || v.Extent.Text.Length < best.Extent.Text.Length) best = v;
        }
        if (best != null)
        {
            var (s, l) = VariableNameRange(best);
            var name = NormalizeVariable(best.VariablePath.UserPath);
            var (line, col) = Parsed.PositionOf(s);
            return new SymbolRef(SymbolKind.Variable, name, s, l, IsVariableDefinition(best), line, col);
        }
        foreach (var f in AllFunctions())
        {
            var (s, l) = FunctionNameRange(f);
            if (Contains(s, s + l, offset))
            {
                var (line, col) = Parsed.PositionOf(s);
                return new SymbolRef(SymbolKind.Function, BareFunctionName(f.Name), s, l, true, line, col);
            }
        }
        foreach (var c in AllCommands())
        {
            if (c.CommandElements.Count == 0 || c.CommandElements[0] is not StringConstantExpressionAst name) continue;
            if (!Contains(name.Extent.StartOffset, name.Extent.EndOffset, offset)) continue;
            var bare = BareFunctionName(name.Value);
            bool local = AllFunctions().Any(f => string.Equals(BareFunctionName(f.Name), bare, StringComparison.OrdinalIgnoreCase));
            var (line, col) = Parsed.PositionOf(name.Extent.StartOffset);
            return new SymbolRef(local ? SymbolKind.Function : SymbolKind.Command, local ? bare : name.Value, name.Extent.StartOffset, name.Extent.EndOffset - name.Extent.StartOffset, false, line, col);
        }
        // -Parameter of a call to a function of this file → the parameter variable
        foreach (var c in AllCommands())
        {
            foreach (var p in c.CommandElements.OfType<CommandParameterAst>())
            {
                if (!Contains(p.Extent.StartOffset, p.Extent.EndOffset, offset)) continue;
                var fn = FunctionFor(c);
                var param = fn == null ? null : FunctionParameters(fn).FirstOrDefault(x => string.Equals(x.Name.VariablePath.UserPath, p.ParameterName, StringComparison.OrdinalIgnoreCase));
                if (param == null) return null;
                var (line, col) = Parsed.PositionOf(p.Extent.StartOffset + 1);
                return new SymbolRef(SymbolKind.Variable, param.Name.VariablePath.UserPath, p.Extent.StartOffset + 1, p.ParameterName.Length, false, line, col);
            }
        }
        return null;
    }

    private FunctionDefinitionAst? FunctionFor(CommandAst c)
    {
        var name = c.GetCommandName();
        if (name == null) return null;
        var bare = BareFunctionName(name);
        return AllFunctions().FirstOrDefault(f => string.Equals(BareFunctionName(f.Name), bare, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsVariableDefinition(VariableExpressionAst v)
    {
        var parent = v.Parent;
        if (parent is ParameterAst) return true;
        if (parent is ForEachStatementAst fe && ReferenceEquals(fe.Variable, v)) return true;
        // [int]$x = …  → the variable sits inside a ConvertExpressionAst
        Ast node = v;
        if (parent is ConvertExpressionAst conv && ReferenceEquals(conv.Child, v)) { node = conv; parent = conv.Parent; }
        if (parent is AssignmentStatementAst asg && ReferenceEquals(asg.Left, node)) return true;
        return false;
    }

    /// <summary>All occurrences of the symbol at the offset (definition flagged), in document order.</summary>
    public IReadOnlyList<SymbolRef> Occurrences(int offset)
    {
        var sym = SymbolAt(offset);
        if (sym == null) return Array.Empty<SymbolRef>();
        if (sym.Kind != SymbolKind.Variable) return Occurrences(sym.Kind, sym.Name);
        return VariableOccurrences(sym.Name, OwnerAt(offset, sym.Name));
    }

    /// <summary>All occurrences of a name in the whole file (variables: every scope).</summary>
    public IReadOnlyList<SymbolRef> Occurrences(SymbolKind kind, string name) =>
        kind == SymbolKind.Variable ? VariableOccurrences(name, owner: null, allScopes: true) : CommandOccurrences(kind, name);

    private static bool IsScopeQualified(VariableExpressionAst v) =>
        v.VariablePath.UserPath.StartsWith("script:", StringComparison.OrdinalIgnoreCase)
        || v.VariablePath.UserPath.StartsWith("global:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Does the function itself define the variable (parameter or assignment without script:/global:)?</summary>
    private bool DefinesLocally(FunctionDefinitionAst f, string name)
    {
        if (FunctionParameters(f).Any(p => string.Equals(p.Name.VariablePath.UserPath, name, StringComparison.OrdinalIgnoreCase))) return true;
        return f.Body.FindAll(a => a is VariableExpressionAst v && !IsScopeQualified(v)
                && string.Equals(NormalizeVariable(v.VariablePath.UserPath), name, StringComparison.OrdinalIgnoreCase)
                && IsVariableDefinition(v) && InnermostFunction(v) == f, true).Any();
    }

    private FunctionDefinitionAst? InnermostFunction(Ast a)
    {
        for (var p = a.Parent; p != null; p = p.Parent) if (p is FunctionDefinitionAst f) return f;
        return null;
    }

    /// <summary>
    /// The function a variable occurrence belongs to: the innermost enclosing function that defines
    /// the name itself; null = script level ($script:/$global: always mean script level).
    /// </summary>
    private FunctionDefinitionAst? Owner(VariableExpressionAst v, string name)
    {
        if (IsScopeQualified(v)) return null;
        for (var f = InnermostFunction(v); f != null; f = InnermostFunction(f))
            if (DefinesLocally(f, name)) return f;
        return null;
    }

    private FunctionDefinitionAst? OwnerAt(int offset, string name)
    {
        var v = AllVariables().Where(x => Contains(x.Extent.StartOffset, x.Extent.EndOffset, offset))
            .OrderBy(x => x.Extent.Text.Length).FirstOrDefault();
        if (v != null) return Owner(v, name);
        // -Name argument of a call: the called function
        foreach (var c in AllCommands())
            if (c.CommandElements.OfType<CommandParameterAst>().Any(p => Contains(p.Extent.StartOffset, p.Extent.EndOffset, offset)))
                return FunctionFor(c);
        return null;
    }

    private IReadOnlyList<SymbolRef> VariableOccurrences(string name, FunctionDefinitionAst? owner, bool allScopes = false)
    {
        var list = new List<SymbolRef>();
        void Add(int s, int l, bool def)
        {
            var (line, col) = Parsed.PositionOf(s);
            list.Add(new SymbolRef(SymbolKind.Variable, name, s, l, def, line, col));
        }
        foreach (var v in AllVariables())
        {
            if (!string.Equals(NormalizeVariable(v.VariablePath.UserPath), name, StringComparison.OrdinalIgnoreCase)) continue;
            if (v.VariablePath.IsDriveQualified && !v.VariablePath.UserPath.StartsWith("variable:", StringComparison.OrdinalIgnoreCase)) continue; // $env:x is not $x
            if (!allScopes && Owner(v, name) != owner) continue;
            var (s, l) = VariableNameRange(v);
            Add(s, l, IsVariableDefinition(v));
        }
        // -Name in calls of functions of this file whose parameter is $Name
        foreach (var f in AllFunctions())
        {
            if (!allScopes && f != owner) continue;
            if (!FunctionParameters(f).Any(p => string.Equals(p.Name.VariablePath.UserPath, name, StringComparison.OrdinalIgnoreCase))) continue;
            var fname = BareFunctionName(f.Name);
            foreach (var c in AllCommands().Where(c => c.GetCommandName() is { } n && string.Equals(BareFunctionName(n), fname, StringComparison.OrdinalIgnoreCase)))
                foreach (var p in c.CommandElements.OfType<CommandParameterAst>().Where(p => string.Equals(p.ParameterName, name, StringComparison.OrdinalIgnoreCase)))
                    Add(p.Extent.StartOffset + 1, p.ParameterName.Length, false);
        }
        return Dedupe(list);
    }

    private static IReadOnlyList<SymbolRef> Dedupe(List<SymbolRef> list) =>
        list.GroupBy(r => r.StartOffset).Select(g => g.OrderByDescending(r => r.IsDefinition).First()).OrderBy(r => r.StartOffset).ToList();

    private IReadOnlyList<SymbolRef> CommandOccurrences(SymbolKind kind, string name)
    {
        var list = new List<SymbolRef>();
        void Add(int s, int l, bool def)
        {
            var (line, col) = Parsed.PositionOf(s);
            list.Add(new SymbolRef(kind, name, s, l, def, line, col));
        }
        foreach (var f in AllFunctions().Where(f => string.Equals(BareFunctionName(f.Name), name, StringComparison.OrdinalIgnoreCase)))
        {
            var (s, l) = FunctionNameRange(f);
            Add(s, l, true);
        }
        foreach (var c in AllCommands())
        {
            if (c.CommandElements.Count == 0 || c.CommandElements[0] is not StringConstantExpressionAst n) continue;
            if (!string.Equals(BareFunctionName(n.Value), name, StringComparison.OrdinalIgnoreCase)) continue;
            var ext = n.Extent;
            int prefix = n.Value.Length - BareFunctionName(n.Value).Length;
            bool quoted = ext.Text.Length > 0 && ext.Text[0] is '\'' or '"';
            Add(ext.StartOffset + prefix + (quoted ? 1 : 0), name.Length, false);
        }
        return Dedupe(list);
    }

    /// <summary>
    /// Where the symbol at the offset is defined: the function definition, or for a variable the
    /// parameter / first assignment / foreach variable – preferring the enclosing function.
    /// </summary>
    public SymbolRef? Definition(int offset)
    {
        var sym = SymbolAt(offset);
        if (sym == null || sym.Kind == SymbolKind.Command) return null;
        // variables: only the definitions in the same scope (function or script level)
        var defs = Occurrences(offset).Where(o => o.IsDefinition).ToList();
        return defs.Count == 0 ? null : defs[0];
    }

    // ================================================================== rename

    private static readonly Regex VariableName = new(@"^[\p{L}_][\p{L}\p{Nd}_]*$");
    private static readonly Regex FunctionName = new(@"^[\p{L}_][\p{L}\p{Nd}_]*(-[\p{L}\p{Nd}_]+)*$");

    /// <summary>The edits that rename the symbol at the offset in this file (one undo step in the editor).</summary>
    public RenameResult Rename(int offset, string newName)
    {
        newName = (newName ?? "").Trim();
        var sym = SymbolAt(offset);
        if (sym == null) return new RenameResult { Ok = false, MessageKey = "ide.rename.noSymbol" };
        if (sym.Kind == SymbolKind.Command) return new RenameResult { Ok = false, MessageKey = "ide.rename.notLocal", MessageArg = sym.Name, Kind = sym.Kind, OldName = sym.Name };
        if (sym.Kind == SymbolKind.Variable)
        {
            newName = newName.TrimStart('$');
            if (AutomaticVariables.Contains(sym.Name)) return new RenameResult { Ok = false, MessageKey = "ide.rename.automatic", MessageArg = "$" + sym.Name, Kind = sym.Kind, OldName = sym.Name };
            if (!VariableName.IsMatch(newName)) return new RenameResult { Ok = false, MessageKey = "ide.rename.invalidVariable", MessageArg = newName, Kind = sym.Kind, OldName = sym.Name };
            if (AutomaticVariables.Contains(newName)) return new RenameResult { Ok = false, MessageKey = "ide.rename.automatic", MessageArg = "$" + newName, Kind = sym.Kind, OldName = sym.Name };
        }
        else if (!FunctionName.IsMatch(newName))
            return new RenameResult { Ok = false, MessageKey = "ide.rename.invalidFunction", MessageArg = newName, Kind = sym.Kind, OldName = sym.Name };

        var occ = Occurrences(offset);
        var edits = occ.Select(o => new TextEdit(o.StartOffset, o.Length, newName)).ToList();
        bool exists = !string.Equals(sym.Name, newName, StringComparison.OrdinalIgnoreCase) && (sym.Kind == SymbolKind.Variable
            ? VariableOccurrences(newName, OwnerAt(offset, sym.Name)).Count > 0
            : Occurrences(sym.Kind, newName).Count > 0);
        return new RenameResult
        {
            Ok = true, Kind = sym.Kind, OldName = sym.Name, Edits = edits,
            MessageKey = exists ? "ide.rename.exists" : null, MessageArg = exists ? newName : null,
        };
    }

    // ================================================================== extend selection

    /// <summary>
    /// The next larger meaningful range around [start, end): word → string content → string →
    /// expression → statement → whole lines → block content → block … → whole document.
    /// </summary>
    public (int start, int end)? ExpandSelection(int start, int end)
    {
        if (end < start) (start, end) = (end, start);
        var candidates = new List<(int s, int e)>();

        foreach (var t in Parsed.AllTokens())
        {
            int ts = t.Extent.StartOffset, te = t.Extent.EndOffset;
            if (ts > end || te < start || te <= ts) continue;
            if (!(ts <= start && end <= te)) continue;
            candidates.Add((ts, te));
            if (t is StringToken && te - ts >= 2)
            {
                var txt = t.Text;
                int open = txt.StartsWith("@\"") || txt.StartsWith("@'") ? 2 : (txt[0] is '"' or '\'' ? 1 : 0);
                int close = txt.EndsWith("\"@") || txt.EndsWith("'@") ? 2 : (open > 0 ? 1 : 0);
                if (open > 0 && te - close >= ts + open) candidates.Add((ts + open, te - close));
            }
            // a word inside a longer token (e.g. "Get" in Get-ChildItem)
            if (start == end) AddWord(candidates, start);
        }
        if (start == end) AddWord(candidates, start);

        foreach (var a in Parsed.Ast.FindAll(a => a.Extent.StartOffset <= start && end <= a.Extent.EndOffset, true))
        {
            candidates.Add((a.Extent.StartOffset, a.Extent.EndOffset));
            // the inside of a { … } block
            if (a is ScriptBlockExpressionAst or StatementBlockAst or HashtableAst or ScriptBlockAst)
            {
                var txt = a.Extent.Text;
                int o = txt.IndexOf('{');
                if (o >= 0 && txt.EndsWith('}'))
                {
                    int innerS = a.Extent.StartOffset + o + 1, innerE = a.Extent.EndOffset - 1;
                    var trimmed = TrimRange(innerS, innerE);
                    if (trimmed.s < trimmed.e) candidates.Add(trimmed);
                }
            }
        }
        // whole lines of the current selection (after a statement, before the enclosing block)
        int ls = Parsed.LineStartOffset(Parsed.PositionOf(start).line);
        var (endLine, _) = Parsed.PositionOf(end);
        int le = LineEnd(endLine);
        var lineRange = TrimRange(ls, le);
        candidates.Add(lineRange);
        candidates.Add((0, Text.Length));

        var next = candidates
            .Where(c => c.s <= start && end <= c.e && (c.e - c.s) > (end - start))
            .OrderBy(c => c.e - c.s).ThenByDescending(c => c.s)
            .Select(c => ((int, int)?)c).FirstOrDefault();
        return next;
    }

    private int LineEnd(int line)
    {
        int next = Parsed.LineStartOffset(line + 1);
        if (line >= Parsed.Lines.Length) return Text.Length;
        int e = next;
        while (e > 0 && e - 1 < Text.Length && (Text[e - 1] == '\n' || Text[e - 1] == '\r')) e--;
        return e;
    }

    private (int s, int e) TrimRange(int s, int e)
    {
        while (s < e && char.IsWhiteSpace(Text[s])) s++;
        while (e > s && char.IsWhiteSpace(Text[e - 1])) e--;
        return (s, e);
    }

    private void AddWord(List<(int, int)> candidates, int offset)
    {
        int s = Math.Min(offset, Text.Length), e = s;
        while (s > 0 && (char.IsLetterOrDigit(Text[s - 1]) || Text[s - 1] == '_')) s--;
        while (e < Text.Length && (char.IsLetterOrDigit(Text[e]) || Text[e] == '_')) e++;
        if (e > s) candidates.Add((s, e));
    }

    // ================================================================== breadcrumbs

    /// <summary>The nesting at the offset, outermost first: "function Get-X", "foreach ($f in $files)", "if (…)".</summary>
    public IReadOnlyList<Breadcrumb> Breadcrumbs(int offset)
    {
        var chain = Parsed.Ast.FindAll(a => a.Extent.StartOffset <= offset && offset <= a.Extent.EndOffset && IsCrumb(a), true)
            .OrderBy(a => a.Extent.StartOffset).ThenByDescending(a => a.Extent.EndOffset).ToList();
        var result = new List<Breadcrumb>();
        foreach (var a in chain)
        {
            var label = CrumbLabel(a);
            if (label != null && (result.Count == 0 || result[^1].Label != label || result[^1].Offset != a.Extent.StartOffset))
                result.Add(new Breadcrumb(label, a is FunctionDefinitionAst f ? FunctionNameRange(f).offset : a.Extent.StartOffset));
        }
        return result;
    }

    private static bool IsCrumb(Ast a) => a is FunctionDefinitionAst or TypeDefinitionAst or FunctionMemberAst or LoopStatementAst
        or IfStatementAst or SwitchStatementAst or TryStatementAst or CatchClauseAst or ScriptBlockExpressionAst;

    private static string? CrumbLabel(Ast a)
    {
        string Head(string text)
        {
            int brace = text.IndexOf('{');
            var head = (brace > 0 ? text[..brace] : text).Replace('\r', ' ').Replace('\n', ' ');
            head = Regex.Replace(head, @"\s+", " ").Trim();
            return head.Length > 64 ? head[..63] + "…" : head;
        }
        switch (a)
        {
            case FunctionDefinitionAst f: return (f.IsFilter ? "filter " : f.IsWorkflow ? "workflow " : "function ") + f.Name;
            case TypeDefinitionAst t: return (t.IsEnum ? "enum " : "class ") + t.Name;
            case FunctionMemberAst m: return m.Name + "()";
            case ScriptBlockExpressionAst sb:
                // { } of a pipeline command (ForEach-Object { … }, Where-Object { … })
                return sb.Parent is CommandAst c && c.GetCommandName() is { } n ? n + " { }" : null;
            case CatchClauseAst cc: return cc.CatchTypes.Count > 0 ? "catch [" + cc.CatchTypes[0].TypeName.Name + "]" : "catch";
            case TryStatementAst: return "try";
            default: return Head(a.Extent.Text);
        }
    }
}
