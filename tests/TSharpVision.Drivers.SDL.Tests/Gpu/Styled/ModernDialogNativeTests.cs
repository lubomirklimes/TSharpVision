using TSharpVision.Drivers;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled;

/// <summary>
/// TV20d on the real GPU (opt-in, <see cref="NativeGpuFactAttribute"/>; run once per backend with
/// <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>). The modern settings dialog (<see cref="ModernDialogScene"/>) is
/// rendered by the production renderer in classic, modern-light and modern-dark for several interaction states and read
/// back through the capture seam. Set <c>TSV_STYLED_CAPTURE_DIR</c> to also save the PNGs
/// (<c>{backend}-{state}-{mode}.png</c>).
/// </summary>
[Collection("SDL initialization")]
public sealed class ModernDialogNativeTests
{
    private readonly ITestOutputHelper _output;
    public ModernDialogNativeTests(ITestOutputHelper output) => _output = output;

    private sealed class Session : IDisposable
    {
        public IntPtr Window;
        public SDLGpuRenderer Renderer = null!;

        public static Session Open()
        {
            SDL3.SDL.SetHint(SDL3.SDL.Hints.QuitOnLastWindowClose, "0");
            Assert.True(SDL3.SDL.Init(SDL3.SDL.InitFlags.Video), SDL3.SDL.GetError());
            var s = new Session();
            s.Window = SDL3.SDL.CreateWindow("TSV TV20d native test", 640, 400, SDL3.SDL.WindowFlags.Hidden);
            Assert.True(s.Window != IntPtr.Zero, SDL3.SDL.GetError());
            s.Renderer = new SDLGpuRenderer(s.Window, SDLGpuOptions.FromEnvironment());
            s.Renderer.Initialize();
            Assert.True(s.Renderer.ShaderPipelineActive);
            s.Renderer.SetCursor(-1, -1, 0);
            s.Renderer.StartRenderThread();
            return s;
        }

        public GpuFrameCapture Capture(ScreenBuffer screen, uint cols, uint rows)
        {
            int cw = Renderer.CellWidth, ch = Renderer.CellHeight;
            var pending = Renderer.RequestCaptureForTesting((uint)(cw * cols), (uint)(ch * rows), TimeSpan.FromSeconds(10));
            Renderer.Render(screen, 0, 0, cols, rows);
            Assert.True(pending.Wait(TimeSpan.FromSeconds(20)), "capture timed out");
            return pending.Result;
        }

        public void Dispose()
        {
            Renderer?.Dispose();
            if (Window != IntPtr.Zero) SDL3.SDL.DestroyWindow(Window);
            SDL3.SDL.Quit();
        }
    }

    private static ScreenBuffer Copy(ScreenBuffer s)
    {
        var copy = new ScreenBuffer((ushort)s.Width, (ushort)s.Height);
        for (uint y = 0; y < s.Height; y++)
            for (uint x = 0; x < s.Width; x++) copy.SetChar(x, y, s.GetChar(x, y));
        return copy;
    }

