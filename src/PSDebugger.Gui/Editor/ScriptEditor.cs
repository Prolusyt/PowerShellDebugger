using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Search;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// The PowerShell code editor: highlighting, line numbers, breakpoint margin, diagnostics,
/// current statement, bracket matching, completion, zoom and search.
/// </summary>
public sealed partial class ScriptEditor : TextEditor
{
    private readonly TextSegmentCollection<DiagnosticMarker> _markers;
    private readonly ExecutionRenderer _exec = new();
    private readonly BracketRenderer _brackets = new();
    private readonly BreakpointMargin _bpMargin;
    private readonly PowerShellIndentation _indent = new();
    private CompletionWindow? _completion;
    private ToolTip? _hoverTip;

    public ScriptEditor()
    {
        Breakpoints = new BreakpointStore(Document);
        _markers = new TextSegmentCollection<DiagnosticMarker>(Document);
        SyntaxHighlighting = EditorHighlighting.Definition;
        ShowLineNumbers = true;
        SetResourceReference(FontFamilyProperty, "CodeFont");
        FontSize = 14;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.ConvertTabsToSpaces = true;
        Options.IndentationSize = 4;
        Options.HighlightCurrentLine = true;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.EnableRectangularSelection = true;
        Options.CutCopyWholeLine = true;
        Options.AllowToggleOverstrikeMode = true;
        TextArea.IndentationStrategy = _indent;
        TextArea.LeftMargins.Insert(0, _bpMargin = new BreakpointMargin(this));
        TextArea.TextView.BackgroundRenderers.Add(_exec);
        TextArea.TextView.BackgroundRenderers.Add(_brackets);
        TextArea.TextView.BackgroundRenderers.Add(new DiagnosticRenderer(_markers));
        SearchPanel.Install(TextArea);

        TextArea.Caret.PositionChanged += (_, _) => UpdateBrackets();
        TextArea.TextEntered += OnTextEntered;
        TextArea.TextEntering += OnTextEntering;
        Breakpoints.Changed += (_, _) => { _bpMargin.InvalidateVisual(); BreakpointsChanged?.Invoke(this, EventArgs.Empty); };
        Document.Changed += (_, _) => { if (ExecutionLine > 0) ClearExecution(); };
        MouseHover += OnMouseHover;
        MouseHoverStopped += (_, _) => { if (_hoverTip != null) _hoverTip.IsOpen = false; };
        PreviewMouseWheel += OnPreviewMouseWheel;
        PreviewKeyDown += OnPreviewKeyDown;
        InitIde();
        ApplyTheme();
        ThemeManager.ThemeChanged += (_, _) => ApplyTheme();
    }

    public BreakpointStore Breakpoints { get; }
    public int ExecutionLine { get; private set; }

    /// <summary>Line → worst severity (0 = error, 1 = warning) for the margin markers.</summary>
    public Dictionary<int, int> DiagnosticLineSeverities { get; private set; } = new();

    public event EventHandler? BreakpointsChanged;
    public event Action<int, FrameworkElement>? BreakpointMenuRequested;
    /// <summary>Hover over a variable while paused: (variable name, callback to show the value).</summary>
    public event Action<string, Action<string>>? VariableHover;
    public event EventHandler? ZoomChanged;

    internal void RaiseBreakpointMenu(int line, FrameworkElement element) => BreakpointMenuRequested?.Invoke(line, element);

    public int IndentSize
    {
        get => _indent.IndentSize;
        set { _indent.IndentSize = value; Options.IndentationSize = value; }
    }

    // ------------------------------------------------------------------ theme

