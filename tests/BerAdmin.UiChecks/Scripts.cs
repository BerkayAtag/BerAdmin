// The page on which scripts are written and run, on a computer that exists only here, and then the same scripts on real ones.
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BerAdmin.Core;
using BerAdmin.Desktop;
using BerAdmin.Desktop.Views;
using ICSharpCode.AvalonEdit.Highlighting;

internal static partial class Program
{
    /// <summary>Opens the page of scripts from the bar.</summary>
    internal static (ToolPane Pane, ScriptPanel Panel) ScriptPage(MainWindow window)
    {
        Press(window.Session.Script);
        var pane = window.Desk!.Tools.Single(t => t.Tool.Id == "PowerShellIse");
        Until(() => pane.IsLoaded && pane.Current is not null, 10);
        return (pane, (ScriptPanel)pane.Current!);
    }

    private static void Hit(UIElement on, Key key) =>
        on.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    /// <summary>What the editor makes of a line: each colored part with the name of its color.</summary>
    private static string Painted(string code, int line = 1)
    {
        var document = new ICSharpCode.AvalonEdit.Document.TextDocument(code);
        using var highlighter = new DocumentHighlighter(document, ScriptPanel.Colors.Value);
        return string.Join(" ", highlighter.HighlightLine(line).Sections.Where(s => s.Color?.Name is { Length: > 0 }).Select(s => s.Color.Name + "=" + document.GetText(s)));
    }

