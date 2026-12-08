using System.Management.Automation.Language;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using PSDebugger.Core.Parsing;

namespace PSDebugger.Core.Pipeline;

/// <summary>One stage of a pipeline as seen by the static visualizer.</summary>
public sealed class PipelineStageInfo
{
    public int Index { get; init; }
    public string Text { get; init; } = "";
    public string? CommandName { get; init; }
    /// <summary>What the stage receives (inferred), e.g. "FileInfo" or "?" when unknown.</summary>
    public string InputType { get; init; } = "";
    public string OutputType { get; init; } = "";
    /// <summary>Properties available for the next stage (if known).</summary>
    public List<string> Properties { get; init; } = new();
    public string Explanation { get; init; } = "";
    public List<string> Warnings { get; init; } = new();
}

public sealed class PipelineInfo
{
    public int Line { get; init; }
    public string Text { get; init; } = "";
    public List<PipelineStageInfo> Stages { get; } = new();
}

/// <summary>
/// Static pipeline visualizer: splits pipelines into stages and shows, per stage, what goes in,
/// what comes out and which properties are available, using the analyzer's type inference.
/// Nothing is executed (the live variant is RunMode.Observe in the worker).
/// </summary>
public static class PipelineInspector
{
    public static List<PipelineInfo> Inspect(string text, string? filePath = null, int? onlyLine = null)
    {
        var script = ParsedScript.Parse(text, filePath);
        var ctx = new AnalysisContext(script, CommandDatabase.Default, KnowledgeBase.Default, new AnalysisOptions());
        var types = ctx.Types;
        var result = new List<PipelineInfo>();
        foreach (var p in script.Ast.FindAll(a => a is PipelineAst pa && pa.PipelineElements.Count > 1, true).Cast<PipelineAst>())
        {
            if (onlyLine != null && (p.Extent.StartLineNumber > onlyLine || p.Extent.EndLineNumber < onlyLine)) continue;
            var info = new PipelineInfo { Line = p.Extent.StartLineNumber, Text = p.Extent.Text };
            InferredType? current = null;
            for (int i = 0; i < p.PipelineElements.Count; i++)
            {
                var el = p.PipelineElements[i];
                InferredType? output = null;
                try { output = types.OfPipeline(p, i + 1); } catch { /* inference is best effort */ }
                var name = (el as CommandAst)?.GetCommandName();
                var warnings = new List<string>();
                var canonical = name != null ? (CommandDatabase.Default.Get(name) ?? CommandDatabase.Default.Get(name, CommandDatabase.V7))?.Name ?? name : null;
                if (canonical != null && canonical.StartsWith("Format-", StringComparison.OrdinalIgnoreCase) && i < p.PipelineElements.Count - 1
                    && !(p.PipelineElements[i + 1] is CommandAst nx && (nx.GetCommandName() ?? "").StartsWith("Out-", StringComparison.OrdinalIgnoreCase)))
                    warnings.Add(Loc.Pick("Format-* erzeugt nur Formatierungsanweisungen. Danach kann man nicht mehr filtern, sortieren oder auf Eigenschaften zugreifen – Format-* gehört ans Ende.",
                                          "Format-* produces formatting instructions only. Afterwards you cannot filter, sort or use properties – Format-* belongs at the end."));
                if (canonical is "Write-Host" && i < p.PipelineElements.Count - 1)
                    warnings.Add(Loc.Pick("Write-Host schreibt direkt auf den Bildschirm und gibt nichts in die Pipeline weiter.", "Write-Host writes to the screen and passes nothing down the pipeline."));
                if (canonical is "Where-Object" or "ForEach-Object" && el is CommandAst ca && ca.CommandElements.OfType<ScriptBlockExpressionAst>().Any(sb => !RuleUses(sb)))
                    warnings.Add(Loc.Pick("Im Skriptblock wird $_ nicht verwendet – das aktuelle Objekt wird also gar nicht betrachtet.", "The script block does not use $_ – the current object is never looked at."));

                var stage = new PipelineStageInfo
                {
                    Index = i,
                    Text = el.Extent.Text,
                    CommandName = canonical,
                    InputType = i == 0 ? "–" : current?.DisplayName ?? "?",
                    OutputType = output?.IsFormatData == true ? "Format-Daten" : output?.DisplayName ?? "?",
                    Properties = output?.PropertyNames.Take(25).ToList() ?? new List<string>(),
                    Explanation = Describe(el, canonical, i, current),
                    Warnings = warnings,
                };
                info.Stages.Add(stage);
                current = output;
            }
            result.Add(info);
        }
        return result;
    }

