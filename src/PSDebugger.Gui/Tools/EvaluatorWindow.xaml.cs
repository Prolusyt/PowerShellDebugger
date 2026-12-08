using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Result of one evaluation. <paramref name="Blocked"/> = the expression was refused because it
/// could change something (the <paramref name="Error"/> text says why).
/// </summary>
public sealed record EvaluationResult(bool Ok, string Value, string Type, string? Error, bool Blocked);

/// <summary>
/// "Safe expression evaluator": evaluates side-effect-free expressions through a delegate supplied
/// by the main window (paused debug session or a safe worker evaluation). This window never runs
/// PowerShell itself and is not a sandbox.
/// </summary>
public partial class EvaluatorWindow : ToolWindow
{
    public enum EntryState { Ok, Error, Blocked }

    public sealed record HistoryEntry(string Expression, string Value, string Detail, EntryState State);

    private static readonly TimeSpan EvalTimeout = TimeSpan.FromSeconds(20);

    private readonly Func<string, Task<EvaluationResult>> _evaluate;
    private readonly ObservableCollection<HistoryEntry> _history = new();
    private readonly List<string> _inputs = new();
    private int _recall = -1;
    private bool _busy;

    public EvaluatorWindow(Func<string, Task<EvaluationResult>> evaluate)
    {
        _evaluate = evaluate ?? throw new ArgumentNullException(nameof(evaluate));
        InitializeComponent();
        HistoryList.ItemsSource = _history;
        StatusText.Text = Loc.T("tools.eval.ready");
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                _ = EvaluateAsync();
                break;
            case Key.Up when _inputs.Count > 0:
                e.Handled = true;
                _recall = _recall < 0 ? _inputs.Count - 1 : Math.Max(0, _recall - 1);
                SetInput(_inputs[_recall]);
                break;
            case Key.Down when _recall >= 0:
                e.Handled = true;
                _recall++;
                if (_recall >= _inputs.Count) { _recall = -1; SetInput(""); }
                else SetInput(_inputs[_recall]);
                break;
        }
    }

    private void SetInput(string text)
    {
        InputBox.Text = text;
        InputBox.CaretIndex = text.Length;
        InputBox.Focus();
    }

    private void OnEvaluate(object sender, RoutedEventArgs e) => _ = EvaluateAsync();

    private void OnExample(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string code }) SetInput(code);
    }

    private async Task EvaluateAsync()
    {
        var expr = InputBox.Text.Trim();
        if (_busy || expr.Length == 0) return;
        _busy = true;
        EvaluateButton.IsEnabled = false;
        StatusText.Text = Loc.T("tools.eval.busy");
        if (_inputs.Count == 0 || _inputs[^1] != expr) _inputs.Add(expr);
        _recall = -1;

        HistoryEntry entry;
        try
        {
            var task = _evaluate(expr);
            var finished = await Task.WhenAny(task, Task.Delay(EvalTimeout));
            if (finished != task)
            {
                _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // observe a late failure
                entry = new HistoryEntry(expr, Loc.T("tools.eval.timeout", (int)EvalTimeout.TotalSeconds), "", EntryState.Error);
            }
            else
            {
                entry = ToEntry(expr, await task);
            }
        }
        catch (Exception ex)
        {
            entry = new HistoryEntry(expr, Loc.T("tools.common.error", ex.Message), "", EntryState.Error);
        }

        _history.Add(entry);
        HistoryList.ScrollIntoView(entry);
        InputBox.Clear();
        _busy = false;
        EvaluateButton.IsEnabled = true;
        StatusText.Text = entry.State == EntryState.Blocked ? Loc.T("tools.eval.blockedHint") : Loc.T("tools.eval.ready");
        InputBox.Focus();
    }

    private static HistoryEntry ToEntry(string expr, EvaluationResult? r)
    {
        if (r == null) return new HistoryEntry(expr, Loc.T("tools.eval.noResult"), "", EntryState.Error);
        if (r.Blocked)
            return new HistoryEntry(expr, Loc.T("tools.eval.blocked", r.Error ?? ""), Loc.T("tools.eval.blockedDetail"), EntryState.Blocked);
        if (!r.Ok)
            return new HistoryEntry(expr, r.Error ?? Loc.T("tools.eval.failed"), "", EntryState.Error);
        var value = string.IsNullOrEmpty(r.Value) ? Loc.T("tools.eval.empty") : r.Value;
        var detail = string.IsNullOrWhiteSpace(r.Type) ? "" : Loc.T("tools.eval.type", r.Type);
        return new HistoryEntry(expr, value, detail, EntryState.Ok);
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        _history.Clear();
        StatusText.Text = Loc.T("tools.eval.ready");
        InputBox.Focus();
    }

    private void OnHistoryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryEntry h) SetInput(h.Expression);
    }

    private void OnReuse(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryEntry h) SetInput(h.Expression);
    }

    private void OnCopyValue(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryEntry h)
            StatusText.Text = ToolUi.TryCopy(h.Value) ? Loc.T("tools.common.copied") : Loc.T("tools.common.copyFailed");
    }
}
