# Data file schemas (version 1)

All data files are UTF-8 JSON (no BOM), `"schemaVersion": 1`. Every user-visible
text is a localized object `{"de": "...", "en": "..."}` (German is primary and must
always be present; English must also be present). German texts use real umlauts
(ä ö ü ß), simple beginner-friendly language, "du"-form.

## 1. Knowledge base sections — `data/KnowledgeBase/sections/<ID>-<name>.json`

```json
{
  "schemaVersion": 1,
  "id": "A",
  "order": 1,
  "title": { "de": "PowerShell-Grundlagen", "en": "PowerShell basics" },
  "topics": [
    {
      "id": "a-get-command",
      "title": { "de": "Get-Command", "en": "Get-Command" },
      "keywords": ["Get-Command", "gcm", "Befehl finden", "find command"],
      "definition": { "de": "...", "en": "..." },
      "syntax": "Get-Command [[-Name] <String[]>] [-Verb <String[]>] [-Noun <String[]>]",
      "example": {
        "code": "Get-Command -Noun Service",
        "explanation": { "de": "...", "en": "..." }
      },
      "moreExamples": [ { "code": "...", "explanation": { "de": "...", "en": "..." } } ],
      "parameters": [ { "name": "-Noun", "description": { "de": "...", "en": "..." } } ],
      "commonMistakes": [
        { "wrong": "Get-Command Service", "right": "Get-Command -Noun Service",
          "explanation": { "de": "...", "en": "..." } }
      ],
      "expectedBehavior": { "de": "...", "en": "..." },
      "schoolNote": { "de": "...", "en": "..." },
      "exercises": [
        { "task": { "de": "...", "en": "..." },
          "solutions": [ { "code": "...", "explanation": { "de": "...", "en": "..." } } ] }
      ],
      "related": ["a-get-help"]
    }
  ]
}
```

* `id` – unique, kebab-case, prefixed with the lower-case section letter.
* `syntax` – plain code text (may be multi-line with `\n`).
* `moreExamples`, `schoolNote`, `exercises`, `related` are optional; all other fields are required.
  `parameters` may be `[]` for non-command topics (e.g. "Arrays").
* `commonMistakes[].wrong` / `right` may be empty strings when not code-related.

## 2. Command explanations — `data/KnowledgeBase/commands.json`

Used by Explain-Script mode and the pipeline visualizer.

```json
{
  "schemaVersion": 1,
  "commands": [
    {
      "name": "Get-ChildItem",
      "aliases": ["gci", "ls", "dir"],
      "module": "Microsoft.PowerShell.Management",
      "summary": { "de": "Listet Dateien und Ordner an einem Ort auf.", "en": "..." },
      "output": { "de": "Dateiobjekte (FileInfo) und Ordnerobjekte (DirectoryInfo) – keine reinen Namen.", "en": "..." },
      "outputTypes": ["System.IO.FileInfo", "System.IO.DirectoryInfo"],
      "parameters": {
        "Path":    { "de": "Startordner, dessen Inhalt aufgelistet wird.", "en": "..." },
        "Recurse": { "de": "Durchsucht auch alle Unterordner.", "en": "..." }
      },
      "sideEffects": "none",
      "requiresAdmin": "no",
      "supportsWhatIf": false,
      "availability": "both",
      "windowsOnly": false,
      "kbTopic": "f-get-childitem"
    }
  ]
}
```

* `sideEffects`: `none | output | filesystem | service | process | registry | system | network | eventlog | scheduledtask | security`.
* `requiresAdmin`: `no | sometimes | yes`.
* `availability`: `both | ps51 | ps7` (Windows PowerShell 5.1 only / PowerShell 7 only).
* `outputTypes`: full .NET type names (or `PSCustomObject`, `None`, `FormatData`).

## 3. Type descriptions — `data/KnowledgeBase/types.json`

```json
{
  "schemaVersion": 1,
  "types": [
    {
      "name": "System.IO.FileInfo",
      "shortName": "FileInfo",
      "description": { "de": "...", "en": "..." },
      "properties": [ { "name": "Length", "type": "long", "description": { "de": "Dateigröße in Bytes.", "en": "..." } } ],
      "methods":    [ { "name": "Delete", "signature": "void Delete()", "description": { "de": "...", "en": "..." } } ]
    }
  ]
}
```

