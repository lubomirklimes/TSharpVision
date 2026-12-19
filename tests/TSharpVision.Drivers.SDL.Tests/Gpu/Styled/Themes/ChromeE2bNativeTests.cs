using System.Reflection;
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
/// TV20e-2b on the real GPU and real SDL (opt-in <see cref="NativeGpuFactAttribute"/>;
/// <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>): the production renderer draws the frame-placed gadgets where the
/// pointer router delivers presses (pixel-checked on the captured frame), real SDL events pushed through the SDL queue
/// close / zoom a real window exactly once, real SDL3 system cursors are created once and set only on change, and the
/// editor's exterior frame keeps its pixels across deactivation. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e2b-{state}-{theme}-{density}x.png</c> and crops.
/// </summary>
[Collection("SDL initialization")]
public sealed class ChromeE2bNativeTests
{
    private readonly ITestOutputHelper _output;
    public ChromeE2bNativeTests(ITestOutputHelper output) => _output = output;

    private static IEnumerable<(string Name, StyledTheme? Theme)> CaptureThemes()
    {
        yield return ("classic", null);
        yield return ("modern-light", StyledTheme.FromId("modern-light")!);
        yield return ("modern-dark", StyledTheme.FromId("modern-dark")!);
        yield return ("fixture-bevel", PackagedThemes.Bevel);
        foreach (string id in PackagedThemes.LinedIds) yield return (id, PackagedThemes.Get(id));
        yield return ("scrollbar-thickness-fixture", ChromeInteractionTests.Fixture());
    }

    private static CellRect Global(TView v) { TPoint o = v.Origin(); return new CellRect(o.x, o.y, v.size.x, v.size.y); }

    /// <summary>The outermost pixel of colour <paramref name="ink"/> scanning inwards from x1 (row y) / y1 (column x).</summary>
    private static int OuterRight(GpuFrameCapture c, int x0, int x1, int y, uint ink)
    {
        for (int x = x1 - 1; x >= x0; x--) if (Near(c, x, y, Rgb(ink), 8)) return x;
        return -1;
    }

    private static int OuterBottom(GpuFrameCapture c, int x, int y0, int y1, uint ink)
    {
        for (int y = y1 - 1; y >= y0; y--) if (Near(c, x, y, Rgb(ink), 8)) return y;
        return -1;
    }

