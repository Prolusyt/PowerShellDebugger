<#
.SYNOPSIS
    Builds the offline copy of the Microsoft PowerShell documentation (data/MicrosoftDocs/powershell-docs.zip).

.DESCRIPTION
    Source: https://github.com/MicrosoftDocs/PowerShell-Docs - the text behind
    learn.microsoft.com/powershell (cmdlet reference, about_ topics and the "Learn"/scripting articles).
    The documentation is licensed under Creative Commons Attribution 4.0 (CC BY 4.0), code samples under
    MIT; both licence texts are copied into the pack and the source and commit are recorded.

    The pack holds the Markdown files unchanged (images are left out to keep it small) plus index.json:
    one entry per page (id, version, kind, module, title, description) and the table of contents of
    the conceptual articles. The program reads it offline; nothing is downloaded at run time.

    Maintainer tool: needs git and network access only while building the pack.

.PARAMETER Source
    An existing clone of PowerShell-Docs. Without it the repository is cloned (sparse, shallow) into
    a temporary folder.

.PARAMETER Versions
    Reference versions to include.
#>
[CmdletBinding()]
param(
    [string]$Source,
    [string[]]$Versions = @('5.1', '7.4', '7.6'),
    [string]$Output = (Join-Path $PSScriptRoot '../data/MicrosoftDocs/powershell-docs.zip')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

if (-not $Source) {
    $Source = Join-Path ([IO.Path]::GetTempPath()) ('psdocs-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    git clone -q --depth 1 --filter=blob:none --sparse https://github.com/MicrosoftDocs/PowerShell-Docs.git $Source
    if ($LASTEXITCODE) { throw 'git clone failed' }
    $dirs = @($Versions | ForEach-Object { "reference/$_" }) + 'reference/docs-conceptual' + 'reference/includes'
    git -C $Source sparse-checkout set @dirs
    if ($LASTEXITCODE) { throw 'git sparse-checkout failed' }
}
$ref = Join-Path $Source 'reference'
$commit = (git -C $Source log -1 --format=%H).Trim()
$date = (git -C $Source log -1 --format=%cs).Trim()

function Read-FrontMatter([string]$text) {
    $fm = @{}
    if ($text -match '^﻿?---\r?\n(?<y>[\s\S]*?)\r?\n---') {
        foreach ($line in $Matches.y -split '\r?\n') {
            if ($line -match '^(?<k>[A-Za-z][\w .-]*):\s*(?<v>.*)$') {
                $fm[$Matches.k.Trim()] = $Matches.v.Trim().Trim('"', "'")
            }
        }
    }
    return $fm
}

function Get-Body([string]$text) {
    if ($text -match '^﻿?---\r?\n[\s\S]*?\r?\n---\r?\n') { return $text.Substring($Matches[0].Length) }
    return $text
}

# first paragraph after a heading such as "## SYNOPSIS" / "## Short description"
function Get-SectionParagraph([string]$body, [string]$headingPattern) {
    $m = [regex]::Match($body, "(?im)^##\s+$headingPattern\s*$\r?\n(?<p>[\s\S]*?)(\r?\n\s*\r?\n|\r?\n#)")
    if (-not $m.Success) { return '' }
    return (($m.Groups['p'].Value -split '\r?\n' | ForEach-Object { $_.Trim() }) -join ' ').Trim()
}

function Get-Title([hashtable]$fm, [string]$body, [string]$fallback) {
    $m = [regex]::Match($body, '(?m)^#\s+(.+?)\s*$')
    if ($m.Success) { return $m.Groups[1].Value.Trim() }
    if ($fm['title']) { return $fm['title'] }
    return $fallback
}

$docs = New-Object System.Collections.Generic.List[object]
$files = New-Object System.Collections.Generic.List[object]   # (id, full path)

foreach ($v in $Versions) {
    $vdir = Join-Path $ref $v
    if (-not (Test-Path -LiteralPath $vdir)) { throw "Missing reference folder: $vdir" }
    foreach ($f in Get-ChildItem -LiteralPath $vdir -Recurse -Filter '*.md' -File) {
        $rel = [IO.Path]::GetRelativePath($ref, $f.FullName).Replace('\', '/')
        $parts = $rel.Split('/')               # 5.1/Module/Cmdlet.md or 5.1/Module/About/about_X.md
        if ($parts.Count -lt 3) { continue }
        $module = $parts[1]
        $text = [IO.File]::ReadAllText($f.FullName)
        $fm = Read-FrontMatter $text
        $body = Get-Body $text
        $name = [IO.Path]::GetFileNameWithoutExtension($f.Name)
        if ($parts.Count -ge 4 -and $parts[2] -eq 'About') {
            if ($name -eq 'About') { continue }
            $kind = 'about'
            $desc = Get-SectionParagraph $body 'Short description'
            if (-not $desc) { $desc = $fm['description'] }
        }
        elseif ($name -eq $module) {
            $kind = 'module'
            $desc = $fm['description']
            if (-not $desc) { $desc = Get-SectionParagraph $body ([regex]::Escape($module) + '\s+Description') }
        }
        else {
            $kind = 'cmdlet'
            $desc = Get-SectionParagraph $body 'SYNOPSIS'
        }
        $id = $rel.Substring(0, $rel.Length - 3)
        $title = if ($kind -eq 'cmdlet' -or $kind -eq 'about') { $name } else { Get-Title $fm $body $name }
        $docs.Add([ordered]@{ id = $id; version = $v; kind = $kind; module = $module; title = $title; description = [string]$desc })
        $files.Add(@($id, $f.FullName))
    }
}

$concept = Join-Path $ref 'docs-conceptual'
foreach ($f in Get-ChildItem -LiteralPath $concept -Recurse -Filter '*.md' -File) {
    $rel = [IO.Path]::GetRelativePath($ref, $f.FullName).Replace('\', '/')
    if ($rel -match '/(media|includes)/') { continue }
    $text = [IO.File]::ReadAllText($f.FullName)
    $fm = Read-FrontMatter $text
    $body = Get-Body $text
    $id = $rel.Substring(0, $rel.Length - 3)
    $docs.Add([ordered]@{ id = $id; version = ''; kind = 'article'; module = ''; title = (Get-Title $fm $body $f.BaseName); description = [string]$fm['description'] })
    $files.Add(@($id, $f.FullName))
}

# --- table of contents of the conceptual articles (toc.yml, indentation based) -----------------
function Read-Toc([string]$path, [string]$baseId) {
    $root = [ordered]@{ title = ''; children = (New-Object System.Collections.Generic.List[object]) }
    $stack = New-Object System.Collections.Generic.List[object]
    $current = $null
    foreach ($line in [IO.File]::ReadAllLines($path)) {
        if ($line -match '^(?<i>\s*)-\s+(?<k>\w+):\s*(?<v>.*)$') {
            $indent = $Matches.i.Length
            $current = [ordered]@{ title = ''; id = $null; href = $null; children = (New-Object System.Collections.Generic.List[object]) }
            while ($stack.Count -gt 0 -and $stack[$stack.Count - 1][0] -ge $indent) { $stack.RemoveAt($stack.Count - 1) }
            $parent = if ($stack.Count -gt 0) { $stack[$stack.Count - 1][1] } else { $root }
            $parent.children.Add($current)
            $stack.Add(@($indent, $current))
            $k = $Matches.k; $v = $Matches.v
        }
        elseif ($line -match '^\s+(?<k>\w+):\s*(?<v>.*)$' -and $current) { $k = $Matches.k; $v = $Matches.v }
        else { continue }
        $v = $v.Trim().Trim('"', "'")
        if ($k -eq 'name') { $current.title = $v }
        elseif ($k -eq 'href' -and $v) {
            if ($v -match '^https?://') { $current.href = $v }
            elseif ($v -match '\.md$') { $current.id = ($baseId + '/' + $v.Substring(0, $v.Length - 3)) -replace '/\./', '/' }
        }
    }
    return $root.children
}
$ids = @{}; foreach ($d in $docs) { $ids[$d.id.ToLowerInvariant()] = $true }
$toc = Read-Toc (Join-Path $concept 'toc.yml') 'docs-conceptual'

# [!INCLUDE [title](../../includes/x.md)] → the text of the included file (the site does the same)
function Expand-Includes([string]$text, [string]$file) {
    $dir = Split-Path -Parent $file
    return [regex]::Replace($text, '\[!INCLUDE\s*\[[^\]]*\]\((?<p>[^)]+)\)\]', {
        param($m)
        $path = [IO.Path]::GetFullPath((Join-Path $dir $m.Groups['p'].Value))
        if (-not (Test-Path -LiteralPath $path)) { return '' }
        $inc = [IO.File]::ReadAllText($path)
        if ($inc -match '^\uFEFF?---\r?\n[\s\S]*?\r?\n---\r?\n') { $inc = $inc.Substring($Matches[0].Length) }
        return $inc.Trim()
    })
}

# --- write the pack ----------------------------------------------------------------------------
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Path (Split-Path $Output) -Force | Out-Null
if (Test-Path -LiteralPath $Output) { Remove-Item -LiteralPath $Output -Force }
$zip = [IO.Compression.ZipFile]::Open($Output, 'Create')
try {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    function Add-Text([string]$name, [string]$text) {
        $e = $zip.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
        $s = $e.Open(); try { $b = $utf8.GetBytes($text); $s.Write($b, 0, $b.Length) } finally { $s.Dispose() }
    }
    foreach ($pair in $files) {
        Add-Text ("docs/" + $pair[0] + '.md') (Expand-Includes ([IO.File]::ReadAllText($pair[1])) $pair[1])
    }
    foreach ($lic in 'LICENSE.md', 'LICENSE-CODE.md') {
        $p = Join-Path $Source $lic
        if (Test-Path -LiteralPath $p) { Add-Text $lic ([IO.File]::ReadAllText($p)) }
    }
    $index = [ordered]@{
        schemaVersion = 1
        source        = 'https://github.com/MicrosoftDocs/PowerShell-Docs'
        site          = 'https://learn.microsoft.com/powershell/'
        commit        = $commit
        date          = $date
        license       = 'Documentation: Creative Commons Attribution 4.0 International (CC BY 4.0). Code samples: MIT. (c) Microsoft Corporation.'
        versions      = $Versions
        docs          = $docs
        toc           = $toc
    }
    Add-Text 'index.json' ($index | ConvertTo-Json -Depth 30 -Compress)
}
finally { $zip.Dispose() }

$missingToc = 0
function Test-Toc($items) { foreach ($i in $items) { if ($i.id -and -not $ids.ContainsKey($i.id.ToLowerInvariant())) { $script:missingToc++ }; Test-Toc $i.children } }
Test-Toc $toc
Write-Host ("{0} pages ({1}), toc links without a page: {2}, commit {3} ({4})" -f $docs.Count, (($docs | Group-Object { $_.kind } | ForEach-Object { "$($_.Count) $($_.Name)" }) -join ', '), $missingToc, $commit.Substring(0, 7), $date)
Write-Host ("{0}  ({1:N1} MB)" -f $Output, ((Get-Item -LiteralPath $Output).Length / 1MB))
