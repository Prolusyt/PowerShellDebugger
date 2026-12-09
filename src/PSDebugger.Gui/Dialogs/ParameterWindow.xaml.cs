using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.Execution;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Dialogs;

/// <summary>
/// Asks for the values of the script's param() block before a run: one row per parameter
/// (switch/bool → check box, ValidateSet → list, everything else → text box with simple checks
/// for numbers and dates). Mandatory parameters must be filled in; empty optional ones are not
/// passed, so the script's default value applies.
/// </summary>
public partial class ParameterWindow : Window
{
    private enum ValueKind { Text, Integer, Number, Date }

    private sealed class Row
    {
        public required ScriptParameterInfo Info { get; init; }
        public TextBox? TextBox { get; init; }
        public ComboBox? Combo { get; init; }
        public CheckBox? Check { get; init; }
        public required TextBlock Error { get; init; }
        public ValueKind Kind { get; init; }
        public bool IsFlag => Check != null;

        public string Value =>
            Check != null ? (Check.IsChecked == true ? "true" : "false")
            : Combo != null ? (Combo.SelectedItem as ComboBoxItem)?.Tag as string ?? ""
            : TextBox?.Text.Trim() ?? "";

        public Control Input => (Control?)TextBox ?? (Control?)Combo ?? Check!;

