using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.TitleBandMeasurement;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2 title band versus selected list row, measured in real GPU captures at density 1 and 2 (opt-in
/// <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>). The TV20d dialog scene
/// with the font list focused: the dialog's title is active, the "Recent files" window's title inactive, the list's
/// current row carries the accent. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save the paired crops
/// <c>{backend}-e2-title-vs-row-{theme}-{density}x-{active|inactive}.png</c> and <c>title-band-measurements.txt</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class TitleBandNativeTests
{
    private readonly ITestOutputHelper _output;
    public TitleBandNativeTests(ITestOutputHelper output) => _output = output;

    internal sealed record Measured(string Theme, float Density, int CellWidth, int CellHeight, Band ActiveFill, Band ActiveInk,
        Band InactiveFill, Band InactiveInk, Band RowFill, Band RowInk, int LineHeight, int Baseline, float PointSize,
        int TitleLineHeight, int TitleBaseline, float TitlePointSize)
    {
        public override string ToString() =>
            $"{Theme} @{Density:0}x cell {CellWidth}x{CellHeight}: title(active) fill {ActiveFill}, ink {ActiveInk}; " +
            $"title(inactive) fill {InactiveFill}, ink {InactiveInk}; selected row fill {RowFill}, ink {RowInk}; " +
            $"ui font {PointSize:0.#}pt line {LineHeight} baseline {Baseline}; title font {TitlePointSize:0.#}pt line {TitleLineHeight} baseline {TitleBaseline}";
    }

    internal static IEnumerable<(string Name, StyledTheme Theme)> Themes()
    {
        StyledThemeCatalog catalog = StyledThemeCatalog.Discover(PackagedThemes.Directory);
        yield return ("modern-light", StyledTheme.Light);
        yield return ("fixture-brand", catalog.Find("fixture-brand")!.Theme!);
        foreach (string id in PackagedThemes.AllIds)
            if (id is not ("modern-light" or "modern-dark")) yield return (id, PackagedThemes.Get(id));
    }

    [NativeGpuFact]
    public void Title_band_and_selected_row_are_measured_at_density_1_and_2()
    {
        // 96x33 keeps the 2x capture under the 16 MiB capture limit; the dialog and the "Recent files" window fit.
        using var scene = new ModernDialogScene(96, 33).Populate();
        scene.Dialog.SetCurrent(scene.Fonts, TView.selectMode.normalSelect);
        scene.App.Redraw();
        var results = new List<Measured>();
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f)
            {
                r.RequestPixelDensity(density);
                session.Capture(scene, styled: false);   // applies the density
            }
            foreach ((string name, StyledTheme theme) in Themes())
            {
                r.StyledEnabled = true;
                r.StyledTheme = theme;
                GpuFrameCapture cap = session.Capture(scene, styled: true);
                Assert.True(cap.Styled, r.StyledUnavailableReason ?? "not styled");
                Measured m = Measure(cap, r, scene, name, theme, density);
                results.Add(m);
                _output.WriteLine(m.ToString());
                SaveCrops(cap, r, scene, name, density);

                // Invariants for every theme: one cell row, nothing outside the title row and the list row.
                int ch = r.CellHeight;
                int titleY = scene.Dialog.Origin().y * ch, rowY = (scene.Fonts.Origin().y) * ch;
                Assert.InRange(m.ActiveFill.Top, titleY, titleY + ch);
                Assert.InRange(m.ActiveFill.Bottom, titleY, titleY + ch);
                Assert.InRange(m.RowFill.Top, rowY, rowY + ch);
                Assert.InRange(m.RowFill.Bottom, rowY, rowY + ch);
                Assert.False(m.ActiveInk.IsEmpty, $"{name}: no title ink");
                Assert.InRange(m.ActiveInk.Top, titleY, titleY + ch);
                Assert.InRange(m.ActiveInk.Bottom, titleY, titleY + ch);
            }
        }
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            File.AppendAllLines(Path.Combine(dir, "title-band-measurements.txt"),
                results.Select(m => $"{Environment.GetEnvironmentVariable("TSHARPVISION_SDLGPU_BACKEND") ?? "default"}: {m}"));
        }
    }

    internal static Measured Measure(GpuFrameCapture c, SDLGpuRenderer r, ModernDialogScene scene, string name, StyledTheme t, float density)
    {
        int cw = r.CellWidth, ch = r.CellHeight;
        // Title fill: rows where >= 50 % of the columns between the window buttons are the title surface (the caption
        // is a minority). A striped band (lines) has no such rows: then the caption's plate is measured, in a strip of
        // +-2 cells around the window's centre (always inside the centred caption and its plate), at >= 30 %.
        // Ink: rows inside the fill band with a pixel of the caption colour, in that centre strip.
        (Band Fill, Band Ink) Title(TView win, uint surface, uint ink)
        {
            TPoint o = win.Origin();
            int cx = o.x + win.size.x / 2, y = o.y * ch;
            int x0 = (cx - 2) * cw, x1 = (cx + 2) * cw;
            Band fill = FillBand(c, (o.x + 6) * cw, (o.x + win.size.x - 6) * cw, y, y + ch, surface);
            if (fill.Height < ch / 4) fill = FillBand(c, x0, x1, y, y + ch, surface, minFraction: 0.3);
            Band inkBand = fill.IsEmpty ? default : InkBand(c, x0, x1, fill.Top, fill.Bottom, ink);
            return (fill, inkBand);
        }
        (Band activeFill, Band activeInk) = Title(scene.Dialog, t.TitleActive, t.TitleText);
        (Band inactiveFill, Band inactiveInk) = Title(scene.Recent, t.TitleInactive, t.TitleTextInactive);

        TPoint l = scene.Fonts.Origin();
        int lx0 = (l.x + 1) * cw, lx1 = (l.x + scene.Fonts.size.x - 1) * cw, ly = l.y * ch;
        Band rowFill = FillBand(c, lx0, lx1, ly, ly + ch, t.Accent);
        Band rowInk = rowFill.IsEmpty ? default : InkBand(c, lx0, lx1, rowFill.Top, rowFill.Bottom, t.OnAccent);

        TSharpVision.Drivers.SDL.Rendering.Fonts.SdlUiTextRasterizer? ui = r.UiTextForTesting;
        return new Measured(name, density, cw, ch, activeFill, activeInk, inactiveFill, inactiveInk, rowFill, rowInk,
            ui?.TextLineHeight ?? 0, ui?.TextBaseline ?? 0, ui?.PointSize ?? 0,
            ui?.TitleLineHeight ?? 0, ui?.TitleBaseline ?? 0, ui?.TitlePointSize ?? 0);
    }

    private void SaveCrops(GpuFrameCapture c, SDLGpuRenderer r, ModernDialogScene scene, string name, float density)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        int cw = r.CellWidth, ch = r.CellHeight;
        // 24 cells wide, three rows high (the band row with one row of context above and below), same pixels as drawn.
        int w = 24 * cw, h = 3 * ch;
        TPoint l = scene.Fonts.Origin();
        byte[] row = Crop(c, l.x * cw, (l.y - 1) * ch, w, h);
        foreach ((string state, TView win) in new (string, TView)[] { ("active", scene.Dialog), ("inactive", scene.Recent) })
        {
            TPoint o = win.Origin();
            int cx = o.x + win.size.x / 2 - 12;
            byte[] title = Crop(c, cx * cw, (o.y - 1) * ch, w, h);
            byte[] pair = SideBySide(title, row, w, h, out int pw);
            SavePng(Path.Combine(dir, $"{c.Backend}-e2-title-vs-row-{name}-{density:0}x-{state}.png"), pw, h, pair);
        }
    }
}

