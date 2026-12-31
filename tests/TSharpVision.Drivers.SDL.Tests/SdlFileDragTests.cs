using System.Reflection;
using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;

namespace TSharpVision.Drivers.SDL.Tests;

/// <summary>TV-DND-1: both SDL drivers without a window, with a drag loop and a pointer the test controls.</summary>
[Collection("SDL initialization")]
public sealed class SdlFileDragTests : IDisposable
{
    private const byte Left = (byte)Events.mbLeftButton, Right = (byte)Events.mbRightButton;

    private sealed class FakeNative : ISdlFileDragNative
    {
        public bool IsSupported { get; set; } = true;
        public bool IsThreadSuitable { get; set; } = true;
        public SdlDragPointer Now { get; set; }
        public int Synchronized { get; private set; }
        public int Runs { get; private set; }
        public string[] Files { get; private set; } = [];
        public FileDragEffects Allowed { get; private set; }
        public Func<FileDragResult> Drag { get; set; } = () => new(FileDragStatus.Dropped, FileDragEffects.Copy);

        public SdlDragPointer Pointer(IntPtr window) => Now;
        public FileDragResult Run(string[] files, FileDragEffects allowed)
        {
            (Files, Allowed) = (files, allowed);
            Runs++;
            return Drag();
        }
        public void Synchronize(IntPtr window) => Synchronized++;
    }

    /// <summary>One of the drivers, attached without SDL: cells of 10 x 20 pixels, 80 x 25, optionally with density 2.</summary>
    private sealed class Rig
    {
        private readonly SDLDriver? _renderer;
        private readonly SDLGpuDriver? _gpu;
        private readonly float _density;

        public Rig(bool gpu, float density = 1)
        {
            _density = density;
            SdlCellMetrics metrics = SdlCellMetrics.ForDensity(10, 20, density);
            int width = 80 * metrics.PixelWidth, height = 25 * metrics.PixelHeight;
            SdlDisplayScale scale = SdlDisplayScale.Create((int)(width / density), (int)(height / density), width, height, density);
            if (gpu) { _gpu = new SDLGpuDriver(); _gpu.AttachForTest(metrics, scale, 80, 25); _gpu.FileDragForTesting.Native = Native; }
            else { _renderer = new SDLDriver(); _renderer.AttachForTest(metrics, scale, 80, 25); _renderer.FileDragForTesting.Native = Native; }
            Drain(); // what attaching left behind
        }

        public FakeNative Native { get; } = new();
        public IFileDragDriver Drag => (IFileDragDriver?)_gpu ?? _renderer!;
        public IDriver Driver => (IDriver?)_gpu ?? _renderer!;

        public void Send(params SDL3.SDL.Event[] events)
        {
            if (_gpu != null) _gpu.DrainForTesting(events); else _renderer!.DrainForTesting(events);
        }

        public void Press(byte button = 1, float x = 105, float y = 45)
        {
            Native.Now = new(x, y, (byte)(Native.Now.Buttons | SdlMouseTranslator.TranslateButton(button)));
            Send(Button(button, down: true, x, y));
            Assert.Equal(Events.evMouseDown, Assert.Single(Drain()).What);
        }

        public SDL3.SDL.Event Button(byte button, bool down, float x = 105, float y = 45)
        {
            SDL3.SDL.Event e = default;
            e.Type = (uint)(down ? SDL3.SDL.EventType.MouseButtonDown : SDL3.SDL.EventType.MouseButtonUp);
            e.Button.Button = button;
            e.Button.Clicks = 1;
            (e.Button.X, e.Button.Y) = (x, y);
            return e;
        }

        public static List<TEvent> Drain()
        {
            // As the driver queued them: reading them as events would reclassify a press while another button is held.
            var queue = (Queue<TEvent>)typeof(TEventQueue).GetField("_queue", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
            List<TEvent> events = [.. queue];
            queue.Clear();
            return events;
        }
    }

    private readonly (ushort Width, ushort Height) _screen = (TScreen.ScreenWidth, TScreen.ScreenHeight);
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("sv_drag_");
    private readonly string[] _files;

    public SdlFileDragTests()
    {
        _files = ["one.txt", "příliš žluťoučký 日本.txt", "with space.bin"];
        for (int i = 0; i < _files.Length; i++)
        {
            _files[i] = Path.Combine(_folder.FullName, _files[i]);
            File.WriteAllText(_files[i], "synthetic " + i);
        }
        Rig.Drain();
    }

    public void Dispose()
    {
        Rig.Drain();
        _folder.Delete(recursive: true);
        (TScreen.ScreenWidth, TScreen.ScreenHeight) = _screen;
    }

