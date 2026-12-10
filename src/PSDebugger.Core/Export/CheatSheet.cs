using PSDebugger.Core.Localization;

namespace PSDebugger.Core.Export;

/// <summary>
/// A printable PowerShell cheat sheet (PDF) in German or English. Written by this program offline;
/// the content is fixed text, nothing is looked up on the internet.
/// </summary>
public static class CheatSheet
{
    private sealed record Entry(string Code, string De, string En, bool IsCode = true);
    private sealed record Section(string De, string En, Entry[] Entries);

    private static readonly Section[] Sections =
    {
        new("Grundregeln und Hilfe", "Basics and help", new Entry[]
        {
            new("Get-Command *service*", "Befehle suchen (Platzhalter erlaubt). Cmdlets heißen Verb-Nomen, z. B. Get-Service.", "Find commands (wildcards allowed). Cmdlets are named verb-noun, e.g. Get-Service."),
            new("Get-Help Get-ChildItem -Examples", "Beispiele zu einem Befehl anzeigen (-Full für alles).", "Show examples for a command (-Full for everything)."),
            new("Get-Process | Get-Member", "Welche Eigenschaften und Methoden haben die Objekte?", "Which properties and methods do the objects have?"),
            new("Get-Alias gci", "Wofür steht ein Alias? In Skripten besser den vollen Namen schreiben.", "What does an alias stand for? Write the full name in scripts."),
        }),
        new("Variablen und Werte", "Variables and values", new Entry[]
        {
            new("$name = 'Anna'; $zahl = 5", "Variablen beginnen mit $. = ist Zuweisung, kein Vergleich.", "Variables start with $. = assigns, it does not compare."),
            new("\"Hallo $name\"   'Hallo $name'", "Doppelte Anführungszeichen setzen Variablen ein, einfache nicht.", "Double quotes expand variables, single quotes do not."),
            new("\"Anzahl: $($liste.Count)\"", "Ausdrücke im Text brauchen $( ).", "Expressions inside a string need $( )."),
            new("$liste = @(1, 2, 3); $liste[0]; $liste[-1]", "Array: Index beginnt bei 0, -1 ist das letzte Element.", "Array: index starts at 0, -1 is the last element."),
            new("$h = @{ Name = 'PC1'; Ram = 16 }; $h.Name", "Hashtable mit Schlüssel und Wert.", "Hashtable with keys and values."),
            new("[int]'42'   [datetime]'2024-05-01'", "In einen Typ umwandeln.", "Convert to a type."),
            new("1KB  1MB  1GB", "Größeneinheiten (1MB = 1048576).", "Size units (1MB = 1048576).", false),
        }),
        new("Vergleiche und Logik", "Comparisons and logic", new Entry[]
        {
            new("-eq -ne -gt -ge -lt -le", "gleich, ungleich, größer, größer-gleich, kleiner, kleiner-gleich. > ist Umleitung in eine Datei!", "equal, not equal, greater, greater or equal, less, less or equal. > redirects to a file!", false),
            new("'Datei.txt' -like '*.txt'", "Platzhaltervergleich (* und ?).", "Wildcard comparison (* and ?)."),
            new("'abc123' -match '\\d+'; $Matches[0]", "Regulärer Ausdruck; Treffer stehen in $Matches.", "Regular expression; matches are in $Matches."),
            new("$liste -contains 3   3 -in $liste", "Ist ein Wert in einer Liste?", "Is a value in a list?"),
            new("-and  -or  -not  !", "Bedingungen verknüpfen. -ceq, -clike: Groß/klein beachten.", "Combine conditions. -ceq, -clike: case-sensitive.", false),
            new("$null -eq $wert", "$null links schreiben, damit es auch bei Listen stimmt.", "Put $null on the left so it also works for lists."),
        }),
        new("Bedingungen", "Conditions", new Entry[]
        {
            new("if ($x -gt 10) { 'groß' } elseif ($x -gt 5) { 'mittel' } else { 'klein' }", "Bedingung in runden, Anweisungen in geschweiften Klammern.", "Condition in parentheses, statements in braces."),
            new("switch ($farbe) { 'rot' { 'Stopp' } 'grün' { 'Los' } default { '?' } }", "Mehrere Fälle; mit -Wildcard oder -Regex auch Muster.", "Several cases; with -Wildcard or -Regex also patterns."),
        }),
        new("Schleifen", "Loops", new Entry[]
        {
            new("for ($i = 1; $i -le 10; $i++) { $i }", "Zählschleife. -le statt <=.", "Counting loop. -le instead of <=."),
            new("foreach ($datei in $dateien) { $datei.Name }", "Jedes Element einer Liste.", "Every element of a list."),
            new("$dateien | ForEach-Object { $_.Name }", "Dasselbe in der Pipeline; $_ ist das aktuelle Objekt.", "The same in the pipeline; $_ is the current object."),
            new("while ($wert -lt 100) { $wert *= 2 }", "Solange die Bedingung stimmt. Die Variable muss sich ändern, sonst Endlosschleife.", "While the condition holds. The variable must change, otherwise it loops forever."),
            new("do { $eingabe = Read-Host 'Ja?' } until ($eingabe -eq 'ja')", "Läuft mindestens einmal.", "Runs at least once."),
            new("break   continue", "Schleife verlassen / nächster Durchlauf.", "Leave the loop / next iteration."),
        }),
        new("Pipeline", "Pipeline", new Entry[]
        {
            new("Get-Service | Where-Object Status -eq 'Running'", "Filtern.", "Filter."),
            new("Get-Process | Sort-Object WS -Descending | Select-Object -First 5 Name, WS", "Sortieren und Eigenschaften auswählen.", "Sort and select properties."),
            new("Get-ChildItem -File | Measure-Object Length -Sum", "Zählen, Summe, Mittelwert.", "Count, sum, average."),
            new("Get-Service | Group-Object Status", "Gruppieren.", "Group."),
            new("... | Format-Table Name, Status -AutoSize", "Format-* immer ganz am Ende – danach sind es keine echten Objekte mehr.", "Format-* always last – afterwards they are no longer real objects.", false),
            new("Select-Object -ExpandProperty Name", "Nur den Wert statt eines Objekts mit einer Eigenschaft.", "Just the value instead of an object with one property."),
            new("Get-ChildItem -Filter *.log", "Möglichst früh filtern (links) ist schneller als Where-Object.", "Filter as early as possible (left), it is faster than Where-Object."),
        }),
        new("Dateien und Ordner", "Files and folders", new Entry[]
        {
            new("Get-ChildItem C:\\Daten -Recurse -File -Filter *.txt", "Dateien suchen (-Directory für Ordner, -Force auch versteckte).", "Find files (-Directory for folders, -Force also hidden ones)."),
            new("Test-Path $pfad", "Gibt es den Pfad?", "Does the path exist?"),
            new("Join-Path $env:TEMP 'test.txt'", "Pfade sicher zusammensetzen.", "Build paths safely."),
            new("New-Item -ItemType Directory -Path $ordner -Force", "Ordner anlegen.", "Create a folder."),
            new("Copy-Item $quelle $ziel -WhatIf", "-WhatIf zeigt nur, was passieren würde (nur bei Befehlen, die es unterstützen).", "-WhatIf only shows what would happen (only for commands that support it)."),
            new("Remove-Item $pfad -Recurse -WhatIf", "Löschen erst mit -WhatIf prüfen. Es gibt keinen Papierkorb!", "Check deleting with -WhatIf first. There is no recycle bin!"),
            new("Get-Content $datei   Set-Content $datei $text -Encoding UTF8   Add-Content", "Lesen, überschreiben, anhängen. Kodierung angeben.", "Read, overwrite, append. Specify the encoding."),
            new("$daten | Out-File bericht.txt", "Ausgabe in eine Datei schreiben.", "Write output to a file."),
        }),
        new("Funktionen", "Functions", new Entry[]
        {
            new("function Get-Doppelt { param([int]$Zahl = 1) return $Zahl * 2 }", "Funktion mit typisiertem Parameter und Standardwert.", "Function with a typed parameter and a default value."),
            new("Get-Doppelt -Zahl 5     Get-Doppelt 5", "Aufruf ohne Klammern und ohne Kommas!", "Call without parentheses and without commas!"),
            new("param([Parameter(Mandatory)][string]$Pfad)", "Pflichtparameter.", "Mandatory parameter."),
            new(". .\\Hilfsfunktionen.ps1", "Dot-Sourcing: Funktionen einer Datei im aktuellen Bereich laden.", "Dot sourcing: load a file's functions into the current scope."),
        }),
        new("Automatische Variablen", "Automatic variables", new Entry[]
        {
            new("$_  $PSItem", "Aktuelles Objekt in der Pipeline.", "Current object in the pipeline.", false),
            new("$?  $LASTEXITCODE  $Error[0]", "Hat der letzte Befehl geklappt? / Exitcode eines Programms / letzter Fehler.", "Did the last command succeed? / exit code of a program / last error.", false),
            new("$PSScriptRoot  $PWD  $HOME", "Ordner des Skripts / aktueller Ordner / Benutzerordner.", "Folder of the script / current folder / user folder.", false),
            new("$PSVersionTable.PSVersion", "Welche PowerShell-Version läuft?", "Which PowerShell version is running?"),
            new("$true  $false  $null", "Wahr, falsch, nichts.", "True, false, nothing.", false),
        }),
        new("Häufige Aliase", "Common aliases", new Entry[]
        {
            new("gci ls dir = Get-ChildItem   cd = Set-Location   gc cat = Get-Content", "", "", false),
            new("? = Where-Object   % = ForEach-Object   select = Select-Object   sort = Sort-Object", "", "", false),
            new("gps = Get-Process   gsv = Get-Service   cls = Clear-Host   echo = Write-Output", "", "", false),
            new("cp copy = Copy-Item   mv move = Move-Item   rm del = Remove-Item", "In Skripten die vollen Namen verwenden – Aliase sind schwerer lesbar und teils nicht überall vorhanden.", "Use the full names in scripts – aliases are harder to read and not available everywhere.", false),
        }),
        new("Fehler und Sicherheit", "Errors and safety", new Entry[]
        {
            new("try { Get-Item $p -ErrorAction Stop } catch { \"Fehler: $_\" }", "catch fängt nur Fehler, die das Skript beenden – daher -ErrorAction Stop.", "catch only catches terminating errors – hence -ErrorAction Stop."),
            new("Get-ExecutionPolicy -List", "Ausführungsrichtlinie nur ansehen. Sie nicht ohne Grund lockern (kein Bypass).", "Only look at the execution policy. Do not loosen it without a reason (no Bypass)."),
            new("Unblock-File .\\skript.ps1", "Heruntergeladene Datei freigeben – nur wenn du ihr vertraust.", "Unblock a downloaded file – only if you trust it."),
            new("Stop-Service Spooler -WhatIf", "Dienste und Systemeinstellungen ändern braucht Adminrechte – erst mit -WhatIf prüfen.", "Changing services and system settings needs admin rights – check with -WhatIf first."),
        }),
    };

