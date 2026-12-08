using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;
using PSDebugger.Core.Model;
using PSDebugger.Core.Pipeline;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Learn pipelines by building them: pick a source command, add stages through small forms and see
/// the generated code, the static check and a stage-by-stage explanation. Nothing is executed.
/// </summary>
public partial class PipelineBuilderWindow : ToolWindow
{
    /// <summary>A source command the pipeline starts with.</summary>
    public sealed record SourceOption(string Id, string LabelKey, string ArgLabelKey, string DefaultArg, string HelpKey, string TypeName)
    {
        public string Label => Loc.T(LabelKey);
    }

    public sealed record CheckItem(string Level, string Title, string Text);

    public sealed record StageExplanation(string Header, string Code, string Explanation, string Types, string Properties, List<string> Warnings);

    private static readonly SourceOption[] Sources =
    {
        new("Get-Service", "tools.pipe.src.service", "tools.pipe.arg.nameOptional", "", "tools.pipe.src.serviceHelp", "System.ServiceProcess.ServiceController"),
        new("Get-Process", "tools.pipe.src.process", "tools.pipe.arg.nameOptional", "", "tools.pipe.src.processHelp", "System.Diagnostics.Process"),
        new("Get-ChildItem", "tools.pipe.src.childItem", "tools.pipe.arg.path", "C:\\Windows", "tools.pipe.src.childItemHelp", "System.IO.FileInfo"),
        new("Get-Content", "tools.pipe.src.content", "tools.pipe.arg.path", "C:\\Temp\\liste.txt", "tools.pipe.src.contentHelp", "System.String"),
        new("Get-Command", "tools.pipe.src.command", "tools.pipe.arg.nameOptional", "*-Service", "tools.pipe.src.commandHelp", "System.Management.Automation.CmdletInfo"),
        new("Range", "tools.pipe.src.range", "tools.pipe.arg.upTo", "20", "tools.pipe.src.rangeHelp", "System.Int32"),
    };

    private readonly Action<string>? _insert;
    private readonly ObservableCollection<PipelineStage> _stages = new();
    private readonly Debouncer _debounce;
    private bool _ready;
    private int _version;
    private string _code = "";

    public PipelineBuilderWindow(Action<string>? insertIntoEditor = null)
    {
        InitializeComponent();
        _insert = insertIntoEditor;
        InsertButton.Visibility = _insert == null ? Visibility.Collapsed : Visibility.Visible;
        _debounce = new Debouncer(300, () => _ = UpdateAsync());
        _stages.CollectionChanged += OnStagesChanged;
        StagesList.ItemsSource = _stages;
        SourceCombo.ItemsSource = Sources;
        SourceCombo.SelectedIndex = 0;

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(OnLanguageChanged);
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => { Loc.LanguageChanged -= onLanguage; _debounce.Stop(); };

        // a useful start: running services, sorted by name
        _stages.Add(new WhereStage { Property = "Status", Operator = "-eq", Value = "Running" });
        _stages.Add(new SortStage { Property = "DisplayName" });
        _ready = true;
        UpdateSourceUi();
        UpdateButtons();
        _ = UpdateAsync();
    }

    private SourceOption CurrentSource => SourceCombo.SelectedItem as SourceOption ?? Sources[0];

