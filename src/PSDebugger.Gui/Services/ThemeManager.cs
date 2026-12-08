using System.Windows;
using System.Windows.Media;
using PSDebugger.Core.Settings;

namespace PSDebugger.Gui.Services;

/// <summary>Switches between Themes/Light.xaml and Themes/Dark.xaml at runtime.</summary>
public static class ThemeManager
{
    public static ThemeKind Current { get; private set; } = ThemeKind.Light;
    public static bool IsDark { get; private set; }
    public static event EventHandler? ThemeChanged;

    public static void Apply(ThemeKind theme)
    {
        var app = Application.Current;
        if (app == null) return;
        bool dark = theme == ThemeKind.Dark || theme == ThemeKind.System && SystemUsesDarkTheme();
        var uri = new Uri($"pack://application:,,,/PowerShellDebugger;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute);
        var dict = new ResourceDictionary { Source = uri };
        var merged = app.Resources.MergedDictionaries;
        // slot 0 is always the colour dictionary
        if (merged.Count > 0) merged[0] = dict; else merged.Insert(0, dict);
        Current = theme;
        IsDark = dark;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Reads the Windows "app mode" setting (read only, nothing is changed).</summary>
    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static Brush Brush(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    public static Color Color(string key) => Application.Current?.TryFindResource("C." + key) is Color c ? c : Colors.Gray;
}
