using PSDebugger.Core.Editing;

namespace PSDebugger.Tests;

public class SelectListSuggestionTests
{
    [Theory]
    [InlineData("gps | select Name, ")]
    [InlineData("gps | select Name,")]
    [InlineData("gps | select Name, P")]
    [InlineData("Get-Process | Select-Object -Property Name, ")]
    [InlineData("Get-Service | Sort-Object Status, ")]
    public void Properties_are_offered_after_a_comma(string text)
    {
        var ctx = SmartCompletion.Analyze(text, text.Length);
        var values = ctx.ValueList.Select(v => v.Text).ToList();
        Assert.True(ctx.Kind is SuggestKind.Argument or SuggestKind.ParameterValue, $"{ctx.Kind} for '{text}'");
        Assert.NotEmpty(values);
        Assert.DoesNotContain(text.Contains("Process") || text.StartsWith("gps") ? "Name" : "Status", values);   // already in the list
    }

    [Fact]
    public void The_rest_of_the_properties_follow_and_the_command_is_kept()
    {
        var text = "gps | select Name, Path, ";
        var ctx = SmartCompletion.Analyze(text, text.Length);
        var values = ctx.ValueList.Select(v => v.Text).ToList();
        Assert.Equal("Select-Object", ctx.Command);
        Assert.Equal(text.Length, ctx.ReplaceStart);
        Assert.Contains("Id", values);
        Assert.DoesNotContain("Name", values);
        Assert.DoesNotContain("Path", values);
        // a parameter after the list still works
        var p = "gps | select Name, -";
        Assert.Equal(SuggestKind.Parameter, SmartCompletion.Analyze(p, p.Length).Kind);
    }
}
