using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>PSD2001–PSD2010: commands, parameters and parameter values.</summary>
internal static class CommandRules
{
    /// <summary>Skips the value that follows an unknown parameter written without a colon (-Nmae Spooler).</summary>
    private static void SkipValueOfUnknown(CommandParameterAst cp, IReadOnlyList<CommandElementAst> els, ref int i)
    {
        if (cp.Argument == null && i + 1 < els.Count && els[i + 1] is ExpressionAst && els[i + 1] is not CommandParameterAst) i++;
    }

    private static readonly HashSet<string> NativePrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "ping", "ipconfig", "netstat", "nslookup", "tracert", "pathping", "cmd", "notepad", "explorer", "robocopy", "xcopy", "sc", "net",
        "whoami", "hostname", "tasklist", "taskkill", "shutdown", "gpupdate", "gpresult", "systeminfo", "wmic", "schtasks", "reg", "chkdsk",
        "sfc", "dism", "powershell", "pwsh", "git", "winget", "choco", "msiexec", "mstsc", "calc", "code", "certutil", "icacls", "takeown",
        "attrib", "bcdedit", "netsh", "route", "arp", "getmac", "where", "findstr", "find", "more", "tree", "clip", "control", "mmc",
        "services.msc", "regedit", "taskmgr", "msinfo32", "eventvwr", "devmgmt", "diskpart", "fsutil", "cipher", "compact", "expand",
        "timeout", "choice", "runas", "setx", "subst", "label", "vol", "ver", "openfiles", "query", "qwinsta", "logoff", "mspaint", "write",
        "wsl", "bash", "python", "py", "node", "npm", "dotnet", "java", "curl.exe", "tar", "ssh", "scp", "telnet", "ftp", "nbtstat", "w32tm",
    };

    /// <summary>Bash/Linux commands and their PowerShell equivalents.</summary>
    private static readonly Dictionary<string, string> BashCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        ["grep"] = "Select-String", ["touch"] = "New-Item -ItemType File", ["sudo"] = "Start-Process powershell -Verb RunAs",
        ["export"] = "$env:NAME = \"Wert\"", ["chmod"] = "Set-Acl / icacls", ["chown"] = "Set-Acl", ["head"] = "Select-Object -First 10",
        ["tail"] = "Get-Content -Tail 10", ["wc"] = "Measure-Object", ["which"] = "Get-Command", ["awk"] = "ForEach-Object / -split",
        ["sed"] = "-replace", ["unset"] = "Remove-Variable", ["source"] = ". .\\datei.ps1", ["less"] = "Out-Host -Paging",
        ["find"] = "Get-ChildItem -Recurse -Filter", ["killall"] = "Stop-Process -Name", ["ifconfig"] = "Get-NetIPAddress",
        ["uname"] = "$PSVersionTable / Get-ComputerInfo", ["df"] = "Get-PSDrive -PSProvider FileSystem", ["du"] = "Get-ChildItem -Recurse | Measure-Object -Property Length -Sum",
        ["printf"] = "Write-Host (\"{0}\" -f $wert)", ["read"] = "Read-Host", ["test"] = "Test-Path / -eq", ["true"] = "$true", ["false"] = "$false",
    };

    private static readonly string[] OperatorNames =
    {
        "eq", "ne", "gt", "ge", "lt", "le", "like", "notlike", "match", "notmatch", "contains", "notcontains", "in", "notin", "and", "or",
        "xor", "not", "is", "isnot", "replace", "ieq", "ine", "igt", "ige", "ilt", "ile", "ceq", "cne", "cgt", "cge", "clt", "cle",
        "ilike", "clike", "imatch", "cmatch",
    };

    private static readonly string[] ConsoleColors =
    {
        "Black", "DarkBlue", "DarkGreen", "DarkCyan", "DarkRed", "DarkMagenta", "DarkYellow", "Gray", "DarkGray", "Blue", "Green", "Cyan",
        "Red", "Magenta", "Yellow", "White"
    };

    private static readonly string[] Encodings =
    {
        "ASCII", "BigEndianUnicode", "BigEndianUTF32", "Byte", "Default", "OEM", "String", "Unicode", "Unknown", "UTF7", "UTF8", "UTF32",
        "utf8BOM", "utf8NoBOM", "ANSI", "Latin1"
    };

    /// <summary>Allowed values of string parameters that the docs do not list (provider-specific).</summary>
    private static readonly Dictionary<(string Cmd, string Param), string[]> ExtraValues = new()
    {
        // the documentation lists only six values, but MemberSet and PropertySet work too (e.g. PSStandardMembers)
        [("Add-Member", "MemberType")] = new[] { "AliasProperty", "CodeMethod", "CodeProperty", "NoteProperty", "ScriptMethod", "ScriptProperty", "MemberSet", "PropertySet" },
        [("New-Item", "ItemType")] = new[] { "File", "Directory", "SymbolicLink", "Junction", "HardLink" },
        [("Get-ChildItem", "Attributes")] = Array.Empty<string>(),
        [("Set-ItemProperty", "Type")] = new[] { "String", "ExpandString", "Binary", "DWord", "MultiString", "QWord", "Unknown" },
        [("New-ItemProperty", "PropertyType")] = new[] { "String", "ExpandString", "Binary", "DWord", "MultiString", "QWord", "Unknown" },
        [("Write-Host", "ForegroundColor")] = ConsoleColors,
        [("Write-Host", "BackgroundColor")] = ConsoleColors,
        [("Get-ChildItem", "Exclude")] = Array.Empty<string>(),
        [("Write-EventLog", "EntryType")] = new[] { "Error", "Warning", "Information", "SuccessAudit", "FailureAudit" },
        [("Set-Service", "StartupType")] = new[] { "Automatic", "Manual", "Disabled", "AutomaticDelayedStart", "Boot", "System", "InvalidValue" },
        [("Set-ExecutionPolicy", "ExecutionPolicy")] = new[] { "AllSigned", "Bypass", "Default", "RemoteSigned", "Restricted", "Undefined", "Unrestricted" },
        [("Test-Path", "PathType")] = new[] { "Any", "Container", "Leaf" },
        [("Out-File", "Encoding")] = Encodings,
        [("Set-Content", "Encoding")] = Encodings,
        [("Add-Content", "Encoding")] = Encodings,
        [("Get-Content", "Encoding")] = Encodings,
        [("Export-Csv", "Encoding")] = Encodings,
    };

    private static readonly string[] SkipPositionalHint =
    {
        "Write-Host", "Write-Output", "Write-Warning", "Write-Verbose", "Write-Debug", "Write-Error", "Write-Information", "Out-Host",
        "Out-String", "Out-Null", "Out-Default", "ForEach-Object", "Where-Object", "Read-Host"
    };

    public static void Run(AnalysisContext ctx)
    {
        var scriptAliases = ScriptAliases(ctx);
        foreach (var cmd in Commands(ctx))
        {
            var name = cmd.GetCommandName();
            if (name == null) continue;
            if (cmd.InvocationOperator == TokenKind.Dot && cmd.CommandElements[0] is not StringConstantExpressionAst { StringConstantType: StringConstantType.BareWord }) continue;

            bool isFunction = ctx.Functions.ContainsKey(name);
            bool isScriptAlias = scriptAliases.ContainsKey(name);
            var meta = isScriptAlias ? null : ctx.Resolve(name);

            if (meta == null && !isFunction && !isScriptAlias)
            {
                CheckUnknownCommand(ctx, cmd, name, scriptAliases);
                continue;
            }
            if (meta == null) continue;

            // PSD2008: function called before its definition (scripts run top to bottom)
            if (isFunction && ctx.FunctionAsts.TryGetValue(name, out var fdef) && cmd.Extent.StartOffset < fdef.Extent.StartOffset
                && cmd.Parent?.Parent is not null && !InsideFunction(cmd))
            {
                ctx.Report("PSD2008", cmd.CommandElements[0].Extent, A(("command", name), ("defLine", fdef.Extent.StartLineNumber.ToString())), MoveFunctionUpEdit(ctx, fdef));
            }

            // School Mode: aliases
            if (ctx.Options.SchoolMode && !isFunction && !meta.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                && cmd.CommandElements[0] is StringConstantExpressionAst nameAst && !name.Contains('\\'))
            {
                ctx.Report("PSD2009", nameAst.Extent, A(("alias", name), ("command", meta.Name)), new[] { AnalysisContext.Replace(nameAst.Extent, meta.Name) });
            }

            if (meta.HasParameterInfo) CheckParameters(ctx, cmd, meta, isFunction);
        }
    }

    /// <summary>
    /// Moves a top-level function definition in front of the top-level statement that contains its first call.
    /// All calls of the same function get the same edits, so applying several of them moves it only once.
    /// </summary>
    private static List<TextEdit> MoveFunctionUpEdit(AnalysisContext ctx, FunctionDefinitionAst fdef)
    {
        var none = new List<TextEdit>();
        var text = ctx.Script.Text;
        if (fdef.Parent is not NamedBlockAst block || fdef.Parent.Parent is not ScriptBlockAst { Parent: null }) return none;
        var firstCall = Commands(ctx)
            .Where(c => fdef.Name.Equals(c.GetCommandName(), StringComparison.OrdinalIgnoreCase) && c.Extent.StartOffset < fdef.Extent.StartOffset && !InsideFunction(c))
            .OrderBy(c => c.Extent.StartOffset).FirstOrDefault();
        if (firstCall == null) return none;
        Ast stmt = firstCall;
        while (stmt.Parent != null && stmt.Parent != block) stmt = stmt.Parent;
        if (stmt.Parent != block) return none;

        int LineStart(int offset) { while (offset > 0 && text[offset - 1] != '\n') offset--; return offset; }
        int insertAt = LineStart(stmt.Extent.StartOffset);
        int defStart = LineStart(fdef.Extent.StartOffset);
        if (text[defStart..fdef.Extent.StartOffset].Trim().Length > 0) return none;      // something else before "function" on that line
        int defEnd = fdef.Extent.EndOffset;
        int lineEnd = text.IndexOf('\n', defEnd);
        if (lineEnd < 0) lineEnd = text.Length;
        if (text[defEnd..lineEnd].Trim().Length > 0) return none;                          // something else after the closing brace
        int removeEnd = lineEnd < text.Length ? lineEnd + 1 : lineEnd;
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        // take one blank line after the definition with it
        int next = removeEnd;
        while (next < text.Length && (text[next] == ' ' || text[next] == '\t')) next++;
        if (next < text.Length && (text[next] == '\n' || text[next] == '\r')) removeEnd = text.IndexOf('\n', next) + 1;
        if (removeEnd <= 0) removeEnd = text.Length;
        // a definition at the very end without a newline: also remove the line break in front of it
        if (lineEnd >= text.Length && defStart > 0 && text[defStart - 1] == '\n')
            defStart -= defStart > 1 && text[defStart - 2] == '\r' ? 2 : 1;
        if (defStart <= insertAt) return none;
        var defText = text[LineStart(fdef.Extent.StartOffset)..defEnd];
        return new List<TextEdit>
        {
            new(insertAt, 0, defText + nl + nl),
            new(defStart, removeEnd - defStart, ""),
        };
    }

    private static bool InsideFunction(Ast a)
    {
        for (var p = a.Parent; p != null; p = p.Parent) if (p is FunctionDefinitionAst) return true;
        return false;
    }

    /// <summary>Aliases created in the script with Set-Alias / New-Alias.</summary>
    private static Dictionary<string, string> ScriptAliases(AnalysisContext ctx)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cmd in Commands(ctx))
        {
            var n = CanonicalName(ctx, cmd);
            if (!Is(n, "Set-Alias", "New-Alias")) continue;
            var args = CommandArgs.Bind(cmd, ctx.Resolve(n!));
            var aliasName = StaticString(ctx, args.Named("Name") ?? args.Positional(0));
            var value = args.Named("Value") ?? args.Positional(args.Named("Name") == null ? 1 : 0);
            if (aliasName != null) map[aliasName] = value?.Extent.Text.Trim('"', '\'') ?? "";
        }
        return map;
    }

    private static void CheckUnknownCommand(AnalysisContext ctx, CommandAst cmd, string name, Dictionary<string, string> scriptAliases)
    {
        if (ctx.Options.KnownLocalCommands.Contains(name)) return;
        if (Is(name, "elif", "elsif", "elsf", "elseiff", "else-if", "fi", "then", "done", "esac", "param", "else", "elseif", "catch", "finally")) return; // syntax rules / broken if chain
        if (name.Contains('$')) return; // PSD3004
        if (!name.Any(char.IsLetterOrDigit)) return; // "=", "==", "!=" … are reported by the syntax rules (PSD1008)
        var first = cmd.CommandElements[0];
        if (first is not StringConstantExpressionAst { StringConstantType: StringConstantType.BareWord } && cmd.InvocationOperator == TokenKind.Unknown) return;

        // script.ps1 without .\
        if (name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(new[] { '\\', '/' }) < 0)
        {
            bool exists = ctx.Script.FilePath != null && File.Exists(Path.Combine(Path.GetDirectoryName(ctx.Script.FilePath) ?? ".", name));
            ctx.Report("PSD2005", first.Extent, A(("script", name), ("variant", exists ? "exists" : "")),
                new[] { AnalysisContext.Insert(first.Extent.StartOffset + (first.Extent.Text.StartsWith('"') || first.Extent.Text.StartsWith('\'') ? 1 : 0), ".\\") });
            return;
        }
        if (name.IndexOfAny(new[] { '\\', '/', ':' }) >= 0 || Regex.IsMatch(name, @"\.(exe|cmd|bat|com|msc|cpl|vbs|ps1)$", RegexOptions.IgnoreCase)) return;
        if (NativePrograms.Contains(name)) return;
        // an alias for a program (ise -> powershell_ise.exe): starts that program
        if ((ctx.Db.ResolveAlias(name) ?? ctx.Db.ResolveAlias(name, CommandDatabase.V7)) is { } exeTarget
            && exeTarget.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;

        if (BashCommands.TryGetValue(name, out var equivalent) && !TextUtil.IsVerbNoun(name))
        {
            ctx.Report("PSD2001", first.Extent, A(("command", name), ("suggestion", equivalent), ("variant", "bash")));
            return;
        }

        var candidates = ctx.Db.AllCommandNames().Concat(ctx.Functions.Keys).Concat(scriptAliases.Keys).Concat(ctx.Db.Aliases51.Keys);
        var closest = TextUtil.Closest(name, candidates, name.Length <= 4 ? 1 : null);
        if (closest != null)
        {
            ctx.Report("PSD2001", first.Extent, A(("command", name), ("suggestion", closest), ("variant", "typo")),
                new[] { AnalysisContext.Replace(first.Extent, closest) }, severity: Severity.Warning, category: DiagnosticCategory.LikelyLogicError);
            return;
        }
        // a function that is defined later in the script (only a problem when the call runs before the definition)
        ctx.Report("PSD2001", first.Extent, A(("command", name), ("variant", TextUtil.IsVerbNoun(name) ? "module" : "external")),
            severity: Severity.Information);
    }

    private static void CheckParameters(AnalysisContext ctx, CommandAst cmd, CommandMeta meta, bool isFunction)
    {
        var els = cmd.CommandElements;
        bool hasSplat = els.Any(e => e is VariableExpressionAst { Splatted: true });
        var boundByName = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var positional = new List<ExpressionAst>();

        for (int i = 1; i < els.Count; i++)
        {
            if (els[i] is not CommandParameterAst cp)
            {
                if (els[i] is ExpressionAst ex && !(ex is VariableExpressionAst { Splatted: true })) positional.Add(ex);
                continue;
            }
            var pname = cp.ParameterName;
            if (pname.Length == 0) continue; // a lone '-'
            var match = CommandDatabase.MatchParameter(meta, pname);
            ExpressionAst? value = cp.Argument;
            bool takesValue = match.Parameter != null && !match.Parameter.Switch;
            if (value == null && takesValue && i + 1 < els.Count && els[i + 1] is ExpressionAst nextVal && els[i + 1] is not CommandParameterAst)
            {
                value = nextVal;
                i++;
            }

            switch (match.Kind)
            {
                case ParamMatchKind.NotFound:
                {
                    if (OperatorNames.Contains(pname, StringComparer.OrdinalIgnoreCase))
                    {
                        // Test-Path $p -eq $false  -> (Test-Path $p) -eq $false
                        int before = i > 1 ? els[i - 1].Extent.EndOffset : els[0].Extent.EndOffset;
                        ctx.Report("PSD2006", cp.Extent, A(("op", "-" + pname), ("command", meta.Name), ("call", ctx.Script.Text[cmd.Extent.StartOffset..before])),
                            new[] { AnalysisContext.Insert(cmd.Extent.StartOffset, "("), AnalysisContext.Insert(before, ")") });
                        // the rest belongs to the comparison
                        i = els.Count;
                        break;
                    }
                    // does the parameter exist in the other PowerShell version?
                    var other = ctx.Db.Get(meta.Name, ctx.PrimaryVersion == CommandDatabase.V51 ? CommandDatabase.V7 : CommandDatabase.V51);
                    if (!isFunction && other?.HasParameterInfo == true && CommandDatabase.MatchParameter(other, pname) is { Kind: ParamMatchKind.Exact or ParamMatchKind.Prefix } otherMatch)
                    {
                        if (ctx.PrimaryVersion == CommandDatabase.V51)
                            ctx.Report("PSD9001", cp.Extent, A(("command", meta.Name), ("item", "-" + pname), ("variant", "parameter")));
                        if (otherMatch.Parameter is { Switch: false }) SkipValueOfUnknown(cp, els, ref i);
                        break;
                    }
                    var names = match.Candidates.SelectMany(p => new[] { p.Name }.Concat(p.Aliases)).ToList();
                    var closest = TextUtil.Closest(pname, names);
                    // -Nmae Spooler: the value belongs to the misspelled parameter and is not a positional value
                    // (otherwise PSD2010 would offer "-Nmae -Name Spooler"); a value after a misspelled switch stays positional
                    var meant = closest == null ? null : match.Candidates.FirstOrDefault(p => p.Name.Equals(closest, StringComparison.OrdinalIgnoreCase)
                        || p.Aliases.Contains(closest, StringComparer.OrdinalIgnoreCase));
                    if (meant is not { Switch: true }) SkipValueOfUnknown(cp, els, ref i);
                    var args = A(("command", meta.Name), ("param", "-" + pname), ("suggestion", closest != null ? "-" + closest : ""),
                        ("valid", string.Join(", ", (meta.Parameters ?? new()).Where(p => !p.Dynamic).Select(p => "-" + p.Name).Take(14))));
                    var edits = closest != null ? new[] { new TextEdit(cp.Extent.StartOffset + 1, pname.Length, closest) } : Array.Empty<TextEdit>();
                    if (isFunction && meta.AcceptsAnyArguments)
                    {
                        args["variant"] = "function";
                        ctx.Report("PSD2002", cp.Extent, args, edits, severity: Severity.Warning, category: DiagnosticCategory.LikelyLogicError);
                    }
                    else
                    {
                        if (closest == null) args["variant"] = "noSuggestion";
                        ctx.Report("PSD2002", cp.Extent, args, edits);
                    }
                    break;
                }
                case ParamMatchKind.Ambiguous:
                    ctx.Report("PSD2003", cp.Extent, A(("command", meta.Name), ("param", "-" + pname),
                        ("candidates", string.Join(", ", match.Candidates.Select(c => "-" + c.Name).Distinct()))));
                    break;
                default:
                {
                    var p = match.Parameter!;
                    boundByName.Add(p.Name);
                    if (match.Kind == ParamMatchKind.Prefix && ctx.Options.SchoolMode && !match.IsCommon)
                        ctx.Report("PSD2010", cp.Extent, A(("command", meta.Name), ("param", "-" + pname), ("full", "-" + p.Name), ("variant", "abbreviated")),
                            new[] { new TextEdit(cp.Extent.StartOffset + 1, pname.Length, p.Name) });
                    // -Recurse $true
                    if (p.Switch && cp.Argument == null && i + 1 < els.Count && els[i + 1] is VariableExpressionAst bv
                        && (bv.VariablePath.UserPath.Equals("true", StringComparison.OrdinalIgnoreCase) || bv.VariablePath.UserPath.Equals("false", StringComparison.OrdinalIgnoreCase)))
                    {
                        ctx.Report("PSD2007", cp.Extent.StartOffset, bv.Extent.EndOffset, A(("param", "-" + p.Name), ("value", bv.Extent.Text)),
                            new[] { new TextEdit(cp.Extent.EndOffset, bv.Extent.StartOffset - cp.Extent.EndOffset, ":") });
                        i++;
                    }
                    if (value != null) CheckValue(ctx, cmd, meta, p, value);
                    break;
                }
            }
        }

        // School Mode: positional parameters -> named
        if (ctx.Options.SchoolMode && !hasSplat && positional.Count > 0 && !isFunction && !Is(meta.Name, SkipPositionalHint))
        {
            var groups = (meta.Parameters ?? new())
                .Where(p => p.Positions.Count > 0 && !boundByName.Contains(p.Name))
                .SelectMany(p => p.Positions.Select(pos => (pos, p.Name)))
                .GroupBy(x => x.pos).OrderBy(g => g.Key).ToList();
            for (int k = 0; k < positional.Count && k < groups.Count; k++)
            {
                var namesAtPos = groups[k].Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (namesAtPos.Count != 1) break;
                var arg = positional[k];
                if (arg is ScriptBlockExpressionAst) continue;
                ctx.Report("PSD2010", arg.Extent, A(("command", meta.Name), ("param", "-" + namesAtPos[0]), ("value", TextUtil.Shorten(arg.Extent.Text, 40))),
                    new[] { AnalysisContext.Insert(arg.Extent.StartOffset, "-" + namesAtPos[0] + " ") });
            }
        }
        // values of positional parameters
        if (!hasSplat)
        {
            var posParams = (meta.Parameters ?? new()).Where(p => p.Positions.Count > 0 && !boundByName.Contains(p.Name))
                .SelectMany(p => p.Positions.Select(pos => (pos, p))).GroupBy(x => x.pos).OrderBy(g => g.Key).ToList();
            for (int k = 0; k < positional.Count && k < posParams.Count; k++)
            {
                var ps = posParams[k].Select(x => x.p).DistinctBy(p => p.Name).ToList();
                if (ps.Count == 1) CheckValue(ctx, cmd, meta, ps[0], positional[k]);
            }
        }
    }

    /// <summary>PSD2004: value not in the list of allowed values (enum / ValidateSet).</summary>
    private static void CheckValue(AnalysisContext ctx, CommandAst cmd, CommandMeta meta, ParameterMeta p, ExpressionAst value)
    {
        var allowed = p.Values.Count > 0 ? p.Values.ToArray() : null;
        if (ExtraValues.TryGetValue((meta.Name, p.Name), out var extra)) allowed = extra.Length > 0 ? extra : null;
        if (allowed == null || allowed.Length == 0) return;
        if (Is(meta.Name, "New-Item") && p.Name == "ItemType")
        {
            // only the file system has these item types
            var path = StaticString(ctx, CommandArgs.Bind(cmd, meta).Named("Path"));
            if (path != null && Regex.IsMatch(path, @"^(HK\w+|Registry|Function|Variable|Alias|Env|WSMan|Cert):", RegexOptions.IgnoreCase)) return;
        }
        IEnumerable<ExpressionAst> items = value is ArrayLiteralAst al ? al.Elements : new[] { value };
        foreach (var item in items)
        {
            if (item is not StringConstantExpressionAst sc) continue;
            var v = sc.Value;
            if (v.Length == 0 || v.Contains(',') || v.Contains('*')) continue;
            if (allowed.Any(a => a.Equals(v, StringComparison.OrdinalIgnoreCase))) continue;
            var prefixMatches = allowed.Where(a => a.StartsWith(v, StringComparison.OrdinalIgnoreCase)).ToList();
            var textStart = sc.Extent.StartOffset + (sc.StringConstantType == StringConstantType.BareWord ? 0 : 1);
            if (Is(meta.Name, "New-Item") && p.Name == "ItemType" && prefixMatches.Count == 1)
            {
                // the file system provider accepts the beginning of the type name ("Dir", "Director")
                ctx.Report("PSD2004", sc.Extent, A(("command", meta.Name), ("param", "-" + p.Name), ("value", v), ("suggestion", prefixMatches[0]),
                        ("allowed", string.Join(", ", allowed)), ("variant", "prefix")),
                    new[] { new TextEdit(textStart, v.Length, prefixMatches[0]) });
                continue;
            }
            var closest = TextUtil.Closest(v, allowed) ?? (prefixMatches.Count == 1 ? prefixMatches[0] : null);
            ctx.Report("PSD2004", sc.Extent, A(("command", meta.Name), ("param", "-" + p.Name), ("value", v), ("suggestion", closest ?? allowed[0]),
                    ("allowed", string.Join(", ", allowed.Take(20)))),
                closest != null ? new[] { new TextEdit(textStart, v.Length, closest) } : null);
        }
    }
}
