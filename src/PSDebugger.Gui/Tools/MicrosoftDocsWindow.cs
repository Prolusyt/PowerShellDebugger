using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// The complete Microsoft PowerShell documentation (learn.microsoft.com/powershell), offline:
/// cmdlet reference and about_ topics for Windows PowerShell 5.1 / PowerShell 7.4 / 7.6 and the
/// "Learn" articles, with table of contents, search, links between pages and back/forward.
/// Nothing is executed or downloaded; links to the internet open only after a question.
/// </summary>
public sealed class MicrosoftDocsWindow : ToolWindow
{
    private sealed record NodeTag(string? DocId, string? Module, string? Href);

    private readonly Action<string>? _insert;
    private readonly ComboBox _version;
    private readonly TextBox _search;
    private readonly CheckBox _fullText;
    private readonly TreeView _tree;
    private readonly ListBox _results;
    private readonly FlowDocumentScrollViewer _viewer;
    private readonly TextBlock _path;
    private readonly TextBlock _status;
    private readonly Button _back, _forward, _online;
    private readonly Debouncer _searchDebounce;
    private readonly MarkdownFlowRenderer _renderer = new();
    private readonly List<(string Id, string? Anchor)> _history = new();
    private int _historyIndex = -1;
    private MicrosoftDocs? _docs;
    private string? _pending;
    private string? _pendingAnchor;
    private bool _suppressVersionChange;

