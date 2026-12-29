using System.Runtime.InteropServices;
using TSharpVision.CodeEditor;
using TSharpVision.Config;
using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Drivers.SDL.Rendering.Fonts;
using TSharpVision.Semantics;
using Xunit.Abstractions;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20-R3d (R3c-1): the caret of insert mode is a line and that of overwrite mode a block, from the control to the pixels
/// of both SDL drivers, with outline and bitmap fonts, in classic and styled frames.
/// </summary>
[Collection("SDL initialization")]
public sealed class CursorR3dTests(ITestOutputHelper output)
{
    private enum Shape { None, Line, Block }

    // ── What core asks for ───────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("input")]
    [InlineData("editor")]
    [InlineData("code")]
    [InlineData("memo")]
    public void The_insert_key_switches_between_a_line_and_a_block_on_both_drivers(string kind)
    {
        foreach (IDriver driver in new IDriver[] { new SDLDriver(), new SDLGpuDriver() })
        {
            using var scene = new VisualClosureE6bScene();
            ushort lines = TScreen.CursorLines;
            TDisplay.driver = driver; // detached: it keeps what core sends
            TScreen.CursorLines = driver.GetCursorType(); // what TScreen's constructor does with this driver
            try
            {
                TWindow window = Window(kind, out TView view);
                scene.Show(window);
                view.Select();
                view.ResetCursor();
                Assert.Equal(CursorShape.Line, CursorShape.Normalize(driver.GetCursorType()));
                Key(view, Keys.kbIns);
                Assert.Equal(CursorShape.Block, CursorShape.Normalize(driver.GetCursorType()));
                // A dialog above takes the caret away, and closing it gives the same shape back.
                var above = new TDialog(new TRect(0, 0, 20, 6), "above");
                scene.App.DeskTop!.Insert(above);
                Assert.Equal(0, driver.GetCursorType());
                scene.App.DeskTop.Remove(above);
                view.Select();
                view.ResetCursor();
                Assert.Equal(CursorShape.Block, driver.GetCursorType());
                Key(view, Keys.kbIns);
                Assert.Equal(CursorShape.Line, CursorShape.Normalize(driver.GetCursorType()));
                view.HideCursor();
                Assert.Equal(0, driver.GetCursorType());
            }
            finally
            {
                TDisplay.driver = scene.Driver;
                TScreen.CursorLines = lines;
            }
        }
    }

    // Behind the end of a scrolled text the caret stands in the last cell of the field, outside the text columns.
    [Theory]
    [InlineData("modern-light")]
    [InlineData("fixture-bevel")]
    [InlineData("fixture-computer")]
    public void The_caret_behind_a_scrolled_text_is_styled_in_the_last_cell(string id)
    {
        using var scene = new VisualClosureE6bScene();
        var window = new TWindow(new TRect(2, 2, 40, 8), "w", 0);
        var input = new TInputLine(new TRect(2, 2, 14, 3), 60) { Data = "a text that is longer than its field" };
        window.Insert(input);
        scene.Show(window, center: false);
        input.Select();
        Key(input, Keys.kbEnd);
        scene.App.Redraw();
        (int x, int y, ushort type) = scene.Caret();
        Assert.Equal(input.size.x - 1, input.cursor.x);
        Assert.NotEqual(0, type);
        var frame = new ExtensionViewsR3cScene.Frame(scene, ExtensionViewsR3cScene.Theme(id));
        Assert.True(frame.State.StyledCaret);
        Assert.NotEqual(CellTreatmentMask.Keep, frame.Treatment(x, y));
        Key(input, Keys.kbHome);
        scene.App.Redraw();
        (x, y, _) = scene.Caret();
        frame = new ExtensionViewsR3cScene.Frame(scene, ExtensionViewsR3cScene.Theme(id));
        Assert.True(frame.State.StyledCaret);
        Assert.NotEqual(CellTreatmentMask.Keep, frame.Treatment(x, y));
    }

    private static void Key(TView view, ushort code)
    {
        TEvent e = default;
        e.What = Events.evKeyDown;
        e.keyDown.keyCode = code;
        view.HandleEvent(ref e);
    }

