using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Win32;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Explain;
using PSDebugger.Core.Export;
using PSDebugger.Core.Formatting;
using PSDebugger.Core.IO;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Model;
using PSDebugger.Core.Pipeline;
using PSDebugger.Core.Tools;
using PSDebugger.Gui.Services;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

public partial class MainWindow
{
    private readonly ObservableCollection<DiagnosticItem> _diagItems = new();
    private readonly ObservableCollection<DiagnosticItem> _fixItems = new();
    private readonly SemaphoreSlim _analysisLock = new(1, 1);
    private ScriptExplanation? _lastExplanation;
    private List<PipelineInfo> _lastPipelines = new();

    private void InitAnalysisUi()
    {
        DiagnosticList.ItemsSource = _diagItems;
        // grouped: "must be fixed" / "should be checked" / "tips"
        CollectionViewSource.GetDefaultView(_diagItems).GroupDescriptions.Add(new PropertyGroupDescription(nameof(DiagnosticItem.GroupTitle)));
        FixList.ItemsSource = _fixItems;
        FillCombos();
    }

    private void FillCombos()
    {
        int level = LevelCombo.SelectedIndex;
        LevelCombo.ItemsSource = new[] { Loc.T("gui.level.beginner"), Loc.T("gui.level.intermediate"), Loc.T("gui.level.technical") };
        LevelCombo.SelectedIndex = level >= 0 ? level : Settings.ExplainLevel switch { "Intermediate" => 1, "Technical" => 2, _ => 0 };
        FillDebugCombos();
    }

    private ExplainLevel SelectedLevel => LevelCombo.SelectedIndex switch { 1 => ExplainLevel.Intermediate, 2 => ExplainLevel.Technical, _ => ExplainLevel.Beginner };

    // ================================================================== analysis

    private AnalysisOptions CurrentAnalysisOptions() => Settings.ToAnalysisOptions();

    /// <summary>Static analysis in the background (never runs the script).</summary>
    private async Task<AnalysisResult?> AnalyzeAsync(DocumentTab doc, bool quiet)
    {
        var text = doc.Text;
        int version = doc.TextVersion;
        var path = doc.Path;
        var options = CurrentAnalysisOptions();
        AnalysisResult result;
        await _analysisLock.WaitAsync();
        try
        {
            result = await Task.Run(() => Analyzer.Default.Analyze(text, path, options));
        }
        catch (Exception ex)
        {
            if (!quiet) ShowError(Loc.T("gui.error.analysis", ex.Message));
            return null;
        }
        finally { _analysisLock.Release(); }
        if (!_docs.Contains(doc)) return result;
        // a newer edit already scheduled another analysis: drop this stale result
        if (version != doc.TextVersion && quiet) return result;
        doc.Analysis = result;
        doc.AnalyzedVersion = version;
        doc.Editor.SetDiagnostics(result.Diagnostics);
        if (ReferenceEquals(doc, Current)) ShowAnalysis(doc, result);
        if (!quiet)
        {
            SetStatus(Exporter.Summary(result));
            RightTabs.SelectedItem = AnalysisTab;
        }
        return result;
    }

    private async Task<AnalysisResult?> EnsureFreshAnalysisAsync(DocumentTab doc)
    {
        if (doc.Analysis != null && doc.AnalyzedVersion == doc.TextVersion) return doc.Analysis;
        return await AnalyzeAsync(doc, quiet: false);
    }

    private async void OnAnalyze(object sender, RoutedEventArgs e)
    {
        if (Current is not { } doc) return;
        await AnalyzeAsync(doc, quiet: false);
        await RecordMistakesAsync(doc);
    }

