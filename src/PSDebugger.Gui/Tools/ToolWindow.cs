using System.Windows;
using System.Windows.Input;

namespace PSDebugger.Gui.Tools;

/// <summary>
/// Base class for the utility windows (reference, pattern tester, path helper, …):
/// themed, owned by the main window, closes with Escape.
/// </summary>
public class ToolWindow : Window
{
    public ToolWindow()
    {
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        // not settable in a style (plain CLR property, not a dependency property)
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (Application.Current?.MainWindow is { IsLoaded: true } main && !ReferenceEquals(main, this)) Owner = main;
        Width = 900;
        Height = 640;
        MinWidth = 480;
        MinHeight = 320;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { e.Handled = true; Close(); } };
    }
}
