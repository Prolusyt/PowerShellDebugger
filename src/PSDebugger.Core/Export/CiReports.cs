using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Export;

/// <summary>
/// Machine-readable reports of a folder scan for build servers and editors:
/// SARIF 2.1.0 (GitHub code scanning, VS Code SARIF viewer, Azure DevOps), JUnit XML (Jenkins, GitLab,
/// Azure Pipelines test tabs), a self-contained HTML report (no external files or scripts), JSON, and
/// compiler-style lines (<c>file(line,col): error PSD1001: text</c>) that editors' problem matchers understand.
/// All of this is plain text generation – nothing is sent anywhere.
/// </summary>
public static class CiReports
{
    public const string ToolName = "PowerShellDebugger";
    public const string InformationUri = "https://github.com/Prolusyt/PowerShellDebugger";

    private static readonly JsonSerializerOptions JsonOut = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string SarifLevel(Severity s) => s switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "note",
    };

    // ------------------------------------------------------------------ SARIF

    /// <summary>SARIF 2.1.0 log with one run. Rule metadata (texts in the current UI language) comes from the rule catalog.</summary>
    public static string ToSarif(ScanResult scan, string toolVersion, RuleCatalog? catalog = null)
    {
        catalog ??= RuleCatalog.Default;
        var lang = Loc.Language;
        var ruleIds = scan.AllDiagnostics.Select(d => d.RuleId).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var ruleIndex = ruleIds.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.OrdinalIgnoreCase);

        var rules = new JsonArray();
        foreach (var id in ruleIds)
        {
            var sample = scan.AllDiagnostics.First(d => string.Equals(d.RuleId, id, StringComparison.OrdinalIgnoreCase));
            catalog.Rules.TryGetValue(id, out var def);
            var title = def != null ? Generic(def.Title.Get(lang)) : sample.Title;
            var why = def != null ? Generic(def.Why.Get(lang)) : sample.Why;
            var how = def != null ? Generic(def.HowToFix.Get(lang)) : sample.HowToFix;
            var rule = new JsonObject
            {
                ["id"] = id,
                ["name"] = PascalName(title, id),
                ["shortDescription"] = new JsonObject { ["text"] = NonEmpty(title, id) },
                ["fullDescription"] = new JsonObject { ["text"] = NonEmpty(why, title, id) },
                ["help"] = new JsonObject
                {
                    ["text"] = NonEmpty(how, why, title, id),
                    ["markdown"] = $"**{Md(NonEmpty(title, id))}**\n\n{Md(why)}\n\n{Md(how)}".Trim(),
                },
                ["defaultConfiguration"] = new JsonObject { ["level"] = SarifLevel(def?.Severity ?? sample.Severity) },
                ["properties"] = new JsonObject
                {
                    ["category"] = (def?.Category ?? sample.Category).ToString(),
                    ["tags"] = new JsonArray("powershell", (def?.Category ?? sample.Category).ToString(), sample.Source),
                },
            };
            rules.Add(rule);
        }

        var results = new JsonArray();
        foreach (var f in scan.Files)
        {
            var lines = SplitLines(f.Text);
            foreach (var d in f.Result.Diagnostics)
            {
                var region = new JsonObject
                {
                    ["startLine"] = Math.Max(1, d.Line),
                    ["startColumn"] = Math.Max(1, d.Column),
                };
                if (d.EndLine >= d.Line && d.EndLine > 0) region["endLine"] = d.EndLine;
                if (d.EndColumn > 0 && (d.EndLine > d.Line || d.EndColumn > d.Column)) region["endColumn"] = d.EndColumn;
                if (d.Line >= 1 && d.Line <= lines.Length) region["snippet"] = new JsonObject { ["text"] = lines[d.Line - 1] };

                var message = d.Title;
                if (!string.IsNullOrWhiteSpace(d.HowToFix)) message += " – " + d.HowToFix;
                if (!string.IsNullOrWhiteSpace(d.SafetyNote)) message += " ⚠ " + d.SafetyNote;
                var res = new JsonObject
                {
                    ["ruleId"] = d.RuleId,
                    ["ruleIndex"] = ruleIndex[d.RuleId],
                    ["level"] = SarifLevel(d.Severity),
                    ["message"] = new JsonObject { ["text"] = NonEmpty(message, d.RuleId) },
                    ["locations"] = new JsonArray(new JsonObject
                    {
                        ["physicalLocation"] = new JsonObject
                        {
                            ["artifactLocation"] = new JsonObject { ["uri"] = UriPath(f.RelativePath), ["uriBaseId"] = "%SRCROOT%" },
                            ["region"] = region,
                        },
                    }),
                    ["partialFingerprints"] = new JsonObject
                    {
                        // stable across unrelated edits above the line: rule + file + trimmed line text
                        ["primaryLocationLineHash"] = Fingerprint(d.RuleId + "|" + f.RelativePath + "|" +
                                                                  (d.Line >= 1 && d.Line <= lines.Length ? lines[d.Line - 1].Trim() : d.Line.ToString())),
                    },
                    ["properties"] = new JsonObject
                    {
                        ["category"] = d.Category.ToString(),
                        ["kind"] = d.Kind.ToString(),
                        ["severity"] = d.Severity.ToString(),
                        ["source"] = d.Source,
                        ["fixIsSuggestion"] = d.FixIsSuggestion,
                    },
                };
                var fix = SarifFix(d, f);
                if (fix != null) res["fixes"] = new JsonArray(fix);
                results.Add(res);
            }
        }

        var notifications = new JsonArray();
        if (scan.SkippedByLimit > 0)
            notifications.Add(new JsonObject
            {
                ["level"] = "error",
                ["message"] = new JsonObject
                {
                    ["text"] = Loc.Pick($"{scan.SkippedByLimit} weitere Skripte wurden nicht geprüft (Grenze {scan.Files.Count} Dateien, ändern mit --max-files).",
                                        $"{scan.SkippedByLimit} more scripts were not checked (limit {scan.Files.Count} files, change with --max-files)."),
                },
            });
        foreach (var f in scan.Files.Where(f => f.ReadError != null))
            notifications.Add(new JsonObject
            {
                ["level"] = "error",
                ["message"] = new JsonObject { ["text"] = f.ReadError },
                ["locations"] = new JsonArray(new JsonObject
                {
                    ["physicalLocation"] = new JsonObject { ["artifactLocation"] = new JsonObject { ["uri"] = UriPath(f.RelativePath), ["uriBaseId"] = "%SRCROOT%" } },
                }),
            });

        var run = new JsonObject
        {
            ["tool"] = new JsonObject
            {
                ["driver"] = new JsonObject
                {
                    ["name"] = ToolName,
                    ["informationUri"] = InformationUri,
                    ["version"] = toolVersion,
                    ["semanticVersion"] = toolVersion,
                    ["language"] = lang == AppLanguage.English ? "en" : "de",
                    ["rules"] = rules,
                },
            },
            ["originalUriBaseIds"] = new JsonObject
            {
                ["%SRCROOT%"] = new JsonObject { ["uri"] = RootUri(scan.Root) },
            },
            ["invocations"] = new JsonArray(new JsonObject
            {
                ["executionSuccessful"] = true,
                ["toolExecutionNotifications"] = notifications,
            }),
            ["results"] = results,
            ["columnKind"] = "utf16CodeUnits",
        };
        var log = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(run),
        };
        return log.ToJsonString(JsonOut);
    }

    private static JsonObject? SarifFix(Diagnostic d, ScannedFile f)
    {
        if (!d.HasFix) return null;
        var replacements = new JsonArray();
        foreach (var e in d.Fix.OrderBy(e => e.StartOffset))
        {
            if (e.StartOffset < 0 || e.StartOffset + e.Length > f.Text.Length) return null;
            replacements.Add(new JsonObject
            {
                ["deletedRegion"] = new JsonObject { ["charOffset"] = e.StartOffset, ["charLength"] = e.Length },
                ["insertedContent"] = new JsonObject { ["text"] = e.NewText },
            });
        }
        return new JsonObject
        {
            ["description"] = new JsonObject { ["text"] = NonEmpty(d.FixExplanation, d.HowToFix, d.Title) },
            ["artifactChanges"] = new JsonArray(new JsonObject
            {
                ["artifactLocation"] = new JsonObject { ["uri"] = UriPath(f.RelativePath), ["uriBaseId"] = "%SRCROOT%" },
                ["replacements"] = replacements,
            }),
        };
    }

    // ------------------------------------------------------------------ JUnit

    /// <summary>
    /// JUnit XML: one test case per file. Findings at or above <paramref name="failOn"/> make the case fail;
    /// all findings are listed in the failure text / system-out.
    /// </summary>
    public static string ToJUnit(ScanResult scan, Severity? failOn = Severity.Error)
    {
        var sb = new StringBuilder();
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), OmitXmlDeclaration = false };
        using (var sw = new Utf8StringWriter(sb))
        using (var w = XmlWriter.Create(sw, settings))
        {
            int failures = scan.Files.Count(f => FileFails(f, failOn));
            int errors = scan.Files.Count(f => f.ReadError != null);
            w.WriteStartDocument();
            w.WriteStartElement("testsuites");
            w.WriteAttributeString("name", ToolName);
            w.WriteAttributeString("tests", scan.Files.Count.ToString());
            w.WriteAttributeString("failures", (failures - errors).ToString());
            w.WriteAttributeString("errors", errors.ToString());
            w.WriteAttributeString("time", scan.Duration.TotalSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
            w.WriteStartElement("testsuite");
            w.WriteAttributeString("name", Loc.Pick("Statische Analyse", "Static analysis"));
            w.WriteAttributeString("tests", scan.Files.Count.ToString());
            w.WriteAttributeString("failures", (failures - errors).ToString());
            w.WriteAttributeString("errors", errors.ToString());
            w.WriteAttributeString("skipped", "0");
            w.WriteAttributeString("time", scan.Duration.TotalSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
            foreach (var f in scan.Files)
            {
                w.WriteStartElement("testcase");
                var dir = Path.GetDirectoryName(f.RelativePath)?.Replace('\\', '/');
                w.WriteAttributeString("classname", string.IsNullOrEmpty(dir) ? "." : Xml(dir));
                w.WriteAttributeString("name", Xml(f.RelativePath));
                w.WriteAttributeString("file", Xml(f.RelativePath));
                w.WriteAttributeString("time", f.Result.Duration.TotalSeconds.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
                if (f.ReadError != null)
                {
                    w.WriteStartElement("error");
                    w.WriteAttributeString("message", Xml(f.ReadError));
                    w.WriteAttributeString("type", "ReadError");
                    w.WriteEndElement();
                }
                else if (FileFails(f, failOn))
                {
                    var bad = f.Result.Diagnostics.Where(d => d.Severity <= failOn!.Value).ToList();
                    w.WriteStartElement("failure");
                    w.WriteAttributeString("message", Xml(Loc.Pick($"{bad.Count} Befund(e): ", $"{bad.Count} finding(s): ") + string.Join("; ", bad.Take(3).Select(d => $"{d.RuleId} {Loc.Pick("Zeile", "line")} {d.Line}"))));
                    w.WriteAttributeString("type", bad[0].RuleId);
                    w.WriteString(Xml(string.Join("\n", bad.Select(d => CompilerLine(f, d)))));
                    w.WriteEndElement();
                }
                var rest = f.Result.Diagnostics.Where(d => failOn == null || d.Severity > failOn.Value).ToList();
                if (rest.Count > 0)
                {
                    w.WriteStartElement("system-out");
                    w.WriteString(Xml(string.Join("\n", rest.Select(d => CompilerLine(f, d)))));
                    w.WriteEndElement();
                }
                w.WriteEndElement();
            }
            w.WriteEndElement();
            w.WriteEndElement();
            w.WriteEndDocument();
        }
        return sb.ToString();
    }

    private static bool FileFails(ScannedFile f, Severity? failOn) =>
        f.ReadError != null || (failOn != null && f.Result.Diagnostics.Any(d => d.Severity <= failOn.Value));

    /// <summary>Removes characters XML 1.0 cannot contain (control characters from binary files).</summary>
    private static string Xml(string s) => new(s.Where(c => c == '\t' || c == '\n' || c == '\r' || c >= 0x20 && c != 0xFFFE && c != 0xFFFF).ToArray());

    private sealed class Utf8StringWriter : StringWriter
    {
        public Utf8StringWriter(StringBuilder sb) : base(sb, System.Globalization.CultureInfo.InvariantCulture) { }
        public override Encoding Encoding => new UTF8Encoding(false);
    }

    // ------------------------------------------------------------------ compiler-style lines

    /// <summary>MSBuild/VS style: <c>path(line,col): error PSD1001: title</c> – understood by editors' problem matchers.</summary>
    /// <param name="fullPath">Full path instead of the path relative to the scan root – as MSBuild prints it, so terminals
    /// and VS Code's <c>$msCompile</c> problem matcher find the file whatever the current folder is.</param>
    public static string CompilerLine(ScannedFile f, Diagnostic d, bool fullPath = false)
    {
        var kind = d.Severity switch { Severity.Error => "error", Severity.Warning => "warning", _ => "info" };
        return $"{(fullPath ? f.FullPath : f.RelativePath)}({Math.Max(1, d.Line)},{Math.Max(1, d.Column)}): {kind} {d.RuleId}: {d.Title}";
    }

    // ------------------------------------------------------------------ JSON

    public static string ToJson(ScanResult scan, Severity? failOn) => JsonSerializer.Serialize(new
    {
        tool = ToolName,
        root = scan.Root,
        files = scan.Files.Select(f => new
        {
            path = f.RelativePath,
            readError = f.ReadError,
            errors = f.Count(Severity.Error),
            warnings = f.Count(Severity.Warning),
            information = f.Count(Severity.Information),
            hints = f.Count(Severity.Hint),
            diagnostics = f.Result.Diagnostics.Select(d => new
            {
                ruleId = d.RuleId,
                severity = d.Severity.ToString(),
                category = d.Category.ToString(),
                kind = d.Kind.ToString(),
                line = d.Line,
                column = d.Column,
                endLine = d.EndLine,
                endColumn = d.EndColumn,
                title = d.Title,
                why = d.Why,
                howToFix = d.HowToFix,
                correctedCode = string.IsNullOrEmpty(d.CorrectedCode) ? null : d.CorrectedCode,
                hasFix = d.HasFix,
                fixIsSuggestion = d.FixIsSuggestion,
                safetyNote = string.IsNullOrWhiteSpace(d.SafetyNote) ? null : d.SafetyNote,
                source = d.Source,
            }),
        }),
        totals = new
        {
            files = scan.Files.Count,
            errors = scan.Count(Severity.Error),
            warnings = scan.Count(Severity.Warning),
            information = scan.Count(Severity.Information),
            hints = scan.Count(Severity.Hint),
            unreadable = scan.Files.Count(f => f.ReadError != null),
            skippedByLimit = scan.SkippedByLimit,
        },
        rules = TopRules(scan, int.MaxValue).Select(r => new { ruleId = r.RuleId, count = r.Count, severity = r.Severity.ToString(), title = r.Title }),
        failOn = failOn?.ToString(),
        failed = scan.Fails(failOn),
        durationMs = (long)scan.Duration.TotalMilliseconds,
    }, JsonOut);

    /// <summary>Rules ordered by how often they were found.</summary>
    public static List<(string RuleId, int Count, Severity Severity, string Title)> TopRules(ScanResult scan, int take) =>
        scan.AllDiagnostics.GroupBy(d => d.RuleId, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Count(), g.Min(d => d.Severity),
                          RuleCatalog.Default.Rules.TryGetValue(g.Key, out var def) && !string.IsNullOrWhiteSpace(def.Title.Get(Loc.Language)) && g.Count() > 1
                              ? Generic(def.Title.Get(Loc.Language)) : g.First().Title))
            .OrderBy(x => x.Item3).ThenByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Take(take)
            .ToList();

    // ------------------------------------------------------------------ HTML

    /// <summary>One self-contained HTML page (inline CSS, no scripts, no external resources).</summary>
    public static string ToHtml(ScanResult scan, string toolVersion)
    {
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder();
        var title = Loc.Pick("Analysebericht", "Analysis report");
        sb.Append("<!DOCTYPE html><html lang=\"").Append(Loc.Language == AppLanguage.English ? "en" : "de").Append("\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append("<title>").Append(E(title)).Append(" – ").Append(E(ToolName)).Append("</title><style>");
        sb.Append("""
            :root{--bg:#fff;--fg:#1d1d1f;--muted:#6b6b70;--line:#e3e3e8;--err:#c4262e;--warn:#9a6700;--info:#0b62c4;--hint:#6b6b70;--ok:#1a7f37;--code:#f6f6f8}
            @media (prefers-color-scheme:dark){:root{--bg:#161618;--fg:#ececf0;--muted:#a0a0a8;--line:#2d2d33;--err:#ff6b70;--warn:#e0b341;--info:#6cb4ff;--hint:#a0a0a8;--ok:#4cc265;--code:#202024}}
            *{box-sizing:border-box}body{margin:0;font:15px/1.5 "Segoe UI",system-ui,sans-serif;background:var(--bg);color:var(--fg)}
            main{max-width:1100px;margin:0 auto;padding:32px 24px 64px}h1{font-size:26px;margin:0 0 4px}h2{font-size:19px;margin:36px 0 10px}
            .muted{color:var(--muted)}.tiles{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:12px;margin:20px 0}
            .tile{border:1px solid var(--line);border-radius:10px;padding:12px 14px}.tile b{display:block;font-size:26px;font-variant-numeric:tabular-nums}
            table{border-collapse:collapse;width:100%}th,td{text-align:left;padding:7px 10px;border-bottom:1px solid var(--line);vertical-align:top}
            th{font-size:13px;color:var(--muted);font-weight:600}td.n{text-align:right;font-variant-numeric:tabular-nums}
            .Error{color:var(--err)}.Warning{color:var(--warn)}.Information{color:var(--info)}.Hint{color:var(--hint)}.ok{color:var(--ok)}
            details{border:1px solid var(--line);border-radius:10px;margin:10px 0;padding:0 14px}summary{cursor:pointer;padding:10px 0;font-weight:600}
            .f{border-top:1px solid var(--line);padding:10px 0}.f:first-of-type{border-top:0}
            pre{background:var(--code);border-radius:6px;padding:8px 10px;overflow:auto;margin:6px 0;font:13px/1.45 Consolas,"Cascadia Mono",monospace}
            code{font:13px Consolas,"Cascadia Mono",monospace}.lbl{font-weight:600}
            """);
        sb.Append("</style></head><body><main>");
        sb.Append("<h1>").Append(E(title)).Append("</h1>");
        sb.Append("<div class=\"muted\">").Append(E(ToolName)).Append(' ').Append(E(toolVersion)).Append(" · ")
          .Append(E(scan.Root)).Append(" · ").Append(E(DateTime.Now.ToString("yyyy-MM-dd HH:mm"))).Append("</div>");
        sb.Append("<p class=\"muted\">").Append(E(Loc.Pick("Statische Analyse: Kein Skript wurde ausgeführt. Eine statische Analyse kann nicht garantieren, dass ein Skript sicher oder fehlerfrei ist.",
                                                               "Static analysis: no script was executed. Static analysis cannot guarantee that a script is safe or free of errors."))).Append("</p>");

        sb.Append("<div class=\"tiles\">");
        void Tile(string label, int n, string cls) => sb.Append("<div class=\"tile\"><b class=\"").Append(cls).Append("\">").Append(n).Append("</b>").Append(E(label)).Append("</div>");
        Tile(Loc.Pick("Dateien", "Files"), scan.Files.Count, "");
        Tile(Loc.Pick("Fehler", "Errors"), scan.Count(Severity.Error), "Error");
        Tile(Loc.Pick("Warnungen", "Warnings"), scan.Count(Severity.Warning), "Warning");
        Tile(Loc.Pick("Informationen", "Information"), scan.Count(Severity.Information), "Information");
        Tile(Loc.Pick("Hinweise", "Hints"), scan.Count(Severity.Hint), "Hint");
        sb.Append("</div>");

        var top = TopRules(scan, 25);
        if (top.Count > 0)
        {
            sb.Append("<h2>").Append(E(Loc.Pick("Häufigste Befunde", "Most frequent findings"))).Append("</h2><table><thead><tr><th>")
              .Append(E(Loc.Pick("Regel", "Rule"))).Append("</th><th>").Append(E(Loc.Pick("Schwere", "Severity"))).Append("</th><th>")
              .Append(E(Loc.Pick("Beschreibung", "Description"))).Append("</th><th class=\"n\">").Append(E(Loc.Pick("Anzahl", "Count"))).Append("</th></tr></thead><tbody>");
            foreach (var r in top)
                sb.Append("<tr><td><code>").Append(E(r.RuleId)).Append("</code></td><td class=\"").Append(r.Severity).Append("\">").Append(E(Labels.Severity(r.Severity)))
                  .Append("</td><td>").Append(E(r.Title)).Append("</td><td class=\"n\">").Append(r.Count).Append("</td></tr>");
            sb.Append("</tbody></table>");
        }

        sb.Append("<h2>").Append(E(Loc.Pick("Dateien", "Files"))).Append("</h2><table><thead><tr><th>").Append(E(Loc.Pick("Datei", "File")))
          .Append("</th><th class=\"n\">").Append(E(Loc.Pick("Fehler", "Errors"))).Append("</th><th class=\"n\">").Append(E(Loc.Pick("Warnungen", "Warnings")))
          .Append("</th><th class=\"n\">").Append(E(Loc.Pick("Info/Hinweise", "Info/hints"))).Append("</th></tr></thead><tbody>");
        foreach (var f in scan.Files.OrderBy(f => f.ReadError == null).ThenByDescending(f => f.Count(Severity.Error)).ThenByDescending(f => f.Count(Severity.Warning)).ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append("<tr><td>");
            if (f.Result.Diagnostics.Count > 0) sb.Append("<a href=\"#f").Append(Fingerprint(f.RelativePath)).Append("\">").Append(E(f.RelativePath)).Append("</a>");
            else sb.Append(E(f.RelativePath));
            if (f.ReadError != null) sb.Append(" <span class=\"Error\">").Append(E(f.ReadError)).Append("</span>");
            sb.Append("</td><td class=\"n Error\">").Append(f.Count(Severity.Error)).Append("</td><td class=\"n Warning\">").Append(f.Count(Severity.Warning))
              .Append("</td><td class=\"n muted\">").Append(f.Count(Severity.Information) + f.Count(Severity.Hint)).Append("</td></tr>");
        }
        sb.Append("</tbody></table>");

        sb.Append("<h2>").Append(E(Loc.Pick("Befunde im Detail", "Findings in detail"))).Append("</h2>");
        foreach (var f in scan.Files.Where(f => f.Result.Diagnostics.Count > 0))
        {
            var lines = SplitLines(f.Text);
            sb.Append("<details id=\"f").Append(Fingerprint(f.RelativePath)).Append("\"").Append(f.Result.HasErrors ? " open" : "").Append("><summary>")
              .Append(E(f.RelativePath)).Append(" <span class=\"muted\">(").Append(f.Result.Diagnostics.Count).Append(")</span></summary>");
            foreach (var d in f.Result.Diagnostics)
            {
                sb.Append("<div class=\"f\"><div><span class=\"").Append(d.Severity).Append(" lbl\">").Append(E(Labels.Severity(d.Severity))).Append("</span> · <code>")
                  .Append(E(d.RuleId)).Append("</code> · ").Append(E(Loc.Pick("Zeile", "Line"))).Append(' ').Append(d.Line).Append(" · ").Append(E(Labels.Kind(d.Kind)))
                  .Append("</div><div class=\"lbl\">").Append(E(d.Title)).Append("</div>");
                if (d.Line >= 1 && d.Line <= lines.Length) sb.Append("<pre>").Append(E(lines[d.Line - 1])).Append("</pre>");
                if (!string.IsNullOrWhiteSpace(d.Why)) sb.Append("<div><span class=\"lbl\">").Append(E(Loc.Pick("Warum: ", "Why: "))).Append("</span>").Append(E(d.Why)).Append("</div>");
                if (!string.IsNullOrWhiteSpace(d.HowToFix)) sb.Append("<div><span class=\"lbl\">").Append(E(Loc.Pick("So behebst du es: ", "How to fix: "))).Append("</span>").Append(E(d.HowToFix)).Append("</div>");
                if (!string.IsNullOrWhiteSpace(d.CorrectedCode)) sb.Append("<pre>").Append(E(d.CorrectedCode)).Append("</pre>");
                if (d.FixIsSuggestion && d.HasFix) sb.Append("<div class=\"muted\">").Append(E(Labels.SuggestionNote)).Append("</div>");
                if (!string.IsNullOrWhiteSpace(d.SafetyNote)) sb.Append("<div class=\"Warning\"><span class=\"lbl\">").Append(E(Loc.Pick("Sicherheit: ", "Safety: "))).Append("</span>").Append(E(d.SafetyNote)).Append("</div>");
                sb.Append("</div>");
            }
            sb.Append("</details>");
        }
        if (scan.AllDiagnostics.Any() == false) sb.Append("<p class=\"ok\">").Append(E(Loc.Pick("Keine Befunde.", "No findings."))).Append("</p>");
        sb.Append("</main></body></html>");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ helpers

    private static readonly System.Text.RegularExpressions.Regex Placeholder = new(@"\{[A-Za-z][A-Za-z0-9]*\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Rule texts are templates ("{command} has no parameter {param}"); for a list of rules the
    /// placeholders become "…".</summary>
    public static string Generic(string? template) => Placeholder.Replace(template ?? "", "…");

    private static string[] SplitLines(string text) => text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd('\r')).ToArray();

    /// <summary><c>file:///</c> URI of the scan root with every path segment percent-encoded (a literal <c>%41</c> in a
    /// folder name must stay <c>%2541</c>; <see cref="Uri"/> would decode it).</summary>
    public static string RootUri(string root)
    {
        var p = root.Replace('\\', '/').TrimEnd('/');
        if (p.StartsWith("//", StringComparison.Ordinal))   // UNC path \\server\share
            return "file://" + string.Join("/", p[2..].Split('/').Select(Uri.EscapeDataString)) + "/";
        var segments = p.Split('/').Select((seg, i) => i == 0 && seg.Length == 2 && seg[1] == ':' ? seg : Uri.EscapeDataString(seg));
        var path = string.Join("/", segments).TrimStart('/');
        return "file:///" + (path.Length > 0 ? path + "/" : "");
    }

    private static string UriPath(string rel) => string.Join("/", rel.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));

    private static string Fingerprint(string s)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(s));
        return Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    private static string NonEmpty(params string?[] candidates) => candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? "";

    private static string Md(string? s) => (s ?? "").Replace("*", "\\*").Replace("_", "\\_");

    private static string PascalName(string title, string id)
    {
        var words = new string((title ?? "").Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray())
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(8)
            .Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1));
        var name = string.Concat(words);
        return name.Length == 0 ? id : name;
    }
}
