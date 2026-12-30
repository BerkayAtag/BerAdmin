using System.Globalization;
using System.Text;

namespace BerAdmin.Core;

/// <param name="Front">-1 for the usual color, 0 to 255 for Windows' palette, otherwise 0x1RRGGBB.</param>
/// <param name="Back">The same for what is behind the letter.</param>
public readonly record struct TerminalStyle(int Front, int Back, bool Bold, bool Underline, bool Inverse)
{
    public static TerminalStyle Plain { get; } = new(-1, -1, false, false, false);
}

/// <param name="Letter">A Unicode code point; 0 for a place nobody has written to, and for the second half of a wide letter.</param>
public readonly record struct TerminalCell(int Letter, TerminalStyle Style);

/// <summary>
/// What a command window shows: Windows' pseudo console describes its screen as text with control sequences in between,
/// and this turns them back into rows of letters. Lines that leave the top are kept, as in every console.
/// </summary>
public sealed class TerminalScreen
{
    public const int Kept = 5000;
    private readonly List<TerminalCell[]> past = [];
    private TerminalCell[][] rows;
    private TerminalCell[][]? main;
    private TerminalStyle style = TerminalStyle.Plain;
    private (int Row, int Column, TerminalStyle Style) saved = (0, 0, TerminalStyle.Plain);
    private int top, bottom;
    /// <summary>The last column is filled; the next letter begins a line.</summary>
    private bool full;

    public int Columns { get; private set; }
    public int Rows { get; private set; }
    public int Row { get; private set; }
    public int Column { get; private set; }
    public bool CursorVisible { get; private set; } = true;
    /// <summary>Arrow keys are to be sent in the form that full-screen programs ask for.</summary>
    public bool ApplicationKeys { get; private set; }
    public bool PastesInBrackets { get; private set; }
    public string Title { get; private set; } = "";
    /// <summary>Lines that have left the top, oldest first.</summary>
    public int Past => past.Count;
    public int Total => past.Count + Rows;
    /// <summary>What the window has to answer: Windows can ask where the cursor is.</summary>
    public event Action<string>? Replied;

    public TerminalScreen(int columns, int rows)
    {
        (Columns, Rows) = (Math.Max(2, columns), Math.Max(1, rows));
        this.rows = Blank(Rows);
        bottom = Rows - 1;
    }

    private TerminalCell[][] Blank(int count) => Enumerable.Range(0, count).Select(_ => Empty(TerminalStyle.Plain)).ToArray();
    private TerminalCell[] Empty(TerminalStyle like)
    {
        var line = new TerminalCell[Columns];
        Array.Fill(line, new TerminalCell(0, TerminalStyle.Plain with { Back = like.Back }));
        return line;
    }

    /// <summary>A line of everything there is, the kept ones first.</summary>
    public IReadOnlyList<TerminalCell> Line(int index) => index < past.Count ? past[index] : rows[index - past.Count];

    /// <summary>The letters of a line without the empty rest.</summary>
    public string Text(int index) => Text(index, 0, int.MaxValue).TrimEnd();

    public string Text(int index, int from, int to)
    {
        var line = Line(index);
        var text = new StringBuilder();
        for (var i = Math.Max(0, from); i < Math.Min(line.Count, to); i++)
            // The second half of a wide letter adds nothing.
            if (line[i].Letter != 0) text.Append(char.ConvertFromUtf32(line[i].Letter));
            else if (i == 0 || Width(line[i - 1].Letter) < 2) text.Append(' ');
        return text.ToString();
    }

    /// <summary>Everything, for copying and for the checks.</summary>
    public string Text() => string.Join(Environment.NewLine, Enumerable.Range(0, Total).Select(i => Text(i))).TrimEnd();

    /// <summary>Windows draws its screen anew after a change of size, so nothing is wrapped again here.</summary>
    public void Resize(int columns, int rows)
    {
        (columns, rows) = (Math.Max(2, columns), Math.Max(1, rows));
        if (columns == Columns && rows == Rows) return;
        // What does not fit any more goes up, never the line that is being written.
        var away = Math.Max(0, Row - rows + 1);
        if (main is null) for (var i = 0; i < away; i++) Keep(this.rows[i]);
        Columns = columns;
        TerminalCell[][] Fit(TerminalCell[][] old, int skip) => Enumerable.Range(0, rows).Select(i =>
        {
            var line = Empty(TerminalStyle.Plain);
            if (i + skip < old.Length) Array.Copy(old[i + skip], line, Math.Min(columns, old[i + skip].Length));
            return line;
        }).ToArray();
        this.rows = Fit(this.rows, away);
        if (main is not null) main = Fit(main, 0);
        Rows = rows;
        (Row, Column) = (Math.Min(Row - away, rows - 1), Math.Min(Column, columns - 1));
        (top, bottom, full) = (0, rows - 1, false);
    }

