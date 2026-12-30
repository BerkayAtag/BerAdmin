using BerAdmin.Core;

/// <summary>What a command window shows for what Windows sends.</summary>
internal static class TerminalChecks
{
    internal static void Run(Action<string, bool> check)
    {
        TerminalScreen After(string text, int columns = 20, int rows = 4) { var made = new TerminalScreen(columns, rows); made.Write(text); return made; }
        string Lines(TerminalScreen s) => string.Join("|", Enumerable.Range(s.Past, s.Rows).Select(i => s.Text(i)));

        check("letters and lines", Lines(After("one\r\ntwo")) == "one|two||" && After("one\r\ntwo") is { Row: 1, Column: 3 });
        check("a line that is too long goes on below", Lines(After("abcdefg", 5)) == "abcde|fg||" && Lines(After("abcde\r\nx", 5)) == "abcde|x||" && After("abcde", 5) is { Row: 0, Column: 4 });
        var scrolled = After("1\r\n2\r\n3\r\n4\r\n5\r\n6");
        check("what leaves the top is kept", Lines(scrolled) == "3|4|5|6" && scrolled.Past == 2 && scrolled.Text(0) == "1" && scrolled.Text().Split(Environment.NewLine).SequenceEqual(["1", "2", "3", "4", "5", "6"]));
        check("the cursor goes where it is sent", Lines(After("\x1b[2;3Hx\x1b[Hy\x1b[4;20Hz")) == "y|  x||                   z");
        check("moving about", Lines(After("abc\x1b[2DX\x1b[1BY\x1b[1AZ\x1b[3GQ")) == "aXQZ|  Y||");
        check("wiping", Lines(After("abcdef\x1b[3G\x1b[K\r\nabcdef\x1b[3G\x1b[1K\r\nabcdef\x1b[3G\x1b[2X\r\nabc\x1b[2K")) == "ab|   def|ab  ef|" && Lines(After("ab\r\ncd\x1b[2J")) == "|||" && Lines(After("ab\r\ncd\r\nef\x1b[2;2H\x1b[J")) == "ab|c||");
        check("letters are pushed aside and closed up", Lines(After("abcdef\x1b[2G\x1b[2@")) == "a  bcdef|||" && Lines(After("abcdef\x1b[2G\x1b[2P")) == "adef|||");
        check("lines are pushed aside and closed up", Lines(After("1\r\n2\r\n3\r\n4\x1b[2;1H\x1b[L")) == "1||2|3" && Lines(After("1\r\n2\r\n3\r\n4\x1b[2;1H\x1b[M")) == "1|3|4|");
        var region = After("1\r\n2\r\n3\r\n4\x1b[2;3r\x1b[3;1H\n\x1b[r");
        check("only the lines between the margins move", Lines(region) == "1|3||4" && region.Past == 0);
        var colors = After("\x1b[31;1ma\x1b[0mb\x1b[38;5;200mc\x1b[48;2;1;2;3md\x1b[97;7me");
        TerminalStyle Style(int at) => colors.Line(0)[at].Style;
        check("colors", Style(0) is { Front: 1, Bold: true } && Style(1) == TerminalStyle.Plain && Style(2).Front == 200 && Style(3) is { Front: 200, Back: 0x1010203 } && Style(4) is { Front: 15, Inverse: true });
        check("the title", After("\x1b]0;PowerShell PC-07\ax").Title == "PowerShell PC-07" && Lines(After("\x1b]2;t\x1b\\x")) == "x|||" && After("\x1b]8;;http://x\ax").Title == "");
        check("the cursor hides", After("\x1b[?25l") is { CursorVisible: false } && After("\x1b[?25l\x1b[?25h") is { CursorVisible: true });
        var full = new TerminalScreen(20, 3);
        full.Write("shell\x1b[?1049h\x1b[Heditor\r\n1\r\n2\r\n3");
        var inside = Lines(full);
        full.Write("\x1b[?1049l>");
        check("a full-screen program leaves the screen as it was", inside == "1|2|3" && Lines(full) == "shell>||" && full.Past == 0);
        var answers = "";
        var asked = new TerminalScreen(20, 4);
        asked.Replied += text => answers += text;
        asked.Write("ab\x1b[6n\x1b[c");
        check("Windows' questions are answered", answers == "\x1b[1;3R\x1b[?1;0c");
        var cut = new TerminalScreen(20, 4);
        foreach (var c in "ı\x1b[3;2Hş😀x") cut.Write([c]);
        check("a sequence may arrive in pieces", Lines(cut) == "ı|| ş😀x|" && cut is { Row: 2, Column: 5 });
        check("unknown sequences leave no trace", Lines(After("a\x1b[?9001h\x1b[>4;1m\x1b(B\x1b=\x1bP1;2q\x1b\\\x1b[1 qb")) == "ab|||");
        var sized = After("1\r\n2\r\n3\r\n4");
        sized.Resize(10, 2);
        check("a smaller window keeps the line that is written", Lines(sized) == "3|4" && sized is { Past: 2, Row: 1, Column: 1 });
        sized.Resize(12, 3);
        sized.Write("\r\n5");
        check("a larger one goes on from there", Lines(sized) == "3|4|5");
        var much = new TerminalScreen(5, 2);
        for (var i = 0; i < TerminalScreen.Kept + 2000; i++) much.Write("x\r\n");
        check("the past is limited", much.Past is >= TerminalScreen.Kept - 1 and <= TerminalScreen.Kept + 500);
        check("the palette", TerminalScreen.Palette(1) == 0xC50F1F && TerminalScreen.Palette(16) == 0 && TerminalScreen.Palette(231) == 0xFFFFFF && TerminalScreen.Palette(232) == 0x080808 && TerminalScreen.Palette(255) == 0xEEEEEE);
    }
}