    private void ShowAnalysis(DocumentTab doc, AnalysisResult result)
    {
        var selectedRule = (DiagnosticList.SelectedItem as DiagnosticItem)?.Diagnostic;
        _diagItems.Clear();
        var visible = result.Diagnostics.Where(d => d.Severity switch
        {
            Severity.Error => FilterErrors.IsChecked == true,
            Severity.Warning => FilterWarnings.IsChecked == true,
            Severity.Information => FilterInfo.IsChecked == true,
            _ => FilterHints.IsChecked == true,
        });
        foreach (var item in visible.Select(d => new DiagnosticItem(d)).OrderBy(i => i.GroupOrder).ThenBy(i => i.Diagnostic.Line).ThenBy(i => i.Diagnostic.Column))
            _diagItems.Add(item);

        int errors = result.Diagnostics.Count(d => d.Severity == Severity.Error);
        int warnings = result.Diagnostics.Count(d => d.Severity == Severity.Warning);
        int infos = result.Diagnostics.Count(d => d.Severity == Severity.Information);
        int hints = result.Diagnostics.Count(d => d.Severity == Severity.Hint);
        CountErrors.Text = errors.ToString();
        CountWarnings.Text = warnings.ToString();
        CountInfo.Text = infos.ToString();
        CountHints.Text = hints.ToString();
        AnalysisTabHeader.Text = Loc.T("gui.tab.analysis") + (errors + warnings > 0 ? $" ({errors + warnings})" : "");
        StatusAnalysis.Text = Loc.T("gui.status.analysis", errors, warnings, infos + hints);
        ShowAnalysisSummary(result, errors, warnings, infos + hints);
        NoFindings.Text = result.Diagnostics.Count == 0 ? Loc.T("gui.analysis.clean") : Loc.T("gui.analysis.filtered");
        NoFindings.Visibility = _diagItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // corrections panel: every finding with a minimal fix
        var previouslyChecked = _fixItems.Where(f => f.SelectedForFix).Select(f => (f.RuleId, f.Diagnostic.Line)).ToHashSet();
        _fixItems.Clear();
        foreach (var d in result.Diagnostics.Where(d => d.HasFix))
            _fixItems.Add(new DiagnosticItem(d) { SelectedForFix = previouslyChecked.Contains((d.RuleId, d.Line)) });
        NoFixes.Visibility = _fixItems.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var reselect = selectedRule == null ? null : _diagItems.FirstOrDefault(i => i.RuleId == selectedRule.RuleId && i.Diagnostic.Line == selectedRule.Line);
        if (reselect != null) DiagnosticList.SelectedItem = reselect;
        else if (DetailPanel.Children.Count == 0 || selectedRule != null) ShowDetailPlaceholder(result);
        foreach (var n in result.Notes) SetStatus(n);
    }