        /// <summary>Puts a value (e.g. from a profile) into the input; null = the script's default.</summary>
        public void SetValue(string? value)
        {
            if (Check != null) Check.IsChecked = value != null ? value.Equals("true", StringComparison.OrdinalIgnoreCase) : (Info.DefaultText ?? "").Trim().Equals("$true", StringComparison.OrdinalIgnoreCase);
            else if (Combo != null)
                Combo.SelectedItem = Combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, value ?? "", StringComparison.OrdinalIgnoreCase))
                                     ?? (Info.Mandatory ? null : Combo.Items[0]);
            else if (TextBox != null) TextBox.Text = value ?? "";
        }

        public bool IsSecret => ParameterProfiles.IsSecret(Info.TypeName, Info.Name);
    }

    /// <summary>Self-test: a temporary profile file instead of the user's.</summary>
    internal static string? ProfilesFileForTest;
    /// <summary>Self-test: the dialog that is open right now.</summary>
    internal static ParameterWindow? OpenForTest;

    private readonly string? _script;
    private ParameterProfiles? _profiles;
    private bool _loadingProfiles;

    private readonly List<Row> _rows = new();
    private readonly IDictionary<string, string>? _previous;
    private List<ScriptArgument>? _result;

    private ParameterWindow(IReadOnlyList<ScriptParameterInfo> parameters, IDictionary<string, string>? previous, string? scriptPath)
    {
        _script = scriptPath;
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        InitializeComponent();
        _previous = previous;
        HeadingText.Text = Loc.T("tools.param.heading", parameters.Count);

        bool canRemember = previous != null && !previous.IsReadOnly;
        RememberBox.Visibility = canRemember ? Visibility.Visible : Visibility.Collapsed;
        RememberBox.IsChecked = canRemember && previous!.Count > 0;

        foreach (var p in parameters.OrderBy(p => p.Position < 0 ? int.MaxValue : p.Position))
        {
            string? prev = null;
            if (previous != null && previous.TryGetValue(p.Name, out var v)) prev = v;
            else if (previous != null) prev = previous.FirstOrDefault(kv => kv.Key.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).Value;
            Rows.Children.Add(BuildRow(p, prev));
        }
        Loaded += (_, _) => { OpenForTest = this; _rows.FirstOrDefault()?.Input.Focus(); };
        Closed += (_, _) => { if (OpenForTest == this) OpenForTest = null; };
        if (_script != null)
        {
            _profiles = ParameterProfiles.Load(ProfilesFileForTest);
            ProfileRow.Visibility = Visibility.Visible;
            FillProfiles(null);
        }
    }

    /// <summary>Self-test: the dialog without ShowDialog, so it can be driven from code.</summary>
    internal static ParameterWindow CreateForTest(IReadOnlyList<ScriptParameterInfo> parameters, string? scriptPath) => new(parameters, null, scriptPath);

    /// <summary>Self-test: the value currently entered for a parameter.</summary>
    internal string ValueForTest(string name) => _rows.First(r => r.Info.Name == name).Value;
    internal void SetValueForTest(string name, string value) => _rows.First(r => r.Info.Name == name).SetValue(value);

    // ------------------------------------------------------------------ profiles

    public IReadOnlyList<string> ProfileNames => _script != null && _profiles != null ? _profiles.Names(_script) : Array.Empty<string>();

    private void FillProfiles(string? select)
    {
        _loadingProfiles = true;
        ProfileCombo.Items.Clear();
        ProfileCombo.Items.Add(new ComboBoxItem { Content = Loc.T("ext.prof.none"), Tag = null });
        foreach (var n in ProfileNames) ProfileCombo.Items.Add(new ComboBoxItem { Content = n, Tag = n });
        ProfileCombo.SelectedItem = ProfileCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => select != null && string.Equals(i.Tag as string, select, StringComparison.OrdinalIgnoreCase)) ?? ProfileCombo.Items[0];
        ProfileDelete.IsEnabled = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag is string;
        _loadingProfiles = false;
    }

    private void OnProfileSelected(object sender, SelectionChangedEventArgs e)
    {
        var name = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        ProfileDelete.IsEnabled = name != null;
        if (_loadingProfiles || name == null) return;
        ApplyProfile(name);
    }

    /// <summary>Fills all inputs from a profile (also used by the self-test).</summary>
    public bool ApplyProfile(string name)
    {
        var values = _script != null ? _profiles?.Get(_script, name) : null;
        if (values == null) return false;
        foreach (var r in _rows)
            r.SetValue(values.TryGetValue(r.Info.Name, out var v) ? v : null);
        return true;
    }

    /// <summary>Saves the current inputs as a profile; secret parameters are left out (also used by the self-test).</summary>
    public bool SaveProfile(string name)
    {
        if (_script == null || _profiles == null || !ParameterProfiles.IsValidName(name)) return false;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in _rows)
            if (!r.IsSecret && (r.IsFlag || r.Value.Length > 0)) values[r.Info.Name] = r.Value;
        _profiles.Set(_script, name, values);
        try { _profiles.Save(ProfilesFileForTest); }
        catch (Exception ex) { ErrorSummary.Text = ex.Message; ErrorSummary.Visibility = Visibility.Visible; return false; }
        FillProfiles(name.Trim());
        return true;
    }

    private void OnProfileSave(object sender, RoutedEventArgs e)
    {
        var current = (ProfileCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var skipped = _rows.Where(r => r.IsSecret).Select(r => "-" + r.Info.Name).ToList();
        var message = Loc.T("ext.prof.prompt") + (skipped.Count > 0 ? "\n\n" + Loc.T("ext.prof.secretSkipped", string.Join(", ", skipped)) : "");
        var name = TextPromptDialog.Ask(this, Loc.T("ext.prof.save"), message, current);
        if (name == null) return;
        if (!ParameterProfiles.IsValidName(name)) { ErrorSummary.Text = Loc.T("ext.prof.badName"); ErrorSummary.Visibility = Visibility.Visible; return; }
        SaveProfile(name);
    }

    private void OnProfileDelete(object sender, RoutedEventArgs e)
    {
        if ((ProfileCombo.SelectedItem as ComboBoxItem)?.Tag is not string name || _script == null || _profiles == null) return;
        if (MessageBox.Show(this, Loc.T("ext.prof.deleteAsk", name), Loc.T("ext.prof.delete"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _profiles.Delete(_script, name);
        try { _profiles.Save(ProfilesFileForTest); } catch { }
        FillProfiles(null);
    }

    /// <summary>
    /// Shows the dialog modally. Returns the arguments to pass (named; switches and [bool] as
    /// Kind "switch" with "true"/"false"), or null when the user cancels. Empty optional values are
    /// left out so the script's defaults apply. When <paramref name="previous"/> is a writable
    /// dictionary, the dialog pre-fills from it and — if "remember values" is ticked — writes the
    /// entered values back into it (unticked: it is cleared).
    /// </summary>
    /// <param name="scriptPath">Saved script file: offers named parameter profiles for it (null = no profiles).</param>
    public static List<ScriptArgument>? Ask(Window owner, IReadOnlyList<ScriptParameterInfo> parameters, IDictionary<string, string>? previous = null, string? scriptPath = null)
    {
        if (parameters == null || parameters.Count == 0) return new List<ScriptArgument>();
        var dialog = new ParameterWindow(parameters, previous, scriptPath);
        if (owner != null && owner.IsLoaded) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true ? dialog._result : null;
    }

    // ------------------------------------------------------------------ rows

    private static (string Name, bool IsArray) NormalizeType(string typeName)
    {
        var t = (typeName ?? "").Trim().Trim('[', ']').ToLowerInvariant();
        bool array = t.EndsWith("[]", StringComparison.Ordinal);
        if (array) t = t[..^2];
        if (t.StartsWith("system.", StringComparison.Ordinal)) t = t["system.".Length..];
        return (t, array);
    }

    private static ValueKind KindOf(string normalized) => normalized switch
    {
        "int" or "int32" or "int64" or "long" or "int16" or "short" or "byte" or "sbyte" or "uint" or "uint32" or "uint64" or "ulong" or "uint16" or "ushort" => ValueKind.Integer,
        "double" or "single" or "float" or "decimal" => ValueKind.Number,
        "datetime" => ValueKind.Date,
        _ => ValueKind.Text,
    };

    private UIElement BuildRow(ScriptParameterInfo p, string? previous)
    {
        var (type, isArray) = NormalizeType(p.TypeName);
        bool isFlag = p.IsSwitch || type is "switch" or "bool" or "boolean" or "switchparameter" or "management.automation.switchparameter";
        var kind = KindOf(type);

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // left: name, mandatory marker, type
        var label = new StackPanel { Margin = new Thickness(0, 3, 10, 0) };
        var name = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        name.SetResourceReference(TextBlock.FontFamilyProperty, "CodeFont");
        name.Inlines.Add(new System.Windows.Documents.Run("-" + p.Name));
        if (p.Mandatory)
        {
            var star = new System.Windows.Documents.Run(" *") { ToolTip = Loc.T("tools.param.mandatory") };
            star.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Sev.Error");
            name.Inlines.Add(star);
        }
        label.Children.Add(name);
        var typeText = new TextBlock { Text = "[" + (string.IsNullOrWhiteSpace(p.TypeName) ? "Object" : p.TypeName) + "]", FontSize = 12 };
        typeText.SetResourceReference(StyleProperty, "Subtle");
        typeText.SetResourceReference(TextBlock.FontFamilyProperty, "CodeFont");
        label.Children.Add(typeText);
        if (p.Mandatory)
        {
            var req = new TextBlock { Text = Loc.T("tools.param.mandatory"), FontSize = 12 };
            req.SetResourceReference(TextBlock.ForegroundProperty, "Sev.Error");
            label.Children.Add(req);
        }
        grid.Children.Add(label);

        // right: input, help, hints, error
        var right = new StackPanel();
        Grid.SetColumn(right, 1);
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 3, 0, 0) };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Sev.Error");
        var accessible = "-" + p.Name;

        Row row;
        if (isFlag)
        {
            bool defaultOn = (p.DefaultText ?? "").Trim().Equals("$true", StringComparison.OrdinalIgnoreCase);
            bool on = previous != null ? previous.Equals("true", StringComparison.OrdinalIgnoreCase) : defaultOn;
            var check = new CheckBox { Content = Loc.T("tools.param.switchOn", p.Name), IsChecked = on };
            System.Windows.Automation.AutomationProperties.SetName(check, accessible);
            right.Children.Add(check);
            row = new Row { Info = p, Check = check, Error = error };
        }
        else if (p.ValidValues.Count > 0)
        {
            var combo = new ComboBox();
            System.Windows.Automation.AutomationProperties.SetName(combo, accessible);
            if (!p.Mandatory)
                combo.Items.Add(new ComboBoxItem { Content = DefaultLabel(p), Tag = "" });
            foreach (var v in p.ValidValues) combo.Items.Add(new ComboBoxItem { Content = v, Tag = v });
            var match = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => previous != null && string.Equals(i.Tag as string, previous, StringComparison.OrdinalIgnoreCase));
            combo.SelectedItem = match ?? (p.Mandatory ? null : combo.Items[0]);
            combo.SelectionChanged += (_, _) => error.Visibility = Visibility.Collapsed;
            right.Children.Add(combo);
            row = new Row { Info = p, Combo = combo, Error = error };
        }
        else
        {
            var box = new TextBox { Text = previous ?? "" };
            System.Windows.Automation.AutomationProperties.SetName(box, accessible);
            box.SetResourceReference(TextBox.FontFamilyProperty, "CodeFont");
            var host = new Grid();
            host.Children.Add(box);
            var placeholderText = !string.IsNullOrWhiteSpace(p.DefaultText) ? Loc.T("tools.param.defaultPlaceholder", p.DefaultText)
                : p.Mandatory ? Loc.T("tools.param.requiredPlaceholder") : Loc.T("tools.param.emptyPlaceholder");
            var placeholder = new TextBlock { Text = placeholderText, IsHitTestVisible = false, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            placeholder.SetResourceReference(StyleProperty, "Subtle");
            placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            host.Children.Add(placeholder);
            box.TextChanged += (_, _) =>
            {
                placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                error.Visibility = Visibility.Collapsed;
            };
            right.Children.Add(host);
            row = new Row { Info = p, TextBox = box, Error = error, Kind = kind };
        }

        if (!string.IsNullOrWhiteSpace(p.HelpMessage)) right.Children.Add(Hint(p.HelpMessage!, subtle: false));
        if (!isFlag)
        {
            var hint = kind switch
            {
                ValueKind.Integer => Loc.T("tools.param.hintInteger"),
                ValueKind.Number => Loc.T("tools.param.hintNumber"),
                ValueKind.Date => Loc.T("tools.param.hintDate"),
                _ => null,
            };
            if (hint != null) right.Children.Add(Hint(hint, subtle: true));
            if (isArray) right.Children.Add(Hint(Loc.T("tools.param.hintArray"), subtle: true));
            if (!p.Mandatory && p.ValidValues.Count == 0) right.Children.Add(Hint(Loc.T("tools.param.hintOptional"), subtle: true));
        }
        else if (p.Mandatory)
        {
            right.Children.Add(Hint(Loc.T("tools.param.hintMandatorySwitch"), subtle: true));
        }
        right.Children.Add(error);
        grid.Children.Add(right);
        _rows.Add(row);
        return grid;
    }

    private static string DefaultLabel(ScriptParameterInfo p) =>
        string.IsNullOrWhiteSpace(p.DefaultText) ? Loc.T("tools.param.useDefault") : Loc.T("tools.param.useDefaultValue", p.DefaultText);

    private static TextBlock Hint(string text, bool subtle)
    {
        var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), FontSize = 12 };
        if (subtle) tb.SetResourceReference(StyleProperty, "Subtle");
        return tb;
    }

    // ------------------------------------------------------------------ OK

    private static string? Validate(Row r)
    {
        var value = r.Value;
        if (r.IsFlag) return null;
        if (value.Length == 0) return r.Info.Mandatory ? Loc.T("tools.param.errorMandatory") : null;
        switch (r.Kind)
        {
            case ValueKind.Integer:
                if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return Loc.T("tools.param.errorInteger");
                break;
            case ValueKind.Number:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    return value.Contains(',') ? Loc.T("tools.param.errorDecimalComma") : Loc.T("tools.param.errorNumber");
                break;
            case ValueKind.Date:
                if (!DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return Loc.T("tools.param.errorDate");
                break;
        }
        return null;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        Row? firstBad = null;
        int errors = 0;
        foreach (var r in _rows)
        {
            var message = Validate(r);
            r.Error.Text = message ?? "";
            r.Error.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
            if (message != null) { errors++; firstBad ??= r; }
        }
        if (firstBad != null)
        {
            ErrorSummary.Text = Loc.T("tools.param.errorSummary", errors);
            ErrorSummary.Visibility = Visibility.Visible;
            firstBad.Input.Focus();
            firstBad.Input.BringIntoView();
            return;
        }
        ErrorSummary.Visibility = Visibility.Collapsed;

        var result = new List<ScriptArgument>();
        foreach (var r in _rows)
        {
            var value = r.Value;
            if (r.IsFlag) result.Add(new ScriptArgument { Name = r.Info.Name, Kind = "switch", Value = value });
            else if (value.Length > 0) result.Add(new ScriptArgument { Name = r.Info.Name, Kind = "string", Value = value });
        }

        if (_previous != null && !_previous.IsReadOnly)
        {
            _previous.Clear();
            if (RememberBox.IsChecked == true)
                foreach (var r in _rows)
                    if (r.IsFlag || r.Value.Length > 0) _previous[r.Info.Name] = r.Value;
        }

        _result = result;
        DialogResult = true;
    }
}
