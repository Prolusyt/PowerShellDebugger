using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Editing;

/// <summary>
/// A code template: type the abbreviation and press Tab (or choose it with Ctrl+J).
/// "$END$" marks where the caret goes, "$SELECTION$" is replaced by the selected text.
/// </summary>
public sealed record LiveTemplate(string Abbreviation, string DescriptionDe, string DescriptionEn, string Body)
{
    public string Description => Loc.Pick(DescriptionDe, DescriptionEn);
}

public static class LiveTemplates
{
    public static IReadOnlyList<LiveTemplate> All { get; } = new List<LiveTemplate>
    {
        new("func", "Erweiterte Funktion mit Parametern", "Advanced function with parameters",
            "function Verb-Noun {\n    [CmdletBinding()]\n    param(\n        [Parameter(Mandatory)]\n        [string]$Name\n    )\n\n    $END$\n}"),
        new("funch", "Funktion mit Hilfe-Kommentar", "Function with comment-based help",
            "<#\n.SYNOPSIS\n    Kurzbeschreibung.\n.DESCRIPTION\n    Ausführliche Beschreibung.\n.PARAMETER Name\n    Beschreibung des Parameters.\n.EXAMPLE\n    Verb-Noun -Name 'Test'\n#>\nfunction Verb-Noun {\n    [CmdletBinding()]\n    param(\n        [Parameter(Mandatory)]\n        [string]$Name\n    )\n\n    $END$\n}"),
        new("shouldp", "Funktion mit -WhatIf/-Confirm (ShouldProcess)", "Function with -WhatIf/-Confirm (ShouldProcess)",
            "function Verb-Noun {\n    [CmdletBinding(SupportsShouldProcess)]\n    param(\n        [Parameter(Mandatory)]\n        [string]$Path\n    )\n\n    if ($PSCmdlet.ShouldProcess($Path, 'Aktion')) {\n        $END$\n    }\n}"),
        new("param", "param-Block", "param block", "param(\n    [Parameter(Mandatory)]\n    [string]$$END$\n)"),
        new("if", "if-Anweisung", "if statement", "if ($END$) {\n    $SELECTION$\n}"),
        new("ife", "if/else-Anweisung", "if/else statement", "if ($END$) {\n    $SELECTION$\n}\nelse {\n    \n}"),
        new("elseif", "elseif-Zweig", "elseif branch", "elseif ($END$) {\n    \n}"),
        new("fe", "foreach-Schleife", "foreach loop", "foreach ($item in $END$) {\n    $SELECTION$\n}"),
        new("for", "for-Schleife mit Zähler", "for loop with counter", "for ($i = 0; $i -lt $END$; $i++) {\n    $SELECTION$\n}"),
        new("while", "while-Schleife", "while loop", "while ($END$) {\n    $SELECTION$\n}"),
        new("dowhile", "do/while-Schleife", "do/while loop", "do {\n    $SELECTION$\n} while ($END$)"),
        new("switch", "switch-Anweisung", "switch statement", "switch ($END$) {\n    'Wert1' { }\n    'Wert2' { }\n    default { }\n}"),
        new("try", "try/catch", "try/catch", "try {\n    $SELECTION$$END$\n}\ncatch {\n    Write-Error \"Fehler: $($_.Exception.Message)\"\n}"),
        new("tryf", "try/catch/finally", "try/catch/finally", "try {\n    $SELECTION$$END$\n}\ncatch {\n    Write-Error \"Fehler: $($_.Exception.Message)\"\n}\nfinally {\n    \n}"),
        new("fo", "ForEach-Object in der Pipeline", "ForEach-Object in the pipeline", "ForEach-Object { $END$ }"),
        new("wo", "Where-Object in der Pipeline", "Where-Object in the pipeline", "Where-Object { $_.$END$ }"),
        new("so", "Select-Object mit Eigenschaften", "Select-Object with properties", "Select-Object -Property $END$"),
        new("pso", "[PSCustomObject] anlegen", "Create a [PSCustomObject]", "[PSCustomObject]@{\n    Name = $END$\n}"),
        new("ht", "Hashtable", "Hashtable", "@{\n    $END$\n}"),
        new("arr", "Leeres Array / Liste", "Empty array / list", "$liste = [System.Collections.Generic.List[object]]::new()$END$"),
        new("region", "#region-Block", "#region block", "#region $END$\n$SELECTION$\n#endregion"),
        new("help", "Hilfe-Kommentar", "Comment-based help", "<#\n.SYNOPSIS\n    $END$\n.DESCRIPTION\n    \n.EXAMPLE\n    \n#>"),
        new("rh", "Eingabe mit Read-Host", "Input with Read-Host", "$antwort = Read-Host -Prompt '$END$'"),
        new("wh", "Ausgabe mit Write-Host", "Output with Write-Host", "Write-Host \"$END$\""),
        new("wv", "Write-Verbose", "Write-Verbose", "Write-Verbose \"$END$\""),
        new("tp", "Test-Path-Prüfung", "Test-Path check", "if (Test-Path -Path $END$) {\n    \n}"),
        new("gci", "Dateien suchen (Get-ChildItem)", "Find files (Get-ChildItem)", "Get-ChildItem -Path $END$ -File -Recurse -ErrorAction SilentlyContinue"),
        new("class", "Klasse", "Class", "class $END$ {\n    [string]$Name\n\n    [string] ToString() {\n        return $this.Name\n    }\n}"),
    };

    public static LiveTemplate? Find(string abbreviation) =>
        All.FirstOrDefault(t => string.Equals(t.Abbreviation, abbreviation, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The text to insert and the caret position in it. Continuation lines get the indentation
    /// of the line the template is inserted into.
    /// </summary>
    public static (string text, int caret) Expand(LiveTemplate template, string indentation, string selection = "", string newline = "\n")
    {
        var body = template.Body;
        if (selection.Length > 0)
        {
            var selLines = selection.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
            var common = selLines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
            selection = string.Join("\n    ", selLines.Select(l => l.Length >= common ? l[common..] : l.TrimStart()));
        }
        body = body.Replace("$SELECTION$", selection);
        int caret = body.IndexOf("$END$", StringComparison.Ordinal);
        body = body.Replace("$END$", "");
        if (caret < 0) caret = body.Length;
        var lines = body.Split('\n');
        var sb = new System.Text.StringBuilder();
        int caretOut = 0, pos = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(newline);
                if (lines[i].Length > 0) sb.Append(indentation);
            }
            if (caret >= pos && caret <= pos + lines[i].Length)
                caretOut = sb.Length + (caret - pos);
            sb.Append(lines[i]);
            pos += lines[i].Length + 1;
        }
        return (sb.ToString(), caretOut);
    }
}
