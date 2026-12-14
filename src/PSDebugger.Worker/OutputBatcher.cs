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
        private string _pendingFg, _pendingBg;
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
            lock (_lock) { _total = 0; _truncatedNotified = false; _expectedInformation.Clear(); }
        }

        /// <summary>Queues text of one stream. <paramref name="fg"/>/<paramref name="bg"/>: console colour names of
        /// Write-Host -ForegroundColor/-BackgroundColor, or null for the normal colour.</summary>
        public void Write(string stream, string text, string fg = null, string bg = null)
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
                if (_pendingStream != null && (_pendingStream != stream || _pendingFg != fg || _pendingBg != bg)) FlushLocked();
                _pendingStream = stream;
                _pendingFg = fg;
                _pendingBg = bg;
                _pending.Append(text);
                if (_pending.Length > 32768) FlushLocked();
            }
        }

        private readonly Queue<string> _expectedInformation = new Queue<string>();

        /// <summary>An information record was written; the host will display the same text next.</summary>
        public void ExpectInformation(string text)
        {
            lock (_lock)
            {
                _expectedInformation.Enqueue(AnsiText.Strip(text ?? ""));
                while (_expectedInformation.Count > 50) _expectedInformation.Dequeue();
            }
        }

        /// <summary>True when <paramref name="line"/> is the display of a pending information record.</summary>
        public bool ConsumeInformation(string line)
        {
            lock (_lock)
            {
                if (_expectedInformation.Count == 0) return false;
                // compared without escape sequences: the host may get the text with or without them
                if (_expectedInformation.Peek() != AnsiText.Strip(line ?? "")) return false;
                _expectedInformation.Dequeue();
                return true;
            }
        }

        public void Flush()
        {
            lock (_lock) FlushLocked();
        }

        private void FlushLocked()
        {
            if (_pending.Length == 0) return;
            var payload = new Dictionary<string, object>
            {
                { "stream", _pendingStream },
                { "text", _pending.ToString() }
            };
            if (_pendingFg != null) payload["fg"] = _pendingFg;
            if (_pendingBg != null) payload["bg"] = _pendingBg;
            _channel.SendEvent("output", payload);
            _pending.Clear();
            _pendingStream = null;
            _pendingFg = _pendingBg = null;
        }

        public void Dispose()
        {
            _timer.Dispose();
            Flush();
        }
    }
}
