using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using PSDebugger.Core;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Searchable offline reference: knowledge base sections A–N with their topics, plus the command
/// help (knowledge base + command metadata). Nothing is executed.
/// </summary>
public partial class ReferenceWindow : ToolWindow
{
    private sealed record CommandRef(string Name);
    private sealed class CommandsGroup { public static readonly CommandsGroup Instance = new(); }

    private readonly Action<string>? _insert;
    private readonly Debouncer _searchDebounce;
    private KnowledgeBase? _kb;
    private bool _loaded;
    private string? _pendingQuery;
    private bool _suppressSearch;
    private object? _current;
    private string? _currentExample;

    public ReferenceWindow(Action<string>? insertIntoEditor = null)
    {
        InitializeComponent();
        _insert = insertIntoEditor;
        InsertButton.Visibility = _insert == null ? Visibility.Collapsed : Visibility.Visible;
        _searchDebounce = new Debouncer(220, () => ApplyFilter(SearchBox.Text, selectFirst: false));
        ShowMessage(Loc.T("tools.common.loading"));

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(OnLanguageChanged);
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => { Loc.LanguageChanged -= onLanguage; _searchDebounce.Stop(); };
        _ = LoadAsync();
    }

    /// <summary>
    /// Shows the best match for <paramref name="query"/>: a section letter (A–N), a topic id, a command
    /// name or alias (Get-Service, gci) or a search term. Can be called before the data is loaded.
    /// </summary>
    public void ShowQuery(string? query)
    {
        if (!_loaded) { _pendingQuery = query; return; }
        ApplyQuery(query);
    }

    // ------------------------------------------------------------------ loading

    private async Task LoadAsync()
    {
        try
        {
            _kb = await Task.Run(() =>
            {
                var kb = KnowledgeBase.Default;
                _ = CommandDatabase.Default; // warm up: command pages need the metadata
                return kb;
            });
        }
        catch (Exception ex)
        {
            ShowMessage(Loc.T("tools.ref.loadError", ex.Message));
            return;
        }
        _loaded = true;
        if (_kb.Sections.Count == 0 && _kb.Commands.Count == 0)
        {
            ShowMessage(Loc.T("tools.ref.empty", DataPaths.KnowledgeBaseDirectory));
            return;
        }
        if (_kb.LoadErrors.Count > 0)
        {
            StatusText.Text = Loc.T("tools.ref.loadWarnings", _kb.LoadErrors.Count);
            StatusText.ToolTip = string.Join("\n", _kb.LoadErrors);
        }
        ApplyQuery(_pendingQuery);
    }

    private void OnLanguageChanged()
    {
        if (!_loaded || _kb == null) return;
        var current = _current;
        ApplyFilter(SearchBox.Text, selectFirst: false);
        if (current != null && !SelectBy(tag => Equals(tag, current))) Show(current);
    }

    // ------------------------------------------------------------------ query / search

    private void ApplyQuery(string? query)
    {
        if (_kb == null) return;
        var q = (query ?? "").Trim();
        if (q.Length == 0)
        {
            SetSearch("");
            ApplyFilter("", selectFirst: true);
            return;
        }
        var section = _kb.Sections.FirstOrDefault(s => s.Id.Equals(q, StringComparison.OrdinalIgnoreCase));
        var topic = section == null ? _kb.GetTopic(q) : null;
        if (section != null || topic != null)
        {
            SetSearch("");
            ApplyFilter("", selectFirst: false);
            object target = (object?)section ?? topic!;
            if (!SelectBy(tag => ReferenceEquals(tag, target))) Show(target);
            return;
        }

        SetSearch(q);
        ApplyFilter(q, selectFirst: false);
        string? cmdName = null;
        try { cmdName = _kb.GetCommand(q)?.Name ?? (CommandDatabase.Default.Get(q) ?? CommandDatabase.Default.Get(q, CommandDatabase.V7))?.Name; }
        catch { /* metadata is optional */ }
        if (cmdName != null)
        {
            if (!SelectBy(tag => tag is CommandRef c && c.Name.Equals(cmdName, StringComparison.OrdinalIgnoreCase))) Show(new CommandRef(cmdName));
            return;
        }
        if (!SelectFirstLeaf()) ShowMessage(Loc.T("tools.ref.noResults", q));
    }

