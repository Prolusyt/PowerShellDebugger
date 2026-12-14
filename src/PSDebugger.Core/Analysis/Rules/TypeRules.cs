using System.Globalization;
using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD6001–PSD6009: types, comparisons and operators.</summary>
internal static class TypeRules
{
    private static readonly string[] SizeProperties = { "Length", "Size", "FreeSpace", "WorkingSet64", "WorkingSet", "PrivateMemorySize64", "VirtualMemorySize64", "PagedMemorySize64" };

    public static void Run(AnalysisContext ctx)
    {
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            var op = bin.Operator;

            // PSD6001: text (Read-Host) compared with a number
            if (IsRelational(op) || op is TokenKind.Ieq or TokenKind.Ine)
            {
                var lt = ctx.Types.OfExpression(bin.Left);
                if (lt is { IsString: true } && IsNumber(ctx, bin.Right) && bin.Left is VariableExpressionAst or MemberExpressionAst)
                {
                    bool relational = IsRelational(op);
                    if (relational || lt.FromReadHost)
                        ctx.Report("PSD6001", bin.Extent, A(("left", bin.Left.Extent.Text), ("right", bin.Right.Extent.Text), ("op", bin.ErrorPosition.Text),
                                ("source", lt.FromReadHost ? "Read-Host" : lt.Source), ("variant", relational ? "" : "equal")),
                            new[] { AnalysisContext.Insert(bin.Left.Extent.StartOffset, "[int]") },
                            severity: relational ? null : Severity.Information, category: relational ? null : DiagnosticCategory.PotentialProblem);
                }
            }

            // PSD6004: -contains used for a substring test
            if (op is TokenKind.Icontains or TokenKind.Ccontains or TokenKind.Inotcontains or TokenKind.Cnotcontains)
            {
                var lt = ctx.Types.OfExpression(bin.Left);
                bool leftIsText = lt is { IsString: true } || bin.Left is StringConstantExpressionAst or ExpandableStringExpressionAst
                    || bin.Left is MemberExpressionAst { Member: StringConstantExpressionAst ms } && Is(ms.Value, "Name", "FullName", "Extension", "BaseName", "DisplayName", "Path", "Line", "Message", "Description");
                if (leftIsText && bin.Right is StringConstantExpressionAst rs)
                {
                    bool not = op is TokenKind.Inotcontains or TokenKind.Cnotcontains;
                    var like = not ? "-notlike" : "-like";
                    var q = rs.StringConstantType == StringConstantType.SingleQuoted ? "'" : "\"";
                    var opExt = bin.ErrorPosition;
                    ctx.Report("PSD6004", bin.Extent, A(("left", bin.Left.Extent.Text), ("value", rs.Value), ("like", like)),
                        new[] { new TextEdit(opExt.StartOffset, opExt.EndOffset - opExt.StartOffset, like), AnalysisContext.Replace(rs.Extent, q + "*" + rs.Value + "*" + q) });
                }
            }

            // PSD6005: wildcard pattern used with -match ; PSD6006: -like without wildcard
            if (op is TokenKind.Imatch or TokenKind.Cmatch or TokenKind.Inotmatch or TokenKind.Cnotmatch && bin.Right is StringConstantExpressionAst re)
            {
                bool invalid = false;
                try { _ = new Regex(re.Value); } catch (ArgumentException) { invalid = true; }
                bool wildcardLike = Regex.IsMatch(re.Value, @"^\*|\*\.|^[^\\]*\?\w|\*$") && !re.Value.Contains(".*");
                // an unnecessary escape such as \_ is reported (with a better fix) by PSD6011
                if (invalid && PatternRules.FixEscapes(re.Value) != null) invalid = wildcardLike = false;
                if (invalid || wildcardLike)
                {
                    bool not = op is TokenKind.Inotmatch or TokenKind.Cnotmatch;
                    var like = not ? "-notlike" : "-like";
                    var opExt = bin.ErrorPosition;
                    ctx.Report("PSD6005", bin.Extent, A(("pattern", re.Value), ("like", like), ("variant", invalid ? "invalid" : "")),
                        new[] { new TextEdit(opExt.StartOffset, opExt.EndOffset - opExt.StartOffset, like) },
                        severity: invalid ? Severity.Error : null, category: invalid ? DiagnosticCategory.RuntimeError : null);
                }
            }
            if (op is TokenKind.Ilike or TokenKind.Clike or TokenKind.Inotlike or TokenKind.Cnotlike && bin.Right is StringConstantExpressionAst lk
                && lk.Value.IndexOfAny(new[] { '*', '?', '[' }) < 0
                && !PatternRules.LooksLikeRegex(lk.Value))   // a regular expression with -like is PSD6010 (use -match, not -eq)
            {
                bool not = op is TokenKind.Inotlike or TokenKind.Cnotlike;
                var opExt = bin.ErrorPosition;
                ctx.Report("PSD6006", bin.Extent, A(("pattern", lk.Value), ("eq", not ? "-ne" : "-eq")),
                    new[] { new TextEdit(opExt.StartOffset, opExt.EndOffset - opExt.StartOffset, not ? "-ne" : "-eq") });
            }

            // PSD6007: $null on the right side
            if (op is TokenKind.Ieq or TokenKind.Ine or TokenKind.Ceq or TokenKind.Cne && IsNull(bin.Right) && !IsNull(bin.Left))
            {
                var opText = bin.ErrorPosition.Text;
                ctx.Report("PSD6007", bin.Extent, A(("left", bin.Left.Extent.Text), ("op", opText)),
                    new[] { AnalysisContext.Replace(bin.Extent, "$null " + opText + " " + bin.Left.Extent.Text) });
            }

            // PSD6008: byte sizes compared with small numbers
            if (IsRelational(op))
            {
                CheckSize(ctx, bin, bin.Left, bin.Right);
                CheckSize(ctx, bin, bin.Right, bin.Left);
            }
        }