    // ------------------------------------------------------------------ source

    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        SourceArgBox.Text = CurrentSource.DefaultArg;
        UpdateSourceUi();
        _ = UpdateAsync();
    }

    private void UpdateSourceUi()
    {
        var src = CurrentSource;
        SourceArgLabel.Text = Loc.T(src.ArgLabelKey);
        SourceHelp.Text = Loc.T(src.HelpKey);
        var files = src.Id == "Get-ChildItem" ? Visibility.Visible : Visibility.Collapsed;
        FilterLabel.Visibility = FilterBox.Visibility = FileOptions.Visibility = files;
    }

    private void OnSourceTextChanged(object sender, TextChangedEventArgs e) { if (_ready) _debounce.Trigger(); }

    private void OnSourceOptionChanged(object sender, RoutedEventArgs e) { if (_ready) _debounce.Trigger(); }

    private static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    private string BuildSource()
    {
        var src = CurrentSource;
        var arg = SourceArgBox.Text.Trim();
        switch (src.Id)
        {
            case "Get-ChildItem":
                var cmd = "Get-ChildItem -Path " + Q(arg.Length > 0 ? arg : ".");
                if (FilterBox.Text.Trim().Length > 0) cmd += " -Filter " + Q(FilterBox.Text.Trim());
                if (FileOnly.IsChecked == true) cmd += " -File";
                if (Recurse.IsChecked == true) cmd += " -Recurse";
                return cmd;
            case "Get-Content":
                return "Get-Content -Path " + Q(arg.Length > 0 ? arg : "datei.txt");
            case "Range":
                return "1.." + (int.TryParse(arg, out var n) && n > 0 ? Math.Min(n, 100000) : 10);
            default:
                return arg.Length > 0 ? $"{src.Id} -Name {Q(arg)}" : src.Id;
        }
    }

    // ------------------------------------------------------------------ stages

    private void OnStagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (PipelineStage s in e.OldItems) s.PropertyChanged -= OnStagePropertyChanged;
        if (e.NewItems != null) foreach (PipelineStage s in e.NewItems) s.PropertyChanged += OnStagePropertyChanged;
        NoStagesText.Visibility = _stages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_ready) { UpdateButtons(); _debounce.Trigger(); }
    }

    private void OnStagePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PipelineStage.Code)) _debounce.Trigger();
    }

    private void OnAddStage(object sender, RoutedEventArgs e)
    {
        PipelineStage? stage = ((sender as FrameworkElement)?.Tag as string) switch
        {
            "where" => new WhereStage(),
            "select" => new SelectStage(),
            "sort" => new SortStage(),
            "first" => new FirstStage(),
            "measure" => new MeasureStage(),
            "group" => new GroupStage(),
            "format" => new FormatTableStage(),
            _ => null,
        };
        if (stage == null) return;
        // Format-Table belongs at the end: insert other stages before a trailing Format-Table
        int index = _stages.Count;
        if (stage is not FormatTableStage && _stages.Count > 0 && _stages[^1] is FormatTableStage) index--;
        var previous = index > 0 ? _stages[index - 1] : null;
        if (previous != null) stage.SetSuggestions(previous.SuggestedProperties);
        _stages.Insert(index, stage);
        StagesList.SelectedItem = stage;
        StagesList.ScrollIntoView(stage);
    }

    private void OnStageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        StageEditor.Content = StagesList.SelectedItem;
        EditorHint.Visibility = StagesList.SelectedItem == null ? Visibility.Visible : Visibility.Collapsed;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        int i = StagesList.SelectedIndex;
        UpButton.IsEnabled = i > 0;
        DownButton.IsEnabled = i >= 0 && i < _stages.Count - 1;
        RemoveButton.IsEnabled = i >= 0;
    }

    private void OnMoveUp(object sender, RoutedEventArgs e)
    {
        int i = StagesList.SelectedIndex;
        if (i <= 0) return;
        _stages.Move(i, i - 1);
        StagesList.SelectedIndex = i - 1;
    }

    private void OnMoveDown(object sender, RoutedEventArgs e)
    {
        int i = StagesList.SelectedIndex;
        if (i < 0 || i >= _stages.Count - 1) return;
        _stages.Move(i, i + 1);
        StagesList.SelectedIndex = i + 1;
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        int i = StagesList.SelectedIndex;
        if (i < 0) return;
        _stages.RemoveAt(i);
        if (_stages.Count > 0) StagesList.SelectedIndex = Math.Min(i, _stages.Count - 1);
    }

    private void OnPickProperty(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string name && StagesList.SelectedItem is IPropertyListStage stage) stage.AddProperty(name);
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        _stages.Clear();
        SourceCombo.SelectedIndex = 0;
        SourceArgBox.Text = Sources[0].DefaultArg;
        FilterBox.Text = "";
        FileOnly.IsChecked = Recurse.IsChecked = false;
        _ = UpdateAsync();
    }

    private void OnLanguageChanged()
    {
        UpdateSourceUi();
        foreach (var s in _stages) s.RefreshTexts();
        var items = SourceCombo.ItemsSource;
        var selected = SourceCombo.SelectedIndex;
        _ready = false;
        SourceCombo.ItemsSource = null;
        SourceCombo.ItemsSource = items;
        SourceCombo.SelectedIndex = selected;
        _ready = true;
        _ = UpdateAsync();
    }

    // ------------------------------------------------------------------ generate, check, explain

    private async Task UpdateAsync()
    {
        _debounce.Stop();
        var version = ++_version;
        var source = BuildSource();
        var included = _stages.Where(s => s.IsComplete).ToList();
        _code = string.Join(" |\n    ", new[] { source }.Concat(included.Select(s => s.Code!)));
        CodeBox.Text = _code;
        var code = _code;
        var sourceType = CurrentSource.TypeName;

        List<PipelineInfo> pipes;
        List<Diagnostic> diagnostics;
        try
        {
            StatusText.Text = Loc.T("tools.pipe.analyzing");
            (pipes, diagnostics) = await Task.Run(() =>
            {
                var p = included.Count > 0 ? PipelineInspector.Inspect(code) : new List<PipelineInfo>();
                var d = Analyzer.Default.Analyze(code).Diagnostics;
                return (p, d);
            });
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            StatusText.Text = Loc.T("tools.common.error", ex.Message);
            return;
        }
        if (version != _version) return;
        StatusText.Text = "";

        var pipe = pipes.FirstOrDefault();
        UpdateSuggestions(pipe, included, sourceType);

        // static check
        var checks = new List<CheckItem>();
        foreach (var s in _stages.Where(s => !s.IsComplete))
            checks.Add(new CheckItem("Warning", s.Title, Loc.T("tools.pipe.incompleteHint")));
        foreach (var d in diagnostics)
        {
            var level = d.Severity switch { Severity.Error => "Error", Severity.Warning => "Warning", _ => "Info" };
            var text = string.Join(" ", new[] { d.Why, d.HowToFix }.Where(x => !string.IsNullOrWhiteSpace(x)));
            checks.Add(new CheckItem(level, d.Title, text));
        }
        CheckList.ItemsSource = checks;
        CheckOkText.Text = checks.Count == 0 ? Loc.T("tools.pipe.checkOk") : "";

        // explanation
        var explanations = new List<StageExplanation>();
        if (pipe != null)
        {
            foreach (var st in pipe.Stages)
            {
                var props = st.Properties.Count > 0
                    ? Loc.T("tools.pipe.explain.props", string.Join(", ", st.Properties.Take(12)) + (st.Properties.Count > 12 ? ", …" : ""))
                    : "";
                explanations.Add(new StageExplanation(
                    Loc.T("tools.pipe.explain.stage", st.Index + 1),
                    st.Text,
                    st.Explanation,
                    Loc.T("tools.pipe.explain.types", st.InputType, st.OutputType),
                    props,
                    st.Warnings));
            }
        }
        else
        {
            explanations.Add(new StageExplanation(Loc.T("tools.pipe.explain.stage", 1), source, Loc.T("tools.pipe.explain.onlySource"), "", "", new List<string>()));
        }
        ExplainList.ItemsSource = explanations;
    }

    /// <summary>Each stage gets the properties of the objects it receives as suggestions.</summary>
    private void UpdateSuggestions(PipelineInfo? pipe, List<PipelineStage> included, string sourceType)
    {
        List<string> current = pipe?.Stages.FirstOrDefault()?.Properties ?? new List<string>();
        if (current.Count == 0)
        {
            try { current = TypeMemberDatabase.Default.Get(sourceType)?.Properties.ToList() ?? new List<string>(); }
            catch { current = new List<string>(); }
        }
        foreach (var stage in _stages)
        {
            stage.SetSuggestions(current);
            int idx = included.IndexOf(stage);
            if (idx >= 0 && pipe != null && idx + 1 < pipe.Stages.Count && pipe.Stages[idx + 1].Properties.Count > 0)
                current = pipe.Stages[idx + 1].Properties;
        }
    }

    // ------------------------------------------------------------------ buttons

    private void OnCopy(object sender, RoutedEventArgs e) =>
        StatusText.Text = ToolUi.TryCopy(_code) ? Loc.T("tools.common.copied") : Loc.T("tools.common.copyFailed");

    private void OnInsert(object sender, RoutedEventArgs e)
    {
        if (_insert == null || _code.Length == 0) return;
        _insert(_code);
        StatusText.Text = Loc.T("tools.common.inserted");
    }
}

