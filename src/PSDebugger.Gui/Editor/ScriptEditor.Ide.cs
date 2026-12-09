using System.Management.Automation.Language;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// IDE features of the editor (IntelliJ-style): code folding, highlighting of the symbol under the
/// caret, automatic closing of brackets and quotes, line operations, extend/shrink selection, live
/// templates, parameter info and command documentation on hover. Everything is static: nothing runs.
/// </summary>
public sealed partial class ScriptEditor
{
    private FoldingManager? _folding;
    private readonly OccurrenceRenderer _occurrences = new();
    private readonly DispatcherTimer _ideTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer _caretTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private CodeNavigator? _nav;
    private int _navVersion = -1;
    private int _textVersion;
    private bool _navPending;
    private readonly Stack<(int start, int end)> _selectionHistory = new();
    private (int start, int end) _lastExpanded = (-1, -1);
    private readonly List<TextAnchor> _autoClosed = new();
    private Popup? _infoPopup;

    /// <summary>A new structure (outline, folds) is available for the current text.</summary>
    public event EventHandler? NavigatorUpdated;
    /// <summary>The caret rested after moving (breadcrumbs, structure selection).</summary>
    public event EventHandler? CaretIdle;
    /// <summary>Ctrl+click on a symbol (go to declaration).</summary>
    public event Action<int>? CtrlClick;
    /// <summary>Diagnostics or occurrences changed (error stripe).</summary>
    public event EventHandler? MarkersChanged;

    public bool AutoClosePairs { get; set; } = true;
    public bool HighlightOccurrences { get; set; } = true;
    public IReadOnlyList<(int start, int length, bool definition)> OccurrenceRanges => _occurrences.Ranges;
    public FoldingManager? Folding => _folding;

