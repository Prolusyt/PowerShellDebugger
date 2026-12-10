using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace PSDebugger.Core.Execution;

/// <summary>An event sent by the worker: {event: name, ...payload}.</summary>
public sealed record WorkerEvent(string Name, JsonElement Payload)
{
    public T? As<T>() => Protocol.As<T>(Payload);
}

/// <summary>The worker answered a request with ok=false.</summary>
public sealed class WorkerRequestException : Exception
{
    public string Command { get; }
    public WorkerRequestException(string command, string message) : base(message) => Command = command;
}

/// <summary>The worker process is gone (crashed, killed or exited).</summary>
public sealed class WorkerUnavailableException : Exception
{
    public WorkerUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

public sealed class WorkerExitInfo
{
    public int? ExitCode { get; init; }
    /// <summary>True when the application asked the worker to end (shutdown/kill).</summary>
    public bool Expected { get; init; }
    /// <summary>Last lines the process wrote to stdout/stderr (diagnostics for crashes).</summary>
    public string ProcessOutputTail { get; init; } = "";
}

/// <summary>
/// Starts PSDebugger.Worker inside powershell.exe or pwsh as a separate process and talks to it
/// over a named pipe (JSON lines). The user's script never runs inside the application process.
/// The worker assembly is loaded from bytes, which works with every execution policy and does not
/// change any setting. No "-ExecutionPolicy" argument is passed.
/// </summary>
public sealed class WorkerClient : IDisposable, IAsyncDisposable
{
    private static readonly Regex Ansi = new(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[@-Z\\-_])", RegexOptions.Compiled);

    private readonly Process _process;
    private readonly NamedPipeServerStream _pipe;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Channel<WorkerEvent> _events = Channel.CreateUnbounded<WorkerEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly StringBuilder _processTail = new();
    private readonly object _tailLock = new();
    private readonly TaskCompletionSource<WorkerExitInfo> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _nextId;
    private volatile bool _closing;
    private int _exitRaised;

    public EngineInfo Engine { get; }
    public ReadyInfo Ready { get; private set; } = new();
    public int ProcessId { get; }
    /// <summary>False as soon as the process exited or <see cref="Kill"/> was called (the exit itself is noticed asynchronously).</summary>
    public bool IsAlive => !_killed && !_exited.Task.IsCompleted;
    private volatile bool _killed;
    public Task<WorkerExitInfo> Exited => _exited.Task;

    /// <summary>Worker events, in order, on a background thread. Handlers may await requests.</summary>
    public event Action<WorkerEvent>? EventReceived;
    /// <summary>Text written directly to the worker process' stdout/stderr (e.g. by native programs), ANSI-stripped.</summary>
    public event Action<string>? ProcessOutput;
    public event Action<WorkerExitInfo>? ProcessExited;

    public static TimeSpan DefaultStartTimeout { get; set; } = TimeSpan.FromSeconds(60);
    public static TimeSpan DefaultRequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    private WorkerClient(EngineInfo engine, Process process, NamedPipeServerStream pipe)
    {
        Engine = engine;
        _process = process;
        _pipe = pipe;
        ProcessId = process.Id;
        var utf8 = new UTF8Encoding(false);
        _reader = new StreamReader(pipe, utf8, false, 65536, leaveOpen: true);
        _writer = new StreamWriter(pipe, utf8, 65536, leaveOpen: true) { NewLine = "\n", AutoFlush = false };
    }

