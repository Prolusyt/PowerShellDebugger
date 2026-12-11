using System.IO;
using System.Windows.Threading;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Editor;

namespace PSDebugger.Gui.Views;

/// <summary>An open script: editor, file information and the latest analysis.</summary>
public sealed class DocumentTab : Observable
{
    private static int _untitled;
    private string? _path;
    private bool _isDirty;
    private string _savedText = "";

    public DocumentTab(ScriptEditor editor, string? path, string text, ScriptEncoding encoding)
    {
        Editor = editor;
        _path = path;
        Encoding = encoding;
        UntitledName = path == null ? Loc.T("gui.doc.untitled", ++_untitled) : "";
        Editor.Document.Text = text;
        Editor.Document.UndoStack.ClearAll();
        _savedText = text;
        Editor.Document.FileName = path;
        Editor.TextChanged += (_, _) => { IsDirty = Editor.Document.Text != _savedText; TextVersion++; };
        AnalysisTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
    }

    public ScriptEditor Editor { get; }
    /// <summary>The answer of the run confirmation, so it is asked only the first time (see RunConfirmationMemory).</summary>
    public PSDebugger.Core.Execution.RunConfirmationMemory<PSDebugger.Gui.Dialogs.RunDialogResult> RunConfirmation { get; } = new();
    private EditorHost? _view;
    /// <summary>The editor with error stripe and breadcrumb bar (what the tab shows).</summary>
    public EditorHost View => _view ??= new EditorHost(Editor);
    public ScriptEncoding Encoding { get; set; }
    public string UntitledName { get; }
    public DispatcherTimer AnalysisTimer { get; }
    public AnalysisResult? Analysis { get; set; }
    public int TextVersion { get; private set; }
    public int AnalyzedVersion { get; set; } = -1;
    /// <summary>Key of this tab's automatic backup (autosave).</summary>
    public string AutoSaveId { get; } = Guid.NewGuid().ToString("N");
    /// <summary>TextVersion when the script was last started (submission check: "tested after the last change").</summary>
    public int? LastRunVersion { get; set; }
    public bool LastRunHadErrors { get; set; }
    /// <summary>Remembered script parameter values (per document).</summary>
    public Dictionary<string, string> ParameterValues { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string? WorkingDirectory { get; set; }

    public string? Path
    {
        get => _path;
        set { if (Set(ref _path, value)) { Raise(nameof(Header)); Raise(nameof(ToolTip)); Editor.Document.FileName = value; } }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set { if (Set(ref _isDirty, value)) Raise(nameof(Header)); }
    }

    public string FileName => _path != null ? System.IO.Path.GetFileName(_path) : UntitledName;
    public string Header => FileName + (IsDirty ? " ●" : "");
    public string ToolTip => _path ?? Loc.T("gui.doc.notSaved");
    public string Text => Editor.Document.Text;

    public void MarkSaved(string? path = null)
    {
        if (path != null) Path = path;
        _savedText = Editor.Document.Text;
        IsDirty = false;
        Raise(nameof(FileName));
        Raise(nameof(Header));
    }

    /// <summary>Marks the text as not saved (a restored backup), so closing asks before it is lost.</summary>
    public void MarkModified()
    {
        _savedText = "\u0000(restored)";
        IsDirty = true;
    }

    /// <summary>Replaces the whole text as one undoable step (keeps undo history).</summary>
    public void ReplaceText(string newText)
    {
        var doc = Editor.Document;
        if (doc.Text == newText) return;
        int caret = Editor.CaretOffset;
        doc.BeginUpdate();
        try { doc.Replace(0, doc.TextLength, newText); }
        finally { doc.EndUpdate(); }
        Editor.CaretOffset = Math.Min(caret, doc.TextLength);
    }

    public bool FileChangedOnDisk()
    {
        try { return _path != null && File.Exists(_path) && File.ReadAllText(_path) != _savedText; }
        catch { return false; }
    }
}
