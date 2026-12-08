using System;
using System.Collections.Generic;
using System.Management.Automation.Language;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Safeguard for watch expressions and the expression evaluator: only side-effect-free
    /// expressions (variables, properties, indexing, operators, constants, conversions and a
    /// small allow-list of pure methods) are evaluated unless the user explicitly allows more.
    /// </summary>
    public static class SafeExpression
    {
        private static readonly HashSet<string> PureMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Substring", "Split", "Replace", "Contains", "ToUpper", "ToLower", "ToUpperInvariant", "ToLowerInvariant", "Trim", "TrimStart", "TrimEnd",
            "IndexOf", "LastIndexOf", "StartsWith", "EndsWith", "PadLeft", "PadRight", "ToString", "Equals", "CompareTo", "GetType",
            "Round", "Floor", "Ceiling", "Abs", "Max", "Min", "Pow", "Sqrt", "Truncate", "Sign", "Log", "Log10", "Exp",
            "AddDays", "AddHours", "AddMinutes", "AddSeconds", "AddMonths", "AddYears", "AddMilliseconds", "Subtract", "ToShortDateString", "ToLongDateString", "ToShortTimeString",
            "IsNullOrEmpty", "IsNullOrWhiteSpace", "Join", "Format", "Concat", "GetValue", "ContainsKey", "ContainsValue", "Parse", "TryParse", "GetLength",
            "ToCharArray", "Normalize", "GetEnumerator", "GetHashCode"
        };

        /// <summary>Returns null if the expression is acceptable, otherwise a (German) reason.</summary>
        public static string Check(string expression, bool allowUnsafe)
        {
            if (string.IsNullOrWhiteSpace(expression)) return "Leerer Ausdruck.";
            var ast = Parser.ParseInput(expression, out _, out var errors);
            if (errors != null && errors.Length > 0) return "Syntaxfehler: " + errors[0].Message;
            if (allowUnsafe) return null;

            string reason = null;
            ast.Find(node =>
            {
                if (reason != null) return true;
                switch (node)
                {
                    case ScriptBlockAst _:
                    case NamedBlockAst _:
                    case StatementBlockAst _:
                    case PipelineAst p when p.PipelineElements.Count == 1:
                    case CommandExpressionAst _:
                    case ConstantExpressionAst _:
                    case ExpandableStringExpressionAst _:
                    case VariableExpressionAst _:
                    case MemberExpressionAst m when !(m is InvokeMemberExpressionAst):
                    case IndexExpressionAst _:
                    case BinaryExpressionAst _:
                    case TypeExpressionAst _:
                    case ConvertExpressionAst _:
                    case TypeConstraintAst _:
                    case ArrayLiteralAst _:
                    case ArrayExpressionAst _:
                    case HashtableAst _:
                    case ParenExpressionAst _:
                    case SubExpressionAst _:
                        return false;
                    case UnaryExpressionAst u:
                        if (u.TokenKind == TokenKind.PlusPlus || u.TokenKind == TokenKind.MinusMinus || u.TokenKind == TokenKind.PostfixPlusPlus || u.TokenKind == TokenKind.PostfixMinusMinus)
                            reason = "Der Ausdruck verändert eine Variable (++/--).";
                        return false;
                    case InvokeMemberExpressionAst im:
                        string name = (im.Member as StringConstantExpressionAst)?.Value;
                        if (name == null || !PureMethods.Contains(name))
                            reason = "Methodenaufrufe können Nebenwirkungen haben ('" + (name ?? im.Member.ToString()) + "'). Aktiviere 'Unsichere Auswertung erlauben', wenn du das bewusst möchtest.";
                        return false;
                    case PipelineAst _:
                        reason = "Pipelines werden in Überwachungsausdrücken nicht ausgeführt.";
                        return false;
                    case CommandAst c:
                        reason = "Befehle (" + (c.GetCommandName() ?? "?") + ") werden nicht automatisch ausgeführt, weil sie das System verändern könnten.";
                        return false;
                    case AssignmentStatementAst _:
                        reason = "Zuweisungen sind in Überwachungsausdrücken nicht erlaubt.";
                        return false;
                    case FileRedirectionAst _:
                        reason = "Umleitungen (>) würden Dateien schreiben.";
                        return false;
                    default:
                        reason = "Dieses Sprachelement (" + node.GetType().Name.Replace("Ast", "") + ") ist in sicheren Ausdrücken nicht erlaubt.";
                        return false;
                }
            }, true);
            return reason;
        }
    }
}
