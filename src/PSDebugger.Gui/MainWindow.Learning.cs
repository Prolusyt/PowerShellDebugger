using System.IO;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Export;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>Learning features: exercises with check and hints, flash-card quiz, own templates, PDF export.</summary>
public partial class MainWindow
{
    // ================================================================== exercises

    private sealed class ExerciseState
    {
        public required ExampleFileEntry Entry { get; init; }
        public int HintLevel { get; set; }
        public ExerciseCheckResult? Last { get; set; }
        public string Message { get; set; } = "";
        public bool ShowSolution { get; set; }
    }

    private readonly Dictionary<DocumentTab, ExerciseState> _exercises = new();
    private bool _exerciseHooked;

    /// <summary>
    /// Opens a broken example as an exercise: a NEW unsaved document with a copy of the code,
    /// so the bundled example file is never changed.
    /// </summary>
    public DocumentTab? StartExercise(ExampleFileEntry entry)
    {
        if (!ExerciseChecker.IsExercise(entry)) return null;
        if (!_exerciseHooked)
        {
            _exerciseHooked = true;
            DocTabs.SelectionChanged += (_, e) => { if (e.OriginalSource == DocTabs) RefreshExercisePanel(); };
            _docs.CollectionChanged += (_, _) =>
            {
                foreach (var gone in _exercises.Keys.Where(d => !_docs.Contains(d)).ToList()) _exercises.Remove(gone);
                RefreshExercisePanel();
            };
        }
        var doc = NewDocument(entry.Code);
        doc.WorkingDirectory = entry.Example.Directory;
        _exercises[doc] = new ExerciseState { Entry = entry, Message = Loc.T("ext.ex.started") };
        RefreshExercisePanel();
        RightTabs.SelectedItem = ExerciseTab;
        SetStatus(Loc.T("ext.ex.opened", entry.File));
        return doc;
    }

    private ExerciseState? CurrentExercise => Current is { } d && _exercises.TryGetValue(d, out var s) ? s : null;

