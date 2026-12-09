using System.Collections.ObjectModel;
using ICSharpCode.AvalonEdit.Document;
using PSDebugger.Core.Execution;

namespace PSDebugger.Gui.Editor;

/// <summary>A line breakpoint that follows its line while the user edits (text anchor).</summary>
public sealed class EditorBreakpoint
{
    public EditorBreakpoint(TextAnchor anchor) { Anchor = anchor; }
    public TextAnchor Anchor { get; }
    public int Line => Anchor.IsDeleted ? -1 : Anchor.Line;
    public string? Condition { get; set; }
    public bool Enabled { get; set; } = true;
    public int HitCount { get; set; }
    /// <summary>Logpoint: write this message instead of stopping.</summary>
    public string? LogMessage { get; set; }
    public bool IsLogpoint => !string.IsNullOrEmpty(LogMessage);

    public BreakpointSpec ToSpec() => new() { Kind = BreakpointKind.Line, Line = Line, Condition = Condition, Enabled = Enabled, LogMessage = LogMessage };
}

/// <summary>Breakpoints of one document.</summary>
public sealed class BreakpointStore
{
    private readonly TextDocument _doc;
    public BreakpointStore(TextDocument doc) { _doc = doc; }

    public ObservableCollection<EditorBreakpoint> Items { get; } = new();
    public event EventHandler? Changed;

    public EditorBreakpoint? At(int line) => Items.FirstOrDefault(b => b.Line == line);

    public EditorBreakpoint Toggle(int line, string? condition = null)
    {
        var existing = At(line);
        if (existing != null) { Items.Remove(existing); Changed?.Invoke(this, EventArgs.Empty); return existing; }
        line = Math.Clamp(line, 1, _doc.LineCount);
        var anchor = _doc.CreateAnchor(_doc.GetLineByNumber(line).Offset);
        anchor.MovementType = AnchorMovementType.BeforeInsertion;
        anchor.SurviveDeletion = false;
        var bp = new EditorBreakpoint(anchor) { Condition = condition };
        Items.Add(bp);
        Changed?.Invoke(this, EventArgs.Empty);
        return bp;
    }

    public void SetCondition(EditorBreakpoint bp, string? condition) { bp.Condition = string.IsNullOrWhiteSpace(condition) ? null : condition.Trim(); Changed?.Invoke(this, EventArgs.Empty); }
    public void SetLogMessage(EditorBreakpoint bp, string? message) { bp.LogMessage = string.IsNullOrWhiteSpace(message) ? null : message; Changed?.Invoke(this, EventArgs.Empty); }
    public void SetEnabled(EditorBreakpoint bp, bool enabled) { bp.Enabled = enabled; Changed?.Invoke(this, EventArgs.Empty); }
    public void Remove(EditorBreakpoint bp) { Items.Remove(bp); Changed?.Invoke(this, EventArgs.Empty); }
    public void Clear() { Items.Clear(); Changed?.Invoke(this, EventArgs.Empty); }

    /// <summary>Drops breakpoints whose line was deleted and merges duplicates.</summary>
    public void Cleanup()
    {
        var seen = new HashSet<int>();
        foreach (var bp in Items.ToList())
            if (bp.Line < 1 || !seen.Add(bp.Line)) Items.Remove(bp);
    }

    public List<BreakpointSpec> ToSpecs() { Cleanup(); return Items.Where(b => b.Enabled).Select(b => b.ToSpec()).ToList(); }
}
