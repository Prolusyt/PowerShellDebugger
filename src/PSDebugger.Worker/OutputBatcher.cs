using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace PSDebugger.Worker
{
    /// <summary>
    /// Collects text written to the various streams and sends it in batches so that scripts that
    /// generate huge amounts of output do not flood the protocol with one message per character.
    /// Ordering between streams is preserved (a stream change flushes the pending batch).
    /// </summary>
    public sealed class OutputBatcher : IDisposable
    {
        public const long MaxTotalChars = 20_000_000; // hard safety cap per run (~20 MB of text)

        private readonly PipeChannel _channel;
        private readonly object _lock = new object();
        private readonly StringBuilder _pending = new StringBuilder();
        private string _pendingStream;
        private readonly Timer _timer;
        private long _total;
        private bool _truncatedNotified;

        public OutputBatcher(PipeChannel channel)
        {
            _channel = channel;
            _timer = new Timer(_ => Flush(), null, 50, 50);
        }

        public void Reset()
        {
            lock (_lock) { _total = 0; _truncatedNotified = false; }
        }

        public void Write(string stream, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (_lock)
            {
                if (_total > MaxTotalChars)
                {
                    if (!_truncatedNotified)
                    {
                        _truncatedNotified = true;
                        FlushLocked();
                        _channel.SendEvent("outputTruncated", new Dictionary<string, object> { { "limit", MaxTotalChars } });
                    }
                    return;
                }
                _total += text.Length;
                if (_pendingStream != null && _pendingStream != stream) FlushLocked();
                _pendingStream = stream;
                _pending.Append(text);
                if (_pending.Length > 32768) FlushLocked();
            }
        }

        public void Flush()
        {
            lock (_lock) FlushLocked();
        }

        private void FlushLocked()
        {
            if (_pending.Length == 0) return;
            _channel.SendEvent("output", new Dictionary<string, object>
            {
                { "stream", _pendingStream },
                { "text", _pending.ToString() }
            });
            _pending.Clear();
            _pendingStream = null;
        }

        public void Dispose()
        {
            _timer.Dispose();
            Flush();
        }
    }
}
