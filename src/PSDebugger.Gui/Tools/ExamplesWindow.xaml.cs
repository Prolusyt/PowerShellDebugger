using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PSDebugger.Core;
using PSDebugger.Core.Examples;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Example scripts from every collection below Examples (index.json per collection): school
/// examples with broken variants and the lesson examples from the exercise sheets and the
/// Survival Guide. Search (also in the code) and filters by collection, source, topic, kind,
/// level and safety. Opening only loads the file into the editor (nothing runs).
/// </summary>
public partial class ExamplesWindow : ToolWindow
{
    public sealed record Choice(string? Value, string Label);

    public sealed class ExampleFile
    {
        public ExampleFile(ExampleFileEntry e, AppLanguage lang)
        {
            Entry = e;
            Title = e.Title.Get(lang);
            Description = e.Description.Get(lang);
            KindLabel = KindText(e.Kind);
            SafetyLabel = string.Join(" · ", e.Safety.Select(SafetyText));
            ChangesSystem = !e.IsSafe;
            var details = new List<string>();
            if (!string.IsNullOrEmpty(e.SuggestedMode))
                details.Add(Loc.T("tools.ex.mode", Loc.Has("tools.ex.mode." + e.SuggestedMode) ? Loc.T("tools.ex.mode." + e.SuggestedMode) : e.SuggestedMode));
            if (e.Parameters.Count > 0)
                details.Add(Loc.T("tools.ex.parameters", string.Join(" ", e.Parameters.Select(p => "-" + p.Key + " " + p.Value))));
            if (!e.Exists) details.Add(Loc.T("tools.ex.missing"));
            Details = string.Join("   ·   ", details);
        }
        public ExampleFileEntry Entry { get; }
        public string FullPath => Entry.FullPath;
        public string FileName => Entry.File;
        public string Kind => Entry.Kind;
        public bool Exists => Entry.Exists;
        public string KindLabel { get; }
        public string SafetyLabel { get; }
        public bool ChangesSystem { get; }
        public string Title { get; }
        public string Description { get; }
        public string Details { get; }
    }

    public sealed class ExampleItem
    {
        public ExampleItem(ExampleEntry e, AppLanguage lang, List<ExampleFile> visible)
        {
            Entry = e;
            Title = e.Title.Get(lang);
            Description = e.Description.Get(lang);
            ShortDescription = ToolUi.Shorten(Description, 110);
            SourceShort = string.IsNullOrEmpty(e.Source) ? e.Collection.Title.Get(lang) : e.Source + (e.Exercise.De.Length > 0 ? " · " + e.Exercise.Get(lang) : "");
            LevelLabel = e.Level > 0 ? Loc.T("tools.ex.level." + Math.Clamp(e.Level, 1, 3)) : "";
            Files = visible;
            MatchInfo = visible.Count == e.Files.Count
                ? Loc.T("tools.ex.fileInfo", e.Files.Count(f => f.Kind == "correct"), e.Files.Count(f => f.Kind == "broken"), e.Files.Count(f => f.Kind == "usage"))
                : Loc.T("tools.ex.matchInfo", visible.Count, e.Files.Count);
        }
        public ExampleEntry Entry { get; }
        public string Id => Entry.Collection.Id + "/" + Entry.Id;
        public string Title { get; }
        public string Description { get; }
        public string ShortDescription { get; }
        public string SourceShort { get; }
        public string LevelLabel { get; }
        public string MatchInfo { get; }
        public List<ExampleFile> Files { get; }
    }

    private readonly Action<string> _openFile;
    private ExampleCatalog _catalog = new();
    private KnowledgeBase? _kb;
    private bool _filling;
    private readonly DispatcherTimer _searchTimer;

    private readonly Action<ExampleFileEntry>? _startExercise;

