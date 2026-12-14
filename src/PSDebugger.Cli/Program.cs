using PSDebugger.Core;
using PSDebugger.Core.Execution;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Settings;

namespace PSDebugger.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Ui.Init();
        // Windows PowerShell 5.1 (and other .NET Framework callers) write a UTF-8 byte-order mark
        // in front of piped input; without this the first answer would be "\uFEFFJürgen".
        if (Console.IsInputRedirected) Console.SetIn(new BomSkippingReader(Console.In));
        try
        {
            var settings = AppSettings.Load();
            Loc.Language = settings.Language;
            if (settings.RememberStartApproval) StartApproval.RememberForRunningProgram();
        }
        catch { /* defaults */ }

        var o = new CliOptions();
        var err = CliOptions.Parse(args, o);
        if (err != null) { Ui.Error(err); return Commands.ExitUsage; }

        try
        {
            if (o.Positional.Count == 0) return await Menu.RunAsync(o);
            return await DispatchAsync(o);
        }
        catch (Exception ex)
        {
            // last line of defence: never show a raw crash to a beginner
            Ui.Error(Loc.Pick("Unerwarteter Fehler: ", "Unexpected error: ") + ex.Message);
            Ui.Detail(ex.GetType().FullName + Environment.NewLine + ex.StackTrace);
            return 99;
        }
    }

    private static async Task<int> DispatchAsync(CliOptions o)
    {
        var cmd = o.Positional[0].ToLowerInvariant();
        var rest = o.Positional.Skip(1).ToList();
        string? Arg(int i) => i < rest.Count ? rest[i] : null;

        // a file dragged onto the .exe: analyze it
        if (rest.Count == 0 && (cmd.EndsWith(".ps1") || cmd.EndsWith(".psm1") || cmd.EndsWith(".txt") || File.Exists(ScriptFile.NormalizeInputPath(o.Positional[0]))))
            return await Menu.WithFileAsync(ScriptFile.NormalizeInputPath(o.Positional[0]), o);

        switch (cmd)
        {
            case "analyze": case "analyse": case "analysieren": case "check":
            {
                var (text, path) = ReadSource(Arg(0), o);
                return text == null ? Commands.ExitUsage : Commands.Analyze(text, path, o);
            }
            case "scan": case "pruefen": case "prüfen": case "ci":
                return CiCommands.Scan(rest, o);
            case "watch": case "beobachten":
                return CiCommands.Watch(rest, o);
            case "error": case "fehler": case "why": case "warum": case "errormsg":
                return CiCommands.ExplainError(rest, o);
            case "rules": case "regeln":
                return CiCommands.Rules(string.Join(' ', rest), o);
            case "explain": case "erklaeren": case "erklären":
            {
                var src = Arg(0);
                if (src != null && !File.Exists(ScriptFile.NormalizeInputPath(src)) && src != "-")
                    return Commands.Explain(string.Join(' ', rest), null, o); // a command line: explain "Get-ChildItem -Recurse"
                var (text, path) = ReadSource(src, o);
                return text == null ? Commands.ExitUsage : Commands.Explain(text, path, o);
            }
            case "format": case "formatieren":
            {
                var (text, path) = ReadSource(Arg(0), o);
                if (text == null) return Commands.ExitUsage;
                ScriptDocument? doc = path != null ? Commands.Load(path, o) : null;
                return Commands.Format(text, path, doc, o);
            }
            case "fix": case "korrigieren":
            {
                if (Arg(0) == null) return Usage();
                var doc = Commands.Load(Arg(0)!, o);
                return doc == null ? Commands.ExitUsage : Commands.Fix(doc.Text, doc.Path ?? Arg(0)!, doc, o, interactive: !o.Json && !Console.IsInputRedirected && !o.Yes);
            }
            case "debug": case "debuggen":
                return Arg(0) == null ? Usage() : await new DebugConsole(o).RunAsync(Arg(0)!, debug: true);
            case "run": case "ausfuehren": case "ausführen":
                return Arg(0) == null ? Usage() : await new DebugConsole(o).RunAsync(Arg(0)!, debug: false);
            case "help": case "hilfe": case "get-help":
                return Arg(0) == null ? Usage() : Commands.Help(Arg(0)!, o);
            case "reference": case "ref": case "nachschlagen": case "kb":
                return Commands.Reference(rest.Count > 0 ? string.Join(' ', rest) : null, o);
            case "pipeline":
            {
                if (rest.Count == 0) return Usage();
                var code = string.Join(' ', rest.Where(r => r != "--observe"));
                if (File.Exists(ScriptFile.NormalizeInputPath(code))) code = File.ReadAllText(ScriptFile.NormalizeInputPath(code));
                return rest.Contains("--observe") || o.Positional.Contains("--observe")
                    ? await new DebugConsole(o).ObservePipelineAsync(code)
                    : Commands.Pipeline(code, o);
            }
            case "wildcard": case "like":
                return rest.Count < 1 ? Usage() : Commands.Wildcard(rest[0], rest.Skip(1).DefaultIfEmpty("").ToList(), regex: false, o);
            case "regex": case "match":
                return rest.Count < 1 ? Usage() : Commands.Wildcard(rest[0], rest.Skip(1).DefaultIfEmpty("").ToList(), regex: true, o);
            case "path": case "pfad":
                return rest.Count < 1 ? Usage() : Commands.PathInfo(string.Join(' ', rest), o);
            case "compare": case "vergleichen": case "diff":
                return rest.Count < 2 ? Usage() : Commands.Compare(rest[0], rest[1], o);
            case "aliases": case "alias": case "aliase": case "kurzformen":
                return Commands.Aliases(string.Join(' ', rest), o);
            case "expand": case "ausschreiben": case "shorten": case "kuerzen": case "kürzen":
            {
                var (text, path) = ReadSource(Arg(0), o);
                if (text == null) return Commands.ExitUsage;
                ScriptDocument? doc = path != null ? Commands.Load(path, o) : null;
                return Commands.ShortFormsFile(text, path, doc, o, expand: cmd is "expand" or "ausschreiben");
            }
            case "msdoku": case "msdocs": case "msdoc": case "doku": case "docs": case "learn":
                return Commands.MicrosoftDocs(rest, o);
            case "examples": case "beispiele":
                return Commands.Examples(o, string.Join(' ', rest));
            case "engines": case "versions":
                return Engines(o);
            case "version": case "--version":
                Ui.Line("PowerShell Debugger CLI " + typeof(Program).Assembly.GetName().Version?.ToString(3));
                return Commands.ExitOk;
            case "-h": case "--help": case "/?": case "?":
                return Usage(0);
            default:
                Ui.Error(Loc.Pick($"Unbekannter Befehl „{o.Positional[0]}“.", $"Unknown command \"{o.Positional[0]}\"."));
                return Usage();
        }
    }

    /// <summary>File path, "-" for stdin, or nothing (paste mode when interactive).</summary>
    private static (string? Text, string? Path) ReadSource(string? arg, CliOptions o)
    {
        if (arg == null || arg == "-")
        {
            if (Console.IsInputRedirected) return (Console.In.ReadToEnd(), null);
            var pasted = Ui.ReadPastedCode();
            return (pasted, null);
        }
        var doc = Commands.Load(arg, o);
        return doc == null ? (null, null) : (doc.Text, doc.Path ?? arg);
    }

    private static int Engines(CliOptions o)
    {
        var all = EngineLocator.FindAll();
        if (o.Json) { Commands.WriteJson(all.Select(e => new { kind = e.Kind.ToString(), e.Path })); return Commands.ExitOk; }
        Ui.Title(Loc.Pick("Gefundene PowerShell-Versionen", "PowerShell engines found"));
        if (all.Count == 0) Ui.Error(Loc.Pick("Keine gefunden.", "None found."));
        foreach (var e in all) Ui.Ok("  ✓ " + e);
        if (all.All(e => e.Kind != EngineKind.PowerShell7)) Ui.Detail(Loc.Pick("  PowerShell 7 ist nicht installiert (optional).", "  PowerShell 7 is not installed (optional)."));
        Ui.Detail(Loc.Pick("  Auswahl mit --engine 5.1 oder --engine 7", "  Choose with --engine 5.1 or --engine 7"));
        return Commands.ExitOk;
    }

    internal static int Usage(int code = Commands.ExitUsage)
    {
        Ui.Info(Loc.Pick("""
            PowerShell Debugger – Konsolenversion
            Ohne Argumente startet ein Menü. Befehle:

              analyze <Datei|->            Statische Analyse (führt nichts aus)
              explain <Datei|Befehl>       Skript oder Befehl erklären (--level anfaenger|fortgeschritten|technisch)
              format <Datei> [--out neu.ps1 | --overwrite]   Formatieren (Verhalten bleibt gleich)
              fix <Datei> [--out neu.ps1]  Korrekturen als NEUE Datei speichern
              debug <Datei> [-b 5,12] [-- -Param Wert]       Schritt für Schritt debuggen
              run <Datei> [--practice] [--timeout 60] [-- -Param Wert]   Ausführen (nach Rückfrage)
              help <Befehl>                Hilfe zu einem Befehl, z. B. help Get-Service
              reference [Abschnitt|Thema|Suchbegriff]        Offline-Nachschlagewerk
              pipeline "<Code>" [--observe]                  Pipeline-Stufen anzeigen
              wildcard <Muster> <Text…>    -like testen   ·   regex <Muster> <Text…>   -match testen
              path <Pfad>                  Pfad erklären   ·   compare <a.ps1> <b.ps1>  Skripte vergleichen
              examples [Suche]             Beispiele        ·   engines   PowerShell-Versionen
              aliases [Suche]              Kurzformen (gps = Get-Process, gsv = Get-Service, select = Select-Object …)
              msdoku <Befehl|about_…|Suche> [5.1|7.4|7.6] [--volltext]   komplette Microsoft-Doku (offline, Englisch)
              expand <Datei> [--out neu.ps1]   Kurzformen ausschreiben (gps → Get-Process, -desc → -Descending) als NEUE Datei
              shorten <Datei> [--out neu.ps1]  Befehle in Kurzformen umwandeln (Get-Process → gps) als NEUE Datei
              scan [Ordner|Dateien…]       Alle Skripte eines Ordners prüfen (führt nichts aus); Berichte für Build-Server:
                   [--sarif a.sarif] [--junit a.xml] [--html a.html] [--fail-on error|warning|info|hint|none] [--exclude Muster]
              watch [Ordner|Datei]         Bei jedem Speichern neu prüfen (z. B. beim Schreiben in Notepad++ oder VS Code)
              error ["Fehlermeldung"|-] [--script s.ps1]     Kopierte rote Fehlermeldung erklären (5.1/7, Deutsch/Englisch)
              rules [Regel-ID|Suche] [--markdown]            Alle Regeln der Analyse anzeigen

            Optionen: --json  --lang de|en  --engine 5.1|7  --target 5.1|7|both  --no-school  --brief  --no-color  --yes
            Dateipfade dürfen Leerzeichen enthalten (in Anführungszeichen) – Drag & Drop ins Konsolenfenster funktioniert.
            Exitcodes: 0 = ok, 1 = Fehler gefunden, 2 = Aufruf-/Dateiproblem, 3 = Ausführung fehlgeschlagen.
            """, """
            PowerShell Debugger – console version
            Without arguments a menu starts. Commands:

              analyze <file|->             static analysis (runs nothing)
              explain <file|command>       explain a script or command (--level beginner|intermediate|technical)
              format <file> [--out new.ps1 | --overwrite]    format (behaviour unchanged)
              fix <file> [--out new.ps1]   save corrections as a NEW file
              debug <file> [-b 5,12] [-- -Param value]       debug step by step
              run <file> [--practice] [--timeout 60] [-- -Param value]   run (after confirmation)
              help <command>               help for a command, e.g. help Get-Service
              reference [section|topic|term]                 offline reference
              pipeline "<code>" [--observe]                  show pipeline stages
              wildcard <pattern> <text…>   test -like   ·   regex <pattern> <text…>   test -match
              path <path>                  explain a path   ·   compare <a.ps1> <b.ps1>  compare scripts
              examples [search]            examples          ·   engines   PowerShell versions
              aliases [search]             short forms (gps = Get-Process, gsv = Get-Service, select = Select-Object …)
              msdocs <command|about_…|search> [5.1|7.4|7.6] [--fulltext]   complete Microsoft documentation (offline)
              expand <file> [--out new.ps1]    write out short forms (gps → Get-Process, -desc → -Descending) as a NEW file
              shorten <file> [--out new.ps1]   turn commands into short forms (Get-Process → gps) as a NEW file
              scan [folder|files…]         check every script in a folder (runs nothing); reports for build servers:
                   [--sarif a.sarif] [--junit a.xml] [--html a.html] [--fail-on error|warning|info|hint|none] [--exclude pattern]
              watch [folder|file]          check again on every save (e.g. while writing in Notepad++ or VS Code)
              error ["error message"|-] [--script s.ps1]     explain a copied red error message (5.1/7, German/English)
              rules [rule id|search] [--markdown]            list the analyzer's rules

            Options: --json  --lang de|en  --engine 5.1|7  --target 5.1|7|both  --no-school  --brief  --no-color  --yes
            Paths may contain spaces (in quotes) – drag and drop into the console window works.
            Exit codes: 0 = ok, 1 = findings, 2 = usage/file problem, 3 = run failed.
            """));
        return code;
    }
}

/// <summary>Reads redirected standard input and drops a leading byte-order mark (U+FEFF).</summary>
internal sealed class BomSkippingReader : TextReader
{
    private readonly TextReader _inner;
    private bool _checked;

    public BomSkippingReader(TextReader inner) => _inner = inner;

    private void SkipBom()
    {
        if (_checked) return;
        _checked = true;
        if (_inner.Peek() == '\uFEFF') _inner.Read();
    }

    public override int Peek() { SkipBom(); return _inner.Peek(); }
    public override int Read() { SkipBom(); return _inner.Read(); }
    public override int Read(char[] buffer, int index, int count) { SkipBom(); return _inner.Read(buffer, index, count); }
    public override string? ReadLine() { SkipBom(); return _inner.ReadLine(); }
    public override string ReadToEnd() { SkipBom(); return _inner.ReadToEnd(); }
    protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
}
