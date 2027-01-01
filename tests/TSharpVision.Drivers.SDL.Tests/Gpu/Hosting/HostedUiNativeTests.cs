using System.Collections;
using System.Diagnostics;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Hosting;
using TSharpVision.Samples.SDLHostedUI;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Hosting;

/// <summary>
/// TV20-R3b.3: the interface inside a host that owns window, device, loop and presentation. The host is the sample's own,
/// on a real device; its input are SDL events pushed into SDL's queue, which the host polls like any other.
/// </summary>
[Collection("SDL initialization")]
public sealed unsafe class HostedUiNativeTests(ITestOutputHelper output)
{
    /// <summary>
    /// The host with a script that goes one step further in every turn of the host's loop, whoever runs it: the host
    /// itself or any modal loop of the interface.
    /// </summary>
    private sealed class Rig : IDisposable
    {
        public readonly Host Host;
        public readonly List<SDL3.SDL.Event> Kept = [];
        private readonly Stack<IEnumerator> _script = new();
        private bool _inside;
        private Exception? _failure;

        public Rig(int width = 900, int height = 600)
        {
            Assert.Null(TDisplay.driver);
            Host = new Host("TV20-R3b.3", width, height, Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND"))
            {
                Kept = e => Kept.Add(e),
                Turn = Turn,
            };
        }

        public DemoUi App => Host.Application ?? throw new InvalidOperationException("no session");
        public SDLGpuRenderer Renderer => Host.Ui!.Driver.RendererForTesting!;

        private void Turn()
        {
            if (_inside || _script.Count == 0) return;
            _inside = true;
            try
            {
                IEnumerator top = _script.Peek();
                if (!top.MoveNext())
                {
                    _script.Pop();
                    if (_script.Count == 0) Host.CloseInterface(); // back to Run below
                }
                else if (top.Current is IEnumerator inner) _script.Push(inner);
            }
            catch (Exception ex) // an assertion: not to be taken for a fault of the interface
            {
                _failure = ex;
                _script.Clear();
                Host.Quit();
            }
            finally { _inside = false; }
        }

        public void Run(IEnumerator script)
        {
            _script.Push(script);
            var clock = Stopwatch.StartNew();
            while (_script.Count > 0 && !Host.Quitting && clock.Elapsed.TotalSeconds < 60) Host.Step();
            if (_failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(_failure);
            Assert.Empty(_script);
        }

        public static IEnumerator Until(Func<bool> condition, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!condition())
            {
                Assert.True(clock.Elapsed.TotalSeconds < 10, "not reached: " + what);
                yield return null;
            }
        }

        public static IEnumerator Turns(int count)
        {
            while (count-- > 0) yield return null;
        }

        public IEnumerator Open()
        {
            Key(SDL3.SDL.Keycode.F10, SDL3.SDL.Scancode.F10);
            yield return Until(() => Host.Ui is { Running: true, Texture: not 0 }, "the interface is open");
            long revision = Host.Ui!.Revision, frames = Host.Presented;
            App.DeskTop!.DrawView();
            yield return Until(() => Host.Ui!.Revision >= revision && Host.Presented > frames, "the interface is shown");
        }

        public IEnumerator Close()
        {
            Key(SDL3.SDL.Keycode.F10, SDL3.SDL.Scancode.F10);
            yield return Until(() => Host.Ui is not { Running: true }, "the interface is closed");
        }

        // ── input, as SDL reports it ────────────────────────────────────────

        public void Push(SDL3.SDL.Event e) => Assert.True(SDL3.SDL.PushEvent(ref e), SDL3.SDL.GetError());

        public void Key(SDL3.SDL.Keycode key, SDL3.SDL.Scancode code, SDL3.SDL.Keymod mod = 0)
        {
            Key(key, code, true, mod);
            Key(key, code, false, mod);
        }

        public void Key(SDL3.SDL.Keycode key, SDL3.SDL.Scancode code, bool down, SDL3.SDL.Keymod mod = 0)
        {
            SDL3.SDL.Event e = default;
            e.Type = (uint)(down ? SDL3.SDL.EventType.KeyDown : SDL3.SDL.EventType.KeyUp);
            e.Key.WindowID = SDL3.SDL.GetWindowID(Host.Window);
            (e.Key.Key, e.Key.Scancode, e.Key.Mod, e.Key.Down) = (key, code, mod, down);
            Push(e);
        }

        /// <summary>A key with the character it types, which SDL reports as a second event.</summary>
        public void Type(char ch)
        {
            var key = (SDL3.SDL.Keycode)char.ToLowerInvariant(ch);
            var code = (SDL3.SDL.Scancode)((int)SDL3.SDL.Scancode.A + (char.ToLowerInvariant(ch) - 'a'));
            Key(key, code, true);
            Text(ch);
            Key(key, code, false);
        }

        public void Text(char ch)
        {
            SDL3.SDL.Event e = default;
            e.Type = (uint)SDL3.SDL.EventType.TextInput;
            e.Text.WindowID = SDL3.SDL.GetWindowID(Host.Window);
            e.Text.Text = _text[ch - 'a'];
            Push(e);
        }

        private readonly IntPtr[] _text = [.. Enumerable.Range('a', 26).Select(c => System.Runtime.InteropServices.Marshal.StringToCoTaskMemUTF8(((char)c).ToString()))];

        public void Button(float x, float y, bool down)
        {
            SDL3.SDL.Event e = default;
            e.Type = (uint)(down ? SDL3.SDL.EventType.MouseButtonDown : SDL3.SDL.EventType.MouseButtonUp);
            e.Button.WindowID = SDL3.SDL.GetWindowID(Host.Window);
            (e.Button.X, e.Button.Y, e.Button.Button, e.Button.Clicks, e.Button.Down) = (x, y, 1, 1, down);
            Push(e);
        }

        public void Motion(float x, float y)
        {
            SDL3.SDL.Event e = default;
            e.Type = (uint)SDL3.SDL.EventType.MouseMotion;
            e.Motion.WindowID = SDL3.SDL.GetWindowID(Host.Window);
            (e.Motion.X, e.Motion.Y) = (x, y);
            Push(e);
        }

        /// <summary>The middle of a view's cell in window coordinates, by the host's own knowledge of the layout.</summary>
        public (float X, float Y) At(TView view, int column, int row)
        {
            TPoint cell = view.MakeGlobal(new TPoint(column, row));
            SdlHostedArea area = Host.Area;
            float density = SDL3.SDL.GetWindowPixelDensity(Host.Window);
            return ((area.X + (cell.x + 0.5f) * Renderer.CellWidth * area.Width / area.SurfaceWidth) / density,
                (area.Y + (cell.y + 0.5f) * Renderer.CellHeight * area.Height / area.SurfaceHeight) / density);
        }

        public void Dispose()
        {
            Host.Turn = null;
            Host.Dispose();
            foreach (IntPtr text in _text) System.Runtime.InteropServices.Marshal.FreeCoTaskMem(text);
            Assert.Null(TDisplay.driver);
        }
    }

