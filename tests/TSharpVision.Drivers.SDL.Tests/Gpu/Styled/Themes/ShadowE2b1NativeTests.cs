using System.Text;
using TSharpVision.Drivers.SDL.Gpu;
using TSharpVision.Drivers.SDL.Gpu.Styled;
using TSharpVision.Semantics;
using Xunit.Abstractions;
using static TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes.TitleBandMeasurement;
using static TSharpVision.Drivers.SDL.Tests.Unicode.UnicodeTestText;

namespace TSharpVision.Drivers.SDL.Tests.Gpu.Styled.Themes;

/// <summary>
/// TV20e-2b-1 shadow over editor text on the real GPU (opt-in <see cref="NativeGpuFactAttribute"/>;
/// <c>TSHARPVISION_SDLGPU_BACKEND=direct3d12|vulkan</c>): a shadowed dialog and a shadowed popup menu over the editor's
/// text. For every cell of a caster's shadow that a lower view owns, the test records what core wrote (character,
/// attribute), the owner and styled treatment, the styled overlay instances covering it, the pre-shadow attribute the
/// snapshot carries, and the rendered pixels. Classic keeps core's dark grey on black (0x08). A styled theme draws the
/// editor's own colours there; the only shadow is the theme's own (none in Bevel fixture; GEM's 3-DIP hard shadow stays in
/// the caster's edge cell; soft themes dim the real colours once). Set <c>TSV_STYLED_CAPTURE_DIR</c> to save
/// <c>{backend}-e2b1-{state}-{theme}-{density}x.png</c>, a zoomed <c>…-crop-band.png</c> and <c>…-evidence.txt</c>.
/// </summary>
[Collection("SDL initialization")]
public sealed class ShadowE2b1NativeTests
{
    private readonly ITestOutputHelper _output;
    public ShadowE2b1NativeTests(ITestOutputHelper output) => _output = output;

    internal static IEnumerable<(string Name, StyledTheme? Theme)> Themes()
    {
        yield return ("classic", null);
        yield return ("fixture-bevel", PackagedThemes.Bevel);
        foreach (string id in PackagedThemes.LinedIds) yield return (id, PackagedThemes.Get(id));
        yield return ("modern-light", StyledTheme.FromId("modern-light")!);
    }

    /// <summary>Opens the test File menu as a shadowed box over the editor's text (drawn, not executed).</summary>
    internal static OpenMenuBox OpenMenuOverEditor(ChromeScene scene)
    {
        TMenu menu = ModernDialogApp.FileMenu();
        var box = new OpenMenuBox(new TRect(8, 6, 30, 15), menu, null);
        box.Show(menu.Items?.Next);
        scene.App.Insert(box);
        scene.App.Redraw();
        return box;
    }

    internal readonly record struct BandCell(int X, int Y, string Glyph, byte Attr, int Owner, SemanticRole Role,
        CellTreatment Styled, int Overlays, (double R, double G, double B) Mean, int RestoredAttr, int NeighbourX,
        int NeighbourAttr);