    private static TWindow Window(string kind, out TView view)
    {
        switch (kind)
        {
            case "editor":
                TEditWindow edit = EditorsR3dTests.Editor();
                view = edit.editor!;
                return edit;
            case "code":
                TCodeWindow code = ExtensionViewsR3cScene.Code(out TCodeEditor editor);
                view = editor;
                return code;
            default:
                var dialog = new TDialog(new TRect(0, 0, 40, 10), "fields");
                view = kind == "memo" ? new TMemo(new TRect(2, 2, 30, 6), null, null, null, 256) : new TInputLine(new TRect(2, 2, 30, 3), 20);
                dialog.Insert(view);
                return dialog;
        }
    }

    // ── What is on the screen ────────────────────────────────────────────────────────────────────────────────────────

    // Every cell holds the same letter: the caret stands on column 2, and column 5 shows the same cell without one.
    private const uint Cols = 8, Rows = 2;
    private const int CaretX = 2, PlainX = 5;

    private static ScreenBuffer Cells(char ch)
    {
        var screen = new ScreenBuffer((ushort)Cols, (ushort)Rows);
        for (uint y = 0; y < Rows; y++)
            for (uint x = 0; x < Cols; x++) screen.SetChar(x, y, new TScreenChar(ch, (TColorAttr)0x1E));
        return screen;
    }

    // The classic caret against the same cell without it: a block swaps ink and paper of the whole cell, a line changes
    // rows at the bottom only.
    private static Shape Classify(byte[] rgba, int width, int cw, int ch, out int rows)
    {
        rows = 0;
        int changedRows = 0, firstRow = -1, changed = 0;
        for (int y = 0; y < ch; y++)
        {
            bool any = false;
            for (int x = 0; x < cw; x++)
                if (At(CaretX, x, y) != At(PlainX, x, y)) { changed++; any = true; }
            if (!any) continue;
            changedRows++;
            if (firstRow < 0) firstRow = y;
        }
        if (changed == 0) return Shape.None;
        rows = changedRows;
        if (changedRows == ch && changed == cw * ch) return Shape.Block;
        Assert.Equal(ch - changedRows, firstRow); // one bar that ends at the bottom of the cell
        return Shape.Line;

        uint At(int column, int x, int y) => BitConverter.ToUInt32(rgba, (y * width + column * cw + x) * 4) & 0xFFFFFF;
    }

    private static readonly (ushort Type, Shape Shape)[] Requests =
        [(0, Shape.None), (CursorShape.Line, Shape.Line), (0x0C0D, Shape.Line), (0x0607, Shape.Line), (100, Shape.Block), (0, Shape.None)];

    // Fonts: the default outline font and bitmap fonts with square, narrow and unevenly scaled cells.
    private static IEnumerable<(string Name, SdlBaseFontOptions? Font, float Density)> Fonts(string root)
    {
        yield return ("outline", null, 1f);
        yield return ("outline", null, 2f);
        foreach ((int w, int h, int b, (int, int)? scale, float density) in new (int, int, int, (int, int)?, float)[]
                     { (8, 16, 13, null, 1f), (8, 8, 7, null, 1f), (8, 10, 8, (2, 3), 1f), (6, 6, 5, null, 2f) })
        {
            string path = Path.Combine(root, $"caret{w}x{h}.tvf");
            File.WriteAllBytes(path, PixelFontFixture.Of(w, h, b).TvfBytes());
            yield return ($"tvf {w}x{h} {scale}", new SdlBaseFontOptions(path, 20, scale), density);
        }
    }

    private void Check(string what, ushort type, Shape expected, byte[] rgba, int width, int cw, int ch)
    {
        Shape shape = Classify(rgba, width, cw, ch, out int rows);
        output.WriteLine($"{what} cell {cw}x{ch}: type {type:X4} is {shape}, {rows} rows");
        Assert.True(expected == shape, $"{what}: type {type:X4} is drawn as {shape}, not {expected}");
        if (shape == Shape.Line) Assert.InRange(rows, 1, Math.Max(2, ch / 4));
    }

    // A driver without a window takes the value core sent through the same call as an attached one.
    private static ushort Sent(IDriver driver, ushort type)
    {
        driver.SetCursorType(type);
        return CursorShape.Normalize(driver.GetCursorType());
    }

