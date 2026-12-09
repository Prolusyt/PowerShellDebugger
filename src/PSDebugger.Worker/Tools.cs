using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Management.Automation.Runspaces;
using System.Text;

namespace PSDebugger.Worker
{
    /// <summary>Non-execution helper requests (parsing, metadata, help, safe evaluation, PSScriptAnalyzer).</summary>
    public static class Tools
    {
        /// <summary>Parses with THIS engine's parser (used to verify Windows PowerShell 5.1 syntax).</summary>
        public static object Parse(string text)
        {
            Parser.ParseInput(text, out _, out var errors);
            var list = new List<object>();
            foreach (var e in errors)
            {
                list.Add(new Dictionary<string, object>
                {
                    { "errorId", e.ErrorId }, { "message", e.Message },
                    { "line", e.Extent.StartLineNumber }, { "column", e.Extent.StartColumnNumber },
                    { "endLine", e.Extent.EndLineNumber }, { "endColumn", e.Extent.EndColumnNumber },
                    { "incompleteInput", e.IncompleteInput }
                });
            }
            return new Dictionary<string, object> { { "errors", list } };
        }

        private static readonly string[] DefaultDetailModules =
        {
            "Microsoft.PowerShell.Core", "Microsoft.PowerShell.Management", "Microsoft.PowerShell.Utility", "Microsoft.PowerShell.Security",
            "Microsoft.PowerShell.Diagnostics", "CimCmdlets", "NetTCPIP", "DnsClient", "NetAdapter", "ScheduledTasks",
            "Microsoft.PowerShell.LocalAccounts", "Microsoft.PowerShell.Archive", "Storage", "Defender", "PowerShellGet", "PSReadLine",
            "Microsoft.PowerShell.Host", "NetConnection", "NetSecurity", "PrintManagement", "International", "Appx", "BitsTransfer"
        };

        /// <summary>Exports the locally available command metadata to a JSON file (cache for the analyzer).</summary>
        public static object ExportMetadata(WorkerSession session, string outFile, List<object> detailModules)
        {
            var detail = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in DefaultDetailModules) detail.Add(m);
            if (detailModules != null) foreach (var m in detailModules) detail.Add(Convert.ToString(m, CultureInfo.InvariantCulture));