    [NativeGpuFact]
    public void Editor_text_under_a_dialog_or_menu_shadow_keeps_its_colours_in_styled_themes_and_classic_is_unchanged()
    {
        using var scene = new ChromeScene().Populate().KeepEditorCells();
        foreach (float density in new[] { 1f, 2f })
        {
            using var session = NativeThemeSession.Open();
            SDLGpuRenderer r = session.Renderer;
            if (density != 1f) { r.RequestPixelDensity(density); ChromeNativeTests.Capture(session, scene, null); }
            foreach (string state in new[] { "dialog", "menu" })
            {
                OpenMenuBox? menu = null;
                if (state == "dialog") scene.ActivateThemes();
                if (state == "menu") { scene.Editor.Select(); scene.App.Redraw(); menu = OpenMenuOverEditor(scene); }
                foreach ((string name, StyledTheme? theme) in Themes())
                {
                    GpuFrameCapture cap = ChromeNativeTests.Capture(session, scene, theme);
                    List<BandCell> band = Band(cap, r, scene, theme, density);
                    string label = $"{state}-{name}-{density:0}x";
                    List<BandCell> keep = band.Where(c => c.Styled == CellTreatment.Keep).ToList();
                    int restored = keep.Count(c => c.RestoredAttr >= 0);
                    _output.WriteLine($"{cap.Backend} {label}: {keep.Count} lower Keep cells in the shadow, " +
                        $"{keep.Count(c => c.Attr == 0x08)} with core attr 0x08, {restored} with a pre-shadow attribute, " +
                        $"{keep.Count(c => c.Overlays > 0)} under a styled overlay, mean luminance {keep.Average(c => Luma(c.Mean)):0.0}");
                    Save(cap, r, label, Describe(cap, r, theme, band), scene, menu);

                    Assert.True(keep.Count > 0, $"{label}: the scene must put editor text under the shadow");
                    // Core's cells are untouched: every lower cell of the shadow still carries the classic attribute.
                    Assert.All(keep, c => Assert.Equal(0x08, c.Attr));
                    // Every such editor cell has its window's pre-shadow attribute: the editor's text colour.
                    Assert.All(keep, c => Assert.Equal(c.NeighbourAttr, c.RestoredAttr));
                    int cw = r.CellWidth, ch = r.CellHeight;
                    // The editor's own background, far from any shadow (its first text cell).
                    TPoint e = scene.Editor.Origin();
                    (int R, int G, int B) editorBg = Pixel(cap, (e.x + 1) * cw + 1, (e.y + 1) * ch + 1);
                    foreach (BandCell c in keep)
                    {
                        // The cell's background pixel (top-left corner, never ink). TV20e-5: with a hard theme shadow
                        // (GEM) the attached menu panel now ends on the box's cell edge, so its own few-pixel theme shadow
                        // legitimately covers the next cell's top-left corner; sample that cell's bottom-right corner,
                        // which lies outside the theme shadow (offset < cell size) and is never ink either.
                        bool hard = theme?.Decoration.Shadows == StyledShadowStyle.Hard;
                        (int R, int G, int B) px = hard ? Pixel(cap, c.X * cw + cw - 2, c.Y * ch + ch - 2) : Pixel(cap, c.X * cw + 1, c.Y * ch + 1);
                        if (theme == null)
                            Assert.True(px == (0, 0, 0), $"{label} ({c.X},{c.Y}): classic keeps the black shadow cell, got {px}");
                        else if (theme.Decoration.Shadows != StyledShadowStyle.Soft)
                            Assert.True(Math.Abs(px.R - editorBg.R) + Math.Abs(px.G - editorBg.G) + Math.Abs(px.B - editorBg.B) <= 6,
                                $"{label} ({c.X},{c.Y}): styled cell {px} is not the editor's {editorBg}");
                        else
                            // A soft theme shadow (its blur reaches past the cells it is clipped to) dims the editor colour
                            // once: at most the editor's colour, never the black band.
                            Assert.True(Sum(px) <= Sum(editorBg) + 6 && Sum(px) > 0.5 * Sum(editorBg),
                                $"{label} ({c.X},{c.Y}): soft shadow over the editor gives {px}, editor {editorBg}");
                    }
                    if (theme != null && theme.Decoration.Shadows == StyledShadowStyle.None)
                        Assert.All(keep, c => Assert.Equal(0, c.Overlays));
                }
                if (menu != null) { scene.App.Remove(menu); menu.Dispose(); scene.App.Redraw(); }
            }
            scene.Editor.Select();
            scene.App.Redraw();
        }
    }

