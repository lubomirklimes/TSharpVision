using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Gpu.Styled.StyledSceneProjection;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.TitleBandMeasurement;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-3b on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>):
/// the <see cref="ChromeScene"/> desktop with its three windows opted in to minimization (overlapping editor, notes, log;
/// the theme dialog with its list stays non-minimizable) in classic, every built-in (macOS Light / Dark included) and the
/// shipped external themes and fixtures, at density 1 and 2, in four states: minimizable editor active, editor zoomed,
/// non-minimizable dialog active, and the editor's minimize gadget hovered. Each capture checks that the pixels under the
/// clickable box of every gadget are the drawn gadget (click-box / visual agreement). Classic is also compared with the same
/// scene without <c>wfMinimize</c>: every differing pixel lies in the minimizable windows' title rows (the intended chrome).
/// Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e3b-{state}-{theme}-{density}x.png</c> and title crops.
/// </summary>
[Collection("SDL initialization")]
public sealed class MinimizeChromeNativeTests
{
    private readonly ITestOutputHelper _output;
    public MinimizeChromeNativeTests(ITestOutputHelper output) => _output = output;

    private static IEnumerable<(string Name, StyledTheme? Theme)> Themes()
    {
        StyledThemeCatalog c = StyledThemeCatalog.Discover(Path.Combine(StyledThemeEngineTests.RepositoryRoot(), "themes"));
        yield return ("classic", null);
        foreach (string id in PackagedThemes.AllIds) yield return (id, PackagedThemes.Get(id));
        foreach (string id in new[] { "acme-example", "win31-teal-example", "square-bevel-fixture", "scrollbar-thickness-fixture" })
            yield return (id, c.Find(id)!.Theme!);
    }

    private static void OptIn(ChromeScene scene, bool on)
    {
        foreach (TWindow w in new TWindow[] { scene.Editor, scene.Notes, scene.Log })
        {
            w.flags = on ? (byte)(w.flags | Views.wfMinimize) : (byte)(w.flags & ~Views.wfMinimize);
            w.frame!.DrawView();
        }
        scene.App.Redraw();
    }

    private static int FrameOf(SemanticSnapshot s, TWindow w)
    {
        TPoint o = w.Origin();
        for (int i = 0; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Role == SemanticRole.Frame && s.Nodes[i].Bounds.X == o.x && s.Nodes[i].Bounds.Y == o.y
                && s.Nodes[i].Bounds.Width == w.size.x) return i;
        return -1;
    }