    private void Keep(TerminalCell[] line)
    {
        past.Add(line);
        // Not one by one: taking from the front moves all the others.
        if (past.Count > Kept + 500) past.RemoveRange(0, 500);
    }

    // ----- Reading what Windows sends.

    private enum State { Letters, Escape, Sequence, Command, CommandEscape, Skip }
    private State state;
    private readonly StringBuilder part = new();
    private char? half;

    public void Write(ReadOnlySpan<char> text)
    {
        foreach (var letter in text) Take(letter);
    }

    private void Take(char c)
    {
        switch (state)
        {
            case State.Letters:
                if (c == '\x1b') { state = State.Escape; half = null; }
                else if (c < ' ' || c == '\x7f') Control(c);
                else if (char.IsHighSurrogate(c)) half = c;
                else if (char.IsLowSurrogate(c)) { if (half is { } first) Put(char.ConvertToUtf32(first, c)); half = null; }
                else Put(c);
                break;
            case State.Escape:
                part.Clear();
                state = State.Letters;
                switch (c)
                {
                    case '[': state = State.Sequence; break;
                    case ']': state = State.Command; break;
                    // Which letters a set holds, and texts for devices that are not here.
                    case '(' or ')' or '*' or '+' or '#' or '%' or ' ': state = State.Skip; break;
                    case 'P' or 'X' or '^' or '_': state = State.Command; part.Append('\0'); break;
                    case '7': saved = (Row, Column, style); break;
                    case '8': Restore(); break;
                    case 'D': Down(); break;
                    case 'E': Column = 0; Down(); break;
                    case 'M': Up(); break;
                    case 'c': Reset(); break;
                }
                break;
            case State.Skip: state = State.Letters; break;
            case State.Sequence:
                if (c is >= '@' and <= '~') { state = State.Letters; Run(c, part.ToString()); }
                else if (c == '\x1b') state = State.Escape;
                else if (c < ' ') Control(c);
                else part.Append(c);
                break;
            case State.Command:
                if (c == '\a') { state = State.Letters; Told(part.ToString()); }
                else if (c == '\x1b') state = State.CommandEscape;
                else if (part.Length < 4096) part.Append(c);
                break;
            case State.CommandEscape:
                if (c == '\\') { state = State.Letters; Told(part.ToString()); }
                else { state = State.Escape; Take(c); }
                break;
        }
    }

    private void Control(char c)
    {
        switch (c)
        {
            case '\r': (Column, full) = (0, false); break;
            case '\n' or '\v' or '\f': Down(); break;
            case '\b': (Column, full) = (Math.Max(0, Column - 1), false); break;
            case '\t': (Column, full) = (Math.Min(Columns - 1, (Column / 8 + 1) * 8), false); break;
        }
    }

    private void Put(int letter)
    {
        var width = Width(letter);
        // Marks above a letter have no place of their own here.
        if (width == 0) return;
        if (full || Column + width > Columns) { Column = 0; Down(); }
        full = false;
        rows[Row][Column] = new(letter, style);
        if (width == 2) rows[Row][Column + 1] = new(0, style);
        if (Column + width >= Columns) (Column, full) = (Columns - 1, true);
        else Column += width;
    }

    private void Down()
    {
        full = false;
        if (Row == bottom) Scroll(1);
        else if (Row < Rows - 1) Row++;
    }

    private void Up()
    {
        full = false;
        if (Row == top) Scroll(-1);
        else if (Row > 0) Row--;
    }

    /// <summary>Moves the lines between the margins up, or down when negative.</summary>
    private void Scroll(int by)
    {
        for (; by > 0; by--)
        {
            if (top == 0 && main is null) Keep(rows[0]);
            Array.Copy(rows, top + 1, rows, top, bottom - top);
            rows[bottom] = Empty(style);
        }
        for (; by < 0; by++)
        {
            Array.Copy(rows, top, rows, top + 1, bottom - top);
            rows[top] = Empty(style);
        }
    }

    private void Restore() => (Row, Column, style, full) = (Math.Min(saved.Row, Rows - 1), Math.Min(saved.Column, Columns - 1), saved.Style, false);