// ====================================================================== stage view models

/// <summary>One stage of the pipeline builder (bindable form state + generated code).</summary>
public abstract class PipelineStage : INotifyPropertyChanged
{
    private static readonly Regex SimpleName = new(@"^[A-Za-z_][A-Za-z0-9_]*$");

    public event PropertyChangedEventHandler? PropertyChanged;

    protected abstract string TitleKey { get; }

    /// <summary>Localized name of the stage kind.</summary>
    public string Title => Loc.T(TitleKey);

    /// <summary>Generated code, or null while the form is incomplete.</summary>
    public string? Code => Build();

    public bool IsComplete => Code != null;

    public string Display => Code ?? Loc.T("tools.pipe.incomplete");

    public ObservableCollection<string> SuggestedProperties { get; } = new();

    protected abstract string? Build();

    /// <summary>The value typed into an editable property box (kept in the suggestions, see below).</summary>
    protected virtual string? KeepValue => null;

    /// <summary>
    /// Updates the suggestions in place. Items are only removed when they are no longer valid and
    /// never the one currently typed: an editable ComboBox clears its text when its selected item
    /// disappears from the list, which would wipe the user's input.
    /// </summary>
    public void SetSuggestions(IEnumerable<string> names)
    {
        var target = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var keep = KeepValue?.Trim();
        if (!string.IsNullOrEmpty(keep) && !target.Contains(keep, StringComparer.OrdinalIgnoreCase)) target.Insert(0, keep);
        for (int i = SuggestedProperties.Count - 1; i >= 0; i--)
            if (!target.Contains(SuggestedProperties[i], StringComparer.OrdinalIgnoreCase)) SuggestedProperties.RemoveAt(i);
        foreach (var n in target)
            if (!SuggestedProperties.Contains(n, StringComparer.OrdinalIgnoreCase)) SuggestedProperties.Add(n);
    }