    private static string cmdTextShort(CommandBaseAst el) => TextUtil.Shorten(el.Extent.Text, 60);

    private static bool RuleUses(ScriptBlockExpressionAst sb) =>
        sb.Find(a => a is VariableExpressionAst v && (v.VariablePath.UserPath is "_" or "PSItem"), true) != null;

    private static string Describe(CommandBaseAst el, string? name, int index, InferredType? input)
    {
        if (el is CommandExpressionAst ce)
            return Loc.Pick("Ausdruck „" + TextUtil.Shorten(ce.Extent.Text, 40) + "“: liefert die Werte, die in die Pipeline gehen.",
                            "Expression \"" + TextUtil.Shorten(ce.Extent.Text, 40) + "\": produces the values that go into the pipeline.");
        if (el is CommandAst wc && name is "Where-Object" or "ForEach-Object" or "Sort-Object" or "Select-Object" or "Group-Object" or "Measure-Object")
        {
            var sb = wc.CommandElements.OfType<ScriptBlockExpressionAst>().FirstOrDefault();
            var dollar = Loc.Pick($"$_ steht dabei für das aktuelle Objekt ({input?.DisplayName ?? "Typ unbekannt"}).", $"$_ stands for the current object ({input?.DisplayName ?? "type unknown"}).");
            if (name == "Where-Object" && sb?.ScriptBlock.EndBlock?.Statements.Count == 1)
            {
                var cond = Explain.Explainer.DescribeCondition(sb.ScriptBlock.EndBlock.Statements[0].Extent.Text);
                return Loc.Pick($"Filter: Ein Objekt wird nur weitergegeben, wenn {cond}. ", $"Filter: an object is passed on only if {cond}. ") + dollar;
            }
            if (name == "Where-Object" && sb == null)
                return Loc.Pick("Filter (Kurzschreibweise ohne { }): ", "Filter (short form without { }): ") + cmdTextShort(el) + ". " + dollar;
            if (name == "ForEach-Object" && sb != null)
                return Loc.Pick($"Führt den Skriptblock {TextUtil.Shorten(sb.Extent.Text, 50)} für jedes Objekt einmal aus; was er ausgibt, geht weiter. ",
                                $"Runs the script block {TextUtil.Shorten(sb.Extent.Text, 50)} once per object; whatever it outputs goes on. ") + dollar;
            if (name == "Select-Object")
            {
                var args = CommandArgs.Bind(wc, CommandDatabase.Default.Get("Select-Object"));
                var first = args.Named("First")?.Extent.Text;
                var parts = new List<string>();
                var propExpr = args.Named("Property") ?? args.Positional(0);
                if (propExpr != null && TypeInference.PropertyNames(propExpr) is { Count: > 0 } pl)
                    parts.Add(Loc.Pick("behält nur die Eigenschaften " + string.Join(", ", pl) + " (neue, „abgespeckte“ Objekte)", "keeps only the properties " + string.Join(", ", pl) + " (new, trimmed objects)"));
                if (args.Named("ExpandProperty") is { } xp) parts.Add(Loc.Pick($"gibt nur den WERT der Eigenschaft {xp.Extent.Text} weiter", $"passes on only the VALUE of property {xp.Extent.Text}"));
                if (first != null) parts.Add(Loc.Pick($"nimmt nur die ersten {first} Objekte (und beendet die Pipeline danach)", $"takes only the first {first} objects (and then ends the pipeline)"));
                if (args.Named("Last") is { } last) parts.Add(Loc.Pick($"nimmt nur die letzten {last.Extent.Text} Objekte", $"takes only the last {last.Extent.Text} objects"));
                if (parts.Count > 0) return "Select-Object " + string.Join(Loc.Pick(" und ", " and "), parts) + ".";
            }
            if (name == "Sort-Object")
            {
                var args = CommandArgs.Bind(wc, CommandDatabase.Default.Get("Sort-Object"));
                var by = args.Named("Property") ?? args.Positional(0);
                bool desc = args.Has("Descending");
                return Loc.Pick($"Sortiert alle Objekte{(by != null ? " nach " + by.Extent.Text : "")} {(desc ? "absteigend (größte zuerst)" : "aufsteigend (kleinste zuerst)")}. Dafür sammelt Sort-Object erst ALLE Objekte.",
                                $"Sorts all objects{(by != null ? " by " + by.Extent.Text : "")} {(desc ? "descending (largest first)" : "ascending (smallest first)")}. Sort-Object first collects ALL objects.");
            }
        }
        var help = name != null ? KnowledgeBase.Default.GetCommand(name) : null;
        var summary = help?.Summary.Get(Loc.Language);
        var cmdText = TextUtil.Shorten(el.Extent.Text, 60);
        var start = index == 0
            ? Loc.Pick("Startet die Pipeline: ", "Starts the pipeline: ")
            : Loc.Pick($"Bekommt jedes Objekt ({input?.DisplayName ?? "Typ unbekannt"}) einzeln als $_: ", $"Receives each object ({input?.DisplayName ?? "type unknown"}) as $_: ");
        return start + (string.IsNullOrWhiteSpace(summary) ? cmdText : summary);
    }
}

