using System.Text.Json;
using System.Text.Json.Serialization;
using PSDebugger.Core;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Explain;
using PSDebugger.Core.Export;
using PSDebugger.Core.Formatting;
using PSDebugger.Core.IO;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Core.Pipeline;
using PSDebugger.Core.Tools;

namespace PSDebugger.Cli;

/// <summary>Non-interactive commands (also used by the menu).</summary>
internal static class Commands
{
    public const int ExitOk = 0, ExitFindings = 1, ExitUsage = 2, ExitRunFailed = 3;

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void WriteJson(object o) => Console.WriteLine(JsonSerializer.Serialize(o, Json));

    /// <summary>Loads a script; prints a friendly error and returns null when it fails.</summary>
    public static ScriptDocument? Load(string path, CliOptions o)
    {
        try
        {
            return ScriptFile.Load(ScriptFile.NormalizeInputPath(path));
        }
        catch (ScriptFileException ex)
        {
            if (o.Json) WriteJson(new { error = ex.Message, file = path });
            else Ui.Error(ex.Message);
            return null;
        }
    }

    // ------------------------------------------------------------------ analyze

    public static int Analyze(string text, string? path, CliOptions o)
    {
        var result = Analyzer.Default.Analyze(text, path, o.ToAnalysisOptions());
        if (!o.IncludeHints) result.Diagnostics.RemoveAll(d => d.Severity == Severity.Hint);
        if (o.Json)
        {
            Console.WriteLine(Exporter.AnalysisToJson(result));
            return result.HasErrors ? ExitFindings : ExitOk;
        }
        Ui.Title(Loc.Pick("Statische Analyse", "Static analysis") + (path != null ? ": " + path : ""));
        Ui.Detail(Loc.Pick("Der Code wird dabei NICHT ausgeführt. Zielversion: ", "The code is NOT executed. Target: ") +
                  (o.Target switch { TargetVersions.PS51 => "Windows PowerShell 5.1", TargetVersions.PS7 => "PowerShell 7", _ => "Windows PowerShell 5.1 + PowerShell 7" }) +
                  (o.SchoolMode ? Loc.Pick(" · Schulmodus an", " · School Mode on") : ""));
        var lines = text.Replace("\r\n", "\n").Split('\n');
        foreach (var d in result.Diagnostics) PrintDiagnostic(d, lines, o.Brief);
        foreach (var n in result.Notes) Ui.Detail(n);
        Ui.Rule();
        int errors = result.Diagnostics.Count(d => d.Severity == Severity.Error);
        int warnings = result.Diagnostics.Count(d => d.Severity == Severity.Warning);
        var summary = Exporter.Summary(result);
        if (errors > 0) Ui.Error(summary);
        else if (warnings > 0) Ui.Warn(summary);
        else Ui.Ok(summary + Loc.Pick(" – keine Fehler gefunden.", " – no errors found."));
        if (result.Diagnostics.Any(d => d.HasFix))
            Ui.Detail(Loc.Pick("Korrekturvorschläge kannst du mit  fix <Datei>  als NEUE Datei speichern (das Original bleibt unverändert).",
                               "Save the suggested corrections as a NEW file with  fix <file>  (the original stays unchanged)."));
        Ui.Detail(Loc.Pick("Hinweis: Eine statische Analyse kann nicht garantieren, dass ein Skript sicher oder fehlerfrei ist.",
                           "Note: static analysis cannot guarantee that a script is safe or free of errors."));
        return errors > 0 ? ExitFindings : ExitOk;
    }

    public static ConsoleColor SeverityColor(Severity s) => s switch
    {
        Severity.Error => ConsoleColor.Red,
        Severity.Warning => ConsoleColor.Yellow,
        Severity.Information => ConsoleColor.Cyan,
        _ => ConsoleColor.Gray,
    };

