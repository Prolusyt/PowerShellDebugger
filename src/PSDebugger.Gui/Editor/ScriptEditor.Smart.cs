using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Editing;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Gui.Editor;

/// <summary>
/// IntelliJ-style suggestions while typing: commands after "| ", the parameters of a command that are
/// still free, the allowed values of a parameter, the properties of the objects in the pipeline
/// (Get-Service | select ▮ → Name, Status …) and members after "$_."; plus the quick documentation
/// popup (Ctrl+Q / hover over a command): synopsis, syntax, examples with "Insert" and a button to the
/// complete Microsoft documentation. Inserting text is the only action; nothing is run.
/// </summary>
public sealed partial class ScriptEditor
{
    private Popup? _quickDoc;
    private bool _quickDocFromHover;
    private (int start, int end) _quickDocSegment;
    private readonly DispatcherTimer _quickDocCloseTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    /// <summary>Show suggestions automatically while typing (default on).</summary>
    public bool AutoSuggest { get; set; } = true;

    /// <summary>Open the complete Microsoft documentation: (command or topic, anchor such as "examples").</summary>
    public event Action<string, string?>? DocsRequested;

    /// <summary>Number of entries of the last suggestion list (self-test).</summary>
    public int LastSuggestionCount { get; private set; }
    public SuggestKind LastSuggestionKind { get; private set; }
    public IReadOnlyList<string> LastSuggestionTexts { get; private set; } = Array.Empty<string>();
    public bool IsCompletionOpen => SuggestOpen;
    /// <summary>The entry Tab would insert right now (for the self-test).</summary>
    public string? SelectedSuggestionText => SuggestOpen ? _suggest!.Selected?.Text : null;
    public bool IsQuickDocOpen => _quickDoc?.IsOpen == true;
    /// <summary>Closes the suggestion list (self-test and command use).</summary>
    public void CloseCompletion() => _suggest?.Close();

    /// <summary>Keys while the suggestion list is open: Tab inserts, ↑/↓/Page choose, Esc closes. Everything
    /// else (letters, Enter, arrows left/right …) goes to the editor as usual. true = handled.</summary>
    private bool HandleSuggestionKey(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        if (mods != ModifierKeys.None) return false;
        switch (e.Key)
        {
            case Key.Tab: return _suggest!.Accept();
            case Key.Down: _suggest!.Move(+1); return true;
            case Key.Up: _suggest!.Move(-1); return true;
            case Key.PageDown: _suggest!.Move(+8); return true;
            case Key.PageUp: _suggest!.Move(-8); return true;
            case Key.Escape: CloseCompletion(); return true;
            case Key.Enter: CloseCompletion(); return false;   // a normal new line
            default: return false;
        }
    }