        // PSD6002: conversions that always fail
        foreach (var conv in ctx.Script.FindAll<ConvertExpressionAst>())
        {
            if (conv.Child is not StringConstantExpressionAst s) continue;
            var tn = conv.Type.TypeName.Name.ToLowerInvariant();
            if (EnumValues.Check(ctx, conv.Type.TypeName.Name, s, "enum")) continue;
            bool fails = tn switch
            {
                "int" or "int32" or "long" or "int64" or "byte" or "short" => !long.TryParse(s.Value.Trim(), NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out _)
                    && !Regex.IsMatch(s.Value.Trim(), @"^0x[0-9a-f]+$|^\d+(kb|mb|gb|tb)$", RegexOptions.IgnoreCase),
                "double" or "decimal" or "float" or "single" => !double.TryParse(s.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _),
                "datetime" => !DateTime.TryParse(s.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                "bool" or "boolean" => false,
                _ => false
            };
            if (fails) ctx.Report("PSD6002", conv.Extent, A(("type", conv.Type.TypeName.Name), ("value", s.Value),
                ("variant", tn == "datetime" ? "datetime" : s.Value.Contains(',') ? "comma" : "")));
        }

        // PSD6003: > / >= / < used as comparison inside conditions (they are redirections)
        foreach (var cond in VariableRules.Conditions(ctx.Script.Ast))
        {
            if (cond is not PipelineAst pl) continue;
            foreach (var el in pl.PipelineElements)
            {
                foreach (var red in el.Redirections.OfType<FileRedirectionAst>())
                {
                    if (red.FromStream != RedirectionStream.Output) continue;
                    var opText = red.Append ? ">>" : ">";
                    var target = red.Location.Extent.Text;
                    // "$zahl > 5" : the redirection token starts at red.Extent.StartOffset
                    var opStart = red.Extent.StartOffset;
                    bool ge = target.StartsWith('=');
                    if (ge) continue; // ">=" is reported by the syntax rules
                    var edits = new List<TextEdit>();
                    if (!red.Append)
                        edits.Add(new TextEdit(opStart, ge ? 2 : 1, ge ? "-ge" : "-gt"));
                    ctx.Report("PSD6003", red.Extent, A(("op", opText), ("ps", ge ? "-ge" : "-gt"), ("file", target.TrimStart('=')), ("variant", "")), edits);
                }
            }
        }
        CheckRandomRange(ctx);
    }