            var info = session.RunToolScript("@($PSVersionTable.PSVersion.ToString(), [string]$PSVersionTable.PSEdition)", null);
            var commands = session.RunToolScript("Get-Command -CommandType Alias, Function, Cmdlet, Filter -ErrorAction SilentlyContinue", null);
            var list = new List<object>();
            int detailed = 0;
            foreach (var o in commands)
            {
                if (!(o?.BaseObject is CommandInfo ci)) continue;
                var d = new Dictionary<string, object>
                {
                    { "name", ci.Name },
                    { "type", ci.CommandType.ToString() },
                    { "module", ci.ModuleName ?? "" }
                };
                if (ci is AliasInfo ai)
                {
                    d["aliasOf"] = ai.Definition ?? "";
                }
                else if (detail.Contains(ci.ModuleName ?? "") || string.IsNullOrEmpty(ci.ModuleName))
                {
                    try
                    {
                        var ps = DescribeParameters(ci);
                        d["parameters"] = ps;
                        bool whatIf = false;
                        foreach (Dictionary<string, object> p in ps) if ((string)p["name"] == "WhatIf") whatIf = true;
                        d["supportsShouldProcess"] = whatIf;
                        d["cmdletBinding"] = ci.CommandType == CommandTypes.Cmdlet || (ci is FunctionInfo fi && fi.CmdletBinding);
                        detailed++;
                    }
                    catch (Exception ex)
                    {
                        d["parameterError"] = ex.Message;
                    }
                }
                list.Add(d);
            }
            var root = new Dictionary<string, object>
            {
                { "schemaVersion", 1 },
                { "source", "local" },
                { "psVersion", info.Count > 0 ? Convert.ToString(info[0]) : "" },
                { "edition", info.Count > 1 ? Convert.ToString(info[1]) : "" },
                { "generated", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) },
                { "commands", list }
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile)));
            File.WriteAllText(outFile, MiniJson.Serialize(root), new UTF8Encoding(false));
            return new Dictionary<string, object> { { "count", list.Count }, { "detailed", detailed }, { "file", outFile } };
        }

        private static List<object> DescribeParameters(CommandInfo ci)
        {
            var result = new List<object>();
            if (ci.Parameters == null) return result;
            foreach (var kv in ci.Parameters)
            {
                var pm = kv.Value;
                var positions = new List<object>();
                var sets = new List<object>();
                bool mandatory = false;
                bool pipeline = false;
                foreach (var set in pm.ParameterSets)
                {
                    sets.Add(set.Key);
                    if (set.Value.Position >= 0) positions.Add(set.Value.Position);
                    if (set.Value.IsMandatory) mandatory = true;
                    if (set.Value.ValueFromPipeline || set.Value.ValueFromPipelineByPropertyName) pipeline = true;
                }
                var values = new List<object>();
                foreach (var attr in pm.Attributes)
                {
                    if (attr is ValidateSetAttribute vs) foreach (var v in vs.ValidValues) values.Add(v);
                }
                var t = pm.ParameterType;
                var et = t.IsArray ? t.GetElementType() : t;
                if (values.Count == 0 && et != null && et.IsEnum) foreach (var n in Enum.GetNames(et)) values.Add(n);
                result.Add(new Dictionary<string, object>
                {
                    { "name", pm.Name },
                    { "type", t.FullName ?? t.Name },
                    { "aliases", new List<object>(pm.Aliases) },
                    { "switch", pm.SwitchParameter },
                    { "positions", positions },
                    { "mandatory", mandatory },
                    { "pipeline", pipeline },
                    { "values", values },
                    { "dynamic", pm.IsDynamic },
                    { "sets", sets }
                });
            }
            return result;
        }

        public static object GetHelpText(WorkerSession session, string name, bool full)
        {
            var r = session.RunToolScript(
                "param($n, $f) $h = if ($f) { Get-Help -Name $n -Full -ErrorAction Stop } else { Get-Help -Name $n -ErrorAction Stop }; $h | Out-String -Width 110",
                new Dictionary<string, object> { { "n", name }, { "f", full } });
            var sb = new StringBuilder();
            foreach (var o in r) sb.Append(Convert.ToString(o, CultureInfo.CurrentCulture));
            return new Dictionary<string, object> { { "text", sb.ToString() } };
        }

        public static object ResolveCommands(WorkerSession session, List<object> names)
        {
            var result = new List<object>();
            foreach (var n in names)
            {
                string name = Convert.ToString(n, CultureInfo.InvariantCulture);
                var r = session.RunToolScript("param($n) Get-Command -Name $n -ErrorAction SilentlyContinue | Select-Object -First 1", new Dictionary<string, object> { { "n", name } });
                if (r.Count > 0 && r[0]?.BaseObject is CommandInfo ci)
                {
                    result.Add(new Dictionary<string, object>
                    {
                        { "name", name }, { "found", true }, { "type", ci.CommandType.ToString() },
                        { "source", ci is ApplicationInfo app ? app.Path : (ci.ModuleName ?? "") }
                    });
                }
                else result.Add(new Dictionary<string, object> { { "name", name }, { "found", false } });
            }
            return result;
        }

        private static Runspace _evalRunspace;
        private static readonly object EvalLock = new object();

        /// <summary>Evaluates a SAFE expression (checked by <see cref="SafeExpression"/>) with a timeout.</summary>
        public static object EvaluateSafe(string expression, int timeoutMs)
        {
            string violation = SafeExpression.Check(expression, false);
            if (violation != null) return new Dictionary<string, object> { { "blocked", true }, { "reason", violation } };
            lock (EvalLock)
            {
                if (_evalRunspace == null)
                {
                    _evalRunspace = RunspaceFactory.CreateRunspace(InitialSessionState.CreateDefault2());
                    _evalRunspace.Open();
                }
                using (var ps = PowerShell.Create())
                {
                    ps.Runspace = _evalRunspace;
                    ps.AddScript(expression);
                    var async = ps.BeginInvoke();
                    if (!async.AsyncWaitHandle.WaitOne(timeoutMs))
                    {
                        ps.Stop();
                        return new Dictionary<string, object> { { "error", "Zeitüberschreitung bei der Auswertung." } };
                    }
                    PSDataCollection<PSObject> output;
                    try { output = ps.EndInvoke(async); }
                    catch (Exception ex) { return new Dictionary<string, object> { { "error", (ex.InnerException ?? ex).Message } }; }
                    if (ps.Streams.Error.Count > 0)
                        return new Dictionary<string, object> { { "error", ps.Streams.Error[0].ToString() } };
                    object value = output.Count == 0 ? null : output.Count == 1 ? (object)output[0] : output;
                    var lines = new List<object>();
                    foreach (var o in output) lines.Add(ValueInspector.Display(o));
                    return new Dictionary<string, object>
                    {
                        { "value", ValueInspector.Display(value) },
                        { "type", ValueInspector.TypeName(output.Count > 1 ? new object[output.Count] : value) },
                        { "items", lines }
                    };
                }
            }
        }

        /// <summary>Runs the bundled PSScriptAnalyzer (if present) on a file.</summary>
        public static object RunScriptAnalyzer(WorkerSession session, string path, string modulePath)
        {
            const string script = @"
param($ModulePath, $Path)
$ErrorActionPreference = 'Stop'
if (-not (Get-Module -Name PSScriptAnalyzer)) {
    try {
        Import-Module -Name $ModulePath -ErrorAction Stop
    }
    catch {
        # Fallback when the execution policy blocks the module's .psm1: load the binary module directly.
        $root = Split-Path -Path $ModulePath -Parent
        $sub = if ($PSVersionTable.PSVersion.Major -ge 7) { 'PSv7' } else { '' }
        $dll = Join-Path -Path (Join-Path -Path $root -ChildPath $sub) -ChildPath 'Microsoft.Windows.PowerShell.ScriptAnalyzer.dll'
        Import-Module -Name $dll -ErrorAction Stop
    }
}
# PSScriptAnalyzer writes a harmless 'PowerShellVersion' error in a runspace without a console host
$ErrorActionPreference = 'Continue'
Invoke-ScriptAnalyzer -Path $Path -ErrorAction SilentlyContinue | ForEach-Object {
    [pscustomobject]@{
        RuleName = [string]$_.RuleName
        Severity = [string]$_.Severity
        Line     = [int]$_.Line
        Column   = [int]$_.Column
        EndLine  = [int]$_.Extent.EndLineNumber
        EndColumn = [int]$_.Extent.EndColumnNumber
        Message  = [string]$_.Message
        Text     = [string]$_.Extent.Text
        Fix      = if ($_.SuggestedCorrections) { [string](@($_.SuggestedCorrections)[0].Text) } else { $null }
        FixLine  = if ($_.SuggestedCorrections) { [int](@($_.SuggestedCorrections)[0].StartLineNumber) } else { 0 }
        FixColumn = if ($_.SuggestedCorrections) { [int](@($_.SuggestedCorrections)[0].StartColumnNumber) } else { 0 }
        FixEndLine = if ($_.SuggestedCorrections) { [int](@($_.SuggestedCorrections)[0].EndLineNumber) } else { 0 }
        FixEndColumn = if ($_.SuggestedCorrections) { [int](@($_.SuggestedCorrections)[0].EndColumnNumber) } else { 0 }
    }
}";
            var r = session.RunToolScript(script, new Dictionary<string, object> { { "ModulePath", modulePath }, { "Path", path } });
            var list = new List<object>();
            foreach (var o in r)
            {
                var d = new Dictionary<string, object>();
                foreach (var p in o.Properties) d[p.Name] = p.Value is int i ? (object)i : Convert.ToString(p.Value, CultureInfo.InvariantCulture);
                list.Add(d);
            }
            return list;
        }
    }
}