    /// <summary>One sentence at the top: what was found, how much can be fixed automatically, and a button for it.</summary>
    private void ShowAnalysisSummary(AnalysisResult result, int errors, int warnings, int tips)
    {
        int fixable = result.Diagnostics.Count(d => d.HasSafeFix && d.Severity is Severity.Error or Severity.Warning);
        string brush;
        if (errors + warnings == 0)
        {
            AnalysisSummary.Text = "✔ " + Loc.T("gui.diag.sumClean");
            AnalysisSummaryDetail.Text = tips > 0 ? Loc.T("gui.diag.sumTips", tips) : Loc.T("gui.analysis.scannerLimitShort");
            brush = "Sev.Success";
        }
        else
        {
            AnalysisSummary.Text = Loc.T("gui.diag.sumFound", errors, warnings);
            var detail = fixable == errors + warnings ? Loc.T("gui.diag.sumAllFixable")
                : fixable > 0 ? Loc.T("gui.diag.sumSomeFixable", fixable, errors + warnings - fixable)
                : Loc.T("gui.diag.sumNoneFixable");
            if (result.ParseErrorCount > 0) detail = Loc.T("gui.analysis.cannotRun") + " " + detail;
            AnalysisSummaryDetail.Text = detail + " " + Loc.T("gui.diag.sumHowTo");
            brush = errors > 0 ? "Sev.Error" : "Sev.Warning";
        }
        AnalysisSummaryBox.BorderBrush = ThemeManager.Brush(brush);
        FixAllButton.Content = Loc.T("gui.diag.fixAll", fixable);
        FixAllButton.Visibility = fixable > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFixAllFindings(object sender, RoutedEventArgs e)
    {
        if (Current?.Analysis is not { } a) return;
        // suggestions (depend on the task / several options) are applied one by one, never by "fix all"
        var list = a.Diagnostics.Where(d => d.HasSafeFix && d.Severity is Severity.Error or Severity.Warning).ToList();
        if (list.Count == 0) return;
        _ = ApplyFixesAsync(list);
    }

    private void ShowDetailPlaceholder(AnalysisResult result)
    {
        DetailPanel.Children.Clear();
        DetailPanel.Children.Add(new TextBlock { Text = Loc.T("gui.analysis.selectHint"), Style = (Style)FindResource("Subtle") });
        DetailPanel.Children.Add(new TextBlock { Text = Loc.T("gui.analysis.scannerLimit"), Style = (Style)FindResource("Subtle"), Margin = new Thickness(0, 10, 0, 0) });
        if (result.ParseErrorCount > 0)
            DetailPanel.Children.Add(new TextBlock { Text = Loc.T("gui.analysis.cannotRun"), Foreground = ThemeManager.Brush("Sev.Error"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
    }

    private void ClearAnalysisViews()
    {
        _diagItems.Clear();
        _fixItems.Clear();
        DetailPanel.Children.Clear();
        FixPreview.Children.Clear();
        StatusAnalysis.Text = "";
        CountErrors.Text = CountWarnings.Text = CountInfo.Text = CountHints.Text = "0";
        AnalysisSummary.Text = AnalysisSummaryDetail.Text = "";
        FixAllButton.Visibility = Visibility.Collapsed;
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e) { if (Current?.Analysis is { } a) ShowAnalysis(Current, a); }

    private void OnSchoolMode(object sender, RoutedEventArgs e) => SetSchoolMode(SchoolModeItem.IsChecked);
    private void OnSchoolModeToggle(object sender, RoutedEventArgs e) => SetSchoolMode(SchoolModeToggle.IsChecked == true);

    private void SetSchoolMode(bool on)
    {
        Settings.SchoolMode = on;
        SyncMenuChecks();
        SaveSettingsQuietly();
        SetStatus(Loc.T(on ? "gui.status.schoolOn" : "gui.status.schoolOff"));
        if (Current != null) _ = AnalyzeAsync(Current, quiet: true);
    }

    private void OnAnalyzeLive(object sender, RoutedEventArgs e) { Settings.AnalyzeWhileTyping = AnalyzeLiveItem.IsChecked; SaveSettingsQuietly(); }
    private void OnTarget51(object sender, RoutedEventArgs e) => SetTarget(TargetVersions.PS51);
    private void OnTarget7(object sender, RoutedEventArgs e) => SetTarget(TargetVersions.PS7);
    private void OnTargetBoth(object sender, RoutedEventArgs e) => SetTarget(TargetVersions.Both);

    private void SetTarget(TargetVersions t)
    {
        Settings.TargetVersions = t;
        SyncMenuChecks();
        SaveSettingsQuietly();
        if (Current != null) _ = AnalyzeAsync(Current, quiet: false);
    }

    // ------------------------------------------------------------------ diagnostic detail (7 parts)

    private void OnDiagnosticSelected(object sender, SelectionChangedEventArgs e)
    {
        if (DiagnosticList.SelectedItem is not DiagnosticItem item) return;
        ShowDiagnosticDetail(item.Diagnostic, DetailPanel, withActions: true);
        GoToDiagnostic(item.Diagnostic, focusEditor: false);
    }

    private void OnDiagnosticDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (DiagnosticList.SelectedItem is DiagnosticItem item) GoToDiagnostic(item.Diagnostic, focusEditor: true);
    }

    private void GoToDiagnostic(Diagnostic d, bool focusEditor)
    {
        var doc = Current;
        if (doc == null) return;
        var range = doc.Editor.CurrentRange(d);
        if (range is { } r)
        {
            var loc = doc.Editor.Document.GetLocation(r.start);
            doc.Editor.GoTo(loc.Line, loc.Column, r.end - r.start);
        }
        else doc.Editor.GoTo(d.Line, d.Column);
        if (!focusEditor) DiagnosticList.Focus();
    }

    private void ShowDiagnosticDetail(Diagnostic d, Panel target, bool withActions)
    {
        target.Children.Clear();
        var sevKey = d.Severity switch { Severity.Error => "Sev.Error", Severity.Warning => "Sev.Warning", Severity.Information => "Sev.Info", _ => "Sev.Hint" };
        var bgKey = d.Severity switch { Severity.Error => "Bg.Error", Severity.Warning => "Bg.Warning", Severity.Information => "Bg.Info", _ => "Bg.PanelAlt" };

        var head = new Border { Background = ThemeManager.Brush(bgKey), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 8) };
        var hs = new StackPanel();
        hs.Children.Add(new TextBlock { Text = d.Title, FontWeight = FontWeights.SemiBold, FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Brush("Fg.Default") });
        hs.Children.Add(new TextBlock
        {
            Text = $"{Labels.Severity(d.Severity)} · {Labels.Kind(d.Kind)} · {Labels.Category(d.Category)} · {d.RuleId}",
            Foreground = ThemeManager.Brush(sevKey), FontSize = 11.5, Margin = new Thickness(0, 3, 0, 0),
        });
        if (d.Severity is Severity.Information or Severity.Hint || d.Category == DiagnosticCategory.PotentialProblem)
            hs.Children.Add(new TextBlock { Text = Loc.T("gui.detail.possibleNotCertain"), FontStyle = FontStyles.Italic, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Brush("Fg.Subtle"), Margin = new Thickness(0, 3, 0, 0) });
        head.Child = hs;
        target.Children.Add(head);

        void Section(string titleKey, string? text, bool code = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            target.Children.Add(new TextBlock { Text = Loc.T(titleKey), Style = (Style)FindResource("SubHeading") });
            if (code)
                target.Children.Add(new Border
                {
                    Background = ThemeManager.Brush("Editor.Background"), BorderBrush = ThemeManager.Brush("Border.Default"), BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 6, 8, 6),
                    Child = new TextBox { Text = text, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontFamily = (FontFamily)FindResource("CodeFont"), TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto },
                });
            else
                target.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) });
        }
        // 1) the solution first – nobody should have to search for it
        var solution = new Border
        {
            Background = ThemeManager.Brush("Bg.PanelAlt"), BorderBrush = ThemeManager.Brush("Sev.Success"), BorderThickness = new Thickness(2, 0, 0, 0),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 10),
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "✔ " + Loc.T("gui.detail.solution"), FontWeight = FontWeights.SemiBold, FontSize = 13.5, Foreground = ThemeManager.Brush("Sev.Success"), Margin = new Thickness(0, 0, 0, 4) });
        if (!string.IsNullOrWhiteSpace(d.HowToFix))
            sp.Children.Add(new TextBlock { Text = d.HowToFix, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        bool hasCorrected = !string.IsNullOrEmpty(d.CorrectedCode);
        if (hasCorrected) sp.Children.Add(BuildDiffView(d.OriginalCode, d.CorrectedCode));
        if (d.FixIsSuggestion)
            sp.Children.Add(new TextBlock { Text = Loc.T("gui.detail.suggestionOnly"), FontStyle = FontStyles.Italic, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Brush("Sev.Warning"), Margin = new Thickness(0, 4, 0, 0) });
        else if (!d.HasFix)
            sp.Children.Add(new TextBlock { Text = Loc.T("gui.detail.noAutoFix"), FontStyle = FontStyles.Italic, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Brush("Fg.Subtle") });

        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button Act(string key, Action a, bool accent = false, Panel? into = null)
        {
            var b = new Button { Margin = new Thickness(0, 0, 6, 6) };
            b.SetBinding(ContentProperty, new System.Windows.Data.Binding($"[{key}]") { Source = Localization.LocSource.Instance });
            if (accent) b.Style = (Style)FindResource("AccentButton");
            b.Click += (_, _) => a();
            (into ?? actions).Children.Add(b);
            return b;
        }
        if (withActions)
        {
            if (d.HasFix) Act("gui.fix.applyOne", () => _ = ApplyFixesAsync(new[] { d }), accent: true);
            Act("gui.detail.goTo", () => GoToDiagnostic(d, focusEditor: true), accent: !d.HasFix);
            if (hasCorrected) Act("gui.fix.copyLine", () => CopyToClipboard(d.CorrectedCode));
            sp.Children.Add(actions);
        }
        solution.Child = sp;
        target.Children.Add(solution);

        // safety: the line changes the system (registry, processes, services, files)
        if (!string.IsNullOrWhiteSpace(d.SafetyNote))
            target.Children.Add(new Border
            {
                Background = ThemeManager.Brush("Bg.Warning"), BorderBrush = ThemeManager.Brush("Sev.Warning"), BorderThickness = new Thickness(2, 0, 0, 0),
                CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 0, 0, 10),
                Child = new TextBlock { Text = "⚠ " + Loc.T("gui.detail.safety") + ": " + d.SafetyNote, TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Brush("Fg.Default") },
            });

        // 2) the explanation below
        target.Children.Add(new TextBlock { Text = Loc.T("gui.detail.explanation"), FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(0, 2, 0, 2), Foreground = ThemeManager.Brush("Fg.Subtle") });
        Section("gui.detail.where", Loc.T("gui.detail.whereText", d.Line, d.Column, d.Fragment));
        if (!hasCorrected) Section("gui.detail.original", d.OriginalCode, code: true);
        Section("gui.detail.intent", d.Intent);
        Section("gui.detail.why", d.Why);
        Section("gui.detail.fixWorks", d.FixExplanation);

        if (!withActions) return;
        var more = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (d.HasFix)
            Act("gui.detail.showFix", () =>
            {
                RightTabs.SelectedItem = FixTab;
                FixList.SelectedItem = _fixItems.FirstOrDefault(f => ReferenceEquals(f.Diagnostic, d));
            }, into: more);
        if (!string.IsNullOrEmpty(d.KbTopic)) Act("gui.detail.learnMore", () => ShowReference(d.KbTopic), into: more);
        Act("gui.detail.copyAll", () => CopyToClipboard(Exporter.DiagnosticText(d)), into: more);
        target.Children.Add(more);
    }

    private void CopyToClipboard(string text)
    {
        try { Clipboard.SetText(text); SetStatus(Loc.T("gui.status.copied")); }
        catch (Exception ex) { SetStatus(ex.Message); }
    }

    // ================================================================== corrections

    private void OnFixSelected(object sender, SelectionChangedEventArgs e)
    {
        FixPreview.Children.Clear();
        if (FixList.SelectedItem is not DiagnosticItem item || Current == null) return;
        var d = item.Diagnostic;
        FixPreview.Children.Add(new TextBlock { Text = d.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        FixPreview.Children.Add(BuildDiffView(d.OriginalCode, d.CorrectedCode));
        if (!string.IsNullOrWhiteSpace(d.HowToFix)) FixPreview.Children.Add(new TextBlock { Text = d.HowToFix, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        if (!string.IsNullOrWhiteSpace(d.FixExplanation)) FixPreview.Children.Add(new TextBlock { Text = d.FixExplanation, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = ThemeManager.Brush("Fg.Subtle") });
        GoToDiagnostic(d, focusEditor: false);
        FixList.Focus();
    }

    /// <summary>Line diff (original → corrected) with − / + markers.</summary>
    private FrameworkElement BuildDiffView(string original, string corrected)
    {
        var diff = TextDiff.Compare(original, corrected);
        var panel = new StackPanel();
        foreach (var line in diff.Lines)
        {
            var (bg, fg, prefix) = line.Kind switch
            {
                DiffKind.Removed => ("Diff.Removed", "Diff.RemovedText", "− "),
                DiffKind.Added => ("Diff.Added", "Diff.AddedText", "+ "),
                _ => ("Editor.Background", "Fg.Default", "  "),
            };
            panel.Children.Add(new Border
            {
                Background = ThemeManager.Brush(bg),
                Child = new TextBlock { Text = prefix + line.Text, FontFamily = (FontFamily)FindResource("CodeFont"), Foreground = ThemeManager.Brush(fg), Padding = new Thickness(4, 1, 4, 1) },
            });
        }
        return new Border { BorderBrush = ThemeManager.Brush("Border.Default"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Child = panel };
    }

    private void OnApplyFix(object sender, RoutedEventArgs e)
    {
        if (FixList.SelectedItem is DiagnosticItem item) _ = ApplyFixesAsync(new[] { item.Diagnostic });
        else SetStatus(Loc.T("gui.fix.selectFirst"));
    }

    private void OnApplySelectedFixes(object sender, RoutedEventArgs e)
    {
        var chosen = _fixItems.Where(f => f.SelectedForFix).Select(f => f.Diagnostic).ToList();
        if (chosen.Count == 0) { SetStatus(Loc.T("gui.fix.noneChecked")); return; }
        _ = ApplyFixesAsync(chosen);
    }

    /// <summary>
    /// Applies the minimal edits of the given diagnostics to the editor as ONE undo step.
    /// Nothing happens silently: the user clicked "apply", the status bar says how to undo.
    /// </summary>
    private async Task ApplyFixesAsync(IReadOnlyList<Diagnostic> diagnostics)
    {
        var doc = Current;
        if (doc == null) return;
        if (doc.AnalyzedVersion != doc.TextVersion)
        {
            // the text changed since the analysis: find the same findings in a fresh analysis
            var keys = diagnostics.Select(d => (d.RuleId, d.Line, d.Title)).ToHashSet();
            var fresh = await AnalyzeAsync(doc, quiet: true);
            if (fresh == null) return;
            diagnostics = fresh.Diagnostics.Where(d => d.HasFix && keys.Contains((d.RuleId, d.Line, d.Title))).ToList();
            if (diagnostics.Count == 0) { SetStatus(Loc.T("gui.fix.outdated")); return; }
        }
        var edits = diagnostics.SelectMany(d => d.Fix).Distinct()
            .OrderByDescending(x => x.StartOffset).ThenByDescending(x => x.Length).ToList();
        // overlapping edits from different findings: keep the first, skip the rest
        var applied = new List<TextEdit>();
        int lastStart = int.MaxValue;
        foreach (var ed in edits)
        {
            if (ed.StartOffset + ed.Length > lastStart) continue;
            applied.Add(ed);
            lastStart = ed.StartOffset;
        }
        var document = doc.Editor.Document;
        document.BeginUpdate();
        try
        {
            foreach (var ed in applied)
                if (ed.StartOffset >= 0 && ed.StartOffset + ed.Length <= document.TextLength)
                    document.Replace(ed.StartOffset, ed.Length, ed.NewText);
        }
        finally { document.EndUpdate(); }
        SetStatus(Loc.T("gui.fix.applied", diagnostics.Count));
        await AnalyzeAsync(doc, quiet: true);
    }

    private void OnCopyCorrectedLine(object sender, RoutedEventArgs e)
    {
        var d = (FixList.SelectedItem as DiagnosticItem)?.Diagnostic ?? (DiagnosticList.SelectedItem as DiagnosticItem)?.Diagnostic;
        if (d != null && !string.IsNullOrEmpty(d.CorrectedCode)) CopyToClipboard(d.CorrectedCode);
        else SetStatus(Loc.T("gui.fix.selectFirst"));
    }

    /// <summary>Writes the script with the checked (or all) corrections to a NEW file; the original stays untouched.</summary>
    private async void OnSaveCorrectedCopy(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        var analysis = await EnsureFreshAnalysisAsync(doc);
        if (analysis == null) return;
        var chosenKeys = _fixItems.Where(f => f.SelectedForFix).Select(f => (f.RuleId, f.Diagnostic.Line)).ToHashSet();
        // Nothing ticked: every safe correction. Suggestions (FixIsSuggestion) are only applied when ticked.
        var fixes = analysis.Diagnostics.Where(d => chosenKeys.Count == 0 ? d.HasSafeFix : d.HasFix && chosenKeys.Contains((d.RuleId, d.Line))).ToList();
        if (fixes.Count == 0) { SetStatus(Loc.T("gui.fix.none")); return; }
        var corrected = Analyzer.ApplyFixes(doc.Text, fixes);
        var baseName = doc.Path != null ? Path.GetFileNameWithoutExtension(doc.Path) : "Skript";
        var dlg = new SaveFileDialog
        {
            Filter = Loc.T("gui.dialog.filterPs1"),
            FileName = baseName + Loc.T("gui.fix.suffix") + ".ps1",
            InitialDirectory = doc.Path != null ? Path.GetDirectoryName(doc.Path) : "",
        };
        if (dlg.ShowDialog(this) != true) return;
        if (doc.Path != null && string.Equals(Path.GetFullPath(dlg.FileName), Path.GetFullPath(doc.Path), StringComparison.OrdinalIgnoreCase))
        {
            ShowError(Loc.T("gui.fix.notOriginal"));
            return;
        }
        try
        {
            ScriptFile.Save(dlg.FileName, corrected, doc.Encoding == ScriptEncoding.Ansi ? ScriptEncoding.Utf8Bom : doc.Encoding);
            SetStatus(Loc.T("gui.fix.savedCopy", fixes.Count, dlg.FileName));
            if (MessageBox.Show(this, Loc.T("gui.fix.openCopy", dlg.FileName), Loc.T("gui.app.title"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                OpenFile(dlg.FileName);
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    // ================================================================== formatting

    private void OnFormat(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        var ed = doc.Editor;
        bool selectionOnly = ed.SelectionLength > 0 && ed.SelectedText.Contains('\n');
        var source = selectionOnly ? ed.SelectedText : doc.Text;
        FormatResult r;
        try { r = Formatter.Format(source, new FormatOptions { IndentSize = Settings.IndentSize }); }
        catch (Exception ex) { ShowError(Loc.T("gui.format.failed", ex.Message)); return; }
        if (r.Error != null) { ShowError(Loc.T("gui.format.failed", r.Error)); return; }
        if (!r.Changed) { SetStatus(Loc.T("gui.format.unchanged")); return; }
        if (!r.Verified) { ShowError(Loc.T("gui.format.notVerified")); return; }
        if (selectionOnly)
        {
            ed.Document.Replace(ed.SelectionStart, ed.SelectionLength, r.Text.TrimEnd('\r', '\n') + (ed.SelectedText.EndsWith('\n') ? Environment.NewLine : ""));
        }
        else
        {
            // one undo step; caret stays near its line
            int line = ed.TextArea.Caret.Line;
            doc.ReplaceText(r.Text);
            ed.GoTo(Math.Min(line, ed.Document.LineCount));
        }
        SetStatus(Loc.T("gui.format.done") + (r.Notes.Count > 0 ? " " + string.Join(" ", r.Notes) : ""));
    }

    // ================================================================== explanation

    private async void OnExplain(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        await ExplainAsync(doc.Text, doc.Path);
    }

    private async void OnExplainSelection(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        var text = doc.Editor.SelectionLength > 0 ? doc.Editor.SelectedText : doc.Editor.Document.GetText(doc.Editor.Document.GetLineByOffset(doc.Editor.CaretOffset));
        await ExplainAsync(text, null);
    }

    private async Task ExplainAsync(string text, string? path)
    {
        var level = SelectedLevel;
        try
        {
            var ex = await Task.Run(() => Explainer.Explain(text, level, path));
            _lastExplanation = ex;
            ExplainSummary.Text = ex.Summary;
            ExplainList.ItemsSource = ex.Items.Select(i => new ExplanationRow(i)).ToList();
            RightTabs.SelectedItem = ExplainTab;
            SetStatus(Loc.T("gui.status.explained", ex.Items.Count));
        }
        catch (Exception ex) { ShowError(Loc.T("gui.error.explain", ex.Message)); }
    }

    private void OnLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        Settings.ExplainLevel = SelectedLevel.ToString();
        if (IsLoaded && ExplainList.Items.Count > 0) OnExplain(sender, e);
    }

    private void OnExplainItemClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ExplainList.SelectedItem is ExplanationRow row && row.Item.Line > 0) Current?.Editor.GoTo(row.Item.Line);
    }

    private void OnExplainItemSelected(object sender, SelectionChangedEventArgs e)
    {
        if (ExplainList.SelectedItem is ExplanationRow row && row.Item.Line > 0 && Current != null)
        {
            Current.Editor.ScrollTo(row.Item.Line, 1);
            Current.Editor.TextArea.Caret.Line = row.Item.Line;
        }
    }

    // ================================================================== pipeline

    private void OnPipelineAtCaret(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        int line = doc.Editor.TextArea.Caret.Line;
        try
        {
            var all = PipelineInspector.Inspect(doc.Text, doc.Path);
            // the pipeline on (or spanning) the caret line, otherwise every pipeline of the script
            var atCaret = all.Where(p => p.Line <= line && line <= p.Line + p.Text.Count(c => c == '\n')).ToList();
            _lastPipelines = atCaret.Count > 0 ? atCaret : all;
            RenderPipelines(_lastPipelines, observation: null);
            RightTabs.SelectedItem = PipelineTab;
        }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void RenderPipelines(List<PipelineInfo> pipelines, PipelineObservation? observation)
    {
        PipelinePanel.Children.Clear();
        if (pipelines.Count == 0)
        {
            PipelinePanel.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.none"), Style = (Style)FindResource("Subtle") });
            return;
        }
        foreach (var p in pipelines.Take(20))
        {
            PipelinePanel.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.title", p.Line), Style = (Style)FindResource("SubHeading") });
            PipelinePanel.Children.Add(new TextBlock { Text = p.Text, FontFamily = (FontFamily)FindResource("CodeFont"), TextWrapping = TextWrapping.Wrap, Foreground = ThemeManager.Brush("Syntax.Command"), Margin = new Thickness(0, 0, 0, 6) });
            foreach (var s in p.Stages)
            {
                var card = new Border { Style = (Style)FindResource("Card") };
                var sp = new StackPanel();
                sp.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.stage", s.Index + 1, s.CommandName ?? s.Text), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                sp.Children.Add(Badge(Loc.T("gui.pipe.static"), "Bg.Info", "Sev.Info"));
                if (!string.IsNullOrWhiteSpace(s.Explanation)) sp.Children.Add(new TextBlock { Text = s.Explanation, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
                if (!string.IsNullOrEmpty(s.InputType) || !string.IsNullOrEmpty(s.OutputType))
                    sp.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.types", string.IsNullOrEmpty(s.InputType) ? "–" : s.InputType, string.IsNullOrEmpty(s.OutputType) ? "?" : s.OutputType), Foreground = ThemeManager.Brush("Fg.Subtle"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
                if (s.Properties.Count > 0)
                    sp.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.properties", string.Join(", ", s.Properties.Take(14))), Foreground = ThemeManager.Brush("Fg.Subtle"), TextWrapping = TextWrapping.Wrap });
                foreach (var w in s.Warnings)
                    sp.Children.Add(new TextBlock { Text = "⚠ " + w, Foreground = ThemeManager.Brush("Sev.Warning"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });

                var obs = observation?.Stages.FirstOrDefault(o => o.Index == s.Index);
                if (obs != null) sp.Children.Add(BuildObservationView(obs));
                card.Child = sp;
                PipelinePanel.Children.Add(card);
            }
            if (observation == null)
                PipelinePanel.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.noObservation"), Style = (Style)FindResource("Subtle"), Margin = new Thickness(0, 0, 0, 10) });
        }
    }

    private FrameworkElement Badge(string text, string bgKey, string fgKey) => new Border
    {
        Style = (Style)FindResource("Badge"), Background = ThemeManager.Brush(bgKey), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0),
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = ThemeManager.Brush(fgKey) },
    };

    private FrameworkElement BuildObservationView(PipelineStageObservation obs)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        sp.Children.Add(Badge(Loc.T("gui.pipe.observed"), "Bg.Success", "Sev.Success"));
        var types = string.Join(", ", obs.Types.Select(t => $"{t.Key} ×{t.Value}"));
        sp.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.observedCount", obs.Count, types), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (obs.Preview.Count > 0)
        {
            var grid = new DataGrid { IsReadOnly = true, AutoGenerateColumns = false, MaxHeight = 220, Margin = new Thickness(0, 4, 0, 0), FontSize = 12 };
            var cols = obs.Columns.Count > 0 ? obs.Columns : new List<string> { "Wert" };
            foreach (var c in cols.Take(8))
                grid.Columns.Add(new DataGridTextColumn { Header = c, Binding = new System.Windows.Data.Binding($"[{c}]") });
            grid.ItemsSource = obs.Preview.Select(r =>
            {
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (r.Properties != null) foreach (var kv in r.Properties) dict[kv.Key] = kv.Value;
                if (obs.Columns.Count == 0) dict["Wert"] = r.Display;
                foreach (var c in cols) dict.TryAdd(c, "");
                return dict;
            }).ToList();
            sp.Children.Add(grid);
            if (obs.Count > obs.Preview.Count)
                sp.Children.Add(new TextBlock { Text = Loc.T("gui.pipe.previewLimited", obs.Preview.Count, obs.Count), Style = (Style)FindResource("Subtle") });
        }
        return sp;
    }

    // ================================================================== context help

    private void OnHelpAtCaret(object sender, RoutedEventArgs e)
    {
        var word = Current?.Editor.WordAtCaret() ?? "";
        ShowContextHelp(word);
    }

    private void OnHelpSearchKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter) ShowContextHelp(HelpSearch.Text.Trim());
    }

    private void ShowContextHelp(string word)
    {
        HelpSearch.Text = word;
        string text = "";
        try
        {
            if (word.StartsWith('$'))
            {
                var topic = KnowledgeBase.Default.Search(word).FirstOrDefault()?.Topic;
                text = topic != null ? ReferenceRenderer.Topic(topic) : "";
            }
            else if (word.Length > 0)
            {
                text = ReferenceRenderer.Command(word);
                if (text.Length == 0 && KnowledgeBase.Default.GetTopic(word) is { } t) text = ReferenceRenderer.Topic(t);
                if (text.Length == 0 && KnowledgeBase.Default.Search(word).FirstOrDefault()?.Topic is { } t2) text = ReferenceRenderer.Topic(t2);
            }
        }
        catch (Exception ex) { text = ex.Message; }
        HelpText.Text = text.Length > 0 ? text : Loc.T("gui.help.nothing", word);
        RightTabs.SelectedItem = HelpTab;
    }

    // ================================================================== exports

    private string? AskExportPath(string defaultName, string filterKey)
    {
        var dlg = new SaveFileDialog
        {
            Filter = Loc.T(filterKey),
            FileName = defaultName,
            InitialDirectory = Current?.Path is { } p ? Path.GetDirectoryName(p) : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }

    private string BaseName => Current?.Path is { } p ? Path.GetFileNameWithoutExtension(p) : "Skript";

    private async void OnExportAnalysisText(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        var a = await EnsureFreshAnalysisAsync(Current);
        if (a == null) return;
        var path = AskExportPath(BaseName + Loc.T("gui.export.analysisSuffix") + ".txt", "gui.dialog.filterTxt");
        if (path != null) SaveExport(path, Exporter.AnalysisToText(a, Current.FileName));
    }

    private async void OnExportAnalysisHtml(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        var a = await EnsureFreshAnalysisAsync(Current);
        if (a == null) return;
        var path = AskExportPath(BaseName + Loc.T("gui.export.analysisSuffix") + ".html", "gui.dialog.filterHtml");
        if (path != null) SaveExport(path, Exporter.AnalysisToHtml(a, Current.Text));
    }

    private void OnExportExplanation(object sender, RoutedEventArgs e)
    {
        if (_lastExplanation == null) { SetStatus(Loc.T("gui.export.explainFirst")); return; }
        var path = AskExportPath(BaseName + Loc.T("gui.export.explainSuffix") + ".txt", "gui.dialog.filterTxt");
        if (path != null) SaveExport(path, _lastExplanation.ToText());
    }

    private void SaveExport(string path, string content)
    {
        try { Exporter.Save(path, content); SetStatus(Loc.T("gui.status.exported", path)); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    // ================================================================== expected output

    private void OnEstimate(object sender, RoutedEventArgs e)
    {
        var doc = Current;
        if (doc == null) return;
        try
        {
            var est = OutputEstimator.Estimate(doc.Text, doc.ParameterValues);
            EstimatedText.Text = est.ToText();
            BottomTabs.SelectedItem = ExpectedTab;
        }
        catch (Exception ex) { EstimatedText.Text = ex.Message; }
    }

    private void OnCompareExpected(object sender, RoutedEventArgs e)
    {
        CompareResult.Children.Clear();
        var expected = ExpectedInput.Text;
        if (string.IsNullOrWhiteSpace(expected))
        {
            CompareResult.Children.Add(new TextBlock { Text = Loc.T("gui.expected.enterFirst"), Style = (Style)FindResource("Subtle") });
            return;
        }
        if (!HasRunOutput)
        {
            CompareResult.Children.Add(new TextBlock { Text = Loc.T("gui.expected.runFirst"), Style = (Style)FindResource("Subtle") });
            return;
        }
        var actual = ActualOutputText();
        var r = OutputComparer.Compare(expected, actual);
        CompareResult.Children.Add(new TextBlock
        {
            Text = r.Matches ? Loc.T("gui.expected.match") : Loc.T("gui.expected.mismatch", r.Diff.Removed, r.Diff.Added),
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            Foreground = ThemeManager.Brush(r.Matches ? "Sev.Success" : "Sev.Warning"), Margin = new Thickness(0, 0, 0, 6),
        });
        foreach (var h in r.Hints) CompareResult.Children.Add(new TextBlock { Text = "💡 " + h, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
        if (!r.Matches)
        {
            CompareResult.Children.Add(new TextBlock { Text = Loc.T("gui.expected.legend"), Style = (Style)FindResource("Subtle"), Margin = new Thickness(0, 6, 0, 4) });
            CompareResult.Children.Add(BuildDiffView(expected, actual));
        }
    }
}
