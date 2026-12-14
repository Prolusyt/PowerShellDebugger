using System.Management.Automation.Language;
using System.Text;
using System.Text.RegularExpressions;
using PSDebugger.Core.Parsing;

namespace PSDebugger.Core.Analysis;

/// <summary>
/// What the script is meant to do, read from the script itself: the task text in the comment header,
/// the comment lines above a statement, the names of the variables it assigns and the texts it prints.
/// Rules use this to find code that runs without an error but does something else than the task asks
/// (Get-Service where processes are counted, .Used where free space is wanted, ...).
/// It never guesses: a rule only reports when the context clearly names one thing and not the other.
/// </summary>
public sealed class TaskContext
{
    private readonly ParsedScript _s;
    private readonly Dictionary<int, string> _commentByLine = new();
    private readonly HashSet<int> _codeLines = new();

    /// <summary>All comment text of the script (the task description, tips, notes).</summary>
    public string Comments { get; }
    /// <summary>The comment block(s) before the first statement: usually the task description.</summary>
    public string Header { get; }
    /// <summary>Comments and all string texts: everything a human wrote in words.</summary>
    public string AllText { get; }

    public TaskContext(ParsedScript s)
    {
        _s = s;
        var all = new StringBuilder();
        int firstCodeLine = int.MaxValue;
        foreach (var t in s.Tokens)
        {
            if (t.Kind == TokenKind.Comment)
            {
                var text = t.Text.StartsWith("<#", StringComparison.Ordinal) ? t.Text.Trim('<', '>', '#') : t.Text.TrimStart('#');
                var lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    int ln = t.Extent.StartLineNumber + i;
                    _commentByLine[ln] = _commentByLine.TryGetValue(ln, out var prev) ? prev + " " + lines[i] : lines[i];
                }
                all.Append(text).Append('\n');
            }
            else if (t.Kind is not (TokenKind.NewLine or TokenKind.EndOfInput or TokenKind.LineContinuation))
            {
                for (int l = t.Extent.StartLineNumber; l <= t.Extent.EndLineNumber; l++) _codeLines.Add(l);
                firstCodeLine = Math.Min(firstCodeLine, t.Extent.StartLineNumber);
            }
        }
        Comments = all.ToString();
        Header = string.Join("\n", _commentByLine.Where(kv => kv.Key < firstCodeLine).OrderBy(kv => kv.Key).Select(kv => kv.Value));
        var strings = s.Ast.FindAll(a => a is StringConstantExpressionAst { StringConstantType: not StringConstantType.BareWord } or ExpandableStringExpressionAst, true)
            .Select(a => a is StringConstantExpressionAst sc ? sc.Value : ((ExpandableStringExpressionAst)a).Value);
        AllText = Comments + "\n" + string.Join("\n", strings);
    }

    /// <summary>Comment text on the line itself (trailing comment) and the comment lines directly above it.</summary>
    public string CommentsAbove(int line, int maxLines = 4)
    {
        var parts = new List<string>();
        if (_commentByLine.TryGetValue(line, out var same)) parts.Add(same);
        int taken = 0;
        for (int l = line - 1; l >= 1 && taken < maxLines; l--)
        {
            bool code = _codeLines.Contains(l);
            if (_commentByLine.TryGetValue(l, out var c) && !code) { parts.Add(c); taken++; continue; }
            if (!code && string.IsNullOrWhiteSpace(_s.GetLine(l)) && taken == 0) continue;   // one empty line between comment and code
            break;
        }
        return string.Join("\n", parts);
    }

    /// <summary>
    /// Words around a node: comments above its statement, the variable it is assigned to, texts in the
    /// statement and texts elsewhere that print that variable ("Es laufen $anzahl Prozesse").
    /// </summary>
    public string Around(Ast node)
    {
        // outside of any statement (a parameter default value): only the node itself and the comments above it
        Ast st = (Ast?)OuterStatement(node) ?? node;
        var sb = new StringBuilder();
        sb.Append(CommentsAbove(st.Extent.StartLineNumber)).Append('\n');
        foreach (var str in st.FindAll(a => a is StringConstantExpressionAst { StringConstantType: not StringConstantType.BareWord } or ExpandableStringExpressionAst, true))
            sb.Append(str is StringConstantExpressionAst sc ? sc.Value : ((ExpandableStringExpressionAst)str).Value).Append('\n');
        var assigned = AssignedVariable(st);
        if (assigned != null)
        {
            sb.Append(SplitName(assigned)).Append('\n');
            foreach (var x in _s.Ast.FindAll(a => a is ExpandableStringExpressionAst, true).Cast<ExpandableStringExpressionAst>())
                if (x.NestedExpressions.Any(n => n.Find(v => v is VariableExpressionAst ve && ve.VariablePath.UserPath.Equals(assigned, StringComparison.OrdinalIgnoreCase), true) != null))
                    sb.Append(x.Value).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>The variable the statement containing <paramref name="node"/> is assigned to (null if none).</summary>
    public static string? AssignedVariable(Ast node)
    {
        var st = OuterStatement(node);
        return st is AssignmentStatementAst asg ? TypeInference.AssignedName(asg.Left) : null;
    }

    /// <summary>
    /// The statement directly in a statement list (the whole assignment, not its right-hand pipeline).
    /// Null when the node is not inside a statement, e.g. in the default value of a script parameter
    /// (param([string]$Ordner = (Get-Location).Path)).
    /// </summary>
    public static StatementAst? OuterStatement(Ast node)
    {
        Ast a = node;
        StatementAst? last = node as StatementAst;
        while (a.Parent != null)
        {
            if (a is StatementAst sa) last = sa;
            if (a.Parent is StatementBlockAst or NamedBlockAst) break;
            // a parameter default value is not part of the statements of the script block
            if (a.Parent is ParameterAst) return last;
            a = a.Parent;
        }
        return last;
    }

    /// <summary>"$anzahlProzesse" → "anzahl Prozesse" so that word patterns match variable names.</summary>
    public static string SplitName(string name) => Regex.Replace(name, "(?<=[a-zäöü])(?=[A-ZÄÖÜ])", " ");

    public static bool Has(string text, Regex word) => word.IsMatch(text);

    // ---------------------------------------------------------------- word lists (German and English)

    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    // not the bare word "task": "Task 3: …" is an exercise, not a process; "Task-Manager" shows processes
    public static readonly Regex Process = new(@"prozess(?!or)|process(?!or)|task-?\s?manager|laufende\s+programme", O);
    public static readonly Regex Service = new(@"dienst(?!ag)|\bservices?\b", O);
    public static readonly Regex Free = new(@"\bfrei|\bfree\b|verfügbar|verfuegbar|\bavailable|übrig|uebrig|\brestlich", O);
    public static readonly Regex Used = new(@"belegt|benutzt|verbraucht|\bused\b|belegung|in use|genutzt", O);
    public static readonly Regex Files = new(@"datei|\bfiles?\b|\bbild(er)?\b|\bfotos?\b|\bphotos?\b|dokumente", O);
    public static readonly Regex Folders = new(@"ordner|verzeichnis|\bfolders?\b|director(y|ies)", O);
    public static readonly Regex Subfolders = new(@"unterordner|unterverzeichnis|rekursiv|recursiv|recursive|sub-?folder|sub-?director|alle\s+ebenen|einschlie(ß|ss)lich\s+(aller\s+)?(unter)?ordner", O);
    public static readonly Regex Modified = new(@"geändert|geaendert|änderung|aenderung|bearbeitet|modifi|zuletzt\s+geschrieben|last\s*write|changed|letzte[nr]?\s+änderung", O);
    public static readonly Regex Created = new(@"erstellt|angelegt|erzeugt|erstellung|\bcreat|entstanden", O);
    public static readonly Regex Largest = new(@"grö(ß|ss)te|groe?sste|\blargest|\bbiggest|\bmeiste|höchste|hoechste|\btop\s*\d|\bneueste|\bnewest|längste|laengste|\bmost\b|teuerste", O);
    public static readonly Regex Smallest = new(@"kleinste|\bsmallest|wenigste|älteste|aelteste|\boldest|niedrigste|\blowest|kürzeste|kuerzeste|\bfewest", O);
    public static readonly Regex Recent = new(@"letzte[nr]?\s+(\d+\s+|zwei\s+|drei\s+)?(stunde|minute|tag|woche)|innerhalb|\bneue[nr]?\s+(dateien|files|eintr)|jünger|juenger|\bnewer|\brecent|\bwithin|in\s+the\s+last|last\s+(hour|day|minute)|vor\s+(weniger\s+als|max)", O);
    public static readonly Regex Older = new(@"älter|aelter|\bolder|vor\s+mehr\s+als|länger\s+als|laenger\s+als", O);
    /// <summary>"in den letzten 30 Tagen nicht geändert", "not modified within": the files are OLDER than the window.</summary>
    public static readonly Regex NotModified = new(
        @"\b(nicht|nie|kein\w*)\s+(mehr\s+)?(\w+\s+){0,2}?(geändert|geaendert|verändert|veraendert|bearbeitet|modifiziert|benutzt|verwendet|geöffnet|geoeffnet|angefasst|aktualisiert|zugegriffen)"
        + @"|\b(not|never)\s+(been\s+)?(changed|modified|touched|used|accessed|updated|edited|opened)|\bunchanged|\bunmodified|unverändert|unveraendert", O);
    /// <summary>"(ohne Unterordner)", "without subfolders", "nicht rekursiv": subfolders are explicitly NOT wanted.</summary>
    private static readonly Regex NegatedSubfolders = new(
        @"\b(ohne|kein\w*|nicht|nur\s+im|no|not|without|excluding|exclude|except|au(ß|ss)er)\b[\s\w-]{0,20}?(unterordner|unterverzeichnis|rekursiv|recursiv|recursive|sub-?folder|sub-?director)\w*", O);

    /// <summary>The text asks to include subfolders (and does not say "without subfolders").</summary>
    public static bool AsksForSubfolders(string text) => Subfolders.IsMatch(NegatedSubfolders.Replace(text, " "));
    public static readonly Regex Current = new(@"aktuell|tatsächlich|tatsaechlich|gemessen|momentan|derzeit|\bcurrent|\bmeasured|liegt\s+bei|beträgt|betraegt", O);
}