    public static void PrintDiagnostic(Diagnostic d, string[] lines, bool brief)
    {
        var c = SeverityColor(d.Severity);
        var icon = d.Severity switch { Severity.Error => "✗", Severity.Warning => "⚠", Severity.Information => "ℹ", _ => "·" };
        Ui.Line();
        Ui.Write($"{icon} {Loc.Pick("Zeile", "Line")} {d.Line}, {Loc.Pick("Spalte", "column")} {d.Column}  ", c);
        Ui.Write($"[{Labels.Severity(d.Severity)} · {Labels.Kind(d.Kind)} · {d.RuleId}]  ", ConsoleColor.Gray);
        Ui.Line(d.Title, c);
        if (d.Line >= 1 && d.Line <= lines.Length)
        {
            var src = lines[d.Line - 1].TrimEnd('\r');
            var shown = src.Replace('\t', ' ');
            Ui.Line($"  {d.Line,5} | {shown}", ConsoleColor.Gray);
            int len = d.EndLine == d.Line ? Math.Max(1, d.EndColumn - d.Column) : Math.Max(1, shown.Length - d.Column + 1);
            if (d.Column >= 1 && d.Column <= shown.Length + 1)
                Ui.Line("        | " + new string(' ', d.Column - 1) + new string('^', Math.Min(len, Math.Max(1, shown.Length - d.Column + 1))), c);
        }
        if (brief) return;
        void Part(string label, string text, ConsoleColor col)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            Ui.Write("    " + label + ": ", ConsoleColor.White);
            Ui.Line(text, col);
        }
        // the solution first, the explanation after it
        Part("✔ " + Loc.Pick("Lösung", "Solution"), d.HowToFix, ConsoleColor.Green);
        if (!string.IsNullOrWhiteSpace(d.CorrectedCode))
        {
            Ui.Line("    " + (d.FixIsSuggestion ? Loc.Pick("Korrekturvorschlag (bitte prüfen)", "Suggested correction (please check)") : Loc.Pick("Korrektur", "Correction")) + ":", ConsoleColor.White);
            var diff = TextDiff.Compare(d.OriginalCode, d.CorrectedCode);
            foreach (var l in diff.Lines)
            {
                if (l.Kind == DiffKind.Equal && diff.Lines.Count > 6) continue;
                Ui.Line("      " + l, l.Kind switch { DiffKind.Removed => ConsoleColor.Red, DiffKind.Added => ConsoleColor.Green, _ => ConsoleColor.Gray });
            }
        }
        else Ui.Detail("    " + Loc.Pick("(Keine automatische Korrektur – bitte von Hand ändern.)", "(No automatic fix – please change it by hand.)"));
        Part(Loc.Pick("Was der Code tun soll", "What the code tries to do"), d.Intent, ConsoleColor.Cyan);
        Part(Loc.Pick("Warum", "Why"), d.Why, ConsoleColor.Cyan);
        Part(Loc.Pick("Warum das funktioniert", "Why the fix works"), d.FixExplanation, ConsoleColor.Gray);
        if (d.FixIsSuggestion) Ui.Detail("    " + Labels.SuggestionNote);
        Part("⚠ " + Loc.Pick("Sicherheit", "Safety"), d.SafetyNote, ConsoleColor.Yellow);
        if (d.KbTopic != null && KnowledgeBase.Default.GetTopic(d.KbTopic) is { } t)
            Ui.Detail("    " + Loc.Pick("Mehr dazu: ", "More: ") + $"reference {t.Id}  ({t.Title.Get(Loc.Language)})");
    }

    // ------------------------------------------------------------------ explain

    public static int Explain(string text, string? path, CliOptions o)
    {
        var e = Explainer.Explain(text, o.Level, path);
        if (o.Json)
        {
            WriteJson(new { level = o.Level.ToString(), summary = e.Summary, items = e.Items });
            return ExitOk;
        }
        Ui.Title(Loc.Pick("Erklärung", "Explanation") + (path != null ? ": " + Path.GetFileName(path) : "") + $" ({LevelName(o.Level)})");
        Ui.Detail(Loc.Pick("Das Skript wird dafür NICHT ausgeführt.", "The script is NOT executed for this."));
        if (e.Summary.Length > 0) { Ui.Info(e.Summary); Ui.Line(); }
        foreach (var i in e.Items)
        {
            var indent = new string(' ', i.Depth * 2);
            var lines = i.Line == i.EndLine ? Loc.Pick($"Zeile {i.Line}", $"Line {i.Line}") : Loc.Pick($"Zeilen {i.Line}–{i.EndLine}", $"Lines {i.Line}–{i.EndLine}");
            Ui.Write(indent + lines + ": ", ConsoleColor.Gray);
            Ui.Line(TextUtil.Shorten(i.Code.Replace("\n", " "), 100), ConsoleColor.White);
            foreach (var l in i.Text.Split('\n')) Ui.Line(indent + "   " + l, ConsoleColor.Cyan);
        }
        return ExitOk;
    }

    public static string LevelName(ExplainLevel l) => l switch
    {
        ExplainLevel.Beginner => Loc.Pick("Anfänger", "Beginner"),
        ExplainLevel.Intermediate => Loc.Pick("Fortgeschritten", "Intermediate"),
        _ => Loc.Pick("Technisch", "Technical"),
    };

    // ------------------------------------------------------------------ format

    public static int Format(string text, string? path, ScriptDocument? doc, CliOptions o)
    {
        var r = Formatter.Format(text);
        if (o.Json)
        {
            WriteJson(new { changed = r.Changed, verified = r.Verified, error = r.Error, notes = r.Notes, text = r.Text });
            return r.Error == null ? ExitOk : ExitFindings;
        }
        if (r.Error != null) Ui.Warn(r.Error);
        if (!r.Changed)
        {
            Ui.Ok(Loc.Pick("Der Code ist bereits ordentlich formatiert – nichts zu ändern.", "The code is already formatted – nothing to change."));
            return ExitOk;
        }
        string? target = o.Out;
        if (o.Overwrite && path != null) target = path;
        if (target != null)
        {
            try
            {
                if (o.Overwrite && path != null && File.Exists(path))
                {
                    var backup = path + ".bak";
                    File.Copy(path, backup, true);
                    Ui.Detail(Loc.Pick("Sicherung des Originals: ", "Backup of the original: ") + backup);
                }
                ScriptFile.Save(ScriptFile.NormalizeInputPath(target), r.Text, doc?.Encoding ?? ScriptEncoding.Utf8Bom);
                Ui.Ok(Loc.Pick("Formatierter Code gespeichert: ", "Formatted code saved: ") + target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ScriptFileException)
            {
                Ui.Error(ex.Message);
                return ExitUsage;
            }
        }
        else
        {
            Console.Write(r.Text);
            if (!r.Text.EndsWith('\n')) Console.WriteLine();
        }
        if (!Console.IsOutputRedirected || target != null)
        {
            var diff = TextDiff.Compare(text, r.Text);
            Ui.Detail(Loc.Pick($"{diff.Removed} Zeilen geändert. Geprüft: Die Befehle (Tokens) sind identisch – das Verhalten bleibt gleich.",
                               $"{diff.Removed} lines changed. Verified: the tokens are identical – behaviour is unchanged."));
            if (target == null)
                Ui.Detail(Loc.Pick("Die Datei wurde nicht verändert. Speichern: format <Datei> --out <neue Datei>  (oder --overwrite, legt eine .bak-Sicherung an).",
                                   "The file was not changed. Save with: format <file> --out <new file>  (or --overwrite, which keeps a .bak backup)."));
        }
        return ExitOk;
    }

    // ------------------------------------------------------------------ fix

    public static int Fix(string text, string path, ScriptDocument doc, CliOptions o, bool interactive)
    {
        var result = Analyzer.Default.Analyze(text, path, o.ToAnalysisOptions());
        var fixable = result.Diagnostics.Where(d => d.HasFix && (o.Rules.Count == 0 || o.Rules.Contains(d.RuleId, StringComparer.OrdinalIgnoreCase))).ToList();
        if (fixable.Count == 0)
        {
            if (o.Json) WriteJson(new { applied = 0 });
            else Ui.Ok(Loc.Pick("Es gibt keine automatischen Korrekturen.", "There are no automatic corrections."));
            return ExitOk;
        }
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var chosen = new List<Diagnostic>();
        if (interactive && !o.Json)
        {
            foreach (var d in fixable)
            {
                PrintDiagnostic(d, lines, brief: false);
                if (Ui.Confirm(Loc.Pick("Diese Korrektur übernehmen?", "Apply this correction?"), defaultYes: d.Severity == Severity.Error)) chosen.Add(d);
            }
        }
        // suggestions (depend on the task / several options) are only applied interactively or when their rule is named with --rules
        else chosen = fixable.Where(d => (d.Severity is Severity.Error or Severity.Warning && !d.FixIsSuggestion) || o.Rules.Count > 0).ToList();
        if (chosen.Count == 0)
        {
            Ui.Info(Loc.Pick("Keine Korrektur ausgewählt – nichts gespeichert.", "No correction selected – nothing saved."));
            return ExitOk;
        }
        var fixedText = Analyzer.ApplyFixes(text, chosen);
        var target = o.Out ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".",
            Path.GetFileNameWithoutExtension(path) + Loc.Pick("_korrigiert", "_corrected") + ".ps1");
        if (!o.Overwrite && File.Exists(target) && Path.GetFullPath(target) == Path.GetFullPath(path))
        {
            Ui.Error(Loc.Pick("Die Korrektur wird nie über das Original gespeichert. Wähle mit --out einen anderen Namen.", "Corrections are never written over the original. Choose another name with --out."));
            return ExitUsage;
        }
        try { ScriptFile.Save(target, fixedText, doc.Encoding == ScriptEncoding.Utf8 ? ScriptEncoding.Utf8Bom : doc.Encoding); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ScriptFileException) { Ui.Error(ex.Message); return ExitUsage; }
        var after = Analyzer.Default.Analyze(fixedText, target, o.ToAnalysisOptions());
        if (o.Json)
        {
            WriteJson(new { applied = chosen.Count, rules = chosen.Select(d => d.RuleId), output = target, remaining = after.Diagnostics.Count(d => d.Severity == Severity.Error) });
            return ExitOk;
        }
        Ui.Ok(Loc.Pick($"{chosen.Count} Korrektur(en) übernommen und als neue Datei gespeichert: {target}", $"{chosen.Count} correction(s) applied and saved as a new file: {target}"));
        Ui.Detail(Loc.Pick("Dein Original wurde nicht verändert.", "Your original was not changed."));
        foreach (var l in TextDiff.Compare(text, fixedText).Lines.Where(l => l.Kind != DiffKind.Equal))
            Ui.Line("  " + l, l.Kind == DiffKind.Removed ? ConsoleColor.Red : ConsoleColor.Green);
        Ui.Detail(Loc.Pick("Danach: ", "Afterwards: ") + Exporter.Summary(after));
        return ExitOk;
    }

    // ------------------------------------------------------------------ help / reference

    public static int Help(string name, CliOptions o)
    {
        var text = ReferenceRenderer.Command(name);
        if (text.Length == 0)
        {
            var hits = KnowledgeBase.Default.Search(name, 8);
            if (o.Json) { WriteJson(new { found = false, name, topics = hits.Select(h => new { h.Topic.Id, title = h.Topic.Title.Get(Loc.Language) }) }); return ExitFindings; }
            if (hits.Count > 0)
            {
                if (hits[0].Score >= 50 || hits.Count == 1) return Reference(hits[0].Topic.Id, o);
                Ui.Warn(Loc.Pick($"Kein Befehl „{name}“ gefunden. Passende Themen:", $"No command \"{name}\". Matching topics:"));
                foreach (var h in hits) Ui.Line($"  {h.Topic.Id,-28} {h.Topic.Title.Get(Loc.Language)}", ConsoleColor.Cyan);
                return ExitOk;
            }
            var close = TextUtil.Closest(name, KnowledgeBase.Default.Commands.Keys);
            Ui.Warn(Loc.Pick($"Zu „{name}“ gibt es keinen Eintrag.", $"No entry for \"{name}\".") + (close != null ? Loc.Pick($" Meintest du {close}?", $" Did you mean {close}?") : ""));
            return ExitFindings;
        }
        if (o.Json)
        {
            var kb = KnowledgeBase.Default.GetCommand(name);
            var meta = PSDebugger.Core.Metadata.CommandDatabase.Default.Get(name);
            WriteJson(new { name = kb?.Name ?? meta?.Name, help = kb, metadata = meta, text });
            return ExitOk;
        }
        var first = true;
        foreach (var line in text.Split('\n'))
        {
            if (first) { Ui.Title(line.TrimEnd()); first = false; continue; }
            Ui.Line(line.TrimEnd('\r'), line.StartsWith("    -") ? ConsoleColor.Gray : ConsoleColor.Cyan);
        }
        return ExitOk;
    }

    public static int Reference(string? query, CliOptions o)
    {
        var kb = KnowledgeBase.Default;
        if (string.IsNullOrWhiteSpace(query))
        {
            if (o.Json) { WriteJson(kb.Sections.Select(s => new { s.Id, title = s.Title.Get(Loc.Language), topics = s.Topics.Select(t => new { t.Id, title = t.Title.Get(Loc.Language) }) })); return ExitOk; }
            Ui.Title(Loc.Pick("Offline-Nachschlagewerk", "Offline reference"));
            foreach (var s in kb.Sections) Ui.Line($"  {s.Id}  {s.Title.Get(Loc.Language)}  ({s.Topics.Count})", ConsoleColor.Cyan);
            Ui.Detail(Loc.Pick("Abschnitt anzeigen: reference A   ·   Thema: reference <id>   ·   Suche: reference <Begriff>   ·   Befehl: help Get-Service",
                               "Show section: reference A   ·   topic: reference <id>   ·   search: reference <term>   ·   command: help Get-Service"));
            return ExitOk;
        }
        var section = kb.Sections.FirstOrDefault(s => s.Id.Equals(query, StringComparison.OrdinalIgnoreCase));
        if (section != null)
        {
            if (o.Json) { WriteJson(section); return ExitOk; }
            Ui.Title(section.Id + "  " + section.Title.Get(Loc.Language));
            foreach (var t in section.Topics) Ui.Line($"  {t.Id,-30} {t.Title.Get(Loc.Language)}", ConsoleColor.Cyan);
            return ExitOk;
        }
        var topic = kb.GetTopic(query);
        if (topic == null)
        {
            var hits = kb.Search(query, 15);
            if (hits.Count == 0)
            {
                if (ReferenceRenderer.Command(query).Length > 0) return Help(query, o);
                if (o.Json) WriteJson(new { found = false, query }); else Ui.Warn(Loc.Pick($"Nichts gefunden zu „{query}“.", $"Nothing found for \"{query}\"."));
                return ExitFindings;
            }
            if (hits.Count > 1 && hits[0].Score < 100)
            {
                if (o.Json) { WriteJson(hits.Select(h => new { h.Topic.Id, title = h.Topic.Title.Get(Loc.Language), h.Score })); return ExitOk; }
                Ui.Title(Loc.Pick($"Suchergebnisse für „{query}“", $"Results for \"{query}\""));
                foreach (var h in hits) Ui.Line($"  {h.Topic.Id,-30} {h.Topic.Title.Get(Loc.Language)}", ConsoleColor.Cyan);
                return ExitOk;
            }
            topic = hits[0].Topic;
        }
        if (o.Json) { WriteJson(topic); return ExitOk; }
        var text = ReferenceRenderer.Topic(topic).Split('\n');
        Ui.Title(text[0].TrimEnd());
        foreach (var l in text.Skip(1))
        {
            var line = l.TrimEnd('\r');
            Ui.Line(line, line.StartsWith("    ") ? ConsoleColor.Gray : ConsoleColor.Cyan);
        }
        return ExitOk;
    }

    // ------------------------------------------------------------------ pipeline (static)

    public static int Pipeline(string code, CliOptions o)
    {
        var pipes = PipelineInspector.Inspect(code);
        if (o.Json) { WriteJson(pipes); return ExitOk; }
        if (pipes.Count == 0)
        {
            Ui.Warn(Loc.Pick("Keine Pipeline (Befehl | Befehl) gefunden.", "No pipeline (command | command) found."));
            return ExitFindings;
        }
        foreach (var p in pipes)
        {
            Ui.Title(Loc.Pick("Pipeline in Zeile ", "Pipeline in line ") + p.Line + Loc.Pick(" (Struktur aus dem Code – nichts ausgeführt)", " (structure from the code – nothing executed)"));
            foreach (var s in p.Stages)
            {
                Ui.Write($"  {Loc.Pick("Stufe", "Stage")} {s.Index + 1}: ", ConsoleColor.White);
                Ui.Line(s.Text, ConsoleColor.White);
                Ui.Info("     " + s.Explanation);
                Ui.Detail($"     {Loc.Pick("Eingang", "In")}: {s.InputType}   →   {Loc.Pick("Ausgang", "Out")}: {s.OutputType}");
                if (s.Properties.Count > 0) Ui.Detail("     " + Loc.Pick("Eigenschaften: ", "Properties: ") + string.Join(", ", s.Properties.Take(12)) + (s.Properties.Count > 12 ? ", …" : ""));
                foreach (var w in s.Warnings) Ui.Warn("     ⚠ " + w);
            }
        }
        Ui.Detail(Loc.Pick("Echte Zwischenergebnisse zeigt:  pipeline \"<Code>\" --observe   (führt den Code wirklich aus, nach Rückfrage).",
                           "Real intermediate results:  pipeline \"<code>\" --observe   (really runs the code, after confirmation)."));
        return ExitOk;
    }

    // ------------------------------------------------------------------ small tools

    public static int Wildcard(string pattern, IEnumerable<string> inputs, bool regex, CliOptions o)
    {
        var r = regex ? PatternTester.TestRegex(pattern, inputs) : PatternTester.TestWildcard(pattern, inputs);
        if (o.Json) { WriteJson(new { r.Pattern, r.Operator, r.Valid, r.Error, lines = r.Lines.Select(l => new { l.Input, l.IsMatch, groups = l.Groups.Select(g => new { name = g.Name, value = g.Value }) }), r.Explanation, r.Warnings }); return ExitOk; }
        Ui.Title($"{r.Operator} '{pattern}'");
        if (!r.Valid) Ui.Error(Loc.Pick("Ungültiges Muster: ", "Invalid pattern: ") + r.Error);
        foreach (var e in r.Explanation) Ui.Info("  " + e);
        foreach (var w in r.Warnings) Ui.Warn("  ⚠ " + w);
        foreach (var l in r.Lines)
        {
            Ui.Line($"  {(l.IsMatch ? "✓" : "✗")} \"{l.Input}\" {r.Operator} '{pattern}'  →  {(l.IsMatch ? "$true" : "$false")}", l.IsMatch ? ConsoleColor.Green : ConsoleColor.Gray);
            foreach (var g in l.Groups) Ui.Detail($"       {g.Name} = '{g.Value}'");
        }
        return ExitOk;
    }

    public static int PathInfo(string path, CliOptions o)
    {
        var a = PathHelper.Analyze(path, Environment.CurrentDirectory);
        if (o.Json) { WriteJson(a); return ExitOk; }
        Ui.Title(Loc.Pick("Pfad: ", "Path: ") + path);
        Ui.Info($"  {Loc.Pick("Art", "Kind")}: {a.Kind}   {(a.IsAbsolute ? Loc.Pick("absolut", "absolute") : Loc.Pick("relativ", "relative"))}" + (a.Drive != null ? $"   {Loc.Pick("Laufwerk", "drive")}: {a.Drive}" : ""));
        if (a.Parent != null) Ui.Detail($"  {Loc.Pick("Ordner", "Parent")}: {a.Parent}");
        if (a.Leaf != null) Ui.Detail($"  {Loc.Pick("Name", "Leaf")}: {a.Leaf}" + (a.Extension != null ? $"   {Loc.Pick("Endung", "extension")}: {a.Extension}" : ""));
        if (a.FullPath != null) Ui.Detail($"  {Loc.Pick("Vollständig", "Full path")}: {a.FullPath}");
        if (a.Exists == true) Ui.Ok("  " + (a.IsDirectory == true ? Loc.Pick("Der Ordner existiert.", "The folder exists.") : Loc.Pick("Die Datei existiert.", "The file exists.")));
        else if (a.Exists == false) Ui.Warn("  " + Loc.Pick("Existiert auf diesem Computer nicht.", "Does not exist on this computer."));
        foreach (var p in a.Problems) Ui.Warn("  ⚠ " + p);
        Ui.Line("  " + Loc.Pick("PowerShell-Beispiele:", "PowerShell snippets:"), ConsoleColor.White);
        foreach (var s in a.Snippets) Ui.Detail("    " + s);
        return ExitOk;
    }

    public static int Compare(string a, string b, CliOptions o)
    {
        var da = Load(a, o); if (da == null) return ExitUsage;
        var db = Load(b, o); if (db == null) return ExitUsage;
        var diff = TextDiff.Compare(da.Text, db.Text);
        if (o.Json) { WriteJson(new { identical = diff.Identical, added = diff.Added, removed = diff.Removed, lines = diff.Lines.Where(l => l.Kind != DiffKind.Equal) }); return diff.Identical ? ExitOk : ExitFindings; }
        Ui.Title(Loc.Pick("Vergleich", "Compare"));
        if (diff.Identical) { Ui.Ok(Loc.Pick("Die Skripte sind identisch.", "The scripts are identical.")); return ExitOk; }
        foreach (var line in diff.ToUnified(2, a, b).Split('\n'))
            Ui.Line(line.TrimEnd('\r'), line.StartsWith("+") ? ConsoleColor.Green : line.StartsWith("-") ? ConsoleColor.Red : line.StartsWith("@@") ? ConsoleColor.Cyan : ConsoleColor.Gray);
        Ui.Info(Loc.Pick($"{diff.Added} Zeilen hinzugefügt, {diff.Removed} entfernt.", $"{diff.Added} lines added, {diff.Removed} removed."));
        return ExitFindings;
    }

    /// <summary>All example collections; optional search words filter title, topic, source and code.</summary>
    public static int Examples(CliOptions o, string query = "")
    {
        var catalog = PSDebugger.Core.Examples.ExampleCatalog.Load();
        if (catalog.Collections.Count == 0) { Ui.Error(Loc.Pick("Beispiele nicht gefunden: ", "Examples not found: ") + DataPaths.ExamplesDirectory); return ExitUsage; }
        var filter = new PSDebugger.Core.Examples.ExampleFilter { Query = query };
        var files = catalog.Filter(filter).ToList();
        var lang = Loc.Language;
        if (o.Json)
        {
            var list = files.Select(f => new
            {
                collection = f.Example.Collection.Id, example = f.Example.Id, source = f.Example.Source, exercise = f.Example.Exercise.Get(lang),
                level = f.Example.Level, title = f.Title.Get(lang), kind = f.Kind, safety = f.Safety, path = f.FullPath,
            });
            Console.WriteLine(JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return ExitOk;
        }
        foreach (var collection in catalog.Collections)
        {
            var inCollection = files.Where(f => f.Example.Collection == collection).ToList();
            if (inCollection.Count == 0) continue;
            Ui.Title(collection.Title.Get(lang));
            foreach (var group in inCollection.GroupBy(f => f.Example))
            {
                var ex = group.Key;
                var src = ex.Source.Length > 0 ? $"  [{ex.Source}{(ex.Exercise.De.Length > 0 ? " " + ex.Exercise.Get(lang) : "")}]" : "";
                Ui.Line($"  {ex.Folder}  {ex.Title.Get(lang)}{src}", ConsoleColor.White);
                foreach (var f in group)
                    Ui.Line($"      {f.FullPath}  ({f.Kind}{(f.Safety.Count > 0 ? ", " + string.Join("/", f.Safety) : "")})",
                        f.Kind == "correct" ? ConsoleColor.Green : f.Kind == "broken" ? ConsoleColor.Yellow : ConsoleColor.Gray);
            }
        }
        if (files.Count == 0) Ui.Info(Loc.Pick("Kein Beispiel passt zur Suche.", "No example matches the search."));
        return ExitOk;
    }

    // ------------------------------------------------------------------ short forms (aliases)

    /// <summary>aliases [search]: the alias table (gps = Get-Process …).</summary>
    public static int Aliases(string query, CliOptions o)
    {
        var list = PSDebugger.Core.Editing.ShortForms.List(query);
        if (o.Json)
        {
            WriteJson(list.Select(e => new { alias = e.Alias, command = e.Command, synopsis = e.Synopsis, ps51 = e.In51, ps7 = e.In7 }));
            return ExitOk;
        }
        if (list.Count == 0) { Ui.Info(Loc.Pick("Kein Alias passt zur Suche.", "No alias matches the search.")); return ExitOk; }
        Ui.Title(Loc.Pick("Aliase (Kurzformen) – funktionieren genauso wie der volle Name", "Aliases (short forms) – they work exactly like the full name"));
        foreach (var e in list.Take(query.Length > 0 ? 60 : 1000))
        {
            var ver = e.In51 && e.In7 ? "" : e.In51 ? Loc.Pick("  (nur 5.1)", "  (5.1 only)") : Loc.Pick("  (nur 7)", "  (7 only)");
            Ui.Line($"  {e.Alias,-8} → {e.Command,-24}{ver}  {Trim(e.Synopsis, 70)}", ConsoleColor.Gray);
        }
        if (query.Length > 0 && list.Count > 60) Ui.Detail(Loc.Pick($"… und {list.Count - 60} weitere", $"… and {list.Count - 60} more"));
        return ExitOk;

        static string Trim(string? s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s[..(n - 1)] + "…";
    }

    /// <summary>
    /// msdoku: the offline copy of the Microsoft PowerShell documentation (learn.microsoft.com/powershell).
    /// A command, alias or about_ topic shows its page; anything else is searched.
    /// </summary>
    public static int MicrosoftDocs(IReadOnlyList<string> args, CliOptions o)
    {
        var docs = PSDebugger.Core.Knowledge.MicrosoftDocs.Default;
        if (docs == null)
        {
            Ui.Error(Loc.Pick("Die Microsoft-Dokumentation fehlt: ", "The Microsoft documentation is missing: ") + PSDebugger.Core.Knowledge.MicrosoftDocs.DefaultError);
            return ExitUsage;
        }
        string? version = args.FirstOrDefault(a => docs.Versions.Contains(a));
        bool fullText = args.Any(a => a is "--volltext" or "--fulltext" or "--full");
        bool searchOnly = args.Any(a => a is "--suche" or "--search" or "-s");
        var query = string.Join(' ', args.Where(a => !docs.Versions.Contains(a) && !a.StartsWith("--") && a != "-s")).Trim();

        if (query.Length == 0)
        {
            if (o.Json)
            {
                WriteJson(new { source = docs.Source, commit = docs.Commit, date = docs.Date, license = docs.License, versions = docs.Versions, pages = docs.Docs.Count });
                return ExitOk;
            }
            Ui.Title(Loc.Pick("Microsoft PowerShell-Dokumentation (offline)", "Microsoft PowerShell documentation (offline)"));
            PrintDocsSource(docs);
            Ui.Line();
            foreach (var v in docs.Versions)
            {
                var n = docs.Docs.Count(d => d.Version == v && d.IsCommand);
                var a = docs.Docs.Count(d => d.Version == v && d.IsAbout);
                Ui.Line($"  PowerShell {v,-4}  {n,4} {Loc.Pick("Befehle", "commands")}, {a,3} about_-{Loc.Pick("Themen", "topics")}", ConsoleColor.Gray);
            }
            Ui.Line($"  {Loc.Pick("Lernartikel", "Articles"),-15}  {docs.Docs.Count(d => d.IsArticle),4}", ConsoleColor.Gray);
            Ui.Line();
            Ui.Detail(Loc.Pick("Beispiele:  msdoku Get-Service   ·   msdoku gsv 7.6   ·   msdoku about_Functions   ·   msdoku remoting --volltext",
                               "Examples:  msdocs Get-Service   ·   msdocs gsv 7.6   ·   msdocs about_Functions   ·   msdocs remoting --fulltext"));
            return ExitOk;
        }

        PSDebugger.Core.Knowledge.MsDoc? page = null;
        if (!searchOnly)
        {
            page = docs.Get(query) ?? docs.FindCommand(query, version);
            if (page == null && PSDebugger.Core.Metadata.CommandDatabase.Default.ResolveAlias(query) is { } full) page = docs.FindCommand(full, version);
            if (page == null && !query.StartsWith("about_", StringComparison.OrdinalIgnoreCase)) page = docs.FindCommand("about_" + query, version);
        }
        if (page == null)
        {
            var hits = docs.Search(query, version, fullText, 300);
            if (!searchOnly && hits.Count(h => h.Rank == 0) == 1 && (hits.Count == 1 || hits[1].Rank > 0)) page = hits[0].Doc;
            else
            {
                if (o.Json)
                {
                    WriteJson(hits.Select(h => new { id = h.Doc.Id, title = h.Doc.Title, version = h.Doc.Version, kind = h.Doc.Kind, module = h.Doc.Module, description = h.Doc.Description }));
                    return ExitOk;
                }
                if (hits.Count == 0)
                {
                    Ui.Info(Loc.Pick($"Nichts gefunden für „{query}“.", $"Nothing found for \"{query}\"."));
                    if (!fullText) Ui.Detail(Loc.Pick("Tipp: mit --volltext wird auch im Text der Seiten gesucht.", "Tip: --fulltext also searches the text of the pages."));
                    return ExitOk;
                }
                Ui.Title(Loc.Pick($"{hits.Count} Treffer für „{query}“", $"{hits.Count} results for \"{query}\""));
                foreach (var h in hits.Take(40))
                {
                    var where = h.Doc.IsArticle ? Loc.Pick("Artikel", "article") : h.Doc.Version + " " + h.Doc.Module;
                    Ui.Line($"  {h.Doc.Title,-36} {where}", h.Doc.IsCommand ? ConsoleColor.Cyan : ConsoleColor.White);
                    if (h.Doc.Description.Length > 0) Ui.Line("      " + Shorten(h.Doc.Description, 100), ConsoleColor.Gray);
                    Ui.Line("      msdoku " + (h.Doc.IsArticle || h.Doc.Kind == "module" ? h.Doc.Id : h.Doc.Title + (h.Doc.Version != PSDebugger.Core.Knowledge.MicrosoftDocs.PreferredVersion ? " " + h.Doc.Version : "")), ConsoleColor.DarkGray);
                }
                if (hits.Count > 40) Ui.Detail(Loc.Pick($"… und {hits.Count - 40} weitere – genauer suchen.", $"… and {hits.Count - 40} more – refine the search."));
                return ExitOk;
            }
        }

        var markdown = docs.ReadMarkdown(page);
        if (o.Json)
        {
            WriteJson(new { id = page.Id, title = page.Title, version = page.Version, kind = page.Kind, module = page.Module, url = docs.OnlineUrl(page), markdown });
            return ExitOk;
        }
        var lines = PSDebugger.Core.Knowledge.MarkdownText.ToLines(markdown, AlertTitle);
        Ui.Line((page.IsArticle ? Loc.Pick("Microsoft-Lernartikel", "Microsoft article") : $"PowerShell {page.Version} · {page.Module}"), ConsoleColor.DarkGray);
        foreach (var l in lines)
        {
            switch (l.Kind)
            {
                case PSDebugger.Core.Knowledge.MdLineKind.Heading1: Ui.Line(); Ui.Line(l.Text, ConsoleColor.Cyan); Ui.Line(new string('=', Math.Min(l.Text.Length, 80)), ConsoleColor.Cyan); break;
                case PSDebugger.Core.Knowledge.MdLineKind.Heading2: Ui.Line(l.Text.ToUpperInvariant(), ConsoleColor.Cyan); break;
                case PSDebugger.Core.Knowledge.MdLineKind.Heading3: Ui.Line(l.Text, ConsoleColor.Yellow); break;
                case PSDebugger.Core.Knowledge.MdLineKind.Code: Ui.Line("    " + l.Text, ConsoleColor.Green); break;
                case PSDebugger.Core.Knowledge.MdLineKind.Note: Ui.Line("  " + l.Text, ConsoleColor.Magenta); break;
                case PSDebugger.Core.Knowledge.MdLineKind.Quote: Ui.Line("  │ " + l.Text, ConsoleColor.Gray); break;
                case PSDebugger.Core.Knowledge.MdLineKind.Blank: Ui.Line(); break;
                default: Ui.Line(l.Text); break;
            }
        }
        Ui.Line();
        PrintDocsSource(docs);
        Ui.Line(docs.OnlineUrl(page), ConsoleColor.DarkGray);
        return ExitOk;

        static string Shorten(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
    }

    internal static string AlertTitle(string kind) => kind switch
    {
        "NOTE" => Loc.Pick("Hinweis", "Note"),
        "TIP" => Loc.Pick("Tipp", "Tip"),
        "IMPORTANT" => Loc.Pick("Wichtig", "Important"),
        "WARNING" => Loc.Pick("Warnung", "Warning"),
        "CAUTION" => Loc.Pick("Vorsicht", "Caution"),
        _ => kind,
    };

    private static void PrintDocsSource(PSDebugger.Core.Knowledge.MicrosoftDocs docs) =>
        Ui.Line(Loc.Pick($"Quelle: Microsoft PowerShell-Docs ({docs.Source}), Stand {docs.Date} ({docs.ShortCommit}), Lizenz CC BY 4.0 – Text auf Englisch.",
                         $"Source: Microsoft PowerShell-Docs ({docs.Source}), as of {docs.Date} ({docs.ShortCommit}), licence CC BY 4.0."), ConsoleColor.DarkGray);

    /// <summary>expand / shorten: writes the result as a NEW file (or to the console for stdin); the original is never overwritten without --overwrite (then with a .bak backup).</summary>
    public static int ShortFormsFile(string text, string? path, ScriptDocument? doc, CliOptions o, bool expand)
    {
        var edits = expand ? PSDebugger.Core.Editing.ShortForms.ExpandEdits(text) : PSDebugger.Core.Editing.ShortForms.ShortenEdits(text);
        var result = PSDebugger.Core.Editing.ShortForms.Apply(text, edits);
        if (o.Json && (path == null || edits.Count == 0))
        {
            WriteJson(new { changes = edits.Select(e => new { line = e.Line, kind = e.Kind, from = e.OldText, to = e.NewText }), text = result });
            return ExitOk;
        }
        if (edits.Count == 0)
        {
            Ui.Ok(expand ? Loc.Pick("Keine Kurzformen gefunden – alles ist schon ausgeschrieben.", "No short forms found – everything is already written out.")
                         : Loc.Pick("Keine Befehle mit einer üblichen Kurzform gefunden.", "No commands with a common short form found."));
            return ExitOk;
        }
        if (!o.Json)
            foreach (var e in edits)
                Ui.Line($"  {Loc.Pick("Zeile", "Line")} {e.Line,4}:  {e.OldText}  →  {e.NewText}", e.Kind == "parameter" ? ConsoleColor.Gray : ConsoleColor.Cyan);
        if (path == null)
        {
            Console.Write(result);
            if (!result.EndsWith('\n')) Console.WriteLine();
            return ExitOk;
        }
        var target = o.Overwrite ? path : o.Out ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".",
            Path.GetFileNameWithoutExtension(path) + (expand ? Loc.Pick("_ausgeschrieben", "_expanded") : Loc.Pick("_kurz", "_short")) + ".ps1");
        if (!o.Overwrite && Path.GetFullPath(target) == Path.GetFullPath(path))
        {
            Ui.Error(Loc.Pick("Das Ergebnis wird nie über das Original gespeichert. Wähle mit --out einen anderen Namen (oder --overwrite, dann mit Sicherung).",
                "The result is never written over the original. Choose another name with --out (or --overwrite, then with a backup)."));
            return ExitUsage;
        }
        try
        {
            if (o.Overwrite && File.Exists(path))
            {
                File.Copy(path, path + ".bak", true);
                Ui.Detail(Loc.Pick("Sicherung des Originals: ", "Backup of the original: ") + path + ".bak");
            }
            ScriptFile.Save(target, result, doc?.Encoding is { } enc && enc != ScriptEncoding.Utf8 ? enc : ScriptEncoding.Utf8Bom);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ScriptFileException) { Ui.Error(ex.Message); return ExitUsage; }
        int names = edits.Count(e => e.Kind != "parameter"), parameters = edits.Count(e => e.Kind == "parameter");
        if (o.Json) WriteJson(new { changes = edits.Count, output = target });
        else Ui.Ok((expand ? Loc.Pick($"{names} Alias(e) und {parameters} Parameter ausgeschrieben: ", $"{names} alias(es) and {parameters} parameter(s) written out: ")
                           : Loc.Pick($"{names} Befehl(e) in Kurzformen umgewandelt: ", $"{names} command(s) turned into short forms: ")) + target);
        return ExitOk;
    }
}
