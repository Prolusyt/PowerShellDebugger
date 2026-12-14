using System.Management.Automation.Language;
using PSDebugger.Core.Learning;
using Xunit.Abstractions;

namespace PSDebugger.Tests;

/// <summary>Coverage of the curated "how do I …?" recipes (data/Learning/howto.json): structure, syntax, search.</summary>
[Collection("Localization")]
public class HowToCoverageTests
{
    private readonly ITestOutputHelper _out;
    public HowToCoverageTests(ITestOutputHelper output) => _out = output;

    private static List<HowToRecipe> Curated() => HowToIndex.Load(includeReference: false).Recipes;

    [Fact]
    public void HowTo_curated_collection_is_large_and_ids_are_unique()
    {
        var recipes = Curated();
        Assert.True(recipes.Count >= 115, "only " + recipes.Count + " recipes");
        var duplicates = recipes.GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(duplicates);
        Assert.All(recipes, r => Assert.Matches("^[a-z0-9]+(-[a-z0-9]+)*$", r.Id));
    }

    [Fact]
    public void HowTo_every_recipe_has_german_and_english_title_explanation_keywords_and_code()
    {
        var problems = new List<string>();
        foreach (var r in Curated())
        {
            if (string.IsNullOrWhiteSpace(r.Title.De)) problems.Add(r.Id + ": title.de");
            if (string.IsNullOrWhiteSpace(r.Title.En)) problems.Add(r.Id + ": title.en");
            if (string.IsNullOrWhiteSpace(r.Explanation.De)) problems.Add(r.Id + ": explanation.de");
            if (string.IsNullOrWhiteSpace(r.Explanation.En)) problems.Add(r.Id + ": explanation.en");
            if (string.IsNullOrWhiteSpace(r.Code)) problems.Add(r.Id + ": code");
            if (r.Keywords.Count < 3) problems.Add(r.Id + ": fewer than 3 keywords");
            if (r.Title.De == r.Title.En) problems.Add(r.Id + ": German and English title are identical");
        }
        foreach (var p in problems) _out.WriteLine(p);
        Assert.Empty(problems);
    }

    [Fact]
    public void HowTo_every_code_snippet_parses_without_syntax_errors()
    {
        var problems = new List<string>();
        foreach (var r in Curated())
        {
            Parser.ParseInput(r.Code, out _, out var errors);
            foreach (var e in errors) problems.Add($"{r.Id} line {e.Extent.StartLineNumber}: {e.Message}");
        }
        foreach (var p in problems) _out.WriteLine(p);
        Assert.Empty(problems);
    }

    [Fact]
    public void HowTo_snippets_are_safe_to_try()
    {
        // deleting needs -WhatIf (or a function guarded by ShouldProcess); system-changing commands only appear in comments
        var problems = new List<string>();
        foreach (var r in Curated())
        {
            var ast = Parser.ParseInput(r.Code, out _, out _);
            bool guardedByShouldProcess = r.Code.Contains("$PSCmdlet.ShouldProcess(", StringComparison.OrdinalIgnoreCase);
            foreach (var cmd in ast.FindAll(a => a is CommandAst, true).Cast<CommandAst>())
            {
                var name = cmd.GetCommandName() ?? "";
                bool whatIf = cmd.CommandElements.OfType<CommandParameterAst>().Any(p => p.ParameterName.Equals("WhatIf", StringComparison.OrdinalIgnoreCase));
                if (name.Equals("Remove-Item", StringComparison.OrdinalIgnoreCase) && !whatIf && !guardedByShouldProcess)
                    problems.Add($"{r.Id}: Remove-Item without -WhatIf");
                if (name is "Invoke-Expression" or "iex" or "Stop-Computer" or "Restart-Computer" or "Set-ExecutionPolicy" or "Register-ScheduledTask"
                    or "New-LocalUser" or "Stop-Service" or "Stop-Process" or "Format-Volume" or "Clear-RecycleBin")
                    problems.Add($"{r.Id}: {name}");
            }
        }
        foreach (var p in problems) _out.WriteLine(p);
        Assert.Empty(problems);
    }

    [Fact]
    public void HowTo_reviewed_recipes_do_what_they_promise()
    {
        HowToRecipe R(string id) => Curated().Single(r => r.Id == id);

        // Select-Object -First 3 ends the pipeline early: the missing path must come first, or -ErrorVariable stays empty
        var gci = R("error-action").Code.Split('\n').First(l => l.TrimStart().StartsWith("Get-ChildItem", StringComparison.Ordinal));
        Assert.Contains("Select-Object -First 3", R("error-action").Code);
        int missing = gci.IndexOf("'C:\\GibtsNicht'", StringComparison.Ordinal), existing = gci.IndexOf("'C:\\Temp\\Testdaten'", StringComparison.Ordinal);
        Assert.True(missing >= 0 && existing > missing, "error-action: the missing path must be listed before the existing folder: " + gci);

        // the title promises a log, the deletion itself stays -WhatIf
        var delete = R("delete-old-files");
        Assert.Contains("Protokoll", delete.Title.De);
        Assert.Contains("Add-Content", delete.Code);
        Assert.Contains("-WhatIf", delete.Code);

        // ConvertTo-Json truncates in both versions
        Assert.Contains("5.1 und 7", R("json-modify").Explanation.De);
        Assert.Contains("5.1 and 7", R("json-modify").Explanation.En);

        // module folders of Windows PowerShell 5.1 and PowerShell 7
        var module = R("script-module").Explanation;
        Assert.Contains("Dokumente\\WindowsPowerShell\\Modules", module.De);
        Assert.Contains("Dokumente\\PowerShell\\Modules", module.De);
        Assert.Contains("Documents\\WindowsPowerShell\\Modules", module.En);
        Assert.Contains("Documents\\PowerShell\\Modules", module.En);
    }