    private static IEnumerator Shown(Rig rig, TView? before)
    {
        yield return Rig.Until(() => rig.App.DeskTop!.current is TDialog && rig.App.DeskTop.current != before, "a dialog is open");
    }

    private static TButton Button(TGroup group, ushort command)
    {
        TView first = group.First()!;
        for (TView? v = first; v != null; v = v.Next == first ? null : v.Next)
            if (v is TButton button && button.Command == command) return button;
        throw new InvalidOperationException("no such button");
    }

    private static IEnumerator Click(Rig rig, TView view, int column = 3, int row = 0)
    {
        (float x, float y) = rig.At(view, column, row);
        rig.Button(x, y, true);
        yield return Rig.Turns(2);
        rig.Button(x, y, false);
        yield return Rig.Turns(2);
    }

    // ── 1, 2, 9, 10: with and without the interface ─────────────────────────

    [NativeGpuFact]
    public void The_host_runs_alone_and_the_simulation_stands_still_only_while_the_interface_is_open()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return Rig.Until(() => host.Presented > 10 && host.Simulation.Ticks > 50, "the host runs alone");
            Assert.Null(host.Ui);
            Assert.Null(TDisplay.driver);
            for (int i = 0; i < 3; i++)
            {
                yield return rig.Open();
                (long ticks, uint state, long dropped) = (host.Simulation.Ticks, host.Simulation.State, host.Simulation.Dropped);
                long pumps = host.Pumps;
                var clock = Stopwatch.StartNew();
                yield return Rig.Until(() => clock.ElapsedMilliseconds > 250, "a while");
                Assert.True(host.Pumps > pumps + 5);
                Assert.Equal((ticks, state), (host.Simulation.Ticks, host.Simulation.State));
                yield return rig.Close();
                yield return Rig.Until(() => host.Simulation.Ticks > ticks, "the simulation goes on");
                // The pause of 250 ms and more is not made up for, and not counted as a stall either.
                Assert.InRange(host.Simulation.Ticks - ticks + host.Simulation.Dropped - dropped, 1, 200);
            }
            Assert.Equal(1, host.Sessions);
        }
    }

    [NativeGpuFact]
    public void A_hundred_times_open_and_closed_is_one_session_with_one_picture()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            (IntPtr texture, IntPtr device, DemoUi app) = (host.Ui!.Texture, rig.Renderer.DeviceForTesting, rig.App);
            Assert.Equal(host.Device, device);
            yield return rig.Close();
            for (int i = 1; i < 100; i++)
            {
                long ticks = host.Simulation.Ticks;
                yield return rig.Open();
                yield return rig.Close();
                yield return Rig.Until(() => host.Simulation.Ticks > ticks, "the simulation goes on");
            }
            Assert.Equal((texture, 1), (host.Ui!.Texture, host.Sessions));
            Assert.Same(app, rig.App);
            Assert.Null(host.LastFault);
        }
    }

    [NativeGpuFact]
    public void A_session_ends_and_another_begins_while_the_host_goes_on()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        IEnumerator Script()
        {
            for (int i = 0; i < 5; i++)
            {
                yield return rig.Open();
                rig.Key(SDL3.SDL.Keycode.F11, SDL3.SDL.Scancode.F11);
                yield return Rig.Until(() => host.Ui == null, "the session has ended");
                Assert.Null(TDisplay.driver);
                long frames = host.Presented;
                yield return Rig.Until(() => host.Presented > frames + 3, "the host presents");
                using var again = new HostRenderer(host.Device, SDL3.SDL.GPUTextureFormat.R8G8B8A8Unorm); // shadercross is still there
            }
            Assert.Equal(5, host.Sessions);

            // Left by its own command, as an application of its own would be.
            yield return rig.Open();
            rig.Key(SDL3.SDL.Keycode.X, SDL3.SDL.Scancode.X, SDL3.SDL.Keymod.LAlt);
            yield return Rig.Until(() => host.Ui == null, "Alt-X has ended the session");
            Assert.False(host.Quitting);
        }
    }

    // ── TV20-R4b.2: automation by name and settled state ────────────────────

