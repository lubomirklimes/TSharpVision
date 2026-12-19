using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Dialogs;

/// <summary>Backspace and Delete remove the selection of an input line, however it was made (R6-02).</summary>
[Collection("NonParallel")]
public sealed class InputLineSelectionDeletionTests : IDisposable
{
    private const string Emoji = "\U0001F600";
    private const string Combining = "e\u0301";
    private const string Family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";
    private const string Flag = "\U0001F1E8\U0001F1FF";

    private readonly DriverScope _driver = new();
    private readonly ClipboardServiceScope _scope = new();
    private readonly InMemoryClipboardService _clipboard = new();

    public InputLineSelectionDeletionTests()
    {
        ClipboardService.Current = _clipboard;
        TEventQueue.Resume();   // otherwise the queue gives no event, and the mouse loop never ends
    }

    public void Dispose()
    {
        _scope.Dispose();
        _driver.Dispose();
    }

    private static TInputLine Line(string text, int cursor, int width = 30) => Host(new TInputLine(new TRect(0, 0, width, 1), 65), text, cursor);

    private static T Host<T>(T line, string text, int cursor) where T : TInputLine
    {
        new TestGroup(new TRect(0, 0, 80, 25)).Insert(line);
        line.SetState(Views.sfSelected, true);
        line.SetData(text);
        line.SelStart = line.SelEnd = 0;
        line.CurPos = cursor;
        return line;
    }

