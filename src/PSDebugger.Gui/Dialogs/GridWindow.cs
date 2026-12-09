using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Shows the objects of Out-GridView as a sortable, filterable table (instead of the separate
/// Out-GridView window). Only displays text; the table cannot hand a selection back to the script.
/// </summary>
public sealed class GridWindow : Window
{
    private readonly DataTable _table = new();
    private readonly DataGrid _grid;
    private readonly TextBox _filter;
    private readonly TextBlock _count;

    public GridWindow(GridInfo info)
    {
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = info.Title + " – " + Loc.T("ext.grid.title");
        Width = 900;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        // numeric columns sort as numbers
        for (int c = 0; c < info.Columns.Count; c++)
        {
            bool numeric = info.Rows.Count > 0 && info.Rows.All(r => c >= r.Count || r[c].Length == 0 || double.TryParse(r[c], NumberStyles.Float, CultureInfo.CurrentCulture, out _));
            _table.Columns.Add(UniqueName(info.Columns[c]), numeric ? typeof(double) : typeof(string));
        }
        foreach (var r in info.Rows)
        {
            var row = _table.NewRow();
            for (int c = 0; c < info.Columns.Count; c++)
            {
                var text = c < r.Count ? r[c] : "";
                if (_table.Columns[c].DataType == typeof(double))
                    row[c] = double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var d) ? d : DBNull.Value;
                else row[c] = text;
            }
            _table.Rows.Add(row);
        }

        var root = new DockPanel { Margin = new Thickness(10) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var label = new TextBlock { Text = Loc.T("ext.grid.filter"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        DockPanel.SetDock(label, Dock.Left);
        top.Children.Add(label);
        _count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        _count.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(_count, Dock.Right);
        top.Children.Add(_count);
        _filter = new TextBox { ToolTip = Loc.T("ext.grid.filterTip") };
        _filter.TextChanged += (_, _) => ApplyFilter();
        top.Children.Add(_filter);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var note = new TextBlock { Text = Loc.T("ext.grid.note", info.Total, info.Rows.Count), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(note, Dock.Bottom);
        root.Children.Add(note);

        _grid = new DataGrid
        {
            ItemsSource = _table.DefaultView,
            IsReadOnly = true,
            AutoGenerateColumns = true,
            CanUserSortColumns = true,
            SelectionUnit = DataGridSelectionUnit.FullRow,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader,
        };
        _grid.AutoGeneratingColumn += (_, e) => e.Column.MaxWidth = 420;
        root.Children.Add(_grid);
        Content = root;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Loaded += (_, _) => _filter.Focus();
        UpdateCount();
    }

    public int RowCount => _table.DefaultView.Count;
    public int ColumnCount => _table.Columns.Count;

    private string UniqueName(string name)
    {
        var n = string.IsNullOrWhiteSpace(name) ? "Value" : name;
        for (int i = 2; _table.Columns.Contains(n); i++) n = name + i;
        return n;
    }

    /// <summary>Shows only rows where any cell contains the text (case-insensitive). Also used by the self-test.</summary>
    public void SetFilter(string text) => _filter.Text = text;

    private void ApplyFilter()
    {
        var text = _filter.Text.Trim();
        if (text.Length == 0) { _table.DefaultView.RowFilter = ""; UpdateCount(); return; }
        var escaped = text.Replace("'", "''").Replace("[", "[[]").Replace("*", "[*]").Replace("%", "[%]");
        var parts = _table.Columns.Cast<DataColumn>()
            .Select(c => $"CONVERT([{c.ColumnName.Replace("]", "\\]")}], 'System.String') LIKE '%{escaped}%'");
        try { _table.DefaultView.RowFilter = string.Join(" OR ", parts); }
        catch { _table.DefaultView.RowFilter = ""; }
        UpdateCount();
    }

    private void UpdateCount() => _count.Text = Loc.T("ext.grid.count", _table.DefaultView.Count, _table.Rows.Count);
}