    private void InitIde()
    {
        _folding = FoldingManager.Install(TextArea);
        TextArea.TextView.BackgroundRenderers.Insert(0, _occurrences);
        TextChanged += (_, _) =>
        {
            _textVersion++;
            if (_occurrences.Ranges.Count > 0) { _occurrences.Ranges = Array.Empty<(int, int, bool)>(); TextArea.TextView.InvalidateLayer(_occurrences.Layer); MarkersChanged?.Invoke(this, EventArgs.Empty); }
            _ideTimer.Stop(); _ideTimer.Start();
            ClosePopup();
        };
        _ideTimer.Tick += (_, _) => { _ideTimer.Stop(); RefreshNavigatorAsync(); };
        TextArea.Caret.PositionChanged += (_, _) => { _caretTimer.Stop(); _caretTimer.Start(); ClosePopup(); };
        _caretTimer.Tick += (_, _) => { _caretTimer.Stop(); UpdateOccurrences(); CaretIdle?.Invoke(this, EventArgs.Empty); };
        TextArea.SelectionChanged += (_, _) =>
        {
            var cur = (SelectionStart, SelectionStart + SelectionLength);
            if (cur != _lastExpanded) { _selectionHistory.Clear(); _lastExpanded = (-1, -1); }
        };
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || CtrlClick == null) return;
            var pos = GetPositionFromPoint(e.GetPosition(this));
            if (pos == null) return;
            CtrlClick(Document.GetOffset(pos.Value.Location));
            e.Handled = true;
        };
        LostKeyboardFocus += (_, _) => ClosePopup();
    }

    private void ApplyIdeTheme()
    {
        SetResourceReference(FoldingMargin.FoldingMarkerBrushProperty, "Editor.FoldingMarker");
        SetResourceReference(FoldingMargin.FoldingMarkerBackgroundBrushProperty, "Editor.FoldingBg");
        SetResourceReference(FoldingMargin.SelectedFoldingMarkerBrushProperty, "Accent");
        SetResourceReference(FoldingMargin.SelectedFoldingMarkerBackgroundBrushProperty, "Editor.FoldingBg");
        TextArea.TextView.InvalidateLayer(_occurrences.Layer);
    }

    // ================================================================== navigator (parsed structure)

    /// <summary>The parsed structure of the current text (parsed now if the background parse is not ready).</summary>
    public CodeNavigator GetNavigator()
    {
        if (_nav != null && _navVersion == _textVersion) return _nav;
        _nav = new CodeNavigator(Document.Text);
        _navVersion = _textVersion;
        return _nav;
    }

    /// <summary>The structure if it is current, otherwise null (never blocks).</summary>
    public CodeNavigator? CurrentNavigator => _nav != null && _navVersion == _textVersion ? _nav : null;

    private async void RefreshNavigatorAsync()
    {
        if (_navPending) { _ideTimer.Start(); return; }
        _navPending = true;
        int version = _textVersion;
        var text = Document.Text;
        CodeNavigator nav;
        IReadOnlyList<FoldRange> folds;
        try
        {
            (nav, folds) = await Task.Run(() => { var n = new CodeNavigator(text); return (n, n.Folds()); });
        }
        catch { _navPending = false; return; }
        _navPending = false;
        if (version != _textVersion) return; // typed again meanwhile: the timer runs again
        _nav = nav;
        _navVersion = version;
        UpdateFoldings(folds);
        UpdateOccurrences();
        NavigatorUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateFoldings(IReadOnlyList<FoldRange> folds)
    {
        if (_folding == null) return;
        int len = Document.TextLength;
        var list = folds.Where(f => f.StartOffset >= 0 && f.EndOffset <= len && f.EndOffset > f.StartOffset)
            .Select(f => new NewFolding(f.StartOffset, f.EndOffset) { Name = f.Label })
            .OrderBy(f => f.StartOffset).ToList();
        _folding.UpdateFoldings(list, -1);
    }

    // ================================================================== occurrences

    private void UpdateOccurrences()
    {
        var nav = CurrentNavigator;
        IReadOnlyList<(int, int, bool)> ranges = Array.Empty<(int, int, bool)>();
        if (HighlightOccurrences && nav != null && SelectionLength == 0)
        {
            try
            {
                var occ = nav.Occurrences(CaretOffset);
                if (occ.Count >= 2 && occ.Count <= 2000) ranges = occ.Select(o => (o.StartOffset, o.Length, o.IsDefinition)).ToList();
            }
            catch { /* half-typed code */ }
        }
        if (ranges.Count == 0 && _occurrences.Ranges.Count == 0) return;
        _occurrences.Ranges = ranges;
        TextArea.TextView.InvalidateLayer(_occurrences.Layer);
        MarkersChanged?.Invoke(this, EventArgs.Empty);
    }

    // ================================================================== brackets and quotes

    private static readonly Dictionary<char, char> Pairs = new() { ['('] = ')', ['['] = ']', ['{'] = '}', ['"'] = '"', ['\''] = '\'' };

    /// <summary>Overtypes an automatically inserted closing character. true = handled.</summary>
    private bool IdeTextEntering(TextCompositionEventArgs e)
    {
        if (!AutoClosePairs || e.Text.Length != 1 || SelectionLength > 0) return false;
        char c = e.Text[0];
        if (c is not (')' or ']' or '}' or '"' or '\'')) return false;
        int caret = CaretOffset;
        if (caret >= Document.TextLength || Document.GetCharAt(caret) != c) return false;
        _autoClosed.RemoveAll(a => a.IsDeleted);
        var anchor = _autoClosed.FirstOrDefault(a => a.Offset == caret);
        if (anchor == null) return false;
        _autoClosed.Remove(anchor);
        CaretOffset = caret + 1;
        e.Handled = true;
        return true;
    }

    private void IdeTextEntered(TextCompositionEventArgs e)
    {
        if (!AutoClosePairs || e.Text.Length != 1 || !Pairs.TryGetValue(e.Text[0], out var close)) return;
        int caret = CaretOffset;           // after the typed character
        var line = Document.GetLineByOffset(caret);
        var before = Document.GetText(line.Offset, caret - line.Offset - 1);
        if (before.TrimStart().StartsWith('#')) return;            // comment
        char next = caret < line.EndOffset ? Document.GetCharAt(caret) : '\n';
        if (!(char.IsWhiteSpace(next) || next is ')' or ']' or '}' or ',' or ';' or '|' or '\n')) return;
        if (e.Text[0] is '"' or '\'')
        {
            char q = e.Text[0];
            char prev = before.Length > 0 ? before[^1] : ' ';
            if (char.IsLetterOrDigit(prev) || prev == q || prev == '`') return;
            if (before.Count(ch => ch == q) % 2 == 1) return;        // closes an open string
        }
        Document.Insert(caret, close.ToString());
        CaretOffset = caret;
        var anchor = Document.CreateAnchor(caret);
        anchor.MovementType = AnchorMovementType.BeforeInsertion;
        _autoClosed.RemoveAll(a => a.IsDeleted);
        if (_autoClosed.Count > 30) _autoClosed.RemoveAt(0);
        _autoClosed.Add(anchor);
    }

    /// <summary>Enter between brackets, Backspace in an empty pair, Tab after a template abbreviation.</summary>
    private bool IdeKeyDown(KeyEventArgs e)
    {
        if (_completion != null || Keyboard.Modifiers != ModifierKeys.None || IsReadOnly) return false;
        int caret = CaretOffset;
        if (e.Key == Key.Enter && SelectionLength == 0 && caret > 0 && caret < Document.TextLength)
        {
            char prev = Document.GetCharAt(caret - 1), next = Document.GetCharAt(caret);
            if ((prev, next) is ('{', '}') or ('(', ')') or ('[', ']'))
            {
                var line = Document.GetLineByOffset(caret);
                var lineText = Document.GetText(line);
                var indent = lineText[..(lineText.Length - lineText.TrimStart().Length)];
                var nl = TextUtilities.GetNewLineFromDocument(Document, line.LineNumber);
                var unit = new string(' ', IndentSize);
                using (Document.RunUpdate()) Document.Insert(caret, nl + indent + unit + nl + indent);
                CaretOffset = caret + nl.Length + indent.Length + unit.Length;
                e.Handled = true;
                return true;
            }
        }
        if (e.Key == Key.Back && SelectionLength == 0 && caret > 0 && caret < Document.TextLength)
        {
            char prev = Document.GetCharAt(caret - 1), next = Document.GetCharAt(caret);
            _autoClosed.RemoveAll(a => a.IsDeleted);
            if (Pairs.TryGetValue(prev, out var close) && close == next && _autoClosed.Any(a => a.Offset == caret))
            {
                Document.Remove(caret - 1, 2);
                e.Handled = true;
                return true;
            }
        }
        if (e.Key == Key.Tab && SelectionLength == 0 && TryExpandTemplateAtCaret())
        {
            e.Handled = true;
            return true;
        }
        if (e.Key == Key.Escape && _quickDoc?.IsOpen == true) { CloseQuickDoc(); e.Handled = true; return true; }
        if (e.Key == Key.Escape && _infoPopup?.IsOpen == true) { ClosePopup(); e.Handled = true; return true; }
        return false;
    }

    // ================================================================== live templates

    private (int start, string word) WordBeforeCaret()
    {
        int caret = CaretOffset;
        var line = Document.GetLineByOffset(caret);
        int s = caret;
        while (s > line.Offset && char.IsLetter(Document.GetCharAt(s - 1))) s--;
        return (s, Document.GetText(s, caret - s));
    }

    private bool TryExpandTemplateAtCaret()
    {
        var (start, word) = WordBeforeCaret();
        if (word.Length == 0) return false;
        var t = LiveTemplates.Find(word);
        if (t == null) return false;
        var line = Document.GetLineByOffset(start);
        char before = start > line.Offset ? Document.GetCharAt(start - 1) : ' ';
        if (!(char.IsWhiteSpace(before) || before is '|' or '(' or '{' or ';' or '=')) return false;
        InsertTemplate(t, start, word.Length);
        return true;
    }

    /// <summary>Replaces [offset, offset+length) by the expanded template; the selection is used for $SELECTION$.</summary>
    public void InsertTemplate(LiveTemplate template, int offset, int length, string selection = "")
    {
        var line = Document.GetLineByOffset(offset);
        var lineText = Document.GetText(line);
        var indent = lineText[..(lineText.Length - lineText.TrimStart().Length)];
        var nl = TextUtilities.GetNewLineFromDocument(Document, line.LineNumber);
        var (text, caret) = LiveTemplates.Expand(template, indent, selection, nl);
        using (Document.RunUpdate()) Document.Replace(offset, length, text);
        CaretOffset = offset + caret;
        TextArea.Focus();
    }

    /// <summary>Ctrl+J: list of all templates.</summary>
    public void ShowTemplates()
    {
        var (start, _) = WordBeforeCaret();
        _completion?.Close();
        _completion = new CompletionWindow(TextArea) { StartOffset = start, CloseWhenCaretAtBeginning = false, MinWidth = 380 };
        _completion.SetResourceReference(BackgroundProperty, "Bg.Panel");
        _completion.SetResourceReference(ForegroundProperty, "Fg.Default");
        foreach (var t in LiveTemplates.All) _completion.CompletionList.CompletionData.Add(new TemplateCompletionItem(this, t));
        _completion.Closed += (_, _) => _completion = null;
        _completion.Show();
    }

    /// <summary>Ctrl+Alt+T: wrap the selected lines in if / foreach / try / region …</summary>
    public void ShowSurroundWith()
    {
        if (SelectionLength == 0) SelectCurrentLines();
        var menu = new ContextMenu { PlacementTarget = TextArea.TextView, Placement = PlacementMode.Relative };
        var rect = CaretRect();
        menu.HorizontalOffset = rect.Left;
        menu.VerticalOffset = rect.Bottom;
        foreach (var t in LiveTemplates.All.Where(t => t.Body.Contains("$SELECTION$")))
        {
            var item = new MenuItem { Header = t.Abbreviation + "  —  " + t.Description };
            item.Click += (_, _) =>
            {
                var first = Document.GetLineByOffset(SelectionStart);
                var last = Document.GetLineByOffset(Math.Max(SelectionStart, SelectionStart + SelectionLength - 1));
                var sel = Document.GetText(first.Offset, last.EndOffset - first.Offset);
                var indent = sel[..(sel.Length - sel.TrimStart().Length)];
                InsertTemplate(t, first.Offset + indent.Length, last.EndOffset - first.Offset - indent.Length, sel);
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void SelectCurrentLines()
    {
        var first = Document.GetLineByOffset(SelectionStart);
        var last = Document.GetLineByOffset(SelectionStart + SelectionLength);
        Select(first.Offset, last.EndOffset - first.Offset);
    }

    // ================================================================== line operations

    private string NewLine(int lineNumber) => TextUtilities.GetNewLineFromDocument(Document, lineNumber);

    /// <summary>Ctrl+D: duplicates the selection, or the current line.</summary>
    public void DuplicateLineOrSelection()
    {
        if (SelectionLength > 0)
        {
            int s = SelectionStart, len = SelectionLength;
            var text = SelectedText;
            Document.Insert(s + len, text);
            Select(s + len, len);
            return;
        }
        var line = Document.GetLineByOffset(CaretOffset);
        int col = CaretOffset - line.Offset;
        var lineText = Document.GetText(line);
        var nl = NewLine(line.LineNumber);
        Document.Insert(line.EndOffset, nl + lineText);
        var copy = Document.GetLineByNumber(line.LineNumber + 1);
        CaretOffset = copy.Offset + Math.Min(col, copy.Length);
    }

    /// <summary>Deletes the lines of the selection (or the current line).</summary>
    public void DeleteLines()
    {
        var first = Document.GetLineByOffset(SelectionStart);
        var last = Document.GetLineByOffset(SelectionStart + SelectionLength);
        int start = first.Offset, end = last.EndOffset + last.DelimiterLength;
        if (last.DelimiterLength == 0 && first.PreviousLine != null) start = first.PreviousLine.EndOffset; // last line: remove the line break before
        int col = CaretOffset - Document.GetLineByOffset(CaretOffset).Offset;
        Document.Remove(start, end - start);
        var line = Document.GetLineByOffset(Math.Min(start, Document.TextLength));
        CaretOffset = line.Offset + Math.Min(col, line.Length);
    }

    /// <summary>Alt+Shift+Up/Down: moves the selected lines up or down by one line.</summary>
    public void MoveLines(int direction)
    {
        var first = Document.GetLineByOffset(SelectionStart);
        var last = Document.GetLineByOffset(Math.Max(SelectionStart, SelectionStart + SelectionLength - (SelectionLength > 0 && Document.GetLineByOffset(SelectionStart + SelectionLength).Offset == SelectionStart + SelectionLength ? 1 : 0)));
        var neighbour = direction < 0 ? first.PreviousLine : last.NextLine;
        if (neighbour == null) return;
        int selStart = SelectionStart, selLen = SelectionLength, caret = CaretOffset;
        var nl = NewLine(first.LineNumber);
        var block = Document.GetText(first.Offset, last.EndOffset - first.Offset);
        var other = Document.GetText(neighbour);
        int shift;
        using (Document.RunUpdate())
        {
            if (direction < 0)
            {
                Document.Replace(neighbour.Offset, last.EndOffset - neighbour.Offset, block + nl + other);
                shift = -(other.Length + nl.Length);
            }
            else
            {
                Document.Replace(first.Offset, neighbour.EndOffset - first.Offset, other + nl + block);
                shift = other.Length + nl.Length;
            }
        }
        if (selLen > 0) Select(selStart + shift, selLen);
        else CaretOffset = Math.Clamp(caret + shift, 0, Document.TextLength);
    }

    // ================================================================== extend / shrink selection

    public void ExpandSelection()
    {
        var cur = (SelectionStart, SelectionStart + SelectionLength);
        var next = GetNavigator().ExpandSelection(cur.Item1, cur.Item2);
        if (next == null) return;
        if (cur != _lastExpanded) _selectionHistory.Clear();
        _selectionHistory.Push(cur);
        _lastExpanded = next.Value;
        Select(next.Value.Item1, next.Value.Item2 - next.Value.Item1);
    }

    public void ShrinkSelection()
    {
        var cur = (SelectionStart, SelectionStart + SelectionLength);
        if (cur != _lastExpanded || _selectionHistory.Count == 0) return;
        var prev = _selectionHistory.Pop();
        _lastExpanded = prev;
        if (prev.Item2 > prev.Item1) Select(prev.Item1, prev.Item2 - prev.Item1);
        else { Select(prev.Item1, 0); CaretOffset = prev.Item1; _lastExpanded = (prev.Item1, prev.Item1); }
    }

    // ================================================================== folding commands

    public void FoldAtCaret(bool collapse)
    {
        if (_folding == null) return;
        var f = _folding.GetFoldingsContaining(CaretOffset).OrderBy(x => x.Length).FirstOrDefault(x => x.IsFolded != collapse);
        if (f != null) f.IsFolded = collapse;
    }

    public void FoldAll(bool collapse)
    {
        if (_folding == null) return;
        foreach (var f in _folding.AllFoldings) f.IsFolded = collapse;
    }

    // ================================================================== diagnostics navigation

    public IEnumerable<Diagnostic> DiagnosticsOnLine(int line) =>
        _markers.Where(m => m.StartOffset <= Document.TextLength && Document.GetLineByOffset(Math.Min(m.StartOffset, Document.TextLength)).LineNumber == line).Select(m => m.Diagnostic);

    /// <summary>F2 / Shift+F2: next / previous error or warning (any finding if there is none).</summary>
    public bool GoToNextDiagnostic(bool forward)
    {
        var all = _markers.OrderBy(m => m.StartOffset).ToList();
        var serious = all.Where(m => m.Diagnostic.Severity is Severity.Error or Severity.Warning).ToList();
        var list = serious.Count > 0 ? serious : all;
        if (list.Count == 0) return false;
        int caret = CaretOffset;
        var target = forward
            ? list.FirstOrDefault(m => m.StartOffset > caret) ?? list[0]
            : list.LastOrDefault(m => m.StartOffset < caret) ?? list[^1];
        var loc = Document.GetLocation(target.StartOffset);
        GoTo(loc.Line, loc.Column, target.Length);
        return true;
    }

    // ================================================================== popups (parameter info, quick info)

    private Rect CaretRect()
    {
        var r = TextArea.Caret.CalculateCaretRectangle();
        var off = TextArea.TextView.ScrollOffset;
        return new Rect(r.Left - off.X, r.Top - off.Y, r.Width, r.Height);
    }

    public void ShowInfoPopup(string text)
    {
        ClosePopup();
        var r = CaretRect();
        var border = new Border
        {
            Padding = new Thickness(8, 5, 8, 5), BorderThickness = new Thickness(1), MaxWidth = 720,
            Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontFamily = FontFamily, FontSize = Math.Max(11, FontSize - 1) },
        };
        border.SetResourceReference(Border.BackgroundProperty, "Bg.Panel");
        border.SetResourceReference(Border.BorderBrushProperty, "Border.Default");
        ((TextBlock)border.Child).SetResourceReference(TextBlock.ForegroundProperty, "Fg.Default");
        _infoPopup = new Popup
        {
            PlacementTarget = TextArea.TextView, Placement = PlacementMode.Relative,
            HorizontalOffset = r.Left, VerticalOffset = Math.Max(0, r.Top - 4) , AllowsTransparency = true, StaysOpen = true, Child = border,
        };
        // above the line when there is room, otherwise below
        border.Loaded += (_, _) =>
        {
            if (_infoPopup == null) return;
            _infoPopup.VerticalOffset = r.Top - border.ActualHeight - 4 >= 0 ? r.Top - border.ActualHeight - 4 : r.Bottom + 4;
        };
        _infoPopup.IsOpen = true;
    }

    public void ClosePopup()
    {
        if (_infoPopup == null) return;
        _infoPopup.IsOpen = false;
        _infoPopup = null;
    }

    /// <summary>The command call the caret is in (innermost), with its name.</summary>
    public (CommandAst ast, string name)? CommandAtCaret()
    {
        var nav = GetNavigator();
        int caret = CaretOffset;
        var cmd = nav.Parsed.Ast.FindAll(a => a is CommandAst && a.Extent.StartOffset <= caret && caret <= a.Extent.EndOffset + 1, true)
            .Cast<CommandAst>().OrderBy(c => c.Extent.EndOffset - c.Extent.StartOffset).FirstOrDefault();
        var name = cmd?.GetCommandName();
        return cmd != null && name != null ? (cmd, name) : null;
    }

    /// <summary>Ctrl+P: the parameters of the command at the caret (from the offline metadata or the script itself).</summary>
    public bool ShowParameterInfo()
    {
        var at = CommandAtCaret();
        if (at == null) return false;
        var text = ParameterInfoText(at.Value.name);
        if (text == null) return false;
        ShowInfoPopup(text);
        return true;
    }

    public string? ParameterInfoText(string commandName)
    {
        var nav = GetNavigator();
        var fn = nav.Parsed.Ast.FindAll(a => a is FunctionDefinitionAst f && string.Equals(f.Name, commandName, StringComparison.OrdinalIgnoreCase), true)
            .Cast<FunctionDefinitionAst>().FirstOrDefault();
        if (fn != null)
        {
            var ps = (IReadOnlyList<ParameterAst>?)fn.Parameters ?? fn.Body.ParamBlock?.Parameters ?? (IReadOnlyList<ParameterAst>)Array.Empty<ParameterAst>();
            var parts = ps.Select(p =>
            {
                bool mandatory = p.Attributes.OfType<AttributeAst>().Any(a => a.TypeName.Name == "Parameter"
                    && a.NamedArguments.Any(n => n.ArgumentName.Equals("Mandatory", StringComparison.OrdinalIgnoreCase)));
                var s = "-" + p.Name.VariablePath.UserPath + (p.StaticType == typeof(System.Management.Automation.SwitchParameter) ? "" : " <" + p.StaticType.Name + ">");
                return mandatory ? s : "[" + s + "]";
            });
            return fn.Name + " " + string.Join(" ", parts) + "\n" + Loc.T("ide.paramInfo.local");
        }
        var meta = CommandDatabase.Default.Get(commandName) ?? CommandDatabase.Default.Get(commandName, CommandDatabase.V7);
        if (meta == null) return null;
        if (meta.AliasOf != null) meta = CommandDatabase.Default.Get(meta.AliasOf) ?? meta;
        var lines = meta.Syntax.Count > 0 ? meta.Syntax : new List<string> { meta.Name };
        var header = meta.Synopsis is { Length: > 0 } syn ? syn + "\n\n" : "";
        return header + string.Join("\n", lines.Take(6)) + (lines.Count > 6 ? "\n…" : "");
    }

    /// <summary>The known command (cmdlet, alias) under the mouse, with its extent – for the quick documentation.</summary>
    private (string name, int start, int end)? HoverCommandAt(int offset)
    {
        var nav = CurrentNavigator;
        if (nav == null) return null;
        SymbolRef? sym;
        try { sym = nav.SymbolAt(offset); } catch { return null; }
        if (sym == null || sym.Kind != SymbolKind.Command) return null;
        var db = CommandDatabase.Default;
        if ((db.Get(sym.Name) ?? db.Get(sym.Name, CommandDatabase.V7)) == null) return null;
        return (sym.Name, sym.StartOffset, sym.EndOffset);
    }

    /// <summary>Text for hovering over a command: name and synopsis.</summary>
    private string? CommandHoverText(int offset)
    {
        var nav = CurrentNavigator;
        if (nav == null) return null;
        SymbolRef? sym;
        try { sym = nav.SymbolAt(offset); } catch { return null; }
        if (sym == null) return null;
        if (sym.Kind == SymbolKind.Function)
            return ParameterInfoText(sym.Name);
        if (sym.Kind != SymbolKind.Command) return null;
        var meta = CommandDatabase.Default.Get(sym.Name) ?? CommandDatabase.Default.Get(sym.Name, CommandDatabase.V7);
        if (meta == null) return null;
        // an alias (short form) such as gps or select: say what it stands for
        bool isAlias = !meta.Name.Equals(sym.Name, StringComparison.OrdinalIgnoreCase);
        var head = isAlias ? Loc.T("ide.hover.alias", sym.Name, meta.Name) : meta.Name + (meta.AliasOf != null ? " → " + meta.AliasOf : "");
        return head + (string.IsNullOrEmpty(meta.Synopsis) ? "" : "\n" + meta.Synopsis) + "\n" + Loc.T("ide.hover.moreHelp");
    }
}
