using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.TitleBandMeasurement;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-5 capture matrix on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>; <c>TSHARPVISION_SDLGPU_BACKEND</c>):
/// the <see cref="MenuComboScene"/> menu bar with an open File box and a cascading submenu, the status line, and the
/// TVDemo combo dialog (closed with Case or Encoding focused, disabled, and each dropdown open), for Classic and every
/// built-in theme at density 1 and 2. Set <c>TSV_STYLED_CAPTURE_DIR</c> to save <c>{backend}-e5-{state}-{theme}-{d}x.png</c>
/// and the crops <c>-crop-menu</c> (bar, box and submenu) and <c>-crop-combo</c> (the two combo boxes and their dropdown).
/// </summary>
[Collection("SDL initialization")]
public sealed class MenuComboNativeCaptureTests
{
    private readonly ITestOutputHelper _output;
    public MenuComboNativeCaptureTests(ITestOutputHelper output) => _output = output;

    internal static readonly (string Name, StyledTheme? Theme)[] Themes =
    [
        ("classic", null), ("modern-light", StyledTheme.Light), ("modern-dark", StyledTheme.Dark),
        ("fixture-bevel", PackagedThemes.Bevel), .. PackagedThemes.LinedIds.Select(id => (id, PackagedThemes.Get(id))),
        ("fixture-lights", PackagedThemes.Lights), ("fixture-lights-dark", PackagedThemes.LightsDark),
    ];

    internal static GpuFrameCapture Capture(NativeThemeSession session, MenuComboScene scene, StyledTheme? theme, SemanticSnapshot snap)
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

    /// <summary>The scene states of the matrix, applied in order to one scene (each undoes the previous one).</summary>
    internal static IEnumerable<string> States(MenuComboScene scene)
    {
        scene.OpenFileMenu(cascade: true);
        yield return "menu";
        scene.CloseMenus();
        scene.Case.Select();
        scene.App.Redraw();
        yield return "combo-case-focused";
        scene.Encoding.Select();
        scene.App.Redraw();
        yield return "combo-encoding-focused";
        scene.OpenDropDown(scene.Case);
        yield return "combo-case-open";
        scene.CloseDropDown(scene.Case);
        scene.OpenDropDown(scene.Encoding);
        yield return "combo-encoding-open";
        scene.CloseDropDown(scene.Encoding);
        scene.Case.Select();
        scene.Encoding.SetState(Views.sfDisabled, true);
        scene.App.Redraw();
        yield return "combo-disabled";
        scene.Encoding.SetState(Views.sfDisabled, false);
        scene.App.Redraw();
    }

