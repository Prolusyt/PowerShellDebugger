using System.IO;
using System.Windows.Media;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui.Editor;

/// <summary>PowerShell syntax colouring; the colours follow the light/dark theme (Syntax.* resources).</summary>
public static class EditorHighlighting
{
    private static IHighlightingDefinition? _definition;

    public static IHighlightingDefinition Definition
    {
        get
        {
            if (_definition != null) return _definition;
            using var stream = typeof(EditorHighlighting).Assembly.GetManifestResourceStream("PSDebugger.Gui.Editor.PowerShell.xshd")
                               ?? throw new InvalidOperationException("PowerShell.xshd resource missing");
            using var reader = XmlReader.Create(stream);
            _definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
            ApplyTheme();
            return _definition;
        }
    }

    /// <summary>Copies the Syntax.* theme colours into the highlighting definition.</summary>
    public static void ApplyTheme()
    {
        if (_definition == null) return;
        foreach (var color in _definition.NamedHighlightingColors)
        {
            var c = ThemeManager.Color("Syntax." + color.Name);
            color.Foreground = new SimpleHighlightingBrush(c);
        }
    }
}
