using PSDebugger.Core.Explain;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;

namespace PSDebugger.Cli;

/// <summary>Interactive menu (shown when the CLI is started without arguments, e.g. by double-click).</summary>
internal static class Menu
{
    private static string? _currentText;
    private static string? _currentPath;

    public static async Task<int> RunAsync(CliOptions o)
    {
        if (Console.IsInputRedirected) return Program.Usage();
        Banner();
        while (true)
        {
            Ui.Line();
            if (_currentText != null)
                Ui.Detail(Loc.Pick("Aktueller Code: ", "Current code: ") + (_currentPath ?? Loc.Pick("(eingefügt)", "(pasted)")) +
                          $" – {_currentText.Count(c => c == '\n') + 1} {Loc.Pick("Zeilen", "lines")}");
            Ui.Line(Loc.Pick("""
                  1  PowerShell-Skript hineinziehen oder Pfad eingeben
                  2  PowerShell-Code einfügen
                  3  PowerShell-Code analysieren
                  4  Skript Schritt für Schritt debuggen
                  5  PowerShell-Befehl erklären
                  6  PowerShell-Code formatieren
                  7  Offline-Nachschlagewerk öffnen
                  8  Beenden
                """, """
                  1  Drag in a PowerShell script or enter its path
                  2  Paste PowerShell code
                  3  Analyze PowerShell code
                  4  Debug a script step by step
                  5  Explain a PowerShell command
                  6  Format PowerShell code
                  7  Open the offline PowerShell reference
                  8  Exit
                """), ConsoleColor.White);
            Ui.Detail(Loc.Pick("  Weitere: e = Erklärung des ganzen Skripts, f = Korrekturen speichern, r = ausführen, p = Pipeline, t = Wildcard/Regex-Test, l = Sprache/Language",
                               "  More: e = explain whole script, f = save corrections, r = run, p = pipeline, t = wildcard/regex test, l = language/Sprache"));
            var choice = Ui.Prompt(Loc.Pick("Auswahl: ", "Choice: "), ConsoleColor.Yellow);
            if (choice == null) return 0;
            choice = choice.Trim();
            // a path dragged straight into the menu prompt
            if (choice.Length > 2 && (choice.Contains('\\') || choice.Contains('/')) && File.Exists(ScriptFile.NormalizeInputPath(choice)))
            {
                LoadFile(ScriptFile.NormalizeInputPath(choice), o);
                continue;
            }
            switch (choice.ToLowerInvariant())
            {
                case "1":
                    var p = Ui.ReadPath(Loc.Pick("Datei hier hineinziehen oder Pfad eingeben und Enter drücken: ", "Drag the file here or type its path and press Enter: "));
                    if (p != null && LoadFile(p, o)) Commands.Analyze(_currentText!, _currentPath, o);
                    break;
                case "2":
                    var code = Ui.ReadPastedCode();
                    if (code != null) { _currentText = code; _currentPath = null; Commands.Analyze(code, null, o); }
                    break;
                case "3":
                    if (EnsureCode(o)) Commands.Analyze(_currentText!, _currentPath, o);
                    break;
                case "4":
                    await DebugAsync(o, debug: true);
                    break;
                case "r":
                    await DebugAsync(o, debug: false);
                    break;
                case "5":
                    var cmd = Ui.Prompt(Loc.Pick("Befehl oder Codezeile (z. B. Get-ChildItem -Path C:\\ -Recurse -File): ", "Command or line of code (e.g. Get-ChildItem -Path C:\\ -Recurse -File): "));
                    if (string.IsNullOrWhiteSpace(cmd)) break;
                    var name = cmd.Trim().Split(' ')[0];
                    if (!cmd.Trim().Contains(' ') && Commands.Help(name, o) == 0) break;
                    Commands.Explain(cmd, null, new CliOptions { Level = AskLevel() });
                    break;
                case "e":
                    if (EnsureCode(o)) Commands.Explain(_currentText!, _currentPath, new CliOptions { Level = AskLevel() });
                    break;
                case "6":
                    if (!EnsureCode(o)) break;
                    var r = PSDebugger.Core.Formatting.Formatter.Format(_currentText!);
                    if (!r.Changed) { Ui.Ok(Loc.Pick("Bereits ordentlich formatiert.", "Already formatted.")); break; }
                    Ui.Title(Loc.Pick("Formatierter Code", "Formatted code"));
                    Console.WriteLine(r.Text);
                    Ui.Detail(Loc.Pick("Geprüft: gleiche Befehle, gleiches Verhalten.", "Verified: same tokens, same behaviour."));
                    if (_currentPath != null && Ui.Confirm(Loc.Pick("Als neue Datei speichern (…_formatiert.ps1)?", "Save as a new file (…_formatted.ps1)?")))
                    {
                        var target = Path.Combine(Path.GetDirectoryName(_currentPath) ?? ".", Path.GetFileNameWithoutExtension(_currentPath) + Loc.Pick("_formatiert", "_formatted") + ".ps1");
                        try { ScriptFile.Save(target, r.Text, ScriptEncoding.Utf8Bom); Ui.Ok(target); } catch (Exception ex) { Ui.Error(ex.Message); }
                    }
                    _currentText = r.Text;
                    break;
                case "f":
                    if (_currentPath == null) { Ui.Warn(Loc.Pick("Dafür zuerst eine Datei laden (1).", "Load a file first (1).")); break; }
                    var doc = Commands.Load(_currentPath, o);
                    if (doc != null) Commands.Fix(doc.Text, _currentPath, doc, o, interactive: true);
                    break;
                case "7":
                    await ReferenceAsync(o);
                    break;
                case "p":
                    var pl = Ui.Prompt(Loc.Pick("Pipeline (z. B. Get-Service | Where-Object { $_.Status -eq 'Running' } | Select-Object Name): ", "Pipeline: "));
                    if (string.IsNullOrWhiteSpace(pl)) break;
                    Commands.Pipeline(pl, o);
                    if (Ui.Confirm(Loc.Pick("Pipeline jetzt wirklich ausführen und echte Zwischenergebnisse zeigen?", "Really run the pipeline and show real intermediate results?")))
                    {
                        var practice = Ui.Confirm(Loc.Pick("Im Übungsmodus (simulierte Dienste/Prozesse)?", "In practice mode (simulated services/processes)?"), defaultYes: true);
                        await new DebugConsole(new CliOptions { Yes = true, Practice = practice, Engine = o.Engine }).ObservePipelineAsync(pl);
                    }
                    break;
                case "t":
                    var pat = Ui.Prompt(Loc.Pick("Muster (z. B. *.log oder ^\\d+$): ", "Pattern (e.g. *.log or ^\\d+$): "));
                    if (string.IsNullOrEmpty(pat)) break;
                    var inputs = Ui.Prompt(Loc.Pick("Testtexte, getrennt mit | : ", "Test texts separated by | : ")) ?? "";
                    var isRegex = Ui.Confirm(Loc.Pick("Als regulären Ausdruck (-match) testen? (nein = -like)", "Test as regex (-match)? (no = -like)"));
                    Commands.Wildcard(pat, inputs.Split('|').Select(s => s.Trim()), isRegex, o);
                    break;
                case "l":
                    Loc.Language = Loc.Language == AppLanguage.German ? AppLanguage.English : AppLanguage.German;
                    try { var s = PSDebugger.Core.Settings.AppSettings.Load(); s.Language = Loc.Language; s.Save(); } catch { }
                    Banner();
                    break;
                case "8": case "q": case "exit": case "beenden":
                    return 0;
                case "":
                    break;
                default:
                    Ui.Warn(Loc.Pick("Bitte eine Zahl von 1 bis 8 eingeben.", "Please enter a number from 1 to 8."));
                    break;
            }
        }
    }

