using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Management.Automation;
using System.Management.Automation.Host;
using System.Security;

namespace PSDebugger.Worker
{
    /// <summary>Provides interactive input (Read-Host etc.) by asking the controlling application.</summary>
    public interface IInputProvider
    {
        /// <summary>Returns the entered text, or null if the user cancelled / the run was stopped.</summary>
        string RequestInput(string prompt, string kind, Dictionary<string, object> extra);
    }

    /// <summary>Custom PowerShell host used by the worker runspace.</summary>
    public sealed class DebugHost : PSHost
    {
        private readonly Guid _id = Guid.NewGuid();
        private readonly DebugHostUI _ui;
        private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
        private readonly CultureInfo _uiCulture = CultureInfo.CurrentUICulture;

        public DebugHost(OutputBatcher output, IInputProvider input)
        {
            _ui = new DebugHostUI(output, input);
        }

        public override CultureInfo CurrentCulture => _culture;
        public override CultureInfo CurrentUICulture => _uiCulture;
        public override Guid InstanceId => _id;
        public override string Name => "PSDebuggerHost";
        public override PSHostUserInterface UI => _ui;
        public override Version Version => new Version(1, 0, 0);

        public override void EnterNestedPrompt() { throw new NotSupportedException("Nested prompts are not supported by the debugger host."); }
        public override void ExitNestedPrompt() { throw new NotSupportedException(); }
        public override void NotifyBeginApplication() { }
        public override void NotifyEndApplication() { }

        public override void SetShouldExit(int exitCode)
        {
            // Called when 'exit' is used at the top level of the runspace. We never terminate the
            // worker process because of it; the runner reports the exit code instead.
            LastExitRequest = exitCode;
        }

        public int? LastExitRequest { get; set; }

        /// <summary>A new run starts: colours a script left switched on (ESC[31m without ESC[0m) end with it.</summary>
        public void ResetOutputStyle() => _ui.ResetOutputStyle();
    }

    public sealed class DebugHostUI : PSHostUserInterface
    {
        internal static readonly bool German = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";
        internal static string WarningPrefix => German ? "WARNUNG: " : "WARNING: ";
        internal static string VerbosePrefix => German ? "AUSFÜHRLICH: " : "VERBOSE: ";
        internal static string DebugPrefix => German ? "DEBUGGEN: " : "DEBUG: ";
        private readonly OutputBatcher _out;
        private readonly IInputProvider _input;
        private readonly DebugRawUI _raw = new DebugRawUI();

        public DebugHostUI(OutputBatcher output, IInputProvider input)
        {
            _out = output;
            _input = input;
        }

        public override PSHostRawUserInterface RawUI => _raw;

        public override Dictionary<string, PSObject> Prompt(string caption, string message, Collection<FieldDescription> descriptions)
        {
            var result = new Dictionary<string, PSObject>();
            if (!string.IsNullOrEmpty(caption)) _out.Write("host", AnsiText.Strip(caption) + "\n");
            if (!string.IsNullOrEmpty(message)) _out.Write("host", AnsiText.Strip(message) + "\n");
            foreach (var fd in descriptions)
            {
                string label = AnsiText.Strip(string.IsNullOrEmpty(fd.Label) ? fd.Name : StripHotkey(fd.Label));
                var extra = new Dictionary<string, object> { { "field", fd.Name }, { "type", fd.ParameterTypeFullName ?? "" }, { "help", AnsiText.Strip(fd.HelpMessage ?? "") } };
                string text = _input.RequestInput(label, "prompt", extra);
                if (text == null) throw new PipelineStoppedException();
                _out.Write("input", label + ": " + text + "\n");
                result[fd.Name] = PSObject.AsPSObject(text);
            }
            return result;
        }

        /// <summary>Removes the "&amp;" hotkey marker of host labels ("&amp;Ziel" → "Ziel", "&amp;&amp;" stays "&amp;").</summary>
        internal static string StripHotkey(string label)
        {
            var sb = new System.Text.StringBuilder(label.Length);
            for (int i = 0; i < label.Length; i++)
            {
                if (label[i] == '&')
                {
                    if (i + 1 < label.Length && label[i + 1] == '&') { sb.Append('&'); i++; }
                    continue;
                }
                sb.Append(label[i]);
            }
            return sb.ToString();
        }

        public override int PromptForChoice(string caption, string message, Collection<ChoiceDescription> choices, int defaultChoice)
        {
            var list = new List<object>();
            foreach (var c in choices) list.Add(new Dictionary<string, object> { { "label", AnsiText.Strip(c.Label) }, { "help", AnsiText.Strip(c.HelpMessage ?? "") } });
            var extra = new Dictionary<string, object> { { "caption", AnsiText.Strip(caption ?? "") }, { "choices", list }, { "default", defaultChoice } };
            string text = _input.RequestInput(AnsiText.Strip(message ?? caption ?? ""), "choice", extra);
            if (text == null) throw new PipelineStoppedException();
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0 && idx < choices.Count) return idx;
            // allow typing the hot key / label
            for (int i = 0; i < choices.Count; i++)
            {
                string label = choices[i].Label.Replace("&", "");
                int amp = choices[i].Label.IndexOf('&');
                string hot = amp >= 0 && amp + 1 < choices[i].Label.Length ? choices[i].Label.Substring(amp + 1, 1) : null;
                if (string.Equals(text.Trim(), label, StringComparison.OrdinalIgnoreCase) || (hot != null && string.Equals(text.Trim(), hot, StringComparison.OrdinalIgnoreCase)))
                    return i;
            }
            return defaultChoice;
        }

