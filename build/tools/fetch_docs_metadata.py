#!/usr/bin/env python3
"""
Build-time generator (not needed by end users): creates offline command metadata for
Windows PowerShell 5.1 and PowerShell 7.4 from Microsoft's official PowerShell reference
documentation (MicrosoftDocs/PowerShell-Docs and MicrosoftDocs/windows-powershell-docs,
licensed CC BY 4.0). Output: data/Metadata/commands-ps51.json and commands-ps74.json.

The generated files are committed to the repository, so building the application does not
require network access. Re-run only to refresh the data:
    python3 build/tools/fetch_docs_metadata.py
"""
import json
import re
import sys
import os
import urllib.request
from concurrent.futures import ThreadPoolExecutor

RAW = "https://raw.githubusercontent.com"
PSDOCS = RAW + "/MicrosoftDocs/PowerShell-Docs/main/reference/{ver}/{module}/{name}.md"
WINDOCS = RAW + "/MicrosoftDocs/windows-powershell-docs/main/docset/winserver2022-ps/{folder}/{name}.md"

PS_MODULES = {
    "5.1": ["Microsoft.PowerShell.Core", "Microsoft.PowerShell.Management", "Microsoft.PowerShell.Utility",
            "Microsoft.PowerShell.Security", "Microsoft.PowerShell.Diagnostics", "CimCmdlets",
            "Microsoft.PowerShell.Archive", "Microsoft.PowerShell.LocalAccounts", "Microsoft.PowerShell.Host",
            "PowerShellGet", "PSReadLine"],
    "7.4": ["Microsoft.PowerShell.Core", "Microsoft.PowerShell.Management", "Microsoft.PowerShell.Utility",
            "Microsoft.PowerShell.Security", "Microsoft.PowerShell.Diagnostics", "CimCmdlets",
            "Microsoft.PowerShell.Archive", "Microsoft.PowerShell.Host", "PSReadLine", "PowerShellGet"],
}
# Windows-only modules shipped with Windows 10/11 (available in 5.1 and, via compatibility, in 7 on Windows)
WIN_MODULES = {"NetTCPIP": "nettcpip", "DnsClient": "dnsclient", "NetAdapter": "netadapter",
               "ScheduledTasks": "scheduledtasks", "Defender": "defender", "Storage": "storage",
               "NetSecurity": "netsecurity", "PrintManagement": "printmanagement", "International": "international",
               "BitsTransfer": "bitstransfer", "NetConnection": "netconnection"}

LINK_RE = re.compile(r"\[([A-Z][A-Za-z]+-[A-Za-z0-9]+)\]\(([A-Za-z0-9-]+)\.md\)")


def fetch(url):
    try:
        with urllib.request.urlopen(url, timeout=30) as r:
            return r.read().decode("utf-8", "replace")
    except Exception:
        return None


def list_cmdlets(index_md):
    names = []
    for m in LINK_RE.finditer(index_md or ""):
        if m.group(1) == m.group(2) and m.group(1) not in names:
            names.append(m.group(1))
    return names


def section(md, title):
    m = re.search(r"^## " + re.escape(title) + r"\s*$(.*?)(?=^## |\Z)", md, re.S | re.M)
    return m.group(1) if m else ""


def first_paragraph(text):
    text = re.sub(r"```.*?```", "", text, flags=re.S)
    paras = [p.strip() for p in re.split(r"\n\s*\n", text) if p.strip()]
    for p in paras:
        if p.startswith("#") or p.startswith("|"):
            continue
        p = re.sub(r"\s+", " ", p)
        p = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", p)
        return p.replace("**", "").replace("`", "")
    return ""


