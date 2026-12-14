using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Cli;

/// <summary>
/// Commands for whole folders and for build servers (<c>scan</c>), for error messages copied out of
/// a console (<c>error</c>) and for browsing the analyzer's rules (<c>rules</c>). Nothing here runs a script.
/// </summary>
internal static class CiCommands
{
    private static string ToolVersion => typeof(CiCommands).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    // ------------------------------------------------------------------ scan

    public static int Scan(List<string> paths, CliOptions o)
    {
        var opts = MakeScanOptions(o, recurse: !o.NoRecurse);

        ScanResult scan;
        try
        {
            scan = ScriptScanner.Scan(paths.Select(ScriptFile.NormalizeInputPath), opts);
        }
        catch (DirectoryNotFoundException ex)
        {
            var msg = Loc.Pick($"Ordner oder Datei nicht gefunden: {ex.Message}", $"Folder or file not found: {ex.Message}");
            if (o.Json) Commands.WriteJson(new { error = msg });
            else Ui.Error(msg);
            return Commands.ExitUsage;
        }

        // reports first, so a failing build still has them
        var written = new List<string>();
        if (!WriteReport(o.Sarif, () => CiReports.ToSarif(scan, ToolVersion), written, o)) return Commands.ExitUsage;
        if (!WriteReport(o.JUnit, () => CiReports.ToJUnit(scan, o.FailOn), written, o)) return Commands.ExitUsage;
        if (!WriteReport(o.Html, () => CiReports.ToHtml(scan, ToolVersion), written, o)) return Commands.ExitUsage;

        bool failed = scan.Fails(o.FailOn);
        if (o.Json)
        {
            Console.WriteLine(CiReports.ToJson(scan, o.FailOn));
            return failed ? Commands.ExitFindings : Commands.ExitOk;
        }

        Ui.Title(Loc.Pick("Ordner prüfen: ", "Scan: ") + scan.Root);
        Ui.Detail(Loc.Pick("Statische Analyse – kein Skript wird ausgeführt.", "Static analysis – no script is executed."));
        if (scan.Files.Count == 0)
        {
            Ui.Warn(Loc.Pick("Keine PowerShell-Skripte gefunden (*.ps1, *.psm1).", "No PowerShell scripts found (*.ps1, *.psm1)."));
            return Commands.ExitOk;
        }

        // compiler-style lines with full paths (as MSBuild): clickable in VS Code / Windows Terminal, parsable by problem matchers
        foreach (var f in scan.Files)
        {
            if (f.ReadError != null) { Ui.Error($"{f.FullPath}: {f.ReadError}"); continue; }
            foreach (var d in f.Result.Diagnostics)
                Ui.Line(CiReports.CompilerLine(f, d, fullPath: true), Commands.SeverityColor(d.Severity));
        }

        Ui.Rule();
        var top = CiReports.TopRules(scan, 10);
        if (top.Count > 0)
        {
            Ui.Line(Loc.Pick("Häufigste Befunde:", "Most frequent findings:"), ConsoleColor.White);
            foreach (var r in top)
                Ui.Line($"  {r.Count,5}×  {r.RuleId,-10} {Shorten(r.Title, 60)}", Commands.SeverityColor(r.Severity));
            Ui.Rule();
        }
        int clean = scan.Files.Count(f => f.ReadError == null && f.Result.Diagnostics.Count == 0);
        var summary = Loc.Pick(
            $"{scan.Files.Count} Datei(en) geprüft in {scan.Duration.TotalSeconds:0.0} s · {scan.Count(Severity.Error)} Fehler · {scan.Count(Severity.Warning)} Warnungen · {scan.Count(Severity.Information)} Infos · {scan.Count(Severity.Hint)} Hinweise · {clean} ohne Befund",
            $"{scan.Files.Count} file(s) checked in {scan.Duration.TotalSeconds:0.0} s · {scan.Count(Severity.Error)} errors · {scan.Count(Severity.Warning)} warnings · {scan.Count(Severity.Information)} info · {scan.Count(Severity.Hint)} hints · {clean} clean");
        if (scan.Count(Severity.Error) > 0) Ui.Error(summary);
        else if (scan.Count(Severity.Warning) > 0) Ui.Warn(summary);
        else Ui.Ok(summary);
        if (scan.SkippedByLimit > 0)
            Ui.Error(Loc.Pick($"{scan.SkippedByLimit} weitere Skripte wurden NICHT geprüft: Grenze {opts.MaxFiles} Dateien (ändern mit --max-files, oder --exclude).",
                              $"{scan.SkippedByLimit} more scripts were NOT checked: limit {opts.MaxFiles} files (change with --max-files, or use --exclude)."));
        int unreadable = scan.Files.Count(f => f.ReadError != null);
        if (unreadable > 0)
            Ui.Warn(Loc.Pick($"{unreadable} Datei(en) konnten nicht gelesen werden – sie zählen als Fehler.",
                             $"{unreadable} file(s) could not be read – they count as errors."));
        foreach (var w in written) Ui.Detail(Loc.Pick("Bericht gespeichert: ", "Report written: ") + w);
        if (failed)
        {
            var level = Labels.Severity(o.FailOn!.Value);
            Ui.Detail(Loc.Pick($"Exitcode 1: Befunde ab Schwere „{level}“, nicht lesbare oder nicht geprüfte Dateien (ändern mit --fail-on error|warning|info|hint|none).",
                               $"Exit code 1: findings of severity \"{level}\" or worse, unreadable or unchecked files (change with --fail-on error|warning|info|hint|none)."));
        }
        return failed ? Commands.ExitFindings : Commands.ExitOk;
    }