## 4. School examples — `Examples/Schulbeispiele/index.json`

```json
{
  "schemaVersion": 1,
  "examples": [
    {
      "id": "01-get-myservice",
      "folder": "01-Get-MyService",
      "title": { "de": "...", "en": "..." },
      "description": { "de": "...", "en": "..." },
      "topics": ["h-get-service", "i-param"],
      "files": [
        {
          "file": "Get-MyService.ps1",
          "kind": "correct",
          "title": { "de": "...", "en": "..." },
          "description": { "de": "...", "en": "..." },
          "suggestedMode": "practice",
          "parameters": { "substring": "pool" },
          "expectedDiagnostics": [],
          "expectedOutputContains": []
        }
      ]
    }
  ]
}
```

* `kind`: `correct | broken | usage` (usage = demonstrates calling another script).
* `suggestedMode`: `static | practice | real`.
* `expectedDiagnostics`: rule IDs (see rules list) that the analyzer MUST report for this file.
  For `correct` files this lists nothing of severity error.
* Example `.ps1` files are saved as **UTF-8 with BOM** (needed by Windows PowerShell 5.1 for umlauts).

## 4a. "How do I …?" recipes — `data/Learning/howto.json`

```json
{
  "schemaVersion": 1,
  "recipes": [
    {
      "id": "files-larger-than",
      "title": { "de": "Dateien größer als 1 MB finden", "en": "Find files larger than 1 MB" },
      "keywords": ["Größe", "MB", "Length", "-gt"],
      "code": "$Ordner = 'C:\\Temp\\Testdaten'\nGet-ChildItem -Path $Ordner -File -Recurse | ...\n",
      "explanation": { "de": "…", "en": "…" },
      "topic": "f-large-files"
    }
  ]
}
```

`id` must be unique; `topic` (optional) must be a knowledge base topic id. The search also indexes every example
of the knowledge base and the cheat sheet. A unit test analyses every `code` for Windows PowerShell 5.1 and 7 and
fails on any error or warning. Example paths start with `C:\Temp\Testdaten`; when the user has a test-data folder,
inserted snippets point to it instead.

## 5. Diagnostic rule IDs