def parse_cmdlet(md, name, module):
    synopsis = first_paragraph(section(md, "SYNOPSIS"))
    description = first_paragraph(section(md, "DESCRIPTION"))
    syntax_blocks = re.findall(r"```\s*\n(" + re.escape(name) + r"\b.*?)```", section(md, "SYNTAX"), re.S)
    syntax = [re.sub(r"\s+", " ", s).strip() for s in syntax_blocks]
    params = []
    psec = section(md, "PARAMETERS")
    for pm in re.finditer(r"^### -(\w+)\s*$(.*?)(?=^### |\Z)", psec, re.S | re.M):
        pname, body = pm.group(1), pm.group(2)
        if pname in ("CommonParameters",):
            continue
        desc = first_paragraph(body.split("```yaml")[0])
        yamls = re.findall(r"```yaml\s*\n(.*?)```", body, re.S)
        ptype, aliases, values, positions, mandatory, sets, pipeline, dynamic = "", [], [], [], False, [], False, False
        for y in yamls:
            fields = {}
            for line in y.splitlines():
                if ":" in line:
                    k, v = line.split(":", 1)
                    fields[k.strip()] = v.strip()
            ptype = ptype or fields.get("Type", "")
            if fields.get("Aliases") and fields["Aliases"].lower() not in ("none", ""):
                aliases += [a.strip() for a in fields["Aliases"].split(",") if a.strip() and a.strip() not in aliases]
            if fields.get("Accepted values"):
                values += [v.strip() for v in fields["Accepted values"].split(",") if v.strip() and v.strip() not in values]
            pos = fields.get("Position", "")
            if pos.isdigit() and int(pos) not in positions:
                positions.append(int(pos))
            if fields.get("Required", "").lower().startswith("true"):
                mandatory = True
            if fields.get("Parameter Sets"):
                sets += [s.strip() for s in fields["Parameter Sets"].split(",") if s.strip()]
            if fields.get("Accept pipeline input", "").lower().startswith("true"):
                pipeline = True
            if fields.get("Dynamic", "").lower().startswith("true"):
                dynamic = True
        # provider dynamic parameters are documented as normal parameters with a note
        if "dynamic parameter" in body.lower():
            dynamic = True
        params.append({
            "name": pname, "type": ptype, "aliases": aliases, "switch": ptype == "SwitchParameter",
            "positions": positions, "mandatory": mandatory, "pipeline": pipeline, "values": values,
            "dynamic": dynamic, "sets": sets, "description": desc,
        })
    whatif = any(p["name"] == "WhatIf" for p in params)
    return {
        "name": name, "type": "Cmdlet", "module": module, "synopsis": synopsis, "description": description,
        "syntax": syntax, "parameters": params, "supportsShouldProcess": whatif, "cmdletBinding": True,
    }


def build(ver):
    jobs = []
    for module in PS_MODULES[ver]:
        idx = fetch(PSDOCS.format(ver=ver, module=module, name=module))
        for name in list_cmdlets(idx):
            jobs.append((PSDOCS.format(ver=ver, module=module, name=name), name, module))
    for module, folder in WIN_MODULES.items():
        idx = fetch(WINDOCS.format(folder=folder, name=module))
        for name in list_cmdlets(idx):
            jobs.append((WINDOCS.format(folder=folder, name=name), name, module))

    def work(job):
        url, name, module = job
        md = fetch(url)
        if not md:
            return None
        try:
            return parse_cmdlet(md, name, module)
        except Exception as ex:
            print("parse failed", name, ex, file=sys.stderr)
            return None

    with ThreadPoolExecutor(max_workers=12) as ex:
        results = [r for r in ex.map(work, jobs) if r]
    seen, commands = set(), []
    for r in results:
        if r["name"].lower() in seen:
            continue
        seen.add(r["name"].lower())
        commands.append(r)
    commands.sort(key=lambda c: c["name"].lower())
    return {
        "schemaVersion": 1, "source": "docs", "psVersion": ver, "edition": "Desktop" if ver == "5.1" else "Core",
        "license": "Generated from Microsoft PowerShell documentation (CC BY 4.0): https://github.com/MicrosoftDocs/PowerShell-Docs and https://github.com/MicrosoftDocs/windows-powershell-docs",
        "commands": commands,
    }


if __name__ == "__main__":
    out_dir = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "data", "Metadata")
    os.makedirs(out_dir, exist_ok=True)
    for ver, fname in (("5.1", "commands-ps51.json"), ("7.4", "commands-ps74.json")):
        data = build(ver)
        with open(os.path.join(out_dir, fname), "w", encoding="utf-8") as f:
            json.dump(data, f, ensure_ascii=False, separators=(",", ":"))
        print(ver, len(data["commands"]), "commands")