    public void ApplyTheme()
    {
        SetResourceReference(BackgroundProperty, "Editor.Background");
        SetResourceReference(ForegroundProperty, "Editor.Foreground");
        SetResourceReference(LineNumbersForegroundProperty, "Editor.LineNumbers");
        TextArea.SetResourceReference(ICSharpCode.AvalonEdit.Editing.TextArea.SelectionBrushProperty, "Editor.Selection");
        TextArea.SelectionForeground = null;
        TextArea.SelectionBorder = null;
        TextArea.TextView.SetResourceReference(ICSharpCode.AvalonEdit.Rendering.TextView.CurrentLineBackgroundProperty, "Editor.CurrentLine");
        TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        TextArea.Caret.CaretBrush = ThemeManager.Brush("Fg.Default");
        EditorHighlighting.ApplyTheme();
        ApplyIdeTheme();
        TextArea.TextView.Redraw();
        _bpMargin.InvalidateVisual();
    }

    // ------------------------------------------------------------------ diagnostics

    public void SetDiagnostics(IEnumerable<Diagnostic> diagnostics)
    {
        _markers.Clear();
        var lines = new Dictionary<int, int>();
        int len = Document.TextLength;
        foreach (var d in diagnostics)
        {
            int start = Math.Clamp(d.StartOffset, 0, len);
            int end = Math.Clamp(Math.Max(d.EndOffset, start), start, len);
            _markers.Add(new DiagnosticMarker(d) { StartOffset = start, Length = end - start });
            if (d.Severity is Severity.Error or Severity.Warning)
            {
                int sev = d.Severity == Severity.Error ? 0 : 1;
                lines[d.Line] = lines.TryGetValue(d.Line, out var old) ? Math.Min(old, sev) : sev;
            }
        }
        DiagnosticLineSeverities = lines;
        TextArea.TextView.Redraw();
        _bpMargin.InvalidateVisual();
        MarkersChanged?.Invoke(this, EventArgs.Empty);
    }

    public IEnumerable<Diagnostic> DiagnosticsAt(int offset) =>
        _markers.FindSegmentsContaining(offset).Select(m => m.Diagnostic)
            .Concat(_markers.FindOverlappingSegments(Math.Max(0, offset - 1), 1).Where(m => m.Length == 0).Select(m => m.Diagnostic))
            .Distinct();

    /// <summary>The current (edit-adjusted) offset range of a diagnostic, if it is still marked.</summary>
    public (int start, int end)? CurrentRange(Diagnostic d)
    {
        var m = _markers.FirstOrDefault(x => ReferenceEquals(x.Diagnostic, d));
        return m == null ? null : (m.StartOffset, m.EndOffset);
    }

    // ------------------------------------------------------------------ execution position

    public void SetExecution(int line, int column, int endLine, int endColumn)
    {
        if (line < 1 || line > Document.LineCount) { ClearExecution(); return; }
        int start = OffsetOf(line, column);
        int end = endLine >= line && endLine <= Document.LineCount ? OffsetOf(endLine, endColumn) : Document.GetLineByNumber(line).EndOffset;
        if (end <= start) end = Document.GetLineByNumber(line).EndOffset;
        _exec.Segment = new TextSegment { StartOffset = start, EndOffset = end };
        ExecutionLine = line;
        TextArea.TextView.Redraw();
        _bpMargin.InvalidateVisual();
        ScrollTo(line, Math.Max(1, column));
    }

    public void ClearExecution()
    {
        _exec.Segment = null;
        ExecutionLine = 0;
        TextArea.TextView.Redraw();
        _bpMargin.InvalidateVisual();
    }

    private int OffsetOf(int line, int column)
    {
        var l = Document.GetLineByNumber(Math.Clamp(line, 1, Document.LineCount));
        return l.Offset + Math.Clamp(column - 1, 0, l.Length);
    }

    public void GoTo(int line, int column = 1, int selectLength = 0)
    {
        if (Document.LineCount == 0) return;
        line = Math.Clamp(line, 1, Document.LineCount);
        int off = OffsetOf(line, Math.Max(1, column));
        selectLength = Math.Clamp(selectLength, 0, Document.TextLength - off);
        Select(off, selectLength);
        TextArea.Caret.Offset = off + selectLength;
        ScrollTo(line, Math.Max(1, column));
        TextArea.Focus();
    }

