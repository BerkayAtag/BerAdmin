using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BerAdmin.Core;

namespace BerAdmin.Desktop.Views;

/// <summary>Draws a command line and passes on what is typed. What the letters and colors mean is known by <see cref="TerminalScreen"/>.</summary>
internal sealed class TerminalView : FrameworkElement
{
    private const double Letters = 14;
    private readonly Dictionary<int, SolidColorBrush> brushes = [];
    private readonly StringBuilder waiting = new();
    private bool scheduled, choosing;
    private Typeface plain = new("Consolas"), bold = new("Consolas");
    private Size cell = new(8, 17);
    private TerminalScreen screen = new(120, 30);
    /// <summary>The first line that is shown; it stays at the end unless the user has scrolled back.</summary>
    private int top;
    private (int Line, int Column)? from, to;

    public TerminalView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        Cursor = Cursors.IBeam;
        Bar.ValueChanged += (_, _) => { if ((int)Bar.Value != top) { top = (int)Bar.Value; InvalidateVisual(); } };
        screen.Replied += text => Typed?.Invoke(text);
        System.Windows.Automation.AutomationProperties.SetName(this, "Terminal");
    }

    /// <summary>What goes to the command line.</summary>
    public event Action<string>? Typed;
    /// <summary>The window has room for more or fewer letters.</summary>
    public event Action<int, int>? Sized;
    public ScrollBar Bar { get; } = new() { Minimum = 0, SmallChange = 3 };
    public TerminalScreen Screen => screen;
    public bool Accepts { get; set; } = true;

    /// <summary>For a new session: nothing of the last one stays.</summary>
    public void Clear()
    {
        screen = new(screen.Columns, screen.Rows);
        screen.Replied += text => Typed?.Invoke(text);
        (top, from, to) = (0, null, null);
        Follow();
    }

    /// <summary>Takes what the command line has written. From any thread; drawn once for everything that has come in the meantime.</summary>
    public void Write(string text)
    {
        lock (waiting)
        {
            waiting.Append(text);
            if (scheduled) return;
            scheduled = true;
        }
        // After typing, so that a program that writes without end can still be stopped.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, Take);
    }

    /// <summary>Brings what has arrived onto the screen.</summary>
    internal void Take()
    {
        string text;
        lock (waiting) { text = waiting.ToString(); waiting.Clear(); scheduled = false; }
        if (text.Length == 0) return;
        var last = top >= screen.Past;
        screen.Write(text);
        if (last) Follow();
        else Render();
    }

    private void Follow()
    {
        top = screen.Past;
        Render();
    }

    private void Render()
    {
        Bar.Maximum = screen.Past;
        Bar.ViewportSize = Bar.LargeChange = screen.Rows;
        Bar.Value = top = Math.Clamp(top, 0, screen.Past);
        InvalidateVisual();
    }

    // ----- Drawing.

    protected override Size MeasureOverride(Size available)
    {
        var family = TryFindResource("Mono") as FontFamily ?? new FontFamily("Consolas");
        plain = new(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        bold = new(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var sample = Format(new string('0', 100), plain, Brushes.Black);
        cell = new(sample.WidthIncludingTrailingWhitespace / 100, Math.Ceiling(sample.Height));
        return new(double.IsInfinity(available.Width) ? 120 * cell.Width : available.Width, double.IsInfinity(available.Height) ? 30 * cell.Height : available.Height);
    }

    /// <summary>How many letters fit.</summary>
    internal (int Columns, int Rows) Fits(Size size) => (Math.Clamp((int)(size.Width / cell.Width), 20, 500), Math.Clamp((int)(size.Height / cell.Height), 5, 200));

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        var (columns, rows) = Fits(info.NewSize);
        if (columns == screen.Columns && rows == screen.Rows) return;
        var last = top >= screen.Past;
        (from, to) = (null, null);
        screen.Resize(columns, rows);
        Sized?.Invoke(columns, rows);
        if (last) Follow();
        else Render();
    }

    private FormattedText Format(string text, Typeface face, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, Letters, brush, null, TextFormattingMode.Display, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private SolidColorBrush Of(int color)
    {
        if (brushes.TryGetValue(color, out var brush)) return brush;
        var mixed = color < 256 ? TerminalScreen.Palette(color) : color;
        brush = new(Color.FromRgb((byte)(mixed >> 16), (byte)(mixed >> 8), (byte)mixed));
        brush.Freeze();
        return brushes[color] = brush;
    }

    private Brush Back => TryFindResource("Console") as Brush ?? Brushes.Black;
    private Brush Front => TryFindResource("ConsoleText") as Brush ?? Brushes.LightGray;

    protected override void OnRender(DrawingContext drawing)
    {
        var (back, front) = (Back, Front);
        drawing.DrawRectangle(back, null, new(RenderSize));
        for (var row = 0; row < screen.Rows && top + row < screen.Total; row++)
        {
            var line = screen.Line(top + row);
            var y = row * cell.Height;
            for (var start = 0; start < line.Count;)
            {
                var style = line[start].Style;
                var end = start + 1;
                // Letters that the font lacks come from another one with another width, so they stand alone.
                if (IsPlain(line[start].Letter)) while (end < line.Count && line[end].Style == style && IsPlain(line[end].Letter)) end++;
                Draw(drawing, line, start, end, y, style, back, front);
                start = end;
            }
        }
        Choice(drawing);
        Caret(drawing, front, back);
    }

    private static bool IsPlain(int letter) => letter < 0x2E80 && letter is not (>= 0x2600 and < 0x2800);

    private void Draw(DrawingContext drawing, IReadOnlyList<TerminalCell> line, int start, int end, double y, TerminalStyle style, Brush back, Brush front)
    {
        var (letters, ground) = (style.Front < 0 ? front : Of(style.Front), style.Back < 0 ? null : (Brush)Of(style.Back));
        if (style.Inverse) (letters, ground) = (ground ?? back, letters);
        var x = start * cell.Width;
        if (ground is not null) drawing.DrawRectangle(ground, null, new(x, y, (end - start) * cell.Width, cell.Height));
        var text = new StringBuilder(end - start);
        var empty = true;
        for (var i = start; i < end; i++)
        {
            var letter = line[i].Letter;
            empty &= letter is 0 or ' ';
            if (letter == 0) text.Append(' ');
            else text.Append(new Rune(letter).ToString());
        }
        if (empty && !style.Underline) return;
        var shown = Format(text.ToString(), style.Bold ? bold : plain, letters);
        if (style.Underline) shown.SetTextDecorations(TextDecorations.Underline);
        drawing.DrawText(shown, new(x, y));
    }

    private void Caret(DrawingContext drawing, Brush front, Brush back)
    {
        var row = screen.Past + screen.Row - top;
        if (!screen.CursorVisible || !Accepts || row < 0 || row >= screen.Rows) return;
        var place = new Rect(Math.Min(screen.Column, screen.Columns - 1) * cell.Width, row * cell.Height, cell.Width, cell.Height);
        if (!IsKeyboardFocused) { drawing.DrawRectangle(null, new(front, 1), new(place.X + 0.5, place.Y + 0.5, Math.Max(1, place.Width - 1), place.Height - 1)); return; }
        drawing.DrawRectangle(front, null, place);
        var line = screen.Line(screen.Past + screen.Row);
        if (screen.Column < line.Count && line[screen.Column].Letter is not (0 or ' ') and var letter) drawing.DrawText(Format(new Rune(letter).ToString(), plain, back), place.TopLeft);
    }

    // ----- Choosing and copying.

    private ((int Line, int Column) First, (int Line, int Column) Last)? Chosen => from is not { } a || to is not { } b || a == b ? null : a.CompareTo(b) <= 0 ? (a, b) : (b, a);

    private void Choice(DrawingContext drawing)
    {
        if (Chosen is not var (first, last)) return;
        var mark = new SolidColorBrush(Color.FromArgb(110, 90, 140, 230));
        for (var line = Math.Max(first.Line, top); line <= last.Line && line < top + screen.Rows; line++)
        {
            var (start, end) = (line == first.Line ? first.Column : 0, line == last.Line ? last.Column : screen.Columns);
            if (end > start) drawing.DrawRectangle(mark, null, new(start * cell.Width, (line - top) * cell.Height, (end - start) * cell.Width, cell.Height));
        }
    }

    /// <summary>What is chosen; empty when nothing is.</summary>
    internal string ChosenText
    {
        get
        {
            if (Chosen is not var (first, last)) return "";
            return string.Join(Environment.NewLine, Enumerable.Range(first.Line, last.Line - first.Line + 1).Where(l => l < screen.Total)
                .Select(l => screen.Text(l, l == first.Line ? first.Column : 0, l == last.Line ? last.Column : int.MaxValue).TrimEnd()));
        }
    }

    internal void ChooseAll()
    {
        (from, to) = ((0, 0), (screen.Total - 1, screen.Columns));
        InvalidateVisual();
    }

    private (int, int) At(Point point) => (Math.Clamp(top + (int)(point.Y / cell.Height), 0, screen.Total - 1), Math.Clamp((int)Math.Round(point.X / cell.Width), 0, screen.Columns));

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        e.Handled = true;
        var place = At(e.GetPosition(this));
        if (e.ClickCount == 2)
        {
            // The word under the pointer.
            var text = screen.Text(place.Item1, 0, int.MaxValue);
            var (start, end) = (Math.Min(place.Item2, text.Length), Math.Min(place.Item2, text.Length));
            while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;
            while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
            (from, to) = ((place.Item1, start), (place.Item1, end));
        }
        else
        {
            (from, to) = (place, null);
            choosing = CaptureMouse();
        }
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!choosing) return;
        var point = e.GetPosition(this);
        if (point.Y < 0) Scroll(-1);
        else if (point.Y > ActualHeight) Scroll(1);
        to = At(point);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!choosing) return;
        choosing = false;
        ReleaseMouseCapture();
    }

    /// <summary>As in every console: with something chosen the right button copies it, otherwise it pastes.</summary>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        if (!Copy()) Paste();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        Scroll(-Math.Sign(e.Delta) * 3);
    }

    private void Scroll(int lines)
    {
        top += lines;
        Render();
    }

    internal bool Copy()
    {
        var text = ChosenText;
        if (text.Length == 0) return false;
        Ui.TryCopy(text);
        (from, to) = (null, null);
        InvalidateVisual();
        return true;
    }

    internal void Paste()
    {
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (System.Runtime.InteropServices.ExternalException) { return; }
        Paste(text);
    }

    /// <summary>A line that ends in the clipboard runs at once, as in every console, unless the program takes a paste as one piece.</summary>
    internal void Paste(string text)
    {
        // Nothing in the clipboard may pass itself off as a key.
        text = string.Concat(text.ReplaceLineEndings("\r").Where(c => c is '\r' or '\t' || !char.IsControl(c)));
        if (text.Length > 0) Send(screen.PastesInBrackets ? "\x1b[200~" + text + "\x1b[201~" : text);
    }

    // ----- Typing.

    private void Send(string text)
    {
        if (!Accepts) return;
        (from, to) = (null, null);
        Follow();
        Typed?.Invoke(text);
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        if (e.Text.Length == 0) return;
        e.Handled = true;
        Send(e.Text);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var held = Keyboard.Modifiers;
        // AltGr arrives as both of them and makes a letter.
        var (control, shift, alt) = (held.HasFlag(ModifierKeys.Control) && !held.HasFlag(ModifierKeys.Alt), held.HasFlag(ModifierKeys.Shift), held.HasFlag(ModifierKeys.Alt) && !held.HasFlag(ModifierKeys.Control));
        switch (key)
        {
            case Key.C when control && (shift || Chosen is not null): Copy(); break;
            case Key.V when control: case Key.Insert when shift: Paste(); break;
            case Key.A when control && shift: ChooseAll(); break;
            case Key.PageUp when shift: Scroll(-screen.Rows); break;
            case Key.PageDown when shift: Scroll(screen.Rows); break;
            default:
                if (Sequence(key, control, shift, alt, screen.ApplicationKeys) is not { } keys) return;
                Send(keys);
                break;
        }
        e.Handled = true;
    }

    /// <summary>What a terminal sends for a key; null for one that makes a letter or nothing.</summary>
    internal static string? Sequence(Key key, bool control, bool shift, bool alt, bool application)
    {
        var held = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (control ? 4 : 0);
        string Arrow(char end) => held > 1 ? $"\x1b[1;{held}{end}" : (application ? "\x1bO" : "\x1b[") + end;
        string Numbered(int number) => held > 1 ? $"\x1b[{number};{held}~" : $"\x1b[{number}~";
        string Function(char end) => held > 1 ? $"\x1b[1;{held}{end}" : "\x1bO" + end;
        return key switch
        {
            Key.Enter => "\r",
            Key.Back => control ? "\x17" : "\x7f",
            Key.Tab => shift ? "\x1b[Z" : control || alt ? null : "\t",
            Key.Escape => alt ? null : "\x1b",
            Key.Up => Arrow('A'), Key.Down => Arrow('B'), Key.Right => Arrow('C'), Key.Left => Arrow('D'), Key.Home => Arrow('H'), Key.End => Arrow('F'),
            Key.Insert => Numbered(2), Key.Delete => Numbered(3), Key.PageUp => Numbered(5), Key.PageDown => Numbered(6),
            Key.F1 => Function('P'), Key.F2 => Function('Q'), Key.F3 => Function('R'), Key.F4 => alt ? null : Function('S'),
            Key.F5 => Numbered(15), Key.F6 => Numbered(17), Key.F7 => Numbered(18), Key.F8 => Numbered(19), Key.F9 => Numbered(20), Key.F10 => Numbered(21), Key.F11 => Numbered(23), Key.F12 => Numbered(24),
            Key.Cancel => "\x03",
            >= Key.A and <= Key.Z when control => ((char)(key - Key.A + 1)).ToString(),
            _ => null
        };
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) => InvalidateVisual();
}
