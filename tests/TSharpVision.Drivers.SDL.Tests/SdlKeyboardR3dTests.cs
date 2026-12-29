using System.Runtime.InteropServices;
using TSharpVision.CodeEditor;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled;
using NativeSdl = global::SDL3.SDL;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// TV20-R3d, synthetic: SDL event structures go through the event switch of either driver (no window, no layout, no input
/// method) and what comes out is typed into real controls, dialogs and menus. The order of the events is the one SDL's
/// Windows backend produces: a key press, then the text it commits; an input method commits text without a key.
/// </summary>
[Collection("SDL initialization")]
public sealed class SdlKeyboardR3dTests
{
    private const ushort LAlt = SdlKeyTranslator.SDL_KMOD_LALT, RAlt = SdlKeyTranslator.SDL_KMOD_RALT,
        LCtrl = SdlKeyTranslator.SDL_KMOD_LCTRL, LShift = SdlKeyTranslator.SDL_KMOD_LSHIFT;
    private const uint DeadAcute = 0xB4, DeadCaron = 0x2C7;

    public enum Control { InputLine, Editor, CodeEditor }

    /// <summary>One driver, fed with one drain of native events at a time.</summary>
    /// <param name="gpu">Which driver.</param>
    /// <param name="windows">The rules of Windows layouts, on every system the tests run on.</param>
    /// <param name="keymap">The layout the driver asks; none by default.</param>
    /// <param name="macAltKeys">On a Mac the Option keys that are Alt; null for the other systems.</param>
    internal sealed class Keyboard(bool gpu, bool windows = true, Func<NativeSdl.Scancode, NativeSdl.Keymod, uint>? keymap = null, ushort? macAltKeys = null) : IDisposable
    {
        private readonly SDLDriver? _renderer = gpu ? null : new SDLDriver { HeldKeysForTesting = { WindowsLayouts = windows, KeymapForTesting = keymap, MacAltKeys = macAltKeys } };
        private readonly SDLGpuDriver? _gpu = gpu ? new SDLGpuDriver { HeldKeysForTesting = { WindowsLayouts = windows, KeymapForTesting = keymap, MacAltKeys = macAltKeys } } : null;
        private readonly List<IntPtr> _texts = [];
        private readonly List<NativeSdl.Event> _drain = [];

        public Keyboard Key(uint key, bool down, ushort mod = 0, bool repeat = false)
        {
            var e = new NativeSdl.Event { Type = (uint)(down ? NativeSdl.EventType.KeyDown : NativeSdl.EventType.KeyUp) };
            e.Key.Key = (NativeSdl.Keycode)key;
            e.Key.Scancode = ScancodeOf(key);
            e.Key.Mod = (NativeSdl.Keymod)mod;
            e.Key.Down = down;
            e.Key.Repeat = repeat;
            _drain.Add(e);
            return this;
        }

        // The US places of the letters and digits.
        private static NativeSdl.Scancode ScancodeOf(uint key) => key switch
        {
            >= 'a' and <= 'z' => NativeSdl.Scancode.A + (int)(key - 'a'),
            >= '1' and <= '9' => NativeSdl.Scancode.Alpha1 + (int)(key - '1'),
            '0' => NativeSdl.Scancode.Alpha0,
            _ => default,
        };

        public Keyboard Tap(uint key, ushort mod = 0) => Key(key, true, mod).Key(key, false, mod);

        public Keyboard Commit(string text)
        {
            var e = new NativeSdl.Event { Type = (uint)NativeSdl.EventType.TextInput };
            e.Text.Text = Utf8(text);
            _drain.Add(e);
            return this;
        }

        public Keyboard Editing(string text)
        {
            var e = new NativeSdl.Event { Type = (uint)NativeSdl.EventType.TextEditing };
            e.Edit.Text = Utf8(text);
            _drain.Add(e);
            return this;
        }

        /// <summary>A key that types: press, commit, release.</summary>
        public Keyboard Type(uint key, string text, ushort mod = 0) => Key(key, true, mod).Commit(text).Key(key, false, mod);