    public static TheoryData<bool> Drivers => [false, true];

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void A_drag_offers_the_files_once_in_order_and_ends_the_press_with_one_release(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        Assert.Equal(FileDragAvailability.Available, rig.Drag.FileDragAvailability);
        rig.Native.Drag = () => { rig.Native.Now = new(234, 101, 0); return new(FileDragStatus.Dropped, FileDragEffects.Copy); };
        FileDragResult result = rig.Drag.StartFileDrag([_files[2], _files[0], _files[2].ToUpperInvariant(), _files[1]]);

        Assert.Equal((FileDragStatus.Dropped, FileDragEffects.Copy), (result.Status, result.Effect));
        Assert.Equal([_files[2], _files[0], _files[1]], rig.Native.Files);
        Assert.Equal(FileDragEffects.Copy, rig.Native.Allowed);
        Assert.Equal(1, rig.Native.Synchronized);
        TEvent up = Assert.Single(Rig.Drain());
        Assert.Equal((Events.evMouseUp, new TPoint(23, 5), (byte)0), (up.What, up.mouse.where, up.mouse.buttons));

        // SDL's own release arrives later, if at all; the next click is a new one in both cases.
        rig.Send(rig.Button(1, down: false));
        Assert.Empty(Rig.Drain());
        Assert.Equal(FileDragAvailability.NoPressedButton, rig.Drag.FileDragAvailability);
        Click(rig, 1);
        Click(rig, 3);
    }

