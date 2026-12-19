using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled;
using Keyboard = TSharpVision.Drivers.SDL.Tests.SdlKeyboardR3dTests.Keyboard;

namespace TSharpVision.Drivers.SDL.Tests;

internal static class MacOptionHint
{
    /// <summary>The hint exists for macOS only, and a value in the environment is not for a test to change.</summary>
    internal static string? SkipReason =>
        !OperatingSystem.IsMacOS() ? "SDL_MAC_OPTION_AS_ALT exists only on macOS."
        : Environment.GetEnvironmentVariable(global::SDL3.SDL.Hints.MacOptionAsAlt) != null ? "SDL_MAC_OPTION_AS_ALT is set in the environment."
        : null;
}

public sealed class MacOptionHintFactAttribute : FactAttribute { public MacOptionHintFactAttribute() => Skip = MacOptionHint.SkipReason!; }
public sealed class MacOptionHintTheoryAttribute : TheoryAttribute { public MacOptionHintTheoryAttribute() => Skip = MacOptionHint.SkipReason!; }

/// <summary>
/// TV20-R5b (R5a-05), synthetic: the event orders of SDL 3.4.10's Cocoa backend for Option chords, on every system. SDL sends
/// the press, then the text; for a dead accent neither. SDL_MAC_OPTION_AS_ALT changes the text, it does not remove it.
/// </summary>
[Collection("SDL initialization")]
public sealed class SdlOptionKeyR5bTests
{
    private const ushort LAlt = SdlKeyTranslator.SDL_KMOD_LALT, RAlt = SdlKeyTranslator.SDL_KMOD_RALT,
        LCtrl = SdlKeyTranslator.SDL_KMOD_LCTRL, LGui = SdlKeyTranslator.SDL_KMOD_LGUI;

    private static Keyboard Mac(bool gpu, ushort altKeys = LAlt) => new(gpu, windows: false, macAltKeys: altKeys);
    private static List<TEvent> Presses(List<TEvent> events) => events.Where(e => e.What == Events.evKeyDown).ToList();
    private static string Typed(List<TEvent> events) => string.Concat(Presses(events).Select(e => KeyText.PrintableText(e.keyDown)));

    [Theory]
    [InlineData(null, LAlt)]
    [InlineData("", LAlt)]
    [InlineData("only_left", LAlt)]
    [InlineData("none", (ushort)0)]
    [InlineData("None", (ushort)0)] // unknown to SDL, which then takes neither key for Alt
    [InlineData("0", (ushort)0)]
    [InlineData("only_right", RAlt)]
    [InlineData("both", (ushort)(LAlt | RAlt))]
    public void The_hint_says_which_Option_keys_are_Alt(string? hint, ushort expected) =>
        Assert.Equal(expected, SdlOptionKeys.AltKeysOf(hint));

