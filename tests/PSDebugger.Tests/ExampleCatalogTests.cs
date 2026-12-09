using PSDebugger.Core.Examples;

namespace PSDebugger.Tests;

public class ExampleCatalogTests
{
    private static readonly ExampleCatalog Catalog = ExampleCatalog.Load();

    [Fact]
    public void Loads_both_collections_in_order()
    {
        Assert.Empty(Catalog.Errors);
        Assert.Equal(new[] { "Schulbeispiele", "Unterricht" }, Catalog.Collections.Select(c => c.Id).ToArray());
        Assert.True(Catalog.Files.Count() >= 90);
        Assert.All(Catalog.Files, f => Assert.True(f.Exists, f.FullPath));
        Assert.All(Catalog.Files, f => Assert.NotEmpty(f.Safety));
        Assert.All(Catalog.Examples, e => Assert.InRange(e.Level, 1, 3));
    }

    [Fact]
    public void Every_source_of_the_lessons_is_present()
    {
        var sources = Catalog.Examples.Select(e => e.Source).Distinct().ToHashSet();
        Assert.Contains("UE04", sources);
        Assert.Contains("UE05", sources);
        Assert.Contains("SG", sources);
        Assert.All(Catalog.Examples, e => Assert.True(e.Collection.Sources.ContainsKey(e.Source), e.Id + ": unknown source " + e.Source));
    }

    [Fact]
    public void Filters_combine()
    {
        var ue05Broken = Catalog.Filter(new ExampleFilter { Source = "UE05", Kind = "broken" }).ToList();
        Assert.NotEmpty(ue05Broken);
        Assert.All(ue05Broken, f => { Assert.Equal("UE05", f.Example.Source); Assert.Equal("broken", f.Kind); });

        var lessons = Catalog.Filter(new ExampleFilter { Collection = "Unterricht", Level = 3 }).ToList();
        Assert.NotEmpty(lessons);
        Assert.All(lessons, f => Assert.Equal(3, f.Example.Level));

        var topic = Catalog.Filter(new ExampleFilter { Topic = "h-get-service" }).ToList();
        Assert.All(topic, f => Assert.Contains("h-get-service", f.Example.Topics));
        Assert.Contains(topic, f => f.Example.Collection.Id == "Unterricht");
    }

    [Fact]
    public void Safe_filter_excludes_system_and_network()
    {
        var safe = Catalog.Filter(new ExampleFilter { Safety = "safe" }).ToList();
        Assert.NotEmpty(safe);
        Assert.DoesNotContain(safe, f => f.Safety.Contains("system") || f.Safety.Contains("network"));
        Assert.Contains(Catalog.Files, f => f.Safety.Contains("system"));
    }

    [Fact]
    public void Search_finds_code_only_when_asked()
    {
        // "Get-NetIPAddress" only appears in the scripts of the network example, not in titles
        var inCode = Catalog.Filter(new ExampleFilter { Query = "Get-DnsClientServerAddress", SearchCode = true }).ToList();
        Assert.NotEmpty(inCode);
        var notInCode = Catalog.Filter(new ExampleFilter { Query = "Get-DnsClientServerAddress", SearchCode = false }).ToList();
        Assert.True(notInCode.Count < inCode.Count || notInCode.Count == inCode.Count && inCode.All(f => f.Example.Description.De.Contains("Get-DnsClientServerAddress")));

        // several words must all match; German and English texts are both searched
        Assert.NotEmpty(Catalog.Filter(new ExampleFilter { Query = "registry HideFileExt" }));
        Assert.NotEmpty(Catalog.Filter(new ExampleFilter { Query = "Survival foreach" }));
        Assert.Empty(Catalog.Filter(new ExampleFilter { Query = "gibtesnichtxyz" }));
    }

    [Fact]
    public void Lesson_examples_never_weaken_security_on_their_own()
    {
        foreach (var f in Catalog.Files.Where(f => f.Example.Collection.Id == "Unterricht"))
        {
            Assert.DoesNotContain("Bypass", f.Code, StringComparison.OrdinalIgnoreCase);
            foreach (var line in f.Code.Split('\n').Select(l => l.Trim()).Where(l => !l.StartsWith('#')))
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(line, @"^(Set-ExecutionPolicy|Stop-Service|Restart-Service|Start-Service|Stop-Process)\b|\|\s*(Stop-Service|Restart-Service|Stop-Process)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    Assert.True(line.Contains("-WhatIf", StringComparison.OrdinalIgnoreCase), $"{f.File}: {line}");
            }
        }
    }
}