    private void Save(GpuFrameCapture c, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        _output.WriteLine($"{name}: backend={c.Backend} format={c.NativeFormat} mode={c.Mode} styled={c.Styled} {c.Width}x{c.Height}");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"{c.Backend}-{name}.png");
        SavePng(path, c.Width, c.Height, c.Rgba);
        _output.WriteLine($"saved {path}");
    }

    private (GpuFrameCapture Classic, GpuFrameCapture Light, GpuFrameCapture Dark) CaptureAll(
        Session session, ModernDialogScene scene, string state, (int X, int Y)? hover = null)
    {
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = Copy(scene.Screen);
        (int cx, int cy, ushort ct) = scene.Caret();
        r.SetCursor(cx, cy, ct);
        SemanticSnapshot snapshot = scene.Capture();

        r.StyledEnabled = false;
        r.SetStyledHover(-1, -1);
        GpuFrameCapture classic = session.Capture(cells, cols, rows);
        Assert.False(classic.Styled);
        Save(classic, $"{state}-classic");

        r.StyledEnabled = true;
        r.SceneFrame = snapshot;
        r.SetStyledHover(hover?.X ?? -1, hover?.Y ?? -1);
        r.StyledTheme = StyledTheme.Light;
        GpuFrameCapture light = session.Capture(cells, cols, rows);
        Assert.True(light.Styled, r.StyledUnavailableReason ?? "not styled");
        Save(light, $"{state}-modern-light");
        TerminalGpuPipeline p = r.PipelineForTesting!;
        Assert.Null(p.StyledTextUnavailableReason);
        Assert.True(p.StyledTextActive);
        _output.WriteLine($"{state}: underlay={p.LastStyledUnderlayCount} overlay={p.LastStyledOverlayCount} " +
            $"text={p.LastStyledTextQuads} build={p.LastStyledBuild.TotalMicroseconds:F1}us " +
            $"atlasRuns={p.StyledTextAtlasForTesting?.Count} ui={r.UiTextForTesting?.RegularPath} {r.UiTextForTesting?.PointSize}pt");

        r.StyledTheme = StyledTheme.Dark;
        GpuFrameCapture dark = session.Capture(cells, cols, rows);
        Assert.True(dark.Styled);
        Save(dark, $"{state}-modern-dark");
        r.StyledEnabled = false;
        r.SetStyledHover(-1, -1);
        return (classic, light, dark);
    }

    [NativeGpuFact]
    public void Modern_dialog_classic_light_and_dark_captures_for_every_state()
    {
        using var scene = new ModernDialogScene().Populate();
        using var session = Session.Open();

        // 1. Default: the name field focused (styled caret), "Auto save" checked, "Light" selected.
        var a = CaptureAll(session, scene, "default");
        Assert.NotEqual(a.Classic.Rgba, a.Light.Rgba);
        Assert.NotEqual(a.Light.Rgba, a.Dark.Rgba);

        // 2. Focus on the check boxes, two checked, the second item current; "Dark" selected.
        scene.Options.value = 0b011;
        scene.Theme.value = 1;
        scene.Theme.sel = 1;
        scene.Dialog.SetCurrent(scene.Options, TView.selectMode.normalSelect);
        scene.Options.sel = 1;
        scene.App.Redraw();
        CaptureAll(session, scene, "focus-checked");

        // 3. OK pressed (its own pressed drawing), the pointer over Cancel (renderer-local hover).
        scene.Dialog.SetCurrent(scene.Name, TView.selectMode.normalSelect);
        scene.App.Redraw();
        scene.Ok.DrawState(true);
        TPoint cancel = scene.Cancel.MakeGlobal(new TPoint(4, 0));
        CaptureAll(session, scene, "pressed-hover", (cancel.x, cancel.y));
        scene.Ok.DrawState(false);

        // 4. The font list focused and scrolled: thumb moved, focused row selected.
        scene.Dialog.SetCurrent(scene.Fonts, TView.selectMode.normalSelect);
        scene.Fonts.FocusItem(7);
        scene.App.Redraw();
        CaptureAll(session, scene, "list-scroll");

        // 5. The File menu open over the windows.
        scene.Dialog.SetCurrent(scene.Name, TView.selectMode.normalSelect);
        scene.OpenFileMenu();
        CaptureAll(session, scene, "menu");
    }

    // ── TV20d-1: polish captures and rendered-pixel checks ───────────────────────────────────────────────────────────

    private static (byte R, byte G, byte B) Pixel(GpuFrameCapture c, int x, int y)
    {
        int i = (y * c.Width + x) * 4;
        return (c.Rgba[i], c.Rgba[i + 1], c.Rgba[i + 2]);
    }

    private static int Distance((byte R, byte G, byte B) p, uint rgba) =>
        Math.Abs(p.R - (int)(rgba >> 24)) + Math.Abs(p.G - (int)((rgba >> 16) & 0xFF)) + Math.Abs(p.B - (int)((rgba >> 8) & 0xFF));

    /// <summary>The closest pixel to <paramref name="rgba"/> in a cell rectangle (sum of channel differences).</summary>
    private static int Closest(GpuFrameCapture c, int cw, int ch, CellRect cells, uint rgba)
    {
        int best = int.MaxValue;
        for (int y = cells.Y * ch; y < cells.Bottom * ch; y++)
            for (int x = cells.X * cw; x < cells.Right * cw; x++) best = Math.Min(best, Distance(Pixel(c, x, y), rgba));
        return best;
    }

    [NativeGpuFact]
    public void Polish_captures_inactive_titles_bars_and_states_in_classic_light_and_dark()
    {
        using var scene = new ModernDialogScene().Populate();
        using var session = Session.Open();
        int cw = session.Renderer.CellWidth, ch = session.Renderer.CellHeight;
        TPoint notes = scene.Notes.MakeGlobal(new TPoint(0, 0));
        var notesTitle = new CellRect(notes.x + 3, notes.y, scene.Notes.size.x - 6, 1);
        TPoint dialog = scene.Dialog.MakeGlobal(new TPoint(0, 0));
        var dialogTitle = new CellRect(dialog.x + 3, dialog.y, scene.Dialog.size.x - 6, 1);

        // 1. Normal dialog over two overlapping inactive windows: inactive titles readable (rendered pixels reach the
        //    inactive token), the active title reaches the active token.
        var a = CaptureAll(session, scene, "p1-dialog-inactive-titles");
        foreach ((GpuFrameCapture cap, StyledTheme t) in new[] { (a.Light, StyledTheme.Light), (a.Dark, StyledTheme.Dark) })
        {
            Assert.True(Closest(cap, cw, ch, notesTitle, t.TitleTextInactive) <= 24, $"{t.Id}: inactive title colour not rendered");
            Assert.True(Closest(cap, cw, ch, dialogTitle, t.TitleText) <= 24, $"{t.Id}: active title colour not rendered");
            // The strip under the inactive title really is the inactive strip (sample left of the centred text).
            Assert.True(Distance(Pixel(cap, (notes.x + 4) * cw, notes.y * ch + ch * 2 / 3), t.TitleInactive) <= 6);
        }

        // 2. Menu open over the windows (File title current) with the pointer over a status item.
        scene.OpenFileMenu();
        SemanticSnapshot snap = scene.Capture();
        SemanticNode statusNode = snap.Nodes.ToArray().First(n => n.Role == SemanticRole.StatusLine);
        CellRect f1Item = snap.PartsOf(statusNode)[0].Bounds;
        TPoint f1 = new(f1Item.X + 1, f1Item.Y);
        var m = CaptureAll(session, scene, "p2-menu-open-status-hover", (f1.x, f1.y));
        foreach ((GpuFrameCapture cap, StyledTheme t) in new[] { (m.Light, StyledTheme.Light), (m.Dark, StyledTheme.Dark) })
        {
            TMenuItem file = scene.App.MenuBar!.Menu!.Items!;
            TRect fr = scene.App.MenuBar.GetItemRect(file);
            Assert.True(Distance(Pixel(cap, fr.a.x * cw + 4, ch / 2), t.BarOpen) <= 4, $"{t.Id}: open title fill");
            Assert.True(Distance(Pixel(cap, f1Item.X * cw + 4, f1.y * ch + ch / 2), t.BarHover) <= 4, $"{t.Id}: status hover fill");
            Assert.True(Closest(cap, cw, ch, f1Item, t.BarHotkey) <= 30, $"{t.Id}: status key colour");
            Assert.True(Closest(cap, cw, ch, new CellRect(fr.a.x, 0, fr.b.x - fr.a.x, 1), t.BarText) <= 30, $"{t.Id}: open title text visible");
        }
        if (scene.OpenMenu != null)
        {
            scene.App.Remove(scene.OpenMenu);
            scene.OpenMenu.Dispose();
            scene.OpenMenu = null;
        }
        if (scene.App.MenuBar is OpenMenuBar bar) bar.Show(null);
        scene.App.Redraw();

        // 3. Focused list: current row (accent) and a hovered row; then the same list unfocused (neutral selection).
        scene.Dialog.SetCurrent(scene.Fonts, TView.selectMode.normalSelect);
        scene.Fonts.FocusItem(4);
        scene.App.Redraw();
        TPoint row = scene.Fonts.MakeGlobal(new TPoint(20, 2 - scene.Fonts.topItem));   // "DejaVu Sans Mono", not current
        var l = CaptureAll(session, scene, "p3-list-focused-hover", (row.x, row.y));
        foreach ((GpuFrameCapture cap, StyledTheme t) in new[] { (l.Light, StyledTheme.Light), (l.Dark, StyledTheme.Dark) })
        {
            TPoint current = scene.Fonts.MakeGlobal(new TPoint(30, 4 - scene.Fonts.topItem));
            Assert.True(Distance(Pixel(cap, current.x * cw + cw / 2, current.y * ch + ch / 2), t.Accent) <= 4, $"{t.Id}: current row");
            Assert.True(Distance(Pixel(cap, row.x * cw + cw / 2 + 120, row.y * ch + ch / 2), t.ListHover) <= 4, $"{t.Id}: hovered row");
        }
        scene.Dialog.SetCurrent(scene.Name, TView.selectMode.normalSelect);
        scene.App.Redraw();
        CaptureAll(session, scene, "p4-list-unfocused-selected");

        // 4. Buttons: hover alone, then pressed under the pointer (OK), with focus on the name field.
        TPoint cancel = scene.Cancel.MakeGlobal(new TPoint(4, 0));
        CaptureAll(session, scene, "p5-button-hover", (cancel.x, cancel.y));
        scene.Ok.DrawState(true);
        TPoint ok = scene.Ok.MakeGlobal(new TPoint(4, 0));
        CaptureAll(session, scene, "p6-button-pressed", (ok.x, ok.y));
        scene.Ok.DrawState(false);
    }

    [NativeGpuFact]
    public void Theme_switch_and_density_change_rebuild_the_text_path_without_stale_resources()
    {
        // 96x33: the dialog fits, and the 2x capture stays under the 16 MiB capture limit.
        using var scene = new ModernDialogScene(96, 33).Populate();
        using var session = Session.Open();
        SDLGpuRenderer r = session.Renderer;
        uint cols = scene.Screen.Width, rows = scene.Screen.Height;
        ScreenBuffer cells = Copy(scene.Screen);
        r.StyledEnabled = true;
        r.SceneFrame = scene.Capture();
        r.StyledTheme = StyledTheme.Light;
        GpuFrameCapture light = session.Capture(cells, cols, rows);
        StyledTextAtlas atlas1 = r.PipelineForTesting!.StyledTextAtlasForTesting!;
        long rasterized1 = atlas1.Rasterized;
        float pt1 = r.UiTextForTesting!.PointSize;

        // Theme switch: a new projection, the same atlas, no run rasterised again; a different frame.
        r.StyledTheme = StyledTheme.Dark;
        GpuFrameCapture dark = session.Capture(cells, cols, rows);
        Assert.True(dark.Styled);
        Assert.Same(atlas1, r.PipelineForTesting!.StyledTextAtlasForTesting);
        Assert.Equal(rasterized1, atlas1.Rasterized);
        Assert.NotEqual(light.Rgba, dark.Rgba);

        // Density 2x: the pipeline (with its atlas) and the UI fonts are rebuilt at the new size; the frame is styled.
        SdlCellMetrics next = r.RequestPixelDensity(2f);
        var pending = r.RequestCaptureForTesting((uint)(next.PixelWidth * cols), (uint)(next.PixelHeight * rows), TimeSpan.FromSeconds(10));
        r.Render(cells, 0, 0, cols, rows);
        Assert.True(pending.Wait(TimeSpan.FromSeconds(20)));
        GpuFrameCapture twice = pending.Result;
        Save(twice, "default-modern-dark-2x");
        Assert.True(twice.Styled);
        TerminalGpuPipeline p2 = r.PipelineForTesting!;
        Assert.NotSame(atlas1, p2.StyledTextAtlasForTesting);
        Assert.True(p2.StyledTextActive);
        Assert.True(r.UiTextForTesting!.PointSize > pt1 * 1.5f, $"{r.UiTextForTesting.PointSize} vs {pt1}");
        Assert.True(p2.LastStyledTextQuads > 20);
    }

    [NativeGpuFact]
    public void Text_path_failure_keeps_styled_frames_with_cell_text_and_says_so_once()
    {
        using var scene = new ModernDialogScene().Populate();
        var previous = Console.Error;
        using var stderr = new StringWriter();
        Console.SetError(stderr);
        TerminalGpuPipeline.SimulateStyledTextFailureForTesting = true;
        try
        {
            using var session = Session.Open();
            SDLGpuRenderer r = session.Renderer;
            uint cols = scene.Screen.Width, rows = scene.Screen.Height;
            ScreenBuffer cells = Copy(scene.Screen);
            r.StyledEnabled = true;
            r.SceneFrame = scene.Capture();
            GpuFrameCapture first = session.Capture(cells, cols, rows);
            GpuFrameCapture second = session.Capture(cells, cols, rows);
            Assert.True(first.Styled && second.Styled);
            TerminalGpuPipeline p = r.PipelineForTesting!;
            Assert.NotNull(p.StyledTextUnavailableReason);
            Assert.False(p.StyledTextActive);
            Assert.Equal(0, p.LastStyledTextQuads);
            // The whole frame uses the TV20c-2 policy: a label's cells keep their glyphs (GlyphOnly), never blank.
            TPoint label = scene.Dialog.MakeGlobal(new TPoint(4, 2));
            Assert.Equal(CellTreatmentMask.GlyphOnly, p.LastStyledMaskForTesting[label.y * (int)cols + label.x]);
            Save(first, "text-fallback-modern-light");
        }
        finally
        {
            TerminalGpuPipeline.SimulateStyledTextFailureForTesting = false;
            Console.SetError(previous);
        }
        string log = stderr.ToString();
        int idx = log.IndexOf("Styled UI text unavailable", StringComparison.Ordinal);
        Assert.True(idx >= 0, log);
        Assert.Equal(-1, log.IndexOf("Styled UI text unavailable", idx + 1, StringComparison.Ordinal));
    }
}