    [NativeGpuFact]
    public void Gpu_frames_show_the_requested_caret()
    {
        using var files = new ThemeTestFiles();
        foreach ((string name, SdlBaseFontOptions? font, float density) in Fonts(files.Root))
            foreach (bool cpu in font == null && density == 1f ? new[] { false, true } : [false])
        {
            SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            IntPtr window = SDL3.SDL.CreateWindow("TSV R3d caret", 640, 400, SDL3.SDL.WindowFlags.Hidden);
            Assert.True(window != IntPtr.Zero, SDL3.SDL.GetError());
            SDLGpuRenderer r = font == null ? new(window, SDLGpuOptions.FromEnvironment()) { SimulatePipelineFailureForTesting = cpu }
                : new(window, SDLGpuOptions.FromEnvironment(), font, FontFitMode.Condense);
            try
            {
                r.Initialize();
                Assert.Equal(!cpu, r.ShaderPipelineActive);
                if (density != 1f) r.RequestPixelDensity(density);
                foreach ((ushort type, Shape shape) in Requests)
                {
                    r.SetCursor(CaretX, 0, Sent(new SDLGpuDriver(), type));
                    GpuFrameCapture frame = Capture(r, Cells('n'));
                    Check($"{frame.Backend}{(cpu ? " (CPU fallback)" : "")} {name} {density}x", type, shape, frame.Rgba, frame.Width, r.CellWidth, r.CellHeight);
                }
            }
            finally
            {
                r.Dispose();
                SDL3.SDL.DestroyWindow(window);
                SDL3.SDL.Quit();
            }
        }
    }

    private static GpuFrameCapture Capture(SDLGpuRenderer r, ScreenBuffer screen)
    {
        Task<GpuFrameCapture> pending = r.RequestCaptureForTesting((uint)(r.CellWidth * Cols), (uint)(r.CellHeight * Rows), TimeSpan.FromSeconds(10));
        r.Render(screen, 0, 0, Cols, Rows);
        Assert.True(r.Completes(pending), "capture timed out");
        return pending.Result.Width != r.CellWidth * Cols ? Capture(r, screen) : pending.Result;
    }

    [NativeGpuFact]
    public void Classic_sdl_frames_show_the_requested_caret()
    {
        using var files = new ThemeTestFiles();
        foreach ((string name, SdlBaseFontOptions? font, float density) in Fonts(files.Root))
        {
            SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            IntPtr window = SDL3.SDL.CreateWindow("TSV R3d classic caret", 640, 400, SDL3.SDL.WindowFlags.Hidden);
            IntPtr handle = SDL3.SDL.CreateRenderer(window, null);
            Assert.True(handle != IntPtr.Zero, SDL3.SDL.GetError());
            SDLRenderer r = font == null ? new(handle, null, 16, FontFitMode.Condense, density) : new(handle, font, FontFitMode.Condense, density);
            try
            {
                foreach ((ushort type, Shape shape) in Requests)
                {
                    r.SetCursor(CaretX, 0, Sent(new SDLDriver(), type));
                    (int Width, byte[] Rgba)? read = null;
                    r.BeforePresentForTesting = h => read = ReadBack(h);
                    r.Render(Cells('n'), 0, 0, Cols, Rows);
                    Check($"classic-{SDL3.SDL.GetRendererName(handle)} {name} {density}x", type, shape, read!.Value.Rgba, read.Value.Width, r.CellWidth, r.CellHeight);
                }
            }
            finally
            {
                r.Dispose();
                SDL3.SDL.DestroyRenderer(handle);
                SDL3.SDL.DestroyWindow(window);
                SDL3.SDL.Quit();
            }
        }
    }

    private static (int, byte[]) ReadBack(IntPtr handle)
    {
        IntPtr surface = SDL3.SDL.RenderReadPixels(handle, null);
        IntPtr converted = SDL3.SDL.ConvertSurface(surface, SDL3.SDL.PixelFormat.ABGR8888);
        SDL3.SDL.DestroySurface(surface);
        var s = Marshal.PtrToStructure<SDL3.SDL.Surface>(converted);
        var rgba = new byte[s.Width * s.Height * 4];
        for (int y = 0; y < s.Height; y++) Marshal.Copy(s.Pixels + y * s.Pitch, rgba, y * s.Width * 4, s.Width * 4);
        SDL3.SDL.DestroySurface(converted);
        return (s.Width, rgba);
    }

