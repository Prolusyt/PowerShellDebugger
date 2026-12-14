using System.Text.RegularExpressions;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Model;

namespace PSDebugger.Core.Execution;

/// <summary>
/// Turns the red error text a learner copies out of a console (or a screenshot transcript, an
/// e-mail, a forum post) back into a <see cref="RuntimeErrorInfo"/>, so the runtime-error explainer
/// can explain errors from scripts that did not run inside this program.
/// Understands the Windows PowerShell 5.1 layout (English and German), the PowerShell 7
/// ConciseView layout and a bare message. Console prompts and the script's own output between the
/// errors (a whole console window, or <c>.\skript.ps1 2>&amp;1</c> piped in) are skipped. Nothing is executed.
/// </summary>
/// <example>
/// Windows PowerShell 5.1:
/// <code>
/// Get-Item : Cannot find path 'C:\x' because it does not exist.
/// At C:\s.ps1:3 char:1
/// + Get-Item C:\x
/// + ~~~~~~~~~~~~~
///     + CategoryInfo          : ObjectNotFound: (C:\x:String) [Get-Item], ItemNotFoundException
///     + FullyQualifiedErrorId : PathNotFound,Microsoft.PowerShell.Commands.GetItemCommand
/// </code>
/// PowerShell 7:
/// <code>
/// Get-Item: C:\s.ps1:3
/// Line |
///    3 |  Get-Item C:\x
///      |  ~~~~~~~~~~~~~
///      | Cannot find path 'C:\x' because it does not exist.
/// </code>
/// </example>
public static class ErrorTextParser
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

    private static readonly Regex FqidRx = new(@"FullyQualifiedErrorId\s*:\s*(?<v>\S.*)$", RegexOptions.CultureInvariant, Timeout);
    // anchored: it is matched against the line without its "+ " and must not try every position of a long line
    private static readonly Regex CategoryRx = new(@"^CategoryInfo\s*:\s*(?<cat>\w+)\s*:\s*\((?<target>.*)\)\s*\[(?<cmd>[^\]]*)\]\s*,\s*(?<reason>[\w.`]+)", RegexOptions.CultureInvariant, Timeout);
    // "At C:\s.ps1:3 char:1", "At line:1 char:1", "In C:\s.ps1:3 Zeichen:1", "In Zeile:1 Zeichen:1"
    private static readonly Regex Pos51Rx = new(@"^\s*(?:At|In|Bei)\s+(?:(?:line|Zeile)\s*:\s*(?<line>\d+)|(?<file>.+?):(?<line>\d+))\s+(?:char|Zeichen)\s*:\s*(?<col>\d+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, Timeout);
    // PS7 header "Get-Item: C:\s.ps1:3" or "InvalidOperation: C:\s.ps1:3"; just "InvalidOperation:" for a command line (pwsh -Command)
    private static readonly Regex Pos7HeaderRx = new(@"^(?<prefix>[A-Za-z][\w.-]*)\s*:(?:\s+(?<file>.+?):(?<line>\d+))?\s*$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Pos7CodeRx = new(@"^\s*(?<line>\d+)\s*\|\s?(?<code>.*)$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex Pos7BarRx = new(@"^\s*\|\s?(?<text>.*)$", RegexOptions.CultureInvariant, Timeout);
    // "Get-Item : message" (5.1) / "Get-Item: message" (7) / "InvalidOperation: message"
    private static readonly Regex PrefixRx = new(@"^(?<prefix>[A-Za-z][\w-]*(?:\.[\w-]+)*)\s?:\s+(?<msg>\S.*)$", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex DriveLikeRx = new(@"^[A-Za-z]$", RegexOptions.CultureInvariant, Timeout);

    /// <summary>Common short exception names (as CategoryInfo shows them) and their full names.</summary>
    private static readonly Dictionary<string, string> KnownExceptions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["RuntimeException"] = "System.Management.Automation.RuntimeException",
        ["ParseException"] = "System.Management.Automation.ParseException",
        ["ParentContainsErrorRecordException"] = "System.Management.Automation.ParentContainsErrorRecordException",
        ["CommandNotFoundException"] = "System.Management.Automation.CommandNotFoundException",
        ["ParameterBindingException"] = "System.Management.Automation.ParameterBindingException",
        ["ParameterBindingValidationException"] = "System.Management.Automation.ParameterBindingValidationException",
        ["ParameterBindingArgumentTransformationException"] = "System.Management.Automation.ParameterBindingArgumentTransformationException",
        ["ItemNotFoundException"] = "System.Management.Automation.ItemNotFoundException",
        ["DriveNotFoundException"] = "System.Management.Automation.DriveNotFoundException",
        ["MethodInvocationException"] = "System.Management.Automation.MethodInvocationException",
        ["MethodException"] = "System.Management.Automation.MethodException",
        ["PSInvalidCastException"] = "System.Management.Automation.PSInvalidCastException",
        ["ArgumentTransformationMetadataException"] = "System.Management.Automation.ArgumentTransformationMetadataException",
        ["ValidationMetadataException"] = "System.Management.Automation.ValidationMetadataException",
        ["PSArgumentException"] = "System.Management.Automation.PSArgumentException",
        ["PSArgumentNullException"] = "System.Management.Automation.PSArgumentNullException",
        ["PSInvalidOperationException"] = "System.Management.Automation.PSInvalidOperationException",
        ["PSSecurityException"] = "System.Management.Automation.PSSecurityException",
        ["PSNotSupportedException"] = "System.Management.Automation.PSNotSupportedException",
        ["ScriptCallDepthException"] = "System.Management.Automation.ScriptCallDepthException",
        ["PropertyNotFoundException"] = "System.Management.Automation.PropertyNotFoundException",
        ["SetValueInvocationException"] = "System.Management.Automation.SetValueInvocationException",
        ["GetValueInvocationException"] = "System.Management.Automation.GetValueInvocationException",
        ["SessionStateUnauthorizedAccessException"] = "System.Management.Automation.SessionStateUnauthorizedAccessException",
        ["WildcardPatternException"] = "System.Management.Automation.WildcardPatternException",
        ["ActionPreferenceStopException"] = "System.Management.Automation.ActionPreferenceStopException",
        ["PipelineStoppedException"] = "System.Management.Automation.PipelineStoppedException",
        ["ServiceCommandException"] = "Microsoft.PowerShell.Commands.ServiceCommandException",
        ["ProcessCommandException"] = "Microsoft.PowerShell.Commands.ProcessCommandException",
        ["WriteErrorException"] = "Microsoft.PowerShell.Commands.WriteErrorException",
        ["CimException"] = "Microsoft.Management.Infrastructure.CimException",
        ["HttpResponseException"] = "Microsoft.PowerShell.Commands.HttpResponseException",
        ["WebException"] = "System.Net.WebException",
        ["HttpRequestException"] = "System.Net.Http.HttpRequestException",
        ["UnauthorizedAccessException"] = "System.UnauthorizedAccessException",
        ["IOException"] = "System.IO.IOException",
        ["FileNotFoundException"] = "System.IO.FileNotFoundException",
        ["DirectoryNotFoundException"] = "System.IO.DirectoryNotFoundException",
        ["PathTooLongException"] = "System.IO.PathTooLongException",
        ["ArgumentException"] = "System.ArgumentException",
        ["ArgumentNullException"] = "System.ArgumentNullException",
        ["ArgumentOutOfRangeException"] = "System.ArgumentOutOfRangeException",
        ["IndexOutOfRangeException"] = "System.IndexOutOfRangeException",
        ["InvalidCastException"] = "System.InvalidCastException",
        ["InvalidOperationException"] = "System.InvalidOperationException",
        ["NullReferenceException"] = "System.NullReferenceException",
        ["DivideByZeroException"] = "System.DivideByZeroException",
        ["FormatException"] = "System.FormatException",
        ["OverflowException"] = "System.OverflowException",
        ["NotSupportedException"] = "System.NotSupportedException",
        ["KeyNotFoundException"] = "System.Collections.Generic.KeyNotFoundException",
        ["Win32Exception"] = "System.ComponentModel.Win32Exception",
        ["SecurityException"] = "System.Security.SecurityException",
        ["XmlException"] = "System.Xml.XmlException",
        ["JsonException"] = "System.Text.Json.JsonException",
        ["RegexParseException"] = "System.Text.RegularExpressions.RegexParseException",
    };

    /// <summary>Error-category words PowerShell 7 puts in front of a message instead of a command name.</summary>
    private static readonly HashSet<string> CategoryPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "InvalidOperation", "InvalidArgument", "InvalidData", "InvalidType", "InvalidResult", "ParserError",
        "ObjectNotFound", "ResourceUnavailable", "PermissionDenied", "NotSpecified", "OperationStopped",
        "SyntaxError", "MetadataError", "ReadError", "WriteError", "SecurityError", "DeviceError",
        "ConnectionError", "LimitsExceeded", "OpenError", "CloseError", "NotImplemented", "NotInstalled",
        "QuotaExceeded", "ResourceBusy", "ResourceExists", "FromStdErr", "ProtocolError", "DeadlockDetected",
        "OperationTimeout", "NotEnabled", "AuthenticationError",
    };

    private static readonly Regex PromptRx = new(@"^PS [^>]{0,260}>", RegexOptions.CultureInvariant, Timeout);
    private static readonly Regex AnsiRx = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant, Timeout);

    /// <summary>Parses the first error in <paramref name="text"/>; null when the text is empty.</summary>
    /// <param name="knownExceptionTypes">Full exception type names (e.g. from the explainer's data) used to
    /// resolve the short names CategoryInfo shows.</param>
    public static RuntimeErrorInfo? Parse(string? text, IEnumerable<string>? knownExceptionTypes = null) =>
        ParseAll(text, knownExceptionTypes, max: 1).FirstOrDefault();

    /// <summary>Parses every error in the text (a console often shows several one after another).</summary>
    public static List<RuntimeErrorInfo> ParseAll(string? text, IEnumerable<string>? knownExceptionTypes = null, int max = 20)
    {
        if (string.IsNullOrWhiteSpace(text)) return new List<RuntimeErrorInfo>();
        var known = knownExceptionTypes?.ToList();
        var lines = StripAnsi(text).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
            .Select(l => l.TrimEnd())
            .ToList();
        var parsed = new List<(RuntimeErrorInfo Info, bool IsError)>();
        foreach (var block in SplitErrors(lines))
        {
            var info = ParseBlock(block, known, out bool isError);
            if (info != null) parsed.Add((info, isError));
        }
        // Console output piped in with the errors ("Starte Skript", "fertig") ends up in blocks that show no sign of an
        // error; they are dropped once a real error was found. A paste of only a bare message is still explained.
        bool anyError = parsed.Any(p => p.IsError);
        return parsed.Where(p => p.IsError || !anyError).Select(p => p.Info).Take(max).ToList();
    }

    private static string StripAnsi(string text)
    {
        try { return AnsiRx.Replace(text, ""); }
        catch (RegexMatchTimeoutException) { return text.Replace("\u001b", ""); }
    }

    /// <summary>
    /// Splits console text into one block of lines per error. Console prompts are dropped (a prompt is never part of a
    /// message); console output between the errors ends up in blocks of its own.
    /// </summary>
    private static List<List<string>> SplitErrors(List<string> lines)
    {
        var blocks = new List<List<string>>();
        var current = new List<string>();
        bool hasMessage = false;    // a line that may be (part of) the message
        bool hasPosition = false;   // "At line:1 char:1" or CategoryInfo: the 5.1 layout of this error has started
        bool afterCode = false;     // the last line was a "+ code" / "+ ~~~" line of the 5.1 layout
        bool inGrid = false;        // inside a PS7 "Line |" grid
        bool oneLiner = false;      // the block starts with a PS7 one-line error ("InvalidOperation: You cannot …")
        bool oneLinerDone = false;  // … and its message has ended with a full stop

        void Flush()
        {
            if (current.Any(x => x.Trim().Length > 0)) blocks.Add(current);
            current = new List<string>();
            hasMessage = hasPosition = afterCode = inGrid = oneLiner = oneLinerDone = false;
        }

        for (int i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            // "PS C:\Users\me> $x.Foo()": the output of the next command starts
            if (IsMatch(PromptRx, l)) { Flush(); continue; }
            if (IsPs7Header(lines, i))
            {
                Flush();
                current.Add(l);
                hasMessage = inGrid = true;
                continue;
            }
            if (inGrid)
            {
                if (IsGridLine(l)) { current.Add(l); continue; }
                Flush();   // the grid is over: console output or the next error follows
            }
            if (l.Trim().Length == 0) { current.Add(l); continue; }

            var body = l.TrimStart('+', ' ', '\t');
            if (IsMatch(FqidRx, body))
            {
                // Windows PowerShell 5.1: FullyQualifiedErrorId is the last line of an error
                current.Add(l);
                Flush();
                continue;
            }
            if (body.StartsWith("CategoryInfo", StringComparison.Ordinal) || IsMatch(Pos51Rx, l))
            {
                current.Add(l);
                hasPosition = true; afterCode = oneLinerDone = false;
                continue;
            }
            if (l.TrimStart().StartsWith('+')) { current.Add(l); afterCode = true; continue; }

            // a message line; "Get-Item : …" starts a new error after another message or after a finished 5.1 error
            bool prefixLine = IsPrefixLine(l, out bool ps7Style, out string rest);
            if (oneLinerDone || prefixLine && hasMessage && (!hasPosition || afterCode)) Flush();
            if (prefixLine && !hasMessage) oneLiner = ps7Style;
            current.Add(l);
            hasMessage = true;
            afterCode = false;
            if (prefixLine && IsMatch(Pos51Rx, rest)) { hasPosition = true; oneLiner = false; }   // "Invoke-Expression : At line:1 char:8"
            oneLinerDone = oneLiner && !hasPosition && EndsSentence(l);
        }
        Flush();
        return blocks;
    }

    private static bool IsGridTitle(string l) => l.TrimStart().StartsWith("Line", StringComparison.OrdinalIgnoreCase) && l.Contains('|');

    private static bool IsGridLine(string l) => IsGridTitle(l) || IsMatch(Pos7CodeRx, l) || IsMatch(Pos7BarRx, l);

    /// <summary>A PS7 ConciseView header ("Get-Item: C:\s.ps1:3" or "InvalidOperation:") followed by the "Line |" grid.</summary>
    private static bool IsPs7Header(List<string> lines, int i) =>
        i + 1 < lines.Count && IsGridTitle(lines[i + 1]) && IsMatch(Pos7HeaderRx, lines[i]);

    /// <summary>"Get-Item : message" (5.1) or "Get-Item: message" (PS7, <paramref name="ps7Style"/>).</summary>
    private static bool IsPrefixLine(string line, out bool ps7Style, out string message)
    {
        ps7Style = false; message = "";
        var t = line.Trim();
        var m = Find(PrefixRx, t);
        if (!m.Success || !LooksLikePrefix(m.Groups["prefix"].Value)) return false;
        ps7Style = t[m.Groups["prefix"].Length] == ':';
        message = m.Groups["msg"].Value;
        return true;
    }

    /// <summary>True when the line ends a sentence ("… does not exist." / "… format."").</summary>
    private static bool EndsSentence(string line)
    {
        var t = line.TrimEnd().TrimEnd('"', '\'', ')', '”', '»');
        return t.Length > 0 && t[^1] is '.' or '!' or '?';
    }

    private static RuntimeErrorInfo? ParseBlock(List<string> blockLines, List<string>? knownExceptionTypes, out bool isError)
    {
        isError = false;
        var lines = blockLines.SkipWhile(string.IsNullOrWhiteSpace).ToList();
        while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1])) lines.RemoveAt(lines.Count - 1);
        if (lines.Count == 0) return null;

        var info = new RuntimeErrorInfo();
        string? reasonShort = null;
        var messageParts = new List<string>();
        bool sawPs7Grid = false, sawPosition = false;
        string? prefixWord = null;

        foreach (var raw in lines)
        {
            var l = raw.TrimStart('+', ' ', '\t');
            var m = Find(FqidRx, l);
            if (m.Success && string.IsNullOrEmpty(info.FullyQualifiedErrorId)) { info.FullyQualifiedErrorId = m.Groups["v"].Value.Trim(); continue; }
            m = Find(CategoryRx, l);
            if (m.Success && string.IsNullOrEmpty(info.Category))
            {
                info.Category = m.Groups["cat"].Value;
                info.TargetName = TargetOf(m.Groups["target"].Value);
                if (string.IsNullOrEmpty(info.CommandName)) info.CommandName = m.Groups["cmd"].Value.Trim();
                reasonShort = m.Groups["reason"].Value.Trim();
                info.CategoryReason = reasonShort;
            }
        }

        // ---- PowerShell 7 ConciseView with position ("Get-Item: C:\s.ps1:3" or "Get-Item:" / "Line |" grid)
        var header = Find(Pos7HeaderRx, lines[0]);
        if (header.Success && lines.Skip(1).Take(2).Any(IsGridTitle))
        {
            sawPs7Grid = true;
            prefixWord = SetPrefix(info, header.Groups["prefix"].Value);
            if (header.Groups["file"].Success)
            {
                info.ScriptName = header.Groups["file"].Value.Trim();
                info.Line = ToInt(header.Groups["line"].Value);
            }
            bool afterMarker = false;
            foreach (var l in lines.Skip(1))
            {
                var code = Find(Pos7CodeRx, l);
                if (code.Success && !afterMarker) { info.Line = ToInt(code.Groups["line"].Value); info.LineText = code.Groups["code"].Value.Trim(); continue; }
                var bar = Find(Pos7BarRx, l);
                if (!bar.Success) continue;
                var t = bar.Groups["text"].Value;
                if (!afterMarker && t.TrimStart().StartsWith('~'))
                {
                    afterMarker = true;
                    var col = t.IndexOf('~');
                    // the grid indents code by one extra space after "| "
                    if (col >= 0) info.Column = Math.Max(1, col);
                    continue;
                }
                if (afterMarker && t.Trim().Length > 0) messageParts.Add(t.Trim());
            }
        }

        if (!sawPs7Grid)
        {
            // ---- Windows PowerShell 5.1 layout or a bare message
            int pos = lines.FindIndex(l => PositionText(l, out _) != null);
            if (pos >= 0)
            {
                sawPosition = true;
                var posText = PositionText(lines[pos], out var posPrefix)!;
                var p = Find(Pos51Rx, posText);
                info.Line = ToInt(p.Groups["line"].Value);
                info.Column = ToInt(p.Groups["col"].Value);
                if (p.Groups["file"].Success) info.ScriptName = p.Groups["file"].Value.Trim();
                info.PositionMessage = string.Join("\n", new[] { posText }.Concat(lines.Skip(pos + 1)
                    .TakeWhile(x => !x.TrimStart().StartsWith("+ CategoryInfo", StringComparison.Ordinal) && !x.Contains("CategoryInfo  "))));
                // code line: "+ Get-Item C:\x" (not the "+ ~~~~" marker line)
                for (int k = pos + 1; k < lines.Count; k++)
                {
                    var t = lines[k].TrimStart();
                    if (!t.StartsWith('+')) break;
                    var body = t.Substring(1).Trim();
                    if (body.Length == 0 || IsMarkerOrInfo(body)) continue;
                    if (string.IsNullOrEmpty(info.LineText)) info.LineText = body.StartsWith("... ") ? body.Substring(4) : body;
                }
                if (posPrefix != null) prefixWord = SetPrefix(info, posPrefix);
                // the message is above the position line; a parse error puts it below the "+ ~~~" marker instead
                messageParts = posPrefix != null ? new List<string>() : MessageAbove(lines, pos);
                if (messageParts.Count == 0) messageParts = MessageBelowMarker(lines, pos);
            }
            else
            {
                foreach (var l in lines)
                {
                    var t0 = l.TrimStart().TrimStart('+', ' ', '\t');
                    if (t0.StartsWith("CategoryInfo", StringComparison.Ordinal) || t0.StartsWith("FullyQualifiedErrorId", StringComparison.Ordinal)) break;
                    if (l.Length == 0 && messageParts.Count > 0) break;
                    messageParts.Add(l.Trim());
                }
            }
            if (messageParts.Count > 0 && prefixWord == null)
            {
                var first = Find(PrefixRx, messageParts[0]);
                if (first.Success && LooksLikePrefix(first.Groups["prefix"].Value))
                {
                    prefixWord = SetPrefix(info, first.Groups["prefix"].Value);
                    messageParts[0] = first.Groups["msg"].Value;
                }
            }
        }

        info.Message = string.Join(" ", messageParts.Where(p => p.Length > 0)).Trim();
        // a paste of only "+ FullyQualifiedErrorId : …" or "+ CategoryInfo …" has no message: it is matched by its id
        if (info.Message.Length == 0 && !IsMarkerOrInfo(lines[0].TrimStart().TrimStart('+', ' ', '\t'))) info.Message = lines[0].Trim();

        // exception type: CategoryInfo reason > prefix word that is an exception > nothing
        var shortName = reasonShort;
        if (string.IsNullOrEmpty(shortName) && info.ExceptionType.EndsWith("Exception", StringComparison.Ordinal)) shortName = info.ExceptionType;
        if (!string.IsNullOrEmpty(shortName)) info.ExceptionType = ResolveException(shortName!, knownExceptionTypes);

        // "Get-Item" in CategoryInfo's [] is the command; FQID's second part names the cmdlet class
        if (string.IsNullOrEmpty(info.CommandName) && info.FullyQualifiedErrorId.Contains(','))
        {
            var cls = info.FullyQualifiedErrorId.Split(',')[1].Trim();
            info.CommandName = CommandFromClass(cls) ?? "";
        }
        if (string.IsNullOrEmpty(info.Category) && prefixWord != null && CategoryPrefixes.Contains(prefixWord)) info.Category = prefixWord;
        info.Terminating = info.FullyQualifiedErrorId.Length > 0 && !info.FullyQualifiedErrorId.Contains(',') ||
                           info.ExceptionType.EndsWith("RuntimeException", StringComparison.Ordinal) ||
                           info.ExceptionType.EndsWith("MethodInvocationException", StringComparison.Ordinal);
        // a block of plain text (console output) shows none of these signs of an error
        isError = sawPs7Grid || sawPosition || reasonShort != null || info.FullyQualifiedErrorId.Length > 0 ||
                  prefixWord != null && IsErrorPrefix(prefixWord);
        return info;
    }

    /// <summary>A word in front of a message that only an error shows: a command (Verb-Noun), an error category or an
    /// exception. Not just any CamelCase word: "DisplayName : Spooler" is Format-List output.</summary>
    private static bool IsErrorPrefix(string p) =>
        p.Contains('-') || p.EndsWith("Exception", StringComparison.Ordinal) || CategoryPrefixes.Contains(p);

    /// <summary>The position part of a 5.1 line: "At line:1 char:8", or the same behind a command
    /// ("Invoke-Expression : At line:1 char:8", <paramref name="prefix"/> is then "Invoke-Expression"); null otherwise.</summary>
    private static string? PositionText(string line, out string? prefix)
    {
        prefix = null;
        if (IsMatch(Pos51Rx, line)) return line.Trim();
        var m = Find(PrefixRx, line.Trim());
        if (!m.Success || !LooksLikePrefix(m.Groups["prefix"].Value) || !IsMatch(Pos51Rx, m.Groups["msg"].Value)) return null;
        prefix = m.Groups["prefix"].Value;
        return m.Groups["msg"].Value.Trim();
    }

    /// <summary>
    /// The message above a 5.1 position line: from the "Get-Item : " line on, or else the line directly above it plus
    /// lines above that clearly belong to it (a quotation still open, or a line wrapped by a narrow console). Console
    /// output printed before the error ("weiter") is not part of it.
    /// </summary>
    private static List<string> MessageAbove(List<string> lines, int pos)
    {
        int end = pos;
        while (end > 0 && string.IsNullOrWhiteSpace(lines[end - 1])) end--;
        int top = end;   // the lines directly above the position, up to a blank or "+" line
        while (top > 0 && !string.IsNullOrWhiteSpace(lines[top - 1]) && !lines[top - 1].TrimStart().StartsWith('+')) top--;
        if (top == end) return new List<string>();

        int start = -1;
        for (int k = end - 1; k >= top && start < 0; k--)
            if (IsPrefixLine(lines[k], out _, out _)) start = k;
        if (start < 0)
        {
            start = end - 1;
            while (start > top && BelongsToNextLine(lines[start - 1])) start--;
        }
        return lines.Skip(start).Take(end - start).Select(l => l.Trim()).ToList();
    }

    private static bool BelongsToNextLine(string line)
    {
        var t = line.Trim();
        return t.Count(c => c == '"') % 2 == 1 ||                // 'Exception calling "X" with "1" argument(s): "Value cannot be null.'
               t.Length >= 70 && !EndsSentence(t);                // hard-wrapped by an 80-column console
    }

    /// <summary>A parse error shows the position first ("At …", "+ code", "+ ~~~") and the message after the marker,
    /// up to a blank line, the next position or CategoryInfo.</summary>
    private static List<string> MessageBelowMarker(List<string> lines, int pos)
    {
        var parts = new List<string>();
        int k = pos + 1;
        while (k < lines.Count && lines[k].TrimStart().StartsWith('+') && !IsInfo(lines[k].TrimStart().TrimStart('+', ' ', '\t'))) k++;
        for (; k < lines.Count; k++)
        {
            var l = lines[k];
            if (l.Trim().Length == 0 || l.TrimStart().StartsWith('+') || PositionText(l, out _) != null) break;
            parts.Add(l.Trim());
        }
        return parts;
    }

    private static bool IsInfo(string body) =>
        body.StartsWith("CategoryInfo", StringComparison.Ordinal) || body.StartsWith("FullyQualifiedErrorId", StringComparison.Ordinal);

    private static bool IsMarkerOrInfo(string body) => body.StartsWith('~') || IsInfo(body);

    /// <summary>Regex match that never throws: pasted text can be anything, and a timeout counts as no match.</summary>
    private static Match Find(Regex rx, string text)
    {
        try { return rx.Match(text); }
        catch (RegexMatchTimeoutException) { return Match.Empty; }
    }

    private static bool IsMatch(Regex rx, string text) => Find(rx, text).Success;

    /// <summary>A line or column number; 0 when it does not fit into an int ("At line:99999999999").</summary>
    private static int ToInt(string digits) =>
        int.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>Stores the word in front of the message where it belongs; returns it.</summary>
    private static string SetPrefix(RuntimeErrorInfo info, string prefix)
    {
        if (prefix.EndsWith("Exception", StringComparison.Ordinal)) { if (string.IsNullOrEmpty(info.ExceptionType)) info.ExceptionType = prefix; }
        else if (CategoryPrefixes.Contains(prefix)) { if (string.IsNullOrEmpty(info.Category)) info.Category = prefix; }
        else if (string.IsNullOrEmpty(info.CommandName)) info.CommandName = prefix;
        return prefix;
    }

    private static bool LooksLikePrefix(string p)
    {
        if (DriveLikeRx.IsMatch(p)) return false;                       // "C: \..." is a path, not a prefix
        if (p.Contains('-')) return true;                               // Verb-Noun
        if (p.EndsWith("Exception", StringComparison.Ordinal)) return true;
        if (CategoryPrefixes.Contains(p)) return true;
        return p.Length > 1 && char.IsUpper(p[0]) && p.Skip(1).Any(char.IsUpper); // e.g. "ParserError", "RuntimeException"
    }

    private static string TargetOf(string target)
    {
        // "(C:\x:String)" → "C:\x"; "(:)" → ""
        var t = target.Trim();
        var lastColon = t.LastIndexOf(':');
        if (lastColon >= 0 && lastColon < t.Length - 1 && t.Substring(lastColon + 1).All(c => char.IsLetterOrDigit(c) || c is '.' or '[' or ']'))
            t = t.Substring(0, lastColon);
        else if (t.EndsWith(':')) t = t.TrimEnd(':');
        return t.Trim();
    }

    private static string ResolveException(string shortName, IEnumerable<string>? known)
    {
        if (shortName.Contains('.')) return shortName;
        if (known != null)
        {
            var full = known.FirstOrDefault(k => k.EndsWith("." + shortName, StringComparison.OrdinalIgnoreCase));
            if (full != null) return full;
        }
        return KnownExceptions.TryGetValue(shortName, out var f) ? f : shortName;
    }

    /// <summary>"Microsoft.PowerShell.Commands.GetItemCommand" → "Get-Item" (best effort).</summary>
    private static string? CommandFromClass(string cls)
    {
        var name = cls.Split('.').Last();
        if (!name.EndsWith("Command", StringComparison.Ordinal) || name.Length <= 7) return null;
        name = name.Substring(0, name.Length - 7);
        string[] verbs = { "Get", "Set", "New", "Remove", "Add", "Clear", "Copy", "Move", "Rename", "Start", "Stop", "Restart", "Suspend", "Resume",
                           "Import", "Export", "ConvertTo", "ConvertFrom", "Convert", "Invoke", "Test", "Out", "Write", "Read", "Select", "Sort", "Group",
                           "Measure", "Compare", "Format", "Update", "Wait", "Register", "Unregister", "Enable", "Disable", "Install", "Uninstall",
                           "Join", "Split", "Resolve", "Push", "Pop", "Find", "Save", "Send", "Receive", "Show", "Use", "Enter", "Exit", "Expand", "Compress",
                           "Where", "ForEach", "Tee", "Trace", "Debug", "Unblock", "Protect", "Unprotect", "Limit", "Checkpoint", "Restore", "Mount", "Dismount" };
        foreach (var v in verbs.OrderByDescending(v => v.Length))
            if (name.StartsWith(v, StringComparison.Ordinal) && name.Length > v.Length && char.IsUpper(name[v.Length]))
                return v + "-" + name.Substring(v.Length);
        return null;
    }

    /// <summary>Parses the text and explains its first error with <paramref name="explainer"/> (default data when null).</summary>
    public static RuntimeErrorExplanation? Explain(string? text, RuntimeErrorExplainer? explainer = null, string? scriptText = null, string? scriptPath = null) =>
        ExplainAll(text, explainer, scriptText, scriptPath, max: 1).FirstOrDefault();

    /// <summary>Explains every error found in the text. The static diagnostics of <paramref name="scriptText"/> are
    /// attached only to errors that name the same script file (<see cref="IsSameScript"/>); the script is analysed
    /// at most once.</summary>
    public static List<RuntimeErrorExplanation> ExplainAll(string? text, RuntimeErrorExplainer? explainer = null, string? scriptText = null,
        string? scriptPath = null, int max = 20, AnalysisOptions? options = null)
    {
        explainer ??= RuntimeErrorExplainer.Default;
        var errors = ParseAll(text, explainer.Entries.SelectMany(e => e.ExceptionTypes), max);
        IReadOnlyList<Diagnostic>? diagnostics = null;
        if (scriptText != null && errors.Any(e => e.Line > 0 && IsSameScript(e.ScriptName, scriptPath)))
            diagnostics = RuntimeErrorExplainer.AnalyzeQuietly(scriptText, scriptPath, options);
        return errors
            .Select(info => explainer.Explain(info, info.Line > 0 && IsSameScript(info.ScriptName, scriptPath) ? diagnostics : null))
            .ToList();
    }

    /// <summary>True when the script named in an error message is the given script file: same file name (the folder
    /// may differ, e.g. a message copied from another PC). An error without a script name came from a command line,
    /// so its line number does not refer to any script.</summary>
    public static bool IsSameScript(string? errorScriptName, string? scriptPath)
    {
        if (string.IsNullOrWhiteSpace(errorScriptName) || string.IsNullOrWhiteSpace(scriptPath)) return false;
        static string Name(string p) => p.Trim().Replace('\\', '/').Split('/').Last();
        return string.Equals(Name(errorScriptName), Name(scriptPath), StringComparison.OrdinalIgnoreCase);
    }
}
