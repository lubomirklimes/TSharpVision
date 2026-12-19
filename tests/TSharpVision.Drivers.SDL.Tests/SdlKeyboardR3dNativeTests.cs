using System.Runtime.InteropServices;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Tests.Gpu;
using TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>
/// TV20-R3d, on real hidden windows: events pushed into SDL's own queue are polled by the driver and typed into a dialog's
/// input line, with SDLDriver and with SDLGpuDriver in Classic and Styled mode. The events are synthetic; no keyboard
/// layout and no input method takes part.
/// </summary>
[Collection("SDL initialization")]
public sealed class SdlKeyboardR3dNativeTests
{
    [NativeGpuFact] public void SDLDriver_types_what_SDL_reports() => Types(gpu: false, null);
    [NativeGpuFact] public void SDLGpuDriver_classic_types_what_SDL_reports() => Types(gpu: true, null);
    [NativeGpuFact] public void SDLGpuDriver_styled_types_what_SDL_reports() => Types(gpu: true, StyledTheme.Light);

    private static void Types(bool gpu, StyledTheme? theme)
    {
        IDriver? previous = TDisplay.driver;
        var hidden = SDL3.SDL.WindowFlags.Hidden;
        SDLGpuDriver? g = gpu ? new SDLGpuDriver { ExtraWindowFlagsForTesting = hidden } : null;
        SDLDriver? s = gpu ? null : new SDLDriver { ExtraWindowFlagsForTesting = hidden };
        IDriver driver = (IDriver?)g ?? s!;
        var texts = new List<IntPtr>();
        StyledTestApp? app = null;
        driver.Initialize();
        try
        {
            g?.SetStyledTheme(theme);
            IntPtr window = g?.WindowForTesting ?? s!.WindowForTesting;
            Assert.True(SDL3.SDL.TextInputActive(window));
            TDisplay.driver = driver;
            TScreen.ScreenBuffer = driver.AllocateScreenBuffer();
            StyledTestScene.ResetQueue();
            app = new StyledTestApp();
            var line = new TInputLine(new TRect(2, 2, 40, 3), 80);
            var dialog = new TDialog(new TRect(5, 3, 60, 12), "Keyboard");
            dialog.Insert(line);
            app.DeskTop!.Insert(dialog);
            line.Select();
            app.Redraw();

            uint id = SDL3.SDL.GetWindowID(window);
            Key('2', "ě"); Key(0xB4, null); Key('e', "é"); Key('e', "€", SDL3.SDL.Keymod.RAlt);
            Text("日本"); Text("\U0001F600");
            for (int i = 0; i < 40 && line.Data.Length < 7; i++)
            {
                TEvent ev = default;
                app.GetEvent(ref ev);
                if (ev.What != Events.evNothing) app.HandleEvent(ref ev);
            }
            Assert.Equal("ěé€日本\U0001F600", line.Data);

            void Key(uint key, string? text, SDL3.SDL.Keymod mod = 0)
            {
                Push(true);
                if (text != null) Text(text);
                Push(false);
                void Push(bool down)
                {
                    SDL3.SDL.Event e = default;
                    e.Type = (uint)(down ? SDL3.SDL.EventType.KeyDown : SDL3.SDL.EventType.KeyUp);
                    e.Key.WindowID = id;
                    e.Key.Key = (SDL3.SDL.Keycode)key;
                    e.Key.Mod = mod;
                    e.Key.Down = down;
                    Assert.True(SDL3.SDL.PushEvent(ref e), SDL3.SDL.GetError());
                }
            }

            void Text(string text)
            {
                SDL3.SDL.Event e = default;
                e.Type = (uint)SDL3.SDL.EventType.TextInput;
                e.Text.WindowID = id;
                e.Text.Text = Marshal.StringToCoTaskMemUTF8(text); // SDL does not copy it
                texts.Add(e.Text.Text);
                Assert.True(SDL3.SDL.PushEvent(ref e), SDL3.SDL.GetError());
            }
        }
        finally
        {
            app?.ShutDown();
            driver.Shutdown();
            TDisplay.driver = previous;
            StyledTestScene.ResetQueue();
            foreach (IntPtr p in texts) Marshal.FreeCoTaskMem(p);
        }
    }
}
