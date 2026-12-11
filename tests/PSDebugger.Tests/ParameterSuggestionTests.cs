using PSDebugger.Core.Editing;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Tests;

/// <summary>The suggestion list offers only parameters that the command can still take at that point.</summary>
public class ParameterSuggestionTests
{
    private static CommandMeta Cmd(string name) => CommandDatabase.Default.Get(name) ?? throw new InvalidOperationException(name + " missing");

    private static List<string> Names(string command, string[] used, string typed, bool automatic) =>
        ParameterSuggestions.For(Cmd(command), used, typed, automatic).Where(s => s.Alias == null).Select(s => s.Parameter.Name).ToList();

    [Fact]
    public void While_typing_only_parameters_of_the_command_that_make_sense_are_offered()
    {
        var names = Names("Get-ChildItem", Array.Empty<string>(), "-", automatic: true);
        Assert.Contains("Path", names);
        Assert.Contains("Recurse", names);
        Assert.Contains("Filter", names);
        Assert.Contains("File", names);          // FileSystem drive: the normal case
        Assert.Contains("ErrorAction", names);
        Assert.DoesNotContain("CodeSigningCert", names);   // certificate drive only
        Assert.DoesNotContain("DnsName", names);
        Assert.DoesNotContain("OutBuffer", names);         // hardly ever written by hand
        Assert.DoesNotContain("PipelineVariable", names);
        Assert.DoesNotContain("WhatIf", names);            // Get-ChildItem changes nothing
    }

    [Fact]
    public void Ctrl_Space_still_shows_everything_the_command_has()
    {
        var names = Names("Get-ChildItem", Array.Empty<string>(), "-", automatic: false);
        Assert.Contains("CodeSigningCert", names);
        Assert.Contains("OutBuffer", names);
    }

    [Fact]
    public void Rare_parameters_appear_once_their_name_is_typed()
    {
        var names = Names("Get-ChildItem", Array.Empty<string>(), "-Ou", automatic: true);
        Assert.Contains("OutBuffer", names);
        Assert.Contains("OutVariable", names);
        Assert.Contains("CodeSigningCert", Names("Get-ChildItem", Array.Empty<string>(), "-Co", automatic: true));
    }

    [Fact]
    public void Used_parameters_and_other_parameter_sets_are_left_out()
    {
        var names = Names("Get-ChildItem", new[] { "Path", "Recurse" }, "-", automatic: true);
        Assert.DoesNotContain("Path", names);
        Assert.DoesNotContain("Recurse", names);
        Assert.DoesNotContain("LiteralPath", names);       // -Path and -LiteralPath exclude each other
        Assert.Contains("Filter", names);

        var gps = Names("Get-Process", new[] { "Name" }, "-", automatic: false);
        Assert.DoesNotContain("Id", gps);                  // -Name and -Id exclude each other
        Assert.DoesNotContain("InputObject", gps);
        Assert.Contains("ComputerName", gps);
        Assert.Contains("IncludeUserName", gps);
    }

    [Fact]
    public void Parameter_aliases_only_while_their_letters_are_typed()
    {
        var all = ParameterSuggestions.For(Cmd("Get-ChildItem"), Array.Empty<string>(), "-", true);
        Assert.DoesNotContain(all, s => s.Alias != null);
        var s = ParameterSuggestions.For(Cmd("Get-ChildItem"), Array.Empty<string>(), "-s", true);
        Assert.Contains(s, x => x.Alias == "s" && x.Parameter.Name == "Recurse");
    }

    [Fact]
    public void WhatIf_only_for_commands_that_support_it()
    {
        Assert.Contains("WhatIf", Names("Remove-Item", Array.Empty<string>(), "-", true));
        Assert.Contains("Confirm", Names("Remove-Item", Array.Empty<string>(), "-", true));
    }

    [Fact]
    public void Switch_parameters_are_recognised_and_provider_only_parameters_are_marked()
    {
        var gci = Cmd("Get-ChildItem");
        Assert.True(gci.Parameters!.Single(p => p.Name == "Recurse").Switch);
        Assert.False(gci.Parameters!.Single(p => p.Name == "Path").Switch);
        Assert.Equal("Certificate", gci.Parameters!.Single(p => p.Name == "CodeSigningCert").ProviderOnly);
        Assert.Null(gci.Parameters!.Single(p => p.Name == "Recurse").ProviderOnly);
        Assert.Equal("WSMan", CommandDatabase.ProviderOf("This is a dynamic parameter made available by the WSMan provider."));
        Assert.Null(CommandDatabase.ProviderOf("Specifies a path to one or more locations."));
    }
}

public class ParameterSuggestionContextTests
{
    [Theory]
    [InlineData("Get-ChildItem -Path C:\\Temp -")]
    [InlineData("\nWrite-Output hallo welt eins\nGet-Serx\nWrite-Output \nGet-ChildItem -Path C:\\Temp -")]
    public void After_a_used_parameter_the_rest_is_offered(string text)
    {
        var ctx = SmartCompletion.Analyze(text, text.Length);
        Assert.Equal(SuggestKind.Parameter, ctx.Kind);
        Assert.Equal("Get-ChildItem", ctx.Command, ignoreCase: true);
        var names = ParameterSuggestions.For(CommandDatabase.Default.Get("Get-ChildItem")!, ctx.Used, ctx.Typed, true).Select(s => s.Parameter.Name).ToList();
        Assert.Contains("Recurse", names);
        Assert.DoesNotContain("Path", names);
        Assert.DoesNotContain("LiteralPath", names);
    }
}
