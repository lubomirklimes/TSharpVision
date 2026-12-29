using TSharpVision.Constants;
using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Tests;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R2d (R2A-N11): the cell text survives maximize and restore. The real designer runs on the real GPU driver
/// (opt-in <see cref="NativeGpuFactAttribute"/>; the backend from <c>TSHARPVISION_SDLGPU_BACKEND</c>); every cycle
/// makes the window large and small again, and the captured frame of each size must be the frame of the first time,
/// pixel for pixel. Project fixtures only. The text was lost when a modal dialog (the start-up chooser) was open: see
/// <c>ModalScreenResizeR2dTests</c> for the cause without a GPU.
/// <para>
/// The window is hidden and its size is set, three cycles per scenario. With <c>TSV_RESIZE_VISIBLE=1</c> it is shown and
/// really maximized and restored by the window manager; <c>TSV_RESIZE_CYCLES</c> sets the number of cycles.
/// </para>
/// </summary>
[Collection("SDL initialization")]
public sealed class MaximizeRestoreR2dNativeTests
{
    private const ushort Columns = 120, Rows = 37;

    // Set size of the "maximized" hidden window, in cells. The visible one takes what the display gives.
    private const ushort LargeColumns = 170, LargeRows = 44;

    private static readonly bool Visible = Environment.GetEnvironmentVariable("TSV_RESIZE_VISIBLE") == "1";

    private static readonly int Cycles =
        int.TryParse(Environment.GetEnvironmentVariable("TSV_RESIZE_CYCLES"), out int n) && n > 0 ? n : 3;

    private readonly ITestOutputHelper _output;

    public MaximizeRestoreR2dNativeTests(ITestOutputHelper output) => _output = output;

    /// <summary>Where the designer stands while the window changes.</summary>
    public enum Scene { Chooser, Editor, DockedPreview, FloatingPreview, PendingPreview }

    public static TheoryData<Scene, string, string> Scenarios()
    {
        var data = new TheoryData<Scene, string, string>();
        foreach (Scene scene in Enum.GetValues<Scene>())
            foreach (string look in new[] { "modern-light", "fixture-bevel" })
                foreach (string grid in new[] { "base", "font" })
                    data.Add(scene, look, grid);
        return data;
    }

    [NativeGpuTheory]
    [MemberData(nameof(Scenarios))]
    public void Every_cycle_draws_the_same_text_again(Scene scene, string look, string grid)
    {
        using var rig = new Rig(look, grid, scene);
        DesignerHarness h = rig.H;
        if (scene is not (Scene.Chooser or Scene.Editor))
        {
            h.Key(Keys.kbF9);
            for (int i = 0; i < 4; i++) rig.Take(null);
        }
        GpuFrameCapture? small = null, large = null;
        rig.Take(f => small = f);
        if (scene == Scene.PendingPreview) { rig.Edit(changed: true); rig.Edit(changed: false); rig.Settle(); rig.Take(f => small = f); }
        for (int cycle = 1; cycle <= Cycles; cycle++)
        {
            int c = cycle;
            // The edit's preview update is still to be drawn when the window changes, and again on the way back.
            if (scene == Scene.PendingPreview) rig.Edit(changed: true);
            rig.Enlarge();
            if (scene == Scene.PendingPreview) rig.Edit(changed: false);
            rig.Settle();
            rig.Take(f => { if (large == null) large = f; else Same(large, f, $"large, cycle {c}"); });
            if (scene == Scene.PendingPreview) rig.Edit(changed: true);
            rig.Restore();
            if (scene == Scene.PendingPreview) rig.Edit(changed: false);
            rig.Settle();
            rig.Take(f => Same(small!, f, $"restored, cycle {c}"));
        }
        rig.Finish();
        h.Run();
        Assert.True(large!.Columns > small!.Columns, "the window did not get larger");
        _output.WriteLine($"{small.Backend} {scene} {look} {grid}: {Cycles} cycles {small.Columns}x{small.Rows} <-> {large.Columns}x{large.Rows}, " +
            $"cell {rig.Renderer.CellWidth}x{rig.Renderer.CellHeight}, presented {rig.Renderer.FramesPresented}, skipped {rig.Renderer.FramesSkipped}");
    }

