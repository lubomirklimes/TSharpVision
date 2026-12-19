using TSharpVision.Constants;
using TSharpVision.Tests.Infrastructure;
using Xunit;

namespace TSharpVision.Tests.Core;

/// <summary>The keys a program gives to commands, and who carries the command out.</summary>
[Collection("NonParallel")]
public sealed class KeyBindingTests : IDisposable
{
    private const uint Meta = Keys.kbMetaShift, Shift = Keys.kbLeftShift, Ctrl = Keys.kbCtrlShift, Alt = Keys.kbAltShift;
    private const ushort cmOwn = 180;

    private readonly DriverScope _driver = new();
    private readonly EditorClipboardScope _editorClipboard = new();
    private readonly ClipboardServiceScope _clipboardScope = new();
    private readonly InMemoryClipboardService _clipboard = new();
    private readonly TCommandSet _commands = TView.curCommandSet;
    private readonly App _app;

    public KeyBindingTests()
    {
        ClipboardService.Current = _clipboard;
        _app = new App();
        _app.KeyBindings.Clear();
        var mac = new TKeyBindings(macDefaults: true);
        foreach (char letter in "CXVAZ")
            if (mac.TryGetCommand(Press(letter, Meta).keyDown, out ushort command)) _app.KeyBindings.Bind(letter, Meta, command);
        _app.KeyBindings.Bind('Z', Meta | Shift, Views.cmRedo);
    }

    public void Dispose()
    {
        _app.ShutDown();
        TView.curCommandSet = _commands;
        _clipboardScope.Dispose();
        _editorClipboard.Dispose();
        _driver.Dispose();
    }

    private sealed class App : TProgram
    {
        public readonly List<ushort> Seen = new();

        public override void HandleEvent(ref TEvent ev)
        {
            if (ev.What == Events.evCommand) Seen.Add(ev.message.command);
            base.HandleEvent(ref ev);
        }
    }

    private static TEvent Press(ushort code, uint modifiers, string? text = null)
    {
        var ev = new TEvent { What = Events.evKeyDown };
        ev.keyDown.keyCode = code;
        ev.keyDown.charScan = new CharScanType(code);
        ev.keyDown.controlKeyState = modifiers;
        ev.keyDown.text = text ?? string.Empty;
        return ev;
    }

    // One key as the event loop handles it, with the commands it leads to.
    private void Send(ushort code, uint modifiers, string? text = null)
    {
        TEvent ev = Press(code, modifiers, text);
        _app.HandleEvent(ref ev);
        for (int i = 0; i < 4; i++)
        {
            ev = default;
            _app.GetEvent(ref ev);
            if (ev.What == Events.evNothing) break;
            _app.HandleEvent(ref ev);
        }
    }

    private T Show<T>(T view) where T : TView
    {
        var window = new TDialog(new TRect(1, 1, 60, 15), "T");
        window.Insert(view);
        _app.DeskTop!.Insert(window);
        view.Select();
        return view;
    }

    private static string Text(TEditor editor) =>
        string.Concat(Enumerable.Range(0, (int)editor.bufLen).Select(i => editor.BufChar((uint)i)));

    // ── The table ──────────────────────────────────────────────────────────

