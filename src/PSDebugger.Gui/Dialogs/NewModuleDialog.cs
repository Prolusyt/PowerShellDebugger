using System.IO;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Projects;

namespace PSDebugger.Gui.Dialogs;

/// <summary>Asks for name, folder, author and description of a new PowerShell module.</summary>
public sealed class NewModuleDialog : Window
{
    private readonly TextBox _name, _folder, _author, _description;
    private readonly TextBlock _preview, _error;

    public string ModuleName => _name.Text.Trim();
    public string ParentFolder => _folder.Text.Trim();
    public string Author => _author.Text.Trim();
    public string Description => _description.Text.Trim();

    public NewModuleDialog(string initialFolder)
    {
        SetResourceReference(StyleProperty, "ToolWindowStyle");
        Title = Loc.T("ext.mod.title");
        Width = 560; SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(14) };
        root.Children.Add(new TextBlock { Text = Loc.T("ext.mod.intro"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });

        _name = Field(root, Loc.T("ext.mod.name"), "MeinModul");
        var folderRow = new DockPanel();
        var browse = new Button { Content = Loc.T("gui.common.browse"), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(6, 0, 0, 0) };
        DockPanel.SetDock(browse, Dock.Right);
        folderRow.Children.Add(browse);
        _folder = new TextBox { Text = initialFolder };
        folderRow.Children.Add(_folder);
        root.Children.Add(new TextBlock { Text = Loc.T("ext.mod.folder"), Margin = new Thickness(0, 6, 0, 2) });
        root.Children.Add(folderRow);
        browse.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = Directory.Exists(_folder.Text) ? _folder.Text : null };
            if (dlg.ShowDialog(this) == true) _folder.Text = dlg.FolderName;
        };
        _author = Field(root, Loc.T("ext.mod.author"), Environment.UserName);
        _description = Field(root, Loc.T("ext.mod.description"), "");

        _preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), FontSize = 12 };
        _preview.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Subtle");
        _preview.SetResourceReference(TextBlock.FontFamilyProperty, "CodeFont");
        root.Children.Add(_preview);
        _error = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        _error.SetResourceReference(TextBlock.ForegroundProperty, "Sev.Error");
        root.Children.Add(_error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = Loc.T("ext.mod.create"), IsDefault = true, MinWidth = 110, Margin = new Thickness(0, 0, 6, 0) };
        ok.SetResourceReference(StyleProperty, "AccentButton");
        ok.Click += (_, _) => { if (Check()) DialogResult = true; };
        buttons.Children.Add(ok);
        buttons.Children.Add(new Button { Content = Loc.T("gui.common.cancel"), IsCancel = true, MinWidth = 90 });
        root.Children.Add(buttons);
        Content = root;

        _name.TextChanged += (_, _) => UpdatePreview();
        _folder.TextChanged += (_, _) => UpdatePreview();
        UpdatePreview();
        Loaded += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }

    private static TextBox Field(Panel root, string label, string text)
    {
        root.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 2) });
        var box = new TextBox { Text = text };
        root.Children.Add(box);
        return box;
    }

    private void UpdatePreview()
    {
        var name = ModuleScaffold.IsValidName(ModuleName) ? ModuleName : "…";
        _preview.Text = Path.Combine(ParentFolder, name) + "\n" + string.Join("\n", ModuleScaffold.FilesFor(name).Select(f => "  " + f));
        _error.Visibility = Visibility.Collapsed;
    }

    private bool Check()
    {
        string? message = null;
        if (!ModuleScaffold.IsValidName(ModuleName)) message = Loc.T("ext.mod.badName");
        else if (!Directory.Exists(ParentFolder)) message = Loc.T("ext.mod.noFolder");
        else if (Directory.Exists(Path.Combine(ParentFolder, ModuleName)) || File.Exists(Path.Combine(ParentFolder, ModuleName)))
            message = Loc.T("ext.mod.exists", Path.Combine(ParentFolder, ModuleName));
        _error.Text = message ?? "";
        _error.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        return message == null;
    }
}
