using System.Text.RegularExpressions;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Examples;

/// <summary>Result of "check solution" for an exercise (a broken example file).</summary>
public sealed class ExerciseCheckResult
{
    /// <summary>All expected mistakes are gone, the code parses and no new errors were added.</summary>
    public bool Solved => ParseErrors == 0 && Remaining.Count == 0 && NewErrors.Count == 0;
    public int ParseErrors { get; init; }
    /// <summary>Findings of the expected rules that are still in the code.</summary>
    public List<Diagnostic> Remaining { get; init; } = new();
    /// <summary>Errors that were neither in the exercise nor in the model solution (e.g. a typo made while fixing).</summary>
    public List<Diagnostic> NewErrors { get; init; } = new();
    /// <summary>How many of the expected mistakes are fixed.</summary>
    public int Fixed { get; init; }
    public int Expected { get; init; }
}

/// <summary>
/// Checks exercises without running anything: the static analysis must no longer report the
/// mistakes the exercise was built around. Only the analysis is used, so this checks the known
/// mistakes, not whether the script does what the task asks for.
/// </summary>
public static class ExerciseChecker
{
    public const int MaxHintLevel = 4;

    /// <summary>A broken example file with known mistakes can be used as an exercise.</summary>
    public static bool IsExercise(ExampleFileEntry? file) =>
        file != null && file.Kind == "broken" && file.ExpectedDiagnostics.Count > 0;

    public static ExerciseCheckResult Check(ExampleFileEntry exercise, string currentText, Analyzer? analyzer = null)
    {
        analyzer ??= Analyzer.Default;
        var now = analyzer.Analyze(currentText, exercise.FullPath);
        var expected = new HashSet<string>(exercise.ExpectedDiagnostics, StringComparer.OrdinalIgnoreCase);
        // A warning that the model solution of the same script also gets (e.g. "changes the registry")
        // belongs to the task itself and does not have to disappear.
        var twin = Twin(exercise);
        if (twin != null)
            foreach (var d in analyzer.Analyze(twin.Code, twin.FullPath).Diagnostics)
                if (d.Severity != Severity.Error) expected.Remove(d.RuleId);
        var remaining = now.Diagnostics.Where(d => expected.Contains(d.RuleId)).OrderBy(d => d.Line).ToList();

        // Errors that are allowed because they were already there (in the exercise or in the model solution).
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in analyzer.Analyze(exercise.Code, exercise.FullPath).Diagnostics) allowed.Add(d.RuleId);
        var model = ModelSolution(exercise);
        if (model != null)
            foreach (var d in analyzer.Analyze(model.Code, model.FullPath).Diagnostics) allowed.Add(d.RuleId);
        var newErrors = now.Diagnostics
            .Where(d => d.Severity == Severity.Error && !expected.Contains(d.RuleId) && !allowed.Contains(d.RuleId))
            .OrderBy(d => d.Line).ToList();

        var stillThere = new HashSet<string>(remaining.Select(d => d.RuleId), StringComparer.OrdinalIgnoreCase);
        return new ExerciseCheckResult
        {
            ParseErrors = now.ParseErrorCount,
            Remaining = remaining,
            NewErrors = newErrors,
            Expected = expected.Count,
            Fixed = expected.Count(e => !stillThere.Contains(e)),
        };
    }

    /// <summary>The model solution for a broken file: "X_Fehler2.ps1" → "X.ps1", otherwise the first correct file.</summary>
    public static ExampleFileEntry? ModelSolution(ExampleFileEntry exercise) =>
        Twin(exercise) ?? exercise.Example.Files.FirstOrDefault(f => f.Kind == "correct" && f.Exists);

    /// <summary>The correct version of the same script ("X_Fehler2.ps1" → "X.ps1"), if there is one.</summary>
    public static ExampleFileEntry? Twin(ExampleFileEntry exercise)
    {
        var baseName = Regex.Replace(Path.GetFileNameWithoutExtension(exercise.File), @"_(Fehler|Error|Broken)\d*$", "", RegexOptions.IgnoreCase);
        return exercise.Example.Files.FirstOrDefault(f => f != exercise && f.Kind != "broken" && f.Exists &&
            string.Equals(Path.GetFileNameWithoutExtension(f.File), baseName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A hint for the first mistake that is still there. Level 1: where; 2: what and why;
    /// 3: how to fix it; 4: the corrected code. Returns null when nothing is left to hint at.
    /// </summary>
    public static string? Hint(ExerciseCheckResult result, int level)
    {
        if (result.ParseErrors > 0 && result.Remaining.Count == 0)
            return Loc.Pick("Der Code hat noch Syntaxfehler – die rot unterstrichene Stelle zuerst reparieren.",
                            "The code still has syntax errors – fix the red underlined spot first.");
        var d = result.Remaining.FirstOrDefault() ?? result.NewErrors.FirstOrDefault();
        if (d == null) return null;
        level = Math.Clamp(level, 1, MaxHintLevel);
        var where = Loc.Pick($"Schau dir Zeile {d.Line} genauer an.", $"Take a closer look at line {d.Line}.");
        if (level == 1) return where;
        var what = string.IsNullOrWhiteSpace(d.Why) ? d.Title : d.Title + "\n" + d.Why;
        if (level == 2) return where + "\n" + what;
        var how = string.IsNullOrWhiteSpace(d.HowToFix) ? "" : "\n" + Loc.Pick("So geht's: ", "How: ") + d.HowToFix;
        if (level == 3) return where + "\n" + what + how;
        var code = string.IsNullOrWhiteSpace(d.CorrectedCode) ? "" : "\n" + Loc.Pick("Richtig wäre z. B.:", "Correct would be e.g.:") + "\n" + d.CorrectedCode;
        return where + "\n" + what + how + code;
    }
}
