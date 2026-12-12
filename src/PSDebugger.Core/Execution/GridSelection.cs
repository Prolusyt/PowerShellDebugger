namespace PSDebugger.Core.Execution;

/// <summary>
/// The answer to an Out-GridView -PassThru selection: zero-based row indexes, sent to the worker as "0,2,5".
/// The command-line version reads the numbers the user typed ("1,3" or "2-4", counted from 1).
/// </summary>
public static class GridSelection
{
    public static string Format(IEnumerable<int> indexes) => string.Join(",", indexes.Distinct().OrderBy(i => i));

    /// <summary>
    /// "1,3", "2-4", "1 3" (counted from 1) → zero-based indexes; empty text → none.
    /// Null when the text is not a valid list or a number is outside 1..<paramref name="count"/>.
    /// </summary>
    public static List<int>? ParseOneBased(string? text, int count)
    {
        var result = new List<int>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var part in text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var range = part.Split('-');
            if (range.Length == 1 && int.TryParse(range[0], out var n))
            {
                if (n < 1 || n > count) return null;
                result.Add(n - 1);
            }
            else if (range.Length == 2 && int.TryParse(range[0], out var a) && int.TryParse(range[1], out var b) && a <= b)
            {
                if (a < 1 || b > count) return null;
                for (int i = a; i <= b; i++) result.Add(i - 1);
            }
            else return null;
        }
        return result.Distinct().OrderBy(i => i).ToList();
    }
}
