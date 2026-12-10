using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Editing;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Analysis;

public enum SubmissionStatus { Ok, Warning, Failed }

/// <summary>Actions the user interface can offer for a check item.</summary>
public static class SubmissionActions
{
    public const string ShowAnalysis = "analysis";
    public const string ExpandShortForms = "expand";
    public const string InsertHeader = "header";
    public const string SaveWithBom = "bom";
    public const string Save = "save";
    public const string Run = "run";
}

/// <summary>One line of the submission check: a green, yellow or red row.</summary>
public sealed record SubmissionItem(string Id, SubmissionStatus Status, string Title, string Detail, string? Action = null, int Line = 0);

/// <summary>What the submission check needs to know about the script.</summary>
public sealed class SubmissionInput
{
    public string Text { get; init; } = "";
    public string? FilePath { get; init; }
    /// <summary>Unsaved changes in the editor.</summary>
    public bool IsDirty { get; init; }
    /// <summary>Encoding the file is (or will be) saved with; null = unknown.</summary>
    public ScriptEncoding? Encoding { get; init; }
    /// <summary>True: the current text was run; false: changed since the last run or never run; null = unknown (not checked).</summary>
    public bool? RanSinceLastChange { get; init; }
    /// <summary>The last run reported errors.</summary>
    public bool LastRunHadErrors { get; init; }
    public bool SchoolMode { get; init; } = true;
}

