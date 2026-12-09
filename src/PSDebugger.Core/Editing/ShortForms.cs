using System.Management.Automation.Language;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Core.Editing;

/// <summary>One text change made by <see cref="ShortForms"/>.</summary>
/// <param name="Kind">"alias" (command alias), "parameter" (abbreviated or alias parameter name) or "command" (full name → alias).</param>
public sealed record ShortFormEdit(int Offset, int Length, string OldText, string NewText, string Kind, int Line);

/// <summary>An alias and the command it stands for.</summary>
public sealed record AliasEntry(string Alias, string Command, string? Synopsis, bool In51, bool In7);

/// <summary>
/// Short forms of PowerShell code: command aliases (gps, gsv, select, ?, %) and abbreviated
/// parameter names (-desc, -f, -rec). Works purely on the syntax tree; nothing is executed.
/// <see cref="ExpandEdits"/> writes them out (gps → Get-Process, -desc → -Descending),
/// <see cref="ShortenEdits"/> does the opposite for common commands (Get-Process → gps).
/// </summary>
public static class ShortForms
{
    /// <summary>The alias used when turning a full command name into a short form. Only aliases that exist
    /// in Windows PowerShell 5.1 and PowerShell 7 on Windows and that are common in lessons.</summary>
    private static readonly Dictionary<string, string> Preferred = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Get-Process"] = "gps", ["Get-Service"] = "gsv", ["Start-Service"] = "sasv", ["Stop-Service"] = "spsv",
        ["Stop-Process"] = "kill", ["Start-Process"] = "start", ["Select-Object"] = "select", ["Where-Object"] = "where",
        ["ForEach-Object"] = "%", ["Sort-Object"] = "sort", ["Group-Object"] = "group", ["Measure-Object"] = "measure",
        ["Compare-Object"] = "compare", ["Tee-Object"] = "tee", ["Get-ChildItem"] = "gci", ["Get-Content"] = "gc",
        ["Get-Item"] = "gi", ["Get-ItemProperty"] = "gp", ["Set-ItemProperty"] = "sp", ["Copy-Item"] = "copy",
        ["Move-Item"] = "move", ["Remove-Item"] = "del", ["Rename-Item"] = "ren", ["New-Item"] = "ni",
        ["Set-Location"] = "cd", ["Get-Location"] = "pwd", ["Push-Location"] = "pushd", ["Pop-Location"] = "popd",
        ["Format-Table"] = "ft", ["Format-List"] = "fl", ["Format-Wide"] = "fw", ["Out-GridView"] = "ogv",
        ["Get-Member"] = "gm", ["Get-Command"] = "gcm", ["Get-Alias"] = "gal", ["Get-Variable"] = "gv",
        ["Write-Output"] = "echo", ["Clear-Host"] = "cls", ["Select-String"] = "sls", ["Start-Sleep"] = "sleep",
        ["Invoke-WebRequest"] = "iwr", ["Invoke-RestMethod"] = "irm", ["Import-Csv"] = "ipcsv", ["Export-Csv"] = "epcsv",
        ["Get-History"] = "h", ["Invoke-Item"] = "ii", ["Get-PSDrive"] = "gdr", ["Get-Module"] = "gmo", ["Import-Module"] = "ipmo",
        ["Get-Job"] = "gjb", ["Start-Job"] = "sajb", ["Receive-Job"] = "rcjb", ["Get-Clipboard"] = "gcb", ["Set-Clipboard"] = "scb",
    };

    /// <summary>The short form suggested for a full command name, or null.</summary>
    public static string? PreferredAlias(string command, CommandDatabase? db = null)
    {
        db ??= CommandDatabase.Default;
        if (!Preferred.TryGetValue(command, out var alias)) return null;
        // only aliases that really exist in the offline metadata
        var target = db.ResolveAlias(alias, CommandDatabase.V51) ?? db.ResolveAlias(alias, CommandDatabase.V7);
        return target != null && target.Equals(command, StringComparison.OrdinalIgnoreCase) ? alias : null;
    }

    /// <summary>All known aliases (Windows PowerShell 5.1 and PowerShell 7), optionally filtered:
    /// the query matches the alias, the command or the synopsis.</summary>
    public static IReadOnlyList<AliasEntry> List(string? query = null, CommandDatabase? db = null)
    {
        db ??= CommandDatabase.Default;
        var names = db.Aliases51.Keys.Concat(db.Aliases7.Keys).Distinct(StringComparer.OrdinalIgnoreCase);
        var list = new List<AliasEntry>();
        foreach (var a in names)
        {
            var target = db.ResolveAlias(a, CommandDatabase.V51) ?? db.ResolveAlias(a, CommandDatabase.V7)!;
            var meta = db.Get(target) ?? db.Get(target, CommandDatabase.V7);
            list.Add(new AliasEntry(a, meta?.Name ?? target, meta?.Synopsis,
                db.ResolveAlias(a, CommandDatabase.V51) != null, db.ResolveAlias(a, CommandDatabase.V7) != null));
        }
        var q = (query ?? "").Trim();
        IEnumerable<AliasEntry> result = list;
        if (q.Length > 0)
        {
            // exact alias first, then alias prefix, then the command, then the synopsis
            result = list.Select(e => (e, score:
                    e.Alias.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 :
                    e.Alias.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 :
                    e.Command.Contains(q, StringComparison.OrdinalIgnoreCase) ? 2 :
                    (e.Synopsis?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ? 3 : 9))
                .Where(x => x.score < 9).OrderBy(x => x.score).ThenBy(x => x.e.Command, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.e.Alias.Length).Select(x => x.e);
        }
        else result = list.OrderBy(e => e.Command, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Alias.Length);
        return result.ToList();
    }

    /// <summary>Changes that write out every alias and abbreviated parameter name.</summary>
    /// <param name="parameters">Also write out abbreviated / alias parameter names (-desc → -Descending).</param>
    public static IReadOnlyList<ShortFormEdit> ExpandEdits(string code, CommandDatabase? db = null, bool parameters = true)
    {
        db ??= CommandDatabase.Default;
        var ast = Parser.ParseInput(code ?? "", out _, out _);
        var (functions, scriptAliases) = LocalNames(ast);
        var edits = new List<ShortFormEdit>();
        foreach (var cmd in ast.FindAll(a => a is CommandAst, true).Cast<CommandAst>())
        {
            if (cmd.InvocationOperator != TokenKind.Unknown) continue; // & 'x' / . 'x': left alone
            if (cmd.CommandElements.Count == 0 || cmd.CommandElements[0] is not StringConstantExpressionAst nameAst
                || nameAst.StringConstantType != StringConstantType.BareWord) continue;
            var name = nameAst.Value;
            if (functions.Contains(name) || scriptAliases.Contains(name)) continue;
            CommandMeta? meta;
            var target = db.ResolveAlias(name, CommandDatabase.V51) ?? db.ResolveAlias(name, CommandDatabase.V7);
            if (target != null)
            {
                meta = db.Get(target) ?? db.Get(target, CommandDatabase.V7);
                if (meta == null || meta.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                edits.Add(new ShortFormEdit(nameAst.Extent.StartOffset, nameAst.Extent.EndOffset - nameAst.Extent.StartOffset,
                    nameAst.Extent.Text, meta.Name, "alias", nameAst.Extent.StartLineNumber));
            }
            else meta = db.Get(name) ?? db.Get(name, CommandDatabase.V7);
            if (!parameters || meta == null) continue;
            foreach (var p in cmd.CommandElements.OfType<CommandParameterAst>())
            {
                if (string.IsNullOrEmpty(p.ParameterName)) continue;
                var m = CommandDatabase.MatchParameter(meta, p.ParameterName);
                if (m.Parameter == null || m.Kind is not (ParamMatchKind.Exact or ParamMatchKind.Prefix)) continue;
                var full = m.Parameter.Name;
                if (full.Equals(p.ParameterName, StringComparison.Ordinal)) continue;
                // only an abbreviation or a parameter alias, not a mere difference in letter case
                if (full.Equals(p.ParameterName, StringComparison.OrdinalIgnoreCase)) continue;
                var text = p.Extent.Text;
                if (text.Length < p.ParameterName.Length + 1 || text[0] != '-' && text[0] != '–'
                    || !text.Substring(1, p.ParameterName.Length).Equals(p.ParameterName, StringComparison.OrdinalIgnoreCase)) continue;
                edits.Add(new ShortFormEdit(p.Extent.StartOffset + 1, p.ParameterName.Length, p.ParameterName, full, "parameter", p.Extent.StartLineNumber));
            }
        }
        return edits.OrderBy(e => e.Offset).ToList();
    }

    /// <summary>Changes that replace common full command names by their usual alias (Get-Process → gps).</summary>
    public static IReadOnlyList<ShortFormEdit> ShortenEdits(string code, CommandDatabase? db = null)
    {
        db ??= CommandDatabase.Default;
        var ast = Parser.ParseInput(code ?? "", out _, out _);
        var (functions, scriptAliases) = LocalNames(ast);
        var edits = new List<ShortFormEdit>();
        foreach (var cmd in ast.FindAll(a => a is CommandAst, true).Cast<CommandAst>())
        {
            if (cmd.InvocationOperator != TokenKind.Unknown) continue;
            if (cmd.CommandElements.Count == 0 || cmd.CommandElements[0] is not StringConstantExpressionAst nameAst
                || nameAst.StringConstantType != StringConstantType.BareWord) continue;
            var name = nameAst.Value;
            if (functions.Contains(name)) continue;
            var alias = PreferredAlias(name, db);
            if (alias == null || scriptAliases.Contains(alias) || functions.Contains(alias)) continue;
            edits.Add(new ShortFormEdit(nameAst.Extent.StartOffset, nameAst.Extent.EndOffset - nameAst.Extent.StartOffset,
                nameAst.Extent.Text, alias, "command", nameAst.Extent.StartLineNumber));
        }
        return edits.OrderBy(e => e.Offset).ToList();
    }

    /// <summary>Applies non-overlapping edits (from <see cref="ExpandEdits"/> / <see cref="ShortenEdits"/>) to the code.</summary>
    public static string Apply(string code, IEnumerable<ShortFormEdit> edits)
    {
        var sb = new System.Text.StringBuilder(code);
        int lastStart = int.MaxValue;
        foreach (var e in edits.OrderByDescending(e => e.Offset))
        {
            if (e.Offset + e.Length > lastStart) continue; // overlapping: skip
            sb.Remove(e.Offset, e.Length).Insert(e.Offset, e.NewText);
            lastStart = e.Offset;
        }
        return sb.ToString();
    }

    public static string Expand(string code, CommandDatabase? db = null, bool parameters = true) => Apply(code, ExpandEdits(code, db, parameters));
    public static string Shorten(string code, CommandDatabase? db = null) => Apply(code, ShortenEdits(code, db));

    /// <summary>Functions defined in the script and aliases it creates with Set-Alias/New-Alias: they win over built-in aliases.</summary>
    private static (HashSet<string> functions, HashSet<string> aliases) LocalNames(Ast ast)
    {
        var functions = new HashSet<string>(ast.FindAll(a => a is FunctionDefinitionAst, true).Cast<FunctionDefinitionAst>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in ast.FindAll(a => a is CommandAst, true).Cast<CommandAst>())
        {
            var n = c.GetCommandName();
            if (n == null || !(n.Equals("Set-Alias", StringComparison.OrdinalIgnoreCase) || n.Equals("New-Alias", StringComparison.OrdinalIgnoreCase)
                || n.Equals("sal", StringComparison.OrdinalIgnoreCase) || n.Equals("nal", StringComparison.OrdinalIgnoreCase))) continue;
            // -Name x or first positional argument
            for (int i = 1; i < c.CommandElements.Count; i++)
            {
                if (c.CommandElements[i] is CommandParameterAst p)
                {
                    if (p.ParameterName.StartsWith("n", StringComparison.OrdinalIgnoreCase) && i + 1 < c.CommandElements.Count
                        && c.CommandElements[i + 1] is StringConstantExpressionAst s1) { aliases.Add(s1.Value); break; }
                    if (p.Argument == null) i++;
                    continue;
                }
                if (c.CommandElements[i] is StringConstantExpressionAst s) { aliases.Add(s.Value); break; }
            }
        }
        return (functions, aliases);
    }
}
