using System.Windows;
using PSDebugger.Gui.Tools;

namespace PSDebugger.Gui;

public partial class MainWindow
{
    /// <summary>Tools › Explain an error message: a copied red error text, explained (nothing is executed).</summary>
    private void OnExplainErrorText(object sender, RoutedEventArgs e)
    {
        var selected = Current?.Editor.SelectedText;
        new ErrorTextWindow(() => (Current?.Editor.Text, Current?.Path), CurrentAnalysisOptions,
                            selected is { Length: > 0 } s && (s.Contains("FullyQualifiedErrorId") || s.Contains("Line |")) ? s : null).Show();
    }
}