/// <summary>
/// "Abgabe-Check": formal points a teacher usually looks at before a script is handed in
/// (syntax for Windows PowerShell 5.1, no short forms, comment header, typed parameters, no
/// hard-coded user paths, UTF-8 with BOM for umlauts, saved and tested).
/// It checks form, not whether the task is solved, and it does not prove the script is safe.
/// </summary>
public static class SubmissionCheck
{
    private static readonly Regex UserPath = new(@"(?i)\b[a-z]:\\(users|benutzer)\\[^\\\s'""`;,)]+", RegexOptions.Compiled);
    private static readonly Regex NamePattern = new(@"(?im)(\b(autor|author|name|verfasser|sch(ü|ue)ler(in)?)\s*[:=]\s*\S)|(^\s*\.AUTHOR\s*$\s*^\s*\S)", RegexOptions.Compiled);
    private static readonly Regex DatePattern = new(@"(?i)(\b(datum|date|erstellt|created)\s*[:=]\s*\S)|(\b\d{1,2}\.\d{1,2}\.(\d{4}|\d{2})\b)|(\b\d{4}-\d{2}-\d{2}\b)", RegexOptions.Compiled);
    private static readonly Regex TaskPattern = new(@"(?i)(\b(aufgabe|task|beschreibung|description|zweck|purpose)\s*[:=]?\s*\S)|(^\s*\.(SYNOPSIS|DESCRIPTION)\s*$\s*^\s*\S)", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex Placeholder = new(@"<[^<>\r\n#]{2,40}>", RegexOptions.Compiled);

    public static IReadOnlyList<SubmissionItem> Run(SubmissionInput input, Analyzer? analyzer = null)
    {
        analyzer ??= Analyzer.Default;
        var text = input.Text ?? "";
        var items = new List<SubmissionItem>();
        var ast = Parser.ParseInput(text, out var tokens, out var parseErrors);

        // 1. Syntax
        if (parseErrors.Length == 0)
            items.Add(new("syntax", SubmissionStatus.Ok, Loc.T("exam.check.syntax"), Loc.T("exam.check.syntax.ok")));
        else
            items.Add(new("syntax", SubmissionStatus.Failed, Loc.T("exam.check.syntax"),
                Loc.T("exam.check.syntax.fail", parseErrors.Length, parseErrors[0].Extent.StartLineNumber, parseErrors[0].Message),
                SubmissionActions.ShowAnalysis, parseErrors[0].Extent.StartLineNumber));

        // 2. Windows PowerShell 5.1 + 3. errors/warnings (one analysis for PS 5.1)
        var result = analyzer.Analyze(text, input.FilePath, options: new AnalysisOptions { SchoolMode = input.SchoolMode, Targets = TargetVersions.PS51 });
        var compat = result.Diagnostics.Where(d => d.Category == DiagnosticCategory.Compatibility && d.Severity <= Severity.Warning).OrderBy(d => d.Line).ToList();
        if (compat.Count == 0)
            items.Add(new("ps51", SubmissionStatus.Ok, Loc.T("exam.check.ps51"), Loc.T("exam.check.ps51.ok")));
        else
            items.Add(new("ps51", SubmissionStatus.Failed, Loc.T("exam.check.ps51"),
                Loc.T("exam.check.ps51.fail", compat.Count, compat[0].Line, compat[0].Title), SubmissionActions.ShowAnalysis, compat[0].Line));

        var findings = result.Diagnostics
            .Where(d => d.Category != DiagnosticCategory.Compatibility && d.Category != DiagnosticCategory.SyntaxError && d.Severity <= Severity.Warning)
            .OrderBy(d => d.Severity).ThenBy(d => d.Line).ToList();
        int errors = findings.Count(d => d.Severity == Severity.Error), warnings = findings.Count - errors;
        if (findings.Count == 0)
            items.Add(new("findings", SubmissionStatus.Ok, Loc.T("exam.check.findings"), Loc.T("exam.check.findings.ok")));
        else
            items.Add(new("findings", errors > 0 ? SubmissionStatus.Failed : SubmissionStatus.Warning, Loc.T("exam.check.findings"),
                Loc.T("exam.check.findings.fail", errors, warnings, findings[0].Line, findings[0].Title), SubmissionActions.ShowAnalysis, findings[0].Line));

        // 4. Short forms (aliases, abbreviated or positional parameters)
        var shortForms = parseErrors.Length == 0 ? ShortForms.ExpandEdits(text, analyzer.Db) : Array.Empty<ShortFormEdit>();
        if (shortForms.Count == 0)
            items.Add(new("shortforms", SubmissionStatus.Ok, Loc.T("exam.check.shortforms"), Loc.T("exam.check.shortforms.ok")));
        else
        {
            var examples = string.Join(", ", shortForms.Select(e => e.OldText.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(4));
            items.Add(new("shortforms", SubmissionStatus.Warning, Loc.T("exam.check.shortforms"),
                Loc.T("exam.check.shortforms.fail", shortForms.Count, examples), SubmissionActions.ExpandShortForms, shortForms[0].Line));
        }

        // 5. Comment header with name, date and task
        items.Add(CheckHeader(tokens));

        // 6. Typed parameters
        items.Add(CheckParameters(ast));

        // 7. Hard-coded user paths
        var pathHits = tokens.Where(t => t.Kind != TokenKind.Comment)
            .SelectMany(t => UserPath.Matches(t.Text).Select(m => (Token: t, Match: m.Value))).ToList();
        if (pathHits.Count == 0)
            items.Add(new("paths", SubmissionStatus.Ok, Loc.T("exam.check.paths"), Loc.T("exam.check.paths.ok")));
        else
            items.Add(new("paths", SubmissionStatus.Warning, Loc.T("exam.check.paths"),
                Loc.T("exam.check.paths.fail", pathHits.Count, pathHits[0].Match, pathHits[0].Token.Extent.StartLineNumber), null, pathHits[0].Token.Extent.StartLineNumber));

        // 8. Encoding: umlauts need UTF-8 with BOM, otherwise Windows PowerShell 5.1 reads the file as ANSI
        items.Add(CheckEncoding(text, input.Encoding));

        // 9. Saved
        if (string.IsNullOrEmpty(input.FilePath))
            items.Add(new("saved", SubmissionStatus.Failed, Loc.T("exam.check.saved"), Loc.T("exam.check.saved.never"), SubmissionActions.Save));
        else if (input.IsDirty)
            items.Add(new("saved", SubmissionStatus.Warning, Loc.T("exam.check.saved"), Loc.T("exam.check.saved.dirty"), SubmissionActions.Save));
        else
            items.Add(new("saved", SubmissionStatus.Ok, Loc.T("exam.check.saved"), Loc.T("exam.check.saved.ok", Path.GetFileName(input.FilePath))));

        // 10. Tested
        if (input.RanSinceLastChange == true && !input.LastRunHadErrors)
            items.Add(new("tested", SubmissionStatus.Ok, Loc.T("exam.check.tested"), Loc.T("exam.check.tested.ok")));
        else if (input.RanSinceLastChange == true)
            items.Add(new("tested", SubmissionStatus.Warning, Loc.T("exam.check.tested"), Loc.T("exam.check.tested.errors"), SubmissionActions.Run));
        else if (input.RanSinceLastChange == false)
            items.Add(new("tested", SubmissionStatus.Warning, Loc.T("exam.check.tested"), Loc.T("exam.check.tested.no"), SubmissionActions.Run));

        return items;
    }

    private static SubmissionItem CheckHeader(Token[] tokens)
    {
        var header = string.Join("\n", tokens.TakeWhile(t => t.Kind is TokenKind.Comment or TokenKind.NewLine or TokenKind.LineContinuation)
            .Where(t => t.Kind == TokenKind.Comment && !t.Text.StartsWith("#Requires", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Text));
        string title = Loc.T("exam.check.header");
        if (header.Trim('#', '<', '>', ' ', '\r', '\n', '\t').Length < 3)
            return new("header", SubmissionStatus.Failed, title, Loc.T("exam.check.header.missing"), SubmissionActions.InsertHeader, 1);

        var missing = new List<string>();
        if (!NamePattern.IsMatch(header)) missing.Add(Loc.T("exam.header.name"));
        if (!DatePattern.IsMatch(header)) missing.Add(Loc.T("exam.header.date"));
        if (!TaskPattern.IsMatch(header)) missing.Add(Loc.T("exam.header.task"));
        if (missing.Count > 0)
            return new("header", SubmissionStatus.Warning, title, Loc.T("exam.check.header.partial", string.Join(", ", missing)), null, 1);
        var ph = Placeholder.Match(header);
        if (ph.Success)
            return new("header", SubmissionStatus.Warning, title, Loc.T("exam.check.header.placeholder", ph.Value), null, 1);
        return new("header", SubmissionStatus.Ok, title, Loc.T("exam.check.header.ok"));
    }

    private static SubmissionItem CheckParameters(ScriptBlockAst ast)
    {
        string title = Loc.T("exam.check.params");
        var parameters = ast.FindAll(a => a is ParameterAst, true).Cast<ParameterAst>().ToList();
        if (parameters.Count == 0)
            return new("params", SubmissionStatus.Ok, title, Loc.T("exam.check.params.none"));
        var untyped = parameters.Where(p => !p.Attributes.OfType<TypeConstraintAst>().Any()).ToList();
        if (untyped.Count == 0)
            return new("params", SubmissionStatus.Ok, title, Loc.T("exam.check.params.ok", parameters.Count));
        var names = string.Join(", ", untyped.Take(5).Select(p => "$" + p.Name.VariablePath.UserPath));
        return new("params", SubmissionStatus.Warning, title, Loc.T("exam.check.params.fail", untyped.Count, names), null, untyped[0].Extent.StartLineNumber);
    }

    private static SubmissionItem CheckEncoding(string text, ScriptEncoding? encoding)
    {
        string title = Loc.T("exam.check.encoding");
        int idx = -1;
        for (int i = 0; i < text.Length; i++) if (text[i] > 127) { idx = i; break; }
        if (idx < 0)
            return new("encoding", SubmissionStatus.Ok, title, Loc.T("exam.check.encoding.ascii"));
        if (encoding is null or ScriptEncoding.Utf8Bom or ScriptEncoding.Utf16LE or ScriptEncoding.Utf16BE)
            return new("encoding", SubmissionStatus.Ok, title, Loc.T("exam.check.encoding.ok"));
        int line = 1;
        for (int i = 0; i < idx; i++) if (text[i] == '\n') line++;
        return new("encoding", SubmissionStatus.Failed, title, Loc.T("exam.check.encoding.fail", encoding == ScriptEncoding.Ansi ? "ANSI" : "UTF-8", text[idx], line),
            SubmissionActions.SaveWithBom, line);
    }

    /// <summary>Header template inserted by the "insert header" action. Placeholders in &lt;…&gt; must be filled in.</summary>
    public static string HeaderTemplate(DateTime date) =>
        "<#\n" +
        ".SYNOPSIS\n" +
        "    " + Loc.T("exam.header.template.task") + "\n" +
        ".DESCRIPTION\n" +
        "    " + Loc.T("exam.header.template.description") + "\n" +
        ".NOTES\n" +
        "    " + Loc.T("exam.header.template.name") + "\n" +
        "    " + Loc.T("exam.header.template.date", date.ToString(Loc.Language == AppLanguage.English ? "yyyy-MM-dd" : "dd.MM.yyyy")) + "\n" +
        "#>\n";

    /// <summary>Inserts the header at the top of the script (after #Requires lines, before everything else).</summary>
    public static string InsertHeader(string text, DateTime date, string newLine = "\r\n")
    {
        var header = HeaderTemplate(date).Replace("\n", newLine);
        int pos = 0;
        while (pos < text.Length)
        {
            int end = text.IndexOf('\n', pos);
            var line = end < 0 ? text[pos..] : text[pos..end];
            if (!line.TrimStart().StartsWith("#Requires", StringComparison.OrdinalIgnoreCase)) break;
            pos = end < 0 ? text.Length : end + 1;
        }
        return text[..pos] + header + text[pos..];
    }

    public static (int Ok, int Total) Score(IEnumerable<SubmissionItem> items)
    {
        var list = items.ToList();
        return (list.Count(i => i.Status == SubmissionStatus.Ok), list.Count);
    }
}
