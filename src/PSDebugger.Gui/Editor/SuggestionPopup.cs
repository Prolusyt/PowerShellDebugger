using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// The suggestion list under the caret. Unlike AvalonEdit's completion window it is not a window of its
/// own and can never take the keyboard focus: typing always goes on in the editor, the list only follows
/// along. Tab inserts the marked entry, ↑/↓ choose, Esc closes; Enter is a normal new line.
/// </summary>
internal sealed class SuggestionPopup
{
    private const int MaxShown = 200;
    private readonly ScriptEditor _editor;
    private readonly Popup _popup;
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 520, MaxHeight = 120, FontSize = 11.5, Margin = new Thickness(8, 4, 8, 0) };
    private List<ICompletionData> _all = new();
    private List<ICompletionData> _shown = new();
    private int _selected = -1;

    public SuggestionPopup(ScriptEditor editor)
    {
        _editor = editor;
        _scroll = new ScrollViewer
        {
            Content = _rows, MaxHeight = 250, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        _info.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        var keys = new TextBlock { Text = Loc.T("ide.suggest.keys"), FontSize = 11, Margin = new Thickness(8, 2, 8, 4) };
        keys.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        var panel = new DockPanel { Focusable = false };
        DockPanel.SetDock(keys, Dock.Bottom);
        DockPanel.SetDock(_info, Dock.Bottom);
        panel.Children.Add(keys);
        panel.Children.Add(_info);
        panel.Children.Add(_scroll);
        var border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3), MinWidth = 260, Child = panel, Focusable = false };
        border.SetResourceReference(Border.BackgroundProperty, "Bg.Panel");
        border.SetResourceReference(Border.BorderBrushProperty, "Border.Default");
        border.SetResourceReference(TextElement.ForegroundProperty, "Fg.Default");
        _popup = new Popup
        {
            Child = border, AllowsTransparency = true, StaysOpen = true, Focusable = false,
            PlacementTarget = editor.TextArea.TextView, Placement = PlacementMode.Relative,
        };
        _popup.Closed += (_, _) => Closed?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? Closed;
    public bool IsOpen => _popup.IsOpen;
    /// <summary>Opened while typing (only entries that start with the typed word) or on request (Ctrl+Space).</summary>
    public bool Automatic { get; private set; }
    public int StartOffset { get; private set; }
    public ICompletionData? Selected => _selected >= 0 && _selected < _shown.Count ? _shown[_selected] : null;
    public IReadOnlyList<ICompletionData> Shown => _shown;

    public void Open(int startOffset, IEnumerable<ICompletionData> items, bool automatic, ICompletionData? preselect)
    {
        StartOffset = startOffset;
        Automatic = automatic;
        _all = items.ToList();
        _selected = -1;
        if (!Refilter(preselect)) return;
        Place();
        _popup.IsOpen = true;
    }

    public void Close()
    {
        if (_popup.IsOpen) _popup.IsOpen = false;
    }

    /// <summary>Filters by the word between the start and the caret; closes when the caret left the word or
    /// nothing matches any more. false = closed.</summary>
    public bool Refilter(ICompletionData? preselect = null)
    {
        var doc = _editor.Document;
        int caret = _editor.CaretOffset;
        if (caret < StartOffset || StartOffset > doc.TextLength
            || doc.GetLineByOffset(caret).LineNumber != doc.GetLineByOffset(StartOffset).LineNumber) { Close(); return false; }
        var typed = doc.GetText(StartOffset, caret - StartOffset);
        if (typed.Any(char.IsWhiteSpace)) { Close(); return false; }
        bool IsDocEntry(ICompletionData d) => d is CompletionItem { Instead: not null };
        var starts = _all.Where(d => typed.Length == 0 || (!IsDocEntry(d) && d.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase))).ToList();
        var contains = Automatic || typed.Length == 0 ? new List<ICompletionData>()
            : _all.Where(d => !IsDocEntry(d) && !starts.Contains(d) && d.Text.Contains(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        var shown = starts.Concat(contains).Take(MaxShown).ToList();
        if (shown.Count == 0 || shown.All(IsDocEntry)) { Close(); return false; }
        // a list that only repeats exactly what is already typed does not help
        if (Automatic && shown.Count == 1 && shown[0].Text.Equals(typed, StringComparison.OrdinalIgnoreCase)) { Close(); return false; }

        var keep = preselect ?? Selected;
        _shown = shown;
        _selected = keep != null && _shown.IndexOf(keep) is >= 0 and var k ? k : _shown.FindIndex(d => !IsDocEntry(d));
        if (typed.Length > 0 && _shown.FindIndex(d => !IsDocEntry(d) && d.Text.Equals(typed, StringComparison.OrdinalIgnoreCase)) is >= 0 and var exact) _selected = exact;
        Render();
        return true;
    }

    public void Move(int delta)
    {
        if (_shown.Count == 0) return;
        _selected = Math.Clamp((_selected < 0 ? 0 : _selected) + delta, 0, _shown.Count - 1);
        Render();
    }

    /// <summary>Inserts the marked entry (Tab or double-click). false = nothing marked.</summary>
    public bool Accept()
    {
        var item = Selected;
        if (item == null) return false;
        int start = StartOffset, caret = Math.Max(StartOffset, _editor.CaretOffset);
        Close();
        item.Complete(_editor.TextArea, new TextSegment { StartOffset = start, Length = caret - start }, EventArgs.Empty);
        _editor.TextArea.Focus();
        return true;
    }

    private void Render()
    {
        _rows.Children.Clear();
        for (int i = 0; i < _shown.Count; i++)
        {
            var d = _shown[i];
            int index = i;
            var row = new Border
            {
                Padding = new Thickness(8, 2, 8, 2), Focusable = false, Cursor = Cursors.Hand,
                Child = new TextBlock { Text = d.Content?.ToString() ?? d.Text, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = _editor.FontFamily, FontSize = Math.Max(11, _editor.FontSize - 1) },
            };
            if (i == _selected) row.SetResourceReference(Border.BackgroundProperty, "Bg.Selection");
            else row.Background = Brushes.Transparent;
            row.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                if (e.ClickCount >= 2) { _selected = index; Accept(); return; }
                _selected = index;
                Render();
                _editor.TextArea.Focus();
            };
            _rows.Children.Add(row);
        }
        var desc = Selected?.Description?.ToString() ?? "";
        _info.Text = desc;
        _info.Visibility = desc.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_selected >= 0 && _selected < _rows.Children.Count && _rows.Children[_selected] is FrameworkElement sel)
            _editor.Dispatcher.BeginInvoke(() => sel.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>After scrolling: follows the word; closes only when the word left the visible part.</summary>
    public void Reposition()
    {
        if (!IsOpen) return;
        if (!Place()) Close();
    }

    private bool Place()
    {
        var view = _editor.TextArea.TextView;
        if (StartOffset > _editor.Document.TextLength) return false;
        var loc = _editor.Document.GetLocation(StartOffset);
        var p = view.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(loc), VisualYPosition.LineBottom) - view.ScrollOffset;
        _popup.HorizontalOffset = Math.Max(0, p.X - 6);
        _popup.VerticalOffset = p.Y + 2;
        // force WPF to move an open popup to the new offsets
        if (_popup.IsOpen) { _popup.HorizontalOffset += 0.01; _popup.HorizontalOffset -= 0.01; }
        return view.ActualHeight <= 0 || (p.Y >= 0 && p.Y <= view.ActualHeight + 1);
    }
}