    // The real SDL library, no window: the default yields to an application's value, and is set again after a reset.
    [MacOptionHintTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Both_drivers_ask_SDL_which_Option_keys_are_Alt(bool gpu)
    {
        const string hint = global::SDL3.SDL.Hints.MacOptionAsAlt;
        var press = new global::SDL3.SDL.Event { Type = (uint)global::SDL3.SDL.EventType.KeyDown };
        press.Key.Key = (global::SDL3.SDL.Keycode)'f';
        press.Key.Mod = (global::SDL3.SDL.Keymod)LAlt;
        press.Key.Down = true;
        bool Shortcut(string value)
        {
            Assert.True(global::SDL3.SDL.SetHint(hint, value));
            using var driver = gpu ? (IDisposable)new SDLGpuDriver() : new SDLDriver();
            var (metrics, scale) = (SdlCellMetrics.ForDensity(8, 16, 1f), new SdlDisplayScale(640, 400, 640, 400, 1f));
            if (driver is SDLGpuDriver other) { other.AttachForTest(metrics, scale, 80, 25); other.DrainForTesting(press); }
            else { ((SDLDriver)driver).AttachForTest(metrics, scale, 80, 25); ((SDLDriver)driver).DrainForTesting(press); }
            return ((IDriver)driver).ReadKeyEvent(out TEvent ev) && ev.keyDown.keyCode == Keys.kbAltF;
        }
        try
        {
            Assert.True(Shortcut("only_left"));
            Assert.False(Shortcut("none")); // waits for its text
        }
        finally { global::SDL3.SDL.ResetHint(hint); }
    }

    [MacOptionHintFact]
    public void The_default_hint_yields_to_the_application()
    {
        const string hint = global::SDL3.SDL.Hints.MacOptionAsAlt;
        global::SDL3.SDL.ResetHint(hint);
        try
        {
            SdlOptionKeys.SetDefaultHint();
            Assert.Equal("only_left", global::SDL3.SDL.GetHint(hint));
            Assert.Equal(LAlt, SdlOptionKeys.Current());
            Assert.True(global::SDL3.SDL.SetHint(hint, "none")); // later
            Assert.Equal(0, SdlOptionKeys.Current());
            SdlOptionKeys.SetDefaultHint();                      // and before
            Assert.Equal("none", global::SDL3.SDL.GetHint(hint));
        }
        finally { global::SDL3.SDL.ResetHint(hint); }
    }

    // With the hint SDL commits "f", without it "ƒ"; on a Czech layout "@" for 2.
    [Theory]
    [InlineData(false, 'f', "f", Keys.kbAltF)]
    [InlineData(true, 'f', "f", Keys.kbAltF)]
    [InlineData(false, 'f', "ƒ", Keys.kbAltF)]
    [InlineData(true, 'f', "ƒ", Keys.kbAltF)]
    [InlineData(false, '2', "@", Keys.kbAlt2)]
    [InlineData(true, '2', "@", Keys.kbAlt2)]
    public void A_left_Option_shortcut_is_one_press_and_no_text(bool gpu, char key, string text, ushort shortcut)
    {
        using Keyboard keyboard = Mac(gpu);
        List<TEvent> events = keyboard.Key(key, true, LAlt).Commit(text)
            .Key(key, true, LAlt, repeat: true).Commit(text).Key(key, false, LAlt).Read();
        Assert.Equal([shortcut, shortcut], Presses(events).Select(e => e.keyDown.keyCode));
        Assert.Equal("", Typed(events));
        Assert.Equal(shortcut, Assert.Single(events, e => e.What == Events.evKeyUp).keyDown.keyCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Left_Option_and_punctuation_types_once(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu);
        Assert.Equal("-", Typed(keyboard.Type('-', "-", LAlt).Read()));
        Assert.Equal("_", Typed(keyboard.Type('-', "_", LAlt | SdlKeyTranslator.SDL_KMOD_LSHIFT).Read())); // the key stays '-'
        Assert.Equal(" ", Typed(keyboard.Type(' ', " ", LAlt).Read()));
    }

    // The base keys of a Czech layout: there is no such Alt shortcut, so with the hint the key types what it types alone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Left_Option_and_a_letter_outside_ASCII_types_the_letter(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu);
        Assert.Equal("ů", Typed(keyboard.Type('ů', "ů", LAlt).Read()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Right_Option_types_and_is_a_shortcut_only_without_text(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu);
        List<TEvent> typed = keyboard.Type('f', "ƒ", RAlt).Type('2', "@", RAlt).Read();
        Assert.Equal("ƒ@", Typed(typed));
        Assert.DoesNotContain(typed, e => e.keyDown.keyCode is Keys.kbAltF or Keys.kbAlt2);
        Assert.Equal([Keys.kbAltF], Presses(keyboard.Tap('f', RAlt).Read()).Select(e => e.keyDown.keyCode));
        // Option+E, E: neither press reaches the driver, only the composition and its text.
        Assert.Equal("é", Typed(keyboard.Editing("´").Editing("").Commit("é").Read()));
    }

    // SDL_MAC_OPTION_AS_ALT=none, chosen by the user or the application: Left Option does what Right Option does.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_the_hint_none_left_Option_types(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu, 0);
        List<TEvent> typed = keyboard.Type('2', "@", LAlt).Read();
        Assert.Equal("@", Typed(typed));
        Assert.Single(Presses(typed));
        Assert.Equal([Keys.kbAltF], Presses(keyboard.Tap('f', LAlt).Read()).Select(e => e.keyDown.keyCode));
        Assert.Equal([Keys.kbAltF], Presses(keyboard.Key('f', true, LAlt | LCtrl).Read()).Select(e => e.keyDown.keyCode));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_the_hint_both_right_Option_is_a_shortcut_too(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu, LAlt | RAlt);
        List<TEvent> events = keyboard.Type('f', "f", RAlt).Read();
        Assert.Equal([Keys.kbAltF], Presses(events).Select(e => e.keyDown.keyCode));
        Assert.Equal("", Typed(events));
    }

    // Only the text of that very press is taken out.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_after_the_shortcut_is_typed(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu);
        Assert.Equal("語a", Typed(keyboard.Type('f', "f", LAlt).Commit("語").Type('a', "a").Read()));
        Assert.Equal("語", Typed(keyboard.Key('f', true, LAlt).Commit("f").FocusLost().Commit("語").Read()));
        // One press has one text; what comes while the key is still down is somebody else's.
        Assert.Equal("語", Typed(keyboard.Key('f', true, LAlt).Commit("f").Commit("語").Key('f', false, LAlt).Read()));
        // A key released late: the next key ends it.
        Assert.Equal("a", Typed(keyboard.Key('f', true, LAlt).Commit("f").Type('a', "a").Key('f', false).Read()));
        // Keys without text keep nothing back.
        Assert.Equal("é", Typed(keyboard.Key(SdlKeyTranslator.SDLK_LEFT, true, LAlt).Commit("é").Read()));
    }

    // Other systems: SDL commits no text for Alt there, and if it did the driver did not change.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Other_systems_are_unchanged(bool gpu)
    {
        using var keyboard = new Keyboard(gpu, windows: false);
        Assert.Equal("ƒ", Typed(keyboard.Type('f', "ƒ", LAlt).Read()));
    }

    // macOS commits no text for a Command chord; the key arrives as itself with Meta, and types nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Command_with_a_letter_is_that_key_with_Meta(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu);
        List<TEvent> events = keyboard.Key(SdlKeyTranslator.SDLK_LGUI, true, LGui).Tap('c', LGui)
            .Key(SdlKeyTranslator.SDLK_LGUI, false).Read();
        Assert.Equal([Events.evModifierChanged, Events.evKeyDown, Events.evKeyUp, Events.evModifierChanged], events.Select(e => e.What));
        Assert.Equal([Keys.kbMetaShift, Keys.kbMetaShift, Keys.kbMetaShift, 0u], events.Select(e => e.Modifiers));
        KeyDownEvent key = events[1].keyDown;
        Assert.Equal(((ushort)'c', 0, string.Empty), (key.keyCode, key.charScan.charCode, key.text));
        Assert.Equal((ushort)'c', events[2].keyDown.keyCode);
    }