    [Theory]
    // German
    [InlineData("CSV Umlaute kaputt Excel", "csv-import-encoding")]
    [InlineData("JSON Wert ändern", "json-modify")]
    [InlineData("XPath", "xml-select-xml")]
    [InlineData("Laufzeit messen", "measure-time")]
    [InlineData("Parameter ValidateSet", "param-validation")]
    [InlineData("Hilfe für eigene Funktion schreiben", "comment-based-help")]
    [InlineData("finally", "try-catch-finally")]
    [InlineData("ErrorActionPreference", "error-action")]
    [InlineData("Logdatei rotieren", "log-rotate")]
    [InlineData("geplante Aufgabe", "scheduled-task")]
    [InlineData("letzter Neustart", "uptime")]
    [InlineData("installierte Programme", "installed-software")]
    [InlineData("lokale Benutzer Administratoren", "local-users-groups")]
    [InlineData("IP-Adresse anzeigen", "ip-config")]
    [InlineData("mehrere Computer anpingen", "ping-many")]
    [InlineData("Port offen", "port-test")]
    [InlineData("DNS auflösen", "dns-lookup")]
    [InlineData("Datei herunterladen", "download-file")]
    [InlineData("REST API abrufen", "rest-api")]
    [InlineData("führende Nullen", "format-operator")]
    [InlineData("regex Gruppe", "regex-capture-groups")]
    [InlineData("Tage zwischen zwei Daten", "date-calculation")]
    [InlineData("Kalenderwoche", "iso-week")]
    [InlineData("Passwort generieren", "random-password")]
    [InlineData("Hashtable Reihenfolge", "ordered-hashtable")]
    [InlineData("Eigenschaft hinzufügen", "add-property")]
    [InlineData("Durchschnitt pro Gruppe", "group-statistics")]
    [InlineData("absteigend und aufsteigend sortieren", "sort-mixed-direction")]
    [InlineData("doppelte Werte entfernen", "unique-values")]
    [InlineData("zwei Listen vergleichen", "compare-lists")]
    [InlineData("Ordner vergleichen", "compare-folders")]
    [InlineData("Prüfsumme", "file-hash")]
    [InlineData("Logdatei live mitlesen", "tail-follow-log")]
    [InlineData("Ereignis-ID Zeitraum", "event-log-filter")]
    [InlineData("Dienste Starttyp automatisch", "services-start-type")]
    [InlineData("PATH Umgebungsvariable", "env-path")]
    [InlineData("Zwischenablage", "clipboard")]
    [InlineData("Funktion Pipeline Eingabe", "pipeline-function")]
    [InlineData("Splatting", "splatting")]
    [InlineData("Modul laden", "script-module")]
    [InlineData("Hintergrund Job", "background-job")]
    [InlineData("ForEach-Object -Parallel", "parallel-tasks")]
    [InlineData("Write-Host oder Write-Output", "output-streams")]
    [InlineData("Fortschrittsbalken", "progress-bar")]
    [InlineData("eigene Funktion mit WhatIf", "should-process")]
    [InlineData("UTF-8 BOM", "encoding-bom")]
    [InlineData("Invoke-Command anderer Computer", "remoting-basics")]
    [InlineData("Ja Nein Abfrage", "yes-no-question")]
    [InlineData("Substring IndexOf", "string-substring")]
    [InlineData("Liste ohne +=", "array-list")]
    [InlineData("Seriennummer Modell", "computer-inventory")]
    [InlineData("richtigen Befehl finden", "find-commands")]
    [InlineData("Exitcode prüfen", "external-exit-code")]
    // English
    [InlineData("measure run time", "measure-time")]
    [InlineData("calendar week", "iso-week")]
    [InlineData("random password", "random-password")]
    [InlineData("compare two lists", "compare-lists")]
    [InlineData("installed programs", "installed-software")]
    [InlineData("port open", "port-test")]
    [InlineData("progress bar", "progress-bar")]
    [InlineData("background job", "background-job")]
    [InlineData("clipboard", "clipboard")]
    [InlineData("remove duplicates from a list", "unique-values")]
    [InlineData("uptime", "uptime")]
    [InlineData("scheduled task", "scheduled-task")]
    [InlineData("regex capture group", "regex-capture-groups")]
    [InlineData("splatting parameters", "splatting")]
    [InlineData("exit code", "external-exit-code")]
    public void HowTo_search_finds_new_recipes_among_the_first_three(string query, string expectedId)
    {
        var hits = HowToIndex.Default.Search(query, 10);
        foreach (var h in hits.Take(5)) _out.WriteLine($"{h.Score,6:0.0} {h.Recipe.Id} {h.Recipe.Title.De}");
        Assert.Contains(hits.Take(3), h => h.Recipe.Id == expectedId);
    }
}
