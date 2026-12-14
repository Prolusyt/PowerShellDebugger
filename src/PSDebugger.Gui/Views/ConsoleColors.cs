using System.Windows.Documents;

namespace PSDebugger.Gui.Views;

/// <summary>
/// Colours of Write-Host -ForegroundColor/-BackgroundColor in the output panel and the console.
/// Only a text colour: the theme's palette "Console.*" (yellow stays readable on white, black on dark grey).
/// With a background: the real console colours "ConsoleRaw.*" for both, so the pair looks like in the console.
/// </summary>
public static class ConsoleColors
{
    public static Run Run(string text, ConsoleColor? foreground, ConsoleColor? background)
    {
        var run = new Run(text);
        if (background != null)
        {
            run.SetResourceReference(TextElement.BackgroundProperty, "ConsoleRaw." + background.Value);
            run.SetResourceReference(TextElement.ForegroundProperty, "ConsoleRaw." + (foreground ?? ConsoleColor.Gray));
        }
        else if (foreground != null)
            run.SetResourceReference(TextElement.ForegroundProperty, "Console." + foreground.Value);
        return run;
    }
}
