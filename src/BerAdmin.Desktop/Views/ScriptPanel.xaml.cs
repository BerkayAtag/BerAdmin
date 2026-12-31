using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using BerAdmin.Core;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.Win32;

namespace BerAdmin.Desktop.Views;

/// <summary>
/// The script that the user is writing. It stays when its page closes and when BerAdmin connects to another computer, where
/// the same script can run next. BerAdmin never writes it to a file by itself.
/// </summary>
internal sealed class ScriptDraft
{
    public static ScriptDraft Kept { get; } = new();

    public TextDocument Document { get; } = new();
    /// <summary>The file it was opened from or saved to; null for a new one.</summary>
    public string? Path { get; private set; }
    private Encoding? encoding;

    /// <summary>There is something that no file has.</summary>
    public bool Unsaved => !Document.UndoStack.IsOriginalFile && (Path is not null || Document.TextLength > 0);
    public string Name => Path is null ? App.Text("ScriptUntitled") : System.IO.Path.GetFileName(Path);

    public void Put(ScriptFile file, string? path)
    {
        (Path, encoding) = (path, file.Encoding);
        Document.Text = file.Text;
        Document.UndoStack.ClearAll();
        Document.UndoStack.MarkAsOriginalFile();
    }

    public void SaveTo(string path)
    {
        File.WriteAllBytes(path, new ScriptFile(Document.Text, encoding).Write());
        Path = path;
        Document.UndoStack.MarkAsOriginalFile();
    }
}

/// <summary>
/// Writes, opens, saves and runs PowerShell scripts, as Windows' own ISE does. The files are those of this computer; the
/// script runs on the connected one, as the chosen account.
/// </summary>
public partial class ScriptPanel : UserControl, IToolPanel
{
    /// <summary>What stays of the output, the most that is drawn at a time, and the longest line, all so that the page keeps moving.</summary>
    internal const int MostLines = 20_000;
    private const int MostAtOnce = 2_000, LongestLine = 20_000;
    private const int ErrorInk = 9, WarningInk = 11;

    private readonly ConcurrentQueue<ScriptLine> waiting = new();
    private readonly List<int> inks = [];
    private readonly DispatcherTimer beat = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly ScriptDraft draft = ScriptDraft.Kept;
    private IConnectedComputer? computer;
    private CancellationTokenSource? active;
    private int errors;
    private bool dropped;
    /// <summary>What the line under the editor says, so that it can be said again in another language.</summary>
    private Func<string> said;

    /// <summary>Replaced in checks, where nobody answers a question.</summary>
    internal Func<string, bool> Confirm { get; set; }
    internal Func<string?> AskOpen { get; set; }
    internal Func<string, string?> AskSave { get; set; }

    public ScriptPanel()
    {
        InitializeComponent();
        Confirm = message => Ui.Confirm(Window.GetWindow(this), App.Text("Tool_PowerShellIse"), message);
        AskOpen = () => new OpenFileDialog { Filter = Filter } is var dialog && dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
        AskSave = name => new SaveFileDialog { Filter = Filter, FileName = name, DefaultExt = ".ps1" } is var dialog && dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
        said = Ready;
        foreach (var editor in new[] { Editor, Output })
        {
            editor.Options.EnableHyperlinks = editor.Options.EnableEmailHyperlinks = editor.Options.AllowScrollBelowDocument = false;
            // What is selected keeps its colors, as in the text boxes of the other pages.
            editor.TextArea.SelectionBrush = new SolidColorBrush(SystemColors.HighlightColor) { Opacity = 0.4 };
            (editor.TextArea.SelectionForeground, editor.TextArea.SelectionBorder, editor.TextArea.SelectionCornerRadius) = (null, null, 0);
            editor.TextArea.SetResourceReference(TextArea.ForegroundProperty, editor == Editor ? "Text" : "ConsoleText");
        }
        Editor.Options.ConvertTabsToSpaces = true;
        // Between the numbers and the text the editor draws a dotted line. Room tells them apart as well.
        foreach (var line in Editor.TextArea.LeftMargins.OfType<System.Windows.Shapes.Line>()) (line.Stroke, line.Margin) = (null, new(6, 0, 6, 0));
        Editor.SyntaxHighlighting = Colors.Value;
        Editor.Document = draft.Document;
        Output.Document.UndoStack.SizeLimit = 0;
        Output.TextArea.TextView.LineTransformers.Add(new Inks(inks));
        draft.Document.UndoStack.PropertyChanged += DraftChanged;
        beat.Tick += (_, _) => Flush(MostAtOnce);
        App.LanguageChanged += Render;
        Loaded += (_, _) => Focus(Editor);
        Render();
    }

