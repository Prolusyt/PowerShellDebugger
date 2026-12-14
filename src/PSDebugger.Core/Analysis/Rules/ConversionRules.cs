using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Number bases, conversions, value checks and random ranges:
/// PSD6015 [Convert] with a wrong base, PSD6016 conversion of user input without error handling / NaN / prefixes,
/// PSD6017 typed parameter checked with -is/-isnot or $null, PSD6019 Get-Random minimum not below maximum,
/// PSD3008 swapping two variables without a helper variable, PSD6002 (paramDefault) typed parameter with an impossible default.
/// </summary>
internal static class ConversionRules
{
    private static readonly Regex HexWords = new(@"hex|sedezimal|base\s*16|basis\s*16|16er", RegexOptions.IgnoreCase);
    private static readonly Regex BinWords = new(@"bin(ä|ae|a)r|binary|dual|base\s*2\b|basis\s*2\b|bits?\b", RegexOptions.IgnoreCase);
    private static readonly Regex OctWords = new(@"oktal|octal|base\s*8\b|basis\s*8\b", RegexOptions.IgnoreCase);

    public static void Run(AnalysisContext ctx)
    {
        ConvertCalls(ctx);
        NaNComparisons(ctx);
        TypedParameters(ctx);
        RandomBounds(ctx);
        Swaps(ctx);
    }

    // ------------------------------------------------------------------ PSD6015 / PSD6016 [Convert]::ToInt32(x, base)

