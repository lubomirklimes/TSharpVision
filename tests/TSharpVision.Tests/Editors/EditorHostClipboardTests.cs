using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Editors;

/// <summary>Copy, cut and paste of an editor in a program that has no clipboard editor (<see cref="TEditor.clipboard"/>).</summary>
[Collection("NonParallel")]
public sealed class EditorHostClipboardTests : IDisposable
{
    private readonly DriverScope _driver = new();
    private readonly EditorClipboardScope _editorScope = new();
    private readonly ClipboardServiceScope _scope = new();
    private readonly TCommandSet _commands = TView.curCommandSet;
    private readonly TestClipboard _host = new();

    public EditorHostClipboardTests() => ClipboardService.Current = _host;

    public void Dispose()
    {
        TView.curCommandSet = _commands;
        _scope.Dispose();
        _editorScope.Dispose();
        _driver.Dispose();
    }

    private sealed class TestClipboard : IClipboardService
    {
        public string? Text;
        public bool Available = true, Rejects, Throws;
        public int Asked;

        public bool IsAvailable { get { Asked++; return Throws ? throw new InvalidOperationException() : Available; } }
        public string? GetText() => Throws ? throw new InvalidOperationException() : Text;
        public bool TryGetText(out string text) { text = GetText() ?? ""; return Text != null; }
        public bool SetText(string text)
        {
            if (Throws) throw new InvalidOperationException();
            if (Rejects) return false;
            Text = text;
            return true;
        }
    }

    private static TEditor Editor(string text, uint from = 0, uint to = 0)
    {
        var editor = new TEditor(new TRect(0, 0, 40, 6), null, null, null, 1024);
        editor.InsertText(text);
        editor.SetSelect(from, to, false);
        return editor;
    }

    private static string Text(TEditor editor) =>
        string.Concat(Enumerable.Range(0, (int)editor.bufLen).Select(i => editor.BufChar((uint)i)));

    private static void Press(TEditor editor, ushort key)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = key;
        ev.keyDown.charScan = new CharScanType(key);
        ev.keyDown.controlKeyState = Keys.kbCtrlShift;
        editor.HandleEvent(ref ev);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("Příliš žluťoučký\nkůň \U0001F600")]
    public void TextGoesFromOneEditorToAnother(string text)
    {
        TEditor first = Editor(text, 0, (uint)text.Length), second = Editor("");
        Press(first, Keys.kbCtrlC);
        Assert.Equal(text, _host.Text!.Replace("\r\n", "\n"));
        Assert.Equal(text, Text(first));
        Press(second, Keys.kbCtrlV);
        Assert.Equal(text, Text(second));
        Assert.Null(TEditor.clipboard);
    }

    [Fact]
    public void CutDeletesWhatWasCopied()
    {
        TEditor editor = Editor("hello world", 0, 6);
        Press(editor, Keys.kbCtrlX);
        Assert.Equal(("hello ", "world"), (_host.Text, Text(editor)));
    }

    [Fact]
    public void ATextThatTheClipboardWouldCutShortIsKept()
    {
        TEditor editor = Editor("ab\0cd", 0, 5);
        Press(editor, Keys.kbCtrlX);
        Assert.Equal(("ab\0cd", null), (Text(editor), _host.Text));
    }

    [Fact]
    public void WithAClipboardEditorATextWithNulIsPastedWhole()
    {
        _host.Text = "before";
        TEditor.clipboard = Editor("");
        TEditor first = Editor("ab\0cd", 0, 5), second = Editor("");
        Press(first, Keys.kbCtrlX);
        Assert.Equal(("", "before"), (Text(first), _host.Text));
        Press(second, Keys.kbCtrlV);
        Press(second, Keys.kbCtrlV);
        Assert.Equal("ab\0cdab\0cd", Text(second));

        _host.Text = "newer";   // another program copied
        TEditor third = Editor("");
        Press(third, Keys.kbCtrlV);
        Assert.Equal("newer", Text(third));
    }

    [Fact]
    public void AnOrdinaryCopyAfterATextWithNulGoesToTheHostAgain()
    {
        _host.Text = "same";
        TEditor.clipboard = Editor("");
        Press(Editor("a\0b", 0, 3), Keys.kbCtrlC);
        Press(Editor("same", 0, 4), Keys.kbCtrlC);
        TEditor target = Editor("");
        Press(target, Keys.kbCtrlV);
        Assert.Equal(("same", "same"), (Text(target), _host.Text));
    }

    [Fact]
    public void WithoutAHostClipboardATextWithNulStaysInTheClipboardEditor()
    {
        _host.Throws = true;
        TEditor.clipboard = Editor("");
        Press(Editor("a\0b", 0, 3), Keys.kbCtrlC);
        TEditor target = Editor("");
        Press(target, Keys.kbCtrlV);
        Assert.Equal("a\0b", Text(target));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void WithoutAClipboardNothingIsLost(bool available, bool rejects, bool throws)
    {
        (_host.Available, _host.Rejects, _host.Throws, _host.Text) = (available, rejects, throws, "before");
        TEditor editor = Editor("hello", 0, 5);
        Assert.False(editor.ClipCopy());
        Press(editor, Keys.kbCtrlX);
        Assert.Equal("hello", Text(editor));
        Assert.Equal("before", _host.Text);
        Assert.True(editor.HasSelection());
        if (!rejects)
        {
            Press(editor, Keys.kbCtrlV);
            Assert.Equal("hello", Text(editor));
        }
    }

    [Fact]
    public void AnEmptySelectionLeavesTheClipboardAlone()
    {
        _host.Text = "before";
        TEditor editor = Editor("hello");
        Assert.False(editor.ClipCopy());
        Press(editor, Keys.kbCtrlX);
        Assert.Equal(("before", "hello"), (_host.Text, Text(editor)));
    }

    [Fact]
    public void AClipboardEditorIsUsedAsBefore()
    {
        TEditor clipboard = Editor("");
        TEditor.clipboard = clipboard;
        _host.Rejects = true;
        TEditor editor = Editor("hello", 0, 5);
        Press(editor, Keys.kbCtrlX);          // the internal copy counts, whatever the host does
        Assert.Equal(("hello", ""), (Text(clipboard), Text(editor)));
    }

    [Fact]
    public void PasteIsEnabledWhileThereIsAClipboard()
    {
        TEditor editor = Editor("hello");
        editor.SetState(Views.sfActive, true);
        Assert.True(TView.CommandEnabled(Views.cmPaste));
        int asked = _host.Asked;
        editor.UpdateCommands();
        editor.UpdateCommands();
        Assert.Equal(asked, _host.Asked);     // not at every edit: the terminal driver looks for programs
        editor.SetState(Views.sfActive, false);
        Assert.False(TView.CommandEnabled(Views.cmPaste));

        _host.Available = false;
        editor.SetState(Views.sfActive, true);
        Assert.False(TView.CommandEnabled(Views.cmPaste));
        _host.Throws = true;
        editor.SetState(Views.sfActive, false);
        editor.SetState(Views.sfActive, true);
        Assert.False(TView.CommandEnabled(Views.cmPaste));
    }

    [Fact]
    public void AControlDigitIsNotTyped()
    {
        TEditor editor = Editor("");
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = '2';
        ev.keyDown.charScan = new CharScanType('2');
        ev.keyDown.text = "2";
        ev.keyDown.controlKeyState = Keys.kbCtrlShift;
        editor.HandleEvent(ref ev);
        Assert.Equal("", Text(editor));
        Assert.Equal(Events.evKeyDown, ev.What);
        Assert.Equal("2", ev.keyDown.text);
    }
}
