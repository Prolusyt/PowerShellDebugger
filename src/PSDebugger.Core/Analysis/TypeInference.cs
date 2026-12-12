using System.Management.Automation.Language;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Core.Analysis;

/// <summary>
/// Statically inferred type of the objects an expression or pipeline produces. Only what can be
/// derived with certainty from the script text is filled in; everything else stays unknown
/// (null), so that rules never report problems based on guesses.
/// </summary>
public sealed class InferredType
{
    public string Name { get; init; } = "";
    public TypeMemberInfo? Members { get; init; }
    /// <summary>Properties left after Select-Object -Property (null = not a selection).</summary>
    public List<string>? Selected { get; init; }
    /// <summary>For selections: the type the properties were selected from.</summary>
    public InferredType? SelectedFrom { get; init; }
    /// <summary>Format-* output: formatting instructions, not data.</summary>
    public bool IsFormatData { get; init; }
    /// <summary>The value is text typed by the user (Read-Host).</summary>
    public bool FromReadHost { get; init; }
    /// <summary>The command that produced the objects (for explanations).</summary>
    public string Source { get; init; } = "";

    public bool IsString => Name is "System.String";
    public bool IsNumeric => Name is "System.Int32" or "System.Int64" or "System.Double" or "System.Decimal" or "System.Single" or "System.Byte";

    public string DisplayName => Selected != null
        ? "Selected." + (SelectedFrom?.DisplayName ?? "Object")
        : Name.Contains('|') ? string.Join("/", Name.Split('|').Select(Short))
        : Members?.ShortName ?? Short(Name);

    private static string Short(string n) => n.Contains('.') ? n[(n.LastIndexOf('.') + 1)..] : n;

    private static readonly HashSet<string> Intrinsic = new(StringComparer.OrdinalIgnoreCase)
    { "PSObject", "PSTypeNames", "PSBase", "PSAdapted", "PSExtended", "Count", "Length" };