    // Should SDL send the text of the chord after all, it is not typed; the next key is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Text_of_a_Command_chord_is_not_typed(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu);
        Assert.Equal("a", Typed(keyboard.Type('v', "v", LGui).Type('a', "a").Read()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Command_with_other_modifiers_keeps_them(bool gpu)
    {
        using Keyboard keyboard = Mac(gpu);
        List<TEvent> events = keyboard.Tap('z', LGui | SdlKeyTranslator.SDL_KMOD_LSHIFT).Tap('c', LGui | SdlKeyTranslator.SDL_KMOD_LCTRL)
            .Tap('7', LGui).Read().Where(e => e.What == Events.evKeyDown).ToList();
        Assert.Equal([(ushort)'Z', Keys.kbCtrlC, (ushort)'7'], events.Select(e => e.keyDown.keyCode));
        Assert.Equal([Keys.kbMetaShift | Keys.kbShift, Keys.kbMetaShift | Keys.kbCtrlShift, Keys.kbMetaShift], events.Select(e => e.Modifiers));
        Assert.Equal(string.Empty, Typed(events));
    }

    // Elsewhere the Windows or Super key does not change how a letter is reported.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Other_systems_keep_the_text_of_the_Super_key(bool gpu)
    {
        using var keyboard = new Keyboard(gpu, windows: false);
        TEvent key = Assert.Single(keyboard.Type('c', "c", LGui).Read(), e => e.What == Events.evKeyDown);
        Assert.Equal(("c", Keys.kbMetaShift), (key.keyDown.text, key.Modifiers));
    }

    // Alt+F opens a menu: the text of the same press must not choose an item in it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_text_of_a_menu_shortcut_does_not_reach_a_line(bool gpu)
    {
        using var scene = new StyledTestScene();
        using Keyboard keyboard = Mac(gpu);
        var line = new TInputLine(new TRect(12, 2, 40, 3), 40);
        var dialog = new TDialog(new TRect(2, 2, 60, 12), "Option");
        dialog.Insert(line);
        dialog.Insert(new TLabel(new TRect(1, 2, 11, 3), "~F~irst", line));
        foreach (TEvent ev in keyboard.Type('f', "f", LAlt).Type('a', "a").Tap(SdlKeyTranslator.SDLK_ESCAPE).Read())
            scene.Driver.EnqueueKey(ev);
        scene.App.DeskTop!.ExecView(dialog);
        Assert.Equal("a", line.Data);
        dialog.ShutDown();
    }
}
