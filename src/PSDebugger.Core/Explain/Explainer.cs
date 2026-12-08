using System.Globalization;
using System.Management.Automation.Language;
using System.Text;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Parsing;

namespace PSDebugger.Core.Explain;

public enum ExplainLevel { Beginner, Intermediate, Technical }

public sealed class ExplanationItem
{
    public int Line { get; init; }
    public int EndLine { get; init; }
    public int Depth { get; init; }
    public string Kind { get; init; } = "";
    public string Code { get; init; } = "";
    public string Text { get; init; } = "";
}

public sealed class ScriptExplanation
{
    public ExplainLevel Level { get; init; }
    public string Summary { get; set; } = "";
    public List<ExplanationItem> Items { get; } = new();

    public string ToText()
    {
        var sb = new StringBuilder();
        if (Summary.Length > 0) sb.AppendLine(Summary).AppendLine();
        foreach (var i in Items)
        {
            var indent = new string(' ', i.Depth * 2);
            var lines = i.Line == i.EndLine ? Loc.Pick($"Zeile {i.Line}", $"Line {i.Line}") : Loc.Pick($"Zeilen {i.Line}–{i.EndLine}", $"Lines {i.Line}–{i.EndLine}");
            sb.Append(indent).Append(lines).Append(": ").AppendLine(TextUtil.Shorten(i.Code, 100));
            foreach (var l in i.Text.Split('\n')) sb.Append(indent).Append("   ").AppendLine(l);
        }
        return sb.ToString();
    }
}

/// <summary>
/// "Explain Script" mode: describes what each statement does, derived from the AST and the
/// knowledge base — in plain German (default) or English, on three levels of detail.
/// Nothing is executed.
/// </summary>
public sealed class Explainer
{
    private readonly AnalysisContext _ctx;
    private readonly ExplainLevel _level;
    private readonly ScriptExplanation _result;
    private bool B => _level == ExplainLevel.Beginner;
    private bool T => _level == ExplainLevel.Technical;

    private Explainer(AnalysisContext ctx, ExplainLevel level)
    {
        _ctx = ctx;
        _level = level;
        _result = new ScriptExplanation { Level = level };
    }

    public static ScriptExplanation Explain(string text, ExplainLevel level = ExplainLevel.Beginner, string? filePath = null)
    {
        var script = ParsedScript.Parse(text, filePath);
        var ctx = new AnalysisContext(script, CommandDatabase.Default, KnowledgeBase.Default, new AnalysisOptions());
        var e = new Explainer(ctx, level);
        e.Run();
        return e._result;
    }

    /// <summary>A condition such as "$_.Name -like '*pool*'" in plain words (for the pipeline visualizer).</summary>
    public static string DescribeCondition(string conditionText, ExplainLevel level = ExplainLevel.Beginner)
    {
        var script = ParsedScript.Parse(conditionText);
        var ctx = new AnalysisContext(script, CommandDatabase.Default, KnowledgeBase.Default, new AnalysisOptions());
        var e = new Explainer(ctx, level);
        return script.Ast.EndBlock?.Statements.FirstOrDefault() is PipelineBaseAst p ? e.Condition(p) : conditionText;
    }

    /// <summary>Explains a single command line (CLI "explain command").</summary>
    public static ScriptExplanation ExplainCommand(string commandLine, ExplainLevel level = ExplainLevel.Beginner) => Explain(commandLine, level);

    private static string P(string de, string en) => Loc.Pick(de, en);

    private void Run()
    {
        var ast = _ctx.Script.Ast;
        var functions = _ctx.FunctionAsts.Count;
        var statements = ast.EndBlock?.Statements.Count ?? 0;
        var sb = new StringBuilder();
        if (_ctx.Script.Errors.Length > 0)
            sb.Append(P($"Achtung: Das Skript enthält {_ctx.Script.Errors.Length} Syntaxfehler. Die Erklärung kann deshalb unvollständig sein. ",
                $"Warning: the script contains {_ctx.Script.Errors.Length} syntax error(s), so the explanation may be incomplete. "));
        if (ast.ParamBlock != null)
            sb.Append(P($"Das Skript nimmt {ast.ParamBlock.Parameters.Count} Parameter entgegen. ", $"The script takes {ast.ParamBlock.Parameters.Count} parameter(s). "));
        if (functions > 0) sb.Append(P($"Es definiert {functions} Funktion(en). ", $"It defines {functions} function(s). "));
        var cmds = ast.FindAll(a => a is CommandAst, true).Cast<CommandAst>().Select(c => c.GetCommandName()).Where(n => n != null)
            .Select(n => _ctx.CanonicalName(n!)).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToList();
        if (cmds.Count > 0) sb.Append(P("Verwendete Befehle: ", "Commands used: ")).Append(string.Join(", ", cmds)).Append('.');
        _result.Summary = sb.ToString().Trim();

        if (ast.ParamBlock != null) ExplainParamBlock(ast.ParamBlock, 0);
        if (ast.BeginBlock != null) ExplainBlock(ast.BeginBlock.Statements, 0);
        if (ast.ProcessBlock != null) ExplainBlock(ast.ProcessBlock.Statements, 0);
        if (ast.EndBlock != null) ExplainBlock(ast.EndBlock.Statements, 0);
    }

