using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Process = System.Diagnostics.Process;
using Debugger = System.Management.Automation.Debugger;
using System.Globalization;
using System.IO;
using System.Management.Automation;
using System.Management.Automation.Language;
using System.Management.Automation.Runspaces;
using System.Linq;
using System.Text;
using System.Threading;

namespace PSDebugger.Worker
{
    /// <summary>
    /// One worker process = one session. Receives requests from the controlling application,
    /// executes scripts in a dedicated runspace with the real PowerShell debugger attached and
    /// reports events. Requests that must run in the debugger context (variables, evaluation,
    /// call stack) are queued to the pipeline thread while the script is stopped.
    /// </summary>
    public sealed class WorkerSession : IInputProvider
    {
        private readonly PipeChannel _channel;
        private readonly OutputBatcher _out;
        private readonly DebugHost _host;
        private readonly ValueInspector _inspector = new ValueInspector();
        private readonly BlockingCollection<Dictionary<string, object>> _stopQueue = new BlockingCollection<Dictionary<string, object>>();
        private readonly object _stateLock = new object();

        private Runspace _runspace;
        private PowerShell _ps;
        private Thread _runThread;
        private volatile string _state = "idle"; // idle | running | stopped
        private volatile bool _stopRequested;
        private volatile bool _transparentPause;
        private List<object> _pendingBreakpoints;
        private string _scriptPath;
        private bool _justMyCode = true;
        private List<CallStackFrame> _frames = new List<CallStackFrame>();
        private DateTime _runStart;
        private string _runMode;

        // input handling
        private readonly object _inputLock = new object();
        private ManualResetEventSlim _inputEvent;
        private string _inputValue;
        private bool _inputCancelled;
        private int _inputSeq;

        private Runspace _consoleRunspace;
        private List<Breakpoint> _coverageBreakpoints;
        private Runspace _toolsRunspace;
        private readonly object _toolsLock = new object();

        public WorkerSession(PipeChannel channel)
        {
            _channel = channel;
            _out = new OutputBatcher(channel);
            _host = new DebugHost(_out, this);
        }

        // ------------------------------------------------------------------ main loop

        public void Loop()
        {
            _channel.SendEvent("ready", HelloInfo());
            while (true)
            {
                var msg = _channel.Receive();
                if (msg == null) break;
                if (msg.Count == 0) continue;
                string cmd = msg.Str("cmd");
                if (cmd == "shutdown") { Respond(msg, true, null, null); break; }
                try
                {
                    Dispatch(cmd, msg);
                }
                catch (Exception ex)
                {
                    Respond(msg, false, null, ex.GetType().Name + ": " + ex.Message);
                }
            }
            // controller went away: make sure nothing keeps running
            try { _stopRequested = true; CancelInput(); _ps?.BeginStop(null, null); } catch { }
            _stopQueue.CompleteAdding();
            _out.Dispose();
        }

        private void Dispatch(string cmd, Dictionary<string, object> msg)
        {
            switch (cmd)
            {
                case "hello":
                    Respond(msg, true, HelloInfo(), null);
                    return;
                case "run":
                    StartRun(msg);
                    return;
                case "input":
                    ProvideInput(msg);
                    Respond(msg, true, null, null);
                    return;
                case "stop":
                    RequestStop();
                    Respond(msg, true, null, null);
                    return;
                case "consoleReset":
                    lock (_stateLock)
                    {
                        if (_state == "idle" && _consoleRunspace != null)
                        {
                            try { _consoleRunspace.Debugger.DebuggerStop -= OnDebuggerStop; _consoleRunspace.Dispose(); } catch { }
                            _consoleRunspace = null;
                        }
                    }
                    Respond(msg, true, null, null);
                    return;
                case "pause":
                    RequestPause();
                    Respond(msg, true, null, null);
                    return;
                case "resume":
                case "variables":
                case "expand":
                case "evaluate":
                case "callstack":
                    if (_state == "stopped") _stopQueue.Add(msg);
                    else Respond(msg, false, null, "Das Skript ist nicht angehalten.");
                    return;
                case "setBreakpoints":
                    SetBreakpointsRequest(msg);
                    return;
                case "parse":
                case "metadata":
                case "help":
                case "evalSafe":
                case "pssa":
                case "resolveCommands":
                    // tool requests run on the thread pool with their own runspace
                    ThreadPool.QueueUserWorkItem(_ => RunTool(cmd, msg));
                    return;
                default:
                    Respond(msg, false, null, "Unbekannter Befehl: " + cmd);
                    return;
            }
        }

        private void Respond(Dictionary<string, object> request, bool ok, object result, string error)
        {
            var m = new Dictionary<string, object>
            {
                { "id", request.ContainsKey("id") ? request["id"] : null },
                { "ok", ok }
            };
            if (result != null) m["result"] = result;
            if (error != null) m["error"] = error;
            _out.Flush();
            _channel.Send(m);
        }

