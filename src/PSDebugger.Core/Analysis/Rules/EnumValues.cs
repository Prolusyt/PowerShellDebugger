using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// PSD6002 (enum, enumDefault): a text that is not a name of a well-known enumeration,
/// e.g. [ConsoleColor]"Gelb" or param([ConsoleColor]$Farbe = "Gelb"). PowerShell stops with
/// "Cannot convert value … to type System.ConsoleColor".
/// </summary>
internal static class EnumValues
{
    private static readonly Dictionary<string, Type> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ConsoleColor"] = typeof(ConsoleColor), ["System.ConsoleColor"] = typeof(ConsoleColor),
        ["DayOfWeek"] = typeof(DayOfWeek), ["System.DayOfWeek"] = typeof(DayOfWeek),
    };

    /// <summary>German names learners write for colours and weekdays.</summary>
    private static readonly Dictionary<string, string> German = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Schwarz"] = "Black", ["Weiss"] = "White", ["Weiß"] = "White", ["Grau"] = "Gray", ["Hellgrau"] = "Gray", ["Dunkelgrau"] = "DarkGray",
        ["Rot"] = "Red", ["Dunkelrot"] = "DarkRed", ["Gruen"] = "Green", ["Grün"] = "Green", ["Dunkelgruen"] = "DarkGreen", ["Dunkelgrün"] = "DarkGreen",
        ["Blau"] = "Blue", ["Dunkelblau"] = "DarkBlue", ["Gelb"] = "Yellow", ["Dunkelgelb"] = "DarkYellow", ["Tuerkis"] = "Cyan", ["Türkis"] = "Cyan",
        ["Dunkeltuerkis"] = "DarkCyan", ["Dunkeltürkis"] = "DarkCyan", ["Lila"] = "Magenta", ["Violett"] = "Magenta", ["Pink"] = "Magenta", ["Dunkellila"] = "DarkMagenta",
        ["Grey"] = "Gray", ["DarkGrey"] = "DarkGray", ["Orange"] = "DarkYellow",
        ["Montag"] = "Monday", ["Dienstag"] = "Tuesday", ["Mittwoch"] = "Wednesday", ["Donnerstag"] = "Thursday", ["Freitag"] = "Friday",
        ["Samstag"] = "Saturday", ["Sonnabend"] = "Saturday", ["Sonntag"] = "Sunday",
    };

    /// <summary>Reports PSD6002 when <paramref name="value"/> is a word that the enumeration <paramref name="typeName"/> does not know.
    /// Returns true when the type is a known enumeration (checked, reported or not).</summary>
    public static bool Check(AnalysisContext ctx, string typeName, StringConstantExpressionAst value, string variant)
    {
        if (!Known.TryGetValue(typeName, out var type)) return false;
        var text = value.Value.Trim();
        // numbers ("14") and empty texts are left to PowerShell; only plain words are checked
        if (!Regex.IsMatch(text, @"^[\p{L}]+$")) return true;
        var names = Enum.GetNames(type);
        if (names.Any(n => n.Equals(text, StringComparison.OrdinalIgnoreCase))) return true;
        var suggestion = German.TryGetValue(text, out var en) && names.Contains(en) ? en
            : names.FirstOrDefault(n => n.StartsWith(text, StringComparison.OrdinalIgnoreCase) || n.Contains(text, StringComparison.OrdinalIgnoreCase)) ?? "";
        var quote = value.StringConstantType switch
        {
            StringConstantType.SingleQuoted => "'",
            StringConstantType.DoubleQuoted => "\"",
            _ => ""
        };
        var edits = suggestion.Length > 0 && quote.Length > 0 ? new[] { AnalysisContext.Replace(value.Extent, quote + suggestion + quote) } : null;
        ctx.Report("PSD6002", value.Extent, A(("type", type.Name), ("value", value.Value), ("valid", string.Join(", ", names)),
                ("suggestion", suggestion.Length > 0 ? suggestion : names[0]), ("variant", variant)),
            edits, suggestion: true);
        return true;
    }
}
