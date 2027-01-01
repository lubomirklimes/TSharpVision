using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Tests.Gpu;
using TSharpVision.Samples.SDLHostedUI;
using TSharpVision.Terminal;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV20-R3d: keyboard defects and their fixes, with synthetic events on both drivers.</summary>
[Collection("SDL initialization")]
public sealed class SdlKeyboardR3dDefectTests
{
    private const ushort LAlt = SdlKeyTranslator.SDL_KMOD_LALT, RAlt = SdlKeyTranslator.SDL_KMOD_RALT,
        LCtrl = SdlKeyTranslator.SDL_KMOD_LCTRL, RCtrl = SdlKeyTranslator.SDL_KMOD_RCTRL, LShift = SdlKeyTranslator.SDL_KMOD_LSHIFT;

    private static List<TEvent> Read(bool gpu, Action<SdlKeyboardR3dTests.Keyboard> script, bool windows = true,
        Func<SDL3.SDL.Scancode, SDL3.SDL.Keymod, uint>? keymap = null)
    {
        using var keyboard = new SdlKeyboardR3dTests.Keyboard(gpu, windows, keymap);
        script(keyboard);
        return keyboard.Read();
    }

    // K-2. Ctrl+Alt+E on a Czech layout: Windows commits the euro sign, as for AltGr. It was Alt+E and the euro sign.
    // Either Ctrl key counts.
    [Theory]
    [InlineData(false, LCtrl)]
    [InlineData(true, LCtrl)]
    [InlineData(false, RCtrl)]
    [InlineData(true, RCtrl)]
    public void Ctrl_and_Left_Alt_with_text_is_only_text(bool gpu, ushort ctrl)
    {
        ushort mod = (ushort)(ctrl | LAlt);
        List<TEvent> events = Read(gpu, k => k.Type('e', "€", mod).Type('2', "@", mod));
        Assert.Equal(["€", "@"], events.Where(e => e.What == Events.evKeyDown).Select(e => e.keyDown.text));
        Assert.DoesNotContain(events, e => e.keyDown.keyCode is Keys.kbAltE or Keys.kbAlt2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Right_Ctrl_and_AltGr_with_text_is_only_text(bool gpu)
    {
        List<TEvent> events = Read(gpu, k => k.Type('e', "€", RCtrl | RAlt));
        Assert.Equal("€", Assert.Single(events, e => e.What == Events.evKeyDown).keyDown.text);
    }

    // The question to the layout is SDL's own, unchanged. Independent of the installed layout.
    [Fact]
    public void The_layout_lookup_is_the_one_of_SDL()
    {
        if (OperatingSystem.IsMacOS()) return; // Cocoa has video on the main thread only: the next test, in the native runner
        CompareLayoutLookup();
    }

    [Gpu.NativeGpuFact]
    public void The_layout_lookup_is_the_one_of_SDL_with_native_windows() => Assert.True(CompareLayoutLookup(), SDL3.SDL.GetError());

    private static bool CompareLayoutLookup()
    {
        if (!SDL3.SDL.Init(SDL3.SDL.InitFlags.Video)) return false; // no display: nothing to ask
        try
        {
            int named = 0;
            foreach (var key in new[] { SDL3.SDL.Scancode.A, SDL3.SDL.Scancode.Alpha2, SDL3.SDL.Scancode.F1 })
                foreach (var mod in new[] { SDL3.SDL.Keymod.None, SDL3.SDL.Keymod.Mode })
                {
                    uint expected = (uint)SDL3.SDL.GetKeyFromScancode(key, mod, false);
                    Assert.Equal(expected, SdlTextInput.KeyOfLayout(key, mod));
                    if (expected != 0) named++;
                }
            Assert.True(named >= 3, "SDL names the plain keys");
            return true;
        }
        finally { SDL3.SDL.Quit(); } // not SDL_QuitSubSystem: see PresentationNativeTests.Rig
    }

    // SDL commits no text for Ctrl+Alt on Linux, whatever the layout has there: the shortcut may not wait for it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Without_the_rules_of_Windows_Ctrl_and_Left_Alt_is_the_shortcut_at_once(bool gpu)
    {
        List<TEvent> events = Read(gpu, k => k.Key('e', true, LCtrl | LAlt), windows: false, QwertzNine);
        Assert.Equal((Events.evKeyDown, Keys.kbAltE), (Assert.Single(events).What, events[0].keyDown.keyCode));
        events = Read(gpu, k => k.Key('9', true, LCtrl | LAlt), windows: false, QwertzNine);
        Assert.Equal((Events.evKeyDown, Keys.kbAlt9), (Assert.Single(events).What, events[0].keyDown.keyCode));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_held_Ctrl_and_Alt_shortcut_starts_with_the_repeat_and_is_released_once(bool gpu)
    {
        List<TEvent> events = Read(gpu, k => k.Key('x', true, LCtrl | LAlt).Key('x', true, LCtrl | LAlt, repeat: true)
            .Key('x', true, LCtrl | LAlt, repeat: true).Key('x', false, LCtrl | LAlt));
        Assert.Equal([Events.evKeyDown, Events.evKeyDown, Events.evKeyUp], events.Select(e => e.What));
        Assert.All(events, e => Assert.Equal(Keys.kbAltX, e.keyDown.keyCode));
    }

    // It is not known yet whether the chord is text, and the key goes up in another program: nothing happens here.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_waiting_chord_is_dropped_when_the_focus_is_lost(bool gpu) =>
        Assert.DoesNotContain(Read(gpu, k => k.Key('x', true, LCtrl | LAlt).FocusLost()), e => e.keyDown.keyCode == Keys.kbAltX);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Left_Ctrl_and_Left_Alt_without_text_is_still_the_Alt_shortcut(bool gpu)
    {
        List<TEvent> events = Read(gpu, k => k.Tap('x', LCtrl | LAlt));
        Assert.Equal([Events.evKeyDown, Events.evKeyUp], events.Select(e => e.What));
        Assert.All(events, e => Assert.Equal(Keys.kbAltX, e.keyDown.keyCode));
    }

    // K-3 stays open: Ctrl+2 types 2 in a text control. The event has to stay, because a terminal makes control
    // characters of it (Ctrl+] is 0x1D, Ctrl+2 is NUL).
    [Theory]
    [InlineData(false, (uint)']', "]", "\x1d")]
    [InlineData(true, (uint)']', "]", "\x1d")]
    [InlineData(false, (uint)'\\', "\\", "\x1c")]
    [InlineData(true, (uint)'2', "2", "\0")]
    public void Ctrl_with_punctuation_still_reaches_a_terminal(bool gpu, uint key, string text, string control)
    {
        TEvent press = Read(gpu, k => k.Tap(key, LCtrl))[0];
        Assert.Equal((Events.evKeyDown, text), (press.What, press.keyDown.text));
        Assert.Equal(Keys.kbCtrlShift, press.keyDown.controlKeyState & (Keys.kbCtrlShift | Keys.kbAltShift));
        Assert.Equal(control, TerminalInputEncoder.EncodeKey(press.keyDown, applicationCursorKeys: false));
    }

    // K-4. Czech QWERTZ: AltGr+9 is a dead acute. It was Alt+9, which selects window 9, and the letter went there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_dead_key_with_AltGr_is_no_Alt_shortcut(bool gpu)
    {
        IDriver driver;
        if (gpu)
        {
            var d = new SDLGpuDriver();
            Assert.False(d.ProcessOrdinaryKeyDown('9', RAlt, altGrSymbol: true));
            Assert.False(d.ProcessOrdinaryKeyDown('9', RAlt, altGrSymbol: true)); // repeat
            Assert.False(d.ProcessOrdinaryKeyUp('9', RAlt));
            driver = d;
        }
        else
        {
            var d = new SDLDriver();
            Assert.False(d.ProcessOrdinaryKeyDown('9', RAlt, altGrSymbol: true));
            Assert.False(d.ProcessOrdinaryKeyDown('9', RAlt, altGrSymbol: true));
            Assert.False(d.ProcessOrdinaryKeyUp('9', RAlt));
            driver = d;
        }
        Assert.False(driver.ReadKeyEvent(out _));
    }

    private static uint QwertzNine(SDL3.SDL.Scancode key, SDL3.SDL.Keymod modifiers) => key switch
    {
        SDL3.SDL.Scancode.Alpha9 => modifiers == SDL3.SDL.Keymod.Mode ? 0xB4u : 'í',
        SDL3.SDL.Scancode.E => modifiers == SDL3.SDL.Keymod.Mode ? '€' : 'e',
        _ => modifiers == SDL3.SDL.Keymod.Mode ? 0u : 'x',
    };

    // The same through the driver's own look at the layout. AltGr+X has no character there and stays Alt+X.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_driver_asks_the_layout_for_the_AltGr_character(bool gpu)
    {
        Assert.Empty(Read(gpu, k => k.Tap('9', RAlt), keymap: QwertzNine));
        Assert.Equal([Keys.kbAltX, Keys.kbAltX], Read(gpu, k => k.Tap('x', RAlt), keymap: QwertzNine).Select(e => e.keyDown.keyCode));
        Assert.Equal([Keys.kbAlt9, Keys.kbAlt9], Read(gpu, k => k.Tap('9', RAlt)).Select(e => e.keyDown.keyCode));
    }

    [Theory]
    [InlineData(0xB4u, (uint)'í', true)]        // Czech QWERTZ 9: dead acute
    [InlineData((uint)'^', (uint)'š', true)]    // Czech QWERTZ 3: dead circumflex
    [InlineData((uint)'9', (uint)'í', false)]   // a digit does not count
    [InlineData((uint)'y', (uint)'z', false)]   // QWERTZ letter without an AltGr character
    [InlineData((uint)'x', (uint)'x', false)]
    [InlineData(0u, (uint)'x', false)]
    public void Only_a_symbol_of_the_layout_counts(uint altGr, uint plain, bool expected) =>
        Assert.Equal(expected, SdlTextInput.IsSymbol(altGr, plain));

    // K-1. The place of the composition and candidate window.
    [Theory]
    [InlineData(10, 4, 8, 16, 1f, 80, 64, 8, 16)]
    [InlineData(10, 4, 16, 32, 2f, 80, 64, 8, 16)]
    [InlineData(3, 1, 10, 20, 1.5f, 20, 13, 7, 14)]
    public void The_caret_cell_in_window_coordinates(int column, int row, int w, int h, float scale, int x, int y, int cw, int ch) =>
        Assert.Equal((x, y, cw, ch), SdlTextInputArea.OfCaret(column, row, w, h, scale, scale));

    [NativeGpuFact] public void SDLDriver_reports_the_caret_to_the_input_method() => Reports(false, null);
    [NativeGpuFact] public void SDLGpuDriver_classic_reports_the_caret_to_the_input_method() => Reports(true, null);
    [NativeGpuFact] public void SDLGpuDriver_styled_reports_the_caret_to_the_input_method() => Reports(true, StyledTheme.Light);

    private static void Reports(bool gpu, StyledTheme? theme)
    {
        var hidden = SDL3.SDL.WindowFlags.Hidden;
        SDLGpuDriver? g = gpu ? new SDLGpuDriver { ExtraWindowFlagsForTesting = hidden } : null;
        SDLDriver? s = gpu ? null : new SDLDriver { ExtraWindowFlagsForTesting = hidden };
        IDriver driver = (IDriver?)g ?? s!;
        driver.Initialize();
        try
        {
            g?.SetStyledTheme(theme);
            IntPtr window = g?.WindowForTesting ?? s!.WindowForTesting;
            SdlCellMetrics cell = g?.CellMetrics ?? s!.CellMetrics;
            SdlDisplayScale scale = g?.DisplayScale ?? s!.DisplayScale;
            driver.SetCursorType(100);
            foreach ((int column, int row) in new[] { (12, 5), (40, 20) })
            {
                driver.SetCaretPosition(column, row);
                driver.PumpMessages();
                Assert.True(SDL3.SDL.GetTextInputArea(window, out SDL3.SDL.Rect area, out int cursor), SDL3.SDL.GetError());
                Assert.Equal((SdlTextInputArea.OfCaret(column, row, cell.PixelWidth, cell.PixelHeight, scale.ScaleX, scale.ScaleY), 0),
                    ((area.X, area.Y, area.W, area.H), cursor));
            }
            driver.SetCursorType(0);
            driver.SetCaretPosition(0, 0);
            driver.PumpMessages();
            Assert.True(SDL3.SDL.GetTextInputArea(window, out SDL3.SDL.Rect kept, out _));
            Assert.NotEqual(0, kept.Y); // a hidden caret is no place
        }
        finally { driver.Shutdown(); }
    }

    // The same in a host's window: the caret cell inside the area where the host shows the interface.
    [NativeGpuFact]
    public void The_hosted_interface_reports_the_caret_in_the_hosts_window()
    {
        Host? host = null;
        int step = 0, turns = 0;
        (int, int) expected = default, actual = default;
        host = new Host("TV20-R3d", 900, 600, Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND"))
        {
            Turn = () =>
            {
                if (host is null) return;
                turns++;
                if (step == 0)
                {
                    SDL3.SDL.Rect own = new() { X = 11, Y = 13, W = 17, H = 19 };
                    SDL3.SDL.SetTextInputArea(host.Window, in own, 5);
                    SDL3.SDL.Event e = default;
                    e.Type = (uint)SDL3.SDL.EventType.KeyDown;
                    e.Key.WindowID = SDL3.SDL.GetWindowID(host.Window);
                    e.Key.Key = SDL3.SDL.Keycode.F10;
                    e.Key.Scancode = SDL3.SDL.Scancode.F10;
                    e.Key.Down = true;
                    SDL3.SDL.PushEvent(ref e);
                    step = 1;
                }
                else if (step == 1 && host.Ui is { Running: true, Texture: not 0 })
                {
                    host.Ui.Driver.SetCursorType(100);
                    host.Ui.Driver.SetCaretPosition(7, 3);
                    (step, turns) = (2, 0);
                }
                else if (step == 2)
                {
                    SDLGpuDriver driver = host.Ui!.Driver;
                    TSharpVision.Drivers.SDL.Gpu.Hosting.SdlHostedArea area = ((TSharpVision.Drivers.SDL.Gpu.Hosting.ISdlGpuHost)host).Area;
                    SdlDisplayScale window = SdlDisplayScale.Query(host.Window);
                    expected = ((int)((area.X + 7 * driver.CellMetrics.PixelWidth * area.Width / (float)area.SurfaceWidth) / window.ScaleX),
                        (int)((area.Y + 3 * driver.CellMetrics.PixelHeight * area.Height / (float)area.SurfaceHeight) / window.ScaleY));
                    SDL3.SDL.GetTextInputArea(host.Window, out SDL3.SDL.Rect rect, out _);
                    actual = (rect.X, rect.Y);
                    if (Math.Abs(expected.Item1 - actual.Item1) + Math.Abs(expected.Item2 - actual.Item2) > 1 && turns < 50)
                    {
                        // The first frame of the interface can put its own caret back in between (seen on X11): ask again.
                        driver.SetCaretPosition(7, 3);
                        return;
                    }
                    step = 3;
                    host.CloseInterface();
                }
            },
        };
        using (host)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (step < 3 && clock.Elapsed.TotalSeconds < 20) host.Step();
            while (host.Ui is { Running: true } && clock.Elapsed.TotalSeconds < 20) host.Step();
            Assert.True(SDL3.SDL.GetTextInputArea(host.Window, out SDL3.SDL.Rect after, out int cursor));
            Assert.Equal((11, 13, 17, 19, 5), (after.X, after.Y, after.W, after.H, cursor)); // the host's own place again
        }
        Assert.Equal(3, step);
        Assert.NotEqual((0, 0), expected);
        Assert.InRange(Math.Abs(expected.Item1 - actual.Item1) + Math.Abs(expected.Item2 - actual.Item2), 0, 1); // rounding
    }
}