    private static void Press(TInputLine line, ushort key, uint modifiers = 0, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            var ev = new TEvent { What = Events.evKeyDown };
            ev.keyDown.keyCode = key;
            ev.keyDown.controlKeyState = modifiers;
            line.HandleEvent(ref ev);
            Assert.Equal(Events.evNothing, ev.What);
        }
    }

    private static void Type(TInputLine line, string text)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = text[0];
        ev.keyDown.text = text;
        line.HandleEvent(ref ev);
    }

    // Presses the button at one text column, moves to another one and releases it there. Column 0 is cell 1.
    private static void Drag(TInputLine line, int from, int to, bool doubleClick = false)
    {
        static TEvent At(ushort what, int column)
        {
            var ev = new TEvent { What = what };
            ev.mouse.where = new TPoint(column + 1, 0);
            ev.mouse.buttons = (byte)(what == Events.evMouseUp ? 0 : 1);
            return ev;
        }
        if (!doubleClick)                  // a double click reads no further event, and one left here would reach the next test
        {
            TEventQueue.Enqueue(At(Events.evMouseMove, to));
            TEventQueue.Enqueue(At(Events.evMouseUp, to));
        }
        TEvent down = At(Events.evMouseDown, from);
        down.mouse.doubleClick = doubleClick;
        line.HandleEvent(ref down);
    }

    private static (string, int, int, int) State(TInputLine line) => (line.Data, line.CurPos, line.SelStart, line.SelEnd);

    [Theory]
    [InlineData(Keys.kbBack, Keys.kbRight, 2)]
    [InlineData(Keys.kbBack, Keys.kbLeft, 4)]
    [InlineData(Keys.kbDel, Keys.kbRight, 2)]
    [InlineData(Keys.kbDel, Keys.kbLeft, 4)]
    public void RemovesAKeyboardSelectionInBothDirections(ushort key, ushort direction, int start)
    {
        TInputLine line = Line("abcdef", start);
        Press(line, direction, Keys.kbShift, 2);
        Press(line, key);
        Assert.Equal(("abef", 2, 0, 0), State(line));
        Type(line, "X");
        Assert.Equal(("abXef", 3, 0, 0), State(line));
    }

    [Theory]
    [InlineData(Keys.kbBack, 1, 4)]
    [InlineData(Keys.kbBack, 4, 1)]
    [InlineData(Keys.kbDel, 1, 4)]
    [InlineData(Keys.kbDel, 4, 1)]
    public void RemovesAMouseSelectionInBothDirections(ushort key, int from, int to)
    {
        TInputLine line = Line("abcdef", 6);
        Drag(line, from, to);
        Assert.Equal((1, 4, to), (line.SelStart, line.SelEnd, line.CurPos));
        Press(line, key);
        Assert.Equal(("aef", 1, 0, 0), State(line));
        Type(line, "X");
        Assert.Equal("aXef", line.Data);
    }

    [Theory]
    [InlineData(Keys.kbBack)]
    [InlineData(Keys.kbDel)]
    public void RemovesEverythingAfterADoubleClickOrTheFocus(ushort key)
    {
        TInputLine line = Line("abcdef", 3);
        Drag(line, 2, 2, doubleClick: true);
        Press(line, key);
        Assert.Equal(("", 0, 0, 0), State(line));
        Type(line, "X");
        Assert.Equal("X", line.Data);

        line.Data = "again";
        line.SetState(Views.sfSelected, false);
        line.SetState(Views.sfSelected, true);   // the focus selects everything
        Press(line, key);
        Assert.Equal(("", 0, 0, 0), State(line));
    }

    [Theory]
    [InlineData(Emoji)]
    [InlineData(Combining)]
    [InlineData(Family)]
    [InlineData(Flag)]
    public void RemovesWholeCharacters(string character)
    {
        foreach (ushort key in new[] { Keys.kbBack, Keys.kbDel })
        foreach (bool forward in new[] { true, false })
        {
            TInputLine line = Line("a" + character + character + "b", forward ? 1 : 1 + 2 * character.Length);
            Press(line, forward ? Keys.kbRight : Keys.kbLeft, Keys.kbShift);
            Press(line, key);
            Assert.Equal(("a" + character + "b", forward ? 1 : 1 + character.Length, 0, 0), State(line));
        }
    }

    [Fact]
    public void WithoutASelectionOneCharacterGoes()
    {
        TInputLine line = Line("ab" + Emoji + "cd", 4);
        Press(line, Keys.kbBack);
        Assert.Equal(("abcd", 2, 0, 0), State(line));
        Press(line, Keys.kbDel);
        Assert.Equal(("abd", 2, 0, 0), State(line));
        Press(line, Keys.kbBack, times: 3);
        Assert.Equal(("d", 0, 0, 0), State(line));
        Press(line, Keys.kbDel, times: 2);
        Assert.Equal(("", 0, 0, 0), State(line));
    }

    [Fact]
    public void AnEmptiedSelectionIsNone()
    {
        TInputLine line = Line("abcd", 2);
        Press(line, Keys.kbRight, Keys.kbShift);
        Press(line, Keys.kbLeft, Keys.kbShift);
        Press(line, Keys.kbBack);
        Assert.Equal(("acd", 1, 0, 0), State(line));
    }

    [Theory]
    [InlineData(Keys.kbBack)]
    [InlineData(Keys.kbDel)]
    public void OverwriteModeDeletesTheSame(ushort key)
    {
        TInputLine line = Line("abcdef", 1);
        Press(line, Keys.kbIns);
        Press(line, Keys.kbRight, Keys.kbShift, 2);
        Press(line, key);
        Assert.Equal(("adef", 1, 0, 0), State(line));
    }

    [Theory]
    [InlineData(Keys.kbBack)]
    [InlineData(Keys.kbDel)]
    public void AScrolledLineShowsTheCaret(ushort key)
    {
        TInputLine line = Line(new string('x', 60), 0, width: 12);
        Press(line, Keys.kbEnd);
        Press(line, Keys.kbLeft, Keys.kbShift, 30);
        Press(line, key);
        Assert.Equal((new string('x', 30), 30, 0, 0), State(line));
        Assert.InRange(line.CurPos - line.FirstPos, 1, 10);   // and a character before it, so the line does not look empty
    }

    [Theory]
    [InlineData(Keys.kbBack)]
    [InlineData(Keys.kbDel)]
    public void ATextReplacedUnderTheSelectionIsSafe(ushort key)
    {
        TInputLine line = Line("abcdef", 6);
        (line.SelStart, line.SelEnd) = (1, 6);
        line.Data = "xyz";
        Press(line, key);
        Assert.Equal(("x", 1, 0, 0), State(line));
    }

    [Fact]
    public void TypingOverAReplacedTextIsSafe()
    {
        TInputLine line = Line("abcdef", 6);
        (line.SelStart, line.SelEnd) = (1, 6);
        line.Data = "xyz";
        Type(line, "q");
        Assert.Equal(("xq", 2, 0, 0), State(line));
        line.Data = "";
        Type(line, "r");
        Assert.Equal(("r", 1, 0, 0), State(line));
    }

    [Fact]
    public void ShiftDoesNotChangeBackspaceAndCtrlOrAltStayUnused()
    {
        TInputLine line = Line("abcdef", 1);
        Press(line, Keys.kbRight, Keys.kbShift, 2);
        foreach ((ushort key, uint modifier) in new[] { (Keys.kbCtrlBack, Keys.kbCtrlShift), (Keys.kbAltBack, Keys.kbAltShift) })
        {
            var ev = new TEvent { What = Events.evKeyDown };
            ev.keyDown.keyCode = key;
            ev.keyDown.controlKeyState = modifier;
            line.HandleEvent(ref ev);
            Assert.Equal(Events.evKeyDown, ev.What);
            Assert.Equal(("abcdef", 3, 1, 3), State(line));
        }
        Press(line, Keys.kbBack, Keys.kbShift);
        Assert.Equal(("adef", 1, 0, 0), State(line));
    }

    [Theory]
    [InlineData(Keys.kbBack)]
    [InlineData(Keys.kbDel)]
    public void AMaskedLineDeletesWithoutTelling(ushort key)
    {
        _clipboard.SetText("before");
        TInputLine line = Line("s" + Emoji + "cret", 1);
        line.PasswordChar = '*';
        Press(line, Keys.kbRight, Keys.kbShift, 2);
        Press(line, key);
        Assert.Equal(("sret", 1, 0, 0), State(line));
        Assert.Equal("before", _clipboard.GetText());
        Drag(line, 0, 3);                  // one mask character for each character
        Press(line, key);
        Assert.Equal(("t", 0, 0, 0), State(line));
        Assert.True(line.HoldsSecret);
        Assert.Equal("before", _clipboard.GetText());
    }

    private sealed class CountingLine() : TInputLine(new TRect(0, 0, 20, 1), 65)
    {
        public int Inserted;
        public override bool InsertChar(char value) { Inserted++; return base.InsertChar(value); }
    }

    private sealed class CountingValidator : TFilterValidator
    {
        public int Input, Final;
        public CountingValidator() : base("abc") { }
        public override bool IsValidInput(string? s, bool suppressFill) { Input++; return base.IsValidInput(s, suppressFill); }
        public override bool IsValid(string? s) { Final++; return base.IsValid(s); }
    }

    [Theory]
    [InlineData(Keys.kbBack)]
    [InlineData(Keys.kbDel)]
    public void ValidationIsAskedWhenItWasAskedBefore(ushort key)
    {
        var validator = new CountingValidator();
        CountingLine line = Host(new CountingLine { Validator = validator }, "aXXb", 1);
        Press(line, Keys.kbRight, Keys.kbShift, 2);
        Press(line, key);
        Assert.Equal((0, 0, 0), (validator.Input, validator.Final, line.Inserted));
        Assert.Equal("ab", line.Data);
        Assert.True(line.Valid(Views.cmOK));
    }

    [Fact]
    public void ATextWithNulIsNotCutAndCanBeDeleted()
    {
        _clipboard.SetText("before");
        TInputLine line = Line("ab\0cd", 5);
        line.SelectAll(true);
        Press(line, Keys.kbCtrlC, Keys.kbCtrlShift);
        Press(line, Keys.kbCtrlX, Keys.kbCtrlShift);
        Assert.Equal(("ab\0cd", 5, 0, 5), State(line));
        Assert.Equal("before", _clipboard.GetText());
        Press(line, Keys.kbBack);
        Assert.Equal(("", 0, 0, 0), State(line));
    }
}