    [NativeGpuFact]
    public void Chrome_e2b_captures_and_stable_exterior_pixels_for_every_theme_state_and_density()
    {
        using var scene = new ChromeScene().Populate();
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f) { r.RequestPixelDensity(density); ChromeNativeTests.Capture(session, scene, null); }
            var reference = new Dictionary<string, (byte[] Right, byte[] Bottom)>();
            // "log": the Log window below the editor is active, so the editor is inactive with its right and bottom edges
            // uncovered (exterior check); "dialog" (last): the theme dialog is active and overlaps the editor (captures only).
            foreach (string state in new[] { "editor", "log", "editor-again", "dialog" })
            {
                if (state == "editor") { scene.Editor.Select(); scene.App.Redraw(); }
                if (state == "dialog") scene.ActivateThemes();
                if (state == "log") { scene.Log.Select(); scene.App.Redraw(); }
                if (state == "editor-again") { scene.Editor.Select(); scene.App.Redraw(); }
                Assert.Equal(state is "editor" or "editor-again", (scene.Editor.state & Views.sfActive) != 0);
                foreach ((string name, StyledTheme? theme) in CaptureThemes())
                {
                    GpuFrameCapture cap = ChromeNativeTests.Capture(session, scene, theme);
                    Assert.Equal(theme != null, cap.Styled);
                    if (state is "editor" or "dialog" or "log") Save(cap, r, scene, $"{state}-{name}-{density:0}x");
                    if (theme == null || state == "dialog") continue;
                    // Exterior: the editor's outermost frame pixel and everything outside it (its shadow, the views below)
                    // on the right edge (vertical-bar rows) and the bottom edge (horizontal-bar columns), byte for byte.
                    int cw = r.CellWidth, ch = r.CellHeight;
                    CellRect e = Global(scene.Editor), hb = Global(scene.Editor.editor!.hScrollBar!);
                    byte[] right = Crop(cap, e.Right * cw - 1, (e.Y + 3) * ch, cw + 1, 7 * ch);
                    byte[] bottom = Crop(cap, (hb.X + 2) * cw, e.Bottom * ch - 1, 8 * cw, ch + 1);
                    if (reference.TryGetValue(name, out var refStrips))
                    {
                        Assert.True(refStrips.Right.AsSpan().SequenceEqual(right), $"{cap.Backend} {name} @{density}x {state}: right exterior moved at {FirstDiff(refStrips.Right, right, cw + 1)}");
                        Assert.True(refStrips.Bottom.AsSpan().SequenceEqual(bottom), $"{cap.Backend} {name} @{density}x {state}: bottom exterior moved at {FirstDiff(refStrips.Bottom, bottom, 8 * cw)}");
                        _output.WriteLine($"{cap.Backend} {name} @{density}x {state}: exterior strips identical to the active editor");
                    }
                    else reference[name] = (right, bottom);
                }
            }
        }
    }
    [NativeGpuFact]
    public void The_drawn_frame_gadget_is_where_real_SDL_presses_close_and_zoom_and_real_cursors_follow()
    {
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            if (density != 1f) session.Renderer.RequestPixelDensity(density);
            foreach (StyledTheme theme in (StyledTheme[])[PackagedThemes.Bevel, .. PackagedThemes.LinedThemes])
            {
                using var rig = new ChromeInteractionTests.GadgetRig(theme, density);
                SDLGpuRenderer r = session.Renderer;
                uint cols = rig.Scene.Screen.Width, rows = rig.Scene.Screen.Height;
                var cells = new ScreenBuffer((ushort)cols, (ushort)rows);
                for (uint y = 0; y < rows; y++) for (uint x = 0; x < cols; x++) cells.SetChar(x, y, rig.Scene.Screen.GetChar(x, y));
                // Render the rig's exact cells + scene with the production renderer (a first frame settles the density).
                r.StyledEnabled = true;
                r.StyledTheme = theme;
                r.SceneFrame = rig.Scene.Capture();
                session.CaptureCells(cells, cols, rows);
                rig.Reattach((int)MathF.Round(r.CellWidth / density), (int)MathF.Round(r.CellHeight / density));
                // Native cursors: the driver uses the real SDL video subsystem the session initialised.
                typeof(SDLGpuDriver).GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Driver, session.Window);
                SemanticSnapshot s = rig.Republish();
                r.SceneFrame = s;
                GpuFrameCapture cap = session.CaptureCells(cells, cols, rows);
                Assert.Equal(rig.Cw * (int)cols, cap.Width);
                PxRect cb = rig.Box(s, SemanticRole.CloseButton), zb = rig.Box(s, SemanticRole.ZoomButton);
                CellRect closeZone = rig.Part(s, SemanticRole.CloseButton).Bounds;
                int cx = (int)cb.X0 + 2, cy = (int)((cb.Y0 + cb.Y1) * 0.5f), zx = (int)zb.X1 - 3;
                string at = $"{cap.Backend} {theme.Id} @{density}x";
                // The production frame draws the boxes exactly at the hit map's geometry: a solid border column at the
                // close box's left edge and the zoom box's right edge, over the whole box height.
                Assert.True(BorderColumn(cap, (int)cb.X0, (int)cb.Y0 + 1, (int)cb.Y1 - 1, theme.ButtonBorder) >= 0.9, $"{at}: no close box border at x={cb.X0}");
                Assert.True(BorderColumn(cap, (int)zb.X1 - 1, (int)zb.Y0 + 1, (int)zb.Y1 - 1, theme.ButtonBorder) >= 0.9, $"{at}: no zoom box border at x={zb.X1 - 1}");
                Assert.True(cx < closeZone.X * rig.Cw, $"{at}: the press point must be outside TFrame's old close cells");
                Save(cap, r, rig.Scene, $"gadgets-{theme.Id}-{density:0}x", rig.Win);
                // Real SDL events through the SDL queue.
                Push(SDL3.SDL.EventType.MouseButtonDown, cx, cy, density);
                Push(SDL3.SDL.EventType.MouseButtonUp, cx, cy, density);
                rig.Driver.DrainForTesting(Poll());
                rig.Pump();
                Assert.Equal((1, 0), (rig.Win.Closes, rig.Win.Zooms));
                Push(SDL3.SDL.EventType.MouseButtonDown, zx, cy, density);
                Push(SDL3.SDL.EventType.MouseButtonUp, zx, cy, density);
                rig.Driver.DrainForTesting(Poll());
                rig.Pump();
                Assert.Equal((1, 1), (rig.Win.Closes, rig.Win.Zooms));
                float oldClose = (closeZone.Right - 0.5f) * rig.Cw;
                Push(SDL3.SDL.EventType.MouseButtonDown, (int)oldClose, cy, density);
                Push(SDL3.SDL.EventType.MouseButtonUp, (int)oldClose, cy, density);
                rig.Driver.DrainForTesting(Poll());
                rig.Pump();
                Assert.Equal((1, 1), (rig.Win.Closes, rig.Win.Zooms));
                // Real system cursors.
                SdlSystemCursors cursors = rig.Driver.CursorsForTesting;
                TPoint o = rig.Win.Origin();
                PushMotion((o.x + 12) * rig.Cw, o.y * rig.Ch + rig.Ch / 2, density);
                rig.Driver.DrainForTesting(Poll());
                Assert.Equal(StyledPointerCursor.Move, cursors.Current);
                IntPtr move = SDL3.SDL.GetCursor();
                Assert.NotEqual(IntPtr.Zero, move);
                Assert.NotEqual(SDL3.SDL.GetDefaultCursor(), move);
                PushMotion((o.x + rig.Win.size.x - 1) * rig.Cw + 1, (o.y + rig.Win.size.y - 1) * rig.Ch + rig.Ch / 2, density);
                rig.Driver.DrainForTesting(Poll());
                Assert.Equal(StyledPointerCursor.ResizeNwse, cursors.Current);
                Assert.NotEqual(move, SDL3.SDL.GetCursor());
                PushMotion((o.x + 12) * rig.Cw, (o.y + 6) * rig.Ch, density);
                rig.Driver.DrainForTesting(Poll());
                Assert.Equal(SDL3.SDL.GetDefaultCursor(), SDL3.SDL.GetCursor());
                PushMotion((o.x + 13) * rig.Cw, o.y * rig.Ch + rig.Ch / 2, density);
                PushMotion((o.x + 14) * rig.Cw, o.y * rig.Ch + rig.Ch / 2, density);
                rig.Driver.DrainForTesting(Poll());
                Assert.Equal(2, cursors.Creations);   // Move and NW-SE, each created once
                int changes = cursors.Changes;
                for (int i = 0; i < 20; i++) { PushMotion((o.x + 12 + i % 5) * rig.Cw, o.y * rig.Ch + 2, density); rig.Driver.DrainForTesting(Poll()); }
                Assert.Equal(changes, cursors.Changes);   // moving inside one zone sets nothing
                _output.WriteLine($"{at}: closes={rig.Win.Closes} zooms={rig.Win.Zooms} cursor creations={cursors.Creations} changes={cursors.Changes}");
                cursors.Dispose();
                Assert.Equal(SDL3.SDL.GetDefaultCursor(), SDL3.SDL.GetCursor());
                typeof(SDLGpuDriver).GetField("_cursors", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Driver, null);
                typeof(SDLGpuDriver).GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(rig.Driver, IntPtr.Zero);
                r.StyledEnabled = false;
            }
        }
    }

    private static string FirstDiff(byte[] a, byte[] b, int w)
    {
        var xs = new SortedSet<int>(); int first = -1;
        for (int i = 0; i < a.Length; i += 4) if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) { int p = i / 4; xs.Add(p % w); if (first < 0) first = p; }
        return first < 0 ? "none" : $"x={first % w} y={first / w}; columns {string.Join(',', xs)}";
    }

    private static double BorderColumn(GpuFrameCapture c, int x, int y0, int y1, uint ink)
    {
        int hits = 0, n = 0;
        for (int y = y0; y < y1; y++, n++) if (Near(c, x, y, Rgb(ink), 8)) hits++;
        return n == 0 ? 0 : (double)hits / n;
    }

    private static void Push(SDL3.SDL.EventType type, int px, int py, float density)
    {
        SDL3.SDL.Event e = default;
        e.Button = new SDL3.SDL.MouseButtonEvent
        {
            Type = type, Button = 1, Down = type == SDL3.SDL.EventType.MouseButtonDown, Clicks = 1,
            X = (px + 0.5f) / density, Y = (py + 0.5f) / density,
        };
        e.Type = (uint)type;
        Assert.True(SDL3.SDL.PushEvent(ref e), SDL3.SDL.GetError());
    }

    private static void PushMotion(int px, int py, float density)
    {
        SDL3.SDL.Event e = default;
        e.Motion = new SDL3.SDL.MouseMotionEvent { Type = SDL3.SDL.EventType.MouseMotion, X = (px + 0.5f) / density, Y = (py + 0.5f) / density };
        e.Type = (uint)SDL3.SDL.EventType.MouseMotion;
        Assert.True(SDL3.SDL.PushEvent(ref e), SDL3.SDL.GetError());
    }

    // The pushed mouse events, in order, from the real SDL queue (other window/system events are dropped).
    private static SDL3.SDL.Event[] Poll()
    {
        var list = new List<SDL3.SDL.Event>();
        SDL3.SDL.PumpEvents();
        while (SDL3.SDL.PollEvent(out SDL3.SDL.Event e))
        {
            var type = (SDL3.SDL.EventType)e.Type;
            if (type is SDL3.SDL.EventType.MouseButtonDown or SDL3.SDL.EventType.MouseButtonUp or SDL3.SDL.EventType.MouseMotion)
                list.Add(e);
        }
        return list.ToArray();
    }

    private void Save(GpuFrameCapture c, SDLGpuRenderer r, ChromeScene scene, string name, TWindow? window = null)
    {
        _output.WriteLine($"{name}: backend={c.Backend} styled={c.Styled} {c.Width}x{c.Height}");
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{c.Backend}-e2b-{name}.png"), c.Width, c.Height, c.Rgba);
        int cw = r.CellWidth, ch = r.CellHeight;
        TWindow w = window ?? scene.Editor;
        TPoint e = w.Origin();
        var crops = new (string Crop, int X, int Y, int W, int H)[]
        {
            ("title-left", e.x - 1, e.y - 1, 10, 3),
            ("title-right", e.x + w.size.x - 9, e.y - 1, 10, 3),
            ("corner", e.x + w.size.x - 8, e.y + w.size.y - 5, 9, 6),
        };
        foreach ((string crop, int x, int y, int cwid, int chgt) in crops)
        {
            int x0 = Math.Max(0, x), y0 = Math.Max(0, y);
            int pw = Math.Min(cwid * cw, c.Width - x0 * cw), ph = Math.Min(chgt * ch, c.Height - y0 * ch);
            if (pw <= 0 || ph <= 0) continue;
            byte[] px = Crop(c, x0 * cw, y0 * ch, pw, ph);
            int zoom = c.Width > 2000 ? 2 : 3;
            SavePng(Path.Combine(dir, $"{c.Backend}-e2b-{name}-crop-{crop}.png"), pw * zoom, ph * zoom, ChromeNativeTests.Zoom(px, pw, ph, zoom));
        }
    }
}