    private static string Filter => App.Text("ScriptFiles") + "|*.ps1;*.psm1;*.psd1|" + App.Text("ScriptAnyFile") + "|*.*";
    private static CultureInfo Culture => CultureInfo.GetCultureInfo(App.English ? "en-US" : "tr-TR");
    private static void Focus(TextEditor editor) => editor.TextArea.Focus();

    internal Task Open(IConnectedComputer next)
    {
        computer = next;
        Render();
        return Task.CompletedTask;
    }

    /// <summary>To the text, unless the user is at another part of this page.</summary>
    internal void Enter() { if (!IsKeyboardFocusWithin) Focus(Editor); }

    public bool Busy => active is not null;
    internal bool IsUsed => draft.Document.TextLength > 0 || Output.Document.TextLength > 0;
    public event Action? BusyChanged;

    /// <summary>For good: the tool is closing. The text stays for the next time.</summary>
    public void Stop()
    {
        App.LanguageChanged -= Render;
        draft.Document.UndoStack.PropertyChanged -= DraftChanged;
        beat.Stop();
        active?.Cancel();
        computer = null;
    }

    private void DraftChanged(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(UndoStack.IsOriginalFile)) Label(); }

    private void Label()
    {
        FileName.Text = draft.Unsaved ? string.Format(App.Text("ScriptUnsaved"), draft.Name) : draft.Name;
        FileName.ToolTip = draft.Path;
    }

    private void Render()
    {
        Label();
        State.Text = said();
        if (computer is null) return;
        Run.ToolTip = string.Format(App.Text("ScriptRunHelp"), Titles.Name(computer), computer.AccountName);
        RunChosen.ToolTip = App.Text("ScriptRunChosenHelp");
    }

    private string Ready() => computer is null ? "" : string.Format(App.Text("ScriptReady"), Titles.Name(computer), computer.AccountName);
    private void Say(Func<string> what) { said = what; State.Text = what(); }
    private void Say(string key, params object[] with) => Say(() => string.Format(App.Text(key), with));

    // ----- The file.

    private bool MayLose() => !draft.Unsaved || Confirm(string.Format(App.Text("ScriptLoseAsk"), draft.Name));

    internal void StartNew()
    {
        if (!MayLose()) return;
        Take(new("", null), null);
        Say(Ready);
    }

    internal void OpenFile(string? path)
    {
        if (path is null || !MayLose()) return;
        try
        {
            if (new FileInfo(path).Length > ScriptFile.Longest) { Say("ScriptTooLong", Path.GetFileName(path)); return; }
            // 0 is the code page of this computer for programs without Unicode.
            Take(ScriptFile.Read(File.ReadAllBytes(path), Encoding.GetEncoding(0)), path);
            Say(Ready);
        }
        catch (Exception e) when (Refused(e)) { Say("ScriptUnread", Path.GetFileName(path), e.Message); }
    }

    private void Take(ScriptFile file, string? path)
    {
        draft.Put(file, path);
        Label();
        Editor.CaretOffset = 0;
        Editor.ScrollToHome();
        Focus(Editor);
    }

    internal void SaveFile(bool elsewhere)
    {
        if ((elsewhere ? null : draft.Path) is not { } path && (path = AskSave(draft.Path is null ? "" : draft.Name)) is null) return;
        try
        {
            draft.SaveTo(path);
            Label();
            Say("ScriptSaved", path);
        }
        catch (Exception e) when (Refused(e)) { Say("ScriptUnwritten", Path.GetFileName(path), e.Message); }
    }

    private static bool Refused(Exception e) => e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException;

    // ----- Running.

    internal Task RunAllAsync() => RunAsync(draft.Document.Text, draft.Name);

    /// <summary>What is selected, or the line of the cursor when nothing is.</summary>
    internal Task RunChosenAsync()
    {
        var line = draft.Document.GetLineByOffset(Editor.CaretOffset);
        var (start, text) = Editor.SelectionLength > 0 ? (Editor.SelectionStart, Editor.SelectedText) : (line.Offset, draft.Document.GetText(line));
        if (string.IsNullOrWhiteSpace(text)) return RunAsync("", "");
        var place = draft.Document.GetLocation(start);
        return RunAsync(UserScript.Part(text, place.Line, place.Column), string.Format(App.Text("ScriptPart"), draft.Name, place.Line, draft.Document.GetLineByOffset(start + text.Length).LineNumber));
    }

    /// <param name="name">What the session log calls it. The text itself, which can hold a password, does not go there.</param>
    private async Task RunAsync(string text, string name)
    {
        if (Busy || computer is not { } on) return;
        if (string.IsNullOrWhiteSpace(text)) { Say("ScriptEmpty"); return; }
        using var run = new CancellationTokenSource();
        Follow(run);
        Wipe();
        waiting.Clear();
        (errors, dropped) = (0, false);
        Say("OutcomeRunning");
        beat.Start();
        var clock = Stopwatch.StartNew();
        try
        {
            var code = await on.ScriptAsync(text, Columns, raw => { if (!run.IsCancellationRequested) Hear(raw); }, run.Token);
            End();
            var (took, wrong, shortened) = (clock.Elapsed, errors, dropped);
            Say(() => string.Format(App.Text("ScriptDone"), Took(took)) + (wrong > 0 ? " " + string.Format(App.Text("ScriptErrors"), wrong) : "") +
                (code != 0 ? " " + string.Format(App.Text("ScriptExit"), code) : "") + (shortened ? " " + string.Format(App.Text("ScriptShortened"), MostLines) : ""));
        }
        catch (OperationCanceledException)
        {
            End();
            Say("ScriptStopped");
        }
        catch (Exception e) when (ConnectedComputerExtensions.IsExpected(e) || e is Win32Exception)
        {
            foreach (var line in (e is Win32Exception ? e.Message : ConnectedComputerExtensions.Explain(e)).Split(Environment.NewLine)) waiting.Enqueue(new(UserScript.Error, line));
            End();
            Say("ScriptFailed");
        }
        App.Log.Add(new(DateTimeOffset.Now, Titles.On(App.Text("Tool_PowerShellIse"), on is LocalComputer ? null : on), name, said(), Output.Text));

        void End()
        {
            beat.Stop();
            Flush(int.MaxValue);
            Follow(null);
        }
    }

    private void Follow(CancellationTokenSource? run)
    {
        active = run;
        Run.IsEnabled = RunChosen.IsEnabled = run is null;
        Halt.IsEnabled = run is not null;
        BusyChanged?.Invoke();
    }

    internal void Cancel()
    {
        if (active is not { IsCancellationRequested: false } run) return;
        // Ending it on the other computer takes a moment.
        Halt.IsEnabled = false;
        Say("ScriptStopping");
        run.Cancel();
    }

    /// <summary>As wide as the output is, so that tables fit.</summary>
    private int Columns => (int)Math.Clamp(Output.TextArea.TextView.ActualWidth / Math.Max(1, Output.TextArea.TextView.WideSpaceWidth) - 1, 80, 200);

    private static string Took(TimeSpan time) => time.TotalMinutes < 1 ? string.Format(App.Text("ScriptSeconds"), time.TotalSeconds.ToString("0.0", Culture))
        : time.ToString(time.TotalHours < 1 ? @"m\:ss" : @"h\:mm\:ss", CultureInfo.InvariantCulture);

    // ----- The output. The lines arrive on another thread, and far faster than they can be drawn.

    private void Hear(string raw)
    {
        var line = UserScript.Read(raw);
        if (line.Kind == UserScript.Error) Interlocked.Increment(ref errors);
        waiting.Enqueue(line);
        // Nobody will see them any more.
        while (waiting.Count > MostLines + MostAtOnce && waiting.TryDequeue(out _)) dropped = true;
    }

    private void Flush(int most)
    {
        if (waiting.IsEmpty) return;
        var follow = Output.VerticalOffset + Output.ViewportHeight >= Output.ExtentHeight - 4;
        var text = new StringBuilder();
        for (var count = 0; count < most && waiting.TryDequeue(out var line); count++)
        {
            if (line.Kind == UserScript.Clear) { text.Clear(); Wipe(); continue; }
            var ink = line.Kind switch { UserScript.Error or UserScript.More => ErrorInk, UserScript.Warning or UserScript.Cut => WarningInk, _ => line.Color };
            var words = line.Kind switch { UserScript.Warning => App.Text("ScriptWarning") + " " + line.Text, UserScript.Cut => App.Text("ScriptCut"), _ => line.Text };
            for (var at = 0; at == 0 || at < words.Length; at += LongestLine)
            {
                text.Append(words, at, Math.Min(LongestLine, words.Length - at)).Append('\n');
                inks.Add(ink);
            }
        }
        var document = Output.Document;
        document.Insert(document.TextLength, text.ToString());
        if (inks.Count > MostLines)
        {
            var old = inks.Count - MostLines;
            dropped = true;
            inks.RemoveRange(0, old);
            document.Remove(0, document.GetLineByNumber(old + 1).Offset);
        }
        if (follow) Output.ScrollToEnd();
    }

    private void Wipe()
    {
        inks.Clear();
        Output.Document.Text = "";
    }

    /// <summary>Gives each line of the output the color it was printed in.</summary>
    /// <param name="of">One for each line, by its number in <see cref="TerminalScreen"/>; -1 for the usual one.</param>
    private sealed class Inks(List<int> of) : DocumentColorizingTransformer
    {
        private static readonly Brush[] brushes = [.. Enumerable.Range(0, 16).Select(i => TerminalScreen.Palette(i)).Select(c => Fixed(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)))];
        private static SolidColorBrush Fixed(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length > 0 && line.LineNumber <= of.Count && of[line.LineNumber - 1] is >= 0 and var ink)
                ChangeLinePart(line.Offset, line.EndOffset, part => part.TextRunProperties.SetForegroundBrush(brushes[ink]));
        }
    }

    // ----- The colors of the text.

    internal static Lazy<IHighlightingDefinition> Colors { get; } = new(() =>
    {
        using var reader = XmlReader.Create(typeof(ScriptPanel).Assembly.GetManifestResourceStream("PowerShell.xshd")!);
        var definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
        foreach (var (name, brush) in new[] { ("Comment", "Muted"), ("String", "Good"), ("Variable", "Warn"), ("Keyword", "Accent"), ("Command", "CodeCommand") })
            definition.GetNamedColor(name).Foreground = new ThemeBrush(brush);
        return definition;
    });

    /// <summary>A brush of the theme that is on when the text is drawn.</summary>
    private sealed class ThemeBrush(string key) : HighlightingBrush
    {
        public override Brush GetBrush(ITextRunConstructionContext? context) => (Brush)Application.Current.FindResource(key);
    }

    // ----- Buttons and keys.

    private void FreshClick(object sender, RoutedEventArgs e) => StartNew();
    private void LoadClick(object sender, RoutedEventArgs e) => OpenFile(AskOpen());
    private void SaveClick(object sender, RoutedEventArgs e) => SaveFile(false);
    private void SaveAsClick(object sender, RoutedEventArgs e) => SaveFile(true);
    private void RunClick(object sender, RoutedEventArgs e) => _ = RunAllAsync();
    private void RunChosenClick(object sender, RoutedEventArgs e) => _ = RunChosenAsync();
    private void HaltClick(object sender, RoutedEventArgs e) => Cancel();
    private void EraseClick(object sender, RoutedEventArgs e) => Wipe();
    private void CopyClick(object sender, RoutedEventArgs e) => Say(Ui.TryCopy(Output.Text) ? "Copied" : "CopyFailed");

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        Action? does = (Keyboard.Modifiers, e.Key) switch
        {
            (ModifierKeys.None, Key.F5) => () => _ = RunAllAsync(),
            (ModifierKeys.None, Key.F8) => () => _ = RunChosenAsync(),
            (ModifierKeys.Control, Key.Cancel) => Cancel,
            (ModifierKeys.Control, Key.N) => StartNew,
            (ModifierKeys.Control, Key.O) => () => OpenFile(AskOpen()),
            (ModifierKeys.Control, Key.S) => () => SaveFile(false),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => () => SaveFile(true),
            _ => null
        };
        if (does is null) return;
        e.Handled = true;
        does();
    }

    private static string? Dropped(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && !Directory.Exists(files[0]) ? files[0] : null;

    /// <summary>Text that is dragged is left to the editor.</summary>
    private void FileOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = Dropped(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void FileDropped(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        OpenFile(Dropped(e));
    }
}
