using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD4001–PSD4007: paths and the working directory.</summary>
internal static class PathRules
{
    private static readonly string[] PathCommands =
    {
        "Get-ChildItem", "Get-Item", "Get-Content", "Set-Content", "Add-Content", "Clear-Content", "Remove-Item", "Copy-Item", "Move-Item",
        "Rename-Item", "New-Item", "Test-Path", "Out-File", "Import-Csv", "Export-Csv", "Get-ItemProperty", "Set-ItemProperty",
        "New-ItemProperty", "Remove-ItemProperty", "Set-Location", "Push-Location", "Resolve-Path", "Get-Acl", "Set-Acl", "Import-Clixml",
        "Export-Clixml", "Start-Process", "Invoke-Item", "Get-FileHash", "Expand-Archive", "Compress-Archive", "Select-String",
    };
    private static readonly string[] PathParams = { "Path", "LiteralPath", "FilePath", "Destination", "DestinationPath" };

    private static readonly Regex PathLikeName = new(@"(path|pfad|ordner|folder|dir|verzeichnis|root|ziel|quelle|destination|source)", RegexOptions.IgnoreCase);

    public static void Run(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var name = CanonicalName(ctx, cmd);
            if (name == null) continue;
            var meta = ctx.Resolve(name);
            var args = CommandArgs.Bind(cmd, meta);

            if (Is(name, PathCommands))
            {
                var pathArgs = args.NamedArgs.Where(a => Is(a.Name, PathParams)).Select(a => a.Value).Where(v => v != null).Select(v => v!).ToList();
                if (args.Named("Path") == null && args.Named("LiteralPath") == null && args.Named("FilePath") == null && args.Positional(0) is { } p0)
                    pathArgs.Add(p0);
                foreach (var pa in pathArgs) CheckPathArgument(ctx, name, pa);
            }

            // PSD4006: Join-Path with several child paths (PowerShell 7 only)
            if (Is(name, "Join-Path") && ctx.Targets51)
            {
                var children = new List<ExpressionAst>();
                var childNamed = args.Named("ChildPath");
                var parent = args.Named("Path");
                var extra = args.Named("AdditionalChildPath");
                var pos = args.PositionalArgs;
                ExpressionAst? baseExpr = parent ?? (pos.Count > 0 ? pos[0] : null);
                int posStart = parent == null ? 1 : 0;
                if (childNamed != null) children.Add(childNamed);
                children.AddRange(pos.Skip(posStart));
                if (extra != null) children.Add(extra);
                if (baseExpr != null && (children.Count > 1 || extra != null))
                {
                    // nested Join-Path calls work in 5.1 and 7
                    string nested = "Join-Path -Path " + baseExpr.Extent.Text + " -ChildPath " + children[0].Extent.Text;
                    foreach (var c in children.Skip(1))
                    {
                        IEnumerable<ExpressionAst> parts = c is ArrayLiteralAst al ? al.Elements : new[] { c };
                        foreach (var part in parts) nested = "Join-Path -Path (" + nested + ") -ChildPath " + part.Extent.Text;
                    }
                    bool only51 = !ctx.Targets7;
                    ctx.Report("PSD4006", cmd.Extent, A(("call", TextUtil.Shorten(cmd.Extent.Text, 80)), ("nested", nested)),
                        new[] { AnalysisContext.Replace(cmd.Extent, nested) },
                        severity: Severity.Error);
                }
            }

            // PSD4007: recursion through protected system folders
            if (Is(name, "Get-ChildItem") && args.Has("Recurse") && !args.Has("ErrorAction"))
            {
                var path = StaticString(ctx, args.Named("Path") ?? args.Named("LiteralPath") ?? args.Positional(0));
                var pathExpr = args.Named("Path") ?? args.Named("LiteralPath") ?? args.Positional(0);
                bool protectedRoot = path != null && Regex.IsMatch(path.TrimEnd('\\', '/'), @"^([A-Za-z]:|[A-Za-z]:\\(Windows|Users|Program Files( \(x86\))?|ProgramData)|\$env:(windir|SystemRoot|ProgramFiles|ProgramData|SystemDrive))$", RegexOptions.IgnoreCase)
                    || pathExpr?.Extent.Text.Trim('"').TrimEnd('\\') is "$env:windir" or "$env:SystemRoot" or "$env:SystemDrive" or "$env:ProgramFiles" or "C:" or "C:\\";
                if (protectedRoot)
                {
                    var insertAt = cmd.Extent.EndOffset;
                    ctx.Report("PSD4007", cmd.Extent, A(("path", path ?? pathExpr!.Extent.Text)),
                        new[] { AnalysisContext.Insert(insertAt, " -ErrorAction SilentlyContinue -ErrorVariable zugriffsFehler") });
                }
            }
        }