    private void Add(Ast node, int depth, string kind, string text, string? code = null)
    {
        var firstLine = node.Extent.Text.Split('\n')[0].TrimEnd('\r');
        _result.Items.Add(new ExplanationItem
        {
            Line = node.Extent.StartLineNumber,
            EndLine = node.Extent.EndLineNumber,
            Depth = depth,
            Kind = kind,
            Code = code ?? firstLine.Trim(),
            Text = text.Trim()
        });
    }

    private void ExplainBlock(IEnumerable<StatementAst> statements, int depth)
    {
        foreach (var st in statements) ExplainStatement(st, depth);
    }

    private void ExplainParamBlock(ParamBlockAst pb, int depth)
    {
        var sb = new StringBuilder();
        sb.Append(B ? P("Hier werden die Parameter festgelegt – Werte, die man beim Aufruf mitgeben kann:", "This defines the parameters – values you can pass when calling it:")
                    : P("param-Block (Parameterdeklaration):", "param block (parameter declaration):"));
        foreach (var p in pb.Parameters)
        {
            var name = p.Name.VariablePath.UserPath;
            var type = p.Attributes.OfType<TypeConstraintAst>().FirstOrDefault()?.TypeName.Name;
            sb.Append("\n• -").Append(name);
            if (type != null) sb.Append(" (").Append(TypeWord(type)).Append(')');
            if (p.DefaultValue != null) sb.Append(P(", Standardwert ", ", default ")).Append(p.DefaultValue.Extent.Text);
            if (p.Attributes.OfType<AttributeAst>().Any(a => a.TypeName.Name.Equals("Parameter", StringComparison.OrdinalIgnoreCase) && a.NamedArguments.Any(n => n.ArgumentName.Equals("Mandatory", StringComparison.OrdinalIgnoreCase))))
                sb.Append(P(", Pflichtangabe", ", mandatory"));
        }
        if (B && pb.Parameters.Count > 0)
        {
            var first = pb.Parameters[0];
            sb.Append('\n').Append(P("Aufruf-Beispiel: ", "Example call: ")).Append(".\\Skript.ps1 -").Append(first.Name.VariablePath.UserPath).Append(" <Wert>");
        }
        if (T && pb.Attributes.Any(a => a.TypeName.Name.Equals("CmdletBinding", StringComparison.OrdinalIgnoreCase)))
            sb.Append('\n').Append(P("[CmdletBinding()] macht daraus ein \"Advanced Script\": Common Parameters wie -Verbose und -ErrorAction werden unterstützt.",
                "[CmdletBinding()] makes it an advanced script: common parameters such as -Verbose and -ErrorAction are supported."));
        Add(pb, depth, "param", sb.ToString(), "param(...)");
    }