    public void RefreshTexts()
    {
        OnChanged(nameof(Title));
        OnChanged(nameof(Display));
        OnChanged("OperatorItems");
    }

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnChanged(name);
        OnChanged(nameof(Code));
        OnChanged(nameof(IsComplete));
        OnChanged(nameof(Display));
    }

    protected void OnChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Property access for a script block: Status or 'Name with space'.</summary>
    protected static string Member(string name) => SimpleName.IsMatch(name) ? name : "'" + name.Replace("'", "''") + "'";

    /// <summary>"Name, Status" → list of property names (quoted when needed).</summary>
    protected static List<string> SplitProperties(string text) =>
        text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0).Select(Member).ToList();
}

/// <summary>Stage whose properties are a comma-separated list (suggestions can be appended).</summary>
public interface IPropertyListStage
{
    void AddProperty(string name);
}

public sealed record OperatorItem(string Op, string Label);

public sealed class WhereStage : PipelineStage
{
    protected override string? KeepValue => Property;
    private static readonly string[] Operators = { "-eq", "-ne", "-gt", "-ge", "-lt", "-le", "-like", "-notlike", "-match", "-notmatch" };
    private string _property = "";
    private string _operator = "-eq";
    private string _value = "";

    protected override string TitleKey => "tools.pipe.kind.where";
    public string Property { get => _property; set => Set(ref _property, value ?? ""); }
    public string Operator { get => _operator; set => Set(ref _operator, value ?? "-eq"); }
    public string Value { get => _value; set => Set(ref _value, value ?? ""); }

    public List<OperatorItem> OperatorItems => Operators.Select(o => new OperatorItem(o, $"{o}   {Loc.T("tools.pipe.op." + o.TrimStart('-'))}")).ToList();

    protected override string? Build()
    {
        var p = Property.Trim();
        if (p.Length == 0) return null;
        return $"Where-Object {{ $_.{Member(p)} {Operator} {PipelineBuilder.QuoteValue(Value.Trim())} }}";
    }
}

