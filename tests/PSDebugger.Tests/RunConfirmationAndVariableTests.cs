using PSDebugger.Core.Editing;
using PSDebugger.Core.Execution;

namespace PSDebugger.Tests;

public class RunConfirmationMemoryTests
{
    private sealed record Choice(string Mode);

    [Fact]
    public void Asks_the_first_time_then_reuses_the_answer()
    {
        var m = new RunConfirmationMemory<Choice>();
        Assert.Null(m.Reuse("Practice", Array.Empty<string>(), forceAsk: false));
        var c = new Choice("Practice");
        m.Remember(c, "Practice", Array.Empty<string>());
        Assert.Same(c, m.Reuse("Practice", Array.Empty<string>(), forceAsk: false));
    }

    [Fact]
    public void Ctrl_another_mode_or_a_new_security_warning_asks_again()
    {
        var m = new RunConfirmationMemory<Choice>();
        m.Remember(new Choice("Real"), "Real", new[] { "PSD-SEC-1|Remove-Item C:\\x -Recurse" });
        Assert.Null(m.Reuse("Real", Array.Empty<string>(), forceAsk: true));                       // Ctrl held
        Assert.Null(m.Reuse("Practice", Array.Empty<string>(), forceAsk: false));                  // other mode
        Assert.Null(m.Reuse("Real", new[] { "PSD-SEC-2|Stop-Computer" }, forceAsk: false));        // new warning
        Assert.NotNull(m.Reuse("Real", new[] { "PSD-SEC-1|Remove-Item C:\\x -Recurse" }, false));  // already confirmed
        Assert.NotNull(m.Reuse("Real", Array.Empty<string>(), false));                             // warning removed
        m.Forget();
        Assert.Null(m.Reuse("Real", Array.Empty<string>(), false));
    }
}

public class BuiltInVariableTests
{
    [Fact]
    public void Common_automatic_and_environment_variables_are_offered_with_an_explanation()
    {
        var names = BuiltInVariables.All.Select(v => v.Name).ToList();
        foreach (var n in new[] { "PID", "HOME", "PSScriptRoot", "PSVersionTable", "ErrorActionPreference", "LASTEXITCODE", "env:USERNAME", "env:COMPUTERNAME", "env:TEMP", "_" })
            Assert.Contains(n, names);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(BuiltInVariables.All, v => { Assert.False(string.IsNullOrWhiteSpace(v.De)); Assert.False(string.IsNullOrWhiteSpace(v.En)); });
        Assert.True(BuiltInVariables.All.Single(v => v.Name == "IsWindows").Ps7Only);
        // every non-environment name is a real automatic/preference variable known to the editor
        foreach (var v in BuiltInVariables.All.Where(v => !v.Name.StartsWith("env:")))
            Assert.True(CodeNavigator.AutomaticVariables.Contains(v.Name) || v.Name == "PROFILE", v.Name);
    }
}
