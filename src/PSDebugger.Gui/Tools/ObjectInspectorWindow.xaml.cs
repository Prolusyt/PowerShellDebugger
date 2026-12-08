using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PSDebugger.Core.Knowledge;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Metadata;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Offline type inspector: properties and methods of common .NET / PowerShell / CIM types from the
/// member database, with explanations from the knowledge base and the commands that output the type.
/// Live objects are inspected in the debugger's variables panel.
/// </summary>
public partial class ObjectInspectorWindow : ToolWindow
{
    public sealed record MemberRow(string Name, string Type, string Description, bool Explained);

    /// <summary>Common short names and PowerShell type accelerators.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["string"] = "System.String",
        ["int"] = "System.Int32",
        ["int32"] = "System.Int32",
        ["bool"] = "System.Boolean",
        ["boolean"] = "System.Boolean",
        ["datetime"] = "System.DateTime",
        ["date"] = "System.DateTime",
        ["timespan"] = "System.TimeSpan",
        ["hashtable"] = "System.Collections.Hashtable",
        ["array"] = "System.Object[]",
        ["object[]"] = "System.Object[]",
        ["process"] = "System.Diagnostics.Process",
        ["service"] = "System.ServiceProcess.ServiceController",
        ["file"] = "System.IO.FileInfo",
        ["folder"] = "System.IO.DirectoryInfo",
        ["directory"] = "System.IO.DirectoryInfo",
        ["pscustomobject"] = "System.Management.Automation.PSCustomObject",
        ["errorrecord"] = "System.Management.Automation.ErrorRecord",
    };

    private readonly Debouncer _filterDebounce;
    private KnowledgeBase? _kb;
    private TypeMemberDatabase? _members;
    private bool _loaded;
    private string? _pending;
    private string? _current;
    private List<MemberRow> _properties = new();
    private List<MemberRow> _methods = new();
    private bool _suppressSelection;

    public ObjectInspectorWindow(string? typeName = null)
    {
        InitializeComponent();
        _pending = string.IsNullOrWhiteSpace(typeName) ? "System.IO.FileInfo" : typeName;
        _filterDebounce = new Debouncer(150, ApplyFilter);
        TypeTitle.Text = Loc.T("tools.common.loading");
        GetMemberPanel.Visibility = Visibility.Collapsed;

        EventHandler onLanguage = (_, _) => Dispatcher.InvokeAsync(() => { if (_current != null) ShowType(_current); });
        Loc.LanguageChanged += onLanguage;
        Closed += (_, _) => { Loc.LanguageChanged -= onLanguage; _filterDebounce.Stop(); };
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            (_kb, _members) = await Task.Run(() => (KnowledgeBase.Default, TypeMemberDatabase.Default));
        }
        catch (Exception ex)
        {
            TypeTitle.Text = Loc.T("tools.obj.loadError", ex.Message);
            return;
        }
        _loaded = true;
        var names = _members.All.Select(t => t.Name)
            .Concat(_kb.Types.Values.Select(t => t.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(ShortName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _suppressSelection = true;
        TypeCombo.ItemsSource = names;
        _suppressSelection = false;
        if (_pending != null) Show(_pending);
    }

    // ------------------------------------------------------------------ input

    private void OnShow(object sender, RoutedEventArgs e) => Show(TypeCombo.Text);

    private void OnTypeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        TypeCombo.IsDropDownOpen = false;
        Show(TypeCombo.Text);
    }

    private void OnDropDownClosed(object? sender, EventArgs e)
    {
        if (_suppressSelection || !_loaded || TypeCombo.SelectedItem is not string name) return;
        if (!string.Equals(name, _current, StringComparison.OrdinalIgnoreCase)) Show(name);
    }

    /// <summary>Resolves a type name, a short name, an accelerator or a command (its output type).</summary>
    private void Show(string? input)
    {
        if (!_loaded) { _pending = input; return; }
        var text = (input ?? "").Trim().Trim('[', ']').Trim();
        if (text.Length == 0) return;

        if (ResolveType(text) is { } full)
        {
            ShowType(full);
            return;
        }
        var cmd = _kb!.GetCommand(text);
        if (cmd != null)
        {
            var target = cmd.OutputTypes.Select(ResolveType).FirstOrDefault(t => t != null);
            if (target != null)
            {
                ShowType(target);
                SetStatus(Loc.T("tools.obj.fromCommand", cmd.Name, ShortName(target)));
                return;
            }
            ShowNotFound(text, Loc.T("tools.obj.commandUnknownType", cmd.Name, cmd.OutputTypes.Count > 0 ? string.Join(", ", cmd.OutputTypes) : "?"));
            return;
        }
        var similar = (TypeCombo.ItemsSource as IEnumerable<string> ?? Array.Empty<string>())
            .Where(n => n.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(6).ToList();
        ShowNotFound(text, similar.Count > 0 ? Loc.T("tools.obj.didYouMean", string.Join(", ", similar.Select(ShortName))) : Loc.T("tools.obj.notFoundHint"));
    }

    private string? ResolveType(string name)
    {
        if (Aliases.TryGetValue(name, out var alias)) name = alias;
        if (_members!.Get(name) is { } tm) return tm.Name;
        if (_kb!.GetType(name) is { } th) return th.Name;
        // "System.ServiceProcess.ServiceController" may be written with a different namespace prefix
        var shortName = ShortName(name);
        return _members.All.FirstOrDefault(t => t.ShortName.Equals(shortName, StringComparison.OrdinalIgnoreCase))?.Name
               ?? _kb.Types.Values.FirstOrDefault(t => t.ShortName.Equals(shortName, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    private static string ShortName(string name)
    {
        int hash = name.LastIndexOf('/');
        if (name.Contains('#') && hash >= 0) return name[(hash + 1)..];
        var n = name.EndsWith("[]", StringComparison.Ordinal) ? name[..^2] : name;
        int dot = n.LastIndexOf('.');
        return (dot >= 0 ? n[(dot + 1)..] : n) + (name.EndsWith("[]", StringComparison.Ordinal) ? "[]" : "");
    }

    // ------------------------------------------------------------------ display

    private void ShowType(string fullName)
    {
        var lang = Loc.Language;
        _current = fullName;
        SetStatus(null);
        var tm = _members!.Get(fullName);
        var help = _kb!.GetType(fullName) ?? _kb.GetType(ShortName(fullName));

        _suppressSelection = true;
        TypeCombo.Text = fullName;
        _suppressSelection = false;

        TypeTitle.Text = ShortName(fullName);
        TypeFullName.Text = fullName;
        var description = help?.Description.Get(lang);
        TypeDescription.Text = string.IsNullOrWhiteSpace(description) ? Loc.T("tools.obj.noDescription") : description;

        var producers = _kb.Commands.Values
            .Where(c => c.OutputTypes.Any(o => SameType(o, fullName)))
            .Select(c => c.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        ProducedBy.Text = producers.Count > 0
            ? Loc.T("tools.obj.producedBy", string.Join(", ", producers.Take(15)) + (producers.Count > 15 ? ", …" : ""))
            : Loc.T("tools.obj.producedByUnknown");
        GetMemberSnippet.Text = producers.Count > 0 ? $"{producers[0]} | Get-Member"
            : fullName == "System.String" ? "'Hallo' | Get-Member"
            : fullName == "System.Int32" ? "42 | Get-Member"
            : fullName == "System.DateTime" ? "Get-Date | Get-Member"
            : "$variable | Get-Member";
        GetMemberPanel.Visibility = Visibility.Visible;

        // merge: names from the member database, explanations from the knowledge base
        _properties = Merge(tm?.Properties, help?.Properties, isMethod: false);
        _methods = Merge(tm?.Methods, help?.Methods, isMethod: true);
        if (tm != null && !tm.Complete) SetStatus(Loc.T("tools.obj.incomplete"));
        ApplyFilter();
    }

    private static bool SameType(string a, string b)
    {
        if (a.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
        if (a.Contains('#') || b.Contains('#')) return a.Contains('#') && b.Contains('#') && ShortName(a).Equals(ShortName(b), StringComparison.OrdinalIgnoreCase);
        return !a.Contains('.') && a.Equals(ShortName(b), StringComparison.OrdinalIgnoreCase);
    }

    private static List<MemberRow> Merge(List<string>? names, List<TypeMember>? described, bool isMethod)
    {
        var lang = Loc.Language;
        var rows = new Dictionary<string, MemberRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in described ?? new List<TypeMember>())
        {
            var type = isMethod ? (string.IsNullOrWhiteSpace(m.Signature) ? m.Name + "()" : SplitOverloads(m.Signature!)) : m.Type ?? "";
            var desc = m.Description.Get(lang);
            rows[m.Name] = new MemberRow(m.Name, type, desc, !string.IsNullOrWhiteSpace(desc));
        }
        foreach (var n in names ?? new List<string>())
            if (!rows.ContainsKey(n)) rows[n] = new MemberRow(n, isMethod ? n + "(…)" : "", "", false);
        return rows.Values.OrderByDescending(r => r.Explained).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"void A(), void A(string x)" → one overload per line (commas inside parentheses stay).</summary>
    private static string SplitOverloads(string signature)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < signature.Length; i++)
        {
            char c = signature[i];
            if (c is '(' or '[' or '<') depth++;
            else if (c is ')' or ']' or '>') depth = Math.Max(0, depth - 1);
            else if (c == ',' && depth == 0)
            {
                parts.Add(signature[start..i].Trim());
                start = i + 1;
            }
        }
        parts.Add(signature[start..].Trim());
        return string.Join("\n", parts.Where(p => p.Length > 0));
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => _filterDebounce.Trigger();

    private void ApplyFilter()
    {
        var f = FilterBox.Text.Trim();
        bool Match(MemberRow r) => f.Length == 0 || r.Name.Contains(f, StringComparison.OrdinalIgnoreCase)
                                   || r.Type.Contains(f, StringComparison.OrdinalIgnoreCase) || r.Description.Contains(f, StringComparison.OrdinalIgnoreCase);
        var props = _properties.Where(Match).ToList();
        var methods = _methods.Where(Match).ToList();
        PropertiesGrid.ItemsSource = props;
        MethodsGrid.ItemsSource = methods;
        PropertiesHeader.Text = Loc.T("tools.obj.propertiesCount", props.Count, _properties.Count);
        MethodsHeader.Text = Loc.T("tools.obj.methodsCount", methods.Count, _methods.Count);
    }

    private void ShowNotFound(string input, string hint)
    {
        _current = null;
        TypeTitle.Text = Loc.T("tools.obj.notFound", input);
        TypeFullName.Text = "";
        TypeDescription.Text = hint;
        ProducedBy.Text = "";
        GetMemberPanel.Visibility = Visibility.Collapsed;
        SetStatus(null);
        _properties = new List<MemberRow>();
        _methods = new List<MemberRow>();
        ApplyFilter();
    }

    private void SetStatus(string? text)
    {
        StatusText.Text = text ?? "";
        StatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnCopySnippet(object sender, RoutedEventArgs e) =>
        SetStatus(ToolUi.TryCopy(GetMemberSnippet.Text) ? Loc.T("tools.common.copied") : Loc.T("tools.common.copyFailed"));
}
