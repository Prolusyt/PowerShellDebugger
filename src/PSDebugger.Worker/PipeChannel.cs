using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Line-delimited JSON channel over a named pipe. All protocol traffic goes through this
    /// pipe, never through stdout/stderr, so arbitrary user-script output cannot corrupt it.
    /// </summary>
    public sealed class PipeChannel : IDisposable
    {
        private readonly NamedPipeClientStream _pipe;
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        private readonly object _writeLock = new object();
        private volatile bool _closed;

        public PipeChannel(string pipeName, int timeoutMs)
        {
            _pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            _pipe.Connect(timeoutMs);
            var utf8 = new UTF8Encoding(false);
            _reader = new StreamReader(_pipe, utf8, false, 65536, true);
            _writer = new StreamWriter(_pipe, utf8, 65536, true) { AutoFlush = false, NewLine = "\n" };
        }

        public bool IsClosed => _closed;

        public void Send(Dictionary<string, object> message)
        {
            if (_closed) return;
            string line = MiniJson.Serialize(message);
            lock (_writeLock)
            {
                try
                {
                    _writer.Write(line);
                    _writer.Write('\n');
                    _writer.Flush();
                }
                catch (IOException) { _closed = true; }
                catch (ObjectDisposedException) { _closed = true; }
            }
        }

        public void SendEvent(string evt, Dictionary<string, object> payload = null)
        {
            var m = payload ?? new Dictionary<string, object>();
            m["event"] = evt;
            Send(m);
        }

        /// <summary>Blocking read of the next message, or null when the pipe closed.</summary>
        public Dictionary<string, object> Receive()
        {
            if (_closed) return null;
            try
            {
                string line = _reader.ReadLine();
                if (line == null) { _closed = true; return null; }
                if (line.Length == 0) return new Dictionary<string, object>();
                return MiniJson.Parse(line) as Dictionary<string, object>;
            }
            catch (IOException) { _closed = true; return null; }
            catch (ObjectDisposedException) { _closed = true; return null; }
        }

        public void Dispose()
        {
            _closed = true;
            try { _pipe.Dispose(); } catch { }
        }
    }
}
