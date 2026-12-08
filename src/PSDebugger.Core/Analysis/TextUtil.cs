namespace PSDebugger.Core.Analysis;

public static class TextUtil
{
    /// <summary>Optimal string alignment distance (Damerau-Levenshtein with adjacent transpositions), case-insensitive.</summary>
    public static int Distance(string a, string b)
    {
        a = a.ToLowerInvariant();
        b = b.ToLowerInvariant();
        int n = a.Length, m = b.Length;
        if (n == 0) return m;
        if (m == 0) return n;
        var d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) d[i, 0] = i;
        for (int j = 0; j <= m; j++) d[0, j] = j;
        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        }
        return d[n, m];
    }

    /// <summary>Allowed edit distance for a "probably a typo" suggestion.</summary>
    public static int MaxTypoDistance(string word) => word.Length <= 3 ? 1 : word.Length <= 6 ? 2 : 3;

    /// <summary>Best close match (typo candidate) or null.</summary>
    public static string? Closest(string word, IEnumerable<string> candidates, int? maxDistance = null)
    {
        int max = maxDistance ?? MaxTypoDistance(word);
        string? best = null;
        int bestD = int.MaxValue;
        foreach (var c in candidates)
        {
            if (string.IsNullOrEmpty(c) || c.Equals(word, StringComparison.OrdinalIgnoreCase)) continue;
            if (Math.Abs(c.Length - word.Length) > max) continue;
            int d = Distance(word, c);
            if (d < bestD || (d == bestD && best != null && string.CompareOrdinal(c, best) < 0))
            {
                bestD = d;
                best = c;
            }
        }
        return bestD <= max ? best : null;
    }

    public static bool IsVerbNoun(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z]+-[A-Za-z0-9]+$");

    public static string Shorten(string s, int max = 120)
    {
        s = s.Replace("\r", "").Replace("\n", " ⏎ ");
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}