        // PSD4002: $PWD used to build paths of files that belong to the script
        foreach (var v in ctx.Script.FindAll<VariableExpressionAst>())
        {
            if (!v.VariablePath.UserPath.Equals("PWD", StringComparison.OrdinalIgnoreCase)) continue;
            Ast target = v.Parent is MemberExpressionAst me && me.Member.Extent.Text.Equals("Path", StringComparison.OrdinalIgnoreCase) ? me : v;
            bool buildsPath = target.Parent is BinaryExpressionAst { Operator: TokenKind.Plus } || target.Parent is ExpandableStringExpressionAst
                || (target.Parent is CommandParameterAst or CommandAst && EnclosingCommandName(ctx, target) is "Join-Path");
            if (!buildsPath)
            {
                var cmd = target.Parent as CommandAst ?? (target.Parent as CommandParameterAst)?.Parent as CommandAst;
                if (cmd != null && Is(CanonicalName(ctx, cmd), "Join-Path")) buildsPath = true;
            }
            if (!buildsPath) continue;
            ctx.Report("PSD4002", target.Extent, A(("code", target.Extent.Text)), new[] { AnalysisContext.Replace(target.Extent, "$PSScriptRoot") });
        }
        foreach (var es in ctx.Script.FindAll<ExpandableStringExpressionAst>())
        {
            // "$PWD\daten.txt" is found by the loop above via the nested expression; "$(Get-Location)\x" here
            foreach (var sub in es.NestedExpressions.OfType<SubExpressionAst>())
                if (Regex.IsMatch(sub.Extent.Text, @"^\$\(\s*(Get-Location|gl|pwd)\s*\)$", RegexOptions.IgnoreCase))
                    ctx.Report("PSD4002", sub.Extent, A(("code", sub.Extent.Text)), new[] { AnalysisContext.Replace(sub.Extent, "$PSScriptRoot") });
        }