#pragma warning disable TSVAUTO001
    [NativeGpuFact]
    public void A_nested_dialog_is_driven_by_automation_and_waits_end_when_the_interface_is_hidden()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        IEnumerator Script()
        {
            for (int round = 0; round < 3; round++)
            {
                yield return rig.Open();
                var ui = new Automation.TAutomation(rig.App);
                yield return Step(ui, StatusItem("F3 Nested"));
                yield return Step(ui, Within("Outer dialog", Automation.AutomationRole.Button, "Inner..."));
                Automation.AutomationSnapshot open = ui.Capture();
                Assert.Equal("Inner dialog", open.Find(open.ModalView!.Value)!.Name);
                yield return Step(ui, new() { Role = Automation.AutomationRole.InputLine, Within = Dialog("Inner dialog") }, "hosted" + round);
                yield return Step(ui, Within("Inner dialog", Automation.AutomationRole.Button, "OK"));
                yield return Step(ui, Within("Outer dialog", Automation.AutomationRole.Button, "OK"));
                Assert.Equal((Views.cmOK, "hosted" + round), (rig.App.LastResult, rig.App.LastText));
                Assert.Null(ui.Capture().ModalView);

                // A wait that cannot end, because the user holds a button, ends with the loop.
                (float x, float y) = rig.At(Button((TGroup)rig.App.DeskTop!.current!, DemoUi.cmDialog), 3, 0);
                rig.Button(x, y, true);
                yield return Rig.Turns(4);
                Task held = ui.WaitForSettledAsync();
                yield return Rig.Turns(10);
                Assert.False(held.IsCompleted);
                yield return rig.Close();
                Assert.True(held.IsCanceled);
                Assert.True(ui.WaitForSettledAsync().IsCanceled);  // hidden: there is no loop
                rig.Button(x, y, false);
                yield return Rig.Turns(3);
                Assert.Null(host.LastFault);
            }
            Assert.Equal(1, host.Sessions);
        }

        static Automation.AutomationSelector StatusItem(string name) => new() { Role = Automation.AutomationRole.StatusItem, Name = name };
        static Automation.AutomationSelector Dialog(string name) => new() { Role = Automation.AutomationRole.Dialog, Name = name };
        static Automation.AutomationSelector Within(string dialog, Automation.AutomationRole role, string name) =>
            new() { Role = role, Name = name, Within = Dialog(dialog) };

        // Resolve, act on exactly that, wait until it has been handled. The script runs in the host's turns, so it looks at the tasks.
        static IEnumerator Step(Automation.TAutomation ui, Automation.AutomationSelector selector, string? text = null)
        {
            Automation.AutomationMatch match = ui.Capture().Resolve(selector);
            Assert.Equal(Automation.AutomationMatchStatus.Found, match.Status);
            Task<Automation.AutomationResult> action = ui.PerformVerifiedAsync(match.Node!,
                text == null ? Automation.AutomationActions.Invoke : Automation.AutomationActions.SetText, text);
            yield return Rig.Until(() => action.IsCompleted, "the action");
            Assert.Equal(Automation.AutomationResult.Success, action.Result);
            Task settled = ui.WaitForSettledAsync();
            yield return Rig.Until(() => settled.IsCompleted, "the interface has settled");
            Assert.True(settled.IsCompletedSuccessfully);
        }
    }