    private void ExplainStatement(StatementAst st, int depth)
    {
        switch (st)
        {
            case FunctionDefinitionAst f:
            {
                var text = P($"Definiert die Funktion \"{f.Name}\". Der Code darin läuft erst, wenn die Funktion später aufgerufen wird.",
                    $"Defines the function \"{f.Name}\". Its code only runs when the function is called later.");
                if (T) text += P($"\nDie Funktion bekommt einen eigenen Variablen-Bereich (Scope); Variablen darin sind außerhalb nicht sichtbar.",
                    "\nThe function gets its own variable scope; variables created inside are not visible outside.");
                var calls = _ctx.Script.FindAll<CommandAst>().Count(c => string.Equals(c.GetCommandName(), f.Name, StringComparison.OrdinalIgnoreCase));
                if (calls > 0) text += P($"\nSie wird im Skript {calls}-mal aufgerufen.", $"\nIt is called {calls} time(s) in the script.");
                Add(f, depth, "function", text);
                if (f.Body.ParamBlock != null) ExplainParamBlock(f.Body.ParamBlock, depth + 1);
                if (f.Body.BeginBlock != null) ExplainBlock(f.Body.BeginBlock.Statements, depth + 1);
                if (f.Body.ProcessBlock != null) ExplainBlock(f.Body.ProcessBlock.Statements, depth + 1);
                if (f.Body.EndBlock != null) ExplainBlock(f.Body.EndBlock.Statements, depth + 1);
                break;
            }
            case IfStatementAst ifs:
            {
                var sb = new StringBuilder();
                for (int i = 0; i < ifs.Clauses.Count; i++)
                {
                    var cond = Condition(ifs.Clauses[i].Item1);
                    sb.Append(i == 0 ? P("Prüft, ob ", "Checks whether ") : P("\nSonst wird geprüft (elseif), ob ", "\nOtherwise (elseif) it checks whether "))
                      .Append(cond).Append(P(". Wenn ja, läuft der Block darunter", ". If so, the block below runs"));
                    sb.Append(i == 0 ? P(" – und alle weiteren Zweige werden übersprungen.", " – and all other branches are skipped.") : ".");
                }
                if (ifs.ElseClause != null) sb.Append(P("\nTrifft nichts davon zu, läuft der else-Block.", "\nIf none of these is true, the else block runs."));
                else if (B) sb.Append(P("\nEs gibt keinen else-Block: Trifft die Bedingung nicht zu, passiert hier nichts.", "\nThere is no else block: if the condition is false, nothing happens here."));
                Add(ifs, depth, "if", sb.ToString());
                foreach (var c in ifs.Clauses) ExplainBlock(c.Item2.Statements, depth + 1);
                if (ifs.ElseClause != null) ExplainBlock(ifs.ElseClause.Statements, depth + 1);
                break;
            }
            case ForStatementAst fr:
            {
                var init = fr.Initializer?.Extent.Text ?? "";
                var cond = fr.Condition != null ? Condition(fr.Condition) : P("(keine Bedingung – endlos)", "(no condition – endless)");
                var iter = fr.Iterator?.Extent.Text ?? "";
                var text = P($"Zählschleife (for): Zuerst wird einmal {Code(init)} ausgeführt. Vor jedem Durchlauf wird geprüft, ob {cond}. Solange das stimmt, läuft der Block; nach jedem Durchlauf wird {Code(iter)} ausgeführt.",
                    $"Counting loop (for): first {Code(init)} runs once. Before each pass it checks whether {cond}. While that is true the block runs; after each pass {Code(iter)} runs.");
                if (B && iter.Contains("++")) text += P("\n++ bedeutet: um 1 erhöhen.", "\n++ means: increase by 1.");
                if (B && fr.Body.Find(a => a is IndexExpressionAst, true) != null)
                    text += P("\nMit [$i] wird das Element an Position $i geholt – die Zählung beginnt bei 0.", "\n[$i] gets the element at position $i – counting starts at 0.");
                Add(fr, depth, "for", text);
                ExplainBlock(fr.Body.Statements, depth + 1);
                break;
            }
            case ForEachStatementAst fe:
            {
                var text = P($"foreach-Schleife: Für jedes Element in {Expr(fe.Condition)} wird der Block einmal ausgeführt; das aktuelle Element steht dabei in ${fe.Variable.VariablePath.UserPath}.",
                    $"foreach loop: the block runs once for each element in {Expr(fe.Condition)}; the current element is in ${fe.Variable.VariablePath.UserPath}.");
                if (_ctx.Options.SchoolMode && B) text += P("\n(Im Unterricht wird oft die for-Schleife mit Index verwendet – beide führen zum selben Ergebnis.)", "\n(In class the indexed for loop is often used – both give the same result.)");
                Add(fe, depth, "foreach", text);
                ExplainBlock(fe.Body.Statements, depth + 1);
                break;
            }
            case WhileStatementAst w:
            {
                var cond = Condition(w.Condition);
                var text = P($"while-Schleife: Solange {cond}, wird der Block wiederholt. Die Bedingung wird VOR jedem Durchlauf geprüft – ist sie gleich zu Beginn falsch, läuft der Block kein einziges Mal.",
                    $"while loop: the block repeats as long as {cond}. The condition is checked BEFORE each pass – if it is false at the start, the block never runs.");
                if (IsTrue(w.Condition)) text = P("Endlosschleife: while ($true) läuft immer weiter, bis das Skript mit Strg+C (bzw. dem Stopp-Knopf), break, return oder exit beendet wird.",
                    "Endless loop: while ($true) keeps running until the script is stopped with Ctrl+C (or the stop button), break, return or exit.");
                Add(w, depth, "while", text);
                ExplainBlock(w.Body.Statements, depth + 1);
                break;
            }
            case DoWhileStatementAst dw:
                Add(dw, depth, "do", P($"do-while-Schleife: Der Block läuft mindestens einmal; danach wird er wiederholt, solange {Condition(dw.Condition)}.",
                    $"do-while loop: the block runs at least once; then it repeats as long as {Condition(dw.Condition)}."));
                ExplainBlock(dw.Body.Statements, depth + 1);
                break;
            case DoUntilStatementAst du:
                Add(du, depth, "do", P($"do-until-Schleife: Der Block läuft mindestens einmal; danach wird er wiederholt, BIS {Condition(du.Condition)}.",
                    $"do-until loop: the block runs at least once; then it repeats UNTIL {Condition(du.Condition)}."));
                ExplainBlock(du.Body.Statements, depth + 1);
                break;
            case SwitchStatementAst sw:
                Add(sw, depth, "switch", P($"switch: Vergleicht {Expr(sw.Condition)} nacheinander mit {sw.Clauses.Count} Fällen und führt den Block jedes passenden Falls aus" + (sw.Default != null ? "; passt keiner, läuft default." : "."),
                    $"switch: compares {Expr(sw.Condition)} with {sw.Clauses.Count} cases in turn and runs the block of every matching case" + (sw.Default != null ? "; if none matches, default runs." : ".")));
                foreach (var c in sw.Clauses) ExplainBlock(c.Item2.Statements, depth + 1);
                if (sw.Default != null) ExplainBlock(sw.Default.Statements, depth + 1);
                break;
            case TryStatementAst tr:
                Add(tr, depth, "try", P("try/catch: Die Befehle im try-Block werden ausgeführt. Tritt dabei ein (abbrechender) Fehler auf, springt PowerShell in den catch-Block; $_ enthält dort den Fehler." +
                        (tr.Finally != null ? " Der finally-Block läuft in jedem Fall." : "") + (B ? "\nTipp: Viele Cmdlet-Fehler brechen nicht ab – mit -ErrorAction Stop landen auch sie im catch-Block." : ""),
                    "try/catch: the commands in the try block run. If a (terminating) error occurs, PowerShell jumps to the catch block; $_ holds the error there." +
                        (tr.Finally != null ? " The finally block always runs." : "") + (B ? "\nTip: many cmdlet errors are non-terminating – with -ErrorAction Stop they also reach the catch block." : "")));
                ExplainBlock(tr.Body.Statements, depth + 1);
                foreach (var c in tr.CatchClauses) ExplainBlock(c.Body.Statements, depth + 1);
                if (tr.Finally != null) ExplainBlock(tr.Finally.Statements, depth + 1);
                break;
            case ReturnStatementAst r:
                Add(r, depth, "return", r.Pipeline != null
                    ? P($"return: Gibt {Expr(r.Pipeline)} zurück und beendet die Funktion (bzw. das Skript) sofort.", $"return: returns {Expr(r.Pipeline)} and ends the function (or script) immediately.")
                    : P("return: Beendet die Funktion (bzw. das Skript) sofort. Code danach im selben Block wird nicht mehr ausgeführt.", "return: ends the function (or script) immediately. Code after it in the same block does not run."));
                break;
            case ExitStatementAst ex:
                Add(ex, depth, "exit", P("exit: Beendet das GANZE Skript sofort" + (ex.Pipeline != null ? $" mit dem Exit-Code {ex.Pipeline.Extent.Text}" : "") + ".",
                    "exit: ends the WHOLE script immediately" + (ex.Pipeline != null ? $" with exit code {ex.Pipeline.Extent.Text}" : "") + "."));
                break;
            case BreakStatementAst br:
                Add(br, depth, "break", P("break: Verlässt die aktuelle Schleife (bzw. den switch) sofort.", "break: leaves the current loop (or switch) immediately."));
                break;
            case ContinueStatementAst co:
                Add(co, depth, "continue", P("continue: Springt sofort zum nächsten Schleifendurchlauf.", "continue: jumps to the next loop pass immediately."));
                break;
            case ThrowStatementAst th:
                Add(th, depth, "throw", P("throw: Löst absichtlich einen Fehler aus. Ohne try/catch bricht das Skript hier ab.", "throw: raises an error on purpose. Without try/catch the script stops here."));
                break;
            case AssignmentStatementAst asg:
                Add(asg, depth, "assignment", Assignment(asg));
                break;
            case PipelineAst p:
                Add(p, depth, p.PipelineElements.Count > 1 ? "pipeline" : "command", Pipeline(p, null));
                break;
            default:
                if (T) Add(st, depth, "other", P($"Anweisung vom Typ {st.GetType().Name}.", $"Statement of type {st.GetType().Name}."));
                break;
        }
    }