    // Styled: a bar at the left edge or a tint over the cell in a text field; the theme changes while the caret stays.
    [NativeGpuFact]
    public void Styled_fields_and_editors_show_both_carets_in_every_theme()
    {
        using var session = NativeThemeSession.Open();
        using var scene = new VisualClosureE6bScene();
        foreach (string kind in new[] { "input", "editor", "code" })
        {
            scene.Show(Window(kind, out TView view));
            view.Select();
            scene.App.Redraw();
            foreach (string id in new[] { "modern-light", "modern-dark", "fixture-bevel" })
            {
                StyledTheme theme = ExtensionViewsR3cScene.Theme(id);
                var pictures = new Dictionary<string, byte[]>();
                foreach (string mode in new[] { "none", "insert", "overwrite" })
                {
                    view.SetState(Views.sfCursorVis, mode != "none");
                    view.SetState(Views.sfCursorIns, mode == "overwrite");
                    GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, scene.Caret(), theme, scene.Capture());
                    Assert.True(frame.Styled);
                    pictures[mode] = CellAt(frame, session.Renderer, view);
                    if (Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR") is { Length: > 0 } directory)
                        Unicode.UnicodeTestText.SavePng(Path.Combine(Directory.CreateDirectory(directory).FullName,
                            $"{frame.Backend}-r3d-caret-{kind}-{id}-{mode}.png"), frame.Width, frame.Height, frame.Rgba);
                }
                int cw = session.Renderer.CellWidth, ch = session.Renderer.CellHeight;
                (int Count, int LastColumn) bar = Changed(pictures["none"], pictures["insert"], cw, ch), block = Changed(pictures["none"], pictures["overwrite"], cw, ch);
                output.WriteLine($"{kind} {id}: insert {bar}, overwrite {block} of {cw}x{ch}");
                Assert.InRange(bar.Count, ch / 3, ch * 3);
                Assert.True(bar.LastColumn <= 2);
                Assert.True(block.Count > cw * ch / 2 && block.LastColumn >= cw - 2);
            }
        }

        static byte[] CellAt(GpuFrameCapture frame, SDLGpuRenderer r, TView view)
        {
            TPoint p = view.MakeGlobal(view.cursor);
            var cell = new byte[r.CellWidth * r.CellHeight * 4];
            for (int y = 0; y < r.CellHeight; y++)
                Array.Copy(frame.Rgba, ((p.y * r.CellHeight + y) * frame.Width + p.x * r.CellWidth) * 4, cell, y * r.CellWidth * 4, r.CellWidth * 4);
            return cell;
        }

        static (int, int) Changed(byte[] a, byte[] b, int cw, int ch)
        {
            int count = 0, last = -1;
            for (int i = 0; i < cw * ch; i++)
                if (BitConverter.ToUInt32(a, i * 4) != BitConverter.ToUInt32(b, i * 4)) { count++; last = Math.Max(last, i % cw); }
            return (count, last);
        }
    }

    // R3c-7: an RGB colour of the application inside styled source text is drawn as it is.
    [NativeGpuFact]
    public void An_explicit_ink_in_styled_source_text_is_not_recoloured()
    {
        using var session = NativeThemeSession.Open();
        using var scene = new VisualClosureE6bScene();
        scene.Show(ExtensionViewsR3cScene.Code(out _));
        scene.Settle();
        SemanticSnapshot snapshot = scene.Capture();
        CellRect text = snapshot.Nodes.ToArray().Single(n => n.Role == SemanticRole.CodeText).Bounds;
        TScreenChar cell = scene.Screen.GetChar((uint)text.X + 4, (uint)text.Y);
        cell.Character = '\u2588'; // a full block: the ink alone
        cell.SetPackedRgb(TScreenCellRgb(0xC0, 0x20, 0x90), 0);
        scene.Screen.SetChar((uint)text.X + 4, (uint)text.Y, cell);
        GpuFrameCapture frame = ControlsE6aNativeCaptureTests.Capture(session, scene.Screen, (-1, -1, 0), StyledTheme.Light, snapshot);
        int cw = session.Renderer.CellWidth, ch = session.Renderer.CellHeight;
        int at = ((text.Y * ch + ch / 2) * frame.Width + (text.X + 4) * cw + cw / 2) * 4;
        Assert.Equal((0xC0, 0x20, 0x90), (frame.Rgba[at], frame.Rgba[at + 1], frame.Rgba[at + 2]));
    }

    private static uint TScreenCellRgb(byte r, byte g, byte b) => TScreenChar.RgbPresent | (uint)r << 16 | (uint)g << 8 | b;
}