        public override PSCredential PromptForCredential(string caption, string message, string userName, string targetName)
        {
            return PromptForCredential(caption, message, userName, targetName, PSCredentialTypes.Default, PSCredentialUIOptions.Default);
        }

        public override PSCredential PromptForCredential(string caption, string message, string userName, string targetName, PSCredentialTypes allowedCredentialTypes, PSCredentialUIOptions options)
        {
            string user = userName;
            if (string.IsNullOrEmpty(user))
            {
                user = _input.RequestInput(AnsiText.Strip(message ?? "Benutzername"), "readline", new Dictionary<string, object> { { "caption", AnsiText.Strip(caption ?? "") } });
                if (user == null) throw new PipelineStoppedException();
            }
            string pw = _input.RequestInput("Passwort für " + user, "secure", null);
            if (pw == null) throw new PipelineStoppedException();
            var ss = new SecureString();
            foreach (char ch in pw) ss.AppendChar(ch);
            ss.MakeReadOnly();
            return new PSCredential(user, ss);
        }

        public override string ReadLine()
        {
            string text = _input.RequestInput("", "readline", null);
            if (text == null) throw new PipelineStoppedException();
            _out.Write("input", text + "\n");
            return text;
        }

        public override SecureString ReadLineAsSecureString()
        {
            string text = _input.RequestInput("", "secure", null);
            if (text == null) throw new PipelineStoppedException();
            var ss = new SecureString();
            foreach (char ch in text) ss.AppendChar(ch);
            ss.MakeReadOnly();
            _out.Write("input", "********\n");
            return ss;
        }

        // Write-Host -ForegroundColor/-BackgroundColor. PowerShell 7.6+ drops the colours before Write(string) because
        // the worker sets $PSStyle.OutputRendering = 'PlainText' (no ANSI escape sequences in the output). Just before
        // that write it hands the whole Write-Host record to WriteInformation, colours included: they are kept here
        // and given to the next Write/WriteLine with the same text. Windows PowerShell 5.1 and PowerShell 7.4 call
        // Write(ConsoleColor, ConsoleColor, string) directly.
        private string _hostText, _hostFg, _hostBg;

        public override void WriteInformation(InformationRecord record)
        {
            _hostText = null;
            if (record?.MessageData is HostInformationMessage m && record.Tags != null && record.Tags.Contains("PSHOST"))
            {
                var fg = m.ForegroundColor.HasValue ? ColorName(m.ForegroundColor.Value, DebugRawUI.NormalForeground) : null;
                var bg = m.BackgroundColor.HasValue ? ColorName(m.BackgroundColor.Value, DebugRawUI.NormalBackground) : null;
                if (fg != null || bg != null) { _hostText = m.Message ?? ""; _hostFg = fg; _hostBg = bg; }
            }
        }

        /// <summary>True (and the colours) when <paramref name="value"/> is the text of the Write-Host record just announced.</summary>
        private bool TakeHostColors(string value, out string fg, out string bg)
        {
            fg = _hostFg; bg = _hostBg;
            bool match = _hostText != null && (_hostText == (value ?? "") || AnsiText.Strip(_hostText) == AnsiText.Strip(value ?? ""));
            _hostText = null;
            return match;
        }

        // ANSI escape sequences. PowerShell 7 writes them into formatted output (table headers, list labels, file
        // names) and $PSStyle strings even with $PSStyle.OutputRendering = 'PlainText': only its console host removes
        // them, a custom host gets them as they are. Here they are removed and their colours become output colours,
        // like a terminal: a colour lasts until the next reset (_style keeps it from one write to the next).
        private readonly AnsiStyle _style = new AnsiStyle();

        internal void ResetOutputStyle() { _style.Reset(); _hostText = null; }

        public override void Write(string value)
        {
            if (TakeHostColors(value, out var fg, out var bg)) WriteHost("host", value, fg, bg);
            else WriteHost("host", value, null, null);
        }

        // Write-Host passes the host's colours when no -ForegroundColor/-BackgroundColor is given: the normal
        // colours (DebugRawUI: Gray on Black) are sent without a colour, so the program shows its own text colour.
        public override void Write(ConsoleColor foregroundColor, ConsoleColor backgroundColor, string value)
        {
            _hostText = null;
            WriteHost("host", value, ColorName(foregroundColor, DebugRawUI.NormalForeground), ColorName(backgroundColor, DebugRawUI.NormalBackground));
        }

