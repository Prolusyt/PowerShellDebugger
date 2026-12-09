using System.Text;
using System.Text.RegularExpressions;

namespace PSDebugger.Core.Projects;

/// <summary>
/// Creates the skeleton of a PowerShell script module in a NEW folder: manifest (.psd1), root module
/// (.psm1) that loads Public/ and Private/, one example function each, a Pester test and a README.
/// It never writes into an existing folder, so nothing of the user's is overwritten. Nothing is run.
/// </summary>
public static class ModuleScaffold
{
    private static readonly Regex ValidName = new(@"^[A-Za-z][A-Za-z0-9_.-]{0,62}[A-Za-z0-9]$|^[A-Za-z]$", RegexOptions.CultureInvariant);

    public static bool IsValidName(string? name) => name != null && ValidName.IsMatch(name) && !name.Contains("..");

    /// <summary>Files that <see cref="Create"/> writes, relative to the module folder.</summary>
    public static IReadOnlyList<string> FilesFor(string name) => new[]
    {
        name + ".psd1", name + ".psm1",
        Path.Combine("Public", "Get-Greeting.ps1"),
        Path.Combine("Private", "Format-GreetingText.ps1"),
        Path.Combine("Tests", name + ".Tests.ps1"),
        "README.md",
    };

    /// <summary>
    /// Writes the module to <paramref name="parentDirectory"/>\<paramref name="name"/> and returns that folder.
    /// Throws when the name is invalid or the folder already exists.
    /// </summary>
    public static string Create(string parentDirectory, string name, string? author = null, string? description = null, Guid? guid = null)
    {
        if (!IsValidName(name)) throw new ArgumentException("invalid module name", nameof(name));
        if (!Directory.Exists(parentDirectory)) throw new DirectoryNotFoundException(parentDirectory);
        var root = Path.Combine(parentDirectory, name);
        if (Directory.Exists(root) || File.Exists(root)) throw new IOException("exists: " + root);

        author = Clean(string.IsNullOrWhiteSpace(author) ? Environment.UserName : author!);
        description = Clean(string.IsNullOrWhiteSpace(description) ? "PowerShell module " + name : description!);
        var id = (guid ?? Guid.NewGuid()).ToString();
        var year = DateTime.Now.Year;

        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "Public"));
        Directory.CreateDirectory(Path.Combine(root, "Private"));
        Directory.CreateDirectory(Path.Combine(root, "Tests"));

        Write(root, name + ".psd1", $@"@{{
    # Module manifest – created by PowerShell Debugger
    RootModule        = '{name}.psm1'
    ModuleVersion     = '0.1.0'
    GUID              = '{id}'
    Author            = '{author}'
    Copyright         = '(c) {year} {author}'
    Description       = '{description}'
    PowerShellVersion = '5.1'
    CompatiblePSEditions = @('Desktop', 'Core')

    # Only the functions listed here are visible after Import-Module.
    FunctionsToExport = @('Get-Greeting')
    CmdletsToExport   = @()
    VariablesToExport = @()
    AliasesToExport   = @()
}}
");

        Write(root, name + ".psm1", @"# Root module: loads all functions from Private\ and Public\.
# Public functions are exported (see FunctionsToExport in the .psd1), private ones stay internal.

$private = @(Get-ChildItem -Path (Join-Path $PSScriptRoot 'Private') -Filter '*.ps1' -File -ErrorAction SilentlyContinue)
$public  = @(Get-ChildItem -Path (Join-Path $PSScriptRoot 'Public')  -Filter '*.ps1' -File -ErrorAction SilentlyContinue)

foreach ($file in @($private + $public)) {
    . $file.FullName
}

Export-ModuleMember -Function $public.BaseName
");

        Write(root, Path.Combine("Public", "Get-Greeting.ps1"), @"function Get-Greeting {
    <#
    .SYNOPSIS
        Returns a greeting.
    .DESCRIPTION
        Example function of the module. Replace it with your own.
    .PARAMETER Name
        Who is greeted.
    .EXAMPLE
        Get-Greeting -Name 'Anna'
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)]
        [string]$Name
    )

    Format-GreetingText -Name $Name
}
");

        Write(root, Path.Combine("Private", "Format-GreetingText.ps1"), @"function Format-GreetingText {
    # Internal helper: not exported, only used by the module's own functions.
    param([string]$Name)

    ""Hallo $Name!""
}
");

        Write(root, Path.Combine("Tests", name + ".Tests.ps1"), $@"# Pester tests (Debug > Run tests in PowerShell Debugger)
BeforeAll {{
    Import-Module (Join-Path $PSScriptRoot '..\{name}.psd1') -Force
}}

AfterAll {{
    Remove-Module '{name}' -ErrorAction SilentlyContinue
}}

Describe 'Get-Greeting' {{
    It 'greets by name' {{
        Get-Greeting -Name 'Anna' | Should -Be 'Hallo Anna!'
    }}

    It 'does not export the private helper' {{
        Get-Command -Module '{name}' -Name 'Format-GreetingText' -ErrorAction SilentlyContinue | Should -BeNullOrEmpty
    }}
}}
");

        Write(root, "README.md", $@"# {name}

{description}

## Structure

| Path | Purpose |
|---|---|
| `{name}.psd1` | Manifest: version, author, exported functions |
| `{name}.psm1` | Root module: loads `Private\` and `Public\` |
| `Public\` | Functions users can call (add them to `FunctionsToExport`) |
| `Private\` | Internal helper functions |
| `Tests\` | Pester tests |

## Use

```powershell
Import-Module .\{name}.psd1 -Force
Get-Greeting -Name 'Anna'
```

## Test

```powershell
Invoke-Pester .\Tests
```
");
        return root;
    }

    /// <summary>Text for a single-quoted string in the manifest.</summary>
    private static string Clean(string s) => new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim().Replace("'", "''");

    private static void Write(string root, string relative, string text) =>
        File.WriteAllText(Path.Combine(root, relative), text.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(true));
}
