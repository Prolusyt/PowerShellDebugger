using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Export;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Views;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>One entry of the analysis list.</summary>
public sealed class DiagnosticItem : Observable
{
    public DiagnosticItem(Diagnostic d) { Diagnostic = d; }
    public Diagnostic Diagnostic { get; }
    public string Location => $"{Diagnostic.Line}:{Diagnostic.Column}";
    /// <summary>0 = must be fixed (errors), 1 = should be checked (warnings), 2 = tips.</summary>
    public int GroupOrder => Diagnostic.Severity switch { Severity.Error => 0, Severity.Warning => 1, _ => 2 };
    public string GroupTitle => Loc.T(GroupOrder switch { 0 => "gui.diag.groupMust", 1 => "gui.diag.groupShould", _ => "gui.diag.groupTips" });
    public string LineText => Loc.T("gui.diag.line", Diagnostic.Line);
    /// <summary>The first sentence of the solution, shown right in the list.</summary>
    public string ShortFix
    {
        get
        {
            var h = (Diagnostic.HowToFix ?? "").Replace('\n', ' ').Trim();
            var m = System.Text.RegularExpressions.Regex.Match(h, @"^(.+?[.!?])(\s|$)");
            if (m.Success) h = m.Groups[1].Value;
            return h.Length > 140 ? h[..139] + "…" : h;
        }
    }
    public System.Windows.Visibility ShortFixVisibility => string.IsNullOrWhiteSpace(Diagnostic.HowToFix) ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
    /// <summary>✔ only for corrections that are safe to apply; suggestions get their own badge.</summary>
    public System.Windows.Visibility FixBadgeVisibility => Diagnostic.HasSafeFix ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    public System.Windows.Visibility SuggestionBadgeVisibility => Diagnostic.HasFix && Diagnostic.FixIsSuggestion ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
    public string SuggestionTag => Loc.T("gui.diag.suggestionTag");
    public string ToolTipText => $"{Labels.Severity(Diagnostic.Severity)} · {Labels.Kind(Diagnostic.Kind)} · {Labels.Category(Diagnostic.Category)} · {Diagnostic.RuleId} · {Location}";
    public string Title => Diagnostic.Title;
    public string SeverityText => Labels.Severity(Diagnostic.Severity);
    public string CategoryText => Labels.Category(Diagnostic.Category);
    public string RuleId => Diagnostic.RuleId;
    public bool HasFix => Diagnostic.HasFix;
    public string Glyph => Diagnostic.Severity switch
    {
        Severity.Error => "",       // error badge
        Severity.Warning => "",     // warning
        Severity.Information => "", // info
        _ => "",                    // lightbulb
    };
    public string SeverityBrushKey => Diagnostic.Severity switch
    {
        Severity.Error => "Sev.Error",
        Severity.Warning => "Sev.Warning",
        Severity.Information => "Sev.Info",
        _ => "Sev.Hint",
    };
    public Brush SeverityBrush => ThemeManager.Brush(SeverityBrushKey);

    private bool _selectedForFix;
    /// <summary>Checked in the correction panel ("apply selected corrections").</summary>
    public bool SelectedForFix { get => _selectedForFix; set => Set(ref _selectedForFix, value); }
}

/// <summary>One line of script output in the output panel.</summary>
public sealed class OutputLine
{
    public OutputLine(string stream, string text) { Stream = stream; Text = text; }

    /// <summary>A line made of pieces; the colours are kept only when at least one piece has its own colour.</summary>
    public OutputLine(string stream, IReadOnlyList<OutputSegment> segments)
    {
        Stream = stream;
        Text = OutputLineBuilder.TextOf(segments);
        if (!OutputLineBuilder.IsPlain(segments)) Segments = segments;
    }

    public string Stream { get; }
    public string Text { get; }
    /// <summary>The coloured pieces of the line, or null when the whole line has the colour of its stream.</summary>
    public IReadOnlyList<OutputSegment>? Segments { get; }
    public string BrushKey => Stream switch
    {
        OutputStreams.HostError => "Stream.Error",
        OutputStreams.Warning => "Stream.Warning",
        OutputStreams.Verbose => "Stream.Verbose",
        OutputStreams.Debug => "Stream.Debug",
        OutputStreams.Information => "Stream.Information",
        OutputStreams.Input => "Stream.Input",
        "status" => "Fg.Subtle",
        _ => "Stream.Output",
    };
}

