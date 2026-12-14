using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Explains a red error message copied from another console, an e-mail or a forum post
/// (<see cref="ErrorTextParser"/>): Windows PowerShell 5.1 in German or English, PowerShell 7 ConciseView or a
/// single message line. When a script is open, the static analysis of the reported line is shown as well.
/// Nothing is executed.
/// </summary>
public partial class ErrorTextWindow : ToolWindow
{
    private readonly Debouncer _debounce;
    private readonly Func<(string? Text, string? Path)> _currentScript;
    private readonly Func<AnalysisOptions?> _analysisOptions;
    private bool _ready, _closed;
    private int _version;

    private const string ExampleDe51 = """
        Sie können keine Methode für einen Ausdruck mit dem Wert NULL aufrufen.
        In C:\Skripte\bericht.ps1:7 Zeichen:5
        +     $zeile.Trim()
        +     ~~~~~~~~~~~~~
            + CategoryInfo          : InvalidOperation: (:) [], RuntimeException
            + FullyQualifiedErrorId : InvokeMethodOnNull
        """;

    private const string ExampleEn51 = """
        Get-Service : Cannot find any service with service name 'Spooller'.
        At C:\Scripts\services.ps1:3 char:1
        + Get-Service -Name Spooller
        + ~~~~~~~~~~~~~~~~~~~~~~~~~~
            + CategoryInfo          : ObjectNotFound: (Spooller:String) [Get-Service], ServiceCommandException
            + FullyQualifiedErrorId : NoServiceFoundForGivenName,Microsoft.PowerShell.Commands.GetServiceCommand
        """;

    private const string ExamplePs7 = """
        Get-ChildItem: C:\Scripts\files.ps1:2
        Line |
           2 |  Get-ChildItem -Path C:\Dataa
             |  ~~~~~~~~~~~~~~~~~~~~~~~~~~~~
             | Cannot find path 'C:\Dataa' because it does not exist.
        """;

    /// <param name="currentScript">Returns the text and path of the script open in the main window (may be empty).</param>
    /// <param name="analysisOptions">The analysis settings of the main window (target version, School Mode, disabled rules).</param>
    public ErrorTextWindow(Func<(string? Text, string? Path)> currentScript, Func<AnalysisOptions?> analysisOptions, string? initialText = null)
    {
        InitializeComponent();
        _currentScript = currentScript;
        _analysisOptions = analysisOptions;
        _debounce = new Debouncer(300, Update);
        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(Update);
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => { _closed = true; Loc.LanguageChanged -= onLanguage; _debounce.Stop(); };
        if (!string.IsNullOrWhiteSpace(initialText)) InputBox.Text = initialText;
        _ready = true;
        Update();
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) { if (_ready) _debounce.Trigger(); }

