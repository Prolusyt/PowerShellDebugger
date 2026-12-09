using System.Text.RegularExpressions;

namespace PSDebugger.Core.Knowledge;

public enum MdLineKind { Text, Heading1, Heading2, Heading3, Code, Note, Quote, Blank }

public sealed record MdLine(MdLineKind Kind, string Text);

/// <summary>
/// Turns documentation Markdown into plain console lines (CLI): headings, code blocks, notes and
/// text with links, emphasis and HTML comments removed. Nothing is interpreted or executed.
/// </summary>
public static class MarkdownText
{
    private static readonly Regex Image = new(@"!\[(?<t>[^\]]*)\]\([^)]*\)", RegexOptions.Compiled);
    private static readonly Regex Link = new(@"\[(?<t>[^\]]+)\]\((?<u>[^)\s]*)(?:\s+""[^""]*"")?\)", RegexOptions.Compiled);
    private static readonly Regex RefLink = new(@"\[(?<t>[^\]]+)\]\[[^\]]*\]", RegexOptions.Compiled);
    private static readonly Regex Bold = new(@"\*\*(?<t>[^*]+)\*\*", RegexOptions.Compiled);
    private static readonly Regex Code = new(@"`(?<t>[^`]+)`", RegexOptions.Compiled);
    private static readonly Regex Comment = new(@"<!--[\s\S]*?-->", RegexOptions.Compiled);
    private static readonly Regex Tag = new(@"</?(?:br|kbd|sup|sub|b|i|em|strong|code|a)(?:\s[^>]*)?/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex Alert = new(@"^\s*>\s*\[!(?<k>NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex LinkDefinition = new(@"^\s*\[[^\]]+\]:\s*\S+", RegexOptions.Compiled);

    public static List<MdLine> ToLines(string markdown, Func<string, string>? alertTitle = null)
    {
        alertTitle ??= k => k;
        var result = new List<MdLine>();
        markdown = Comment.Replace(MicrosoftDocs.StripFrontMatter(markdown ?? ""), "");
        bool inCode = false;
        string fence = "";
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var trimmed = line.TrimStart();
            if (inCode)
            {
                if (trimmed.StartsWith(fence, StringComparison.Ordinal) && trimmed.Trim('`', '~').Length == 0) { inCode = false; continue; }
                result.Add(new MdLine(MdLineKind.Code, line));
                continue;
            }
            if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
            {
                inCode = true;
                fence = trimmed[..3];
                continue;
            }
            if (trimmed.StartsWith(":::", StringComparison.Ordinal) || LinkDefinition.IsMatch(line)) continue;
            if (trimmed.Length == 0)
            {
                if (result.Count > 0 && result[^1].Kind != MdLineKind.Blank) result.Add(new MdLine(MdLineKind.Blank, ""));
                continue;
            }
            var alert = Alert.Match(line);
            if (alert.Success) { result.Add(new MdLine(MdLineKind.Note, alertTitle(alert.Groups["k"].Value.ToUpperInvariant()))); continue; }
            if (trimmed.StartsWith('>'))
            {
                result.Add(new MdLine(MdLineKind.Quote, Inline(trimmed.TrimStart('>').TrimStart())));
                continue;
            }
            if (trimmed.StartsWith('#'))
            {
                int level = trimmed.TakeWhile(c => c == '#').Count();
                var text = Inline(trimmed[level..].Trim().TrimEnd('#').Trim());
                result.Add(new MdLine(level <= 1 ? MdLineKind.Heading1 : level == 2 ? MdLineKind.Heading2 : MdLineKind.Heading3, text));
                continue;
            }
            result.Add(new MdLine(MdLineKind.Text, Inline(line)));
        }
        while (result.Count > 0 && result[^1].Kind == MdLineKind.Blank) result.RemoveAt(result.Count - 1);
        return result;
    }

    /// <summary>Inline Markdown → plain text.</summary>
    public static string Inline(string text)
    {
        text = Image.Replace(text, m => m.Groups["t"].Value.Length > 0 ? "[" + m.Groups["t"].Value + "]" : "");
        text = Link.Replace(text, m => m.Groups["t"].Value);
        text = RefLink.Replace(text, m => m.Groups["t"].Value);
        text = Bold.Replace(text, m => m.Groups["t"].Value);
        text = Code.Replace(text, m => m.Groups["t"].Value);
        text = Tag.Replace(text, "");
        return text.Replace("&nbsp;", " ").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&").Replace("\\", "");
    }
}
