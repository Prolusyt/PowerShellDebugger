using System.Globalization;
using System.Management.Automation.Language;
using PSDebugger.Core.Model;
using static PSDebugger.Core.Analysis.Rules.RuleHelpers;

namespace PSDebugger.Core.Analysis.Rules;

/// <summary>
/// Operator mistakes of learners:
/// PSD3009 "-or 2" / "-and 'x'": a constant next to -or/-and is not compared with anything ($mode -eq 1 -or 2 is always true),
/// PSD3010 "$a + $b % 2 -eq 0": % is calculated before + and -, so only $b is divided.
/// </summary>
internal static class OperatorRules
{
    public static void Run(AnalysisContext ctx)
    {
        ConstantLogicOperands(ctx);
        ModuloPrecedence(ctx);
    }

    private static bool IsComparison(TokenKind k) => k is TokenKind.Ieq or TokenKind.Ine or TokenKind.Ceq or TokenKind.Cne
        or TokenKind.Igt or TokenKind.Ige or TokenKind.Ilt or TokenKind.Ile or TokenKind.Cgt or TokenKind.Cge or TokenKind.Clt or TokenKind.Cle
        or TokenKind.Ilike or TokenKind.Clike or TokenKind.Inotlike or TokenKind.Cnotlike or TokenKind.Imatch or TokenKind.Cmatch;

    // ------------------------------------------------------------------ PSD3009

    /// <summary>The comparison the learner wanted to repeat: "$mode -eq 1" in "$mode -eq 1 -or 2 -or 3".</summary>
    private static BinaryExpressionAst? Template(ExpressionAst e) => e switch
    {
        BinaryExpressionAst b when IsComparison(b.Operator) && b.Left is not ConstantExpressionAst => b,
        BinaryExpressionAst { Operator: TokenKind.Or or TokenKind.And } b => Template(b.Right) ?? Template(b.Left),
        _ => null
    };

    private static void ConstantLogicOperands(AnalysisContext ctx)
    {
        foreach (var bin in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            if (bin.Operator is not (TokenKind.Or or TokenKind.And)) continue;
            // the constant is the RIGHT operand: "$mode -eq 1 -or 2" (a constant on the left, "1 -or $x", is unusual and not a repeat)
            if (bin.Right is not ConstantExpressionAst c) continue;   // "$x" (expandable) is not a constant
            var template = Template(bin.Left);
            if (template == null) continue;
            bool truthy = c.Value switch
            {
                string s => s.Length > 0,
                int i => i != 0, long l => l != 0, double d => d != 0, decimal m => m != 0,
                _ => true
            };
            bool or = bin.Operator == TokenKind.Or;
            string variant = or && truthy ? "alwaysTrue" : !or && !truthy ? "alwaysFalse" : "noEffect";
            var op = template.ErrorPosition.Text;
            var repeat = template.Left.Extent.Text + " " + op + " " + c.Extent.Text;
            // mark only "-or 2": in "-or 2 -or 3" every constant gets its own finding
            ctx.Report("PSD3009", bin.ErrorPosition.StartOffset, c.Extent.EndOffset, A(("constant", c.Extent.Text), ("op", bin.ErrorPosition.Text), ("compare", template.Extent.Text),
                    ("left", template.Left.Extent.Text), ("cmp", op), ("repeat", repeat), ("expr", TextUtil.Shorten(bin.Extent.Text, 60)), ("variant", variant)),
                new[] { AnalysisContext.Replace(c.Extent, repeat) }, suggestion: true);
        }
    }

    // ------------------------------------------------------------------ PSD3010

    private static void ModuloPrecedence(AnalysisContext ctx)
    {
        foreach (var cmp in ctx.Script.FindAll<BinaryExpressionAst>())
        {
            if (cmp.Operator is not (TokenKind.Ieq or TokenKind.Ine or TokenKind.Ceq or TokenKind.Cne)) continue;
            // "$zeile + $spalte % 2 -eq 0": the sum on one side, a small whole number on the other
            var (sum, other) = cmp.Left is BinaryExpressionAst l ? (l, cmp.Right) : cmp.Right is BinaryExpressionAst r ? (r, cmp.Left) : (null, null);
            if (sum == null || sum.Operator is not (TokenKind.Plus or TokenKind.Minus)) continue;
            if (sum.Right is not BinaryExpressionAst { Operator: TokenKind.Rem } rem) continue;
            if (other is not ConstantExpressionAst { Value: int k } || k < 0) continue;
            // the remainder is compared: the divisor should be a number (or a variable) bigger than the compared value
            if (rem.Right is ConstantExpressionAst { Value: int n } && (n < 2 || k >= n)) continue;
            var opText = sum.ErrorPosition.Text;
            var grouped = "(" + sum.Left.Extent.Text + " " + opText + " " + rem.Left.Extent.Text + ") % " + rem.Right.Extent.Text;
            var actual = sum.Left.Extent.Text + " " + opText + " (" + rem.Extent.Text + ")";
            ctx.Report("PSD3010", sum.Extent, A(("expr", sum.Extent.Text), ("op", opText), ("grouped", grouped), ("actual", actual),
                    ("divisor", rem.Right.Extent.Text), ("value", k.ToString(CultureInfo.InvariantCulture))),
                new[] { AnalysisContext.Replace(sum.Extent, grouped) }, suggestion: true);
        }
    }
}