        // PSD4003: path built by + without a separator
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            if (bin.Operator != TokenKind.Plus) continue;
            if (bin.Parent is BinaryExpressionAst { Operator: TokenKind.Plus } pb && pb.Left == bin) { }
            if (!IsPathLike(ctx, bin.Left)) continue;
            var right = bin.Right;
            if (right is StringConstantExpressionAst sc && (sc.Value.StartsWith('\\') || sc.Value.StartsWith('/') || !Regex.IsMatch(sc.Value, @"^\w"))) continue;
            if (right is ExpandableStringExpressionAst ex && (ex.Value.StartsWith('\\') || ex.Value.StartsWith('/'))) continue;
            if (EndsWithSeparator(bin.Left)) continue;
            if (right is ConstantExpressionAst { Value: int or long or double }) continue;
            var replacement = "Join-Path -Path " + bin.Left.Extent.Text + " -ChildPath " + right.Extent.Text;
            bool needsParens = bin.Parent is not CommandExpressionAst;
            ctx.Report("PSD4003", bin.Extent, A(("left", bin.Left.Extent.Text), ("right", right.Extent.Text), ("joined", replacement)),
                new[] { AnalysisContext.Replace(bin.Extent, needsParens ? "(" + replacement + ")" : replacement) });
        }
        foreach (var es in ctx.Script.FindAll<ExpandableStringExpressionAst>())
        {
            // "$ordner$name" : two values glued together without \ between them
            var m = Regex.Match(es.Value, @"^\$\{?(\w+)\}?\$\{?(\w+)\}?$");
            if (!m.Success || !PathLikeName.IsMatch(m.Groups[1].Value) || m.Groups[1].Value.Equals("env", StringComparison.OrdinalIgnoreCase)) continue;
            var parent = es.Parent;
            if (parent is CommandAst or CommandParameterAst || parent is AssignmentStatementAst || parent is CommandExpressionAst)
            {
                var fixedText = es.Extent.Text.Replace("$" + m.Groups[1].Value + "$", "$" + m.Groups[1].Value + "\\$");
                ctx.Report("PSD4003", es.Extent, A(("left", "$" + m.Groups[1].Value), ("right", "$" + m.Groups[2].Value), ("variant", "string")),
                    new[] { AnalysisContext.Replace(es.Extent, fixedText) });
            }
        }
    }

    private static string? EnclosingCommandName(AnalysisContext ctx, Ast a)
    {
        for (var p = a.Parent; p != null; p = p.Parent)
            if (p is CommandAst c) return CanonicalName(ctx, c);
            else if (p is StatementAst) return null;
        return null;
    }

    private static bool EndsWithSeparator(ExpressionAst e) =>
        e is StringConstantExpressionAst s && (s.Value.EndsWith('\\') || s.Value.EndsWith('/'))
        || e is ExpandableStringExpressionAst x && (x.Value.EndsWith('\\') || x.Value.EndsWith('/'))
        || e is BinaryExpressionAst { Operator: TokenKind.Plus } b && EndsWithSeparator(b.Right);

    /// <summary>Is the expression a folder path (by its origin or its name)?</summary>
    private static bool IsPathLike(AnalysisContext ctx, ExpressionAst e)
    {
        switch (e)
        {
            case VariableExpressionAst v:
            {
                var n = v.VariablePath.UserPath;
                if (Is(n, "PSScriptRoot", "HOME", "PWD", "env:TEMP", "env:TMP", "env:USERPROFILE", "env:windir", "env:APPDATA", "env:LOCALAPPDATA", "env:ProgramFiles", "env:SystemRoot")) return true;
                if (n.Equals("PSCommandPath", StringComparison.OrdinalIgnoreCase)) return false;
                // assigned from Join-Path / Get-Location / Split-Path -Parent
                var asg = ctx.Script.FindAll<AssignmentStatementAst>().Where(a => TypeInference.AssignedName(a.Left)?.Equals(n, StringComparison.OrdinalIgnoreCase) == true).ToList();
                if (asg.Any(a => a.Right is PipelineAst p && p.PipelineElements[0] is CommandAst c && Is(CanonicalName(ctx, c), "Join-Path", "Get-Location", "Split-Path", "Convert-Path", "Resolve-Path")))
                    return true;
                if (asg.Any(a => a.Right is CommandExpressionAst ce && StaticString(ctx, ce.Expression) is { } s && Regex.IsMatch(s, @"^([A-Za-z]:\\|\\\\|\.\\)"))) return true;
                return PathLikeName.IsMatch(n) && !Regex.IsMatch(n, "(name|datei|file|endung|extension)$", RegexOptions.IgnoreCase);
            }
            case MemberExpressionAst m:
                return Is(m.Member.Extent.Text, "FullName", "DirectoryName", "PSParentPath", "Path") && m.Member.Extent.Text != "Path" || Is(m.Member.Extent.Text, "DirectoryName");
            default:
                return false;
        }
    }

    private static void CheckPathArgument(AnalysisContext ctx, string cmdName, ExpressionAst arg)
    {
        string? value = arg switch
        {
            StringConstantExpressionAst s => s.Value,
            ExpandableStringExpressionAst x when x.NestedExpressions.Count == 0 => x.Value,
            _ => null
        };
        // a variable holding a literal string: check the literal where it is assigned
        if (value == null)
        {
            if (arg is VariableExpressionAst v)
            {
                var s = StaticString(ctx, v);
                if (s != null) CheckMalformed(ctx, cmdName, s, v, null);
            }
            return;
        }
        if (CheckMalformed(ctx, cmdName, value, arg, arg)) return;

        bool isRelative = !Regex.IsMatch(value, @"^([A-Za-z]:|\\\\|\\|/|~|[A-Za-z]+:)") && value != "." && value != ".." && value.Length > 0;
        if (isRelative && (Regex.IsMatch(value, @"^\.{1,2}[\\/]") || Regex.IsMatch(value, @"\.\w{1,5}$")) && !Is(cmdName, "Set-Location", "Push-Location", "Start-Process"))
        {
            var rel = Regex.Replace(value, @"^\.[\\/]", "");
            string q = arg is StringConstantExpressionAst { StringConstantType: StringConstantType.SingleQuoted } ? "'" : "\"";
            ctx.Report("PSD4001", arg.Extent, A(("path", value), ("command", cmdName), ("rel", rel)),
                new[] { AnalysisContext.Replace(arg.Extent, "(Join-Path -Path $PSScriptRoot -ChildPath " + q + rel + q + ")") });
        }

        // PSD4005: absolute path that does not exist on this computer (only meaningful on Windows)
        if (ctx.Options.CheckFileSystem && OperatingSystem.IsWindows() && Regex.IsMatch(value, @"^[A-Za-z]:\\") && value.IndexOfAny(new[] { '*', '?', '[' }) < 0
            && !Is(cmdName, "New-Item", "Set-Content", "Add-Content", "Out-File", "Export-Csv", "Export-Clixml", "Copy-Item", "Move-Item", "Rename-Item", "Test-Path"))
        {
            try
            {
                if (!File.Exists(value) && !Directory.Exists(value))
                    ctx.Report("PSD4005", arg.Extent, A(("path", value), ("command", cmdName)));
            }
            catch { /* invalid path characters: ignore */ }
        }
    }

    /// <summary>PSD4004: HKCU\..., C:Windows, mixed quotes. Returns true if reported.</summary>
    private static bool CheckMalformed(AnalysisContext ctx, string cmdName, string value, Ast reportAt, ExpressionAst? literal)
    {
        var m = Regex.Match(value, @"^(HKCU|HKLM|HKEY_CURRENT_USER|HKEY_LOCAL_MACHINE|HKCR|HKU)\\", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            var drive = m.Groups[1].Value.ToUpperInvariant() switch { "HKEY_CURRENT_USER" => "HKCU", "HKEY_LOCAL_MACHINE" => "HKLM", var d => d };
            bool psDrive = drive is "HKCU" or "HKLM";
            var corrected = psDrive ? drive + ":\\" + value[(m.Length)..] : "Registry::" + value;
            // fix where the literal is written
            var lit = literal ?? FindLiteral(ctx, reportAt as VariableExpressionAst);
            var edits = lit != null ? new[] { new TextEdit(lit.Extent.StartOffset + 1, value.Length, corrected) } : null;
            ctx.Report("PSD4004", (lit ?? reportAt).Extent, A(("path", value), ("corrected", corrected), ("command", cmdName), ("variant", "registry")), edits);
            return true;
        }
        if (Regex.IsMatch(value, @"^[A-Za-z]:[^\\/]"))
        {
            var corrected = value[..2] + "\\" + value[2..];
            var lit = literal ?? FindLiteral(ctx, reportAt as VariableExpressionAst);
            var edits = lit is StringConstantExpressionAst { StringConstantType: not StringConstantType.BareWord } or ExpandableStringExpressionAst
                ? new[] { new TextEdit(lit.Extent.StartOffset + 1, value.Length, corrected) } : null;
            ctx.Report("PSD4004", (lit ?? reportAt).Extent, A(("path", value), ("corrected", corrected), ("command", cmdName), ("variant", "driveRelative")), edits);
            return true;
        }
        return false;
    }

    private static ExpressionAst? FindLiteral(AnalysisContext ctx, VariableExpressionAst? v)
    {
        if (v == null) return null;
        var asg = ctx.Script.FindAll<AssignmentStatementAst>().FirstOrDefault(a => TypeInference.AssignedName(a.Left)?.Equals(v.VariablePath.UserPath, StringComparison.OrdinalIgnoreCase) == true);
        return (asg?.Right as CommandExpressionAst)?.Expression is StringConstantExpressionAst or ExpandableStringExpressionAst ? ((CommandExpressionAst)asg!.Right).Expression : null;
    }
}
