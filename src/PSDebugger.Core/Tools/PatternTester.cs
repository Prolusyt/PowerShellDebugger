using System.Management.Automation;
using System.Text.RegularExpressions;
using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Tools;

public sealed class PatternTestLine
{
    public string Input { get; init; } = "";
    public bool IsMatch { get; init; }
    /// <summary>Regex only: matched text, groups ($Matches[0], [1], named).</summary>
    public List<(string Name, string Value)> Groups { get; init; } = new();
}

public sealed class PatternTestResult
{
    public string Pattern { get; init; } = "";
    public string Operator { get; init; } = "";
    public bool Valid { get; init; } = true;
    public string? Error { get; init; }
    public List<PatternTestLine> Lines { get; } = new();
    /// <summary>Step-by-step meaning of the pattern for beginners.</summary>
    public List<string> Explanation { get; } = new();
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Tests wildcard (-like) and regex (-match) patterns against sample lines exactly like
/// PowerShell does (WildcardPattern / .NET Regex, case-insensitive unless -clike/-cmatch).
/// Evaluated in-process; no script code is executed.
/// </summary>
public static class PatternTester
{
    public static PatternTestResult TestWildcard(string pattern, IEnumerable<string> inputs, bool caseSensitive = false)
    {
        var res = new PatternTestResult { Pattern = pattern, Operator = caseSensitive ? "-clike" : "-like" };
        WildcardPattern wp;
        try { wp = WildcardPattern.Get(pattern, caseSensitive ? WildcardOptions.None : WildcardOptions.IgnoreCase); }
        catch (Exception ex) { return new PatternTestResult { Pattern = pattern, Operator = res.Operator, Valid = false, Error = ex.Message }; }
        foreach (var i in inputs)
        {
            bool m;
            try { m = wp.IsMatch(i); }
            catch (WildcardPatternException ex) { return new PatternTestResult { Pattern = pattern, Operator = res.Operator, Valid = false, Error = ex.Message }; }
            res.Lines.Add(new PatternTestLine { Input = i, IsMatch = m });
        }
        ExplainWildcard(pattern, res);
        return res;
    }

    private static void ExplainWildcard(string p, PatternTestResult res)
    {
        bool de = Loc.Language == AppLanguage.German;
        if (!p.Contains('*') && !p.Contains('?') && !p.Contains('['))
            res.Warnings.Add(de ? "Das Muster enthält keinen Platzhalter (* ? [ ]). -like vergleicht dann wie -eq auf den ganzen Text. Für „enthält“ schreibe \"*" + p + "*\"."
                                : "The pattern contains no wildcard (* ? [ ]). -like then compares the whole text like -eq. For \"contains\" write \"*" + p + "*\".");
        if (Regex.IsMatch(p, @"[\^\$\\]|\.\*|\(\?|\|"))
            res.Warnings.Add(de ? "Das sieht nach einem regulären Ausdruck aus. -like versteht nur * ? und [ ]. Für Regex verwende -match."
                                : "This looks like a regular expression. -like only understands * ? and [ ]. Use -match for regex.");
        for (int i = 0; i < p.Length; i++)
        {
            char c = p[i];
            switch (c)
            {
                case '*': res.Explanation.Add(de ? "*  = beliebig viele Zeichen (auch keins)" : "*  = any number of characters (also none)"); break;
                case '?': res.Explanation.Add(de ? "?  = genau ein beliebiges Zeichen" : "?  = exactly one character"); break;
                case '[':
                    int end = p.IndexOf(']', i + 1);
                    var set = end > i ? p[i..(end + 1)] : p[i..];
                    res.Explanation.Add(de ? $"{set}  = genau ein Zeichen aus dieser Auswahl" : $"{set}  = exactly one character from this set");
                    if (end > i) i = end; else i = p.Length;
                    break;
                case '`':
                    if (i + 1 < p.Length) { res.Explanation.Add(de ? $"`{p[i + 1]}  = das Zeichen „{p[i + 1]}“ selbst (maskiert)" : $"`{p[i + 1]}  = the literal character '{p[i + 1]}'"); i++; }
                    break;
                default:
                    int j = i;
                    while (j < p.Length && "*?[`".IndexOf(p[j]) < 0) j++;
                    res.Explanation.Add(de ? $"\"{p[i..j]}\"  = genau dieser Text" : $"\"{p[i..j]}\"  = exactly this text");
                    i = j - 1;
                    break;
            }
        }
    }