    // ------------------------------------------------------------------ pieces

    private string Assignment(AssignmentStatementAst asg)
    {
        var target = asg.Left.Extent.Text;
        string op = asg.Operator switch
        {
            TokenKind.PlusEquals => P("addiert/hängt an", "adds/appends"),
            TokenKind.MinusEquals => P("subtrahiert", "subtracts"),
            _ => ""
        };
        if (op.Length > 0)
            return P($"{target} {op} {Expr(asg.Right)} (Kurzform von {target} = {target} {(asg.Operator == TokenKind.PlusEquals ? "+" : "-")} …).",
                $"{target} {op} {Expr(asg.Right)} (short for {target} = {target} {(asg.Operator == TokenKind.PlusEquals ? "+" : "-")} …).");
        string rhs = asg.Right is PipelineAst p && p.PipelineElements.Any(e => e is CommandAst) ? Pipeline(p, target) : Expr(asg.Right);
        var sb = new StringBuilder();
        if (asg.Right is PipelineAst pp && pp.PipelineElements.Any(e => e is CommandAst))
            sb.Append(rhs).Append(P($"\nDas Ergebnis wird in der Variable {target} gespeichert (es wird dabei nichts angezeigt).", $"\nThe result is stored in the variable {target} (nothing is displayed)."));
        else
            sb.Append(P($"Speichert in der Variable {target}: {rhs}", $"Stores in the variable {target}: {rhs}"));
        if (asg.Left is ConvertExpressionAst conv)
            sb.Append(P($"\n[{conv.Type.TypeName.Name}] davor legt fest, dass die Variable immer diesen Typ hat ({TypeWord(conv.Type.TypeName.Name)}).",
                $"\n[{conv.Type.TypeName.Name}] in front fixes the variable's type ({TypeWord(conv.Type.TypeName.Name)})."));
        if (!B && _ctx.Types.OfStatement(asg.Right) is { } t && t.Name.Length > 0)
            sb.Append(P($"\nTyp der gespeicherten Objekte: {t.DisplayName}.", $"\nType of the stored objects: {t.DisplayName}."));
        return sb.ToString();
    }