    private static ScanOptions MakeScanOptions(CliOptions o, bool recurse)
    {
        var opts = new ScanOptions { Analysis = o.ToAnalysisOptions(), IncludeHints = o.IncludeHints, Recurse = recurse, MaxFiles = o.MaxFiles };
        if (o.Include.Count > 0) { opts.Include.Clear(); opts.Include.AddRange(o.Include); }
        opts.Exclude.AddRange(o.Exclude);
        opts.OnlyRules.AddRange(o.Rules);
        return opts;
    }

    private static bool WriteReport(string? path, Func<string> make, List<string> written, CliOptions o)
    {
        if (string.IsNullOrWhiteSpace(path)) return true;
        try
        {
            var full = Path.GetFullPath(ScriptFile.NormalizeInputPath(path));
            var dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(full, make(), new System.Text.UTF8Encoding(false));
            written.Add(full);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            var msg = Loc.Pick($"Bericht konnte nicht gespeichert werden ({path}): {ex.Message}", $"Could not write the report ({path}): {ex.Message}");
            if (o.Json) Commands.WriteJson(new { error = msg });
            else Ui.Error(msg);
            return false;
        }
    }

    // ------------------------------------------------------------------ watch

    /// <summary>
    /// Analyzes the scripts of a folder (or one file) again every time one is saved – for learners who write
    /// in Notepad++ or VS Code and want instant feedback. Nothing is executed. Ends with Ctrl+C.
    /// </summary>
    public static int Watch(List<string> paths, CliOptions o, CancellationToken? stop = null, Action? ready = null)
    {
        var target = Path.GetFullPath(ScriptFile.NormalizeInputPath(paths.FirstOrDefault() ?? "."));
        bool single = File.Exists(target);
        if (!single && !Directory.Exists(target))
        {
            Ui.Error(Loc.Pick($"Ordner oder Datei nicht gefunden: {target}", $"Folder or file not found: {target}"));
            return Commands.ExitUsage;
        }
        var dir = single ? Path.GetDirectoryName(target)! : target;
        var opts = MakeScanOptions(o, recurse: !o.NoRecurse && !single);

        Ui.Title(Loc.Pick("Beobachten: ", "Watching: ") + target);
        Ui.Detail(Loc.Pick("Jedes Speichern prüft das Skript neu (statische Analyse, nichts wird ausgeführt). Beenden mit Strg+C.",
                           "Every save checks the script again (static analysis, nothing is executed). Stop with Ctrl+C."));
        var first = ScriptScanner.Scan(new[] { target }, opts);
        foreach (var f in first.Files) PrintFileSummary(f);

        using var cts = new CancellationTokenSource();
        using var linked = stop is { } token ? CancellationTokenSource.CreateLinkedTokenSource(cts.Token, token) : CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        ConsoleCancelEventHandler onCancel = (_, e) => { e.Cancel = true; cts.Cancel(); };
        Console.CancelKeyPress += onCancel;
        var pending = new System.Collections.Concurrent.ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        var lastText = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in first.Files) lastText[f.FullPath] = f.Text;
        using var watcher = new FileSystemWatcher(dir)
        {
            IncludeSubdirectories = opts.Recurse,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
        };
        void OnChange(string path)
        {
            // the same files a scan of the folder would check (--include, --exclude, no bin/obj/node_modules …)
            if (single ? !string.Equals(path, target, StringComparison.OrdinalIgnoreCase) : !ScriptScanner.Accepts(path, dir, opts)) return;
            pending[path] = DateTime.UtcNow;
        }
        watcher.Changed += (_, e) => OnChange(e.FullPath);
        watcher.Created += (_, e) => OnChange(e.FullPath);
        watcher.Renamed += (_, e) => OnChange(e.FullPath);   // editors save via a temporary file and rename
        watcher.EnableRaisingEvents = true;
        ready?.Invoke();
        try
        {
            while (!linked.IsCancellationRequested)
            {
                try { Task.Delay(150, linked.Token).Wait(); } catch (AggregateException) { break; }
                // editors write in several steps: wait until the file has been quiet for a moment
                foreach (var (path, when) in pending.ToArray())
                {
                    if (DateTime.UtcNow - when < TimeSpan.FromMilliseconds(250)) continue;
                    pending.TryRemove(path, out _);
                    if (!File.Exists(path)) continue;
                    ScanResult scan;
                    try { scan = ScriptScanner.Scan(new[] { path }, opts); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }   // deleted or renamed meanwhile
                    var f = scan.Files.FirstOrDefault();
                    if (f == null) continue;
                    if (lastText.TryGetValue(path, out var before) && before == f.Text) continue;   // touched, not changed
                    lastText[path] = f.Text;
                    Ui.Rule();
                    Ui.Detail(DateTime.Now.ToString("HH:mm:ss") + "  " + Path.GetRelativePath(dir, path));
                    if (f.ReadError != null) { Ui.Error(f.ReadError); continue; }
                    var lines = f.Text.Replace("\r\n", "\n").Split('\n');
                    foreach (var d in f.Result.Diagnostics) Commands.PrintDiagnostic(d, lines, brief: o.Brief || f.Result.Diagnostics.Count > 5);
                    PrintFileSummary(f);
                }
            }
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
        Ui.Detail(Loc.Pick("Beobachten beendet.", "Stopped watching."));
        return Commands.ExitOk;
    }