    private void SetSearch(string text)
    {
        _suppressSearch = true;
        SearchBox.Text = text;
        SearchBox.CaretIndex = text.Length;
        _suppressSearch = false;
        _searchDebounce.Stop();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSearch || !_loaded) return;
        _searchDebounce.Trigger();
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _searchDebounce.Stop();
            ApplyFilter(SearchBox.Text, selectFirst: true);
        }
        else if (e.Key == Key.Down)
        {
            e.Handled = true;
            if (Tree.SelectedItem is TreeViewItem sel) sel.Focus();
            else if (Tree.Items.Count > 0 && Tree.Items[0] is TreeViewItem first) first.Focus();
        }
    }

    private void ApplyFilter(string filter, bool selectFirst)
    {
        if (_kb == null) return;
        Tree.Items.Clear();
        filter = filter.Trim();
        if (filter.Length == 0)
        {
            BuildFullTree();
            ResultInfo.Text = Loc.T("tools.ref.countInfo", _kb.Topics.Count, _kb.Commands.Count);
        }
        else
        {
            var hits = _kb.Search(filter, 80);
            var commands = FindCommands(filter);
            if (hits.Count > 0)
            {
                var group = Node(Loc.T("tools.ref.topicsGroup", hits.Count), null, bold: true);
                foreach (var h in hits) group.Items.Add(TopicNode(h.Topic, withSection: true));
                group.IsExpanded = true;
                Tree.Items.Add(group);
            }
            if (commands.Count > 0)
            {
                var group = Node(Loc.T("tools.ref.commandsGroup", commands.Count), CommandsGroup.Instance, bold: true);
                foreach (var c in commands) group.Items.Add(c);
                group.IsExpanded = true;
                Tree.Items.Add(group);
            }
            ResultInfo.Text = hits.Count + commands.Count == 0
                ? Loc.T("tools.ref.noResults", filter)
                : Loc.T("tools.ref.resultInfo", hits.Count, commands.Count);
        }
        if (selectFirst) SelectFirstLeaf();
    }

    private void BuildFullTree()
    {
        var lang = Loc.Language;
        foreach (var s in _kb!.Sections)
        {
            var node = Node($"{s.Id}   {s.Title.Get(lang)}", s, bold: true);
            foreach (var t in s.Topics) node.Items.Add(TopicNode(t, withSection: false));
            Tree.Items.Add(node);
        }
        var cmds = Node(Loc.T("tools.ref.commandsGroup", _kb.Commands.Count), CommandsGroup.Instance, bold: true);
        foreach (var c in _kb.Commands.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)) cmds.Items.Add(CommandNode(c));
        Tree.Items.Add(cmds);
    }

    private List<TreeViewItem> FindCommands(string filter)
    {
        var terms = filter.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<(CommandHelp Cmd, int Score)>();
        foreach (var c in _kb!.Commands.Values)
        {
            int total = 0;
            bool all = true;
            foreach (var term in terms)
            {
                int s = 0;
                if (c.Name.Equals(term, StringComparison.OrdinalIgnoreCase) || c.Aliases.Any(a => a.Equals(term, StringComparison.OrdinalIgnoreCase))) s += 100;
                else if (c.Name.StartsWith(term, StringComparison.OrdinalIgnoreCase)) s += 50;
                else if (c.Name.Contains(term, StringComparison.OrdinalIgnoreCase)) s += 30;
                else if (c.Aliases.Any(a => a.StartsWith(term, StringComparison.OrdinalIgnoreCase))) s += 25;
                if (c.Summary.De.Contains(term, StringComparison.OrdinalIgnoreCase) || c.Summary.En.Contains(term, StringComparison.OrdinalIgnoreCase)) s += 5;
                if (s == 0) { all = false; break; }
                total += s;
            }
            if (all) scored.Add((c, total));
        }
        var result = scored.OrderByDescending(x => x.Score).ThenBy(x => x.Cmd.Name, StringComparer.OrdinalIgnoreCase)
                           .Take(60).Select(x => CommandNode(x.Cmd)).ToList();

        // commands that only exist in the metadata (no knowledge base entry): exact name or alias
        try
        {
            var meta = CommandDatabase.Default.Get(filter) ?? CommandDatabase.Default.Get(filter, CommandDatabase.V7);
            if (meta != null && !_kb.Commands.ContainsKey(meta.Name))
                result.Insert(0, Node(meta.Name, new CommandRef(meta.Name), meta.Synopsis));
        }
        catch { /* metadata is optional */ }
        return result;
    }

    // ------------------------------------------------------------------ tree helpers

    private static TreeViewItem Node(string text, object? tag, string? tip = null, bool bold = false)
    {
        var tb = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        if (bold) tb.FontWeight = FontWeights.SemiBold;
        var item = new TreeViewItem { Header = tb, Tag = tag };
        if (!string.IsNullOrWhiteSpace(tip)) item.ToolTip = tip;
        return item;
    }

    private static TreeViewItem TopicNode(KbTopic t, bool withSection)
    {
        var lang = Loc.Language;
        var title = t.Title.Get(lang);
        if (withSection && t.Section != null) title = t.Section.Id + " · " + title;
        return Node(title, t, t.Id + "\n" + ToolUi.Shorten(t.Definition.Get(lang), 200));
    }

    private static TreeViewItem CommandNode(CommandHelp c)
    {
        var label = c.Name + (c.Aliases.Count > 0 ? "   (" + string.Join(", ", c.Aliases.Take(3)) + ")" : "");
        return Node(label, new CommandRef(c.Name), ToolUi.Shorten(c.Summary.Get(Loc.Language), 200));
    }

    private bool SelectFirstLeaf()
    {
        foreach (var top in Tree.Items.OfType<TreeViewItem>())
        {
            var leaf = top.Items.OfType<TreeViewItem>().FirstOrDefault();
            if (leaf != null) { Select(leaf); return true; }
        }
        if (Tree.Items.Count > 0 && Tree.Items[0] is TreeViewItem only) { Select(only); return true; }
        return false;
    }

    private bool SelectBy(Func<object?, bool> match)
    {
        foreach (var top in Tree.Items.OfType<TreeViewItem>())
        {
            if (match(top.Tag)) { Select(top); return true; }
            foreach (var child in top.Items.OfType<TreeViewItem>())
                if (match(child.Tag)) { Select(child); return true; }
        }
        return false;
    }

    private void Select(TreeViewItem item)
    {
        if (item.Parent is TreeViewItem parent) parent.IsExpanded = true;
        item.IsSelected = true;
        Show(item.Tag);
        Dispatcher.InvokeAsync(() => item.BringIntoView(), DispatcherPriority.Loaded);
    }

    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem { Tag: { } tag } && !Equals(tag, _current)) Show(tag);
    }

    private void NavigateTo(object target)
    {
        if (SelectBy(tag => Equals(tag, target))) return;
        SetSearch("");
        ApplyFilter("", selectFirst: false);
        if (!SelectBy(tag => Equals(tag, target))) Show(target);
    }

    // ------------------------------------------------------------------ rendering

    private void Show(object? tag)
    {
        if (tag == null || _kb == null) return;
        _current = tag;
        _currentExample = null;
        var doc = Doc.Create();
        try
        {
            switch (tag)
            {
                case KbTopic t: RenderTopic(doc, t); break;
                case KbSection s: RenderSection(doc, s); break;
                case CommandRef c: RenderCommand(doc, c.Name); break;
                case CommandsGroup: RenderCommandsOverview(doc); break;
                default: return;
            }
        }
        catch (Exception ex)
        {
            doc = Doc.Create();
            Doc.Text(doc, Loc.T("tools.common.error", ex.Message));
        }
        Viewer.Document = doc;
        CopyButton.IsEnabled = _currentExample != null;
        InsertButton.IsEnabled = _currentExample != null && _insert != null;
        StatusText.Text = "";
    }

    private void ShowMessage(string text)
    {
        var doc = Doc.Create();
        Doc.Subtle(doc, text);
        Viewer.Document = doc;
        CopyButton.IsEnabled = InsertButton.IsEnabled = false;
    }

    private void RenderTopic(FlowDocument doc, KbTopic t)
    {
        var lang = Loc.Language;
        Doc.Heading(doc, t.Title.Get(lang));
        if (t.Section != null) Doc.Subtle(doc, Loc.T("tools.ref.sectionLine", t.Section.Id, t.Section.Title.Get(lang), t.Id));
        if (!string.IsNullOrWhiteSpace(t.Definition.Get(lang))) Doc.Text(doc, t.Definition.Get(lang));
        if (!string.IsNullOrWhiteSpace(t.Syntax))
        {
            Doc.Sub(doc, Loc.T("tools.ref.syntax"));
            Doc.Code(doc, t.Syntax);
        }
        if (t.Example != null && !string.IsNullOrWhiteSpace(t.Example.Code))
        {
            Doc.Sub(doc, Loc.T("tools.ref.example"));
            ExampleBlock(doc, t.Example.Code, t.Example.Explanation.Get(lang));
            _currentExample = t.Example.Code;
        }
        if (t.MoreExamples.Count > 0)
        {
            Doc.Sub(doc, Loc.T("tools.ref.moreExamples"));
            foreach (var e in t.MoreExamples) ExampleBlock(doc, e.Code, e.Explanation.Get(lang));
            _currentExample ??= t.MoreExamples.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.Code))?.Code;
        }
        if (t.Parameters.Count > 0)
        {
            Doc.Sub(doc, Loc.T("tools.ref.parameters"));
            foreach (var p in t.Parameters)
            {
                var para = Doc.Text(doc, "");
                para.Inlines.Clear();
                para.Inlines.Add(Doc.CodeRun(p.Name, bold: true));
                para.Inlines.Add(new Run("  –  " + p.Description.Get(lang)));
                para.Margin = new Thickness(0, 0, 0, 3);
            }
        }
        if (t.CommonMistakes.Count > 0)
        {
            Doc.Sub(doc, Loc.T("tools.ref.mistakes"));
            foreach (var m in t.CommonMistakes)
            {
                if (!string.IsNullOrWhiteSpace(m.Wrong))
                {
                    Doc.Label(doc, Loc.T("tools.ref.wrong"), "Diff.RemovedText");
                    Doc.Code(doc, m.Wrong);
                }
                if (!string.IsNullOrWhiteSpace(m.Right))
                {
                    Doc.Label(doc, Loc.T("tools.ref.right"), "Diff.AddedText");
                    Doc.Code(doc, m.Right);
                }
                if (!string.IsNullOrWhiteSpace(m.Explanation.Get(lang))) Doc.Text(doc, m.Explanation.Get(lang));
            }
        }
        if (!string.IsNullOrWhiteSpace(t.ExpectedBehavior.Get(lang)))
        {
            Doc.Sub(doc, Loc.T("tools.ref.expected"));
            Doc.Text(doc, t.ExpectedBehavior.Get(lang));
        }
        if (t.SchoolNote != null && !string.IsNullOrWhiteSpace(t.SchoolNote.Get(lang)))
            Doc.Note(doc, Loc.T("tools.ref.schoolNote", t.SchoolNote.Get(lang)), "Bg.Info");
        if (t.Exercises.Count > 0)
        {
            Doc.Sub(doc, Loc.T("tools.ref.exercises"));
            for (int i = 0; i < t.Exercises.Count; i++)
            {
                var ex = t.Exercises[i];
                Doc.Text(doc, Loc.T("tools.ref.exercise", i + 1, ex.Task.Get(lang)));
                if (ex.Solutions.Count == 0) continue;
                var panel = new StackPanel();
                foreach (var s in ex.Solutions)
                {
                    var box = new TextBox { Text = s.Code.Replace("\r", ""), IsReadOnly = true, Margin = new Thickness(0, 4, 0, 2) };
                    box.SetResourceReference(StyleProperty, "CodeBox");
                    panel.Children.Add(box);
                    var expl = s.Explanation.Get(lang);
                    if (!string.IsNullOrWhiteSpace(expl))
                    {
                        var tb = new TextBlock { Text = "→ " + expl, Margin = new Thickness(0, 0, 0, 4) };
                        tb.SetResourceReference(StyleProperty, "Subtle");
                        panel.Children.Add(tb);
                    }
                }
                var expander = new Expander { Header = Loc.T("tools.ref.showSolution"), Content = panel, Margin = new Thickness(0, 0, 0, 8) };
                doc.Blocks.Add(new BlockUIContainer(expander));
            }
        }
        if (t.Related.Count > 0)
        {
            var para = Doc.Text(doc, Loc.T("tools.ref.related") + " ");
            para.Margin = new Thickness(0, 12, 0, 0);
            bool first = true;
            foreach (var id in t.Related)
            {
                if (!first) para.Inlines.Add(new Run(", "));
                first = false;
                var related = _kb!.GetTopic(id);
                if (related == null) { para.Inlines.Add(new Run(id)); continue; }
                para.Inlines.Add(Doc.Link(related.Title.Get(lang), () => NavigateTo(related)));
            }
        }
    }

    private void ExampleBlock(FlowDocument doc, string code, string? explanation)
    {
        Doc.Code(doc, code);
        if (!string.IsNullOrWhiteSpace(explanation)) Doc.Text(doc, "→ " + explanation);
        var links = Doc.Text(doc, "");
        links.Margin = new Thickness(0, 0, 0, 10);
        links.FontSize = 12;
        if (_insert != null)
        {
            links.Inlines.Add(Doc.Link(Loc.T("tools.ref.insertThis"), () => { _insert(code); StatusText.Text = Loc.T("tools.common.inserted"); }));
            links.Inlines.Add(new Run("    "));
        }
        links.Inlines.Add(Doc.Link(Loc.T("tools.common.copy"), () => StatusText.Text = ToolUi.TryCopy(code) ? Loc.T("tools.common.copied") : Loc.T("tools.common.copyFailed")));
    }

    private void RenderSection(FlowDocument doc, KbSection s)
    {
        var lang = Loc.Language;
        Doc.Heading(doc, s.Id + "  –  " + s.Title.Get(lang));
        Doc.Subtle(doc, Loc.T("tools.ref.sectionInfo", s.Topics.Count));
        foreach (var t in s.Topics)
        {
            var para = Doc.Text(doc, "");
            para.Margin = new Thickness(0, 6, 0, 0);
            var link = Doc.Link(t.Title.Get(lang), () => NavigateTo(t));
            link.FontWeight = FontWeights.SemiBold;
            para.Inlines.Add(link);
            var def = ToolUi.Shorten(t.Definition.Get(lang), 220);
            if (def.Length > 0)
            {
                para.Inlines.Add(new LineBreak());
                var run = new Run(def);
                run.SetResourceReference(TextElement.ForegroundProperty, "Fg.Subtle");
                para.Inlines.Add(run);
            }
        }
    }

    private void RenderCommandsOverview(FlowDocument doc)
    {
        Doc.Heading(doc, Loc.T("tools.ref.commandsTitle"));
        Doc.Text(doc, Loc.T("tools.ref.commandsIntro", _kb!.Commands.Count));
    }

    private void RenderCommand(FlowDocument doc, string name)
    {
        var lang = Loc.Language;
        var text = ReferenceRenderer.Command(name);
        if (text.Length == 0)
        {
            Doc.Heading(doc, name);
            Doc.Text(doc, Loc.T("tools.ref.noEntry", name));
            return;
        }
        var lines = text.Replace("\r", "").Split('\n');
        Doc.Heading(doc, lines[0].Trim());
        var code = new List<string>();
        void FlushCode()
        {
            if (code.Count == 0) return;
            Doc.Code(doc, string.Join("\n", code));
            code.Clear();
        }
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith("    ", StringComparison.Ordinal)) { code.Add(line[4..]); continue; }
            FlushCode();
            if (line.Trim().Length == 0) continue;
            if (line.EndsWith(':') && !line.StartsWith(' ')) Doc.Sub(doc, line.TrimEnd(':'));
            else Doc.Text(doc, line);
        }
        FlushCode();

        var help = _kb!.GetCommand(name);
        var topic = help?.KbTopic != null ? _kb.GetTopic(help.KbTopic) : null;
        var realName = help?.Name ?? name;
        // example: from the linked topic, otherwise the first topic whose example uses the command
        var exampleTopic = topic?.Example != null ? topic
            : _kb.Topics.Values.FirstOrDefault(t => t.Example != null && t.Example.Code.Contains(realName, StringComparison.OrdinalIgnoreCase));
        if (exampleTopic?.Example != null)
        {
            Doc.Sub(doc, Loc.T("tools.ref.exampleFrom", exampleTopic.Title.Get(lang)));
            ExampleBlock(doc, exampleTopic.Example.Code, exampleTopic.Example.Explanation.Get(lang));
            _currentExample = exampleTopic.Example.Code;
        }
        if (topic != null)
        {
            var para = Doc.Text(doc, "");
            para.Inlines.Add(Doc.Link(Loc.T("tools.ref.openTopic", topic.Title.Get(lang)), () => NavigateTo(topic)));
        }
    }

    // ------------------------------------------------------------------ buttons

    private void OnInsertExample(object sender, RoutedEventArgs e)
    {
        if (_currentExample == null || _insert == null) return;
        _insert(_currentExample);
        StatusText.Text = Loc.T("tools.common.inserted");
    }

    private void OnCopyExample(object sender, RoutedEventArgs e)
    {
        if (_currentExample == null) return;
        StatusText.Text = ToolUi.TryCopy(_currentExample) ? Loc.T("tools.common.copied") : Loc.T("tools.common.copyFailed");
    }

    /// <summary>Small FlowDocument builder; every colour is a theme resource reference.</summary>
    private static class Doc
    {
        public static FlowDocument Create()
        {
            var doc = new FlowDocument { PagePadding = new Thickness(16, 12, 16, 12), FontSize = 13, TextAlignment = TextAlignment.Left, IsHyphenationEnabled = false };
            doc.SetResourceReference(FlowDocument.FontFamilyProperty, "UiFont");
            doc.SetResourceReference(FlowDocument.ForegroundProperty, "Fg.Default");
            doc.SetResourceReference(FlowDocument.BackgroundProperty, "Bg.Panel");
            return doc;
        }

        public static Paragraph Heading(FlowDocument d, string text)
        {
            var p = new Paragraph(new Run(text)) { FontSize = 19, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
            d.Blocks.Add(p);
            return p;
        }

        public static Paragraph Sub(FlowDocument d, string text)
        {
            var p = new Paragraph(new Run(text)) { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 4) };
            d.Blocks.Add(p);
            return p;
        }

        public static Paragraph Text(FlowDocument d, string text)
        {
            var p = new Paragraph { Margin = new Thickness(0, 0, 0, 6) };
            if (text.Length > 0) p.Inlines.Add(new Run(text));
            d.Blocks.Add(p);
            return p;
        }

        public static Paragraph Subtle(FlowDocument d, string text)
        {
            var p = Text(d, text);
            p.SetResourceReference(TextElement.ForegroundProperty, "Fg.Subtle");
            return p;
        }

        public static Paragraph Label(FlowDocument d, string text, string brushKey)
        {
            var p = new Paragraph(new Run(text)) { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) };
            p.SetResourceReference(TextElement.ForegroundProperty, brushKey);
            d.Blocks.Add(p);
            return p;
        }

        public static Paragraph Note(FlowDocument d, string text, string backgroundKey)
        {
            var p = new Paragraph(new Run(text)) { Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 10, 0, 6) };
            p.SetResourceReference(Block.BackgroundProperty, backgroundKey);
            d.Blocks.Add(p);
            return p;
        }

        public static Paragraph Code(FlowDocument d, string code)
        {
            var p = new Paragraph { Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 2, 0, 6), BorderThickness = new Thickness(1) };
            p.SetResourceReference(TextElement.FontFamilyProperty, "CodeFont");
            p.SetResourceReference(Block.BackgroundProperty, "Bg.PanelAlt");
            p.SetResourceReference(Block.BorderBrushProperty, "Border.Default");
            var lines = code.Replace("\r", "").TrimEnd('\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) p.Inlines.Add(new LineBreak());
                p.Inlines.Add(new Run(lines[i]));
            }
            d.Blocks.Add(p);
            return p;
        }

        public static Run CodeRun(string text, bool bold = false)
        {
            var r = new Run(text);
            r.SetResourceReference(TextElement.FontFamilyProperty, "CodeFont");
            if (bold) r.FontWeight = FontWeights.SemiBold;
            return r;
        }

        public static Hyperlink Link(string text, Action onClick)
        {
            var h = new Hyperlink(new Run(text)) { Cursor = Cursors.Hand };
            h.SetResourceReference(TextElement.ForegroundProperty, "Accent");
            h.Click += (_, _) => onClick();
            return h;
        }
    }
}

