using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using PSDebugger.Core;
using PSDebugger.Core.Execution;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Core.Analysis;
using PSDebugger.Core.Localization;
using PSDebugger.Core.Settings;
using PSDebugger.Gui.Services;

namespace PSDebugger.Gui;

/// <summary>
/// "PowerShellDebugger.exe --selftest [report.txt]": opens the main window, every tool window and
/// every dialog, analyses an example with errors and switches theme and language - in each state
/// the windows are rendered, so XAML errors that WPF only reports at run time show up. Nothing is
/// executed (no script, no PowerShell process), and the user's settings are not saved.
/// Exit code 0 = no exception, 1 = at least one. Used by the Windows CI job.
/// </summary>
public partial class MainWindow
{
    internal static bool SelfTestActive { get; private set; }
    private static readonly List<string> SelfTestLog = new();
    private static int _selfTestFailures;

    internal static void EnableSelfTest() => SelfTestActive = true;

    internal static void SelfTestRecord(Exception ex)
    {
        _selfTestFailures++;
        SelfTestLog.Add("FAIL  " + ex);
    }

    /// <summary>
    /// Renders a part of the window into a PNG next to the report and puts it into the report as base64
    /// (one line, "PNG name data"), so a reviewer can look at the panel without access to the machine.
    /// </summary>
    private void SelfTestScreenshot(FrameworkElement element, string name)
    {
        try
        {
            element.UpdateLayout();
            int w = Math.Max(1, (int)Math.Ceiling(element.ActualWidth)), h = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            // a child element is drawn at its offset inside the window: draw it through a brush at (0,0)
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(ThemeManager.Brush("Bg.Window"), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(element), null, new Rect(0, 0, w, h));
            }
            bmp.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            if (_selfTestReportPath != null) File.WriteAllBytes(Path.ChangeExtension(_selfTestReportPath, null) + "-" + name + ".png", ms.ToArray());
            SelfTestLog.Add($"PNG {name} {Convert.ToBase64String(ms.ToArray())}");
        }
        catch (Exception ex) { SelfTestLog.Add($"      (screenshot {name} failed: {ex.Message})"); }
    }
    private static string? _selfTestReportPath;

    internal async void RunSelfTest(string reportPath)
    {
        _selfTestReportPath = reportPath;
        // any window other than this one is closed as soon as it has been rendered; modal
        // dialogs therefore return "cancelled", exactly as if the user had pressed Escape
        EventManager.RegisterClassHandler(typeof(Window), LoadedEvent, new RoutedEventHandler((s, _) =>
        {
            if (s is Window w && !ReferenceEquals(w, this))
            {
                SelfTestLog.Add($"ok    opened {w.GetType().Name} \"{w.Title}\"");
                w.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => { try { w.Close(); } catch (Exception ex) { SelfTestRecord(ex); } }));
            }
        }));

        // progress file: if a step hangs (e.g. a dialog waits for input) the CI script shows how far it got
        var partial = reportPath + ".partial";
        void Progress(string line) { try { File.AppendAllText(partial, line + Environment.NewLine, Encoding.UTF8); } catch { } }
        try { File.Delete(partial); } catch { }

        async Task Step(string name, Func<Task> action)
        {
            Progress("start " + name);
            try
            {
                await action();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(150);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                SelfTestLog.Add("ok    " + name);
                Progress("ok    " + name);
            }
            catch (Exception ex)
            {
                SelfTestRecord(new Exception(name + ": " + ex.Message, ex));
                Progress("FAIL  " + name + ": " + ex.Message);
            }
        }
        Task Sync(Action a) { a(); return Task.CompletedTask; }

        await Step("main window shown", () => Task.CompletedTask);

        var example = Path.Combine(DataPaths.ExamplesDirectory, "Schulbeispiele", "01-Get-MyService", "Get-MyService_Fehler1.ps1");
        await Step("open example " + Path.GetFileName(example), () => Sync(() =>
        {
            if (!File.Exists(example)) throw new FileNotFoundException("example missing", example);
            OpenFile(example);
        }));
        await Step("static analysis", async () =>
        {
            if (Current == null) throw new InvalidOperationException("no document");
            var result = await AnalyzeAsync(Current, quiet: false);
            if (result == null || result.Diagnostics.Count == 0) throw new InvalidOperationException("the example with errors produced no findings");
            SelfTestLog.Add($"      {result.Diagnostics.Count} finding(s)");
        });

        await RunIdeSelfTest(Step, Sync);

        foreach (var (theme, lang) in new[] { (ThemeKind.Light, AppLanguage.German), (ThemeKind.Dark, AppLanguage.English), (ThemeKind.Light, AppLanguage.German) })
        {
            await Step($"theme {theme}, language {lang}", () => Sync(() =>
            {
                ThemeManager.Apply(theme);
                Loc.SetLanguage(lang);
                RefreshThemeDependentViews();
            }));
            await Step("ide: side panel (project + structure)", () => Sync(() =>
            {
                ShowLeftTab(ProjectTab);
                ShowLeftTab(StructureTab);
                UpdateGestureTexts();
            }));
            await Step("tool: reference", () => Sync(() => OnReference(this, new RoutedEventArgs())));
            await Step("tool: examples", () => Sync(() => OnExamples(this, new RoutedEventArgs())));
            await Step("tool: Microsoft documentation", () => Sync(() => ShowMicrosoftDocs("Get-ChildItem")));
            await Step("tool: pattern tester", () => Sync(() => OnPatternTester(this, new RoutedEventArgs())));
            await Step("tool: evaluator", () => Sync(() => OnEvaluator(this, new RoutedEventArgs())));
            await Step("tool: pipeline builder", () => Sync(() => OnPipelineBuilder(this, new RoutedEventArgs())));
            await Step("tool: object inspector", () => Sync(() => OnObjectInspector(this, new RoutedEventArgs())));
            await Step("tool: path helper", () => Sync(() => OnPathHelper(this, new RoutedEventArgs())));
            await Step("tool: explain error message", () => Sync(() => OnExplainErrorText(this, new RoutedEventArgs())));
            await Step("analysis: whole folder", () => ScanFolderAsync(DataPaths.ExamplesDirectory));
            await Step("tool: compare", () => Sync(() => OnCompare(this, new RoutedEventArgs())));
            await Step("tool: learning path", () => Sync(() => OpenLearningPath()));
            await Step("tool: mistake statistics", () => Sync(() => OpenMistakeStats()));
            await Step("dialog: new module", () => Sync(() => new NewModuleDialog(Path.GetTempPath()) { Owner = this }.ShowDialog()));
            await Step("dialog: find/replace", () => Sync(() => OnReplace(this, new RoutedEventArgs())));
            await Step("dialog: text prompt", () => Sync(() => TextPromptDialog.Ask(this, "Self-test", "Self-test", "1")));
            await Step("dialog: parameters", () => Sync(() => ParameterWindow.Ask(this, new List<ScriptParameterInfo>
            {
                new() { Name = "Name", TypeName = "String", Mandatory = true, HelpMessage = "Self-test" },
                new() { Name = "Force", IsSwitch = true },
                new() { Name = "Mode", ValidValues = { "A", "B" } },
            })));
            await Step("dialog: run confirmation (practice)", () => Sync(() => RunDialog.Ask(this, new RunDialogInput
            {
                Analysis = Current?.Analysis ?? new(), Mode = UiRunMode.Practice, ScriptName = "Self-test.ps1",
            })));
            await Step("dialog: run confirmation (real)", () => Sync(() => RunDialog.Ask(this, new RunDialogInput
            {
                Analysis = Current?.Analysis ?? new(), Mode = UiRunMode.Real, ScriptName = "Self-test.ps1",
                WorkingDirectory = Path.GetTempPath(), TimeLimitSeconds = 30,
            })));
        }

        // every document is unchanged (the example was only opened), so closing asks nothing
        var sb = new StringBuilder();
        sb.AppendLine($"PowerShell Debugger GUI self-test  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Home: {DataPaths.Home}");
        sb.AppendLine($"Program folder: {DataPaths.ProgramDirectory}");
        foreach (var line in SelfTestLog) sb.AppendLine(line);
        sb.AppendLine(_selfTestFailures == 0 ? "RESULT: PASSED" : $"RESULT: FAILED ({_selfTestFailures})");
        try { File.WriteAllText(reportPath, sb.ToString(), new UTF8Encoding(true)); } catch { /* report folder not writable */ }
        Environment.Exit(_selfTestFailures == 0 ? 0 : 1);
    }
}