    private static void ConvertCalls(AnalysisContext ctx)
    {
        foreach (var inv in ctx.Script.FindAll<InvokeMemberExpressionAst>())
        {
            if (!inv.Static || inv.Expression is not TypeExpressionAst te || !te.TypeName.Name.EndsWith("Convert", StringComparison.OrdinalIgnoreCase)) continue;
            if (inv.Member is not StringConstantExpressionAst { Value: var method } || inv.Arguments is not { Count: 2 } args) continue;
            bool toNumber = Regex.IsMatch(method, @"^To(U?Int(16|32|64)|S?Byte)$", RegexOptions.IgnoreCase);
            bool toText = method.Equals("ToString", StringComparison.OrdinalIgnoreCase);
            if (!toNumber && !toText) continue;
            var baseValue = Flow.Int(args[1]);
            var input = args[0];

            // only 2, 8, 10 and 16 exist
            if (baseValue is { } b && b is not (2 or 8 or 10 or 16))
            {
                ctx.Report("PSD6015", args[1].Extent, A(("call", "[Convert]::" + method), ("base", b.ToString()), ("variant", "invalidBase")),
                    severity: Severity.Error, category: DiagnosticCategory.RuntimeError);
                continue;
            }

            // the words around say "hex"/"binär", the base says something else
            var inputBase = InputBase(ctx, input);
            if (baseValue is { } bv && toNumber)
            {
                // ToInt32($hex, 2): the INPUT is hexadecimal → the base describes the input
                int? wanted = inputBase;
                if (wanted != null && wanted != bv)
                    ctx.Report("PSD6015", args[1].Extent, A(("call", "[Convert]::" + method), ("base", bv.ToString()), ("wanted", wanted.ToString()!),
                            ("input", input.Extent.Text), ("variant", wanted == 16 ? "hexBase" : wanted == 2 ? "binBase" : "octBase")),
                        new[] { AnalysisContext.Replace(args[1].Extent, wanted.ToString()!) }, suggestion: true);
            }
            if (baseValue is { } tb && toText)
            {
                // ToString($x, 16) where the RESULT should be binary
                var target = TaskContext.AssignedVariable(inv) is { } an ? TaskContext.SplitName(an) : "";
                int? wanted = HexWords.IsMatch(target) && !BinWords.IsMatch(target) ? 16 : BinWords.IsMatch(target) && !HexWords.IsMatch(target) ? 2 : null;
                if (wanted != null && wanted != tb)
                    ctx.Report("PSD6015", args[1].Extent, A(("call", "[Convert]::" + method), ("base", tb.ToString()), ("wanted", wanted.ToString()!),
                            ("input", input.Extent.Text), ("variant", wanted == 16 ? "hexResult" : "binResult")),
                        new[] { AnalysisContext.Replace(args[1].Extent, wanted.ToString()!) }, suggestion: true);
                // [Convert]::ToString($hexText, 2): text input is read as a DECIMAL number ("1A" fails, "12" becomes 1100)
                if (IsText(ctx, input) && inputBase == 16)
                    ctx.Report("PSD6015", input.Extent, A(("call", "[Convert]::ToString"), ("base", tb.ToString()), ("input", input.Extent.Text),
                            ("nested", "[Convert]::ToInt32(" + input.Extent.Text + ", 16)"), ("variant", "textInput")),
                        new[] { AnalysisContext.Replace(input.Extent, "[Convert]::ToInt32(" + input.Extent.Text + ", 16)") }, suggestion: true);
            }

            // PSD6016: user input converted without try/catch or check
            if (toNumber && FromUser(ctx, input) is { } source && !Flow.InsideTry(inv) && !Validated(ctx, inv, Var(input)))
            {
                var st = TaskContext.OuterStatement(inv);
                List<TextEdit>? edits = null;
                if (st != null && Flow.OnOwnLines(ctx, st) && st.Parent is StatementBlockAst or NamedBlockAst)
                {
                    var nl = Flow.NewLine(ctx);
                    var ind = Flow.IndentOf(ctx, st);
                    edits = new List<TextEdit>
                    {
                        AnalysisContext.Replace(st.Extent, "try {" + nl + ind + "    " + st.Extent.Text + nl + ind + "}" + nl + ind
                            + "catch {" + nl + ind + "    Write-Host \"" + Localization.Loc.Pick("Ungültige Eingabe", "Invalid input") + ": " + EscapeForDq(input.Extent.Text) + "\" -ForegroundColor Red" + nl + ind + "    return" + nl + ind + "}")
                    };
                }
                ctx.Report("PSD6016", inv.Extent, A(("call", "[Convert]::" + method), ("input", input.Extent.Text), ("source", source),
                        ("base", baseValue?.ToString() ?? args[1].Extent.Text), ("variant", "noTry")), edits,
                    severity: Severity.Information, category: DiagnosticCategory.PotentialProblem, suggestion: true);
            }

            // PSD6016: prefixes and suffixes the conversion does not understand (0b1010, 1Fh)
            if (toNumber && baseValue is { } pb && (pb == 2 || pb == 16))
            {
                var prefixRx = pb == 2 ? new Regex(@"\b0b[01]+\b", RegexOptions.IgnoreCase) : new Regex(@"\b(?=[0-9a-f]*\d)[0-9a-f]{2,}h\b", RegexOptions.IgnoreCase);
                var text = ctx.Task.AllText;
                var hit = prefixRx.Match(text);
                bool handled = Regex.IsMatch(ctx.Script.Text, pb == 2 ? @"0b|Trim(Start)?\(|Substring\(2|-replace" : @"TrimEnd|Trim\(|-replace|Substring\(|-match", RegexOptions.IgnoreCase);
                if (hit.Success && !handled && FromUser(ctx, input) != null)
                    ctx.Report("PSD6016", inv.Extent, A(("call", "[Convert]::" + method), ("input", input.Extent.Text), ("example", hit.Value),
                            ("variant", pb == 2 ? "prefix0b" : "suffixH")),
                        severity: Severity.Warning, category: DiagnosticCategory.PotentialProblem);
            }
        }
    }

    private static string EscapeForDq(string s) => s.Replace("`", "``").Replace("\"", "`\"");

    private static string Var(ExpressionAst e) => e switch
    {
        VariableExpressionAst v => v.VariablePath.UserPath,
        ConvertExpressionAst c => Var(c.Child),
        MemberExpressionAst { Expression: var inner } => Var(inner),
        _ => ""
    };

    private static List<int> Bases(string text)
    {
        var list = new List<int>();
        if (HexWords.IsMatch(text)) list.Add(16);
        if (BinWords.IsMatch(text)) list.Add(2);
        if (OctWords.IsMatch(text)) list.Add(8);
        return list;
    }