public sealed class SelectStage : PipelineStage, IPropertyListStage
{
    private string _properties = "";
    protected override string TitleKey => "tools.pipe.kind.select";
    public string Properties { get => _properties; set => Set(ref _properties, value ?? ""); }

    public void AddProperty(string name) => Properties = AppendProperty(Properties, name);

    internal static string AppendProperty(string list, string name)
    {
        var existing = list.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (existing.Any(p => p.Equals(name, StringComparison.OrdinalIgnoreCase))) return list;
        existing.Add(name);
        return string.Join(", ", existing);
    }

    protected override string? Build()
    {
        var props = SplitProperties(Properties);
        return props.Count == 0 ? null : "Select-Object -Property " + string.Join(", ", props);
    }
}

public sealed class SortStage : PipelineStage
{
    protected override string? KeepValue => Property;
    private string _property = "";
    private bool _descending;
    protected override string TitleKey => "tools.pipe.kind.sort";
    public string Property { get => _property; set => Set(ref _property, value ?? ""); }
    public bool Descending { get => _descending; set => Set(ref _descending, value); }

    protected override string? Build()
    {
        var p = Property.Trim();
        var cmd = p.Length > 0 ? "Sort-Object -Property " + Member(p) : "Sort-Object";
        return Descending ? cmd + " -Descending" : cmd;
    }
}

public sealed class FirstStage : PipelineStage
{
    private string _count = "5";
    private bool _useFirst = true;
    protected override string TitleKey => "tools.pipe.kind.first";
    public string Count { get => _count; set => Set(ref _count, value ?? ""); }
    public bool UseFirst { get => _useFirst; set { Set(ref _useFirst, value); OnChanged(nameof(UseLast)); } }
    public bool UseLast { get => !_useFirst; set => UseFirst = !value; }

    protected override string? Build() =>
        int.TryParse(Count.Trim(), out var n) && n > 0 ? $"Select-Object -{(UseFirst ? "First" : "Last")} {n}" : null;
}

public sealed class MeasureStage : PipelineStage
{
    protected override string? KeepValue => Property;
    private string _property = "";
    private bool _sum, _average, _maximum, _minimum;
    protected override string TitleKey => "tools.pipe.kind.measure";
    public string Property { get => _property; set => Set(ref _property, value ?? ""); }
    public bool Sum { get => _sum; set => Set(ref _sum, value); }
    public bool Average { get => _average; set => Set(ref _average, value); }
    public bool Maximum { get => _maximum; set => Set(ref _maximum, value); }
    public bool Minimum { get => _minimum; set => Set(ref _minimum, value); }

    protected override string? Build()
    {
        var cmd = "Measure-Object";
        if (Property.Trim().Length > 0) cmd += " -Property " + Member(Property.Trim());
        if (Sum) cmd += " -Sum";
        if (Average) cmd += " -Average";
        if (Maximum) cmd += " -Maximum";
        if (Minimum) cmd += " -Minimum";
        return cmd;
    }
}

public sealed class GroupStage : PipelineStage
{
    protected override string? KeepValue => Property;
    private string _property = "";
    private bool _noElement;
    protected override string TitleKey => "tools.pipe.kind.group";
    public string Property { get => _property; set => Set(ref _property, value ?? ""); }
    public bool NoElement { get => _noElement; set => Set(ref _noElement, value); }

    protected override string? Build()
    {
        var p = Property.Trim();
        if (p.Length == 0) return null;
        return "Group-Object -Property " + Member(p) + (NoElement ? " -NoElement" : "");
    }
}

public sealed class FormatTableStage : PipelineStage, IPropertyListStage
{
    private string _properties = "";
    private bool _autoSize = true;
    protected override string TitleKey => "tools.pipe.kind.format";
    public string Properties { get => _properties; set => Set(ref _properties, value ?? ""); }
    public bool AutoSize { get => _autoSize; set => Set(ref _autoSize, value); }

    public void AddProperty(string name) => Properties = SelectStage.AppendProperty(Properties, name);

    protected override string? Build()
    {
        var props = SplitProperties(Properties);
        var cmd = "Format-Table";
        if (props.Count > 0) cmd += " -Property " + string.Join(", ", props);
        return AutoSize ? cmd + " -AutoSize" : cmd;
    }
}