    private void OpenSuggestions(int start, IEnumerable<ICompletionData> items, bool automatic, ICompletionData? preselect = null)
    {
        if (_suggest == null)
        {
            _suggest = new SuggestionPopup(this);
            TextArea.Caret.PositionChanged += (_, _) => { if (SuggestOpen) _suggest.Refilter(); };
            TextArea.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (SuggestOpen && !TextArea.IsKeyboardFocusWithin) CloseCompletion();
            }, DispatcherPriority.Background);
            TextArea.TextView.ScrollOffsetChanged += (_, _) => _suggest?.Reposition();
            TextArea.DocumentChanged += (_, _) => CloseCompletion();
        }
        _suggest.Open(start, items, automatic, preselect);
    }

    private void InitSmart()
    {
        _quickDocCloseTimer.Tick += (_, _) =>
        {
            _quickDocCloseTimer.Stop();
            if (_quickDoc?.Child is FrameworkElement el && el.IsMouseOver) return;
            CloseQuickDoc();
        };
        TextChanged += (_, _) => CloseQuickDoc();
        TextArea.Caret.PositionChanged += (_, _) => { if (!_quickDocFromHover) CloseQuickDoc(); };
        Loaded += (_, _) => { if (Window.GetWindow(this) is { } w) { w.Deactivated -= OnOwnerDeactivated; w.Deactivated += OnOwnerDeactivated; } };
        PreviewMouseMove += (_, e) =>
        {
            if (!_quickDocFromHover || _quickDoc == null) return;
            var pos = GetPositionFromPoint(e.GetPosition(this));
            int offset = pos != null ? Document.GetOffset(pos.Value.Location) : -1;
            if (offset >= _quickDocSegment.start && offset <= _quickDocSegment.end) _quickDocCloseTimer.Stop();
            else if (!_quickDocCloseTimer.IsEnabled) _quickDocCloseTimer.Start();
        };
        MouseLeave += (_, _) => { if (_quickDocFromHover && _quickDoc != null) _quickDocCloseTimer.Start(); };
    }

    // ================================================================== suggestions

    /// <summary>Called after a character was typed: opens the suggestions when they help.</summary>
    private void AutoTrigger(char c)
    {
        if (!AutoSuggest || SuggestOpen || IsReadOnly) return;
        // only at the end of the line or before whitespace / closing brackets (not in the middle of a word)
        int caret = CaretOffset;
        char next = caret < Document.TextLength ? Document.GetCharAt(caret) : '\n';
        if (!(char.IsWhiteSpace(next) || next is ')' or '}' or ']' or '|' or ';' or ',')) return;
        if (c == ' ' || c == '.' || c == '-' || c == '$' || c == ',' || c == ':' || char.IsLetter(c)) ShowCompletion(automatic: true);
    }

    public void ShowCompletion(bool automatic)
    {
        SuggestContext ctx;
        try { ctx = SmartCompletion.Analyze(Document.Text, CaretOffset); }
        catch { return; }
        if (ctx.Kind == SuggestKind.None) return;
        var typed = ctx.Typed;
        if (automatic)
        {
            // keep it calm: commands from 2 letters on (or right after "| "), variables from 2 characters
            if (ctx.Kind == SuggestKind.Command && typed.Length < 2 && !AfterPipe(ctx.ReplaceStart)) return;
            if (ctx.Kind == SuggestKind.TypeName && typed.Length < 1) return;
            if (ctx.Kind == SuggestKind.Variable && typed.Length < 1) return;
            if (ctx.Kind == SuggestKind.Member && ctx.ValueList.Count == 0) return;
        }

        var items = new List<CompletionItem>();
        try { items = BuildItems(ctx, automatic); }
        catch { return; }
        // while typing only entries that start with what was typed (Ctrl+Space also finds parts of a name),
        // so a normal word never pulls up unrelated entries such as -OutBuffer
        items = items.Where(i => i.Instead != null || typed.Length == 0 || i.Text.StartsWith(typed, StringComparison.OrdinalIgnoreCase)
                                 || (!automatic && ctx.Kind is SuggestKind.Member or SuggestKind.StaticMember or SuggestKind.Argument or SuggestKind.ParameterValue && i.Text.Contains(typed, StringComparison.OrdinalIgnoreCase))).ToList();
        var templates = ctx.Kind == SuggestKind.Command && typed.Length > 0
            ? LiveTemplates.All.Where(t => t.Abbreviation.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList()
            : new List<LiveTemplate>();
        if (items.All(i => i.Instead != null) && templates.Count == 0) return;
        if (automatic && ctx.Kind is SuggestKind.Argument or SuggestKind.ParameterValue && items.Count(i => i.Instead == null) == 0) return;
        // a bare "$" only opens the list when the script has variables of its own (they come first)
        if (automatic && ctx.Kind == SuggestKind.Variable && typed == "$" && !items.Any(i => i.Priority >= 2)) return;

        var ordered = items.Where(i => i.Instead != null)
            .Concat(items.Where(i => i.Instead == null).OrderByDescending(i => i.Priority).ThenBy(i => i.Text, StringComparer.OrdinalIgnoreCase))
            .Take(500).ToList();
        var data = ordered.Cast<ICompletionData>().Concat(templates.Select(t => new TemplateCompletionItem(this, t))).ToList();
        LastSuggestionKind = ctx.Kind;
        LastSuggestionCount = data.Count;
        LastSuggestionTexts = ordered.Select(i => i.Text).ToList();
        OpenSuggestions(ctx.ReplaceStart, data, automatic);
    }

    private bool AfterPipe(int start)
    {
        int i = start - 1;
        while (i >= 0 && Document.GetCharAt(i) is ' ' or '\t') i--;
        return i >= 0 && Document.GetCharAt(i) == '|';
    }

    private List<CompletionItem> BuildItems(SuggestContext ctx, bool automatic = false)
    {
        var db = CommandDatabase.Default;
        var items = new List<CompletionItem>();
        string docHint = "\n\n" + Loc.T("ide.suggest.docHint");
        switch (ctx.Kind)
        {
            case SuggestKind.Command:
            {
                bool afterPipe = AfterPipe(ctx.ReplaceStart);
                var pipelineFirst = new HashSet<string>(SmartCompletion.PipelineCommands, StringComparer.OrdinalIgnoreCase);
                foreach (var i in CompletionProvider.Commands(db))
                {
                    var target = db.ResolveAlias(i.Text) ?? db.ResolveAlias(i.Text, CommandDatabase.V7) ?? i.Text;
                    double prio = i.Priority + (afterPipe && pipelineFirst.Contains(i.Text) ? 3 + (SmartCompletion.PipelineCommands.Length - Array.IndexOf(SmartCompletion.PipelineCommands, i.Text)) / 100.0 : 0);
                    items.Add(new CompletionItem(i.Text, (i.Description as string) + docHint, prio, i.InsertText, i.Content as string) { DocCommand = target });
                }
                break;
            }
            case SuggestKind.Parameter:
            {
                if (ctx.Command == null) break;
                items.Add(DocItem(ctx.Command));
                // only what this command can still take at this point (see ParameterSuggestions)
                foreach (var ps in CommandParameters(db, ctx, automatic)) items.Add(ParameterItem(ps, ctx.Command));
                break;
            }
            case SuggestKind.ParameterValue:
            case SuggestKind.Argument:
            {
                if (ctx.Command == null) break;
                items.Add(DocItem(ctx.Command));
                foreach (var v in ctx.ValueList.DistinctBy(v => v.Text, StringComparer.OrdinalIgnoreCase))
                    items.Add(ValueItem(v, ctx));
                // the parameters as well only on request (Ctrl+Space): while typing a value they only get in the way
                if (ctx.Kind == SuggestKind.Argument && !automatic)
                {
                    foreach (var ps in CommandParameters(db, ctx, automatic).Where(x => x.Alias == null))
                    {
                        var item = ParameterItem(ps, ctx.Command);
                        items.Add(new CompletionItem(item.Text, item.Description as string, item.Priority - 5, item.InsertText, item.Content as string)
                            { DocCommand = item.DocCommand, AfterInsert = item.AfterInsert });
                    }
                }
                break;
            }
            case SuggestKind.Member:
                foreach (var v in ctx.ValueList.DistinctBy(v => v.Text + v.Kind))
                {
                    bool method = v.Kind == "method";
                    var desc = (method ? Loc.T("ide.suggest.method", v.Detail ?? "") : Loc.T("ide.suggest.property", v.Detail ?? ""));
                    if (DotNetTypes.MemberHelp(v.Detail, v.Text) is { } help) desc += "\n" + help;   // e.g. $zufall.Next: upper limit not included
                    items.Add(new CompletionItem(v.Text, desc, method ? 0 : 1, insert: method ? v.Text + "(" : v.Text, display: method ? v.Text + "()" : v.Text));
                }
                break;
            case SuggestKind.StaticMember:
                foreach (var v in ctx.ValueList)
                {
                    bool method = v.Kind == "method";
                    items.Add(new CompletionItem(v.Text, v.Detail, method ? 0 : 1, insert: method ? v.Text + "(" : v.Text, display: method ? v.Text + "()" : v.Text));
                }
                break;
            case SuggestKind.TypeName:
                foreach (var v in ctx.ValueList) items.Add(new CompletionItem(v.Text, v.Detail, 0));
                break;
            case SuggestKind.Variable:
            {
                // the word being typed is not a variable of the script yet: leave it out of the text
                var rest = Document.Text;
                int end = Math.Min(rest.Length, ctx.ReplaceStart + ctx.Typed.Length);
                Dictionary<string, VariableInfo> infos;
                try { infos = SmartCompletion.VariableInfos(rest, ctx.ReplaceStart); }
                catch { infos = new Dictionary<string, VariableInfo>(); }
                foreach (var i in CompletionProvider.Variables(rest[..ctx.ReplaceStart] + rest[end..]))
                {
                    // own variables: their type and where they got their value ($radius · Double, line 2: $radius = 6.66)
                    // assigned variables first, written as in their assignment ($pi, even if $PI appears somewhere else)
                    if (i.Priority >= 2 && infos.TryGetValue(i.Text.TrimStart('$'), out var info))
                        items.Add(new CompletionItem("$" + info.Name, Loc.T("ide.suggest.ownVariable", info.ShortType ?? "?", info.Line, info.Assignment), i.Priority + 0.5,
                            display: info.ShortType != null ? "$" + info.Name + "   " + info.ShortType : null));
                    else if (i.Priority >= 2)
                        items.Add(new CompletionItem(i.Text, Loc.T("ide.suggest.ownVariableLater"), i.Priority));
                    else items.Add(i);
                }
                break;
            }
        }
        return items;
    }

    private CompletionItem DocItem(string command) =>
        new(command, Loc.T("ide.suggest.docItemTip"), 100, display: "\U0001F4D6  " + Loc.T("ide.suggest.docItem", command))
        {
            DocCommand = command,
            Instead = () => Dispatcher.BeginInvoke(() => ShowQuickDoc(command, fromHover: false)),
        };

    private static List<ParameterSuggestion> CommandParameters(CommandDatabase db, SuggestContext ctx, bool automatic)
    {
        var meta = db.Get(ctx.Command!) ?? db.Get(ctx.Command!, CommandDatabase.V7);
        if (meta?.AliasOf != null) meta = db.Get(meta.AliasOf) ?? db.Get(meta.AliasOf, CommandDatabase.V7) ?? meta;
        if (meta == null) return new List<ParameterSuggestion>();
        var typed = ctx.Kind == SuggestKind.Parameter ? ctx.Typed : "";
        return ParameterSuggestions.For(meta, ctx.Used, typed, automatic);
    }

    private CompletionItem ParameterItem(ParameterSuggestion ps, string command)
    {
        var p = ps.Parameter;
        var type = p.Switch ? "Switch" : CompletionProvider.ShortTypeName(p.Type);
        var desc = $"[{type}]{(p.Mandatory ? " *" : "")} {p.Description}".Trim();
        double prio = ps.Common ? (ps.Rare ? -1 : 0) : p.Mandatory ? 2 : 1;
        var source = ps.Alias == null
            ? new CompletionItem("-" + p.Name, desc, prio)
            : new CompletionItem("-" + ps.Alias, "Alias → -" + p.Name + "\n" + desc, prio - 0.5, insert: "-" + p.Name, display: "-" + ps.Alias + "  →  -" + p.Name);
        bool hasValue = !p.Switch;
        return new CompletionItem(source.Text, (source.Description as string) + "\n\n" + Loc.T("ide.suggest.docHint"), source.Priority, source.InsertText, source.Content as string)
        {
            DocCommand = command,
            // a parameter that needs a value: add the space and show its values right away (if there are any)
            AfterInsert = hasValue ? ta =>
            {
                ta.Document.Insert(ta.Caret.Offset, " ");
                Dispatcher.BeginInvoke(() => { if (!SuggestOpen) ShowCompletion(automatic: true); }, DispatcherPriority.Background);
            } : null,
        };
    }

    private static CompletionItem ValueItem(SuggestValue v, SuggestContext ctx)
    {
        var desc = v.Kind == "property"
            ? Loc.T("ide.suggest.property", v.Detail ?? "")
            : Loc.T("ide.suggest.value", "-" + (ctx.Parameter ?? "?"));
        var insert = v.Text.Contains(' ') && !v.Text.StartsWith('$') ? "'" + v.Text + "'" : v.Text;
        return new CompletionItem(v.Text, desc, v.Kind == "property" ? 4 : 3, insert,
            display: (v.Kind == "property" ? "◆ " : "○ ") + v.Text) { DocCommand = ctx.Command };
    }

    /// <summary>F1 / Ctrl+Q while the suggestion list is open: documentation of the selected entry. true = handled.</summary>
    public bool HandleSuggestionDocKey(KeyEventArgs e)
    {
        if (!SuggestOpen) return false;
        bool f1 = e.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None;
        bool quick = (e.Key == Key.Q && Keyboard.Modifiers == ModifierKeys.Control)
                     || (e.Key == Key.Space && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
        if (!f1 && !quick) return false;
        var item = _suggest!.Selected as CompletionItem;
        var command = item?.DocCommand;
        if (command == null) return false;
        CloseCompletion();
        if (f1) DocsRequested?.Invoke(command, null);
        else ShowQuickDoc(command, fromHover: false);
        return true;
    }

    // ================================================================== quick documentation popup

    /// <summary>Ctrl+Q: the quick documentation of the command at the caret.</summary>
    public bool ShowQuickDocAtCaret()
    {
        var at = CommandAtCaret();
        string? name = at?.name;
        if (name == null)
        {
            var w = WordAtCaret();
            if (w.Length > 1 && (CommandDatabase.Default.Get(w) ?? CommandDatabase.Default.Get(w, CommandDatabase.V7)) != null) name = w;
        }
        if (name == null) return false;
        return ShowQuickDoc(name, fromHover: false);
    }

    /// <summary>Shows synopsis, syntax and examples of a command in a popup at the caret (or the mouse).</summary>
    public bool ShowQuickDoc(string command, bool fromHover, (int start, int end)? segment = null)
    {
        var db = CommandDatabase.Default;
        var meta = db.Get(command) ?? db.Get(command, CommandDatabase.V7);
        if (meta?.AliasOf != null) meta = db.Get(meta.AliasOf) ?? db.Get(meta.AliasOf, CommandDatabase.V7) ?? meta;
        var name = meta?.Name ?? command;
        var page = MicrosoftDocs.Default?.FindCommand(name);
        if (meta == null && page == null) return false;

        CloseQuickDoc();
        ClosePopup();
        var panel = new StackPanel { MaxWidth = 660 };

        // title
        var title = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        title.Inlines.Add(new Run(name));
        if (!name.Equals(command, StringComparison.OrdinalIgnoreCase))
            title.Inlines.Add(new Run("   " + Loc.T("ide.hover.alias", command, name)) { FontSize = 12, FontWeight = FontWeights.Normal });
        panel.Children.Add(title);
        var where = string.Join(" · ", new[] { meta?.Module ?? page?.Module, Versions(db, name) }.Where(s => !string.IsNullOrEmpty(s)));
        if (where.Length > 0) panel.Children.Add(Subtle(where));

        // what it does (the German/English text of the knowledge base first, then the Microsoft synopsis)
        var summary = KnowledgeBase.Default.GetCommand(name)?.Summary.Get(Loc.Language);
        if (string.IsNullOrWhiteSpace(summary)) summary = meta?.Synopsis ?? page?.Description;
        if (!string.IsNullOrWhiteSpace(summary))
            panel.Children.Add(new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 4) });

        // syntax
        if (meta?.Syntax.Count > 0)
        {
            panel.Children.Add(Heading(Loc.T("ide.quickDoc.syntax")));
            panel.Children.Add(CodeBlock(string.Join("\n", meta.Syntax.Take(3)) + (meta.Syntax.Count > 3 ? "\n…" : ""), null));
        }

        // examples (Microsoft documentation)
        var examples = page != null ? SmartCompletion.Examples(name, page.Version, 3) : new List<CommandExample>();
        if (examples.Count > 0)
        {
            panel.Children.Add(Heading(Loc.T("ide.quickDoc.examples")));
            foreach (var ex in examples)
            {
                panel.Children.Add(new TextBlock { Text = ex.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0), FontSize = 12.5 });
                if (ex.Intro.Length > 0) panel.Children.Add(Subtle(Shorten(ex.Intro, 220)));
                panel.Children.Add(CodeBlock(ex.Code, ex.Code));
            }
        }
        else if (page == null)
            panel.Children.Add(Subtle(Loc.T("ide.quickDoc.noDocs")));

        // buttons
        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (page != null)
        {
            buttons.Children.Add(PopupButton("\U0001F4D6  " + Loc.T("ide.quickDoc.openDocs"), () => { CloseQuickDoc(); DocsRequested?.Invoke(name, null); }, accent: true));
            if (examples.Count > 0)
                buttons.Children.Add(PopupButton(Loc.T("ide.quickDoc.allExamples"), () => { CloseQuickDoc(); DocsRequested?.Invoke(name, "examples"); }));
        }
        buttons.Children.Add(PopupButton(Loc.T("ide.quickDoc.close"), CloseQuickDoc));
        panel.Children.Add(buttons);
        panel.Children.Add(Subtle(Loc.T("ide.quickDoc.keys")));

        var border = new Border
        {
            Padding = new Thickness(12, 8, 12, 8), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Child = new ScrollViewer { Content = panel, MaxHeight = 460, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };
        border.SetResourceReference(Border.BackgroundProperty, "Bg.Panel");
        border.SetResourceReference(Border.BorderBrushProperty, "Border.Focus");
        border.SetResourceReference(TextElement.ForegroundProperty, "Fg.Default");
        border.SetResourceReference(TextElement.FontFamilyProperty, "UiFont");
        border.MouseEnter += (_, _) => _quickDocCloseTimer.Stop();
        border.MouseLeave += (_, _) => { if (_quickDocFromHover) _quickDocCloseTimer.Start(); };

        _quickDocFromHover = fromHover;
        _quickDocSegment = segment ?? (-1, -1);
        _quickDoc = new Popup { Child = border, AllowsTransparency = true, StaysOpen = true, PopupAnimation = PopupAnimation.Fade };
        if (fromHover)
        {
            _quickDoc.PlacementTarget = this;
            _quickDoc.Placement = PlacementMode.MousePoint;
            _quickDoc.VerticalOffset = 14;
        }
        else
        {
            var r = CaretRect();
            _quickDoc.PlacementTarget = TextArea.TextView;
            _quickDoc.Placement = PlacementMode.Relative;
            _quickDoc.HorizontalOffset = r.Left;
            _quickDoc.VerticalOffset = r.Bottom + 4;
        }
        _quickDoc.IsOpen = true;
        return true;
    }

    private void OnOwnerDeactivated(object? sender, EventArgs e) { CloseQuickDoc(); CloseCompletion(); }

    public void CloseQuickDoc()
    {
        _quickDocCloseTimer.Stop();
        if (_quickDoc == null) return;
        _quickDoc.IsOpen = false;
        _quickDoc = null;
        _quickDocFromHover = false;
    }

    private static string Versions(CommandDatabase db, string name)
    {
        bool in51 = db.Exists51(name), in7 = db.Exists7(name);
        return in51 && in7 ? "PowerShell 5.1 + 7" : in51 ? Loc.T("ide.quickDoc.only51") : in7 ? Loc.T("ide.quickDoc.only7") : "";
    }

    private static TextBlock Heading(string text) =>
        new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) };

    private static TextBlock Subtle(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        return t;
    }

    private static string Shorten(string s, int n) => s.Length <= n ? s : s[..(n - 1)].TrimEnd() + "…";

    private FrameworkElement CodeBlock(string code, string? insertable)
    {
        var grid = new DockPanel { Margin = new Thickness(0, 3, 0, 4) };
        if (insertable != null)
        {
            var bar = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(6, 0, 0, 0) };
            bar.Children.Add(PopupButton(Loc.T("ide.quickDoc.insert"), () => { CloseQuickDoc(); InsertExample(insertable); }, small: true));
            bar.Children.Add(PopupButton(Loc.T("tools.common.copy"), () => { try { Clipboard.SetText(insertable); } catch { /* clipboard busy */ } }, small: true));
            DockPanel.SetDock(bar, Dock.Right);
            grid.Children.Add(bar);
        }
        var box = new Border { Padding = new Thickness(8, 4, 8, 4), BorderThickness = new Thickness(1) };
        box.SetResourceReference(Border.BackgroundProperty, "Bg.PanelAlt");
        box.SetResourceReference(Border.BorderBrushProperty, "Border.Default");
        var tb = new TextBlock { Text = code, TextWrapping = TextWrapping.Wrap, FontSize = Math.Max(11, FontSize - 2) };
        tb.SetResourceReference(TextBlock.FontFamilyProperty, "CodeFont");
        box.Child = tb;
        grid.Children.Add(box);
        return grid;
    }

    private static Button PopupButton(string text, Action click, bool accent = false, bool small = false)
    {
        var b = new Button
        {
            Content = text, Focusable = false, Cursor = Cursors.Hand,
            Margin = small ? new Thickness(0, 0, 0, 3) : new Thickness(0, 0, 8, 4),
            Padding = small ? new Thickness(6, 1, 6, 1) : new Thickness(10, 3, 10, 3),
            FontSize = small ? 11.5 : 12.5,
        };
        if (accent) b.SetResourceReference(StyleProperty, "AccentButton");
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Inserts an example on a new line below the caret line (or on the caret line when it is empty). Not run.</summary>
    public void InsertExample(string code)
    {
        if (IsReadOnly) return;
        var line = Document.GetLineByOffset(CaretOffset);
        bool empty = Document.GetText(line).Trim().Length == 0;
        var nl = ICSharpCode.AvalonEdit.Document.TextUtilities.GetNewLineFromDocument(Document, line.LineNumber);
        var text = code.Replace("\r\n", "\n").Replace("\n", nl);
        int at = empty ? line.Offset : line.EndOffset;
        var insert = empty ? text : nl + text;
        Document.Insert(at, insert);
        CaretOffset = at + insert.Length;
        TextArea.Focus();
    }
}