    /// <summary>
    /// The number base of the INPUT of a conversion: from the variable name ($hex, $binaer), else from the prompt and the
    /// comment above. When these name two bases ("Binärzahl in Hex umwandeln"), the conversion the script performs
    /// decides: a base the script converts TO ([Convert]::ToString($zahl, 16)) is the output, not the input.
    /// Null when it stays unclear.
    /// </summary>
    private static int? InputBase(AnalysisContext ctx, ExpressionAst input)
    {
        var fromName = Bases(TaskContext.SplitName(Var(input)));
        if (fromName.Count == 1) return fromName[0];
        var named = Bases(TaskContext.SplitName(Var(input)) + "\n" + InputPrompt(ctx, input));
        if (named.Count <= 1) return named.Count == 1 ? named[0] : null;
        var outputs = ctx.Script.FindAll<InvokeMemberExpressionAst>()
            .Where(i => i.Static && i.Expression is TypeExpressionAst t && t.TypeName.Name.EndsWith("Convert", StringComparison.OrdinalIgnoreCase)
                        && i.Member is StringConstantExpressionAst { Value: var m } && m.Equals("ToString", StringComparison.OrdinalIgnoreCase)
                        && i.Arguments is { Count: 2 })
            .Select(i => Flow.Int(i.Arguments![1])).OfType<long>().ToHashSet();
        var rest = named.Where(b => !outputs.Contains(b)).ToList();
        return rest.Count == 1 ? rest[0] : null;
    }

    /// <summary>The text of the Read-Host prompt that filled the variable (it often says "Hexadezimalzahl eingeben").</summary>
    private static string InputPrompt(AnalysisContext ctx, ExpressionAst e)
    {
        if (e is not VariableExpressionAst v || Flow.LastAssignment(ctx, v) is not { } asg) return "";
        return string.Join(" ", asg.Right.FindAll(x => x is StringConstantExpressionAst or ExpandableStringExpressionAst, true).Select(x => x.Extent.Text))
               + " " + ctx.Task.CommentsAbove(asg.Extent.StartLineNumber, 2);
    }

    private static bool IsText(AnalysisContext ctx, ExpressionAst e) =>
        e is StringConstantExpressionAst or ExpandableStringExpressionAst || FromUser(ctx, e) != null
        || e is VariableExpressionAst v && TypeInference.FindParameter(TypeInference.ScopeOf(v), v.VariablePath.UserPath) is { } p
           && p.StaticType == typeof(string);

    /// <summary>"Read-Host", "$args", "Parameter" when the value comes from the user as text.</summary>
    private static string? FromUser(AnalysisContext ctx, ExpressionAst e)
    {
        if (e is IndexExpressionAst { Target: VariableExpressionAst av } && av.VariablePath.UserPath.Equals("args", StringComparison.OrdinalIgnoreCase)) return "$args";
        if (e is not VariableExpressionAst v) return null;
        var asg = Flow.LastAssignment(ctx, v);
        if (asg?.Right is PipelineAst p && p.PipelineElements.Count >= 1 && p.PipelineElements[0] is CommandAst c && Is(CanonicalName(ctx, c), "Read-Host")) return "Read-Host";
        if (asg == null && TypeInference.FindParameter(TypeInference.ScopeOf(v), v.VariablePath.UserPath) is { } prm
            && (prm.StaticType == typeof(string) || prm.StaticType == typeof(object))) return "Parameter";
        return null;
    }

    /// <summary>The input is checked before the conversion (-match '^[0-9A-F]+$', TryParse, ValidatePattern …).</summary>
    private static bool Validated(AnalysisContext ctx, Ast call, string name)
    {
        if (name.Length == 0) return false;
        for (var a = call.Parent; a != null; a = a.Parent)
        {
            if (a is IfStatementAst ifs && ifs.Clauses.Any(c => Regex.IsMatch(c.Item1.Extent.Text, @"-match|-notmatch|TryParse|-like|-as\s", RegexOptions.IgnoreCase))) return true;
            if (a is LoopStatementAst l && l.Condition != null && Regex.IsMatch(l.Condition.Extent.Text, @"-match|-notmatch", RegexOptions.IgnoreCase)) return true;
        }
        var scope = TypeInference.ScopeOf(call);
        if (TypeInference.FindParameter(scope, name) is { } p && p.Attributes.Any(at => Regex.IsMatch(at.TypeName.Name, "^Validate(Pattern|Set|Script)", RegexOptions.IgnoreCase))) return true;
        // an earlier "if ($x -notmatch …) { … exit/return }"
        return scope.Find(x => x is IfStatementAst g && g.Extent.EndOffset < call.Extent.StartOffset
            && Regex.IsMatch(g.Clauses[0].Item1.Extent.Text, @"-match|-notmatch|TryParse", RegexOptions.IgnoreCase)
            && g.Clauses[0].Item1.Extent.Text.Contains("$" + name, StringComparison.OrdinalIgnoreCase), true) != null;
    }