| ID | Name | Category |
|----|------|----------|
| PSD1001 | Generic syntax error | SyntaxError |
| PSD1002 | Missing closing brace `}` | SyntaxError |
| PSD1003 | Missing closing parenthesis `)` | SyntaxError |
| PSD1004 | Missing closing bracket `]` | SyntaxError |
| PSD1005 | Unclosed string / quotation mark | SyntaxError |
| PSD1006 | Bash `elif`/`elsif`/`else if` instead of `elseif` | SyntaxError (likely) |
| PSD1007 | Bash keyword (`fi`, `then`, `done`, `esac`) | SyntaxError (likely) |
| PSD1008 | `==` / `!=` instead of `-eq` / `-ne` | SyntaxError (likely) |
| PSD1009 | `-not Command` without parentheses | SyntaxError |
| PSD1010 | `param(...)` not at the top of script/function | LikelyLogicError |
| PSD2001 | Unknown command | PotentialProblem |
| PSD2002 | Unknown / misspelled parameter | LikelyLogicError |
| PSD2003 | Ambiguous abbreviated parameter | LikelyLogicError |
| PSD2004 | Invalid parameter value (e.g. `-ItemType Director`) | LikelyLogicError |
| PSD2005 | Script called without `.\` | LikelyLogicError |
| PSD2006 | Comparison operator inside command arguments (`Test-Path $p -eq $false`) | LikelyLogicError |
| PSD2007 | Switch parameter given a separate value (`-Recurse $true`) | LikelyLogicError |
| PSD2009 | Alias used (School Mode suggests full name) | Style |
| PSD2010 | Positional parameter (School Mode suggests named) | Style |
| PSD3001 | Possibly undefined variable | PotentialProblem |
| PSD3002 | Misspelled variable (similar defined name exists) | LikelyLogicError |
| PSD3003 | Suspiciously similar variable names | PotentialProblem |
| PSD3004 | Stray character glued to a variable (`0$dateien`) | LikelyLogicError |
| PSD3005 | Assignment `=` inside a condition | LikelyLogicError |
| PSD3006 | Assignment to an automatic variable | LikelyLogicError |
| PSD3007 | Computed value overwritten before it is used | LikelyLogicError |
| PSD4001 | Relative path depends on current working directory | PotentialProblem |
| PSD4002 | `$PWD` used where `$PSScriptRoot` is meant | PotentialProblem |
| PSD4003 | Path built by concatenation without separator | LikelyLogicError |
| PSD4004 | Malformed path literal | LikelyLogicError |
| PSD4005 | Literal path does not exist on this computer | PotentialProblem |
| PSD4006 | `Join-Path` with more than one child path (not in 5.1) | Compatibility |
| PSD4007 | Recursion into protected Windows folders (access denied expected) | PotentialProblem |
| PSD5001 | `Format-*` output processed further | LikelyLogicError |
| PSD5002 | Assignment instead of comparison in `Where-Object` | LikelyLogicError |
| PSD5003 | `Where-Object`/`ForEach-Object` block does not use `$_` | PotentialProblem |
| PSD5004 | Property removed by earlier `Select-Object` | LikelyLogicError |
| PSD5005 | Unknown property on known object type | LikelyLogicError |
| PSD5006 | `$_` used outside a pipeline block | PotentialProblem |
| PSD5007 | `Write-Host` output piped / assigned | LikelyLogicError |
| PSD5008 | `Select-Object Prop` result used as plain value (needs `-ExpandProperty`) | PotentialProblem |
| PSD5009 | `"$var.Prop"` in a string (needs `$($var.Prop)`) | LikelyLogicError |
| PSD5010 | `Select-Object Prop, …` piped into `Remove-Item` & co. (path lost) | LikelyLogicError |
| PSD6001 | String compared numerically (e.g. `Read-Host` result) | LikelyLogicError |
| PSD6002 | Constant conversion that always fails (`[int]"abc"`) | RuntimeError (predicted) |
| PSD6003 | `>` / `<` used as comparison (is redirection) | LikelyLogicError |
| PSD6004 | `-contains` used for substring test | LikelyLogicError |
| PSD6005 | Wildcard pattern used with `-match` | LikelyLogicError |
| PSD6006 | `-like` without wildcard | Style |
| PSD6007 | `$null` on the right side of comparison | Style |
| PSD6008 | Size compared to `.Length` without KB/MB/GB unit | PotentialProblem |
| PSD6009 | Random upper limit excluded although the text names it (`1 bis 10`) | LikelyLogicError |
| PSD7001 | Endless loop without exit (`while ($true)`) | PotentialProblem |
| PSD7002 | Loop condition variable never changes | LikelyLogicError |
| PSD7003 | `for` loop increments wrong variable / wrong direction | LikelyLogicError |
| PSD7004 | Unreachable code | LikelyLogicError |
| PSD7005 | Off-by-one array bound (`-le $array.Count`) | LikelyLogicError |
| PSD7006 | Indexed loop starts at 1 (first element skipped) | PotentialProblem |
| PSD7007 | `exit` inside a function ends the whole script | PotentialProblem |
| PSD8001 | Destructive file operation | Security |
| PSD8002 | Service modification | Security |
| PSD8003 | Process termination | Security |
| PSD8004 | Registry modification | Security |
| PSD8005 | Execution policy change | Security |
| PSD8006 | Scheduled task change | Security |
| PSD8007 | System configuration change | Security |
| PSD8008 | Download and execute remote code | Security |
| PSD8009 | `Invoke-Expression` usage | Security |
| PSD8010 | Event log writing (needs registered source / admin) | Security |
| PSD9001 | Command/parameter only in PowerShell 7 | Compatibility |
| PSD9002 | Command only in Windows PowerShell 5.1 | Compatibility |
| PSD9003 | Default encoding differs between 5.1 and 7 | Compatibility |
| PSD9004 | PowerShell-7-only syntax (`&&`, `||`, `? :`, `??`, `?.`) | Compatibility |