    private string Pipeline(PipelineAst p, string? assignedTo)
    {
        var sb = new StringBuilder();
        var els = p.PipelineElements;
        if (els.Count == 1)
        {
            if (els[0] is CommandAst c) return Command(c, null, assignedTo == null);
            if (els[0] is CommandExpressionAst ce)
            {
                var t = _ctx.Types.OfExpression(ce.Expression);
                return P($"Gibt {Expr(ce.Expression)} aus.", $"Outputs {Expr(ce.Expression)}.") +
                       (assignedTo == null && ce.Expression is VariableExpressionAst ? P(" Steht eine Variable allein in einer Zeile, wird ihr Inhalt angezeigt (bzw. an den Aufrufer zurückgegeben).", " A variable alone on a line shows its content (or returns it to the caller).") : "") +
                       (!B && t != null ? P($" (Typ: {t.DisplayName})", $" (type: {t.DisplayName})") : "");
            }
        }
        sb.Append(B ? P($"Pipeline mit {els.Count} Schritten: Die Objekte wandern mit | von links nach rechts von einem Befehl zum nächsten.",
                        $"Pipeline with {els.Count} steps: objects travel with | from left to right from one command to the next.")
                    : P($"Pipeline ({els.Count} Stufen):", $"Pipeline ({els.Count} stages):"));
        for (int i = 0; i < els.Count; i++)
        {
            sb.Append("\n  ").Append(i + 1).Append(") ");
            InferredType? input = i > 0 ? _ctx.Types.OfPipeline(p, i) : null;
            if (els[i] is CommandAst c) sb.Append(Command(c, input, false));
            else if (els[i] is CommandExpressionAst ce) sb.Append(P($"{Expr(ce.Expression)} wird in die Pipeline gegeben.", $"{Expr(ce.Expression)} is sent into the pipeline."));
            if (!B)
            {
                var outT = _ctx.Types.OfPipeline(p, i + 1);
                if (outT != null) sb.Append(P($" → Ausgabe: {outT.DisplayName}", $" → output: {outT.DisplayName}"));
            }
        }
        if (assignedTo == null && els[^1] is CommandAst last && !IsOutputCommand(last))
            sb.Append(P("\nDas Endergebnis wird angezeigt.", "\nThe final result is displayed."));
        return sb.ToString();
    }

