using System;
using System.Collections.Generic;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Entry point. Started by the debugger application as
    ///   powershell.exe -NoLogo -NoProfile -NonInteractive -Command "[Reflection.Assembly]::Load([IO.File]::ReadAllBytes('...\PSDebugger.Worker.dll')) | Out-Null; [PSDebugger.Worker.WorkerMain]::Run('pipe-name')"
    /// Loading the assembly from bytes is not affected by the execution policy or by
    /// "downloaded from the internet" zone marks on the extracted ZIP.
    /// </summary>
    public static class WorkerMain
    {
        public const int ProtocolVersion = 1;

        public static int Run(string pipeName)
        {
            PipeChannel channel;
            try
            {
                channel = new PipeChannel(pipeName, 15000);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("PSDebugger worker: cannot connect to pipe: " + ex.Message);
                return 2;
            }
            using (channel)
            {
                var session = new WorkerSession(channel);
                try
                {
                    session.Loop();
                }
                catch (Exception ex)
                {
                    try { channel.SendEvent("internalError", new Dictionary<string, object> { { "message", ex.ToString() } }); } catch { }
                    return 1;
                }
            }
            return 0;
        }
    }
}
