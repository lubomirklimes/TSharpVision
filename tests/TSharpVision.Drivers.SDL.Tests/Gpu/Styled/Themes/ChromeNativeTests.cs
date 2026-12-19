using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.TitleBandMeasurement;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2a window chrome on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>;
/// <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>): the <see cref="ChromeScene"/> desktop (editor with both bars,
/// vertical-only and horizontal-only windows, a dialog with a selected list) in classic and every built-in plus the ACME
/// external theme, at density 1 and 2, editor active and dialog active. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e2a-{state}-{theme}-{density}x.png</c> and zoomed crops <c>…-crop-{title|corner|list}.png</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ChromeNativeTests
{
    private readonly ITestOutputHelper _output;
    public ChromeNativeTests(ITestOutputHelper output) => _output = output;

    internal static IEnumerable<(string Name, StyledTheme? Theme)> MatrixThemes()
    {
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes"));
        yield return ("classic", null);
        foreach (string id in PackagedThemes.AllIds) yield return (id, PackagedThemes.Get(id));
        yield return ("acme-example", catalog.Find("acme-example")!.Theme!);
    }

    internal static GpuFrameCapture Capture(NativeThemeSession session, ChromeScene scene, StyledTheme? theme)
    {
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < cols; x++) cells.SetChar(x, y, scene.Screen.GetChar(x, y));
        (int cx, int cy, ushort ct) = scene.Caret();
        r.SetCursor(cx, cy, ct);
        r.StyledEnabled = theme != null;
        if (theme != null)
        {
            r.StyledTheme = theme;
            r.SceneFrame = scene.Capture();
        }
        return session.CaptureCells(cells, cols, rows);
    }

    [NativeGpuFact]
    public void Chrome_matrix_is_captured_for_every_theme_state_and_density()
    {
        using var scene = new ChromeScene().Populate();
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f)
            {
                r.RequestPixelDensity(density);
                Capture(session, scene, null);
            }
            foreach (string state in new[] { "editor", "dialog" })
            {
                if (state == "dialog") scene.ActivateThemes();
                foreach ((string name, StyledTheme? theme) in MatrixThemes())
                {
                    GpuFrameCapture cap = Capture(session, scene, theme);
                    Assert.Equal(theme != null, cap.Styled);
                    Save(cap, r, scene, $"{state}-{name}-{density:0}x");
                }
            }
            // Leave the editor active for the next density.
            scene.Editor.Select();
            scene.App.Redraw();
        }
    }

    /// <summary>
    /// Switching themes with the editor, its bars and the dialog list open: every theme reproduces its own pixels after a
    /// full cycle, classic stays byte-identical, and the cells, scroll values, list position and focus never change.
    /// </summary>
    [NativeGpuFact]
    public void Switching_themes_with_windows_and_scroll_bars_open_keeps_cells_state_and_pixels()
    {
        using var scene = new ChromeScene().Populate();
        using var session = NativeThemeSession.Open();
        int v = scene.Editor.editor!.vScrollBar!.value, n = scene.NotesBar.value, h = scene.LogBar.value, item = scene.ThemeList.focused;
        TView? current = scene.App.DeskTop!.current;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        var cellsBefore = new TScreenChar[cols * rows];
        for (uint y = 0; y < rows; y++) for (uint x = 0; x < cols; x++) cellsBefore[y * cols + x] = scene.Screen.GetChar(x, y);

        (string Name, StyledTheme? Theme)[] themes = MatrixThemes().ToArray();
        var first = new Dictionary<string, byte[]>();
        foreach ((string name, StyledTheme? theme) in themes) first[name] = Capture(session, scene, theme).Rgba;
        foreach ((string name, StyledTheme? theme) in themes.Reverse())
            Assert.True(first[name].AsSpan().SequenceEqual(Capture(session, scene, theme).Rgba), $"{name} differs after the cycle");

        for (uint y = 0; y < rows; y++) for (uint x = 0; x < cols; x++) Assert.Equal(cellsBefore[y * cols + x], scene.Screen.GetChar(x, y));
        Assert.Equal(v, scene.Editor.editor!.vScrollBar!.value);
        Assert.Equal(n, scene.NotesBar.value);
        Assert.Equal(h, scene.LogBar.value);
        Assert.Equal(item, scene.ThemeList.focused);
        Assert.Same(current, scene.App.DeskTop!.current);
        session.Renderer.StyledEnabled = false;
    }

    private void Save(GpuFrameCapture c, SDLGpuRenderer r, ChromeScene scene, string name)
    {
        _output.WriteLine($"{name}: backend={c.Backend} styled={c.Styled} {c.Width}x{c.Height}");
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{c.Backend}-e2a-{name}.png"), c.Width, c.Height, c.Rgba);
        int cw = r.CellWidth, ch = r.CellHeight;
        TPoint e = scene.Editor.Origin();
        TPoint l = scene.ThemeList.Origin();
        var crops = new (string Crop, int X, int Y, int W, int H)[]
        {
            // Editor title row: both gadgets with a cell of context (left 9 cells and right 9 cells, joined).
            ("title-left", e.x - 1, e.y - 1, 10, 3),
            ("title-right", e.x + scene.Editor.size.x - 9, e.y - 1, 10, 3),
            // Bottom-right corner where frame, both bars and the grow handle meet.
            ("corner", e.x + scene.Editor.size.x - 8, e.y + scene.Editor.size.y - 5, 9, 6),
            // The dialog list with its bar: all four edges.
            ("list", l.x - 1, l.y - 2, scene.ThemeList.size.x + 4, scene.ThemeList.size.y + 3),
        };
        foreach ((string crop, int x, int y, int w, int h) in crops)
        {
            int pw = w * cw, ph = h * ch;
            byte[] px = Crop(c, x * cw, y * ch, pw, ph);
            int zoom = c.Width > 2000 ? 2 : 3;
            SavePng(Path.Combine(dir, $"{c.Backend}-e2a-{name}-crop-{crop}.png"), pw * zoom, ph * zoom, Zoom(px, pw, ph, zoom));
        }
    }

    /// <summary>Nearest-neighbour enlargement (crops only; the full captures are saved at 1:1).</summary>
    internal static byte[] Zoom(byte[] rgba, int w, int h, int k)
    {
        var o = new byte[w * k * h * k * 4];
        for (int y = 0; y < h * k; y++)
            for (int x = 0; x < w * k; x++)
                Array.Copy(rgba, ((y / k) * w + x / k) * 4, o, (y * w * k + x) * 4, 4);
        return o;
    }
}
