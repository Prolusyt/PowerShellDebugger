using System.Text;

namespace PSDebugger.Core.Tools;

public enum DiffKind { Equal, Removed, Added }

public sealed record DiffLine(DiffKind Kind, string Text, int? LeftLine, int? RightLine)
{
    public override string ToString() => (Kind switch { DiffKind.Removed => "- ", DiffKind.Added => "+ ", _ => "  " }) + Text;
}

public sealed class DiffOptions
{
    public bool IgnoreCase { get; set; }
    /// <summary>Ignore leading/trailing whitespace and collapse inner runs.</summary>
    public bool IgnoreWhitespace { get; set; }
    public bool IgnoreEmptyLines { get; set; }
}

public sealed class DiffResult
{
    public List<DiffLine> Lines { get; } = new();
    public int Added => Lines.Count(l => l.Kind == DiffKind.Added);
    public int Removed => Lines.Count(l => l.Kind == DiffKind.Removed);
    public bool Identical => Added == 0 && Removed == 0;

    /// <summary>Unified-diff style text with <paramref name="context"/> lines around changes.</summary>
    public string ToUnified(int context = 3, string leftName = "links", string rightName = "rechts")
    {
        var sb = new StringBuilder();
        sb.AppendLine("--- " + leftName);
        sb.AppendLine("+++ " + rightName);
        var keep = new bool[Lines.Count];
        for (int i = 0; i < Lines.Count; i++)
            if (Lines[i].Kind != DiffKind.Equal)
                for (int j = Math.Max(0, i - context); j <= Math.Min(Lines.Count - 1, i + context); j++) keep[j] = true;
        bool gap = false;
        for (int i = 0; i < Lines.Count; i++)
        {
            if (!keep[i]) { gap = true; continue; }
            if (gap) { sb.AppendLine($"@@ {(Lines[i].LeftLine ?? 0)},{(Lines[i].RightLine ?? 0)} @@"); gap = false; }
            sb.AppendLine(Lines[i].ToString());
        }
        return sb.ToString();
    }
}

/// <summary>Line-based diff (LCS) for "compare scripts" and "expected vs. actual output".</summary>
public static class TextDiff
{
    public static string[] SplitLines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n').Split('\n');

    public static DiffResult Compare(string left, string right, DiffOptions? options = null)
    {
        options ??= new DiffOptions();
        var a = SplitLines(left);
        var b = SplitLines(right);
        if (left.Length == 0) a = Array.Empty<string>();
        if (right.Length == 0) b = Array.Empty<string>();
        var ia = Enumerable.Range(0, a.Length).Where(i => !options.IgnoreEmptyLines || a[i].Trim().Length > 0).ToArray();
        var ib = Enumerable.Range(0, b.Length).Where(i => !options.IgnoreEmptyLines || b[i].Trim().Length > 0).ToArray();
        string Key(string s)
        {
            if (options.IgnoreWhitespace) s = string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return options.IgnoreCase ? s.ToLowerInvariant() : s;
        }
        var ka = ia.Select(i => Key(a[i])).ToArray();
        var kb = ib.Select(i => Key(b[i])).ToArray();

        // trim common prefix/suffix (keeps the LCS table small for big files)
        int pre = 0;
        while (pre < ka.Length && pre < kb.Length && ka[pre] == kb[pre]) pre++;
        int suf = 0;
        while (suf < ka.Length - pre && suf < kb.Length - pre && ka[ka.Length - 1 - suf] == kb[kb.Length - 1 - suf]) suf++;

        var result = new DiffResult();
        for (int i = 0; i < pre; i++) result.Lines.Add(new DiffLine(DiffKind.Equal, b[ib[i]], ia[i] + 1, ib[i] + 1));

        int n = ka.Length - pre - suf, m = kb.Length - pre - suf;
        if ((long)n * m > 25_000_000)
        {
            // too large for LCS: report as replaced block
            for (int i = 0; i < n; i++) result.Lines.Add(new DiffLine(DiffKind.Removed, a[ia[pre + i]], ia[pre + i] + 1, null));
            for (int j = 0; j < m; j++) result.Lines.Add(new DiffLine(DiffKind.Added, b[ib[pre + j]], null, ib[pre + j] + 1));
        }
        else
        {
            var lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = ka[pre + i] == kb[pre + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && ka[pre + x] == kb[pre + y])
                {
                    result.Lines.Add(new DiffLine(DiffKind.Equal, b[ib[pre + y]], ia[pre + x] + 1, ib[pre + y] + 1)); x++; y++;
                }
                else if (y < m && (x == n || lcs[x, y + 1] >= lcs[x + 1, y]))
                {
                    result.Lines.Add(new DiffLine(DiffKind.Added, b[ib[pre + y]], null, ib[pre + y] + 1)); y++;
                }
                else
                {
                    result.Lines.Add(new DiffLine(DiffKind.Removed, a[ia[pre + x]], ia[pre + x] + 1, null)); x++;
                }
            }
        }
        for (int i = 0; i < suf; i++)
        {
            int xa = ka.Length - suf + i, xb = kb.Length - suf + i;
            result.Lines.Add(new DiffLine(DiffKind.Equal, b[ib[xb]], ia[xa] + 1, ib[xb] + 1));
        }
        return result;
    }
}

