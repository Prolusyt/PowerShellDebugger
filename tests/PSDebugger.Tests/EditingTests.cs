using PSDebugger.Core.Editing;
using Xunit;

namespace PSDebugger.Tests;

public class EditingTests
{
    private const string Script = """
param(
    [string]$Pfad = 'C:\Daten',
    [switch]$Force
)

#region Hilfsfunktionen
function Get-Groesse {
    param([string]$Datei)
    $info = Get-Item -Path $Datei
    return $info.Length
}
#endregion

<#
  Mehrzeiliger Kommentar
#>
$summe = 0
foreach ($datei in Get-ChildItem -Path $Pfad -File) {
    if ($datei.Length -gt 1kb) {
        $summe += Get-Groesse -Datei $datei.FullName
    }
}
Write-Host "Summe: $summe"
$script:summe = 1
$env:Pfad = 'x'
""";

    private static int At(string text, string marker, int delta = 1) => text.IndexOf(marker, StringComparison.Ordinal) + delta;

    [Fact]
    public void Outline_lists_param_block_region_and_function_with_parameters()
    {
        var nav = new CodeNavigator(Script);
        var outline = nav.Outline();
        Assert.Equal("param", outline[0].Name);
        Assert.Equal(new[] { "$Pfad", "$Force" }, outline[0].Children.Select(c => c.Name));
        var region = Assert.Single(outline, o => o.Kind == OutlineKind.Region);
        Assert.Equal("Hilfsfunktionen", region.Name);
        var fn = Assert.Single(region.Children);
        Assert.Equal("Get-Groesse", fn.Name);
        Assert.Equal("($Datei)".Replace("$", ""), fn.Detail.Replace("$", ""));
        Assert.Equal(Script.IndexOf("Get-Groesse {", StringComparison.Ordinal), fn.NameOffset);
    }

    [Fact]
    public void Outline_nests_class_members()
    {
        var nav = new CodeNavigator("class Auto {\n  [string]$Marke\n  [void] Fahren([int]$km) { }\n}\nenum Farbe { Rot; Blau }");
        var outline = nav.Outline();
        Assert.Equal(new[] { "Auto", "Farbe" }, outline.Select(o => o.Name));
        Assert.Equal(new[] { OutlineKind.Property, OutlineKind.Method }, outline[0].Children.Select(c => c.Kind));
        Assert.Equal("Fahren", outline[0].Children[1].Name);
    }

    [Fact]
    public void Folds_cover_multiline_blocks_regions_and_block_comments_only()
    {
        var nav = new CodeNavigator(Script);
        var folds = nav.Folds();
        Assert.Contains(folds, f => f.IsRegion && f.Label == "Hilfsfunktionen");
        Assert.Contains(folds, f => f.Label.StartsWith("<#") && Script.Substring(f.StartOffset, 2) == "<#");
        Assert.Contains(folds, f => Script[f.StartOffset] == '(' && f.StartOffset == Script.IndexOf("param(", StringComparison.Ordinal) + 5);
        // the one-line param([string]$Datei) is not foldable
        Assert.DoesNotContain(folds, f => f.StartOffset == Script.IndexOf("param([string]", StringComparison.Ordinal) + 5);
        Assert.Equal(folds.OrderBy(f => f.StartOffset).Select(f => f.StartOffset), folds.Select(f => f.StartOffset));
        Assert.All(folds, f => Assert.True(f.EndOffset > f.StartOffset));
    }

    [Fact]
    public void Folds_survive_unbalanced_braces_while_typing()
    {
        var nav = new CodeNavigator("function A {\n  if ($x) {\n    1\n");
        Assert.NotNull(nav.Folds());
    }