    private void RefreshExercisePanel()
    {
        var ex = CurrentExercise;
        ExerciseTab.Visibility = _exercises.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExercisePanel.Children.Clear();
        if (ex == null)
        {
            ExercisePanel.Children.Add(Subtle(Loc.T("ext.ex.noneHere")));
            return;
        }
        var e = ex.Entry;
        ExercisePanel.Children.Add(new TextBlock { Text = e.Example.Title.ToString(), FontWeight = FontWeights.SemiBold, FontSize = 15, TextWrapping = TextWrapping.Wrap });
        ExercisePanel.Children.Add(Subtle(e.File + (Settings.SolvedExercises.Contains(ExerciseKey(e)) ? "   ✔ " + Loc.T("ext.ex.solvedBefore") : "")));
        var task = e.Example.Exercise.ToString();
        ExercisePanel.Children.Add(Paragraph(Loc.T("ext.ex.task"), true));
        ExercisePanel.Children.Add(Paragraph(Loc.T("ext.ex.findMistakes", e.ExpectedDiagnostics.Count) + (task.Length > 0 ? "\n\n" + task : ""), false));
        if (e.Description.ToString() is { Length: > 0 } desc) ExercisePanel.Children.Add(Subtle(desc));

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 6) };
        Button Btn(string key, Action click, bool accent = false)
        {
            var b = new Button { Content = Loc.T(key), Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 3) };
            if (accent) b.SetResourceReference(StyleProperty, "AccentButton");
            b.Click += (_, _) => click();
            buttons.Children.Add(b);
            return b;
        }
        Btn("ext.ex.check", () => CheckExercise(), accent: true);
        var hint = Btn("ext.ex.hint", NextHint);
        hint.ToolTip = Loc.T("ext.ex.hintTip");
        Btn("ext.ex.solution", ToggleSolution);
        Btn("ext.ex.reset", ResetExercise);
        ExercisePanel.Children.Add(buttons);

        if (ex.Last is { } r)
        {
            var color = r.Solved ? "Sev.Success" : "Sev.Warning";
            var status = new TextBlock { Text = (r.Solved ? "✔ " : "") + Loc.T("ext.ex.progress", r.Fixed, r.Expected), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
            status.SetResourceReference(TextBlock.ForegroundProperty, color);
            ExercisePanel.Children.Add(status);
        }
        if (ex.Message.Length > 0) ExercisePanel.Children.Add(Paragraph(ex.Message, false));

        if (ex.ShowSolution && ExerciseChecker.ModelSolution(e) is { } model)
        {
            ExercisePanel.Children.Add(Paragraph(Loc.T("ext.ex.modelTitle", model.File), true));
            var box = new TextBox { Text = model.Code, IsReadOnly = true, TextWrapping = TextWrapping.NoWrap, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            box.SetResourceReference(FontFamilyProperty, "CodeFont");
            ExercisePanel.Children.Add(box);
        }
        ExercisePanel.Children.Add(Subtle(Loc.T("ext.ex.limit")));
    }

    private static TextBlock Subtle(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        return t;
    }

    private static TextBlock Paragraph(string text, bool bold) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, bold ? 8 : 2, 0, 2), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };

    private static string ExerciseKey(ExampleFileEntry e) => e.Example.Id + "/" + e.File;

    /// <summary>"Check solution": static check only, nothing is run. Returns whether it is solved (also for the self-test).</summary>
    public bool CheckExercise()
    {
        var ex = CurrentExercise;
        if (ex == null || Current == null) return false;
        var r = ExerciseChecker.Check(ex.Entry, Current.Text);
        ex.Last = r;
        if (r.Solved)
        {
            ex.Message = Loc.T("ext.ex.solved");
            if (!Settings.SolvedExercises.Contains(ExerciseKey(ex.Entry))) Settings.SolvedExercises.Add(ExerciseKey(ex.Entry));
            try { Settings.Save(); } catch { }
        }
        else if (r.ParseErrors > 0) ex.Message = Loc.T("ext.ex.syntax");
        else if (r.NewErrors.Count > 0 && r.Remaining.Count == 0) ex.Message = Loc.T("ext.ex.newErrors", string.Join(", ", r.NewErrors.Select(d => Loc.T("ext.ex.lineRule", d.Line, d.Title))));
        else ex.Message = Loc.T("ext.ex.notYet", r.Remaining.Count);
        RefreshExercisePanel();
        SetStatus(ex.Message.Split('\n')[0]);
        return r.Solved;
    }

    private void NextHint()
    {
        var ex = CurrentExercise;
        if (ex == null || Current == null) return;
        ex.Last = ExerciseChecker.Check(ex.Entry, Current.Text);
        if (ex.Last.Solved) { CheckExercise(); return; }
        ex.HintLevel = Math.Min(ExerciseChecker.MaxHintLevel, ex.HintLevel + 1);
        ex.Message = Loc.T("ext.ex.hintN", ex.HintLevel, ExerciseChecker.MaxHintLevel) + "\n" + (ExerciseChecker.Hint(ex.Last, ex.HintLevel) ?? "");
        var line = ex.Last.Remaining.FirstOrDefault()?.Line ?? ex.Last.NewErrors.FirstOrDefault()?.Line ?? 0;
        if (line > 0) Current.Editor.GoTo(line);
        RefreshExercisePanel();
    }

    private void ToggleSolution()
    {
        var ex = CurrentExercise;
        if (ex == null) return;
        if (!ex.ShowSolution && MessageBox.Show(this, Loc.T("ext.ex.solutionAsk"), Loc.T("ext.tab.exercise"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        ex.ShowSolution = !ex.ShowSolution;
        RefreshExercisePanel();
    }

    private void ResetExercise()
    {
        var ex = CurrentExercise;
        if (ex == null || Current == null) return;
        if (MessageBox.Show(this, Loc.T("ext.ex.resetAsk"), Loc.T("ext.tab.exercise"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Current.ReplaceText(ex.Entry.Code);
        ex.HintLevel = 0;
        ex.Last = null;
        ex.Message = Loc.T("ext.ex.started");
        RefreshExercisePanel();
    }

    /// <summary>Self-test: opens the named exercise from the bundled examples.</summary>
    public DocumentTab? StartExerciseForTest(string fileName) =>
        ExampleCatalog.Load().Files.FirstOrDefault(f => f.File == fileName && ExerciseChecker.IsExercise(f)) is { } entry ? StartExercise(entry) : null;

    public string ExercisePanelText =>
        string.Join("\n", ExercisePanel.Children.OfType<TextBlock>().Select(t => t.Text));

    public void ExerciseHintForTest() => NextHint();

    // ================================================================== quiz and templates

    private QuizWindow? _quizWindow;

    private void OnQuiz(object sender, RoutedEventArgs e) => OpenQuiz();

    public QuizWindow OpenQuiz()
    {
        if (_quizWindow == null || !_quizWindow.IsLoaded)
        {
            _quizWindow = new QuizWindow(cmd => ShowReference(cmd)) { Owner = this };
            _quizWindow.Show();
        }
        _quizWindow.Activate();
        return _quizWindow;
    }

    private void OnTemplates(object sender, RoutedEventArgs e)
    {
        // A selection becomes the body of a new template ("save selection as template").
        var selection = Current?.Editor.SelectedText;
        var w = new TemplatesWindow(string.IsNullOrWhiteSpace(selection) ? null : selection.Replace("\r\n", "\n")) { Owner = this };
        w.ShowDialog();
    }

    // ================================================================== PDF

    private async void OnExportAnalysisPdf(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        var a = await EnsureFreshAnalysisAsync(Current);
        if (a == null) return;
        var path = AskExportPath(BaseName + Loc.T("gui.export.analysisSuffix") + ".pdf", "ext.pdf.filter");
        if (path != null) SavePdf(path, Exporter.AnalysisToPdf(a, Current.Text));
    }

    private void OnExportRunPdf(object sender, RoutedEventArgs e)
    {
        if (_session == null || !HasRunOutput && _errors.Count == 0) { SetStatus(Loc.T("gui.export.runFirst")); return; }
        var path = AskExportPath(BaseName + Loc.T("gui.export.runSuffix") + ".pdf", "ext.pdf.filter");
        if (path != null) SavePdf(path, Exporter.RunLogToPdf(_session, _errors.Select(x => x.Explanation)));
    }

    private void SavePdf(string path, byte[] bytes)
    {
        try { File.WriteAllBytes(path, bytes); SetStatus(Loc.T("gui.status.exported", path)); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    /// <summary>Self-test: the analysis of the current document as PDF bytes (nothing is written).</summary>
    public async Task<byte[]?> AnalysisPdfForTestAsync() =>
        Current != null && await EnsureFreshAnalysisAsync(Current) is { } a ? Exporter.AnalysisToPdf(a, Current.Text) : null;
}