    private static void Scripts(MainWindow window)
    {
        // ----- What is colored, and what is not.
        foreach (var (code, line, expected) in new[]
        {
            ("if ($a) { Get-Service $env:NAME }", 1, "Keyword=if Variable=$a Command=Get-Service Variable=$env:NAME"),
            ("$x = 5 # not 'a string'", 1, "Variable=$x Comment=# not 'a string'"),
            ("ab#cd <# one", 1, "Comment=<# one"),
            ("<# one\nif #> if", 2, "Comment=if #> Keyword=if"),
            ("'it''s $a' + 1", 1, "String='it''s $a'"),
            ("\"a `\" $b \"\"c\"\" $($d)\" $e", 1, "String=\"a `\" $b \"\"c\"\" $($d)\" Variable=$b Variable=$d Variable=$e"),
            ("@\"\nsay \"hi\" $a\n\"@; exit", 2, "String=say \"hi\" $a Variable=$a"),
            ("@\"\nsay \"hi\" $a\n\"@; exit", 3, "String=\"@ Keyword=exit"),
            ("$a.Process(); Do-It -in 3 | % { $_.End }", 1, "Variable=$a Command=Do-It Variable=$_"),
            ("Copy-Item @options; IF (1) {}", 1, "Command=Copy-Item Variable=@options Keyword=IF")
        })
            Check($"colors of {code.Split('\n')[line - 1]}: {Painted(code, line)}", Painted(code, line) == expected);

        var computer = new FakeComputer();
        window.Open(computer);
        Pump(300);
        var (desk, session) = (window.Desk!, window.Session);
        var (pane, panel) = ScriptPage(window);
        var draft = ScriptDraft.Kept;
        Check("the script page opens in the main window", window.Front == pane && pane is { IsVisible: true, Own: null, Where: PanePlace.Page, IsLive: false } && pane.Bar.Heading.Text == "PowerShell ISE" && !panel.Heading.IsVisible && pane.Native is null);
        Check("it says where a script runs and as whom", new[] { panel.State.Text, (string)panel.Run.ToolTip }.All(t => t.Contains(FakeComputer.Name) && t.Contains("Atölye yönetici")));
        Check("nothing has been written, so nothing can be lost", draft is { Unsaved: false, Path: null } && panel.FileName.Text == App.Text("ScriptUntitled") && panel.Run.IsEnabled && !panel.Halt.IsEnabled);
        Until(() => panel.Editor.TextArea.IsKeyboardFocused, 3);
        Check("typing can begin at once", panel.Editor.TextArea.IsKeyboardFocused);
        Press(panel.Run);
        Check("an empty script does not run", computer.Scripts.Count == 0 && panel.State.Text == App.Text("ScriptEmpty"));

        // ----- Running.
        var example = FakeAnswers.Script.ReplaceLineEndings("\r\n");
        panel.Editor.Document.Insert(0, example);
        Check("what was typed is marked as not saved", draft.Unsaved && panel.FileName.Text == string.Format(App.Text("ScriptUnsaved"), App.Text("ScriptUntitled")));
        Hit(panel.Editor, Key.F5);
        Until(() => !pane.IsLive, 10);
        var printed = panel.Output.Text;
        Check("F5 runs the whole script on the computer", computer.Scripts is [var (sent, columns)] && sent == example && columns is >= 80 and <= 200);
        Check("the answer is shown without its signs", printed.Contains("\nStopped Spooler    Print Spooler\n") && !printed.Contains('\u0001') && printed.Contains("\n" + App.Text("ScriptWarning") + " Hizmet 'Print Spooler'") && printed.EndsWith(FakeComputer.Name + " yazdırmaya hazır.\n"));
        Check("it says how the script ended: " + panel.State.Text, panel.State.Text.StartsWith(App.Text("ScriptDone").Split('{')[0]) && panel.State.Text.EndsWith(string.Format(App.Text("ScriptErrors"), 1)));
        Pump(100);
        panel.Output.ScrollToHome();
        Pump(100);
        Check("errors, warnings and colors look as they do on the console", Colored(panel.Output, c => c is { R: > 180, G: < 110, B: < 130 }) > 100 && Colored(panel.Output, c => c is { R: < 130, G: > 170, B: > 170 }) > 50);
        Check("the text is colored as code", Colored(panel.Editor, c => c is { R: < 90, G: < 150, B: > 160 }) > 50 && Colored(panel.Editor, c => c is { R: > 150, G: < 90, B: < 110 }) > 20 && Colored(panel.Editor, c => c is { R: < 90, G: > 100, B: < 120 }) > 50);
        Check("the log holds the output and not the script", App.Log.Entries[^1] is { } entry && entry.Title.Contains("PowerShell ISE") && entry.Title.Contains(FakeComputer.Name) && entry.Command == App.Text("ScriptUntitled") && entry.Output.Contains("Print Spooler") && !entry.Output.Contains("foreach") && entry.Outcome == panel.State.Text);
        panel.Editor.ScrollToHome();
        Shot(pane, folder, "powershell-ise");

        var third = panel.Editor.Document.GetLineByNumber(5);
        panel.Editor.CaretOffset = third.Offset + 3;
        Hit(panel.Editor, Key.F8);
        Until(() => !pane.IsLive, 10);
        Check("F8 runs the line of the cursor, at its place", computer.Scripts[^1].Text == "\n\n\n\n" + panel.Editor.Document.GetText(third) && App.Log.Entries[^1].Command == string.Format(App.Text("ScriptPart"), App.Text("ScriptUntitled"), 5, 5));
        panel.Editor.Select(third.Offset + 10, third.Length - 10 + 2 + panel.Editor.Document.GetLineByNumber(6).Length);
        Press(panel.RunChosen);
        Until(() => !pane.IsLive, 10);
        Check("and what is selected, when something is", computer.Scripts[^1].Text == "\n\n\n\n" + new string(' ', 10) + panel.Editor.SelectedText && panel.Editor.SelectedText.StartsWith("Format-Table") && panel.Output.Text == "tek satır\n");
        panel.Editor.Select(0, 0);

        // ----- Something that takes long.
        computer.Hold = new();
        Hit(panel, Key.F5);
        Until(() => panel.Output.Text.Contains("Print Spooler"), 5);
        Check("the output appears while the script runs", pane.IsLive && panel.Output.Text.Contains("Print Spooler") && panel.State.Text == App.Text("OutcomeRunning") && !panel.Run.IsEnabled && !panel.RunChosen.IsEnabled && panel.Halt.IsEnabled);
        var count = computer.Scripts.Count;
        Hit(panel, Key.F5);
        Check("it does not start a second time", computer.Scripts.Count == count);
        Press(pane.Bar.Back);
        Pump(50);
        Check("going back does not stop it, and a light says that it runs", pane is { IsVisible: false, IsClosed: false, IsLive: true } && window.Overview.IsVisible && session.ScriptLight.IsVisible);
        var question = "";
        window.Confirm = message => { question = message; return false; };
        Press(session.Close);
        Pump(100);
        Check("nobody disconnects over a running script without being asked", question.Contains(pane.Title) && pane.IsLive && window.Desk == desk && !computer.Disposed);
        question = "";
        window.Close();
        Pump(100);
        Check("nor closes BerAdmin", question.Contains(pane.Title) && window.IsVisible && pane.IsLive);
        Check("its button brings it back", ScriptPage(window).Pane == pane && window.Front == pane && pane.IsVisible);
        var canceled = computer.Canceled;
        Press(panel.Halt);
        Until(() => !pane.IsLive, 5);
        Check("it can be stopped", computer.Canceled == canceled + 1 && panel.State.Text == App.Text("ScriptStopped") && panel.Run.IsEnabled && !panel.Halt.IsEnabled && !session.ScriptLight.IsVisible && App.Log.Entries[^1].Outcome == App.Text("ScriptStopped") && panel.Output.Text.Contains("Print Spooler"));
        computer.Hold = null;
        Press(pane.Bar.Back);
        Check("what it has printed is still there afterwards", !pane.IsClosed && ScriptPage(window).Pane == pane && panel.Output.Text.Contains("Print Spooler"));

        computer.Fail = new RemoteFailure("ScriptBrokenOff");
        Press(panel.Run);
        Pump(200);
        Check("a failure is explained", panel.State.Text == App.Text("ScriptFailed") && panel.Output.Text.Trim() == App.Text("ScriptBrokenOff") && panel.Run.IsEnabled);
        computer.Fail = null;

        void Write(string text) { panel.Confirm = _ => true; panel.StartNew(); panel.Editor.Document.Insert(0, text); Press(panel.Run); Until(() => !pane.IsLive, 60); }
        Write("Clear-Host; exit 5");
        Check("a script can clear the output, and its exit code is said", panel.Output.Text == "sonra\n" && panel.State.Text.EndsWith(string.Format(App.Text("ScriptExit"), 5)));
        var clock = Stopwatch.StartNew();
        Write("flood");
        Console.WriteLine($"  60000 lines after {clock.Elapsed.TotalSeconds:N1} s: {panel.State.Text}");
        Check("endless output does not fill the memory", panel.Output.Document.LineCount == ScriptPanel.MostLines + 1 && panel.Output.Text.EndsWith("satır 60000\n") && panel.State.Text.Contains(string.Format(App.Text("ScriptShortened"), ScriptPanel.MostLines)));
        Pump(100);
        Check("the end of it is what is seen", panel.Output.VerticalOffset + panel.Output.ViewportHeight >= panel.Output.ExtentHeight - 20);
        Press(panel.Erase);
        Check("the output can be cleared", panel.Output.Text == "");

        // ----- Files.
        var work = Directory.CreateTempSubdirectory("beradmin-scripts").FullName;
        var (one, old, asked) = (Path.Combine(work, "denetim.ps1"), Path.Combine(work, "eski.ps1"), "");
        panel.StartNew();
        panel.Editor.Document.Insert(0, "'ğüşıöç'\r\n");
        panel.AskSave = name => { asked = name; return null; };
        Press(panel.Save);
        Check("a file that was not chosen is not written", draft is { Unsaved: true, Path: null } && Directory.GetFiles(work).Length == 0);
        panel.AskSave = name => { asked = name; return one; };
        Press(panel.Save);
        Check("a new script is saved so that Windows PowerShell can read its letters", File.ReadAllBytes(one).AsSpan().StartsWith(Encoding.UTF8.Preamble) && File.ReadAllText(one) == "'ğüşıöç'\r\n" && !draft.Unsaved && panel.FileName.Text == "denetim.ps1" && panel.State.Text.Contains(one));
        panel.AskSave = _ => throw new InvalidOperationException("Asked again.");
        panel.Editor.Document.Insert(0, "# ");
        Check("a change is noticed", draft.Unsaved && panel.FileName.Text == string.Format(App.Text("ScriptUnsaved"), "denetim.ps1"));
        Press(panel.Save);
        Check("the next time it goes to the same file", File.ReadAllText(one) == "# 'ğüşıöç'\r\n" && !draft.Unsaved);
        panel.Editor.Document.Insert(0, "x");
        panel.Editor.Undo();
        Check("what was undone does not count as a change", !draft.Unsaved);

        // 1254 is what Turkish editors without Unicode write; this machine may read it as something else, but writes the same back.
        var bytes = Encoding.GetEncoding(0).GetBytes("'\u00fc\u00f6'\r\n");
        File.WriteAllBytes(old, bytes);
        panel.Editor.Document.Insert(0, "y");
        question = "";
        panel.Confirm = message => { question = message; return false; };
        panel.AskOpen = () => old;
        Press(panel.Load);
        Check("opening another file asks before it drops a change", question.Contains("denetim.ps1") && draft.Name == "denetim.ps1" && panel.Editor.Text.StartsWith("y#"));
        panel.Confirm = _ => true;
        Press(panel.Load);
        Check("a file of an old editor is read as it is meant", panel.Editor.Text == "'\u00fc\u00f6'\r\n" && draft is { Unsaved: false, Name: "eski.ps1" } && panel.FileName.Text == "eski.ps1");
        panel.Editor.Document.Insert(0, "#");
        Press(panel.Save);
        Check("and written back the way it was", File.ReadAllBytes(old).AsSpan(1).SequenceEqual(bytes));
        panel.AskOpen = () => Path.Combine(work, "yok.ps1");
        Press(panel.Load);
        Check("a file that cannot be read is said, and the text stays", panel.State.Text.StartsWith("yok.ps1") && draft.Name == "eski.ps1" && panel.Editor.Text.StartsWith('#'));
        using (var large = File.Create(Path.Combine(work, "buyuk.ps1"))) large.SetLength(ScriptFile.Longest + 1L);
        panel.OpenFile(Path.Combine(work, "buyuk.ps1"));
        Check("nor does something that is no script freeze the page", panel.State.Text == string.Format(App.Text("ScriptTooLong"), "buyuk.ps1") && draft.Name == "eski.ps1");
        panel.AskSave = _ => work;
        Press(panel.SaveAs);
        Check("a file that cannot be written is said", panel.State.Text.StartsWith(Path.GetFileName(work)) && draft.Name == "eski.ps1");

        // ----- The script outlives its page.
        panel.Editor.Document.Insert(0, "# yarım\r\n");
        var text = panel.Editor.Text;
        window.Confirm = _ => true;
        Press(session.Close);
        Pump(200);
        Check("disconnecting closes the page", pane.IsClosed && computer.Disposed && Desk.Everything.Count == 0);
        question = "";
        window.Confirm = message => { question = message; return false; };
        window.Close();
        Pump(100);
        Check("BerAdmin does not close over a script that is not saved without asking", window.IsVisible && question.Contains("eski.ps1"));
        window.Confirm = _ => true;
        var other = new FakeComputer { AccountName = "İkinci yönetici" };
        window.Open(other);
        Pump(200);
        (pane, panel) = ScriptPage(window);
        Check("the same script is there for the next computer", panel.Editor.Text == text && draft.Unsaved && panel.FileName.Text == string.Format(App.Text("ScriptUnsaved"), "eski.ps1") && panel.State.Text.Contains("İkinci yönetici") && panel.Output.Text == "");
        Press(panel.Run);
        Until(() => !pane.IsLive, 10);
        Check("and runs there", other.Scripts is [var (there, _)] && there == text);

        // ----- Another theme, and a window of its own.
        panel.Confirm = _ => true;
        panel.StartNew();
        panel.Editor.Document.Insert(0, example);
        Press(panel.Run);
        Until(() => !pane.IsLive, 10);
        App.SetTheme(true);
        Pump(200);
        Check("the colors follow the theme", Colored(panel.Editor, c => c is { R: < 140, G: > 150, B: > 220 }) > 50 && Colored(panel.Editor, c => c is { R: > 230, G: > 230, B: > 230 }) > 20);
        panel.Editor.ScrollToHome();
        panel.Output.ScrollToHome();
        Shot(pane, folder, "powershell-ise-koyu");
        App.SetTheme(false);
        printed = panel.Output.Text;
        Press(pane.Bar.Move);
        Pump(300);
        Check("the page can be taken out into a window of its own", pane is { IsVisible: true, Own.IsVisible: true } && pane.Own.Title == "PowerShell ISE · " + FakeComputer.Name && panel.Output.Text == printed && panel.Editor.Text == example && panel.Heading.IsVisible);
        Shot(pane, folder, "powershell-ise-ayri-pencere");
        var own = pane.Own!;
        other.Hold = new();
        Press(panel.Run);
        var (confirm, allowed) = (PaneWindow.Confirm, false);
        PaneWindow.Confirm = (_, message) => { question = message; return allowed; };
        own.Close();
        Pump(100);
        Check("its window does not close over a running script without asking", question.Contains(pane.Caption) && pane is { IsClosed: false, IsLive: true } && own.IsVisible);
        Press(panel.Halt);
        Until(() => !pane.IsLive, 5);
        (other.Hold, question) = (null, "");
        (own.Width, own.Height) = (own.MinWidth, own.MinHeight);
        Pump(200);
        Check("at its smallest nothing is cut off", new FrameworkElement[] { panel.Run, panel.RunChosen, panel.Halt, panel.Fresh, panel.Load, panel.Save, panel.SaveAs, panel.Copy, panel.Erase, panel.State }.All(e => new Rect(panel.RenderSize).Contains(e.TransformToAncestor(panel).TransformBounds(new Rect(e.RenderSize)))) &&
            panel.Editor.ActualHeight > 60 && panel.Output.ActualHeight > 40);
        Shot(pane, folder, "powershell-ise-kucuk");
        own.Close();
        Pump(100);
        PaneWindow.Confirm = confirm;
        Check("closing its window closes the page and keeps the script", pane.IsClosed && draft.Unsaved && question == "");
        panel = ScriptPage(window).Panel;
        panel.Confirm = _ => true;
        panel.StartNew();
        Press(window.Desk!.Tools.Single().Bar.Back);
        Check("an empty page closes on the way back", Desk.Everything.Count == 0 && !draft.Unsaved);
        window.Leave();
        Directory.Delete(work, recursive: true);
    }
}