    /// <summary>
    /// PSD6009: Get-Random -Minimum 1 -Maximum 10 (or $zufall.Next(1, 10)) while the script's text says "1 bis 10":
    /// the upper limit is not included, so 10 never comes.
    /// </summary>
    private static void CheckRandomRange(AnalysisContext ctx)
    {
        var texts = ctx.Script.FindAll<StringConstantExpressionAst>().Select(s => s.Value)
            .Concat(ctx.Script.FindAll<ExpandableStringExpressionAst>().Select(s => s.Value))
            .Concat(ctx.Task.Comments.Split('\n')).ToList();   // the task text: "Zufallszahl von 1 bis 100"
        if (texts.Count == 0) return;
        void Check(ExpressionAst maxArg, long max, long? min, string call)
        {
            var range = new Regex(@"(?<![\d.,])(\d+)\s*(?:bis|und|-|–|to|and)\s*" + max + @"(?!\d|[.,]\d)", RegexOptions.IgnoreCase);
            foreach (var t in texts)
            {
                var m = range.Match(t);
                if (!m.Success || !long.TryParse(m.Groups[1].Value, out var low) || low >= max) continue;
                if (min != null && low != min) continue;
                ctx.Report("PSD6009", maxArg.Extent, A(("call", call), ("max", max.ToString()), ("top", (max - 1).ToString()), ("next", (max + 1).ToString()),
                        ("text", TextUtil.Shorten(m.Value, 40))),
                    new[] { AnalysisContext.Replace(maxArg.Extent, (max + 1).ToString()) });
                return;
            }
        }
        foreach (var cmd in Commands(ctx))
        {
            if (!Is(CanonicalName(ctx, cmd), "Get-Random")) continue;
            ExpressionAst? maxArg = null, minArg = null;
            var els = cmd.CommandElements;
            for (int k = 1; k < els.Count; k++)
            {
                if (els[k] is CommandParameterAst cp)
                {
                    var value = cp.Argument ?? (k + 1 < els.Count && els[k + 1] is ExpressionAst e && els[k + 1] is not CommandParameterAst ? e : null);
                    if (cp.Argument == null && value != null) k++;
                    if ("Maximum".StartsWith(cp.ParameterName, StringComparison.OrdinalIgnoreCase) && cp.ParameterName.Length >= 2) maxArg = value;
                    else if ("Minimum".StartsWith(cp.ParameterName, StringComparison.OrdinalIgnoreCase) && cp.ParameterName.Length >= 2) minArg = value;
                    else if (Is(cp.ParameterName, "InputObject", "Count", "SetSeed", "Shuffle")) { maxArg = null; break; }
                    continue;
                }
                maxArg ??= els[k] as ExpressionAst;   // Get-Random 10: the first positional value is -Maximum
            }
            // Get-Random -Minimum $unten -Maximum $oben with "zwischen $unten und $oben" in a text
            if (maxArg is VariableExpressionAst mv && minArg is VariableExpressionAst nv)
            {
                var pattern = new Regex(@"\$\{?" + Regex.Escape(nv.VariablePath.UserPath) + @"\}?\s*(?:bis|und|-|–|to|and)\s*\$\{?" + Regex.Escape(mv.VariablePath.UserPath) + @"\b", RegexOptions.IgnoreCase);
                var hit = ctx.Script.FindAll<ExpandableStringExpressionAst>().Select(x => pattern.Match(x.Value)).FirstOrDefault(x => x.Success);
                if (hit != null)
                    ctx.Report("PSD6009", maxArg.Extent, A(("call", "Get-Random"), ("max", maxArg.Extent.Text), ("top", maxArg.Extent.Text + " - 1"),
                            ("next", "(" + maxArg.Extent.Text + " + 1)"), ("text", TextUtil.Shorten(hit.Value, 40))),
                        new[] { AnalysisContext.Replace(maxArg.Extent, "(" + maxArg.Extent.Text + " + 1)") });
                continue;
            }
            if (maxArg is ConstantExpressionAst { Value: int or long } mc)
                Check(maxArg, Convert.ToInt64(mc.Value, CultureInfo.InvariantCulture),
                      minArg is ConstantExpressionAst { Value: int or long } nc ? Convert.ToInt64(nc.Value, CultureInfo.InvariantCulture) : null, "Get-Random");
        }
        foreach (var inv in ctx.Script.FindAll<InvokeMemberExpressionAst>())
        {
            if (inv.Static || inv.Member is not StringConstantExpressionAst { Value: var mn } || !mn.Equals("Next", StringComparison.OrdinalIgnoreCase)) continue;
            if (inv.Arguments is not { Count: 1 or 2 } a || a[^1] is not ConstantExpressionAst { Value: int or long } top) continue;
            InferredType? t = null;
            try { t = ctx.Types.OfExpression(inv.Expression); } catch { /* best effort */ }
            bool isRandom = t?.Name == "System.Random" || inv.Expression is MemberExpressionAst { Static: true, Expression: TypeExpressionAst te } && te.TypeName.Name.EndsWith("Random", StringComparison.OrdinalIgnoreCase);
            if (!isRandom) continue;
            long? low = a.Count == 2 && a[0] is ConstantExpressionAst { Value: int or long } lc ? Convert.ToInt64(lc.Value, CultureInfo.InvariantCulture) : a.Count == 1 ? 0 : null;
            Check(a[^1], Convert.ToInt64(top.Value, CultureInfo.InvariantCulture), low, ".Next()");
        }
    }

