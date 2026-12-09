using PSDebugger.Core.Editing;
using Xunit;

namespace PSDebugger.Tests;

/// <summary>IntelliJ-style suggestions: what can be typed at the caret (▮).</summary>
public class SmartCompletionTests
{
    private static SuggestContext At(string textWithCaret)
    {
        int caret = textWithCaret.IndexOf('▮');
        return SmartCompletion.Analyze(textWithCaret.Remove(caret, 1), caret);
    }

    [Fact]
    public void After_a_pipe_commands_are_suggested()
    {
        var c = At("Get-Service | ▮");
        Assert.Equal(SuggestKind.Command, c.Kind);
        Assert.Equal("", c.Typed);
    }

    [Fact]
    public void Select_after_Get_Service_offers_the_service_properties()
    {
        var c = At("Get-Service | select ▮");
        Assert.Equal(SuggestKind.Argument, c.Kind);
        Assert.Equal("Select-Object", c.Command);
        Assert.Equal("Property", c.Parameter);
        Assert.Contains(c.ValueList, v => v.Text == "Status" && v.Kind == "property");
        Assert.Contains(c.ValueList, v => v.Text == "DisplayName");
    }

    [Fact]
    public void Typed_part_and_property_parameter_work_too()
    {
        var c = At("Get-ChildItem -File | Sort-Object -Property Le▮");
        Assert.Equal(SuggestKind.ParameterValue, c.Kind);
        Assert.Equal("Le", c.Typed);
        Assert.Contains(c.ValueList, v => v.Text == "Length");
    }

    [Theory]
    [InlineData("Get-Item x -ErrorAction ▮", "ErrorAction", "SilentlyContinue")]
    [InlineData("Set-ExecutionPolicy ▮", "ExecutionPolicy", "RemoteSigned")]
    [InlineData("Set-ExecutionPolicy RemoteSigned -Scope ▮", "Scope", "CurrentUser")]
    [InlineData("'x' | Out-File a.txt -Encoding ▮", "Encoding", "UTF8")]
    public void Allowed_values_are_offered(string text, string parameter, string expected)
    {
        var c = At(text);
        Assert.True(c.Kind is SuggestKind.ParameterValue or SuggestKind.Argument, c.Kind.ToString());
        Assert.Equal(parameter, c.Parameter);
        Assert.Contains(c.ValueList, v => v.Text == expected);
    }

    [Fact]
    public void Parameters_already_used_are_reported()
    {
        var c = At("Get-ChildItem -Path C:\\ -Recurse -▮");
        Assert.Equal(SuggestKind.Parameter, c.Kind);
        Assert.Equal("Get-ChildItem", c.Command);
        Assert.Contains("Path", c.Used);
        Assert.Contains("Recurse", c.Used);
    }

    [Fact]
    public void Dollar_underscore_members_come_from_the_pipeline()
    {
        var c = At("Get-Process | Where-Object { $_.▮");
        Assert.Equal(SuggestKind.Member, c.Kind);
        Assert.Contains(c.ValueList, v => v.Text == "CPU");
        Assert.Contains(c.ValueList, v => v.Text == "Kill" && v.Kind == "method");
    }

    [Fact]
    public void Variable_members_come_from_the_assignment()
    {
        var c = At("$files = Get-ChildItem -File\n$files[0].Na▮");
        Assert.Equal(SuggestKind.Member, c.Kind);
        Assert.Equal("Na", c.Typed);
        Assert.Contains(c.ValueList, v => v.Text == "Name");
    }

    [Fact]
    public void Nothing_inside_strings_and_comments()
    {
        Assert.Equal(SuggestKind.None, At("Write-Host 'Get-Service | ▮").Kind);
        Assert.Equal(SuggestKind.None, At("# Get-Service | ▮").Kind);
    }

    [Fact]
    public void Examples_come_from_the_Microsoft_documentation()
    {
        var ex = SmartCompletion.Examples("Get-Service");
        Assert.True(ex.Count >= 3);
        Assert.StartsWith("Example 1", ex[0].Title);
        Assert.Contains("Get-Service", ex[0].Code);
        Assert.DoesNotContain("```", ex[0].Code);
    }
}
