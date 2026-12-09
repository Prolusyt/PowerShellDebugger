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