    [Fact]
    public void Occurrences_of_a_variable_include_scope_prefix_string_use_and_named_parameter_but_not_env()
    {
        var nav = new CodeNavigator(Script);
        var occ = nav.Occurrences(At(Script, "$summe = 0"));
        Assert.All(occ, o => Assert.Equal("summe", Script.Substring(o.StartOffset, o.Length)));
        Assert.Equal(4, occ.Count); // = 0, +=, "…$summe", $script:summe
        Assert.True(occ[0].IsDefinition);

        var pfad = nav.Occurrences(At(Script, "$Pfad = 'C"));
        Assert.Equal(2, pfad.Count); // param + -Path $Pfad; $env:Pfad is something else
        Assert.DoesNotContain(pfad, o => o.StartOffset > Script.IndexOf("$env:", StringComparison.Ordinal));

        // the function parameter $Datei and the named argument -Datei of the call – but not the
        // script-level $datei of the foreach loop (same name, other scope)
        var datei = nav.Occurrences(At(Script, "$Datei)"));
        Assert.Equal(3, datei.Count);
        Assert.Contains(datei, o => Script.Substring(o.StartOffset - 1, 6) == "-Datei");
        var loop = nav.Occurrences(At(Script, "$datei in"));
        Assert.Equal(3, loop.Count); // foreach ($datei …), $datei.Length, $datei.FullName
        Assert.True(loop[0].IsDefinition);
    }

    [Fact]
    public void Occurrences_and_definition_of_a_function()
    {
        var nav = new CodeNavigator(Script);
        int call = At(Script, "Get-Groesse -Datei", 3);
        var sym = nav.SymbolAt(call);
        Assert.Equal(SymbolKind.Function, sym!.Kind);
        var occ = nav.Occurrences(call);
        Assert.Equal(2, occ.Count);
        var def = nav.Definition(call);
        Assert.Equal(Script.IndexOf("Get-Groesse {", StringComparison.Ordinal), def!.StartOffset);
    }

    [Fact]
    public void Cmdlets_are_commands_without_definition()
    {
        var nav = new CodeNavigator(Script);
        int at = At(Script, "Write-Host", 2);
        Assert.Equal(SymbolKind.Command, nav.SymbolAt(at)!.Kind);
        Assert.Null(nav.Definition(at));
        Assert.False(nav.Rename(at, "Foo").Ok);
    }

    [Fact]
    public void Definition_of_a_variable_prefers_the_enclosing_function()
    {
        var text = "$info = 1\nfunction F {\n  $info = 2\n  $info\n}\n$info";
        var nav = new CodeNavigator(text);
        Assert.Equal(text.IndexOf("$info = 2", StringComparison.Ordinal) + 1, nav.Definition(text.IndexOf("  $info\n", StringComparison.Ordinal) + 3)!.StartOffset);
        Assert.Equal(1, nav.Definition(text.LastIndexOf("$info", StringComparison.Ordinal) + 1)!.StartOffset);
    }

    [Fact]
    public void Rename_variable_produces_edits_for_all_occurrences()
    {
        var nav = new CodeNavigator(Script);
        var r = nav.Rename(At(Script, "$summe = 0"), "$gesamt");
        Assert.True(r.Ok);
        var renamed = Apply(Script, r);
        Assert.Contains("$gesamt = 0", renamed);
        Assert.Contains("$gesamt += Get-Groesse", renamed);
        Assert.Contains("\"Summe: $gesamt\"", renamed);
        Assert.Contains("$script:gesamt = 1", renamed);
        Assert.DoesNotContain("$summe", renamed);
        Assert.Empty(new CodeNavigator(renamed).Parsed.Errors);
    }

    [Fact]
    public void Rename_function_parameter_renames_named_arguments()
    {
        var nav = new CodeNavigator(Script);
        var renamed = Apply(Script, nav.Rename(At(Script, "$Datei)"), "Pfadname"));
        Assert.Contains("param([string]$Pfadname)", renamed);
        Assert.Contains("Get-Groesse -Pfadname $datei.FullName", renamed);
        Assert.Contains("Get-Item -Path $Pfadname", renamed);
    }

    [Fact]
    public void Rename_function_renames_definition_and_calls()
    {
        var nav = new CodeNavigator(Script);
        var renamed = Apply(Script, nav.Rename(At(Script, "Get-Groesse {", 2), "Get-DateiGroesse"));
        Assert.Contains("function Get-DateiGroesse {", renamed);
        Assert.Contains("$summe += Get-DateiGroesse -Datei", renamed);
    }

    [Theory]
    [InlineData("$_", "x", "ide.rename.automatic")]
    [InlineData("$summe = 0", "1abc", "ide.rename.invalidVariable")]
    [InlineData("$summe = 0", "null", "ide.rename.automatic")]
    [InlineData("Get-Groesse {", "Get Groesse", "ide.rename.invalidFunction")]
    public void Rename_rejects_invalid_names(string marker, string newName, string key)
    {
        var text = Script + "\n1..3 | ForEach-Object { $_ }";
        var nav = new CodeNavigator(text);
        var r = nav.Rename(At(text, marker), newName);
        Assert.False(r.Ok);
        Assert.Equal(key, r.MessageKey);
    }

