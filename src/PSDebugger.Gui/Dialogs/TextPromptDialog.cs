using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PSDebugger.Gui.Dialogs;

/// <summary>Small single-line input dialog (go to line, breakpoint condition, time limit, …).</summary>
public sealed class TextPromptDialog : Window
{
    private readonly TextBox _box;

    private TextPromptDialog(string title, string message, string initial)
    {
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        _box = new TextBox { Text = initial };
        _box.SetResourceReference(StyleProperty, "CodeBox");
        SingleLine(_box);
        panel.Children.Add(_box);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var ok = new Button { Content = Core.Localization.Loc.T("gui.common.ok"), IsDefault = true, MinWidth = 90 };
        ok.SetResourceReference(StyleProperty, "AccentButton");
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = Core.Localization.Loc.T("gui.common.cancel"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; } };
    }

    /// <summary>Returns the entered text, or null when cancelled.</summary>
    public static string? Ask(Window owner, string title, string message, string initial = "")
    {
        var dlg = new TextPromptDialog(title, message, initial) { Owner = owner };
        return dlg.ShowDialog() == true ? dlg._box.Text : null;
    }

    /// <summary>CodeBox is a multi-line style; these inputs are single-line so that Enter confirms.</summary>
    private static void SingleLine(TextBox box)
    {
        box.AcceptsReturn = false;
        box.AcceptsTab = false;
        box.TextWrapping = TextWrapping.NoWrap;
        box.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        box.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
    }
}