    private static bool IsNull(ExpressionAst e) => e is VariableExpressionAst v && v.VariablePath.UserPath.Equals("null", StringComparison.OrdinalIgnoreCase);

    private static bool IsNumber(AnalysisContext ctx, ExpressionAst e) =>
        e is ConstantExpressionAst { Value: int or long or double or decimal }
        || ctx.Types.OfExpression(e) is { IsNumeric: true };

    /// <summary>.Length -gt $MinSize where $MinSize is a small number without KB/MB/GB.</summary>
    private static void CheckSize(AnalysisContext ctx, BinaryExpressionAst bin, ExpressionAst sizeSide, ExpressionAst other)
    {
        if (sizeSide is not MemberExpressionAst { Member: StringConstantExpressionAst m } mem || !Is(m.Value, SizeProperties)) return;
        var owner = ctx.Types.OfExpression(mem.Expression);
        if (owner == null || owner.IsString || owner.HasProperty(m.Value) != true) return;
        double? small = other switch
        {
            ConstantExpressionAst { Value: int i } => i,
            ConstantExpressionAst { Value: double d } => d,
            VariableExpressionAst v => ParamDefault(v),
            _ => null
        };
        bool nameHint = other is VariableExpressionAst nv && Regex.IsMatch(nv.VariablePath.UserPath, "(MB|GB|KB|Size|Groesse|Größe|Grenze|Limit)$", RegexOptions.IgnoreCase);
        if (small == null && !nameHint) return;
        if (small != null && small >= 1024) return;
        if (other is ConstantExpressionAst && small == 0) return;
        var unit = other is VariableExpressionAst uv && uv.VariablePath.UserPath.EndsWith("GB", StringComparison.OrdinalIgnoreCase) ? "1GB"
            : other is VariableExpressionAst kv && kv.VariablePath.UserPath.EndsWith("KB", StringComparison.OrdinalIgnoreCase) ? "1KB" : "1MB";
        ctx.Report("PSD6008", bin.Extent, A(("size", mem.Extent.Text), ("value", other.Extent.Text), ("unit", unit), ("property", m.Value)),
            new[] { AnalysisContext.Replace(other.Extent, "(" + other.Extent.Text + " * " + unit + ")") });
    }

    private static double? ParamDefault(VariableExpressionAst v)
    {
        var p = TypeInference.FindParameter(TypeInference.ScopeOf(v), v.VariablePath.UserPath);
        if (p?.DefaultValue is ConstantExpressionAst { Value: int i }) return i;
        if (p?.DefaultValue is ConstantExpressionAst { Value: double d }) return d;
        return null;
    }
}