    /// <summary>true = the property exists, false = it certainly does not exist, null = unknown.</summary>
    public bool? HasProperty(string name)
    {
        if (name.IndexOfAny(new[] { '*', '?', '[' }) >= 0) return null;
        if (Intrinsic.Contains(name)) return true;
        if (Selected != null)
        {
            if (Selected.Any(s => s.IndexOfAny(new[] { '*', '?' }) >= 0)) return null;
            return Selected.Any(s => s.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        if (Members == null || IsFormatData) return null;
        if (Members.HasProperty(name)) return true;
        return Members.Complete ? false : null;
    }

    public bool? HasMethod(string name)
    {
        if (name.Equals("ForEach", StringComparison.OrdinalIgnoreCase) || name.Equals("Where", StringComparison.OrdinalIgnoreCase)) return true;
        if (Selected != null || Members == null) return null;
        if (Members.HasMethod(name)) return true;
        return Members.Complete ? false : null;
    }

    public IEnumerable<string> PropertyNames => Selected ?? Members?.Properties ?? Enumerable.Empty<string>();
}

/// <summary>Flow-light type inference over the AST (assignments, parameters, pipelines, $_).</summary>
public sealed class TypeInference
{
    private readonly AnalysisContext _ctx;
    private readonly TypeMemberDatabase _types;
    private int _depth;
    /// <summary>Recursion limit: deep enough for nested calculations such as ((4 + 100) * 8 + 62000) / 20000 used in further variables.</summary>
    private const int MaxDepth = 40;

    public TypeInference(AnalysisContext ctx, TypeMemberDatabase? types = null)
    {
        _ctx = ctx;
        _types = types ?? TypeMemberDatabase.Default;
    }

    public TypeMemberDatabase TypeDb => _types;

    private InferredType? Known(string typeName, string source = "", bool fromReadHost = false)
    {
        var m = _types.Get(typeName);
        if (m == null && Editing.DotNetTypes.InstanceMembers(typeName) is { } im)
            m = new TypeMemberInfo { Name = typeName, Complete = false, Properties = im.Properties, Methods = im.Methods };
        return new InferredType { Name = m?.Name ?? typeName, Members = m, Source = source, FromReadHost = fromReadHost };
    }

    private InferredType Union(string a, string b, string source)
    {
        var ma = _types.Get(a);
        var mb = _types.Get(b);
        var info = new TypeMemberInfo
        {
            Name = a + "|" + b,
            Complete = ma != null && mb != null && ma.Complete && mb.Complete,
            Properties = (ma?.Properties ?? new()).Union(mb?.Properties ?? new(), StringComparer.OrdinalIgnoreCase).ToList(),
            Methods = (ma?.Methods ?? new()).Union(mb?.Methods ?? new(), StringComparer.OrdinalIgnoreCase).ToList()
        };
        return new InferredType { Name = info.Name, Members = info, Source = source };
    }

    // ---------------------------------------------------------------- expressions

    public InferredType? OfExpression(ExpressionAst? e)
    {
        if (e == null || _depth > MaxDepth) return null;
        _depth++;
        try
        {
            switch (e)
            {
                case StringConstantExpressionAst:
                case ExpandableStringExpressionAst:
                    return Known("System.String");
                case ConstantExpressionAst c:
                    return c.Value == null ? null : Known(c.Value.GetType().FullName ?? "");
                case ConvertExpressionAst conv:
                    return OfTypeName(conv.Type.TypeName) ?? OfExpression(conv.Child);
                case VariableExpressionAst v:
                    return OfVariable(v);
                case IndexExpressionAst idx:
                    return OfExpression(idx.Target);
                case ParenExpressionAst p:
                    return p.Pipeline is PipelineAst pa ? OfPipeline(pa) : p.Pipeline is AssignmentStatementAst asg ? OfStatement(asg.Right) : null;
                case SubExpressionAst sub when sub.SubExpression.Statements.Count == 1:
                    return OfStatement(sub.SubExpression.Statements[0]);
                case ArrayExpressionAst arr when arr.SubExpression.Statements.Count == 1:
                    return OfStatement(arr.SubExpression.Statements[0]);
                case InvokeMemberExpressionAst inv:
                    return OfMethodResult(inv);
                case MemberExpressionAst mem:
                    return OfPropertyValue(mem);
                case BinaryExpressionAst bin when bin.Operator is TokenKind.Plus && OfExpression(bin.Left) is { IsString: true }:
                    return Known("System.String");
                case BinaryExpressionAst bin when bin.Operator is TokenKind.Plus or TokenKind.Minus or TokenKind.Multiply or TokenKind.Divide or TokenKind.Rem:
                    return OfArithmetic(bin);
                case UnaryExpressionAst un when un.TokenKind is TokenKind.Minus or TokenKind.Plus:
                    return OfExpression(un.Child) is { IsNumeric: true } u ? u : null;
                default:
                    return null;
            }
        }
        finally { _depth--; }
    }

    /// <summary>
    /// Arithmetic with numbers: 2 * $pi * $radius → double. Like PowerShell: a double (or decimal) makes the
    /// result double (decimal), "/" with whole numbers gives a double unless it divides evenly, otherwise int/long.
    /// </summary>
    private InferredType? OfArithmetic(BinaryExpressionAst bin)
    {
        var l = OfExpression(bin.Left);
        var r = OfExpression(bin.Right);
        if (l?.IsNumeric != true || r?.IsNumeric != true) return null;
        string Pick()
        {
            if (l.Name == "System.Decimal" || r.Name == "System.Decimal") return "System.Decimal";
            if (l.Name is "System.Double" or "System.Single" || r.Name is "System.Double" or "System.Single") return "System.Double";
            if (bin.Operator == TokenKind.Divide)
            {
                var lv = ConstantNumber(bin.Left);
                var rv = ConstantNumber(bin.Right);
                return lv != null && rv is { } d && d != 0 && lv.Value % d == 0 ? "System.Int32" : "System.Double";
            }
            return l.Name == "System.Int64" || r.Name == "System.Int64" ? "System.Int64" : "System.Int32";
        }
        return Known(Pick());
    }

    private static long? ConstantNumber(ExpressionAst e) => e switch
    {
        ConstantExpressionAst { Value: int i } => i,
        ConstantExpressionAst { Value: long l } => l,
        ParenExpressionAst { Pipeline: PipelineAst { PipelineElements: [CommandExpressionAst ce] } } => ConstantNumber(ce.Expression),
        BinaryExpressionAst b when b.Operator is TokenKind.Plus or TokenKind.Minus or TokenKind.Multiply
            && ConstantNumber(b.Left) is { } x && ConstantNumber(b.Right) is { } y
            => b.Operator == TokenKind.Plus ? x + y : b.Operator == TokenKind.Minus ? x - y : x * y,
        _ => null
    };

    private InferredType? OfTypeName(ITypeName tn)
    {
        var n = tn.FullName.ToLowerInvariant();
        string? full = n switch
        {
            "string" or "system.string" => "System.String",
            "int" or "int32" or "system.int32" => "System.Int32",
            "long" or "int64" or "system.int64" => "System.Int64",
            "double" or "system.double" => "System.Double",
            "decimal" => "System.Decimal",
            "datetime" or "system.datetime" => "System.DateTime",
            "timespan" or "system.timespan" => "System.TimeSpan",
            "hashtable" => "System.Collections.Hashtable",
            "system.io.fileinfo" or "io.fileinfo" => "System.IO.FileInfo",
            "system.io.directoryinfo" or "io.directoryinfo" => "System.IO.DirectoryInfo",
            "system.diagnostics.process" or "diagnostics.process" => "System.Diagnostics.Process",
            _ => null
        };
        return full == null ? null : Known(full);
    }

    private static readonly Dictionary<string, string> DateProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LastWriteTime"] = "System.DateTime", ["CreationTime"] = "System.DateTime", ["LastAccessTime"] = "System.DateTime",
        ["StartTime"] = "System.DateTime", ["Date"] = "System.DateTime", ["TimeOfDay"] = "System.TimeSpan",
        ["FullName"] = "System.String", ["Extension"] = "System.String", ["BaseName"] = "System.String", ["DirectoryName"] = "System.String",
    };

    private InferredType? OfPropertyValue(MemberExpressionAst mem)
    {
        if (mem.Member is not StringConstantExpressionAst name) return null;
        if (mem.Static && mem.Expression is TypeExpressionAst st)
            return Editing.DotNetTypes.StaticResultType(st.TypeName.FullName, name.Value, isMethod: false) is { } sp ? Known(sp) : null;
        var owner = OfExpression(mem.Expression);
        if (owner?.Members == null || owner.Selected != null) return null;
        if (owner.HasProperty(name.Value) != true) return null;
        return DateProperties.TryGetValue(name.Value, out var t) ? Known(t) : null;
    }

    private InferredType? OfMethodResult(InvokeMemberExpressionAst inv)
    {
        if (inv.Member is not StringConstantExpressionAst name) return null;
        var m = name.Value;
        if (m.Equals("ToString", StringComparison.OrdinalIgnoreCase) || m.Equals("Trim", StringComparison.OrdinalIgnoreCase)
            || m.Equals("ToUpper", StringComparison.OrdinalIgnoreCase) || m.Equals("ToLower", StringComparison.OrdinalIgnoreCase)
            || m.Equals("Substring", StringComparison.OrdinalIgnoreCase) || m.Equals("Replace", StringComparison.OrdinalIgnoreCase))
            return Known("System.String");
        if (inv.Static)
        {
            if (inv.Expression is not TypeExpressionAst te) return null;
            var args = inv.Arguments?.Select(a => OfExpression(a)?.Name).ToList();
            return Editing.DotNetTypes.StaticResultType(te.TypeName.FullName, m, isMethod: true, args) is { } rt ? Known(rt) : null;
        }
        var owner = OfExpression(inv.Expression);
        if (owner?.Name == "System.DateTime" && m.StartsWith("Add", StringComparison.OrdinalIgnoreCase)) return Known("System.DateTime");
        return null;
    }

    public InferredType? OfStatement(StatementAst? st) => st switch
    {
        PipelineAst p => OfPipeline(p),
        CommandExpressionAst ce => OfExpression(ce.Expression),
        _ => null
    };

    // ---------------------------------------------------------------- variables

    private static readonly HashSet<string> AutomaticStrings = new(StringComparer.OrdinalIgnoreCase)
    { "PSScriptRoot", "PSCommandPath", "HOME", "PID" };

    public InferredType? OfVariable(VariableExpressionAst v)
    {
        var name = v.VariablePath.UserPath;
        if (v.VariablePath.DriveName?.Equals("env", StringComparison.OrdinalIgnoreCase) == true) return Known("System.String");
        if (name is "_" or "PSItem") return DollarUnderscoreType(v);
        if (name.Equals("PSScriptRoot", StringComparison.OrdinalIgnoreCase) || name.Equals("HOME", StringComparison.OrdinalIgnoreCase)
            || name.Equals("PSCommandPath", StringComparison.OrdinalIgnoreCase)) return Known("System.String");
        if (name.Equals("PID", StringComparison.OrdinalIgnoreCase)) return Known("System.Int32");
        if (name.Equals("true", StringComparison.OrdinalIgnoreCase) || name.Equals("false", StringComparison.OrdinalIgnoreCase)) return Known("System.Boolean");

        var scope = ScopeOf(v);
        int at = v.Extent.StartOffset;

        // foreach ($x in $collection) { ... $x ... }
        for (Ast? a = v.Parent; a != null && a != scope; a = a.Parent)
        {
            if (a is ForEachStatementAst fe && fe.Variable.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase)
                && fe.Body.Extent.StartOffset <= at && at <= fe.Body.Extent.EndOffset)
                return OfStatement(fe.Condition) ?? (fe.Condition is PipelineAst pp ? OfPipeline(pp) : null);
            if (a is CatchClauseAst cc && name.Equals("_", StringComparison.OrdinalIgnoreCase))
                return Known("System.Management.Automation.ErrorRecord");
        }

        // last assignment before this use, in the same scope
        AssignmentStatementAst? last = null;
        foreach (var asg in scope.FindAll(x => x is AssignmentStatementAst, true).Cast<AssignmentStatementAst>())
        {
            if (ScopeOf(asg) != scope) continue;
            if (asg.Extent.StartOffset > at) continue;
            if (asg.Extent.StartOffset <= at && at <= asg.Extent.EndOffset) continue; // use inside its own statement
            if (AssignedName(asg.Left) is { } n && n.Equals(name, StringComparison.OrdinalIgnoreCase))
                if (last == null || asg.Extent.StartOffset > last.Extent.StartOffset) last = asg;
        }
        if (last != null)
        {
            if (last.Operator != TokenKind.Equals) return null;
            if (last.Left is ConvertExpressionAst conv) return OfTypeName(conv.Type.TypeName);
            return OfStatement(last.Right);
        }

        // typed parameter
        var param = FindParameter(scope, name);
        if (param != null)
        {
            var tc = param.Attributes.OfType<TypeConstraintAst>().FirstOrDefault();
            if (tc != null) return OfTypeName(tc.TypeName);
        }
        return null;
    }