    /// <summary>A file was dragged onto PowerShellDebugger-CLI.exe: analyze it, then show the menu.</summary>
    public static async Task<int> WithFileAsync(string path, CliOptions o)
    {
        Banner();
        if (LoadFile(path, o)) Commands.Analyze(_currentText!, _currentPath, o);
        if (Console.IsInputRedirected) return 0;
        return await RunAsync(o);
    }

    private static void Banner()
    {
        Ui.Line();
        Ui.Line("PowerShell Debugger " + Loc.Pick("– Konsole", "– console"), ConsoleColor.Cyan);
        Ui.Detail(Loc.Pick("Offline · Code wird nur nach ausdrücklicher Bestätigung ausgeführt · Sprache wechseln: l",
                           "Offline · code only runs after explicit confirmation · switch language: l"));
    }

    private static bool LoadFile(string path, CliOptions o)
    {
        var doc = Commands.Load(path, o);
        if (doc == null) return false;
        _currentText = doc.Text;
        _currentPath = doc.Path ?? path;
        Ui.Ok(Loc.Pick("Geladen: ", "Loaded: ") + _currentPath + $"  ({doc.EncodingDisplayName})");
        return true;
    }

    private static bool EnsureCode(CliOptions o)
    {
        if (_currentText != null) return true;
        var a = Ui.Prompt(Loc.Pick("Noch kein Code. [1] Datei  [2] Einfügen: ", "No code yet. [1] file  [2] paste: "))?.Trim();
        if (a == "1")
        {
            var p = Ui.ReadPath(Loc.Pick("Datei hineinziehen oder Pfad eingeben: ", "Drag in a file or type its path: "));
            return p != null && LoadFile(p, o);
        }
        if (a == "2")
        {
            var code = Ui.ReadPastedCode();
            if (code == null) return false;
            _currentText = code; _currentPath = null;
            return true;
        }
        return false;
    }