/// <summary>Compares the output a learner expected with the actual output of a run.</summary>
public static class OutputComparer
{
    public sealed class Result
    {
        public DiffResult Diff { get; init; } = new();
        public bool Matches => Diff.Identical;
        public List<string> Hints { get; } = new();
    }

    public static Result Compare(string expected, string actual, DiffOptions? options = null)
    {
        options ??= new DiffOptions { IgnoreWhitespace = true, IgnoreEmptyLines = true };
        var r = new Result { Diff = TextDiff.Compare(expected, actual, options) };
        if (r.Matches) return r;
        var de = Localization.Loc.Language == Localization.AppLanguage.German;
        var exp = TextDiff.SplitLines(expected).Where(l => l.Trim().Length > 0).ToList();
        var act = TextDiff.SplitLines(actual).Where(l => l.Trim().Length > 0).ToList();
        if (act.Count == 0)
            r.Hints.Add(de ? "Das Skript hat gar nichts ausgegeben. Wurde die Ausgabe vielleicht in eine Variable gespeichert, an Out-Null weitergeleitet oder ein Zweig der if-Abfrage nie erreicht?"
                           : "The script printed nothing. Was the output stored in a variable, piped to Out-Null, or was an if branch never reached?");
        else if (exp.Count == act.Count && !options.IgnoreCase &&
                 exp.Zip(act).All(p => string.Equals(p.First.Trim(), p.Second.Trim(), StringComparison.OrdinalIgnoreCase)))
            r.Hints.Add(de ? "Nur die Groß-/Kleinschreibung unterscheidet sich." : "Only upper/lower case differs.");
        else if (exp.OrderBy(x => x.Trim()).SequenceEqual(act.OrderBy(x => x.Trim()), StringComparer.Ordinal))
            r.Hints.Add(de ? "Es sind dieselben Zeilen, aber in anderer Reihenfolge. Prüfe Sort-Object oder die Reihenfolge der Befehle."
                           : "Same lines in a different order. Check Sort-Object or the order of the commands.");
        else if (act.Count > exp.Count && exp.All(e => act.Any(x => x.Trim() == e.Trim())))
            r.Hints.Add(de ? "Die erwarteten Zeilen sind da, aber es gibt zusätzliche Ausgaben. Vielleicht gibt ein Befehl unbeabsichtigt etwas zurück (z. B. New-Item – mit | Out-Null unterdrücken)."
                           : "The expected lines are present plus extra output. A command may return something unintentionally (e.g. New-Item – suppress with | Out-Null).");
        else if (act.Count < exp.Count)
            r.Hints.Add(de ? "Es fehlen Zeilen. Läuft eine Schleife zu kurz (z. B. -lt statt -le) oder wird ein Fall nicht erreicht?"
                           : "Lines are missing. Does a loop end too early (-lt vs. -le) or is a case never reached?");
        if (act.Any(l => l.Contains("Microsoft.PowerShell.Commands.Internal.Format", StringComparison.Ordinal)))
            r.Hints.Add(de ? "Die Ausgabe enthält Format-Objekte: Format-Table/Format-List wurde mitten in der Pipeline verwendet."
                           : "The output contains format objects: Format-Table/Format-List was used in the middle of a pipeline.");
        return r;
    }
}
