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
/// TV20e-4 Checkpoint C on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND</c>):
/// the <see cref="ChromeScene"/> editor (minimizable) active, inactive (the theme dialog active) and reactivated, in
/// Lights fixture / Dark at density 1 and 2, plus Modern Light and Classic for comparison. Inactive: a neutral
/// <c>trafficInactive</c> light at the centre of each of the editor's three slots, no coloured light. Active and
/// reactivated: the coloured lights in the same boxes. Classic and Modern draw no light on the inactive editor.
/// Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e4-{state}-{theme}-{density}x.png</c> and title crops.
/// </summary>
[Collection("SDL initialization")]
public sealed class InactiveTrafficLightNativeTests
{
    private readonly ITestOutputHelper _output;
    public InactiveTrafficLightNativeTests(ITestOutputHelper output) => _output = output;

    private static int FrameOf(SemanticSnapshot s, TWindow w)
    {
        TPoint o = w.Origin();
        for (int i = 0; i < s.Nodes.Length; i++)
            if (s.Nodes[i].Role == SemanticRole.Frame && s.Nodes[i].Bounds.X == o.x && s.Nodes[i].Bounds.Y == o.y
                && s.Nodes[i].Bounds.Width == w.size.x) return i;
        return -1;
    }

    private static GpuFrameCapture Capture(NativeThemeSession session, ChromeScene scene, StyledTheme? theme, SemanticSnapshot snap)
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
            r.SetStyledHover(-1, -1);
            r.SceneFrame = snap;
        }
        return session.CaptureCells(cells, cols, rows);
    }

    [NativeGpuFact]
    public void Inactive_macOS_lights_are_neutral_in_the_active_slots_and_turn_coloured_on_reactivation()
    {
        using var scene = new ChromeScene().Populate();
        scene.Editor.flags |= Views.wfMinimize;
        scene.Editor.frame!.DrawView();
        var themes = new (string Name, StyledTheme? Theme)[]
        {
            ("fixture-lights", PackagedThemes.Lights), ("fixture-lights-dark", PackagedThemes.LightsDark),
            ("modern-light", StyledTheme.Light), ("classic", null),
        };
        int checks = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f) { r.RequestPixelDensity(density); Capture(session, scene, null, null!); }
            foreach (string state in new[] { "active", "inactive", "reactivated" })
            {
                if (state == "inactive") scene.ActivateThemes();
                else scene.Editor.Select();
                scene.App.Redraw();
                SemanticSnapshot s = scene.Capture();
                int frame = FrameOf(s, scene.Editor);
                Assert.True(frame >= 0);
                bool active = state != "inactive";
                foreach ((string name, StyledTheme? theme) in themes)
                {
                    GpuFrameCapture cap = Capture(session, scene, theme, s);
                    string tag = $"{cap.Backend} {name} @{density}x {state}";
                    if (theme != null && theme.Decoration.WindowButtons == StyledWindowButtonStyle.Traffic)
                    {
                        var g = new StyledChromeGeometry(theme, r.CellWidth, r.CellHeight, density);
                        SemanticPart title = default;
                        foreach (SemanticPart p in s.PartsOf(s.Nodes[frame])) if (p.Role == SemanticRole.TitleBar) title = p;
                        foreach (SemanticRole role in new[] { SemanticRole.CloseButton, SemanticRole.MinimizeButton, SemanticRole.ZoomButton })
                        {
                            var slot = new SemanticPart { Role = role, Bounds = title.Bounds };
                            Assert.True(g.GadgetBox(s, frame, slot, out PxRect box, out _), $"{tag}: {role} slot does not fit");
                            int cx = (int)((box.X0 + box.X1) * 0.5f), cy = (int)((box.Y0 + box.Y1) * 0.5f);
                            uint expected = !active ? theme.TrafficInactive
                                : role == SemanticRole.CloseButton ? theme.TrafficClose
                                : role == SemanticRole.MinimizeButton ? theme.TrafficMinimize : theme.TrafficZoom;
                            Assert.True(Near(cap, cx, cy, Rgb(expected), 24), $"{tag}: {role} centre is not {expected:X8}");
                            checks++;
                        }
                    }
                    Save(cap, r, scene, $"{state}-{name}-{density:0}x");
                }
            }
        }
        _output.WriteLine($"light checks: {checks}");
        Assert.Equal(2 * 3 * 2 * 3, checks);
    }

    private static void Save(GpuFrameCapture c, SDLGpuRenderer r, ChromeScene scene, string name)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        SavePng(Path.Combine(dir, $"{c.Backend}-e4-{name}.png"), c.Width, c.Height, c.Rgba);
        int cw = r.CellWidth, ch = r.CellHeight;
        TPoint e = scene.Editor.Origin();
        int w = Math.Min(scene.Editor.size.x + 2, (int)scene.Screen.Width - Math.Max(0, e.x - 1));
        int x0 = Math.Max(0, e.x - 1), y0 = Math.Max(0, e.y - 1);
        int pw = w * cw, ph = 3 * ch;
        byte[] px = Crop(c, x0 * cw, y0 * ch, pw, ph);
        int zoom = c.Width > 2000 ? 1 : 2;
        SavePng(Path.Combine(dir, $"{c.Backend}-e4-{name}-crop-title.png"), pw * zoom, ph * zoom, ChromeNativeTests.Zoom(px, pw, ph, zoom));
    }
}
