using System.Management.Automation.Language;
using PSDebugger.Core.Parsing;

namespace PSDebugger.Core.Execution;

/// <summary>A parameter declared in the script's param() block (for the parameter input window).</summary>
public sealed class ScriptParameterInfo
{
    public string Name { get; init; } = "";
    public string TypeName { get; init; } = "Object";
    public bool IsSwitch { get; init; }
    public bool Mandatory { get; init; }
    /// <summary>Default value as written in the script (not evaluated).</summary>
    public string? DefaultText { get; init; }
    public string? HelpMessage { get; init; }
    public List<string> ValidValues { get; init; } = new();
    public int Position { get; init; } = -1;
}

public static class ScriptParameters
{
    /// <summary>Reads the script-level param() block statically (nothing is executed).</summary>
    public static List<ScriptParameterInfo> Read(string scriptText)
    {
        var s = ParsedScript.Parse(scriptText);
        var list = new List<ScriptParameterInfo>();
        var block = s.Ast.ParamBlock;
        if (block == null) return list;
        int pos = 0;
        foreach (var p in block.Parameters)
        {
            bool mandatory = false; string? help = null; int position = -1;
            var valid = new List<string>();
            foreach (var attr in p.Attributes.OfType<AttributeAst>())
            {
                var an = attr.TypeName.Name;
                if (an.Equals("Parameter", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var na in attr.NamedArguments)
                    {
                        if (na.ArgumentName.Equals("Mandatory", StringComparison.OrdinalIgnoreCase))
                            mandatory = na.ExpressionOmitted || na.Argument is VariableExpressionAst { VariablePath.UserPath: var u } && u.Equals("true", StringComparison.OrdinalIgnoreCase)
                                        || na.Argument is ConstantExpressionAst { Value: int i } && i != 0;
                        else if (na.ArgumentName.Equals("HelpMessage", StringComparison.OrdinalIgnoreCase))
                            help = (na.Argument as StringConstantExpressionAst)?.Value;
                        else if (na.ArgumentName.Equals("Position", StringComparison.OrdinalIgnoreCase) && na.Argument is ConstantExpressionAst { Value: int ps })
                            position = ps;
                    }
                }
                else if (an.Equals("ValidateSet", StringComparison.OrdinalIgnoreCase))
                {
                    valid.AddRange(attr.PositionalArguments.OfType<StringConstantExpressionAst>().Select(x => x.Value));
                }
            }
            var type = p.StaticType;
            var typeName = p.Attributes.OfType<TypeConstraintAst>().FirstOrDefault()?.TypeName.Name ?? "Object";
            list.Add(new ScriptParameterInfo
            {
                Name = p.Name.VariablePath.UserPath,
                TypeName = typeName,
                IsSwitch = type == typeof(System.Management.Automation.SwitchParameter) || typeName.Equals("switch", StringComparison.OrdinalIgnoreCase),
                Mandatory = mandatory,
                DefaultText = p.DefaultValue?.Extent.Text,
                HelpMessage = help,
                ValidValues = valid,
                Position = position >= 0 ? position : pos,
            });
            pos++;
        }
        return list;
    }
}
