using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Gui.Views;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Editor;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui;

/// <summary>
/// Interactive PowerShell console (bottom tab). Runs only what the user sends with Enter, in its own worker
/// process (never the one debugging the script). Variables and functions stay until "Restart".
/// Practice mode (default) works in the practice folder and simulates system-changing commands; it is not a
/// security sandbox. Commands with security warnings ask first; a scanner cannot guarantee safety.
/// </summary>
public partial class MainWindow
{
    private DebugSession? _consoleSession;
    private PracticeEnvironment? _consolePractice;
    private ScriptEditor _consoleInput = null!;
    private RichTextBox _consoleOutput = null!;
    private Paragraph _consoleParagraph = null!;
    private CheckBox _consolePracticeBox = null!;
    private Button _consoleRunButton = null!, _consoleStopButton = null!;
    private TextBlock _consolePrompt = null!;
    private readonly List<string> _consoleHistory = new();
    private int _consoleHistoryIndex;
    private bool _consoleBusy;

    // self-test
    public string ConsoleText => new TextRange(_consoleOutput.Document.ContentStart, _consoleOutput.Document.ContentEnd).Text;
    public bool ConsoleBusy => _consoleBusy;

    private void InitConsole()
    {
        var grid = ConsoleHost;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 3, 6, 3) };
        _consolePracticeBox = new CheckBox { Content = Loc.T("ext.console.practice"), IsChecked = true, VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("ext.console.practiceTip") };
        _consolePracticeBox.Click += async (_, _) => { await ResetConsoleAsync(); };
        var restart = new Button { Content = Loc.T("ext.console.restart"), Margin = new Thickness(10, 0, 0, 0), ToolTip = Loc.T("ext.console.restartTip") };
        restart.Click += async (_, _) => await ResetConsoleAsync();
        var clear = new Button { Content = Loc.T("ext.console.clear"), Margin = new Thickness(4, 0, 0, 0) };
        clear.Click += (_, _) => _consoleParagraph.Inlines.Clear();
        _consoleStopButton = new Button { Content = Loc.T("ext.console.stop"), Margin = new Thickness(4, 0, 0, 0), IsEnabled = false };
        _consoleStopButton.Click += async (_, _) => { if (_consoleSession != null) await _consoleSession.StopAsync(); };
        var hint = new TextBlock { Text = Loc.T("ext.console.keys"), Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        hint.SetResourceReference(StyleProperty, "Subtle");
        bar.Children.Add(_consolePracticeBox);
        bar.Children.Add(restart);
        bar.Children.Add(clear);
        bar.Children.Add(_consoleStopButton);
        bar.Children.Add(hint);
        grid.Children.Add(bar);

        _consoleParagraph = new Paragraph { Margin = new Thickness(0) };
        _consoleOutput = new RichTextBox
        {
            IsReadOnly = true,
            IsDocumentEnabled = true,
            BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Document = new FlowDocument(_consoleParagraph) { PagePadding = new Thickness(6, 4, 6, 4) },
        };
        _consoleOutput.SetResourceReference(FontFamilyProperty, "CodeFont");
        _consoleOutput.SetResourceReference(BackgroundProperty, "Editor.Background");
        _consoleOutput.SetResourceReference(ForegroundProperty, "Editor.Foreground");
        _consoleOutput.FontSize = 12.5;
        Grid.SetRow(_consoleOutput, 1);
        grid.Children.Add(_consoleOutput);

        var inputRow = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        _consolePrompt = new TextBlock { Text = "PS>", Margin = new Thickness(6, 4, 6, 0), VerticalAlignment = VerticalAlignment.Top, FontWeight = FontWeights.SemiBold };
        _consolePrompt.SetResourceReference(FontFamilyProperty, "CodeFont");
        _consolePrompt.SetResourceReference(ForegroundProperty, "Accent");
        _consoleRunButton = new Button { Content = Loc.T("ext.console.run"), Margin = new Thickness(4, 2, 6, 2), VerticalAlignment = VerticalAlignment.Top };
        _consoleRunButton.SetResourceReference(StyleProperty, "AccentButton");
        _consoleRunButton.Click += (_, _) => _ = SubmitConsoleAsync();
        _consoleInput = new ScriptEditor { ShowLineNumbers = false, MinHeight = 26, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        _consoleInput.AutoSuggest = Settings.AutoSuggest;
        _consoleInput.PreviewKeyDown += OnConsoleKey;
        _consoleInput.DocsRequested += (command, anchor) => ShowMicrosoftDocs(command, anchor);
        DockPanel.SetDock(_consolePrompt, Dock.Left);
        DockPanel.SetDock(_consoleRunButton, Dock.Right);
        inputRow.Children.Add(_consolePrompt);
        inputRow.Children.Add(_consoleRunButton);
        inputRow.Children.Add(_consoleInput);
        Grid.SetRow(inputRow, 2);
        grid.Children.Add(inputRow);

        WriteConsole(Loc.T("ext.console.welcome") + "\n", "Fg.Subtle");
    }

    private void OnShowConsole(object sender, RoutedEventArgs e) => ShowConsole();

    public void ShowConsole()
    {
        BottomTabs.SelectedItem = ConsoleTab;
        Dispatcher.BeginInvoke(() => { _consoleInput.Focus(); _consoleInput.TextArea.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnConsoleKey(object sender, KeyEventArgs e)
    {
        if (_consoleInput.IsCompletionOpen) return;
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _ = SubmitConsoleAsync();
        }
        else if (e.Key == Key.Up && Keyboard.Modifiers == ModifierKeys.None && _consoleInput.TextArea.Caret.Line == 1 && _consoleHistory.Count > 0)
        {
            e.Handled = true;
            _consoleHistoryIndex = Math.Max(0, _consoleHistoryIndex - 1);
            SetConsoleInput(_consoleHistory[_consoleHistoryIndex]);
        }
        else if (e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.None && _consoleInput.TextArea.Caret.Line == _consoleInput.Document.LineCount && _consoleHistory.Count > 0)
        {
            e.Handled = true;
            _consoleHistoryIndex = Math.Min(_consoleHistory.Count, _consoleHistoryIndex + 1);
            SetConsoleInput(_consoleHistoryIndex < _consoleHistory.Count ? _consoleHistory[_consoleHistoryIndex] : "");
        }
        else if (e.Key == Key.Escape && _consoleBusy && _consoleSession != null)
        {
            e.Handled = true;
            _ = _consoleSession.StopAsync();
        }
    }

    private void SetConsoleInput(string text)
    {
        _consoleInput.Text = text;
        _consoleInput.CaretOffset = text.Length;
    }

    /// <summary>Sends the input line(s) to the console (Enter). Returns false when nothing ran.</summary>
    public async Task<bool> SubmitConsoleAsync(string? code = null, bool askOnWarnings = true)
    {
        code ??= _consoleInput.Text;
        if (string.IsNullOrWhiteSpace(code) || _consoleBusy) return false;
        var engine = SelectedEngine ?? EngineLocator.Find(Settings.PreferredEngine);
        if (engine == null) { ShowError(Loc.T("gui.run.noEngine")); return false; }

        // never run code with syntax errors; ask before commands with security warnings
        var analysis = Analyzer.Default.Analyze(code, null, Settings.ToAnalysisOptions());
        WriteConsole("PS> " + code.TrimEnd() + "\n", "Accent");
        if (analysis.ParseErrorCount > 0)
        {
            foreach (var d in analysis.Diagnostics.Where(d => d.Category == DiagnosticCategory.SyntaxError).Take(3))
                WriteConsole("✖ " + d.Title + "\n", "Stream.Error");
            return false;
        }
        var security = analysis.Diagnostics.Where(d => d.Category == DiagnosticCategory.Security).ToList();
        bool practice = _consolePracticeBox.IsChecked == true;
        if (security.Count > 0 && askOnWarnings)
        {
            var text = Loc.T("ext.console.securityAsk", string.Join("\n", security.Take(6).Select(d => "• " + d.Title))) + "\n\n"
                       + Loc.T(practice ? "ext.console.practiceNote" : "ext.console.realNote") + "\n\n" + Loc.T("gui.rundlg.scannerLimit");
            if (MessageBox.Show(this, text, Loc.T("ext.console.securityTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                WriteConsole(Loc.T("ext.console.notRun") + "\n", "Fg.Subtle");
                return false;
            }
        }

        if (_consoleHistory.Count == 0 || _consoleHistory[^1] != code) _consoleHistory.Add(code);
        _consoleHistoryIndex = _consoleHistory.Count;
        _consoleInput.Text = "";

        if (_consoleSession != null && _consoleSession.Engine.Path != engine.Path)
        {
            await _consoleSession.DisposeAsync();
            _consoleSession = null;
        }
        _consoleSession ??= CreateConsoleSession(engine);
        string? workDir;
        if (practice) { _consolePractice ??= PracticeEnvironment.Create(); workDir = _consolePractice.Root; }
        else workDir = Current?.Path != null ? Path.GetDirectoryName(Current.Path) : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        SetConsoleBusy(true);
        try
        {
            var done = await _consoleSession.RunAsync(new RunOptions
            {
                Mode = RunMode.Console,
                Code = code,
                Practice = practice,
                PracticeRoot = _consolePractice?.Root,
                WorkingDirectory = workDir,
                InformationStream = true,
            });
            if (done.Status is RunStatus.Stopped) WriteConsole(Loc.T("ext.console.stopped") + "\n", "Stream.Warning");
            else if (done.Status is RunStatus.Crashed or RunStatus.Blocked && !string.IsNullOrEmpty(done.Message)) WriteConsole("✖ " + done.Message + "\n", "Stream.Error");
            return true;
        }
        catch (Exception ex)
        {
            WriteConsole("✖ " + ex.Message + "\n", "Stream.Error");
            return false;
        }
        finally { SetConsoleBusy(false); }
    }

    private DebugSession CreateConsoleSession(EngineInfo engine)
    {
        var s = new DebugSession(engine);
        void Ui(Action a) => Dispatcher.BeginInvoke(a);
        s.OutputReceived += c => Ui(() =>
        {
            // Write-Host -ForegroundColor/-BackgroundColor: the script's own colours
            if (c.Foreground != null || c.Background != null) { AddConsoleRun(ConsoleColors.Run(c.Text, c.Foreground, c.Background)); return; }
            WriteConsole(c.Text, c.Stream switch
        {
            OutputStreams.HostError => "Stream.Error",
            OutputStreams.Warning => "Stream.Warning",
            OutputStreams.Verbose => "Stream.Verbose",
            OutputStreams.Debug => "Stream.Debug",
            OutputStreams.Information => "Stream.Information",
            OutputStreams.Input => "Stream.Input",
            _ => "Editor.Foreground",
        });
        });
        s.ErrorReceived += err => Ui(() => WriteConsole("✖ " + err.Message + "\n", "Stream.Error"));
        s.GridReceived += g => Ui(() => ShowGrid(g));
        s.InputRequested += r => Ui(() =>
        {
            if (r.IsGridSelect)
            {
                var rows = AskGridSelection(r);
                _ = rows == null ? s.CancelInputAsync() : s.ProvideInputAsync(PSDebugger.Core.Execution.GridSelection.Format(rows));
                return;
            }
            var answer = TextPromptDialog.Ask(this, Loc.T("ext.console.inputTitle"), string.IsNullOrEmpty(r.Prompt) ? Loc.T("ext.console.inputPrompt") : r.Prompt);
            _ = answer == null ? s.CancelInputAsync() : s.ProvideInputAsync(answer);
        });
        s.WorkerCrashed += msg => Ui(() => WriteConsole("✖ " + msg + "\n", "Stream.Error"));
        return s;
    }

    private void SetConsoleBusy(bool busy)
    {
        _consoleBusy = busy;
        _consoleRunButton.IsEnabled = !busy;
        _consoleStopButton.IsEnabled = busy;
        _consolePrompt.Text = busy ? "…" : "PS>";
    }

    private async Task ResetConsoleAsync()
    {
        if (_consoleBusy) return;
        if (_consoleSession != null) { try { await _consoleSession.ResetConsoleAsync(); } catch { /* worker gone: next command starts a new one */ } }
        _consolePractice?.Dispose();
        _consolePractice = null;
        WriteConsole(Loc.T(_consolePracticeBox.IsChecked == true ? "ext.console.resetPractice" : "ext.console.resetReal") + "\n", "Fg.Subtle");
    }

    private void WriteConsole(string text, string brushKey)
    {
        if (string.IsNullOrEmpty(text)) return;
        var run = new Run(text);
        run.SetResourceReference(TextElement.ForegroundProperty, brushKey);
        AddConsoleRun(run);
    }

    private void AddConsoleRun(Run run)
    {
        if (string.IsNullOrEmpty(run.Text)) return;
        _consoleParagraph.Inlines.Add(run);
        // keep the console light: drop the oldest output
        while (_consoleParagraph.Inlines.Count > 4000) _consoleParagraph.Inlines.Remove(_consoleParagraph.Inlines.FirstInline);
        _consoleOutput.ScrollToEnd();
    }

    private void ShutdownConsole()
    {
        try { _consoleSession?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2)); } catch { }
        _consoleSession = null;
        _consolePractice?.Dispose();
        _consolePractice = null;
    }
}