        private Dictionary<string, object> HelloInfo()
        {
            var info = new Dictionary<string, object>();
            try
            {
                var table = typeof(PSObject).Assembly.GetType("System.Management.Automation.PSVersionInfo");
                var verProp = table?.GetProperty("PSVersion", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                info["psVersion"] = Convert.ToString(verProp?.GetValue(null), CultureInfo.InvariantCulture);
            }
            catch { info["psVersion"] = "unknown"; }
            info["clrVersion"] = Environment.Version.ToString();
            info["os"] = Environment.OSVersion.ToString();
            info["is64Bit"] = Environment.Is64BitProcess;
            info["processId"] = Process.GetCurrentProcess().Id;
            info["culture"] = CultureInfo.CurrentCulture.Name;
            info["workerVersion"] = typeof(WorkerSession).Assembly.GetName().Version.ToString();
            try
            {
                var r = RunToolScript(
                    "$e = $PSVersionTable.PSEdition; if (-not $e) { $e = 'Desktop' }\n" +
                    "$pol = ''; try { $pol = [string](Get-ExecutionPolicy) } catch { $pol = 'n/a' }\n" +
                    "$admin = $false; try { $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) } catch { }\n" +
                    "@($e, $pol, $admin, $PSVersionTable.PSVersion.ToString(), $PSHOME)", null);
                if (r.Count >= 5)
                {
                    info["edition"] = Convert.ToString(r[0]);
                    info["executionPolicy"] = Convert.ToString(r[1]);
                    info["isAdmin"] = r[2] != null && (bool)LanguagePrimitives.ConvertTo(r[2], typeof(bool), CultureInfo.InvariantCulture);
                    info["psVersion"] = Convert.ToString(r[3]);
                    info["psHome"] = Convert.ToString(r[4]);
                }
            }
            catch (Exception ex) { info["helloError"] = ex.Message; }
            return info;
        }

        // ------------------------------------------------------------------ run

        private void StartRun(Dictionary<string, object> msg)
        {
            lock (_stateLock)
            {
                if (_state != "idle")
                {
                    Respond(msg, false, null, "Es läuft bereits ein Skript.");
                    return;
                }
                _state = "running";
            }
            _stopRequested = false;
            _transparentPause = false;
            _pendingBreakpoints = null;
            _out.Reset();
            _host.ResetOutputStyle();
            Respond(msg, true, null, null);
            // PowerShell needs a large stack for deep recursion; 16 MB like powershell.exe
            _runThread = new Thread(() => RunWorker(msg), 16 * 1024 * 1024) { IsBackground = true, Name = "PSDebugger-Run" };
            try { _runThread.SetApartmentState(ApartmentState.STA); } catch { /* not supported on non-Windows */ }
            _runThread.Start();
        }

        private void RunWorker(Dictionary<string, object> msg)
        {
            string status = "success";
            string message = null;
            bool hadErrors = false;
            object exitCode = null;
            _runStart = DateTime.UtcNow;
            _runMode = msg.Str("mode", "run");
            bool debug = msg.Bool("debug");
            bool practice = msg.Bool("practice");
            bool observe = _runMode == "observe";
            bool console = _runMode == "console";
            bool pester = _runMode == "pester";
            bool reused = false;
            _coverageBreakpoints = null;
            _justMyCode = msg.Bool("justMyCode", true);
            _scriptPath = msg.Str("scriptPath");
            string workingDir = msg.Str("workingDirectory");

            try
            {
                if (console && _consoleRunspace != null && _consoleRunspace.RunspaceStateInfo.State == RunspaceState.Opened)
                {
                    // interactive console: variables, functions and the current folder stay between commands
                    _runspace = _consoleRunspace;
                    reused = true;
                }
                else
                {
                    var iss = InitialSessionState.CreateDefault2();
                    if (msg.Bool("processExecutionPolicyBypass"))
                    {
                        // Explicit, per-run user choice. Applies to this worker process only and is never persisted.
                        iss.ExecutionPolicy = Microsoft.PowerShell.ExecutionPolicy.Bypass;
                    }
                    iss.ThreadOptions = PSThreadOptions.UseCurrentThread;
                    _runspace = RunspaceFactory.CreateRunspace(_host, iss);
                    // UseCurrentThread: every command runs on the thread that invokes it (the console reuses the runspace from new threads)
                    _runspace.ThreadOptions = PSThreadOptions.UseCurrentThread;
                    _runspace.Open();
                    _runspace.Debugger.SetDebugMode(DebugModes.LocalScript);
                    _runspace.Debugger.DebuggerStop += OnDebuggerStop;
                    if (console) _consoleRunspace = _runspace;
                    // Out-GridView shows its objects as a table in the program instead of a separate window
                    _runspace.SessionStateProxy.SetVariable("__psdbgGrid", new GridSink(_channel, this));
                    InvokeSetup(GridSink.ShadowFunction, null);
                }

                var dbg = _runspace.Debugger;

                // ---- setup (not visible to the debugger: no breakpoints yet, step mode off)
                var setup = new StringBuilder();
                if (!string.IsNullOrEmpty(workingDir))
                {
                    setup.Append("Set-Location -LiteralPath '").Append(Esc(workingDir)).Append("'\n");
                    setup.Append("[System.Environment]::CurrentDirectory = (Get-Location -PSProvider FileSystem).ProviderPath\n");
                }
                // PowerShell 7: no ANSI escape sequences in captured output
                setup.Append("if ($PSStyle) { $PSStyle.OutputRendering = 'PlainText' }\n");
                if (msg.Bool("verbose")) setup.Append("$VerbosePreference = 'Continue'\n");
                if (msg.Bool("debugStream")) setup.Append("$DebugPreference = 'Continue'\n");
                if (msg.Bool("informationStream", false)) setup.Append("$InformationPreference = 'Continue'\n");
                if (setup.Length > 0 && !reused) InvokeSetup(setup.ToString(), null);

                if (practice && !reused)
                {
                    string root = msg.Str("practiceRoot");
                    var practiceParams = new Dictionary<string, object> { { "PracticeRoot", root }, { "CpuLoad", msg.Int("practiceCpuLoad", 35) } };
                    InvokeSetup(PracticeBootstrap.Script, practiceParams);
                }

                if (debug)
                {
                    ApplyBreakpoints(msg.List("breakpoints"), viaDebugger: false);
                }
                if (msg.Bool("coverage") && !observe && !console && !pester && !string.IsNullOrEmpty(_scriptPath))
                {
                    _coverageBreakpoints = SetCoverageBreakpoints(_scriptPath, msg.List("coverageLines"));
                }

                _ps = PowerShell.Create();
                _ps.Runspace = _runspace;
                if (observe)
                {
                    _ps.AddScript(PipelineObserver.Instrument(msg.Str("code")), false);
                }
                else if (console)
                {
                    _ps.AddScript(msg.Str("code") ?? "", false);
                }
                else if (pester)
                {
                    _ps.AddScript(PesterRunner, true)
                       .AddParameter("ModulePath", msg.Str("pesterModulePath"))
                       .AddParameter("Path", _scriptPath)
                       .AddParameter("Line", msg.Int("testLine"));
                }
                else
                {
                    _ps.AddCommand(_scriptPath, false);
                    foreach (var a in msg.List("arguments"))
                    {
                        var arg = a as Dictionary<string, object>;
                        if (arg == null) continue;
                        string name = arg.Str("name");
                        string kind = arg.Str("kind", "string");
                        if (kind == "switch")
                        {
                            if (arg.Bool("value", true)) _ps.AddParameter(name, true);
                        }
                        else if (string.IsNullOrEmpty(name))
                        {
                            _ps.AddArgument(arg.Str("value"));
                        }
                        else
                        {
                            _ps.AddParameter(name, arg.Str("value"));
                        }
                    }
                }
                if (!pester) _ps.AddCommand("Out-Default");
                HookStreams(_ps);

                if (debug && msg.Bool("stopOnEntry")) dbg.SetDebuggerStepMode(true);

                _channel.SendEvent("started", new Dictionary<string, object>
                {
                    { "scriptPath", _scriptPath ?? "" },
                    { "workingDirectory", SafeGetLocation() },
                    { "mode", _runMode },
                    { "practice", practice },
                    { "debug", debug }
                });

                try
                {
                    var results = _ps.Invoke();
                    if (pester) SendTestResults(results);
                    hadErrors = _ps.HadErrors;
                    if (_stopRequested) status = "stopped";
                }
                catch (PipelineStoppedException)
                {
                    status = "stopped";
                }
                catch (RuntimeException rex)
                {
                    var er = rex.ErrorRecord;
                    if (rex is PSSecurityException || (er != null && er.FullyQualifiedErrorId != null && er.FullyQualifiedErrorId.StartsWith("UnauthorizedAccess", StringComparison.Ordinal)))
                        status = "blocked";
                    else
                        status = "failed";
                    SendError(er ?? new ErrorRecord(rex, "RuntimeException", ErrorCategory.NotSpecified, null), true);
                    message = rex.Message;
                }
                catch (Exception ex)
                {
                    status = "failed";
                    message = ex.Message;
                    SendError(new ErrorRecord(ex, ex.GetType().Name, ErrorCategory.NotSpecified, null), true);
                }

                try { exitCode = _runspace.SessionStateProxy.GetVariable("LASTEXITCODE"); } catch { }
                if (_coverageBreakpoints != null) SendCoverage();
                if (observe)
                {
                    _channel.SendEvent("pipelineObservation", PipelineObserver.Collect());
                }
            }
            catch (Exception ex)
            {
                status = "failed";
                message = "Interner Fehler beim Starten: " + ex.Message;
                _channel.SendEvent("internalError", new Dictionary<string, object> { { "message", ex.ToString() } });
            }
            finally
            {
                _out.Flush();
                try { _ps?.Dispose(); } catch { }
                _ps = null;
                try
                {
                    if (_runspace != null && !ReferenceEquals(_runspace, _consoleRunspace))
                    {
                        _runspace.Debugger.DebuggerStop -= OnDebuggerStop;
                        _runspace.Dispose();
                    }
                }
                catch { }
                _runspace = null;
                _inspector.Clear();
                // drain stale requests
                while (_stopQueue.TryTake(out var stale)) Respond(stale, false, null, "Skript beendet.");
                lock (_stateLock) _state = "idle";
                _channel.SendEvent("completed", new Dictionary<string, object>
                {
                    { "status", status },
                    { "message", message },
                    { "hadErrors", hadErrors },
                    { "exitCode", exitCode },
                    { "durationMs", (long)(DateTime.UtcNow - _runStart).TotalMilliseconds }
                });
            }
        }

        // ------------------------------------------------------------------ line coverage

        private List<Breakpoint> SetCoverageBreakpoints(string path, List<object> lines)
        {
            var result = new List<Breakpoint>();
            if (lines == null || lines.Count == 0) return result;
            using (var ps = PowerShell.Create())
            {
                ps.Runspace = _runspace;
                // the action never calls "break": the script does not stop, PowerShell only counts the hits
                ps.AddScript("param($Path, $Lines) foreach ($l in $Lines) { Set-PSBreakpoint -Script $Path -Line $l -Action { <# psdbg-coverage #> } }", false);
                ps.AddParameter("Path", path);
                ps.AddParameter("Lines", lines.Select(l => Convert.ToInt32(l, CultureInfo.InvariantCulture)).ToArray());
                foreach (var o in ps.Invoke())
                    if (o?.BaseObject is Breakpoint bp) result.Add(bp);
            }
            return result;
        }

        private void SendCoverage()
        {
            var lines = new Dictionary<string, object>();
            foreach (var bp in _coverageBreakpoints)
            {
                if (bp is LineBreakpoint lb) lines[lb.Line.ToString(CultureInfo.InvariantCulture)] = lb.HitCount;
            }
            _channel.SendEvent("coverage", new Dictionary<string, object> { { "file", _scriptPath ?? "" }, { "lines", lines } });
        }

        // ------------------------------------------------------------------ Pester

        private const string PesterRunner = @"
param($ModulePath, $Path, $Line)
$psd1 = Join-Path -Path $ModulePath -ChildPath 'Pester.psd1'
try {
    Import-Module -Name $psd1 -Force -ErrorAction Stop
}
catch {
    [pscustomobject]@{ PsdbgError = 'Pester konnte nicht geladen werden / could not be loaded: ' + $_.Exception.Message }
    return
}
$c = New-PesterConfiguration
$c.Run.Path = $Path
$c.Run.PassThru = $true
$c.Output.Verbosity = 'Detailed'
if ($Line -gt 0) { $c.Filter.Line = '{0}:{1}' -f $Path, $Line }
$r = Invoke-Pester -Configuration $c
foreach ($k in @($r.Containers)) {
    if ($k.Result -eq 'Failed' -and $k.ErrorRecord -and @($k.ErrorRecord).Count -gt 0) {
        [pscustomobject]@{ PsdbgError = [string](@($k.ErrorRecord)[0]) }
    }
}
foreach ($t in @($r.Tests)) {
    $err = $null; $errLine = 0
    if ($t.ErrorRecord -and @($t.ErrorRecord).Count -gt 0) {
        $e = @($t.ErrorRecord)[0]
        $err = [string]$e
        if ($e.TargetObject -and $e.TargetObject.Line) { $errLine = [int]$e.TargetObject.Line }
        elseif ($e.ScriptStackTrace -match ':\s*(?:line|Zeile)\s+(\d+)') { $errLine = [int]$Matches[1] }
    }
    $file = ''
    if ($t.ScriptBlock -and $t.ScriptBlock.File) { $file = [string]$t.ScriptBlock.File }
    [pscustomobject]@{
        Path = (@($t.Path) -join ' > ')
        Name = [string]$t.ExpandedName
        Result = [string]$t.Result
        Line = [int]$t.StartLine
        File = $file
        DurationMs = [long]$t.Duration.TotalMilliseconds
        Error = $err
        ErrorLine = $errLine
    }
}";

        private void SendTestResults(Collection<PSObject> results)
        {
            var tests = new List<object>();
            string error = null;
            foreach (var o in results)
            {
                if (o == null) continue;
                var errProp = o.Properties["PsdbgError"];
                if (errProp != null) { error = (error == null ? "" : error + "\n") + Convert.ToString(errProp.Value, CultureInfo.CurrentCulture); continue; }
                if (o.Properties["Result"] == null) continue;
                var d = new Dictionary<string, object>();
                foreach (var p in o.Properties)
                {
                    var v = p.Value;
                    d[char.ToLowerInvariant(p.Name[0]) + p.Name.Substring(1)] = v is int || v is long ? v : (object)Convert.ToString(v, CultureInfo.CurrentCulture);
                }
                tests.Add(d);
            }
            var m = new Dictionary<string, object> { { "tests", tests } };
            if (error != null) m["error"] = error;
            _channel.SendEvent("testResults", m);
        }

        private string SafeGetLocation()
        {
            try { return _runspace.SessionStateProxy.Path.CurrentLocation.Path; } catch { return ""; }
        }

        private void InvokeSetup(string script, Dictionary<string, object> parameters)
        {
            using (var ps = PowerShell.Create())
            {
                ps.Runspace = _runspace;
                ps.AddScript(script, false);
                if (parameters != null) foreach (var kv in parameters) ps.AddParameter(kv.Key, kv.Value);
                ps.Invoke();
                foreach (var e in ps.Streams.Error) SendError(e, false);
            }
        }

        internal static string Esc(string s) => (s ?? "").Replace("'", "''");

        private void HookStreams(PowerShell ps)
        {
            ps.Streams.Error.DataAdded += (s, e) =>
            {
                var col = (PSDataCollection<ErrorRecord>)s;
                SendError(col[e.Index], false);
            };
            // Warning, verbose and debug messages are displayed through the host UI (DebugHostUI.Write*Line),
            // which PowerShell calls only when the matching preference says "Continue". Hooking the
            // streams as well would show every message twice.
            ps.Streams.Information.DataAdded += (s, e) =>
            {
                var rec = ((PSDataCollection<InformationRecord>)s)[e.Index];
                // Write-Host records carry the PSHOST tag and are already shown through the host UI.
                if (rec.Tags != null && rec.Tags.Contains("PSHOST")) return;
                // The host displays the record itself (WriteLine) when InformationPreference is Continue;
                // remember the text so that line is shown in the "information" view, not twice.
                _out.ExpectInformation(Convert.ToString(rec.MessageData, CultureInfo.CurrentCulture));
            };
            ps.Streams.Progress.DataAdded += (s, e) =>
            {
                var rec = ((PSDataCollection<ProgressRecord>)s)[e.Index];
                _channel.SendEvent("progress", new Dictionary<string, object>
                {
                    { "activity", rec.Activity }, { "status", rec.StatusDescription }, { "percent", rec.PercentComplete },
                    { "completed", rec.RecordType == ProgressRecordType.Completed }
                });
            };
        }

        private void SendError(ErrorRecord er, bool terminating)
        {
            if (er == null) return;
            _out.Flush();
            var inv = er.InvocationInfo;
            var d = new Dictionary<string, object>
            {
                { "terminating", terminating },
                // Write-Error "$($PSStyle.Foreground.Red)…": no escape sequences in the error views (see AnsiText)
                { "message", AnsiText.Strip(er.ErrorDetails?.Message ?? er.Exception?.Message ?? er.ToString()) },
                { "fullyQualifiedErrorId", er.FullyQualifiedErrorId ?? "" },
                { "category", er.CategoryInfo?.Category.ToString() ?? "" },
                { "categoryReason", er.CategoryInfo?.Reason ?? "" },
                { "exceptionType", er.Exception?.GetType().FullName ?? "" },
                { "targetName", AnsiText.Strip(er.CategoryInfo?.TargetName ?? "") },
                { "scriptName", inv?.ScriptName ?? "" },
                { "line", inv?.ScriptLineNumber ?? 0 },
                { "column", inv?.OffsetInLine ?? 0 },
                { "lineText", inv?.Line ?? "" },
                { "commandName", inv?.MyCommand?.Name ?? "" },
                { "positionMessage", AnsiText.Strip(inv?.PositionMessage ?? "") },
                { "scriptStackTrace", er.ScriptStackTrace ?? "" }
            };
            // Parse errors carry their position in the exception instead of InvocationInfo
            if (er.Exception is ParseException pe && pe.Errors != null && pe.Errors.Length > 0)
            {
                d["line"] = pe.Errors[0].Extent.StartLineNumber;
                d["column"] = pe.Errors[0].Extent.StartColumnNumber;
                d["scriptName"] = pe.Errors[0].Extent.File ?? "";
            }
            _channel.SendEvent("error", d);
        }

        // ------------------------------------------------------------------ stop / pause

        private void RequestStop()
        {
            _stopRequested = true;
            CancelInput();
            if (_state == "stopped")
            {
                _stopQueue.Add(new Dictionary<string, object> { { "cmd", "resume" }, { "action", "stop" }, { "internal", true } });
            }
            try { _ps?.BeginStop(null, null); } catch { }
        }

        private void RequestPause()
        {
            if (_state != "running" || _runspace == null) return;
            try { _runspace.Debugger.SetDebuggerStepMode(true); } catch { }
        }

        // ------------------------------------------------------------------ breakpoints

        private void SetBreakpointsRequest(Dictionary<string, object> msg)
        {
            var list = msg.List("breakpoints");
            if (_state == "stopped")
            {
                _stopQueue.Add(msg);
                return;
            }
            if (_state == "running")
            {
                // Windows PowerShell 5.1 has no thread-safe API to change breakpoints while the
                // pipeline runs. We pause transparently at the next statement, apply, and continue.
                _pendingBreakpoints = list;
                _transparentPause = true;
                try { _runspace.Debugger.SetDebuggerStepMode(true); } catch { }
                Respond(msg, true, new Dictionary<string, object> { { "deferred", true } }, null);
                return;
            }
            Respond(msg, true, new Dictionary<string, object> { { "deferred", false } }, null);
        }

        private string BuildBreakpointScript(List<object> breakpoints)
        {
            var sb = new StringBuilder();
            // keep the line-coverage breakpoints (they never stop)
            sb.Append("Get-PSBreakpoint | Where-Object { -not ($_.Action -and $_.Action.ToString() -like '*psdbg-coverage*') } | Remove-PSBreakpoint\n");
            foreach (var o in breakpoints)
            {
                var bp = o as Dictionary<string, object>;
                if (bp == null || !bp.Bool("enabled", true)) continue;
                string condition = bp.Str("condition");
                string log = bp.Str("logMessage");
                string action;
                if (!string.IsNullOrEmpty(log))
                {
                    // logpoint: writes a message (with $variables / $(...) expanded) and never stops
                    string where = bp.Str("kind", "line") == "line" ? "Zeile " + bp.Int("line") : bp.Str("command") ?? bp.Str("variable") ?? "";
                    string write = "Write-Host (''◆ [" + Esc(Esc(where)) + "] '' + $ExecutionContext.InvokeCommand.ExpandString(''" + Esc(Esc(log)) + "''))";
                    string body = string.IsNullOrWhiteSpace(condition) ? write : "if (" + Esc(condition) + ") { " + write + " }";
                    action = " -Action ([scriptblock]::Create('" + body + "'))";
                }
                else action = string.IsNullOrWhiteSpace(condition) ? "" :
                    " -Action ([scriptblock]::Create('if (" + Esc(condition) + ") { break }'))";
                string kind = bp.Str("kind", "line");
                if (kind == "line")
                {
                    string file = bp.Str("file") ?? _scriptPath;
                    sb.Append("$null = Set-PSBreakpoint -Script '").Append(Esc(file)).Append("' -Line ").Append(bp.Int("line"));
                    if (bp.Int("column") > 0) sb.Append(" -Column ").Append(bp.Int("column"));
                    sb.Append(action).Append('\n');
                }
                else if (kind == "command")
                {
                    sb.Append("$null = Set-PSBreakpoint -Command '").Append(Esc(bp.Str("command"))).Append("'").Append(action).Append('\n');
                }
                else if (kind == "variable")
                {
                    string mode = bp.Str("mode", "Write");
                    sb.Append("$null = Set-PSBreakpoint -Variable '").Append(Esc(bp.Str("variable")?.TrimStart('$'))).Append("' -Mode ").Append(mode).Append(action).Append('\n');
                }
            }
            return sb.ToString();
        }

        private void ApplyBreakpoints(List<object> breakpoints, bool viaDebugger)
        {
            if (breakpoints == null) return;
            string script = BuildBreakpointScript(breakpoints);
            if (viaDebugger)
            {
                var output = new PSDataCollection<PSObject>();
                try { _runspace.Debugger.ProcessCommand(new PSCommand().AddScript(script), output); } catch (Exception ex) { _out.Write("hosterror", "Haltepunkte konnten nicht gesetzt werden: " + ex.Message + "\n"); }
            }
            else
            {
                InvokeSetup(script, null);
            }
        }

        // ------------------------------------------------------------------ debugger stop

        private static bool IsUserCodeLocation(InvocationInfo ii)
        {
            if (ii == null) return false;
            string file = ii.ScriptName;
            if (string.IsNullOrEmpty(file)) return false;
            string f = file.Replace('/', '\\');
            if (f.IndexOf("\\Modules\\Pester\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\Modules\\PSScriptAnalyzer\\", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (f.IndexOf("\\Modules\\", StringComparison.OrdinalIgnoreCase) >= 0 &&
                (f.IndexOf("\\WindowsPowerShell\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\PowerShell\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\powershell\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\pwsh\\", StringComparison.OrdinalIgnoreCase) >= 0))
                return false;
            return true;
        }

        private void OnDebuggerStop(object sender, DebuggerStopEventArgs e)
        {
            var dbg = (Debugger)sender;
            if (_stopRequested) { e.ResumeAction = DebuggerResumeAction.Stop; return; }

            bool hitBreakpoint = e.Breakpoints != null && e.Breakpoints.Count > 0;
            if (_transparentPause && !hitBreakpoint)
            {
                _transparentPause = false;
                var pend = _pendingBreakpoints; _pendingBreakpoints = null;
                ApplyBreakpoints(pend, viaDebugger: true);
                e.ResumeAction = DebuggerResumeAction.Continue;
                return;
            }
            if (_transparentPause)
            {
                _transparentPause = false;
                var pend = _pendingBreakpoints; _pendingBreakpoints = null;
                ApplyBreakpoints(pend, viaDebugger: true);
            }

            // "Just my code": don't stop inside module/internal script code while stepping
            if (!hitBreakpoint && _justMyCode && !IsUserCodeLocation(e.InvocationInfo))
            {
                e.ResumeAction = DebuggerResumeAction.StepOut;
                return;
            }

            _state = "stopped";
            _inspector.Clear();
            _out.Flush();
            try
            {
                _frames = GetCallStack(dbg);
                var ii = e.InvocationInfo;
                var bpList = new List<object>();
                if (e.Breakpoints != null)
                {
                    foreach (var bp in e.Breakpoints)
                    {
                        var d = new Dictionary<string, object> { { "id", bp.Id }, { "hitCount", bp.HitCount } };
                        if (bp is LineBreakpoint lb) { d["kind"] = "line"; d["line"] = lb.Line; d["file"] = lb.Script; }
                        else if (bp is CommandBreakpoint cb) { d["kind"] = "command"; d["command"] = cb.Command; }
                        else if (bp is VariableBreakpoint vb) { d["kind"] = "variable"; d["variable"] = vb.Variable; d["mode"] = vb.AccessMode.ToString(); }
                        bpList.Add(d);
                    }
                }
                var extent = GetExtent(ii);
                _channel.SendEvent("stopped", new Dictionary<string, object>
                {
                    { "reason", hitBreakpoint ? "breakpoint" : "step" },
                    { "breakpoints", bpList },
                    { "file", ii?.ScriptName ?? "" },
                    { "line", extent.Item1 },
                    { "column", extent.Item2 },
                    { "endLine", extent.Item3 },
                    { "endColumn", extent.Item4 },
                    { "text", extent.Item5 },
                    { "callStack", DescribeFrames(_frames) }
                });

                while (true)
                {
                    Dictionary<string, object> req;
                    try { req = _stopQueue.Take(); }
                    catch (InvalidOperationException) { e.ResumeAction = DebuggerResumeAction.Stop; return; }
                    string cmd = req.Str("cmd");
                    if (cmd == "resume")
                    {
                        string action = req.Str("action", "continue");
                        switch (action)
                        {
                            case "stepInto": e.ResumeAction = DebuggerResumeAction.StepInto; break;
                            case "stepOver": e.ResumeAction = DebuggerResumeAction.StepOver; break;
                            case "stepOut": e.ResumeAction = DebuggerResumeAction.StepOut; break;
                            case "stop": e.ResumeAction = DebuggerResumeAction.Stop; _stopRequested = true; break;
                            default: e.ResumeAction = DebuggerResumeAction.Continue; break;
                        }
                        if (!req.Bool("internal")) Respond(req, true, null, null);
                        break;
                    }
                    try
                    {
                        HandleStoppedRequest(dbg, cmd, req);
                    }
                    catch (Exception ex)
                    {
                        Respond(req, false, null, ex.Message);
                    }
                }
            }
            finally
            {
                _inspector.Clear();
                _state = "running";
                _channel.SendEvent("running", new Dictionary<string, object>());
            }
        }

        private static Tuple<int, int, int, int, string> GetExtent(InvocationInfo ii)
        {
            if (ii == null) return Tuple.Create(0, 0, 0, 0, "");
            try
            {
                var prop = typeof(InvocationInfo).GetProperty("DisplayScriptPosition");
                if (prop?.GetValue(ii) is IScriptExtent ext && ext.StartLineNumber > 0)
                    return Tuple.Create(ext.StartLineNumber, ext.StartColumnNumber, ext.EndLineNumber, ext.EndColumnNumber, ext.Text);
            }
            catch { }
            return Tuple.Create(ii.ScriptLineNumber, ii.OffsetInLine, ii.ScriptLineNumber, ii.OffsetInLine + 1, ii.Line?.Trim() ?? "");
        }

        private List<CallStackFrame> GetCallStack(Debugger dbg)
        {
            var output = new PSDataCollection<PSObject>();
            dbg.ProcessCommand(new PSCommand().AddCommand("Get-PSCallStack"), output);
            var frames = new List<CallStackFrame>();
            foreach (var o in output)
            {
                if (o?.BaseObject is CallStackFrame f) frames.Add(f);
            }
            // The first frame(s) can belong to the debugger command we just ran; drop frames without a script that precede the stop location.
            while (frames.Count > 1 && string.IsNullOrEmpty(frames[0].ScriptName) && frames[0].FunctionName == "<ScriptBlock>")
                frames.RemoveAt(0);
            return frames;
        }

        private List<object> DescribeFrames(List<CallStackFrame> frames)
        {
            var list = new List<object>();
            for (int i = 0; i < frames.Count; i++)
            {
                var f = frames[i];
                var args = new List<object>();
                try
                {
                    var inv = f.InvocationInfo;
                    if (inv != null)
                    {
                        foreach (var kv in inv.BoundParameters)
                            args.Add(new Dictionary<string, object> { { "name", "-" + kv.Key }, { "value", ValueInspector.Display(kv.Value) }, { "type", ValueInspector.TypeName(kv.Value) } });
                        int pos = 0;
                        foreach (var ua in inv.UnboundArguments)
                            args.Add(new Dictionary<string, object> { { "name", "$args[" + (pos++) + "]" }, { "value", ValueInspector.Display(ua) }, { "type", ValueInspector.TypeName(ua) } });
                    }
                }
                catch { }
                list.Add(new Dictionary<string, object>
                {
                    { "index", i },
                    { "functionName", f.FunctionName ?? "" },
                    { "file", f.ScriptName ?? "" },
                    { "line", f.ScriptLineNumber },
                    { "location", f.GetScriptLocation() },
                    { "arguments", args }
                });
            }
            return list;
        }

        private static readonly HashSet<string> AutomaticVariables = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "$", "?", "^", "_", "args", "ConfirmPreference", "ConsoleFileName", "DebugPreference", "Error", "ErrorActionPreference", "ErrorView",
            "ExecutionContext", "false", "FormatEnumerationLimit", "HOME", "Host", "InformationPreference", "input", "MaximumAliasCount",
            "MaximumDriveCount", "MaximumErrorCount", "MaximumFunctionCount", "MaximumHistoryCount", "MaximumVariableCount", "MyInvocation",
            "NestedPromptLevel", "null", "OutputEncoding", "PID", "PROFILE", "ProgressPreference", "PSBoundParameters", "PSCommandPath",
            "PSCulture", "PSDefaultParameterValues", "PSEdition", "PSEmailServer", "PSHOME", "PSScriptRoot", "PSSessionApplicationName",
            "PSSessionConfigurationName", "PSSessionOption", "PSUICulture", "PSVersionTable", "PWD", "ShellId", "StackTrace", "true",
            "VerbosePreference", "WarningPreference", "WhatIfPreference", "PSCmdlet", "LASTEXITCODE", "Matches", "PSItem", "this",
            "EnabledExperimentalFeatures", "IsCoreCLR", "IsLinux", "IsMacOS", "IsWindows", "PSNativeCommandArgumentPassing", "PSStyle",
            "PSNativeCommandUseErrorActionPreference", "PSLogUserData", "__psdbg", "foreach", "switch", "Event", "EventArgs", "EventSubscriber", "Sender"
        };

        private void HandleStoppedRequest(Debugger dbg, string cmd, Dictionary<string, object> req)
        {
            switch (cmd)
            {
                case "callstack":
                    _frames = GetCallStack(dbg);
                    Respond(req, true, DescribeFrames(_frames), null);
                    return;
                case "variables":
                {
                    string scope = req.Str("scope", "local");
                    bool includeAuto = req.Bool("includeAutomatic");
                    int frameIndex = req.Int("frame", 0);
                    var result = new List<object>();
                    if (scope == "local")
                    {
                        // Variables of a call-stack frame. Script blocks compiled for debugging keep their
                        // variables in session-state scopes, so we ask Get-Variable for the scope that
                        // belongs to the frame (0 = the frame where execution is stopped).
                        var output = new PSDataCollection<PSObject>();
                        dbg.ProcessCommand(new PSCommand().AddCommand("Get-Variable").AddParameter("Scope", frameIndex.ToString(CultureInfo.InvariantCulture)).AddParameter("ErrorAction", "SilentlyContinue"), output);
                        var list = new List<PSVariable>();
                        foreach (var o in output) if (o?.BaseObject is PSVariable pv) list.Add(pv);
                        if (list.Count == 0 && frameIndex >= 0 && frameIndex < _frames.Count)
                        {
                            try { foreach (var kv in _frames[frameIndex].GetFrameVariables()) list.Add(kv.Value); } catch { }
                        }
                        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                        foreach (var pv in list)
                        {
                            if (!includeAuto && (AutomaticVariables.Contains(pv.Name) || (pv.Options & (ScopedItemOptions.Constant | ScopedItemOptions.AllScope)) != 0)) continue;
                            if (pv.Name.StartsWith("__psdbg", StringComparison.OrdinalIgnoreCase) || pv.Name == "PSDebugContext") continue;
                            result.Add(_inspector.Describe("$" + pv.Name, pv.Value, "Local"));
                        }
                    }
                    else
                    {
                        string psScope = scope == "global" ? "Global" : "Script";
                        var output = new PSDataCollection<PSObject>();
                        dbg.ProcessCommand(new PSCommand().AddCommand("Get-Variable").AddParameter("Scope", psScope), output);
                        var list = new List<PSVariable>();
                        foreach (var o in output) if (o?.BaseObject is PSVariable pv) list.Add(pv);
                        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                        foreach (var pv in list)
                        {
                            if (!includeAuto && (AutomaticVariables.Contains(pv.Name) || (pv.Options & (ScopedItemOptions.Constant | ScopedItemOptions.AllScope)) != 0)) continue;
                            if (pv.Name.StartsWith("__psdbg", StringComparison.OrdinalIgnoreCase) || pv.Name == "PSDebugContext") continue;
                            result.Add(_inspector.Describe("$" + pv.Name, pv.Value, psScope));
                        }
                    }
                    Respond(req, true, result, null);
                    return;
                }
                case "expand":
                    Respond(req, true, _inspector.Expand(req.Int("handle"), req.Bool("includeMethods")), null);
                    return;
                case "evaluate":
                {
                    string expr = req.Str("expression") ?? "";
                    string violation = SafeExpression.Check(expr, req.Bool("allowUnsafe"));
                    if (violation != null)
                    {
                        Respond(req, true, new Dictionary<string, object> { { "blocked", true }, { "reason", violation } }, null);
                        return;
                    }
                    var output = new PSDataCollection<PSObject>();
                    string error = null;
                    try
                    {
                        dbg.ProcessCommand(new PSCommand().AddScript(expr), output);
                    }
                    catch (Exception ex) { error = (ex.InnerException ?? ex).Message; }
                    object value;
                    if (output.Count == 0) value = null;
                    else if (output.Count == 1) value = output[0];
                    else { var arr = new object[output.Count]; for (int i = 0; i < output.Count; i++) arr[i] = output[i]; value = arr; }
                    // ProcessCommand reports errors as ErrorRecord objects in the output
                    if (value is PSObject p && p.BaseObject is ErrorRecord er) { error = er.Exception?.Message ?? er.ToString(); value = null; }
                    var d = _inspector.Describe(expr, value, "Watch");
                    if (error != null) d["error"] = error;
                    Respond(req, true, d, null);
                    return;
                }
                case "setBreakpoints":
                    ApplyBreakpoints(req.List("breakpoints"), viaDebugger: true);
                    Respond(req, true, new Dictionary<string, object> { { "deferred", false } }, null);
                    return;
                default:
                    Respond(req, false, null, "Nicht unterstützt: " + cmd);
                    return;
            }
        }

        // ------------------------------------------------------------------ input

        public string RequestInput(string prompt, string kind, Dictionary<string, object> extra)
        {
            ManualResetEventSlim ev;
            int seq;
            lock (_inputLock)
            {
                if (_stopRequested) return null;
                _inputEvent = ev = new ManualResetEventSlim(false);
                _inputValue = null;
                _inputCancelled = false;
                seq = ++_inputSeq;
            }
            _out.Flush();
            var m = extra != null ? new Dictionary<string, object>(extra) : new Dictionary<string, object>();
            m["prompt"] = prompt ?? "";
            m["kind"] = kind;
            m["seq"] = seq;
            _channel.SendEvent("inputRequest", m);
            while (!ev.Wait(250))
            {
                if (_channel.IsClosed || _stopRequested) { CancelInput(); break; }
            }
            lock (_inputLock)
            {
                _inputEvent = null;
                _channel.SendEvent("inputDone", new Dictionary<string, object> { { "seq", seq } });
                return _inputCancelled ? null : _inputValue;
            }
        }

        private void ProvideInput(Dictionary<string, object> msg)
        {
            lock (_inputLock)
            {
                if (_inputEvent == null) return;
                if (msg.Bool("cancel")) _inputCancelled = true;
                else _inputValue = msg.Str("text") ?? "";
                _inputEvent.Set();
            }
        }

        private void CancelInput()
        {
            lock (_inputLock)
            {
                if (_inputEvent == null) return;
                _inputCancelled = true;
                _inputEvent.Set();
            }
        }

        // ------------------------------------------------------------------ tools

        private Runspace ToolsRunspace()
        {
            if (_toolsRunspace == null)
            {
                var iss = InitialSessionState.CreateDefault2();
                _toolsRunspace = RunspaceFactory.CreateRunspace(iss);
                _toolsRunspace.Open();
            }
            return _toolsRunspace;
        }

        internal Collection<PSObject> RunToolScript(string script, Dictionary<string, object> parameters)
        {
            lock (_toolsLock)
            {
                using (var ps = PowerShell.Create())
                {
                    ps.Runspace = ToolsRunspace();
                    ps.AddScript(script);
                    if (parameters != null) foreach (var kv in parameters) ps.AddParameter(kv.Key, kv.Value);
                    return ps.Invoke();
                }
            }
        }

        private void RunTool(string cmd, Dictionary<string, object> msg)
        {
            try
            {
                object result;
                switch (cmd)
                {
                    case "parse": result = Tools.Parse(msg.Str("text") ?? ""); break;
                    case "metadata": result = Tools.ExportMetadata(this, msg.Str("outFile"), msg.List("detailModules")); break;
                    case "help": result = Tools.GetHelpText(this, msg.Str("name"), msg.Bool("full")); break;
                    case "evalSafe": result = Tools.EvaluateSafe(msg.Str("expression"), msg.Int("timeoutMs", 3000)); break;
                    case "pssa": result = Tools.RunScriptAnalyzer(this, msg.Str("path"), msg.Str("modulePath")); break;
                    case "resolveCommands": result = Tools.ResolveCommands(this, msg.List("names")); break;
                    default: throw new InvalidOperationException(cmd);
                }
                Respond(msg, true, result, null);
            }
            catch (Exception ex)
            {
                Respond(msg, false, null, (ex.InnerException ?? ex).Message);
            }
        }
    }
}
