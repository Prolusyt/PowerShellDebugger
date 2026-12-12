using System.IO;
using System.Windows;
using System.Windows.Controls;
using PSDebugger.Core;
using PSDebugger.Core.Editing;
using PSDebugger.Core.Localization;
using PSDebugger.Gui.Dialogs;
using PSDebugger.Gui.Views;

namespace PSDebugger.Gui;

/// <summary>Self-test steps for the IDE features. Works on an unsaved in-memory document only; no file is written.</summary>
public partial class MainWindow
{
    private async Task RunIdeSelfTest(Func<string, Func<Task>, Task> step, Func<Action, Task> sync)
    {
        void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        await step("ide: project folder = Examples (listing only)", () => sync(() =>
        {
            LoadProject(DataPaths.ExamplesDirectory);
            Check(ProjectTree.Items.Count == 1, "project tree has no root");
            var root = (TreeViewItem)ProjectTree.Items[0];
            Check(root.Items.Count > 0 && root.Items[0] is TreeViewItem { Tag: string }, "project root was not filled");
            _projectFiles = null;
            Check(ProjectFiles().Count > 0, "no files found in the examples folder");
            SelfTestLog.Add($"      {ProjectFiles().Count} file(s) in the project");
        }));
        await step("ide: reveal current file in project tree", () => sync(() => OnRevealCurrentFile(this, new RoutedEventArgs())));

        await step("ide: structure view", () => sync(() =>
        {
            Current!.Editor.GetNavigator();
            ShowLeftTab(StructureTab);
            RefreshStructure();
            Check(StructureTree.Items.Count > 0, "structure view is empty for the example");
        }));

        const string sample = "function Get-Info {\n    param([string]$Pfad)\n    $anzahl = 0\n    foreach ($f in Get-ChildItem $Pfad) { $anzahl++ }\n    # TODO: Ausgabe verbessern\n    $anzahl\n}\n$anzahl = 5\nGet-Info -Pfad C:\\Temp\n";
        DocumentTab? doc = null;
        await step("ide: new in-memory document", () => sync(() =>
        {
            doc = NewDocument(sample);
            Check(ReferenceEquals(Current, doc), "new document is not active");
        }));
        await step("ide: go to declaration", () => sync(() =>
        {
            doc!.Editor.CaretOffset = sample.LastIndexOf("Get-Info", StringComparison.Ordinal) + 2;
            GoToDeclaration(doc);
            Check(doc.Editor.TextArea.Caret.Line == 1, $"declaration jump ended on line {doc.Editor.TextArea.Caret.Line}");
        }));
        await step("ide: back / forward", () => sync(() =>
        {
            NavigateHistory(back: true);
            Check(doc!.Editor.TextArea.Caret.Line == 9, $"back ended on line {doc.Editor.TextArea.Caret.Line}");
            NavigateHistory(back: false);
        }));
        await step("ide: find usages", () => sync(() =>
        {
            doc!.Editor.CaretOffset = sample.IndexOf("$anzahl", StringComparison.Ordinal) + 2;
            FindUsages();
            var node = FindTree.Items.OfType<TreeViewItem>().FirstOrDefault();
            Check(node != null && node.Items.Count == 3, $"expected 3 usages of $anzahl inside the function, got {node?.Items.Count}");
        }));
        await step("ide: rename (in memory, one undo step)", () => sync(() =>
        {
            var ed = doc!.Editor;
            ed.CaretOffset = sample.IndexOf("$anzahl", StringComparison.Ordinal) + 2;
            var result = ed.GetNavigator().Rename(ed.CaretOffset, "zaehler");
            Check(result.Ok && result.Edits.Count == 3, $"rename produced {result.Edits.Count} edit(s)");
            using (ed.Document.RunUpdate())
                foreach (var edit in result.Edits.OrderByDescending(x => x.StartOffset))
                    ed.Document.Replace(edit.StartOffset, edit.Length, edit.NewText);
            Check(ed.Text.Contains("$zaehler++") && ed.Text.Contains("$anzahl = 5"), "rename changed the wrong scope");
            ed.Undo();
            Check(ed.Text == sample, "one undo did not restore the text");
        }));
        await step("ide: expand selection / duplicate / move line + undo", () => sync(() =>
        {
            var ed = doc!.Editor;
            ed.CaretOffset = sample.IndexOf("Get-ChildItem", StringComparison.Ordinal) + 3;
            // like IntelliJ: first the word part ("Get"), then the whole command name
            ed.ExpandSelection();
            Check(ed.SelectedText == "Get", $"first expand gave \"{ed.SelectedText}\"");
            ed.ExpandSelection();
            Check(ed.SelectedText == "Get-ChildItem", $"second expand gave \"{ed.SelectedText}\"");
            ed.ShrinkSelection();
            Check(ed.SelectedText == "Get", $"shrink gave \"{ed.SelectedText}\"");
            ed.DuplicateLineOrSelection();
            ed.MoveLines(+1);
            while (ed.CanUndo) ed.Undo();
            Check(ed.Text == sample, "undo did not restore the text");
        }));
        await step("ide: Alt+Enter menu", () => sync(() =>
        {
            doc!.Editor.CaretOffset = sample.IndexOf("$Pfad", StringComparison.Ordinal) + 2;
            var menu = ShowQuickFixes();
            Check(menu != null && menu.Items.Count > 0, "quick-fix menu is empty");
            menu!.IsOpen = false;
        }));
        await step("ide: TODO view", () => sync(() =>
        {
            BottomTabs.SelectedItem = TodoTab;
            TodoScopeFile.IsChecked = true;
            RefreshTodos();
            Check(TodoTree.Items.Count == 1, "TODO comment not found");
        }));
        await step("ide: templates and parameter info popups", () => sync(() =>
        {
            var ed = doc!.Editor;
            ed.CaretOffset = sample.IndexOf("Get-ChildItem", StringComparison.Ordinal) + 3;
            ed.ShowParameterInfo();
            ed.ClosePopup();
            ed.ShowTemplates();
        }));
        await step("examples: catalog with filters", () => sync(() =>
        {
            var catalog = PSDebugger.Core.Examples.ExampleCatalog.Load();
            Check(catalog.Collections.Count >= 2 && catalog.Errors.Count == 0, "example collections not loaded");
            Check(catalog.Filter(new PSDebugger.Core.Examples.ExampleFilter { Source = "SG" }).Any(), "no Survival Guide examples");
            SelfTestLog.Add($"      {catalog.Examples.Count()} example(s), {catalog.Files.Count()} file(s)");
        }));
        await step("ide: quick open (all modes)", () => sync(() =>
        {
            foreach (var m in new[] { QuickOpenMode.All, QuickOpenMode.Files, QuickOpenMode.Symbols, QuickOpenMode.Actions, QuickOpenMode.Recent })
                ShowQuickOpen(m);
            Check(QuickOpenWindow.Score("gms", "Get-MyService") > 0, "fuzzy match failed");
        }));
        await step("ide: find in files dialog + search", async () =>
        {
            FindInFilesDialog.Ask(this, DataPaths.ExamplesDirectory, "Get-Service", false, false, false);
            var hits = await Task.Run(() => ProjectSearch.FindInFiles(DataPaths.ExamplesDirectory, "Get-Service", false, false, false));
            Check(hits.Count > 0, "no matches for Get-Service in the examples");
            SelfTestLog.Add($"      {hits.Count} match(es) for Get-Service");
        });
        await step("ide: keymap IntelliJ <-> Standard", () => sync(() =>
        {
            SetKeymap("IntelliJ");
            Check(ShortcutHelpText().Contains("Alt+F7"), "IntelliJ keymap not active");
            SetKeymap("Standard");
            Check(ShortcutsOf(_actionById["GoToDeclaration"]).First().Key == System.Windows.Input.Key.F12, "standard keymap not restored");
        }));
        await step("ide: short forms (gps/gsv/select) – expand, shorten, undo", () => sync(() =>
        {
            const string shortCode = "gps | sort cpu -desc | select -f 3\ngsv | ? status -eq running\n";
            var sdoc = NewDocument(shortCode);
            var ed = sdoc.Editor;
            ApplyShortForms(expand: true);
            Check(ed.Text == "Get-Process | Sort-Object cpu -Descending | Select-Object -First 3\nGet-Service | Where-Object status -eq running\n", $"expand gave: {ed.Text}");
            ed.Undo();
            Check(ed.Text == shortCode, "one undo did not restore the short forms");
            ed.Document.Text = "Get-Process | Select-Object -First 3\n";
            ApplyShortForms(expand: false);
            Check(ed.Text == "gps | select -First 3\n", $"shorten gave: {ed.Text}");
            var items = PSDebugger.Gui.Editor.CompletionProvider.Commands(PSDebugger.Core.Metadata.CommandDatabase.Default).ToList();
            Check(items.Any(i => i.Text == "gsv" && i.InsertText == "gsv") && items.Any(i => i.Text == "gsv" && i.InsertText == "Get-Service"), "alias gsv missing in the completion list");
            ed.CaretOffset = 1;
            var menu = ShowQuickFixes();
            Check(menu != null && menu.Items.OfType<MenuItem>().Any(m => (m.Header as string) == Loc.T("ide.cmd.expandShortForms")), "Alt+Enter on an alias offers no 'write out short forms'");
            menu!.IsOpen = false;
            ShowAliasTable("gsv");
            Check(_aliasWindow != null && _aliasWindow.FirstAlias == "gsv", $"alias table search for gsv gave {_aliasWindow?.FirstAlias}");
            _aliasWindow!.SetSearch("");
            SelfTestLog.Add($"      {_aliasWindow.RowCount} alias(es) in the table");
            _aliasWindow.Close();
            _docs.Remove(sdoc); // never saved
            DocTabs.SelectedItem = doc;
        }));
        await step("tool: Microsoft documentation (offline) – command, alias, link, version, search", async () =>
        {
            var w = new PSDebugger.Gui.Tools.MicrosoftDocsWindow(InsertIntoEditor);
            await w.Ready;
            Check(w.IsReady, "documentation pack not loaded: " + PSDebugger.Core.Knowledge.MicrosoftDocs.DefaultError);
            w.ShowQuery("gsv");
            Check(w.CurrentDoc is { Title: "Get-Service", Version: "5.1" }, $"gsv opened {w.CurrentDoc?.Id}");
            Check(w.RenderedCodeBlocks > 0 && w.RenderedLinks > 0, $"Get-Service rendered {w.RenderedCodeBlocks} code block(s), {w.RenderedLinks} link(s)");
            Check(w.FollowLink("/powershell/module/microsoft.powershell.core/about/about_functions?view=powershell-7.4"), "learn link to about_Functions not resolved");
            Check(w.CurrentDoc is { Title: "about_Functions", Version: "7.4" } && w.SelectedVersion == "7.4", $"link opened {w.CurrentDoc?.Id}, version {w.SelectedVersion}");
            w.ShowQuery("docs-conceptual/learn/ps101/01-getting-started");
            Check(w.CurrentDoc?.IsArticle == true, $"article not opened: {w.CurrentDoc?.Id}");
            w.SetSearch("remoting");
            Check(w.ResultCount > 0, "search for remoting found nothing");
            SelfTestLog.Add($"      {w.ResultCount} result(s) for remoting; {PSDebugger.Core.Knowledge.MicrosoftDocs.Default!.Docs.Count} page(s) in the pack");
            w.Close();
        });
        await step("ide: smart suggestions + quick documentation (nothing is run)", () => sync(() =>
        {
            var ed = doc!.Editor;
            var before = ed.Text;
            ed.Document.Insert(ed.Document.TextLength, "\nGet-Service | select ");
            ed.CaretOffset = ed.Document.TextLength;
            ed.ShowCompletion(automatic: true);
            Check(ed.LastSuggestionKind == PSDebugger.Core.Editing.SuggestKind.Argument && ed.LastSuggestionTexts.Contains("Status"),
                $"select after Get-Service suggested {ed.LastSuggestionKind}: {string.Join(", ", ed.LastSuggestionTexts.Take(8))}");
            SelfTestLog.Add($"      {ed.LastSuggestionCount} suggestion(s) for 'Get-Service | select '");
            ed.CloseCompletion();
            ed.Document.Insert(ed.Document.TextLength, "-");
            ed.CaretOffset = ed.Document.TextLength;
            ed.ShowCompletion(automatic: true);
            Check(ed.LastSuggestionKind == PSDebugger.Core.Editing.SuggestKind.Parameter && ed.LastSuggestionTexts.Any(t => t.StartsWith("-Property", StringComparison.Ordinal)),
                $"parameters for select: {string.Join(", ", ed.LastSuggestionTexts.Take(8))}");
            ed.CloseCompletion();
            Check(ed.ShowQuickDoc("gsv", fromHover: false) && ed.IsQuickDocOpen, "quick documentation for gsv did not open");
            ed.CloseQuickDoc();
            Check(!ed.IsQuickDocOpen, "quick documentation did not close");
            var lenBefore = ed.Document.TextLength;
            ed.InsertExample("Get-Service -Name Spooler");
            Check(ed.Document.TextLength > lenBefore && ed.Text.EndsWith("Get-Service -Name Spooler", StringComparison.Ordinal), "example was not inserted below the line");
            ed.Text = before; // restore; nothing was executed
            Check(ed.Text == before, "test text not restored");
        }));
        await step("ide: typing a normal word does not open or keep the suggestion list", () => sync(() =>
        {
            var ed = doc!.Editor;
            var before = ed.Text;
            try
            {
            ed.CaretOffset = ed.Document.TextLength;
            void Type(string s) { foreach (var c in s) ed.TextArea.PerformTextInput(c.ToString()); }
            Type("\nWrite-Output ");
            ed.CloseCompletion();
            var opened = new List<string>();
            foreach (var c in "hallo welt eins")
            {
                Type(c.ToString());
                if (ed.IsCompletionOpen) { opened.Add(c + ": " + string.Join(", ", ed.LastSuggestionTexts.Take(4))); ed.CloseCompletion(); }
            }
            Check(ed.Text.EndsWith("Write-Output hallo welt eins", StringComparison.Ordinal), "typed text did not arrive: " + ed.Text[^40..]);
            Check(opened.Count == 0, "suggestion list opened while typing a value: " + string.Join(" | ", opened));
            Type("\nGet-Ser");
            Check(ed.IsCompletionOpen, "no command suggestions for Get-Ser");
            Type("x");
            Check(!ed.IsCompletionOpen, "list stayed open although nothing starts with Get-Serx");
            Check(ed.Text.EndsWith("Get-Serx", StringComparison.Ordinal), "x did not arrive");
            ed.CloseCompletion();
            ed.Document.Insert(ed.Document.TextLength, "\nWrite-Output ");
            ed.CaretOffset = ed.Document.TextLength;
            ed.ShowCompletion(automatic: false);
            Check(ed.IsCompletionOpen && ed.LastSuggestionTexts.Any(t => t.StartsWith('-')), "Ctrl+Space no longer offers the parameters");
            ed.CloseCompletion();

            // the list never takes the keyboard focus, Tab inserts, Enter does not
            bool Key(System.Windows.Input.Key k)
            {
                var args = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(ed.TextArea)!, 0, k)
                    { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
                ed.TextArea.RaiseEvent(args);
                return args.Handled;
            }
            ed.TextArea.Focus();
            bool focusedBefore = ed.TextArea.IsKeyboardFocusWithin;
            Type("\nGet-Chil");
            Check(ed.IsCompletionOpen, "no suggestions for Get-Chil");
            if (focusedBefore) Check(ed.TextArea.IsKeyboardFocusWithin, "the suggestion list took the keyboard focus");
            SelfTestLog.Add($"      focus stayed in the editor: {(focusedBefore ? ed.TextArea.IsKeyboardFocusWithin.ToString() : "not checked (window not active)")}");
            Type("dI");
            Check(ed.IsCompletionOpen && ed.Text.EndsWith("Get-ChildI", StringComparison.Ordinal), "typing on with the list open did not work");
            Check(!Key(System.Windows.Input.Key.Enter) && !ed.IsCompletionOpen && ed.Text.EndsWith("Get-ChildI", StringComparison.Ordinal), "Enter inserted a suggestion");
            Type("t");
            if (!ed.IsCompletionOpen) ed.ShowCompletion(automatic: false);
            Check(Key(System.Windows.Input.Key.Tab) && ed.Text.EndsWith("Get-ChildItem", StringComparison.Ordinal) && !ed.IsCompletionOpen,
                "Tab did not insert Get-ChildItem: " + ed.Text[^20..]);

            // only parameters this command can still take
            Type(" -Path C:\\Temp -");
            Check(ed.IsCompletionOpen && ed.LastSuggestionKind == PSDebugger.Core.Editing.SuggestKind.Parameter,
                $"no parameter list after Get-ChildItem -Path … -: last {ed.LastSuggestionKind} ({ed.LastSuggestionCount}), " +
                $"context {PSDebugger.Core.Editing.SmartCompletion.Analyze(ed.Text, ed.CaretOffset).Kind}, line '{ed.Text[(ed.Text.LastIndexOf('\n') + 1)..]}'");
            var offered = ed.LastSuggestionTexts;
            Check(offered.Contains("-Recurse") && offered.Contains("-Filter"), "Recurse/Filter missing: " + string.Join(", ", offered.Take(12)));
            Check(!offered.Contains("-Path") && !offered.Contains("-LiteralPath") && !offered.Contains("-CodeSigningCert") && !offered.Contains("-OutBuffer"),
                "unsuitable parameters offered: " + string.Join(", ", offered));
            SelfTestLog.Add($"      Get-ChildItem -Path … - offers {offered.Count} entries: {string.Join(" ", offered.Take(10))} …");
            ed.CloseCompletion();

            // a property list: more properties after the comma, without the ones already listed
            Type("\ngps | select Name,");
            Type(" ");
            Check(ed.IsCompletionOpen && ed.LastSuggestionTexts.Contains("Id") && !ed.LastSuggestionTexts.Contains("Name"),
                "after 'select Name, ': " + string.Join(", ", ed.LastSuggestionTexts.Take(10)));
            SelfTestLog.Add($"      'gps | select Name, ' offers {ed.LastSuggestionCount} entries: {string.Join(" ", ed.LastSuggestionTexts.Take(6))} …");
            ed.CloseCompletion();

            // built-in variables such as $PID next to the script's own ones
            Type("\n$meinWert = 1\n$PI");
            Check(ed.IsCompletionOpen && ed.LastSuggestionTexts.Contains("$PID"), "no $PID suggestion: " + string.Join(", ", ed.LastSuggestionTexts.Take(10)));
            ed.CloseCompletion();
            Type("\n$me");
            Check(ed.IsCompletionOpen && ed.SelectedSuggestionText == "$meinWert", "own variable not first: " + ed.SelectedSuggestionText + " / " + string.Join(", ", ed.LastSuggestionTexts.Take(5)));
            ed.CloseCompletion();

            // the user's example: a bare "$" offers the variables of the script, with their type
            void Put(string s) { ed.Document.Insert(ed.Document.TextLength, s); ed.CaretOffset = ed.Document.TextLength; }
            Put("\n$pi = ((4 + 100) * 8 + 62000) / 20000\n$radius = 6.66\n$umfang = 2*");
            Type("$");
            Check(ed.IsCompletionOpen && ed.LastSuggestionKind == PSDebugger.Core.Editing.SuggestKind.Variable, "a bare $ did not offer the script's variables");
            int ownPi = ed.LastSuggestionTexts.ToList().IndexOf("$pi"), builtIn = ed.LastSuggestionTexts.ToList().IndexOf("$PID");
            Check(ownPi >= 0 && (builtIn < 0 || ownPi < builtIn), "own $pi not before the built-in variables: " + string.Join(", ", ed.LastSuggestionTexts.Take(8)));
            Type("pi");
            Check(ed.SelectedSuggestionText == "$pi", "after '$pi' selected: " + ed.SelectedSuggestionText);
            ed.CloseCompletion();
            Type("*$ra");
            Check(ed.SelectedSuggestionText == "$radius", "after '$ra' selected: " + ed.SelectedSuggestionText);
            ed.CloseCompletion();
            SelfTestLog.Add($"      '$' offers {ed.LastSuggestionCount} variables, own first: {string.Join(" ", ed.LastSuggestionTexts.Take(4))} …");

            // [Math]:: offers the static methods and constants; "[Ma" the type names
            Put("\n$umfang = [Math]:");
            Type(":");
            Check(ed.IsCompletionOpen && ed.LastSuggestionKind == PSDebugger.Core.Editing.SuggestKind.StaticMember
                  && ed.LastSuggestionTexts.Contains("Round") && ed.LastSuggestionTexts.Contains("PI"), "[Math]:: did not offer Round/PI: " + string.Join(", ", ed.LastSuggestionTexts.Take(8)));
            Type("Ro");
            Check(ed.SelectedSuggestionText == "Round", "after '[Math]::Ro' selected: " + ed.SelectedSuggestionText);
            SelfTestLog.Add($"      '[Math]::' offers {ed.LastSuggestionCount} entries: {string.Join(" ", ed.LastSuggestionTexts.Take(6))} …");
            ed.CloseCompletion();
            Put("\n$x = [");
            Type("Ma");
            Check(ed.IsCompletionOpen && ed.LastSuggestionKind == PSDebugger.Core.Editing.SuggestKind.TypeName && ed.SelectedSuggestionText == "Math",
                "'[Ma' did not offer Math: " + ed.SelectedSuggestionText);
            ed.CloseCompletion();
            }
            finally { ed.CloseCompletion(); ed.Text = before; }
            Check(ed.Text == before, "test text not restored");
        }));
        await step("ide: middle-click auto-scroll (scrolls only the view)", () => sync(() =>
        {
            var ed = doc!.Editor;
            var before = ed.Text;
            ed.Text = string.Join("\n", Enumerable.Range(1, 400).Select(i => $"# Zeile {i}"));
            ed.ScrollToHome();
            ed.UpdateLayout();
            var sv = PSDebugger.Gui.Services.AutoScroll.FindScrollable(ed.TextArea.TextView);
            Check(sv != null, "no scrollable view found for the editor");
            Check(PSDebugger.Gui.Services.AutoScroll.Start(sv!, new Point(60, 60), captureMouse: false), "auto-scroll did not start");
            Check(!PSDebugger.Gui.Services.AutoScroll.StepForTest(new Point(60, 66), 0.1), "scrolled inside the dead zone");
            Check(PSDebugger.Gui.Services.AutoScroll.StepForTest(new Point(60, 260), 0.1) && sv!.VerticalOffset > 0, "did not scroll down");
            var down = sv!.VerticalOffset;
            Check(PSDebugger.Gui.Services.AutoScroll.StepForTest(new Point(60, 0), 0.05) && sv.VerticalOffset < down, "did not scroll back up");
            SelfTestLog.Add($"      scrolled to {down:0} px in 0.1 s, back to {sv.VerticalOffset:0} px");
            PSDebugger.Gui.Services.AutoScroll.Stop();
            Check(!PSDebugger.Gui.Services.AutoScroll.IsActive, "auto-scroll did not stop");
            Check(ed.Text.StartsWith("# Zeile 1\n", StringComparison.Ordinal), "text was changed by scrolling");
            ed.Text = before;
        }));
        await RunLearningSelfTest(step, sync, doc!);
        await step("ide: close in-memory document", () => sync(() =>
        {
            Check(doc!.Text == sample, "test document text was not restored");
            _docs.Remove(doc); // never saved: it only existed in memory
        }));
    }
}