        public override void WriteLine(ConsoleColor foregroundColor, ConsoleColor backgroundColor, string value)
        {
            if (foregroundColor == DebugRawUI.NormalForeground && backgroundColor == DebugRawUI.NormalBackground) { WriteLine(value); return; }
            Write(foregroundColor, backgroundColor, value);
            _out.Write("host", "\n");
        }

        private static string ColorName(ConsoleColor color, ConsoleColor normal) => color == normal ? null : color.ToString();

        public override void WriteLine(string value)
        {
            if (TakeHostColors(value, out var fg, out var bg))
            {
                // the line break carries no colour (a background would otherwise fill the rest of the line)
                WriteHost("host", value, fg, bg);
                _out.Write("host", "\n");
                return;
            }
            string stream = _out.ConsumeInformation(value) ? "information" : "host";
            WriteHost(stream, value, null, null);
            _out.Write(stream, "\n");
        }

        /// <summary>
        /// Writes text without escape sequences; their colours become the colours of the pieces. <paramref name="fg"/>/<paramref name="bg"/>:
        /// Write-Host -ForegroundColor/-BackgroundColor (console colour names), the text starts in them and a reset inside it
        /// goes back to them. Without them the text continues in the colours the output had (the normal colour after a reset).
        /// </summary>
        private void WriteHost(string stream, string value, string fg, string bg)
        {
            if (string.IsNullOrEmpty(value)) return;
            bool explicitColors = fg != null || bg != null;
            if (!explicitColors && value.IndexOf(AnsiText.Esc) < 0 && _style.IsNormal) { _out.Write(stream, value); return; }
            foreach (var piece in AnsiText.Split(value, explicitColors ? new AnsiStyle(fg, bg) : _style))
                WritePiece(stream, piece.Text, piece.Foreground, piece.Background);
        }

        /// <summary>Line breaks inside coloured text are written without the colour (a background would fill the rest of the line).</summary>
        private void WritePiece(string stream, string text, string fg, string bg)
        {
            if (fg == null && bg == null) { _out.Write(stream, text); return; }
            int start = 0, nl;
            while ((nl = text.IndexOf('\n', start)) >= 0)
            {
                int end = nl > start && text[nl - 1] == '\r' ? nl - 1 : nl;
                _out.Write(stream, text.Substring(start, end - start), fg, bg);
                _out.Write(stream, text.Substring(end, nl + 1 - end));
                start = nl + 1;
            }
            _out.Write(stream, text.Substring(start), fg, bg);
        }

        // These streams have their own colour in the program: escape sequences are only removed.
        public override void WriteErrorLine(string value) => _out.Write("hosterror", AnsiText.Strip(value) + "\n");
        public override void WriteDebugLine(string message) => _out.Write("debug", DebugPrefix + AnsiText.Strip(message) + "\n");
        public override void WriteVerboseLine(string message) => _out.Write("verbose", VerbosePrefix + AnsiText.Strip(message) + "\n");
        public override void WriteWarningLine(string message) => _out.Write("warning", WarningPrefix + AnsiText.Strip(message) + "\n");
        public override void WriteProgress(long sourceId, ProgressRecord record) { /* progress is reported via the Progress stream */ }
    }

    public sealed class DebugRawUI : PSHostRawUserInterface
    {
        private Size _buffer = new Size(160, 9999);
        private Coordinates _cursor = new Coordinates(0, 0);
        public const ConsoleColor NormalForeground = ConsoleColor.Gray, NormalBackground = ConsoleColor.Black;
        public override ConsoleColor BackgroundColor { get; set; } = NormalBackground;
        public override ConsoleColor ForegroundColor { get; set; } = NormalForeground;
        public override Size BufferSize { get => _buffer; set => _buffer = value; }
        public override Coordinates CursorPosition { get => _cursor; set => _cursor = value; }
        public override int CursorSize { get; set; } = 25;
        public override bool KeyAvailable => false;
        public override Size MaxPhysicalWindowSize => new Size(160, 9999);
        public override Size MaxWindowSize => new Size(160, 9999);
        public override Coordinates WindowPosition { get; set; }
        public override Size WindowSize { get => new Size(160, 50); set { } }
        public override string WindowTitle { get; set; } = "PowerShell Debugger";

        public override void FlushInputBuffer() { }
        public override BufferCell[,] GetBufferContents(Rectangle rectangle) { throw new NotSupportedException("GetBufferContents wird vom Debugger-Host nicht unterstützt."); }
        public override KeyInfo ReadKey(ReadKeyOptions options) { throw new NotSupportedException("ReadKey wird vom Debugger-Host nicht unterstützt. Verwende Read-Host."); }
        public override void ScrollBufferContents(Rectangle source, Coordinates destination, Rectangle clip, BufferCell fill) { }
        public override void SetBufferContents(Coordinates origin, BufferCell[,] contents) { }
        public override void SetBufferContents(Rectangle rectangle, BufferCell fill) { }
    }
}