    [Fact]
    public void Rename_warns_when_the_new_name_exists()
    {
        var nav = new CodeNavigator(Script);
        var r = nav.Rename(At(Script, "$summe = 0"), "Pfad");   // script parameter, same scope
        Assert.True(r.Ok);
        Assert.Equal("ide.rename.exists", r.MessageKey);
        // $info exists only inside Get-Groesse: no conflict at script level
        Assert.Null(nav.Rename(At(Script, "$summe = 0"), "info").MessageKey);
    }

    [Fact]
    public void Expand_selection_grows_step_by_step_to_the_document()
    {
        var text = "foreach ($f in $liste) {\n    Write-Host \"Name: $f\"\n}";
        var nav = new CodeNavigator(text);
        int caret = text.IndexOf("Name", StringComparison.Ordinal) + 1;
        var steps = new List<string>();
        (int s, int e) sel = (caret, caret);
        for (int i = 0; i < 12; i++)
        {
            var next = nav.ExpandSelection(sel.s, sel.e);
            if (next == null) break;
            Assert.True(next.Value.Item2 - next.Value.Item1 > sel.e - sel.s);
            sel = next.Value;
            steps.Add(text[sel.s..sel.e]);
        }
        Assert.Equal("Name", steps[0]);
        Assert.Contains("Name: $f", steps);            // string content
        Assert.Contains("\"Name: $f\"", steps);        // string
        Assert.Contains("Write-Host \"Name: $f\"", steps);
        Assert.Equal(text, steps[^1]);
    }

    [Fact]
    public void Breadcrumbs_show_the_nesting()
    {
        var nav = new CodeNavigator(Script);
        var crumbs = nav.Breadcrumbs(At(Script, "$summe += ", 3)).Select(c => c.Label).ToList();
        Assert.Equal(new[] { "foreach ($datei in Get-ChildItem -Path $Pfad -File)", "if ($datei.Length -gt 1kb)" }, crumbs);
        Assert.Equal(new[] { "function Get-Groesse" }, nav.Breadcrumbs(At(Script, "$info = Get-Item", 2)).Select(c => c.Label));
        var pipe = new CodeNavigator("Get-Process | ForEach-Object {\n  $_.Name\n}");
        Assert.Equal(new[] { "ForEach-Object { }" }, pipe.Breadcrumbs(34).Select(c => c.Label));
    }

    [Fact]
    public void Live_template_expands_with_indentation_and_caret()
    {
        var fe = LiveTemplates.Find("fe")!;
        var (text, caret) = LiveTemplates.Expand(fe, "    ", "", "\r\n");
        Assert.Equal("foreach ($item in ) {\r\n        \r\n    }", text);
        Assert.Equal("foreach ($item in ".Length, caret);
        var (wrapped, _) = LiveTemplates.Expand(LiveTemplates.Find("if")!, "", "Write-Host 1\nWrite-Host 2");
        Assert.Equal("if () {\n    Write-Host 1\n    Write-Host 2\n}", wrapped);
        Assert.All(LiveTemplates.All, t => Assert.Single(LiveTemplates.All, x => string.Equals(x.Abbreviation, t.Abbreviation, StringComparison.OrdinalIgnoreCase)));
        // every template is valid PowerShell once expanded
        foreach (var t in LiveTemplates.All)
        {
            var (code, _) = LiveTemplates.Expand(t, "");
            if (t.Abbreviation is "fo" or "wo" or "so") code = "1 | " + code;
            if (t.Abbreviation == "elseif") code = "if ($true) { } " + code.Replace("()", "($true)");
            code = code.Replace("()", "($true)").Replace("-lt ;", "-lt 3;").Replace("-Path  -File", "-Path . -File").Replace("Path ) {", "Path .) {").Replace("in ) {", "in 1) {").Replace("class  {", "class K {").Replace("= \n", "= 1\n").Replace("($)", "(1)").Replace("[string]$\n", "[string]$x\n").Replace("$_. }", "$_.Name }");
            Assert.True(new CodeNavigator(code).Parsed.Errors.Length == 0, t.Abbreviation + ":\n" + code + "\n" + string.Join("\n", new CodeNavigator(code).Parsed.Errors.Select(e => e.Message)));
        }
    }

