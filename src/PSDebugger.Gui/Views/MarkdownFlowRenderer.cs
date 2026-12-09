using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Extensions.Alerts;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using PSDebugger.Core.Knowledge;
using MdBlock = Markdig.Syntax.Block;
using MdInline = Markdig.Syntax.Inlines.Inline;
using MdTable = Markdig.Extensions.Tables.Table;
using MdTableRow = Markdig.Extensions.Tables.TableRow;
using MdTableCell = Markdig.Extensions.Tables.TableCell;
using WpfBlock = System.Windows.Documents.Block;
using WpfInline = System.Windows.Documents.Inline;
using WpfList = System.Windows.Documents.List;
using WpfTable = System.Windows.Documents.Table;

namespace PSDebugger.Gui.Views;

/// <summary>
/// Renders documentation Markdown (the Microsoft PowerShell docs) into a themed WPF FlowDocument:
/// headings, paragraphs, lists, tables, notes ("> [!NOTE]"), code blocks with Copy / Insert
/// buttons and clickable links (handed to <see cref="LinkClicked"/>; nothing is opened by itself).
/// Images are not part of the offline copy and are shown as their description.
/// </summary>
public sealed class MarkdownFlowRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
    private static readonly Regex DocfxImage = new(@"^:::image\s.*?alt-text=""(?<alt>[^""]*)"".*$", RegexOptions.Multiline | RegexOptions.Compiled);
    private static readonly Regex DocfxDirective = new(@"^\s*:::.*$", RegexOptions.Multiline | RegexOptions.Compiled);

    public event Action<string>? LinkClicked;
    public Func<string, string>? AlertTitle { get; set; }
    public string CopyLabel { get; set; } = "Copy";
    public string InsertLabel { get; set; } = "Insert";
    public string ImageLabel { get; set; } = "Image";
    public Action<string>? CopyCode { get; set; }
    public Action<string>? InsertCode { get; set; }

    /// <summary>Heading anchors (as used in links: #example-1-get-all-services) → the heading paragraph.</summary>
    public Dictionary<string, Paragraph> Anchors { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int CodeBlockCount { get; private set; }
    public int LinkCount { get; private set; }

    public FlowDocument Render(string markdown)
    {
        Anchors.Clear();
        CodeBlockCount = 0;
        LinkCount = 0;
        markdown = DocfxImage.Replace(markdown ?? "", m => $"*[{ImageLabel}: {m.Groups["alt"].Value}]*");
        markdown = DocfxDirective.Replace(markdown, "");

        var doc = new FlowDocument
        {
            PagePadding = new Thickness(18, 10, 18, 24),
            FontSize = 14,
            LineHeight = 20,
            TextAlignment = TextAlignment.Left,
        };
        doc.SetResourceReference(FlowDocument.FontFamilyProperty, "UiFont");
        doc.SetResourceReference(FlowDocument.ForegroundProperty, "Fg.Default");
        doc.SetResourceReference(FlowDocument.BackgroundProperty, "Bg.Panel");

        var md = Markdown.Parse(markdown, Pipeline);
        foreach (var block in md) AddBlock(doc.Blocks, block);
        return doc;
    }

    // ------------------------------------------------------------------ blocks

    private void AddBlock(BlockCollection target, MdBlock block)
    {
        switch (block)
        {
            case HeadingBlock h:
            {
                var p = new Paragraph { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, h.Level <= 2 ? 18 : 12, 0, 6) };
                p.FontSize = h.Level switch { 1 => 26, 2 => 20, 3 => 16.5, _ => 15 };
                if (h.Level <= 2) p.SetResourceReference(TextElement.ForegroundProperty, "Accent");
                AddInlines(p.Inlines, h.Inline);
                var anchor = MicrosoftDocs.HeadingAnchor(PlainText(h.Inline));
                if (anchor.Length > 0) Anchors.TryAdd(anchor, p);
                target.Add(p);
                break;
            }
            case ParagraphBlock pb:
            {
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
                AddInlines(p.Inlines, pb.Inline);
                target.Add(p);
                break;
            }
            case CodeBlock codeBlock:
                target.Add(Code(CodeText(codeBlock)));
                break;
            case ListBlock list:
            {
                var l = new WpfList
                {
                    MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(0, 0, 0, 10),
                    Padding = new Thickness(22, 0, 0, 0),
                };
                if (list.IsOrdered && int.TryParse(list.OrderedStart, out var start)) l.StartIndex = Math.Max(1, start);
                foreach (var item in list.OfType<ListItemBlock>())
                {
                    var li = new ListItem();
                    foreach (var child in item) AddBlock(li.Blocks, child);
                    foreach (var p in li.Blocks.OfType<Paragraph>()) p.Margin = new Thickness(0, 0, 0, 4);
                    l.ListItems.Add(li);
                }
                target.Add(l);
                break;
            }
            case AlertBlock alert:
            {
                var kind = alert.Kind.ToString().ToUpperInvariant();
                var section = new Section { Padding = new Thickness(12, 6, 10, 2), Margin = new Thickness(0, 4, 0, 12), BorderThickness = new Thickness(4, 0, 0, 0) };
                section.SetResourceReference(Section.BorderBrushProperty, kind is "WARNING" or "CAUTION" ? "Sev.Warning" : "Accent");
                section.SetResourceReference(Section.BackgroundProperty, "Bg.PanelAlt");
                var title = new Paragraph(new Run(AlertTitle?.Invoke(kind) ?? kind)) { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
                section.Blocks.Add(title);
                foreach (var child in alert) AddBlock(section.Blocks, child);
                target.Add(section);
                break;
            }
            case QuoteBlock quote:
            {
                var section = new Section { Padding = new Thickness(12, 4, 8, 0), Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(3, 0, 0, 0) };
                section.SetResourceReference(Section.BorderBrushProperty, "Border.Default");
                foreach (var child in quote) AddBlock(section.Blocks, child);
                target.Add(section);
                break;
            }
            case MdTable table:
                target.Add(Table(table));
                break;
            case ThematicBreakBlock:
            {
                var p = new Paragraph { Margin = new Thickness(0, 6, 0, 12), BorderThickness = new Thickness(0, 0, 0, 1) };
                p.SetResourceReference(Paragraph.BorderBrushProperty, "Border.Default");
                target.Add(p);
                break;
            }
            case HtmlBlock html:
            {
                var text = string.Join("\n", html.Lines.Lines.Take(html.Lines.Count).Select(l => l.ToString())).Trim();
                if (text.StartsWith("<!--", StringComparison.Ordinal) || text.Length == 0) break;
                var p = new Paragraph(new Run(Regex.Replace(text, "<[^>]+>", " ").Trim())) { Margin = new Thickness(0, 0, 0, 10) };
                target.Add(p);
                break;
            }
            case ContainerBlock container:
                foreach (var child in container) AddBlock(target, child);
                break;
            case LeafBlock leaf when leaf.Inline != null:
            {
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, 10) };
                AddInlines(p.Inlines, leaf.Inline);
                target.Add(p);
                break;
            }
        }
    }

    private static string CodeText(LeafBlock block)
    {
        var sb = new StringBuilder();
        var lines = block.Lines;
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(lines.Lines[i].Slice.ToString());
        }
        return sb.ToString().TrimEnd();
    }

    private WpfBlock Code(string code)
    {
        CodeBlockCount++;
        var section = new Section { Margin = new Thickness(0, 2, 0, 12), BorderThickness = new Thickness(1) };
        section.SetResourceReference(Section.BackgroundProperty, "Bg.PanelAlt");
        section.SetResourceReference(Section.BorderBrushProperty, "Border.Default");

        if (CopyCode != null || InsertCode != null)
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 2, 4, 0) };
            if (CopyCode != null) bar.Children.Add(SmallButton(CopyLabel, () => CopyCode(code)));
            if (InsertCode != null) bar.Children.Add(SmallButton(InsertLabel, () => InsertCode(code)));
            section.Blocks.Add(new BlockUIContainer(bar) { Margin = new Thickness(0) });
        }
        var p = new Paragraph(new Run(code)) { Margin = new Thickness(10, 2, 10, 8), FontSize = 13, LineHeight = 18 };
        p.SetResourceReference(TextElement.FontFamilyProperty, "CodeFont");
        section.Blocks.Add(p);
        return section;
    }

    private static Button SmallButton(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(8, 1, 8, 1), FontSize = 12, Cursor = System.Windows.Input.Cursors.Hand };
        b.Click += (_, _) => click();
        return b;
    }

    private WpfBlock Table(MdTable table)
    {
        var t = new WpfTable { CellSpacing = 0, Margin = new Thickness(0, 2, 0, 12), BorderThickness = new Thickness(1, 1, 0, 0) };
        t.SetResourceReference(WpfTable.BorderBrushProperty, "Border.Default");
        int columns = table.OfType<MdTableRow>().Select(r => r.Count).DefaultIfEmpty(1).Max();
        for (int i = 0; i < columns; i++) t.Columns.Add(new TableColumn());
        var group = new TableRowGroup();
        foreach (var row in table.OfType<MdTableRow>())
        {
            var tr = new System.Windows.Documents.TableRow();
            if (row.IsHeader) tr.FontWeight = FontWeights.SemiBold;
            foreach (var cell in row.OfType<MdTableCell>())
            {
                var tc = new System.Windows.Documents.TableCell { Padding = new Thickness(6, 3, 6, 3), BorderThickness = new Thickness(0, 0, 1, 1) };
                tc.SetResourceReference(System.Windows.Documents.TableCell.BorderBrushProperty, "Border.Default");
                if (row.IsHeader) tc.SetResourceReference(System.Windows.Documents.TableCell.BackgroundProperty, "Bg.PanelAlt");
                foreach (var child in cell) AddBlock(tc.Blocks, child);
                foreach (var p in tc.Blocks.OfType<Paragraph>()) p.Margin = new Thickness(0);
                tr.Cells.Add(tc);
            }
            group.Rows.Add(tr);
        }
        t.RowGroups.Add(group);
        return t;
    }

    // ------------------------------------------------------------------ inlines

    private void AddInlines(InlineCollection target, ContainerInline? container)
    {
        if (container == null) return;
        foreach (var inline in container) AddInline(target, inline);
    }

    private void AddInline(InlineCollection target, MdInline inline)
    {
        switch (inline)
        {
            case LiteralInline lit:
                target.Add(new Run(lit.Content.ToString()));
                break;
            case CodeInline code:
            {
                var run = new Run(code.Content) { FontSize = 13 };
                run.SetResourceReference(TextElement.FontFamilyProperty, "CodeFont");
                run.SetResourceReference(TextElement.BackgroundProperty, "Bg.PanelAlt");
                target.Add(run);
                break;
            }
            case EmphasisInline em:
            {
                Span span = em.DelimiterChar == '~' ? new Span() : em.DelimiterCount >= 2 ? new Bold() : new Italic();
                if (em.DelimiterChar == '~') span.TextDecorations = TextDecorations.Strikethrough;
                AddInlines(span.Inlines, em);
                target.Add(span);
                break;
            }
            case LinkInline link when link.IsImage:
            {
                var alt = PlainText(link);
                var run = new Run($"[{ImageLabel}{(alt.Length > 0 ? ": " + alt : "")}]") { FontStyle = FontStyles.Italic };
                run.SetResourceReference(TextElement.ForegroundProperty, "Fg.Subtle");
                target.Add(run);
                break;
            }
            case LinkInline link:
            {
                var url = link.GetDynamicUrl?.Invoke() ?? link.Url ?? "";
                var h = MakeLink(url);
                AddInlines(h.Inlines, link);
                if (h.Inlines.Count == 0) h.Inlines.Add(new Run(url));
                target.Add(h);
                break;
            }
            case AutolinkInline auto:
            {
                var h = MakeLink(auto.IsEmail ? "mailto:" + auto.Url : auto.Url);
                h.Inlines.Add(new Run(auto.Url));
                target.Add(h);
                break;
            }
            case LineBreakInline br:
                target.Add(br.IsHard ? new LineBreak() : new Run(" "));
                break;
            case HtmlEntityInline entity:
                target.Add(new Run(entity.Transcoded.ToString()));
                break;
            case HtmlInline html:
                if (Regex.IsMatch(html.Tag, @"^<br\s*/?>$", RegexOptions.IgnoreCase)) target.Add(new LineBreak());
                break;
            case ContainerInline c:
                AddInlines(target, c);
                break;
        }
    }

    private Hyperlink MakeLink(string url)
    {
        LinkCount++;
        var h = new Hyperlink { Tag = url, ToolTip = url, Cursor = System.Windows.Input.Cursors.Hand };
        h.SetResourceReference(TextElement.ForegroundProperty, "Accent");
        h.Click += (_, _) => LinkClicked?.Invoke(url);
        return h;
    }

    private static string PlainText(ContainerInline? container)
    {
        if (container == null) return "";
        var sb = new StringBuilder();
        foreach (var i in container.Descendants<MdInline>())
        {
            if (i is LiteralInline l) sb.Append(l.Content.ToString());
            else if (i is CodeInline c) sb.Append(c.Content);
        }
        return sb.ToString();
    }
}