    public ExamplesWindow(Action<string> openFile, Action<ExampleFileEntry>? startExercise = null)
    {
        _openFile = openFile ?? throw new ArgumentNullException(nameof(openFile));
        _startExercise = startExercise;
        InitializeComponent();
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); ApplyFilter(); };
        ShowExample(null);
        LoadInfo.Text = Loc.T("tools.common.loading");

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(() => { FillFilterCombos(); ApplyFilter(); });
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => Loc.LanguageChanged -= onLanguage;
        _ = LoadAsync();
    }

    // ------------------------------------------------------------------ loading

    private async Task LoadAsync()
    {
        try
        {
            _catalog = await Task.Run(() => ExampleCatalog.Load());
            try { _kb = KnowledgeBase.Default; } catch { /* topic titles are optional */ }
        }
        catch (Exception ex)
        {
            LoadInfo.Text = Loc.T("tools.ex.loadError", ex.Message);
            return;
        }
        if (_catalog.Collections.Count == 0)
        {
            LoadInfo.Text = Loc.T("tools.ex.notFound", DataPaths.ExamplesDirectory);
            return;
        }
        FillFilterCombos();
        ApplyFilter();
    }

    private string TopicTitle(string id, AppLanguage lang) => _kb?.GetTopic(id)?.Title.Get(lang) ?? id;

    /// <summary>Both languages, so that a German search also finds English topic titles and vice versa.</summary>
    private string TopicTitleBoth(string id) => TopicTitle(id, AppLanguage.German) + " " + TopicTitle(id, AppLanguage.English);

    private void FillFilterCombos()
    {
        _filling = true;
        var lang = Loc.Language;
        string all = Loc.T("tools.ex.filter.all");

        void Fill(ComboBox box, IEnumerable<Choice> choices)
        {
            var keep = (box.SelectedItem as Choice)?.Value;
            var list = new List<Choice> { new(null, all) };
            list.AddRange(choices);
            box.ItemsSource = list;
            box.SelectedItem = list.FirstOrDefault(c => c.Value == keep) ?? list[0];
        }

        Fill(CollectionFilter, _catalog.Collections.Select(c => new Choice(c.Id, c.Title.Get(lang))));
        var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in _catalog.Collections)
            foreach (var (id, title) in c.Sources)
                sources.TryAdd(id, title.Get(lang));
        Fill(SourceFilter, sources.Select(s => new Choice(s.Key, s.Value)));
        Fill(TopicFilter, _catalog.Examples.SelectMany(e => e.Topics).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(t => new Choice(t, TopicTitle(t, lang))).OrderBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase));
        Fill(KindFilter, new[] { "correct", "broken", "usage" }.Select(k => new Choice(k, KindText(k))));
        Fill(LevelFilter, new[] { 1, 2, 3 }.Select(l => new Choice(l.ToString(), Loc.T("tools.ex.level." + l))));
        Fill(SafetyFilter, new[] { "safe", "readonly", "whatif", "writes", "interactive", "endless", "network", "system" }
            .Select(s => new Choice(s, s == "safe" ? Loc.T("tools.ex.safety.safeOnly") : SafetyText(s))));
        _filling = false;
    }

    // ------------------------------------------------------------------ filtering

    private ExampleFilter CurrentFilter() => new()
    {
        Collection = (CollectionFilter.SelectedItem as Choice)?.Value,
        Source = (SourceFilter.SelectedItem as Choice)?.Value,
        Topic = (TopicFilter.SelectedItem as Choice)?.Value,
        Kind = (KindFilter.SelectedItem as Choice)?.Value,
        Level = int.TryParse((LevelFilter.SelectedItem as Choice)?.Value, out var l) ? l : null,
        Safety = (SafetyFilter.SelectedItem as Choice)?.Value,
        Query = SearchBox.Text,
        SearchCode = SearchCode.IsChecked == true,
    };

    private void ApplyFilter()
    {
        var filter = CurrentFilter();
        var lang = Loc.Language;
        var selectedId = (ExampleList.SelectedItem as ExampleItem)?.Id;
        var items = new List<ExampleItem>();
        foreach (var ex in _catalog.Examples)
        {
            var visible = ex.Files.Where(f => ExampleCatalog.Matches(f, filter, TopicTitleBoth)).Select(f => new ExampleFile(f, lang)).ToList();
            if (visible.Count > 0) items.Add(new ExampleItem(ex, lang, visible));
        }
        ExampleList.ItemsSource = items;
        NoMatchHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int totalFiles = _catalog.Files.Count(), shownFiles = items.Sum(i => i.Files.Count);
        LoadInfo.Text = filter.IsEmpty
            ? Loc.T("tools.ex.count", items.Count, shownFiles)
            : Loc.T("tools.ex.countFiltered", items.Count, _catalog.Examples.Count(), shownFiles, totalFiles);
        if (_catalog.Errors.Count > 0) LoadInfo.Text += "\n" + Loc.T("tools.ex.loadError", string.Join("; ", _catalog.Errors));
        var select = items.FirstOrDefault(i => i.Id == selectedId) ?? items.FirstOrDefault();
        ExampleList.SelectedItem = select;
        if (select == null) ShowExample(null);
        else ExampleList.ScrollIntoView(select);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (_filling || !IsLoaded && _catalog.Collections.Count == 0) return;
        ApplyFilter();
    }

    private void OnResetFilters(object sender, RoutedEventArgs e)
    {
        _filling = true;
        foreach (var box in new[] { CollectionFilter, SourceFilter, TopicFilter, KindFilter, LevelFilter, SafetyFilter })
            box.SelectedIndex = 0;
        SearchBox.Text = "";
        SearchCode.IsChecked = true;
        _filling = false;
        ApplyFilter();
        SearchBox.Focus();
    }

    /// <summary>Pre-select filters (used by the self-test and for "show examples for this topic").</summary>
    public void SetSearch(string query) => SearchBox.Text = query;

    // ------------------------------------------------------------------ texts

    private static string KindText(string kind) => kind switch
    {
        "correct" => Loc.T("tools.ex.kind.correct"),
        "broken" => Loc.T("tools.ex.kind.broken"),
        "usage" => Loc.T("tools.ex.kind.usage"),
        _ => kind,
    };

    private static string SafetyText(string tag) => Loc.Has("tools.ex.safety." + tag) ? Loc.T("tools.ex.safety." + tag) : tag;

    // ------------------------------------------------------------------ selection

    private void OnExampleSelected(object sender, SelectionChangedEventArgs e) => ShowExample(ExampleList.SelectedItem as ExampleItem);

    private void ShowExample(ExampleItem? item)
    {
        var lang = Loc.Language;
        ExampleTitle.Text = item?.Title ?? "";
        ExampleSource.Text = item == null ? "" : string.Join("  ·  ", new[]
        {
            item.Entry.Collection.Title.Get(lang),
            item.Entry.SourceTitle.Get(lang) + (item.Entry.Exercise.De.Length > 0 ? " – " + item.Entry.Exercise.Get(lang) : ""),
            item.LevelLabel,
        }.Where(s => !string.IsNullOrWhiteSpace(s)));
        ExampleDescription.Text = item?.Description ?? "";
        ExampleTopics.Text = item == null || item.Entry.Topics.Count == 0 ? "" : Loc.T("tools.ex.topics", string.Join(", ", item.Entry.Topics.Select(t => TopicTitle(t, lang))));
        FileList.ItemsSource = item?.Files;
        FileList.SelectedIndex = item?.Files.Count > 0 ? 0 : -1;
        ReadmeButton.IsEnabled = item?.Entry.ReadmePath != null;
        ReadmeBox.Text = "";
        if (item?.Entry.ReadmePath is { } readme)
        {
            try { ReadmeBox.Text = File.ReadAllText(readme); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ReadmeBox.Text = Loc.T("tools.ex.readmeError", ex.Message); }
        }
        else if (item != null)
        {
            ReadmeBox.Text = Loc.T("tools.ex.noReadme");
        }
        StatusText.Text = "";
        UpdateOpenButton();
    }

    private void OnFileSelected(object sender, SelectionChangedEventArgs e) => UpdateOpenButton();

    private void UpdateOpenButton()
    {
        var f = FileList.SelectedItem as ExampleFile;
        OpenButton.IsEnabled = f is { Exists: true };
        ExerciseButton.Visibility = _startExercise != null && f is { Exists: true } && ExerciseChecker.IsExercise(f.Entry) ? Visibility.Visible : Visibility.Collapsed;
        PreviewBox.Text = f?.Entry.Code ?? "";
    }

    // ------------------------------------------------------------------ open

    private void OnOpen(object sender, RoutedEventArgs e) => OpenSelected();

    private void OnFileDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(FileList, d) is ListBoxItem) OpenSelected();
    }

    private void OnFileKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OpenSelected();
    }

    private void OpenSelected()
    {
        if (FileList.SelectedItem is not ExampleFile f) return;
        if (!f.Exists) { StatusText.Text = Loc.T("tools.ex.missingFile", f.FullPath); return; }
        Open(f.FullPath);
        StatusText.Text = Loc.T("tools.ex.opened", f.FileName);
    }

    private void OnOpenExercise(object sender, RoutedEventArgs e)
    {
        if (FileList.SelectedItem is not ExampleFile { Exists: true } f || _startExercise == null) return;
        try { _startExercise(f.Entry); StatusText.Text = Loc.T("ext.ex.opened", f.FileName); }
        catch (Exception ex) { StatusText.Text = Loc.T("tools.common.error", ex.Message); }
    }

    private void OnOpenReadme(object sender, RoutedEventArgs e)
    {
        if (ExampleList.SelectedItem is ExampleItem { Entry.ReadmePath: { } readme })
        {
            Open(readme);
            StatusText.Text = Loc.T("tools.ex.opened", "README.md");
        }
    }

    private void Open(string path)
    {
        try { _openFile(path); }
        catch (Exception ex) { StatusText.Text = Loc.T("tools.common.error", ex.Message); }
    }
}