    private static ExplainLevel AskLevel()
    {
        var a = Ui.Prompt(Loc.Pick("Erklärstufe: [1] Anfänger (Standard)  [2] Fortgeschritten  [3] Technisch: ", "Level: [1] beginner (default)  [2] intermediate  [3] technical: "))?.Trim();
        return a switch { "2" => ExplainLevel.Intermediate, "3" => ExplainLevel.Technical, _ => ExplainLevel.Beginner };
    }

    private static async Task DebugAsync(CliOptions o, bool debug)
    {
        string? path = _currentPath;
        if (path == null)
        {
            if (_currentText != null)
            {
                // pasted code: save it to a temporary file only after asking
                if (!Ui.Confirm(Loc.Pick("Der eingefügte Code wird dafür in eine temporäre Datei geschrieben. Weiter?", "The pasted code is written to a temporary file for this. Continue?"))) return;
                var dir = Path.Combine(PSDebugger.Core.DataPaths.TempDirectory, "Laeufe", Guid.NewGuid().ToString("N")[..8]);
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, "Eingefuegt.ps1");
                ScriptFile.Save(path, _currentText, ScriptEncoding.Utf8Bom);
            }
            else
            {
                path = Ui.ReadPath(Loc.Pick("Skript hineinziehen oder Pfad eingeben: ", "Drag in a script or type its path: "));
                if (path == null) return;
                if (!LoadFile(path, o)) return;
                path = _currentPath;
            }
        }
        var opts = new CliOptions { Engine = o.Engine, Target = o.Target, SchoolMode = o.SchoolMode };
        await new DebugConsole(opts).RunAsync(path!, debug);
    }

    private static Task ReferenceAsync(CliOptions o)
    {
        Commands.Reference(null, o);
        while (true)
        {
            var q = Ui.Prompt(Loc.Pick("Abschnitt (A–N), Thema, Befehl oder Suchbegriff (leer = zurück): ", "Section (A–N), topic, command or search term (empty = back): "));
            if (string.IsNullOrWhiteSpace(q)) return Task.CompletedTask;
            q = q.Trim();
            if (q.Contains('-') && PSDebugger.Core.Knowledge.ReferenceRenderer.Command(q).Length > 0 && PSDebugger.Core.Knowledge.KnowledgeBase.Default.GetTopic(q) == null)
                Commands.Help(q, o);
            else Commands.Reference(q, o);
        }
    }
}