    /// <summary>Starts a worker process and waits until it reports "ready".</summary>
    public static async Task<WorkerClient> StartAsync(EngineInfo engine, string? workerDll = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        workerDll ??= DataPaths.WorkerAssemblyPath;
        if (!File.Exists(workerDll))
            throw new FileNotFoundException("PSDebugger.Worker.dll wurde nicht gefunden / not found: " + workerDll, workerDll);
        if (!File.Exists(engine.Path))
            throw new FileNotFoundException("PowerShell wurde nicht gefunden / not found: " + engine.Path, engine.Path);

        var limit = timeout ?? DefaultStartTimeout;
        string pipeName = "psdbg-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..12];
        var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        var psi = new ProcessStartInfo(engine.Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(workerDll) ?? Environment.CurrentDirectory,
        };
        // Console output of powershell.exe / native programs uses the OEM code page on Windows.
        var enc = ConsoleEncoding();
        psi.StandardOutputEncoding = enc;
        psi.StandardErrorEncoding = enc;
        foreach (var a in new[] { "-NoLogo", "-NoProfile", "-NonInteractive" }) psi.ArgumentList.Add(a);
        if (engine.Kind == EngineKind.WindowsPowerShell) psi.ArgumentList.Add("-STA");
        psi.ArgumentList.Add("-Command");
        // Paths travel in environment variables: no quoting problems with spaces, quotes or Unicode.
        psi.ArgumentList.Add(
            "$d = $env:PSDBG_WORKER_DLL; $p = $env:PSDBG_PIPE; " +
            "Remove-Item -Path Env:PSDBG_WORKER_DLL, Env:PSDBG_PIPE -ErrorAction SilentlyContinue; " +
            "[void][System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($d)); " +
            "exit ([PSDebugger.Worker.WorkerMain]::Run($p))");
        psi.Environment["PSDBG_WORKER_DLL"] = Path.GetFullPath(workerDll);
        psi.Environment["PSDBG_PIPE"] = pipeName;
        // No telemetry and no update check from PowerShell 7 (nothing leaves this computer).
        psi.Environment["POWERSHELL_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["POWERSHELL_UPDATECHECK"] = "Off";
        psi.Environment["POWERSHELL_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null");
        }
        catch
        {
            await pipe.DisposeAsync();
            throw;
        }
        try { process.StandardInput.Close(); } catch { /* native programs get EOF instead of hanging */ }

        var startupOutput = new StringBuilder();
        var client = (WorkerClient?)null;
        void Collect(string? line)
        {
            if (line == null) return;
            if (client != null) client.OnProcessLine(line);
            else lock (startupOutput) startupOutput.AppendLine(line);
        }
        process.OutputDataReceived += (_, e) => Collect(e.Data);
        process.ErrorDataReceived += (_, e) => Collect(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit);
        try
        {
            var connect = pipe.WaitForConnectionAsync(cts.Token);
            var exited = process.WaitForExitAsync(cts.Token);
            var first = await Task.WhenAny(connect, exited).ConfigureAwait(false);
            if (first == exited && !connect.IsCompleted)
            {
                await Task.Delay(200, CancellationToken.None).ConfigureAwait(false); // let the output readers finish
                string output; lock (startupOutput) output = startupOutput.ToString().Trim();
                throw new WorkerUnavailableException(
                    $"{engine.DisplayName} wurde sofort beendet (Exitcode {SafeExitCode(process)}). / exited immediately." +
                    (output.Length > 0 ? Environment.NewLine + StripAnsi(output) : ""));
            }
            await connect.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            KillQuietly(process);
            await pipe.DisposeAsync();
            string output; lock (startupOutput) output = startupOutput.ToString().Trim();
            throw new WorkerUnavailableException(
                $"{engine.DisplayName} hat sich nicht innerhalb von {limit.TotalSeconds:0} s gemeldet. / did not connect in time." +
                (output.Length > 0 ? Environment.NewLine + StripAnsi(output) : ""));
        }
        catch
        {
            KillQuietly(process);
            await pipe.DisposeAsync();
            throw;
        }

        client = new WorkerClient(engine, process, pipe);
        lock (startupOutput) foreach (var l in startupOutput.ToString().Split('\n')) if (l.Length > 0) client.AppendTail(l.TrimEnd('\r'));
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => client.OnProcessExited();
        if (process.HasExited) client.OnProcessExited();

        var ready = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        client._readyWaiter = ready;
        client.StartLoops();
        try
        {
            var waitReady = ready.Task.WaitAsync(cts.Token);
            var r = await Task.WhenAny(waitReady, client.Exited).ConfigureAwait(false);
            if (r != waitReady)
                throw new WorkerUnavailableException("Der Worker wurde beim Start beendet. / The worker exited during start-up." + Environment.NewLine + client.ProcessOutputTail);
            client.Ready = Protocol.As<ReadyInfo>(await waitReady.ConfigureAwait(false)) ?? new ReadyInfo();
            engine.Version = client.Ready.PsVersion;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            client.Kill();
            throw new WorkerUnavailableException("Der Worker hat sich nicht bereit gemeldet. / The worker did not become ready.");
        }
        catch
        {
            client.Kill();
            throw;
        }
        return client;
    }