    private static void PrintFileSummary(ScannedFile f)
    {
        if (f.ReadError != null) { Ui.Error($"  ✗ {f.RelativePath}: {f.ReadError}"); return; }
        int e = f.Count(Severity.Error), w = f.Count(Severity.Warning), rest = f.Count(Severity.Information) + f.Count(Severity.Hint);
        var text = $"  {f.RelativePath}: " + Loc.Pick($"{e} Fehler · {w} Warnungen · {rest} Hinweise", $"{e} errors · {w} warnings · {rest} hints");
        if (e > 0) Ui.Error("✗" + text);
        else if (w > 0) Ui.Warn("⚠" + text);
        else Ui.Ok("✓" + text);
    }

    // ------------------------------------------------------------------ error

    public static int ExplainError(List<string> rest, CliOptions o)
    {
        string? text;
        if (rest.Count == 1 && rest[0] == "-" || rest.Count == 0 && Console.IsInputRedirected) text = Console.In.ReadToEnd();
        else if (rest.Count == 1 && File.Exists(ScriptFile.NormalizeInputPath(rest[0])) && !rest[0].EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            text = File.ReadAllText(ScriptFile.NormalizeInputPath(rest[0]));   // a saved error text (e.g. fehler.txt)
        else if (rest.Count > 0) text = string.Join(' ', rest);
        else
        {
            Ui.Info(Loc.Pick("Füge die komplette rote Fehlermeldung ein (mit den Zeilen „In …“/„At …“, CategoryInfo und FullyQualifiedErrorId, wenn vorhanden).",
                             "Paste the complete red error message (with the \"At …\" lines, CategoryInfo and FullyQualifiedErrorId if present)."));
            text = Ui.ReadPastedCode();
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            var msg = Loc.Pick("Keine Fehlermeldung angegeben.", "No error message given.");
            if (o.Json) Commands.WriteJson(new { error = msg });
            else Ui.Error(msg);
            return Commands.ExitUsage;
        }

        string? scriptText = null, scriptPath = null;
        if (o.Script != null)
        {
            var doc = Commands.Load(o.Script, o);
            if (doc == null) return Commands.ExitUsage;
            scriptText = doc.Text; scriptPath = doc.Path ?? o.Script;
        }

        var all = ErrorTextParser.ExplainAll(text, RuntimeErrorExplainer.Default, scriptText, scriptPath, max: 10, o.ToAnalysisOptions());
        if (o.Json)
        {
            Commands.WriteJson(all.Select(ex => new
            {
                matched = ex.Entry?.Id,
                title = ex.Title,
                why = ex.Why,
                howToFix = ex.HowToFix,
                example = string.IsNullOrEmpty(ex.Example) ? null : ex.Example,
                kbTopic = ex.KbTopic,
                neverAutoFix = ex.NeverAutoFix,
                parsed = new
                {
                    message = ex.Error.Message,
                    fullyQualifiedErrorId = NullIfEmpty(ex.Error.FullyQualifiedErrorId),
                    category = NullIfEmpty(ex.Error.Category),
                    exceptionType = NullIfEmpty(ex.Error.ExceptionType),
                    command = NullIfEmpty(ex.Error.CommandName),
                    target = NullIfEmpty(ex.Error.TargetName),
                    script = NullIfEmpty(ex.Error.ScriptName),
                    line = ex.Error.Line > 0 ? ex.Error.Line : (int?)null,
                    column = ex.Error.Column > 0 ? ex.Error.Column : (int?)null,
                    code = NullIfEmpty(ex.Error.LineText),
                },
                related = ex.RelatedDiagnostics.Select(d => new { d.RuleId, d.Line, d.Title, d.HowToFix }),
            }));
            return Commands.ExitOk;
        }

        Ui.Title(all.Count > 1 ? Loc.Pick($"{all.Count} Fehlermeldungen erklärt", $"{all.Count} error messages explained")
                               : Loc.Pick("Fehlermeldung erklärt", "Error message explained"));
        for (int i = 0; i < all.Count; i++)
        {
            if (i > 0) Ui.Rule();
            PrintExplanation(all[i], all.Count > 1 ? i + 1 : 0);
        }
        if (scriptText == null && all.Any(x => x.Error.Line > 0))
            Ui.Detail(Loc.Pick("Tipp: Mit --script <Datei> prüft die statische Analyse auch die betroffenen Zeilen.",
                               "Tip: with --script <file> static analysis also checks the affected lines."));
        else if (scriptText != null && !all.Any(x => x.Error.Line > 0 && ErrorTextParser.IsSameScript(x.Error.ScriptName, scriptPath)))
            Ui.Detail(Loc.Pick($"Keine der Meldungen nennt das Skript {Path.GetFileName(scriptPath)} – dessen Zeilen wurden nicht geprüft.",
                               $"None of the messages names the script {Path.GetFileName(scriptPath)} – its lines were not checked."));
        return Commands.ExitOk;
    }

    private static void PrintExplanation(RuntimeErrorExplanation ex, int number)
    {
        var e = ex.Error;
        Ui.Line((number > 0 ? number + ". " : "") + ex.Title, ex.Entry != null ? ConsoleColor.Yellow : ConsoleColor.White);
        Ui.Line();
        void Part(string label, string? value, ConsoleColor color = ConsoleColor.Gray)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            Ui.Write("  " + label + ": ", ConsoleColor.White);
            Ui.Line(value, color);
        }
        Part(Loc.Pick("Meldung", "Message"), e.Message);
        Part(Loc.Pick("Befehl", "Command"), e.CommandName);
        if (e.Line > 0) Part(Loc.Pick("Stelle", "Location"), (string.IsNullOrEmpty(e.ScriptName) ? "" : e.ScriptName + " – ") + Loc.Pick("Zeile ", "line ") + e.Line + (e.Column > 0 ? Loc.Pick(", Spalte ", ", column ") + e.Column : ""));
        Part("Code", e.LineText);
        Part(Loc.Pick("Betroffen", "Target"), e.TargetName);
        Part("FullyQualifiedErrorId", e.FullyQualifiedErrorId, ConsoleColor.DarkGray);
        Ui.Line();
        Part(Loc.Pick("Warum", "Why"), ex.Why);
        Part(Loc.Pick("So behebst du es", "How to fix"), ex.HowToFix, ConsoleColor.Green);
        if (!string.IsNullOrWhiteSpace(ex.Example))
        {
            Ui.Line("  " + Loc.Pick("Beispiel", "Example") + ":", ConsoleColor.White);
            foreach (var line in ex.Example.Replace("\r\n", "\n").Split('\n')) Ui.Line("    " + line, ConsoleColor.Cyan);
        }
        if (ex.NeverAutoFix)
            Ui.Warn("  " + Loc.Pick("Achtung: Hier gibt es bewusst keine automatische Korrektur – prüfe selbst, was passieren soll.",
                                    "Careful: there is deliberately no automatic fix here – decide yourself what should happen."));
        foreach (var d in ex.RelatedDiagnostics)
            Ui.Line("  " + Loc.Pick("Die statische Analyse meldet in dieser Zeile: ", "Static analysis reports on this line: ") + $"{d.RuleId} {d.Title}", Commands.SeverityColor(d.Severity));
        if (ex.KbTopic != null)
            Ui.Detail("  " + Loc.Pick("Mehr dazu: reference ", "More: reference ") + ex.KbTopic);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    // ------------------------------------------------------------------ rules

    public static int Rules(string query, CliOptions o)
    {
        var cat = RuleCatalog.Default;
        var lang = Loc.Language;
        var all = cat.Rules.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        var q = query.Trim();

        if (q.Length > 0 && cat.Rules.TryGetValue(q, out var one) && !o.Markdown)
        {
            if (o.Json) { Commands.WriteJson(RuleJson(one, lang, full: true)); return Commands.ExitOk; }
            Ui.Title($"{one.Id} – {CiReports.Generic(one.Title.Get(lang))}");
            Ui.Line($"{Labels.Severity(one.Severity)} · {Labels.Category(one.Category)}", Commands.SeverityColor(one.Severity));
            void Part(string label, string text)
            {
                text = CiReports.Generic(text);
                if (string.IsNullOrWhiteSpace(text)) return;
                Ui.Line();
                Ui.Line(label, ConsoleColor.White);
                Ui.Line("  " + text);
            }
            Part(Loc.Pick("Was gemeint war", "What was intended"), one.Intent.Get(lang));
            Part(Loc.Pick("Warum das ein Problem ist", "Why it is a problem"), one.Why.Get(lang));
            Part(Loc.Pick("So behebst du es", "How to fix"), one.HowToFix.Get(lang));
            Part(Loc.Pick("Warum die Korrektur funktioniert", "Why the fix works"), one.FixExplanation.Get(lang));
            if (one.Variants.Count > 0)
            {
                Ui.Line();
                Ui.Line(Loc.Pick("Varianten", "Variants"), ConsoleColor.White);
                foreach (var v in one.Variants) Ui.Line($"  {v.Key}: {VariantTitle(v.Value, lang)}");
            }
            if (one.KbTopic != null) Ui.Detail(Loc.Pick("\nMehr dazu: reference ", "\nMore: reference ") + one.KbTopic);
            return Commands.ExitOk;
        }

        var list = q.Length == 0 ? all : all.Where(r =>
            r.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            r.Title.De.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Title.En.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            r.Why.De.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Why.En.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            r.Category.ToString().Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        if (o.Markdown) { Console.Write(RulesMarkdown(list, lang)); return Commands.ExitOk; }
        if (o.Json) { Commands.WriteJson(list.Select(r => RuleJson(r, lang, full: false))); return Commands.ExitOk; }

        Ui.Title(Loc.Pick($"Regeln der statischen Analyse ({list.Count} von {all.Count})", $"Static analysis rules ({list.Count} of {all.Count})"));
        foreach (var g in list.GroupBy(r => r.Category).OrderBy(g => g.Key))
        {
            Ui.Line();
            Ui.Line(Labels.Category(g.Key), ConsoleColor.White);
            foreach (var r in g)
                Ui.Line($"  {r.Id,-9} {Labels.Severity(r.Severity),-12} {Shorten(CiReports.Generic(r.Title.Get(lang)), 70)}", Commands.SeverityColor(r.Severity));
        }
        Ui.Line();
        Ui.Detail(Loc.Pick("Details: rules <Regel-ID>   ·   Suche: rules <Begriff>   ·   Als Markdown: rules --markdown",
                           "Details: rules <rule id>   ·   search: rules <term>   ·   as Markdown: rules --markdown"));
        return Commands.ExitOk;
    }

    /// <summary>A variant's own title with its {placeholders} replaced; a variant that only changes the explanation has none.</summary>
    private static string VariantTitle(RuleVariant v, AppLanguage lang)
    {
        var t = v.Title.Get(lang);
        return string.IsNullOrWhiteSpace(t) ? Loc.Pick("(gleicher Titel, eigene Erklärung)", "(same title, own explanation)") : CiReports.Generic(t);
    }

    private static object RuleJson(RuleDefinition r, AppLanguage lang, bool full) => full
        ? (object)new
        {
            id = r.Id, severity = r.Severity.ToString(), category = r.Category.ToString(), title = CiReports.Generic(r.Title.Get(lang)),
            intent = CiReports.Generic(r.Intent.Get(lang)), why = CiReports.Generic(r.Why.Get(lang)), howToFix = CiReports.Generic(r.HowToFix.Get(lang)), fixExplanation = CiReports.Generic(r.FixExplanation.Get(lang)),
            kbTopic = r.KbTopic, variants = r.Variants.ToDictionary(v => v.Key, v => VariantTitle(v.Value, lang)),
        }
        : new { id = r.Id, severity = r.Severity.ToString(), category = r.Category.ToString(), title = CiReports.Generic(r.Title.Get(lang)), intent = (string?)null, why = CiReports.Generic(r.Why.Get(lang)), howToFix = CiReports.Generic(r.HowToFix.Get(lang)), fixExplanation = (string?)null, kbTopic = r.KbTopic, variants = (Dictionary<string, string>?)null };

    /// <summary>A rule reference as Markdown (used for docs/RULES-*.md).</summary>
    internal static string RulesMarkdown(IEnumerable<RuleDefinition> rules, AppLanguage lang)
    {
        string Cell(string s) => (s ?? "").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        var de = lang != AppLanguage.English;
        var sb = new System.Text.StringBuilder();
        var list = rules.ToList();
        sb.AppendLine(de ? "# Regeln der statischen Analyse" : "# Static analysis rules").AppendLine();
        sb.AppendLine(de
            ? $"{list.Count} Regeln. Erzeugt mit `PowerShellDebugger-CLI rules --markdown --de`. Die Analyse führt nie Code aus."
            : $"{list.Count} rules. Generated with `PowerShellDebugger-CLI rules --markdown --en`. The analysis never runs code.").AppendLine();
        foreach (var g in list.GroupBy(r => r.Category).OrderBy(g => g.Key))
        {
            sb.AppendLine("## " + Labels.Category(g.Key)).AppendLine();
            sb.AppendLine(de ? "| Regel | Schwere | Titel | So behebst du es |" : "| Rule | Severity | Title | How to fix |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var r in g.OrderBy(r => r.Id, StringComparer.Ordinal))
                sb.AppendLine($"| `{r.Id}` | {Labels.Severity(r.Severity)} | {Cell(CiReports.Generic(r.Title.Get(lang)))} | {Cell(CiReports.Generic(r.HowToFix.Get(lang)))} |");
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 1) + "…";
}