    [NativeGpuFact]
    public void Menu_and_combo_capture_matrix()
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        int frames = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            using var scene = new MenuComboScene().WithComboDialog();
            if (density != 1f) { r.RequestPixelDensity(density); Capture(session, scene, null, null!); }
            foreach (string state in States(scene))
            {
                SemanticSnapshot s = scene.Capture();
                foreach ((string name, StyledTheme? theme) in Themes)
                {
                    GpuFrameCapture cap = Capture(session, scene, theme, s);
                    frames++;
                    if (string.IsNullOrEmpty(dir)) continue;
                    Directory.CreateDirectory(dir);
                    string tag = $"{cap.Backend}-e5-{state}-{name}-{density:0}x";
                    SavePng(Path.Combine(dir, tag + ".png"), cap.Width, cap.Height, cap.Rgba);
                    int cw = r.CellWidth, ch = r.CellHeight;
                    if (state == "menu")
                        SaveCrop(dir, tag + "-crop-menu", cap, 0, 0, 44 * cw, 14 * ch);
                    else
                    {
                        TPoint o = scene.Dialog.Origin();
                        SaveCrop(dir, tag + "-crop-combo", cap, (o.x + 1) * cw, (o.y + 1) * ch, 38 * cw, 11 * ch);
                    }
                }
            }
        }
        _output.WriteLine($"frames: {frames}");
        Assert.Equal(2 * 6 * Themes.Length, frames);
    }

    private static bool Any(GpuFrameCapture c, int x0, int y0, int x1, int y1, uint color, int tolerance)
    {
        var rgb = Rgb(color);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
                if (Near(c, x, y, rgb, tolerance)) return true;
        return false;
    }

    /// <summary>
    /// Pixel assertions on the real GPU: (C) retro themes paint the box's former gap rows in the menu colour, with the
    /// bar's line directly above (shared border); floating themes keep the gap. (B) the hotkey letter of the first box item
    /// and of the status line's first key is drawn in the theme's emphasis colour. (D) the combo boxes contain no VGA
    /// green pixel and the field shows the theme's field colour; Classic still shows its cells.
    /// </summary>
    [NativeGpuFact]
    public void Menu_gap_hotkeys_and_combo_cells_on_the_GPU()
    {
        int checks = 0;
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            using var scene = new MenuComboScene().WithComboDialog();
            if (density != 1f) { r.RequestPixelDensity(density); Capture(session, scene, null, null!); }
            scene.OpenFileMenu();
            SemanticSnapshot menu = scene.Capture();
            int cw = r.CellWidth, ch = r.CellHeight;
            OpenMenuBox box = scene.Box!;
            TPoint bo = box.Origin();
            int midX = (bo.x + box.size.x / 2) * cw, top = bo.y * ch;
            foreach ((string name, StyledTheme? theme) in Themes)
            {
                if (theme == null) continue;
                GpuFrameCapture cap = Capture(session, scene, theme, menu);
                string tag = $"{cap.Backend} {name} @{density}x";
                if (theme.Decoration.MenuAttachment == StyledMenuAttachment.Floating)
                    Assert.False(Near(cap, midX, top + 1, Rgb(theme.Menu), 6), $"{tag}: floating box lost its gap");
                else
                {
                    for (int y = top; y < top + (int)(ch * 0.3f); y++)
                        Assert.True(Near(cap, midX, y, Rgb(theme.Menu), 6), $"{tag}: row {y - top} of the former gap is not the menu colour");
                    Assert.True(Near(cap, midX, top - 1, Rgb(theme.BarBorder), 6), $"{tag}: no shared bar line above the box");
                }
                // The first box item "~N~ew": its N in the hotkey colour (text from the item's column 1, ~1 cell wide).
                SemanticPart first = default;
                foreach (SemanticNode n in menu.Nodes)
                    if (n.Role == SemanticRole.Menu)
                        foreach (SemanticPart p in menu.PartsOf(n)) if (p.Role == SemanticRole.MenuItem && first.Text == null) first = p;
                int ix = first.Bounds.X * cw, iy = first.Bounds.Y * ch;
                Assert.True(Any(cap, ix, iy, ix + 3 * cw, iy + ch, theme.Hotkey, 90), $"{tag}: no hotkey-coloured ink in '{first.Text}'");
                // Status line "~F1~ Help": the key in barHotkey.
                int sy = (int)(scene.Screen.Height - 1) * ch;
                Assert.True(Any(cap, 0, sy, 8 * cw, sy + ch, theme.BarHotkey, 90), $"{tag}: no barHotkey ink in the status line");
                checks += 3;
            }
            scene.CloseMenus();
            SemanticSnapshot combo = scene.Capture();
            foreach ((string name, StyledTheme? theme) in Themes)
            {
                GpuFrameCapture cap = Capture(session, scene, theme, combo);
                string tag = $"{cap.Backend} {name} @{density}x";
                foreach (TComboBox c in new[] { scene.Case, scene.Encoding })
                {
                    TPoint o = c.Origin();
                    bool green = Any(cap, o.x * cw, o.y * ch, (o.x + c.size.x) * cw, (o.y + 1) * ch, 0x00AA00FF, 6);
                    // Classic keeps its green arrow cells; styled never shows them.
                    Assert.Equal(theme == null, green);
                    if (theme != null)
                        Assert.True(Near(cap, (o.x + c.size.x - 6) * cw, o.y * ch + ch / 2, Rgb(theme.Field), 6), $"{tag}: field colour");
                    checks++;
                }
            }
        }
        _output.WriteLine($"pixel checks: {checks}");
        int atari = PackagedThemes.LinedIds.Length - 1; // Atari ST GEM comes on top while it is there
        Assert.Equal(2 * ((6 + atari) * 3 + (7 + atari) * 2), checks);
    }

    internal static void SaveCrop(string dir, string name, GpuFrameCapture c, int x, int y, int w, int h)
    {
        w = Math.Min(w, c.Width - x);
        h = Math.Min(h, c.Height - y);
        byte[] px = Crop(c, x, y, w, h);
        int zoom = c.Width > 1500 ? 1 : 2;
        SavePng(Path.Combine(dir, name + ".png"), w * zoom, h * zoom, ChromeNativeTests.Zoom(px, w, h, zoom));
    }
}