    private static void Click(Rig rig, byte button)
    {
        rig.Send(rig.Button(button, down: true), rig.Button(button, down: false));
        Assert.Equal([Events.evMouseDown, Events.evMouseUp], Rig.Drain().Select(e => e.What));
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void A_press_without_SDLs_late_release_is_not_lost(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Native.Now = new(105, 45, Left);
        rig.Native.Drag = () => { rig.Native.Now = new(105, 45, 0); return new(FileDragStatus.NotAccepted); };
        Assert.Equal(FileDragStatus.NotAccepted, rig.Drag.StartFileDrag(_files).Status);
        Rig.Drain();
        Click(rig, 1);
        Click(rig, 1);
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void A_right_click_that_cancels_reaches_the_application_neither_as_press_nor_as_release(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Native.Drag = () => { rig.Native.Now = new(105, 45, Left | Right); return new(FileDragStatus.Cancelled); };
        Assert.Equal(FileDragStatus.Cancelled, rig.Drag.StartFileDrag(_files).Status);
        Assert.Equal(Events.evMouseUp, Assert.Single(Rig.Drain()).What);
        // The left button goes up first: Windows then tells SDL about the right one it had missed.
        rig.Native.Now = new(105, 45, Right);
        rig.Send(rig.Button(3, down: true), rig.Button(1, down: false));
        rig.Native.Now = new(105, 45, 0);
        rig.Send(rig.Button(3, down: false));
        Assert.Empty(Rig.Drain());
        Click(rig, 3);
        Click(rig, 1);
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void After_escape_the_still_held_button_can_start_nothing_until_it_is_pressed_again(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Native.Drag = () => new(FileDragStatus.Cancelled); // still held
        rig.Drag.StartFileDrag(_files);
        Assert.Equal(Events.evMouseUp, Assert.Single(Rig.Drain()).What);
        Assert.Equal(FileDragAvailability.NoPressedButton, rig.Drag.FileDragAvailability);
        Assert.Equal(FileDragStatus.Unavailable, rig.Drag.StartFileDrag(_files).Status);
        Assert.Equal(1, rig.Native.Runs);
        SDL3.SDL.Event motion = default;
        motion.Type = (uint)SDL3.SDL.EventType.MouseMotion;
        (motion.Motion.X, motion.Motion.Y) = (55, 25);
        rig.Send(motion);
        Assert.Equal(0, Assert.Single(Rig.Drain()).mouse.buttons); // a move, not a drag of the application's

        rig.Native.Now = new(55, 25, 0);
        rig.Send(rig.Button(1, down: false));
        Assert.Empty(Rig.Drain());
        rig.Press();
        Assert.Equal(FileDragAvailability.Available, rig.Drag.FileDragAvailability);
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void Another_button_held_since_before_stays_held_or_is_released_too(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press(3);
        rig.Press(1);
        rig.Native.Drag = () => { rig.Native.Now = new(105, 45, Right); return new(FileDragStatus.NotAccepted); };
        rig.Drag.StartFileDrag(_files);
        Assert.Single(Rig.Drain());
        rig.Send(rig.Button(3, down: false));
        Assert.Equal(Events.evMouseUp, Assert.Single(Rig.Drain()).What); // the right one, for the application

        rig = new Rig(gpu);
        rig.Press(3);
        rig.Press(1);
        rig.Native.Drag = () => { rig.Native.Now = new(105, 45, 0); return new(FileDragStatus.NotAccepted); };
        rig.Drag.StartFileDrag(_files);
        Assert.Equal([Events.evMouseUp, Events.evMouseUp], Rig.Drain().Select(e => e.What));
        rig.Send(rig.Button(3, down: false), rig.Button(1, down: false));
        Assert.Empty(Rig.Drain());
    }

    [WindowsTheory]
    [InlineData(false, 1f, -500f, -9f, 0, 0)]
    [InlineData(true, 1f, -500f, -9f, 0, 0)]
    [InlineData(false, 1f, 5000f, 5000f, 79, 24)]
    [InlineData(true, 1f, 5000f, 5000f, 79, 24)]
    [InlineData(false, 2f, 105f, 45f, 10, 2)]
    [InlineData(true, 2f, 105f, 45f, 10, 2)]
    [InlineData(false, 1.5f, 105f, 45f, 10, 2)]
    [InlineData(true, 1.5f, 105f, 45f, 10, 2)]
    public void The_release_is_at_the_nearest_cell_at_any_density(bool gpu, float density, float x, float y, int column, int row)
    {
        var rig = new Rig(gpu, density);
        rig.Press();
        rig.Native.Drag = () => { rig.Native.Now = new(x, y, 0); return new(FileDragStatus.Dropped, FileDragEffects.Copy); };
        rig.Drag.StartFileDrag(_files);
        Assert.Equal(new TPoint(column, row), Assert.Single(Rig.Drain()).mouse.where);
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void An_error_of_the_system_is_a_result_and_the_press_is_over_all_the_same(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Native.Drag = () => { rig.Native.Now = default; throw new System.Runtime.InteropServices.COMException("x", unchecked((int)0x80004005)); };
        Assert.Equal(FileDragStatus.Failed, rig.Drag.StartFileDrag(_files).Status);
        Assert.Equal(Events.evMouseUp, Assert.Single(Rig.Drain()).What);
        Assert.Equal(1, rig.Native.Synchronized);
        rig.Press();
        rig.Native.Drag = () => new(FileDragStatus.Dropped, FileDragEffects.Link);
        Assert.Equal(FileDragEffects.Link, rig.Drag.StartFileDrag(_files, FileDragEffects.Copy | FileDragEffects.Link).Effect);
        Assert.Equal(FileDragEffects.Copy | FileDragEffects.Link, rig.Native.Allowed);
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void While_a_drag_runs_no_other_can_start_and_the_driver_stays(bool gpu)
    {
        var rig = new Rig(gpu);
        rig.Press();
        rig.Native.Drag = () =>
        {
            Assert.Equal(FileDragAvailability.Busy, rig.Drag.FileDragAvailability);
            Assert.Equal(FileDragAvailability.Busy, rig.Drag.StartFileDrag(_files).Availability);
            Assert.Throws<InvalidOperationException>(rig.Driver.Shutdown);
            Assert.Throws<InvalidOperationException>(((IDisposable)rig.Driver).Dispose);
            return new(FileDragStatus.Cancelled);
        };
        Assert.Equal(FileDragStatus.Cancelled, rig.Drag.StartFileDrag(_files).Status);
        Assert.Equal(1, rig.Native.Runs);
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void Why_a_drag_cannot_start_is_said_and_nothing_changes(bool gpu)
    {
        var rig = new Rig(gpu);
        Assert.Equal(FileDragAvailability.NoPressedButton, rig.Drag.FileDragAvailability);
        rig.Press(3);
        Assert.Equal(FileDragAvailability.NoPressedButton, rig.Drag.FileDragAvailability); // the right button drags nothing
        rig.Press();
        rig.Native.IsThreadSuitable = false;
        FileDragResult refused = rig.Drag.StartFileDrag(_files);
        Assert.Equal((FileDragStatus.Unavailable, FileDragAvailability.RequiresSta), (refused.Status, refused.Availability));
        rig.Native.IsThreadSuitable = true;
        rig.Native.IsSupported = false;
        Assert.Equal(FileDragAvailability.NotSupported, rig.Drag.FileDragAvailability);
        rig.Native.IsSupported = true;
        rig.Native.Now = new(105, 45, Right); // released, but the event is still on its way
        Assert.Equal(FileDragAvailability.NoPressedButton, rig.Drag.FileDragAvailability);
        Assert.Empty(Rig.Drain());
        Assert.Equal((0, 0), (rig.Native.Runs, rig.Native.Synchronized));

        rig.Driver.Shutdown();
        Assert.Equal(FileDragAvailability.NotInitialized, rig.Drag.FileDragAvailability);
    }

    [Theory, MemberData(nameof(Drivers))]
    public void Impossible_arguments_are_errors_in_every_state(bool gpu)
    {
        var rig = new Rig(gpu);
        Assert.Throws<ArgumentNullException>(() => rig.Drag.StartFileDrag(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Drag.StartFileDrag(_files, FileDragEffects.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Drag.StartFileDrag(_files, (FileDragEffects)4));
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Drag.StartFileDrag(_files, FileDragEffects.Copy | (FileDragEffects)8));
    }

    [WindowsTheory, MemberData(nameof(Drivers))]
    public void One_unsuitable_path_refuses_the_whole_drag_and_the_press_goes_on(bool gpu)
    {
        string folder = _folder.FullName, file = _files[0];
        string?[][] refused =
        [
            [], [null], [""], [file, " "], [file, folder], [Path.Combine(folder, "missing.txt")], [Path.GetFileName(file)],
            [file + ":stream"], [file + "::$DATA"], [@"\\server\share\file.txt"], [@"\\?\UNC\server\share\file.txt"],
            [@"\\.\C:\file.txt"], [@"\\.\PhysicalDrive0"], [@"C:\CON"], ["C:"], [@"C:\"], ["C:file.txt"], [file[2..]],
            ["file:///" + file.Replace('\\', '/')], [file + "\0"], [@"\\?\" + file + "."], [@"\\?\" + file.Replace('\\', '/')],
            Enumerable.Repeat(file, SdlDragPaths.MaxFiles + 1).ToArray(),
        ];
        var rig = new Rig(gpu);
        rig.Press();
        foreach (string?[] paths in refused)
            Assert.True(rig.Drag.StartFileDrag(paths!).Status == FileDragStatus.InvalidFiles, string.Join("|", paths.Take(3)));
        Assert.Equal((0, 0), (rig.Native.Runs, rig.Native.Synchronized));
        Assert.Empty(Rig.Drain());
        Assert.Equal(FileDragStatus.Dropped, rig.Drag.StartFileDrag([@"\\?\" + file, file.Replace('\\', '/')]).Status);
        Assert.Equal([file], rig.Native.Files); // both forms are the same file
    }

    [WindowsFact]
    public void Styled_capture_ends_with_the_drag()
    {
        var rig = new Rig(gpu: true);
        rig.Press(1, 5, 5);
        rig.Native.Drag = () => { rig.Native.Now = new(705, 405, 0); return new(FileDragStatus.Dropped, FileDragEffects.Copy); };
        rig.Drag.StartFileDrag(_files);
        Assert.Equal(new TPoint(70, 20), Assert.Single(Rig.Drain()).mouse.where);
        rig.Send(rig.Button(1, down: true, 705, 405));
        Assert.Equal(new TPoint(70, 20), Assert.Single(Rig.Drain()).mouse.where);
    }

    [WindowsFact]
    public void The_systems_answer_is_mapped_without_ever_reporting_an_effect_that_was_not_offered()
    {
        if (!OperatingSystem.IsWindows()) return;
        const int drop = WindowsFileDrag.DRAGDROP_S_DROP, cancel = WindowsFileDrag.DRAGDROP_S_CANCEL;
        Assert.Equal("Dropped (Copy)", WindowsFileDrag.Outcome(drop, false, 1).ToString());
        Assert.Equal("Dropped (Link)", WindowsFileDrag.Outcome(drop, false, 4).ToString());
        Assert.Equal("NotAccepted", WindowsFileDrag.Outcome(drop, false, 0).ToString());
        Assert.Equal("NotAccepted", WindowsFileDrag.Outcome(cancel, false, 0).ToString());
        Assert.Equal("Cancelled", WindowsFileDrag.Outcome(cancel, true, 0).ToString());
        Assert.Equal("Failed", WindowsFileDrag.Outcome(unchecked((int)0x80004005), false, 0).ToString());

        var rules = new WindowsFileDrag.DropSource();
        Assert.Equal((0, false), (rules.QueryContinueDrag(false, 1), rules.Cancelled));
        Assert.Equal((drop, false), (rules.QueryContinueDrag(false, 0), rules.Cancelled));
        Assert.Equal((cancel, true), (rules.QueryContinueDrag(false, 1 | 2), rules.Cancelled));
        Assert.Equal(cancel, new WindowsFileDrag.DropSource().QueryContinueDrag(true, 1));
    }
}

/// <summary>The paths, and so every started drag, are Windows'. Skipped, and reported as skipped, elsewhere.</summary>
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute() { if (!OperatingSystem.IsWindows()) Skip = "Dragging files out works on Windows only."; }
}

/// <inheritdoc cref="WindowsFactAttribute"/>
internal sealed class WindowsTheoryAttribute : TheoryAttribute
{
    public WindowsTheoryAttribute() { if (!OperatingSystem.IsWindows()) Skip = "Dragging files out works on Windows only."; }
}