    private void Reset()
    {
        rows = Blank(Rows);
        (main, style, top, bottom, Row, Column, full, CursorVisible) = (null, TerminalStyle.Plain, 0, Rows - 1, 0, 0, false, true);
    }

    /// <summary>A command of the operating system kind; of those only the title means something here.</summary>
    private void Told(string text)
    {
        if (text.StartsWith("0;", StringComparison.Ordinal) || text.StartsWith("2;", StringComparison.Ordinal)) Title = text[2..];
    }

    private void Run(char what, string given)
    {
        var mark = given.Length > 0 && given[0] is '?' or '>' or '!' or '=' or '<' ? given[0] : ' ';
        var numbers = given.TrimStart('?', '>', '!', '=', '<').TrimEnd(' ', '$', '"', '\'').Split(';', ':')
            .Select(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).ToArray();
        // Nothing and zero both mean one for a distance.
        int Count(int at = 0) => at < numbers.Length && numbers[at] > 0 ? Math.Min(numbers[at], 32767) : 1;
        int Kind() => numbers[0];
        if (mark == '?') { if (what is 'h' or 'l') foreach (var mode in numbers) Mode(mode, what == 'h'); return; }
        if (mark != ' ') { if (mark == '!' && what == 'p') Reset(); return; }
        if (what is not 'm') full = false;
        switch (what)
        {
            case 'm': Paint(numbers); break;
            case 'H' or 'f': (Row, Column) = (Math.Min(Count() - 1, Rows - 1), Math.Min(Count(1) - 1, Columns - 1)); break;
            case 'A': Row = Math.Max(Row >= top ? top : 0, Row - Count()); break;
            case 'B' or 'e': Row = Math.Min(Row <= bottom ? bottom : Rows - 1, Row + Count()); break;
            case 'C' or 'a': Column = Math.Min(Columns - 1, Column + Count()); break;
            case 'D': Column = Math.Max(0, Column - Count()); break;
            case 'E': (Row, Column) = (Math.Min(Rows - 1, Row + Count()), 0); break;
            case 'F': (Row, Column) = (Math.Max(0, Row - Count()), 0); break;
            case 'G' or '`': Column = Math.Min(Count() - 1, Columns - 1); break;
            case 'd': Row = Math.Min(Count() - 1, Rows - 1); break;
            case 'J':
                if (Kind() == 0) { Wipe(Row, Column, Columns); for (var i = Row + 1; i < Rows; i++) rows[i] = Empty(style); }
                else if (Kind() == 1) { Wipe(Row, 0, Column + 1); for (var i = 0; i < Row; i++) rows[i] = Empty(style); }
                else if (Kind() == 2) for (var i = 0; i < Rows; i++) rows[i] = Empty(style);
                else if (Kind() == 3) past.Clear();
                break;
            case 'K': Wipe(Row, Kind() == 0 ? Column : 0, Kind() == 1 ? Column + 1 : Columns); break;
            case 'X': Wipe(Row, Column, Column + Count()); break;
            case '@': Shift(Count()); break;
            case 'P': Shift(-Count()); break;
            case 'L' or 'M' when Row >= top && Row <= bottom:
                // The lines from here to the lower margin move; those above stay, and none of them is kept.
                for (var i = Math.Min(Count(), bottom - Row + 1); i > 0; i--)
                    if (what == 'L') { Array.Copy(rows, Row, rows, Row + 1, bottom - Row); rows[Row] = Empty(style); }
                    else { Array.Copy(rows, Row + 1, rows, Row, bottom - Row); rows[bottom] = Empty(style); }
                Column = 0;
                break;
            case 'S': Scroll(Math.Min(Count(), Rows)); break;
            case 'T': Scroll(-Math.Min(Count(), Rows)); break;
            case 'r':
                var (first, last) = (Count() - 1, numbers.Length > 1 && numbers[1] > 0 ? Math.Min(numbers[1], Rows) - 1 : Rows - 1);
                if (first < last) (top, bottom, Row, Column) = (first, last, 0, 0);
                break;
            case 's': saved = (Row, Column, style); break;
            case 'u': Restore(); break;
            case 'n':
                if (Kind() == 6) Replied?.Invoke(string.Create(CultureInfo.InvariantCulture, $"\x1b[{Row + 1};{Column + 1}R"));
                else if (Kind() == 5) Replied?.Invoke("\x1b[0n");
                break;
            // What kind of terminal this is. Windows waits some seconds for the answer.
            case 'c': Replied?.Invoke("\x1b[?1;0c"); break;
        }
    }