/// <summary>Small helpers shared by the tool windows.</summary>
internal static class ToolUi
{
    /// <summary>Copies text to the clipboard; retries briefly because another program may hold it open.</summary>
    public static bool TryCopy(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (int i = 0; i < 4; i++)
        {
            try { Clipboard.SetText(text); return true; }
            catch (COMException) { Thread.Sleep(40); }
            catch (ExternalException) { Thread.Sleep(40); }
        }
        return false;
    }

    /// <summary>Reads text from the clipboard (null if there is none or it is locked).</summary>
    public static string? TryPaste()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch (ExternalException) { return null; }
    }

    public static string Shorten(string? text, int max)
    {
        if (string.IsNullOrEmpty(text)) return "";
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";
    }
}

/// <summary>Runs an action once after input has been quiet for a moment (live previews).</summary>
internal sealed class Debouncer
{
    private readonly DispatcherTimer _timer;
    private readonly Action _action;

    public Debouncer(int milliseconds, Action action)
    {
        _action = action;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        _timer.Tick += (_, _) => { _timer.Stop(); _action(); };
    }

    public void Trigger() { _timer.Stop(); _timer.Start(); }

    public void Stop() => _timer.Stop();

    /// <summary>Runs the pending action now (if any is pending, or always when <paramref name="force"/>).</summary>
    public void Flush(bool force = false)
    {
        if (_timer.IsEnabled || force) { _timer.Stop(); _action(); }
    }
}