    private TaskCompletionSource<JsonElement>? _readyWaiter;

    private void StartLoops()
    {
        _ = Task.Run(ReadLoop);
        _ = Task.Run(DispatchLoop);
    }

    private async Task ReadLoop()
    {
        try
        {
            while (true)
            {
                var line = await _reader.ReadLineAsync().ConfigureAwait(false);
                if (line == null) break;
                if (line.Length == 0) continue;
                JsonElement msg;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    msg = doc.RootElement.Clone();
                }
                catch (JsonException)
                {
                    AppendTail("[protocol] " + line);
                    continue;
                }
                if (msg.ValueKind != JsonValueKind.Object) continue;
                if (msg.TryGetProperty("event", out var ev) && ev.ValueKind == JsonValueKind.String)
                {
                    var name = ev.GetString()!;
                    if (name == "ready" && _readyWaiter != null) { _readyWaiter.TrySetResult(msg); _readyWaiter = null; continue; }
                    _events.Writer.TryWrite(new WorkerEvent(name, msg));
                }
                else if (msg.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number && idEl.TryGetInt64(out var id))
                {
                    if (_pending.TryRemove(id, out var tcs))
                    {
                        bool ok = msg.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.True;
                        if (ok) tcs.TrySetResult(msg.TryGetProperty("result", out var res) ? res : default);
                        else
                        {
                            string err = msg.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()! : "Unbekannter Fehler";
                            tcs.TrySetException(new WorkerRequestException(_pendingNames.TryRemove(id, out var c) ? c : "?", err));
                        }
                    }
                    _pendingNames.TryRemove(id, out _);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // pipe broken: handled below
        }
        _events.Writer.TryComplete();
        // The pipe closed: the worker ended or is about to. Give the process a moment, then report.
        try { if (!_process.WaitForExit(3000)) { /* still running without a pipe: useless */ KillQuietly(_process); } } catch { }
        OnProcessExited();
    }

    private readonly ConcurrentDictionary<long, string> _pendingNames = new();

    private async Task DispatchLoop()
    {
        await foreach (var ev in _events.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { EventReceived?.Invoke(ev); }
            catch (Exception ex) { AppendTail("[event handler] " + ex.GetType().Name + ": " + ex.Message); }
        }
    }

    private void OnProcessLine(string line)
    {
        var clean = StripAnsi(line);
        AppendTail(clean);
        try { ProcessOutput?.Invoke(clean + "\n"); } catch { }
    }

    private void AppendTail(string line)
    {
        lock (_tailLock)
        {
            _processTail.AppendLine(line);
            if (_processTail.Length > 8000) _processTail.Remove(0, _processTail.Length - 6000);
        }
    }

    public string ProcessOutputTail { get { lock (_tailLock) return _processTail.ToString().Trim(); } }

    private void OnProcessExited()
    {
        if (Interlocked.Exchange(ref _exitRaised, 1) != 0) return;
        _events.Writer.TryComplete();
        int? code = null;
        try { if (_process.HasExited) code = _process.ExitCode; } catch { }
        var info = new WorkerExitInfo { ExitCode = code, Expected = _closing, ProcessOutputTail = ProcessOutputTail };
        var ex = new WorkerUnavailableException(_closing
            ? "Der Worker wurde beendet. / The worker was shut down."
            : $"Der Worker-Prozess wurde unerwartet beendet (Exitcode {code?.ToString(CultureInfo.InvariantCulture) ?? "?"}). / The worker process ended unexpectedly.");
        foreach (var kv in _pending) if (_pending.TryRemove(kv.Key, out var tcs)) tcs.TrySetException(ex);
        _readyWaiter?.TrySetException(ex);
        _exited.TrySetResult(info);
        try { ProcessExited?.Invoke(info); } catch { }
    }

    /// <summary>Sends a request and waits for its response; throws <see cref="WorkerRequestException"/> on ok=false.</summary>
    public async Task<JsonElement> RequestAsync(string cmd, IDictionary<string, object?>? args = null, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        if (!IsAlive) throw new WorkerUnavailableException("Der Worker läuft nicht. / The worker is not running.");
        long id = Interlocked.Increment(ref _nextId);
        var msg = new Dictionary<string, object?>(args ?? new Dictionary<string, object?>()) { ["cmd"] = cmd, ["id"] = id };
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        _pendingNames[id] = cmd;
        try
        {
            await SendAsync(msg, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _pending.TryRemove(id, out _);
            _pendingNames.TryRemove(id, out _);
            throw new WorkerUnavailableException("Senden an den Worker fehlgeschlagen. / Could not send to the worker.", ex);
        }
        var limit = timeout ?? DefaultRequestTimeout;
        try
        {
            return limit == Timeout.InfiniteTimeSpan ? await tcs.Task.WaitAsync(ct).ConfigureAwait(false) : await tcs.Task.WaitAsync(limit, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _pending.TryRemove(id, out _);
            _pendingNames.TryRemove(id, out _);
            throw new TimeoutException($"Der Worker hat auf '{cmd}' nicht innerhalb von {limit.TotalSeconds:0} s geantwortet. / No answer in time.");
        }
    }

    /// <summary>Sends a message without waiting for an answer.</summary>
    public async Task SendAsync(IDictionary<string, object?> msg, CancellationToken ct = default)
    {
        string line = JsonSerializer.Serialize(msg, Protocol.Json);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _writer.WriteAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await _writer.WriteAsync("\n".AsMemory(), ct).ConfigureAwait(false);
            await _writer.FlushAsync(ct).ConfigureAwait(false);
        }
        finally { _writeLock.Release(); }
    }

    /// <summary>Asks the worker to shut down; kills it if it does not end in time.</summary>
    public async Task ShutdownAsync(TimeSpan? grace = null)
    {
        if (!IsAlive) return;
        _closing = true;
        try { await RequestAsync("shutdown", null, TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        try { await _exited.Task.WaitAsync(grace ?? TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (TimeoutException) { Kill(); }
    }

    /// <summary>Ends the worker process (and anything it started) immediately.</summary>
    public void Kill()
    {
        _closing = true;
        _killed = true;
        KillQuietly(_process);
        try { _pipe.Dispose(); } catch { }
    }

    private static void KillQuietly(Process p)
    {
        try { if (!p.HasExited) p.Kill(entireProcessTree: true); } catch { }
    }

    private static int SafeExitCode(Process p) { try { return p.ExitCode; } catch { return -1; } }

    public static string StripAnsi(string s) => s.IndexOf('\x1B') < 0 ? s : Ansi.Replace(s, "");

    private static Encoding ConsoleEncoding()
    {
        if (!EngineLocator.IsWindows) return new UTF8Encoding(false);
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch { return Encoding.Default; }
    }

    public void Dispose()
    {
        if (IsAlive)
        {
            try { ShutdownAsync(TimeSpan.FromSeconds(2)).Wait(TimeSpan.FromSeconds(5)); } catch { }
            Kill();
        }
        try { _pipe.Dispose(); } catch { }
        try { _process.Dispose(); } catch { }
    }

    public async ValueTask DisposeAsync()
    {
        try { await ShutdownAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { }
        Kill();
        try { _process.Dispose(); } catch { }
    }
}