    [Fact]
    public void ALetterHasOneFormWhateverItsKeyCode()
    {
        var keys = new TKeyBindings(macDefaults: false);
        Assert.Equal(0, keys.Count);
        keys.Bind('S', Meta, 1);
        keys.Bind('s', Meta, 2);               // the same key
        keys.Bind('S', Meta | Ctrl, 3);
        keys.Bind(Keys.kbAltS, Meta | Alt, 4);
        keys.Bind('7', Alt, 5);
        keys.Bind(Keys.kbF5, Meta, 6);
        Assert.Equal(5, keys.Count);

        Assert.Equal(2, Command('s', Meta));
        Assert.Equal(2, Command('S', Meta | Keys.kbCapsState | Keys.kbNumState));
        Assert.Equal(0, Command('S', Meta | Shift));
        Assert.Equal(3, Command(Keys.kbCtrlS, Meta | Ctrl));
        Assert.Equal(4, Command('S', Meta | Alt));
        Assert.Equal(5, Command(Keys.kbAlt7, Alt));
        Assert.Equal(6, Command(Keys.kbF5, Meta));
        Assert.Equal(0, Command(Keys.kbF5, 0));
        Assert.Equal(0, Command(0, Meta));

        Assert.True(keys.Unbind('S', Meta));
        Assert.False(keys.Unbind('S', Meta));
        keys.Clear();
        Assert.Equal(0, keys.Count);
        keys.Bind(Keys.kbCtrlS, 0, 7);         // the code says Ctrl
        keys.Bind(Keys.kbAltS, 0, 8);
        Assert.Equal(7, Command(Keys.kbCtrlS, Ctrl));
        Assert.Equal(8, Command(Keys.kbAltS, Alt));
        Assert.Throws<ArgumentOutOfRangeException>(() => keys.Bind(0, Meta, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => keys.Bind('S', Meta, 0));

        ushort Command(ushort code, uint modifiers) =>
            keys.TryGetCommand(Press(code, modifiers).keyDown, out ushort command) ? command : (ushort)0;
    }

    [Fact]
    public void AControlKeyThatIsNoLetterIsNotTakenForOne()
    {
        // Enter, Tab and Backspace have the low bytes of Ctrl+M, Ctrl+I and Ctrl+H, but key codes of their own.
        var keys = new TKeyBindings(macDefaults: false);
        keys.Bind('M', Ctrl, 1);
        keys.Bind('H', Ctrl, 2);
        Assert.False(keys.TryGetCommand(Press(Keys.kbEnter, Ctrl).keyDown, out _));
        Assert.False(keys.TryGetCommand(Press(Keys.kbCtrlBack, Ctrl).keyDown, out _));
    }

    [Fact]
    public void ANewProgramHasTheCommandKeysOnMacOsOnly()
    {
        var mac = new TKeyBindings(macDefaults: true);
        Assert.Equal(6, mac.Count);
        Assert.True(mac.TryGetCommand(Press('Z', Meta | Shift).keyDown, out ushort redo));
        Assert.Equal(Views.cmRedo, redo);
        var other = new App();
        Assert.Equal(OperatingSystem.IsMacOS() ? 6 : 0, other.KeyBindings.Count);
        Assert.NotSame(_app.KeyBindings, other.KeyBindings);
        other.ShutDown();
    }

    // ── Focused controls ───────────────────────────────────────────────────

    [Fact]
    public void AnInputLineCarriesOutItsCommandsOnce()
    {
        var line = Show(new TInputLine(new TRect(2, 2, 30, 3), 60));
        line.SetData("hello");
        Send('a', Meta, "a");
        Assert.Equal((0, 5), (line.SelStart, line.SelEnd));
        Send('c', Meta, "c");
        Assert.Equal("hello", _clipboard.GetText());
        Send(Keys.kbEnd, 0);
        Send('v', Meta, "v");
        Assert.Equal("hellohello", line.Data);
        Send('a', Meta, "a");
        Send('x', Meta, "x");
        Assert.Equal("", line.Data);
        Assert.Equal("hellohello", _clipboard.GetText());
        Assert.Empty(_app.Seen);
    }

    [Fact]
    public void AMaskedLineIsNotCopied()
    {
        _clipboard.SetText("before");
        var line = Show(new TInputLine(new TRect(2, 2, 30, 3), 60) { PasswordChar = '*' });
        line.SetData("secret");
        Send('a', Meta);
        Send('c', Meta);
        Send('x', Meta);
        Assert.Equal("before", _clipboard.GetText());
        Assert.Equal("secret", line.Data);
        Assert.Empty(_app.Seen);
    }

    [Fact]
    public void AnEditorCarriesOutItsCommandsOnce()
    {
        var memo = Show(new TMemo(new TRect(2, 2, 40, 8), null, null, null, 1024));
        memo.InsertText("one\ntwo");
        Send('a', Meta, "a");
        Send('c', Meta, "c");
        Assert.Equal("one\ntwo", _clipboard.GetText()!.Replace("\r\n", "\n"));
        Send('x', Meta, "x");
        Assert.Equal("", Text(memo));
        Send('z', Meta, "z");
        Assert.Equal("one\ntwo", Text(memo));
        Send('Z', Meta | Shift, "Z");
        Assert.Equal("", Text(memo));
        Send('v', Meta, "v");
        Assert.Equal("one\ntwo", Text(memo));
        Assert.Empty(_app.Seen);
    }

    [Theory]
    [InlineData('o', Meta)]
    [InlineData('2', Ctrl)]
    [InlineData('n', Meta)]
    [InlineData('n', Meta | Ctrl | Shift)]
    public void AShortcutThatALineLeavesPressesNothingInItsDialog(char key, uint modifiers)
    {
        var line = new TInputLine(new TRect(2, 2, 30, 3), 60);
        var radio = new TRadioButtons(new TRect(2, 5, 30, 7), new TSItem("~1~", new TSItem("~2~", null)));
        var other = new TInputLine(new TRect(12, 8, 30, 9), 60);
        var dialog = new TDialog(new TRect(1, 1, 60, 15), "T");
        dialog.Insert(line);
        dialog.Insert(radio);
        dialog.Insert(other);
        dialog.Insert(new TLabel(new TRect(2, 8, 10, 9), "~N~ame", other));
        dialog.Insert(new TButton(new TRect(2, 10, 14, 12), "~O~K", Views.cmOK, 0));
        line.Select();
        _driver.Driver.EnqueueKey(Press(key, modifiers, key.ToString()));
        _driver.Driver.EnqueueKey(Press(key, modifiers));
        _driver.Driver.EnqueueKey(Press(Keys.kbEsc, 0));
        Assert.Equal(Views.cmCancel, _app.DeskTop!.ExecView(dialog));
        Assert.Equal(("", 0), (line.Data, (int)radio.value));
        Assert.Same(line, dialog.current);
    }

    [Fact]
    public void AMetaKeyEndsAPrefixOfTheEditor()
    {
        _clipboard.SetText("CLIP");
        var memo = Show(new TMemo(new TRect(2, 2, 40, 8), null, null, null, 1024));
        memo.InsertText("abc");
        memo.SetSelect(0, 3, false);
        Send(Keys.kbCtrlK, Ctrl);
        Assert.NotEqual(0, memo.keyState);
        Send('c', Meta, "c");
        Assert.Equal(("abc", "abc", 0), (Text(memo), _clipboard.GetText(), memo.keyState));
        Send(Keys.kbCtrlQ, Ctrl);
        Send('n', Meta, "n");                  // not bound
        Assert.Equal(("abc", 0), (Text(memo), memo.keyState));
    }

    [Fact]
    public void AKeyThatTypesIsNotTaken()
    {
        _app.KeyBindings.Bind('Q', 0, Views.cmCut);
        _app.KeyBindings.Bind('Q', 0, cmOwn);
        var line = Show(new TInputLine(new TRect(2, 2, 30, 3), 60));
        Send('q', 0, "q");
        Assert.Equal("q", line.Data);
        Assert.Empty(_app.Seen);
    }

    // ── The program ────────────────────────────────────────────────────────

    [Fact]
    public void AnUnusedKeyBecomesItsCommandOnceIfEnabled()
    {
        _app.KeyBindings.Bind('S', Meta, cmOwn);
        Send('s', Meta, "s");
        Assert.Equal([cmOwn], _app.Seen);

        TView.DisableCommand(cmOwn);
        Send('s', Meta, "s");
        Assert.Equal([cmOwn], _app.Seen);
    }

    [Fact]
    public void AKeyThatAViewHasUsedIsNotACommandToo()
    {
        _app.KeyBindings.Bind(Keys.kbHome, 0, cmOwn);
        var line = Show(new TInputLine(new TRect(2, 2, 30, 3), 60));
        line.SetData("hello");
        Send(Keys.kbHome, 0);
        Assert.Equal(0, line.CurPos);
        Assert.Empty(_app.Seen);
    }

    [Fact]
    public void ADialogDoesNotLetTheProgramsCommandsThrough()
    {
        _app.KeyBindings.Bind('S', Meta, cmOwn);
        var line = new TInputLine(new TRect(2, 2, 30, 3), 60);
        var dialog = new TDialog(new TRect(1, 1, 60, 15), "T");
        dialog.Insert(line);
        _clipboard.SetText("in");
        foreach (TEvent key in new[] { Press('v', Meta), Press('s', Meta), Press(Keys.kbEsc, 0) }) _driver.Driver.EnqueueKey(key);
        Assert.Equal(Views.cmCancel, _app.DeskTop!.ExecView(dialog));
        Assert.Equal("in", line.Data);
        Assert.Empty(_app.Seen);
    }
}