#pragma warning restore TSVAUTO001

    // ── 3, 16: composition ──────────────────────────────────────────────────

    [NativeGpuTheory]
    [InlineData(nameof(OverlayLayout.Inset))]
    [InlineData(nameof(OverlayLayout.Full))]
    [InlineData(nameof(OverlayLayout.Scaled))]
    public void The_hosts_picture_is_around_and_under_the_interface(string name)
    {
        var layout = Enum.Parse<OverlayLayout>(name);
        using var rig = new Rig();
        Host host = rig.Host;
        host.SetLayout(layout);
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            const float opacity = 0.75f;
            SdlHostedArea area = host.Area;
            Assert.Equal(((ushort)(area.SurfaceWidth / rig.Renderer.CellWidth), (ushort)(area.SurfaceHeight / rig.Renderer.CellHeight)), (TScreen.ScreenWidth, TScreen.ScreenHeight));
            SDL3.SDL.GetWindowSizeInPixels(host.Window, out int w, out int h);
            byte[] ui = Texture(host.Device, host.Ui!.Texture, area.SurfaceWidth, area.SurfaceHeight);
            using var graphics = new HostRenderer(host.Device, SDL3.SDL.GPUTextureFormat.R8G8B8A8Unorm);
            bool exact = layout != OverlayLayout.Scaled;
            byte[] alone = Picture(IntPtr.Zero), both = Picture(host.Ui.Texture);
            int wrongOutside = 0, wrongInside = 0, largest = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < 3; c++)
                    {
                        int at = (y * w + x) * 4 + c;
                        if (!area.Contains(x, y)) { if (both[at] != alone[at]) wrongOutside++; continue; }
                        if (!exact) continue;
                        double expected = ui[((y - area.Y) * area.SurfaceWidth + x - area.X) * 4 + c] * opacity + alone[at] * (1 - opacity);
                        int off = (int)Math.Abs(expected - both[at]);
                        largest = Math.Max(largest, off);
                        if (off > 1) wrongInside++;
                    }
            output.WriteLine($"{host.Backend} {layout} {w}x{h}: outside {wrongOutside}, inside {wrongInside}, largest difference {largest}");
            Assert.Equal((0, 0), (wrongOutside, wrongInside));
            Assert.True(ui.Where((_, i) => i % 4 != 3).Distinct().Count() > 3, "the interface shows something");
            Assert.DoesNotContain(Enumerable.Range(0, ui.Length / 4), i => ui[i * 4 + 3] != 255);

            // The picture is exactly what the renderer's qualified capture path draws for the same cells.
            Task<GpuFrameCapture> pending = rig.Renderer.RequestCaptureForTesting((uint)area.SurfaceWidth, (uint)area.SurfaceHeight, TimeSpan.FromSeconds(10));
            long revision = host.Ui.Revision;
            rig.App.Redraw();
            yield return Rig.Until(() => pending.IsCompleted && host.Ui.Revision > revision, "a capture");
            Assert.True(pending.Result.Rgba.AsSpan().SequenceEqual(Texture(host.Device, host.Ui.Texture, area.SurfaceWidth, area.SurfaceHeight)));

            byte[] Picture(IntPtr overlay)
            {
                IntPtr target = Target(host.Device, w, h);
                IntPtr commands = SDL3.SDL.AcquireGPUCommandBuffer(host.Device);
                graphics.Draw(commands, target, (uint)w, (uint)h, 1.5f, 0.1f, overlay,
                    new SDL3.SDL.GPUViewport { X = area.X, Y = area.Y, W = area.Width, H = area.Height, MaxDepth = 1 }, exact, opacity);
                Assert.True(SDL3.SDL.SubmitGPUCommandBuffer(commands));
                byte[] pixels = Texture(host.Device, target, w, h);
                SDL3.SDL.ReleaseGPUTexture(host.Device, target);
                return pixels;
            }
        }
    }

    private static IntPtr Target(IntPtr device, int width, int height)
    {
        IntPtr texture = SDL3.SDL.CreateGPUTexture(device, new SDL3.SDL.GPUTextureCreateInfo
        {
            Type = SDL3.SDL.GPUTextureType.TextureType2D, Format = SDL3.SDL.GPUTextureFormat.R8G8B8A8Unorm, Usage = SDL3.SDL.GPUTextureUsageFlags.ColorTarget,
            Width = (uint)width, Height = (uint)height, LayerCountOrDepth = 1, NumLevels = 1,
        });
        Assert.NotEqual(IntPtr.Zero, texture);
        return texture;
    }

    /// <summary>The test's reading of a texture; the sample and the driver read nothing back.</summary>
    private static byte[] Texture(IntPtr device, IntPtr texture, int width, int height)
    {
        uint size = (uint)(width * height * 4);
        IntPtr buffer = SDL3.SDL.CreateGPUTransferBuffer(device, new SDL3.SDL.GPUTransferBufferCreateInfo { Usage = SDL3.SDL.GPUTransferBufferUsage.Download, Size = size });
        IntPtr commands = SDL3.SDL.AcquireGPUCommandBuffer(device), copy = SDL3.SDL.BeginGPUCopyPass(commands);
        SDL3.SDL.DownloadFromGPUTexture(copy, new SDL3.SDL.GPUTextureRegion { Texture = texture, W = (uint)width, H = (uint)height, D = 1 },
            new SDL3.SDL.GPUTextureTransferInfo { TransferBuffer = buffer, PixelsPerRow = (uint)width, RowsPerLayer = (uint)height });
        SDL3.SDL.EndGPUCopyPass(copy);
        IntPtr fence = SDL3.SDL.SubmitGPUCommandBufferAndAcquireFence(commands);
        Assert.True(SDL3.SDL.WaitForGPUFences(device, true, [fence], 1), SDL3.SDL.GetError());
        SDL3.SDL.ReleaseGPUFence(device, fence);
        byte[] pixels = new Span<byte>((void*)SDL3.SDL.MapGPUTransferBuffer(device, buffer, false), (int)size).ToArray();
        SDL3.SDL.UnmapGPUTransferBuffer(device, buffer);
        SDL3.SDL.ReleaseGPUTransferBuffer(device, buffer);
        return pixels;
    }

    // ── 4, 6, 7, 16: input and modal dialogs ────────────────────────────────

    [NativeGpuTheory]
    [InlineData(nameof(OverlayLayout.Inset))]
    [InlineData(nameof(OverlayLayout.Scaled))]
    public void A_dialog_opened_and_answered_with_the_mouse_returns_its_result_and_its_text(string name)
    {
        var layout = Enum.Parse<OverlayLayout>(name);
        using var rig = new Rig();
        rig.Host.SetLayout(layout);
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            yield return Click(rig, rig.App.Input);
            Assert.True(rig.App.Input.GetState(Views.sfFocused));
            TView window = rig.App.DeskTop!.current!;
            yield return Click(rig, Button((TGroup)window, DemoUi.cmDialog));
            yield return Shown(rig, window);
            var dialog = (DemoUi.QuestionDialog)rig.App.DeskTop.current!;
            foreach (char ch in "hello") rig.Type(ch);
            yield return Rig.Until(() => dialog.Text.Data == "hello", "typed"); // the mouse is read before the keyboard
            Assert.Equal((0, ""), (rig.App.LastResult, rig.App.LastText)); // ExecView has not returned
            yield return Click(rig, Button(dialog, Views.cmOK));
            yield return Rig.Until(() => rig.App.LastResult != 0, "the dialog returned");
            Assert.Equal((Views.cmOK, "hello"), (rig.App.LastResult, rig.App.LastText));
            Assert.Same(window, rig.App.DeskTop.current);
            yield return rig.Close();
        }
    }

    [NativeGpuFact]
    public void Nested_dialogs_return_in_order_and_hiding_the_interface_cancels_them_all()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            TView window = rig.App.DeskTop!.current!;
            rig.Key(SDL3.SDL.Keycode.F3, SDL3.SDL.Scancode.F3);
            yield return Shown(rig, window);
            var outer = (TDialog)rig.App.DeskTop.current!;
            rig.Key(SDL3.SDL.Keycode.I, SDL3.SDL.Scancode.I, SDL3.SDL.Keymod.LAlt);
            yield return Shown(rig, outer);
            rig.Type('q');
            rig.Key(SDL3.SDL.Keycode.Return, SDL3.SDL.Scancode.Return);
            yield return Rig.Until(() => rig.App.DeskTop.current == outer, "the inner dialog returned");
            Assert.Equal(0, rig.App.LastResult);
            rig.Key(SDL3.SDL.Keycode.Return, SDL3.SDL.Scancode.Return);
            yield return Rig.Until(() => rig.App.LastResult != 0, "the outer dialog returned");
            Assert.Equal((Views.cmOK, "q"), (rig.App.LastResult, rig.App.LastText));

            for (int i = 0; i < 3; i++)
            {
                long ticks = host.Simulation.Ticks;
                rig.Key(SDL3.SDL.Keycode.F3, SDL3.SDL.Scancode.F3);
                yield return Shown(rig, window);
                outer = (TDialog)rig.App.DeskTop.current!;
                rig.Key(SDL3.SDL.Keycode.I, SDL3.SDL.Scancode.I, SDL3.SDL.Keymod.LAlt);
                yield return Shown(rig, outer);
                Assert.Equal(ticks, host.Simulation.Ticks);
                yield return rig.Close();
                Assert.Equal(Views.cmCancel, rig.App.LastResult);
                Assert.Same(window, rig.App.DeskTop.current);
                yield return Rig.Until(() => host.Simulation.Ticks > ticks, "the simulation goes on");
                yield return rig.Open();
                Assert.Same(window, rig.App.DeskTop.current);
            }
            rig.Type('z'); // the keyboard is where it was
            yield return Rig.Until(() => rig.App.Input.Data.Contains('z'), "typed into the window");
        }
    }

    [NativeGpuFact]
    public void Input_outside_the_interface_or_while_it_is_hidden_is_the_hosts()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        bool KeptType(SDL3.SDL.EventType type) => rig.Kept.Any(e => e.Type == (uint)type);
        IEnumerator Script()
        {
            rig.Type('a');
            rig.Button(400, 300, true);
            rig.Button(400, 300, false);
            yield return Rig.Until(() => KeptType(SDL3.SDL.EventType.MouseButtonUp), "input before the interface");
            Assert.True(KeptType(SDL3.SDL.EventType.KeyDown) && KeptType(SDL3.SDL.EventType.TextInput) && KeptType(SDL3.SDL.EventType.MouseButtonDown));

            yield return rig.Open();
            yield return Click(rig, rig.App.Input);
            Assert.Equal("", rig.App.Input.Data);
            rig.Kept.Clear();
            rig.Button(3, 3, true); // the corner of the window: not covered
            rig.Button(3, 3, false);
            yield return Rig.Until(() => KeptType(SDL3.SDL.EventType.MouseButtonUp), "a click beside the interface");
            Assert.True(KeptType(SDL3.SDL.EventType.MouseButtonDown));
            rig.Kept.Clear();
            rig.Type('b');
            (float x, float y) = rig.At(rig.App.Input, 5, 0);
            rig.Button(x, y, true);
            rig.Motion(3, 3); // a drag begun inside stays the interface's
            rig.Button(3, 3, false);
            yield return Rig.Until(() => rig.App.Input.Data == "b", "typed");
            yield return Rig.Turns(5);
            Assert.DoesNotContain(rig.Kept, e => (SDL3.SDL.EventType)e.Type is SDL3.SDL.EventType.KeyDown or SDL3.SDL.EventType.TextInput
                or SDL3.SDL.EventType.MouseButtonDown or SDL3.SDL.EventType.MouseButtonUp);
            yield return rig.Close();
            rig.Kept.Clear();
            rig.Type('c');
            yield return Rig.Until(() => KeptType(SDL3.SDL.EventType.TextInput), "input after the interface");
            yield return rig.Open();
            yield return Rig.Turns(5);
            Assert.Equal("b", rig.App.Input.Data);
        }
    }

    [NativeGpuFact]
    public void What_is_held_down_when_the_interface_is_hidden_is_released()
    {
        using var rig = new Rig();
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            TView window = rig.App.DeskTop!.current!;
            TButton button = Button((TGroup)window, DemoUi.cmDialog);
            for (int i = 0; i < 3; i++)
            {
                (float x, float y) = rig.At(button, 3, 0);
                rig.Key(SDL3.SDL.Keycode.LShift, SDL3.SDL.Scancode.LShift, true, SDL3.SDL.Keymod.LShift);
                rig.Button(x, y, true); // the button waits in a loop of its own for the release
                yield return Rig.Turns(4);
                yield return rig.Close();
                rig.Button(x, y, false);
                yield return Rig.Turns(3);
                Assert.Equal(0, rig.App.Dialogs); // not pressed
                yield return rig.Open();
                yield return Rig.Turns(5);
                Assert.Equal(0, rig.App.Dialogs);
            }
            yield return Click(rig, button); // the first press after it, without a motion before
            yield return Shown(rig, window);
            Assert.Equal(1, rig.App.Dialogs);
        }
    }

    [NativeGpuFact]
    public void A_key_is_released_to_the_one_it_was_pressed_for()
    {
        using var rig = new Rig();
        rig.Run(Script());
        IEnumerator Script()
        {
            rig.Key(SDL3.SDL.Keycode.W, SDL3.SDL.Scancode.W, true);
            yield return Rig.Turns(3);
            yield return rig.Open();
            rig.Kept.Clear();
            SDL3.SDL.Event repeat = default; // still repeating, with its character
            repeat.Type = (uint)SDL3.SDL.EventType.KeyDown;
            repeat.Key.WindowID = SDL3.SDL.GetWindowID(rig.Host.Window);
            (repeat.Key.Key, repeat.Key.Scancode, repeat.Key.Down, repeat.Key.Repeat) = (SDL3.SDL.Keycode.W, SDL3.SDL.Scancode.W, true, true);
            rig.Push(repeat);
            rig.Text('w');
            yield return Rig.Turns(5);
            Assert.Equal("", rig.App.Input.Data);
            Assert.Equal(2, rig.Kept.RemoveAll(e => (SDL3.SDL.EventType)e.Type is SDL3.SDL.EventType.KeyDown or SDL3.SDL.EventType.TextInput));
            rig.Key(SDL3.SDL.Keycode.W, SDL3.SDL.Scancode.W, false);
            rig.Key(SDL3.SDL.Keycode.Left, SDL3.SDL.Scancode.Left);
            yield return Rig.Turns(5);
            SDL3.SDL.Event kept = Assert.Single(rig.Kept, e => (SDL3.SDL.EventType)e.Type is SDL3.SDL.EventType.KeyDown or SDL3.SDL.EventType.KeyUp);
            Assert.Equal(((uint)SDL3.SDL.EventType.KeyUp, SDL3.SDL.Scancode.W), (kept.Type, kept.Key.Scancode));
        }
    }

    /// <summary>A window with unsaved work: it asks before it lets the application go.</summary>
    private sealed class UnsavedWindow() : TWindow(new TRect(5, 3, 40, 10), "Unsaved", 2)
    {
        public int Asked;
        public override bool Valid(ushort command)
        {
            if (command == Views.cmValid) return base.Valid(command);
            Asked++;
            var question = new DemoUi.QuestionDialog("Leave?", nested: false);
            ushort answer = owner!.ExecView(question);
            question.ShutDown();
            return answer == Views.cmOK;
        }
    }

    [NativeGpuTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Hiding_asks_nobody_and_cannot_be_refused(bool whileAsked, bool quit)
    {
        using var rig = new Rig();
        Host host = rig.Host;
        UnsavedWindow? unsaved = null;
        rig.Run(Script());
        Assert.Equal(quit, host.Quitting);
        Assert.False(host.Ui!.Running);
        IEnumerator Script()
        {
            yield return rig.Open();
            unsaved = new UnsavedWindow();
            rig.App.DeskTop!.Insert(unsaved);
            for (int i = 0; i < (quit ? 1 : 3); i++)
            {
                int asked = unsaved.Asked;
                if (whileAsked)
                {
                    rig.Key(SDL3.SDL.Keycode.X, SDL3.SDL.Scancode.X, SDL3.SDL.Keymod.LAlt); // the user quits and is asked
                    yield return Rig.Until(() => unsaved.Asked == asked + 1 && rig.App.DeskTop!.current is TDialog, "asked");
                    asked++;
                }
                if (quit) host.Quit();
                else yield return rig.Close();
                Assert.Equal(asked, unsaved.Asked);
                if (quit) yield break;
                Assert.NotNull(host.Ui); // hidden, not left
                yield return rig.Open();
                Assert.Same(unsaved, rig.App.DeskTop!.current);
            }
            // Its own way out still asks, and can be refused.
            rig.Key(SDL3.SDL.Keycode.X, SDL3.SDL.Scancode.X, SDL3.SDL.Keymod.LAlt);
            yield return Rig.Until(() => rig.App.DeskTop!.current is TDialog, "asked again");
            rig.Key(SDL3.SDL.Keycode.Escape, SDL3.SDL.Scancode.Escape);
            yield return Rig.Until(() => rig.App.DeskTop!.current == unsaved, "refused");
            Assert.True(host.Ui!.Running);
        }
    }

    [NativeGpuFact]
    public void Commands_of_the_application_survive_hiding_and_nothing_else_does()
    {
        using var rig = new Rig();
        rig.Run(Script());
        IEnumerator Script()
        {
            IClipboardService before = ClipboardService.Current;
            yield return rig.Open();
            Assert.NotSame(before, ClipboardService.Current);
            rig.Key(SDL3.SDL.Keycode.I, SDL3.SDL.Scancode.I, SDL3.SDL.Keymod.LAlt); // a menu is open when it is hidden
            yield return Rig.Turns(5);
            TEvent ev = default;
            ev.What = Events.evCommand;
            ev.message.command = DemoUi.cmDialog;
            rig.Host.CloseInterface();
            TEventQueue.Enqueue(ev); // by a worker, say
            yield return Rig.Until(() => !rig.Host.Ui!.Running, "hidden");
            Assert.Equal(0, rig.App.Dialogs);
            TView? window = rig.App.DeskTop!.current;
            yield return rig.Open();
            yield return Rig.Turns(20);
            Assert.Equal((1, 0), (rig.App.Dialogs, rig.App.LastResult));
            yield return Shown(rig, window);
            yield return Rig.Turns(5);
            Assert.IsAssignableFrom<TDialog>(rig.App.DeskTop.current); // no leftover cancel has closed it
            yield return rig.Close();
            rig.Host.EndSession();
            Assert.Same(before, ClipboardService.Current);
        }
    }

    // ── 11, 12: the window and the look ─────────────────────────────────────

    [NativeGpuFact]
    public void The_interface_follows_the_window_also_under_a_modal_dialog_and_while_hidden()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        bool Fits() => TScreen.ScreenWidth == host.Area.SurfaceWidth / rig.Renderer.CellWidth && TScreen.ScreenHeight == host.Area.SurfaceHeight / rig.Renderer.CellHeight
            && rig.App.size.x == TScreen.ScreenWidth && rig.App.size.y == TScreen.ScreenHeight && rig.Renderer.HostedSize == (host.Area.SurfaceWidth, host.Area.SurfaceHeight);
        IEnumerator Script()
        {
            yield return rig.Open();
            TView window = rig.App.DeskTop!.current!;
            rig.Key(SDL3.SDL.Keycode.F2, SDL3.SDL.Scancode.F2);
            yield return Shown(rig, window);
            int before = TScreen.ScreenWidth;
            SDL3.SDL.SetWindowSize(host.Window, 1100, 720);
            yield return Rig.Until(() => TScreen.ScreenWidth > before && Fits(), "resized under a dialog");
            Assert.IsAssignableFrom<TDialog>(rig.App.DeskTop.current);
            SDL3.SDL.MaximizeWindow(host.Window);
            int resized = TScreen.ScreenWidth;
            yield return Rig.Until(() => TScreen.ScreenWidth > resized && Fits(), "maximized");
            SDL3.SDL.MinimizeWindow(host.Window);
            yield return Rig.Until(() => (SDL3.SDL.GetWindowFlags(host.Window) & SDL3.SDL.WindowFlags.Minimized) != 0, "minimized");
            yield return Rig.Turns(20);
            SDL3.SDL.RestoreWindow(host.Window);
            yield return Rig.Until(() => (SDL3.SDL.GetWindowFlags(host.Window) & SDL3.SDL.WindowFlags.Minimized) == 0, "shown again");
            SDL3.SDL.RestoreWindow(host.Window);
            yield return Rig.Until(() => TScreen.ScreenWidth == resized && Fits(), "restored");
            rig.Key(SDL3.SDL.Keycode.Escape, SDL3.SDL.Scancode.Escape);
            yield return Rig.Until(() => rig.App.LastResult == Views.cmCancel, "the dialog returned");

            // Hidden: the layout is taken up when it is shown again.
            yield return rig.Close();
            SDL3.SDL.SetWindowSize(host.Window, 800, 560);
            yield return Rig.Until(() => TScreen.ScreenWidth < resized, "resized while hidden");
            yield return rig.Open();
            yield return Rig.Until(Fits, "laid out when shown");
            for (int i = 0; i < 6; i++)
            {
                rig.Key(SDL3.SDL.Keycode.F9, SDL3.SDL.Scancode.F9);
                yield return Rig.Turns(2);
                yield return Rig.Until(Fits, "another place in the window");
            }
        }
    }

    [NativeGpuFact]
    public void Themes_change_inside_the_host()
    {
        using var rig = new Rig();
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            IPresentationThemeService themes = TDisplay.PresentationThemes!;
            foreach (string id in (string[])["modern-light", "modern-dark", "classic", "modern-light", "classic"])
            {
                long revision = rig.Host.Ui!.Revision;
                themes.Apply(id);
                yield return Rig.Until(() => rig.Host.Ui.Revision > revision && themes.ActiveThemeId == id, id);
                Assert.Equal((ushort)(rig.Host.Area.SurfaceWidth / rig.Renderer.CellWidth), TScreen.ScreenWidth);
                yield return Click(rig, rig.App.Input);
                Assert.True(rig.App.Input.GetState(Views.sfFocused));
            }
            Assert.Null(rig.Host.LastFault);
        }
    }

    // ── 13, 14, 15: failures and the end ────────────────────────────────────

    [NativeGpuTheory]
    [InlineData("handler")]
    [InlineData("handler in a dialog")]
    [InlineData("drawing")]
    [InlineData("drawing under a dialog")]
    [InlineData("startup")]
    public void A_failure_of_the_interface_ends_its_session_and_not_the_host(string where)
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        IEnumerator Script()
        {
            for (int i = 0; i < 2; i++)
            {
                if (where == "startup")
                {
                    SDLGpuDriver.StartupFaultForAllInstancesForTesting = SdlGpuStartupFault.Font;
                    host.OpenInterface();
                    yield return null;
                    SDLGpuDriver.StartupFaultForAllInstancesForTesting = SdlGpuStartupFault.None;
                }
                else
                {
                    yield return rig.Open();
                    if (where.EndsWith("dialog"))
                    {
                        TView? before = rig.App.DeskTop!.current;
                        rig.Key(SDL3.SDL.Keycode.F3, SDL3.SDL.Scancode.F3);
                        yield return Shown(rig, before);
                    }
                    if (where.StartsWith("handler"))
                    {
                        TEvent ev = default;
                        ev.What = Events.evCommand;
                        ev.message.command = DemoUi.cmFail;
                        TEventQueue.Enqueue(ev);
                    }
                    else
                    {
                        rig.App.FailDrawing!();
                        rig.App.DeskTop!.current!.DrawView();
                    }
                }
                yield return Rig.Until(() => host.Ui == null && host.LastFault != null, "the session has ended");
                output.WriteLine($"{where}: {host.LastFault}");
                Assert.Null(TDisplay.driver);
                (long frames, long ticks) = (host.Presented, host.Simulation.Ticks);
                yield return Rig.Until(() => host.Presented > frames + 5 && host.Simulation.Ticks > ticks + 5, "the host goes on");
                yield return rig.Open(); // and a new session works
                yield return rig.Close();
                host.EndSession();
            }
        }
    }

    [NativeGpuTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_host_ends_with_nested_dialogs_open(bool closeRequest)
    {
        using var rig = new Rig();
        Host host = rig.Host;
        ushort result = 0;
        DemoUi? app = null;
        var clock = new Stopwatch();
        rig.Run(Script());
        Assert.True(host.Quitting);
        output.WriteLine($"ended after {clock.Elapsed.TotalMilliseconds:F1} ms");
        result = app!.LastResult;
        Assert.Equal(Views.cmCancel, result);
        Assert.False(host.Ui?.Running ?? false);
        IEnumerator Script()
        {
            yield return rig.Open();
            app = rig.App;
            TView window = app.DeskTop!.current!;
            rig.Key(SDL3.SDL.Keycode.F3, SDL3.SDL.Scancode.F3);
            yield return Shown(rig, window);
            var outer = app.DeskTop.current;
            rig.Key(SDL3.SDL.Keycode.I, SDL3.SDL.Scancode.I, SDL3.SDL.Keymod.LAlt);
            yield return Shown(rig, outer);
            clock.Start();
            SDL3.SDL.Event e = default;
            e.Type = (uint)(closeRequest ? SDL3.SDL.EventType.WindowCloseRequested : SDL3.SDL.EventType.Quit);
            if (closeRequest) e.Window.WindowID = SDL3.SDL.GetWindowID(host.Window);
            rig.Push(e);
        }
    }

    [NativeGpuFact]
    public void A_device_the_host_gave_up_is_not_waited_for_and_stays_the_hosts()
    {
        using var rig = new Rig();
        Host host = rig.Host;
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            yield return rig.Close();
            var calls = new List<string>();
            SdlGpuHostedUi ui = host.Ui!;
            ui.DeviceLost("lost, says the host");
            host.EndSession();
            Assert.Null(host.Ui);
            Assert.Throws<ObjectDisposedException>(() => ui.Run());
            ui.Dispose(); // a second time: nothing
            long frames = host.Presented; // here the device is alive after all
            yield return Rig.Until(() => host.Presented > frames + 3, "the host presents");
        }
    }

    [NativeGpuFact]
    public void An_application_that_cannot_be_constructed_leaves_nothing_behind()
    {
        using var rig = new Rig();
        int posted = TEventQueue.PostedCount;
        Assert.Throws<InvalidOperationException>(() => new SdlGpuHostedUi(rig.Host, () =>
        {
            new DemoUi().Post(() => { });
            throw new InvalidOperationException("in the constructor");
        }));
        Assert.Null(TDisplay.driver);
        Assert.Equal(posted, TEventQueue.PostedCount);
        rig.Run(Script());   // and the next one runs
        IEnumerator Script()
        {
            yield return rig.Open();
            yield return rig.Close();
        }
    }

    [NativeGpuFact]
    public void One_interface_at_a_time_and_only_on_its_thread()
    {
        using var rig = new Rig();
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            Assert.Throws<InvalidOperationException>(() => new SdlGpuHostedUi(rig.Host, () => new DemoUi()));
            Assert.Throws<InvalidOperationException>(() => rig.Host.Ui!.Run());
            Assert.Throws<InvalidOperationException>(() => rig.Host.Ui!.Dispose());
            Assert.Null(rig.Host.Ui!.DeviceLostReason);
            PresentationNativeTests.OnAnotherThread(() => Assert.Throws<InvalidOperationException>(() => rig.Host.Ui!.Hide()));
            yield return rig.Close();
        }
    }

    [NativeGpuFact]
    public void The_interface_leaves_SDL_and_its_hints_to_the_host_which_may_end_and_start_again()
    {
        for (int i = 0; i < 3; i++)
        {
            using (var rig = new Rig())
            {
                string option = i % 2 == 0 ? "both" : "none";
                Assert.True(SDL3.SDL.SetHint(SDL3.SDL.Hints.MacOptionAsAlt, option));
                rig.Run(Script(rig));
                Assert.Null(rig.Host.Ui);
                Assert.NotEqual((SDL3.SDL.InitFlags)0, SDL3.SDL.WasInit(SDL3.SDL.InitFlags.Video));
                Assert.Equal(option, SDL3.SDL.GetHint(SDL3.SDL.Hints.MacOptionAsAlt));
                Assert.True(SDL3.SDL.SetHint(SDL3.SDL.Hints.MacOptionAsAlt, "only_left")); // the host's keyboard is alive
            }
            SdlLifetimeNativeTests.AssertEnded();
        }

        static IEnumerator Script(Rig rig)
        {
            for (int session = 0; session < 2; session++)
            {
                yield return rig.Open();
                rig.Key(SDL3.SDL.Keycode.F11, SDL3.SDL.Scancode.F11);
                yield return Rig.Until(() => rig.Host.Ui == null, "the session has ended");
            }
        }
    }

    [NativeGpuFact]
    public void An_ordinary_application_starts_after_the_host()
    {
        using (var rig = new Rig()) rig.Run(Script(rig));
        var driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = SDL3.SDL.WindowFlags.Hidden };
        driver.Initialize();
        try { Assert.NotEqual(IntPtr.Zero, driver.WindowForTesting); }
        finally { driver.Shutdown(); }
        static IEnumerator Script(Rig rig)
        {
            yield return rig.Open();
            yield return rig.Close();
        }
    }

    [NativeGpuFact]
    public void A_static_graphics_view_redraws_nothing_in_the_host_and_an_animated_one_ticks()
    {
        using var rig = new Rig();
        rig.Run(Script());
        IEnumerator Script()
        {
            yield return rig.Open();
            var image = new TSharpVision.Graphics.GImage(TSharpVision.Graphics.TestPatterns.ColorBars(64, 48));
            var window = new TSharpVision.Graphics.GWindow(new TRect(2, 1, 30, 12), "g", Views.wnNoNumber);
            window.Insert(image);
            rig.App.DeskTop!.Insert(window);
            long inserted = rig.Host.Ui!.Revision;
            yield return Rig.Until(() => rig.Host.Ui!.Revision > inserted, "the image is drawn");
            yield return Rig.Turns(10);

            long revision = rig.Host.Ui!.Revision;
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 500)
            {
                Assert.Equal(0, TEventQueue.PostedCount);
                yield return null;
            }
            Assert.Equal(revision, rig.Host.Ui!.Revision);

            image.Opacity = 100; // without DrawView: the next pass finds it
            yield return Rig.Until(() => rig.Host.Ui!.Revision > revision, "the changed image is drawn");

            var moving = new Ticking();
            window.Insert(moving);
            yield return Rig.Until(() => moving.Ticks >= 20, "the animation runs");
            window.Delete(moving);
            yield return Rig.Turns(10);
            (int ticks, revision) = (moving.Ticks, rig.Host.Ui!.Revision);
            yield return Rig.Turns(30);
            Assert.Equal(ticks, moving.Ticks);
            Assert.Equal(revision, rig.Host.Ui!.Revision);
            window.Close();
            yield return rig.Close();
        }
    }

    private sealed class Ticking() : TSharpVision.Graphics.GObject(0xFFFF00FF)
    {
        public int Ticks;
        public override void GraphProd() => Ticks++;
        public override void GraphDraw(TSharpVision.Graphics.GraphicsCanvas canvas, int x, int y, int w, int h) =>
            canvas.FillRect(x + Ticks % Math.Max(1, w - 8), y, 8, 8, Color);
    }
}