/// <summary>What the page of scripts runs, on a real computer: how it arrives there, and how its answer comes back.</summary>
internal static class Scripts
{
    private const string First = """"
        param([string]$Ad = 'ğüşıöç İ')
        function Say([string]$what) { "soyle: $what" }
        Say "$Ad ""tırnak"" 'tek'"
        [Environment]::MachineName + '/' + [Environment]::UserName
        @"
        here $Ad
        "@
        Write-Host 'mavi' -ForegroundColor Cyan
        Write-Warning 'dikkat'
        Get-Item 'C:\no such file'
        'after the error'
        [pscustomobject]@{ Name = 'a'; Value = 1 }, [pscustomobject]@{ Name = 'bcd'; Value = 22 }
        & "$env:SystemRoot\System32\cmd.exe" /c "echo from cmd& echo to error 1>&2"
        1..3 | ForEach-Object { "adım $_"; Start-Sleep -Milliseconds 1200 }
        [Console]::Write('no end of line')
        exit 5
        """";

    internal static (int? Exit, List<(ScriptLine Line, double At)> Heard, string Failure) Run(IConnectedComputer computer, string script, CancellationToken cancellation = default, Action<string>? also = null)
    {
        var heard = new List<(ScriptLine, double)>();
        var clock = Stopwatch.StartNew();
        try
        {
            var exit = Task.Run(() => computer.ScriptAsync(script, 120, raw =>
            {
                var line = UserScript.Read(raw);
                lock (heard) heard.Add((line, clock.Elapsed.TotalSeconds));
                also?.Invoke(line.Text);
            }, cancellation)).GetAwaiter().GetResult();
            return (exit, heard, "");
        }
        catch (OperationCanceledException) { return (null, heard, "canceled"); }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e) || e is System.ComponentModel.Win32Exception) { return (null, heard, ConnectedComputerExtensions.Explain(e)); }
    }

    /// <summary>What a script writes to the console itself goes past the limit that the script is given for its output.</summary>
    internal static void Endless(Action<string, bool> check, IConnectedComputer computer)
    {
        var clock = Stopwatch.StartNew();
        var (exit, heard, failure) = Run(computer, "while ($true) { [Console]::WriteLine('x' * 4096) }");
        Console.WriteLine($"  endless output: {heard.Count} lines, {clock.Elapsed.TotalSeconds:N1} s, {failure}");
        check("a script that would fill the disk of the target is stopped", exit is null && failure == App.Text("ScriptTooMuch"));
    }

    /// <param name="who">What the computer and the account call themselves, with a / between them.</param>
    internal static void Work(Action<string, bool> check, IConnectedComputer computer, string who)
    {
        var way = computer.Route.Length > 0 ? computer.Route : "this computer";
        // Longer than any command line may be.
        var script = First.ReplaceLineEndings("\r\n") + "\r\n" + string.Concat(Enumerable.Range(1, 400).Select(i => $"# line {i} says \"nothing\" & 'ğ' | <> ^ %\r\n"));
        var (exit, heard, failure) = Run(computer, script);
        Console.WriteLine($"  a script over {way}: {exit} {failure}");
        foreach (var (line, at) in heard) Console.WriteLine($"    {at,5:N1} {line.Kind} {line.Text}");
        bool Said(char kind, string text) => heard.Any(h => h.Line.Kind == kind && h.Line.Text.TrimEnd() == text);
        double When(string text) => heard.FirstOrDefault(h => h.Line.Text == text).At;
        check($"a long script runs over {way} and hands back its exit code", exit == 5);
        check($"its letters and quotes arrive over {way} as they are", Said(' ', "soyle: ğüşıöç İ \"tırnak\" 'tek'") && Said(' ', "here ğüşıöç İ"));
        check($"it runs over {way} as the account", heard.Any(h => h.Line.Text.Equals(who, StringComparison.OrdinalIgnoreCase)));
        check($"colors, warnings and errors are told apart over {way}", heard.Any(h => h.Line is { Text: "mavi", Color: 14 }) && Said('?', "dikkat") && heard.Count(h => h.Line.Kind == '!') == 1 && heard.Any(h => h.Line.Kind == '!' && h.Line.Text.Contains("no such file")) && heard.Any(h => h.Line.Kind == '.'));
        check($"it goes on after an error over {way}, and everything keeps its order", heard.FindIndex(h => h.Line.Kind == '!') < heard.FindIndex(h => h.Line.Text == "after the error") && heard.FindIndex(h => h.Line.Text == "after the error") < heard.FindIndex(h => h.Line.Text.StartsWith("bcd")) && heard.FindIndex(h => h.Line.Text.StartsWith("bcd")) < heard.FindIndex(h => h.Line.Text.TrimEnd() == "from cmd"));
        check($"tables and other programs are shown over {way}", heard.Any(h => h.Line.Text.TrimEnd() == "bcd     22") && Said(' ', "from cmd") && Said(' ', "to error"));
        // Through WinRM there is no console to write to.
        check($"what goes to the console itself arrives over {way}", computer.Route == "WinRM" || Said(' ', "no end of line"));
        check($"its lines arrive over {way} while it runs", When("adım 3") - When("adım 1") > 0.6);

        (exit, heard, failure) = Run(computer, "'one'\r\nif (");
        Console.WriteLine($"  a broken script over {way}: {exit} {failure} {string.Join(" / ", heard.Select(h => h.Line.Kind + h.Line.Text))}");
        check($"a script that is no PowerShell says so over {way} and does nothing", exit == 0 && heard.Count > 0 && heard[0].Line.Kind == '!' && !Said(' ', "one"));
        (exit, heard, failure) = Run(computer, UserScript.Part("Get-Item 'C:\\no such file'", 40, 5));
        check($"an error of a part names the line of the whole over {way}: {string.Join(" / ", heard.Select(h => h.Line.Text).Where(t => t.Contains(':')).Take(2))}", exit == 0 && heard.Any(h => h.Line.Text.Contains(":40 ") && h.Line.Text.TrimEnd().EndsWith(":5")));

        // The question itself must not count as an answer to it.
        string Left(string address) => Separate.Ask(computer, $"@(Get-CimInstance Win32_Process | Where-Object {{ $_.CommandLine -like '*{address}*' -and $_.Name -eq 'PING.EXE' }}).Count").Text;
        using var stop = new CancellationTokenSource();
        var clock = new Stopwatch();
        var pings = "";
        var run = Task.Run(() => Run(computer, "'started'\r\n& \"$env:SystemRoot\\System32\\PING.EXE\" -n 600 127.0.0.8", stop.Token, line => { if (line.Contains("127.0.0.8")) Volatile.Write(ref pings, line); }));
        var runs = Acceptance.Until(60, () => Volatile.Read(ref pings).Length > 0 || run.IsCompleted) && Left("127.0.0.8") == "1";
        clock.Start();
        stop.Cancel();
        var end = run.GetAwaiter().GetResult();
        Console.WriteLine($"  stopped over {way} after {clock.Elapsed.TotalSeconds:N1} s: {pings} {end.Failure}");
        check($"a script can be stopped over {way}", runs && end.Failure == "canceled" && clock.Elapsed.TotalSeconds < 15);
        check($"and what it has started ends there over {way}", Acceptance.Until(60, () => Left("127.0.0.8") == "0"));

        // Given up while it may still be on its way: then it must not begin after all, or not go on.
        var ends = new List<string>();
        foreach (var wait in new[] { 100, 900, 1700 })
        {
            using var early = new CancellationTokenSource(wait);
            ends.Add(Run(computer, "& \"$env:SystemRoot\\System32\\PING.EXE\" -n 600 127.0.0.9", early.Token).Failure);
        }
        Thread.Sleep(12_000);
        check($"a script that was given up at once does not go on over {way}", ends.All(e => e == "canceled") && Acceptance.Until(60, () => Left("127.0.0.9") == "0"));
    }

    /// <summary>The window has gone and with it everybody who could hear of the end.</summary>
    internal static void Leaving(Action<string, bool> check, IConnectedComputer computer)
    {
        using var last = new CancellationTokenSource();
        var begun = false;
        var run = computer.ScriptAsync("& \"$env:SystemRoot\\System32\\PING.EXE\" -n 600 127.0.0.10", 120, line => { if (line.Contains("127.0.0.10")) Volatile.Write(ref begun, true); }, last.Token);
        Program.Until(() => Volatile.Read(ref begun) || run.IsCompleted, 60);
        var all = Process.GetProcessesByName("PING").Length;
        last.Cancel();
        Unfinished.Wait();
        var left = Process.GetProcessesByName("PING").Length;
        Program.Until(() => run.IsCompleted, 10);
        check($"BerAdmin ends its scripts before it is gone ({all}, {left})", begun && all > 0 && left == all - 1 && run.IsCanceled);

        // Over WinRM the one that was given up is over at once, and another one ends it on the target.
        var ended = false;
        _ = Unfinished.Run(async () => { await Task.Delay(200); _ = Unfinished.Run(async () => { await Task.Delay(700); return ended = true; }); return true; });
        Unfinished.Wait();
        check("BerAdmin waits for what ends a command as well", ended);
    }
}