    public MicrosoftDocsWindow(Action<string>? insertIntoEditor = null, string? initial = null, string? anchor = null)
    {
        _insert = insertIntoEditor;
        _pending = initial;
        _pendingAnchor = anchor;
        Title = Loc.T("tools.msdocs.title");
        Width = 1180;
        Height = 780;

        _renderer.AlertTitle = AlertTitle;
        _renderer.CopyLabel = Loc.T("tools.common.copy");
        _renderer.InsertLabel = Loc.T("tools.msdocs.insert");
        _renderer.ImageLabel = Loc.T("tools.msdocs.image");
        _renderer.CopyCode = code => { try { Clipboard.SetText(code); _status!.Text = Loc.T("tools.common.copied"); } catch { _status!.Text = Loc.T("tools.common.copyFailed"); } };
        if (_insert != null) _renderer.InsertCode = code => { _insert(code); _status!.Text = Loc.T("tools.common.inserted"); };
        _renderer.LinkClicked += OnLink;

        var root = new DockPanel { Margin = new Thickness(8) };

        // --- top: version, search
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var versionLabel = new TextBlock { Text = Loc.T("tools.msdocs.version"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        _version = new ComboBox { Width = 190, Margin = new Thickness(0, 0, 10, 0) };
        _version.SelectionChanged += (_, _) => OnVersionChanged();
        _fullText = new CheckBox { Content = Loc.T("tools.msdocs.fullText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), ToolTip = Loc.T("tools.msdocs.fullTextTip") };
        _fullText.Checked += (_, _) => _searchDebounce!.Trigger();
        _fullText.Unchecked += (_, _) => _searchDebounce!.Trigger();
        _search = new TextBox { ToolTip = Loc.T("tools.msdocs.searchTip"), FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center };
        _search.TextChanged += (_, _) => _searchDebounce!.Trigger();
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { _searchDebounce!.Flush(force: true); if (_results!.Items.Count > 0) { _results.SelectedIndex = 0; OpenSelectedResult(); } e.Handled = true; }
            else if (e.Key == Key.Down && _results!.Items.Count > 0) { _results.SelectedIndex = 0; _results.Focus(); e.Handled = true; }
        };
        DockPanel.SetDock(versionLabel, Dock.Left); top.Children.Add(versionLabel);
        DockPanel.SetDock(_version, Dock.Left); top.Children.Add(_version);
        DockPanel.SetDock(_fullText, Dock.Right); top.Children.Add(_fullText);
        top.Children.Add(_search);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        // --- bottom: source / licence (CC BY 4.0 requires the attribution)
        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), FontSize = 12 };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(_status);

        // --- left: table of contents or search results
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330), MinWidth = 180 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 300 });
        var left = new Grid();
        _tree = new TreeView();
        _tree.SelectedItemChanged += (_, _) => { if (_tree.SelectedItem is TreeViewItem { Tag: NodeTag { DocId: { } id } }) Navigate(id, null); };
        _results = new ListBox { Visibility = Visibility.Collapsed };
        _results.MouseDoubleClick += (_, _) => OpenSelectedResult();
        _results.SelectionChanged += (_, _) => { if (_results.IsKeyboardFocusWithin || _results.IsMouseOver) OpenSelectedResult(); };
        _results.KeyDown += (_, e) => { if (e.Key == Key.Enter) { OpenSelectedResult(); e.Handled = true; } };
        left.Children.Add(_tree);
        left.Children.Add(_results);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);
        var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = System.Windows.Media.Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        grid.Children.Add(splitter);

        // --- right: navigation bar + page
        var right = new DockPanel();
        var nav = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        _back = NavButton("", Loc.T("tools.msdocs.back"), () => GoHistory(-1));
        _forward = NavButton("", Loc.T("tools.msdocs.forward"), () => GoHistory(+1));
        _online = new Button { Content = Loc.T("tools.msdocs.online"), Padding = new Thickness(8, 2, 8, 2), ToolTip = Loc.T("tools.msdocs.onlineTip") };
        _online.Click += (_, _) => { if (CurrentDoc is { } d && _docs != null) OpenExternal(_docs.OnlineUrl(d)); };
        DockPanel.SetDock(_back, Dock.Left); nav.Children.Add(_back);
        DockPanel.SetDock(_forward, Dock.Left); nav.Children.Add(_forward);
        DockPanel.SetDock(_online, Dock.Right); nav.Children.Add(_online);
        _path = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _path.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        nav.Children.Add(_path);
        DockPanel.SetDock(nav, Dock.Top);
        right.Children.Add(nav);
        _viewer = new FlowDocumentScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsToolBarVisible = false, Zoom = 100 };
        _viewer.SetResourceReference(BorderBrushProperty, "Border.Default");
        _viewer.BorderThickness = new Thickness(1);
        right.Children.Add(_viewer);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        root.Children.Add(grid);
        Content = root;

        _searchDebounce = new Debouncer(250, ApplySearch);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt) { GoHistory(-1); e.Handled = true; }
            else if (e.Key == Key.Right && Keyboard.Modifiers == ModifierKeys.Alt) { GoHistory(+1); e.Handled = true; }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { _search.Focus(); _search.SelectAll(); e.Handled = true; }
        };
        Closed += (_, _) => _searchDebounce.Stop();
        UpdateNav();
        ShowMessage(Loc.T("tools.common.loading"));
        Ready = LoadAsync();
    }

    // ------------------------------------------------------------------ public (also used by the self-test)

    /// <summary>Completes when the documentation pack has been loaded (or failed to load).</summary>
    public Task Ready { get; }
    public MsDoc? CurrentDoc => _historyIndex >= 0 && _docs != null ? _docs.Get(_history[_historyIndex].Id) : null;
    public bool IsReady => _docs != null;
    public int ResultCount => _results.Items.Count;
    public int RenderedCodeBlocks => _renderer.CodeBlockCount;
    public int RenderedLinks => _renderer.LinkCount;
    public string? SelectedVersion => (_version.SelectedItem as ComboBoxItem)?.Tag as string;

    /// <summary>Opens a command (Get-Service, gsv), an about_ topic or a page id; anything else is searched.</summary>
    public void ShowQuery(string? query, string? anchor = null)
    {
        if (_docs == null) { _pending = query; _pendingAnchor = anchor; return; }
        query = (query ?? "").Trim();
        if (query.Length == 0) return;
        var page = _docs.Get(query) ?? _docs.FindCommand(query, SelectedVersion);
        if (page == null && CommandDatabase.Default.ResolveAlias(query) is { } full) page = _docs.FindCommand(full, SelectedVersion);
        if (page != null) { SetSearch(""); Navigate(page.Id, anchor); return; }
        SetSearch(query);
    }

    public void SetSearch(string text) { _search.Text = text; _searchDebounce.Flush(force: true); }

    public void SetVersion(string version)
    {
        foreach (ComboBoxItem item in _version.Items)
            if (Equals(item.Tag, version)) { _version.SelectedItem = item; return; }
    }

    /// <summary>Follows a link as if it had been clicked (internal pages only; returns false for external links).</summary>
    public bool FollowLink(string href)
    {
        if (_docs == null) return false;
        var target = _docs.ResolveLink(CurrentDoc, href, out var anchor);
        if (target == null) return false;
        Navigate(target.Id, anchor);
        return true;
    }

    // ------------------------------------------------------------------ loading

    private async Task LoadAsync()
    {
        MicrosoftDocs? docs;
        string? error;
        try
        {
            (docs, error) = await Task.Run(() => (MicrosoftDocs.Default, MicrosoftDocs.DefaultError));
        }
        catch (Exception ex) { docs = null; error = ex.Message; }
        if (docs == null) { ShowMessage(Loc.T("tools.msdocs.missing", error ?? "")); return; }
        _docs = docs;
        _status.Text = Loc.T("tools.msdocs.source", docs.Date, docs.ShortCommit, docs.Docs.Count);
        _status.ToolTip = docs.License + "\n" + docs.Source;

        _suppressVersionChange = true;
        foreach (var v in docs.Versions)
        {
            var label = v.StartsWith("5") ? "Windows PowerShell " + v : "PowerShell " + v;
            _version.Items.Add(new ComboBoxItem { Content = label, Tag = v });
        }
        var preferred = App.Settings.PreferredEngine == PSDebugger.Core.Execution.EngineKind.PowerShell7 ? docs.Versions.LastOrDefault() : MicrosoftDocs.PreferredVersion;
        SetVersion(preferred ?? docs.Versions[0]);
        if (_version.SelectedIndex < 0) _version.SelectedIndex = 0;
        _suppressVersionChange = false;
        BuildTree();

        var pending = _pending;
        _pending = null;
        if (!string.IsNullOrWhiteSpace(pending)) ShowQuery(pending, _pendingAnchor);
        else if (docs.Get("docs-conceptual/overview") is { } start) Navigate(start.Id, null);
    }

    private void ShowMessage(string text)
    {
        var doc = new FlowDocument(new Paragraph(new Run(text))) { PagePadding = new Thickness(18) };
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Fg.Default");
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "Bg.Panel");
        _viewer.Document = doc;
    }

    // ------------------------------------------------------------------ tree

    private void BuildTree()
    {
        if (_docs == null) return;
        var version = SelectedVersion ?? MicrosoftDocs.PreferredVersion;
        _tree.Items.Clear();

        var learn = Node(Loc.T("tools.msdocs.learn"), null);
        foreach (var item in _docs.Toc) learn.Items.Add(TocNode(item));
        learn.IsExpanded = true;
        _tree.Items.Add(learn);

        var modules = Node(Loc.T("tools.msdocs.commands", version), null);
        foreach (var module in _docs.Modules(version))
        {
            var m = Node(module, new NodeTag(null, module, null));
            m.Items.Add(new TreeViewItem()); // filled when expanded
            m.Expanded += (_, _) => FillModule(m, version, module);
            modules.Items.Add(m);
        }
        _tree.Items.Add(modules);

        var about = Node(Loc.T("tools.msdocs.about", version), null);
        about.Items.Add(new TreeViewItem());
        about.Expanded += (_, _) =>
        {
            if (about.Items.Count == 1 && about.Items[0] is TreeViewItem { Header: null })
            {
                about.Items.Clear();
                foreach (var d in _docs.Docs.Where(d => d.Version == version && d.IsAbout).OrderBy(d => d.Title, StringComparer.OrdinalIgnoreCase))
                    about.Items.Add(Node(d.Title, new NodeTag(d.Id, null, null), d.Description));
            }
        };
        _tree.Items.Add(about);
    }

    private void FillModule(TreeViewItem node, string version, string module)
    {
        if (_docs == null || !(node.Items.Count == 1 && node.Items[0] is TreeViewItem { Header: null })) return;
        node.Items.Clear();
        var docs = _docs.InModule(version, module).ToList();
        if (docs.FirstOrDefault(d => d.Kind == "module") is { } overview) node.Items.Add(Node(Loc.T("tools.msdocs.moduleOverview"), new NodeTag(overview.Id, null, null)));
        foreach (var d in docs.Where(d => d.IsCommand).OrderBy(d => d.Title, StringComparer.OrdinalIgnoreCase))
            node.Items.Add(Node(d.Title, new NodeTag(d.Id, null, null), d.Description));
        var abouts = docs.Where(d => d.IsAbout).OrderBy(d => d.Title, StringComparer.OrdinalIgnoreCase).ToList();
        if (abouts.Count > 0)
        {
            var a = Node(Loc.T("tools.msdocs.aboutShort"), null);
            foreach (var d in abouts) a.Items.Add(Node(d.Title, new NodeTag(d.Id, null, null), d.Description));
            node.Items.Add(a);
        }
    }

    private TreeViewItem TocNode(MsTocItem item)
    {
        var node = Node(item.Title, item.Id != null || item.Href != null ? new NodeTag(item.Id, null, item.Href) : null,
            item.Id != null ? _docs?.Get(item.Id)?.Description : item.Href);
        foreach (var child in item.Children) node.Items.Add(TocNode(child));
        return node;
    }

    private static TreeViewItem Node(string header, NodeTag? tag, string? tip = null) =>
        new() { Header = header, Tag = tag, ToolTip = string.IsNullOrEmpty(tip) ? null : tip };

    // ------------------------------------------------------------------ search

    private void ApplySearch()
    {
        if (_docs == null) return;
        var q = _search.Text.Trim();
        if (q.Length == 0)
        {
            _results.Visibility = Visibility.Collapsed;
            _tree.Visibility = Visibility.Visible;
            _results.ItemsSource = null;
            return;
        }
        var hits = _docs.Search(q, SelectedVersion, _fullText.IsChecked == true, 300);
        _results.ItemsSource = hits.Select(h => new ListBoxItem
        {
            Content = h.Doc.IsArticle ? h.Doc.Title : $"{h.Doc.Title}   ({h.Doc.Module})",
            Tag = h.Doc.Id,
            ToolTip = h.Doc.Description.Length > 0 ? h.Doc.Description : null,
            FontWeight = h.Rank == 0 ? FontWeights.SemiBold : FontWeights.Normal,
        }).ToList();
        _tree.Visibility = Visibility.Collapsed;
        _results.Visibility = Visibility.Visible;
        _status.Text = hits.Count == 0 ? Loc.T("tools.msdocs.noHits", q) + (_fullText.IsChecked == true ? "" : " " + Loc.T("tools.msdocs.tryFullText")) : Loc.T("tools.msdocs.hits", hits.Count);
    }

    private void OpenSelectedResult()
    {
        if (_results.SelectedItem is ListBoxItem { Tag: string id }) Navigate(id, null);
    }

    // ------------------------------------------------------------------ navigation

    private void OnVersionChanged()
    {
        if (_suppressVersionChange || _docs == null) return;
        BuildTree();
        if (_search.Text.Trim().Length > 0) _searchDebounce.Flush(force: true);
        // the same command / topic in the other version
        if (CurrentDoc is { Version.Length: > 0 } cur && SelectedVersion is { } v && cur.Version != v)
        {
            var same = _docs.Docs.FirstOrDefault(d => d.Version == v && d.Kind == cur.Kind && d.Title.Equals(cur.Title, StringComparison.OrdinalIgnoreCase));
            if (same != null) Navigate(same.Id, null);
            else _status.Text = Loc.T("tools.msdocs.notInVersion", cur.Title, v);
        }
    }

    private void Navigate(string id, string? anchor, bool addToHistory = true)
    {
        if (_docs?.Get(id) is not { } doc) return;
        if (addToHistory)
        {
            if (_historyIndex >= 0 && _history[_historyIndex].Id.Equals(id, StringComparison.OrdinalIgnoreCase) && anchor == null) { UpdateNav(); return; }
            if (_historyIndex < _history.Count - 1) _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
            _history.Add((doc.Id, anchor));
            _historyIndex = _history.Count - 1;
        }
        string markdown;
        try { markdown = _docs.ReadMarkdown(doc); }
        catch (Exception ex) { ShowMessage(Loc.T("tools.common.error", ex.Message)); return; }
        _viewer.Document = _renderer.Render(markdown);
        _path.Text = doc.IsArticle ? Loc.T("tools.msdocs.article") + " › " + doc.Title
            : (doc.Version.StartsWith("5") ? "Windows PowerShell " : "PowerShell ") + doc.Version + " › " + doc.Module + " › " + doc.Title;
        if (doc.Version.Length > 0 && doc.Version != SelectedVersion)
        {
            _suppressVersionChange = true;
            SetVersion(doc.Version);
            _suppressVersionChange = false;
            BuildTree();
        }
        UpdateNav();
        Dispatcher.InvokeAsync(() =>
        {
            if (anchor != null && _renderer.Anchors.TryGetValue(anchor, out var target)) target.BringIntoView();
            else ScrollToTop();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ScrollToTop()
    {
        if (_viewer.Document?.Blocks.FirstBlock is { } first) first.BringIntoView();
    }

    private void GoHistory(int delta)
    {
        int next = _historyIndex + delta;
        if (next < 0 || next >= _history.Count) return;
        _historyIndex = next;
        Navigate(_history[next].Id, _history[next].Anchor, addToHistory: false);
    }

    private void UpdateNav()
    {
        _back.IsEnabled = _historyIndex > 0;
        _forward.IsEnabled = _historyIndex >= 0 && _historyIndex < _history.Count - 1;
        _online.IsEnabled = CurrentDoc != null;
    }

    private void OnLink(string href)
    {
        if (_docs == null) return;
        var target = _docs.ResolveLink(CurrentDoc, href, out var anchor);
        if (target != null)
        {
            if (CurrentDoc is { } cur && target.Id == cur.Id && anchor != null && _renderer.Anchors.TryGetValue(anchor, out var p)) { p.BringIntoView(); return; }
            Navigate(target.Id, anchor);
            return;
        }
        if (MicrosoftDocs.ExternalUrl(href) is { } url) OpenExternal(url);
        else _status.Text = Loc.T("tools.msdocs.linkNotOffline", href);
    }

    /// <summary>Internet links open in the browser only after asking (the program itself stays offline).</summary>
    private void OpenExternal(string url)
    {
        var answer = MessageBox.Show(this, Loc.T("tools.msdocs.openExternal", url), Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { _status.Text = Loc.T("tools.common.error", ex.Message); }
    }

    private static Button NavButton(string glyph, string tip, Action click)
    {
        var tb = new TextBlock { Text = glyph };
        tb.SetResourceReference(StyleProperty, "Glyph");
        var b = new Button { Content = tb, ToolTip = tip, Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(6, 2, 6, 2) };
        b.Click += (_, _) => click();
        return b;
    }

    private static string AlertTitle(string kind) => kind switch
    {
        "NOTE" => Loc.T("tools.msdocs.note"),
        "TIP" => Loc.T("tools.msdocs.tip"),
        "IMPORTANT" => Loc.T("tools.msdocs.important"),
        "WARNING" => Loc.T("tools.msdocs.warning"),
        "CAUTION" => Loc.T("tools.msdocs.caution"),
        _ => kind,
    };
}
