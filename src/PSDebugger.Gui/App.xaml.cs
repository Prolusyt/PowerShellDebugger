using System.IO;
using System.Windows;
using System.Windows.Threading;
using PSDebugger.Core;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Settings;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => WriteCrashLog(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { WriteCrashLog(a.Exception); a.SetObserved(); };

        // --selftest [report]: open every window and dialog once, then exit (used by CI; runs nothing)
        int st = Array.FindIndex(e.Args, a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase));
        string? selfTestReport = null;
        if (st >= 0)
        {
            PSDebugger.Gui.MainWindow.EnableSelfTest();
            selfTestReport = st + 1 < e.Args.Length ? e.Args[st + 1] : Path.Combine(Path.GetTempPath(), "PowerShellDebugger-selftest.txt");
        }

        Settings = AppSettings.Load();
        if (Settings.RememberStartApproval) PSDebugger.Core.IO.StartApproval.RememberForRunningProgram();
        Loc.SetLanguage(Settings.Language);
        ThemeManager.Apply(Settings.Theme);
        AutoScroll.Enabled = Settings.MiddleClickAutoScroll;
        AutoScroll.Install();
        try { PSDebugger.Core.Execution.PracticeEnvironment.CleanupOld(TimeSpan.FromDays(2)); } catch { /* best effort */ }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        // files passed on the command line or dropped onto PowerShellDebugger.exe are opened (never run)
        foreach (var arg in selfTestReport != null ? Array.Empty<string>() : e.Args)
        {
            var path = PSDebugger.Core.IO.ScriptFile.NormalizeInputPath(arg);
            if (File.Exists(path)) window.OpenFile(path);
        }
        if (selfTestReport != null) { window.RunSelfTest(selfTestReport); return; }
        // texts of a session that crashed: offered, never written to the original files automatically
        window.OfferRecovery();
        if (window.DocumentCount == 0) window.NewDocument();
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // a bug in the debugger must not take the user's unsaved script with it
        WriteCrashLog(e.Exception);
        if (PSDebugger.Gui.MainWindow.SelfTestActive) { PSDebugger.Gui.MainWindow.SelfTestRecord(e.Exception); e.Handled = true; return; }
        var msg = Loc.T("gui.crash.message", e.Exception.Message);
        MessageBox.Show(MainWindow, msg, Loc.T("gui.crash.title"), MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    internal static string? WriteCrashLog(Exception? ex)
    {
        if (ex == null) return null;
        try
        {
            var dir = Path.Combine(DataPaths.UserDataDirectory, "Logs");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"fehler-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.WriteAllText(file, $"{DateTime.Now:O}\n{ex}\n");
            return file;
        }
        catch { return null; }
    }
}
