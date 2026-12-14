using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Export;

/// <summary>Display names for categories and severities (German/English).</summary>
public static class Labels
{
    public static string Category(DiagnosticCategory c) => c switch
    {
        DiagnosticCategory.SyntaxError => Loc.Pick("Syntaxfehler", "Syntax error"),
        DiagnosticCategory.RuntimeError => Loc.Pick("Laufzeitfehler", "Runtime error"),
        DiagnosticCategory.LikelyLogicError => Loc.Pick("Wahrscheinlicher Logikfehler", "Likely logic error"),
        DiagnosticCategory.PotentialProblem => Loc.Pick("Mögliches Problem", "Potential problem"),
        DiagnosticCategory.Style => Loc.Pick("Stil / Lesbarkeit", "Style / readability"),
        DiagnosticCategory.Security => Loc.Pick("Sicherheit / Systemänderung", "Security / system change"),
        DiagnosticCategory.Compatibility => Loc.Pick("Kompatibilität 5.1 / 7", "Compatibility 5.1 / 7"),
        _ => c.ToString()
    };

    /// <summary>Kind of mistake (Parserfehler, Logikfehler, Aufgabenabweichung, ...).</summary>
    public static string Kind(DiagnosticKind k) => k switch
    {
        DiagnosticKind.Parser => Loc.Pick("Parserfehler", "Parser error"),
        DiagnosticKind.Syntax => Loc.Pick("Syntaxfehler", "Syntax error"),
        DiagnosticKind.Runtime => Loc.Pick("Laufzeitfehler", "Runtime error"),
        DiagnosticKind.Type => Loc.Pick("Typfehler", "Type error"),
        DiagnosticKind.ObjectPipeline => Loc.Pick("Objekt-/Pipelinefehler", "Object/pipeline error"),
        DiagnosticKind.Logic => Loc.Pick("Logikfehler", "Logic error"),
        DiagnosticKind.TaskDeviation => Loc.Pick("Aufgabenabweichung", "Deviation from the task"),
        DiagnosticKind.Security => Loc.Pick("Sicherheitswarnung", "Security warning"),
        DiagnosticKind.Compatibility => Loc.Pick("Kompatibilität 5.1 / 7", "Compatibility 5.1 / 7"),
        DiagnosticKind.Style => Loc.Pick("Stil", "Style"),
        _ => k.ToString()
    };

    /// <summary>"Nur Vorschlag" note for corrections that depend on the task text or have alternatives.</summary>
    public static string SuggestionNote => Loc.Pick(
        "Nur ein Vorschlag: Die Korrektur hängt von der Aufgabenstellung ab bzw. es gibt mehrere Möglichkeiten. Prüfe sie, bevor du sie übernimmst – „Alle korrigieren“ übernimmt sie nicht automatisch.",
        "Suggestion only: the correction depends on the task or there are several options. Check it before applying – 'Fix all' does not apply it automatically.");

    public static string Severity(Severity s) => s switch
    {
        Model.Severity.Error => Loc.Pick("Fehler", "Error"),
        Model.Severity.Warning => Loc.Pick("Warnung", "Warning"),
        Model.Severity.Information => Loc.Pick("Hinweis", "Note"),
        Model.Severity.Hint => Loc.Pick("Tipp", "Tip"),
        _ => s.ToString()
    };

    public static string Status(RunStatus s) => s switch
    {
        RunStatus.Success => Loc.Pick("Erfolgreich beendet", "Completed"),
        RunStatus.Failed => Loc.Pick("Mit Fehler abgebrochen", "Failed"),
        RunStatus.Stopped => Loc.Pick("Gestoppt", "Stopped"),
        RunStatus.Blocked => Loc.Pick("Blockiert (Ausführungsrichtlinie/Sicherheit)", "Blocked (execution policy/security)"),
        RunStatus.Crashed => Loc.Pick("PowerShell-Prozess abgestürzt", "PowerShell process crashed"),
        _ => s.ToString()
    };

    public static string Stream(string stream) => stream switch
    {
        OutputStreams.Host => Loc.Pick("Ausgabe", "Output"),
        OutputStreams.HostError => Loc.Pick("Fehlerausgabe", "Error output"),
        OutputStreams.Input => Loc.Pick("Eingabe", "Input"),
        OutputStreams.Warning => Loc.Pick("Warnung", "Warning"),
        OutputStreams.Verbose => Loc.Pick("Ausführlich", "Verbose"),
        OutputStreams.Debug => "Debug",
        OutputStreams.Information => Loc.Pick("Information", "Information"),
        OutputStreams.Process => Loc.Pick("Prozessausgabe", "Process output"),
        _ => stream
    };
}

