using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// One-click school examples from Examples/Schulbeispiele/index.json: model solutions, exercises
/// with mistakes and usage scripts. Opening only loads the file into the editor (nothing runs).
/// </summary>
public partial class ExamplesWindow : ToolWindow
{
    public sealed record ExampleFile(string FullPath, string FileName, string Kind, string KindLabel, string Title, string Description, string Details, bool Exists);

    public sealed record ExampleItem(string Id, string Title, string Description, string ShortDescription, string FileInfo,
                                     string Topics, List<ExampleFile> Files, string? ReadmePath);

    private readonly Action<string> _openFile;
    private List<ExampleItem> _items = new();

    public ExamplesWindow(Action<string> openFile)
    {
        _openFile = openFile ?? throw new ArgumentNullException(nameof(openFile));
        InitializeComponent();
        ShowExample(null);
        LoadInfo.Text = Loc.T("tools.common.loading");

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(() => _ = LoadAsync());
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => Loc.LanguageChanged -= onLanguage;
        _ = LoadAsync();
    }

    private static string IndexPath => Path.Combine(DataPaths.ExamplesDirectory, "Schulbeispiele", "index.json");

    // ------------------------------------------------------------------ loading

    private async Task LoadAsync()
    {
        var selectedId = (ExampleList.SelectedItem as ExampleItem)?.Id;
        var lang = Loc.Language;
        try
        {
            _items = await Task.Run(() => Load(lang));
        }
        catch (Exception ex)
        {
            _items = new List<ExampleItem>();
            LoadInfo.Text = File.Exists(IndexPath) ? Loc.T("tools.ex.loadError", ex.Message) : Loc.T("tools.ex.notFound", IndexPath);
            ExampleList.ItemsSource = null;
            ShowExample(null);
            return;
        }
        ExampleList.ItemsSource = _items;
        LoadInfo.Text = Loc.T("tools.ex.count", _items.Count, _items.Sum(i => i.Files.Count));
        var select = _items.FirstOrDefault(i => i.Id == selectedId) ?? _items.FirstOrDefault();
        ExampleList.SelectedItem = select;
        if (select == null) ShowExample(null);
    }

    private static List<ExampleItem> Load(AppLanguage lang)
    {
        var index = IndexPath;
        var root = Path.GetDirectoryName(index)!;
        using var doc = JsonDocument.Parse(File.ReadAllText(index), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        KnowledgeBase? kb = null;
        try { kb = KnowledgeBase.Default; } catch { /* topic titles are optional */ }

        var items = new List<ExampleItem>();
        foreach (var ex in doc.RootElement.GetProperty("examples").EnumerateArray())
        {
            var folder = Str(ex, "folder") ?? "";
            var dir = Path.Combine(root, folder);
            var title = Text(ex, "title", lang) ?? folder;
            var description = Text(ex, "description", lang) ?? "";
            var topics = new List<string>();
            if (ex.TryGetProperty("topics", out var tp) && tp.ValueKind == JsonValueKind.Array)
                foreach (var t in tp.EnumerateArray())
                    if (t.GetString() is { } id) topics.Add(kb?.GetTopic(id)?.Title.Get(lang) ?? id);

            var files = new List<ExampleFile>();
            if (ex.TryGetProperty("files", out var fs) && fs.ValueKind == JsonValueKind.Array)
            {
                foreach (var f in fs.EnumerateArray())
                {
                    var name = Str(f, "file");
                    if (string.IsNullOrEmpty(name)) continue;
                    var full = Path.Combine(dir, name);
                    var kind = Str(f, "kind") ?? "";
                    var details = new List<string>();
                    var mode = Str(f, "suggestedMode");
                    if (!string.IsNullOrEmpty(mode))
                        details.Add(Loc.T("tools.ex.mode", Loc.Has("tools.ex.mode." + mode) ? Loc.T("tools.ex.mode." + mode) : mode));
                    if (f.TryGetProperty("parameters", out var ps) && ps.ValueKind == JsonValueKind.Object)
                    {
                        var args = ps.EnumerateObject().Select(p => "-" + p.Name + " " + (p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : p.Value.GetRawText())).ToList();
                        if (args.Count > 0) details.Add(Loc.T("tools.ex.parameters", string.Join(" ", args)));
                    }
                    bool exists = File.Exists(full);
                    if (!exists) details.Add(Loc.T("tools.ex.missing"));
                    files.Add(new ExampleFile(full, name, kind, KindLabel(kind), Text(f, "title", lang) ?? name, Text(f, "description", lang) ?? "",
                                              string.Join("   ·   ", details), exists));
                }
            }
            var readme = Path.Combine(dir, "README.md");
            var info = Loc.T("tools.ex.fileInfo", files.Count(f => f.Kind == "correct"), files.Count(f => f.Kind == "broken"), files.Count(f => f.Kind == "usage"));
            items.Add(new ExampleItem(Str(ex, "id") ?? folder, title, description, ToolUi.Shorten(description, 110), info,
                                      topics.Count > 0 ? Loc.T("tools.ex.topics", string.Join(", ", topics)) : "",
                                      files, File.Exists(readme) ? readme : null));
        }
        return items;
    }

    private static string KindLabel(string kind) => kind switch
    {
        "correct" => Loc.T("tools.ex.kind.correct"),
        "broken" => Loc.T("tools.ex.kind.broken"),
        "usage" => Loc.T("tools.ex.kind.usage"),
        _ => kind,
    };

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Localized text: either {"de": …, "en": …} or a plain string.</summary>
    private static string? Text(JsonElement e, string name, AppLanguage lang)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.String) return v.GetString();
        if (v.ValueKind != JsonValueKind.Object) return null;
        string? de = v.TryGetProperty("de", out var d) ? d.GetString() : null;
        string? en = v.TryGetProperty("en", out var n) ? n.GetString() : null;
        return lang == AppLanguage.English ? (string.IsNullOrEmpty(en) ? de : en) : (string.IsNullOrEmpty(de) ? en : de);
    }

    // ------------------------------------------------------------------ selection

    private void OnExampleSelected(object sender, SelectionChangedEventArgs e) => ShowExample(ExampleList.SelectedItem as ExampleItem);

    private void ShowExample(ExampleItem? item)
    {
        ExampleTitle.Text = item?.Title ?? "";
        ExampleDescription.Text = item?.Description ?? "";
        ExampleTopics.Text = item?.Topics ?? "";
        FileList.ItemsSource = item?.Files;
        FileList.SelectedIndex = item?.Files.Count > 0 ? 0 : -1;
        ReadmeButton.IsEnabled = item?.ReadmePath != null;
        ReadmeBox.Text = "";
        if (item?.ReadmePath != null)
        {
            try { ReadmeBox.Text = File.ReadAllText(item.ReadmePath); }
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

    private void UpdateOpenButton() => OpenButton.IsEnabled = FileList.SelectedItem is ExampleFile { Exists: true };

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

    private void OnOpenReadme(object sender, RoutedEventArgs e)
    {
        if (ExampleList.SelectedItem is ExampleItem { ReadmePath: { } readme })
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