    /// <summary>The reported case: the very first thing that happens to a fresh window is that it is maximized.</summary>
    [NativeGpuTheory]
    [InlineData("modern-light", "base")]
    [InlineData("fixture-bevel", "font")]
    public void A_window_that_is_enlarged_right_after_its_start_keeps_its_text(string look, string grid)
    {
        GpuFrameCapture? expected = null;
        for (int start = 0; start <= Cycles; start++)
        {
            using var rig = new Rig(look, grid, Scene.Chooser);
            // The first start only gives the picture; the others change the window before any frame was waited for.
            if (start > 0) { rig.Enlarge(settle: start % 2 == 0); rig.Restore(); }
            rig.Settle();
            int at = start;
            rig.Take(f => { if (expected == null) expected = f; else Same(expected, f, $"start {at}"); });
            rig.Finish();
            rig.H.Run();
        }
    }

    private static void Same(GpuFrameCapture expected, GpuFrameCapture actual, string what)
    {
        Assert.Equal((expected.Columns, expected.Rows, expected.Width, expected.Height),
            (actual.Columns, actual.Rows, actual.Width, actual.Height));
        if (expected.Rgba.AsSpan().SequenceEqual(actual.Rgba)) return;
        int different = 0, first = -1;
        for (int i = 0; i < expected.Rgba.Length; i += 4)
            if (!expected.Rgba.AsSpan(i, 4).SequenceEqual(actual.Rgba.AsSpan(i, 4))) { different++; if (first < 0) first = i / 4; }
        string saved = Save(expected, "expected") + " " + Save(actual, "actual");
        Assert.Fail($"{what}: {different} pixels differ, the first at {first % expected.Width},{first / expected.Width} {saved}");
    }

