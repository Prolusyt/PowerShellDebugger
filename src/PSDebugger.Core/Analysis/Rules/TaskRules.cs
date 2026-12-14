using System.Management.Automation.Language;
using System.Text.RegularExpressions;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;
using T = PSDebugger.Core.Analysis.TaskContext;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Code that runs without an error message but does something else than the task asks for:
/// PSD2011 wrong cmdlet (services counted instead of processes, ...), PSD5016 wrong property (Used/Free,
/// CreationTime/LastWriteTime, Name/FullName as a path, threshold printed instead of the measured value),
/// PSD4009 -File/-Directory, PSD4010 missing -Recurse, PSD6022 time comparisons, PSD6018 contradicting task texts.
/// Every finding needs clear words in the script (comments, texts, variable names); otherwise nothing is reported.
/// </summary>
internal static class TaskRules
{
    private static readonly HashSet<string> ProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "notepad", "explorer", "chrome", "firefox", "msedge", "calc", "calculatorapp", "mspaint", "winword", "excel", "powerpnt", "outlook",
        "teams", "code", "cmd", "powershell", "pwsh", "taskmgr", "spoolsv", "svchost", "wordpad", "vlc", "spotify", "discord", "steam",
    };
    private static readonly HashSet<string> ServiceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "spooler", "wuauserv", "bits", "w32time", "audiosrv", "dhcp", "dnscache", "eventlog", "wsearch", "themes", "winrm", "termservice",
        "policyagent", "printnotify", "lanmanserver", "lanmanworkstation", "mpssvc", "windefend", "schedule", "netlogon", "sharedaccess",
    };
    private static readonly string[] PathCommands = { "Move-Item", "Copy-Item", "Remove-Item", "Rename-Item", "Get-Content", "Set-Content", "Add-Content", "Clear-Content", "Get-FileHash", "Invoke-Item", "Get-Item" };
    private static readonly string[] TimeProps = { "LastWriteTime", "CreationTime", "LastAccessTime", "StartTime", "TimeCreated", "TimeGenerated" };

    public static void Run(AnalysisContext ctx)
    {
        foreach (var cmd in Commands(ctx))
        {
            var name = CanonicalName(ctx, cmd);
            if (name == null || ctx.Functions.ContainsKey(cmd.GetCommandName() ?? "")) continue;
            WrongCmdlet(ctx, cmd, name);
            if (Is(name, "Get-ChildItem")) { FileOrDirectory(ctx, cmd); MissingRecurse(ctx, cmd); }
        }
        WrongProperty(ctx);
        TimeComparisons(ctx);
        Contradictions(ctx);
    }

    // ---------------------------------------------------------------- PSD2011 wrong cmdlet

    private static void WrongCmdlet(AnalysisContext ctx, CommandAst cmd, string name)
    {
        var head = cmd.CommandElements[0];
        var args = CommandArgs.Bind(cmd, ctx.Resolve(name));
        void Report(string variant, string correct, bool fix, bool suggestion, string? detail = null)
            => ctx.Report("PSD2011", head.Extent, A(("command", head.Extent.Text), ("correct", correct), ("variant", variant), ("detail", detail ?? "")),
                fix ? new[] { AnalysisContext.Replace(head.Extent, correct) } : null, suggestion: suggestion);

        bool onlyName = args.NamedArgs.All(a => Is(a.Name, "Name")) && args.PositionalCount <= 1 && !args.HasSplat;
        var input = InputProducer(ctx, cmd);

        if (Is(name, "Get-Service") || Is(name, "Get-Process"))
        {
            var around = ctx.Task.Around(cmd);
            bool proc = T.Has(around, T.Process), svc = T.Has(around, T.Service);
            if (Is(name, "Get-Service") && proc && !svc) Report("serviceForProcess", "Get-Process", onlyName, true);
            else if (Is(name, "Get-Process") && svc && !proc) Report("processForService", "Get-Service", onlyName, true);
            return;
        }
        if (Is(name, "Stop-Service", "Start-Service", "Restart-Service"))
        {
            var value = StaticString(ctx, args.Named("Name") ?? args.Positional(0));
            if (value != null && ProcessNames.Contains(value.Replace(".exe", "", StringComparison.OrdinalIgnoreCase)) && !ServiceNames.Contains(value) && Is(name, "Stop-Service"))
                Report("stopServiceForProcess", "Stop-Process", true, false, value);
            else if (input != null && Is(CanonicalName(ctx, input), "Get-Process") && Is(name, "Stop-Service"))
                Report("stopServiceForProcess", "Stop-Process", true, false, input.Extent.Text);
            return;
        }
        if (Is(name, "Stop-Process"))
        {
            var value = StaticString(ctx, args.Named("Name"));
            if (value != null && ServiceNames.Contains(value)) Report("stopProcessForService", "Stop-Service", true, false, value);
            else if (input != null && Is(CanonicalName(ctx, input), "Get-Service")) Report("stopProcessForService", "Stop-Service", true, false, input.Extent.Text);
            return;
        }
        if (Is(name, "Get-ItemProperty") && cmd.CommandElements.OfType<CommandParameterAst>().Any(cp => Is(cp.ParameterName, "Value", "Val", "Va")))
        {
            Report("getForSet", "Set-ItemProperty", true, false);
            return;
        }
        if (Is(name, "Set-ItemProperty") && !args.Has("Value") && cmd.Parent is PipelineAst { Parent: AssignmentStatementAst })
        {
            Report("setForGet", "Get-ItemProperty", true, false);
            return;
        }
        if (Is(name, "Get-Item") && LooksLikeFolderListing(ctx, cmd, args))
        {
            Report("getItemForChildren", "Get-ChildItem", true, true);
            return;
        }
        if (Is(name, "Get-Content") && cmd.CommandElements.OfType<CommandParameterAst>().Any(cp => Is(cp.ParameterName, "Format", "UFormat")))
        {
            Report("contentForDate", "Get-Date", true, false);
            return;
        }
        if (Is(name, "Get-Date") && args.Positional(0) is { } p0 && StaticString(ctx, p0) is { } pv
            && Regex.IsMatch(pv, @"\.(txt|log|csv|ps1|json|xml|ini)$", RegexOptions.IgnoreCase))
            Report("dateForContent", "Get-Content", true, false, pv);
    }

    /// <summary>The command whose objects are piped into <paramref name="cmd"/> (directly or through Where-Object/Sort-Object).</summary>
    private static CommandAst? InputProducer(AnalysisContext ctx, CommandAst cmd)
    {
        if (cmd.Parent is not PipelineAst p) return null;
        int idx = p.PipelineElements.IndexOf(cmd);
        for (int i = idx - 1; i >= 0; i--)
        {
            if (p.PipelineElements[i] is not CommandAst c) return null;
            var n = CanonicalName(ctx, c);
            if (Is(n, "Where-Object", "Sort-Object", "Out-GridView") || Is(n, "Select-Object") && !Flow.SelectsProperties(c)) continue;
            return c;
        }
        return null;
    }

    /// <summary>Get-Item C:\Temp (a folder, no wildcard) used like a list of its contents.</summary>
    private static bool LooksLikeFolderListing(AnalysisContext ctx, CommandAst cmd, CommandArgs args)
    {
        var pathExpr = args.Named("Path") ?? args.Named("LiteralPath") ?? args.Positional(0);
        var path = StaticString(ctx, pathExpr);
        if (path == null || path.IndexOfAny(new[] { '*', '?', '[' }) >= 0 || Regex.IsMatch(path, @"\.[A-Za-z0-9]{1,5}$") || Regex.IsMatch(path, @"^(HK\w+|Env|Cert|Registry)::?", RegexOptions.IgnoreCase))
            return false;
        // piped on to a filter / loop, or stored in a variable whose name says "files"
        if (cmd.Parent is PipelineAst p && p.PipelineElements.IndexOf(cmd) < p.PipelineElements.Count - 1
            && p.PipelineElements[p.PipelineElements.IndexOf(cmd) + 1] is CommandAst next && Is(CanonicalName(ctx, next), "Where-Object", "ForEach-Object", "Measure-Object", "Sort-Object"))
            return true;
        var v = T.AssignedVariable(cmd);
        return v != null && T.Has(T.SplitName(v), T.Files) && !T.Has(T.SplitName(v), T.Folders);
    }

    // ---------------------------------------------------------------- PSD4009 -File / -Directory, PSD4010 -Recurse

    private static readonly string[] FileOnlyMembers = { "Length", "DirectoryName", "IsReadOnly", "Directory", "OpenRead", "OpenText", "VersionInfo" };

    private static void FileOrDirectory(AnalysisContext ctx, CommandAst cmd)
    {
        var sw = cmd.CommandElements.OfType<CommandParameterAst>().FirstOrDefault(cp => cp.Argument == null
            && ("Directory".StartsWith(cp.ParameterName, StringComparison.OrdinalIgnoreCase) && cp.ParameterName.Length >= 2
                || Is(cp.ParameterName, "ad", "File", "af")));
        if (sw == null) return;
        bool dirSwitch = !Is(sw.ParameterName, "File", "af");
        var v = T.AssignedVariable(cmd);
        var vn = v != null ? T.SplitName(v) : "";
        if (dirSwitch)
        {
            // $ordner = Get-ChildItem -Directory: the name says folders – counting them with $ordner.Length is right
            if (vn.Length > 0 && T.Has(vn, T.Folders) && !T.Has(vn, T.Files)) return;
            // folders are used like files: .Length of ONE folder is empty, *.jpg filters, a variable named "dateien".
            // $ordner.Length / (Get-ChildItem -Directory).Length on the whole list is the number of folders (correct).
            var fileMember = ctx.Script.FindAll<MemberExpressionAst>().FirstOrDefault(m => m.Member is StringConstantExpressionAst sc && Is(sc.Value, FileOnlyMembers)
                && !(m.Parent is AssignmentStatementAst a && a.Left == m) && Flow.Producer(ctx, m.Expression) == cmd
                && !(Is(sc.Value, "Length") && IsWholeList(m.Expression)));
            var args = CommandArgs.Bind(cmd, ctx.Resolve("Get-ChildItem"));
            var filter = StaticString(ctx, args.Named("Filter") ?? args.Named("Include"));
            bool extFilter = filter != null && Regex.IsMatch(filter, @"^\*\.[A-Za-z0-9]{1,5}$");
            bool fileName = vn.Length > 0 && T.Has(vn, T.Files) && !T.Has(vn, T.Folders);
            if (fileMember == null && !extFilter && !fileName) return;
            var evidence = fileMember != null ? fileMember.Extent.Text : extFilter ? filter! : "$" + v;
            // a suggestion: perhaps the folders are wanted and only the member is wrong (folder sizes, …)
            ctx.Report("PSD4009", sw.Extent, A(("param", sw.Extent.Text), ("correct", "-File"), ("evidence", evidence),
                    ("variant", fileMember != null && fileMember.Member is StringConstantExpressionAst { Value: var mv } && Is(mv, "Length") ? "directoryLength" : "directoryForFiles")),
                new[] { AnalysisContext.Replace(sw.Extent, "-File") }, suggestion: true);
        }
        else if (vn.Length > 0 && T.Has(vn, T.Folders) && !T.Has(vn, T.Files))
        {
            ctx.Report("PSD4009", sw.Extent, A(("param", sw.Extent.Text), ("correct", "-Directory"), ("evidence", "$" + v), ("variant", "fileForFolders")),
                new[] { AnalysisContext.Replace(sw.Extent, "-Directory") }, suggestion: true);
        }
    }

    /// <summary>The expression is the whole result list ($ordner, (Get-ChildItem …)), not one element ($_, a foreach variable, $ordner[0]).</summary>
    private static bool IsWholeList(ExpressionAst e)
    {
        if (e is ParenExpressionAst or ArrayExpressionAst or SubExpressionAst) return true;
        if (e is not VariableExpressionAst v || Is(v.VariablePath.UserPath, "_", "PSItem")) return false;
        for (var a = v.Parent; a != null; a = a.Parent)
            if (a is ForEachStatementAst fe && Is(fe.Variable.VariablePath.UserPath, v.VariablePath.UserPath) && Flow.IsInside(v, fe.Body)) return false;
        return true;
    }

    private static void MissingRecurse(AnalysisContext ctx, CommandAst cmd)
    {
        if (cmd.CommandElements.OfType<CommandParameterAst>().Any(cp => cp.ParameterName.StartsWith("Rec", StringComparison.OrdinalIgnoreCase) || Is(cp.ParameterName, "Depth", "s"))) return;
        var local = ctx.Task.CommentsAbove((TaskContext.OuterStatement(cmd) ?? (Ast)cmd).Extent.StartLineNumber);
        bool asked = T.AsksForSubfolders(local)
                     || T.AsksForSubfolders(ctx.Task.Header) && !Commands(ctx).Any(c => Is(CanonicalName(ctx, c), "Get-ChildItem") && c.CommandElements.OfType<CommandParameterAst>().Any(cp => cp.ParameterName.StartsWith("Rec", StringComparison.OrdinalIgnoreCase)))
                        && Commands(ctx).Count(c => Is(CanonicalName(ctx, c), "Get-ChildItem")) == 1;
        if (!asked) return;
        var last = cmd.CommandElements[^1];
        ctx.Report("PSD4010", cmd.CommandElements[0].Extent, A(("command", cmd.CommandElements[0].Extent.Text)),
            new[] { AnalysisContext.Insert(last.Extent.EndOffset, " -Recurse") }, suggestion: true);
    }

    // ---------------------------------------------------------------- PSD5016 wrong property

    private static void WrongProperty(AnalysisContext ctx)
    {
        foreach (var m in ctx.Script.FindAll<MemberExpressionAst>())
        {
            if (m.Static || m.Member is not StringConstantExpressionAst member || m is InvokeMemberExpressionAst) continue;
            if (m.Parent is AssignmentStatementAst a && a.Left == m) continue;
            var prop = member.Value;
            var around = ctx.Task.Around(m);
            var ownerName = ctx.Types.OfExpression(m.Expression)?.Name ?? "";
            var producer = Flow.Producer(ctx, m.Expression);
            bool drive = ownerName.Contains("PSDriveInfo", StringComparison.Ordinal) || producer != null && Is(CanonicalName(ctx, producer), "Get-PSDrive");
            bool disk = ownerName.EndsWith("Win32_LogicalDisk", StringComparison.OrdinalIgnoreCase);
            bool free = T.Has(around, T.Free), used = T.Has(around, T.Used);

            if (drive && Is(prop, "Used") && free && !used) Swap(ctx, member, "Free", "usedForFree");
            else if (drive && Is(prop, "Free") && used && !free) Swap(ctx, member, "Used", "freeForUsed");
            else if (disk && Is(prop, "Size") && free && !used) Swap(ctx, member, "FreeSpace", "usedForFree");
            else if (Is(prop, "CreationTime", "LastWriteTime")) CheckTimeProperty(ctx, member, ctx.Task.Around(m));

            if (Is(prop, "Name")) NameAsPath(ctx, m, member);
        }
        // Sort-Object CreationTime / Where-Object LastWriteTime as a property name argument
        foreach (var cmd in Commands(ctx))
        {
            if (!Is(CanonicalName(ctx, cmd), "Sort-Object", "Where-Object", "Select-Object", "Group-Object")) continue;
            foreach (var sc in cmd.CommandElements.Skip(1).OfType<StringConstantExpressionAst>())
                if (Is(sc.Value, "CreationTime", "LastWriteTime")) CheckTimeProperty(ctx, sc, ctx.Task.Around(cmd));
        }
        ThresholdPrinted(ctx);
    }

    private static void CheckTimeProperty(AnalysisContext ctx, StringConstantExpressionAst member, string around)
    {
        // only the words right at the code count here: a file header often mentions both
        bool modified = T.Has(around, T.Modified), created = T.Has(around, T.Created);
        if (Is(member.Value, "CreationTime") && modified && !created) Swap(ctx, member, "LastWriteTime", "creationForModified");
        else if (Is(member.Value, "LastWriteTime") && created && !modified) Swap(ctx, member, "CreationTime", "modifiedForCreation");
    }

    private static void Swap(AnalysisContext ctx, StringConstantExpressionAst member, string correct, string variant)
    {
        var off = Flow.ValueOffset(member);
        ctx.Report("PSD5016", member.Extent, A(("property", member.Value), ("correct", correct), ("variant", variant)),
            off != null ? new[] { new TextEdit(off.Value, member.Value.Length, correct) } : null, suggestion: true);
    }

    /// <summary>Move-Item -Path $_.Name: the name alone is a path relative to the CURRENT folder, not to the folder that was listed.</summary>
    private static void NameAsPath(AnalysisContext ctx, MemberExpressionAst m, StringConstantExpressionAst member)
    {
        if (m.Parent is not CommandAst cmd && m.Parent is not CommandParameterAst) return;
        var command = m.Parent as CommandAst ?? (CommandAst)m.Parent.Parent;
        var name = CanonicalName(ctx, command);
        if (!Is(name, PathCommands)) return;
        var args = CommandArgs.Bind(command, ctx.Resolve(name!));
        var pathArg = args.Named("Path") ?? args.Named("LiteralPath") ?? args.Positional(0);
        if (pathArg != m) return;
        var producer = Flow.Producer(ctx, m.Expression);
        if (producer == null || !Is(CanonicalName(ctx, producer), "Get-ChildItem")) return;
        var pargs = CommandArgs.Bind(producer, ctx.Resolve("Get-ChildItem"));
        var src = pargs.Named("Path") ?? pargs.Named("LiteralPath") ?? pargs.Positional(0);
        var srcText = StaticString(ctx, src) ?? src?.Extent.Text;
        bool recurse = pargs.Has("Recurse");
        bool currentFolder = srcText == null || Regex.IsMatch(srcText, @"^(\.|\.\\|\./|\$pwd|\$\(Get-Location\))$", RegexOptions.IgnoreCase);
        if (currentFolder && !recurse) return;
        // Set-Location into the folder makes the name work
        if (Commands(ctx).Any(c => Is(CanonicalName(ctx, c), "Set-Location", "Push-Location"))) return;
        var off = Flow.ValueOffset(member);
        ctx.Report("PSD5016", member.Extent, A(("property", "Name"), ("correct", "FullName"), ("command", name!), ("source", TextUtil.Shorten(producer.Extent.Text, 60)),
                ("variant", "nameForPath")),
            off != null ? new[] { new TextEdit(off.Value, member.Value.Length, "FullName") } : null);
    }

    /// <summary>if ($cpuLoad -gt $threshold) { "CPU-Auslastung: $threshold %" } – the limit is printed instead of the measured value.</summary>
    private static void ThresholdPrinted(AnalysisContext ctx)
    {
        foreach (var ifs in ctx.Script.FindAll<IfStatementAst>())
        {
            foreach (var (cond, body) in ifs.Clauses)
            {
                if (cond is not PipelineAst { PipelineElements: [CommandExpressionAst { Expression: BinaryExpressionAst bin }] } || !IsRelational(bin.Operator)) continue;
                if (bin.Left is not VariableExpressionAst l || bin.Right is not VariableExpressionAst r) continue;
                var (measured, limit) = Roles(ctx, l, r);
                if (measured == null || limit == null) continue;
                foreach (var s in body.FindAll(x => x is ExpandableStringExpressionAst, true).Cast<ExpandableStringExpressionAst>())
                {
                    var vars = s.NestedExpressions.SelectMany(n => n.FindAll(x => x is VariableExpressionAst, true)).Cast<VariableExpressionAst>().ToList();
                    if (vars.Any(v => Is(v.VariablePath.UserPath, measured.VariablePath.UserPath))) continue;
                    var limitUse = vars.FirstOrDefault(v => Is(v.VariablePath.UserPath, limit.VariablePath.UserPath));
                    if (limitUse == null) continue;
                    // only the words, not the variable names ("$threshold" must not count as the word "threshold")
                    var words = s.NestedExpressions.Aggregate(s.Value, (t, n) => t.Replace(n.Extent.Text, " ", StringComparison.Ordinal));
                    // "CPU-Last über $Limit Prozent!", "exceeds $Max %": the text names the limit on purpose
                    if (Regex.IsMatch(words, @"schwell|grenz|limit|threshold|maximal|minimal|höchstens|mindestens|über|ueber|\bunter\b|unterschr|exceed|above|below|\bover\b|\bunder\b|more\s+than|less\s+than|mehr\s+als|weniger\s+als|größer|groesser|greater|höher|hoeher|higher|kleiner|niedriger|lower|>|<", RegexOptions.IgnoreCase)) continue;
                    if (!Regex.IsMatch(words, @"auslastung|load|verbrauch|usage|temperatur|aktuell|current|wert\b|value|beträgt|liegt\s+bei|cpu|speicher|memory", RegexOptions.IgnoreCase)) continue;
                    ctx.Report("PSD5016", limitUse.Extent, A(("property", limitUse.Extent.Text), ("correct", measured.Extent.Text), ("limit", limit.Extent.Text),
                            ("measured", measured.Extent.Text), ("variant", "thresholdForValue")),
                        limitUse.Extent.Text.StartsWith("$", StringComparison.Ordinal) && !limitUse.Extent.Text.StartsWith("${", StringComparison.Ordinal)
                            ? new[] { AnalysisContext.Replace(limitUse.Extent, measured.Extent.Text) } : null, suggestion: true);
                }
            }
        }
    }

    /// <summary>Which side of "$a -gt $b" is the measured value (assigned from a command) and which the limit (parameter / constant).</summary>
    private static (VariableExpressionAst? Measured, VariableExpressionAst? Limit) Roles(AnalysisContext ctx, VariableExpressionAst a, VariableExpressionAst b)
    {
        bool IsLimit(VariableExpressionAst v) => TypeInference.FindParameter(TypeInference.ScopeOf(v), v.VariablePath.UserPath) != null
            || Flow.Assignments(ctx.Script.Ast, v.VariablePath.UserPath) is [{ Right: CommandExpressionAst { Expression: ConstantExpressionAst } }];
        bool IsMeasured(VariableExpressionAst v) => Flow.Assignments(ctx.Script.Ast, v.VariablePath.UserPath)
            .Any(x => x.Right.Find(n => n is CommandAst or MemberExpressionAst or InvokeMemberExpressionAst, true) != null);
        if (IsMeasured(a) && IsLimit(b) && !IsLimit(a)) return (a, b);
        if (IsMeasured(b) && IsLimit(a) && !IsLimit(b)) return (b, a);
        return (null, null);
    }

    // ---------------------------------------------------------------- PSD6022 time comparisons

    private static void TimeComparisons(AnalysisContext ctx)
    {
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            if (!IsRelational(bin.Operator)) continue;
            bool leftTime = IsTimeProperty(bin.Left), rightTime = IsTimeProperty(bin.Right);
            if (leftTime == rightTime) continue;
            var other = leftTime ? bin.Right : bin.Left;
            var add = AddCall(ctx, other);
            if (add == null) continue;
            var (inv, amount, unit) = add.Value;
            // "file time > now - 1 h" means: newer than one hour
            bool greater = bin.Operator is TokenKind.Igt or TokenKind.Ige or TokenKind.Cgt or TokenKind.Cge;
            bool meansNewer = leftTime ? greater : !greater;
            var opExt = bin.ErrorPosition;
            string Flip(string op) => op.ToLowerInvariant() switch { "-lt" => "-gt", "-le" => "-ge", "-gt" => "-lt", "-ge" => "-le", _ => op };
            if (amount > 0)
            {
                // AddHours(1) lies in the future: no file was changed there
                var arg = inv.Arguments![0];
                ctx.Report("PSD6022", inv.Extent, A(("call", inv.Extent.Text), ("unit", unit), ("amount", amount.ToString()), ("variant", "future")),
                    new[] { AnalysisContext.Replace(arg.Extent, "-" + arg.Extent.Text.TrimStart('+')) });
                continue;
            }
            var around = ctx.Task.Around(bin);
            bool recent = T.Has(around, T.Recent), older = T.Has(around, T.Older);
            // "in den letzten 30 Tagen NICHT geändert": the wanted files are older than the window
            if (T.Has(around, T.NotModified)) { older = true; recent = false; }
            if (recent && !older && !meansNewer || older && !recent && meansNewer)
                ctx.Report("PSD6022", bin.Extent, A(("op", opExt.Text), ("correct", Flip(opExt.Text)), ("code", TextUtil.Shorten(bin.Extent.Text, 70)),
                        ("wanted", recent ? Loc("neuer", "newer") : Loc("älter", "older")), ("variant", "direction")),
                    new[] { new TextEdit(opExt.StartOffset, opExt.EndOffset - opExt.StartOffset, Flip(opExt.Text)) }, suggestion: true);
        }
    }

    private static string Loc(string de, string en) => Localization.Loc.Pick(de, en);

    private static bool IsTimeProperty(ExpressionAst e) => e is MemberExpressionAst { Member: StringConstantExpressionAst m } && Is(m.Value, TimeProps);

    /// <summary>(Get-Date).AddHours(-1), directly or through a variable assigned once.</summary>
    private static (InvokeMemberExpressionAst Call, long Amount, string Unit)? AddCall(AnalysisContext ctx, ExpressionAst e, int depth = 0)
    {
        if (depth > 2) return null;
        if (e is ParenExpressionAst { Pipeline: PipelineAst { PipelineElements: [CommandExpressionAst ce] } }) return AddCall(ctx, ce.Expression, depth + 1);
        if (e is VariableExpressionAst v && Flow.LastAssignment(ctx, v) is { Right: CommandExpressionAst rce }) return AddCall(ctx, rce.Expression, depth + 1);
        if (e is InvokeMemberExpressionAst { Member: StringConstantExpressionAst mn, Arguments: [var arg] } inv
            && Regex.IsMatch(mn.Value, "^Add(Hours|Minutes|Days|Seconds)$", RegexOptions.IgnoreCase)
            && Flow.Int(arg) is { } amount && inv.Expression.Extent.Text.Contains("Get-Date", StringComparison.OrdinalIgnoreCase))
            return (inv, amount, mn.Value[3..]);
        return null;
    }

    // ---------------------------------------------------------------- PSD6018 contradicting task texts

    private static readonly Regex Window = new(
        @"(letzte[nr]?|vergangene[nr]?|innerhalb\s+der\s+letzten|in\s+the\s+last|within\s+the\s+last|\blast)\s+(?<n>\d+|einer?|zwei|drei|vier|fünf|sechs|zwölf|24)?\s*(?<u>stunden?|minuten?|tagen?|tage|wochen?|hours?|minutes?|days?|weeks?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static long? Minutes(Match m)
    {
        var n = m.Groups["n"].Value.ToLowerInvariant();
        long count = n switch { "" or "ein" or "eine" or "einer" => 1, "zwei" => 2, "drei" => 3, "vier" => 4, "fünf" => 5, "sechs" => 6, "zwölf" => 12, _ => long.TryParse(n, out var x) ? x : 1 };
        if (count > 1_000_000) return null;   // not a time window
        var u = m.Groups["u"].Value.ToLowerInvariant();
        long factor = u.StartsWith("stund") || u.StartsWith("hour") ? 60 : u.StartsWith("min") ? 1 : u.StartsWith("tag") || u.StartsWith("day") ? 1440 : u.StartsWith("woch") || u.StartsWith("week") ? 10080 : 0;
        return factor == 0 ? null : count * factor;
    }

    private static string Describe(long minutes) => minutes % 1440 == 0 ? Loc($"{minutes / 1440} Tag(e)", $"{minutes / 1440} day(s)")
        : minutes % 60 == 0 ? Loc($"{minutes / 60} Stunde(n)", $"{minutes / 60} hour(s)") : Loc($"{minutes} Minute(n)", $"{minutes} minute(s)");

    private static void Contradictions(AnalysisContext ctx)
    {
        // time windows named in the comments ("Dateien der letzten Stunde" … Tipp: "AddHours(-24)")
        var stated = new List<(long Minutes, Token Comment, string Text)>();
        foreach (var t in ctx.Script.Tokens.Where(t => t.Kind == TokenKind.Comment))
            foreach (Match m in Window.Matches(t.Text))
                if (Minutes(m) is { } min) stated.Add((min, t, m.Value));
        foreach (var t in ctx.Script.Tokens.Where(t => t.Kind == TokenKind.Comment))
            foreach (Match m in Regex.Matches(t.Text, @"Add(Hours|Minutes|Days)\(\s*-?(\d+)\s*\)", RegexOptions.IgnoreCase))
            {
                // a number too large for a time window ("AddDays(-99999999999999999999)") is no window
                if (!long.TryParse(m.Groups[2].Value, out var n) || n > 1_000_000) continue;
                long min = m.Groups[1].Value.StartsWith("H", StringComparison.OrdinalIgnoreCase) ? n * 60 : m.Groups[1].Value.StartsWith("M", StringComparison.OrdinalIgnoreCase) ? n : n * 1440;
                stated.Add((min, t, m.Value));
            }
        var distinct = stated.Select(s => s.Minutes).Distinct().ToList();
        // windows the code really uses: (Get-Date).AddHours(-24), .AddDays(-7)
        var codeWindows = new HashSet<long>();
        foreach (var inv in ctx.Script.FindAll<InvokeMemberExpressionAst>())
        {
            if (inv.Member is not StringConstantExpressionAst cm || inv.Arguments is not [var ca] || Flow.Int(ca) is not { } cv || cv >= 0 || cv < -1_000_000) continue;
            long f = Is(cm.Value, "AddHours") ? 60 : Is(cm.Value, "AddMinutes") ? 1 : Is(cm.Value, "AddDays") ? 1440 : 0;
            if (f > 0 && inv.Expression.Extent.Text.Contains("Get-Date", StringComparison.OrdinalIgnoreCase)) codeWindows.Add(-cv * f);
        }
        // two parts of a task with two windows ("letzte 24 Stunden" … "letzte 7 Tage"), each used in the code: no contradiction
        if (distinct.Count >= 2 && !distinct.All(codeWindows.Contains))
        {
            var first = stated[0];
            var second = stated.First(s => s.Minutes != first.Minutes);
            ctx.Report("PSD6018", second.Comment.Extent, A(("a", first.Text.Trim()), ("b", second.Text.Trim()), ("aLine", first.Comment.Extent.StartLineNumber.ToString()),
                ("bLine", second.Comment.Extent.StartLineNumber.ToString()), ("variant", "timeWindow")));
        }
        else if (distinct.Count == 1)
        {
            // the code uses another window than the one the task names
            foreach (var inv in ctx.Script.FindAll<InvokeMemberExpressionAst>())
            {
                if (inv.Member is not StringConstantExpressionAst mn || inv.Arguments is not [var arg] || Flow.Int(arg) is not { } amount || amount >= 0) continue;
                long factor = Is(mn.Value, "AddHours") ? 60 : Is(mn.Value, "AddMinutes") ? 1 : Is(mn.Value, "AddDays") ? 1440 : 0;
                if (factor == 0 || !inv.Expression.Extent.Text.Contains("Get-Date", StringComparison.OrdinalIgnoreCase)) continue;
                long code = -amount * factor;
                if (code == distinct[0]) continue;
                bool exact = distinct[0] % factor == 0;
                ctx.Report("PSD6018", inv.Extent, A(("a", stated[0].Text.Trim()), ("b", inv.Extent.Text), ("stated", Describe(distinct[0])), ("code", Describe(code)), ("variant", "codeWindow")),
                    exact ? new[] { AnalysisContext.Replace(arg.Extent, "-" + distinct[0] / factor) } : null, suggestion: true);
            }
        }

        // timestamp examples with different shapes: 20251231_235959 vs. 20251231-235959
        var shapes = new List<(string Shape, Token Comment, string Text)>();
        foreach (var t in ctx.Script.Tokens.Where(t => t.Kind == TokenKind.Comment))
        {
            foreach (Match m in Regex.Matches(t.Text, @"(?<![\d])\d{8}[_\-.]?\d{6}(?!\d)")) shapes.Add((Regex.Replace(m.Value, @"\d", "9"), t, m.Value));
            foreach (Match m in Regex.Matches(t.Text, @"yyyyMMdd[_\-.]?HHmmss")) shapes.Add((Regex.Replace(Regex.Replace(m.Value, "[yMdHms]", "9"), "9+", x => x.Value), t, m.Value));
        }
        var distinctShapes = shapes.Select(s => s.Shape).Distinct().ToList();
        if (distinctShapes.Count >= 2)
        {
            var a = shapes[0];
            var b = shapes.First(s => s.Shape != a.Shape);
            ctx.Report("PSD6018", b.Comment.Extent, A(("a", a.Text), ("b", b.Text), ("aLine", a.Comment.Extent.StartLineNumber.ToString()),
                ("bLine", b.Comment.Extent.StartLineNumber.ToString()), ("variant", "format")));
        }
    }
}
