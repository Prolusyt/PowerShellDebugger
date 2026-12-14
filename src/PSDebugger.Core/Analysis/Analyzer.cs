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
        ("operators", OperatorRules.Run),
        ("paths", PathRules.Run),
        ("pipeline", PipelineRules.Run),
        ("types", TypeRules.Run),
        ("controlflow", ControlFlowRules.Run),
        ("security", SecurityRules.Run),
        ("compatibility", CompatibilityRules.Run),
        // task, object and logic checks for typical learner mistakes (A-Q)
        ("task", TaskRules.Run),
        ("objects", ObjectRules.Run),
        ("patterns", PatternRules.Run),
        ("strings", StringRules.Run),
        ("loops", LoopRules.Run),
        ("conversions", ConversionRules.Run),
        ("files", FileOutputRules.Run),
        ("scripts", ScriptStructureRules.Run),
        ("system", SystemRules.Run),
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
        result.Diagnostics = Consolidate(result.Diagnostics)
            .OrderBy(d => d.Line).ThenBy(d => d.Severity).ThenBy(d => d.Column).ToList();
        VerifyFixes(script, result.Diagnostics);
        AttachSafetyNotes(result.Diagnostics);
        result.Duration = sw.Elapsed;
        return result;
    }

    /// <summary>Rules whose findings are unreliable on a line the parser could not read (the AST there is a guess).</summary>
    private static bool IsSemanticRule(string id) =>
        id.StartsWith("PSD2", StringComparison.Ordinal) || id is "PSD3001" or "PSD3002" or "PSD3003" or "PSD3006"
        || id.StartsWith("PSD5", StringComparison.Ordinal) || id.StartsWith("PSD7", StringComparison.Ordinal);

    /// <summary>
    /// Rule → rules it replaces on the same line: Get-ItemProperty -Value is a wrong command (PSD2011), not a wrong
    /// parameter (PSD2002); Stop-Process notepad is a name at the -Id position (PSD2016), not only a style hint (PSD2010).
    /// </summary>
    private static readonly Dictionary<string, string[]> Supersedes = new()
    {
        ["PSD2011"] = new[] { "PSD2002" },
        ["PSD2016"] = new[] { "PSD2010" },
        ["PSD4008"] = new[] { "PSD2010" },
    };

    /// <summary>Removes follow-up noise: duplicate messages on one line, "unknown command" next to a version finding
    /// for the same command, and semantic findings on lines that already have a parser error.</summary>
    internal static List<Diagnostic> Consolidate(List<Diagnostic> list)
    {
        var parseErrorLines = list.Where(d => d.Category == DiagnosticCategory.SyntaxError && d.Severity == Severity.Error
                                              && d.RuleId is "PSD1001" or "PSD1003" or "PSD1004")
                                  .Select(d => d.Line).ToHashSet();
        var versionStarts = list.Where(d => d.RuleId is "PSD9001" or "PSD9002").Select(d => d.StartOffset).ToHashSet();
        // a more specific finding replaces the general one on the same line (one cause, one message)
        var superseded = new HashSet<(string, int)>();
        foreach (var d in list)
            if (Supersedes.TryGetValue(d.RuleId, out var weaker))
                foreach (var w in weaker) superseded.Add((w, d.Line));
        var seen = new HashSet<(string, int, string)>();
        var output = new List<Diagnostic>();
        foreach (var d in list)
        {
            if (parseErrorLines.Contains(d.Line) && IsSemanticRule(d.RuleId)) continue;
            if (d.RuleId == "PSD2001" && versionStarts.Contains(d.StartOffset)) continue;
            if (superseded.Contains((d.RuleId, d.Line))) continue;
            if (!seen.Add((d.RuleId, d.Line, d.Title))) continue;
            output.Add(d);
        }
        return output;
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

        var category = f.CategoryOverride ?? variant?.Category ?? def.Category;
        var d = new Diagnostic
        {
            RuleId = f.RuleId,
            Category = category,
            Severity = f.SeverityOverride ?? variant?.Severity ?? def.Severity,
            Kind = variant?.Kind ?? def.Kind ?? RuleCatalog.DefaultKind(f.RuleId, category),
            FixIsSuggestion = f.Suggestion && f.Edits.Count > 0,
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

    /// <summary>
    /// A correction must never make a script unreadable: every fix is applied to a copy and parsed again.
    /// A fix that adds parser errors is dropped (the explanation stays, the finding then has no automatic fix).
    /// </summary>
    internal static void VerifyFixes(ParsedScript script, List<Diagnostic> diagnostics)
    {
        int before = script.Errors.Length;
        foreach (var d in diagnostics)
        {
            if (d.Fix.Count == 0) continue;
            var corrected = ApplyEdits(script.Text, d.Fix);
            if (corrected == script.Text) continue;
            System.Management.Automation.Language.Parser.ParseInput(corrected, out _, out var errors);
            if (errors.Length <= before) continue;
            d.Fix = new List<TextEdit>();
            d.CorrectedCode = "";
            d.FixIsSuggestion = false;
            d.HowToFix = (d.HowToFix + " " + Loc.Pick("(Die automatische Korrektur wurde verworfen, weil der Code danach nicht mehr lesbar wäre – bitte von Hand ändern.)",
                "(The automatic fix was discarded because the code would no longer parse – please change it by hand.)")).Trim();
        }
    }

    /// <summary>
    /// Findings on lines that also delete files, stop processes, change services or the registry get a
    /// safety note, so that a learner who tests the correction is warned before running it for real.
    /// </summary>
    internal static void AttachSafetyNotes(List<Diagnostic> diagnostics)
    {
        var security = diagnostics.Where(x => x.Category == DiagnosticCategory.Security && x.RuleId.StartsWith("PSD8", StringComparison.Ordinal)
                                              && !x.Title.Contains("-WhatIf", StringComparison.OrdinalIgnoreCase)).ToList();
        if (security.Count == 0) return;
        foreach (var d in diagnostics)
        {
            if (d.Category == DiagnosticCategory.Security) continue;
            var hit = security.FirstOrDefault(sec => sec.Line <= d.EndLine && d.Line <= sec.EndLine);
            if (hit == null) continue;
            d.SafetyNote = Loc.Pick(
                $"Achtung, diese Zeile verändert das System: {hit.Title}. Teste die Korrektur zuerst mit -WhatIf oder im Übungsmodus, bevor du sie wirklich ausführst.",
                $"Careful, this line changes the system: {hit.Title}. Test the correction with -WhatIf or in practice mode before you run it for real.");
        }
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