        public Keyboard FocusLost()
        {
            _drain.Add(new NativeSdl.Event { Type = (uint)NativeSdl.EventType.WindowFocusLost });
            return this;
        }

        /// <summary>The published events, as <see cref="TProgram.GetEvent"/> hands them to views.</summary>
        public List<TEvent> Read()
        {
            NativeSdl.Event[] drain = [.. _drain];
            _drain.Clear();
            if (_gpu != null) _gpu.DrainForTesting(drain);
            else _renderer!.DrainForTesting(drain);
            var events = new List<TEvent>();
            IDriver driver = (IDriver?)_gpu ?? _renderer!;
            while (driver.ReadKeyEvent(out TEvent ev)) events.Add(ev);
            return events;
        }

        private IntPtr Utf8(string text)
        {
            IntPtr p = Marshal.StringToCoTaskMemUTF8(text);
            _texts.Add(p);
            return p;
        }

        public void Dispose()
        {
            foreach (IntPtr p in _texts) Marshal.FreeCoTaskMem(p);
        }
    }

    private static void Play(StyledTestScene scene, Keyboard keyboard)
    {
        foreach (TEvent ev in keyboard.Read()) scene.Driver.EnqueueKey(ev);
    }

    private static string TextOf(TView view)
    {
        if (view is TInputLine line) return line.Data;
        var editor = (TEditor)view;
        return string.Concat(Enumerable.Range(0, (int)editor.bufLen).Select(i => editor.BufChar((uint)i)));
    }

    private static TView Create(Control control)
    {
        var r = new TRect(2, 2, 60, 10);
        return control switch
        {
            Control.InputLine => new TInputLine(new TRect(2, 2, 60, 3), 200),
            Control.Editor => new TEditor(r, null, null, null, 4096),
            _ => new TCodeEditor(r, null, null, null, null),
        };
    }

    // Runs a real modal dialog with one control; Esc ends it. Returns the control's text and how the dialog ended.
    private static (string Text, ushort Result) InDialog(Control control, bool gpu, Action<Keyboard> script)
    {
        using var scene = new StyledTestScene();
        using var keyboard = new Keyboard(gpu);
        TView view = Create(control);
        var dialog = new TDialog(new TRect(2, 2, 70, 20), "Keyboard");
        dialog.Insert(view);
        script(keyboard);
        keyboard.Tap(SdlKeyTranslator.SDLK_ESCAPE);
        Play(scene, keyboard);
        ushort result = 0;
        string text = string.Empty;
        view.Select();
        result = scene.App.DeskTop!.ExecView(dialog);
        text = TextOf(view);
        dialog.ShutDown();
        return (text, result);
    }

    public static IEnumerable<object[]> Everywhere() =>
        from gpu in new[] { false, true }
        from control in Enum.GetValues<Control>()
        select new object[] { gpu, control };

    // ── text into controls ──────────────────────────────────────────────────

    [Theory, MemberData(nameof(Everywhere))]
    public void Czech_text_with_dead_keys_and_AltGr_is_typed_once(bool gpu, Control control)
    {
        (string text, ushort result) = InDialog(control, gpu, k => k
            .Type('p', "P", LShift).Type('5', "ř").Type('9', "í").Type('l', "l").Type('i', "i").Type('3', "š")
            .Type(' ', " ")
            .Tap(DeadCaron, LShift).Type('t', "ť").Tap(DeadAcute).Type('u', "ú")   // dead keys commit nothing themselves
            .Tap(DeadAcute).Type(' ', "´")
            .Key(SdlKeyTranslator.SDLK_RALT, true, RAlt)
            .Type('e', "€", RAlt).Type('2', "@", RAlt)
            .Key(SdlKeyTranslator.SDLK_RALT, false));
        Assert.Equal("Příliš ťú´€@", text);
        Assert.Equal(Views.cmCancel, result);
    }

