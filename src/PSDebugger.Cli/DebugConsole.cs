using System.Collections.Concurrent;
using System.Text.Json;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Cli;

/// <summary>
/// Runs a script for real (explicit action) or debugs it step by step in the console, using the
/// same worker/DebugSession as the GUI. The script runs in a separate PowerShell process.
/// </summary>
internal sealed class DebugConsole
{
    private readonly CliOptions _o;
    private readonly BlockingCollection<object> _events = new();
    private readonly List<string> _watches = new();
    private readonly List<BreakpointSpec> _breakpoints = new();
    private string[] _lines = Array.Empty<string>();
    private List<VariableInfo> _lastVars = new();
    private int _ctrlC;

    private sealed record InputEvent(InputRequest Request);
    private sealed record StopEvent(StoppedInfo Info);
    private sealed record DoneEvent(CompletedInfo Info);

    public DebugConsole(CliOptions o) => _o = o;

    public static EngineInfo? PickEngine(CliOptions o)
    {
        var engine = EngineLocator.Find(o.Engine ?? EngineKind.WindowsPowerShell);
        if (engine == null)
        {
            Ui.Error(Loc.Pick("Es wurde keine PowerShell gefunden (weder Windows PowerShell 5.1 noch PowerShell 7).",
                              "No PowerShell found (neither Windows PowerShell 5.1 nor PowerShell 7)."));
            return null;
        }
        if (o.Engine != null && engine.Kind != o.Engine)
            Ui.Warn(o.Engine == EngineKind.PowerShell7
                ? Loc.Pick("PowerShell 7 ist nicht installiert – verwende stattdessen ", "PowerShell 7 is not installed – using ") + engine.DisplayName
                : Loc.Pick("Windows PowerShell 5.1 nicht gefunden – verwende ", "Windows PowerShell 5.1 not found – using ") + engine.DisplayName);
        return engine;
    }