    public static PdfWriter Build(AppLanguage language)
    {
        bool de = language != AppLanguage.English;
        var pdf = new PdfWriter
        {
            Title = de ? "PowerShell-Spickzettel" : "PowerShell cheat sheet",
            FooterText = de ? "PowerShell-Spickzettel – PowerShell Debugger (offline erstellt)" : "PowerShell cheat sheet – PowerShell Debugger (created offline)",
        };
        pdf.Heading(pdf.Title);
        pdf.Paragraph(de ? "Die wichtigsten Befehle und Regeln auf einen Blick. Beispiele zum Abtippen – vor Befehlen, die etwas ändern, immer erst mit -WhatIf prüfen."
                         : "The most important commands and rules at a glance. Examples to type in – always check commands that change something with -WhatIf first.", PdfWriter.Grey, size: 9);
        foreach (var s in Sections)
        {
            pdf.Heading(de ? s.De : s.En, 2);
            foreach (var e in s.Entries)
            {
                pdf.Code(e.Code, indent: 6, color: PdfWriter.Blue, size: 8.5);
                var text = de ? e.De : e.En;
                if (!string.IsNullOrEmpty(text)) pdf.Paragraph(text, indent: 18, size: 8.5);
                pdf.Space(2);
            }
        }
        return pdf;
    }

    /// <summary>Code snippets that are complete PowerShell (pieces separated by three spaces); for tests.</summary>
    public static IEnumerable<string> Snippets =>
        Sections.SelectMany(s => s.Entries).Where(e => e.IsCode).SelectMany(e => e.Code.Split("   ", StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Code entries with their German and English descriptions (for the "how do I" search).</summary>
    public static IEnumerable<(string Code, string De, string En)> Entries =>
        Sections.SelectMany(s => s.Entries).Where(e => e.IsCode).Select(e => (e.Code, e.De, e.En));

    /// <summary>Every text on the sheet in one language; for tests.</summary>
    public static IEnumerable<string> Texts(AppLanguage language) =>
        Sections.SelectMany(s => new[] { language == AppLanguage.English ? s.En : s.De }
            .Concat(s.Entries.SelectMany(e => new[] { e.Code, language == AppLanguage.English ? e.En : e.De })));
}
