# Third-party notices

PowerShell Debugger includes or uses the following third-party components. All of them are
distributed under permissive licenses. No component sends data over the network.

| Component | Used for | License |
|---|---|---|
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) 6.3.0.90 | Code editor control in the GUI | MIT |
| [System.Management.Automation](https://github.com/PowerShell/PowerShell) 7.4.6 (NuGet) | PowerShell parser / AST for the static analysis in the program itself | MIT |
| [PowerShellStandard.Library](https://github.com/PowerShell/PowerShellStandard) 5.1.1 | Compile-time reference for the worker (not redistributed) | MIT |
| [Markdig](https://github.com/xoofx/markdig) 1.6.0 | Displaying the Microsoft documentation (Markdown) in the GUI | BSD 2-Clause |
| System.Text.Encoding.CodePages 8.0.0 | Reading Windows-1252 / OEM encoded scripts | MIT |
| [PSScriptAnalyzer](https://github.com/PowerShell/PSScriptAnalyzer) 1.25.0 (folder `Modules/PSScriptAnalyzer`, includes Newtonsoft.Json – MIT) | Optional extra check "Check with PSScriptAnalyzer", loaded into the local PowerShell | MIT (see `Modules/PSScriptAnalyzer/LICENSE` and `ThirdPartyNotices.txt`) |
| [Pester](https://github.com/pester/Pester) 6.3.0 (folder `Modules/Pester`) | Running Pester tests from the editor | Apache License 2.0 (see `Modules/Pester/LICENSE` and `ThirdPartyNotices.txt`) |
| [.NET 8 runtime and WPF](https://github.com/dotnet/runtime) | Self-contained runtime in the portable package | MIT |

Test-only dependencies (xUnit, Microsoft.NET.Test.Sdk, coverlet) are not part of the package.

## Reference data

The command metadata in `Data/Metadata/commands-ps51.json` and `commands-ps74.json`
(parameter names, aliases, `-WhatIf` support) was generated at build time from Microsoft's
PowerShell reference documentation:

* MicrosoftDocs/PowerShell-Docs – licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)
* MicrosoftDocs/windows-powershell-docs – licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)

Only structured facts (names, parameter lists) were extracted; the explanatory texts in the
knowledge base were written for this project in German and English.

## Microsoft PowerShell documentation (offline copy)

`Data/MicrosoftDocs/powershell-docs.zip` is an unmodified copy of the Markdown text of the
Microsoft PowerShell documentation (learn.microsoft.com/powershell): the cmdlet reference and
about_ topics for Windows PowerShell 5.1, PowerShell 7.4 and 7.6, and the conceptual articles.

* Source: https://github.com/MicrosoftDocs/PowerShell-Docs (the commit and date are recorded in the
  pack's `index.json` and shown in the program)
* © Microsoft Corporation. Documentation licensed under
  [Creative Commons Attribution 4.0 International (CC BY 4.0)](https://creativecommons.org/licenses/by/4.0/);
  code samples under the MIT License. Both licence texts are included in the pack
  (`LICENSE.md`, `LICENSE-CODE.md`).
* Changes: images were left out, `[!INCLUDE]` blocks were inserted into the pages, and an index /
  table of contents was added. The text itself is not changed.

Generator: `build/msdocs-pack.ps1` (only needed to refresh the copy, never at run time).
Generator: `build/tools/fetch_docs_metadata.py` (only needed to refresh the data, never at run time).

PowerShell and Windows are trademarks of Microsoft Corporation. This project is not affiliated
with or endorsed by Microsoft.

## BSD 2-Clause License (Markdig)

Copyright (c) 2018-2019, Alexandre Mutel. All rights reserved.

Redistribution and use in source and binary forms, with or without modification, are permitted
provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of
   conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of
   conditions and the following disclaimer in the documentation and/or other materials provided
   with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR
IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND
FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR
CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER
IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT
OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

## MIT License (AvalonEdit, PowerShell, .NET)

```
Permission is hereby granted, free of charge, to any person obtaining a copy of this software
and associated documentation files (the "Software"), to deal in the Software without
restriction, including without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING
BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

Copyright holders: AvalonEdit – AlphaSierraPapa for the SharpDevelop Team; PowerShell,
PowerShellStandard, .NET – Microsoft Corporation and contributors.
