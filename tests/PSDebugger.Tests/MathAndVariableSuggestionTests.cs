using PSDebugger.Core.Editing;

namespace PSDebugger.Tests;

/// <summary>[Math]::… suggestions, type names after "[" and the types of the script's own variables.</summary>
public class MathAndVariableSuggestionTests
{
    private const string Script = "$pi = ((4 + 100) * 8 + 62000) / 20000\n$radius = 6.66\n$umfang = 2*$pi*$radius\n$gerundet = [Math]::Round($umfang, 2)\n$wurzel = [Math]::Sqrt(16)\n$anzahl = 3 + 4\n$name = 'Kreis'\n";

    [Theory]
    [InlineData("[Math]::", "")]
    [InlineData("$x = [Math]::Ro", "Ro")]
    [InlineData("$x = [System.Math]::P", "P")]
    [InlineData("$u = 2 * [math]::", "")]
    public void Static_members_of_Math_are_offered(string text, string typed)
    {
        var ctx = SmartCompletion.Analyze(text, text.Length);
        Assert.Equal(SuggestKind.StaticMember, ctx.Kind);
        Assert.Equal(typed, ctx.Typed);
        Assert.Equal(text.Length - typed.Length, ctx.ReplaceStart);
        var names = ctx.ValueList.Select(v => v.Text).ToList();
        foreach (var n in new[] { "Round", "Floor", "Ceiling", "Sqrt", "Pow", "Abs", "Max", "Min", "PI", "E" }) Assert.Contains(n, names);
        Assert.DoesNotContain("Equals", names);
        Assert.Equal("method", ctx.ValueList.First(v => v.Text == "Round").Kind);
        Assert.Equal("property", ctx.ValueList.First(v => v.Text == "PI").Kind);
    }

    [Fact]
    public void Math_members_are_explained_with_signatures()
    {
        var round = DotNetTypes.StaticMembers("Math").Single(m => m.Name == "Round");
        var text = round.Description("Math");
        Assert.Contains("[Math]::Round(double", text);
        Assert.Contains("MidpointRounding", text);   // the .5 trap is explained
        var clamp = DotNetTypes.StaticMembers("Math").Single(m => m.Name == "Clamp");
        Assert.True(clamp.Ps7Only);
        Assert.Contains("Join", DotNetTypes.StaticMembers("string").Select(m => m.Name));
        Assert.Contains("Combine", DotNetTypes.StaticMembers("IO.Path").Select(m => m.Name));
        Assert.Contains("Now", DotNetTypes.StaticMembers("datetime").Select(m => m.Name));
        Assert.Empty(DotNetTypes.StaticMembers("GibtEsNicht"));
    }

    [Theory]
    [InlineData("$x = [Ma", "Ma")]
    [InlineData("[i", "i")]
    [InlineData("param([Parameter(Mandatory)][s", "s")]
    [InlineData("$p = [IO.Pa", "IO.Pa")]
    public void Type_names_are_offered_after_a_bracket(string text, string typed)
    {
        var ctx = SmartCompletion.Analyze(text, text.Length);
        Assert.Equal(SuggestKind.TypeName, ctx.Kind);
        Assert.Equal(typed, ctx.Typed);
        Assert.Contains(ctx.ValueList, v => v.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("$liste[0")]
    [InlineData("$liste[i")]
    [InlineData("(Get-Process)[n")]
    [InlineData("'[Ma")]
    public void An_index_or_a_string_is_not_a_type(string text)
    {
        Assert.NotEqual(SuggestKind.TypeName, SmartCompletion.Analyze(text, text.Length).Kind);
    }

    [Fact]
    public void Own_variables_know_their_type_from_the_calculation()
    {
        var infos = SmartCompletion.VariableInfos(Script, Script.Length);
        Assert.Equal("System.Double", infos["pi"].Type);        // 62832 / 20000 does not divide evenly
        Assert.Equal("System.Double", infos["radius"].Type);
        Assert.Equal("System.Double", infos["umfang"].Type);    // 2 * double * double
        Assert.Equal("System.Double", infos["gerundet"].Type);  // [Math]::Round(double, int)
        Assert.Equal("System.Double", infos["wurzel"].Type);
        Assert.Equal("System.Int32", infos["anzahl"].Type);
        Assert.Equal("System.String", infos["name"].Type);
        Assert.Equal(2, infos["radius"].Line);
        Assert.Equal("$radius = 6.66", infos["radius"].Assignment);
        Assert.Equal("Double", infos["umfang"].ShortType);
    }

    [Fact]
    public void Only_assignments_before_the_caret_count()
    {
        var text = "$a = 1\n$b = 'x'\n$a = 2.5\n";
        int afterFirst = text.IndexOf('\n') + 1;
        var early = SmartCompletion.VariableInfos(text, afterFirst);
        Assert.Equal("System.Int32", early["a"].Type);
        Assert.False(early.ContainsKey("b"));
        Assert.Equal("System.Double", SmartCompletion.VariableInfos(text, text.Length)["a"].Type);
    }

    [Fact]
    public void A_calculated_number_offers_its_members()
    {
        var text = "$radius = 6.66\n$umfang = 2 * [Math]::PI * $radius\n$umfang.";
        var ctx = SmartCompletion.Analyze(text, text.Length);
        Assert.Equal(SuggestKind.Member, ctx.Kind);
        Assert.Contains(ctx.ValueList, v => v.Text == "ToString");
    }

    [Theory]
    [InlineData("Math", "Round", true, "System.Double")]
    [InlineData("Math", "PI", false, "System.Double")]
    [InlineData("datetime", "Now", false, "System.DateTime")]
    [InlineData("string", "IsNullOrEmpty", true, "System.Boolean")]
    [InlineData("Math", "Max", true, "System.Double")]
    public void Static_result_types(string type, string member, bool method, string expected)
    {
        Assert.Equal(expected, DotNetTypes.StaticResultType(type, member, method));
    }
}
