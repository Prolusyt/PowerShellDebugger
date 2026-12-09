using PSDebugger.Core.Knowledge;
using Xunit;

namespace PSDebugger.Tests;

/// <summary>The offline copy of the Microsoft PowerShell documentation (data/MicrosoftDocs/powershell-docs.zip).</summary>
public class MicrosoftDocsTests
{
    private static MicrosoftDocs Docs => MicrosoftDocs.Default ?? throw new InvalidOperationException(MicrosoftDocs.DefaultError);

    [Fact]
    public void Pack_has_every_version_and_the_attribution()
    {
        Assert.Equal(new[] { "5.1", "7.4", "7.6" }, Docs.Versions);
        Assert.Contains("CC BY 4.0", Docs.License);
        Assert.Contains("MicrosoftDocs/PowerShell-Docs", Docs.Source);
        Assert.Equal(40, Docs.Commit.Length);
        foreach (var v in Docs.Versions)
        {
            Assert.True(Docs.Docs.Count(d => d.Version == v && d.IsCommand) > 250, $"too few commands in {v}");
            Assert.True(Docs.Docs.Count(d => d.Version == v && d.IsAbout) > 100, $"too few about_ topics in {v}");
        }
        Assert.True(Docs.Docs.Count(d => d.IsArticle) > 400);
        Assert.True(Docs.Toc.Count > 5);
        Assert.Contains("Attribution 4.0", Docs.ReadLicense());
    }

    [Theory]
    [InlineData("Get-Service", null, "5.1", "Microsoft.PowerShell.Management")]
    [InlineData("get-service", "7.6", "7.6", "Microsoft.PowerShell.Management")]
    [InlineData("about_Functions", "7.4", "7.4", "Microsoft.PowerShell.Core")]
    [InlineData("Get-WmiObject", "7.6", "5.1", "Microsoft.PowerShell.Management")] // only in 5.1 → falls back
    public void Commands_and_about_topics_are_found(string name, string? version, string expectedVersion, string module)
    {
        var d = Docs.FindCommand(name, version);
        Assert.NotNull(d);
        Assert.Equal(expectedVersion, d!.Version);
        Assert.Equal(module, d.Module);
        Assert.Equal(name, d.Title, ignoreCase: true);
    }

    [Fact]
    public void Page_text_has_no_front_matter_and_keeps_the_sections()
    {
        var md = Docs.ReadMarkdown(Docs.FindCommand("Get-Service")!);
        Assert.StartsWith("\n# Get-Service", "\n" + md.TrimStart());
        Assert.Contains("## SYNOPSIS", md);
        Assert.Contains("## EXAMPLES", md);
        Assert.DoesNotContain("external help file:", md);
    }

    [Fact]
    public void Links_resolve_to_pages_of_the_pack()
    {
        var gsv = Docs.FindCommand("Get-Service", "5.1")!;
        Assert.Equal("7.4/Microsoft.PowerShell.Core/About/about_Functions",
            Docs.ResolveLink(gsv, "https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.core/about/about_functions?view=powershell-7.4", out _)?.Id);
        Assert.Equal("5.1/Microsoft.PowerShell.Management/Start-Service",
            Docs.ResolveLink(gsv, "Start-Service.md", out _)?.Id);
        Assert.Equal("5.1/Microsoft.PowerShell.Core/About/about_CommonParameters",
            Docs.ResolveLink(gsv, "../Microsoft.PowerShell.Core/About/about_CommonParameters.md#erroraction", out var anchor)?.Id);
        Assert.Equal("erroraction", anchor);
        Assert.Equal("5.1/Microsoft.PowerShell.Management/Stop-Service",
            Docs.ResolveLink(gsv, "/powershell/module/microsoft.powershell.management/stop-service", out _)?.Id);
        Assert.Equal("docs-conceptual/learn/ps101/01-getting-started",
            Docs.ResolveLink(null, "/powershell/scripting/learn/ps101/01-getting-started", out _)?.Id);
        Assert.Same(gsv, Docs.ResolveLink(gsv, "#example-1", out anchor));
        Assert.Equal("example-1", anchor);
        Assert.Null(Docs.ResolveLink(gsv, "https://github.com/PowerShell/PowerShell", out _));
    }

    [Fact]
    public void Every_table_of_contents_entry_opens_a_page()
    {
        var missing = new List<string>();
        void Walk(IEnumerable<MsTocItem> items)
        {
            foreach (var i in items)
            {
                if (i.Id != null && Docs.Get(i.Id) == null) missing.Add(i.Id);
                Walk(i.Children);
            }
        }
        Walk(Docs.Toc);
        Assert.Empty(missing);
    }

    [Fact]
    public void Search_ranks_exact_titles_first_and_full_text_finds_more()
    {
        var hits = Docs.Search("Get-Service", "5.1");
        Assert.Equal("Get-Service", hits[0].Doc.Title);
        Assert.Equal(0, hits[0].Rank);
        Assert.All(hits, h => Assert.True(h.Doc.Version is "5.1" or ""));
        var normal = Docs.Search("splatting", "7.6").Count;
        var full = Docs.Search("splatting", "7.6", fullText: true).Count;
        Assert.True(full > normal, $"full text {full} vs title {normal}");
    }

    [Fact]
    public void Markdown_becomes_plain_console_lines()
    {
        var lines = MarkdownText.ToLines("---\ntitle: x\n---\n# Title\n\nSee [Get-Item](Get-Item.md) and **bold** `code`.\n\n> [!NOTE]\n> Careful.\n\n```powershell\nGet-Service\n```\n<!-- hidden -->\n",
            k => k == "NOTE" ? "Hinweis" : k);
        Assert.Contains(lines, l => l.Kind == MdLineKind.Heading1 && l.Text == "Title");
        Assert.Contains(lines, l => l.Kind == MdLineKind.Text && l.Text == "See Get-Item and bold code.");
        Assert.Contains(lines, l => l.Kind == MdLineKind.Note && l.Text == "Hinweis");
        Assert.Contains(lines, l => l.Kind == MdLineKind.Code && l.Text == "Get-Service");
        Assert.DoesNotContain(lines, l => l.Text.Contains("hidden") || l.Text.Contains("title:"));
    }

    [Fact]
    public void Heading_anchors_match_the_documentation_site()
    {
        Assert.Equal("example-1-get-all-services-on-the-computer", MicrosoftDocs.HeadingAnchor("Example 1: Get all services on the computer"));
        Assert.Equal("-erroraction", MicrosoftDocs.HeadingAnchor("-ErrorAction"));
    }
}