    private static string Save(GpuFrameCapture frame, string name)
    {
        if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is not { Length: > 0 } directory) return "";
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"{frame.Backend}-r2d-resize-{Guid.NewGuid():N}-{name}.png");
        SavePng(path, frame.Width, frame.Height, frame.Rgba);
        return path;
    }

    /// <summary>The designer in <c>look</c>, on the base font's cell or on the one a project-authored TVF owns.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly ThemeTestFiles _looks = new(), _files = new();
        private readonly ThemesDirectoryScope _scope;
        private readonly string? _style = Environment.GetEnvironmentVariable(SDLGpuOptions.StyleVariable);
        private readonly IDriver? _previous = TDisplay.driver;
        private readonly SDLGpuDriver _driver;
        private readonly Scene _scene;
        private ushort _smallColumns = Columns, _smallRows = Rows;

        public Rig(string look, string grid, Scene scene)
        {
            _scene = scene;
            if (look != "modern-light") _looks.Install(look);
            string id = look;
            if (grid == "font")
            {
                id = "resize-look";
                string folder = _looks.Theme(id, ThemeTestFiles.Json(id, look, """ "typography": { "cellFont": "cell.tvf", "cellGrid": "font" } """));
                File.WriteAllBytes(Path.Combine(folder, "cell.tvf"), PixelFontFixture.Of(8, 16, 13).TvfBytes());
            }
            _scope = new ThemesDirectoryScope(_looks.Root);
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, id);
            _driver = new SDLGpuDriver { ExtraWindowFlagsForTesting = Visible ? 0 : SDL3.SDL.WindowFlags.Hidden };
            _driver.Initialize();
            if (scene == Scene.FloatingPreview) _smallColumns = 90; // too narrow for both windows side by side
            _driver.ServiceGridState();
            _driver.SetGridSize(_smallColumns, _smallRows);
            string brand = _files.Theme(Path.Combine("themes", "brand"), ThemeTestFiles.Json("brand", extra:
                """ "colors": { "accent": "#3366CC" }, "typography": { "cellFont": "cell.tvf", "cellGrid": "font" } """));
            File.WriteAllBytes(Path.Combine(brand, "cell.tvf"), PixelFontFixture.Of(8, 10, 8).TvfBytes());
            H = new DesignerHarness(_files.Root, () => _driver, scene == Scene.Chooser ? null : Path.Combine(brand, "theme.json"),
                _smallColumns, _smallRows, _driver);
        }

        public DesignerHarness H { get; }

        public SDLGpuRenderer Renderer => _driver.RendererForTesting!;

        public void Enlarge(bool settle = true)
        {
            H.Do(() =>
            {
                if (Visible) Assert.True(SDL3.SDL.MaximizeWindow(_driver.WindowForTesting), SDL3.SDL.GetError());
                else SetSize(_scene == Scene.FloatingPreview ? (ushort)110 : LargeColumns, LargeRows);
            }, "enlarge");
            if (settle) WaitFor(() => _driver.GetCols() > _smallColumns && LaidOut(), "the large grid");
        }

        public void Restore()
        {
            H.Do(() =>
            {
                if (Visible) Assert.True(SDL3.SDL.RestoreWindow(_driver.WindowForTesting), SDL3.SDL.GetError());
                else SetSize(_smallColumns, _smallRows);
            }, "restore");
            WaitFor(() => _driver.GetCols() == _smallColumns && _driver.GetRows() == _smallRows && LaidOut(), "the small grid");
        }

        // The window only, as the window manager does it: the driver learns of it from its events.
        private void SetSize(ushort columns, ushort rows)
        {
            var (w, h) = _driver.CellMetrics.WindowSizeForGrid(columns, rows, _driver.DisplayScale);
            Assert.True(SDL3.SDL.SetWindowSize(_driver.WindowForTesting, w, h), SDL3.SDL.GetError());
        }

        private bool LaidOut() => H.App.size.x == _driver.GetCols() && H.App.size.y == _driver.GetRows();

        private void WaitFor(Func<bool> done, string what)
        {
            bool reached = false;
            for (int i = 0; i < 100; i++)
                H.Do(() => { if (!reached && !(reached = done())) Thread.Sleep(10); }, "wait for " + what);
            H.Do(() => Assert.True(reached, $"never got {what}: {_driver.GetCols()}x{_driver.GetRows()}, application {H.App.size.x}x{H.App.size.y}"));
        }

        /// <summary>A colour and the preview's cell grid, to other values or back to the file's.</summary>
        public void Edit(bool changed) => H.Do(() =>
        {
            StyledThemeDocument document = H.Editor.Session.Document;
            Assert.True(document.SetColor("colors.accent", changed ? "#8040C0" : "#3366CC"));
            Assert.True(document.SetProperty("typography.cellGrid", StyledThemeValue.FromChoice(changed ? "base" : "font"), out string? error), error);
            H.Editor.DocumentChanged();
        }, "edit");

        public void Settle()
        {
            for (int i = 0; i < 3; i++) Take(null);
        }

        // The pointer is not part of the picture: the visible window lies under the real one.
        public void Take(Action<GpuFrameCapture>? then)
        {
            Task<GpuFrameCapture>? pending = null;
            H.Do(() =>
            {
                Renderer.SetStyledHover(-1, -1);
                uint width = (uint)(Renderer.RequestedMetrics.PixelWidth * _driver.GetCols());
                uint height = Math.Min((uint)(Renderer.RequestedMetrics.PixelHeight * _driver.GetRows()), (uint)(DiagnosticCaptureLimits.MaximumRgbaBytes / 4 / width));
                pending = Renderer.RequestCaptureForTesting(width, height, TimeSpan.FromSeconds(10));
                H.App.Redraw();
            }, "request a frame");
            H.Do(() =>
            {
                Assert.True(Renderer.Completes(pending!), "capture timed out");
                then?.Invoke(pending.Result);
            }, "read a frame");
        }

        public void Finish()
        {
            if (_scene == Scene.Chooser) H.Key(Keys.kbEsc);
            H.Alt('X');
        }

        public void Dispose()
        {
            H.Dispose();
            TDisplay.driver = _driver;
            _driver.Shutdown();
            TDisplay.driver = _previous;
            Environment.SetEnvironmentVariable(SDLGpuOptions.StyleVariable, _style);
            _scope.Dispose();
            _files.Dispose();
            _looks.Dispose();
        }
    }
}