    // ------------------------------------------------------------------ brackets

    private void UpdateBrackets()
    {
        var pair = BracketRenderer.Find(Document.Text, CaretOffset);
        if (pair != _brackets.Pair)
        {
            _brackets.Pair = pair;
            TextArea.TextView.InvalidateLayer(_brackets.Layer);
        }
    }

    // ------------------------------------------------------------------ typing helpers

    private void OnTextEntering(object sender, TextCompositionEventArgs e)
    {
        if (IdeTextEntering(e)) return;
        if (_completion != null && e.Text.Length > 0 && !char.IsLetterOrDigit(e.Text[0]) && e.Text[0] is not '-' and not '_' and not ':')
        {
            // a non-word character confirms only on Tab/Enter, otherwise just closes
            _completion.Close();
        }
    }

    private void OnTextEntered(object sender, TextCompositionEventArgs e)
    {
        if (e.Text is "}" or ")")
        {
            var line = Document.GetLineByOffset(CaretOffset);
            if (Document.GetText(line).Trim() == e.Text) _indent.Dedent(Document, line);
        }
        IdeTextEntered(e);
        if (_completion == null && e.Text.Length == 1 && (char.IsLetter(e.Text[0]) || e.Text[0] is '-' or '$'))
            ShowCompletion(automatic: true);
    }