    private void Mode(int mode, bool on)
    {
        switch (mode)
        {
            case 1: ApplicationKeys = on; break;
            case 25: CursorVisible = on; break;
            case 2004: PastesInBrackets = on; break;
            // A program that draws the whole screen gets one of its own, and the old one comes back afterwards.
            case 47 or 1047 or 1049 when on && main is null:
                saved = (Row, Column, style);
                (main, rows) = (rows, Blank(Rows));
                break;
            case 47 or 1047 or 1049 when !on && main is not null:
                (rows, main) = (main, null);
                Restore();
                break;
        }
    }

    private void Wipe(int row, int from, int to)
    {
        for (var i = from; i < Math.Min(to, Columns); i++) rows[row][i] = new(0, TerminalStyle.Plain with { Back = style.Back });
    }

    /// <summary>Makes room at the cursor, or closes it when negative.</summary>
    private void Shift(int by)
    {
        var line = rows[Row];
        var next = Empty(style);
        for (var i = 0; i < Columns; i++)
        {
            if (i < Column) next[i] = line[i];
            else if (by > 0 ? i >= Column + by : i - by < Columns) next[i] = line[i - by];
        }
        rows[Row] = next;
    }

    private void Paint(int[] numbers)
    {
        for (var i = 0; i < numbers.Length; i++)
        {
            var n = numbers[i];
            style = n switch
            {
                0 => TerminalStyle.Plain,
                1 => style with { Bold = true }, 22 => style with { Bold = false },
                4 => style with { Underline = true }, 24 => style with { Underline = false },
                7 => style with { Inverse = true }, 27 => style with { Inverse = false },
                >= 30 and <= 37 => style with { Front = n - 30 }, 39 => style with { Front = -1 },
                >= 40 and <= 47 => style with { Back = n - 40 }, 49 => style with { Back = -1 },
                >= 90 and <= 97 => style with { Front = n - 90 + 8 },
                >= 100 and <= 107 => style with { Back = n - 100 + 8 },
                38 => style with { Front = Color(numbers, ref i, style.Front) },
                48 => style with { Back = Color(numbers, ref i, style.Back) },
                _ => style
            };
        }
    }

    private static int Color(int[] numbers, ref int at, int now)
    {
        if (at + 2 < numbers.Length && numbers[at + 1] == 5) { at += 2; return Math.Clamp(numbers[at], 0, 255); }
        if (at + 4 < numbers.Length && numbers[at + 1] == 2)
        {
            at += 4;
            return 0x1000000 | Math.Clamp(numbers[at - 2], 0, 255) << 16 | Math.Clamp(numbers[at - 1], 0, 255) << 8 | Math.Clamp(numbers[at], 0, 255);
        }
        at = numbers.Length;
        return now;
    }

    /// <summary>The colors of Windows' own console.</summary>
    public static int Palette(int index) => index switch
    {
        0 => 0x0C0C0C, 1 => 0xC50F1F, 2 => 0x13A10E, 3 => 0xC19C00, 4 => 0x0037DA, 5 => 0x881798, 6 => 0x3A96DD, 7 => 0xCCCCCC,
        8 => 0x767676, 9 => 0xE74856, 10 => 0x16C60C, 11 => 0xF9F1A5, 12 => 0x3B78FF, 13 => 0xB4009E, 14 => 0x61D6D6, 15 => 0xF2F2F2,
        < 232 => Step((index - 16) / 36) << 16 | Step((index - 16) / 6 % 6) << 8 | Step((index - 16) % 6),
        _ => (8 + 10 * (index - 232)) * 0x010101
    };
    private static int Step(int level) => level == 0 ? 0 : 55 + 40 * level;

    /// <summary>How many places a letter takes: none, one or two.</summary>
    private static int Width(int letter)
    {
        if (letter < 0x300) return 1;
        if (letter >= 0x1100 && (letter <= 0x115F || letter is >= 0x2E80 and <= 0x303E or >= 0x3041 and <= 0xA4CF or >= 0xAC00 and <= 0xD7A3 or
            >= 0xF900 and <= 0xFAFF or >= 0xFE30 and <= 0xFE6F or >= 0xFF00 and <= 0xFF60 or >= 0xFFE0 and <= 0xFFE6 or >= 0x1F300 and <= 0x1F64F or >= 0x1F900 and <= 0x1F9FF or >= 0x20000 and <= 0x3FFFD)) return 2;
        return CharUnicodeInfo.GetUnicodeCategory(letter) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format ? 0 : 1;
    }
}
