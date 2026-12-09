using System.IO;
using System.Windows;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Dialogs;

namespace PSDebugger.Gui;

/// <summary>Out-GridView table, and further helpers added in the third round of features.</summary>
public partial class MainWindow
{
    /// <summary>The last table window (self-test).</summary>
    public GridWindow? LastGridWindow { get; private set; }

    private void ShowGrid(GridInfo info)
    {
        var w = new GridWindow(info) { Owner = this };
        LastGridWindow = w;
        w.Show();
        SetStatus(Loc.T("ext.grid.shown", info.Title, info.Rows.Count));
    }
}

public partial class MainWindow
{
    // ================================================================== local history

    /// <summary>Before the first save of an existing file: keep its content on disk as "original".</summary>
    private void RecordHistoryBeforeSave(string path)
    {
        if (!Settings.LocalHistory) return;
        try
        {
            if (File.Exists(path) && PSDebugger.Core.IO.LocalHistory.List(path).Count == 0)
                PSDebugger.Core.IO.LocalHistory.Record(path, PSDebugger.Core.IO.ScriptFile.Load(path).Text, PSDebugger.Core.IO.LocalHistory.LabelOriginal);
        }
        catch { /* the history must never stop a save */ }
    }

    private void RecordHistory(string path, string text, string label)
    {
        if (!Settings.LocalHistory) return;
        try { PSDebugger.Core.IO.LocalHistory.Record(path, text, label); }
        catch { /* read-only user folder: no history */ }
    }

    private void OnLocalHistory(object sender, RoutedEventArgs e) => OpenLocalHistory();

    public LocalHistoryWindow? OpenLocalHistory()
    {
        var doc = Current;
        if (doc?.Path == null) { SetStatus(Loc.T("ext.lh.noFile")); return null; }
        var w = new LocalHistoryWindow(doc.Path, () => doc.Text, text =>
        {
            RecordHistory(doc.Path!, doc.Text, PSDebugger.Core.IO.LocalHistory.LabelBeforeRestore);
            doc.ReplaceText(text); // one undo step; the file is written only when saving
            SetStatus(Loc.T("ext.lh.restored"));
        }, (old, name) => new PSDebugger.Gui.Tools.CompareWindow(old, name, doc.Text, doc.FileName).Show()) { Owner = this };
        w.Show();
        return w;
    }
}