    [Fact]
    public void Project_search_finds_text_and_todos_and_skips_build_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), "psdbg-ide-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "sub"));
            Directory.CreateDirectory(Path.Combine(root, "bin"));
            File.WriteAllText(Path.Combine(root, "a.ps1"), "# TODO: Pfad prüfen\nGet-ChildItem -Path C:\\\n<# FIXME später #>\n");
            File.WriteAllText(Path.Combine(root, "sub", "b.psm1"), "function Get-Pfad { 'Pfad' }\n");
            File.WriteAllText(Path.Combine(root, "bin", "c.ps1"), "Pfad\n");
            File.WriteAllBytes(Path.Combine(root, "d.txt"), new byte[] { 0x50, 0x00, 0x66, 0x00, 0x01 });

            var files = ProjectSearch.Files(root).Select(f => Path.GetRelativePath(root, f)).ToList();
            Assert.Contains("a.ps1", files);
            Assert.Contains(Path.Combine("sub", "b.psm1"), files);
            Assert.DoesNotContain(files, f => f.StartsWith("bin"));

            var hits = ProjectSearch.FindInFiles(root, "pfad", regex: false, matchCase: false, wholeWord: true);
            Assert.Equal(2, hits.Count); // "Pfad" in a.ps1 (TODO line) and 'Pfad' in b.psm1, not Get-Pfad (whole word), not bin/
            Assert.Contains(hits, h => h.Path.EndsWith("a.ps1") && h.Line == 1);
            Assert.Empty(ProjectSearch.FindInFiles(root, "pfad", regex: false, matchCase: true, wholeWord: false).Where(h => h.Path.EndsWith("d.txt")));
            Assert.Equal(3, ProjectSearch.FindInFiles(root, "P[f]ad", regex: true, matchCase: true, wholeWord: false).Count);

            var todos = ProjectSearch.TodosInFolder(root);
            Assert.Equal(new[] { ("TODO", 1, "Pfad prüfen"), ("FIXME", 3, "später") }, todos.Select(t => (t.Kind, t.Line, t.Text)));
        }
        finally { Directory.Delete(root, true); }
    }

    private static string Apply(string text, RenameResult r)
    {
        Assert.True(r.Ok, r.MessageKey);
        foreach (var e in r.Edits.OrderByDescending(e => e.StartOffset))
            text = text.Remove(e.StartOffset, e.Length).Insert(e.StartOffset, e.NewText);
        return text;
    }
}

public class InlineValuesTests
{
    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase)
    { ["summe"] = "6", ["i"] = "3", ["name"] = "\"Anna\"", ["lang"] = new string('x', 100) };

    [Fact]
    public void Shows_values_on_lines_up_to_the_paused_line()
    {
        var text = "$summe = 0\nforeach ($i in 1..3) {\n    $summe += $i\n}\n$name = 'Anna'\n";
        var r = PSDebugger.Core.Editing.InlineValues.Compute(text, 3, Values);
        Assert.Equal("$summe = 6", r[1]);
        Assert.Equal("$i = 3", r[2]);
        Assert.Equal("$summe = 6   $i = 3", r[3]);
        Assert.False(r.ContainsKey(5)); // after the paused line: not run yet
    }

    [Fact]
    public void Only_the_current_function_and_long_values_are_shortened()
    {
        var text = "$name = 'x'\nfunction F($i) {\n    $lang = $i\n    $i\n}\nF 3\n";
        var inF = PSDebugger.Core.Editing.InlineValues.Compute(text, 4, Values);
        Assert.False(inF.ContainsKey(1));         // outside the function
        Assert.Equal("$i = 3", inF[2]);
        Assert.StartsWith("$lang = xxx", inF[3]);
        Assert.EndsWith("…   $i = 3", inF[3]);
        var top = PSDebugger.Core.Editing.InlineValues.Compute(text, 6, Values);
        Assert.Equal("$name = \"Anna\"", top[1]);
        Assert.False(top.ContainsKey(3));         // inside the function: not the script scope
        Assert.Empty(PSDebugger.Core.Editing.InlineValues.Compute("$_ ; $true", 1, Values));
    }
}