internal static class ViewOrigin
{
    /// <summary>The view's top-left cell in screen coordinates.</summary>
    public static TPoint Origin(this TView v) => v.MakeGlobal(new TPoint(0, 0));
}

/// <summary>TV20e-2: one hidden-window renderer for native theme captures (shared by the TV20e-2 native tests).</summary>
internal sealed class NativeThemeSession : IDisposable
{
    public IntPtr Window;
    public SDLGpuRenderer Renderer = null!;

    public static NativeThemeSession Open()
    {
        SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
        Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
        var s = new NativeThemeSession();
        s.Window = SDL3.SDL.CreateWindow("TSV TV20e-2 native test", 640, 400, SDL3.SDL.WindowFlags.Hidden);
        Assert.True(s.Window != IntPtr.Zero, SDL3.SDL.GetError());
        s.Renderer = new SDLGpuRenderer(s.Window, SDLGpuOptions.FromEnvironment());
        s.Renderer.Initialize();
        Assert.True(s.Renderer.ShaderPipelineActive);
        s.Renderer.SetCursor(-1, -1, 0);
        return s;
    }

    /// <summary>
    /// A session that draws at <paramref name="density"/>: that of a picture it is compared with. Its own window has none of the
    /// density of the display, so on a Retina display it would draw at 1 what a driver's window shows at 2.
    /// </summary>
    public static NativeThemeSession Open(float density)
    {
        NativeThemeSession s = Open();
        s.Renderer.RequestPixelDensity(density);
        return s;
    }

    /// <summary>Renders the scene's current cells and semantic snapshot once and returns the captured frame.</summary>
    public GpuFrameCapture Capture(ModernDialogScene scene, bool styled)
    {
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
        for (uint y = 0; y < rows; y++)
            for (uint x = 0; x < cols; x++) cells.SetChar(x, y, scene.Screen.GetChar(x, y));
        (int cx, int cy, ushort ct) = scene.Caret();
        Renderer.SetCursor(cx, cy, ct);
        Renderer.StyledEnabled = styled;
        if (styled) Renderer.SceneFrame = scene.Capture();
        return CaptureCells(cells, cols, rows);
    }

    public GpuFrameCapture CaptureCells(ScreenBuffer cells, uint cols, uint rows)
    {
        Task<GpuFrameCapture> pending = Renderer.RequestGridCapture(cols, rows);
        Renderer.Render(cells, 0, 0, cols, rows);
        Assert.True(Renderer.Completes(pending), "capture timed out");
        // A density change applies when the frame is drawn: the first capture after it may have
        // been requested with the old cell size; capture again at the new size.
        if (pending.Result.Width != Renderer.CellWidth * cols)
            return CaptureCells(cells, cols, rows);
        return pending.Result;
    }

    public void Dispose()
    {
        Renderer?.Dispose();
        if (Window != IntPtr.Zero) SDL3.SDL.DestroyWindow(Window);
        SDL3.SDL.Quit();
    }
}
