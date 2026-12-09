using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Dialogs;

public sealed class RunDialogInput
{
    public AnalysisResult Analysis { get; init; } = new();
    public EngineInfo Engine { get; init; } = new();
    public bool Debug { get; init; }
    public bool Observation { get; init; }
    public UiRunMode Mode { get; init; }
    public string? WorkingDirectory { get; init; }
    public int? TimeLimitSeconds { get; init; }
    public bool AlwaysConfirmReal { get; init; } = true;
    public string ScriptName { get; init; } = "";
}

public sealed class RunDialogResult
{
    public UiRunMode Mode { get; init; }
    public string? WorkingDirectory { get; init; }
    public int? TimeLimitSeconds { get; init; }
}

/// <summary>
/// The explicit confirmation shown before anything is executed. It names the engine, the mode,
/// the working directory and every security finding, and states the scanner's limits.
/// Real execution of a script with security findings needs an extra tick.
/// </summary>
public sealed class RunDialog : Window
{
    private readonly RadioButton _practice, _real;
    private readonly CheckBox? _understand;
    private readonly TextBox _workDir, _timeLimit;
    private readonly Button _ok;
    private readonly bool _needsAck;

    private RunDialog(RunDialogInput input)
    {
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T(input.Observation ? "gui.rundlg.titleObserve" : input.Debug ? "gui.rundlg.titleDebug" : "gui.rundlg.titleRun", input.ScriptName);
        Width = 640;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 820;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var security = input.Analysis.Diagnostics.Where(d => d.Category == DiagnosticCategory.Security).OrderBy(d => d.Line).ToList();
        _needsAck = security.Count > 0 || input.AlwaysConfirmReal;

        var root = new StackPanel { Margin = new Thickness(18) };
        TextBlock Para(string text, string? brush = null, double bottom = 8, bool bold = false)
        {
            var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, bottom) };
            if (bold) tb.FontWeight = FontWeights.SemiBold;
            if (brush != null) tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
            root.Children.Add(tb);
            return tb;
        }

        var heading = Para(Title, bottom: 4);
        heading.SetResourceReference(StyleProperty, "Heading");
        Para(Loc.T("gui.rundlg.engine", input.Engine.DisplayName, input.Engine.Path), "Fg.Subtle", 12);
        Para(Loc.T("gui.rundlg.intro"), bottom: 10);

        _practice = new RadioButton { GroupName = "mode", Margin = new Thickness(0, 0, 0, 2), Content = new TextBlock { Text = Loc.T("gui.rundlg.practice"), FontWeight = FontWeights.SemiBold } };
        root.Children.Add(_practice);
        Para(Loc.T("gui.rundlg.practiceText"), "Fg.Subtle", 10).Margin = new Thickness(22, 0, 0, 10);
        _real = new RadioButton { GroupName = "mode", Margin = new Thickness(0, 0, 0, 2), Content = new TextBlock { Text = Loc.T("gui.rundlg.real"), FontWeight = FontWeights.SemiBold } };
        root.Children.Add(_real);
        Para(Loc.T("gui.rundlg.realText"), "Fg.Subtle", 10).Margin = new Thickness(22, 0, 0, 10);
        if (input.Mode == UiRunMode.Real) _real.IsChecked = true; else _practice.IsChecked = true;

        // security findings
        var box = new Border { Padding = new Thickness(10), Margin = new Thickness(0, 4, 0, 10), CornerRadius = new CornerRadius(4) };
        box.SetResourceReference(Border.BackgroundProperty, security.Count > 0 ? "Bg.Warning" : "Bg.Info");
        var inner = new StackPanel();
        box.Child = inner;
        void Inner(string text, bool bold = false) => inner.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Margin = new Thickness(0, 0, 0, 4) });
        if (security.Count > 0)
        {
            Inner(Loc.T("gui.rundlg.securityFound", security.Count), bold: true);
            foreach (var d in security.Take(12)) Inner("• " + Loc.T("gui.common.lineN", d.Line) + ": " + d.Title);
            if (security.Count > 12) Inner(Loc.T("gui.rundlg.more", security.Count - 12));
        }
        else Inner(Loc.T("gui.rundlg.noSecurity"), bold: true);
        Inner(Loc.T("gui.rundlg.scannerLimit"));
        root.Children.Add(box);

        // working directory
        Para(Loc.T("gui.rundlg.workingDir"), bottom: 4, bold: true);
        var wd = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var browse = new Button { Content = Loc.T("gui.common.browse"), Margin = new Thickness(6, 0, 0, 0), MinWidth = 90 };
        DockPanel.SetDock(browse, Dock.Right);
        wd.Children.Add(browse);
        _workDir = new TextBox { Text = input.WorkingDirectory ?? "" };
        _workDir.SetResourceReference(StyleProperty, "CodeBox");
        SingleLine(_workDir);
        wd.Children.Add(_workDir);
        browse.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { InitialDirectory = Directory.Exists(_workDir.Text) ? _workDir.Text : "" };
            if (dlg.ShowDialog(this) == true) _workDir.Text = dlg.FolderName;
        };
        root.Children.Add(wd);
        Para(Loc.T("gui.rundlg.workingDirHint"), "Fg.Subtle", 10);

        // time limit
        var tl = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        tl.Children.Add(new TextBlock { Text = Loc.T("gui.rundlg.timeLimit"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        _timeLimit = new TextBox { Text = input.TimeLimitSeconds?.ToString() ?? "0", Width = 70 };
        tl.Children.Add(_timeLimit);
        tl.Children.Add(new TextBlock { Text = Loc.T("gui.rundlg.timeLimitUnit"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
        root.Children.Add(tl);

        if (_needsAck)
        {
            _understand = new CheckBox { Margin = new Thickness(0, 0, 0, 10), Content = new TextBlock { Text = Loc.T(security.Count > 0 ? "gui.rundlg.ackSecurity" : "gui.rundlg.ack"), TextWrapping = TextWrapping.Wrap } };
            _understand.Checked += (_, _) => UpdateOk();
            _understand.Unchecked += (_, _) => UpdateOk();
            root.Children.Add(_understand);
        }
        _practice.Checked += (_, _) => UpdateOk();
        _real.Checked += (_, _) => UpdateOk();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        _ok = new Button { Content = Loc.T(input.Debug ? "gui.rundlg.startDebug" : "gui.rundlg.start"), IsDefault = true, MinWidth = 130 };
        _ok.SetResourceReference(StyleProperty, "AccentButton");
        _ok.Click += (_, _) => Accept();
        var cancel = new Button { Content = Loc.T("gui.common.cancel"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(_ok);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);

        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        UpdateOk();
        Loaded += (_, _) => cancel.Focus();   // the safe choice has the focus
    }

    public RunDialogResult? Result { get; private set; }

    private void UpdateOk()
    {
        // practice mode is also real execution (only the working directory differs), so the
        // acknowledgement applies to both modes
        _ok.IsEnabled = _understand == null || _understand.IsChecked == true;
    }

    private void Accept()
    {
        var dir = _workDir.Text.Trim();
        bool practice = _practice.IsChecked == true;
        if (!practice && dir.Length > 0 && !Directory.Exists(dir))
        {
            MessageBox.Show(this, Loc.T("gui.rundlg.dirMissing", dir), Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        int? limit = int.TryParse(_timeLimit.Text.Trim(), out var s) && s > 0 ? s : null;
        Result = new RunDialogResult
        {
            Mode = practice ? UiRunMode.Practice : UiRunMode.Real,
            // in practice mode the working directory is the practice folder unless one was chosen explicitly
            WorkingDirectory = dir.Length > 0 && Directory.Exists(dir) && !practice ? dir : null,
            TimeLimitSeconds = limit,
        };
        DialogResult = true;
    }

    public static RunDialogResult? Ask(Window owner, RunDialogInput input)
    {
        var dlg = new RunDialog(input) { Owner = owner };
        return dlg.ShowDialog() == true ? dlg.Result : null;
    }

    /// <summary>CodeBox is a multi-line style; these inputs are single-line so that Enter confirms.</summary>
    private static void SingleLine(TextBox box)
    {
        box.AcceptsReturn = false;
        box.AcceptsTab = false;
        box.TextWrapping = TextWrapping.NoWrap;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        box.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
    }
}