    public void ShowCompletion(bool automatic)
    {
        var (kind, start, command) = CompletionProvider.Context(Document, CaretOffset);
        if (kind == CompletionProvider.Kind.None) return;
        var typed = Document.GetText(start, CaretOffset - start);
        if (automatic && kind == CompletionProvider.Kind.Command && typed.Length < 3) return;
        if (automatic && kind == CompletionProvider.Kind.Variable && typed.Length < 2) return;
        IEnumerable<CompletionItem> items;
        try
        {
            items = kind switch
            {
                CompletionProvider.Kind.Command => CompletionProvider.Commands(CommandDatabase.Default),
                CompletionProvider.Kind.Parameter => CompletionProvider.Parameters(CommandDatabase.Default, command!),
                _ => CompletionProvider.Variables(Document.Text),
            };
            items = items.Where(i => i.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        catch { return; }
        // live templates at the start of a statement (IntelliJ lists them with the completions)
        var templates = kind == CompletionProvider.Kind.Command
            ? PSDebugger.Core.Editing.LiveTemplates.All.Where(t => t.Abbreviation.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList()
            : new List<PSDebugger.Core.Editing.LiveTemplate>();
        if (!items.Any() && templates.Count == 0) return;
        _completion = new CompletionWindow(TextArea) { StartOffset = start, CloseWhenCaretAtBeginning = true, MinWidth = 260 };
        _completion.SetResourceReference(BackgroundProperty, "Bg.Panel");
        _completion.SetResourceReference(ForegroundProperty, "Fg.Default");
        foreach (var i in items.OrderByDescending(i => i.Priority).ThenBy(i => i.Text, StringComparer.OrdinalIgnoreCase).Take(400))
            _completion.CompletionList.CompletionData.Add(i);
        foreach (var t in templates) _completion.CompletionList.CompletionData.Add(new TemplateCompletionItem(this, t));
        _completion.CompletionList.SelectItem(typed);
        _completion.Closed += (_, _) => _completion = null;
        _completion.Show();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (IdeKeyDown(e)) return;
        if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.Control)
        {
            ShowCompletion(automatic: false);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key is Key.OemPlus or Key.Add))
        {
            Zoom(+1); e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key is Key.OemMinus or Key.Subtract))
        {
            Zoom(-1); e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key is Key.D0 or Key.NumPad0))
        {
            FontSize = 14; ZoomChanged?.Invoke(this, EventArgs.Empty); e.Handled = true;
        }
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        Zoom(e.Delta > 0 ? +1 : -1);
        e.Handled = true;
    }

    public void Zoom(int step)
    {
        FontSize = Math.Clamp(FontSize + step, 8, 40);
        ZoomChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Toggles "# " comments on the selected lines (Ctrl+K / Ctrl+#).</summary>
    public void ToggleComment()
    {
        int first = Document.GetLineByOffset(SelectionStart).LineNumber;
        int last = Document.GetLineByOffset(SelectionStart + SelectionLength).LineNumber;
        var lines = Enumerable.Range(first, last - first + 1).Select(n => Document.GetLineByNumber(n)).ToList();
        bool allCommented = lines.Where(l => Document.GetText(l).Trim().Length > 0).All(l => Document.GetText(l).TrimStart().StartsWith('#'));
        using (Document.RunUpdate())
        {
            foreach (var l in lines.AsEnumerable().Reverse())
            {
                var text = Document.GetText(l);
                if (text.Trim().Length == 0) continue;
                int lead = text.Length - text.TrimStart().Length;
                if (allCommented)
                {
                    int len = text[lead..].StartsWith("# ") ? 2 : 1;
                    Document.Remove(l.Offset + lead, len);
                }
                else Document.Insert(l.Offset + lead, "# ");
            }
        }
    }

    // ------------------------------------------------------------------ hover

    private void OnMouseHover(object sender, MouseEventArgs e)
    {
        var pos = GetPositionFromPoint(e.GetPosition(this));
        if (pos == null) return;
        int offset = Document.GetOffset(pos.Value.Location);
        var diags = DiagnosticsAt(offset).ToList();
        var text = string.Join("\n", diags.Select(d => $"{PSDebugger.Core.Export.Labels.Severity(d.Severity)}: {d.Title}"));
        var word = VariableAt(offset);
        if (text.Length == 0 && word == null && CommandHoverText(offset) is { } cmdText) text = cmdText;
        if (text.Length > 0) ShowTip(text);
        if (word != null && VariableHover != null)
        {
            VariableHover(word, value => Dispatcher.BeginInvoke(() =>
            {
                if (!IsMouseOver) return;
                ShowTip((text.Length > 0 ? text + "\n\n" : "") + value);
            }));
        }
        e.Handled = text.Length > 0;
    }

    private void ShowTip(string text)
    {
        _hoverTip ??= new ToolTip { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
        _hoverTip.PlacementTarget = this;
        _hoverTip.Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
        _hoverTip.IsOpen = true;
    }

    /// <summary>The $variable at the offset (without the $), or null.</summary>
    public string? VariableAt(int offset)
    {
        if (offset < 0 || offset > Document.TextLength) return null;
        var line = Document.GetLineByOffset(offset);
        var text = Document.GetText(line);
        int col = offset - line.Offset;
        int s = Math.Min(col, text.Length);
        while (s > 0 && (char.IsLetterOrDigit(text[s - 1]) || text[s - 1] is '_' or ':')) s--;
        if (s == 0 || text[s - 1] != '$') return null;
        int e = col;
        while (e < text.Length && (char.IsLetterOrDigit(text[e]) || text[e] is '_')) e++;
        var name = text[s..e];
        return name.Length > 0 ? name : null;
    }

    /// <summary>The word (command name, parameter, variable) at the caret – used for context help.</summary>
    public string WordAtCaret()
    {
        int offset = CaretOffset;
        var line = Document.GetLineByOffset(offset);
        var text = Document.GetText(line);
        int col = offset - line.Offset;
        int s = Math.Min(col, text.Length), e = s;
        while (s > 0 && (char.IsLetterOrDigit(text[s - 1]) || text[s - 1] is '-' or '_' or '$')) s--;
        while (e < text.Length && (char.IsLetterOrDigit(text[e]) || text[e] is '-' or '_')) e++;
        return text[s..e].Trim('-');
    }
}
