# Third-party notices

PowerShell Debugger includes or uses the following third-party components. All of them are
distributed under permissive licenses. No component sends data over the network.

| Component | Used for | License |
|---|---|---|
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) 6.3.0.90 | Code editor control in the GUI | MIT |
| [System.Management.Automation](https://github.com/PowerShell/PowerShell) 7.4.6 (NuGet) | PowerShell parser / AST for the static analysis in the program itself | MIT |
| [PowerShellStandard.Library](https://github.com/PowerShell/PowerShellStandard) 5.1.1 | Compile-time reference for the worker (not redistributed) | MIT |
| System.Text.Encoding.CodePages 8.0.0 | Reading Windows-1252 / OEM encoded scripts | MIT |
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
Generator: `build/tools/fetch_docs_metadata.py` (only needed to refresh the data, never at run time).

PowerShell and Windows are trademarks of Microsoft Corporation. This project is not affiliated
with or endorsed by Microsoft.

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
