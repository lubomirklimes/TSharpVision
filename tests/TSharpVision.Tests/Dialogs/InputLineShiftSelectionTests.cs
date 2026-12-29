using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Dialogs;

/// <summary>Shift with Left, Right, Home and End in an input line.</summary>
[Collection("NonParallel")]
public sealed class InputLineShiftSelectionTests : IDisposable
{
    private readonly DriverScope _driver = new();
    private readonly ClipboardServiceScope _scope = new();
    private readonly InMemoryClipboardService _clipboard = new();

    public InputLineShiftSelectionTests() => ClipboardService.Current = _clipboard;

    public void Dispose()
    {
        _scope.Dispose();
        _driver.Dispose();
    }

    private static TInputLine Line(string text, int cursor, int width = 30)
    {
        var line = new TInputLine(new TRect(0, 0, width, 1), 65);
        new TestGroup(new TRect(0, 0, 80, 25)).Insert(line);
        line.SetState(Views.sfSelected, true);
        line.SetData(text);
        line.SelStart = line.SelEnd = 0;
        line.CurPos = cursor;
        return line;
    }

    private static void Press(TInputLine line, uint modifiers, params ushort[] keys)
    {
        foreach (ushort key in keys)
        {
            var ev = new TEvent { What = Events.evKeyDown };
            ev.keyDown.keyCode = key;
            ev.keyDown.controlKeyState = modifiers;
            line.HandleEvent(ref ev);
            Assert.Equal(Events.evNothing, ev.What);
        }
    }

    private static void Shift(TInputLine line, params ushort[] keys) => Press(line, Keys.kbShift, keys);

    private static (int, int, int) State(TInputLine line) => (line.SelStart, line.SelEnd, line.CurPos);

    [Fact]
    public void ExtendsShortensAndCrossesTheAnchor()
    {
        TInputLine line = Line("abcdef", 3);
        Shift(line, Keys.kbRight, Keys.kbRight);
        Assert.Equal((3, 5, 5), State(line));
        Shift(line, Keys.kbLeft);
        Assert.Equal((3, 4, 4), State(line));
        Shift(line, Keys.kbLeft);
        Assert.Equal((line.SelStart, 3), (line.SelEnd, line.CurPos));
        Shift(line, Keys.kbLeft);
        Assert.Equal((2, 3, 2), State(line));
        Shift(line, Keys.kbEnd);
        Assert.Equal((3, 6, 6), State(line));
        Shift(line, Keys.kbHome);
        Assert.Equal((0, 3, 0), State(line));
    }

    [Fact]
    public void AtAnEndNothingChanges()
    {
        TInputLine line = Line("ab", 2);
        Shift(line, Keys.kbHome, Keys.kbLeft);
        Assert.Equal((0, 2, 0), State(line));
        TInputLine empty = Line("", 0);
        Shift(empty, Keys.kbLeft, Keys.kbRight, Keys.kbHome, Keys.kbEnd);
        Assert.Equal((0, 0, 0), State(empty));
    }

    [Fact]
    public void WithoutShiftTheSelectionGoes()
    {
        foreach (ushort key in new[] { Keys.kbLeft, Keys.kbRight, Keys.kbHome, Keys.kbEnd })
        {
            TInputLine line = Line("abcdef", 3);
            Shift(line, Keys.kbRight);
            Press(line, 0, key);
            Assert.Equal(line.SelStart, line.SelEnd);
        }
    }

    [Fact]
    public void ContinuesASelectionMadeInAnotherWay()
    {
        TInputLine line = Line("abcdef", 0);
        line.SelectAll(true);              // as focus does: the cursor is at the end
        Shift(line, Keys.kbLeft);
        Assert.Equal((0, 5, 5), State(line));

        line.SelStart = 1; line.SelEnd = 4; line.CurPos = 1;   // dragged to the left
        Shift(line, Keys.kbLeft);
        Assert.Equal((0, 4, 0), State(line));

        line.SelStart = 1; line.SelEnd = 3; line.CurPos = 5;   // set by an application, the cursor is elsewhere
        Shift(line, Keys.kbRight);
        Assert.Equal((5, 6, 6), State(line));
    }

    [Theory]
    [InlineData("\U0001F600")]
    [InlineData("e\u0301")]
    [InlineData("\U0001F468\u200D\U0001F469\u200D\U0001F467")]
    [InlineData("\U0001F1E8\U0001F1FF")]
    public void TakesWholeCharacters(string character)
    {
        TInputLine line = Line("a" + character + "b", 1);
        Shift(line, Keys.kbRight);
        Assert.Equal((1, 1 + character.Length, 1 + character.Length), State(line));
        Press(line, Keys.kbCtrlShift, Keys.kbCtrlC);
        Assert.Equal(character, _clipboard.GetText());
        Shift(line, Keys.kbLeft);
        Assert.Equal(line.SelStart, line.SelEnd);
    }

    [Fact]
    public void TypingAndCuttingReplaceTheSelection()
    {
        TInputLine line = Line("abcdef", 1);
        Shift(line, Keys.kbRight, Keys.kbRight);
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = 'X';
        ev.keyDown.text = "X";
        ev.keyDown.controlKeyState = Keys.kbShift;
        line.HandleEvent(ref ev);
        Assert.Equal("aXdef", line.Data);
        Shift(line, Keys.kbEnd);
        Press(line, Keys.kbShift, Keys.kbShiftDel);
        Assert.Equal(("aX", "def"), (line.Data, _clipboard.GetText()));
    }

    [Fact]
    public void AMaskedLineCanBeSelectedButNotCopied()
    {
        _clipboard.SetText("before");
        TInputLine line = Line("secret", 6);
        line.PasswordChar = '*';
        Shift(line, Keys.kbHome);
        Assert.Equal((0, 6, 0), State(line));
        Press(line, Keys.kbCtrlShift, Keys.kbCtrlC, Keys.kbCtrlX);
        Assert.Equal(("before", "secret"), (_clipboard.GetText(), line.Data));
    }

    [Fact]
    public void TheCursorStaysVisible()
    {
        TInputLine line = Line(new string('x', 60), 0, width: 12);
        Shift(line, Keys.kbEnd);
        Assert.InRange(line.CurPos - line.FirstPos, 0, 10);
        Shift(line, Keys.kbHome);
        Assert.Equal((0, 0), (line.FirstPos, line.CurPos));
    }
}