    public static PatternTestResult TestRegex(string pattern, IEnumerable<string> inputs, bool caseSensitive = false)
    {
        var op = caseSensitive ? "-cmatch" : "-match";
        Regex rx;
        try { rx = new Regex(pattern, caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1)); }
        catch (ArgumentException ex)
        {
            var bad = new PatternTestResult { Pattern = pattern, Operator = op, Valid = false, Error = ex.Message };
            if (pattern.StartsWith('*') || pattern.StartsWith('?'))
                bad.Warnings.Add(Loc.Pick("Ein Regex darf nicht mit * oder ? beginnen – das ist Wildcard-Schreibweise. Für -match bedeutet „.*“ beliebige Zeichen; oft reicht schon der Text selbst, z. B. 'log' statt '*log*'.",
                                          "A regex cannot start with * or ? – that is wildcard syntax. In -match \".*\" means any characters; often the text alone is enough, e.g. 'log' instead of '*log*'."));
            return bad;
        }
        var res = new PatternTestResult { Pattern = pattern, Operator = op };
        foreach (var i in inputs)
        {
            Match m;
            try { m = rx.Match(i); }
            catch (RegexMatchTimeoutException) { res.Lines.Add(new PatternTestLine { Input = i, IsMatch = false }); res.Warnings.Add("Timeout"); continue; }
            var groups = new List<(string, string)>();
            if (m.Success)
            {
                foreach (var name in rx.GetGroupNames())
                {
                    var g = m.Groups[name];
                    if (g.Success) groups.Add(("$Matches[" + (int.TryParse(name, out _) ? name : "'" + name + "'") + "]", g.Value));
                }
            }
            res.Lines.Add(new PatternTestLine { Input = i, IsMatch = m.Success, Groups = groups });
        }
        ExplainRegex(pattern, res);
        return res;
    }

    private static void ExplainRegex(string p, PatternTestResult res)
    {
        bool de = Loc.Language == AppLanguage.German;
        var tokens = new (string Rx, string De, string En)[]
        {
            (@"^\^", "^  = Textanfang", "^  = start of the text"),
            (@"^\$$", "$  = Textende", "$  = end of the text"),
            (@"^\\d", @"\d = eine Ziffer 0–9", @"\d = one digit 0–9"),
            (@"^\\w", @"\w = ein Buchstabe, eine Ziffer oder _", @"\w = a letter, digit or _"),
            (@"^\\s", @"\s = ein Leerzeichen/Tab/Zeilenumbruch", @"\s = whitespace"),
            (@"^\\b", @"\b = Wortgrenze", @"\b = word boundary"),
            (@"^\\.", @"\. = ein echter Punkt", @"\. = a literal dot"),
            (@"^\\.", "", ""),
            (@"^\.\*", ".* = beliebig viele beliebige Zeichen", ".* = any characters"),
            (@"^\.\+", ".+ = mindestens ein beliebiges Zeichen", ".+ = at least one character"),
            (@"^\.", ".  = genau ein beliebiges Zeichen (für einen echten Punkt: \\.)", ".  = any single character (literal dot: \\.)"),
            (@"^\[[^\]]*\]", "{0} = ein Zeichen aus dieser Auswahl", "{0} = one character from this set"),
            (@"^\{\d+(,\d*)?\}", "{0} = Wiederholung des vorherigen Elements", "{0} = repeats the previous element"),
            (@"^\+", "+  = vorheriges Element 1-mal oder öfter", "+  = previous element once or more"),
            (@"^\*", "*  = vorheriges Element 0-mal oder öfter", "*  = previous element zero or more times"),
            (@"^\?", "?  = vorheriges Element optional", "?  = previous element optional"),
            (@"^\(\?<\w+>", "{0} = benannte Gruppe (in $Matches unter diesem Namen)", "{0} = named group (in $Matches under this name)"),
            (@"^\(", "(  = Beginn einer Gruppe ($Matches[1], [2] …)", "(  = start of a group ($Matches[1], [2] …)"),
            (@"^\)", ")  = Ende der Gruppe", ")  = end of the group"),
            (@"^\|", "|  = oder", "|  = or"),
        };
        int i = 0, guard = 0;
        while (i < p.Length && guard++ < 500)
        {
            var rest = p[i..];
            bool done = false;
            foreach (var t in tokens)
            {
                if (t.De.Length == 0) continue;
                var m = Regex.Match(rest, t.Rx);
                if (!m.Success) continue;
                res.Explanation.Add(string.Format(de ? t.De : t.En, m.Value));
                i += m.Length; done = true; break;
            }
            if (done) continue;
            int j = i;
            while (j < p.Length && @"^$\.[]{}+*?()|".IndexOf(p[j]) < 0) j++;
            if (j == i) j = i + 1;
            var lit = p[i..j];
            if (lit.StartsWith('\\') && lit.Length == 1 && j < p.Length) { lit = p[i..(j + 1)]; j++; }
            res.Explanation.Add(de ? $"\"{lit}\" = genau dieser Text" : $"\"{lit}\" = exactly this text");
            i = j;
        }
        if (!p.StartsWith('^') && !p.EndsWith('$'))
            res.Warnings.Add(de ? "Ohne ^ und $ reicht es, wenn das Muster IRGENDWO im Text vorkommt." : "Without ^ and $ the pattern may match ANYWHERE in the text.");
    }
}
