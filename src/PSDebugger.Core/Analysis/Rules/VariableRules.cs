using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD3001–PSD3007: variables.</summary>
internal static class VariableRules
{
    public static readonly HashSet<string> Automatic = new(StringComparer.OrdinalIgnoreCase)
    {
        "_", "PSItem", "args", "input", "this", "true", "false", "null", "Error", "Host", "HOME", "PID", "PWD", "PSScriptRoot", "PSCommandPath",
        "MyInvocation", "PSBoundParameters", "PSCmdlet", "PSVersionTable", "PSHOME", "PROFILE", "Matches", "LASTEXITCODE", "?", "^", "$",
        "ExecutionContext", "NestedPromptLevel", "ShellId", "StackTrace", "PSCulture", "PSUICulture", "PSDebugContext", "foreach", "switch",
        "Event", "EventArgs", "EventSubscriber", "Sender", "SourceArgs", "SourceEventArgs", "IsLinux", "IsMacOS", "IsWindows", "IsCoreCLR",
        "PSEdition", "PSStyle", "EnabledExperimentalFeatures", "ConsoleFileName", "ErrorActionPreference", "WarningPreference",
        "VerbosePreference", "DebugPreference", "InformationPreference", "ProgressPreference", "ConfirmPreference", "WhatIfPreference",
        "OFS", "PSDefaultParameterValues", "PSEmailServer", "PSModuleAutoLoadingPreference", "PSNativeCommandArgumentPassing",
        "PSNativeCommandUseErrorActionPreference", "PSSessionConfigurationName", "PSSessionOption", "MaximumHistoryCount",
        "FormatEnumerationLimit", "OutputEncoding", "PSSenderInfo", "Transcript", "ErrorView", "LogCommandHealthEvent",
        "MaximumAliasCount", "MaximumDriveCount", "MaximumErrorCount", "MaximumFunctionCount", "MaximumVariableCount", "PSStyle",
        "PSGetPath", "PSCommandPath",
    };

    private static readonly HashSet<string> ReadOnlyAutomatic = new(StringComparer.OrdinalIgnoreCase)
    {
        "_", "PSItem", "args", "input", "this", "true", "false", "Host", "PID", "PWD", "HOME", "Error", "PSScriptRoot", "PSCommandPath",
        "MyInvocation", "PSBoundParameters", "PSVersionTable", "PSHOME", "ShellId", "ExecutionContext", "IsWindows", "IsLinux", "IsMacOS",
        "PSCulture", "PSUICulture", "PSEdition", "StackTrace", "NestedPromptLevel", "PSCmdlet", "Matches", "foreach", "switch",
    };

