using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Flash cards about commands and aliases (multiple choice, Leitner boxes). Only uses the offline
/// knowledge base; nothing is executed. Progress is kept in the user data folder.
/// </summary>
public sealed class QuizWindow : Window
{
    private readonly QuizGenerator _gen = new();
    private readonly QuizProgress _progress;
    private readonly string? _progressFile;
    private readonly Action<string> _help;
    private readonly ComboBox _kind;
    private readonly TextBlock _stats, _prompt, _feedback;
    private readonly Button[] _options = new Button[4];
    private readonly Button _next, _helpButton;
    private bool _answered;

    public QuizQuestion? Current { get; private set; }

    /// <param name="progressFile">null = the user's quiz-progress.json (the self-test passes a temporary file).</param>
    public QuizWindow(Action<string> showHelp, string? progressFile = null)
    {
        _help = showHelp;
        _progressFile = progressFile;
        _progress = QuizProgress.Load(progressFile);
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ext.quiz.title");
        Width = 640;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;

        var root = new DockPanel { Margin = new Thickness(14) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        _kind = new ComboBox { Width = 230, Margin = new Thickness(0, 0, 10, 0) };
        foreach (var key in new[] { "ext.quiz.kindMixed", "ext.quiz.kindAlias", "ext.quiz.kindToAlias", "ext.quiz.kindSummary" })
            _kind.Items.Add(Loc.T(key));
        _kind.SelectedIndex = 0;
        _kind.SelectionChanged += (_, _) => NextQuestion();
        DockPanel.SetDock(_kind, Dock.Left);
        top.Children.Add(_kind);
        var reset = new Button { Content = Loc.T("ext.quiz.reset"), Padding = new Thickness(8, 2, 8, 2) };
        reset.Click += (_, _) => ResetProgress();
        DockPanel.SetDock(reset, Dock.Right);
        top.Children.Add(reset);
        _stats = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _stats.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        top.Children.Add(_stats);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        _next = new Button { Content = Loc.T("ext.quiz.next"), Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
        _next.SetResourceReference(StyleProperty, "AccentButton");
        _next.Click += (_, _) => NextQuestion();
        DockPanel.SetDock(_next, Dock.Right);
        bottom.Children.Add(_next);
        _helpButton = new Button { Content = Loc.T("ext.quiz.help"), Padding = new Thickness(10, 4, 10, 4), HorizontalAlignment = HorizontalAlignment.Left };
        _helpButton.Click += (_, _) => { if (Current != null) _help(CommandOf(Current)); };
        bottom.Children.Add(_helpButton);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        var center = new StackPanel();
        _prompt = new TextBlock { FontSize = 17, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
        center.Children.Add(_prompt);
        for (int i = 0; i < 4; i++)
        {
            int index = i;
            var b = new Button { HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 6), FontSize = 14 };
            b.SetResourceReference(FontFamilyProperty, "CodeFont");
            b.Click += (_, _) => Answer(index);
            _options[i] = b;
            center.Children.Add(b);
        }
        _feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), FontSize = 13 };
        center.Children.Add(_feedback);
        root.Children.Add(new ScrollViewer { Content = center, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            else if (e.Key is >= Key.D1 and <= Key.D4 && !_answered) { Answer(e.Key - Key.D1); e.Handled = true; }
            else if (e.Key is >= Key.NumPad1 and <= Key.NumPad4 && !_answered) { Answer(e.Key - Key.NumPad1); e.Handled = true; }
        };
        NextQuestion();
    }

    private static string CommandOf(QuizQuestion q) =>
        q.Kind == QuizKind.CommandToAlias ? q.Id[(q.Id.IndexOf(':') + 1)..] : q.Correct;

    public void NextQuestion()
    {
        QuizKind? only = _kind.SelectedIndex switch { 1 => QuizKind.AliasToCommand, 2 => QuizKind.CommandToAlias, 3 => QuizKind.SummaryToCommand, _ => null };
        Current = _gen.Next(_progress, only);
        _answered = false;
        _prompt.Text = Current.Prompt;
        for (int i = 0; i < 4; i++)
        {
            _options[i].Content = $"{i + 1}   {Current.Options[i]}";
            _options[i].IsEnabled = true;
            _options[i].ClearValue(BorderBrushProperty);
            _options[i].ClearValue(BorderThicknessProperty);
        }
        _feedback.Text = Loc.T("ext.quiz.keys");
        _feedback.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        _next.IsEnabled = false;
        UpdateStats();
    }

    /// <summary>Answers the current card (also used by the self-test). Returns whether the answer was right.</summary>
    public bool Answer(int index)
    {
        if (Current == null || _answered || index < 0 || index > 3) return false;
        _answered = true;
        bool right = index == Current.CorrectIndex;
        _progress.Record(Current.Id, right);
        try { _progress.Save(_progressFile); } catch { /* read-only user folder: the quiz still works */ }
        for (int i = 0; i < 4; i++)
        {
            _options[i].IsEnabled = false;
            if (i == Current.CorrectIndex || i == index)
            {
                _options[i].SetResourceReference(BorderBrushProperty, i == Current.CorrectIndex ? "Sev.Success" : "Sev.Error");
                _options[i].BorderThickness = new Thickness(2);
            }
        }
        _feedback.Text = (right ? "✔ " + Loc.T("ext.quiz.right") : "✖ " + Loc.T("ext.quiz.wrong", Current.Correct)) + "\n\n" + Current.Explanation;
        _feedback.SetResourceReference(TextBlock.ForegroundProperty, right ? "Sev.Success" : "Sev.Error");
        _next.IsEnabled = true;
        _next.Focus();
        UpdateStats();
        return right;
    }

    private void UpdateStats()
    {
        var total = _gen.CardIds.Count();
        var pct = _progress.Answered == 0 ? 0 : (int)Math.Round(100.0 * _progress.Correct / _progress.Answered);
        _stats.Text = Loc.T("ext.quiz.stats", _progress.Answered, pct, _progress.Learned, total);
    }

    private void ResetProgress()
    {
        if (MessageBox.Show(this, Loc.T("ext.quiz.resetAsk"), Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _progress.Box.Clear();
        _progress.Answered = _progress.Correct = 0;
        try { _progress.Save(_progressFile); } catch { }
        NextQuestion();
    }
}