/// <summary>Exports analysis results and run logs as text, HTML or JSON. Everything stays local.</summary>
public static class Exporter
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Beginner explanation of one diagnostic: the seven parts.</summary>
    public static string DiagnosticText(Diagnostic d)
    {
        var de = Loc.Language == AppLanguage.German;
        var sb = new StringBuilder();
        sb.AppendLine($"[{Labels.Severity(d.Severity)}] {Labels.Kind(d.Kind)} · {Labels.Category(d.Category)} – {d.RuleId}");
        sb.AppendLine(d.Title);
        sb.AppendLine((de ? "1. Wo: Zeile " : "1. Where: line ") + d.Line + (de ? ", Spalte " : ", column ") + d.Column);
        sb.AppendLine((de ? "2. Originalcode:" : "2. Original code:"));
        foreach (var l in d.OriginalCode.Split('\n')) sb.AppendLine("     " + l.TrimEnd('\r'));
        if (!string.IsNullOrWhiteSpace(d.Intent)) sb.AppendLine((de ? "3. Was der Code tun soll: " : "3. What the code tries to do: ") + d.Intent);
        if (!string.IsNullOrWhiteSpace(d.Why)) sb.AppendLine((de ? "4. Warum das nicht (sicher) funktioniert: " : "4. Why it does not (reliably) work: ") + d.Why);
        if (!string.IsNullOrWhiteSpace(d.HowToFix)) sb.AppendLine((de ? "5. So behebst du es: " : "5. How to fix it: ") + d.HowToFix);
        if (!string.IsNullOrWhiteSpace(d.CorrectedCode))
        {
            sb.AppendLine(de ? "6. Korrigierter Code:" : "6. Corrected code:");
            foreach (var l in d.CorrectedCode.Split('\n')) sb.AppendLine("     " + l.TrimEnd('\r'));
        }
        if (!string.IsNullOrWhiteSpace(d.FixExplanation)) sb.AppendLine((de ? "7. Warum die Korrektur funktioniert: " : "7. Why the fix works: ") + d.FixExplanation);
        if (d.FixIsSuggestion) sb.AppendLine("   " + Labels.SuggestionNote);
        if (!string.IsNullOrWhiteSpace(d.SafetyNote)) sb.AppendLine((de ? "8. Sicherheit: " : "8. Safety: ") + d.SafetyNote);
        return sb.ToString().TrimEnd();
    }

    public static string AnalysisToText(AnalysisResult r, string? title = null)
    {
        var de = Loc.Language == AppLanguage.German;
        var sb = new StringBuilder();
        sb.AppendLine(title ?? (de ? "PowerShell Debugger – Analysebericht" : "PowerShell Debugger – analysis report"));
        if (r.FilePath != null) sb.AppendLine((de ? "Datei: " : "File: ") + r.FilePath);
        sb.AppendLine((de ? "Erstellt: " : "Created: ") + DateTime.Now.ToString("g", Loc.Culture));
        sb.AppendLine((de ? "Zielversion: " : "Target version: ") + r.TargetVersion);
        sb.AppendLine(Summary(r));
        sb.AppendLine(new string('=', 70));
        foreach (var d in r.Diagnostics)
        {
            sb.AppendLine(DiagnosticText(d));
            sb.AppendLine(new string('-', 70));
        }
        if (r.Diagnostics.Count == 0) sb.AppendLine(de ? "Keine Auffälligkeiten gefunden." : "No findings.");
        sb.AppendLine(de ? "Hinweis: Die statische Analyse führt keinen Code aus. „Mögliche Probleme“ sind keine sicheren Fehler."
                         : "Note: static analysis does not execute code. \"Potential problems\" are not definite errors.");
        return sb.ToString();
    }

    public static string Summary(AnalysisResult r)
    {
        int e = r.Diagnostics.Count(d => d.Severity == Severity.Error), w = r.Diagnostics.Count(d => d.Severity == Severity.Warning);
        int i = r.Diagnostics.Count(d => d.Severity is Severity.Information or Severity.Hint);
        return Loc.Pick($"{e} Fehler, {w} Warnungen, {i} Hinweise", $"{e} errors, {w} warnings, {i} notes");
    }

    public static string AnalysisToJson(AnalysisResult r) => JsonSerializer.Serialize(new
    {
        tool = "PowerShellDebugger",
        version = typeof(Exporter).Assembly.GetName().Version?.ToString(3),
        file = r.FilePath,
        targetVersion = r.TargetVersion,
        parseErrors = r.ParseErrorCount,
        summary = new
        {
            errors = r.Diagnostics.Count(d => d.Severity == Severity.Error),
            warnings = r.Diagnostics.Count(d => d.Severity == Severity.Warning),
            information = r.Diagnostics.Count(d => d.Severity == Severity.Information),
            hints = r.Diagnostics.Count(d => d.Severity == Severity.Hint),
        },
        diagnostics = r.Diagnostics.Select(d => new
        {
            d.RuleId, category = d.Category.ToString(), severity = d.Severity.ToString(), kind = d.Kind.ToString(), d.Line, d.Column, d.EndLine, d.EndColumn,
            d.Title, d.Fragment, d.OriginalCode, d.Intent, d.Why, d.HowToFix, d.CorrectedCode, d.FixExplanation, d.KbTopic,
            hasFix = d.HasFix, fixIsSuggestion = d.FixIsSuggestion, safetyNote = d.SafetyNote, fix = d.Fix
        }),
        notes = r.Notes,
    }, Json);

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    private const string Css = """
        body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#1f2328;background:#fff;line-height:1.45}
        h1{font-size:22px} .meta{color:#555} pre{background:#f6f8fa;border:1px solid #d0d7de;padding:8px;border-radius:6px;white-space:pre-wrap;font-family:Consolas,monospace;font-size:13px}
        .diag{border:1px solid #d0d7de;border-left:6px solid #888;border-radius:6px;padding:10px 14px;margin:12px 0}
        .Error{border-left-color:#cf222e}.Warning{border-left-color:#bf8700}.Information{border-left-color:#0969da}.Hint{border-left-color:#8c959f}
        .tag{display:inline-block;padding:1px 8px;border-radius:10px;background:#eaeef2;font-size:12px;margin-right:6px}
        dt{font-weight:600;margin-top:6px} dd{margin-left:16px}
        .out-host{color:#1f2328}.out-hosterror,.err{color:#cf222e}.out-warning{color:#9a6700}.out-verbose,.out-debug{color:#57606a}.out-information{color:#0969da}.out-input{color:#116329}
        """;

    public static string AnalysisToHtml(AnalysisResult r, string? scriptText = null)
    {
        var de = Loc.Language == AppLanguage.German;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"").Append(de ? "de" : "en").Append("\"><head><meta charset=\"utf-8\"><title>")
          .Append(H(de ? "Analysebericht" : "Analysis report")).Append("</title><style>").Append(Css).Append("</style></head><body>");
        sb.Append("<h1>PowerShell Debugger – ").Append(H(de ? "Analysebericht" : "Analysis report")).Append("</h1>");
        sb.Append("<p class=\"meta\">").Append(H(r.FilePath ?? "")).Append("<br>").Append(H(DateTime.Now.ToString("g", Loc.Culture)))
          .Append(" · ").Append(H((de ? "Zielversion " : "Target ") + r.TargetVersion)).Append(" · ").Append(H(Summary(r))).Append("</p>");
        foreach (var d in r.Diagnostics)
        {
            sb.Append("<div class=\"diag ").Append(d.Severity).Append("\"><span class=\"tag\">").Append(H(Labels.Severity(d.Severity))).Append("</span>")
              .Append("<span class=\"tag\">").Append(H(Labels.Kind(d.Kind))).Append("</span>")
              .Append("<span class=\"tag\">").Append(H(Labels.Category(d.Category))).Append("</span><span class=\"tag\">").Append(H(d.RuleId)).Append("</span>")
              .Append("<h3>").Append(H(d.Title)).Append("</h3><dl>");
            sb.Append("<dt>").Append(H(de ? "1. Wo" : "1. Where")).Append("</dt><dd>").Append(H((de ? "Zeile " : "Line ") + d.Line + (de ? ", Spalte " : ", column ") + d.Column)).Append("</dd>");
            sb.Append("<dt>").Append(H(de ? "2. Originalcode" : "2. Original code")).Append("</dt><dd><pre>").Append(H(d.OriginalCode)).Append("</pre></dd>");
            void Item(string label, string text) { if (!string.IsNullOrWhiteSpace(text)) sb.Append("<dt>").Append(H(label)).Append("</dt><dd>").Append(H(text)).Append("</dd>"); }
            Item(de ? "3. Was der Code tun soll" : "3. What the code tries to do", d.Intent);
            Item(de ? "4. Warum" : "4. Why", d.Why);
            Item(de ? "5. So behebst du es" : "5. How to fix it", d.HowToFix);
            if (!string.IsNullOrWhiteSpace(d.CorrectedCode))
                sb.Append("<dt>").Append(H(de ? "6. Korrigierter Code" : "6. Corrected code")).Append("</dt><dd><pre>").Append(H(d.CorrectedCode)).Append("</pre></dd>");
            Item(de ? "7. Warum die Korrektur funktioniert" : "7. Why the fix works", d.FixExplanation);
            if (d.FixIsSuggestion) Item(de ? "Hinweis zur Korrektur" : "Note on the fix", Labels.SuggestionNote);
            Item(de ? "8. Sicherheit" : "8. Safety", d.SafetyNote);
            sb.Append("</dl></div>");
        }
        if (r.Diagnostics.Count == 0) sb.Append("<p>").Append(H(de ? "Keine Auffälligkeiten gefunden." : "No findings.")).Append("</p>");
        if (scriptText != null)
        {
            sb.Append("<h2>").Append(H(de ? "Skript" : "Script")).Append("</h2><pre>");
            var lines = scriptText.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++) sb.Append(H($"{i + 1,4}  {lines[i]}")).Append('\n');
            sb.Append("</pre>");
        }
        sb.Append("<p class=\"meta\">").Append(H(de ? "Die statische Analyse führt keinen Code aus. Erstellt offline mit PowerShell Debugger." : "Static analysis does not execute code. Created offline with PowerShell Debugger.")).Append("</p></body></html>");
        return sb.ToString();
    }

    /// <summary>Log of a run: settings, output (all streams), errors with explanations, result.</summary>
    public static string RunLogToText(DebugSession s, IEnumerable<RuntimeErrorExplanation>? explanations = null)
    {
        var de = Loc.Language == AppLanguage.German;
        var sb = new StringBuilder();
        sb.AppendLine(de ? "PowerShell Debugger – Ausführungsprotokoll" : "PowerShell Debugger – run log");
        sb.AppendLine((de ? "Erstellt: " : "Created: ") + DateTime.Now.ToString("g", Loc.Culture));
        sb.AppendLine("PowerShell: " + s.Engine.DisplayName + " (" + s.Engine.Path + ")");
        if (s.LastStarted != null)
        {
            sb.AppendLine((de ? "Skript: " : "Script: ") + s.LastStarted.ScriptPath);
            sb.AppendLine((de ? "Arbeitsordner: " : "Working directory: ") + s.LastStarted.WorkingDirectory);
            sb.AppendLine((de ? "Modus: " : "Mode: ") + (s.LastStarted.Practice ? (de ? "Übungsmodus" : "practice mode") : (de ? "echte Ausführung" : "real execution")) + (s.LastStarted.Debug ? " + Debugger" : ""));
        }
        sb.AppendLine(new string('=', 70));
        foreach (var o in s.Output.ToList())
        {
            var prefix = o.Stream is OutputStreams.Host ? "" : "[" + Labels.Stream(o.Stream) + "] ";
            foreach (var line in o.Text.TrimEnd('\n').Split('\n')) sb.AppendLine(prefix + line.TrimEnd('\r'));
        }
        if (s.Errors.Count > 0)
        {
            sb.AppendLine(new string('=', 70));
            sb.AppendLine(de ? "Fehler:" : "Errors:");
            var expl = explanations?.ToList();
            for (int i = 0; i < s.Errors.Count; i++)
            {
                if (expl != null && i < expl.Count) sb.AppendLine(expl[i].ToText());
                else sb.AppendLine($"{(de ? "Zeile" : "Line")} {s.Errors[i].Line}: {s.Errors[i].Message} ({s.Errors[i].FullyQualifiedErrorId})");
                sb.AppendLine(new string('-', 40));
            }
        }
        if (s.LastCompleted != null)
        {
            sb.AppendLine(new string('=', 70));
            sb.AppendLine((de ? "Ergebnis: " : "Result: ") + Labels.Status(s.LastCompleted.Status) +
                          (s.LastCompleted.ExitCodeValue is int ec ? $" · Exitcode {ec}" : "") + $" · {s.LastCompleted.DurationMs} ms");
            if (!string.IsNullOrEmpty(s.LastCompleted.Message)) sb.AppendLine(s.LastCompleted.Message);
        }
        if (s.OutputWasTruncated) sb.AppendLine(de ? "(Die Ausgabe war sehr groß und wurde gekürzt.)" : "(The output was very large and was truncated.)");
        return sb.ToString();
    }

    public static string RunLogToHtml(DebugSession s)
    {
        var de = Loc.Language == AppLanguage.German;
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>").Append(H(de ? "Ausführungsprotokoll" : "Run log")).Append("</title><style>").Append(Css).Append("</style></head><body>");
        sb.Append("<h1>").Append(H(de ? "Ausführungsprotokoll" : "Run log")).Append("</h1><p class=\"meta\">").Append(H(s.Engine.DisplayName))
          .Append("<br>").Append(H(s.LastStarted?.ScriptPath ?? "")).Append("</p><pre>");
        foreach (var o in s.Output.ToList()) sb.Append("<span class=\"out-").Append(H(o.Stream)).Append("\">").Append(H(o.Text)).Append("</span>");
        sb.Append("</pre>");
        foreach (var e in s.Errors.ToList())
            sb.Append("<div class=\"diag Error\"><b>").Append(H((de ? "Zeile " : "Line ") + e.Line)).Append("</b> ").Append(H(e.Message))
              .Append("<br><small>").Append(H(e.FullyQualifiedErrorId)).Append("</small></div>");
        if (s.LastCompleted != null) sb.Append("<p><b>").Append(H(Labels.Status(s.LastCompleted.Status))).Append("</b> ").Append(H(s.LastCompleted.Message ?? "")).Append("</p>");
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static (double, double, double) PdfColor(Severity s) => s switch
    {
        Severity.Error => PdfWriter.Red,
        Severity.Warning => PdfWriter.Orange,
        Severity.Information => PdfWriter.Blue,
        _ => PdfWriter.Grey,
    };

    /// <summary>Analysis report as PDF (same content as the HTML report).</summary>
    public static byte[] AnalysisToPdf(AnalysisResult r, string? scriptText = null)
    {
        var de = Loc.Language == AppLanguage.German;
        var pdf = new PdfWriter { Title = de ? "Analysebericht" : "Analysis report", FooterText = "PowerShell Debugger" };
        pdf.Heading("PowerShell Debugger – " + (de ? "Analysebericht" : "Analysis report"));
        if (r.FilePath != null) pdf.Paragraph(r.FilePath, PdfWriter.Grey);
        pdf.Paragraph(DateTime.Now.ToString("g", Loc.Culture) + " · " + (de ? "Zielversion " : "Target ") + r.TargetVersion + " · " + Summary(r), PdfWriter.Grey);
        pdf.Rule();
        foreach (var d in r.Diagnostics)
        {
            pdf.Space(4);
            pdf.Paragraph($"{Labels.Severity(d.Severity)} · {Labels.Kind(d.Kind)} · {Labels.Category(d.Category)} · {d.RuleId}", PdfColor(d.Severity), font: PdfWriter.Font.Bold, size: 9);
            pdf.Paragraph(d.Title, font: PdfWriter.Font.Bold, size: 11);
            pdf.Paragraph((de ? "1. Wo: Zeile " : "1. Where: line ") + d.Line + (de ? ", Spalte " : ", column ") + d.Column, indent: 8);
            if (!string.IsNullOrWhiteSpace(d.OriginalCode)) { pdf.Paragraph(de ? "2. Originalcode:" : "2. Original code:", indent: 8); pdf.Code(d.OriginalCode, 20); }
            void Item(string label, string text) { if (!string.IsNullOrWhiteSpace(text)) pdf.Paragraph(label + text, indent: 8); }
            Item(de ? "3. Was der Code tun soll: " : "3. What the code tries to do: ", d.Intent);
            Item(de ? "4. Warum: " : "4. Why: ", d.Why);
            Item(de ? "5. So behebst du es: " : "5. How to fix it: ", d.HowToFix);
            if (!string.IsNullOrWhiteSpace(d.CorrectedCode)) { pdf.Paragraph(de ? "6. Korrigierter Code:" : "6. Corrected code:", indent: 8); pdf.Code(d.CorrectedCode, 20, PdfWriter.Green); }
            Item(de ? "7. Warum die Korrektur funktioniert: " : "7. Why the fix works: ", d.FixExplanation);
            if (d.FixIsSuggestion) Item("", Labels.SuggestionNote);
            Item(de ? "8. Sicherheit: " : "8. Safety: ", d.SafetyNote);
            pdf.Rule();
        }
        if (r.Diagnostics.Count == 0) pdf.Paragraph(de ? "Keine Auffälligkeiten gefunden." : "No findings.");
        if (scriptText != null)
        {
            pdf.Heading(de ? "Skript" : "Script", 2);
            var lines = scriptText.Replace("\r\n", "\n").Split('\n');
            pdf.Code(string.Join("\n", lines.Select((l, i) => $"{i + 1,4}  {l}")), 0);
        }
        pdf.Space(8);
        pdf.Paragraph(de ? "Die statische Analyse führt keinen Code aus. „Mögliche Probleme“ sind keine sicheren Fehler. Erstellt offline mit PowerShell Debugger."
                         : "Static analysis does not execute code. \"Potential problems\" are not definite errors. Created offline with PowerShell Debugger.", PdfWriter.Grey, size: 8.5);
        return pdf.ToBytes();
    }

    /// <summary>Run log as PDF: the text log, with errors in red and warnings in orange.</summary>
    public static byte[] RunLogToPdf(DebugSession s, IEnumerable<RuntimeErrorExplanation>? explanations = null)
    {
        var de = Loc.Language == AppLanguage.German;
        var pdf = new PdfWriter { Title = de ? "Ausführungsprotokoll" : "Run log", FooterText = "PowerShell Debugger" };
        pdf.Heading("PowerShell Debugger – " + (de ? "Ausführungsprotokoll" : "Run log"));
        pdf.Paragraph(DateTime.Now.ToString("g", Loc.Culture) + " · " + s.Engine.DisplayName, PdfWriter.Grey);
        if (s.LastStarted != null)
        {
            pdf.Paragraph((de ? "Skript: " : "Script: ") + s.LastStarted.ScriptPath, PdfWriter.Grey);
            pdf.Paragraph((de ? "Modus: " : "Mode: ") + (s.LastStarted.Practice ? (de ? "Übungsmodus" : "practice mode") : (de ? "echte Ausführung" : "real execution")) + (s.LastStarted.Debug ? " + Debugger" : ""), PdfWriter.Grey);
        }
        pdf.Heading(de ? "Ausgabe" : "Output", 2);
        foreach (var o in s.Output.ToList())
        {
            var color = o.Stream switch
            {
                OutputStreams.HostError => PdfWriter.Red,
                OutputStreams.Warning => PdfWriter.Orange,
                OutputStreams.Verbose or OutputStreams.Debug => PdfWriter.Grey,
                OutputStreams.Information => PdfWriter.Blue,
                _ => PdfWriter.Black,
            };
            var prefix = o.Stream is OutputStreams.Host ? "" : "[" + Labels.Stream(o.Stream) + "] ";
            pdf.Code(string.Join("\n", o.Text.TrimEnd('\n').Split('\n').Select(l => prefix + l.TrimEnd('\r'))), 0, color);
        }
        if (s.Errors.Count > 0)
        {
            pdf.Heading(de ? "Fehler" : "Errors", 2);
            var expl = explanations?.ToList();
            for (int i = 0; i < s.Errors.Count; i++)
            {
                if (expl != null && i < expl.Count) pdf.Paragraph(expl[i].ToText(), PdfWriter.Red);
                else pdf.Paragraph($"{(de ? "Zeile" : "Line")} {s.Errors[i].Line}: {s.Errors[i].Message} ({s.Errors[i].FullyQualifiedErrorId})", PdfWriter.Red);
                pdf.Rule();
            }
        }
        if (s.LastCompleted != null)
        {
            pdf.Heading(de ? "Ergebnis" : "Result", 2);
            pdf.Paragraph(Labels.Status(s.LastCompleted.Status) + (s.LastCompleted.ExitCodeValue is int ec ? $" · Exitcode {ec}" : "") + $" · {s.LastCompleted.DurationMs} ms", font: PdfWriter.Font.Bold);
            if (!string.IsNullOrEmpty(s.LastCompleted.Message)) pdf.Paragraph(s.LastCompleted.Message);
        }
        if (s.OutputWasTruncated) pdf.Paragraph(de ? "(Die Ausgabe war sehr groß und wurde gekürzt.)" : "(The output was very large and was truncated.)", PdfWriter.Grey);
        return pdf.ToBytes();
    }

    /// <summary>Writes text as UTF-8 with BOM (opens correctly in Notepad and Windows PowerShell 5.1).</summary>
    public static void Save(string path, string content) => File.WriteAllText(path, content, new UTF8Encoding(true));
}