/// <summary>A runtime error with its beginner explanation.</summary>
public sealed class RuntimeErrorItem
{
    public RuntimeErrorItem(RuntimeErrorInfo error, RuntimeErrorExplanation explanation) { Error = error; Explanation = explanation; }
    public RuntimeErrorInfo Error { get; }
    public RuntimeErrorExplanation Explanation { get; }
    public string Location => Error.Line > 0 ? Loc.T("gui.common.lineN", Error.Line) : "";
    public string Message => Error.Message;
    public string Title => Explanation.Title;
    public string Kind => Error.Terminating ? Loc.T("gui.errors.terminating") : Loc.T("gui.errors.nonTerminating");
}

/// <summary>A node of the variables tree (Name | Value | Type | Scope), expanded lazily through the worker.</summary>
public sealed class VariableNode : Observable
{
    private static readonly VariableNode Placeholder = new(new VariableInfo { Name = "…" }, null);
    private readonly Func<VariableNode, Task<List<VariableInfo>>>? _expand;
    private bool _isExpanded, _loaded;

    public VariableNode(VariableInfo info, Func<VariableNode, Task<List<VariableInfo>>>? expand)
    {
        Info = info;
        _expand = expand;
        if (info.Expandable && expand != null) Children.Add(Placeholder);
    }

    public VariableInfo Info { get; }
    public string Name => Info.Name;
    public string Value => Info.Blocked ? (Info.Reason ?? Loc.T("gui.vars.blocked")) : Info.Error ?? Info.Value;
    public string Type => Info.Type;
    public string Scope => Info.Scope;
    public bool Changed { get; set; }
    public ObservableCollection<VariableNode> Children { get; } = new();

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!Set(ref _isExpanded, value) || !value || _loaded || _expand == null) return;
            _loaded = true;
            _ = LoadAsync();
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            var items = await _expand!(this);
            Children.Clear();
            foreach (var i in items) Children.Add(new VariableNode(i, _expand));
            if (items.Count == 0) Children.Add(new VariableNode(new VariableInfo { Name = Loc.T("gui.vars.empty") }, null));
        }
        catch (Exception ex)
        {
            Children.Clear();
            Children.Add(new VariableNode(new VariableInfo { Name = "!", Value = ex.Message }, null));
        }
    }
}

/// <summary>Watch expression with its last value.</summary>
public sealed class WatchItem : Observable
{
    private string _expression = "", _value = "", _type = "";
    private bool _isError;
    public string Expression { get => _expression; set => Set(ref _expression, value); }
    public string Value { get => _value; set => Set(ref _value, value); }
    public string Type { get => _type; set => Set(ref _type, value); }
    public bool IsError { get => _isError; set => Set(ref _isError, value); }
}

public sealed class CallStackItem
{
    public CallStackItem(StackFrameInfo frame, string displayFile) { Frame = frame; DisplayFile = displayFile; }
    public StackFrameInfo Frame { get; }
    public string DisplayFile { get; }
    public string Function => Frame.FunctionName;
    public string Location => $"{DisplayFile}:{Frame.Line}";
    public string Arguments => string.Join(", ", Frame.Arguments.Select(a => $"-{a.Name} {a.Value}"));
}

public sealed class BreakpointItem
{
    public BreakpointItem(string text, Action remove, Action? goTo) { Text = text; Remove = remove; GoTo = goTo; }
    public string Text { get; }
    public Action Remove { get; }
    public Action? GoTo { get; }
}

public sealed class ExplanationRow
{
    public ExplanationRow(PSDebugger.Core.Explain.ExplanationItem item) { Item = item; }
    public PSDebugger.Core.Explain.ExplanationItem Item { get; }
    public string Location => Item.Line > 0 ? Item.Line.ToString() : "";
    public string Code => Item.Code;
    public string Text => Item.Text;
    public System.Windows.Thickness Indent => new(Item.Depth * 14, 0, 0, 0);
}
