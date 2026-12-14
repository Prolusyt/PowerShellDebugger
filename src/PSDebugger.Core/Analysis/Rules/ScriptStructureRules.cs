using System.Collections.ObjectModel;
using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Scripts and functions:
/// PSD2013 the .ps1 file only defines a function and never calls it (running the script does nothing),
/// PSD2014 $args used although the script/function has a param() block,
/// PSD2015 a function called like a method: name(a, b).
/// </summary>
internal static class ScriptStructureRules
{
    public static void Run(AnalysisContext ctx)
    {
        OnlyDefinitions(ctx);
        ArgsWithParam(ctx);
        MethodStyleCalls(ctx);
    }

    // ------------------------------------------------------------------ PSD2013

    private static void OnlyDefinitions(AnalysisContext ctx)
    {
        var ast = ctx.Script.Ast;
        var top = (ast.BeginBlock?.Statements ?? Enumerable.Empty<StatementAst>())
            .Concat(ast.ProcessBlock?.Statements ?? Enumerable.Empty<StatementAst>())
            .Concat(ast.EndBlock?.Statements ?? Enumerable.Empty<StatementAst>()).ToList();
        var functions = top.OfType<FunctionDefinitionAst>().ToList();
        if (functions.Count == 0 || top.Count != functions.Count) return;
        // called anywhere (also from another function)? then it is a library or the call is elsewhere
        var names = functions.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (Commands(ctx).Any(c => c.GetCommandName() is { } n && names.Contains(n))) return;
        // meant to be dot-sourced or imported
        if (Regex.IsMatch(ctx.Task.Comments, @"dot.?sourc|\.\s+\.\\|punkt.?quell|import-module|modul|module|bibliothek|library|\$profile|profil", RegexOptions.IgnoreCase)) return;
        var fileName = ctx.Script.FilePath != null ? Path.GetFileNameWithoutExtension(ctx.Script.FilePath) : null;
        var fn = functions.FirstOrDefault(f => fileName != null && f.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                 ?? (functions.Count == 1 ? functions[0] : null);
        if (fn == null) return;
        bool scriptCall = fileName != null && Regex.IsMatch(ctx.Task.Comments, @"\.\\" + Regex.Escape(fileName) + @"(\.ps1)?\b", RegexOptions.IgnoreCase);
        var nl = Flow.NewLine(ctx);
        var text = ctx.Script.Text;
        var call = fn.Name + " @args";
        var edit = AnalysisContext.Insert(text.Length, (text.EndsWith('\n') ? "" : nl) + nl + "# Funktion aufrufen (die Argumente des Skripts weitergeben)" + nl + call + nl);
        int headEnd = fn.Extent.StartOffset + Math.Min(fn.Extent.Text.IndexOf('{') is var b and > 0 ? b : fn.Extent.Text.Length, fn.Extent.Text.Length);
        ctx.Report("PSD2013", fn.Extent.StartOffset, headEnd, A(("function", fn.Name), ("file", fileName != null ? fileName + ".ps1" : "das Skript"),
                ("call", call), ("variant", scriptCall || fileName != null && fn.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase) ? "sameName" : "")),
            new[] { edit }, suggestion: true);
    }

    // ------------------------------------------------------------------ PSD2014

    private static void ArgsWithParam(AnalysisContext ctx)
    {
        var scopes = new List<(Ast Scope, ParamBlockAst? Param, ReadOnlyCollection<ParameterAst>? Inline)>
        {
            (ctx.Script.Ast, ctx.Script.Ast.ParamBlock, null)
        };
        foreach (var f in ctx.Script.FindAll<FunctionDefinitionAst>())
            scopes.Add((f, f.Body.ParamBlock, f.Parameters));
        foreach (var (scope, param, inline) in scopes)
        {
            var parameters = (param?.Parameters ?? Enumerable.Empty<ParameterAst>()).Concat(inline ?? Enumerable.Empty<ParameterAst>()).ToList();
            if (parameters.Count == 0) continue;
            var uses = scope.FindAll(x => x is VariableExpressionAst v && v.VariablePath.UserPath.Equals("args", StringComparison.OrdinalIgnoreCase)
                && TypeInference.ScopeOf(v) == (scope is FunctionDefinitionAst fd ? fd.Body : scope), true).Cast<VariableExpressionAst>().ToList();
            if (uses.Count == 0) continue;
            bool cmdletBinding = param?.Attributes.Any(a => a.TypeName.Name.Equals("CmdletBinding", StringComparison.OrdinalIgnoreCase)) == true
                || parameters.Any(p => p.Attributes.Any(a => a.TypeName.Name.Equals("Parameter", StringComparison.OrdinalIgnoreCase)));
            var first = uses[0];
            List<TextEdit>? edits = null;
            // $args[0] with exactly one parameter: use the parameter
            if (parameters.Count == 1 && uses.All(u => u.Parent is IndexExpressionAst ix && Flow.Int(ix.Index) == 0))
                edits = uses.Select(u => AnalysisContext.Replace(u.Parent.Extent, "$" + parameters[0].Name.VariablePath.UserPath)).ToList();
            ctx.Report("PSD2014", first.Parent is IndexExpressionAst or MemberExpressionAst ? first.Parent.Extent : first.Extent,
                A(("names", string.Join(", ", parameters.Select(p => "$" + p.Name.VariablePath.UserPath))), ("first", "$" + parameters[0].Name.VariablePath.UserPath),
                    ("expr", (first.Parent is IndexExpressionAst or MemberExpressionAst ? first.Parent : first).Extent.Text), ("variant", cmdletBinding ? "advanced" : "")),
                edits, suggestion: true);
        }
    }

    // ------------------------------------------------------------------ PSD2015

    private static void MethodStyleCalls(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            if (cmd.CommandElements.Count != 2 || cmd.GetCommandName() is not { } name) continue;
            if (cmd.CommandElements[1] is not ParenExpressionAst { Pipeline: PipelineAst { PipelineElements: [CommandExpressionAst { Expression: ArrayLiteralAst list }] } } paren) continue;
            // name(a, b) without a space: written like a method call in C#/Java/Python
            if (paren.Extent.StartOffset != cmd.CommandElements[0].Extent.EndOffset) continue;
            bool known = ctx.FunctionAsts.ContainsKey(name) || ctx.Resolve(name) != null;
            if (!known) continue;
            if (list.Elements.Any(e => e is not (ConstantExpressionAst or StringConstantExpressionAst or VariableExpressionAst or ExpandableStringExpressionAst))) continue;
            var corrected = name + " " + string.Join(" ", list.Elements.Select(e => e.Extent.Text));
            ctx.Report("PSD2015", cmd.Extent, A(("command", name), ("call", cmd.Extent.Text), ("corrected", corrected), ("count", list.Elements.Count.ToString())),
                new[] { AnalysisContext.Replace(cmd.Extent, corrected) });
        }
    }
}