    private static GpuFrameCapture Capture(NativeThemeSession session, ChromeScene scene, StyledTheme? theme, SemanticSnapshot? snap,
        int hoverX = -1, int hoverY = -1)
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
            r.SetStyledHover(hoverX, hoverY);
            r.SceneFrame = snap;
        }
        return session.CaptureCells(cells, cols, rows);
    }

    [NativeGpuFact]
    public void Minimize_chrome_matrix_with_click_box_agreement_for_every_theme_state_and_density()
    {
        using var scene = new ChromeScene().Populate();
        OptIn(scene, true);
        int checks = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f) { r.RequestPixelDensity(density); Capture(session, scene, null, null); }
            foreach (string state in new[] { "editor", "zoomed", "dialog", "hover" })
            {
                scene.Editor.Select();
                if (state == "zoomed") scene.Editor.Zoom();
                if (state == "dialog") scene.ActivateThemes();
                scene.App.Redraw();
                SemanticSnapshot s = scene.Capture();
                int frame = FrameOf(s, scene.Editor);
                SemanticPart? minimize = null;
                if (frame >= 0)
                    foreach (SemanticPart p in s.PartsOf(s.Nodes[frame])) if (p.Role == SemanticRole.MinimizeButton) minimize = p;
                Assert.Equal(state != "dialog", minimize.HasValue);   // the dialog is active: the editor frame has no gadgets
                foreach ((string name, StyledTheme? theme) in Themes())
                {
                    int hx = -1, hy = -1;
                    if (state == "hover" && minimize is { } mp) { hx = mp.Bounds.X; hy = mp.Bounds.Y; }
                    GpuFrameCapture cap = Capture(session, scene, theme, s, hx, hy);
                    Assert.Equal(theme != null, cap.Styled);
                    string tag = $"{cap.Backend} {name} @{density}x {state}";
                    if (theme == null)
                    {
                        if (state != "dialog")
                        {
                            TPoint o = scene.Editor.Origin();
                            string row = new(Enumerable.Range(0, scene.Editor.size.x).Select(x => scene.Screen.GetChar((uint)(o.x + x), (uint)o.y).Character).ToArray());
                            Assert.Equal("[↓]", row.Substring(scene.Editor.size.x - 8, 3));
                        }
                    }
                    else if (frame >= 0 && state != "dialog")
                        checks += AssertGadgetsDrawnUnderTheirClickBoxes(cap, theme, s, frame, r.CellWidth, r.CellHeight, density, tag);
                    Save(cap, r, scene, $"{state}-{name}-{density:0}x");
                }
                if (state == "zoomed") scene.Editor.Zoom();
            }
        }
        _output.WriteLine($"click-box checks: {checks}");
        Assert.True(checks > 0);
    }

    // Every gadget's clickable box (the hit map's) holds drawn gadget pixels: pixels that differ from the title band
    // beside it; for traffic lights the circle's centre is its light colour.
    private int AssertGadgetsDrawnUnderTheirClickBoxes(GpuFrameCapture cap, StyledTheme t, SemanticSnapshot s, int frame,
        int cw, int ch, float density, string tag)
    {
        var g = new StyledChromeGeometry(t, cw, ch, density);
        var map = new StyledChromeHitMap();
        map.Update(s, t, cw, ch, density);
        int n = 0;
        foreach (SemanticPart p in s.PartsOf(s.Nodes[frame]))
        {
            if (!StyledChromeGeometry.IsGadget(p.Role)) continue;
            Assert.True(g.GadgetBox(s, frame, p, out PxRect box, out PxRect hit), $"{tag}: {p.Role} does not fit");
            int cx = (int)((box.X0 + box.X1) * 0.5f), cy = (int)((box.Y0 + box.Y1) * 0.5f);
            if (t.Decoration.WindowButtons == StyledWindowButtonStyle.Traffic)
            {
                uint light = p.Role == SemanticRole.CloseButton ? t.TrafficClose : p.Role == SemanticRole.MinimizeButton ? t.TrafficMinimize : t.TrafficZoom;
                // Sample left of the centre, beyond the hover marks (they span a quarter of the light either side).
                Assert.True(Near(cap, cx - (int)(box.Width * 0.36f), cy, Rgb(light), 40),
                    $"{tag}: {p.Role} light colour not under its box");
            }
            else
            {
                // Some pixel inside the drawn box differs from the band colour just outside the click box.
                int bx = Math.Max(0, (int)hit.X0 - 2), by = cy;
                int bi = (by * cap.Width + bx) * 4;
                var band = (cap.Rgba[bi], cap.Rgba[bi + 1], cap.Rgba[bi + 2]);
                bool drawn = false;
                for (int y = (int)box.Y0; y < (int)box.Y1 && !drawn; y++)
                    for (int x = (int)box.X0; x < (int)box.X1; x++)
                    {
                        int i = (y * cap.Width + x) * 4;
                        if (Math.Abs(cap.Rgba[i] - band.Item1) + Math.Abs(cap.Rgba[i + 1] - band.Item2) + Math.Abs(cap.Rgba[i + 2] - band.Item3) > 60)
                        { drawn = true; break; }
                    }
                Assert.True(drawn, $"{tag}: nothing drawn inside the {p.Role} box");
            }
            // The router sends the box centre to the gadget's own TFrame zone (or it is already there).
            TPoint natural = new(cx / cw, cy / ch);
            TPoint routed = map.Route(cx, cy, natural);
            Assert.True(p.Bounds.Contains(routed.x, routed.y), $"{tag}: {p.Role} centre routed to {routed.x},{routed.y}");
            n++;
        }
        return n;
    }

    [NativeGpuFact]
    public void Classic_differs_from_the_non_minimizable_scene_only_in_the_minimizable_title_rows()
    {
        using var scene = new ChromeScene().Populate();
        using var session = NativeThemeSession.Open();
        OptIn(scene, false);
        GpuFrameCapture before = Capture(session, scene, null, null);
        OptIn(scene, true);
        GpuFrameCapture after = Capture(session, scene, null, null);
        Assert.False(after.Styled);
        int cw = session.Renderer.CellWidth, ch = session.Renderer.CellHeight;
        var titleRows = new[] { scene.Editor, scene.Notes, scene.Log }.Select(w => (O: w.Origin(), W: w.size.x)).ToArray();
        int changed = 0;
        var diff = new byte[after.Rgba.Length];
        for (int y = 0; y < after.Height; y++)
            for (int x = 0; x < after.Width; x++)
            {
                int i = (y * after.Width + x) * 4;
                bool same = before.Rgba[i] == after.Rgba[i] && before.Rgba[i + 1] == after.Rgba[i + 1] && before.Rgba[i + 2] == after.Rgba[i + 2];
                diff[i + 3] = 255;
                if (same) continue;
                changed++;
                diff[i] = 255;
                int cx = x / cw, cy = y / ch;
                Assert.True(titleRows.Any(t => cy == t.O.y && cx >= t.O.x && cx < t.O.x + t.W),
                    $"{after.Backend}: classic pixel {x},{y} (cell {cx},{cy}) changed outside a minimizable title row");
            }
        Assert.True(changed > 0, "the minimize gadget changed nothing");
        _output.WriteLine($"{after.Backend}: {changed} classic pixels changed, all in title rows");
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{after.Backend}-e3b-classic-before.png"), before.Width, before.Height, before.Rgba);
        SavePng(Path.Combine(dir, $"{after.Backend}-e3b-classic-after.png"), after.Width, after.Height, after.Rgba);
        SavePng(Path.Combine(dir, $"{after.Backend}-e3b-classic-diff.png"), after.Width, after.Height, diff);
    }

    private void Save(GpuFrameCapture c, SDLGpuRenderer r, ChromeScene scene, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{c.Backend}-e3b-{name}.png"), c.Width, c.Height, c.Rgba);
        int cw = r.CellWidth, ch = r.CellHeight;
        TPoint e = scene.Editor.Origin();
        int w = Math.Min(scene.Editor.size.x + 2, (int)scene.Screen.Width - Math.Max(0, e.x - 1));
        int x0 = Math.Max(0, e.x - 1), y0 = Math.Max(0, e.y - 1);
        int pw = w * cw, ph = 3 * ch;
        byte[] px = Crop(c, x0 * cw, y0 * ch, pw, ph);
        int zoom = c.Width > 2000 ? 1 : 2;
        SavePng(Path.Combine(dir, $"{c.Backend}-e3b-{name}-crop-title.png"), pw * zoom, ph * zoom, ChromeNativeTests.Zoom(px, pw, ph, zoom));
    }
}