    // ------------------------------------------------------------------ PSD6016 nan: $x -eq [double]::NaN is never true

    private static void NaNComparisons(AnalysisContext ctx)
    {
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            if (bin.Operator is not (TokenKind.Ieq or TokenKind.Ine or TokenKind.Ceq or TokenKind.Cne)) continue;
            ExpressionAst? other = IsNaN(bin.Right) ? bin.Left : IsNaN(bin.Left) ? bin.Right : null;
            if (other == null) continue;
            bool not = bin.Operator is TokenKind.Ine or TokenKind.Cne;
            var replacement = (not ? "-not " : "") + "[double]::IsNaN(" + other.Extent.Text + ")";
            ctx.Report("PSD6016", bin.Extent, A(("expr", bin.Extent.Text), ("replacement", replacement), ("variant", "nan")),
                new[] { AnalysisContext.Replace(bin.Extent, replacement) }, severity: Severity.Warning, category: DiagnosticCategory.LikelyLogicError);
        }
    }

    private static bool IsNaN(ExpressionAst e) =>
        e is MemberExpressionAst { Static: true, Expression: TypeExpressionAst t, Member: StringConstantExpressionAst { Value: var m } }
        && m.Equals("NaN", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(t.TypeName.Name, "^(System\\.)?(double|single|float)$", RegexOptions.IgnoreCase);

    // ------------------------------------------------------------------ PSD6017 / PSD6002 typed parameters

    private static readonly Dictionary<string, Type> Numeric = new(StringComparer.OrdinalIgnoreCase)
    {
        ["int"] = typeof(int), ["int32"] = typeof(int), ["long"] = typeof(long), ["int64"] = typeof(long),
        ["double"] = typeof(double), ["decimal"] = typeof(decimal), ["byte"] = typeof(byte), ["float"] = typeof(float), ["single"] = typeof(float),
    };

    private static void TypedParameters(AnalysisContext ctx)
    {
        foreach (var p in ctx.Script.FindAll<ParameterAst>())
        {
            var constraint = p.Attributes.OfType<TypeConstraintAst>().FirstOrDefault();
            if (constraint == null) continue;
            var typeName = constraint.TypeName.Name;
            var name = p.Name.VariablePath.UserPath;
            Ast scope = p.Parent is FunctionDefinitionAst fd ? fd.Body : p.Parent?.Parent ?? p;   // param block → script block, f($x) → function body

            // [int]$Zahl = "abc": the default can never be converted. PowerShell's own conversion decides:
            // "0xFF" (255), "1kb" (1024), "" (0) and " 12 " are valid defaults.
            if (Numeric.TryGetValue(typeName, out var numType) && p.DefaultValue is StringConstantExpressionAst dv && !ConvertsTo(dv.Value, numType))
                ctx.Report("PSD6002", dv.Extent, A(("type", typeName), ("value", dv.Value), ("variant", "paramDefault")));
            // [ConsoleColor]$Farbe = "Gelb": not a name of the enumeration
            if (p.DefaultValue is StringConstantExpressionAst ev)
                EnumValues.Check(ctx, typeName, ev, "enumDefault");

            // [Parameter(Mandatory)] with a default value: the default is never used
            if (p.DefaultValue != null && p.Attributes.OfType<AttributeAst>().Any(at => at.TypeName.Name.Equals("Parameter", StringComparison.OrdinalIgnoreCase)
                    && at.NamedArguments.Any(na => na.ArgumentName.Equals("Mandatory", StringComparison.OrdinalIgnoreCase)
                        && (na.ExpressionOmitted || na.Argument is VariableExpressionAst { VariablePath.UserPath: var tv } && tv.Equals("true", StringComparison.OrdinalIgnoreCase)))))
                ctx.Report("PSD6017", p.DefaultValue.Extent, A(("name", "$" + name), ("type", typeName), ("default", p.DefaultValue.Extent.Text), ("variant", "mandatoryDefault")),
                    severity: Severity.Information, category: DiagnosticCategory.PotentialProblem);

            // only types that PowerShell fills with a value even when nothing is passed (0, $false, ""): an array,
            // [datetime], [hashtable] … parameter stays $null without an argument, then -isnot is $true
            bool alwaysFilled = Numeric.ContainsKey(typeName) || Is(typeName, "string", "bool", "boolean");
            foreach (var bin in scope.FindAll(x => x is BinaryExpressionAst, true).Cast<BinaryExpressionAst>())
            {
                if (!alwaysFilled) break;
                if (TypeInference.ScopeOf(bin) != TypeInference.ScopeOf(p)) continue;
                if (bin.Left is not VariableExpressionAst lv || !lv.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                if (Flow.Assignments(scope, name).Count > 0) continue;   // reassigned: the type constraint still holds, but keep it simple
                // [int]$Zahl … if ($Zahl -isnot [int]): the value is ALWAYS an int (or the call already failed)
                if (bin.Operator is TokenKind.Is or TokenKind.IsNot && bin.Right is TypeExpressionAst rt
                    && (rt.TypeName.Name.Equals(typeName, StringComparison.OrdinalIgnoreCase) || Numeric.TryGetValue(rt.TypeName.Name, out var t1) && Numeric.TryGetValue(typeName, out var t2) && t1 == t2))
                    ctx.Report("PSD6017", bin.Extent, A(("name", "$" + name), ("type", typeName), ("expr", bin.Extent.Text),
                        ("always", bin.Operator == TokenKind.Is ? "$true" : "$false"), ("variant", "isType")));
            }
            // [int]$Zahl … if ($null -eq $Zahl) / if (-not $Zahl): an int is never $null (it becomes 0)
            if (Numeric.ContainsKey(typeName) || typeName.Equals("string", StringComparison.OrdinalIgnoreCase))
                foreach (var bin in scope.FindAll(x => x is BinaryExpressionAst b && b.Operator is TokenKind.Ieq or TokenKind.Ine
                             && (IsNullVar(b.Left) && IsVar(b.Right, name) || IsNullVar(b.Right) && IsVar(b.Left, name)), true).Cast<BinaryExpressionAst>())
                {
                    if (TypeInference.ScopeOf(bin) != TypeInference.ScopeOf(p) || Flow.Assignments(scope, name).Count > 0) continue;
                    bool isString = typeName.Equals("string", StringComparison.OrdinalIgnoreCase);
                    var replacement = isString ? "[string]::IsNullOrEmpty($" + name + ")" : null;
                    if (replacement != null && bin.Operator == TokenKind.Ine) replacement = "-not " + replacement;
                    ctx.Report("PSD6017", bin.Extent, A(("name", "$" + name), ("type", typeName), ("expr", bin.Extent.Text),
                            ("empty", isString ? "\"\"" : "0"), ("variant", isString ? "nullString" : "nullNumber")),
                        replacement != null ? new[] { AnalysisContext.Replace(bin.Extent, replacement) } : null,
                        severity: Severity.Warning);
                }
        }
    }

    /// <summary>Can PowerShell convert the text to the type (the same conversion as for a typed parameter)?</summary>
    private static bool ConvertsTo(string text, Type type)
    {
        try { return System.Management.Automation.LanguagePrimitives.TryConvertTo(text, type, System.Globalization.CultureInfo.InvariantCulture, out _); }
        catch (Exception) { return true; }   // unsure: no error is reported
    }

    private static bool IsNullVar(ExpressionAst e) => e is VariableExpressionAst v && v.VariablePath.UserPath.Equals("null", StringComparison.OrdinalIgnoreCase);
    private static bool IsVar(ExpressionAst e, string name) => e is VariableExpressionAst v && v.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase);

    // ------------------------------------------------------------------ PSD6019 Get-Random -Minimum ≥ -Maximum

    private static void RandomBounds(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            if (!Is(CanonicalName(ctx, cmd), "Get-Random")) continue;
            var a = CommandArgs.Bind(cmd, ctx.Resolve("Get-Random"));
            var minArg = a.Named("Minimum");
            var maxArg = a.Named("Maximum") ?? (a.Has("InputObject") ? null : a.Positional(0));
            if (minArg == null || maxArg == null) continue;
            long? min = Flow.Int(minArg), max = Flow.Int(maxArg);
            if (min != null && max != null && min >= max)
            {
                bool equal = min == max;
                ctx.Report("PSD6019", cmd.Extent, A(("min", min.ToString()!), ("max", max.ToString()!), ("call", TextUtil.Shorten(cmd.Extent.Text, 60)),
                        ("variant", equal ? "equal" : "greater")),
                    equal ? null : new[] { AnalysisContext.Replace(minArg.Extent, maxArg.Extent.Text), AnalysisContext.Replace(maxArg.Extent, minArg.Extent.Text) },
                    severity: Severity.Error, category: DiagnosticCategory.RuntimeError);
                continue;
            }
            // Get-Random -Minimum $max -Maximum $min
            if (minArg is VariableExpressionAst mv && maxArg is VariableExpressionAst xv
                && Regex.IsMatch(mv.VariablePath.UserPath, "max|ober|hoch|gro(ß|ss)|bis|ende", RegexOptions.IgnoreCase)
                && Regex.IsMatch(xv.VariablePath.UserPath, "min|unter|klein|niedrig|von|start", RegexOptions.IgnoreCase))
                ctx.Report("PSD6019", cmd.Extent, A(("min", minArg.Extent.Text), ("max", maxArg.Extent.Text), ("call", TextUtil.Shorten(cmd.Extent.Text, 60)), ("variant", "swappedNames")),
                    new[] { AnalysisContext.Replace(minArg.Extent, maxArg.Extent.Text), AnalysisContext.Replace(maxArg.Extent, minArg.Extent.Text) });
        }
    }

    // ------------------------------------------------------------------ PSD3008 $a = $b; $b = $a

    private static void Swaps(AnalysisContext ctx)
    {
        foreach (var block in ctx.Script.FindAll<StatementBlockAst>().Select(b => (IList<StatementAst>)b.Statements)
                     .Concat(ctx.Script.FindAll<NamedBlockAst>().Select(b => (IList<StatementAst>)b.Statements)))
        {
            for (int i = 0; i + 1 < block.Count; i++)
            {
                if (block[i] is not AssignmentStatementAst { Operator: TokenKind.Equals } s1 || block[i + 1] is not AssignmentStatementAst { Operator: TokenKind.Equals } s2) continue;
                if (s1.Left is not VariableExpressionAst a || s2.Left is not VariableExpressionAst b) continue;
                if (s1.Right is not CommandExpressionAst { Expression: VariableExpressionAst r1 } || s2.Right is not CommandExpressionAst { Expression: VariableExpressionAst r2 }) continue;
                string an = a.VariablePath.UserPath, bn = b.VariablePath.UserPath;
                if (an.Equals(bn, StringComparison.OrdinalIgnoreCase)) continue;
                if (!r1.VariablePath.UserPath.Equals(bn, StringComparison.OrdinalIgnoreCase) || !r2.VariablePath.UserPath.Equals(an, StringComparison.OrdinalIgnoreCase)) continue;
                var at = a.Extent.Text; var bt = b.Extent.Text;
                var between = ctx.Script.Text[s1.Extent.EndOffset..s2.Extent.StartOffset];
                bool plain = between.Trim() is "" or ";";
                ctx.Report("PSD3008", s1.Extent.StartOffset, s2.Extent.EndOffset, A(("a", at), ("b", bt), ("swap", at + ", " + bt + " = " + bt + ", " + at)),
                    plain ? new[] { new TextEdit(s1.Extent.StartOffset, s2.Extent.EndOffset - s1.Extent.StartOffset, at + ", " + bt + " = " + bt + ", " + at) } : null);
                i++;
            }
        }
    }
}