    private void OnPaste(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText()) InputBox.Text = Clipboard.GetText();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = Loc.T("tools.common.copyFailed");
        }
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        InputBox.Clear();
        InputBox.Focus();
    }

    private void OnExample(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        InputBox.Text = tag switch { "de51" => ExampleDe51, "en51" => ExampleEn51, _ => ExamplePs7 };
        _debounce.Flush(force: true);
    }

    /// <summary>Parses and explains the pasted text off the UI thread (the static analysis of the open script can take
    /// a moment); a result that is overtaken by newer input is dropped.</summary>
    private async void Update()
    {
        _debounce.Stop();
        var version = ++_version;
        var text = InputBox.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            ResultPanel.Children.Clear();
            EmptyHint.Visibility = Visibility.Visible;
            StatusText.Text = "";
            return;
        }

        var (scriptText, scriptPath) = _currentScript();
        var options = _analysisOptions();
        List<RuntimeErrorExplanation> all;
        try
        {
            all = await Task.Run(() => ErrorTextParser.ExplainAll(text, RuntimeErrorExplainer.Default, scriptText, scriptPath, max: 10, options));
        }
        catch (Exception ex)
        {
            if (_closed || version != _version) return;
            ResultPanel.Children.Clear();
            StatusText.Text = Loc.T("tools.common.error", ex.Message);
            return;
        }
        if (_closed || version != _version) return;

        ResultPanel.Children.Clear();
        EmptyHint.Visibility = Visibility.Collapsed;
        bool Checked(RuntimeErrorExplanation x) =>
            scriptText != null && x.Error.Line > 0 && ErrorTextParser.IsSameScript(x.Error.ScriptName, scriptPath);
        for (int i = 0; i < all.Count; i++) ResultPanel.Children.Add(Card(all[i], all.Count > 1 ? i + 1 : 0, Checked(all[i])));
        StatusText.Text = Loc.T(all.Any(Checked) ? "errtext.statusScript" : "errtext.status", all.Count);
    }

    /// <param name="checkedInScript">The reported line was checked in the open script (same file name).</param>
    private FrameworkElement Card(RuntimeErrorExplanation ex, int number, bool checkedInScript)
    {
        var e = ex.Error;
        var panel = new StackPanel();
        var title = new TextBlock
        {
            Text = (number > 0 ? number + ". " : "") + ex.Title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6),
        };
        panel.Children.Add(title);

        var facts = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Fact(string key, string? value, bool code = false)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            int row = facts.RowDefinitions.Count;
            facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = key, Margin = new Thickness(0, 2, 12, 2) };
            k.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
            var v = new TextBox
            {
                Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                Padding = new Thickness(0), Margin = new Thickness(0, 2, 0, 2), TextWrapping = TextWrapping.Wrap,
            };
            v.SetResourceReference(TextBox.ForegroundProperty, "Fg.Default");
            if (code) v.SetResourceReference(TextBox.FontFamilyProperty, "CodeFont");
            Grid.SetRow(k, row); Grid.SetRow(v, row); Grid.SetColumn(v, 1);
            facts.Children.Add(k); facts.Children.Add(v);
        }
        Fact(Loc.T("errtext.message"), e.Message);
        Fact(Loc.T("errtext.command"), e.CommandName);
        if (e.Line > 0) Fact(Loc.T("errtext.location"), (string.IsNullOrEmpty(e.ScriptName) ? "" : e.ScriptName + " – ") + Loc.T("errtext.lineCol", e.Line, Math.Max(1, e.Column)));
        Fact(Loc.T("errtext.code"), e.LineText, code: true);
        Fact(Loc.T("errtext.target"), e.TargetName, code: true);
        Fact("FullyQualifiedErrorId", e.FullyQualifiedErrorId, code: true);
        panel.Children.Add(facts);

        void Section(string heading, string? body, bool code = false)
        {
            if (string.IsNullOrWhiteSpace(body)) return;
            var h = new TextBlock { Text = heading, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) };
            panel.Children.Add(h);
            if (code)
            {
                var box = new TextBox { Text = body, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
                box.SetResourceReference(TextBox.FontFamilyProperty, "CodeFont");
                panel.Children.Add(box);
            }
            else panel.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap });
        }
        Section(Loc.T("errtext.why"), ex.Why);
        Section(Loc.T("errtext.fix"), ex.HowToFix);
        Section(Loc.T("errtext.example"), ex.Example, code: true);

        if (ex.NeverAutoFix) panel.Children.Add(Banner(Loc.T("errtext.noAutoFix"), "Bg.Warning"));
        foreach (var d in ex.RelatedDiagnostics)
            panel.Children.Add(Banner(Loc.T("errtext.related", d.RuleId, d.Line, d.Title), "Bg.Error"));
        if (!checkedInScript && e.Line > 0 && !string.IsNullOrWhiteSpace(e.ScriptName))
        {
            var hint = new TextBlock { Text = Loc.T("errtext.openScriptHint", System.IO.Path.GetFileName(e.ScriptName.Replace('\\', '/'))), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
            hint.SetResourceReference(StyleProperty, "Subtle");
            panel.Children.Add(hint);
        }
        if (ex.Entry == null) panel.Children.Add(Banner(Loc.T("errtext.unknown"), "Bg.Warning"));

        var card = new Border { Child = panel };
        card.SetResourceReference(StyleProperty, "Card");
        return card;
    }

    private static Border Banner(string text, string brushKey)
    {
        var b = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 6, 0, 0), Child = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
        b.SetResourceReference(Border.BackgroundProperty, brushKey);
        return b;
    }
}
