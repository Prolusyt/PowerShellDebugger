using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Tools;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Live tester for wildcard (-like) and regex (-match) patterns. Uses <see cref="PatternTester"/>,
/// which evaluates exactly like PowerShell (WildcardPattern / .NET Regex) without running any script.
/// </summary>
public partial class PatternTesterWindow : ToolWindow
{
    /// <summary>One tested line as shown in the result list.</summary>
    public sealed record LineResult(string Mark, string Expression, string ResultText, bool IsMatch, List<string> Groups);

    private const string SampleInputs = "bericht.txt\nBericht.TXT\nnotizen.txt.bak\nfoto_2024-05-17.jpg\nlog_01.txt\nServer01\nserver-backup";

    private readonly Debouncer _debounce;
    private int _version;
    private bool _ready;

    public PatternTesterWindow(string? initialPattern = null)
    {
        InitializeComponent();
        var pattern = string.IsNullOrEmpty(initialPattern) ? "*.txt" : initialPattern;
        if (LooksLikeRegex(pattern)) RegexMode.IsChecked = true;
        PatternBox.Text = pattern;
        PatternBox.SelectAll();
        InputsBox.Text = SampleInputs;
        _debounce = new Debouncer(150, () => _ = UpdateAsync());

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(() => _ = UpdateAsync());
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => { Loc.LanguageChanged -= onLanguage; _debounce.Stop(); };
        _ready = true;
        _ = UpdateAsync();
    }

    private static bool LooksLikeRegex(string p) =>
        p.StartsWith('^') || p.EndsWith('$') || p.Contains(".*") || p.Contains(".+") || Regex.IsMatch(p, @"\\[dwsbDWSB.]|[()|{}+]");

    private bool IsRegex => RegexMode.IsChecked == true;
    private bool IsCaseSensitive => CaseSensitive.IsChecked == true;

    private void OnInputChanged(object sender, TextChangedEventArgs e) { if (_ready) _debounce.Trigger(); }

    private void OnOptionChanged(object sender, RoutedEventArgs e) { if (_ready) _ = UpdateAsync(); }

    private List<string> InputLines() =>
        InputsBox.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(l => l.Length > 0).ToList();

    private async Task UpdateAsync()
    {
        _debounce.Stop();
        var version = ++_version;
        var pattern = PatternBox.Text;
        var inputs = InputLines();
        bool regex = IsRegex, cs = IsCaseSensitive;
        var op = regex ? (cs ? "-cmatch" : "-match") : (cs ? "-clike" : "-like");
        OperatorText.Text = Loc.T("tools.pattern.operatorInfo", op);

        PatternTestResult result;
        try
        {
            // regexes can be slow (1 s timeout per line): never block the window
            result = await Task.Run(() => regex ? PatternTester.TestRegex(pattern, inputs, cs) : PatternTester.TestWildcard(pattern, inputs, cs));
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            ShowError(Loc.T("tools.common.error", ex.Message));
            ResultList.ItemsSource = null;
            return;
        }
        if (version != _version) return; // a newer input is already being tested

        if (!result.Valid) ShowError(Loc.T("tools.pattern.invalid", result.Error ?? ""));
        else ErrorBox.Visibility = Visibility.Collapsed;

        var quotedPattern = Quote(pattern);
        var lines = result.Lines.Select(l => new LineResult(
            l.IsMatch ? "✓" : "✗",
            $"{Quote(l.Input)} {result.Operator} {quotedPattern}",
            l.IsMatch ? "$true" : "$false",
            l.IsMatch,
            l.Groups.Select(g => $"{g.Name} = {Quote(g.Value)}").ToList())).ToList();
        ResultList.ItemsSource = lines;

        int matches = lines.Count(l => l.IsMatch);
        SummaryText.Text = !result.Valid ? ""
            : inputs.Count == 0 ? Loc.T("tools.pattern.noInputs")
            : Loc.T("tools.pattern.summary", matches, inputs.Count);

        ExplanationList.ItemsSource = result.Explanation.ToList();
        var warnings = result.Warnings.Distinct().ToList();
        if (regex && result.Valid && !cs && pattern.Length > 0)
            warnings.Add(Loc.T("tools.pattern.caseHint"));
        WarningList.ItemsSource = warnings;
        NoWarningsText.Visibility = warnings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorBox.Visibility = Visibility.Visible;
    }

    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    private void OnCopyPowerShell(object sender, RoutedEventArgs e)
    {
        var inputs = InputLines();
        var op = IsRegex ? (IsCaseSensitive ? "-cmatch" : "-match") : (IsCaseSensitive ? "-clike" : "-like");
        var sb = new StringBuilder();
        sb.AppendLine("$texte = " + (inputs.Count == 0 ? "@()" : string.Join(", ", inputs.Select(Quote))));
        sb.AppendLine($"$texte | Where-Object {{ $_ {op} {Quote(PatternBox.Text)} }}");
        if (IsRegex && inputs.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(Loc.T("tools.pattern.copyPsMatchesComment"));
            sb.AppendLine($"if ({Quote(inputs[0])} {op} {Quote(PatternBox.Text)}) {{ $Matches }}");
        }
        var ok = ToolUi.TryCopy(sb.ToString());
        SummaryText.Text = ok ? Loc.T("tools.common.copied") : Loc.T("tools.common.copyFailed");
    }
}