    private bool IsOutputCommand(CommandAst c) => c.GetCommandName() is { } n &&
        (n.StartsWith("Out-", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Write-", StringComparison.OrdinalIgnoreCase) || n.StartsWith("Format-", StringComparison.OrdinalIgnoreCase));

    private string Command(CommandAst c, InferredType? input, bool standalone)
    {
        var raw = c.GetCommandName();
        if (raw == null) return P($"Ruft {c.CommandElements[0].Extent.Text} auf (der Befehlsname wird erst zur Laufzeit bestimmt).", $"Calls {c.CommandElements[0].Extent.Text} (the command name is determined at run time).");
        var name = _ctx.CanonicalName(raw);
        var sb = new StringBuilder();
        if (_ctx.FunctionAsts.ContainsKey(raw))
        {
            sb.Append(P($"Ruft die eigene Funktion \"{raw}\" auf (definiert in Zeile {_ctx.FunctionAsts[raw].Extent.StartLineNumber}).",
                $"Calls the script's own function \"{raw}\" (defined on line {_ctx.FunctionAsts[raw].Extent.StartLineNumber})."));
        }
        else
        {
            var help = _ctx.Kb.GetCommand(name);
            var meta = _ctx.Resolve(raw);
            if (!name.Equals(raw, StringComparison.OrdinalIgnoreCase))
                sb.Append(P($"{raw} ist ein Alias (Kurzname) für {name}. ", $"{raw} is an alias (short name) for {name}. "));
            sb.Append(name).Append(": ");
            if (help != null) sb.Append(help.Summary.Get(Loc.Language));
            else if (meta?.Synopsis is { Length: > 0 } syn) sb.Append(syn);
            else if (raw.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase) || raw.Contains('\\')) sb.Append(P("Startet ein anderes Skript bzw. Programm.", "Runs another script or program."));
            else sb.Append(P("(Dieser Befehl ist im Nachschlagewerk nicht enthalten.)", "(This command is not in the reference.)"));
            if (input != null && !B) sb.Append(P($" Eingabe: {input.DisplayName}-Objekte.", $" Input: {input.DisplayName} objects."));

            // parameters
            var args = CommandArgs.Bind(c, meta);
            foreach (var a in args.NamedArgs)
            {
                var pname = a.Param?.Name ?? a.Ast.ParameterName;
                sb.Append("\n     -").Append(pname);
                if (a.Value != null) sb.Append(' ').Append(TextUtil.Shorten(a.Value.Extent.Text, 50));
                if (help != null && help.Parameters.TryGetValue(pname, out var pd)) sb.Append(": ").Append(pd.Get(Loc.Language));
                else if (a.Param?.Description is { Length: > 0 } d && !B) sb.Append(": ").Append(TextUtil.Shorten(d, 160));
                if (T && a.Param != null && !a.Param.Name.Equals(a.Ast.ParameterName, StringComparison.OrdinalIgnoreCase))
                    sb.Append(P($" (geschrieben als -{a.Ast.ParameterName}; PowerShell ergänzt Abkürzungen/Aliasse)", $" (written as -{a.Ast.ParameterName}; PowerShell resolves abbreviations/aliases)"));
            }
            if (args.PositionalCount > 0 && meta?.Parameters != null)
            {
                var pos = meta.Parameters.Where(p => p.Positions.Count > 0 && !args.NamedArgs.Any(n => n.Param?.Name == p.Name))
                    .SelectMany(p => p.Positions.Select(x => (x, p.Name))).GroupBy(x => x.x).OrderBy(g => g.Key).ToList();
                for (int i = 0; i < args.PositionalCount; i++)
                {
                    var val = args.Positional(i)!;
                    var pn = i < pos.Count && pos[i].Select(x => x.Name).Distinct().Count() == 1 ? pos[i].First().Name : null;
                    sb.Append("\n     ").Append(TextUtil.Shorten(val.Extent.Text, 50));
                    if (pn != null)
                    {
                        sb.Append(P($" → wird automatisch an -{pn} übergeben (Position {i})", $" → bound to -{pn} by position ({i})"));
                        if (help != null && help.Parameters.TryGetValue(pn, out var pd)) sb.Append(": ").Append(pd.Get(Loc.Language));
                    }
                    else if (val is ScriptBlockExpressionAst sbe)
                    {
                        sb.Append(P(" → Skriptblock, der für jedes Objekt ausgeführt wird", " → script block run for every object"));
                        if (B && Analysis.Rules.RuleHelpers.UsesDollarUnderscore(sbe))
                            sb.Append(P(" ($_ ist das aktuelle Objekt)", " ($_ is the current object)"));
                    }
                }
            }
            if (help?.SupportsWhatIf == true && !args.Has("WhatIf") && help.SideEffects is not ("none" or "") && B)
                sb.Append(P("\n     Tipp: Mit -WhatIf kannst du gefahrlos testen, was passieren würde.", "\n     Tip: with -WhatIf you can safely test what would happen."));
            if (help?.RequiresAdmin is "yes" && !B)
                sb.Append(P("\n     Benötigt Administratorrechte.", "\n     Requires administrator rights."));
            if (help?.Output is { } output && !B && standalone && output.Get(Loc.Language).Length > 0)
                sb.Append(P("\n     Ausgabe: ", "\n     Output: ")).Append(output.Get(Loc.Language));
        }
        return sb.ToString();
    }

    private static string Code(string code) => "\"" + TextUtil.Shorten(code.Trim(), 60) + "\"";

    private bool IsTrue(PipelineBaseAst cond) => (cond as PipelineAst)?.GetPureExpression() is VariableExpressionAst v && v.VariablePath.UserPath.Equals("true", StringComparison.OrdinalIgnoreCase);

    private string Condition(PipelineBaseAst cond)
    {
        if (cond is PipelineAst p && p.GetPureExpression() is { } e)
        {
            var x = e is ParenExpressionAst pe && pe.Pipeline is PipelineAst inner && inner.GetPureExpression() is { } ie ? ie : e;
            if (x is BinaryExpressionAst || x is UnaryExpressionAst { TokenKind: TokenKind.Not or TokenKind.Exclaim }) return Expr(x);
            return P($"{Expr(x)} als wahr gilt (also nicht $false, 0, leer oder $null ist)", $"{Expr(x)} counts as true (not $false, 0, empty or $null)");
        }
        if (cond is PipelineAst pc && pc.PipelineElements.Count == 1 && pc.PipelineElements[0] is CommandAst c)
            return P($"der Befehl {c.GetCommandName()} ein Ergebnis liefert, das als \"wahr\" gilt", $"the command {c.GetCommandName()} returns a result that counts as true");
        return Code(cond.Extent.Text);
    }

    private string Expr(Ast? e)
    {
        switch (e)
        {
            case null: return "";
            case PipelineAst p when p.GetPureExpression() is { } pe: return Expr(pe);
            case PipelineAst p when p.PipelineElements.Count == 1 && p.PipelineElements[0] is CommandAst pc:
                return P($"das Ergebnis von {TextUtil.Shorten(pc.Extent.Text, 60)}", $"the result of {TextUtil.Shorten(pc.Extent.Text, 60)}");
            case PipelineAst p: return Code(p.Extent.Text);
            case CommandExpressionAst ce: return Expr(ce.Expression);
            case ParenExpressionAst pa: return Expr(pa.Pipeline);
            case VariableExpressionAst v:
            {
                var n = v.VariablePath.UserPath;
                if (n.Equals("true", StringComparison.OrdinalIgnoreCase)) return "$true (" + P("wahr", "true") + ")";
                if (n.Equals("false", StringComparison.OrdinalIgnoreCase)) return "$false (" + P("falsch", "false") + ")";
                if (n.Equals("null", StringComparison.OrdinalIgnoreCase)) return "$null (" + P("leer/nichts", "nothing") + ")";
                if (n is "_" or "PSItem") return P("$_ (das aktuelle Objekt)", "$_ (the current object)");
                if (n.Equals("PSScriptRoot", StringComparison.OrdinalIgnoreCase)) return P("$PSScriptRoot (Ordner des Skripts)", "$PSScriptRoot (the script's folder)");
                if (n.Equals("PWD", StringComparison.OrdinalIgnoreCase)) return P("$PWD (aktuelles Arbeitsverzeichnis)", "$PWD (current working directory)");
                if (v.VariablePath.DriveName?.Equals("env", StringComparison.OrdinalIgnoreCase) == true) return P($"{v.Extent.Text} (Umgebungsvariable)", $"{v.Extent.Text} (environment variable)");
                return v.Extent.Text;
            }
            case StringConstantExpressionAst s: return s.Value.Length == 0 ? P("\"\" (leerer Text)", "\"\" (empty text)") : s.Extent.Text.Length <= 60 ? s.Extent.Text : "\"" + TextUtil.Shorten(s.Value, 50) + "\"";
            case ExpandableStringExpressionAst x:
                return x.NestedExpressions.Count > 0
                    ? P($"{TextUtil.Shorten(x.Extent.Text, 60)} (Text, in dem die Variablen durch ihre Werte ersetzt werden)", $"{TextUtil.Shorten(x.Extent.Text, 60)} (text in which the variables are replaced by their values)")
                    : x.Value.Length == 0 ? P("\"\" (leerer Text)", "\"\" (empty text)") : TextUtil.Shorten(x.Extent.Text, 60);
            case ConstantExpressionAst c:
            {
                var t = c.Extent.Text;
                if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d+(\.\d+)?(KB|MB|GB|TB)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    return P($"{t} (= {Convert.ToDouble(c.Value, CultureInfo.InvariantCulture).ToString("N0", Loc.Culture)} Bytes)", $"{t} (= {Convert.ToDouble(c.Value, CultureInfo.InvariantCulture).ToString("N0", Loc.Culture)} bytes)");
                return t;
            }
            case MemberExpressionAst m when m is not InvokeMemberExpressionAst:
                return m.Static ? m.Extent.Text : B ? P($"{m.Extent.Text} (Eigenschaft {m.Member.Extent.Text})", $"{m.Extent.Text} (property {m.Member.Extent.Text})") : m.Extent.Text;
            case InvokeMemberExpressionAst im:
                return B ? P($"{TextUtil.Shorten(im.Extent.Text, 60)} (Ergebnis der Methode {im.Member.Extent.Text})", $"{TextUtil.Shorten(im.Extent.Text, 60)} (result of the method {im.Member.Extent.Text})") : TextUtil.Shorten(im.Extent.Text, 60);
            case IndexExpressionAst ix:
                return B ? P($"{ix.Extent.Text} (Element Nr. {ix.Index.Extent.Text} von {ix.Target.Extent.Text}, Zählung ab 0)", $"{ix.Extent.Text} (element no. {ix.Index.Extent.Text} of {ix.Target.Extent.Text}, counting from 0)") : ix.Extent.Text;
            case UnaryExpressionAst u when u.TokenKind is TokenKind.Not or TokenKind.Exclaim:
                return P($"NICHT gilt: {UnaryInner(u.Child)}", $"it is NOT true that {UnaryInner(u.Child)}");
            case BinaryExpressionAst b:
                return Binary(b);
            case ArrayLiteralAst al: return P($"{TextUtil.Shorten(al.Extent.Text, 50)} (Liste)", $"{TextUtil.Shorten(al.Extent.Text, 50)} (list)");
            case ArrayExpressionAst ae: return P($"{TextUtil.Shorten(ae.Extent.Text, 50)} (Liste)", $"{TextUtil.Shorten(ae.Extent.Text, 50)} (list)");
            case HashtableAst h: return P($"eine Hashtable (Schlüssel-Wert-Tabelle) mit {h.KeyValuePairs.Count} Einträgen", $"a hashtable (key/value table) with {h.KeyValuePairs.Count} entries");
            case ConvertExpressionAst cv: return P($"{TextUtil.Shorten(cv.Extent.Text, 60)} (umgewandelt in {TypeWord(cv.Type.TypeName.Name)})", $"{TextUtil.Shorten(cv.Extent.Text, 60)} (converted to {TypeWord(cv.Type.TypeName.Name)})");
            case SubExpressionAst se: return Code(se.Extent.Text);
            case ScriptBlockExpressionAst: return P("einen Skriptblock", "a script block");
            default: return Code(e.Extent.Text);
        }
    }

    private string UnaryInner(ExpressionAst child)
    {
        var x = child is ParenExpressionAst { Pipeline: PipelineAst pp } && pp.GetPureExpression() is { } pe ? pe : child;
        if (x is BinaryExpressionAst) return Expr(x);
        if (child is ParenExpressionAst { Pipeline: PipelineAst cp } && cp.PipelineElements.Count == 1 && cp.PipelineElements[0] is CommandAst c)
            return P($"{TextUtil.Shorten(c.Extent.Text, 70)} liefert $true", $"{TextUtil.Shorten(c.Extent.Text, 70)} returns $true");
        return P($"{Expr(x)} ist wahr", $"{Expr(x)} is true");
    }

    private string Short(Ast e) => e is VariableExpressionAst v && (v.VariablePath.UserPath is "_" or "PSItem") ? P("dem aktuellen Objekt ($_)", "the current object ($_)") : e.Extent.Text;

    private string Binary(BinaryExpressionAst b)
    {
        var l = Expr(b.Left);
        var r = Expr(b.Right);
        string? de = null, en = null;
        switch (b.Operator)
        {
            case TokenKind.Ieq: case TokenKind.Ceq: de = $"{l} gleich {r} ist"; en = $"{l} equals {r}"; break;
            case TokenKind.Ine: case TokenKind.Cne: de = $"{l} ungleich {r} ist"; en = $"{l} is not equal to {r}"; break;
            case TokenKind.Igt: case TokenKind.Cgt: de = $"{l} größer als {r} ist"; en = $"{l} is greater than {r}"; break;
            case TokenKind.Ige: case TokenKind.Cge: de = $"{l} größer oder gleich {r} ist"; en = $"{l} is greater than or equal to {r}"; break;
            case TokenKind.Ilt: case TokenKind.Clt: de = $"{l} kleiner als {r} ist"; en = $"{l} is less than {r}"; break;
            case TokenKind.Ile: case TokenKind.Cle: de = $"{l} kleiner oder gleich {r} ist"; en = $"{l} is less than or equal to {r}"; break;
            case TokenKind.Ilike: case TokenKind.Clike: de = $"{l} auf das Muster {r} passt (* = beliebig viele Zeichen, ? = genau ein Zeichen)"; en = $"{l} matches the pattern {r} (* = any characters, ? = exactly one)"; break;
            case TokenKind.Inotlike: case TokenKind.Cnotlike: de = $"{l} NICHT auf das Muster {r} passt"; en = $"{l} does NOT match the pattern {r}"; break;
            case TokenKind.Imatch: case TokenKind.Cmatch: de = $"{l} den regulären Ausdruck {r} enthält"; en = $"{l} matches the regular expression {r}"; break;
            case TokenKind.Inotmatch: case TokenKind.Cnotmatch: de = $"{l} den regulären Ausdruck {r} NICHT enthält"; en = $"{l} does not match the regular expression {r}"; break;
            case TokenKind.Icontains: case TokenKind.Ccontains: de = $"die Liste {l} das Element {r} enthält"; en = $"the list {l} contains the element {r}"; break;
            case TokenKind.Inotcontains: case TokenKind.Cnotcontains: de = $"die Liste {l} das Element {r} NICHT enthält"; en = $"the list {l} does not contain the element {r}"; break;
            case TokenKind.In: de = $"{l} in der Liste {r} vorkommt"; en = $"{l} is in the list {r}"; break;
            case TokenKind.And: de = $"({l}) UND ({r}) zutreffen"; en = $"({l}) AND ({r}) are true"; break;
            case TokenKind.Or: de = $"({l}) ODER ({r}) zutrifft"; en = $"({l}) OR ({r}) is true"; break;
            case TokenKind.Plus: de = $"{l} plus {r}"; en = $"{l} plus {r}"; break;
            case TokenKind.Minus: de = $"{l} minus {r}"; en = $"{l} minus {r}"; break;
            case TokenKind.Multiply: de = $"{l} mal {r}"; en = $"{l} times {r}"; break;
            case TokenKind.Divide: de = $"{l} geteilt durch {r}"; en = $"{l} divided by {r}"; break;
            case TokenKind.Ireplace: case TokenKind.Creplace: de = $"{l}, in dem {r} ersetzt wird"; en = $"{l} with {r} replaced"; break;
            case TokenKind.Isplit: case TokenKind.Csplit: de = $"{l}, aufgeteilt an {r}"; en = $"{l} split at {r}"; break;
            case TokenKind.Format: de = $"{l}, mit den Werten {r} ausgefüllt (-f)"; en = $"{l} filled in with {r} (-f)"; break;
        }
        if (de == null) return Code(b.Extent.Text);
        var text = P(de, en!);
        if (T) text += $" [{b.ErrorPosition.Text}]";
        return text;
    }

    private static string TypeWord(string type) => type.ToLowerInvariant() switch
    {
        "string" => Loc.Pick("Text", "text"),
        "int" or "int32" or "long" or "int64" => Loc.Pick("ganze Zahl", "whole number"),
        "double" or "decimal" => Loc.Pick("Kommazahl", "decimal number"),
        "switch" => Loc.Pick("Schalter: an oder aus", "switch: on or off"),
        "bool" => Loc.Pick("wahr/falsch", "true/false"),
        "datetime" => Loc.Pick("Datum/Uhrzeit", "date/time"),
        "string[]" => Loc.Pick("Liste von Texten", "list of texts"),
        "int[]" => Loc.Pick("Liste von Zahlen", "list of numbers"),
        _ => type
    };
}
