using System.Windows;

namespace PSDebugger.Gui;

public partial class MainWindow : Window
{
    public MainWindow() { InitializeComponent(); }
    public int DocumentCount => 0;
    public void OpenFile(string path) { }
    public void NewDocument() { }
}
