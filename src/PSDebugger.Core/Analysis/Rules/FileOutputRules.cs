using System.Globalization;
using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// File extensions and written file sizes:
/// PSD4011 extension filters ("*.$Extension" with ".jpg" → "*..jpg", .Extension compared without dot, empty extension),
/// PSD6020 a file that should have an exact size gets a different one (UTF-16 in Out-File, line break, BOM, MB vs. MiB, -Append).
/// </summary>
internal static class FileOutputRules
{
    public static void Run(AnalysisContext ctx)
    {
        ExtensionFilters(ctx);
        ExtensionComparisons(ctx);
        FileSizes(ctx);
    }

    // ------------------------------------------------------------------ PSD4011

    private static void ExtensionFilters(AnalysisContext ctx)
    {
        foreach (var x in ctx.Script.FindAll<ExpandableStringExpressionAst>())
        {
            foreach (var v in x.NestedExpressions.OfType<VariableExpressionAst>())
            {
                var text = x.Extent.Text;
                int rel = v.Extent.StartOffset - x.Extent.StartOffset;
                if (rel < 1 || text[rel - 1] != '.' || rel < 2 || text[rel - 2] != '*') continue;   // "*.$Extension"
                var name = v.VariablePath.UserPath;
                var value = StaticString(ctx, v);
                if (value == null) continue;
                // the script normalises the value itself (TrimStart('.'), -replace '^\.', StartsWith("."))
                if (Regex.IsMatch(ctx.Script.Text, @"\$" + Regex.Escape(name) + @"(\.TrimStart|\.StartsWith|\.Trim\(|\s*-replace|\.Replace|\.Substring)", RegexOptions.IgnoreCase)) continue;
                if (value.StartsWith('.'))
                    ctx.Report("PSD4011", x.Extent, A(("filter", x.Value), ("name", "$" + name), ("value", value), ("result", "*." + value), ("variant", "doubleDot")),
                        new[] { new TextEdit(v.Extent.StartOffset - 1, 1, "") }, suggestion: true);
                else if (value.Length == 0 && !Regex.IsMatch(ctx.Script.Text, @"(\$" + Regex.Escape(name) + @"\s*-(eq|ne)\s*(""""|''|\$null))|IsNullOrEmpty\(\s*\$" + Regex.Escape(name) + @"|IsNullOrWhiteSpace\(\s*\$" + Regex.Escape(name) + @"|if\s*\(\s*-?n?o?t?\s*\$" + Regex.Escape(name) + @"\s*\)", RegexOptions.IgnoreCase))
                    ctx.Report("PSD4011", x.Extent, A(("filter", x.Value), ("name", "$" + name), ("value", value), ("result", "*."), ("variant", "emptyExtension")),
                        severity: Severity.Information, category: DiagnosticCategory.PotentialProblem);
            }
        }
    }

    /// <summary>$_.Extension -eq "jpg": .Extension always starts with a dot (".jpg").</summary>
    private static void ExtensionComparisons(AnalysisContext ctx)
    {
        void Check(Ast where, string member, ExpressionAst right)
        {
            if (!Is(member, "Extension")) return;
            if (right is StringConstantExpressionAst sc && sc.Value.Length > 0 && !sc.Value.StartsWith('.') && !sc.Value.Contains('*') && Regex.IsMatch(sc.Value, @"^\w{1,8}$"))
            {
                var off = Flow.ValueOffset(sc);
                ctx.Report("PSD4011", where.Extent, A(("value", sc.Value), ("correct", "." + sc.Value), ("variant", "extensionNoDot")),
                    off != null ? new[] { AnalysisContext.Insert(off.Value, ".") } : null);
            }
            else if (right is VariableExpressionAst rv && StaticString(ctx, rv) is { Length: > 0 } val && !val.StartsWith('.') && Regex.IsMatch(val, @"^\w{1,8}$")
                     && !Regex.IsMatch(ctx.Script.Text, @"\$" + Regex.Escape(rv.VariablePath.UserPath) + @"\s*=\s*[""']\.[""']\s*\+|StartsWith\(", RegexOptions.IgnoreCase))
            {
                var replacement = "(\".\" + " + rv.Extent.Text + ".TrimStart(\".\"))";
                ctx.Report("PSD4011", where.Extent, A(("value", val), ("correct", "." + val), ("name", rv.Extent.Text), ("variant", "extensionVariable")),
                    new[] { AnalysisContext.Replace(rv.Extent, replacement) }, suggestion: true);
            }
        }
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
            if (bin.Operator is TokenKind.Ieq or TokenKind.Ine or TokenKind.Ceq or TokenKind.Cne && bin.Left is MemberExpressionAst { Member: StringConstantExpressionAst m })
                Check(bin, m.Value, bin.Right);
        foreach (var cmd in Commands(ctx))
        {
            if (!Is(CanonicalName(ctx, cmd), "Where-Object")) continue;
            var els = cmd.CommandElements;
            for (int j = 1; j + 2 < els.Count; j++)
                if (els[j] is StringConstantExpressionAst prop && els[j + 1] is CommandParameterAst { ParameterName: var pn } && Regex.IsMatch(pn, "^[ic]?(eq|ne)$", RegexOptions.IgnoreCase)
                    && els[j + 2] is ExpressionAst right)
                    Check(cmd, prop.Value, right);
        }
    }

    // ------------------------------------------------------------------ PSD6020 exact file size

    /// <summary>"genau 1 MiB", "exactly 1,000 bytes", "genau 1.000 Byte" (thousands separators . , and space), "genau 1,5 MB".</summary>
    private static readonly Regex SizeWish = new(@"(genau|exakt|exactly|precisely|exact)\s+(?<n>\d{1,3}(?:[.,\u00A0\u202F ]\d{3})+(?![.,]?\d)|\d+(?:[.,]\d+)?)\s*(?<u>KiB|MiB|GiB|KB|MB|GB|kByte|Bytes?|B)\b", RegexOptions.IgnoreCase);
    private static readonly Regex NewlineAllowance = new(@"zeilenende|zeilenumbruch|cr\s*\+?\s*lf|\+\s*2\s*byte|newline|line\s*break|line\s*ending", RegexOptions.IgnoreCase);

    private static void FileSizes(AnalysisContext ctx)
    {
        var wish = SizeWish.Match(ctx.Task.Comments);
        if (!wish.Success) return;
        var line = ctx.Task.Comments.Split('\n').FirstOrDefault(l => l.Contains(wish.Value, StringComparison.Ordinal)) ?? "";
        bool allowance = NewlineAllowance.IsMatch(line);
        var number = wish.Groups["n"].Value;
        // 1.000 / 1,000 / 1 000 with groups of three digits: a thousands separator, not a decimal point
        number = Regex.IsMatch(number, @"^\d{1,3}([.,\u00A0\u202F ]\d{3})+$") ? Regex.Replace(number, @"[.,\u00A0\u202F ]", "") : number.Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n > 1e12) return;
        var unit = wish.Groups["u"].Value.ToUpperInvariant();
        bool decimalUnits = Regex.IsMatch(ctx.Task.Comments, @"1\.000\.000|1000000|dezimal|decimal|SI-Einheit", RegexOptions.IgnoreCase);
        long factor = unit switch
        {
            "KIB" => 1024, "MIB" => 1024 * 1024, "GIB" => 1024L * 1024 * 1024,
            "KB" or "KBYTE" => decimalUnits ? 1000 : 1024, "MB" => decimalUnits ? 1_000_000 : 1024 * 1024, "GB" => decimalUnits ? 1_000_000_000 : 1024L * 1024 * 1024,
            _ => 1
        };
        long target = (long)Math.Round(n * factor);
        if (target <= 0) return;

        foreach (var w in Writes(ctx))
        {
            var chars = CharCount(ctx, w.Content, 0);
            if (chars == null) continue;
            var (bom, perChar, newline, encName, note) = Encoding(ctx, w);
            long text = chars.Value * perChar;
            long actual = bom + text + (w.NoNewline ? 0 : newline);
            bool ok = actual == target || allowance && actual == target + newline && bom == 0 && text == target;
            string variant;
            List<TextEdit>? edits = null;
            if (w.Append)
            {
                // every run makes the file bigger: only the first run can reach the size
                Report(ctx, w, "append", target, actual, chars.Value, encName, null, "", "");
                continue;
            }
            if (ok) continue;
            string detail = "";
            if (perChar >= 2 || bom > 0)
            {
                variant = "encoding";
                // what makes the file bigger in THIS case: bytes per character, BOM, line ending
                var parts = new List<string> { Loc(perChar + " Byte pro Zeichen", perChar + (perChar == 1 ? " byte" : " bytes") + " per character") };
                if (bom > 0) parts.Add(Loc(bom + " Byte Kennung (BOM) am Anfang", bom + " bytes of marker (BOM) at the start"));
                if (!w.NoNewline && newline > 0) parts.Add(Loc(newline + " Byte für das Zeilenende", newline + " bytes for the line ending"));
                detail = string.Join(", ", parts);
                if (w.EncodingArg == null && w.Command != null && TaskContext.OuterStatement(w.Command) is { } ws && Flow.OnOwnLines(ctx, ws))
                {
                    var add = " -Encoding ascii" + (allowance || w.NoNewline ? "" : " -NoNewline");
                    edits = new List<TextEdit> { AnalysisContext.Insert(w.Command.Extent.EndOffset, add) };
                }
                else if (w.EncodingArg is StringConstantExpressionAst es)
                    edits = new List<TextEdit> { AnalysisContext.Replace(es.Extent, "ascii") };
            }
            else if (text == target && !w.NoNewline && !allowance)
            {
                variant = "newline";
                if (w.Command != null) edits = new List<TextEdit> { AnalysisContext.Insert(w.Command.Extent.EndOffset, " -NoNewline") };
            }
            else if (text != target && (text * 1000 == target * 1024 || text * 1024 == target * 1000 || text * 1_000_000 == target * 1_048_576 || text * 1_048_576 == target * 1_000_000))
                variant = "unit";
            else
                variant = "size";
            Report(ctx, w, variant, target, actual, chars.Value, encName, edits, detail, note);
        }
    }

    private static string Loc(string de, string en) => Localization.Loc.Pick(de, en);

    private static string Num(long n) => n.ToString("N0", CultureInfo.GetCultureInfo(Loc("de-DE", "en-US")));

    private static void Report(AnalysisContext ctx, Write w, string variant, long target, long actual, long chars, string encoding, List<TextEdit>? edits, string detail, string note) =>
        ctx.Report("PSD6020", w.Where.Extent, A(("target", Num(target)), ("actual", Num(actual)), ("chars", Num(chars)), ("encoding", encoding), ("command", w.Name),
                ("detail", detail), ("note", note), ("variant", variant)),
            edits, severity: variant == "append" ? Severity.Information : null, category: variant == "append" ? DiagnosticCategory.PotentialProblem : null,
            suggestion: true);

    private sealed record Write(Ast Where, CommandAst? Command, string Name, ExpressionAst Content, ExpressionAst? EncodingArg, bool NoNewline, bool Append);

    private static IEnumerable<Write> Writes(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var name = CanonicalName(ctx, cmd);
            if (!Is(name, "Out-File", "Set-Content", "Add-Content")) continue;
            var a = CommandArgs.Bind(cmd, ctx.Resolve(name));
            ExpressionAst? content = Is(name, "Out-File") ? a.Named("InputObject") : a.Named("Value") ?? (Is(name, "Set-Content", "Add-Content") ? a.Positional(1) : null);
            if (content == null && cmd.Parent is PipelineAst p && p.PipelineElements.IndexOf(cmd) == 1 && p.PipelineElements[0] is CommandExpressionAst ce)
                content = ce.Expression;
            if (content == null) continue;
            yield return new Write(cmd, cmd, name!, content, a.Named("Encoding"), a.Has("NoNewline"), Is(name, "Add-Content") || a.Has("Append"));
        }
        // "x" * 1MB > datei.txt
        foreach (var ce in ctx.Script.FindAll<CommandExpressionAst>())
            foreach (var red in ce.Redirections.OfType<FileRedirectionAst>())
                if (red.FromStream is RedirectionStream.Output or RedirectionStream.All)
                    yield return new Write(ce, null, red.Append ? ">>" : ">", ce.Expression, null, false, red.Append);
        // [IO.File]::WriteAllText($pfad, $text): UTF-8 without BOM, no line break
        foreach (var inv in ctx.Script.FindAll<InvokeMemberExpressionAst>())
            if (inv.Static && inv.Member is StringConstantExpressionAst { Value: var m } && m.Equals("WriteAllText", StringComparison.OrdinalIgnoreCase) && inv.Arguments is { Count: 2 } args)
                yield return new Write(inv, null, "WriteAllText", args[1], null, true, false);
    }

    /// <summary>
    /// Bytes for the BOM, per (ASCII) character and per line break, as Windows PowerShell 5.1 writes them (7.x when 5.1
    /// is not targeted), the name of the encoding and a note when the size differs between 5.1 and 7.
    /// </summary>
    private static (int Bom, int PerChar, int Newline, string Name, string Note) Encoding(AnalysisContext ctx, Write w)
    {
        bool ps51 = ctx.Targets51;
        var utf8 = Loc("UTF-8 (ohne BOM)", "UTF-8 (without BOM)");
        var utf8Bom = Loc("UTF-8 mit BOM", "UTF-8 with BOM");
        if (w.Name == "WriteAllText") return (0, 1, 0, utf8, "");
        var enc = (w.EncodingArg != null ? StaticString(ctx, w.EncodingArg) ?? w.EncodingArg.Extent.Text : null)?.ToLowerInvariant().Replace("-", "");
        if (enc == null)
        {
            if (!ps51) return (0, 1, 2, utf8, "");
            return Is(w.Name, "Out-File", ">", ">>")
                ? (2, 2, 4, Loc("Unicode (UTF-16 LE mit BOM)", "Unicode (UTF-16 LE with BOM)"),
                    Loc("So speichert Windows PowerShell 5.1 ohne -Encoding. PowerShell 7 speichert ohne -Encoding UTF-8 ohne BOM (1 Byte pro Zeichen) – das Skript verhält sich also je nach Version anders.",
                        "This is how Windows PowerShell 5.1 saves without -Encoding. PowerShell 7 saves UTF-8 without BOM (1 byte per character) – so the script behaves differently depending on the version."))
                : (0, 1, 2, Loc("ANSI (Standard)", "ANSI (default)"), "");
        }
        return enc switch
        {
            "ascii" or "default" or "oem" or "ansi" or "utf7" or "byte" or "string" => (0, 1, 2, enc == "ascii" ? "ASCII" : enc, ""),
            "utf8" => ps51
                ? (3, 1, 2, utf8Bom, Loc("In Windows PowerShell 5.1 schreibt -Encoding utf8 eine BOM; PowerShell 7 schreibt bei utf8 keine BOM (dort wäre die Datei 3 Byte kleiner).",
                    "In Windows PowerShell 5.1, -Encoding utf8 writes a BOM; PowerShell 7 writes no BOM for utf8 (the file would be 3 bytes smaller there)."))
                : (0, 1, 2, utf8, ""),
            "utf8bom" => (3, 1, 2, utf8Bom, ""),
            "utf8nobom" => (0, 1, 2, utf8, ""),
            "unicode" or "bigendianunicode" => (2, 2, 4, Loc("Unicode (UTF-16 mit BOM)", "Unicode (UTF-16 with BOM)"), ""),
            "utf32" or "bigendianutf32" => (4, 4, 8, Loc("UTF-32 mit BOM", "UTF-32 with BOM"), ""),
            _ => (0, 1, 2, enc, "")
        };
    }

    /// <summary>Number of characters of a constant text: "x" * 1MB, $muster * 65536, "abc".</summary>
    private static long? CharCount(AnalysisContext ctx, ExpressionAst? e, int depth)
    {
        if (e == null || depth > 4) return null;
        switch (e)
        {
            case StringConstantExpressionAst s: return s.Value.Length;
            case ExpandableStringExpressionAst x when x.NestedExpressions.Count == 0: return x.Value.Length;
            case BinaryExpressionAst { Operator: TokenKind.Multiply } b when CharCount(ctx, b.Left, depth + 1) is { } c && Flow.Int(b.Right) is { } k and >= 0: return c * k;
            case BinaryExpressionAst { Operator: TokenKind.Plus } b when CharCount(ctx, b.Left, depth + 1) is { } l && CharCount(ctx, b.Right, depth + 1) is { } r: return l + r;
            case ParenExpressionAst { Pipeline: PipelineAst { PipelineElements: [CommandExpressionAst ce] } }: return CharCount(ctx, ce.Expression, depth + 1);
            case VariableExpressionAst v:
            {
                if (Flow.Assignments(ctx.Script.Ast, v.VariablePath.UserPath).Count != 1 || Flow.HasOtherWriters(ctx.Script.Ast, v.VariablePath.UserPath)) return null;
                return Flow.LastAssignment(ctx, v)?.Right is CommandExpressionAst rc ? CharCount(ctx, rc.Expression, depth + 1) : null;
            }
            default: return null;
        }
    }
}