    // A dead key and a letter it does not combine with: Windows commits both characters with the second key.
    [Theory, MemberData(nameof(Everywhere))]
    public void A_dead_key_that_does_not_combine_gives_both_characters(bool gpu, Control control) =>
        Assert.Equal("´x", InDialog(control, gpu, k => k.Tap(DeadAcute).Key('x', true).Commit("´").Commit("x").Key('x', false)).Text);

    [Theory, MemberData(nameof(Everywhere))]
    public void Wide_text_surrogates_and_combining_marks_arrive_whole(bool gpu, Control control)
    {
        const string family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";
        (string text, _) = InDialog(control, gpu, k => k
            .Commit("日本語").Commit("\U0001F600").Commit(family).Commit("e\u0301").Commit("한글").Commit("\U00020BB7"));
        Assert.Equal("日本語\U0001F600" + family + "e\u0301한글\U00020BB7", text);
    }

    [Theory, MemberData(nameof(Everywhere))]
    public void A_held_key_repeats_its_text(bool gpu, Control control) =>
        Assert.Equal("ěěěě", InDialog(control, gpu, k => k
            .Key('2', true).Commit("ě").Key('2', true, repeat: true).Commit("ě").Key('2', true, repeat: true).Commit("ě")
            .Key('2', true, repeat: true).Commit("ě").Key('2', false)).Text);

    // The composition is shown by the system's own window (SDL_HINT_IME_IMPLEMENTED_UI is not set): nothing of it reaches
    // the control, and the commit arrives exactly once, whatever it replaces.
    [Theory, MemberData(nameof(Everywhere))]
    public void A_composition_changes_nothing_until_it_is_committed(bool gpu, Control control)
    {
        Assert.Equal("a你好b", InDialog(control, gpu, k => k
            .Type('a', "a").Editing("n").Editing("ni").Editing("你h").Editing("").Commit("你好").Type('b', "b")).Text);
        Assert.Equal("ab", InDialog(control, gpu, k => k.Type('a', "a").Editing("ni").Editing("").Type('b', "b")).Text);
    }

    [Theory, MemberData(nameof(Everywhere))]
    public void Paste_and_copy_by_shortcut_keep_wide_text(bool gpu, Control control)
    {
        IClipboardService previous = ClipboardService.Current;
        var clipboard = new InMemoryClipboardService();
        clipboard.SetText("Žluť 日本 \U0001F600");
        ClipboardService.Current = clipboard;
        try
        {
            Assert.Equal("<Žluť 日本 \U0001F600>", InDialog(control, gpu, k => k
                .Type(',', "<", LShift).Tap('v', LCtrl).Type('.', ">", LShift)).Text);
        }
        finally { ClipboardService.Current = previous; }
    }

    // ── focus, dialogs, menus ───────────────────────────────────────────────

