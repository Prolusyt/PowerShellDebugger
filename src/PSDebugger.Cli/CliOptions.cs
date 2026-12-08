using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Explain;
using PSDebugger.Core.Localization;

namespace PSDebugger.Cli;

internal sealed class CliOptions
{
    public bool Json { get; set; }
    public ExplainLevel Level { get; set; } = ExplainLevel.Beginner;
    public TargetVersions Target { get; set; } = TargetVersions.Both;
    public bool SchoolMode { get; set; } = true;
    public EngineKind? Engine { get; set; }
    public bool Practice { get; set; }
    public List<int> Breakpoints { get; } = new();
    public List<string> ScriptArguments { get; } = new();
    public string? Out { get; set; }
    public bool Overwrite { get; set; }
    public bool Brief { get; set; }
    public int? TimeLimitSeconds { get; set; }
    public string? WorkingDirectory { get; set; }
    /// <summary>--yes: skip the confirmation before a real run (for automation; still never automatic).</summary>
    public bool Yes { get; set; }
    public bool ShowVerbose { get; set; }
    public bool ShowDebug { get; set; }
    public bool IncludeHints { get; set; } = true;
    public List<string> Rules { get; } = new();
    public List<string> Positional { get; } = new();

    public AnalysisOptions ToAnalysisOptions() => new() { SchoolMode = SchoolMode, Targets = Target };

    /// <summary>Parses options; returns an error message or null.</summary>
    public static string? Parse(string[] args, CliOptions o)
    {
        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string Next()
            {
                if (i + 1 >= args.Length) throw new ArgumentException(Loc.Pick($"Nach {a} fehlt ein Wert.", $"{a} needs a value."));
                return args[++i];
            }
            try
            {
                switch (a.ToLowerInvariant())
                {
                    case "--json": o.Json = true; break;
                    case "--no-color": case "--nocolor": Ui.Color = false; break;
                    case "--lang": case "--language":
                        Loc.Language = Next().StartsWith("en", StringComparison.OrdinalIgnoreCase) ? AppLanguage.English : AppLanguage.German; break;
                    case "--en": Loc.Language = AppLanguage.English; break;
                    case "--de": Loc.Language = AppLanguage.German; break;
                    case "--level":
                        var lv = Next().ToLowerInvariant();
                        o.Level = lv.StartsWith("t") ? ExplainLevel.Technical : lv.StartsWith("i") || lv.StartsWith("f") || lv.StartsWith("m") ? ExplainLevel.Intermediate : ExplainLevel.Beginner;
                        break;
                    case "--target":
                        var t = Next();
                        o.Target = t.StartsWith("5") ? TargetVersions.PS51 : t.StartsWith("7") ? TargetVersions.PS7 : TargetVersions.Both; break;
                    case "--no-school": o.SchoolMode = false; break;
                    case "--engine": case "--ps":
                        var e = Next().ToLowerInvariant();
                        o.Engine = e is "7" or "pwsh" or "core" ? EngineKind.PowerShell7 : EngineKind.WindowsPowerShell; break;
                    case "--practice": case "--uebung": case "--übung": o.Practice = true; break;
                    case "--break": case "-b":
                        foreach (var p in Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            o.Breakpoints.Add(int.Parse(p));
                        break;
                    case "--arg": o.ScriptArguments.Add(Next()); break;
                    case "--out": case "-o": o.Out = Next(); break;
                    case "--overwrite": o.Overwrite = true; break;
                    case "--brief": case "--kurz": o.Brief = true; break;
                    case "--timeout": case "--time-limit": o.TimeLimitSeconds = int.Parse(Next()); break;
                    case "--cwd": case "--workdir": o.WorkingDirectory = Next(); break;
                    case "--yes": case "-y": o.Yes = true; break;
                    case "--verbose": o.ShowVerbose = true; break;
                    case "--debug-stream": o.ShowDebug = true; break;
                    case "--no-hints": o.IncludeHints = false; break;
                    case "--rules": o.Rules.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                    case "--":
                        // everything after "--" is passed to the script
                        for (i++; i < args.Length; i++) o.ScriptArguments.Add(args[i]);
                        break;
                    default:
                        o.Positional.Add(a);
                        break;
                }
            }
            catch (FormatException) { return Loc.Pick($"Ungültiger Wert für {a}.", $"Invalid value for {a}."); }
            catch (ArgumentException ex) { return ex.Message; }
        }
        return null;
    }

    /// <summary>
    /// Script arguments as given after "--" or with --arg: "-Name", "Wert", "-Schalter" → named,
    /// switch and positional arguments.
    /// </summary>
    public List<ScriptArgument> BuildScriptArguments(IReadOnlyList<ScriptParameterInfo> declared)
    {
        var list = new List<ScriptArgument>();
        var args = ScriptArguments;
        for (int i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (a.StartsWith('-') && a.Length > 1 && !double.TryParse(a, out _))
            {
                var name = a.TrimStart('-');
                string? inline = null;
                int colon = name.IndexOf(':');
                if (colon > 0) { inline = name[(colon + 1)..]; name = name[..colon]; }
                var decl = declared.FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                bool isSwitch = decl?.IsSwitch ?? (inline == null && (i + 1 >= args.Count || args[i + 1].StartsWith('-')));
                if (isSwitch) list.Add(new ScriptArgument { Name = name, Kind = "switch", Value = inline is null or "$true" or "true" ? "true" : "false" });
                else list.Add(new ScriptArgument { Name = name, Value = inline ?? (i + 1 < args.Count ? args[++i] : "") });
            }
            else list.Add(new ScriptArgument { Name = "", Value = a });
        }
        return list;
    }
}