    public static void Run(AnalysisContext ctx)
    {
        var root = ctx.Script.Ast;
        var defined = AssignedVariables(root);
        foreach (var p in root.FindAll(a => a is ParameterAst, true).Cast<ParameterAst>()) defined.Add(p.Name.VariablePath.UserPath);
        foreach (var fe in root.FindAll(a => a is ForEachStatementAst, true).Cast<ForEachStatementAst>()) defined.Add(fe.Variable.VariablePath.UserPath);
        foreach (var d in defined.ToList()) defined.Add(Unqualified(d));

        bool externalSources = Commands(ctx).Any(c => c.InvocationOperator == TokenKind.Dot || Is(c.GetCommandName(), "Import-Module", "ipmo"));

        // PSD3001 / PSD3002: variables that are read but never assigned
        var uses = root.FindAll(a => a is VariableExpressionAst, true).Cast<VariableExpressionAst>()
            .Where(v => !v.VariablePath.IsDriveQualified || v.VariablePath.IsVariable)
            .Where(v => !IsAssignmentTarget(v) && !(v.Parent is ParameterAst) && !(v.Parent is ForEachStatementAst fe && fe.Variable == v))
            .Where(v => !v.VariablePath.UserPath.StartsWith("using:", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var definedNames = defined.Where(n => !n.Contains(':')).ToList();
        foreach (var v in uses)
        {
            var name = Unqualified(v.VariablePath.UserPath);
            if (name.Length == 0 || Automatic.Contains(name) || defined.Contains(name)) continue;
            if (v.VariablePath.IsDriveQualified && !v.VariablePath.IsVariable) continue; // $env:..., $function:...
            if (v.VariablePath.IsGlobal) continue;   // $global:x can be set outside the script (profile, console, another script)
            if (!reported.Add(name)) continue;
            var all = uses.Where(u => Unqualified(u.VariablePath.UserPath).Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            // $a?.Name / $a?[0]: '?' belongs to the variable name; the null-conditional operator needs ${a}?.Name
            if (name.Length > 1 && name.EndsWith("?", StringComparison.Ordinal) && defined.Contains(name.TrimEnd('?')))
            {
                var baseName = name.TrimEnd('?');
                var edits = all.Where(u => u.Extent.Text.StartsWith("$", StringComparison.Ordinal))
                    .Select(u => new TextEdit(u.Extent.StartOffset, u.Extent.Text.Length, "${" + baseName + "}" + new string('?', name.Length - baseName.Length)))
                    .ToList();
                ctx.Report("PSD3002", v.Extent, A(("name", "$" + name), ("suggestion", "${" + baseName + "}?"), ("count", all.Count.ToString()),
                    ("defLine", DefinitionLine(ctx, baseName)), ("variant", "nullConditional")), edits);
                continue;
            }
            var closest = name.Length >= 3 ? TextUtil.Closest(name, definedNames.Concat(new[] { "PSScriptRoot", "PSItem", "HOME", "LASTEXITCODE", "PSCommandPath" })) : null;
            if (closest != null)
            {
                // fix every occurrence of the misspelled name (it is never assigned, so every use is wrong)
                var edits = all.Select(u => NameEdit(u, closest)).Where(e => e != null).Select(e => e!).ToList();
                ctx.Report("PSD3002", v.Extent, A(("name", "$" + name), ("suggestion", "$" + closest), ("count", all.Count.ToString()),
                    ("defLine", DefinitionLine(ctx, closest))), edits);
            }
            else
            {
                ctx.Report("PSD3001", v.Extent, A(("name", "$" + name), ("variant", externalSources ? "external" : "")),
                    severity: externalSources ? Severity.Information : null);
            }
        }

        // PSD3003: suspiciously similar names that are both assigned
        var names = definedNames.Where(n => n.Length >= 5 && !Automatic.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = 0; i < names.Count; i++)
            for (int j = i + 1; j < names.Count; j++)
            {
                var a = names[i]; var b = names[j];
                if (Math.Abs(a.Length - b.Length) > 1 || TextUtil.Distance(a, b) != 1) continue;
                if (Regex.Replace(a, @"\d", "").Equals(Regex.Replace(b, @"\d", ""), StringComparison.OrdinalIgnoreCase)) continue; // $messung1 / $messung2
                if (a.TrimEnd('s', 'n').Equals(b.TrimEnd('s', 'n'), StringComparison.OrdinalIgnoreCase)) continue; // plural forms
                var first = root.Find(x => x is VariableExpressionAst ve && Unqualified(ve.VariablePath.UserPath).Equals(b, StringComparison.OrdinalIgnoreCase), true);
                if (first != null) ctx.Report("PSD3003", first.Extent, A(("a", "$" + a), ("b", "$" + b)));
            }

        // PSD3004: stray characters glued to a variable: 0$dateien
        foreach (var cmd in Commands(ctx))
        {
            var es = cmd.CommandElements[0];
            if (es is not (ExpandableStringExpressionAst { StringConstantType: StringConstantType.BareWord } or StringConstantExpressionAst { StringConstantType: StringConstantType.BareWord })) continue;
            var m = Regex.Match(es.Extent.Text, @"^([^\s$""'(){}]{1,3})\$(\w+)$");
            if (!m.Success) continue;
            var varName = m.Groups[2].Value;
            ctx.Report("PSD3004", es.Extent, A(("text", es.Extent.Text), ("stray", m.Groups[1].Value), ("name", "$" + varName),
                    ("variant", defined.Contains(varName) ? "" : "undefined")),
                new[] { new TextEdit(es.Extent.StartOffset, m.Groups[1].Length, "") });
        }

        // PSD3005 (commandArg): if (Test-Path $ordner = $false) – "=" ends up as an argument of the command
        foreach (var cond in Conditions(root))
        {
            if (cond is not PipelineAst { PipelineElements.Count: 1 } pl || pl.PipelineElements[0] is not CommandAst cmd) continue;
            var els = cmd.CommandElements;
            int eq = -1;
            for (int i = 1; i < els.Count; i++)
                if (els[i] is StringConstantExpressionAst { StringConstantType: StringConstantType.BareWord, Value: "=" or "==" }) { eq = i; break; }
            if (eq < 2 || eq != els.Count - 2) continue;
            var left = ctx.Script.Text[cmd.Extent.StartOffset..els[eq - 1].Extent.EndOffset];
            var right = els[eq + 1].Extent.Text;
            string fixedText = right.Equals("$false", StringComparison.OrdinalIgnoreCase) ? "-not (" + left + ")"
                : right.Equals("$true", StringComparison.OrdinalIgnoreCase) ? "(" + left + ")"
                : "(" + left + ") -eq " + right;
            ctx.Report("PSD3005", cmd.Extent, A(("left", "(" + left + ")"), ("right", right), ("command", cmd.GetCommandName() ?? ""), ("op", els[eq].Extent.Text),
                    ("fixed", fixedText), ("variant", "commandArg")),
                new[] { AnalysisContext.Replace(cmd.Extent, fixedText) });
        }

        // PSD3005: assignment in a condition
        foreach (var cond in Conditions(root))
        {
            if (cond is not AssignmentStatementAst asg || asg.Operator != TokenKind.Equals) continue;
            var op = asg.ErrorPosition;
            bool constant = asg.Right is CommandExpressionAst { Expression: ConstantExpressionAst or StringConstantExpressionAst or ExpandableStringExpressionAst }
                || asg.Right is CommandExpressionAst { Expression: VariableExpressionAst } ;
            ctx.Report("PSD3005", asg.Extent, A(("left", asg.Left.Extent.Text), ("right", TextUtil.Shorten(asg.Right.Extent.Text, 40)), ("variant", constant ? "" : "assignTest")),
                new[] { new TextEdit(op.StartOffset, op.EndOffset - op.StartOffset, "-eq") },
                severity: constant ? null : Severity.Information, category: constant ? null : DiagnosticCategory.PotentialProblem);
        }

        // PSD3006: assigning to automatic variables
        foreach (var asg in root.FindAll(a => a is AssignmentStatementAst, true).Cast<AssignmentStatementAst>())
        {
            var n = TypeInference.AssignedName(asg.Left);
            if (n != null && ReadOnlyAutomatic.Contains(Unqualified(n)))
                ctx.Report("PSD3006", asg.Left.Extent, A(("name", "$" + n)));
        }
        foreach (var p in root.FindAll(a => a is ParameterAst, true).Cast<ParameterAst>())
            if (ReadOnlyAutomatic.Contains(p.Name.VariablePath.UserPath))
                ctx.Report("PSD3006", p.Name.Extent, A(("name", "$" + p.Name.VariablePath.UserPath)));
        foreach (var fe in root.FindAll(a => a is ForEachStatementAst, true).Cast<ForEachStatementAst>())
            if (ReadOnlyAutomatic.Contains(fe.Variable.VariablePath.UserPath))
                ctx.Report("PSD3006", fe.Variable.Extent, A(("name", "$" + fe.Variable.VariablePath.UserPath)));

        CheckOverwritten(ctx, root);
    }

    /// <summary>Commands that can read a variable without naming it ($x is read by Get-Variable x, a function, iex …).</summary>
    private static readonly string[] HiddenReaders = { "Get-Variable", "gv", "Invoke-Expression", "iex", "Export-ModuleMember", "Set-Variable", "Remove-Variable", "Clear-Variable", "New-Variable" };

    /// <summary>
    /// PSD3007: a computed value that is overwritten before anything reads it
    /// ($umfang = 2*$pi*$radius, then $umfang = [Math]::Round($radius) – the calculation is lost).
    /// Only straight-line statements of the same block; simple start values ($x = 0, $null, '', @()) are not reported.
    /// </summary>
    private static void CheckOverwritten(AnalysisContext ctx, Ast root)
    {
        var functions = new HashSet<string>(root.FindAll(a => a is FunctionDefinitionAst, true).Cast<FunctionDefinitionAst>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var block in root.FindAll(a => a is StatementBlockAst or NamedBlockAst, true))
        {
            var stmts = block is StatementBlockAst sb ? sb.Statements : ((NamedBlockAst)block).Statements;
            for (int i = 0; i < stmts.Count - 1; i++)
            {
                if (stmts[i] is not AssignmentStatementAst first || first.Operator != TokenKind.Equals || first.Left is not VariableExpressionAst fv) continue;
                var name = fv.VariablePath.UserPath;
                if (fv.VariablePath.IsDriveQualified || name.Contains(':') || Automatic.Contains(name) || name.Equals("null", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsSimpleStartValue(first.Right)) continue;
                for (int j = i + 1; j < stmts.Count; j++)
                {
                    var st = stmts[j];
                    // a function of the script, a script block call or Get-Variable could read it without naming it
                    if (st.FindAll(a => a is CommandAst c && (c.InvocationOperator != TokenKind.Unknown || Is(c.GetCommandName(), HiddenReaders)
                                                              || (c.GetCommandName() is { } cn && functions.Contains(cn))), true).Any()) break;
                    var mentions = st.FindAll(a => a is VariableExpressionAst v && v.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase), true).ToList();
                    if (mentions.Count == 0) continue;
                    if (st is AssignmentStatementAst second && second.Operator == TokenKind.Equals && second.Left is VariableExpressionAst sv
                        && mentions.Count == 1 && mentions[0] == sv)
                        ctx.Report("PSD3007", sv.Extent, A(("name", "$" + name), ("line", first.Extent.StartLineNumber.ToString()),
                            ("overwrite", second.Extent.StartLineNumber.ToString()), ("first", TextUtil.Shorten(first.Extent.Text, 60)),
                            ("second", TextUtil.Shorten(second.Extent.Text, 60))));
                    break;
                }
            }
        }
    }

    private static bool IsSimpleStartValue(StatementAst right)
    {
        var ce = right as CommandExpressionAst ?? (right as PipelineAst is { PipelineElements: [CommandExpressionAst only] } ? only : null);
        if (ce == null) return false;
        return ce.Expression switch
        {
            ConstantExpressionAst or StringConstantExpressionAst => true,
            VariableExpressionAst v => v.VariablePath.UserPath is "null" or "true" or "false",
            ArrayExpressionAst a => a.SubExpression.Statements.Count == 0,
            HashtableAst h => h.KeyValuePairs.Count == 0,
            UnaryExpressionAst { Child: ConstantExpressionAst } => true,
            _ => false
        };
    }

    public static string Unqualified(string name)
    {
        int c = name.IndexOf(':');
        if (c > 0 && Regex.IsMatch(name[..c], "^(script|global|local|private|variable)$", RegexOptions.IgnoreCase)) return name[(c + 1)..];
        return name;
    }

    private static TextEdit? NameEdit(VariableExpressionAst v, string newName)
    {
        var text = v.Extent.Text;
        var old = Unqualified(v.VariablePath.UserPath);
        int idx = text.LastIndexOf(old, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        return new TextEdit(v.Extent.StartOffset + idx, old.Length, newName);
    }

    private static string DefinitionLine(AnalysisContext ctx, string name)
    {
        var p = ctx.Script.Ast.Find(a => a is ParameterAst pa && pa.Name.VariablePath.UserPath.Equals(name, StringComparison.OrdinalIgnoreCase), true);
        if (p != null) return p.Extent.StartLineNumber.ToString();
        var asg = ctx.Script.Ast.Find(a => a is AssignmentStatementAst x && TypeInference.AssignedName(x.Left) is { } n && Unqualified(n).Equals(name, StringComparison.OrdinalIgnoreCase), true);
        return asg?.Extent.StartLineNumber.ToString() ?? "?";
    }

    public static bool IsAssignmentTarget(VariableExpressionAst v)
    {
        Ast node = v;
        if (node.Parent is ConvertExpressionAst or AttributedExpressionAst) node = node.Parent;
        if (node.Parent is ArrayLiteralAst al && al.Parent is AssignmentStatementAst a2 && a2.Left == al) return true;
        return node.Parent is AssignmentStatementAst asg && asg.Left == node && asg.Operator == TokenKind.Equals;
    }

    /// <summary>Conditions of if/elseif, while, do-while, do-until and for.</summary>
    public static IEnumerable<PipelineBaseAst> Conditions(Ast root)
    {
        foreach (var a in root.FindAll(x => x is IfStatementAst or LoopStatementAst, true))
        {
            if (a is IfStatementAst ifs)
                foreach (var c in ifs.Clauses) yield return c.Item1;
            else if (a is LoopStatementAst loop && loop.Condition != null && a is not ForEachStatementAst)
                yield return loop.Condition;
        }
    }
}