    // Shift+Tab, Tab and hot keys between two lines: text goes to the line that has the focus when it is read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_follows_the_focus_in_a_modal_dialog(bool gpu)
    {
        using var scene = new StyledTestScene();
        using var keyboard = new Keyboard(gpu);
        var first = new TInputLine(new TRect(12, 2, 40, 3), 40);
        var second = new TInputLine(new TRect(12, 4, 40, 5), 40);
        var dialog = new TDialog(new TRect(2, 2, 60, 12), "Focus");
        dialog.Insert(first);
        dialog.Insert(new TLabel(new TRect(1, 2, 11, 3), "~F~irst", first));
        dialog.Insert(second);
        dialog.Insert(new TLabel(new TRect(1, 4, 11, 5), "~E~cho", second));
        dialog.SelectNext(false);
        first.Select();
        Play(scene, keyboard
            .Type('4', "č").Tap(SdlKeyTranslator.SDLK_TAB).Commit("漢字")
            // A line that gets the focus selects its text: End keeps it.
            .Tap(SdlKeyTranslator.SDLK_TAB, LShift).Tap(SdlKeyTranslator.SDLK_END)
            .Type('e', "€", RAlt)                                             // AltGr+E is not the hot key of Echo
            .Tap('e', LAlt).Tap(SdlKeyTranslator.SDLK_END).Type('0', "é")     // Left Alt+E is
            .Tap(SdlKeyTranslator.SDLK_ESCAPE));
        Assert.Equal(Views.cmCancel, scene.App.DeskTop!.ExecView(dialog));
        Assert.Equal(("č€", "漢字é"), (first.Data, second.Data));
        dialog.ShutDown();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AltGr_text_opens_no_menu_and_a_menu_shortcut_types_nothing(bool gpu)
    {
        using var keyboard = new Keyboard(gpu);
        IDriver? previous = TDisplay.driver;
        var driver = new NullDriver(80, 25);
        driver.Initialize();
        TDisplay.driver = driver;
        TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
        StyledTestScene.ResetQueue();
        var app = new ModernDialogApp();
        try
        {
            var line = new TInputLine(new TRect(2, 2, 40, 3), 40);
            var window = new TWindow(new TRect(2, 2, 60, 12), "Edit", 1);
            window.Insert(line);
            app.DeskTop!.Insert(window);
            line.Select();
            keyboard.Type('e', "€", RAlt)                                      // ~E~dit is Alt+E
                .Type('a', "a")
                .Tap('f', LAlt).Tap(SdlKeyTranslator.SDLK_ESCAPE).Tap(SdlKeyTranslator.SDLK_ESCAPE)
                .Type('b', "b")
                .Tap('x', LAlt);                                               // Alt+X ends the program
            foreach (TEvent ev in keyboard.Read()) driver.EnqueueKey(ev);
            app.Run();
            Assert.Equal("€ab", line.Data);
        }
        finally
        {
            app.ShutDown();
            StyledTestScene.ResetQueue();
            TDisplay.driver = previous;
        }
    }

    // Alt+Tab away: SDL releases the keys, then reports the lost focus. No modifier survives, and the first text after
    // coming back carries none, with a key or from an input method.
    [Theory]
    [InlineData(false, SdlKeyTranslator.SDLK_LALT, LAlt)]
    [InlineData(true, SdlKeyTranslator.SDLK_LALT, LAlt)]
    [InlineData(false, SdlKeyTranslator.SDLK_RALT, RAlt)]
    [InlineData(true, SdlKeyTranslator.SDLK_RALT, RAlt)]
    [InlineData(false, SdlKeyTranslator.SDLK_LCTRL, LCtrl)]
    [InlineData(true, SdlKeyTranslator.SDLK_LCTRL, LCtrl)]
    [InlineData(false, SdlKeyTranslator.SDLK_LSHIFT, LShift)]
    [InlineData(true, SdlKeyTranslator.SDLK_LSHIFT, LShift)]
    public void No_modifier_is_stuck_after_the_focus_was_lost(bool gpu, uint key, ushort mod)
    {
        using var keyboard = new Keyboard(gpu);
        List<TEvent> lost = keyboard.Key(key, true, mod).FocusLost().Read(); // also without the releases
        Assert.Equal(0u, lost.Last(e => e.What == Events.evModifierChanged).Modifiers);

        List<TEvent> back = keyboard.Commit("語").Type('a', "a").Read();
        Assert.Equal(["語", "a"], back.Where(e => e.What == Events.evKeyDown).Select(e => e.keyDown.text));
        Assert.All(back, e => Assert.Equal(0u, e.keyDown.controlKeyState));
        Assert.DoesNotContain(back, e => e.What == Events.evModifierChanged);
    }

    // The commit SDL forces when a window loses the focus during a composition comes before the focus event.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_committed_by_losing_the_focus_is_kept(bool gpu)
    {
        using var keyboard = new Keyboard(gpu);
        List<TEvent> events = keyboard.Editing("にほ").Commit("にほ").FocusLost().Read();
        Assert.Equal(["にほ"], events.Select(e => e.keyDown.text));
    }
}