    private static double Luma((double R, double G, double B) c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
    private static double Luma((int R, int G, int B) c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    private static int Sum((int R, int G, int B) c) => c.R + c.G + c.B;

    private static (int R, int G, int B) Pixel(GpuFrameCapture c, int x, int y)
    {
        int i = (y * c.Width + x) * 4;
        return (c.Rgba[i], c.Rgba[i + 1], c.Rgba[i + 2]);
    }

    /// <summary>Every cell of a caster's shadow that a lower node owns, with what was written, projected and rendered.</summary>
    internal static List<BandCell> Band(GpuFrameCapture cap, SDLGpuRenderer r, ChromeScene scene, StyledTheme? theme, float density)
    {
        var list = new List<BandCell>();
        SemanticSnapshot snap = scene.Capture();
        int cols = snap.Columns, rows = snap.Rows, cw = r.CellWidth, ch = r.CellHeight;
        var model = new byte[cols * rows];
        var owners = new int[cols * rows];
        CellTreatmentMask.BuildModel(snap, model, owners);
        var styledMask = new byte[cols * rows];
        CellTreatmentMask.BuildStyled(snap, styledMask, textAvailable: true);
        var batch = new StyledInstanceBatch();
        if (theme != null) StyledSceneProjection.Project(snap, cw, ch, density, theme, batch);
        var restored = new Dictionary<(int, int), byte>();
        foreach (SemanticShadowCell s in snap.ShadowUnder) restored[(s.X, s.Y)] = s.Attr;
        ReadOnlySpan<SemanticNode> nodes = snap.Nodes;
        for (int n = 0; n < nodes.Length; n++)
        {
            ref readonly SemanticNode node = ref nodes[n];
            foreach (CellRect s in snap.ShadowOf(node))
                for (int y = s.Y; y < s.Bottom; y++)
                    for (int x = s.X; x < s.Right; x++)
                    {
                        if ((uint)x >= cols || (uint)y >= rows) continue;
                        int i = y * cols + x, o = owners[i];
                        if (o < 0 || o >= n) continue;
                        TScreenChar cell = scene.Screen.GetChar((uint)x, (uint)y);
                        int covering = 0;
                        float px = (x + 0.5f) * cw, py = (y + 0.5f) * ch;
                        foreach (ref readonly StyledShapeInstance inst in batch.Overlay)
                            if (px >= inst.ClipX0 && px < inst.ClipX1 && py >= inst.ClipY0 && py < inst.ClipY1
                                && px >= inst.X0 - inst.Soft && px < inst.X1 + inst.Soft && py >= inst.Y0 - inst.Soft && py < inst.Y1 + inst.Soft)
                                covering++;
                        int nx = -1, nAttr = -1;
                        for (int k = x - 1; k >= 0; k--)
                            if (owners[y * cols + k] == o && !InShadow(snap, k, y))
                            { nx = k; nAttr = (byte)scene.Screen.GetChar((uint)k, (uint)y).Attr; break; }
                        list.Add(new BandCell(x, y, cell.GetText(), (byte)cell.Attr, o, nodes[o].Role, (CellTreatment)styledMask[i],
                            covering, ShadowMean(cap, x * cw, y * ch, cw, ch),
                            restored.TryGetValue((x, y), out byte a) ? a : -1, nx, nAttr));
                    }
        }
        return list;
    }

    private static bool InShadow(SemanticSnapshot snap, int x, int y)
    {
        foreach (ref readonly SemanticNode node in snap.Nodes)
            foreach (CellRect s in snap.ShadowOf(node)) if (s.Contains(x, y)) return true;
        return false;
    }

    private static string Describe(GpuFrameCapture cap, SDLGpuRenderer r, StyledTheme? theme, List<BandCell> band)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"backend={cap.Backend} styled={cap.Styled} theme={(theme == null ? "classic" : theme.Id)} capture={cap.Width}x{cap.Height} " +
            $"cell={r.CellWidth}x{r.CellHeight} shadowSize={TView.shadowSize.x}x{TView.shadowSize.y} " +
            $"themeShadows={(theme == null ? "-" : theme.Decoration.Shadows.ToString())} offset={theme?.Metrics.ShadowOffset?.ToString() ?? "-"}");
        foreach (BandCell c in band)
            sb.AppendLine($"cell ({c.X},{c.Y}) '{c.Glyph}' coreAttr=0x{c.Attr:X2} owner={c.Owner}:{c.Role} styled={c.Styled} " +
                $"overlays={c.Overlays} preShadowAttr={(c.RestoredAttr < 0 ? "-" : $"0x{c.RestoredAttr:X2}")} " +
                $"neighbour={(c.NeighbourX < 0 ? "-" : $"0x{c.NeighbourAttr:X2}@{c.NeighbourX}")} mean=({c.Mean.R:0},{c.Mean.G:0},{c.Mean.B:0})");
        return sb.ToString();
    }

    private static (double R, double G, double B) ShadowMean(GpuFrameCapture c, int x0, int y0, int w, int h)
    {
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int y = y0; y < Math.Min(c.Height, y0 + h); y++)
            for (int x = x0; x < Math.Min(c.Width, x0 + w); x++)
            {
                int i = (y * c.Width + x) * 4;
                r += c.Rgba[i]; g += c.Rgba[i + 1]; b += c.Rgba[i + 2]; n++;
            }
        return n == 0 ? (0, 0, 0) : (r / n, g / n, b / n);
    }

    private void Save(GpuFrameCapture c, SDLGpuRenderer r, string label, string evidence, ChromeScene scene, OpenMenuBox? menu)
    {
        string? dir = Environment.GetEnvironmentVariable("TSV_STYLED_CAPTURE_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        string stem = Path.Combine(dir, $"{c.Backend}-e2b1-{label}");
        SavePng(stem + ".png", c.Width, c.Height, c.Rgba);
        File.WriteAllText(stem + "-evidence.txt", evidence);
        int cw = r.CellWidth, ch = r.CellHeight;
        // The band: the dialog's lower-left shadow corner over the editor, or the menu's lower-right shadow corner.
        TView v = menu != null ? menu : scene.Themes;
        TPoint o = v.Origin();
        int x = menu == null ? Math.Max(0, o.x - 2) : Math.Max(0, o.x + v.size.x - 10);
        int y = Math.Max(0, o.y + v.size.y - 4);
        int w = Math.Min(menu == null ? 10 : 14, (int)scene.Screen.Width - x), h = Math.Min(6, (int)scene.Screen.Height - y);
        int pw = Math.Min(w * cw, c.Width - x * cw), ph = Math.Min(h * ch, c.Height - y * ch);
        if (pw <= 0 || ph <= 0) return;
        byte[] px = Crop(c, x * cw, y * ch, pw, ph);
        int zoom = c.Width > 2000 ? 2 : 3;
        SavePng(stem + "-crop-band.png", pw * zoom, ph * zoom, ChromeNativeTests.Zoom(px, pw, ph, zoom));
    }
}