    public static string? AssignedName(ExpressionAst left) => left switch
    {
        VariableExpressionAst v => v.VariablePath.UserPath,
        ConvertExpressionAst { Child: VariableExpressionAst cv } => cv.VariablePath.UserPath,
        AttributedExpressionAst { Child: VariableExpressionAst av } => av.VariablePath.UserPath,
        _ => null
    };

    /// <summary>The function body or script the node belongs to (PowerShell's variable scope).</summary>
    public static Ast ScopeOf(Ast node)
    {
        for (var a = node.Parent; a != null; a = a.Parent)
        {
            if (a is FunctionDefinitionAst f) return f.Body;
            if (a.Parent == null) return a;
        }
        return node;
    }

    public static ParameterAst? FindParameter(Ast scope, string name)
    {
        IEnumerable<ParameterAst>? ps = scope switch
        {
            ScriptBlockAst sb => sb.ParamBlock?.Parameters,
            _ => null
        };
        if (scope is ScriptBlockAst { Parent: FunctionDefinitionAst fd } && fd.Parameters != null)
            ps = (ps ?? Enumerable.Empty<ParameterAst>()).Concat(fd.Parameters);
        return ps?.FirstOrDefault(p => p.Name.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------- $_

    /// <summary>Type of $_ at the given node: the input objects of the pipeline stage whose script block contains it.</summary>
    public InferredType? DollarUnderscoreType(Ast node)
    {
        for (var a = node.Parent; a != null; a = a.Parent)
        {
            if (a is CatchClauseAst) return Known("System.Management.Automation.ErrorRecord");
            if (a is SwitchStatementAst sw) return OfStatement(sw.Condition);
            if (a is ScriptBlockExpressionAst sbe)
            {
                var cmd = EnclosingCommand(sbe);
                if (cmd?.Parent is PipelineAst p)
                {
                    int idx = p.PipelineElements.IndexOf(cmd);
                    if (idx > 0) return OfPipeline(p, idx);
                }
                return null;
            }
            if (a is FunctionDefinitionAst) return null;
        }
        return null;
    }

    /// <summary>The command a script block argument belongs to (through hashtables and arrays of calculated properties).</summary>
    public static CommandAst? EnclosingCommand(Ast node)
    {
        for (var a = node.Parent; a != null; a = a.Parent)
        {
            if (a is CommandAst c) return c;
            if (a is HashtableAst or ArrayLiteralAst or CommandParameterAst or ArrayExpressionAst or StatementBlockAst or PipelineAst or ParenExpressionAst or CommandExpressionAst) continue;
            return null;
        }
        return null;
    }

    // ---------------------------------------------------------------- pipelines and commands

    /// <summary>Type of the objects produced by the first <paramref name="stages"/> elements of a pipeline (all if null).</summary>
    public InferredType? OfPipeline(PipelineAst p, int? stages = null)
    {
        int n = Math.Min(stages ?? p.PipelineElements.Count, p.PipelineElements.Count);
        if (_depth > MaxDepth) return null;
        _depth++;
        try
        {
            InferredType? current = null;
            for (int i = 0; i < n; i++)
            {
                var el = p.PipelineElements[i];
                current = el switch
                {
                    CommandExpressionAst ce => OfExpression(ce.Expression),
                    CommandAst cmd => OfCommand(cmd, current, i > 0),
                    _ => null
                };
            }
            return current;
        }
        finally { _depth--; }
    }

    public InferredType? OfCommand(CommandAst cmd, InferredType? input, bool hasInput)
    {
        var raw = cmd.GetCommandName();
        if (raw == null) return null;
        if (_ctx.Functions.ContainsKey(raw)) return null;
        var name = _ctx.CanonicalName(raw);
        var args = CommandArgs.Bind(cmd, _ctx.Resolve(raw));
        switch (name.ToLowerInvariant())
        {
            case "get-childitem":
            case "get-item":
            {
                var path = args.Named("Path") ?? args.Named("LiteralPath") ?? args.Positional(0);
                // registry, certificates, … are not files: HKCU:\…, also via $pfad = 'HKCU:\…'
                var pathText = path is StringConstantExpressionAst or ExpandableStringExpressionAst ? path.Extent.Text.Trim('"', '\'')
                    : path is VariableExpressionAst ? Rules.RuleHelpers.StaticString(_ctx, path) : null;
                if (pathText != null && System.Text.RegularExpressions.Regex.IsMatch(pathText, @"^(HK\w*|Registry|Env|Cert|Alias|Function|Variable|WSMan)::?", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return null;
                else if (path != null && !hasInput && !(path is VariableExpressionAst)) { }
                if (args.Has("File")) return Known("System.IO.FileInfo", raw + " -File");
                // Get-Item C:\x.txt: a single, wildcard-free path with a file extension is almost certainly a file
                if (name.Equals("Get-Item", StringComparison.OrdinalIgnoreCase) && !args.Has("Directory") && path is StringConstantExpressionAst fileConst
                    && fileConst.Value.IndexOfAny(new[] { '*', '?', '[' }) < 0
                    && System.Text.RegularExpressions.Regex.IsMatch(fileConst.Value, @"\.[A-Za-z0-9]{1,5}$")
                    && !fileConst.Value.EndsWith(".", StringComparison.Ordinal))
                    return Known("System.IO.FileInfo", raw + " " + fileConst.Value);
                if (args.Has("Directory")) return Known("System.IO.DirectoryInfo", raw + " -Directory");
                if (path is VariableExpressionAst pv && OfVariable(pv) is { } pt && !pt.IsString) return null;
                return Union("System.IO.FileInfo", "System.IO.DirectoryInfo", raw);
            }
            case "get-process": return Known("System.Diagnostics.Process", raw);
            case "get-service": return Known("System.ServiceProcess.ServiceController", raw);
            case "get-date":
                return args.Has("Format") || args.Has("UFormat") ? Known("System.String", raw) : Known("System.DateTime", raw);
            case "read-host":
                return args.Has("AsSecureString") ? Known("System.Security.SecureString", raw) : Known("System.String", raw, fromReadHost: true);
            case "get-content": return args.Has("Raw") || !args.Has("AsByteStream") ? Known("System.String", raw) : null;
            case "measure-object":
                return args.Has("Line") || args.Has("Word") || args.Has("Character") ? null : Known("Microsoft.PowerShell.Commands.GenericMeasureInfo", raw);
            case "group-object": return args.Has("AsHashTable") ? Known("System.Collections.Hashtable", raw) : Known("Microsoft.PowerShell.Commands.GroupInfo", raw);
            case "select-string": return Known("Microsoft.PowerShell.Commands.MatchInfo", raw);
            case "get-psdrive": return Known("System.Management.Automation.PSDriveInfo", raw);
            case "get-alias": return Known("System.Management.Automation.AliasInfo", raw);
            case "new-timespan": return Known("System.TimeSpan", raw);
            case "join-path": case "split-path": case "out-string": case "convertto-json": case "resolve-path" when args.Has("Relative"):
                return Known("System.String", raw);
            case "get-netipaddress": return Known("Microsoft.Management.Infrastructure.CimInstance#ROOT/StandardCimv2/MSFT_NetIPAddress", raw);
            case "get-dnsclientserveraddress": return Known("Microsoft.Management.Infrastructure.CimInstance#ROOT/StandardCimv2/MSFT_DNSClientServerAddress", raw);
            case "get-ciminstance":
            case "get-wmiobject":
            {
                var cls = args.Named("ClassName") ?? args.Named("Class") ?? args.Positional(0);
                if (cls is StringConstantExpressionAst sc && _types.GetCimClass(sc.Value) is { } ci)
                    return new InferredType { Name = ci.Name, Members = ci, Source = raw + " " + sc.Value };
                return null;
            }
            case "where-object":
            case "sort-object":
            case "get-unique":
            case "tee-object":
                return hasInput ? input : null;
            case "select-object":
            {
                if (!hasInput) return null;
                if (args.Has("ExpandProperty")) return null;
                var prop = args.Named("Property") ?? (args.PositionalCount > 0 ? args.Positional(0) : null);
                if (prop == null) return input; // -First / -Last / -Skip / -Unique only
                var names = PropertyNames(prop);
                if (names == null) return null;
                if (names.Any(x => x == "*")) return input;
                return new InferredType { Name = "Selected", Selected = names, SelectedFrom = input, Source = cmd.Extent.Text };
            }
            case "format-table":
            case "format-list":
            case "format-wide":
            case "format-custom":
                return new InferredType { Name = "FormatData", IsFormatData = true, Source = raw };
            default:
            {
                var help = _ctx.Kb.GetCommand(name);
                if (help == null) return null;
                var types = help.OutputTypes.Where(t => t is not ("None" or "System.Object" or "PSCustomObject" or "Same as input")).ToList();
                if (types.Count == 1 && _types.Get(types[0]) is { } tm) return new InferredType { Name = tm.Name, Members = tm, Source = raw };
                return null;
            }
        }
    }

    /// <summary>Property names in a -Property argument (constants and calculated properties), null if not static.</summary>
    public static List<string>? PropertyNames(ExpressionAst e)
    {
        var list = new List<string>();
        IEnumerable<ExpressionAst> items = e is ArrayLiteralAst al ? al.Elements : new[] { e };
        foreach (var item in items)
        {
            switch (item)
            {
                case StringConstantExpressionAst s:
                    list.Add(s.Value);
                    break;
                case HashtableAst h:
                {
                    var key = h.KeyValuePairs.FirstOrDefault(kv => kv.Item1 is StringConstantExpressionAst k &&
                        (k.Value.Equals("Name", StringComparison.OrdinalIgnoreCase) || k.Value.Equals("N", StringComparison.OrdinalIgnoreCase)
                         || k.Value.Equals("Label", StringComparison.OrdinalIgnoreCase) || k.Value.Equals("L", StringComparison.OrdinalIgnoreCase)));
                    if (key == null) return null;
                    var val = key.Item2 is PipelineAst pa ? pa.GetPureExpression() : (key.Item2 as CommandExpressionAst)?.Expression;
                    if (val is StringConstantExpressionAst vs) list.Add(vs.Value);
                    else return null;
                    break;
                }
                default:
                    return null;
            }
        }
        return list;
    }
}

/// <summary>Arguments of a command bound to parameter names (named, switch and positional), without executing anything.</summary>
public sealed class CommandArgs
{
    public List<(string Name, CommandParameterAst Ast, ExpressionAst? Value, ParameterMeta? Param)> NamedArgs { get; } = new();
    public List<ExpressionAst> PositionalArgs { get; } = new();
    public bool HasSplat { get; private set; }

    public static CommandArgs Bind(CommandAst cmd, CommandMeta? meta)
    {
        var r = new CommandArgs();
        var els = cmd.CommandElements;
        for (int i = 1; i < els.Count; i++)
        {
            var el = els[i];
            if (el is CommandParameterAst cp)
            {
                ParameterMeta? pm = null;
                if (meta?.Parameters != null)
                {
                    var m = CommandDatabase.MatchParameter(meta, cp.ParameterName);
                    if (m.Kind is ParamMatchKind.Exact or ParamMatchKind.Prefix) pm = m.Parameter;
                }
                ExpressionAst? value = cp.Argument;
                if (value == null && pm != null && !pm.Switch && i + 1 < els.Count && els[i + 1] is not CommandParameterAst)
                {
                    value = els[i + 1] as ExpressionAst;
                    i++;
                }
                else if (value == null && pm == null && meta?.Parameters == null && i + 1 < els.Count && els[i + 1] is ExpressionAst next && !LooksLikeSwitchName(cp.ParameterName))
                {
                    // unknown command: assume "-Name value"
                    value = next;
                    i++;
                }
                r.NamedArgs.Add((pm?.Name ?? cp.ParameterName, cp, value, pm));
            }
            else if (el is VariableExpressionAst { Splatted: true })
            {
                r.HasSplat = true;
            }
            else if (el is ExpressionAst ex)
            {
                r.PositionalArgs.Add(ex);
            }
        }
        return r;
    }

    private static bool LooksLikeSwitchName(string n) =>
        n.Equals("Recurse", StringComparison.OrdinalIgnoreCase) || n.Equals("Force", StringComparison.OrdinalIgnoreCase)
        || n.Equals("WhatIf", StringComparison.OrdinalIgnoreCase) || n.Equals("File", StringComparison.OrdinalIgnoreCase);

    public bool Has(string name) => NamedArgs.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
        || (a.Param == null && name.StartsWith(a.Ast.ParameterName, StringComparison.OrdinalIgnoreCase) && a.Ast.ParameterName.Length >= 2));

    public ExpressionAst? Named(string name) => NamedArgs.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    public ExpressionAst? Positional(int i) => i < PositionalArgs.Count ? PositionalArgs[i] : null;
    public int PositionalCount => PositionalArgs.Count;
}