    /// <param name="debug">true = step-by-step debugging; false = plain run.</param>
    public async Task<int> RunAsync(string path, bool debug)
    {
        ScriptDocument doc;
        try { doc = ScriptFile.Load(ScriptFile.NormalizeInputPath(path)); }
        catch (ScriptFileException ex) { Ui.Error(ex.Message); return Commands.ExitUsage; }
        path = doc.Path ?? path;
        _lines = doc.Text.Replace("\r\n", "\n").Split('\n');

        var engine = PickEngine(_o);
        if (engine == null) return Commands.ExitUsage;

        // 1) static check first – the user sees warnings BEFORE anything runs
        var analysis = Analyzer.Default.Analyze(doc.Text, path, _o.ToAnalysisOptions());
        if (!_o.Json) PrintPreRunSummary(analysis, path, engine, debug);
        if (analysis.ParseErrorCount > 0)
        {
            if (_o.Json) Commands.WriteJson(new { status = "notStarted", reason = "parseErrors", diagnostics = analysis.Diagnostics.Where(d => d.Category == DiagnosticCategory.SyntaxError) });
            else Ui.Error(Loc.Pick("Das Skript enthält Syntaxfehler und kann nicht gestartet werden. Zeige sie mit: analyze <Datei>",
                                   "The script has syntax errors and cannot start. Show them with: analyze <file>"));
            return Commands.ExitFindings;
        }

        // 2) explicit confirmation (never automatic)
        bool practice = _o.Practice;
        if (!_o.Yes)
        {
            if (Console.IsInputRedirected)
            {
                Ui.Error(Loc.Pick("Echte Ausführung braucht eine Bestätigung. Ohne Konsole: --yes angeben (oder --practice für den Übungsmodus).",
                                  "Real execution needs confirmation. Without a console pass --yes (or --practice)."));
                return Commands.ExitUsage;
            }
            if (!practice)
            {
                var a = Ui.Prompt(Loc.Pick("Wie ausführen?  [E] echt   [U] Übungsmodus (simuliert, temporärer Ordner)   [A] abbrechen: ",
                                           "How to run?  [R] real   [P] practice mode (simulated, temp folder)   [C] cancel: "), ConsoleColor.Yellow)?.Trim().ToLowerInvariant();
                if (a is null or "" or "a" or "c" or "abbrechen" or "cancel") { Ui.Info(Loc.Pick("Abgebrochen – nichts wurde ausgeführt.", "Cancelled – nothing was run.")); return Commands.ExitOk; }
                practice = a is "u" or "p";
            }
        }

        // 3) parameters
        var declared = ScriptParameters.Read(doc.Text);
        var args = _o.BuildScriptArguments(declared);
        if (!_o.Json && !Console.IsInputRedirected && args.Count == 0 && declared.Count > 0) args = AskParameters(declared);

        // 4) breakpoints
        foreach (var l in _o.Breakpoints) _breakpoints.Add(BreakpointSpec.AtLine(l));
        bool stopOnEntry = debug && _breakpoints.Count == 0;
        if (debug && !_o.Json && !Console.IsInputRedirected && _o.Breakpoints.Count == 0)
        {
            var b = Ui.Prompt(Loc.Pick("Haltepunkte (Zeilennummern, z. B. 5,12 – leer = in der ersten Zeile anhalten): ",
                                       "Breakpoints (line numbers, e.g. 5,12 – empty = stop at the first line): "));
            foreach (var part in (b ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (int.TryParse(part, out var n)) _breakpoints.Add(BreakpointSpec.AtLine(n));
            stopOnEntry = _breakpoints.Count == 0;
        }

        using var practiceEnv = practice ? PracticeEnvironment.Create() : null;
        using var prepared = RunPreparation.Prepare(doc.Text, path, isDirty: false, engine.Kind, practiceEnv, _o.WorkingDirectory);
        if (!_o.Json) foreach (var n in prepared.Notices) Ui.Warn(n);

        await using var session = new DebugSession(engine) { PathMapper = prepared.MapBack };
        session.OutputReceived += OnOutput;
        session.ErrorReceived += e => { if (!_o.Json) PrintRuntimeError(e, doc.Text, path); };
        session.InputRequested += r => _events.Add(new InputEvent(r));
        session.Stopped += s => _events.Add(new StopEvent(s));
        session.Completed += c => _events.Add(new DoneEvent(c));
        session.WorkerCrashed += m => { if (!_o.Json) Ui.Error(m); };

        var options = new RunOptions
        {
            ScriptPath = prepared.ScriptPath,
            WorkingDirectory = prepared.WorkingDirectory,
            Debug = debug,
            StopOnEntry = stopOnEntry,
            Practice = practice,
            PracticeRoot = practiceEnv?.Root,
            Breakpoints = _breakpoints,
            Arguments = args,
            Verbose = _o.ShowVerbose,
            DebugStream = _o.ShowDebug,
            InformationStream = true,
            TimeLimit = _o.TimeLimitSeconds is > 0 ? TimeSpan.FromSeconds(_o.TimeLimitSeconds.Value) : null,
        };

        Console.CancelKeyPress += OnCancel;
        try
        {
            if (!_o.Json)
            {
                Ui.Info(Loc.Pick("Starte ", "Starting ") + engine.DisplayName + " …");
                Ui.Detail(Loc.Pick("Arbeitsordner: ", "Working directory: ") + prepared.WorkingDirectory);
                Ui.Detail(debug
                    ? Loc.Pick("Debugger: Strg+C hält an. Hilfe beim Anhalten mit  ?", "Debugger: Ctrl+C pauses. Type ? for help when stopped.")
                    : Loc.Pick("Strg+C stoppt das Skript.", "Ctrl+C stops the script."));
                Ui.Rule();
            }
            try { await session.StartAsync(options); }
            catch (Exception ex) when (ex is WorkerUnavailableException or FileNotFoundException or TimeoutException or WorkerRequestException)
            {
                if (_o.Json) Commands.WriteJson(new { status = "notStarted", error = ex.Message });
                else
                {
                    Ui.Error(Loc.Pick("PowerShell konnte nicht gestartet werden: ", "PowerShell could not be started: ") + ex.Message);
                    Ui.Detail(Loc.Pick("Mögliche Ursachen: Unternehmensrichtlinien (AppLocker/WDAC, eingeschränkter Sprachmodus) oder eine fehlende Datei im Programmordner.",
                                       "Possible causes: company policies (AppLocker/WDAC, constrained language mode) or a missing file in the program folder."));
                }
                return Commands.ExitRunFailed;
            }
            var done = await EventLoopAsync(session, debug);
            return Finish(session, done, doc.Text, path);
        }
        finally
        {
            Console.CancelKeyPress -= OnCancel;
        }

        void OnCancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true; // never kill the CLI itself
            int n = Interlocked.Increment(ref _ctrlC);
            if (debug && n == 1 && session.State == SessionState.Running)
            {
                Ui.Warn(Loc.Pick("\n[Strg+C] Halte an … (nochmal Strg+C = stoppen)", "\n[Ctrl+C] Pausing … (Ctrl+C again = stop)"));
                _ = session.PauseAsync();
            }
            else
            {
                Ui.Warn(Loc.Pick("\n[Strg+C] Stoppe das Skript …", "\n[Ctrl+C] Stopping the script …"));
                _ = session.StopAsync();
                _events.Add("cancel-input");
            }
        }
    }

    private void OnOutput(OutputChunk c)
    {
        if (_o.Json) return;
        var color = c.Stream switch
        {
            OutputStreams.HostError => ConsoleColor.Red,
            OutputStreams.Warning => ConsoleColor.Yellow,
            OutputStreams.Verbose or OutputStreams.Debug => ConsoleColor.Gray,
            OutputStreams.Information => ConsoleColor.Cyan,
            OutputStreams.Input => ConsoleColor.DarkGray,
            OutputStreams.Process => ConsoleColor.Gray,
            _ => (ConsoleColor?)null,
        };
        if (c.Stream == OutputStreams.Input) return; // the user typed it here already
        // Write-Host -ForegroundColor/-BackgroundColor: the script's own colours
        Ui.Write(c.Text, c.Foreground ?? color, c.Background);
    }

    private async Task<CompletedInfo> EventLoopAsync(DebugSession session, bool debug)
    {
        while (true)
        {
            var ev = _events.Take();
            switch (ev)
            {
                case DoneEvent d:
                    return d.Info;
                case InputEvent i:
                    await HandleInputAsync(session, i.Request);
                    break;
                case StopEvent s:
                    Interlocked.Exchange(ref _ctrlC, 0);
                    var quit = await DebugPromptAsync(session, s.Info);
                    if (quit) { var r = await session.StopAsync(); if (r != null) return r; }
                    break;
            }
        }
    }

    private async Task HandleInputAsync(DebugSession session, InputRequest r)
    {
        if (_o.Json || Console.IsInputRedirected && Console.In.Peek() < 0)
        {
            // no interactive console: answer with an empty line instead of hanging forever
            var line = Console.IsInputRedirected ? Console.ReadLine() : null;
            // Out-GridView -PassThru: the line holds the row numbers (counted from 1), like interactively
            if (line != null && r.IsGridSelect)
                line = GridSelection.ParseOneBased(line, r.Grid!.Rows.Count) is { } picked ? GridSelection.Format(picked) : null;
            if (line == null) await session.CancelInputAsync(); else await session.ProvideInputAsync(line);
            return;
        }
        string? text;
        if (r.IsGridSelect)
        {
            // Out-GridView -PassThru: numbered table, the chosen numbers go back as row indexes
            var g = r.Grid!;
            Ui.Line("Out-GridView: " + g.Title, ConsoleColor.White);
            Ui.Line("       " + string.Join(" | ", g.Columns), ConsoleColor.DarkGray);
            for (int k = 0; k < g.Rows.Count; k++)
                Ui.Line($"  [{k + 1,3}] " + string.Join(" | ", g.Rows[k].Select(c => c.Length > 60 ? c[..59] + "…" : c)), ConsoleColor.Gray);
            while (true)
            {
                text = Ui.Prompt(Loc.T("ext.grid.selectCli") + ": ");
                if (text == null) break;
                var rows = GridSelection.ParseOneBased(text, g.Rows.Count);
                if (rows != null) { text = GridSelection.Format(r.Mode == "Single" ? rows.Take(1) : rows); break; }
                Ui.Warn(Loc.T("ext.grid.selectCliInvalid", g.Rows.Count));
            }
        }
        else if (r.Kind == "choice" && r.Choices != null)
        {
            if (!string.IsNullOrEmpty(r.Caption)) Ui.Line(r.Caption, ConsoleColor.White);
            for (int k = 0; k < r.Choices.Count; k++)
                Ui.Line($"  [{k}] {r.Choices[k].Label.Replace("&", "")}" + (k == r.Default ? Loc.Pick(" (Standard)", " (default)") : "") +
                        (string.IsNullOrEmpty(r.Choices[k].Help) ? "" : " – " + r.Choices[k].Help), ConsoleColor.Gray);
            text = Ui.Prompt((r.Prompt.Length > 0 ? r.Prompt : Loc.Pick("Auswahl", "Choice")) + ": ");
        }
        else if (r.IsSecure) text = Ui.ReadSecret(r.Prompt.Length > 0 ? r.Prompt : Loc.Pick("Kennwort", "Password"));
        else
        {
            var label = r.Prompt.Length > 0 ? r.Prompt : "";
            // Read-Host and mandatory parameters both arrive as "prompt"; the worker host has already printed
            // the caption ("Supply values for the following parameters:") for parameters.
            if (r.Kind == "prompt" && r.Help is { Length: > 0 } h) label += $" ({h})";
            text = Ui.Prompt(label.Length > 0 ? label + ": " : "", ConsoleColor.White);
        }
        if (text == null) await session.CancelInputAsync();
        else await session.ProvideInputAsync(text);
    }

    // ------------------------------------------------------------------ debugger prompt

    private void ShowLocation(StoppedInfo s)
    {
        Ui.Line();
        var why = s.Reason == "breakpoint" ? Loc.Pick("Haltepunkt", "Breakpoint") : Loc.Pick("Angehalten", "Paused");
        Ui.Line($"■ {why}: {Path.GetFileName(s.File)} {Loc.Pick("Zeile", "line")} {s.Line}" +
                (s.CallStack.Count > 0 && s.CallStack[0].FunctionName is { Length: > 0 } fn && fn != "<ScriptBlock>" ? $"  ({Loc.Pick("in Funktion", "in function")} {fn})" : ""), ConsoleColor.Magenta);
        var lines = _lines;
        bool sameFile = s.CallStack.Count == 0 || true;
        if (sameFile && s.Line >= 1 && s.Line <= lines.Length)
        {
            for (int i = Math.Max(1, s.Line - 2); i <= Math.Min(lines.Length, s.Line + 2); i++)
            {
                bool cur = i == s.Line;
                bool bp = _breakpoints.Any(b => b.Kind == BreakpointKind.Line && b.Line == i);
                Ui.Line($"{(cur ? "→" : " ")}{(bp ? "●" : " ")}{i,4} | {lines[i - 1].TrimEnd('\r')}", cur ? ConsoleColor.Yellow : ConsoleColor.Gray);
            }
        }
        else if (s.Text.Length > 0) Ui.Line("→ " + s.Text, ConsoleColor.Yellow);
        if (s.CallStack.Count > 0 && s.CallStack[0].Arguments.Count > 0)
            Ui.Detail("  " + Loc.Pick("Argumente: ", "Arguments: ") + string.Join(", ", s.CallStack[0].Arguments.Select(a => $"{a.Name} = {a.Value}")));
    }

    private async Task<bool> DebugPromptAsync(DebugSession session, StoppedInfo s)
    {
        ShowLocation(s);
        foreach (var w in _watches) await PrintEvaluateAsync(session, w, watch: true);
        while (true)
        {
            var input = Ui.Prompt("(dbg) ", ConsoleColor.Magenta);
            if (input == null) return true;
            input = input.Trim();
            var (cmd, arg) = Split(input);
            try
            {
                switch (cmd.ToLowerInvariant())
                {
                    case "": case "s": case "step": case "into": case "f11":
                        await session.StepIntoAsync(); return false;
                    case "n": case "next": case "over": case "f10":
                        await session.StepOverAsync(); return false;
                    case "o": case "out": case "shift+f11":
                        await session.StepOutAsync(); return false;
                    case "c": case "continue": case "weiter": case "f5":
                        await session.ContinueAsync(); return false;
                    case "q": case "quit": case "stop": case "stopp":
                        return true;
                    case "v": case "vars": case "variablen":
                        await PrintVariablesAsync(session, string.IsNullOrEmpty(arg) ? "local" : arg.ToLowerInvariant() switch { "s" or "script" or "skript" => "script", "g" or "global" => "global", _ => "local" });
                        break;
                    case "x": case "expand":
                        await ExpandAsync(session, arg);
                        break;
                    case "p": case "print": case "eval":
                        await PrintEvaluateAsync(session, arg, watch: false);
                        break;
                    case "w": case "watch":
                        if (arg.Length == 0) { for (int i = 0; i < _watches.Count; i++) Ui.Detail($"  [{i + 1}] {_watches[i]}"); break; }
                        _watches.Add(arg);
                        await PrintEvaluateAsync(session, arg, watch: true);
                        break;
                    case "uw": case "unwatch":
                        if (int.TryParse(arg, out var wi) && wi >= 1 && wi <= _watches.Count) _watches.RemoveAt(wi - 1);
                        break;
                    case "bt": case "stack": case "where":
                        PrintStack(await session.GetCallStackAsync());
                        break;
                    case "b": case "break":
                        await AddBreakpointAsync(session, arg);
                        break;
                    case "bc": case "delete": case "clear":
                        if (int.TryParse(arg, out var del)) _breakpoints.RemoveAll(b => b.Kind == BreakpointKind.Line && b.Line == del);
                        else _breakpoints.Clear();
                        await session.SetBreakpointsAsync(_breakpoints);
                        Ui.Ok(Loc.Pick("Haltepunkte: ", "Breakpoints: ") + (_breakpoints.Count == 0 ? "–" : string.Join(", ", _breakpoints)));
                        break;
                    case "bl":
                        Ui.Info(_breakpoints.Count == 0 ? Loc.Pick("Keine Haltepunkte.", "No breakpoints.") : string.Join(Environment.NewLine, _breakpoints.Select(b => "  ● " + b)));
                        break;
                    case "l": case "list":
                        ShowLocation(s);
                        break;
                    case "?": case "h": case "help": case "hilfe":
                        PrintDebugHelp();
                        break;
                    default:
                        Ui.Warn(Loc.Pick($"Unbekannter Befehl „{cmd}“. Hilfe mit ?", $"Unknown command \"{cmd}\". Help: ?"));
                        break;
                }
            }
            catch (Exception ex) when (ex is WorkerRequestException or TimeoutException or WorkerUnavailableException)
            {
                Ui.Error(ex.Message);
                if (ex is WorkerUnavailableException) return true;
            }
        }
    }

    private static (string, string) Split(string input)
    {
        int sp = input.IndexOf(' ');
        return sp < 0 ? (input, "") : (input[..sp], input[(sp + 1)..].Trim());
    }

    private static void PrintDebugHelp()
    {
        Ui.Info(Loc.Pick("""
              Enter / s      Schritt hinein (Step Into, F11)
              n              Schritt darüber (Step Over, F10)
              o              Schritt heraus (Step Out, Shift+F11)
              c              Weiter bis zum nächsten Haltepunkt (F5)
              q              Skript stoppen
              v [local|script|global]   Variablen anzeigen (Name | Wert | Typ | Bereich)
              x <Nr|$name>   Objekt/Array aufklappen (Eigenschaften, Elemente)
              p <Ausdruck>   Ausdruck auswerten (nur sichere Ausdrücke, z. B. $a * 2, $datei.Length)
              w <Ausdruck>   Überwachungsausdruck hinzufügen (wird bei jedem Halt angezeigt); w = Liste; uw <Nr> entfernen
              bt             Aufrufliste mit Argumenten
              b <Zeile> [wenn <Bedingung>]   Haltepunkt setzen, z. B.  b 12 wenn $i -eq 5
              b <Befehl>     Haltepunkt auf einen Befehl, z. B.  b Remove-Item
              bc [Zeile]     Haltepunkt(e) löschen   ·   bl  Haltepunkte anzeigen
              l              aktuelle Stelle erneut zeigen
            """, """
              Enter / s      step into (F11)
              n              step over (F10)
              o              step out (Shift+F11)
              c              continue to the next breakpoint (F5)
              q              stop the script
              v [local|script|global]   show variables (Name | Value | Type | Scope)
              x <no|$name>   expand an object/array (properties, elements)
              p <expr>       evaluate an expression (safe expressions only, e.g. $a * 2)
              w <expr>       add a watch (shown at every stop); w = list; uw <no> removes
              bt             call stack with arguments
              b <line> [if <condition>]   set a breakpoint, e.g.  b 12 if $i -eq 5
              b <command>    command breakpoint, e.g.  b Remove-Item
              bc [line]      delete breakpoint(s)   ·   bl  list breakpoints
              l              show the current location again
            """));
    }

    private async Task AddBreakpointAsync(DebugSession session, string arg)
    {
        if (arg.Length == 0) { Ui.Warn(Loc.Pick("Zeile oder Befehl angeben, z. B.  b 12", "Give a line or command, e.g.  b 12")); return; }
        var m = System.Text.RegularExpressions.Regex.Match(arg, @"^(\d+)\s*(?:(?:wenn|if)\s+(.+))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (m.Success) _breakpoints.Add(BreakpointSpec.AtLine(int.Parse(m.Groups[1].Value), m.Groups[2].Success ? m.Groups[2].Value : null));
        else if (arg.StartsWith('$')) _breakpoints.Add(BreakpointSpec.OnVariable(arg.TrimStart('$')));
        else _breakpoints.Add(BreakpointSpec.OnCommand(arg));
        await session.SetBreakpointsAsync(_breakpoints);
        Ui.Ok(Loc.Pick("Haltepunkt gesetzt: ", "Breakpoint set: ") + _breakpoints[^1]);
    }

    private async Task PrintVariablesAsync(DebugSession session, string scope)
    {
        _lastVars = await session.GetVariablesAsync(scope);
        if (_lastVars.Count == 0) { Ui.Detail(Loc.Pick("  (keine Variablen in diesem Bereich)", "  (no variables in this scope)")); return; }
        PrintTable(_lastVars, numbered: true);
        Ui.Detail(Loc.Pick("  Aufklappen mit  x <Nr>  oder  x $name", "  Expand with  x <no>  or  x $name"));
    }

    private static void PrintTable(List<VariableInfo> vars, bool numbered)
    {
        int nw = Math.Min(28, Math.Max(4, vars.Max(v => v.Name.Length)));
        int tw = Math.Min(26, Math.Max(3, vars.Max(v => v.Type.Length)));
        Ui.Line($"  {(numbered ? "Nr  " : "")}{"Name".PadRight(nw)}  {Loc.Pick("Wert", "Value"),-40}  {Loc.Pick("Typ", "Type").PadRight(tw)}  {Loc.Pick("Bereich", "Scope")}", ConsoleColor.White);
        for (int i = 0; i < vars.Count; i++)
        {
            var v = vars[i];
            var value = (v.Error != null ? "<" + v.Error + ">" : v.Value).Replace("\r", " ").Replace("\n", " ");
            if (value.Length > 40) value = value[..39] + "…";
            Ui.Line($"  {(numbered ? $"{i + 1,-3} " : "")}{Fit(v.Name, nw)}  {value,-40}  {Fit(v.Type, tw)}  {v.Scope}{(v.Expandable ? "  ▸" : "")}",
                v.Error != null ? ConsoleColor.Red : ConsoleColor.Gray);
        }
    }

    private static string Fit(string s, int w) => s.Length > w ? s[..(w - 1)] + "…" : s.PadRight(w);

    private async Task ExpandAsync(DebugSession session, string arg)
    {
        VariableInfo? v = null;
        if (int.TryParse(arg, out var n) && n >= 1 && n <= _lastVars.Count) v = _lastVars[n - 1];
        else if (arg.Length > 0)
        {
            v = _lastVars.FirstOrDefault(x => x.Name.Equals(arg, StringComparison.OrdinalIgnoreCase) || x.Name.Equals("$" + arg.TrimStart('$'), StringComparison.OrdinalIgnoreCase));
            if (v == null) v = await session.EvaluateAsync(arg.StartsWith('$') ? arg : "$" + arg);
        }
        if (v == null || !v.Expandable) { Ui.Warn(Loc.Pick("Nicht aufklappbar. Erst  v  ausführen und dann  x <Nr>.", "Not expandable. Run  v  first, then  x <no>.")); return; }
        var children = await session.ExpandAsync(v.Handle, includeMethods: true);
        Ui.Info($"  {v.Name}  [{v.Type}]");
        _lastVars = children;
        PrintTable(children, numbered: true);
    }

    private static async Task PrintEvaluateAsync(DebugSession session, string expr, bool watch)
    {
        if (expr.Length == 0) return;
        var r = await session.EvaluateAsync(expr);
        var prefix = watch ? "  👁 " : "  ";
        if (r.Blocked) Ui.Warn(prefix + expr + "  → " + Loc.Pick("nicht ausgewertet: ", "not evaluated: ") + r.Reason);
        else if (r.Error != null) Ui.Error(prefix + expr + "  → " + r.Error);
        else Ui.Line(prefix + expr + "  = " + r.Value + "   [" + r.Type + "]" + (r.Expandable ? "  ▸" : ""), ConsoleColor.Cyan);
    }

    private static void PrintStack(List<StackFrameInfo> frames)
    {
        Ui.Line("  " + Loc.Pick("Aufrufliste (innerste zuerst):", "Call stack (innermost first):"), ConsoleColor.White);
        foreach (var f in frames)
        {
            Ui.Line($"  #{f.Index} {f.FunctionName}  {Path.GetFileName(f.File)}:{f.Line}", ConsoleColor.Cyan);
            foreach (var a in f.Arguments) Ui.Detail($"       {a.Name} = {a.Value}  [{a.Type}]");
        }
    }

    // ------------------------------------------------------------------ before / after

    private void PrintPreRunSummary(AnalysisResult analysis, string path, EngineInfo engine, bool debug)
    {
        Ui.Title((debug ? Loc.Pick("Debuggen: ", "Debug: ") : Loc.Pick("Ausführen: ", "Run: ")) + path);
        Ui.Detail("PowerShell: " + engine.DisplayName + " – " + engine.Path);
        var risky = analysis.Diagnostics.Where(d => d.Category == DiagnosticCategory.Security).ToList();
        var errs = analysis.Diagnostics.Where(d => d.Severity == Severity.Error).ToList();
        foreach (var d in errs.Take(8)) Ui.Error($"  ✗ {Loc.Pick("Zeile", "Line")} {d.Line}: {d.Title}");
        if (risky.Count > 0)
        {
            Ui.Warn(Loc.Pick("  Achtung – das Skript kann das System verändern:", "  Caution – the script can change the system:"));
            foreach (var d in risky) Ui.Warn($"    ⚠ {Loc.Pick("Zeile", "Line")} {d.Line}: {d.Title}");
            Ui.Warn(Loc.Pick("  Teste es zuerst im Übungsmodus. Eine Warnliste kann nie garantieren, dass ein Skript ungefährlich ist.",
                             "  Try it in practice mode first. A warning list can never guarantee that a script is harmless."));
        }
        else
            Ui.Detail(Loc.Pick("  Keine Systemänderungen erkannt (das ist keine Garantie).", "  No system changes detected (this is no guarantee)."));
    }

    private List<ScriptArgument> AskParameters(List<ScriptParameterInfo> declared)
    {
        Ui.Info(Loc.Pick("Das Skript hat Parameter. Leer lassen = Standardwert.", "The script has parameters. Leave empty = default."));
        var list = new List<ScriptArgument>();
        foreach (var p in declared)
        {
            var info = $"-{p.Name} [{p.TypeName}]" + (p.Mandatory ? Loc.Pick(" (Pflicht)", " (mandatory)") : "") +
                       (p.DefaultText != null ? Loc.Pick($" Standard: {p.DefaultText}", $" default: {p.DefaultText}") : "") +
                       (p.ValidValues.Count > 0 ? " {" + string.Join("|", p.ValidValues) + "}" : "");
            if (p.IsSwitch)
            {
                if (Ui.Confirm(info + Loc.Pick(" einschalten?", " switch on?"))) list.Add(new ScriptArgument { Name = p.Name, Kind = "switch", Value = "true" });
                continue;
            }
            var v = Ui.Prompt(info + ": ");
            if (!string.IsNullOrEmpty(v)) list.Add(new ScriptArgument { Name = p.Name, Value = v });
        }
        return list;
    }

    private void PrintRuntimeError(RuntimeErrorInfo e, string text, string path)
    {
        var ex = RuntimeErrorExplainer.Default.Explain(e, text, path);
        Ui.Line();
        Ui.Error((e.Terminating ? "✗ " : "✗ ") + (e.Line > 0 ? Loc.Pick($"Zeile {e.Line}: ", $"Line {e.Line}: ") : "") + e.Message);
        if (!string.IsNullOrWhiteSpace(e.LineText)) Ui.Detail("    " + e.LineText.Trim());
        Ui.Info("    " + ex.Title);
        if (!string.IsNullOrWhiteSpace(ex.Why)) Ui.Info("    " + Loc.Pick("Warum: ", "Why: ") + ex.Why);
        if (!string.IsNullOrWhiteSpace(ex.HowToFix)) Ui.Info("    " + Loc.Pick("Lösung: ", "Fix: ") + ex.HowToFix);
        if (!string.IsNullOrWhiteSpace(ex.Example)) Ui.Detail("    " + Loc.Pick("Beispiel: ", "Example: ") + ex.Example);
        foreach (var d in ex.RelatedDiagnostics) Ui.Detail("    " + Loc.Pick("Die statische Analyse meldet hier auch: ", "Static analysis also reports: ") + d.RuleId + " " + d.Title);
        Ui.Detail("    " + e.FullyQualifiedErrorId);
    }

    private int Finish(DebugSession session, CompletedInfo done, string text, string path)
    {
        if (_o.Json)
        {
            Commands.WriteJson(new
            {
                status = done.Status.ToString(),
                message = done.Message,
                exitCode = done.ExitCodeValue,
                durationMs = done.DurationMs,
                hadErrors = done.HadErrors,
                engine = session.Engine.DisplayName,
                output = session.Output.Select(o => new { o.Stream, o.Text }),
                errors = session.Errors.Select(e => new { error = e, explanation = RuntimeErrorExplainer.Default.Explain(e, text, path) is var x ? new { x.Title, x.Why, x.HowToFix, x.KbTopic, ruleId = x.Entry?.Id } : null }),
                truncated = session.OutputWasTruncated,
                timeLimitReached = session.TimeLimitReached,
            });
        }
        else
        {
            Ui.Line();
            Ui.Rule();
            var line = Labels.Status(done.Status) + $" · {done.DurationMs} ms" + (done.ExitCodeValue is int ec ? $" · Exitcode {ec}" : "") +
                       (session.Errors.Count > 0 ? Loc.Pick($" · {session.Errors.Count} Fehler", $" · {session.Errors.Count} error(s)") : "");
            if (done.Status == RunStatus.Success && session.Errors.Count == 0) Ui.Ok(line);
            else if (done.Status is RunStatus.Success or RunStatus.Stopped) Ui.Warn(line);
            else Ui.Error(line);
            if (!string.IsNullOrEmpty(done.Message) && done.Status != RunStatus.Success) Ui.Detail(done.Message);
            if (done.Status == RunStatus.Blocked)
                Ui.Info(Loc.Pick("Die Ausführungsrichtlinie (Execution Policy) blockiert Skripte. Prüfe mit  Get-ExecutionPolicy -List. Für heruntergeladene Dateien hilft oft  Unblock-File. Dieses Programm ändert keine Sicherheitseinstellungen. Selbst einrichten (ohne Administratorrechte): Ausfuehrung-einrichten.cmd neben dem Programm starten.",
                                 "The execution policy blocks scripts. Check with  Get-ExecutionPolicy -List. For downloaded files  Unblock-File  often helps. This program never changes security settings. To set it up yourself (no administrator rights): start Ausfuehrung-einrichten.cmd next to the program."));
            if (session.OutputWasTruncated) Ui.Warn(Loc.Pick("Die Ausgabe war sehr groß und wurde gekürzt.", "The output was very large and was truncated."));
        }
        return done.Status switch
        {
            RunStatus.Success => session.Errors.Count > 0 ? Commands.ExitFindings : Commands.ExitOk,
            _ => Commands.ExitRunFailed,
        };
    }

    // ------------------------------------------------------------------ pipeline observation

    /// <summary>Runs a pipeline for real and shows the objects per stage (pipeline visualizer, runtime).</summary>
    public async Task<int> ObservePipelineAsync(string code)
    {
        var engine = PickEngine(_o);
        if (engine == null) return Commands.ExitUsage;
        var analysis = Analyzer.Default.Analyze(code, null, _o.ToAnalysisOptions());
        if (analysis.ParseErrorCount > 0) { Ui.Error(Loc.Pick("Der Code enthält Syntaxfehler.", "The code has syntax errors.")); return Commands.ExitFindings; }
        var risky = analysis.Diagnostics.Where(d => d.Category == DiagnosticCategory.Security).ToList();
        if (!_o.Json) foreach (var d in risky) Ui.Warn("⚠ " + d.Title);
        bool practice = _o.Practice;
        if (!_o.Yes)
        {
            if (Console.IsInputRedirected) { Ui.Error(Loc.Pick("Ausführung braucht --yes oder --practice.", "Execution needs --yes or --practice.")); return Commands.ExitUsage; }
            if (!Ui.Confirm(Loc.Pick("Die Pipeline wird dafür WIRKLICH ausgeführt" + (practice ? " (Übungsmodus)" : "") + ". Fortfahren?",
                                     "The pipeline will REALLY run" + (practice ? " (practice mode)" : "") + ". Continue?"))) return Commands.ExitOk;
        }
        using var practiceEnv = practice ? PracticeEnvironment.Create() : null;
        await using var session = new DebugSession(engine);
        session.ErrorReceived += e => { if (!_o.Json) Ui.Error((e.Line > 0 ? Loc.Pick($"Zeile {e.Line}: ", $"Line {e.Line}: ") : "") + e.Message); };
        CompletedInfo done;
        try
        {
            done = await session.RunAsync(new RunOptions
            {
                Mode = RunMode.Observe, Code = code, Practice = practice, PracticeRoot = practiceEnv?.Root,
                WorkingDirectory = practiceEnv?.Root ?? _o.WorkingDirectory ?? Environment.CurrentDirectory,
                TimeLimit = TimeSpan.FromSeconds(_o.TimeLimitSeconds ?? 60),
            });
        }
        catch (Exception ex) when (ex is WorkerUnavailableException or FileNotFoundException or TimeoutException or WorkerRequestException)
        {
            Ui.Error(ex.Message);
            return Commands.ExitRunFailed;
        }
        var obs = session.LastObservation;
        if (_o.Json) { Commands.WriteJson(new { status = done.Status.ToString(), observation = obs, output = session.Output }); return Commands.ExitOk; }
        if (obs == null || obs.Stages.Count == 0) { Ui.Warn(Loc.Pick("Keine Beobachtung möglich.", "No observation available.")); return Commands.ExitRunFailed; }
        Ui.Title(Loc.Pick("Pipeline – echte Beobachtung", "Pipeline – real observation") + (practice ? Loc.Pick(" (Übungsmodus, simulierte Daten)", " (practice mode, simulated data)") : ""));
        foreach (var st in obs.Stages)
        {
            Ui.Line($"  {Loc.Pick("Stufe", "Stage")} {st.Index + 1}: {st.Text}", ConsoleColor.White);
            Ui.Info($"     {st.Count} {Loc.Pick("Objekt(e)", "object(s)")}" + (st.Types.Count > 0 ? "  · " + string.Join(", ", st.Types.Select(t => $"{t.Key} ×{t.Value}")) : ""));
            foreach (var row in st.Preview.Take(5))
                Ui.Detail("       " + (row.Properties is { Count: > 0 } p ? string.Join("  ", p.Take(5).Select(kv => $"{kv.Key}={kv.Value}")) : row.Display));
            if (st.Count > 5) Ui.Detail("       …");
        }
        Ui.Detail(Loc.Pick("Hinweis: Weniger Objekte in frühen Stufen sind normal, wenn z. B. Select-Object -First die Pipeline vorzeitig beendet.",
                           "Note: fewer objects in early stages are normal when e.g. Select-Object -First ends the pipeline early."));
        return done.Status == RunStatus.Success ? Commands.ExitOk : Commands.ExitRunFailed;
    }
}
