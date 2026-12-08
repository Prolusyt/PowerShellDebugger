using System.Diagnostics;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using PSDebugger.Core.Parsing;
using PSDebugger.Core.Analysis.Rules;

namespace PSDebugger.Core.Analysis;

/// <summary>
/// Static analysis: parses the script with the real PowerShell parser and runs all rules on the
/// AST and tokens. Never executes any code of the analyzed script.
/// </summary>
public sealed class Analyzer
{
    public CommandDatabase Db { get; }
    public KnowledgeBase Kb { get; }
    public RuleCatalog Catalog { get; }

    private static readonly (string Name, Action<AnalysisContext> Run)[] RuleSets =
    {
        ("syntax", SyntaxRules.Run),
        ("commands", CommandRules.Run),
        ("variables", VariableRules.Run),
        ("paths", PathRules.Run),
        ("pipeline", PipelineRules.Run),
        ("types", TypeRules.Run),
        ("controlflow", ControlFlowRules.Run),
        ("security", SecurityRules.Run),
        ("compatibility", CompatibilityRules.Run),
    };

    public Analyzer(CommandDatabase? db = null, KnowledgeBase? kb = null, RuleCatalog? catalog = null)
    {
        Db = db ?? CommandDatabase.Default;
        Kb = kb ?? KnowledgeBase.Default;
        Catalog = catalog ?? RuleCatalog.Default;
    }

    private static Analyzer? _default;
    public static Analyzer Default => _default ??= new Analyzer();

    public AnalysisResult Analyze(string text, string? filePath = null, AnalysisOptions? options = null)
    {
        var sw = Stopwatch.StartNew();
        options ??= new AnalysisOptions();
        var script = ParsedScript.Parse(text, filePath);
        var ctx = new AnalysisContext(script, Db, Kb, options);
        var result = new AnalysisResult
        {
            FilePath = filePath,
            ParseErrorCount = script.Errors.Length,
            TargetVersion = options.Targets switch { TargetVersions.PS51 => "5.1", TargetVersions.PS7 => "7", _ => "5.1+7" }
        };
        foreach (var (name, run) in RuleSets)
        {
            try { run(ctx); }
            catch (Exception ex) { result.Notes.Add($"Internal: rule set '{name}' failed: {ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}"); }
        }

        var seen = new HashSet<(string, int)>();
        foreach (var f in ctx.Findings.OrderBy(f => f.StartOffset).ThenBy(f => f.RuleId, StringComparer.Ordinal))
        {
            if (!seen.Add((f.RuleId, f.StartOffset))) continue;
            result.Diagnostics.Add(ToDiagnostic(f, script));
        }
        result.Diagnostics = result.Diagnostics
            .OrderBy(d => d.Line).ThenBy(d => d.Severity).ThenBy(d => d.Column).ToList();
        result.Duration = sw.Elapsed;
        return result;
    }

    public Diagnostic ToDiagnostic(Finding f, ParsedScript s)
    {
        var lang = Loc.Language;
        var def = Catalog.Get(f.RuleId);
        RuleVariant? variant = null;
        if (f.Args.TryGetValue("variant", out var vname)) def.Variants.TryGetValue(vname, out variant);

        string Text(LocText baseText, LocText? v)
        {
            var t = v != null && !string.IsNullOrEmpty(v.Get(lang)) ? v.Get(lang) : baseText.Get(lang);
            return Loc.Fill(t, f.Args);
        }

        int start = Math.Clamp(f.StartOffset, 0, s.Text.Length);
        int end = Math.Clamp(f.EndOffset, start, s.Text.Length);
        var (line, col) = s.PositionOf(start);
        var (eline, ecol) = s.PositionOf(end);

        var d = new Diagnostic
        {
            RuleId = f.RuleId,
            Category = f.CategoryOverride ?? variant?.Category ?? def.Category,
            Severity = f.SeverityOverride ?? variant?.Severity ?? def.Severity,
            Line = line, Column = col, EndLine = eline, EndColumn = ecol,
            StartOffset = start, EndOffset = end,
            Title = Text(def.Title, variant?.Title),
            Why = Text(def.Why, variant?.Why),
            HowToFix = Text(def.HowToFix, variant?.HowToFix),
            FixExplanation = Text(def.FixExplanation, variant?.FixExplanation),
            Intent = Text(def.Intent, variant?.Intent),
            KbTopic = f.Args.TryGetValue("kb", out var kb) ? kb : def.KbTopic,
            Fragment = TextUtil.Shorten(s.Text[start..end], 200),
            Fix = f.Edits.ToList()
        };

        // original lines and the same lines with the fix applied
        int firstLine = line, lastLine = eline;
        foreach (var e in f.Edits)
        {
            firstLine = Math.Min(firstLine, s.PositionOf(e.StartOffset).line);
            lastLine = Math.Max(lastLine, s.PositionOf(e.StartOffset + e.Length).line);
        }
        if (lastLine - firstLine > 12) lastLine = firstLine + 12;
        int blockStart = s.LineStartOffset(firstLine);
        int blockEnd = lastLine < s.Lines.Length ? s.LineStartOffset(lastLine + 1) : s.Text.Length;
        var original = s.Text[blockStart..blockEnd];
        d.OriginalCode = original.TrimEnd('\r', '\n');
        if (f.Edits.Count > 0)
        {
            var edits = f.Edits.Where(e => e.StartOffset >= blockStart && e.StartOffset + e.Length <= blockEnd)
                .OrderByDescending(e => e.StartOffset).ToList();
            var corrected = original;
            foreach (var e in edits) corrected = corrected.Remove(e.StartOffset - blockStart, e.Length).Insert(e.StartOffset - blockStart, e.NewText);
            d.CorrectedCode = corrected.TrimEnd('\r', '\n');
        }
        else if (f.Args.TryGetValue("corrected", out var corr))
        {
            d.CorrectedCode = corr;
        }
        return d;
    }

    /// <summary>Applies the fixes of the given diagnostics (non-overlapping, from the end) and returns the new text.</summary>
    public static string ApplyFixes(string text, IEnumerable<Diagnostic> diagnostics) => ApplyEdits(text, diagnostics.SelectMany(d => d.Fix));

    public static string ApplyEdits(string text, IEnumerable<TextEdit> edits)
    {
        var list = edits.Distinct().OrderByDescending(e => e.StartOffset).ThenByDescending(e => e.Length).ToList();
        int limit = int.MaxValue;
        var sb = new System.Text.StringBuilder(text);
        foreach (var e in list)
        {
            if (e.StartOffset + e.Length > limit) continue; // overlapping edit: skip
            if (e.StartOffset < 0 || e.StartOffset + e.Length > sb.Length) continue;
            sb.Remove(e.StartOffset, e.Length).Insert(e.StartOffset, e.NewText);
            limit = e.StartOffset;
        }
        return sb.ToString();
    }
}
