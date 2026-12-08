using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Markup;
using PSDebugger.Core.Localization;

namespace PSDebugger.Gui.Localization;

/// <summary>Bindable view of <see cref="Loc"/>: XAML binds to Item[key]; a language switch refreshes every binding.</summary>
public sealed class LocSource : INotifyPropertyChanged
{
    public static LocSource Instance { get; } = new();

    private LocSource()
    {
        Loc.LanguageChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }

    public string this[string key] => Loc.T(key);

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Markup extension for interface texts: <c>Text="{l:T gui.menu.file}"</c>. The texts come from
/// data/Localization/*.loc.json and switch live when the language changes.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) { Key = key; }

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding("[" + Key + "]") { Source = LocSource.Instance, Mode = BindingMode.OneWay };
        return binding.ProvideValue(serviceProvider);
    }
}