/// <summary>Builds a pipeline step by step from beginner choices (pipeline builder tool).</summary>
public sealed class PipelineBuilder
{
    public string Source { get; set; } = "Get-ChildItem -Path . -File";
    public string? FilterProperty { get; set; }
    /// <summary>-eq, -ne, -gt, -lt, -ge, -le, -like, -notlike, -match</summary>
    public string FilterOperator { get; set; } = "-eq";
    public string? FilterValue { get; set; }
    public string? SortProperty { get; set; }
    public bool SortDescending { get; set; }
    public int? First { get; set; }
    public List<string> SelectProperties { get; set; } = new();
    /// <summary>"" (console), "Format-Table", "Format-List", "Export-Csv", "Out-GridView", "Measure-Object"</summary>
    public string Output { get; set; } = "";
    public string? OutputPath { get; set; }

    public static string QuoteValue(string v)
    {
        if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _)) return v;
        if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d+(\.\d+)?(KB|MB|GB|TB)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return v;
        if (v is "$true" or "$false" or "$null") return v;
        return "'" + v.Replace("'", "''") + "'";
    }

    public string Build()
    {
        var parts = new List<string> { Source.Trim() };
        if (!string.IsNullOrWhiteSpace(FilterProperty) && FilterValue != null)
            parts.Add($"Where-Object {{ $_.{FilterProperty} {FilterOperator} {QuoteValue(FilterValue)} }}");
        if (!string.IsNullOrWhiteSpace(SortProperty))
            parts.Add($"Sort-Object -Property {SortProperty}" + (SortDescending ? " -Descending" : ""));
        if (First is > 0 || SelectProperties.Count > 0)
        {
            var sel = "Select-Object";
            if (SelectProperties.Count > 0) sel += " -Property " + string.Join(", ", SelectProperties);
            if (First is > 0) sel += " -First " + First;
            parts.Add(sel);
        }
        switch (Output)
        {
            case "Format-Table": parts.Add("Format-Table -AutoSize"); break;
            case "Format-List": parts.Add("Format-List"); break;
            case "Out-GridView": parts.Add("Out-GridView"); break;
            case "Measure-Object": parts.Add("Measure-Object"); break;
            case "Export-Csv":
                parts.Add($"Export-Csv -Path {QuoteValue(string.IsNullOrWhiteSpace(OutputPath) ? "ergebnis.csv" : OutputPath)} -NoTypeInformation -Encoding UTF8");
                break;
        }
        return string.Join(" |\n    ", parts);
    }

    /// <summary>Static check of the built pipeline (same rules as the editor).</summary>
    public List<Diagnostic> Check() => Analyzer.Default.Analyze(Build()).Diagnostics;
}
