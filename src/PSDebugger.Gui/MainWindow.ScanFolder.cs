using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PSDebugger.Core.Export;
using PSDebugger.Core.IO;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;

namespace PSDebugger.Gui;

public partial class MainWindow
{
    private ScanResult? _lastScan;
    private bool _scanRunning;
    /// <summary>Most findings listed in the Find tab (the tree is not virtualized); the HTML report has all of them.</summary>
    private const int MaxListedFindings = 5000;

    /// <summary>
    /// Analyze › Analyze a whole folder: every .ps1/.psm1 below a folder is checked (nothing is executed);
    /// the findings appear in the Find tab grouped by file, a double-click opens the file at the line.
    /// </summary>
    private async void OnScanFolder(object sender, RoutedEventArgs e)
    {
        var start = Settings.ProjectFolder ?? (Current?.Path is { } p ? Path.GetDirectoryName(p) : null);
        var dlg = new OpenFolderDialog { Title = Loc.T("scan.pick") };
        if (start != null && Directory.Exists(start)) dlg.InitialDirectory = start;
        if (dlg.ShowDialog(this) != true) return;
        await ScanFolderAsync(dlg.FolderName);
    }

    internal async Task ScanFolderAsync(string folder)
    {
        if (_scanRunning) { SetStatus(Loc.T("scan.busy")); return; }
        _scanRunning = true;
        try { await ScanFolderCoreAsync(folder); }
        finally { _scanRunning = false; }
    }

    private async Task ScanFolderCoreAsync(string folder)
    {
        FindTree.Items.Clear();
        FindSummary.Text = Loc.T("scan.running", folder);
        BottomTabs.SelectedItem = FindTab;
        var opts = new ScanOptions { Analysis = CurrentAnalysisOptions() };
        ScanResult scan;
        try
        {
            scan = await Task.Run(() => ScriptScanner.Scan(new[] { folder }, opts));
        }
        catch (Exception ex)
        {
            FindSummary.Text = Loc.T("tools.common.error", ex.Message);
            return;
        }
        _lastScan = scan;
        FindTree.Items.Clear();   // a Find in Files started meanwhile may have filled it

        var withFindings = scan.Files
            .Where(f => f.ReadError != null || f.Result.Diagnostics.Count > 0)
            .OrderByDescending(f => f.ReadError != null)
            .ThenByDescending(f => f.Count(Severity.Error))
            .ThenByDescending(f => f.Count(Severity.Warning))
            .ThenBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase);
        int listed = 0;
        foreach (var f in withFindings)
        {
            var header = f.ReadError != null
                ? $"{f.RelativePath}  – {f.ReadError}"
                : $"{f.RelativePath}  ({Loc.T("scan.fileCounts", f.Count(Severity.Error), f.Count(Severity.Warning), f.Count(Severity.Information) + f.Count(Severity.Hint))})";
            var fileNode = new TreeViewItem { Header = header, IsExpanded = f.Result.HasErrors, ToolTip = f.FullPath };
            fileNode.SetResourceReference(Control.ForegroundProperty, SeverityBrush(f.ReadError != null ? Severity.Error : f.Result.Diagnostics.Min(d => d.Severity)));
            foreach (var d in f.Result.Diagnostics)
            {
                if (listed++ >= MaxListedFindings) break;
                int length = d.EndLine == d.Line ? Math.Max(1, d.EndColumn - d.Column) : 1;
                var item = new TreeViewItem
                {
                    Header = $"{d.Line,5}: {d.RuleId}  {d.Title}",
                    Tag = new FindTarget(null, f.FullPath, d.Line, d.Column, length),
                    ToolTip = string.IsNullOrWhiteSpace(d.HowToFix) ? null : d.HowToFix,
                };
                item.SetResourceReference(Control.ForegroundProperty, SeverityBrush(d.Severity));
                fileNode.Items.Add(item);
            }
            FindTree.Items.Add(fileNode);
        }
        int findings = scan.AllDiagnostics.Count();
        FindSummary.Text = Loc.T("scan.summary", scan.Files.Count, scan.Count(Severity.Error), scan.Count(Severity.Warning),
                                 scan.Count(Severity.Information) + scan.Count(Severity.Hint), folder);
        if (findings > MaxListedFindings) FindSummary.Text += " " + Loc.T("scan.limitItems", MaxListedFindings);
        if (scan.SkippedByLimit > 0) FindSummary.Text += " " + Loc.T("scan.limitFiles", scan.SkippedByLimit, opts.MaxFiles);
        FindTabHeader.Text = Loc.T("scan.tab") + " (" + findings + ")";
        if (scan.Files.Count > 0) ShowBanner(Loc.T("scan.banner", scan.Files.Count, findings));
    }

    private static string SeverityBrush(Severity s) => s switch
    {
        Severity.Error => "Sev.Error",
        Severity.Warning => "Sev.Warning",
        Severity.Information => "Sev.Info",
        _ => "Sev.Hint",
    };

    /// <summary>Analyze › Save folder report (HTML): the last folder analysis as one self-contained page.</summary>
    private void OnScanReport(object sender, RoutedEventArgs e)
    {
        if (_lastScan == null)
        {
            MessageBox.Show(this, Loc.T("scan.noScan"), Loc.T("scan.reportTitle"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var dlg = new SaveFileDialog
        {
            Filter = Loc.T("scan.filterHtml"),
            FileName = Loc.T("scan.reportFile") + ".html",
            InitialDirectory = Directory.Exists(_lastScan.Root) ? _lastScan.Root : "",
            AddExtension = true,
            DefaultExt = ".html",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var version = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "";
            Exporter.Save(dlg.FileName, CiReports.ToHtml(_lastScan, version));
            try { Process.Start(new ProcessStartInfo(dlg.FileName) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* no program for .html: the file is saved anyway */ }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Loc.T("tools.common.error", ex.Message), Loc.T("scan.reportTitle"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
